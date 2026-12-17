using System;
using System.Collections.Generic;

namespace AutomaticChiselling;

/// <summary>
/// Plans one 16³ chisel block as layered brush strokes.
/// In the game an "add" stroke of size N writes its material into every voxel of the N³ cube
/// (filled or not, any old material), and a "remove" stroke empties the cube. So a big stroke can lay
/// down the majority value and smaller strokes on top fix the rest. The planner finds the fewest strokes
/// over the aligned octree (16 → 8 → 4 → 2 → 1) with a small dynamic program, then orders them
/// big-to-small (at most 4 brush switches per block) and replays them to check the result.
///
/// A model has hundreds of thousands of blocks and every one is planned (for the operation count in the
/// model list, and again when chiselling starts), so the octree and all buffers belong to the thread and
/// are reused: planning a block allocates nothing but the list of strokes it returns.
/// </summary>
public static class LayeredPlanner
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
        public int Count;       // entries of Keys, Cost and Choice in use
        public int[] Keys = new int[6];      // Untouched, Other, then every target class present in the region
        public int[] Cost = new int[6];
        public int[] Choice = new int[6];    // value painted over the whole node, or NoPaint
        public int Kept = NoKeep; // class of the kept voxels inside (all the same), NoKeep, or MixedKeep

        public Node(int x, int y, int z, int size)
        {
            X = x; Y = y; Z = z; Size = size;
            if (size > 2)
            {
                int h = size / 2;
                Kids = new Node[8];
                for (int i = 0; i < 8; i++)
                {
                    Kids[i] = new Node(x + (i >> 2) * h, y + ((i >> 1) & 1) * h, z + (i & 1) * h, h);
                }
            }
        }

        public void Add(int key)
        {
            if (Count == Keys.Length)
            {
                int n = Count * 2;
                Array.Resize(ref Keys, n);
                Array.Resize(ref Cost, n);
                Array.Resize(ref Choice, n);
            }
            Keys[Count++] = key;
        }
    }

    private const int NoKeep = -4, MixedKeep = -5;

    private static int MergeKeep(int a, int b) => a == NoKeep ? b : b == NoKeep ? a : a == b ? a : MixedKeep;

    /// <summary>Everything one plan needs, kept by the thread between plans.</summary>
    private sealed class Ctx
    {
        public int[] Init, Target;
        public bool[] Keep;
        public Func<int, bool> CanPaintClass;
        public int Ax = -1, Ay, Az;

        public readonly Node Root = new Node(0, 0, 0, 16);

        public int[] NoPaintCost = new int[8];

        /// <summary>Seen[class + 3] == Stamp: the class is already among the keys of the node being built.</summary>
        public readonly int[] Seen = new int[SeenClasses];

        public int Stamp;

        public readonly List<Stroke> Strokes = new List<Stroke>();

        public readonly int[] State = new int[4096];

        public readonly Dictionary<int, int> Volume = new Dictionary<int, int>();

        public bool InUse;

        public bool CanPaint(int cls) => cls == Empty || CanPaintClass(cls);
    }

    private const int SeenClasses = 1024;

    [ThreadStatic]
    private static Ctx threadCtx;

    private static readonly Comparison<Stroke> StrokeOrder = (a, b) =>
    {
        int r = b.Size.CompareTo(a.Size);
        if (r != 0) return r;
        r = (b.IsRemove ? 1 : 0).CompareTo(a.IsRemove ? 1 : 0);
        if (r != 0) return r;
        r = a.Class.CompareTo(b.Class);
        if (r != 0) return r;
        return Idx(a.X, a.Y, a.Z).CompareTo(Idx(b.X, b.Y, b.Z));
    };

    /// <summary>
    /// init/target: 4096 classes indexed by <see cref="Idx"/> (class ≥ 0 is a material, <see cref="Empty"/> is air).
    /// keep: voxels that must never be overwritten with anything else (may be null).
    /// canPaint: whether strokes of that material can be sent. avail: the game's per-material quota
    /// (current volume + N³ must not exceed it). Returns null when no safe plan was found.
    /// </summary>
    public static List<Stroke> Plan(int[] init, int[] target, bool[] keep, Func<int, bool> canPaint, Func<int, int> avail)
    {
        var strokes = new List<Stroke>();
        return Run(init, target, keep, canPaint, avail, strokes) ? strokes : null;
    }

    /// <summary>
    /// Number of strokes <see cref="Plan"/> would return for the same input, or -1 where it returns null.
    /// Nothing is allocated.
    /// </summary>
    public static int Count(int[] init, int[] target, bool[] keep, Func<int, bool> canPaint, Func<int, int> avail)
    {
        return Run(init, target, keep, canPaint, avail, null) ? lastCount : -1;
    }

    [ThreadStatic]
    private static int lastCount;

    /// <summary>Plans into <paramref name="strokes"/>, or into the thread's own list when it is null (count only).</summary>
    private static bool Run(int[] init, int[] target, bool[] keep, Func<int, bool> canPaint, Func<int, int> avail, List<Stroke> strokes)
    {
        Ctx c = threadCtx;
        // A plan started from inside another plan's callbacks gets buffers of its own.
        if (c == null || c.InUse)
        {
            c = new Ctx();
            if (threadCtx == null)
            {
                threadCtx = c;
            }
        }
        c.InUse = true;
        try
        {
            c.Init = init;
            c.Target = target;
            c.Keep = keep;
            c.CanPaintClass = canPaint;
            c.Ax = -1;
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
            Node root = c.Root;
            Build(c, root);
            if (root.Cost[0] >= Inf)
            {
                return false;
            }
            if (strokes == null)
            {
                strokes = c.Strokes;
                strokes.Clear();
            }
            Emit(c, root, Untouched, strokes);
            // Bigger strokes first (each one lies under the smaller ones inside it); within a size the cubes
            // don't overlap, so removes go first to free material quota.
            strokes.Sort(StrokeOrder);
            lastCount = strokes.Count;
            return Replay(init, target, strokes, avail, c.State, c.Volume);
        }
        finally
        {
            c.Init = null;
            c.Target = null;
            c.Keep = null;
            c.CanPaintClass = null;
            c.InUse = false;
        }
    }

    private static void Build(Ctx c, Node n)
    {
        int x = n.X, y = n.Y, z = n.Z, size = n.Size;
        n.Kept = NoKeep;
        n.Count = 0;
        n.Add(Untouched);
        n.Add(Other);
        if (size == 2)
        {
            for (int i = 0; i < 8; i++)
            {
                int idx = Idx(x + (i >> 2), y + ((i >> 1) & 1), z + (i & 1));
                int t = c.Target[idx];
                bool present = false;
                for (int k = 2; k < n.Count; k++)
                {
                    if (n.Keys[k] == t)
                    {
                        present = true;
                        break;
                    }
                }
                if (!present) n.Add(t);
                if (c.Keep != null && c.Keep[idx]) n.Kept = MergeKeep(n.Kept, t);
            }
        }
        else
        {
            for (int i = 0; i < 8; i++)
            {
                Build(c, n.Kids[i]);
            }
            // After the children: they use the stamp too.
            if (c.Stamp == int.MaxValue)
            {
                Array.Clear(c.Seen);
                c.Stamp = 0;
            }
            int stamp = ++c.Stamp;
            for (int i = 0; i < 8; i++)
            {
                Node k = n.Kids[i];
                n.Kept = MergeKeep(n.Kept, k.Kept);
                for (int j = 2; j < k.Count; j++)
                {
                    int key = k.Keys[j];
                    int slot = key + 3;
                    if ((uint)slot < SeenClasses)
                    {
                        if (c.Seen[slot] == stamp) continue;
                        c.Seen[slot] = stamp;
                    }
                    else
                    {
                        // A class outside the table (not used by the mod): look it up the slow way.
                        bool present = false;
                        for (int q = 2; q < n.Count; q++)
                        {
                            if (n.Keys[q] == key)
                            {
                                present = true;
                                break;
                            }
                        }
                        if (present) continue;
                    }
                    n.Add(key);
                }
            }
        }
        int count = n.Count;
        if (c.NoPaintCost.Length < count)
        {
            c.NoPaintCost = new int[count * 2];
        }
        // Filled and used before any other node touches it: the children are finished by now.
        int[] noPaint = c.NoPaintCost;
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
        for (int k = 0; k < count; k++)
        {
            if (best < noPaint[k]) { n.Cost[k] = best; n.Choice[k] = bestV; }
            else { n.Cost[k] = noPaint[k]; n.Choice[k] = NoPaint; }
        }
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
        int[] keys = n.Keys;
        for (int k = 2; k < n.Count; k++)
        {
            if (keys[k] == cls) return k;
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
        return Replay(init, target, strokes, avail, new int[4096], new Dictionary<int, int>());
    }

    private static void AddVolume(Dictionary<int, int> vol, int cls, int n)
    {
        System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(vol, cls, out _) += n;
    }

    private static bool Replay(int[] init, int[] target, List<Stroke> strokes, Func<int, int> avail, int[] s, Dictionary<int, int> vol)
    {
        Array.Copy(init, s, 4096);
        vol.Clear();
        int filled = 0;
        // Volumes are counted in runs of one class (voxels next to each other mostly share it): one
        // dictionary update per run instead of one per voxel.
        int runClass = Empty, run = 0;
        for (int i = 0; i < 4096; i++)
        {
            int v = s[i];
            if (v == runClass)
            {
                run++;
                continue;
            }
            if (run > 0 && runClass != Empty)
            {
                filled += run;
                AddVolume(vol, runClass, run);
            }
            runClass = v;
            run = 1;
        }
        if (run > 0 && runClass != Empty)
        {
            filled += run;
            AddVolume(vol, runClass, run);
        }
        foreach (Stroke st in strokes)
        {
            if (!st.IsRemove)
            {
                vol.TryGetValue(st.Class, out int have);
                if ((long)have + st.Size * st.Size * st.Size > avail(st.Class)) return false;
            }
            int painted = 0;
            runClass = Empty;
            run = 0;
            for (int x = st.X; x < st.X + st.Size && x < 16; x++)
                for (int y = st.Y; y < st.Y + st.Size && y < 16; y++)
                    for (int z = st.Z; z < st.Z + st.Size && z < 16; z++)
                    {
                        int i = Idx(x, y, z), old = s[i];
                        if (old == st.Class) continue;
                        if (old != Empty)
                        {
                            if (old != runClass)
                            {
                                if (run > 0) AddVolume(vol, runClass, -run);
                                runClass = old;
                                run = 0;
                            }
                            run++;
                            filled--;
                        }
                        if (!st.IsRemove)
                        {
                            painted++;
                            filled++;
                        }
                        s[i] = st.Class;
                    }
            if (run > 0) AddVolume(vol, runClass, -run);
            if (painted > 0) AddVolume(vol, st.Class, painted);
            if (filled == 0) return false;
        }
        for (int i = 0; i < 4096; i++)
        {
            if (s[i] != target[i]) return false;
        }
        return true;
    }
}
