using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AutomaticChiselling;

public static partial class P
{
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            var inst = typeof(ModSettings).GetProperty("Instance").GetValue(null);
            var f = inst.GetType().GetProperty("MaxImportVoxels");
            if (f != null) f.SetValue(inst, 50_000_000L); else inst.GetType().GetField("MaxImportVoxels").SetValue(inst, 50_000_000L);
        }
        catch (Exception e) { Console.WriteLine("budget override failed: " + e.Message); }

        switch (args[0])
        {
            case "scan":
                {
                    // scan <dir> <out>: a sheet (png) and a description (txt) for each .acm
                    string dir = args[1], outDir = args[2];
                    Directory.CreateDirectory(outDir);
                    foreach (var file in Directory.GetFiles(dir, "*.acm", SearchOption.AllDirectories).OrderBy(s => s))
                    {
                        var v = Vol.FromAcm(file);
                        string name = Path.GetFileNameWithoutExtension(file);
                        Render.Sheet(v, Path.Combine(outDir, name + ".png"));
                        File.WriteAllText(Path.Combine(outDir, name + ".txt"), Render.Describe(v, true));
                        Console.WriteLine(name + ": " + Render.Describe(v, false).Split('\n')[0]);
                    }
                    return 0;
                }
            case "gen":
                return Gen(args.Skip(1).ToArray());
            case "carprof":
                {
                    // carprof <file.acm|gen:...> <out>: long axis along X, side view, cross-sections, profile numbers
                    var v0 = Vol.FromAcm(args[1]);
                    var v = v0.Z > v0.X ? Turn(v0) : v0;
                    string o = args[2];
                    int s = 4;
                    var secs = new List<(uint[] px, int w, int h)>();
                    foreach (double f in new[] { 0.04, 0.12, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.88, 0.96 })
                    {
                        int xs = (int)(f * v.X);
                        secs.Add(Render.Ortho(v, 4, s, (x, y, z) => x >= xs));   // looking along +X with everything before xs cut away
                    }
                    var side = Render.Ortho(v, 0, s);
                    var top = Render.Ortho(v, 2, s);
                    var sheet = Render.Col(side, top, Render.Row(secs.Take(6).ToArray()), Render.Row(secs.Skip(6).ToArray()));
                    Render.WritePng(o + ".png", sheet.px, sheet.w, sheet.h);
                    var sb = new StringBuilder();
                    sb.AppendLine($"L={v.X} H={v.Y} W={v.Z}");
                    sb.AppendLine("x%  top  topSide(|z|>0.4W)  bottom  halfW@max  halfW@top-3  colors at center top..down");
                    for (int x = 0; x < v.X; x += Math.Max(1, v.X / 40))
                    {
                        int topY = -1, topS = -1, bot = 999, hwMax = 0, hwT = 0;
                        for (int y = 0; y < v.Y; y++) for (int z = 0; z < v.Z; z++)
                            {
                                if (v[x, y, z] == 0) continue;
                                topY = Math.Max(topY, y); bot = Math.Min(bot, y);
                                double az = Math.Abs(z + 0.5 - v.Z / 2.0);
                                if (az > 0.4 * v.Z) topS = Math.Max(topS, y);
                                hwMax = Math.Max(hwMax, (int)Math.Ceiling(az));
                            }
                        for (int z = 0; z < v.Z; z++) if (topY >= 3 && v[x, topY - 3, z] != 0) hwT = Math.Max(hwT, (int)Math.Ceiling(Math.Abs(z + 0.5 - v.Z / 2.0)));
                        var cs = new StringBuilder();
                        for (int y = v.Y - 1; y >= 0; y--) { byte c = v[x, y, v.Z / 2]; cs.Append(c == 0 ? '.' : (char)('a' + Math.Min(25, c - 1))); }
                        sb.AppendLine($"{100.0 * x / v.X,4:0} {topY,4} {topS,4} {bot,4} {hwMax,4} {hwT,4}  {cs}");
                    }
                    File.WriteAllText(o + ".txt", sb.ToString());
                    return 0;
                }
            case "grid":
                return Grid(args.Skip(1).ToArray());
            case "poses":
                return Poses(args.Skip(1).ToArray());
            case "schem":
                {
                    // schem <file.json> <outDir>: whole set + every separate piece as sheet/txt/acm
                    var shape = Schem.Load(args[1], out var mats);
                    string od = args[2];
                    Directory.CreateDirectory(od);
                    for (int i = 0; i < mats.Count; i++) Console.WriteLine($"  {i + 1}: {mats[i]}");
                    var all = Vol.From(shape);
                    Render.Sheet(all, Path.Combine(od, "_all.png"));
                    int k = 0;
                    var isos = new List<(uint[] px, int w, int h)>();
                    foreach (var part in Schem.Parts(all, 40).Skip(1))
                    {
                        if (part.X > 100) continue;
                        isos.Add(Render.Iso(part, 2, 5));
                        isos.Add(Render.Iso(part, 0, 5));
                    }
                    var rws = new List<(uint[] px, int w, int h)>();
                    for (int i = 0; i < isos.Count; i += 6) rws.Add(Render.Row(isos.Skip(i).Take(6).ToArray()));
                    var gs = Render.Col(rws.ToArray());
                    Render.WritePng(Path.Combine(od, "_pieces.png"), gs.px, gs.w, gs.h);
                    foreach (var part in Schem.Parts(all, 40))
                    {
                        string nm = $"part{k++:00}";
                        Render.Sheet(part, Path.Combine(od, nm + ".png"));
                        File.WriteAllText(Path.Combine(od, nm + ".txt"), Render.Describe(part, true));
                        Console.WriteLine($"{nm}: at {part.OX},{part.OY},{part.OZ} " + Render.Describe(part, false).Split('\n')[0]);
                    }
                    return 0;
                }
        }
        return 2;
    }

    /// <summary>Swap X and Z so the long side runs along X.</summary>
    static Vol Turn(Vol a)
    {
        var b = new Vol { X = a.Z, Y = a.Y, Z = a.X, Pal = a.Pal, V = new byte[a.Z, a.Y, a.X] };
        for (int x = 0; x < a.X; x++) for (int y = 0; y < a.Y; y++) for (int z = 0; z < a.Z; z++) b.V[z, y, x] = a.V[x, y, z];
        return b;
    }
}
