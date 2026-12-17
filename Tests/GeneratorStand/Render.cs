using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using AutomaticChiselling;

/// <summary>Dense copy of a model with its bounds, for analysis and drawing.</summary>
public sealed class Vol
{
    public int X, Y, Z, OX, OY, OZ;
    public byte[,,] V;
    public byte[][] Pal;
    public byte this[int x, int y, int z] => x < 0 || y < 0 || z < 0 || x >= X || y >= Y || z >= Z ? (byte)0 : V[x, y, z];

    public static Vol From(GeneratedShape s)
    {
        if (!s.TryGetBounds(out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)) return new Vol { X = 1, Y = 1, Z = 1, V = new byte[1, 1, 1], Pal = s.Palette };
        var v = new Vol { OX = x0, OY = y0, OZ = z0, X = x1 - x0 + 1, Y = y1 - y0 + 1, Z = z1 - z0 + 1, Pal = s.Palette };
        v.V = new byte[v.X, v.Y, v.Z];
        s.Visit((x, y, z, c) => v.V[x - x0, y - y0, z - z0] = c);
        return v;
    }

    public static Vol FromAcm(string path)
    {
        var info = CompactModelFile.ReadInfo(path);
        var s = GeneratedShape.Sparse();
        for (int i = 0; i < 256; i++) s.Palette[i] = info.Palette[i];
        CompactModelFile.Visit(path, (x, y, z, c) => s.Set(x, y, z, c));
        return From(s);
    }
}

public static class Render
{
    const uint Bg = 0xFFF4F1EA;

    static uint Rgb(byte[] c, double k)
    {
        if (c == null) c = new byte[] { 255, 0, 255, 255 };
        int r = (int)Math.Min(255, c[0] * k), g = (int)Math.Min(255, c[1] * k), b = (int)Math.Min(255, c[2] * k);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | (uint)b;
    }

    /// <summary>
    /// Isometric render with a voxel-sized sprite (edge a px), faces shaded, voxel edges drawn faintly.
    /// view 0..3 turns the model by 90 degrees each.
    /// </summary>
    public static (uint[] px, int w, int h) Iso(Vol v, int view, int a, Func<int, int, int, bool> keep = null)
    {
        // sprite: 2a wide, 2a high; 1 = top, 2 = left, 3 = right, + 8 when on an edge
        int SW = 2 * a, SH = 2 * a;
        var spr = new int[SW * SH];
        for (int py = 0; py < SH; py++)
            for (int px = 0; px < SW; px++)
            {
                double fx = px + 0.5, fy = py + 0.5;
                // top rhombus centre (a, a/2)
                double dx = Math.Abs(fx - a) / a, dy = Math.Abs(fy - a / 2.0) / (a / 2.0);
                int face = 0; bool edge = false;
                if (dx + dy <= 1.0) { face = 1; edge = dx + dy > 1.0 - 1.6 / a; }
                else if (fx < a)
                {
                    double lo = a / 2.0 + fx * 0.5, hi = 1.5 * a + fx * 0.5;
                    if (fy > lo && fy <= hi) { face = 2; edge = px == 0 || fy > hi - 1.0 || fy < lo + 1.0; }
                }
                else
                {
                    double lo = a / 2.0 + (SW - fx) * 0.5, hi = 1.5 * a + (SW - fx) * 0.5;
                    if (fy > lo && fy <= hi) { face = 3; edge = px == SW - 1 || fy > hi - 1.0 || fy < lo + 1.0; }
                }
                if (face != 0) spr[py * SW + px] = face + (edge ? 8 : 0);
            }
        int X = v.X, Z = v.Z, Y = v.Y;
        int RX = (view & 1) == 0 ? X : Z, RZ = (view & 1) == 0 ? Z : X;
        int W = (RX + RZ) * a + 8, H = (RX + RZ) * a / 2 + Y * a + a + 8;
        var img = new uint[W * H]; var dep = new int[W * H];
        for (int i = 0; i < img.Length; i++) { img[i] = Bg; dep[i] = int.MinValue; }
        for (int x = 0; x < X; x++) for (int y = 0; y < Y; y++) for (int z = 0; z < Z; z++)
                {
                    byte c = v.V[x, y, z]; if (c == 0) continue;
                    if (keep != null && !keep(x, y, z)) continue;
                    // skip fully hidden voxels
                    if (keep == null && v[x + 1, y, z] != 0 && v[x - 1, y, z] != 0 && v[x, y + 1, z] != 0 && v[x, y - 1, z] != 0 && v[x, y, z + 1] != 0 && v[x, y, z - 1] != 0) continue;
                    int rx, rz;
                    switch (view)
                    {
                        case 0: rx = x; rz = z; break;
                        case 1: rx = z; rz = X - 1 - x; break;
                        case 2: rx = X - 1 - x; rz = Z - 1 - z; break;
                        default: rx = Z - 1 - z; rz = x; break;
                    }
                    // viewer at +rx +rz looking down; screen x = (rx - rz), y grows with -(rx+rz)
                    int sx = (rx - rz + RZ - 1) * a + 4;
                    int sy = (rx + rz) * a / 2 + (Y - 1 - y) * a + 4;
                    int d = rx + rz + y;
                    var col = v.Pal[c];
                    for (int py = 0; py < SH; py++)
                        for (int px = 0; px < SW; px++)
                        {
                            int f = spr[py * SW + px]; if (f == 0) continue;
                            int X2 = sx + px, Y2 = sy + py; if (X2 < 0 || Y2 < 0 || X2 >= W || Y2 >= H) continue;
                            int pi = Y2 * W + X2;
                            if (d < dep[pi]) continue;
                            dep[pi] = d;
                            int face = f & 7;
                            double k = face == 1 ? 1.0 : face == 2 ? 0.80 : 0.62;
                            if ((f & 8) != 0) k *= 0.86;
                            img[pi] = Rgb(col, k);
                        }
                }
        return (img, W, H);
    }

    /// <summary>Orthographic elevation: dir 0 = front (from -Z), 1 = side (from +X), 2 = top (from +Y), 3 = back, 4 = other side.</summary>
    public static (uint[] px, int w, int h) Ortho(Vol v, int dir, int s, Func<int, int, int, bool> keep = null)
    {
        int U, Vn, D;
        switch (dir)
        {
            case 0: case 3: U = v.X; Vn = v.Y; D = v.Z; break;
            case 1: case 4: U = v.Z; Vn = v.Y; D = v.X; break;
            default: U = v.X; Vn = v.Z; D = v.Y; break;
        }
        var img = new uint[U * s * Vn * s];
        for (int u = 0; u < U; u++)
            for (int w = 0; w < Vn; w++)
            {
                uint col = Bg;
                for (int d = 0; d < D; d++)
                {
                    int x, y, z;
                    switch (dir)
                    {
                        case 0: x = u; y = w; z = d; break;
                        case 3: x = U - 1 - u; y = w; z = D - 1 - d; break;
                        case 1: x = D - 1 - d; y = w; z = u; break;
                        case 4: x = d; y = w; z = U - 1 - u; break;
                        default: x = u; y = D - 1 - d; z = w; break;
                    }
                    byte c = v[x, y, z];
                    if (c == 0 || (keep != null && !keep(x, y, z))) continue;
                    col = Rgb(v.Pal[c], 1.0 - 0.5 * d / Math.Max(1.0, D));
                    break;
                }
                int row = dir == 2 ? w : Vn - 1 - w;
                for (int a = 0; a < s; a++) for (int b = 0; b < s; b++)
                    {
                        uint cc = col;
                        if (s >= 4 && (a == 0 || b == 0) && col != Bg) cc = Dark(col, 0.9);
                        img[(row * s + b) * U * s + u * s + a] = cc;
                    }
            }
        return (img, U * s, Vn * s);
    }

    static uint Dark(uint c, double k) => 0xFF000000u | ((uint)(((c >> 16) & 255) * k) << 16) | ((uint)(((c >> 8) & 255) * k) << 8) | (uint)((c & 255) * k);

    /// <summary>Several images side by side with a gap.</summary>
    public static (uint[] px, int w, int h) Row(params (uint[] px, int w, int h)[] imgs)
    {
        int W = 0, H = 0;
        foreach (var i in imgs) { W += i.w + 12; H = Math.Max(H, i.h); }
        var o = new uint[W * H];
        for (int k = 0; k < o.Length; k++) o[k] = 0xFFFFFFFF;
        int ox = 0;
        foreach (var i in imgs)
        {
            for (int y = 0; y < i.h; y++) Array.Copy(i.px, y * i.w, o, y * W + ox, i.w);
            ox += i.w + 12;
        }
        return (o, W, H);
    }

    public static (uint[] px, int w, int h) Col(params (uint[] px, int w, int h)[] imgs)
    {
        int W = 0, H = 0;
        foreach (var i in imgs) { H += i.h + 12; W = Math.Max(W, i.w); }
        var o = new uint[W * H];
        for (int k = 0; k < o.Length; k++) o[k] = 0xFFFFFFFF;
        int oy = 0;
        foreach (var i in imgs)
        {
            for (int y = 0; y < i.h; y++) Array.Copy(i.px, y * i.w, o, (oy + y) * W, i.w);
            oy += i.h + 12;
        }
        return (o, W, H);
    }

    /// <summary>Iso from two sides + front/side/top elevations, one sheet.</summary>
    public static void Sheet(Vol v, string path, int maxSide = 0)
    {
        int big = Math.Max(v.X, Math.Max(v.Y, v.Z));
        int a = Math.Max(2, Math.Min(10, 520 / Math.Max(1, (v.X + v.Z))));
        int s = Math.Max(2, Math.Min(10, 300 / Math.Max(1, big)));
        var top = Row(Iso(v, 0, a), Iso(v, 2, a));
        var bot = Row(Ortho(v, 0, s), Ortho(v, 1, s), Ortho(v, 2, s), Ortho(v, 3, s));
        var sh = Col(top, bot);
        WritePng(path, sh.px, sh.w, sh.h);
    }

    /// <summary>Text: size, colours with counts, every Y layer as a character map (one char per palette index).</summary>
    public static string Describe(Vol v, bool layers)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"size {v.X} x {v.Y} x {v.Z} (X x Y x Z), origin {v.OX},{v.OY},{v.OZ}  blocks {v.X / 16.0:0.##} x {v.Y / 16.0:0.##} x {v.Z / 16.0:0.##}");
        var cnt = new long[256]; long tot = 0;
        foreach (byte c in v.V) if (c != 0) { cnt[c]++; tot++; }
        sb.AppendLine($"voxels {tot}");
        const string chars = "123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
        var map = new char[256]; int n = 0;
        for (int i = 1; i < 256; i++) if (cnt[i] > 0)
            {
                map[i] = n < chars.Length ? chars[n] : '#'; n++;
                var p = v.Pal[i];
                sb.AppendLine($"  {map[i]} = idx {i,3}  rgb({p[0],3},{p[1],3},{p[2],3})  #{p[0]:X2}{p[1]:X2}{p[2]:X2}  {cnt[i]} vox");
            }
        if (!layers) return sb.ToString();
        // group identical consecutive layers
        string prev = null; int from = 0;
        for (int y = 0; y <= v.Y; y++)
        {
            string cur = null;
            if (y < v.Y)
            {
                var l = new StringBuilder();
                for (int z = v.Z - 1; z >= 0; z--)
                {
                    for (int x = 0; x < v.X; x++) { byte c = v.V[x, y, z]; l.Append(c == 0 ? '.' : map[c]); }
                    l.AppendLine();
                }
                cur = l.ToString();
            }
            if (cur != prev)
            {
                if (prev != null)
                {
                    sb.AppendLine(from == y - 1 ? $"-- y {from} (rows: z from {v.Z - 1} down to 0, cols: x 0..{v.X - 1})" : $"-- y {from}..{y - 1}");
                    sb.Append(prev);
                }
                prev = cur; from = y;
            }
        }
        return sb.ToString();
    }

    public static void WritePng(string path, uint[] px, int w, int h)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(fs, "IHDR", ihdr);
        var raw = new MemoryStream();
        for (int y = 0; y < h; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < w; x++) { uint c = px[y * w + x]; raw.WriteByte((byte)(c >> 16)); raw.WriteByte((byte)(c >> 8)); raw.WriteByte((byte)c); }
        }
        var comp = new MemoryStream();
        using (var z = new ZLibStream(comp, CompressionLevel.Fastest, true)) raw.WriteTo(z);
        Chunk(fs, "IDAT", comp.ToArray());
        Chunk(fs, "IEND", new byte[0]);
    }
    static void BE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        Array.Copy(data, 0, td, 4, data.Length);
        s.Write(td);
        uint crc = 0xFFFFFFFF;
        foreach (byte b in td) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1; }
        var c = new byte[4]; BE(c, 0, crc ^ 0xFFFFFFFF); s.Write(c);
    }
}
