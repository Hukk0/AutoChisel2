using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// Makes loose rock (see <see cref="FloatingSupport"/>) a chisel block with the chisel's interaction, the way
/// the player would, one packet per block, outside the chisel speed limit. The conversion wakes no neighbour, so the
/// order does not matter. The chisel is in hand after every call. Shared by the builder (before it places a
/// chisel block next to loose rock) and the chisel phase (before its first break or stroke).
/// </summary>
internal sealed class RockGuard
{
    public enum State
    {
        /// <summary>Nothing (more) to do.</summary>
        Done,
        /// <summary>Working; call again next tick.</summary>
        Busy,
        /// <summary>The next position is out of reach.</summary>
        OutOfReach,
        /// <summary>Waiting for the player: no chisel in the hotbar, or no hammer (see <see cref="Missing"/>).</summary>
        Stalled
    }

    /// <summary>The HUD warning for a stalled guard (null = none). Shown by the mod for the builder and the chisel phase.</summary>
    public static event Action<string> MissingChanged;

    private static string lastMissing;

    /// <summary>
    /// Conversions don't count against the chisel or placing speed (the mod never counted the conversion before a
    /// block's first stroke either): all of them go out at once.
    /// </summary>
    public const float PerTick = float.MaxValue;

    private readonly ICoreClientAPI capi;

    private List<BlockPos> todo = new List<BlockPos>();

    private int index;

    /// <summary>Every position a conversion was sent for since <see cref="Load"/>.</summary>
    public readonly List<BlockPos> ConvertedSent = new List<BlockPos>();

    public string Missing { get; private set; }

    public bool Active => index < todo.Count;

    public RockGuard(ICoreClientAPI capi)
    {
        this.capi = capi;
    }

    public void Load(List<BlockPos> toConvert)
    {
        todo = toConvert ?? new List<BlockPos>();
        index = 0;
        ConvertedSent.Clear();
        SetMissing(null);
    }

    public void Clear()
    {
        Load(null);
    }

    private bool IsCreative => capi.World.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;

    /// <summary>Sends the next conversions; <paramref name="budget"/> is the packets that may go out now (one per block).</summary>
    public State Tick(ref float budget)
    {
        IBlockAccessor ba = capi.World.BlockAccessor;
        while (index < todo.Count)
        {
            BlockPos pos = todo[index];
            Block cur = ba.GetBlock(pos);
            if (!FloatingSupport.BreaksIfFloating(cur))
            {
                index++;   // already a chisel block, or gone
                continue;
            }
            if (budget < 1f)
            {
                return State.Busy;
            }
            if (!InReach(pos))
            {
                return State.OutOfReach;
            }
            if (!ChiselReady(out string why))
            {
                SetMissing(why);
                return State.Stalled;
            }
            SetMissing(null);
            (capi.World as ClientMain)?.SendHandInteraction(2, new BlockSelection(pos, BlockFacing.NORTH, cur), null, EnumHandInteract.HeldItemInteract, EnumHandInteractNw.StartHeldItemUse, firstEvent: true);
            ConvertedSent.Add(pos.Copy());
            budget -= 1f;
            index++;
        }
        SetMissing(null);
        return State.Done;
    }

    private void SetMissing(string text)
    {
        Missing = text;
        if (lastMissing != text)
        {
            lastMissing = text;
            MissingChanged?.Invoke(text);
        }
    }

    /// <summary>Clears the HUD warning (run stopped or finished).</summary>
    public static void ClearWarning()
    {
        if (lastMissing != null)
        {
            lastMissing = null;
            MissingChanged?.Invoke(null);
        }
    }

    /// <summary>The server's range check for the hand interaction that turns the block into a chisel block.</summary>
    private bool InReach(BlockPos pos)
    {
        return ServerReach.InReach(capi, pos, ServerReach.InteractSlack);
    }

    /// <summary>A chisel from the hotbar in hand, and in survival a hammer in the left hand.</summary>
    private bool ChiselReady(out string why)
    {
        why = null;
        IPlayerInventoryManager inv = capi.World.Player.InventoryManager;
        IInventory hotbar = inv?.GetOwnInventory("hotbar");
        int slot = -1;
        if (hotbar != null)
        {
            int active = inv.ActiveHotbarSlotNumber;
            if (active >= 0 && active < hotbar.Count && hotbar[active]?.Itemstack?.Collectible is ItemChisel)
            {
                slot = active;
            }
            for (int i = 0; i < Math.Min(hotbar.Count, 10) && slot < 0; i++)
            {
                if (hotbar[i]?.Itemstack?.Collectible is ItemChisel)
                {
                    slot = i;
                }
            }
        }
        if (slot < 0)
        {
            why = Lang.L("Put a chisel into the hotbar", "Положите зубило в хотбар");
            return false;
        }
        if (!IsCreative && capi.World.Player?.Entity?.LeftHandItemSlot?.Itemstack?.Collectible?.Tool != EnumTool.Hammer)
        {
            why = Lang.L("Take a hammer into the left hand", "Возьмите молот в левую руку");
            return false;
        }
        if (inv.ActiveHotbarSlotNumber != slot)
        {
            inv.ActiveHotbarSlotNumber = slot;
        }
        return true;
    }
}
