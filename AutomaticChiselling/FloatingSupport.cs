using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// Rock, cracked rock and ores carry the game's BlockBehaviorBreakIfFloating: whenever a neighbour of such
/// a block changes (server side, "allowFallingBlocks" on), the block breaks off and drops when none of its
/// six neighbours has a solid side facing it. The test reads the neighbour's block type
/// (<c>IBlockAccessor.IsSideSolid</c> в†’ <c>Block.SideSolid</c>), and the chisel block type has
/// <c>sidesolid: { all: false }</c>: a chisel block never holds such a block, however full it is.
/// Placing the block tests nothing, so it stays at first; but every chisel stroke next to it calls
/// <c>TriggerNeighbourBlockUpdate</c>, and the first one makes it fall. A chisel block of the same material
/// never falls, so the blocks at risk are made chisel blocks before anything around them changes.
/// Only a chisel stroke (a voxel cut or added), a block placed by a player and a broken block wake the
/// neighbours. Making a block a chisel block with the chisel goes through <c>SetBlock</c>, which wakes none
/// (checked in game: a rock held only by the converted block stays) — so the conversions can go in any order
/// and two rocks that only hold each other need no help.
/// </summary>
internal static class FloatingSupport
{
    private static readonly Dictionary<int, bool> breaksCache = new Dictionary<int, bool>();

    /// <summary>Forgets the cached answers: they are keyed by block id, which another world numbers differently.</summary>
    public static void ClearCache()
    {
        lock (breaksCache)
        {
            breaksCache.Clear();
        }
    }

    /// <summary>The world breaks floating blocks at all ("allowFallingBlocks"; on when the client can't tell).</summary>
    public static bool Enabled(ICoreClientAPI capi)
    {
        try
        {
            return capi.World.Config?.GetBool("allowFallingBlocks", true) ?? true;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>A plain block that breaks off when nothing solid touches it (chisel blocks never do).</summary>
    public static bool BreaksIfFloating(Block b)
    {
        if (b == null || b.Id == 0 || b is BlockMicroBlock)
        {
            return false;
        }
        lock (breaksCache)
        {
            if (breaksCache.TryGetValue(b.Id, out bool hit))
            {
                return hit;
            }
            bool res = BuildPlanner.HasBehaviorNamed(b, "BlockBehaviorBreakIfFloating");
            breaksCache[b.Id] = res;
            return res;
        }
    }

    /// <summary>The neighbour block <paramref name="n"/>, lying towards <paramref name="towards"/>, holds the block (the game's own test).</summary>
    public static bool Holds(Block n, BlockFacing towards)
    {
        return n != null && n.Id != 0 && n.SideSolid[towards.Opposite.Index];
    }

    /// <summary>
    /// Plain blocks that would break off during a run, in the order to make them chisel blocks.
    /// <paramref name="changed"/>: positions that become chisel blocks or air (every one of them sends a neighbour
    /// update). <paramref name="finalBlock"/>: the block a position ends up as when it is not in <paramref name="changed"/>
    /// (the world as it is). <paramref name="unknown"/>: the world there is not loaded (counted as holding).
    /// A block is at risk when one of its neighbours changes and, once the run is over, none of them holds it.
    /// Making it a chisel block takes its own support away from its neighbours, so they are checked again.
    /// </summary>
    public static List<BlockPos> AtRisk(ICollection<BlockPos> changed, System.Func<BlockPos, Block> finalBlock, System.Func<BlockPos, bool> unknown)
    {
        List<BlockPos> result = new List<BlockPos>();
        HashSet<BlockPos> converted = new HashSet<BlockPos>();
        HashSet<BlockPos> queued = new HashSet<BlockPos>();
        Queue<BlockPos> work = new Queue<BlockPos>();
        BlockPos probe = new BlockPos(0);
        foreach (BlockPos pos in changed)
        {
            foreach (BlockFacing f in BlockFacing.ALLFACES)
            {
                probe.Set(pos.X + f.Normali.X, pos.Y + f.Normali.Y, pos.Z + f.Normali.Z);
                probe.dimension = pos.dimension;
                if (changed.Contains(probe) || queued.Contains(probe))
                {
                    continue;
                }
                BlockPos n = probe.Copy();
                queued.Add(n);
                work.Enqueue(n);
            }
        }
        while (work.Count > 0)
        {
            BlockPos c = work.Dequeue();
            queued.Remove(c);
            if (converted.Contains(c) || unknown(c) || !BreaksIfFloating(finalBlock(c)))
            {
                continue;
            }
            bool held = false;
            foreach (BlockFacing f in BlockFacing.ALLFACES)
            {
                BlockPos n = c.AddCopy(f);
                if (changed.Contains(n) || converted.Contains(n))
                {
                    continue;
                }
                if (unknown(n) || Holds(finalBlock(n), f))
                {
                    held = true;
                    break;
                }
            }
            if (held)
            {
                continue;
            }
            converted.Add(c);
            result.Add(c);
            foreach (BlockFacing f in BlockFacing.ALLFACES)
            {
                BlockPos n = c.AddCopy(f);
                if (!changed.Contains(n) && !converted.Contains(n) && queued.Add(n))
                {
                    work.Enqueue(n);
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Chisel blocks the conveyor makes from plain rock in the order of its queue: each one stops holding its
    /// neighbours the moment it is converted. A plain rock that gets chiselled later is safe only while a
    /// neighbour holds it until its own turn: a plain block that is never touched, or one whose turn comes
    /// after it. The rest (the last block of a floating part, a block whose holders are broken firstвЂ¦) is
    /// returned, to be made a chisel block up front with the at-risk blocks <paramref name="anchors"/>.
    /// <paramref name="firstOp"/>: position of a block's first stroke in the queue; <paramref name="breaks"/> go first.
    /// </summary>
    public static List<BlockPos> EndangeredByOrder(Dictionary<BlockPos, int> firstOp, ICollection<BlockPos> breaks, ICollection<BlockPos> anchors, System.Func<BlockPos, Block> current, System.Func<BlockPos, bool> unknown)
    {
        List<BlockPos> result = new List<BlockPos>();
        HashSet<BlockPos> early = new HashSet<BlockPos>(anchors);
        Queue<BlockPos> work = new Queue<BlockPos>(firstOp.Keys);
        HashSet<BlockPos> queued = new HashSet<BlockPos>(firstOp.Keys);
        while (work.Count > 0)
        {
            BlockPos n = work.Dequeue();
            queued.Remove(n);
            if (early.Contains(n) || breaks.Contains(n) || !BreaksIfFloating(current(n)))
            {
                continue;
            }
            int mine = firstOp[n];
            bool held = false;
            foreach (BlockFacing f in BlockFacing.ALLFACES)
            {
                BlockPos h = n.AddCopy(f);
                if (unknown(h))
                {
                    held = true;
                    break;
                }
                if (early.Contains(h) || breaks.Contains(h) || !Holds(current(h), f))
                {
                    continue;
                }
                if (!firstOp.TryGetValue(h, out int theirs) || theirs > mine)
                {
                    held = true;
                    break;
                }
            }
            if (held)
            {
                continue;
            }
            early.Add(n);
            result.Add(n);
            // Converted early, it no longer holds the chiselled blocks next to it until their turn.
            foreach (BlockFacing f in BlockFacing.ALLFACES)
            {
                BlockPos h = n.AddCopy(f);
                if (firstOp.ContainsKey(h) && !early.Contains(h) && queued.Add(h))
                {
                    work.Enqueue(h);
                }
            }
        }
        return result;
    }
}
