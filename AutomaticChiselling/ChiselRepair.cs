using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// Repairs the chisel in hand during chiselling (setting "Repair the chisel with fire clay"): at 20 % durability
/// the chisel and fire clay are put into the player's crafting grid, the result is taken out and put back into
/// the same hotbar slot — exactly the clicks a player makes — until the chisel is back at 80 %.
/// Every step goes through the inventories' own click handling, so the server sees ordinary slot clicks.
/// Why it repairs: the vanilla "claycovering" recipe (iron/meteoric iron/steel tool + fire clay) has
/// AverageDurability on, and CollectibleObject.OnCreatedByCrafting averages the inputs' durability with
/// ingredients that have none counted as 0.125 of a full one: new = (old + 0.125) / 1.125, i.e. each craft
/// takes away 1/9 of the wear. From 20 % to 80 % that is 12 crafts — 12 fire clay.
/// </summary>
public sealed class ChiselRepair
{
    public const float StartAt = 0.20f;

    public const float StopAt = 0.80f;

    /// <summary>"Don't let the chisel break" without repair: chiselling stops at this share of durability.</summary>
    public const float ProtectReserve = 0.05f;

    private const string ClayPath = "clay-fire";

    private const int OutputSlot = 9;

    private readonly ICoreClientAPI capi;

    /// <summary>Started at 20 %: keeps repairing (one craft at a time, each after the server did the last) until 80 %.</summary>
    private bool repairing;

    /// <summary>Chisel types (item codes) the clay craft proved not to repair this run: not tried again.</summary>
    private readonly HashSet<string> unrepairable = new HashSet<string>();

    /// <summary>Why the last repair attempt failed (null = none): each reason is said in chat once in a row.</summary>
    private Outcome? lastProblem;

    /// <summary>Chiselling is paused by "Don't let the chisel break".</summary>
    private bool paused;

    /// <summary>
    /// After a craft the next one waits until the server has done it: the server's slot update for the hand
    /// slot (holding the repaired chisel) says so. Crafting on without waiting works from a client inventory
    /// the server's late updates for the previous craft can roll back — the last fire clay, already used up on
    /// the server, shows up again, the client "crafts" with it, and on the server the chisel stays in the grid.
    /// </summary>
    private const long ConfirmTimeoutMs = 3000;

    /// <summary>The hand slot must stay empty (with the chisel in the grid or on the cursor) this long before it is taken back: server updates still on their way can't be acted on.</summary>
    private const long RecoverDelayMs = 1500;

    private bool awaitingConfirm;

    private int awaitSlotId = -1;

    private long craftSentMs;

    /// <summary>True while our own clicks run: their slot events are not the server's.</summary>
    private bool clicking;

    private InventoryBase watchedHotbar;

    private long handEmptySinceMs = -1;

    public ChiselRepair(ICoreClientAPI capi)
    {
        this.capi = capi;
    }

    private void WatchHotbar(InventoryBase hotbar)
    {
        if (hotbar == null || hotbar == watchedHotbar)
        {
            return;
        }
        if (watchedHotbar != null)
        {
            watchedHotbar.SlotModified -= OnHotbarSlotModified;
        }
        watchedHotbar = hotbar;
        watchedHotbar.SlotModified += OnHotbarSlotModified;
    }

    /// <summary>The hotbar lives as long as the world; without this every run's repair stayed subscribed to it.</summary>
    public void Unwatch()
    {
        if (watchedHotbar != null)
        {
            watchedHotbar.SlotModified -= OnHotbarSlotModified;
            watchedHotbar = null;
        }
    }

    private void OnHotbarSlotModified(int slotId)
    {
        if (clicking || !awaitingConfirm || slotId != awaitSlotId)
        {
            return;
        }
        if (watchedHotbar?[slotId]?.Itemstack?.Collectible is ItemChisel)
        {
            awaitingConfirm = false;
        }
    }

    /// <summary>
    /// Called every chisel tick, also while there is no chisel in hand: a repair craft the server didn't do
    /// the way the client did leaves the hand empty and the chisel in the crafting grid (or on the cursor) —
    /// it is put back into the hand slot. True when the chisel was taken back.
    /// </summary>
    public bool RecoverIfNeeded()
    {
        IClientPlayer player = capi.World.Player;
        ItemSlot hand = player?.InventoryManager?.ActiveHotbarSlot;
        if (!ModSettings.Instance.RepairChisel || hand == null || !hand.Empty || player.WorldData?.CurrentGameMode != EnumGameMode.Survival)
        {
            handEmptySinceMs = -1;
            return false;
        }
        long now = capi.ElapsedMilliseconds;
        if (handEmptySinceMs < 0)
        {
            handEmptySinceMs = now;
        }
        if (now - handEmptySinceMs < RecoverDelayMs || now - craftSentMs < RecoverDelayMs)
        {
            return false;
        }
        bool back = RecoverChisel(player, hand);
        if (back)
        {
            handEmptySinceMs = -1;
            awaitingConfirm = false;
        }
        return back;
    }

    /// <summary>True while "Don't let the chisel break" holds chiselling.</summary>
    public bool Paused => paused;

    /// <summary>A new run: forget earlier failures and warnings.</summary>
    public void Reset()
    {
        repairing = false;
        unrepairable.Clear();
        lastProblem = null;
        paused = false;
        awaitingConfirm = false;
        handEmptySinceMs = -1;
    }

    /// <summary>
    /// Called every chisel tick before any operation. True when the caller must skip the tick: a repair craft
    /// was made (the server handles it before the next chisel packet), or chiselling is paused because a worn
    /// chisel can't be repaired and "Don't let the chisel break" is on.
    /// </summary>
    public bool Tick(float opsPerSecond)
    {
        ModSettings settings = ModSettings.Instance;
        if (!settings.RepairChisel && !settings.RepairChiselProtect)
        {
            repairing = false;
            Resume();
            return false;
        }
        IClientPlayer player = capi.World.Player;
        if (player?.WorldData == null || player.WorldData.CurrentGameMode != EnumGameMode.Survival)
        {
            Resume();
            return false;   // creative tools don't wear out; guests can't craft
        }
        IPlayerInventoryManager im = player.InventoryManager;
        ItemSlot chiselSlot = im?.ActiveHotbarSlot;
        ItemStack chisel = chiselSlot?.Itemstack;
        if (chisel?.Collectible is not ItemChisel)
        {
            return false;   // no chisel in hand: the conveyor waits for it (RecoverIfNeeded takes it back)
        }
        if (awaitingConfirm)
        {
            if (capi.ElapsedMilliseconds - craftSentMs < ConfirmTimeoutMs)
            {
                return true;   // the server hasn't done the last craft yet
            }
            awaitingConfirm = false;
        }
        int max = chisel.Collectible.GetMaxDurability(chisel);
        if (max <= 0)
        {
            Resume();
            return false;
        }
        int remaining = chisel.Collectible.GetRemainingDurability(chisel);
        float ratio = remaining / (float)max;
        if (!settings.RepairChisel)
        {
            // Protection alone: stop just before the chisel breaks. The reserve covers the chisel packets
            // still on their way to the server (about a second of chiselling), at least 5 % of the chisel.
            repairing = false;
            int reserve = (int)System.Math.Max(max * ProtectReserve, opsPerSecond);
            if (remaining > reserve)
            {
                Resume();
                return false;
            }
            Report(Outcome.Worn, pausing: true);
            paused = true;
            return true;
        }
        if (!repairing)
        {
            if (ratio > StartAt)
            {
                Resume();
                return false;
            }
            repairing = true;
        }
        if (ratio >= StopAt)
        {
            repairing = false;
            Resume();
            return false;
        }
        string code = chisel.Collectible.Code?.ToString() ?? "";
        Outcome outcome = unrepairable.Contains(code) ? Outcome.Failed : CraftOnce(player, chiselSlot);
        if (outcome == Outcome.Crafted)
        {
            Resume();
            return true;
        }
        if (outcome == Outcome.Failed)
        {
            unrepairable.Add(code);
        }
        // Repair is not possible right now. Above 20 % (clay ran out half way, another chisel taken) the
        // chisel is still far from breaking: chiselling goes on and the repair waits for the next 20 %.
        if (ratio > StartAt || !settings.RepairChiselProtect)
        {
            repairing = false;
            Report(outcome, pausing: false);
            Resume(quiet: true);
            return false;
        }
        Report(outcome, pausing: true);
        paused = true;
        return true;   // stays "repairing": every tick tries again, chiselling resumes once a craft works
    }

    private void Resume(bool quiet = false)
    {
        if (paused && !quiet)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("Chisel is fine — chiselling continues.", "С зубилом всё в порядке — чизл продолжается."));
        }
        paused = false;
        if (!quiet)
        {
            lastProblem = null;
        }
    }

    /// <summary>Says once (until the problem changes or goes away) why the chisel isn't being repaired.</summary>
    private void Report(Outcome outcome, bool pausing)
    {
        if (lastProblem == outcome && paused == pausing)
        {
            return;
        }
        lastProblem = outcome;
        string what = outcome switch
        {
            Outcome.NoClay => Lang.L("No fire clay in the inventory", "Нет огнеупорной глины в инвентаре"),
            Outcome.Busy => Lang.L("The crafting grid or the cursor is not empty", "Сетка крафта или курсор не пустые"),
            Outcome.Worn => Lang.L("The chisel is almost worn out", "Зубило почти сломано"),
            _ => Lang.L("This chisel can't be repaired with fire clay (only iron, meteoric iron and steel ones can)", "Это зубило не чинится огнеупорной глиной (только железное, метеоритное и стальное)"),
        };
        string then = pausing
            ? Lang.L(" — chiselling paused so the chisel doesn't break. Fix it and chiselling goes on by itself.", " — чизл на паузе, чтобы зубило не сломалось. Исправьте, и чизл продолжится сам.")
            : Lang.L(" — chisel repair skipped.", " — починка зубила пропущена.");
        capi.ShowChatMessage("[Auto Chisel 2] " + what + then);
    }

    private enum Outcome { Crafted, NoClay, Busy, Failed, Worn }

    /// <summary>One placement in the grid: grid slot, chisel or clay, how many.</summary>
    private readonly struct Cell
    {
        public readonly int Slot;
        public readonly bool IsChisel;
        public readonly int Quantity;

        public Cell(int slot, bool isChisel, int quantity)
        {
            Slot = slot;
            IsChisel = isChisel;
            Quantity = quantity;
        }
    }

    private Outcome CraftOnce(IClientPlayer player, ItemSlot chiselSlot)
    {
        IPlayerInventoryManager im = player.InventoryManager;
        InventoryBase grid = im.GetOwnInventory("craftinggrid") as InventoryBase;
        InventoryBase hotbar = chiselSlot.Inventory;
        ItemSlot mouse = im.MouseItemSlot;
        if (grid == null || hotbar == null || mouse == null)
        {
            return Outcome.Failed;
        }
        if (!mouse.Empty)
        {
            return Outcome.Busy;
        }
        bool clayLeft = false;
        for (int i = 0; i < grid.Count; i++)
        {
            if (grid[i].Empty)
            {
                continue;
            }
            if (i < OutputSlot && grid[i].Itemstack.Collectible?.Code?.Path == ClayPath)
            {
                clayLeft = true;   // left over from an earlier craft: moved back below
                continue;
            }
            return Outcome.Busy;
        }
        if (clayLeft)
        {
            bool opened = !grid.HasOpened(player);
            if (opened)
            {
                Send(grid.Open(player));
            }
            for (int i = 0; i < OutputSlot; i++)
            {
                TransferAway(player, grid[i]);
            }
            if (opened)
            {
                Send(grid.Close(player));
            }
            for (int i = 0; i < OutputSlot; i++)
            {
                if (!grid[i].Empty)
                {
                    return Outcome.Busy;   // the inventory is full
                }
            }
        }
        List<ItemSlot> claySlots = FindClay(im, chiselSlot);
        if (claySlots.Count == 0)
        {
            return Outcome.NoClay;
        }
        ItemStack chisel = chiselSlot.Itemstack;
        List<Cell> cells = FindLayout(chisel, claySlots[0].Itemstack) ?? new List<Cell> { new Cell(0, true, 1), new Cell(1, false, 1) };
        int clayNeeded = 0;
        foreach (Cell c in cells)
        {
            if (!c.IsChisel)
            {
                clayNeeded += c.Quantity;
            }
        }
        int clayHave = 0;
        foreach (ItemSlot s in claySlots)
        {
            clayHave += s.StackSize;
        }
        if (clayHave < clayNeeded)
        {
            return Outcome.NoClay;
        }
        int chiselSlotId = hotbar.GetSlotId(chiselSlot);
        if (chiselSlotId < 0)
        {
            return Outcome.Failed;
        }
        int before = chisel.Collectible.GetRemainingDurability(chisel);

        WatchHotbar(hotbar);
        craftSentMs = capi.ElapsedMilliseconds;
        bool openedByUs = false;
        if (!grid.HasOpened(player))
        {
            Send(grid.Open(player));
            openedByUs = true;
        }
        Outcome result = Outcome.Failed;
        clicking = true;
        try
        {
            // chisel into its cell
            foreach (Cell c in cells)
            {
                if (c.IsChisel)
                {
                    Click(hotbar, chiselSlotId, EnumMouseButton.Left);   // pick up
                    Click(grid, c.Slot, EnumMouseButton.Left);           // put down
                }
            }
            // clay, one by one (right click puts down one item)
            foreach (Cell c in cells)
            {
                if (c.IsChisel)
                {
                    continue;
                }
                int left = c.Quantity;
                foreach (ItemSlot src in claySlots)
                {
                    if (left <= 0)
                    {
                        break;
                    }
                    if (src.Empty)
                    {
                        continue;
                    }
                    InventoryBase srcInv = src.Inventory;
                    int srcId = srcInv.GetSlotId(src);
                    Click(srcInv, srcId, EnumMouseButton.Left);          // pick up the stack
                    while (left > 0 && !mouse.Empty)
                    {
                        Click(grid, c.Slot, EnumMouseButton.Right);      // put down one
                        left--;
                    }
                    if (!mouse.Empty)
                    {
                        Click(srcInv, srcId, EnumMouseButton.Left);      // the rest back
                    }
                }
            }
            ItemStack output = grid[OutputSlot]?.Itemstack;
            if (output?.Collectible is ItemChisel && mouse.Empty && output.Collectible.GetRemainingDurability(output) > before)
            {
                Click(grid, OutputSlot, EnumMouseButton.Left);           // craft: the repaired chisel onto the cursor
                if (!mouse.Empty && chiselSlot.Empty)
                {
                    Click(hotbar, chiselSlotId, EnumMouseButton.Left);   // back into the hand
                    result = Outcome.Crafted;
                    capi.Logger.Notification($"[AutoChisel] chisel repaired: {before} -> {chiselSlot.Itemstack?.Collectible.GetRemainingDurability(chiselSlot.Itemstack)} of {chiselSlot.Itemstack?.Collectible.GetMaxDurability(chiselSlot.Itemstack)}");
                }
            }
        }
        finally
        {
            ReturnLeftovers(player, grid, hotbar, chiselSlotId, chiselSlot);
            if (openedByUs)
            {
                Send(grid.Close(player));
            }
            clicking = false;
        }
        if (result == Outcome.Crafted)
        {
            awaitingConfirm = true;
            awaitSlotId = chiselSlotId;
        }
        return result;
    }

    /// <summary>
    /// Whatever is still in the grid or on the cursor goes back: first the chisel into the hand slot, then the
    /// rest into the inventory. The order matters: fire clay moved away while the hand slot is empty can land
    /// in that very slot (when the clay stack it came from ran out, the empty hand slot is the first free one),
    /// and the chisel then has nowhere to go and stays in the grid.
    /// </summary>
    private void ReturnLeftovers(IClientPlayer player, InventoryBase grid, InventoryBase hotbar, int chiselSlotId, ItemSlot chiselSlot)
    {
        ItemSlot mouse = player.InventoryManager.MouseItemSlot;
        if (chiselSlot.Empty)
        {
            if (!mouse.Empty && mouse.Itemstack.Collectible is ItemChisel)
            {
                Click(hotbar, chiselSlotId, EnumMouseButton.Left);
            }
            else
            {
                int g = FindChiselInGrid(grid);
                if (g >= 0)
                {
                    if (!mouse.Empty)
                    {
                        ParkInGrid(grid, g, mouse);   // free the cursor without touching the inventory
                    }
                    if (mouse.Empty)
                    {
                        Click(grid, g, EnumMouseButton.Left);
                        Click(hotbar, chiselSlotId, EnumMouseButton.Left);
                    }
                }
            }
        }
        if (!mouse.Empty)
        {
            TransferAway(player, mouse);
        }
        for (int i = 0; i < OutputSlot; i++)
        {
            TransferAway(player, grid[i]);
        }
    }

    private static int FindChiselInGrid(InventoryBase grid)
    {
        for (int i = 0; i < OutputSlot; i++)
        {
            if (grid[i]?.Itemstack?.Collectible is ItemChisel)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>Puts the cursor stack into a grid cell (not <paramref name="skip"/>): one holding the same item with room, or an empty one.</summary>
    private void ParkInGrid(InventoryBase grid, int skip, ItemSlot mouse)
    {
        for (int pass = 0; pass < 2 && !mouse.Empty; pass++)
        {
            for (int i = 0; i < OutputSlot && !mouse.Empty; i++)
            {
                ItemSlot s = grid[i];
                if (i == skip)
                {
                    continue;
                }
                bool fits = pass == 0
                    ? !s.Empty && s.Itemstack.Equals(capi.World, mouse.Itemstack, GlobalConstants.IgnoredStackAttributes) && s.StackSize + mouse.StackSize <= s.Itemstack.Collectible.MaxStackSize
                    : s.Empty;
                if (fits)
                {
                    Click(grid, i, EnumMouseButton.Left);
                }
            }
        }
    }

    /// <summary>
    /// Safety net for a craft that went wrong (e.g. the server disagreed with the client): the hand slot is
    /// empty and the chisel sits in the crafting grid — put it back into the hand and move fire clay left in
    /// the grid back into the inventory.
    /// </summary>
    private bool RecoverChisel(IClientPlayer player, ItemSlot handSlot)
    {
        IPlayerInventoryManager im = player.InventoryManager;
        InventoryBase grid = im?.GetOwnInventory("craftinggrid") as InventoryBase;
        InventoryBase hotbar = handSlot?.Inventory;
        ItemSlot mouse = im?.MouseItemSlot;
        if (grid == null || hotbar == null || mouse == null || !handSlot.Empty)
        {
            return false;
        }
        int handId = hotbar.GetSlotId(handSlot);
        if (handId < 0)
        {
            return false;
        }
        if (mouse.Itemstack?.Collectible is ItemChisel)
        {
            Click(hotbar, handId, EnumMouseButton.Left);   // left on the cursor: straight into the hand
            capi.Logger.Notification("[AutoChisel] chisel taken back from the cursor into the hand");
            return handSlot.Itemstack?.Collectible is ItemChisel;
        }
        if (!mouse.Empty || FindChiselInGrid(grid) < 0)
        {
            return false;
        }
        bool openedByUs = false;
        if (!grid.HasOpened(player))
        {
            Send(grid.Open(player));
            openedByUs = true;
        }
        try
        {
            int g = FindChiselInGrid(grid);
            Click(grid, g, EnumMouseButton.Left);
            Click(hotbar, handId, EnumMouseButton.Left);
            if (!mouse.Empty)
            {
                TransferAway(player, mouse);
            }
            for (int i = 0; i < OutputSlot; i++)
            {
                if (grid[i]?.Itemstack?.Collectible?.Code?.Path == ClayPath)
                {
                    TransferAway(player, grid[i]);
                }
            }
        }
        finally
        {
            if (openedByUs)
            {
                Send(grid.Close(player));
            }
        }
        if (handSlot.Itemstack?.Collectible is ItemChisel)
        {
            capi.Logger.Notification("[AutoChisel] chisel taken back from the crafting grid into the hand");
            return true;
        }
        return false;
    }

    private void TransferAway(IClientPlayer player, ItemSlot slot)
    {
        if (slot.Empty)
        {
            return;
        }
        ItemStackMoveOperation op = new ItemStackMoveOperation(capi.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, slot.StackSize);
        op.ActingPlayer = player;
        object[] packets = player.InventoryManager.TryTransferAway(slot, ref op, onlyPlayerInventory: true);
        if (packets != null)
        {
            foreach (object p in packets)
            {
                Send(p);
            }
        }
    }

    private void Click(InventoryBase inv, int slotId, EnumMouseButton button)
    {
        ItemSlot mouse = capi.World.Player.InventoryManager.MouseItemSlot;
        int qty = !mouse.Empty ? mouse.StackSize : (inv[slotId]?.StackSize ?? 1);
        ItemStackMoveOperation op = new ItemStackMoveOperation(capi.World, button, (EnumModifierKey)0, EnumMergePriority.AutoMerge, qty);
        op.ActingPlayer = capi.World.Player;
        Send(inv.ActivateSlot(slotId, mouse, ref op));
    }

    private void Send(object packet)
    {
        if (packet is Packet_Client p)
        {
            capi.Network.SendPacketClient(p);
        }
    }

    /// <summary>Fire clay in the hotbar and backpack, hotbar first.</summary>
    private static List<ItemSlot> FindClay(IPlayerInventoryManager im, ItemSlot chiselSlot)
    {
        List<ItemSlot> list = new List<ItemSlot>();
        foreach (string name in new[] { "hotbar", "backpack" })
        {
            IInventory inv = im.GetOwnInventory(name);
            if (inv == null)
            {
                continue;
            }
            foreach (ItemSlot s in inv)
            {
                if (s != chiselSlot && !s.Empty && s.Itemstack.Collectible?.Code?.Path == ClayPath)
                {
                    list.Add(s);
                }
            }
        }
        return list;
    }

    /// <summary>
    /// The grid recipe that turns this chisel and fire clay into a chisel, laid out on the 3×3 grid; null when the
    /// client knows no such recipe (then the plain "chisel + one clay" layout is tried).
    /// </summary>
    private List<Cell> FindLayout(ItemStack chisel, ItemStack clay)
    {
        List<GridRecipe> recipes = capi.World.GridRecipes;
        if (recipes == null)
        {
            return null;
        }
        foreach (GridRecipe r in recipes)
        {
            CraftingRecipeIngredient[] ings = r?.ResolvedIngredients;
            if (ings == null || !r.Enabled)
            {
                continue;
            }
            // A wildcard output ("chisel-*") has no resolved stack: its code says it is a chisel.
            bool chiselOut = r.Output?.ResolvedItemStack?.Collectible is ItemChisel || (r.Output?.Code?.Path?.Contains("chisel") ?? false);
            if (!chiselOut)
            {
                continue;
            }
            List<Cell> cells = new List<Cell>();
            int chisels = 0, clays = 0;
            bool ok = true;
            int next = 0;
            for (int i = 0; i < ings.Length && ok; i++)
            {
                CraftingRecipeIngredient ing = ings[i];
                if (ing == null)
                {
                    continue;
                }
                int slot = r.Shapeless ? next++ : (i / r.Width) * 3 + (i % r.Width);
                if (ing.SatisfiesAsIngredient(chisel, checkStackSize: false) && !ing.IsTool)
                {
                    chisels++;
                    cells.Add(new Cell(slot, true, 1));
                }
                else if (ing.SatisfiesAsIngredient(clay, checkStackSize: false))
                {
                    clays++;
                    cells.Add(new Cell(slot, false, System.Math.Max(1, ing.Quantity)));
                }
                else
                {
                    ok = false;
                }
            }
            if (ok && chisels == 1 && clays > 0 && cells.Count <= 9)
            {
                return cells;
            }
        }
        return null;
    }
}
