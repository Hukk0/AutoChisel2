using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

/// <summary>
/// Turning a model a quarter turn also turns the grain of its axis blocks: planks and logs "-ns" become
/// "-we" and the other way round (about X or Z, "-ud" swaps with the horizontal one). Without this an
/// imported schematic placed turned has its boards running across.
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
        bool ry = storage.GetRotationY() / 90 % 2 == 1;
        bool rz = storage.GetRotationZ() / 90 % 2 == 1;
        if (!rx && !ry && !rz)
        {
            return mapping;
        }
        MaterialMapping result = null;
        foreach (KeyValuePair<byte, string> kv in mapping.Assignments)
        {
            string turned = Turn(capi, kv.Value, rx, ry, rz);
            if (turned == kv.Value)
            {
                continue;
            }
            result ??= mapping.Clone();
            result.Assignments[kv.Key] = turned;
        }
        return result ?? mapping;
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
