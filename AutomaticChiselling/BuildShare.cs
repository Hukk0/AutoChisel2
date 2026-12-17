using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// The world positions one player works on in a shared build: a run of positions in build order (layer, then X,
/// then Z), start included, end not. Whole layers when the model is split by height; split by block count, a
/// part may start and end inside a layer. The first and last part are open, so the parts cover everything.
/// </summary>
public readonly record struct ShareRegion(int StartY, int StartX, int StartZ, int EndY, int EndX, int EndZ)
{
    public bool Contains(BlockPos p)
    {
        return Compare(p.Y, p.X, p.Z, StartY, StartX, StartZ) >= 0 && Compare(p.Y, p.X, p.Z, EndY, EndX, EndZ) < 0;
    }

    internal static int Compare(int y1, int x1, int z1, int y2, int x2, int z2)
    {
        int c = y1.CompareTo(y2);
        if (c != 0)
        {
            return c;
        }
        c = x1.CompareTo(x2);
        return (c != 0) ? c : z1.CompareTo(z2);
    }
}

/// <summary>One player's part of a model: where it is, and what the Builder tab says about it.</summary>
public sealed class ModelPart
{
    public ShareRegion Region;

    /// <summary>Model blocks in the part.</summary>
    public int Blocks;

    /// <summary>World Y of the part's lowest and highest layer (nothing to say when <see cref="Blocks"/> is 0).</summary>
    public int MinY;

    public int MaxY;
}

/// <summary>
/// Sharing one build between players: the model is cut into <see cref="ModSettings.ShareParts"/> parts, bottom
/// first — equal heights, or equal numbers of blocks (<see cref="ModSettings.ShareByBlocks"/>) — and breaking,
/// building and chiselling here only touch the part <see cref="ModSettings.SharePart"/>. The cut comes from the
/// model's placed blocks only, so every player who loads the same model at the same place gets the same one.
/// </summary>
public static class BuildShare
{
    private sealed class Cached
    {
        public int Parts;

        public bool ByBlocks;

        public ModelPart[] Result;
    }

    // Block data is an immutable snapshot, a new object for every placement: the cut is kept with it.
    private static readonly ConditionalWeakTable<object, Cached> cache = new ConditionalWeakTable<object, Cached>();

    /// <summary>All parts of the model at its current placement, bottom first; null when not shared or empty.</summary>
    public static ModelPart[] PartsOf(VoxelsStorage storage, int parts, bool byBlocks)
    {
        if (parts <= 1 || storage == null)
        {
            return null;
        }
        IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks = storage.GetVoxelBlocksReadOnly();
        if (blocks.Count == 0)
        {
            return null;
        }
        lock (cache)
        {
            Cached c = cache.GetOrCreateValue(blocks);
            if (c.Result == null || c.Parts != parts || c.ByBlocks != byBlocks)
            {
                c.Result = Split(blocks.Keys, parts, byBlocks);
                c.Parts = parts;
                c.ByBlocks = byBlocks;
            }
            return c.Result;
        }
    }

    /// <summary>
    /// Cuts the positions into <paramref name="parts"/> parts, bottom first: equal numbers of layers, or equal
    /// numbers of positions (they differ by one at most). With fewer layers / positions than parts some are empty.
    /// </summary>
    internal static ModelPart[] Split(IEnumerable<BlockPos> positions, int parts, bool byBlocks)
    {
        int minY = int.MaxValue;
        int maxY = int.MinValue;
        long total = 0;
        Dictionary<int, int> perLayer = new Dictionary<int, int>();
        foreach (BlockPos p in positions)
        {
            minY = Math.Min(minY, p.Y);
            maxY = Math.Max(maxY, p.Y);
            total++;
            perLayer.TryGetValue(p.Y, out int n);
            perLayer[p.Y] = n + 1;
        }
        ModelPart[] result = new ModelPart[parts];
        if (total == 0)
        {
            for (int k = 0; k < parts; k++)
            {
                result[k] = new ModelPart();
            }
            return result;
        }
        int[] layers = perLayer.Keys.OrderBy(y => y).ToArray();
        // cut[k] is where part k starts (0 = open bottom, parts = open top); rank[k] = model blocks below it.
        var cut = new (int Y, int X, int Z)[parts + 1];
        long[] rank = new long[parts + 1];
        cut[0] = (int.MinValue, int.MinValue, int.MinValue);
        cut[parts] = (int.MaxValue, int.MaxValue, int.MaxValue);
        rank[parts] = total;
        // Cuts inside a layer: the layer, and how many of its blocks go to the part below.
        Dictionary<int, List<(int Part, int Within)>> inside = new Dictionary<int, List<(int, int)>>();
        long height = (long)maxY - minY + 1;
        for (int k = 1; k < parts; k++)
        {
            if (!byBlocks)
            {
                int y = (int)(minY + height * k / parts);
                cut[k] = (y, int.MinValue, int.MinValue);
                rank[k] = layers.Where(l => l < y).Sum(l => (long)perLayer[l]);
                continue;
            }
            rank[k] = total * k / parts;
            long below = 0;
            foreach (int y in layers)
            {
                if (rank[k] < below + perLayer[y])
                {
                    cut[k] = (y, int.MinValue, int.MinValue);
                    int within = (int)(rank[k] - below);
                    if (within > 0)
                    {
                        if (!inside.TryGetValue(y, out var list))
                        {
                            inside[y] = list = new List<(int, int)>();
                        }
                        list.Add((k, within));
                    }
                    break;
                }
                below += perLayer[y];
            }
        }
        if (inside.Count > 0)
        {
            Dictionary<int, List<(int X, int Z)>> rows = inside.Keys.ToDictionary(y => y, y => new List<(int, int)>(perLayer[y]));
            foreach (BlockPos p in positions)
            {
                if (rows.TryGetValue(p.Y, out var row))
                {
                    row.Add((p.X, p.Z));
                }
            }
            foreach (var kv in inside)
            {
                List<(int X, int Z)> row = rows[kv.Key];
                row.Sort();
                foreach (var (part, within) in kv.Value)
                {
                    cut[part] = (kv.Key, row[within].X, row[within].Z);
                }
            }
        }
        for (int k = 0; k < parts; k++)
        {
            ModelPart m = new ModelPart
            {
                Region = new ShareRegion(cut[k].Y, cut[k].X, cut[k].Z, cut[k + 1].Y, cut[k + 1].X, cut[k + 1].Z),
                Blocks = (int)(rank[k + 1] - rank[k])
            };
            if (m.Blocks > 0)
            {
                m.MinY = LayerOfRank(layers, perLayer, rank[k]);
                m.MaxY = LayerOfRank(layers, perLayer, rank[k + 1] - 1);
            }
            result[k] = m;
        }
        return result;
    }

    /// <summary>Layer of the model block number <paramref name="rank"/> (0 = the first one in build order).</summary>
    private static int LayerOfRank(int[] layers, Dictionary<int, int> perLayer, long rank)
    {
        foreach (int y in layers)
        {
            rank -= perLayer[y];
            if (rank < 0)
            {
                return y;
            }
        }
        return layers[layers.Length - 1];
    }
}
