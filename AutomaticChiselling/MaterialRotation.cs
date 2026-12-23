using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

/// <summary>
/// Turning a model a quarter turn also turns the grain of its axis blocks: planks and logs "-ns" become
/// "-we" and the other way round (about X or Z, "-ud" swaps with the horizontal one). Without this an
/// imported schematic placed turned has its boards running across. About the vertical axis every block turns the way
/// the game itself turns it (WorldEdit does the same): fences, gates, panes, lamps, roof ridges…
/// </summary>
public static class MaterialRotation
{
    public static MaterialMapping Apply(ICoreClientAPI capi, MaterialMapping mapping, VoxelsStorage storage)
    {
        if (capi == null || mapping == null || storage == null)
        {
            return mapping;
        }
        bool rx = storage.GetRotationX() / 90 % 2 == 1;
        int quarters = storage.GetEffectiveRotationY() / 90 % 4;
        bool ry = quarters % 2 == 1;
        bool rz = storage.GetRotationZ() / 90 % 2 == 1;
        if (!rx && quarters == 0 && !rz)
        {
            return mapping;
        }
        MaterialMapping result = null;
        foreach (KeyValuePair<byte, string> kv in mapping.Assignments)
        {
            string turned = (rx || rz) ? Turn(capi, kv.Value, rx, ry, rz) : TurnAboutY(capi, kv.Value, quarters);
            if (turned == kv.Value)
            {
                continue;
            }
            result ??= mapping.Clone();
            result.Assignments[kv.Key] = turned;
        }
        return result ?? mapping;
    }

    /// <summary>
    /// The block turned by quarters of the model. The game knows best how its blocks (and those of other mods) are
    /// named: "n", "ew", "north"… Our own reading of the name is left for the blocks the game doesn't turn (grown logs,
    /// palisade stakes) and those it turns wrongly (chute elbows: half a turn leaves them as they were).
    /// </summary>
    internal static string TurnAboutY(ICoreClientAPI capi, string code, int quarters)
    {
        if (string.IsNullOrEmpty(code) || quarters % 4 == 0)
        {
            return code;
        }
        string own = TurnFacing(capi, Turn(capi, code, rx: false, ry: quarters % 2 == 1, rz: false), quarters);
        Block block = capi.World.GetBlock(new AssetLocation(code));
        if (block == null || block.Id == 0)
        {
            return own;
        }
        try
        {
            Block one = GameTurn(capi, block, 1);
            Block two = GameTurn(capi, block, 2);
            Block three = GameTurn(capi, block, 3);
            if (one == null || two == null || three == null || (one == block && two == block && three == block))
            {
                return own;
            }
            // Two quarter turns have to give the same as the half turn.
            if (own != code && GameTurn(capi, one, 1) != two)
            {
                return own;
            }
            Block turned = quarters == 1 ? one : quarters == 2 ? two : three;
            foreach (KeyValuePair<string, string> v in block.Variant)
            {
                // A lamp standing on the floor stays there (the game would hang some of them on a wall).
                if ((v.Value == "up" || v.Value == "down") && turned.Variant[v.Key] != v.Value)
                {
                    return own;
                }
            }
            return turned.Code.ToString();
        }
        catch
        {
            return own;   // a block that can't be asked (another mod's, or one that expects more in its name)
        }
    }

    /// <summary>The game counts the angle the other way round. Null when it names a block that doesn't exist.</summary>
    private static Block GameTurn(ICoreClientAPI capi, Block block, int quarters)
    {
        AssetLocation code = block.GetRotatedBlockCode((360 - quarters * 90) % 360);
        Block turned = code == null ? block : capi.World.GetBlock(code);
        return (turned == null || turned.Id == 0) ? null : turned;
    }

    private static readonly string[] FacingKeys = new string[5] { "horizontalorientation", "side", "facing", "orientation", "rot" };

    /// <summary>The sides in the order a quarter turn of the model moves them: east goes to north, north to west…</summary>
    private static readonly string[] TurnOrder = new string[4] { "north", "west", "south", "east" };

    private static string TurnFacing(ICoreClientAPI capi, string code, int quarters)
    {
        if (string.IsNullOrEmpty(code))
        {
            return code;
        }
        Block b = capi.World.GetBlock(new AssetLocation(code));
        if (b?.Variant == null || b.Id == 0)
        {
            return code;
        }
        foreach (string key in FacingKeys)
        {
            if (!b.Variant.TryGetValue(key, out string side))
            {
                continue;
            }
            int i = Array.IndexOf(TurnOrder, side);
            if (i < 0)
            {
                return code;
            }
            AssetLocation next = b.CodeWithVariant(key, TurnOrder[(i + quarters) % 4]);
            Block nb = capi.World.GetBlock(next);
            return (nb != null && nb.Id != 0) ? next.ToString() : code;
        }
        return code;
    }

    private static string Turn(ICoreClientAPI capi, string code, bool rx, bool ry, bool rz)
    {
        if (string.IsNullOrEmpty(code))
        {
            return code;
        }
        int dash = code.LastIndexOf('-');
        if (dash < 0)
        {
            return code;
        }
        string axis = code.Substring(dash + 1);
        char a;
        switch (axis)
        {
            case "we":
                a = 'x';
                break;
            case "ud":
                a = 'y';
                break;
            case "ns":
                a = 'z';
                break;
            default:
                return code;
        }
        if (rx)
        {
            a = (a == 'y') ? 'z' : (a == 'z') ? 'y' : a;
        }
        if (ry)
        {
            a = (a == 'x') ? 'z' : (a == 'z') ? 'x' : a;
        }
        if (rz)
        {
            a = (a == 'x') ? 'y' : (a == 'y') ? 'x' : a;
        }
        string next = (a == 'x') ? "we" : (a == 'y') ? "ud" : "ns";
        if (next == axis)
        {
            return code;
        }
        string candidate = code.Substring(0, dash + 1) + next;
        // Only blocks that really come in the three axis variants (planks, logs), nothing that merely ends alike.
        Block b = capi.World.GetBlock(new AssetLocation(candidate));
        Block original = capi.World.GetBlock(new AssetLocation(code));
        if (b == null || b.Id == 0 || original == null || original.Id == 0)
        {
            return code;
        }
        return candidate;
    }
}
