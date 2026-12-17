using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// Turns a build plan into what the projection draws: whole blocks, or — in chisel-form mode — the model's
/// voxel shape at every position with its materials (after replacement), like Schematica's "chisel form".
/// </summary>
public static class ProjectionPlanner
{
    /// <summary>
    /// Items for <paramref name="plan"/>; shapes are worked out in the background. <paramref name="onDone"/> runs
    /// on the main thread and already leaves out positions the world has right.
    /// </summary>
    public static void ComputeAsync(ICoreClientAPI capi, VoxelsStorage storage, MaterialMapping effective, BuildPlan plan, bool shapes, Action<List<ProjectionItem>> onDone)
    {
        if (plan == null)
        {
            onDone(new List<ProjectionItem>());
            return;
        }
        if (!shapes || storage == null)
        {
            List<ProjectionItem> list = new List<ProjectionItem>(plan.Entries.Count);
            foreach (BuildEntry e in plan.Entries)
            {
                list.Add(new ProjectionItem { Pos = e.Pos, Block = e.Block });
            }
            onDone(SkipBuilt(capi, list));
            return;
        }
        // Block id of every palette index (game API: main thread).
        int[] ids = new int[256];
        if (effective != null)
        {
            foreach (KeyValuePair<byte, string> kv in effective.Assignments)
            {
                Block b = string.IsNullOrEmpty(kv.Value) ? null : capi.World.GetBlock(new AssetLocation(kv.Value));
                if (b != null && b.Id != 0)
                {
                    ids[kv.Key] = b.Id;
                }
            }
        }
        List<BuildEntry> entries = new List<BuildEntry>(plan.Entries);
        BackgroundWork.Run(capi, delegate
        {
            storage.EnsureModel();
            IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks = storage.GetVoxelBlocksReadOnly();
            List<ProjectionItem> list = new List<ProjectionItem>(entries.Count);
            int[] slotGrid = new int[4096];
            List<int> mats = new List<int>();
            foreach (BuildEntry e in entries)
            {
                ProjectionItem it = new ProjectionItem { Pos = e.Pos, Block = e.Block };
                list.Add(it);
                // Stairs, doors…: the block itself is the shape.
                if (e.NonChisel || !blocks.TryGetValue(e.Pos, out VoxelBlockData d) || d == null || d.VoxelCount == 0)
                {
                    continue;
                }
                Shape(d, ids, e.Block?.Id ?? 0, slotGrid, mats, it);
            }
            return list;
        }, delegate (List<ProjectionItem> list)
        {
            onDone(SkipBuilt(capi, list));
        });
    }

    /// <summary>Fills the item's cuboids and materials, unless the position is one whole block of its main material.</summary>
    private static void Shape(VoxelBlockData d, int[] ids, int mainId, int[] slotGrid, List<int> mats, ProjectionItem it)
    {
        Array.Fill(slotGrid, -1);
        mats.Clear();
        int real = 0;
        for (int vx = 0; vx < 16; vx++)
        {
            for (int vy = 0; vy < 16; vy++)
            {
                for (int vz = 0; vz < 16; vz++)
                {
                    if (!d.Voxels[vx, vy, vz])
                    {
                        continue;
                    }
                    byte idx = d.MaterialIndex[vx, vy, vz];
                    if (idx == 0)
                    {
                        continue;   // no colour: not a voxel of the model
                    }
                    // Colours without a material get the block the builder places there.
                    int id = (ids[idx] != 0) ? ids[idx] : mainId;
                    if (id == 0)
                    {
                        continue;
                    }
                    int slot = mats.IndexOf(id);
                    if (slot < 0)
                    {
                        if (mats.Count >= 255)
                        {
                            slot = 0;
                        }
                        else
                        {
                            slot = mats.Count;
                            mats.Add(id);
                        }
                    }
                    slotGrid[(vx * 16 + vy) * 16 + vz] = slot;
                    real++;
                }
            }
        }
        if (mats.Count == 0 || (real == 4096 && mats.Count == 1 && mats[0] == mainId))
        {
            return;     // nothing of the model's own, or simply the whole block: drawn as a block
        }
        it.Cuboids = SchematicConverter.Cuboids(slotGrid).ToArray();
        it.BlockIds = mats.ToArray();
    }

    /// <summary>Leaves out positions that are already built: the same block, or a chiselled block of the same shape.</summary>
    public static List<ProjectionItem> SkipBuilt(ICoreClientAPI capi, List<ProjectionItem> items)
    {
        IBlockAccessor ba = capi.World.BlockAccessor;
        List<ProjectionItem> result = new List<ProjectionItem>(items.Count);
        bool[] want = null;
        bool[] have = null;
        foreach (ProjectionItem it in items)
        {
            Block cur = ba.GetBlock(it.Pos);
            if (!it.IsShape)
            {
                if (cur == null || it.Block == null || cur.Id != it.Block.Id)
                {
                    result.Add(it);
                }
                continue;
            }
            // A whole block of the main material is already there (built, not chiselled yet): the shape would
            // only flicker on its faces.
            if (cur != null && it.Block != null && cur.Id == it.Block.Id)
            {
                continue;
            }
            if (cur is BlockMicroBlock && ba.GetBlockEntity(it.Pos) is BlockEntityMicroBlock be && be.VoxelCuboids != null)
            {
                want ??= new bool[4096];
                have ??= new bool[4096];
                Fill(want, it.Cuboids);
                Fill(have, be.VoxelCuboids);
                if (want.AsSpan().SequenceEqual(have))
                {
                    continue;
                }
            }
            result.Add(it);
        }
        return result;
    }

    private static void Fill(bool[] occ, IEnumerable<uint> cuboids)
    {
        Array.Clear(occ);
        foreach (uint c in cuboids)
        {
            BlockEntityMicroBlock.FromUint(c, out int x1, out int y1, out int z1, out int x2, out int y2, out int z2, out int _);
            for (int x = Math.Max(0, x1); x < Math.Min(16, x2); x++)
            {
                for (int y = Math.Max(0, y1); y < Math.Min(16, y2); y++)
                {
                    for (int z = Math.Max(0, z1); z < Math.Min(16, z2); z++)
                    {
                        occ[(x * 16 + y) * 16 + z] = true;
                    }
                }
            }
        }
    }
}
