// ============================================================================
//  Column.cs  —  column / pillar library for the AutoChisel Model Browser.
//
//  Pick a PRESET for an instant look; tweak size & material with the sliders.
//  Every style slider/dropdown has an "Auto" (or value -1) that inherits the
//  preset — set a real value to override just that one thing. Preset = "Custom"
//  drives everything from the sliders.
//
//  PRESETS (15 distinct silhouettes):
//    Simple Round / Simple Square ...... clean modern posts, minimal trim
//    Tuscan / Doric / Ionic / Corinthian  classical orders (flutes + capitals)
//    Roman Pier ........................ square pier with sunken panels
//    Octagon Post ...................... 8-sided stepped post
//    Fluted Modern ..................... straight fluted cylinder
//    Romanesque ....................... thick shaft, cushion capital
//    Solomonic / Barley Twist .......... spiral / twisted shafts
//    Banded Drum ...................... stacked drum sections
//    Tapered Pillar ................... strong cone taper
//
//  MATERIALS (palette — each index is remapped to a block in Material Mapping):
//    "1 — Single"  one material everywhere
//    "3 — Parts"   base · shaft · capital
//    "5 — Full"    plinth · base · shaft · flute · capital  (flutes get their
//                  own material — e.g. stone base, marble shaft, gold flutes)
// ============================================================================

using System;
using System.Collections.Generic;
using AutomaticChiselling;

public class Column : IShapeGenerator
{
    public string Name => "Column / Pillar";
    public string DisplayName => Lang.L("Column / Pillar", "Колонна / столб");
    public string Description => Lang.L(
        "Column & pillar library. Pick a Preset, then set size & material. Taper/" +
        "Flutes/Twist at -1 and dropdowns at Auto follow the preset; give them a value " +
        "to override. 'Base/Capital width %' is a direct dial: 0 = same as the shaft, " +
        "higher = wider. 'Straight shaft' = perfect cylinder (no taper). Flutes need a " +
        "Round or Octagon section.",
        "Библиотека колонн и столбов. Выберите пресет, затем задайте размер и материалы. " +
        "Сужение/каннелюры/закрутка = -1 и списки «Авто» берутся из пресета; задайте значение, " +
        "чтобы переопределить. «Ширина базы/капители %»: 0 = как ствол, больше = шире. " +
        "«Прямой ствол» = идеальный цилиндр без сужения. Каннелюрам нужно круглое или " +
        "восьмиугольное сечение.");

    static readonly string[] PresetV = { "Custom", "Simple Round", "Simple Square", "Tuscan", "Doric", "Ionic",
        "Corinthian", "Roman Pier", "Octagon Post", "Fluted Modern", "Romanesque",
        "Solomonic", "Spiral Stripe", "Barley Twist", "Banded Drum", "Tapered Pillar" };
    static readonly string[] PresetR = { "Свой", "Простая круглая", "Простая квадратная", "Тосканская", "Дорическая", "Ионическая",
        "Коринфская", "Римский пилон", "Восьмигранный столб", "Современная с каннелюрами", "Романская",
        "Соломонова", "Спиральная полоса", "Витая", "Барабанная", "Сужающийся столб" };
    static readonly string[] SectionV = { "Auto", "Round", "Square", "Octagon", "Hexagon" };
    static readonly string[] SectionR = { "Авто", "Круглое", "Квадратное", "Восьмиугольное", "Шестиугольное" };
    static readonly string[] FluteV = { "Auto", "Groove", "Stripe", "Reed" };
    static readonly string[] FluteR = { "Авто", "Желобки", "Полосы", "Валики" };
    static readonly string[] BaseV = { "Auto", "None", "Plinth", "Disc", "Stepped", "Simple", "Attic" };
    static readonly string[] BaseR = { "Авто", "Нет", "Плинт", "Диск", "Ступенчатая", "Простая", "Аттическая" };
    static readonly string[] CapV = { "Auto", "None", "Flat", "Disc", "Stepped", "Tuscan", "Doric", "Ionic", "Corinthian", "Cushion" };
    static readonly string[] CapR = { "Авто", "Нет", "Плоская", "Диск", "Ступенчатая", "Тосканская", "Дорическая", "Ионическая", "Коринфская", "Кубическая" };
    static readonly string[] MatV = { "1 — Single", "3 — Parts", "5 — Full" };
    static readonly string[] MatR = { "1 — Один", "3 — Части", "5 — Все" };

    // palette indices (1..255, 0 = empty)
    const byte M_PLINTH = 1, M_BASE = 2, M_SHAFT = 3, M_FLUTE = 4, M_CAPITAL = 5;

    // profile element kinds
    const int K_STRAIGHT = 0, K_SLAB = 1, K_CONE = 2, K_ECHINUS = 3, K_BELL = 4, K_BEAD = 5, K_SCOTIA = 6;

    // ----------------------------------------------------------------------
    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "preset", Label = Lang.L("Preset", "Пресет"), Default = "Simple Round",
            Type = ParameterType.Dropdown, DropdownValues = PresetV, DropdownLabels = Lang.L(PresetV, PresetR) },

        new ShapeParameter { Id = "height",   Label = Lang.L("Height", "Высота"),                Default = 90, Min = 12, Max = 16384 },
        new ShapeParameter { Id = "diameter", Label = Lang.L("Shaft diameter", "Диаметр ствола"), Default = 16, Min = 4,  Max = 16384 },
        new ShapeParameter { Id = "section",  Label = Lang.L("Cross-section", "Сечение"),        Default = "Auto",
            Type = ParameterType.Dropdown, DropdownValues = SectionV, DropdownLabels = Lang.L(SectionV, SectionR) },

        new ShapeParameter { Id = "taper", Label = Lang.L("Taper % (-1 auto)", "Сужение % (-1 авто)"), Default = -1, Min = -1, Max = 60 },
        new ShapeParameter { Id = "straight", Label = Lang.L("Straight shaft (no taper)", "Прямой ствол (без сужения)"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "flutes", Label = Lang.L("Flutes (-1 auto)", "Каннелюры (-1 авто)"), Default = -1, Min = -1, Max = 32 },
        new ShapeParameter { Id = "fluteStyle", Label = Lang.L("Flute style", "Вид каннелюр"), Default = "Auto",
            Type = ParameterType.Dropdown, DropdownValues = FluteV, DropdownLabels = Lang.L(FluteV, FluteR) },
        new ShapeParameter { Id = "twist", Label = Lang.L("Twist x10 (-1 auto)", "Закрутка x10 (-1 авто)"), Default = -1, Min = -1, Max = 40 },

        new ShapeParameter { Id = "baseStyle", Label = Lang.L("Base style", "Вид базы"), Default = "Auto",
            Type = ParameterType.Dropdown, DropdownValues = BaseV, DropdownLabels = Lang.L(BaseV, BaseR) },
        new ShapeParameter { Id = "baseFlare", Label = Lang.L("Base width % (0 = shaft, + wider)", "Ширина базы % (0 = как ствол)"), Default = 30, Min = 0, Max = 120 },

        new ShapeParameter { Id = "capStyle", Label = Lang.L("Capital style", "Вид капители"), Default = "Auto",
            Type = ParameterType.Dropdown, DropdownValues = CapV, DropdownLabels = Lang.L(CapV, CapR) },
        new ShapeParameter { Id = "capFlare", Label = Lang.L("Capital width % (0 = shaft, + wider)", "Ширина капители % (0 = как ствол)"), Default = 35, Min = 0, Max = 150 },

        new ShapeParameter { Id = "hollow",  Label = Lang.L("Hollow shaft", "Полый ствол"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "matMode", Label = Lang.L("Materials", "Материалы"), Default = "3 — Parts",
            Type = ParameterType.Dropdown, DropdownValues = MatV, DropdownLabels = Lang.L(MatV, MatR) },
    };

    // ---- resolved config ----
    int _section, _flutes, _bands, _H, _baseH, _capH, _shaftBottom, _shaftTop, _shaftH;
    string _fluteStyle, _baseStyle, _capStyle, _matMode;
    int _detail;   // size of the small details (bands, neck, leaves): 1 up to a 40-voxel shaft, then grows with it
    float _fluteDepth, _shaftR, _baseR, _capR, _taper, _twistTurns, _c;
    bool _entasis, _hollow, _neck, _panels;

    // profile arrays (per height)
    float[] _R; int[] _SEC; byte[] _MAT; bool[] _FLU;

    // capital extras
    bool _wantVolutes, _wantLeaves; int _volY0, _volY1, _leafY0, _leafY1;

    // ======================================================================
    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        // --- read raw params ---
        int    height   = p.GetInt("height", 90);
        int    diameter = p.GetInt("diameter", 16);
        string sectionS = p.GetString("section", "Auto");
        int    taperU   = p.GetInt("taper", -1);
        bool   straight = p.GetBool("straight", false);
        int    flutesU  = p.GetInt("flutes", -1);
        string fStyleU  = p.GetString("fluteStyle", "Auto");
        int    twistU   = p.GetInt("twist", -1);
        string baseU    = p.GetString("baseStyle", "Auto");
        int    bFlareU  = p.GetInt("baseFlare", 30);
        string capU     = p.GetString("capStyle", "Auto");
        int    cFlareU  = p.GetInt("capFlare", 35);
        _hollow         = p.GetBool("hollow", false);
        _matMode        = p.GetString("matMode", "3 — Parts");
        string preset   = p.GetString("preset", "Simple Round");

        // --- preset table ---
        Pre pr = GetPreset(preset);

        // --- resolve (user value wins over preset; -1 / "Auto" = inherit) ---
        _section    = sectionS == "Auto" ? pr.sec : SectionIdx(sectionS);
        _taper      = Clamp(taperU  < 0 ? pr.taper  : taperU, 0, 60);
        if (straight) _taper = 0f; // perfect uniform cylinder, overrides preset/slider
        _flutes     = Clamp(flutesU < 0 ? pr.flutes : flutesU, 0, 32);
        _fluteStyle = fStyleU == "Auto" ? pr.fStyle : fStyleU;
        _fluteDepth = Clamp(pr.fDepth, 4, 60);
        _twistTurns = Clamp(twistU < 0 ? pr.twist : twistU, 0, 40) / 10f;
        _baseStyle  = baseU == "Auto" ? pr.baseStyle : baseU;
        _capStyle   = capU  == "Auto" ? pr.capStyle  : capU;
        _entasis    = pr.ent;
        _neck       = pr.neck;
        _panels     = pr.panels;
        _bands      = pr.bands;

        // Width is a direct slider now: 0 = same as the shaft, higher = wider.
        // (No preset/auto override, no negatives — the preset only picks the style.)
        int baseFlare = Clamp(bFlareU, 0, 120);
        int capFlare  = Clamp(cFlareU, 0, 150);
        int baseHpct  = pr.bH;
        int capHpct   = pr.cH;

        _H      = Clamp(height, 12, 16384);
        _shaftR = Math.Max(2f, diameter / 2f);

        // Keep flutes readable: each one needs ~4 voxels of arc, else it turns
        // into noise. Real columns have 20-24 because they are metres wide; at
        // game scale that count only fits on a thick shaft.
        int fluteCap = Math.Max(4, (int)(1.5f * _shaftR));
        if (_flutes > fluteCap) _flutes = fluteCap;

        _baseR  = _shaftR * (1f + baseFlare / 100f);
        _capR   = _shaftR * (1f + capFlare  / 100f);

        bool hasBase = _baseStyle != "None";
        bool hasCap  = _capStyle  != "None";

        // --- grid width (conservative: square slabs reach r*sqrt2) ---
        float shaftExt = Ext(_section) * _shaftR;
        float baseExt  = hasBase ? 1.41421356f * _baseR : 0f;
        float capExt   = hasCap  ? 1.41421356f * _capR : 0f;
        float reqHalf  = Math.Max(shaftExt, Math.Max(baseExt, capExt)) + 2f;
        int   W        = Math.Max(5, (int)Math.Ceiling(reqHalf * 2f) + 1);
        _detail = Math.Max(1, (int)Math.Round(_shaftR / 20f));

        // --- vertical split ---
        _baseH = hasBase ? Math.Max(2, (int)Math.Round(_H * (double)baseHpct / 100.0)) : 0;
        _capH  = hasCap  ? Math.Max(3, (int)Math.Round(_H * (double)capHpct  / 100.0)) : 0;
        if (_baseH + _capH > _H - 6)
        {
            int avail = Math.Max(2, _H - 6);
            double ratio = (double)avail / (_baseH + _capH);
            _baseH = (int)Math.Floor(_baseH * ratio);
            _capH  = (int)Math.Floor(_capH  * ratio);
        }
        _shaftBottom = _baseH;
        _shaftTop    = _H - _capH;
        _shaftH      = _shaftTop - _shaftBottom;
        if (_shaftH < 1) { _shaftTop = _H; _capH = 0; _shaftH = _shaftTop - _shaftBottom; }
        _c = (W - 1) / 2f;

        // --- build the per-height profile ---
        _R = new float[_H]; _SEC = new int[_H]; _MAT = new byte[_H]; _FLU = new bool[_H];
        for (int y = 0; y < _H; y++) _R[y] = -1f;
        _wantVolutes = _wantLeaves = false;

        BuildBase();
        BuildShaft();
        BuildCap();

        GeneratorTools.CheckVoxelBudget(EstimateSolid());

        // --- rasterise ---
        // 16-voxel-high slabs in parallel; only the cells that hold something take memory.
        var shape = GeneratedShape.Sparse();
        bool[] used = new bool[6];
        bool stripe = _fluteStyle == "Stripe";
        byte shaftMat = Mat("shaft"), fluteMat = Mat("flute"), panelMat = Mat("base"), stripeMat = (_matMode[0] == '1') ? M_SHAFT : M_FLUTE;
        float fd = _fluteDepth / 100f * _shaftR;
        float wall = Math.Max(2f, _shaftR * 0.35f);
        int cellsW = (W + 15) / 16;
        object merge = new object();

        System.Threading.Tasks.Parallel.For(0, (_H + 15) / 16, cy =>
        {
            var cells = new Dictionary<int, byte[]>();
            var seen = new bool[6];
            for (int y = cy * 16; y < Math.Min(_H, cy * 16 + 16); y++)
            {
                float r = _R[y];
                if (r <= 0f) continue;
                int   sec  = _SEC[y];
                byte  baseColor = _MAT[y];
                bool  fl   = _FLU[y] && _flutes > 0 && (sec == 0 || sec == 2);
                bool  hollow = _hollow && y >= _shaftBottom && y < _shaftTop;
                bool  panel = _panels && sec == 1 && y > _shaftBottom + 1 && y < _shaftTop - 1;

                float tw = _twistTurns * 6.2831853f * (_H > 1 ? (float)y / (_H - 1) : 0f);
                float cs = (float)Math.Cos(tw), sn = (float)Math.Sin(tw);

                // the section turned any way stays inside this half width
                float ext = r * 1.4143f + 1f;
                int lo = Math.Max(0, (int)Math.Floor(_c - ext)), hi = Math.Min(W - 1, (int)Math.Ceiling(_c + ext));
                float sure = r - fd - 2f;                 // closer to the axis than this no flute reaches

                for (int x = lo; x <= hi; x++)
                {
                    float dx = x - _c;
                    byte[] cell = null; int cellAt = -1;
                    for (int z = lo; z <= hi; z++)
                    {
                        float dz = z - _c;
                        float rx = dx * cs - dz * sn;
                        float rz = dx * sn + dz * cs;

                        float d     = Dist(rx, rz, sec);
                        if (d > r) continue;
                        if (hollow && d < sure - wall) continue;
                        float rSurf = r;
                        byte  color = baseColor;

                        if (fl && !stripe && !hollow && d < sure) color = shaftMat;
                        else if (fl)
                        {
                            double ph   = Math.Atan2(rz, rx) / 6.2831853 * _flutes;
                            float  frac = (float)(ph - Math.Floor(ph));
                            if (stripe)
                            {
                                // flat colour bands, no carving — needs its own colour to
                                // read, so it stays distinct even in "3 — Parts" mode.
                                int seg = (int)Math.Floor(ph);
                                color = (((seg % 2) + 2) % 2 == 1) ? stripeMat : shaftMat;
                            }
                            else if (_fluteStyle == "Reed")
                            {
                                float core = r - fd;
                                float rib  = 0.5f + 0.5f * (float)Math.Cos(6.2831853 * frac);
                                rSurf = core + fd * rib;
                                color = (d > core + 0.3f) ? fluteMat : shaftMat;
                            }
                            else // Groove
                            {
                                float g = 0.5f - 0.5f * (float)Math.Cos(6.2831853 * frac);
                                rSurf = r - fd * g;
                                bool outer = (r - d) < fd + 1.5f;
                                color = (outer && frac > 0.25f && frac < 0.75f) ? fluteMat : shaftMat;
                            }
                        }

                        // sunken panels on square piers
                        if (panel && Math.Min(Math.Abs(rx), Math.Abs(rz)) < rSurf * 0.62f)
                        {
                            rSurf -= 1.0f * _detail;
                            if (d <= rSurf) color = panelMat;
                        }

                        if (d > rSurf || (hollow && d < rSurf - wall)) continue;
                        int at = (x >> 4) * cellsW + (z >> 4);
                        if (at != cellAt)
                        {
                            if (!cells.TryGetValue(at, out cell)) cells[at] = cell = new byte[4096];
                            cellAt = at;
                        }
                        cell[((x & 15) * 16 + (y & 15)) * 16 + (z & 15)] = color;
                        seen[color] = true;
                    }
                }
            }
            lock (merge)
            {
                foreach (var kv in cells) shape.SetCell(kv.Key / cellsW, cy, kv.Key % cellsW, kv.Value);
                for (int i = 0; i < seen.Length; i++) used[i] |= seen[i];
            }
        });

        if (_wantVolutes) AddVolutes(shape, W, used);
        if (_wantLeaves)  AddLeaves(shape, W, used);

        // --- palette ---
        byte[][] cols = new byte[6][];
        cols[M_PLINTH]  = new byte[] {  96,  96, 104, 255 };
        cols[M_BASE]    = new byte[] { 150, 150, 158, 255 };
        cols[M_SHAFT]   = new byte[] { 214, 208, 192, 255 };
        cols[M_FLUTE]   = new byte[] { 176, 168, 146, 255 };
        cols[M_CAPITAL] = new byte[] { 233, 229, 214, 255 };
        for (int i = 1; i <= 5; i++) if (used[i]) shape.Palette[i] = cols[i];

        return shape;
    }

    /// <summary>Voxels of the profile (flutes not taken off), for the voxel limit.</summary>
    long EstimateSolid()
    {
        double sum = 0, wall = Math.Max(2.0, _shaftR * 0.35);
        for (int y = 0; y < _H; y++)
        {
            double r = _R[y];
            if (r <= 0) continue;
            double k = _SEC[y] == 1 ? 4.0 : _SEC[y] == 2 ? 3.3137 : _SEC[y] == 3 ? 3.4641 : Math.PI;
            double inner = _hollow && y >= _shaftBottom && y < _shaftTop ? Math.Max(0, r - wall) : 0;
            sum += k * (r * r - inner * inner);
        }
        return (long)sum;
    }

    // ======================================================================
    //  profile builders
    // ======================================================================
    void BuildShaft()
    {
        for (int y = _shaftBottom; y < _shaftTop; y++)
        {
            _R[y] = ShaftRadiusAt(y); _SEC[y] = _section; _MAT[y] = Mat("shaft"); _FLU[y] = _flutes > 0;
        }
        if (_bands > 0 && _shaftH > 4)
            for (int k = 1; k <= _bands; k++)
            {
                int yb = _shaftBottom + (int)Math.Round((double)_shaftH * k / (_bands + 1));
                if (yb > _shaftBottom && yb < _shaftTop) 
                    for (int i = 0; i < _detail && yb + i < _shaftTop; i++) { _R[yb + i] = Math.Max(1f, _R[yb + i] - 1.5f * _detail); _FLU[yb + i] = false; }
            }
        if (_neck && _shaftH >= 6)
            for (int yy = _shaftTop - 3 * _detail; yy < _shaftTop - _detail; yy++)
                if (yy >= _shaftBottom) _R[yy] = Math.Max(1f, _R[yy] - 1.0f * _detail);
    }

    float ShaftRadiusAt(int y)
    {
        float t = (_shaftH <= 1) ? 0f : (float)(y - _shaftBottom) / (_shaftH - 1);
        if (t < 0f) t = 0f; if (t > 1f) t = 1f;
        float top = _shaftR * (1f - _taper / 100f);
        if (_entasis) return top + (_shaftR - top) * (float)Math.Cos(t * Math.PI / 2.0);
        return _shaftR + (top - _shaftR) * t;
    }

    void BuildBase()
    {
        if (_baseStyle == "None" || _baseH <= 0) return;
        float bR = _baseR, sR = _shaftR;
        if (_baseStyle == "Plinth") { Fill(0, _baseH, K_SLAB, bR, bR, 1, "plinth"); return; }
        if (_baseStyle == "Disc")
        {
            int[] c = Split(_baseH, new float[] { 1, 1 }); int y = 0;
            Fill(y, c[0], K_STRAIGHT, bR, bR, 0, "plinth"); y += c[0];
            Fill(y, c[1], K_STRAIGHT, (bR + sR) / 2f, (bR + sR) / 2f, 0, "base");
            return;
        }
        if (_baseStyle == "Stepped")
        {
            int[] c = Split(_baseH, new float[] { 1, 1, 1 });
            float[] rr = { bR, (bR + sR) / 2f, sR * 1.12f }; int y = 0;
            for (int i = 0; i < 3; i++) { Fill(y, c[i], K_SLAB, rr[i], rr[i], 1, i == 0 ? "plinth" : "base"); y += c[i]; }
            return;
        }
        if (_baseStyle == "Simple")
        {
            int[] c = Split(_baseH, new float[] { 1.2f, 1.8f }); int y = 0;
            Fill(y, c[0], K_SLAB, bR, bR, 1, "plinth"); y += c[0];
            Fill(y, c[1], K_ECHINUS, bR * 0.82f, sR, 0, "base");
            return;
        }
        // Attic
        {
            int[] c = Split(_baseH, new float[] { 1.1f, 1.2f, 1.0f }); int y = 0;
            Fill(y, c[0], K_SLAB, bR, bR, 1, "plinth"); y += c[0];
            Fill(y, c[1], K_BEAD, sR * 1.06f, bR * 0.95f, 0, "base"); y += c[1];
            Fill(y, c[2], K_SCOTIA, sR * 1.14f, sR * 1.02f, 0, "base");
        }
    }

    void BuildCap()
    {
        if (_capStyle == "None" || _capH <= 0) return;
        float cR = _capR, sR = _shaftR; int y0 = _shaftTop;
        switch (_capStyle)
        {
            case "Flat":
            {
                int[] c = Split(_capH, new float[] { 1.5f, 2f }); int y = y0;
                Fill(y, c[0], K_ECHINUS, sR, cR, 0, "capital"); y += c[0];
                Fill(y, c[1], K_SLAB, cR, cR, 1, "abacus");
                break;
            }
            case "Disc": // round plate cap (mirror of the Disc base)
            {
                int[] c = Split(_capH, new float[] { 1f, 1f }); int y = y0;
                Fill(y, c[0], K_STRAIGHT, (sR + cR) / 2f, (sR + cR) / 2f, 0, "capital"); y += c[0];
                Fill(y, c[1], K_STRAIGHT, cR, cR, 0, "abacus");
                break;
            }
            case "Stepped":
            {
                int[] c = Split(_capH, new float[] { 1, 1, 1 });
                float[] rr = { (sR + cR) * 0.42f + sR * 0.08f, (sR + cR) * 0.5f, cR }; int y = y0;
                for (int i = 0; i < 3; i++) { Fill(y, c[i], K_SLAB, rr[i], rr[i], 1, i == 2 ? "abacus" : "capital"); y += c[i]; }
                break;
            }
            case "Tuscan":
            {
                int[] c = Split(_capH, new float[] { 0.8f, 1.6f, 1.6f }); int y = y0;
                Fill(y, c[0], K_BEAD, sR, sR * 1.12f, 0, "capital"); y += c[0];
                Fill(y, c[1], K_ECHINUS, sR, cR, 0, "capital"); y += c[1];
                Fill(y, c[2], K_SLAB, cR, cR, 1, "abacus");
                break;
            }
            case "Doric":
            {
                int[] c = Split(_capH, new float[] { 2.2f, 1.6f }); int y = y0;
                Fill(y, c[0], K_ECHINUS, sR, cR, 0, "capital"); y += c[0];
                Fill(y, c[1], K_SLAB, cR, cR, 1, "abacus");
                break;
            }
            case "Ionic":
            {
                int[] c = Split(_capH, new float[] { 1.6f, 1.8f }); int y = y0;
                Fill(y, c[0], K_ECHINUS, sR, cR * 0.62f, 0, "capital"); y += c[0];
                Fill(y, c[1], K_SLAB, cR, cR, 1, "abacus");
                _wantVolutes = true; _volY0 = y0; _volY1 = y0 + _capH;
                break;
            }
            case "Corinthian":
            {
                int[] c = Split(_capH, new float[] { 2.6f, 1.0f }); int y = y0;
                Fill(y, c[0], K_BELL, sR, cR, 0, "capital"); y += c[0];
                Fill(y, c[1], K_SLAB, cR, cR, 1, "abacus");
                _wantLeaves = true; _leafY0 = y0; _leafY1 = y0 + c[0];
                break;
            }
            case "Cushion":
            {
                int[] c = Split(_capH, new float[] { 1.4f, 1.0f, 1.2f }); int y = y0;
                Fill(y, c[0], K_ECHINUS, sR, cR * 0.96f, 0, "capital"); y += c[0];
                Fill(y, c[1], K_STRAIGHT, cR * 0.98f, cR * 0.98f, 2, "capital"); y += c[1];
                Fill(y, c[2], K_SLAB, cR, cR, 1, "abacus");
                break;
            }
            default:
            {
                int[] c = Split(_capH, new float[] { 1, 3 }); int y = y0;
                Fill(y, c[0], K_CONE, sR, cR, 0, "capital"); y += c[0];
                Fill(y, c[1], K_SLAB, cR, cR, 1, "abacus");
                break;
            }
        }
    }

    void Fill(int yStart, int count, int kind, float rA, float rB, int sec, string role)
    {
        if (count <= 0) return;
        byte m = Mat(role);
        int s = (kind == K_SLAB) ? 1 : sec;
        for (int i = 0; i < count; i++)
        {
            int y = yStart + i; if (y < 0 || y >= _H) continue;
            float t = (count <= 1) ? 1f : (float)i / (count - 1);
            float r;
            switch (kind)
            {
                case K_CONE:    r = rA + (rB - rA) * t; break;
                case K_ECHINUS: r = rA + (rB - rA) * (float)Math.Sin(t * Math.PI / 2.0); break;
                case K_BELL:    r = rA + (rB - rA) * (1f - (float)Math.Cos(t * Math.PI / 2.0)); break;
                case K_BEAD:    r = rA + (rB - rA) * (float)Math.Sin(t * Math.PI); break;
                case K_SCOTIA:  r = rA - (rA - rB) * (float)Math.Sin(t * Math.PI); break;
                default:        r = rA; break; // STRAIGHT / SLAB
            }
            _R[y] = r; _SEC[y] = s; _MAT[y] = m; _FLU[y] = false;
        }
    }

    // Two rolled volutes on the +X / -X faces (stylised Ionic), with a scroll "eye".
    void AddVolutes(GeneratedShape shape, int W, bool[] used)
    {
        float yMid = (_volY0 + _volY1) / 2f;
        float off = _capR * 0.66f, rRoll = _capR * 0.5f, halfD = _capR * 0.5f;
        byte capMat = Mat("capital"), eyeMat = Mat("base");
        int y0 = Math.Max(0, (int)(yMid - rRoll)), y1 = Math.Min(_H - 1, (int)(yMid + rRoll));
        float[] cxs = { _c - off, _c + off };
        foreach (float cx in cxs)
            for (int y = y0; y <= y1; y++)
                for (int x = 0; x < W; x++)
                {
                    float ddx = x - cx, ddy = y - yMid; float rr = (float)Math.Sqrt(ddx * ddx + ddy * ddy);
                    if (rr > rRoll) continue;
                    byte col = (rr < rRoll * 0.28f) ? eyeMat : capMat;
                    shape.FillBox(x, y, Math.Max(0, (int)Math.Ceiling(_c - halfD)), x + 1, y + 1, Math.Min(W, (int)Math.Floor(_c + halfD) + 1), col);
                    used[col] = true;
                }
    }

    // A ring of small leaf bumps around the bottom of a Corinthian bell.
    void AddLeaves(GeneratedShape shape, int W, bool[] used)
    {
        byte m = Mat("capital");
        int s = _detail;
        int rows = Math.Max(1, (_leafY1 - _leafY0) / (4 * s));
        int nLeaf = 8;
        for (int row = 0; row < rows; row++)
        {
            int y = _leafY0 + s + row * 3 * s; if (y < 0 || y >= _H) continue;
            float baseR = (_R[y] > 0 ? _R[y] : _shaftR);
            float lr = baseR + 1.2f * s;
            float phase = (row % 2) * (3.14159f / nLeaf);
            for (int k = 0; k < nLeaf; k++)
            {
                double a = 2 * Math.PI * k / nLeaf + phase;
                float lx = _c + (float)Math.Cos(a) * lr, lz = _c + (float)Math.Sin(a) * lr;
                for (int yy = y; yy < y + 2 * s && yy < _H; yy++)
                    for (int x = (int)lx - 2 * s + 1; x <= (int)lx + 2 * s - 1; x++)
                        for (int z = (int)lz - 2 * s + 1; z <= (int)lz + 2 * s - 1; z++)
                        {
                            if (x < 0 || z < 0 || x >= W || z >= W) continue;
                            float ddx = x - lx, ddz = z - lz;
                            if (ddx * ddx + ddz * ddz <= 1.4f * s * s) { shape.Set(x, yy, z, m); used[m] = true; }
                        }
            }
        }
    }

    // ======================================================================
    //  preset table
    // ======================================================================
    struct Pre
    {
        public int sec, taper, flutes, fDepth, bFlare, cFlare, bH, cH, twist, bands;
        public bool ent, neck, panels;
        public string fStyle, baseStyle, capStyle;
    }

    static Pre Mk(int sec, int taper, bool ent, int flutes, string fStyle, int fDepth,
                  string baseStyle, string capStyle, int bFlare, int cFlare, int bH, int cH,
                  int twist, int bands, bool neck, bool panels)
    {
        Pre q; q.sec = sec; q.taper = taper; q.ent = ent; q.flutes = flutes; q.fStyle = fStyle;
        q.fDepth = fDepth; q.baseStyle = baseStyle; q.capStyle = capStyle; q.bFlare = bFlare;
        q.cFlare = cFlare; q.bH = bH; q.cH = cH; q.twist = twist; q.bands = bands; q.neck = neck; q.panels = panels;
        return q;
    }

    static Pre GetPreset(string name)
    {
        switch (name)
        {                  // sec tpr  ent   fl  style    fd  base       cap         bF  cF  bH cH  tw bnd neck  panel
            case "Simple Square": return Mk(1,  0, false,  0, "Groove", 16, "Plinth",  "Flat",     22, 16, 7, 8,  0, 0, false, false);
            case "Tuscan":        return Mk(0, 14, true,   0, "Groove", 14, "Attic",   "Tuscan",   32, 30, 9,10,  0, 0, false, false);
            case "Doric":         return Mk(0, 18, true,  20, "Groove", 14, "Plinth",  "Doric",    20, 34, 7,11,  0, 0, true,  false);
            case "Ionic":         return Mk(0, 14, true,  24, "Groove", 16, "Attic",   "Ionic",    30, 44, 9,12,  0, 0, false, false);
            case "Corinthian":    return Mk(0, 12, true,  24, "Groove", 16, "Attic",   "Corinthian",30,46, 9,17,  0, 0, false, false);
            case "Roman Pier":    return Mk(1,  4, false,  0, "Groove", 16, "Stepped", "Stepped",  30, 35, 8,10,  0, 0, false, true);
            case "Octagon Post":  return Mk(2,  6, false,  0, "Groove", 16, "Stepped", "Stepped",  28, 30, 8, 9,  0, 0, false, false);
            case "Fluted Modern": return Mk(0,  6, false, 16, "Groove", 16, "Disc",    "Flat",     24, 24, 7, 7,  0, 0, false, false);
            case "Romanesque":    return Mk(0,  6, false,  0, "Groove", 16, "Simple",  "Cushion",  30, 38, 9,14,  0, 0, false, false);
            case "Solomonic":     return Mk(0,  8, false,  8, "Reed",   22, "Attic",   "Corinthian",30,44, 9,16, 20, 0, false, false);
            case "Spiral Stripe": return Mk(0,  6, false,  8, "Stripe", 16, "Disc",    "Disc",     22, 22, 7, 8, 20, 0, false, false);
            case "Barley Twist":  return Mk(0,  4, false,  6, "Reed",   24, "Disc",    "Flat",     24, 24, 7, 7, 30, 0, false, false);
            case "Banded Drum":   return Mk(0,  6, false,  0, "Groove", 16, "Stepped", "Stepped",  28, 30, 7, 9,  0, 6, false, false);
            case "Tapered Pillar":return Mk(0, 38, true,   0, "Groove", 16, "Plinth",  "Flat",     18, 14, 8, 7,  0, 0, false, false);
            case "Custom":        return Mk(0, 14, true,   0, "Groove", 18, "Attic",   "Tuscan",   35, 30, 9,10,  0, 0, false, false);
            default: /*Simple Round*/ return Mk(0,  8, false,  0, "Groove", 16, "Disc", "Flat",    22, 18, 7, 8,  0, 0, false, false);
        }
    }

    // ======================================================================
    //  helpers
    // ======================================================================
    byte Mat(string k)
    {
        if (_matMode[0] == '1') return M_SHAFT;
        if (_matMode[0] == '3')
        {
            switch (k)
            {
                case "plinth": case "base": return M_BASE;
                case "capital": case "abacus": return M_CAPITAL;
                default: return M_SHAFT;
            }
        }
        switch (k)
        {
            case "plinth": case "abacus": return M_PLINTH;
            case "base": return M_BASE;
            case "capital": return M_CAPITAL;
            case "flute": return M_FLUTE;
            default: return M_SHAFT;
        }
    }

    // distribute 'total' layers across weighted parts (sum == total)
    static int[] Split(int total, float[] w)
    {
        int n = w.Length; int[] c = new int[n];
        if (total <= 0) return c;
        float ws = 0f; for (int i = 0; i < n; i++) ws += w[i]; if (ws <= 0f) ws = 1f;
        int acc = 0;
        for (int i = 0; i < n; i++) { c[i] = (int)Math.Floor(total * w[i] / ws); acc += c[i]; }
        int rem = total - acc;
        for (int i = 0; i < n && rem > 0; i++) { c[i]++; rem--; }
        return c;
    }

    static float Dist(float dx, float dz, int sec)
    {
        float ax = Math.Abs(dx), az = Math.Abs(dz);
        switch (sec)
        {
            case 1:  return Math.Max(ax, az);
            case 2:  return Math.Max(Math.Max(ax, az), (ax + az) * 0.70710678f);
            case 3:  return Math.Max(az, ax * 0.8660254f + az * 0.5f);
            default: return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }

    static float Ext(int sec)
    {
        switch (sec) { case 1: return 1.41421356f; case 3: return 1.1547005f; default: return 1.0f; }
    }

    static int SectionIdx(string s)
    {
        switch (s) { case "Square": return 1; case "Octagon": return 2; case "Hexagon": return 3; default: return 0; }
    }

    static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }
}
