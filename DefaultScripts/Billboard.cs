// ============================================================================
// Billboard — puts a picture (any model from autochisel/models: pixel art, or
// any model projected from a chosen side) on a billboard structure. Every
// size follows the picture: the frame, posts, catwalk, lamps and supports are
// fitted to its width and height. A second picture can go on the other face
// (V-shape, the back of a double-sided board, the back of an A-frame).
//
// The last used settings are remembered (autochisel/billboard_last.json).
//
// Coordinates: X = right, Y = up, Z = towards the viewer (the picture faces +Z).
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using AutomaticChiselling;
using Newtonsoft.Json;

public class BillboardGenerator : IShapeGenerator
{
    public string Name => "Billboard";
    public string DisplayName => Lang.L("Billboard", "Билборд");
    public string Description => Lang.L(
        "Billboard with a picture from autochisel/models: pixel art or any model projected from the chosen side. The structure is fitted to the picture size; the picture keeps its blocks.",
        "Билборд с картинкой из autochisel/models: пиксель-арт или любая модель в проекции с выбранной стороны. Конструкция подгоняется под размер картинки, блоки картинки сохраняются.");

    static readonly string[] TypeV  = { "Monopole", "TwoPosts", "VShape", "Rooftop", "Wall", "Trivision", "Pylon", "AFrame", "Hanging", "NoticeBoard" };
    static readonly string[] TypeEn = { "Monopole (one pole)", "Two posts", "V-shape", "Rooftop (truss)", "Wall mounted", "Trivision (prisms)", "Pylon", "A-frame (sidewalk)", "Hanging sign", "Notice board" };
    static readonly string[] TypeRu = { "Монопол (одна опора)", "На двух стойках", "V-образный", "Крышный (ферма)", "Настенный", "Тривижн (призмы)", "Пилон (стела)", "Штендер (домик)", "Вывеска на кронштейне", "Доска с крышей" };

    static readonly string[] StyleV  = { "Metal", "Wood", "Stone" };
    static readonly string[] StyleRu = { "Металл", "Дерево", "Камень" };

    // View ids: where the viewer stands. Auto = look at the thinnest side.
    static readonly string[] ViewV  = { "Auto", "South", "North", "East", "West", "Top", "Bottom" };
    static readonly string[] ViewEn = { "Auto (thinnest side)", "From south (+Z)", "From north (−Z)", "From east (+X)", "From west (−X)", "From above", "From below" };
    static readonly string[] ViewRu = { "Авто (тонкая сторона)", "С юга (+Z)", "С севера (−Z)", "С востока (+X)", "С запада (−X)", "Сверху", "Снизу" };

    const string Same = "(same)";
    const string NoFiles = "(no files)";

    public ShapeParameter[] Parameters
    {
        get
        {
            string[] files = PictureFiles();
            var filesLabels = (string[])files.Clone();
            if (files[0] == NoFiles) filesLabels[0] = Lang.L("(no files)", "(нет файлов)");
            var files2 = new string[files.Length + 1];
            var files2Labels = new string[files.Length + 1];
            files2[0] = Same;
            files2Labels[0] = Lang.L("(same as first)", "(как первая)");
            for (int i = 0; i < files.Length; i++) { files2[i + 1] = files[i]; files2Labels[i + 1] = filesLabels[i]; }

            Dictionary<string, string> last = LoadLast();
            return new[]
            {
                Drop(last, "picture", Lang.L("Picture (models/)", "Картинка (models/)"), files[0], files, filesLabels),
                Drop(last, "view", Lang.L("Projection view", "Вид проекции"), "Auto", ViewV, Lang.L(ViewEn, ViewRu)),
                Drop(last, "picture2", Lang.L("2nd picture: V / back side", "2-я картинка: V / обратная сторона"), Same, files2, files2Labels),
                Drop(last, "view2", Lang.L("2nd picture view", "Вид 2-й картинки"), "Auto", ViewV, Lang.L(ViewEn, ViewRu)),
                Drop(last, "type", Lang.L("Billboard type", "Вид билборда"), "Monopole", TypeV, Lang.L(TypeEn, TypeRu)),
                Drop(last, "style", Lang.L("Structure", "Конструкция"), "Metal", StyleV, Lang.L(StyleV, StyleRu)),
                Slider(last, "scale_pct", Lang.L("Picture scale, %", "Масштаб картинки, %"), 100, 1, 102400),
                Slider(last, "thickness", Lang.L("Picture thickness (voxels)", "Толщина картинки (вокс.)"), 1, 1, 1024),
                Slider(last, "frame", Lang.L("Frame width (0 = none)", "Ширина рамки (0 = нет)"), 2, 0, 4096),
                Slider(last, "height", Lang.L("Height above ground (0 = auto)", "Высота над землёй (0 = авто)"), 0, 0, 16384),
                Slider(last, "post", Lang.L("Post thickness (0 = auto)", "Толщина опор (0 = авто)"), 0, 0, 4096),
                Slider(last, "lean", Lang.L("Slope of V / A-frame (columns per step)", "Наклон V / штендера (столбцов на шаг)"), 2, 1, 16),
                Check(last, "double", Lang.L("Double-sided", "Двусторонний"), false),
                Check(last, "lamps", Lang.L("Lamps", "Прожекторы"), true),
                Check(last, "catwalk", Lang.L("Catwalk", "Площадка обслуживания"), true),
                Check(last, "mirror", Lang.L("Mirror picture", "Отразить картинку"), false),
            };
        }
    }

    // ---------------- remembered settings ----------------

    static readonly object lastLock = new object();
    static string LastPath => Path.Combine(ModPaths.Root, "billboard_last.json");

    static Dictionary<string, string> LoadLast()
    {
        try
        {
            lock (lastLock)
                if (File.Exists(LastPath))
                    return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(LastPath)) ?? new Dictionary<string, string>();
        }
        catch { }
        return new Dictionary<string, string>();
    }

    static void SaveLast(Dictionary<string, object> p)
    {
        try
        {
            var d = new Dictionary<string, string>();
            foreach (var kv in p) if (kv.Value != null) d[kv.Key] = kv.Value.ToString();
            string json = JsonConvert.SerializeObject(d, Formatting.Indented);
            lock (lastLock)
            {
                if (File.Exists(LastPath) && File.ReadAllText(LastPath) == json) return;
                File.WriteAllText(LastPath, json);
            }
        }
        catch { }
    }

    static ShapeParameter Drop(Dictionary<string, string> last, string id, string label, string def, string[] values, string[] labels)
    {
        if (last.TryGetValue(id, out string v) && Array.IndexOf(values, v) >= 0) def = v;
        else if (Array.IndexOf(values, def) < 0) def = values[0];
        return new ShapeParameter { Id = id, Label = label, Type = ParameterType.Dropdown, Default = def, DropdownValues = values, DropdownLabels = labels };
    }

    static ShapeParameter Slider(Dictionary<string, string> last, string id, string label, int def, int min, int max)
    {
        if (last.TryGetValue(id, out string v) && int.TryParse(v, out int n)) def = GeneratorTools.Clamp(n, min, max);
        return new ShapeParameter { Id = id, Label = label, Default = def, Min = min, Max = max };
    }

    static ShapeParameter Check(Dictionary<string, string> last, string id, string label, bool def)
    {
        if (last.TryGetValue(id, out string v) && bool.TryParse(v, out bool b)) def = b;
        return new ShapeParameter { Id = id, Label = label, Type = ParameterType.Checkbox, Default = def };
    }

    static string[] PictureFiles()
    {
        var list = new List<string>();
        try
        {
            // Every model, whichever format it is saved in (compact .chisel or .vox), subfolders included:
            // a model in a subfolder is listed by its path from models/ ("Фонтаны\fountain.chisel").
            foreach (string f in ModelFiles.GetAllRecursive())
                list.Add(ModelFiles.NameFromPath(f) + Path.GetExtension(f));
        }
        catch { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        if (list.Count == 0) list.Add(NoFiles);
        return list.ToArray();
    }

    // ------------------------------------------------------------------------
    // Picture loading: the model is projected onto a plane, the voxel nearest
    // to the viewer wins. One streamed pass over the file computes all six
    // views (so switching the view is instant); cached by file time.
    // ------------------------------------------------------------------------

    sealed class Picture
    {
        public int W, H;
        public byte[] Px;                 // source palette index per pixel, row 0 = bottom, 0 = empty
        public VoxColor[] Palette;
        public Dictionary<byte, string> Materials;
    }

    sealed class Projections
    {
        public Picture[] Views = new Picture[6];   // South, North, East, West, Top, Bottom
        public int Auto;
    }

    static readonly object cacheLock = new object();
    static readonly Dictionary<string, (long stamp, Projections pr)> cache = new Dictionary<string, (long, Projections)>(StringComparer.OrdinalIgnoreCase);

    static Picture LoadPicture(string fileName, string view)
    {
        string path = Path.Combine(ModPaths.Models, fileName ?? "");
        // A picture remembered under its old extension (a .vox since converted to .chisel) is found by its name.
        if (!string.IsNullOrEmpty(fileName) && !File.Exists(path))
            path = ModelFiles.Find(ModelName(fileName)) ?? path;
        if (string.IsNullOrEmpty(fileName) || !File.Exists(path))
            throw new InvalidOperationException(Lang.L(
                "Pick a picture: put a model (e.g. pixel art, .vox or .chisel) into autochisel/models.",
                "Выберите картинку: положите модель (пиксель-арт, .vox или .chisel) в autochisel/models."));

        long stamp = File.GetLastWriteTimeUtc(path).Ticks;
        Projections pr;
        lock (cacheLock)
        {
            if (cache.TryGetValue(path, out var c) && c.stamp == stamp) pr = c.pr;
            else
            {
                pr = ReadProjections(path);
                if (cache.Count >= 2) cache.Clear();   // two pictures at most: big models are heavy
                cache[path] = (stamp, pr);
            }
        }
        int idx = Array.IndexOf(ViewV, view) - 1;
        Picture src = pr.Views[idx < 0 ? pr.Auto : idx] ?? pr.Views[pr.Auto];
        // Materials are re-read every time: the player may have re-assigned blocks.
        return new Picture { W = src.W, H = src.H, Px = src.Px, Palette = src.Palette, Materials = ReadMaterials(ModelFiles.NameFromPath(path)) };
    }

    /// <summary>Model name of a picture file from the list: its path from models/ without the model extension.</summary>
    static string ModelName(string fileName)
    {
        return ModelFiles.IsModelFile(fileName) ? fileName.Substring(0, fileName.Length - Path.GetExtension(fileName).Length) : fileName;
    }

    static Projections ReadProjections(string path)
    {
        if (CompactModelFile.IsCompact(path)) return ReadCompactProjections(path);
        VoxFile vf = VoxFile.ReadLayout(path);
        if (vf.Models.Count == 0)
            throw new InvalidOperationException(Lang.L("The picture model is empty.", "Модель картинки пуста."));

        // Box of all nodes (from the layout), same voxel → game transform as the model loader:
        // game (x, y, z) = (vx - hx + WorldX, vz - hz + WorldZ, -(vy - hy + WorldY)).
        int ox = int.MaxValue, oy = int.MaxValue, oz = int.MaxValue, ex = int.MinValue, ey = int.MinValue, ez = int.MinValue;
        foreach (VoxModel m in vf.Models)
        {
            int hx = vf.IsBlockAligned ? 0 : m.SizeX / 2, hy = vf.IsBlockAligned ? 0 : m.SizeY / 2, hz = vf.IsBlockAligned ? 0 : m.SizeZ / 2;
            int x0 = -hx + m.WorldX, y0 = -hz + m.WorldZ, z1 = -(-hy + m.WorldY);
            ox = Math.Min(ox, x0); ex = Math.Max(ex, x0 + m.SizeX - 1);
            oy = Math.Min(oy, y0); ey = Math.Max(ey, y0 + m.SizeZ - 1);
            oz = Math.Min(oz, z1 - m.SizeY + 1); ez = Math.Max(ez, z1);
        }
        int NX = ex - ox + 1, NY = ey - oy + 1, NZ = ez - oz + 1;
        const long planeLimit = 64L * 1024 * 1024;
        if ((long)NX * NY > planeLimit || (long)NZ * NY > planeLimit || (long)NX * NZ > planeLimit)
            throw new InvalidOperationException(Lang.L("The picture model is too big.", "Модель картинки слишком большая."));

        // Six depth maps: XY (south: max z, north: min z), ZY (east: max x, west: min x), XZ (top: max y, bottom: min y).
        var cS = new byte[NX * NY]; var dS = Fill(NX * NY, int.MinValue);
        var cN = new byte[NX * NY]; var dN = Fill(NX * NY, int.MaxValue);
        var cE = new byte[NZ * NY]; var dE = Fill(NZ * NY, int.MinValue);
        var cW = new byte[NZ * NY]; var dW = Fill(NZ * NY, int.MaxValue);
        var cT = new byte[NX * NZ]; var dT = Fill(NX * NZ, int.MinValue);
        var cB = new byte[NX * NZ]; var dB = Fill(NX * NZ, int.MaxValue);

        // Stream the voxels straight from the file: a copied area can hold hundreds of millions.
        byte[] buf = new byte[1 << 20];
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
        {
            foreach (VoxModel m in vf.Models)
            {
                if (m.DataOffset < 0 || m.VoxelCount <= 0) continue;
                int hx = vf.IsBlockAligned ? 0 : m.SizeX / 2, hy = vf.IsBlockAligned ? 0 : m.SizeY / 2, hz = vf.IsBlockAligned ? 0 : m.SizeZ / 2;
                int bx = -hx + m.WorldX - ox, by = -hz + m.WorldZ - oy, bz = -(-hy + m.WorldY) - oz;
                fs.Position = m.DataOffset;
                long left = (long)m.VoxelCount * 4;
                while (left > 0)
                {
                    int want = (int)Math.Min(buf.Length, left);
                    int got = 0;
                    while (got < want)
                    {
                        int r = fs.Read(buf, got, want - got);
                        if (r <= 0) { left = 0; break; }
                        got += r;
                    }
                    left -= got;
                    for (int q = 0; q + 3 < got; q += 4)
                    {
                        byte c = buf[q + 3];
                        if (c == 0) continue;
                        int x = buf[q] + bx, y = buf[q + 2] + by, z = bz - buf[q + 1];
                        int k = y * NX + x;
                        if (z > dS[k]) { dS[k] = z; cS[k] = c; }
                        if (z < dN[k]) { dN[k] = z; cN[k] = c; }
                        k = y * NZ + z;
                        if (x > dE[k]) { dE[k] = x; cE[k] = c; }
                        if (x < dW[k]) { dW[k] = x; cW[k] = c; }
                        k = z * NX + x;
                        if (y > dT[k]) { dT[k] = y; cT[k] = c; }
                        if (y < dB[k]) { dB[k] = y; cB[k] = c; }
                    }
                }
            }
        }

        return MakeViews(cS, cN, cE, cW, cT, cB, NX, NY, NZ, vf.Palette);
    }

    /// <summary>Same six views from a compact (.chisel) model: its voxels are already in game coordinates.</summary>
    static Projections ReadCompactProjections(string path)
    {
        CompactModelFile.Info info = CompactModelFile.ReadInfo(path);
        if (info.VoxelCount <= 0)
            throw new InvalidOperationException(Lang.L("The picture model is empty.", "Модель картинки пуста."));
        int ox = info.MinX, oy = info.MinY, oz = info.MinZ;
        int NX = info.MaxX - ox + 1, NY = info.MaxY - oy + 1, NZ = info.MaxZ - oz + 1;
        const long planeLimit = 64L * 1024 * 1024;
        if ((long)NX * NY > planeLimit || (long)NZ * NY > planeLimit || (long)NX * NZ > planeLimit)
            throw new InvalidOperationException(Lang.L("The picture model is too big.", "Модель картинки слишком большая."));

        var cS = new byte[NX * NY]; var dS = Fill(NX * NY, int.MinValue);
        var cN = new byte[NX * NY]; var dN = Fill(NX * NY, int.MaxValue);
        var cE = new byte[NZ * NY]; var dE = Fill(NZ * NY, int.MinValue);
        var cW = new byte[NZ * NY]; var dW = Fill(NZ * NY, int.MaxValue);
        var cT = new byte[NX * NZ]; var dT = Fill(NX * NZ, int.MinValue);
        var cB = new byte[NX * NZ]; var dB = Fill(NX * NZ, int.MaxValue);

        CompactModelFile.Visit(path, delegate (int vx, int vy, int vz, byte c)
        {
            if (c == 0) return;
            int x = vx - ox, y = vy - oy, z = vz - oz;
            int k = y * NX + x;
            if (z > dS[k]) { dS[k] = z; cS[k] = c; }
            if (z < dN[k]) { dN[k] = z; cN[k] = c; }
            k = y * NZ + z;
            if (x > dE[k]) { dE[k] = x; cE[k] = c; }
            if (x < dW[k]) { dW[k] = x; cW[k] = c; }
            k = z * NX + x;
            if (y > dT[k]) { dT[k] = y; cT[k] = c; }
            if (y < dB[k]) { dB[k] = y; cB[k] = c; }
        });

        var palette = new VoxColor[256];
        for (int i = 0; i < 256; i++)
        {
            byte[] p = info.Palette[i];
            palette[i] = new VoxColor(p[0], p[1], p[2], p[3]);
        }
        return MakeViews(cS, cN, cE, cW, cT, cB, NX, NY, NZ, palette);
    }

    static Projections MakeViews(byte[] cS, byte[] cN, byte[] cE, byte[] cW, byte[] cT, byte[] cB, int NX, int NY, int NZ, VoxColor[] palette)
    {
        var pr = new Projections();
        // Picture u goes right, v goes up, as the viewer sees it.
        pr.Views[0] = Crop(cS, NX, NY, false, false, palette);   // south: right = +X
        pr.Views[1] = Crop(cN, NX, NY, true,  false, palette);   // north: right = -X
        pr.Views[2] = Crop(cE, NZ, NY, true,  false, palette);   // east:  right = -Z
        pr.Views[3] = Crop(cW, NZ, NY, false, false, palette);   // west:  right = +Z
        pr.Views[4] = Crop(cT, NX, NZ, false, true,  palette);   // top:   right = +X, up = north
        pr.Views[5] = Crop(cB, NX, NZ, true,  true,  palette);   // below: right = -X, up = north
        if (pr.Views[0] == null)
            throw new InvalidOperationException(Lang.L("The picture model is empty.", "Модель картинки пуста."));

        // Thinnest real extent decides the automatic view.
        int sx = pr.Views[0].W, sy = pr.Views[0].H, sz = pr.Views[3].W;
        pr.Auto = sy < Math.Min(sx, sz) ? 4 : (sx <= sz ? 3 : 0);
        return pr;
    }

    static int[] Fill(int n, int v)
    {
        var a = new int[n];
        Array.Fill(a, v);
        return a;
    }

    /// <summary>Plane (a across, b along) → picture cropped to its pixels, with optional flips.</summary>
    static Picture Crop(byte[] plane, int NA, int NB, bool flipA, bool flipB, VoxColor[] palette)
    {
        int a0 = int.MaxValue, a1 = -1, b0 = int.MaxValue, b1 = -1;
        for (int b = 0; b < NB; b++)
            for (int a = 0; a < NA; a++)
                if (plane[b * NA + a] != 0)
                {
                    if (a < a0) a0 = a; if (a > a1) a1 = a;
                    if (b < b0) b0 = b; if (b > b1) b1 = b;
                }
        if (a1 < 0) return null;
        int W = a1 - a0 + 1, H = b1 - b0 + 1;
        var px = new byte[W * H];
        for (int b = b0; b <= b1; b++)
            for (int a = a0; a <= a1; a++)
            {
                int u = flipA ? a1 - a : a - a0;
                int v = flipB ? b1 - b : b - b0;
                px[v * W + u] = plane[b * NA + a];
            }
        return new Picture { W = W, H = H, Px = px, Palette = palette };
    }

    /// <summary>The blocks of the model's colours (assigned, or the ones it came with): they are kept inside the model file.</summary>
    static Dictionary<byte, string> ReadMaterials(string modelName)
    {
        try
        {
            return ModelMaterials.Assigned(modelName);
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Resizes a picture to w × h. Shrinking keeps the most common colour of each area (a pixel stays
    /// empty when most of its area is empty), so pixel art does not fall apart; growing repeats pixels.
    /// </summary>
    static Picture Resize(Picture p, int w, int h)
    {
        if (w == p.W && h == p.H) return p;
        var px = new byte[w * h];
        var count = new int[256];
        var touched = new List<int>();
        for (int v = 0; v < h; v++)
        {
            int sy0 = (int)((long)v * p.H / h), sy1 = Math.Max(sy0 + 1, (int)((long)(v + 1) * p.H / h));
            for (int u = 0; u < w; u++)
            {
                int sx0 = (int)((long)u * p.W / w), sx1 = Math.Max(sx0 + 1, (int)((long)(u + 1) * p.W / w));
                if (sx1 - sx0 == 1 && sy1 - sy0 == 1)
                {
                    px[v * w + u] = p.Px[sy0 * p.W + sx0];
                    continue;
                }
                int empty = 0, total = 0;
                for (int sy = sy0; sy < sy1; sy++)
                    for (int sx = sx0; sx < sx1; sx++)
                    {
                        total++;
                        byte c = p.Px[sy * p.W + sx];
                        if (c == 0) { empty++; continue; }
                        if (count[c]++ == 0) touched.Add(c);
                    }
                byte best = 0; int bestN = 0;
                foreach (int c in touched)
                {
                    if (count[c] > bestN) { bestN = count[c]; best = (byte)c; }
                    count[c] = 0;
                }
                touched.Clear();
                px[v * w + u] = empty * 2 > total ? (byte)0 : best;
            }
        }
        return new Picture { W = w, H = h, Px = px, Palette = p.Palette, Materials = p.Materials };
    }

    // ------------------------------------------------------------------------

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        SaveLast(p);
        string type = p.GetString("type", "Monopole");
        bool dbl = p.GetBool("double", false);

        Picture a = LoadPicture(p.GetString("picture", ""), p.GetString("view", "Auto"));
        Picture b = a;
        bool needsSecond = type == "VShape" || type == "AFrame" || dbl;
        string file2 = p.GetString("picture2", Same);
        if (needsSecond && file2 != Same && !string.IsNullOrEmpty(file2))
            b = LoadPicture(file2, p.GetString("view2", "Auto"));

        var builder = new Builder(a, b, p);
        switch (type)
        {
            case "TwoPosts":    builder.Posted(2, false); break;
            case "VShape":      builder.VShape(); break;
            case "Rooftop":     builder.Rooftop(); break;
            case "Wall":        builder.Wall(); break;
            case "Trivision":   builder.Posted(2, true); break;
            case "Pylon":       builder.Pylon(); break;
            case "AFrame":      builder.AFrame(); break;
            case "Hanging":     builder.Hanging(); break;
            case "NoticeBoard": builder.NoticeBoard(); break;
            default:            builder.Posted(1, false); break;
        }
        return builder.Shape;
    }

    sealed class Builder
    {
        public readonly GeneratedShape Shape = GeneratedShape.Sparse();

        // Pictures A (front) and B (second face), resized; pixels map to shape slots.
        readonly Picture picA, picB;
        byte[] slotA, slotB;
        readonly int t, f, lip, bp, lean, hParam, postParam;
        readonly bool mirror, dbl, lamps, walk;
        readonly string type;

        // Structure palette slots.
        byte FRAME, POST, BACK, WALK, LAMP, ROOF, CHAIN, SLAT;

        readonly int W, H;      // picture area in voxels (the bigger of the two pictures)
        readonly int PW, PH;    // panel with frame

        public Builder(Picture a, Picture b, Dictionary<string, object> p)
        {
            type = p.GetString("type", "Monopole");
            // Old saves have an integer "scale" multiplier instead of the percentage.
            int pct = p.ContainsKey("scale_pct") ? p.GetInt("scale_pct", 100) : p.GetInt("scale", 1) * 100;
            pct = GeneratorTools.Clamp(pct, 1, 102400);
            // no picture side over 16384 voxels (1024 blocks)
            int longest = Math.Max(Math.Max(a.W, a.H), Math.Max(b.W, b.H));
            pct = Math.Min(pct, Math.Max(100, (int)(16384L * 100 / Math.Max(1, longest))));
            t = GeneratorTools.Clamp(p.GetInt("thickness", 1), 1, 1024);
            f = GeneratorTools.Clamp(p.GetInt("frame", 2), 0, 4096);
            lean = GeneratorTools.Clamp(p.GetInt("lean", 2), 1, 16);
            hParam = GeneratorTools.Clamp(p.GetInt("height", 0), 0, 16384);
            postParam = GeneratorTools.Clamp(p.GetInt("post", 0), 0, 4096);
            mirror = p.GetBool("mirror", false);
            dbl = p.GetBool("double", false);
            lamps = p.GetBool("lamps", true);
            walk = p.GetBool("catwalk", true);
            lip = f > 0 ? 1 : 0;
            bp = 1;

            int Scaled(int n) => Math.Max(1, (int)Math.Round(n * pct / 100.0));
            int wa = Scaled(a.W), ha = Scaled(a.H);
            int wb = b == a ? wa : Scaled(b.W), hb = b == a ? ha : Scaled(b.H);
            W = Math.Max(wa, wb);
            H = Math.Max(ha, hb);
            PW = W + 2 * f;
            PH = H + 2 * f;

            // The panel is most of the model; the structure adds roughly a quarter.
            long estimate = (long)PW * PH * (dbl ? 2 * t + bp : t + bp) * (type == "VShape" || type == "AFrame" ? 2 : 1) * 5 / 4;
            GeneratorTools.CheckVoxelBudget(estimate);

            picA = Resize(a, wa, ha);
            picB = b == a ? picA : Resize(b, wb, hb);
            BuildPalette(p.GetString("style", "Metal"));
        }

        void BuildPalette(string style)
        {
            // Colours of both pictures, most used first. Same colour + same block = one slot.
            // A model holds 255 colours; 8 go to the structure.
            var keyCount = new Dictionary<string, long>();
            var keyColour = new Dictionary<string, (VoxColor c, string mat)>();
            string[] KeysOf(Picture pic)
            {
                var keys = new string[256];
                var counts = new long[256];
                foreach (byte c in pic.Px) if (c != 0) counts[c]++;
                for (int i = 1; i < 256; i++)
                {
                    if (counts[i] == 0) continue;
                    VoxColor col = pic.Palette[i];
                    string mat = null;
                    if (pic.Materials != null && pic.Materials.TryGetValue((byte)i, out string code) && !string.IsNullOrEmpty(code)) mat = code;
                    string key = col.R + "," + col.G + "," + col.B + "|" + mat;
                    keys[i] = key;
                    keyCount[key] = (keyCount.TryGetValue(key, out long n) ? n : 0) + counts[i];
                    keyColour[key] = (col, mat);
                }
                return keys;
            }
            string[] keysA = KeysOf(picA);
            string[] keysB = picB == picA ? keysA : KeysOf(picB);

            var used = new List<string>(keyCount.Keys);
            used.Sort((x, y) => keyCount[y].CompareTo(keyCount[x]));
            const int structureSlots = 8;
            int keep = Math.Min(used.Count, 255 - structureSlots);
            var slotOfKey = new Dictionary<string, byte>();
            Shape.Materials = new Dictionary<byte, string>();
            byte next = 1;
            for (int k = 0; k < keep; k++)
            {
                var (col, mat) = keyColour[used[k]];
                slotOfKey[used[k]] = next;
                Shape.Palette[next] = new byte[] { col.R, col.G, col.B, 255 };
                if (mat != null) Shape.Materials[next] = mat;
                next++;
            }
            for (int k = keep; k < used.Count; k++)
            {
                VoxColor c = keyColour[used[k]].c;
                string best = used[0]; long bestD = long.MaxValue;
                for (int q = 0; q < keep; q++)
                {
                    VoxColor o = keyColour[used[q]].c;
                    long d = (long)(c.R - o.R) * (c.R - o.R) + (long)(c.G - o.G) * (c.G - o.G) + (long)(c.B - o.B) * (c.B - o.B);
                    if (d < bestD) { bestD = d; best = used[q]; }
                }
                slotOfKey[used[k]] = slotOfKey[best];
            }
            if (Shape.Materials.Count == 0) Shape.Materials = null;

            byte[] Slots(string[] keys)
            {
                var s = new byte[256];
                for (int i = 1; i < 256; i++) if (keys[i] != null) s[i] = slotOfKey[keys[i]];
                return s;
            }
            slotA = Slots(keysA);
            slotB = picB == picA ? slotA : Slots(keysB);

            byte[][] cols;
            switch (style)
            {
                case "Wood":
                    cols = new[] {
                        new byte[] { 104, 70, 40 }, new byte[] { 124, 86, 52 }, new byte[] { 72, 50, 32 }, new byte[] { 142, 106, 66 },
                        new byte[] { 250, 205, 95 }, new byte[] { 140, 52, 36 }, new byte[] { 46, 46, 50 }, new byte[] { 112, 76, 46 } };
                    break;
                case "Stone":
                    cols = new[] {
                        new byte[] { 160, 158, 150 }, new byte[] { 134, 130, 122 }, new byte[] { 92, 90, 86 }, new byte[] { 168, 164, 156 },
                        new byte[] { 250, 225, 140 }, new byte[] { 84, 84, 96 }, new byte[] { 50, 50, 55 }, new byte[] { 120, 118, 112 } };
                    break;
                default:
                    cols = new[] {
                        new byte[] { 58, 62, 68 }, new byte[] { 122, 126, 132 }, new byte[] { 40, 42, 46 }, new byte[] { 92, 96, 102 },
                        new byte[] { 250, 232, 150 }, new byte[] { 110, 50, 40 }, new byte[] { 50, 50, 55 }, new byte[] { 82, 86, 92 } };
                    break;
            }
            byte Slot(byte[] rgb)
            {
                byte sl = next++;
                Shape.Palette[sl] = new byte[] { rgb[0], rgb[1], rgb[2], 255 };
                return sl;
            }
            FRAME = Slot(cols[0]); POST = Slot(cols[1]); BACK = Slot(cols[2]); WALK = Slot(cols[3]);
            LAMP = Slot(cols[4]); ROOF = Slot(cols[5]); CHAIN = Slot(cols[6]); SLAT = Slot(cols[7]);
        }

        // ---------------- primitives ----------------

        /// <summary>Box, min inclusive, max exclusive; corners may come in any order.</summary>
        void Box(int x0, int y0, int z0, int x1, int y1, int z1, byte slot)
        {
            if (x1 < x0) { int a = x0; x0 = x1; x1 = a; }
            if (y1 < y0) { int a = y0; y0 = y1; y1 = a; }
            if (z1 < z0) { int a = z0; z0 = z1; z1 = a; }
            Shape.FillBox(x0, y0, z0, x1, y1, z1, slot);
        }

        /// <summary>Straight bar of th×th×th cubes from one point to another.</summary>
        void Line(int x0, int y0, int z0, int x1, int y1, int z1, int th, byte slot)
        {
            int n = Math.Max(Math.Abs(x1 - x0), Math.Max(Math.Abs(y1 - y0), Math.Abs(z1 - z0)));
            for (int i = 0; i <= n; i++)
            {
                double k = n == 0 ? 0 : (double)i / n;
                int x = x0 + (int)Math.Round((x1 - x0) * k);
                int y = y0 + (int)Math.Round((y1 - y0) * k);
                int z = z0 + (int)Math.Round((z1 - z0) * k);
                Shape.FillBox(x, y, z, x + th, y + th, z + th, slot);
            }
        }

        /// <summary>Pixel (u, v) of the picture area as seen by the viewer; a smaller picture is centred.</summary>
        byte Pixel(int u, int v, bool flip, bool second)
        {
            if (u < 0 || v < 0 || u >= W || v >= H) return 0;
            Picture pic = second ? picB : picA;
            if (flip ^ mirror) u = W - 1 - u;
            u -= (W - pic.W) / 2;
            v -= (H - pic.H) / 2;
            if (u < 0 || v < 0 || u >= pic.W || v >= pic.H) return 0;
            byte src = pic.Px[v * pic.W + u];
            return src == 0 ? (byte)0 : (second ? slotB : slotA)[src];
        }

        /// <summary>Depth of a panel (frame lip + picture + backing [+ picture + lip]).</summary>
        int Depth(bool both) => both ? lip + t + bp + t + lip : lip + t + bp;

        /// <summary>
        /// Picture panel PW × PH at (x0, y0). zF(i, j) is the outermost layer of column (i, j);
        /// dir = +1 faces +Z (layers go to -Z), -1 faces -Z. extraCore adds backing depth per column.
        /// frontIsB puts the second picture on the front face (the first one then goes on the back).
        /// </summary>
        void Panel(int x0, int y0, Func<int, int, int> zF, int dir, bool both, Func<int, int> extraCore = null, int picPlus = 0, bool frontIsB = false)
        {
            // picPlus: extra picture layers, so the steps of a sloped panel show the picture, not the backing.
            int D = Depth(both) + picPlus;
            int pt = t + picPlus;
            for (int i = 0; i < PW; i++)
            {
                int extra = extraCore != null ? extraCore(i) : 0;
                for (int j = 0; j < PH; j++)
                {
                    int z = zF(i, j);
                    int x = x0 + i, y = y0 + j;
                    if (i < f || j < f || i >= PW - f || j >= PH - f)
                    {
                        Column(x, y, z, dir, 0, D, FRAME);
                        continue;
                    }
                    int k = lip;
                    byte c = Pixel(i - f, j - f, dir < 0, frontIsB);
                    if (c != 0) Column(x, y, z, dir, k, pt, c);
                    k += pt;
                    Column(x, y, z, dir, k, bp, BACK);
                    if (extra > 0) Column(x, y, z, dir, k + bp, extra, SLAT);
                    k += bp;
                    if (both)
                    {
                        byte cb = Pixel(i - f, j - f, dir > 0, !frontIsB);
                        if (cb != 0) Column(x, y, z, dir, k, pt, cb);
                    }
                }
            }
        }

        /// <summary>Fills layers [from, from+len) of a column that starts at z and goes against dir.</summary>
        void Column(int x, int y, int z, int dir, int from, int len, byte slot)
        {
            if (len <= 0) return;
            int a = z - dir * from;
            int b = z - dir * (from + len - 1);
            Shape.FillBox(x, y, Math.Min(a, b), x + 1, y + 1, Math.Max(a, b) + 1, slot);
        }

        int Height(int auto) => hParam > 0 ? hParam : auto;

        int Post(int auto) => postParam > 0 ? postParam : auto;

        int AutoPost => GeneratorTools.Clamp(Math.Min(PW, PH) / 12, 2, 16);

        /// <summary>Gooseneck lamps over the top edge. zFront(i) = front of the panel at column i.</summary>
        void Lamps(int x0, int width, int topY, Func<int, int> zFront, int D, bool back)
        {
            if (!lamps) return;
            int n = Math.Max(1, width / 32);
            int arm = GeneratorTools.Clamp(PH / 6, 3, 12);
            for (int q = 0; q < n; q++)
            {
                int li = (2 * q + 1) * width / (2 * n);
                int lx = x0 + li;
                int zf = zFront(li);
                int zb = zf - D + 1;
                int zm = zf - (D - 1) / 2;
                Box(lx, topY, zm, lx + 1, topY + 4, zm + 1, FRAME);
                Box(lx, topY + 3, zm, lx + 1, topY + 4, zf + arm + 1, FRAME);
                Box(lx - 1, topY + 1, zf + arm - 1, lx + 2, topY + 3, zf + arm + 2, LAMP);
                if (back)
                {
                    Box(lx, topY + 3, zb - arm, lx + 1, topY + 4, zm + 1, FRAME);
                    Box(lx - 1, topY + 1, zb - arm - 1, lx + 2, topY + 3, zb - arm + 2, LAMP);
                }
            }
        }

        /// <summary>Service platform with a railing in front of the panel bottom (and behind it when double-sided).</summary>
        void Catwalk(int x0, int width, int y, int zFront, int zBack, bool back)
        {
            if (!walk) return;
            int cw = GeneratorTools.Clamp(PH / 8, 4, 12);
            int z0 = back ? zBack - cw : zBack;
            Box(x0, y - 1, z0, x0 + width, y, zFront + cw + 1, WALK);
            Railing(x0, width, y, zFront + cw);
            if (back) Railing(x0, width, y, zBack - cw);
        }

        void Railing(int x0, int width, int y, int z)
        {
            int rh = 4;
            for (int x = x0; x < x0 + width; x += 8) Box(x, y, z, x + 1, y + rh, z + 1, WALK);
            Box(x0 + width - 1, y, z, x0 + width, y + rh, z + 1, WALK);
            Box(x0, y + rh, z, x0 + width, y + rh + 1, z + 1, WALK);
        }

        void Footing(int x0, int z0, int px, int pz)
        {
            Box(x0 - 1, 0, z0 - 1, x0 + px + 1, 2, z0 + pz + 1, POST);
        }

        // ---------------- billboard types ----------------

        /// <summary>Monopole (1 pole), two-post billboard (2), trivision (2 + prisms).</summary>
        public void Posted(int poles, bool prisms)
        {
            bool both = dbl && !prisms;
            int D = Depth(both);
            int h = Height(poles == 1 ? Math.Max(48, PH * 3 / 4) : Math.Max(32, PH / 2));
            int p = Post(poles == 1 ? AutoPost * 3 / 2 : AutoPost);

            Func<int, int> extra = null;
            Func<int, int, int> zFront = (i, j) => 0;
            int maxExtra = 0;
            if (prisms)
            {
                // Triangular slats behind the picture; the joints between them are set back one voxel.
                int k = GeneratorTools.Clamp(PW / 12, 3, 16);
                maxExtra = (k - 1) / 2 + 1;
                extra = i =>
                {
                    if (i < f || i >= PW - f) return 0;
                    int il = (i - f) % k;
                    return 1 + Math.Min(il, k - 1 - il);
                };
                zFront = (i, j) => (i > f && i < PW - f && (i - f) % k == 0) ? -1 : 0;
            }

            Panel(0, h, zFront, 1, both, extra);
            int zb = -(D - 1);

            var xs = new List<int>();
            if (poles == 1 || PW < p * 6) xs.Add(PW / 2 - p / 2);
            else { xs.Add(PW / 4 - p / 2); xs.Add(PW * 3 / 4 - p / 2); }

            int pz0, pz1, top;
            if (!both)
            {
                int behind = zb - maxExtra - 1;
                for (int r = 1; r <= 3; r += 2)
                {
                    int yy = h + PH * r / 4;
                    Box(0, yy, behind - 1, PW, yy + 2, behind + 1, FRAME);
                }
                pz0 = behind - 1 - p; pz1 = behind - 1;
                top = h + PH * 3 / 4 + 2;
            }
            else
            {
                int zc = -(D - 1) / 2;
                pz0 = zc - p / 2; pz1 = pz0 + p;
                top = h;
                Box(0, h - 2, zb, PW, h, 1, FRAME);
            }
            foreach (int px in xs)
            {
                Box(px, 0, pz0, px + p, top, pz1, POST);
                Footing(px, pz0, p, pz1 - pz0);
            }
            if (walk)
            {
                Catwalk(0, PW, h, 0, zb, both);
                // Ladder up the side of the first pole.
                int lx = xs[0] + p, zm = (pz0 + pz1) / 2;
                Box(lx + 1, 2, zm - 2, lx + 2, h, zm - 1, WALK);
                Box(lx + 1, 2, zm + 1, lx + 2, h, zm + 2, WALK);
                for (int y = 4; y < h - 1; y += 3) Box(lx + 1, y, zm - 1, lx + 2, y + 1, zm + 1, WALK);
            }
            Lamps(0, PW, h + PH, i => 0, D, both);
        }

        /// <summary>Two faces in a V on one pole: the apex is at the back, both faces look forward. The right face shows the 2nd picture.</summary>
        public void VShape()
        {
            int D = Depth(false) + 1;
            int h = Height(Math.Max(48, PH * 3 / 4));
            int p = Post(AutoPost * 3 / 2);
            Func<int, int> leftZ = i => -(i / lean);
            Func<int, int> rightZ = i => -((PW - 1 - i) / lean);

            Panel(0, h, (i, j) => leftZ(i), 1, false, null, 1);
            Panel(PW, h, (i, j) => rightZ(i), 1, false, null, 1, frontIsB: true);

            int apexBack = leftZ(PW - 1) - D + 1;
            // Stringers along the back of each face.
            for (int r = 1; r <= 3; r += 2)
            {
                int yy = h + PH * r / 4;
                Line(0, yy, leftZ(0) - D - 1, PW - 1, yy, leftZ(PW - 1) - D - 1, 2, FRAME);
                Line(PW, yy, rightZ(0) - D - 1, 2 * PW - 2, yy, rightZ(PW - 1) - D - 1, 2, FRAME);
            }
            int px = PW - p / 2, pz1 = apexBack - 2, pz0 = pz1 - p;
            Box(px, 0, pz0, px + p, h + PH * 3 / 4 + 2, pz1, POST);
            Box(px, h + PH * 3 / 4, pz1, px + p, h + PH * 3 / 4 + 2, apexBack + 1, FRAME);
            Box(px, h + PH / 4, pz1, px + p, h + PH / 4 + 2, apexBack + 1, FRAME);
            Footing(px, pz0, p, p);
            Lamps(0, PW, h + PH, leftZ, D, false);
            Lamps(PW, PW, h + PH, rightZ, D, false);
        }

        /// <summary>Panel on a roof, held by triangular trusses behind it.</summary>
        public void Rooftop()
        {
            int D = Depth(false);
            int h = Height(Math.Max(6, PH / 6));
            int leg = Math.Max(2, Post(AutoPost) / 2);
            Panel(0, h, (i, j) => 0, 1, false);
            int zb = -(D - 1) - 1;          // first free layer behind the panel
            int top = h + PH - 2;
            int depth = Math.Max(8, (h + PH) / 2);
            int zBackLeg = zb - depth;

            int n = Math.Max(2, PW / 24 + 1);
            for (int q = 0; q < n; q++)
            {
                int x = (PW - leg) * q / (n - 1);
                Box(x, 0, zb - leg + 1, x + leg, top + 1, zb + 1, POST);                 // front leg
                Line(x, 0, zBackLeg, x, top - leg, zb - leg + 1, leg, POST);              // diagonal brace
                Line(x, 0, zBackLeg, x, 0, zb, leg, POST);                                // bottom tie
                Line(x, h, zBackLeg + (zb - zBackLeg) * h / Math.Max(1, top), x, h, zb, leg, POST); // middle tie
            }
            for (int r = 1; r <= 3; r += 2)
            {
                int yy = h + PH * r / 4;
                Box(0, yy, zb - leg - 1, PW, yy + 2, zb - leg + 1, FRAME);
            }
            Box(0, 0, zBackLeg, PW, leg, zBackLeg + leg, POST);
            Box(0, 0, zb - leg + 1, PW, leg, zb + 1, POST);
            Catwalk(0, PW, h, 0, -(D - 1), false);
            Lamps(0, PW, h + PH, i => 0, D, false);
        }

        /// <summary>Wallscape: the panel on short standoffs, flat against a wall.</summary>
        public void Wall()
        {
            int D = Depth(false);
            int h = hParam;
            Panel(0, h, (i, j) => 0, 1, false);
            int zb = -(D - 1);
            int n = Math.Max(2, PW / 24 + 1);
            for (int q = 0; q < n; q++)
            {
                int x = (PW - 2) * q / (n - 1);
                Box(x, h + f, zb - 2, x + 2, h + PH - f, zb, FRAME);
            }
            Lamps(0, PW, h + PH, i => 0, D, false);
        }

        /// <summary>Pylon: the panel on a wide column with a plinth and a cornice.</summary>
        public void Pylon()
        {
            int D = Depth(dbl);
            int h = Height(Math.Max(24, PH / 2));
            Panel(0, h, (i, j) => 0, 1, dbl);
            int zc = -(D - 1) / 2;
            int bw = Math.Max(Post(AutoPost) * 2, PW / 3);
            int bd = D + 4;
            int x0 = PW / 2 - bw / 2;
            int z0 = zc - bd / 2;
            Box(x0, 2, z0, x0 + bw, h, z0 + bd, POST);
            Box(x0 - 2, 0, z0 - 2, x0 + bw + 2, 2, z0 + bd + 2, BACK);
            Box(x0 - 1, h - 2, z0 - 1, x0 + bw + 1, h, z0 + bd + 1, FRAME);
            Box(-1, h + PH, -(D - 1) - 1, PW + 1, h + PH + 2, 2, FRAME);
            Lamps(0, PW, h + PH + 2, i => 0, D, dbl);
        }

        /// <summary>Sidewalk A-frame: two leaning panels hinged at the top; the back one shows the 2nd picture.</summary>
        public void AFrame()
        {
            int D = Depth(false) + 1;
            int h = Height(Math.Max(4, PH / 6));
            int la = lean + 2;   // A-frames are steep
            Func<int, int> zf = j => D - 1 + (int)Math.Floor((PH - 1 - j) / (double)la);   // j may be negative (legs)
            Panel(0, h, (i, j) => zf(j), 1, false, null, 1);
            Panel(0, h, (i, j) => -zf(j) - 1, -1, false, null, 1, frontIsB: true);
            int fl = Math.Max(2, f);
            for (int y = 0; y < h; y++)
            {
                int z = zf(y - h);
                Box(0, y, z - D + 1, fl, y + 1, z + 1, FRAME);
                Box(PW - fl, y, z - D + 1, PW, y + 1, z + 1, FRAME);
                Box(0, y, -z - 1, fl, y + 1, -z - 1 + D, FRAME);
                Box(PW - fl, y, -z - 1, PW, y + 1, -z - 1 + D, FRAME);
            }
            Box(0, h + PH, -2, PW, h + PH + 1, 2, FRAME);
            // Spreader bar between the legs.
            int sy = Math.Max(1, h / 2);
            Box(0, sy, -zf(sy - h), fl, sy + 1, zf(sy - h), CHAIN);
            Box(PW - fl, sy, -zf(sy - h), PW, sy + 1, zf(sy - h), CHAIN);
        }

        /// <summary>Shop sign hanging on chains from an arm on a post.</summary>
        public void Hanging()
        {
            int D = Depth(dbl);
            int h = Height(Math.Max(32, PH / 3));
            int p = Post(Math.Max(3, AutoPost));
            Panel(0, h, (i, j) => 0, 1, dbl);
            int zc = -(D - 1) / 2;
            int chain = GeneratorTools.Clamp(PH / 8, 3, 16);
            int ay = h + PH + chain;
            int gap = Math.Max(2, p);
            int px0 = -gap - p, px1 = -gap;
            int pz0 = zc - p / 2, pz1 = pz0 + p;

            Box(px0, 0, pz0, px1, ay + 4, pz1, POST);
            Box(px0 - 1, ay + 4, pz0 - 1, px1 + 1, ay + 5, pz1 + 1, POST);          // cap
            Footing(px0, pz0, p, p);
            Box(px1, ay, zc - 1, PW + 2, ay + 2, zc + 1, FRAME);                    // arm
            Box(PW + 1, ay - 1, zc - 1, PW + 3, ay + 3, zc + 1, FRAME);             // arm end
            int br = Math.Min(PW / 2, Math.Max(3, ay / 3));
            Line(px1, ay - br, zc - 1, px1 + br, ay - 1, zc - 1, 2, FRAME);         // brace

            foreach (int cx in new[] { f + 1, PW - f - 2 })
            {
                for (int y = h + PH; y < ay; y++)
                {
                    if ((y - h - PH) % 3 == 1) Box(cx, y, zc - 1, cx + 1, y + 1, zc + 2, CHAIN);
                    else Box(cx, y, zc, cx + 1, y + 1, zc + 1, CHAIN);
                }
            }
        }

        /// <summary>Notice board: the panel between two posts under a small gable roof.</summary>
        public void NoticeBoard()
        {
            int D = Depth(dbl);
            int h = Height(Math.Max(16, PH / 4));
            int p = Post(Math.Max(2, AutoPost));
            Panel(0, h, (i, j) => 0, 1, dbl);
            int zc = -(D - 1) / 2;
            int ry = h + PH + 2;
            int pz0 = zc - p / 2, pz1 = pz0 + p;
            foreach (int px in new[] { -p, PW })
            {
                Box(px, 0, pz0, px + p, ry, pz1, POST);
                Footing(px, pz0, p, p);
            }
            Box(-p, h - 2, zc - 1, PW + p, h, zc + 1, POST);           // bottom shelf beam
            Box(-p, ry - 2, zc - 1, PW + p, ry, zc + 1, POST);         // top beam

            int R = D / 2 + Math.Max(3, PH / 10);
            int rx0 = -p - 2, rx1 = PW + p + 2;
            for (int d = 0; d <= R; d++)
            {
                int yy = ry + (R - d) / 2;
                Box(rx0, yy, zc + d, rx1, yy + 2, zc + d + 1, ROOF);
                Box(rx0, yy, zc - d - 1, rx1, yy + 2, zc - d, ROOF);
            }
            Box(rx0, ry + R / 2 + 1, zc - 1, rx1, ry + R / 2 + 3, zc + 1, FRAME); // ridge
        }
    }
}
