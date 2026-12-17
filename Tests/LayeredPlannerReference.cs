using System;
using System.Collections.Generic;

namespace AutoChiselTests;

/// <summary>
/// Plans one 16³ chisel block as layered brush strokes.
/// In the game an "add" stroke of size N writes its material into every voxel of the N³ cube
/// (filled or not, any old material), and a "remove" stroke empties the cube. So a big stroke can lay
/// down the majority value and smaller strokes on top fix the rest. The planner finds the fewest strokes
/// over the aligned octree (16 → 8 → 4 → 2 → 1) with a small dynamic program, then orders them
/// big-to-small (at most 4 brush switches per block) and replays them to check the result.
/// </summary>
/// <summary>The planner as it was before it was made allocation-free: the reference the new one is checked against.</summary>
internal static class LayeredPlannerReference
{
    public const int Empty = -1;

    private const int Untouched = -2;   // nothing painted over this region yet: per-voxel initial state
    private const int Other = -3;       // painted with a value that no voxel of this region wants
    private const int NoPaint = int.MinValue;
    private const int Inf = 1 << 20;

    public readonly struct Stroke
    {
        public readonly int X, Y, Z, Size, Class;
        public Stroke(int x, int y, int z, int size, int cls) { X = x; Y = y; Z = z; Size = size; Class = cls; }
        public bool IsRemove => Class == Empty;
    }

    public static int Idx(int x, int y, int z) => (x << 8) | (y << 4) | z;

    private sealed class Node
    {
        public int X, Y, Z, Size;
        public Node[] Kids;     // null for size 2: the children are single voxels
        public int[] Keys;      // Untouched, Other, then every target class present in the region
        public int[] Cost;
        public int[] Choice;    // value painted over the whole node, or NoPaint
        public int Kept = NoKeep; // class of the kept voxels inside (all the same), NoKeep, or MixedKeep
    }

    private const int NoKeep = -4, MixedKeep = -5;

    private static int MergeKeep(int a, int b) => a == NoKeep ? b : b == NoKeep ? a : a == b ? a : MixedKeep;

    private sealed class Ctx
    {
        public int[] Init, Target;
        public bool[] Keep;
        public Func<int, bool> CanPaint;
        public int Ax = -1, Ay, Az;
    }

    /// <summary>
    /// init/target: 4096 classes indexed by <see cref="Idx"/> (class ≥ 0 is a material, <see cref="Empty"/> is air).
    /// keep: voxels that must never be overwritten with anything else (may be null).
    /// canPaint: whether strokes of that material can be sent. avail: the game's per-material quota
    /// (current volume + N³ must not exceed it). Returns null when no safe plan was found.
    /// </summary>
    public static List<Stroke> Plan(int[] init, int[] target, bool[] keep, Func<int, bool> canPaint, Func<int, int> avail)
    {
        var c = new Ctx { Init = init, Target = target, Keep = keep, CanPaint = cls => cls == Empty || canPaint(cls) };
        // The block turns into air the moment its last voxel goes. Keep one voxel that is solid before and
        // after solid all the way: no "remove" stroke may cover it.
        for (int i = 0; i < 4096; i++)
        {
            if (init[i] != Empty && target[i] != Empty)
            {
                c.Ax = i >> 8; c.Ay = (i >> 4) & 15; c.Az = i & 15;
                break;
            }
        }
        Node root = Build(c, 0, 0, 0, 16);
        if (root.Cost[0] >= Inf)
        {
            return null;
        }
        var strokes = new List<Stroke>();
        Emit(c, root, Untouched, strokes);
        // Bigger strokes first (each one lies under the smaller ones inside it); within a size the cubes
        // don't overlap, so removes go first to free material quota.
        strokes.Sort((a, b) =>
        {
            int r = b.Size.CompareTo(a.Size);
            if (r != 0) return r;
            r = (b.IsRemove ? 1 : 0).CompareTo(a.IsRemove ? 1 : 0);
            if (r != 0) return r;
            r = a.Class.CompareTo(b.Class);
            if (r != 0) return r;
            return Idx(a.X, a.Y, a.Z).CompareTo(Idx(b.X, b.Y, b.Z));
        });
        return Replay(init, target, strokes, avail) ? strokes : null;
    }

    private static Node Build(Ctx c, int x, int y, int z, int size)
    {
        var n = new Node { X = x, Y = y, Z = z, Size = size };
        int h = size / 2;
        var present = new List<int>();
        if (size == 2)
        {
            for (int i = 0; i < 8; i++)
            {
                int idx = Idx(x + (i >> 2), y + ((i >> 1) & 1), z + (i & 1));
                int t = c.Target[idx];
                if (!present.Contains(t)) present.Add(t);
                if (c.Keep != null && c.Keep[idx]) n.Kept = MergeKeep(n.Kept, t);
            }
        }
        else
        {
            n.Kids = new Node[8];
            var seen = new HashSet<int>();
            for (int i = 0; i < 8; i++)
            {
                Node k = Build(c, x + (i >> 2) * h, y + ((i >> 1) & 1) * h, z + (i & 1) * h, h);
                n.Kids[i] = k;
                n.Kept = MergeKeep(n.Kept, k.Kept);
                for (int j = 2; j < k.Keys.Length; j++)
                {
                    if (seen.Add(k.Keys[j])) present.Add(k.Keys[j]);
                }
            }
        }
        int count = present.Count + 2;
        n.Keys = new int[count];
        n.Keys[0] = Untouched;
        n.Keys[1] = Other;
        present.CopyTo(n.Keys, 2);
        var noPaint = new int[count];
        for (int k = 0; k < count; k++)
        {
            int sum = 0;
            for (int i = 0; i < 8; i++)
            {
                sum += n.Kids == null
                    ? LeafCost(c, Idx(x + (i >> 2), y + ((i >> 1) & 1), z + (i & 1)), n.Keys[k])
                    : n.Kids[i].Cost[Index(n.Kids[i], n.Keys[k])];
                if (sum >= Inf) { sum = Inf; break; }
            }
            noPaint[k] = sum;
        }
        int best = Inf, bestV = NoPaint;
        if (size <= 8)
        {
            bool holdsAnchor = c.Ax >= x && c.Ax < x + size && c.Ay >= y && c.Ay < y + size && c.Az >= z && c.Az < z + size;
            for (int k = 2; k < count; k++)
            {
                int v = n.Keys[k];
                if ((v == Empty && holdsAnchor) || !c.CanPaint(v)) continue;
                if (n.Kept != NoKeep && n.Kept != v) continue;   // would touch a kept voxel, even if only for a while
                if (noPaint[k] + 1 < best) { best = noPaint[k] + 1; bestV = v; }
            }
        }
        n.Cost = new int[count];
        n.Choice = new int[count];
        for (int k = 0; k < count; k++)
        {
            if (best < noPaint[k]) { n.Cost[k] = best; n.Choice[k] = bestV; }
            else { n.Cost[k] = noPaint[k]; n.Choice[k] = NoPaint; }
        }
        return n;
    }

    private static int LeafCost(Ctx c, int idx, int cls)
    {
        int t = c.Target[idx];
        if (cls != Other && (cls == Untouched ? c.Init[idx] : cls) == t) return 0;
        if (c.Keep != null && c.Keep[idx]) return Inf;
        return c.CanPaint(t) ? 1 : Inf;
    }

    private static int Index(Node n, int cls)
    {
        if (cls == Untouched) return 0;
        for (int k = 2; k < n.Keys.Length; k++)
        {
            if (n.Keys[k] == cls) return k;
        }
        return 1;
    }

    private static void Emit(Ctx c, Node n, int cls, List<Stroke> outp)
    {
        int paint = n.Choice[Index(n, cls)];
        if (paint != NoPaint)
        {
            outp.Add(new Stroke(n.X, n.Y, n.Z, n.Size, paint));
            cls = paint;
        }
        if (n.Kids != null)
        {
            foreach (Node k in n.Kids) Emit(c, k, cls, outp);
            return;
        }
        for (int i = 0; i < 8; i++)
        {
            int vx = n.X + (i >> 2), vy = n.Y + ((i >> 1) & 1), vz = n.Z + (i & 1);
            int idx = Idx(vx, vy, vz);
            int now = cls == Untouched ? c.Init[idx] : cls;
            if (now != c.Target[idx]) outp.Add(new Stroke(vx, vy, vz, 1, c.Target[idx]));
        }
    }

    /// <summary>Plays the strokes the way the server would; false if the block would vanish, a quota would be hit, or the result is off.</summary>
    public static bool Replay(int[] init, int[] target, List<Stroke> strokes, Func<int, int> avail)
    {
        var s = (int[])init.Clone();
        var vol = new Dictionary<int, int>();
        int filled = 0;
        foreach (int v in s)
        {
            if (v == Empty) continue;
            filled++;
            vol.TryGetValue(v, out int n);
            vol[v] = n + 1;
        }
        foreach (Stroke st in strokes)
        {
            if (!st.IsRemove)
            {
                vol.TryGetValue(st.Class, out int have);
                if ((long)have + st.Size * st.Size * st.Size > avail(st.Class)) return false;
            }
            for (int x = st.X; x < st.X + st.Size && x < 16; x++)
                for (int y = st.Y; y < st.Y + st.Size && y < 16; y++)
                    for (int z = st.Z; z < st.Z + st.Size && z < 16; z++)
                    {
                        int i = Idx(x, y, z), old = s[i];
                        if (old == st.Class) continue;
                        if (old != Empty) { vol[old]--; filled--; }
                        if (!st.IsRemove)
                        {
                            vol.TryGetValue(st.Class, out int n);
                            vol[st.Class] = n + 1;
                            filled++;
                        }
                        s[i] = st.Class;
                    }
            if (filled == 0) return false;
        }
        for (int i = 0; i < 4096; i++)
        {
            if (s[i] != target[i]) return false;
        }
        return true;
    }
}

