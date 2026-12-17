using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AutomaticChiselling;

public static partial class P
{
    static readonly Dictionary<string, Func<IShapeGenerator>> Gens = new()
    {
        ["bonsai"] = () => new BonsaiGenerator(),
        ["sofa"] = () => new SofaGenerator(),
        ["bed"] = () => new BedGenerator(),
        ["lamp"] = () => new LampGenerator(),
        ["table"] = () => new TableGenerator(),
        ["fountain"] = () => new FountainGenerator(),
        ["wood"] = () => new WoodFurnitureGenerator(),
        ["tv"] = () => new TvGenerator(),
        ["fence"] = () => new FenceGenerator(),
        ["street"] = () => new StreetLampGenerator(),
        ["chandelier"] = () => new ChandelierGenerator(),
        ["player"] = () =>
        {
            StatuePoseGenerator.SeraphFile ??= @"D:\Vintage Story\Vintagestory Official\assets\game\shapes\entity\humanoid\seraph-faceless.json";
            return new PlayerStand();
        },
        ["model"] = () => new ModelStand(),
    };

    /// <summary>GameModel with path=&lt;a game shape .json&gt;: the shape is turned into a look file first.</summary>
    class ModelStand : IShapeGenerator
    {
        readonly GameModelGenerator g = new GameModelGenerator();
        public string Name => g.Name;
        public string DisplayName => g.DisplayName;
        public string Description => g.Description;
        // "path" (a game shape file) is the stand's own: the game's picker needs a running game
        public ShapeParameter[] Parameters => g.Parameters.Where(x => x.Id != "item")
            .Append(new ShapeParameter { Id = "path", Type = ParameterType.TextInput, Default = "" }).ToArray();
        static readonly Dictionary<string, string> files = new();
        public GeneratedShape Generate(Dictionary<string, object> p)
        {
            string path = p.TryGetValue("path", out object o) ? o as string : null;
            if (string.IsNullOrEmpty(path)) path = @"D:\Vintage Story\Vintagestory Official\assets\survival\shapes\block\metal\anvil\iron.json";
            // a ready look file (fake-look.json of the player stand) goes in as it is: tests proto proportions
            if (Path.GetFileName(path).StartsWith("fake-look", StringComparison.OrdinalIgnoreCase)) files[path] = path;
            if (!files.TryGetValue(path, out string look))
            {
                look = Path.Combine(Path.GetTempPath(), "model-look-" + files.Count + ".json");
                File.WriteAllText(look, Newtonsoft.Json.JsonConvert.SerializeObject(FakeLook.FromShapeFile(path)));
                files[path] = look;
            }
            var q = new Dictionary<string, object>(p) { ["source"] = "path", ["path"] = look };
            return g.Generate(q);
        }
    }

    /// <summary>PlayerStatue with a look built from game assets (env LOOK = FakeLook spec) instead of a captured player.</summary>
    class PlayerStand : IShapeGenerator
    {
        readonly PlayerStatueGenerator g = new PlayerStatueGenerator();
        static string file;
        public string Name => g.Name;
        public string DisplayName => g.DisplayName;
        public string Description => g.Description;
        public ShapeParameter[] Parameters => g.Parameters;
        public GeneratedShape Generate(Dictionary<string, object> p)
        {
            if (file == null)
            {
                string spec = Environment.GetEnvironmentVariable("LOOK") ?? "wear=upperbody/longsleeve,lowerbody/pants7,foot/high-leather-boots,head/broadbrim,shoulder/cape";
                file = Path.Combine(Path.GetTempPath(), "fake-look.json");
                File.WriteAllText(file, Newtonsoft.Json.JsonConvert.SerializeObject(FakeLook.Build(spec)));
            }
            var q = new Dictionary<string, object>(p);
            string who = q.TryGetValue("who", out object w) ? w as string : null;
            if (who == null || !File.Exists(who)) q["who"] = file;
            return g.Generate(q);
        }
    }

    /// <summary>gen &lt;generator&gt; &lt;out&gt; [key=value ...]: one sheet + txt; gen &lt;generator&gt; fuzz: many random parameter sets.</summary>
    static int Gen(string[] a)
    {
        var g = Gens[a[0]]();
        if (a[1] == "fuzz") return Fuzz(g, a.Length > 2 ? int.Parse(a[2]) : 300);
        string outPath = a[1];
        var p = new Dictionary<string, object>();
        foreach (var kv in a.Skip(2))
        {
            int e = kv.IndexOf('=');
            string k = kv.Substring(0, e), val = kv.Substring(e + 1);
            var def = g.Parameters.FirstOrDefault(q => q.Id == k);
            if (def == null) { Console.WriteLine("unknown parameter " + k); return 2; }
            p[k] = def.Type == ParameterType.Slider ? int.Parse(val) : def.Type == ParameterType.Checkbox ? (object)(val == "1" || val == "true") : val;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var s = g.Generate(p);
        long ms = sw.ElapsedMilliseconds;
        // GENONLY=1: just the generator (with DOTNET_GCHeapHardLimit this checks the generator's own memory)
        if (Environment.GetEnvironmentVariable("GENONLY") == "1") { Console.WriteLine($"{Path.GetFileName(outPath)}: {ms} ms; solid {s.CountSolid():N0}"); return 0; }
        var v = Vol.From(s);
        Render.Sheet(v, outPath + ".png");
        File.WriteAllText(outPath + ".txt", Render.Describe(v, true));
        Console.WriteLine($"{Path.GetFileName(outPath)}: {ms} ms; " + Render.Describe(v, false).Replace("\n", " | "));
        Islands(v);
        if (Environment.GetEnvironmentVariable("SEATS") == "1") Seats(v);
        return 0;
    }

    /// <summary>
    /// Block-aligned models: empty 16^3 cells a game lantern could take. Standing: the top row of the block below
    /// covers x,z 4..11; hanging: the bottom row of the block above covers 7..8 (game lantern.json attachment areas).
    /// </summary>
    static void Seats(Vol v)
    {
        int Get(int x, int y, int z)
        {
            x -= v.OX; y -= v.OY; z -= v.OZ;
            return x < 0 || y < 0 || z < 0 || x >= v.X || y >= v.Y || z >= v.Z ? 0 : v.V[x, y, z];
        }
        int F(int a) => (int)Math.Floor(a / 16.0);
        var list = new List<string>();
        for (int bx = F(v.OX) - 1; bx <= F(v.OX + v.X - 1) + 1; bx++)
            for (int by = Math.Max(0, F(v.OY) - 1); by <= F(v.OY + v.Y - 1) + 1; by++)
                for (int bz = F(v.OZ) - 1; bz <= F(v.OZ + v.Z - 1) + 1; bz++)
                {
                    int x0 = bx * 16, y0 = by * 16, z0 = bz * 16;
                    bool empty = true;
                    for (int x = 0; x < 16 && empty; x++) for (int y = 0; y < 16 && empty; y++) for (int z = 0; z < 16 && empty; z++)
                                if (Get(x0 + x, y0 + y, z0 + z) != 0) empty = false;
                    if (!empty) continue;
                    bool up = true, down = true;
                    for (int x = 4; x <= 11; x++) for (int z = 4; z <= 11; z++) if (Get(x0 + x, y0 - 1, z0 + z) == 0) up = false;
                    for (int x = 7; x <= 8; x++) for (int z = 7; z <= 8; z++) if (Get(x0 + x, y0 + 16, z0 + z) == 0) down = false;
                    if (up) list.Add($"stand {bx},{by},{bz}");
                    if (down) list.Add($"hang {bx},{by},{bz}");
                }
        Console.WriteLine($"  seats: {list.Count} | " + string.Join(" | ", list));
    }

    /// <summary>Lists face-connected parts other than the biggest one (floating bits).</summary>
    static int Islands(Vol v, bool quiet = false)
    {
        var seen = new bool[v.X, v.Y, v.Z];
        var parts = new List<(int n, int x, int y, int z, byte c)>();
        var st = new Stack<(int, int, int)>();
        for (int x = 0; x < v.X; x++) for (int y = 0; y < v.Y; y++) for (int z = 0; z < v.Z; z++)
                {
                    if (seen[x, y, z] || v.V[x, y, z] == 0) continue;
                    int n = 0; st.Push((x, y, z)); seen[x, y, z] = true;
                    while (st.Count > 0)
                    {
                        var (a, b, c) = st.Pop(); n++;
                        foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
                        {
                            int p = a + dx, q = b + dy, r = c + dz;
                            if (p < 0 || q < 0 || r < 0 || p >= v.X || q >= v.Y || r >= v.Z || seen[p, q, r] || v.V[p, q, r] == 0) continue;
                            seen[p, q, r] = true; st.Push((p, q, r));
                        }
                    }
                    parts.Add((n, x + v.OX, y + v.OY, z + v.OZ, v.V[x, y, z]));
                }
        parts.Sort((a, b) => b.n.CompareTo(a.n));
        if (!quiet) Console.WriteLine($"  parts: {parts.Count}" + string.Concat(parts.Skip(1).Take(8).Select(q => $" | {q.n} vox at {q.x},{q.y},{q.z} col {q.c}")));
        return parts.Count;
    }

    /// <summary>grid &lt;generator&gt; &lt;out.png&gt; "k=v;k=v" ...: front iso views of several variants on one sheet.</summary>
    static int Grid(string[] a)
    {
        var g = Gens[a[0]]();
        var imgs = new List<(uint[] px, int w, int h)>();
        int cell = a.Length > 3 && a[2].StartsWith("cell=") ? int.Parse(a[2].Substring(5)) : 330;
        foreach (var set in a.Skip(2).Where(s => !s.StartsWith("cell=")))
        {
            if (set.StartsWith("acm:"))
            {
                var ex = Vol.FromAcm(set.Substring(4));
                if (ex.Z > ex.X) ex = Turn(ex);
                int sz0 = Math.Max(ex.X + ex.Z, ex.Y * 2);
                imgs.Add(Render.Iso(ex, 2, Math.Max(1, Math.Min(8, cell * 2 / Math.Max(1, sz0)))));
                continue;
            }
            var p = new Dictionary<string, object>();
            foreach (var kv in set.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int e = kv.IndexOf('=');
                string k = kv.Substring(0, e), val = kv.Substring(e + 1);
                var def = g.Parameters.First(q => q.Id == k);
                p[k] = def.Type == ParameterType.Slider ? int.Parse(val) : def.Type == ParameterType.Checkbox ? (object)(val == "1" || val == "true") : val;
            }
            var v = Vol.From(g.Generate(p));
            int sz = Math.Max(v.X + v.Z, v.Y * 2);
            int aa = Math.Max(1, Math.Min(8, cell * 2 / Math.Max(1, sz)));
            imgs.Add(Render.Iso(v, 2, aa));
        }
        var rows = new List<(uint[] px, int w, int h)>();
        for (int i = 0; i < imgs.Count; i += 4) rows.Add(Render.Row(imgs.Skip(i).Take(4).ToArray()));
        var sheet = Render.Col(rows.ToArray());
        Render.WritePng(a[1], sheet.px, sheet.w, sheet.h);
        return 0;
    }

    /// <summary>
    /// poses &lt;generator&gt; &lt;out.png&gt; [cell=N] [cols=N] "k=v;k=v" ...: per set the front iso view, the front and the
    /// side elevation (for figures that face +Z, like the statues).
    /// </summary>
    static int Poses(string[] a)
    {
        var g = Gens[a[0]]();
        int cell = 6, cols = 2;
        var tiles = new List<(uint[] px, int w, int h)>();
        foreach (var set in a.Skip(2))
        {
            if (set.StartsWith("cell=")) { cell = int.Parse(set.Substring(5)); continue; }
            if (set.StartsWith("cols=")) { cols = int.Parse(set.Substring(5)); continue; }
            var p = new Dictionary<string, object>();
            foreach (var kv in set.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int e = kv.IndexOf('=');
                string k = kv.Substring(0, e), val = kv.Substring(e + 1);
                var def = g.Parameters.First(q => q.Id == k);
                p[k] = def.Type == ParameterType.Slider ? int.Parse(val) : def.Type == ParameterType.Checkbox ? (object)(val == "1" || val == "true") : val;
            }
            Vol v;
            try { v = Vol.From(g.Generate(p)); }
            catch (Exception ex) { Console.WriteLine(set + ": " + ex.Message); continue; }
            int big = Math.Max(v.X, Math.Max(v.Y, v.Z));
            int s = Math.Max(1, cell * 34 / Math.Max(1, big));
            int ia = Math.Max(1, cell * 40 / Math.Max(1, v.X + v.Z + v.Y));
            tiles.Add(Render.Row(Render.Iso(v, 0, ia), Render.Ortho(v, 3, s), Render.Ortho(v, 1, s)));
            Console.WriteLine($"{set}: {v.X}x{v.Y}x{v.Z}");
        }
        var rows = new List<(uint[] px, int w, int h)>();
        for (int i = 0; i < tiles.Count; i += cols) rows.Add(Render.Row(tiles.Skip(i).Take(cols).ToArray()));
        var sheet = Render.Col(rows.ToArray());
        Render.WritePng(a[1], sheet.px, sheet.w, sheet.h);
        return 0;
    }

    static int Fuzz(IShapeGenerator g, int runs)
    {
        var rnd = new Random(12345);
        int fails = 0, budget = 0, loose = 0;
        for (int r = 0; r < runs; r++)
        {
            var p = new Dictionary<string, object>();
            foreach (var q in g.Parameters)
            {
                switch (q.Type)
                {
                    case ParameterType.Slider:
                        {
                            int lo = q.Min, hi = Math.Min(q.Max, Math.Max(q.Min, (int)q.Default * 3));
                            // "0 = auto" sliders: auto half the time, otherwise anything up to the max
                            if (Convert.ToInt32(q.Default) == 0 && q.Max > 0) { lo = 1; hi = q.Max; if (rnd.Next(2) == 0) { p[q.Id] = 0; break; } }
                            int pick = rnd.Next(4);
                            p[q.Id] = pick == 0 ? lo : pick == 1 ? hi : rnd.Next(lo, hi + 1);
                            break;
                        }
                    case ParameterType.Checkbox: p[q.Id] = rnd.Next(2) == 0; break;
                    case ParameterType.Dropdown: p[q.Id] = q.DropdownValues[rnd.Next(q.DropdownValues.Length)]; break;
                    default: p[q.Id] = q.Default; break;
                }
            }
            try
            {
                var s = g.Generate(p);
                if (s.CountSolid() == 0) { fails++; Console.WriteLine("EMPTY " + Str(p)); }
                // FUZZPARTS=1: also report models that fall apart into separate pieces
                else if (Environment.GetEnvironmentVariable("FUZZPARTS") == "1")
                {
                    int np = Islands(Vol.From(s), true);
                    if (np > 1) { loose++; if (loose <= 40) Console.WriteLine($"PARTS {np} {Str(p)}"); }
                }
            }
            catch (InvalidOperationException e) when (GeneratorTools.MentionsVoxelLimit(e.Message)) { budget++; }
            catch (Exception e) { fails++; Console.WriteLine($"FAIL {Str(p)}: {e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n')[0]}"); }
        }
        Console.WriteLine($"{g.Name}: runs={runs} fails={fails}" + (budget > 0 ? $" over-voxel-limit={budget}" : "") + (loose > 0 ? $" in-pieces={loose}" : ""));
        return fails == 0 ? 0 : 1;
    }

    static string Str(Dictionary<string, object> p) => string.Join(" ", p.Select(kv => kv.Key + "=" + kv.Value));
}
