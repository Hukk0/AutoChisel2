using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// What a chisel block looks like, voxel by voxel: which of the 16³ voxels are filled and with which material.
/// Compared voxel by voxel, not by the cuboid list: the same shape is often split into different cuboids
/// (the server rebuilds the list when a turned block is placed), and the order of materials doesn't matter.
/// </summary>
public readonly struct ChiselShape : IEquatable<ChiselShape>
{
    public readonly ulong A;

    public readonly ulong B;

    public ChiselShape(ulong a, ulong b)
    {
        A = a;
        B = b;
    }

    public bool Equals(ChiselShape o) => A == o.A && B == o.B;

    public override bool Equals(object obj) => obj is ChiselShape o && Equals(o);

    public override int GetHashCode() => (int)(A ^ (A >> 32) ^ B);
}

public static class ChiselSignature
{
    private sealed class Box
    {
        public bool Exact;

        public bool Ok;

        public ChiselShape[] Turned;
    }

    // Stacks are looked at every builder tick: their shape is worked out once per stack object.
    private static readonly ConditionalWeakTable<ItemStack, Box> stackCache = new ConditionalWeakTable<ItemStack, Box>();

    // Left out of the comparison while "Exact turn of materials" is off (log-ud and log-ns count as one then).
    private static readonly string[] OrientationGroups = new string[5] { "horizontalorientation", "side", "orientation", "rotation", "verticalorientation" };

    /// <summary>
    /// Hash of a material as the chisel phase compares it: the whole code with "Exact turn of materials" on, the code
    /// with its orientation left out with it off.
    /// Safe on any thread (reads the block's code only).
    /// </summary>
    public static ulong MaterialHash(Block b)
    {
        string key = ModSettings.Instance.ExactMaterialTurn ? b?.Code?.ToString() : CanonKey(b);
        return (key == null) ? 0 : CodeHash(key);
    }

    /// <summary>The material's code with its orientation parts as "*" (what <see cref="MaterialHash"/> hashes with the exact turn off).</summary>
    public static string CanonKey(Block b)
    {
        if (b?.Code == null)
        {
            return null;
        }
        if (b.Variant == null || b.Variant.Count == 0)
        {
            return b.Code.ToString();
        }
        System.Text.StringBuilder sb = new System.Text.StringBuilder(b.Code.Domain).Append(':').Append(b.Code.FirstCodePart());
        foreach (KeyValuePair<string, string> kv in b.Variant)
        {
            sb.Append('-').Append(Array.IndexOf(OrientationGroups, kv.Key) >= 0 ? "*" : kv.Value);
        }
        return sb.ToString();
    }

    /// <summary>Stable 64-bit hash of a material code (string.GetHashCode differs between runs).</summary>
    public static ulong CodeHash(string code)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in code)
        {
            h ^= c;
            h *= 1099511628211UL;
        }
        // Never 0: 0 stands for an empty voxel.
        return Mix(h) | 1UL;
    }

    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>
    /// Shape of a model position as the chisel phase wants it. hashByIndex: MaterialHash per palette index;
    /// 0 = no block for that colour, which the chisel phase leaves as the block's own material (baseHash, the
    /// block the builder would place). unusable: colours a chisel block can't hold (stairs…).
    /// False when a voxel has an unusable colour, or the position is empty. Safe on any thread.
    /// </summary>
    public static bool TryFromModel(VoxelBlockData d, ulong[] hashByIndex, bool[] unusable, ulong baseHash, out ChiselShape shape)
    {
        shape = default;
        if (d == null || d.VoxelCount == 0 || baseHash == 0)
        {
            return false;
        }
        ulong a = 14695981039346656037UL;
        ulong b = 0x84222325CBF29CE4UL;
        for (int x = 0; x < 16; x++)
        {
            for (int y = 0; y < 16; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    ulong v = 0;
                    if (d.Voxels[x, y, z])
                    {
                        byte m = d.MaterialIndex[x, y, z];
                        if (unusable[m])
                        {
                            return false;
                        }
                        v = hashByIndex[m];
                        if (v == 0)
                        {
                            v = baseHash;
                        }
                    }
                    Step(ref a, ref b, v);
                }
            }
        }
        shape = new ChiselShape(a, b);
        return true;
    }

    private static void Step(ref ulong a, ref ulong b, ulong v)
    {
        a = (a ^ v) * 1099511628211UL;
        b = Mix(b + v);
    }

    /// <summary>
    /// Shape of a chisel block item as it will stand once placed (the game places it unturned).
    /// False for other items, items with decor on them, and turned items whose materials look different
    /// when turned (logs…): the chisel phase reads the stored materials and would take them as wrong.
    /// </summary>
    public static bool TryFromStack(ICoreClientAPI capi, ItemStack stack, out ChiselShape shape)
    {
        bool ok = TryFromStackTurned(capi, stack, out ChiselShape[] turned);
        shape = ok ? turned[0] : default;
        return ok;
    }

    /// <summary>
    /// The item's shape unturned ([0]) and turned by 1, 2 and 3 quarter turns around Y ([1]..[3]): a block
    /// placed as it is and then turned with the chisel's rotate mode ends up as one of them.
    /// </summary>
    public static bool TryFromStackTurned(ICoreClientAPI capi, ItemStack stack, out ChiselShape[] turned)
    {
        turned = null;
        if (stack?.Block is not BlockMicroBlock || stack.StackSize <= 0 || stack.Attributes is not TreeAttribute)
        {
            return false;
        }
        bool exact = ModSettings.Instance.ExactMaterialTurn;
        if (stackCache.TryGetValue(stack, out Box box) && box.Exact == exact)
        {
            turned = box.Turned;
            return box.Ok;
        }
        box = new Box { Exact = exact };
        try
        {
            box.Ok = Compute(capi, (TreeAttribute)stack.Attributes, out box.Turned);
        }
        catch
        {
            box.Ok = false;
        }
        stackCache.AddOrUpdate(stack, box);
        turned = box.Turned;
        return box.Ok;
    }

    /// <summary>Shape of a chisel block standing in the world, as it looks now.</summary>
    public static bool TryFromBlockEntity(ICoreClientAPI capi, BlockEntityMicroBlock be, out ChiselShape shape)
    {
        shape = default;
        if (be == null)
        {
            return false;
        }
        try
        {
            TreeAttribute tree = new TreeAttribute();
            be.ToTreeAttributes(tree);
            if (!Compute(capi, tree, out ChiselShape[] t))
            {
                return false;
            }
            shape = t[0];
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Voxel index after one quarter turn around Y (the same turn the debug dump uses).</summary>
    private static int TurnIndex(int i)
    {
        int x = i >> 8;
        int y = (i >> 4) & 15;
        int z = i & 15;
        return ((15 - z) * 16 + y) * 16 + x;
    }

    private static bool Compute(ICoreClientAPI capi, TreeAttribute tree, out ChiselShape[] turned)
    {
        turned = null;
        if (tree["decorIds"] is IntArrayAttribute decor && decor.value != null)
        {
            foreach (int id in decor.value)
            {
                if (id != 0)
                {
                    return false;
                }
            }
        }
        Block[] mats = Materials(capi, tree);
        if (mats == null || mats.Length == 0)
        {
            return false;
        }
        int rot = ((((tree.GetInt("rotation") >> 10) & 0x3FF) - 360) % 360 + 360) % 360;
        ulong[] hash = new ulong[mats.Length];
        // Rotate mode turns the voxels and leaves the stored materials: a log lying "we" never becomes "ns" that way.
        bool looksTurned = false;
        for (int i = 0; i < mats.Length; i++)
        {
            Block m = mats[i];
            if (m?.Code == null || m.Id == 0)
            {
                return false;
            }
            AssetLocation quarter = m.GetRotatedBlockCode(90);
            looksTurned |= quarter != null && !quarter.Equals(m.Code);
            if (rot != 0)
            {
                AssetLocation turnedCode = m.GetRotatedBlockCode(rot);
                if (turnedCode != null && !turnedCode.Equals(m.Code))
                {
                    return false;
                }
            }
            hash[i] = MaterialHash(m);
        }
        uint[] cuboids = BlockEntityMicroBlock.GetVoxelCuboids(tree);
        if (cuboids == null || cuboids.Length == 0)
        {
            return false;
        }
        byte[] grid = new byte[4096];   // material index + 1, 0 = empty
        foreach (uint c in cuboids)
        {
            BlockEntityMicroBlock.FromUint(c, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1, out int material);
            if (material >= mats.Length)
            {
                return false;
            }
            for (int x = x0; x < x1 && x < 16; x++)
            {
                for (int y = y0; y < y1 && y < 16; y++)
                {
                    for (int z = z0; z < z1 && z < 16; z++)
                    {
                        grid[(x * 16 + y) * 16 + z] = (byte)(material + 1);
                    }
                }
            }
        }
        turned = new ChiselShape[4];
        for (int q = 0; q < 4; q++)
        {
            if (q > 0 && looksTurned)
            {
                turned[q] = turned[0];
                continue;
            }
            if (q > 0)
            {
                byte[] next = new byte[4096];
                for (int i = 0; i < 4096; i++)
                {
                    next[TurnIndex(i)] = grid[i];
                }
                grid = next;
            }
            ulong a = 14695981039346656037UL;
            ulong b = 0x84222325CBF29CE4UL;
            bool any = false;
            for (int i = 0; i < 4096; i++)
            {
                ulong v = 0;
                if (grid[i] != 0)
                {
                    v = hash[grid[i] - 1];
                    any = true;
                }
                Step(ref a, ref b, v);
            }
            if (!any)
            {
                turned = null;
                return false;
            }
            turned[q] = new ChiselShape(a, b);
        }
        return true;
    }

    /// <summary>The item's materials as blocks: ids from the world it came from, or codes.</summary>
    private static Block[] Materials(ICoreClientAPI capi, TreeAttribute tree)
    {
        if (tree["materials"] is IntArrayAttribute ints && ints.value != null)
        {
            Block[] r = new Block[ints.value.Length];
            for (int i = 0; i < r.Length; i++)
            {
                r[i] = capi.World.GetBlock(ints.value[i]);
            }
            return r;
        }
        string[] codes = (tree["materials"] as StringArrayAttribute)?.value ?? (tree["materialCodes"] as StringArrayAttribute)?.value;
        if (codes == null)
        {
            return null;
        }
        Block[] res = new Block[codes.Length];
        for (int i = 0; i < codes.Length; i++)
        {
            if (string.IsNullOrEmpty(codes[i]))
            {
                continue;
            }
            Block b = capi.World.GetBlock(new AssetLocation(codes[i]));
            if (b == null || b.Id == 0)
            {
                b = capi.World.GetBlock(new AssetLocation(codes[i] + "-free"));
            }
            res[i] = b;
        }
        return res;
    }
}
