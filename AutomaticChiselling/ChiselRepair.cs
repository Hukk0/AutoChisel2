using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// Repairs the chisel in hand during chiselling (setting "Repair the chisel with fire clay"): at
/// <see cref="ModSettings.RepairStartPercent"/> durability the chisel and fire clay are put into the player's
/// crafting grid, the result is taken out and put back into the same hotbar slot — exactly the clicks a player
/// makes — until the chisel is back at <see cref="ModSettings.RepairStopPercent"/>.
/// Every step goes through the inventories' own click handling, so the server sees ordinary slot clicks.
/// Why it repairs: the vanilla "claycovering" recipe (iron/meteoric iron/steel tool + fire clay) has
/// AverageDurability on, and CollectibleObject.OnCreatedByCrafting averages the durability over the grid CELLS,
/// a cell without durability counting as 0.125 of a full tool. The recipe is shapeless and takes one clay, but
/// it matches with clay in all eight other cells too: all eight count, one is used up. So one clay gives
/// new = (old + 1) / 2, half of the wear, instead of 1/9 with a single cell: 20 % → 80 % is 2 clay, not 12.
/// With averageDurability set to false in that recipe fire clay repairs nothing (Outcome.NoGain).
/// </summary>
public sealed class ChiselRepair
{
    /// <summary>A chisel that can't be repaired pauses chiselling ("Don't let the chisel break") at this share, or at the start of the repair when that is lower.</summary>
    public const float PauseAt = 0.20f;

    /// <summary>"Don't let the chisel break" without repair: chiselling stops at this share of durability.</summary>
    public const float ProtectReserve = 0.05f;

    /// <summary>This close to the wanted durability is there: rounding down and the last strokes on their way must not cost one more clay.</summary>
    private const float Tolerance = 0.03f;

    private const string ClayPath = "clay-fire";

    private const int OutputSlot = 9;

    /// <summary>Cells for clay beside the chisel.</summary>
    private const int MaxClayCells = 8;

    private readonly ICoreClientAPI capi;

    /// <summary>Started at the lower limit: keeps repairing (one craft at a time, each after the server did the last) until the upper one.</summary>
    private bool repairing;

    /// <summary>
    /// Chisel types (item codes) the clay craft proved not to repair this run, and why: not tried again. Only what
    /// the recipe itself says; a craft that something disturbed is tried again.
    /// </summary>
    private readonly Dictionary<string, Outcome> unrepairable = new Dictionary<string, Outcome>();

    /// <summary>After an attempt that didn't work the next one waits this long.</summary>
    private const long RetryDelayMs = 1000;

    private long retryAtMs;

    private Outcome lastFailure;

    /// <summary>Crafts in a row that something else in the inventory got in the way of; said in chat from the third on.</summary>
    private int disturbed;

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

    /// <summary>
    /// The server sends its slots in several packets, the hand slot first, and can do one craft's clicks in two
    /// of its ticks: the next click waits until nothing came for this long.
    /// </summary>
    private const long SettleMs = 200;

    /// <summary>The hand slot came back from the server with the repaired chisel.</summary>
    private bool confirmed;

    private int durabilityBefore;

    private long lastServerUpdateMs;

    /// <summary>The hand slot must stay empty (with the chisel in the grid or on the cursor) this long before it is taken back: server updates still on their way can't be acted on.</summary>
    private const long RecoverDelayMs = 1500;

    private bool awaitingConfirm;

    private int awaitSlotId = -1;

    private long craftSentMs;

    /// <summary>True while our own clicks run: their slot events are not the server's.</summary>
    private bool clicking;

    private InventoryBase watchedHotbar;

    private readonly List<InventoryBase> watchedOthers = new List<InventoryBase>();

    private long handEmptySinceMs = -1;

    public ChiselRepair(ICoreClientAPI capi)
    {
        this.capi = capi;
    }

    private void Watch(IPlayerInventoryManager im, InventoryBase hotbar)
    {
        if (hotbar == null || hotbar == watchedHotbar)
        {
            return;
        }
        Unwatch();
        watchedHotbar = hotbar;
        watchedHotbar.SlotModified += OnHotbarSlotModified;
        foreach (string name in new[] { "backpack", "mouse", "craftinggrid" })
        {
            if (im.GetOwnInventory(name) is InventoryBase inv)
            {
                inv.SlotModified += OnOtherSlotModified;
                watchedOthers.Add(inv);
            }
        }
    }

    /// <summary>The inventories live as long as the world; without this every run's repair stayed subscribed to them.</summary>
    public void Unwatch()
    {
        if (watchedHotbar != null)
        {
            watchedHotbar.SlotModified -= OnHotbarSlotModified;
            watchedHotbar = null;
        }
        foreach (InventoryBase inv in watchedOthers)
        {
            inv.SlotModified -= OnOtherSlotModified;
        }
        watchedOthers.Clear();
    }

    private void OnOtherSlotModified(int slotId)
    {
        if (!clicking)
        {
            lastServerUpdateMs = capi.ElapsedMilliseconds;
        }
    }

    private void OnHotbarSlotModified(int slotId)
    {
        if (clicking)
        {
            return;
        }
        lastServerUpdateMs = capi.ElapsedMilliseconds;
        // Strokes sent before the craft bring the worn chisel once more: only the repaired one counts.
        ItemStack hand = (awaitingConfirm && slotId == awaitSlotId) ? watchedHotbar?[slotId]?.Itemstack : null;
        if (hand?.Collectible is ItemChisel && hand.Collectible.GetRemainingDurability(hand) > durabilityBefore)
        {
            confirmed = true;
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
        retryAtMs = 0;
        disturbed = 0;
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
        long now = capi.ElapsedMilliseconds;
        if (awaitingConfirm)
        {
            if (now - craftSentMs < ConfirmTimeoutMs && (!confirmed || now - lastServerUpdateMs < SettleMs))
            {
                return true;   // the server hasn't done the last craft yet
            }
            awaitingConfirm = false;
            if (confirmed || chisel.Collectible.GetRemainingDurability(chisel) > durabilityBefore)
            {
                disturbed = 0;
            }
            else
            {
                Failed(Outcome.Disturbed);   // the server took the craft back
            }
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
        // The server takes one durability for every third stroke, and the client hears of it later: at high speeds
        // the strokes on their way could break a chisel whose repair starts very late.
        float onTheWay = System.Math.Min(0.5f, opsPerSecond / 3f * (capi.IsSinglePlayer ? 0.2f : 0.6f) / max);
        float start = System.Math.Max(settings.RepairStartPercent / 100f, onTheWay);
        float pauseAt = System.Math.Max(System.Math.Min(settings.RepairStartPercent / 100f, PauseAt), onTheWay);
        float stop = System.Math.Max(settings.RepairStopPercent / 100f, start + ModSettings.RepairMinGapPercent / 100f);
        if (!repairing)
        {
            if (ratio > start)
            {
                Resume();
                return false;
            }
            repairing = true;
        }
        if (ratio >= stop - Tolerance)
        {
            repairing = false;
            Resume();
            return false;
        }
        string code = chisel.Collectible.Code?.ToString() ?? "";
        if (!unrepairable.TryGetValue(code, out Outcome outcome))
        {
            outcome = (now < retryAtMs) ? lastFailure : CraftOnce(player, chiselSlot);
        }
        if (outcome == Outcome.Crafted)
        {
            Resume();
            return true;
        }
        if (outcome is Outcome.Failed or Outcome.NoGain)
        {
            unrepairable[code] = outcome;
        }
        else if (now >= retryAtMs)
        {
            Failed(outcome);
        }
        // Repair is not possible right now. Above the limit (clay ran out half way, another chisel taken, an early
        // start of the repair) the chisel is still far from breaking: chiselling goes on.
        bool tellIt = outcome != Outcome.Disturbed || disturbed >= 3;
        if (ratio > pauseAt || !settings.RepairChiselProtect)
        {
            repairing = false;
            if (tellIt)
            {
                Report(outcome, pausing: false);
            }
            Resume(quiet: true);
            return false;
        }
        if (tellIt)
        {
            Report(outcome, pausing: true);
            paused = true;
        }
        return true;   // stays "repairing": tried again every second, chiselling resumes once a craft works
    }

    private void Failed(Outcome outcome)
    {
        lastFailure = outcome;
        retryAtMs = capi.ElapsedMilliseconds + RetryDelayMs;
        disturbed = (outcome == Outcome.Disturbed) ? disturbed + 1 : 0;
    }

    /// <summary>Fire clay one repair takes with enough clay to fill the grid; for the note in the settings.</summary>
    public static int ClayFor(int startPercent, int stopPercent)
    {
        float ratio = startPercent / 100f;
        int clay = 0;
        while (ratio < stopPercent / 100f - Tolerance && clay < 20)
        {
            ratio = (ratio + MaxClayCells * 0.125f) / (1f + MaxClayCells * 0.125f);
            clay++;
        }
        return clay;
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
            Outcome.NoGain => Lang.L("On this server fire clay does not repair chisels", "На этом сервере огнеупорная глина не чинит зубило"),
            Outcome.Disturbed => Lang.L("The items moved in the inventory during the repair (another inventory mod?), it is tried again", "Во время починки предметы в инвентаре сдвинулись (другой мод на инвентарь?), мод пробует снова"),
            _ => Lang.L("This chisel can't be repaired with fire clay (only iron, meteoric iron and steel ones can)", "Это зубило не чинится огнеупорной глиной (только железное, метеоритное и стальное)"),
        };
        string then = pausing
            ? Lang.L(" — chiselling paused so the chisel doesn't break. Fix it and chiselling goes on by itself.", " — чизл на паузе, чтобы зубило не сломалось. Исправьте, и чизл продолжится сам.")
            : Lang.L(" — chisel repair skipped.", " — починка зубила пропущена.");
        capi.ShowChatMessage("[Auto Chisel 2] " + what + then);
    }

    /// <summary>Failed: no recipe takes this chisel. NoGain: it does, but the chisel comes out as worn as before. Disturbed: the inventory didn't do what the clicks ask for.</summary>
    private enum Outcome { Crafted, NoClay, Busy, Failed, NoGain, Disturbed, Worn }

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
        int clayHave = 0;
        foreach (ItemSlot s in claySlots)
        {
            clayHave += s.StackSize;
        }
        List<Cell> cells = FindLayout(player, chisel, claySlots[0].Itemstack, clayHave, out Outcome why);
        if (cells == null)
        {
            return why;
        }
        int chiselSlotId = hotbar.GetSlotId(chiselSlot);
        if (chiselSlotId < 0)
        {
            return Outcome.Failed;
        }
        int before = chisel.Collectible.GetRemainingDurability(chisel);

        Watch(im, hotbar);
        craftSentMs = capi.ElapsedMilliseconds;
        bool openedByUs = false;
        if (!grid.HasOpened(player))
        {
            Send(grid.Open(player));
            openedByUs = true;
        }
        Outcome result = Outcome.Disturbed;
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
            PutClay(player, grid, cells, claySlots);
            ItemStack output = grid[OutputSlot]?.Itemstack;
            if (mouse.Empty && Laid(grid, cells))
            {
                if (output?.Collectible is not ItemChisel)
                {
                    result = Outcome.Failed;
                }
                else if (output.Collectible.GetRemainingDurability(output) <= before)
                {
                    result = Outcome.NoGain;
                }
                else
                {
                    Click(grid, OutputSlot, EnumMouseButton.Left);           // craft: the repaired chisel onto the cursor
                    if (mouse.Itemstack?.Collectible is ItemChisel)
                    {
                        // Back into the hand. Something another mod put there meanwhile comes onto the cursor and goes away below.
                        Click(hotbar, chiselSlotId, EnumMouseButton.Left);
                    }
                    ItemStack hand = chiselSlot.Itemstack;
                    if (hand?.Collectible is ItemChisel && hand.Collectible.GetRemainingDurability(hand) > before)
                    {
                        result = Outcome.Crafted;
                        capi.Logger.Notification($"[AutoChisel] chisel repaired: {before} -> {hand.Collectible.GetRemainingDurability(hand)} of {hand.Collectible.GetMaxDurability(hand)}");
                    }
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
            confirmed = false;
            durabilityBefore = before;
            awaitSlotId = chiselSlotId;
        }
        return result;
    }

    /// <summary>
    /// Clay into its cells. A right click takes half of a stack, so the slot it comes from is not empty meanwhile:
    /// inventory mods refill an emptied slot at once, and the rest of the stack then has nowhere to go back to.
    /// </summary>
    private void PutClay(IClientPlayer player, InventoryBase grid, List<Cell> cells, List<ItemSlot> claySlots)
    {
        ItemSlot mouse = player.InventoryManager.MouseItemSlot;
        Queue<int> todo = new Queue<int>();
        foreach (Cell c in cells)
        {
            for (int n = 0; n < c.Quantity && !c.IsChisel; n++)
            {
                todo.Enqueue(c.Slot);
            }
        }
        foreach (ItemSlot src in claySlots)
        {
            InventoryBase inv = src.Inventory;
            int id = inv.GetSlotId(src);
            while (todo.Count > 0 && mouse.Empty && src.Itemstack?.Collectible?.Code?.Path == ClayPath)
            {
                Click(inv, id, EnumMouseButton.Right);              // half of the stack onto the cursor
                if (mouse.Empty)
                {
                    break;                                          // a locked slot
                }
                while (todo.Count > 0 && !mouse.Empty)
                {
                    Click(grid, todo.Dequeue(), EnumMouseButton.Right);   // put down one
                }
                if (!mouse.Empty)
                {
                    Click(inv, id, EnumMouseButton.Left);           // the rest back
                }
                if (!mouse.Empty)
                {
                    TransferAway(player, mouse);                    // no room there any more: anywhere
                }
            }
        }
    }

    /// <summary>The grid holds exactly what was to be put there.</summary>
    private static bool Laid(InventoryBase grid, List<Cell> cells)
    {
        foreach (Cell c in cells)
        {
            ItemStack s = grid[c.Slot]?.Itemstack;
            if (s == null || s.StackSize != c.Quantity || (c.IsChisel ? s.Collectible is not ItemChisel : s.Collectible.Code?.Path != ClayPath))
            {
                return false;
            }
        }
        return true;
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
        if (chiselSlot.Itemstack?.Collectible is not ItemChisel)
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
    /// The grid recipe that turns this chisel and fire clay into a less worn chisel, laid out on the 3×3 grid with
    /// as many clay cells as repair best. Tried on copies first: nothing in the inventory moves for a chisel or a
    /// game version it doesn't work with. Null with the reason when there is none.
    /// </summary>
    private List<Cell> FindLayout(IClientPlayer player, ItemStack chisel, ItemStack clay, int clayHave, out Outcome why)
    {
        why = Outcome.Failed;
        List<GridRecipe> recipes = capi.World.GridRecipes;
        if (recipes == null || recipes.Count == 0)
        {
            // The client doesn't know the recipes: laid out and seen what comes out.
            return ClayAround(0, System.Math.Min(MaxClayCells, clayHave));
        }
        int before = chisel.Collectible.GetRemainingDurability(chisel);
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
            if (!ok || chisels != 1 || clays == 0 || cells.Count > 9)
            {
                continue;
            }
            int needed = 0;
            foreach (Cell c in cells)
            {
                needed += c.IsChisel ? 0 : c.Quantity;
            }
            if (clayHave < needed)
            {
                why = Outcome.NoClay;
                continue;
            }
            // Every cell with clay counts, whatever the recipe uses up: as many as there is clay for.
            List<Cell> best = null;
            int bestAfter = before;
            void Consider(List<Cell> layout)
            {
                int after = Try(player, r, layout, chisel, clay);
                if (after > bestAfter)
                {
                    best = layout;
                    bestAfter = after;
                }
            }
            Consider(cells);
            if (r.Shapeless)
            {
                for (int n = System.Math.Min(MaxClayCells, clayHave); n >= needed && n > 0; n--)
                {
                    int was = bestAfter;
                    Consider(ClayAround(0, n));
                    if (bestAfter > was)
                    {
                        break;   // fewer cells repair less
                    }
                }
            }
            if (best != null)
            {
                return best;
            }
            why = Outcome.NoGain;
        }
        return null;
    }

    private static List<Cell> ClayAround(int chiselSlot, int clayCells)
    {
        List<Cell> cells = new List<Cell> { new Cell(chiselSlot, true, 1) };
        for (int i = 0; i < OutputSlot && cells.Count <= clayCells; i++)
        {
            if (i != chiselSlot)
            {
                cells.Add(new Cell(i, false, 1));
            }
        }
        return cells;
    }

    /// <summary>The chisel's durability after this craft, worked out by the recipe itself on copies; -1 = it doesn't match.</summary>
    private int Try(IClientPlayer player, GridRecipe recipe, List<Cell> cells, ItemStack chisel, ItemStack clay)
    {
        ItemSlot[] slots = new ItemSlot[OutputSlot];
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = new DummySlot();
        }
        foreach (Cell c in cells)
        {
            ItemStack s = (c.IsChisel ? chisel : clay).Clone();
            s.StackSize = c.Quantity;
            slots[c.Slot].Itemstack = s;
        }
        try
        {
            if (!recipe.Matches(player, capi.World, slots, 3))
            {
                return -1;
            }
            DummySlot output = new DummySlot();
            recipe.GenerateOutputStack(slots, output);
            ItemStack made = output.Itemstack;
            return (made?.Collectible is ItemChisel) ? made.Collectible.GetRemainingDurability(made) : -1;
        }
        catch (System.Exception e)
        {
            capi.Logger.Warning("[AutoChisel] chisel repair: recipe " + recipe.Name + " can't be tried: " + e.Message);
            return -1;
        }
    }
}
