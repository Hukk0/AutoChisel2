using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AutomaticChiselling;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

/// <summary>
/// Reads a WorldEdit schematic (.json) into voxels without the game: chisel blocks keep their cuboids,
/// plain blocks become full 16³ cubes. Each material gets its own colour.
/// </summary>
public static class Schem
{
    public static GeneratedShape Load(string path, out List<string> materials)
    {
        string err = null;
        var sch = BlockSchematic.LoadFromFile(path, ref err);
        if (sch == null) throw new Exception(err ?? "can't read");
        var codes = sch.BlockCodes ?? new Dictionary<int, AssetLocation>();
        var mats = new List<string>();
        byte Slot(string code)
        {
            int i = mats.IndexOf(code);
            if (i < 0) { mats.Add(code); i = mats.Count - 1; }
            return (byte)Math.Min(255, i + 1);
        }
        var s = GeneratedShape.Sparse();
        int n = Math.Min(sch.Indices.Count, sch.BlockIds.Count);
        var done = new HashSet<uint>();
        for (int i = 0; i < n; i++)
        {
            uint index = sch.Indices[i];
            if (!codes.TryGetValue(sch.BlockIds[i], out var loc) || loc == null) continue;
            string code = loc.ToString();
            if (code.Contains("meta-") || code.EndsWith(":air")) continue;
            int bx = (int)(index & 0x3FF), by = (int)((index >> 20) & 0x3FF), bz = (int)((index >> 10) & 0x3FF);
            if (!done.Add(index)) continue;
            if (sch.BlockEntities != null && sch.BlockEntities.TryGetValue(index, out string be) && !string.IsNullOrEmpty(be) && code.Contains("chiseled"))
            {
                var tree = sch.DecodeBlockEntityData(be);
                var cub = (tree["cuboids"] as IntArrayAttribute)?.value;
                string[] mc = null;
                if (tree["materialCodes"] is StringArrayAttribute sa && sa.value?.Length > 0) mc = sa.value;
                else if (tree["materials"] is StringArrayAttribute sm) mc = sm.value;
                else if (tree["materials"] is IntArrayAttribute im) mc = im.value.Select(v => codes.TryGetValue(v, out var l) ? l.ToString() : "?").ToArray();
                if (cub == null || mc == null) continue;
                foreach (int ci in cub)
                {
                    uint c = (uint)ci;
                    int x1 = (int)(c & 15), y1 = (int)((c >> 4) & 15), z1 = (int)((c >> 8) & 15);
                    int x2 = (int)((c >> 12) & 15) + 1, y2 = (int)((c >> 16) & 15) + 1, z2 = (int)((c >> 20) & 15) + 1;
                    int m = (int)((c >> 24) & 0xFF);
                    byte col = Slot(m < mc.Length ? mc[m] : "?");
                    for (int x = x1; x < x2; x++) for (int y = y1; y < y2; y++) for (int z = z1; z < z2; z++)
                                s.Set(bx * 16 + x, by * 16 + y, bz * 16 + z, col);
                }
                continue;
            }
            byte cc = Slot(code);
            s.FillBox(bx * 16, by * 16, bz * 16, bx * 16 + 16, by * 16 + 16, bz * 16 + 16, cc);
        }
        // colours: wood browns by name, others by hash
        for (int i = 0; i < mats.Count && i < 255; i++)
        {
            string m = mats[i];
            int h = m.GetHashCode() & 0x7FFFFFFF;
            byte r = (byte)(80 + h % 160), g = (byte)(80 + (h / 160) % 160), b = (byte)(80 + (h / 25600) % 160);
            s.Palette[i + 1] = new byte[] { r, g, b, 255 };
        }
        materials = mats;
        return s;
    }

    /// <summary>Splits a shape into face/edge-connected parts (26-neighbourhood), biggest first.</summary>
    public static List<Vol> Parts(Vol v, int minVox)
    {
        var seen = new bool[v.X, v.Y, v.Z];
        var res = new List<Vol>();
        var st = new Stack<(int, int, int)>();
        for (int x = 0; x < v.X; x++) for (int y = 0; y < v.Y; y++) for (int z = 0; z < v.Z; z++)
                {
                    if (seen[x, y, z] || v.V[x, y, z] == 0) continue;
                    var list = new List<(int, int, int)>();
                    st.Push((x, y, z)); seen[x, y, z] = true;
                    while (st.Count > 0)
                    {
                        var (a, b, c) = st.Pop(); list.Add((a, b, c));
                        for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                                {
                                    int p = a + dx, q = b + dy, r = c + dz;
                                    if (p < 0 || q < 0 || r < 0 || p >= v.X || q >= v.Y || r >= v.Z || seen[p, q, r] || v.V[p, q, r] == 0) continue;
                                    seen[p, q, r] = true; st.Push((p, q, r));
                                }
                    }
                    if (list.Count < minVox) continue;
                    var s = GeneratedShape.Sparse();
                    for (int i = 0; i < 256; i++) s.Palette[i] = v.Pal[i];
                    foreach (var (a, b, c) in list) s.Set(a, b, c, v.V[a, b, c]);
                    res.Add(Vol.From(s));
                }
        return res.OrderByDescending(q => q.X * q.Y * q.Z).ToList();
    }
}
