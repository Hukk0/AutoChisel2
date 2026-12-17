// ============================================================================
// TV — a television (CRT, LCD, LED, QLED) with its furniture or mount:
//   on a TV console, a media wall (wall unit around the TV), a floor stand, a wall mount,
//   a swing-arm bracket, a ceiling mount, or just the TV on its own stand.
// Furniture comes in styles: modern, Japanese, mid-century, Scandinavian, loft, classic,
// Soviet 70s-80s wall unit. The screen can be off (with a glare), show a picture from
// autochisel/models (like the billboard), colour bars, static or a blue screen.
//
// Coordinates: X = width, Y = up, Z = depth; the front faces -Z, the wall / back is at z = 0.
// The viewer stands at -Z, so the viewer's left is +X.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using AutomaticChiselling;
using Newtonsoft.Json;

public class TvGenerator : IShapeGenerator
{
    public string Name => "TV";
    public string DisplayName => Lang.L("TV and TV furniture", "Телевизор и ТВ-мебель");
    public string Description => Lang.L(
        "A TV (CRT, LCD, LED, QLED) on a TV console, in a media wall, on a floor stand, on the wall, on a swing arm or hanging from the ceiling. Furniture styles: modern, Japanese, mid-century, Scandinavian, loft, classic, Soviet wall unit. The screen can show a picture from autochisel/models, like the billboard.",
        "Телевизор (ЭЛТ, ЖК, LED, QLED) на тумбе, в ТВ-стенке, на напольной стойке, на стене, на поворотном кронштейне или под потолком. Стили мебели: современный, японский, мид-сенчури, скандинавский, лофт, классика, советская стенка. На экран можно вывести картинку из autochisel/models, как на билборде.");

    static readonly string[] Places = { "Console", "MediaWall", "FloorStand", "Wall", "Arm", "Ceiling", "TvOnly" };
    static readonly string[] PlacesEn = { "On a TV console", "Media wall (wall unit)", "Floor stand", "Wall mount", "Swing-arm bracket", "Ceiling mount", "TV only (on its own stand)" };
    static readonly string[] PlacesRu = { "На тумбе (в мебели)", "ТВ-стенка (настенная мебель)", "Напольная стойка", "На стене (отдельно)", "На поворотном кронштейне", "Потолочный", "Только телевизор на подставке" };
    static readonly string[] Kinds = { "CRT", "LCD", "LED", "QLED" };
    static readonly string[] KindsEn = { "CRT (picture tube)", "LCD (thick bezel)", "LED (thin)", "QLED (ultra thin)" };
    static readonly string[] KindsRu = { "ЭЛТ (кинескоп)", "ЖК (толстая рамка)", "LED (тонкий)", "QLED (ультратонкий)" };
    static readonly string[] Styles = { "Modern", "Japanese", "MidCentury", "Scandinavian", "Loft", "Classic", "Soviet" };
    static readonly string[] StylesEn = { "Modern", "Japanese", "Mid-century (60s)", "Scandinavian", "Loft / industrial", "Classic", "Soviet wall unit (70s-80s)" };
    static readonly string[] StylesRu = { "Современный", "Японский", "Мид-сенчури (60-е)", "Скандинавский", "Лофт", "Классика", "Советская стенка (70-80-е)" };
    static readonly string[] Contents = { "Off", "Picture", "ColorBars", "Static", "Blue" };
    static readonly string[] ContentsEn = { "Off (with glare)", "Picture from models/", "Colour bars", "Static noise", "Blue screen" };
    static readonly string[] ContentsRu = { "Выключен (с бликом)", "Картинка из models/", "Настроечная таблица", "Помехи (снег)", "Синий экран" };
    static readonly string[] Fits = { "Fill", "Fit", "Stretch" };
    static readonly string[] FitsRu = { "Заполнить (с обрезкой)", "Вписать (с полями)", "Растянуть" };
    static readonly string[] ViewV = { "Auto", "South", "North", "East", "West", "Top", "Bottom" };
    static readonly string[] ViewEn = { "Auto (thinnest side)", "From south (+Z)", "From north (−Z)", "From east (+X)", "From west (−X)", "From above", "From below" };
    static readonly string[] ViewRu = { "Авто (тонкая сторона)", "С юга (+Z)", "С севера (−Z)", "С востока (+X)", "С запада (−X)", "Сверху", "Снизу" };
    static readonly string[] SideOpts = { "Auto", "None", "Left", "Right", "Both" };
    static readonly string[] SideOptsRu = { "Авто", "Нет", "Слева", "Справа", "С обеих сторон" };
    static readonly string[] Woods = { "Auto", "Walnut", "Oak", "Birch", "Dark", "Cherry", "White", "Black", "Graphite" };
    static readonly string[] WoodsRu = { "Авто (по стилю)", "Орех", "Дуб", "Берёза", "Тёмное дерево", "Вишня", "Белый", "Чёрный", "Графит" };
    static readonly string[] TvColors = { "Auto", "Black", "Silver", "White", "Wood" };
    static readonly string[] TvColorsRu = { "Авто", "Чёрный", "Серебристый", "Белый", "Под дерево" };
    const string NoFiles = "(no files)";

    public ShapeParameter[] Parameters
    {
        get
        {
            string[] files = PictureFiles();
            string[] fileLabels = (string[])files.Clone();
            fileLabels[0] = Lang.L("(no picture)", "(без картинки)");
            return new[]
            {
                Drop("place", Lang.L("Placement", "Размещение"), "Console", Places, Lang.L(PlacesEn, PlacesRu)),
                Drop("kind", Lang.L("TV type", "Тип телевизора"), "LED", Kinds, Lang.L(KindsEn, KindsRu)),
                Drop("style", Lang.L("Furniture style", "Стиль мебели"), "Modern", Styles, Lang.L(StylesEn, StylesRu)),
                new ShapeParameter { Id = "screen", Label = Lang.L("Screen width (voxels)", "Ширина экрана (воксели)"), Default = 48, Min = 10, Max = 16384 },
                Drop("content", Lang.L("On the screen", "На экране"), "Off", Contents, Lang.L(ContentsEn, ContentsRu)),
                Drop("picture", Lang.L("Picture (models/)", "Картинка (models/)"), files[0], files, fileLabels),
                Drop("view", Lang.L("Picture projection", "Вид проекции картинки"), "Auto", ViewV, Lang.L(ViewEn, ViewRu)),
                Drop("fit", Lang.L("Picture fit", "Подгонка картинки"), "Fill", Fits, Lang.L(Fits, FitsRu)),
                new ShapeParameter { Id = "width", Label = Lang.L("Furniture width (0 = auto)", "Ширина мебели (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
                new ShapeParameter { Id = "height", Label = Lang.L("Furniture height (0 = auto)", "Высота мебели (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
                new ShapeParameter { Id = "depth", Label = Lang.L("Furniture depth (0 = auto)", "Глубина мебели (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
                new ShapeParameter { Id = "lift", Label = Lang.L("TV height on stand / above console (0 = auto)", "Высота ТВ на стойке / над тумбой (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
                new ShapeParameter { Id = "reach", Label = Lang.L("Arm length / ceiling drop (0 = auto)", "Вылет кронштейна / спуск с потолка (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
                Drop("sides", Lang.L("Media wall: side units", "Стенка: боковые секции"), "Auto", SideOpts, Lang.L(SideOpts, SideOptsRu)),
                new ShapeParameter { Id = "soundbar", Label = Lang.L("Soundbar", "Саундбар"), Default = false, Type = ParameterType.Checkbox },
                new ShapeParameter { Id = "gadgets", Label = Lang.L("Receiver / game console", "Ресивер / приставка"), Default = true, Type = ParameterType.Checkbox },
                new ShapeParameter { Id = "decor", Label = Lang.L("Decor (plants, books, vases)", "Декор (растения, книги, вазы)"), Default = true, Type = ParameterType.Checkbox },
                new ShapeParameter { Id = "lights", Label = Lang.L("Wall lights", "Настенные светильники"), Default = true, Type = ParameterType.Checkbox },
                new ShapeParameter { Id = "antenna", Label = Lang.L("CRT: rabbit-ear antenna", "ЭЛТ: антенна-рожки"), Default = true, Type = ParameterType.Checkbox },
                Drop("wood", Lang.L("Wood colour", "Цвет дерева"), "Auto", Woods, Lang.L(Woods, WoodsRu)),
                Drop("tvcolor", Lang.L("TV body colour", "Цвет корпуса ТВ"), "Auto", TvColors, Lang.L(TvColors, TvColorsRu)),
            };
        }
    }

    static ShapeParameter Drop(string id, string label, string def, string[] values, string[] labels) =>
        new ShapeParameter { Id = id, Label = label, Type = ParameterType.Dropdown, Default = def, DropdownValues = values, DropdownLabels = labels };

    // ---------------- palette slots ----------------
    const byte TVBODY = 1, BEZEL = 2, SCREEN = 3, GLARE = 4, TVLED = 5, METAL = 6, CARC = 7, TOP = 8, FRONT = 9, ACCENT = 10,
        PAPER = 11, HANDLE = 12, SHADOW = 13, LEG = 14, PANEL = 15, PANEL2 = 16, LAMP = 17, LAMPBODY = 18, PLANT = 19, PLANT2 = 20,
        POT = 21, BOOK1 = 22, BOOK2 = 23, BOOK3 = 24, GADGET = 25, GLASS = 26, GRILLE = 27, BRICK = 28, MORTAR = 29, LOGO = 30,
        BAR0 = 31, NOISE1 = 38, NOISE2 = 39, BLUE = 40, NAVY = 41, PURPLE = 42, MOLD = 43, PIC0 = 48;

    const int CRT = 0, LCD = 1, LED = 2, QLED = 3;
    const int MODERN = 0, JAP = 1, MID = 2, SCAN = 3, LOFT = 4, CLASSIC = 5, SOV = 6;

    GeneratedShape sh;
    int kind, style, content, fitMode;
    bool soundbar, gadgets, decor, lights, antenna;

    // TV dimensions: screen sw × shh, bezels, body TW × TH, front frame depth fd, back box (be deep,
    // inset bxIn at the sides, rows by0..by1), total depth TD, stand height G.
    int sw, shh, bL, bB, TW, TH, fd, be, bxIn, by0, by1, TD, G;

    // Picture on the screen (already scaled to the screen), its offset and colour slots.
    Picture pic;
    int picOX, picOY;
    byte[] picSlot;

    static int Idx(string[] a, string v) => Math.Max(0, Array.IndexOf(a, v));

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int place = Idx(Places, p.GetString("place", "Console"));
        kind = Idx(Kinds, p.GetString("kind", "LED"));
        style = Idx(Styles, p.GetString("style", "Modern"));
        content = Idx(Contents, p.GetString("content", "Off"));
        fitMode = Idx(Fits, p.GetString("fit", "Fill"));
        soundbar = p.GetBool("soundbar", false);
        gadgets = p.GetBool("gadgets", true);
        decor = p.GetBool("decor", true);
        lights = p.GetBool("lights", true);
        antenna = p.GetBool("antenna", true);
        int W = GeneratorTools.Clamp(p.GetInt("width", 0), 0, 16384);
        int H = GeneratorTools.Clamp(p.GetInt("height", 0), 0, 16384);
        int D = GeneratorTools.Clamp(p.GetInt("depth", 0), 0, 16384);
        int lift = GeneratorTools.Clamp(p.GetInt("lift", 0), 0, 16384);
        int reach = GeneratorTools.Clamp(p.GetInt("reach", 0), 0, 16384);

        TvDims(GeneratorTools.Clamp(p.GetInt("screen", 48), 10, 16384));
        long est = (long)Math.Max(W, TW * 2) * Math.Max(H, TH * 2) * Math.Max(D, TD + 16);
        GeneratorTools.CheckVoxelBudget(est / 2);

        sh = GeneratedShape.Sparse();
        SetPalette(p.GetString("wood", "Auto"), p.GetString("tvcolor", "Auto"));
        if (content == 1)
        {
            string file = p.GetString("picture", NoFiles);
            if (string.IsNullOrEmpty(file) || file == NoFiles) content = 0;
            else PreparePicture(LoadPicture(file, p.GetString("view", "Auto")));
        }

        switch (place)
        {
            case 1: MediaWall(W, H, D, lift, Idx(SideOpts, p.GetString("sides", "Auto"))); break;
            case 2: FloorStand(lift); break;
            case 3: WallMount(); break;
            case 4: ArmMount(reach); break;
            case 5: CeilingMount(reach); break;
            case 6:
                BuildTv(0, 0, -TD - 3, kind != CRT);
                if (soundbar) Soundbar(TW / 2, 0, -TD - 8);
                break;
            default: ConsolePlace(W, H, D); break;
        }
        return sh;
    }

    // ===================================================================== TV

    void TvDims(int screenW)
    {
        sw = screenW;
        switch (kind)
        {
            case CRT:
                shh = Math.Max(4, (int)Math.Round(sw * 0.75));
                bL = Math.Max(2, sw / 10); bB = bL + Math.Max(2, sw / 7);
                break;
            case LCD:
                shh = Math.Max(4, (int)Math.Round(sw * 9 / 16.0));
                bL = Math.Max(2, sw / 22 + 1); bB = bL + 1;
                break;
            case LED:
                shh = Math.Max(4, (int)Math.Round(sw * 9 / 16.0));
                bL = Math.Max(1, sw / 48); bB = bL;
                break;
            default:
                shh = Math.Max(4, (int)Math.Round(sw * 9 / 16.0));
                bL = 1; bB = 1;
                break;
        }
        TW = sw + 2 * bL; TH = shh + bL + bB;
        switch (kind)
        {
            case CRT: fd = Math.Max(3, TH / 5); be = Math.Max(2, Math.Min(TW, TH) * 3 / 10); G = 0; break;
            case LCD: fd = Math.Max(2, sw / 24); be = Math.Max(2, fd); bxIn = TW / 5; by0 = TH / 5; by1 = TH * 4 / 5; G = Math.Max(3, TH / 7); break;
            case LED: fd = Math.Max(2, sw / 40); be = 1 + sw / 64; bxIn = TW / 4; by0 = TH / 6; by1 = TH * 3 / 5; G = Math.Max(2, TH / 9); break;
            default: fd = 1; be = 1 + sw / 48; bxIn = TW / 8; by0 = TH / 8; by1 = TH * 7 / 8; G = 2; break;
        }
        TD = fd + be;
    }

    /// <summary>TV with its left (low X) edge at x0, standing at yFloor, front face at zF.</summary>
    void BuildTv(int x0, int yFloor, int zF, bool stand)
    {
        int y0 = yFloor + (stand ? G : 0);
        int x1 = x0 + TW, y1 = y0 + TH;
        int sx0 = x0 + bL, sy0 = y0 + bB;
        if (stand) Stand(x0, yFloor, zF);
        B(x0, y0, zF, x1, y1, zF + fd, TVBODY);
        B(x0, y0, zF, x1, y1, zF + 1, BEZEL);
        if (kind == CRT)
        {
            // picture tube: shrinks 45° to the back, the bottom stays flat
            for (int i = 1; i <= be; i++)
            {
                if (x1 - x0 - 2 * i < 4 || y1 - i - y0 < 4) break;
                B(x0 + i, y0, zF + fd + i - 1, x1 - i, y1 - i, zF + fd + i, TVBODY);
            }
            // a slightly bulging screen: the centre is flush, the rim is set back one voxel
            int ins = Math.Max(1, Math.Min(sw, shh) / 6);
            for (int u = 0; u < sw; u++)
                for (int v = 0; v < shh; v++)
                {
                    if ((u == 0 || u == sw - 1) && (v == 0 || v == shh - 1)) continue;   // rounded corners
                    int x = sx0 + sw - 1 - u, y = sy0 + v;
                    byte c = ScreenPix(u, v);
                    if (u >= ins && u < sw - ins && v >= ins && v < shh - ins) sh.Set(x, y, zF, c);
                    else { sh.Set(x, y, zF, 0); sh.Set(x, y, zF + 1, c); }
                }
            // control strip: speaker grille on the viewer's left, knobs on the right
            int gy0 = y0 + 1, gy1 = sy0 - 1;
            int gx1 = x1 - bL, gx0 = gx1 - sw / 2;
            for (int y = gy0; y < gy1; y++)
                if ((y - gy0) % 2 == 0)
                    for (int x = gx0; x < gx1; x++) { sh.Set(x, y, zF, 0); sh.Set(x, y, zF + 1, GRILLE); }
            int ky = y0 + (bB - 2) / 2;
            int kx = x0 + bL + 1;
            B(kx, ky, zF - 1, kx + 2, ky + 2, zF, METAL);
            if (kx + 5 < gx0) B(kx + 3, ky, zF - 1, kx + 5, ky + 2, zF, METAL);
            if (kx + 7 < gx0) sh.Set(kx + 6, ky, zF, TVLED);
            if (antenna)
            {
                int cx = x0 + TW / 2, az = zF + Math.Max(1, fd - 3);
                B(cx - 2, y1, az, cx + 2, y1 + 2, az + 3, BEZEL);
                int L = Math.Max(4, sw / 3);
                Rod(cx - 2, y1 + 2, az + 1, -1, L);
                Rod(cx + 1, y1 + 2, az + 1, 1, L);
            }
            return;
        }
        // flat panel: back box with 45° chamfered edges
        for (int i = 0; i < be; i++)
            B(x0 + bxIn + i, y0 + by0 + i, zF + fd + i, x1 - bxIn - i, y0 + by1 - i, zF + fd + i + 1, TVBODY);
        for (int u = 0; u < sw; u++)
            for (int v = 0; v < shh; v++)
                sh.Set(sx0 + sw - 1 - u, sy0 + v, zF, ScreenPix(u, v));
        if (bB >= 2) B(x0 + TW / 2 - 1, y0 + (bB - 1) / 2, zF, x0 + TW / 2 + 1, y0 + (bB - 1) / 2 + 1, zF + 1, LOGO);
        sh.Set(x0 + bL + 1, y0, zF, TVLED);
    }

    /// <summary>45° rod of single voxels kept face-connected (antenna).</summary>
    void Rod(int x, int y, int z, int dx, int len)
    {
        for (int i = 0; i < len; i++)
        {
            sh.Set(x + i * dx, y + i, z, METAL);
            sh.Set(x + i * dx, y + i + 1, z, METAL);
        }
        sh.Set(x + len * dx, y + len + 1, z, LOGO);
    }

    void Stand(int x0, int yFloor, int zF)
    {
        int cx = x0 + TW / 2, y0 = yFloor + G, x1 = x0 + TW;
        switch (kind)
        {
            case LCD:
                {
                    int nw = Math.Max(1, TW / 16);
                    B(cx - nw, yFloor + 1, zF + fd, cx + nw, y0 + by0 + 2, zF + fd + Math.Max(1, be - 1), TVBODY);
                    int bw = Math.Max(4, TW / 6), z0 = zF - 2, z1 = zF + TD + 2;
                    B(cx - bw, yFloor, z0, cx + bw, yFloor + 1, z1, BEZEL);
                    sh.Set(cx - bw, yFloor, z0, 0); sh.Set(cx + bw - 1, yFloor, z0, 0);
                    sh.Set(cx - bw, yFloor, z1 - 1, 0); sh.Set(cx + bw - 1, yFloor, z1 - 1, 0);
                    break;
                }
            case LED:
                {
                    int zc = zF + fd / 2;
                    int reachZ = G + 2;
                    foreach (int fx in new[] { x0 + TW / 10, x1 - TW / 10 - 2 })
                    {
                        Line4(fx, y0 - 1, zc, fx, yFloor, zc - reachZ, 2, 1, 1, TVBODY);
                        Line4(fx, y0 - 1, zc, fx, yFloor, zc + reachZ, 2, 1, 1, TVBODY);
                    }
                    break;
                }
            default:
                {
                    int bw = Math.Max(3, TW / 5);
                    B(cx - bw, yFloor, zF - 1, cx + bw, yFloor + 1, zF + TD + 3, METAL);
                    B(cx - 2, yFloor + 1, zF + fd - 1, cx + 2, y0, zF + fd, METAL);
                    break;
                }
        }
    }

    byte ScreenPix(int u, int v)
    {
        switch (content)
        {
            case 1:
                {
                    int pu = u - picOX, pv = v - picOY;
                    if (pu < 0 || pv < 0 || pu >= pic.W || pv >= pic.H) return SCREEN;
                    byte s = pic.Px[pv * pic.W + pu];
                    return s == 0 ? SCREEN : picSlot[s];
                }
            case 2:
                {
                    int b = Math.Min(6, u * 7 / sw);
                    if (v >= shh / 3) return (byte)(BAR0 + b);
                    if (v >= shh / 4) { byte[] mid = { BAR0 + 6, SCREEN, BAR0 + 4, SCREEN, BAR0 + 2, SCREEN, BAR0 }; return mid[b]; }
                    int q = Math.Min(3, u * 4 / sw);
                    return q == 0 ? NAVY : q == 1 ? NOISE2 : q == 2 ? PURPLE : SCREEN;
                }
            case 3:
                {
                    int h = Hash(u, v, 11) % 7;
                    return h < 3 ? SCREEN : h < 5 ? NOISE1 : NOISE2;
                }
            case 4: return BLUE;
            default:
                {
                    if (sw < 16) return SCREEN;
                    int t = u + (shh - 1 - v);
                    int a = (sw + shh) * 3 / 10, w = Math.Max(1, sw / 12);
                    if (t >= a && t < a + w) return GLARE;
                    int a2 = a + w + Math.Max(1, w / 2);
                    if (t >= a2 && t < a2 + Math.Max(1, w / 3)) return GLARE;
                    return SCREEN;
                }
        }
    }

    void Soundbar(int cx, int y, int zF)
    {
        int w = Math.Max(8, TW * 3 / 5);
        B(cx - w / 2, y, zF, cx + w / 2, y + 2, zF + 3, BEZEL);
        B(cx - w / 2 + 1, y, zF, cx + w / 2 - 1, y + 2, zF + 1, GRILLE);
    }

    // ============================================================== placements

    void ConsolePlace(int Wp, int Hp, int Dp)
    {
        int[] autoH = { 14, 12, 20, 16, 16, 18, 20 };
        int W = Wp > 0 ? Wp : Math.Max(TW * 3 / 2, TW + 16);
        int H = Math.Max(6, Hp > 0 ? Hp : autoH[style]);
        int D = Math.Max(6, Dp > 0 ? Dp : Math.Max(12, Math.Min(TD + 6, 48)));
        Console(0, 0, W, H, D, false, gadgets || style == MODERN || style == LOFT || style == SCAN);
        int tx = (W - TW) / 2;
        int zF = -D / 2 - TD / 2;
        if (soundbar) zF = Math.Min(Math.Max(zF, -D + 7), -TD);
        BuildTv(tx, H, zF, kind != CRT);
        if (soundbar) Soundbar(W / 2, H, Math.Max(-D, zF - 6));
        if (decor) TopDecor(0, W, H, tx, tx + TW, -D, 0);
    }

    /// <summary>Plant on the viewer's left of the TV, books / vase on the right, if there is room.</summary>
    void TopDecor(int x0, int x1, int y, int tvx0, int tvx1, int z0, int z1)
    {
        int zc = (z0 + z1) / 2;
        if (x1 - tvx1 >= 7) Plant(Math.Min(x1 - 4, tvx1 + 4), y, zc);
        if (tvx0 - x0 >= 7)
        {
            int bx0 = Math.Max(x0 + 1, tvx0 - 9);
            Books(bx0, tvx0 - 3, y, zc - 2, zc + 2, 6);
            if (tvx0 - x0 >= 13) Vase(bx0 - 3, y, zc);
        }
    }

    void MediaWall(int Wp, int Hp, int Dp, int lift, int sideOpt)
    {
        int sides = sideOpt == 0 ? 3 : sideOpt - 1;            // 0 none, 1 left, 2 right, 3 both
        bool hasL = sides == 1 || sides == 3, hasR = sides == 2 || sides == 3;
        int nS = (hasL ? 1 : 0) + (hasR ? 1 : 0);
        bool tall = style == SOV || style == CLASSIC;
        int sideW = tall ? Math.Max(16, TW / 3) : Math.Max(12, TW / 4);
        bool crt = kind == CRT;                                   // a CRT stands on the console, it is not hung
        int D = Math.Max(6, Dp > 0 ? Dp : crt ? Math.Max(12, TD + 4) : 12);
        int consH = tall ? 14 : 10, consY = tall ? 0 : 6;
        int tvY = consY + consH + (crt ? 0 : lift > 0 ? lift : Math.Max(4, TH / 8));
        if (crt) antenna = false;
        int totalH = Hp > 0 ? Hp : tvY + TH + Math.Max(8, TH / 4) + (style == SOV ? 14 : 0);
        totalH = Math.Max(totalH, tvY + TH + 2);
        int W = Wp > 0 ? Wp : TW + 2 * Math.Max(6, TW / 6) + nS * sideW;
        int pw = Math.Max(TW + 4, W - nS * sideW);
        W = pw + nS * sideW;
        int px0 = hasR ? sideW : 0, px1 = px0 + pw;
        int tvx0 = px0 + (pw - TW) / 2;

        int pd = 0;
        if (!(style == MODERN && nS > 0)) pd = BackPanel(px0, px1, 0, totalH);
        if (tall) Console(px0, 0, pw, consH, D, false, true);
        else Console(0, consY, W, consH, D, true, true);
        if (hasR) Side(0, sideW, totalH, D, false);
        if (hasL) Side(px1, sideW, totalH, D, true);
        if (style == SOV)
        {
            int by = tvY + TH + 3;
            if (totalH - by >= 6)
            {
                B(px0, by, -D + 3, px1, totalH - 2, 0, CARC);
                Top(px0, totalH - 2, pw, D - 3, 2);
                Fronts(px0, by, pw, totalH - 2 - by, D - 3, false);
            }
        }
        int gap = pd > 0 ? pd : 1;
        BuildTv(tvx0, tvY, crt ? -D + 1 : -gap - TD, false);
        if (pd == 0) WallStraps(tvx0, tvY, -1);
        if (soundbar) Soundbar(tvx0 + TW / 2, consY + consH, -D + 1);
        if (lights)
        {
            int L = Math.Max(6, TH / 3), ly = tvY + TH / 2 - L / 2;
            int zf = pd > 0 ? -pd : (style == MODERN ? -2 : 0);
            Sconce(tvx0 + TW + 3, ly, zf, L);
            Sconce(tvx0 - 6, ly, zf, L);
        }
    }

    void FloorStand(int lift)
    {
        int tvY = lift > 0 ? lift : Math.Max(16, TH * 2 / 3);
        int cx = TW / 2;
        if (kind == CRT)
        {
            // a heavy CRT rides on a TV trolley: wheels, two shelves on four posts
            int tY = lift > 0 ? lift : Math.Max(12, TH / 2);
            int bw = TW + 2, bd = Math.Max(10, TD + 2);
            int bx0 = -1, bx1 = bx0 + bw;
            foreach (int x in new[] { bx0, bx1 - 2 })
                foreach (int z in new[] { -bd, -2 }) B(x, 0, z, x + 2, 2, z + 2, GADGET);
            foreach (int x in new[] { bx0, bx1 - 1 })
                foreach (int z in new[] { -bd, -1 }) B(x, 2, z, x + 1, tY, z + 1, METAL);
            byte shelf = style == JAP || style == MID || style == SCAN || style == CLASSIC ? TOP : METAL;
            B(bx0, 2, -bd, bx1, 3, 0, shelf);
            B(bx0, tY - 1, -bd, bx1, tY, 0, shelf);
            if (tY > 10) B(bx0, tY / 2, -bd, bx1, tY / 2 + 1, 0, shelf);
            if (gadgets) Gadget(TW / 2 - 5, tY / 2 + 1, -bd + 2, 10, -2);
            BuildTv(0, tY, -bd + 1, false);
            return;
        }
        if (style == JAP || style == MID || style == SCAN)
        {
            // wooden easel: two front legs leaning back, a rear leg, a ledge under the TV
            int top = tvY + TH + 3;
            int lx = TW / 6, rx = TW - TW / 6 - 2;
            Func<int, int> zl = y => -(top - y) / 6 - 2;
            for (int y = 0; y < top; y++)
                foreach (int x in new[] { lx, rx }) B(x, y, zl(y), x + 2, y + 1, zl(y) + 2, LEG);
            Line4(cx - 1, top - 2, zl(top - 2) + 2, cx - 1, 0, top / 2, 2, 1, 2, LEG);
            B(lx, top - 2, zl(top - 2), rx + 2, top, zl(top - 2) + 2, LEG);
            int zb = zl(tvY + TH / 2);
            int zF = zb - TD;
            B(lx - 1, tvY - 2, zF - 1, rx + 3, tvY, zl(tvY - 2) + 2, ACCENT);
            int sy = Math.Max(3, tvY / 3);
            B(lx, sy, zl(sy), rx + 2, sy + 1, zl(sy) + 6, TOP);
            BuildTv(0, tvY, zF, false);
            if (decor && rx - lx > 10) Plant(lx + 4, sy + 1, zl(sy) + 3);
            return;
        }
        if (style == LOFT || style == SOV)
        {
            // mobile cart: wheels, a base frame, two columns, a shelf
            int bw = Math.Max(16, TW / 2), bd = 14;
            int bx0 = cx - bw / 2, bx1 = bx0 + bw;
            foreach (int x in new[] { bx0, bx1 - 2 })
                foreach (int z in new[] { -bd, -2 }) B(x, 0, z, x + 2, 2, z + 2, GADGET);
            B(bx0, 2, -bd, bx1, 3, -bd + 2, METAL); B(bx0, 2, -2, bx1, 3, 0, METAL);
            B(bx0, 2, -bd, bx0 + 2, 3, 0, METAL); B(bx1 - 2, 2, -bd, bx1, 3, 0, METAL);
            int cz = -bd / 2;
            int colTop = tvY + TH * 2 / 3;
            foreach (int x in new[] { cx - bw / 4 - 1, cx + bw / 4 - 1 }) B(x, 3, cz, x + 2, colTop, cz + 2, METAL);
            B(cx - bw / 4 - 1, tvY + TH / 3, cz, cx + bw / 4 + 1, tvY + TH / 3 + 2, cz + 2, METAL);
            int sy = Math.Max(5, tvY / 2);
            B(bx0, sy, cz - 8, bx1, sy + 1, cz + 2, style == SOV ? GLASS : TOP);
            BuildTv(0, tvY, cz - TD, false);
            if (gadgets) Gadget(cx - 5, sy + 1, cz - 7, 10, cz - 1);
            return;
        }
        // pole stand: base plate, a column behind the TV, a shelf for the receiver
        {
            int bw = Math.Max(10, TW * 2 / 5), bd = Math.Max(12, TD + 10);
            int bx0 = cx - bw / 2, bx1 = bx0 + bw;
            B(bx0, 0, -bd, bx1, 2, 0, METAL);
            sh.Set(bx0, 1, -bd, 0); sh.Set(bx1 - 1, 1, -bd, 0); sh.Set(bx0, 1, -1, 0); sh.Set(bx1 - 1, 1, -1, 0);
            int cz = -bd / 2 + 1;
            B(cx - 2, 2, cz, cx + 2, tvY + TH * 2 / 3, cz + 3, style == CLASSIC ? LEG : METAL);
            int sy = Math.Max(6, tvY / 2);
            B(bx0 + 1, sy, cz - 9, bx1 - 1, sy + 1, cz, style == CLASSIC ? TOP : GLASS);
            BuildTv(0, tvY, cz - TD, false);
            if (gadgets) Gadget(cx - 5, sy + 1, cz - 8, 10, cz - 1);
        }
    }

    void WallMount()
    {
        int cx = TW / 2;
        if (kind == CRT)
        {
            // CRT on a wall shelf bracket
            B(1, -2, -TD - 2, TW - 1, 0, 0, METAL);
            foreach (int x in new[] { 3, TW - 5 })
            {
                B(x, -TD - 4, -1, x + 2, 0, 0, METAL);
                Line4(x, -2, -TD - 1, x, -TD - 3, -2, 2, 1, 1, METAL);
            }
            BuildTv(0, 0, -TD - 1, false);
        }
        else
        {
            BuildTv(0, 0, -1 - TD, false);
            WallStraps(0, 0, -1);
        }
        if (soundbar)
        {
            B(cx - 1, -6, -1, cx + 1, -3, 0, METAL);
            Soundbar(cx, -6, -4);
        }
        if (lights)
        {
            int L = Math.Max(6, TH / 3), ly = TH / 2 - L / 2;
            Sconce(TW + 4, ly, 0, L);
            Sconce(-7, ly, 0, L);
        }
    }

    /// <summary>Mounting straps between the back box and the wall plane (zWall = their front).</summary>
    void WallStraps(int x0, int y0, int z)
    {
        if (kind == CRT) return;
        int a = y0 + Math.Max(0, by0 - 2), b = y0 + Math.Min(TH, by1 + 2);
        foreach (int x in new[] { x0 + TW / 3 - 1, x0 + TW * 2 / 3 - 1 }) B(x, a, z, x + 2, b, z + 1, METAL);
        B(x0 + TW / 3 - 1, y0 + (by0 + by1) / 2, z, x0 + TW * 2 / 3 + 1, y0 + (by0 + by1) / 2 + 2, z + 1, METAL);
    }

    void ArmMount(int reach)
    {
        int L = reach > 0 ? reach : Math.Max(8, TW / 4);
        int cx = TW / 2, cy = kind == CRT ? -3 : TH / 2;
        int ph = Math.Max(6, TH / 3);
        B(cx - 3, cy - ph / 2, -1, cx + 3, cy + ph / 2, 0, METAL);       // wall plate
        int e = Math.Max(1, L / 2);
        int ay = cy - 1;
        Line4(cx - 1, ay, -3, cx - 1 + e, ay, -3 - e, 2, 2, 2, METAL);
        Line4(cx - 1 + e, ay, -3 - e, cx - 1, ay, -3 - L, 2, 2, 2, METAL);
        B(cx - 1 + e, ay - 1, -3 - e, cx + 1 + e, ay + 3, -1 - e, BEZEL);  // elbow
        int zh = -3 - L;
        if (kind == CRT)
        {
            int zF = zh - TD / 2 - 1;
            B(1, -2, zF, TW - 1, 0, zF + TD, METAL);
            B(cx - 2, -3, zh - 1, cx + 2, -2, zh + 2, BEZEL);
            BuildTv(0, 0, zF, false);
            return;
        }
        B(cx - 4, cy - ph / 2, zh - 1, cx + 4, cy + ph / 2, zh, METAL);  // head plate
        BuildTv(0, 0, zh - 1 - TD, false);
    }

    void CeilingMount(int reach)
    {
        int d = reach > 0 ? reach : Math.Max(8, TH / 3);
        int cx = TW / 2;
        if (kind == CRT)
        {
            int zF = -TD - 2;
            B(1, -2, zF - 1, TW - 1, 0, zF + TD + 1, METAL);
            foreach (int x in new[] { 1, TW - 3 }) B(x, 0, -2, x + 2, TH + d, 0, METAL);
            B(0, TH + d, -TD - 4, TW, TH + d + 1, 2, METAL);
            BuildTv(0, 0, zF, false);
            return;
        }
        BuildTv(0, 0, -2 - TD, false);
        B(cx - 4, TH / 2, -2, cx + 4, TH * 3 / 4, -1, METAL);
        B(cx - 1, TH / 2, -1, cx + 1, TH + d, 1, METAL);
        B(cx - 4, TH + d, -4, cx + 4, TH + d + 1, 4, METAL);
    }

    // ============================================================== furniture

    /// <summary>TV console / sideboard: x [x0, x0+W), y [y0, y0+H), z [-D, 0).</summary>
    void Console(int x0, int y0, int W, int H, int D, bool floating, bool open)
    {
        if (style == LOFT) { LoftShelf(x0, y0, W, H, D, floating); return; }
        int baseH = floating ? 0 : (style == MID || style == SOV ? Math.Max(3, H / 3) : style == SCAN ? Math.Max(2, H / 4) : style == CLASSIC ? 3 : 2);
        if (H - baseH < 6) baseH = Math.Max(0, H - 6);
        int cy0 = y0 + baseH, cy1 = y0 + H - 2;
        if (!floating) Base(x0, y0, W, D, baseH);
        B(x0, cy0, -D, x0 + W, cy1, 0, CARC);
        Top(x0, cy1, W, D, 2);
        Fronts(x0, cy0, W, cy1 - cy0, D, open);
    }

    void Base(int x0, int y0, int W, int D, int h)
    {
        if (h <= 0) return;
        int x1 = x0 + W;
        switch (style)
        {
            case MODERN: B(x0 + 2, y0, -D + 2, x1 - 2, y0 + h, -1, SHADOW); break;
            case JAP: B(x0 + 1, y0, -D + 1, x1 - 1, y0 + h, -1, LEG); break;
            case CLASSIC:
                B(x0 - 1, y0, -D - 1, x1 + 1, y0 + 1, 0, LEG);
                B(x0, y0 + 1, -D, x1, y0 + h, 0, LEG);
                break;
            default:
                foreach (bool left in new[] { true, false })
                    foreach (bool front in new[] { true, false })
                    {
                        int lx = left ? x0 + 2 : x1 - 4, lz = front ? -D + 2 : -4;
                        int ox = left ? lx : lx + 1, oz = front ? lz : lz + 1;
                        if (style == SCAN) B(lx, y0, lz, lx + 2, y0 + h, lz + 2, LEG);
                        else if (style == MID)
                        {
                            B(lx, y0 + h / 2, lz, lx + 2, y0 + h, lz + 2, LEG);
                            B(ox, y0, oz, ox + 1, y0 + h / 2, oz + 1, LEG);
                        }
                        else
                        {
                            B(lx, y0 + h - 1, lz, lx + 2, y0 + h, lz + 2, METAL);
                            B(ox, y0, oz, ox + 1, y0 + h - 1, oz + 1, METAL);
                            sh.Set(ox, y0, oz, HANDLE);
                        }
                    }
                break;
        }
    }

    void Top(int x0, int y, int W, int D, int t)
    {
        int x1 = x0 + W;
        switch (style)
        {
            case CLASSIC:
                B(x0 - 1, y, -D - 1, x1 + 1, y + 1, 0, TOP);
                B(x0 - 2, y + 1, -D - 2, x1 + 2, y + 2, 0, TOP);
                break;
            case MODERN:
            case JAP:
                B(x0 - 1, y, -D - 1, x1 + 1, y + t, 0, TOP);
                break;
            default:
                B(x0, y, -D, x1, y + t, 0, TOP);
                break;
        }
    }

    /// <summary>Doors, drawers and open bays on the front of a carcass x [x0, x0+W), y [y0, y0+H).</summary>
    void Fronts(int x0, int y0, int W, int H, int D, bool open)
    {
        int fx0 = x0 + 1, fx1 = x0 + W - 1, fy0 = y0 + 1, fy1 = y0 + H - 1;
        int fw = fx1 - fx0;
        if (fw < 4 || fy1 - fy0 < 3) return;
        int nominal = style == JAP || style == SOV ? 20 : 14;
        int n = Math.Max(1, (int)Math.Round((fw + 1) / (double)(nominal + 1)));
        if (open && n >= 3 && n % 2 == 0) n--;
        bool drawerRow = (style == MODERN || style == MID || style == SCAN || style == CLASSIC) && fy1 - fy0 >= 14;
        int dh = drawerRow ? Math.Max(4, (fy1 - fy0) / 4) : 0;
        byte seam = style == MODERN || style == SCAN ? SHADOW : CARC;
        int mid = x0 + W / 2;
        for (int i = 0; i < n; i++)
        {
            int a = fx0 + i * (fw + 1) / n, b = fx0 + (i + 1) * (fw + 1) / n - 1;
            if (i < n - 1) B(b, fy0, -D, b + 1, fy1, -D + 1, seam);
            bool isOpen = open && n >= 3 && i == n / 2 || style == SCAN && n >= 2 && i % 2 == 1;
            bool handleLow = (a + b) / 2 > mid;
            if (isOpen) { OpenBay(a, b, fy0, fy1, D, i == n / 2); continue; }
            int doorTop = fy1;
            if (drawerRow)
            {
                Drawer(a, b, fy1 - dh, fy1, D);
                B(a, fy1 - dh - 1, -D, b, fy1 - dh, -D + 1, seam);
                doorTop = fy1 - dh - 1;
            }
            Door(a, b, fy0, doorTop, D, handleLow);
        }
    }

    void Door(int a, int b, int y0, int y1, int D, bool handleLow)
    {
        int z = -D, w = b - a, h = y1 - y0;
        if (w < 2 || h < 2) return;
        int hx = w < 5 ? (a + b) / 2 : handleLow ? a + 1 : b - 2;
        int ym = y0 + h / 2;
        switch (style)
        {
            case MODERN:
                B(a, y0, z, b, y1, z + 1, FRONT);
                B(hx, ym - h / 6, z - 1, hx + 1, ym + h / 6 + 1, z, HANDLE);
                break;
            case JAP:
                {
                    // two sliding shoji-like panels, the right one set back
                    int m = (a + b) / 2;
                    B(m + 1, y0, z, b, y1, z + 1, 0);
                    Lattice(m, b, y0, y1, z + 1);
                    Lattice(a, m + 1, y0, y1, z);
                    break;
                }
            case MID:
                {
                    // slatted door: grooves between vertical slats, a brass knob
                    B(a, y0, z, b, y1, z + 1, FRONT);
                    for (int x = a + 1; x < b - 1; x += 2)
                    {
                        B(x, y0 + 1, z, x + 1, y1 - 1, z + 1, 0);
                        B(x, y0 + 1, z + 1, x + 1, y1 - 1, z + 2, SHADOW);
                    }
                    if ((hx - a) % 2 == 1) hx = hx > a ? hx - 1 : hx + 1;
                    sh.Set(hx, ym, z - 1, HANDLE);
                    break;
                }
            case SCAN:
                {
                    B(a, y0, z, b, y1, z + 1, FRONT);
                    int c = (a + b) / 2;
                    B(c - 1, y1 - 3, z, c + 1, y1 - 2, z + 1, SHADOW);
                    break;
                }
            case CLASSIC:
                B(a, y0, z, b, y1, z + 1, FRONT);
                if (w >= 6 && h >= 6) B(a + 2, y0 + 2, z - 1, b - 2, y1 - 2, z, ACCENT);
                sh.Set(handleLow ? a : b - 1, ym, z - 1, HANDLE);
                break;
            default:
                {
                    // Soviet: two sliding glass panes
                    int m = (a + b) / 2;
                    B(a, y0, z, b, y1, z + 1, 0);
                    B(m + 1, y0, z + 1, b, y1, z + 2, 0);
                    B(m, y0, z + 2, b, y1, z + 3, GLASS);
                    B(a, y0, z + 1, m + 1, y1, z + 2, GLASS);
                    B(m - 1, ym - h / 6, z, m, ym + h / 6 + 1, z + 1, HANDLE);
                    break;
                }
        }
    }

    void PlainDoor(int a, int b, int y0, int y1, int D, bool handleLow)
    {
        if (b - a < 2 || y1 - y0 < 2) return;
        B(a, y0, -D, b, y1, -D + 1, FRONT);
        sh.Set(handleLow ? a + 1 : b - 2, y0 + (y1 - y0) / 2, -D - 1, HANDLE);
    }

    /// <summary>Shoji-like panel: frame and grid of wood with paper between, at layer z.</summary>
    void Lattice(int a, int b, int y0, int y1, int z)
    {
        B(a, y0, z, b, y1, z + 1, ACCENT);
        for (int x = a + 1; x < b - 1; x++)
            for (int y = y0 + 1; y < y1 - 1; y++)
                if ((x - a) % 4 != 0 && (y - y0) % 5 != 0) sh.Set(x, y, z, PAPER);
    }

    void Drawer(int a, int b, int y0, int y1, int D)
    {
        int z = -D, w = b - a, c = (a + b) / 2, ym = y0 + (y1 - y0) / 2;
        if (w < 2 || y1 <= y0) return;
        B(a, y0, z, b, y1, z + 1, FRONT);
        switch (style)
        {
            case MODERN: B(c - w / 6, ym, z - 1, c + w / 6 + 1, ym + 1, z, HANDLE); break;
            case SCAN: B(c - 1, y1 - 2, z, c + 1, y1 - 1, z + 1, SHADOW); break;
            default: sh.Set(c, ym, z - 1, HANDLE); break;
        }
    }

    void OpenBay(int a, int b, int y0, int y1, int D, bool centre)
    {
        B(a, y0, -D, b, y1, -1, 0);
        B(a, y0, -2, b, y1, -1, SHADOW);
        int y = y0;
        if (y1 - y0 >= 10)
        {
            int ym = y0 + (y1 - y0) / 2;
            B(a, ym, -D, b, ym + 1, -2, CARC);
            if (decor) Books(a + 1, Math.Min(b - 1, a + 9), ym + 1, -D + 2, -2, y1 - ym - 2);
        }
        if (centre && gadgets && b - a >= 6) Gadget(a + 1, y, -D + 2, Math.Min(b - a - 2, 10), -2);
        else if (decor && b - a >= 5 && y1 - y >= 8) Plant((a + b) / 2, y, (-D - 2) / 2);
        else if (decor) Books(a + 1, Math.Min(b - 1, a + 8), y, -D + 2, -2, y1 - y - 1);
    }

    void Gadget(int x, int y, int z0, int w, int z1)
    {
        if (w < 3 || z1 - z0 < 2) return;
        B(x, y, z0, x + w, y + 2, z1, GADGET);
        sh.Set(x + 1, y + 1, z0, TVLED);
        if (w >= 8) B(x + w - 4, y, z0, x + w - 1, y + 1, z0 + 1, LOGO);
    }

    void LoftShelf(int x0, int y0, int W, int H, int D, bool floating)
    {
        int x1 = x0 + W;
        var levels = new List<int>();
        if (!floating) levels.Add(y0 + 2); else levels.Add(y0);
        if (H >= 14) levels.Add(y0 + H / 2 - 1);
        levels.Add(y0 + H - 2);
        foreach (int y in levels) B(x0, y, -D, x1, y + 2, 0, TOP);
        int py0 = floating ? y0 : y0, py1 = y0 + H;
        foreach (int x in new[] { x0, x1 - 1 })
            foreach (int z in new[] { -D, -1 }) B(x, py0, z, x + 1, py1, z + 1, METAL);
        foreach (int y in levels)
        {
            if (y - 1 < py0) continue;
            B(x0, y - 1, -D, x1, y, -D + 1, METAL);
            B(x0, y - 1, -1, x1, y, 0, METAL);
            B(x0, y - 1, -D, x0 + 1, y, 0, METAL);
            B(x1 - 1, y - 1, -D, x1, y, 0, METAL);
        }
        if (levels.Count >= 2 && levels[1] - levels[0] >= 6)
            foreach (int x in new[] { x0, x1 - 1 })
            {
                Line4(x, levels[0] + 2, -D + 1, x, levels[1] - 2, -2, 1, 1, 1, METAL);
                Line4(x, levels[1] - 2, -D + 1, x, levels[0] + 2, -2, 1, 1, 1, METAL);
            }
        if (levels.Count >= 3)
        {
            if (gadgets) Gadget(x0 + W / 2 - 5, levels[1] + 2, -D + 2, 10, -2);
            if (decor)
            {
                Books(x0 + 2, x0 + Math.Min(W / 3, 12), levels[0] + 2, -D + 2, -2, levels[1] - levels[0] - 3);
                if (W >= 30) Plant(x1 - 5, levels[0] + 2, -D / 2);
            }
        }
    }

    /// <summary>Decorative wall panel behind the TV; returns its depth.</summary>
    int BackPanel(int x0, int x1, int y0, int y1)
    {
        switch (style)
        {
            case MODERN:
                Slats(x0, x1, y0, y1);
                return 2;
            case JAP:
                B(x0, y0, -1, x1, y1, 0, PAPER);
                for (int x = x0; x < x1; x++)
                    for (int y = y0; y < y1; y++)
                        if (x == x0 || x == x1 - 1 || y == y0 || y == y1 - 1 || (x - x0) % 8 == 0 || (y - y0) % 10 == 0)
                            sh.Set(x, y, -2, ACCENT);
                return 2;
            case MID:
                B(x0, y0, -1, x1, y1, 0, PANEL2);
                for (int y = y0; y < y1; y++)
                    if ((y - y0) % 4 != 3) B(x0, y, -2, x1, y + 1, -1, PANEL);
                return 2;
            case LOFT:
                B(x0, y0, -1, x1, y1, 0, MORTAR);
                for (int y = y0; y < y1; y++)
                {
                    if ((y - y0) % 3 == 2) continue;
                    int row = (y - y0) / 3, shift = row % 2 == 0 ? 0 : 3;
                    for (int x = x0; x < x1; x++)
                    {
                        if ((x - x0 + shift) % 7 == 6) continue;
                        int brick = (x - x0 + shift) / 7;
                        sh.Set(x, y, -2, Hash(brick, row, 5) % 3 == 0 ? PANEL2 : BRICK);
                    }
                }
                return 2;
            case CLASSIC:
                {
                    B(x0, y0, -1, x1, y1, 0, PANEL);
                    B(x0, y0, -2, x1, y0 + 2, -1, MOLD);                    // skirting
                    int rail = y0 + (y1 - y0) / 3;
                    B(x0, rail, -2, x1, rail + 1, -1, MOLD);                 // chair rail
                    int n = Math.Max(1, (x1 - x0) / 24);
                    for (int i = 0; i < n; i++)
                    {
                        int a = x0 + (x1 - x0) * i / n + 3, b = x0 + (x1 - x0) * (i + 1) / n - 3;
                        Outline(a, b, y0 + 5, rail - 3, -2, MOLD);
                    }
                    Outline(x0 + 3, x1 - 3, rail + 4, y1 - 4, -2, MOLD);
                    return 2;
                }
            default:
                B(x0, y0, -1, x1, y1, 0, PANEL);
                return 1;
        }
    }

    void Outline(int a, int b, int y0, int y1, int z, byte c)
    {
        if (b - a < 3 || y1 - y0 < 3) return;
        B(a, y0, z, b, y0 + 1, z + 1, c); B(a, y1 - 1, z, b, y1, z + 1, c);
        B(a, y0, z, a + 1, y1, z + 1, c); B(b - 1, y0, z, b, y1, z + 1, c);
    }

    void Slats(int x0, int x1, int y0, int y1)
    {
        B(x0, y0, -1, x1, y1, 0, PANEL2);
        for (int x = x0; x < x1; x++)
            if ((x - x0) % 3 != 2) B(x, y0, -2, x + 1, y1, -1, PANEL);
    }

    /// <summary>Side unit of a media wall at x [x0, x0+w); outer = the side away from the TV is at high X.</summary>
    void Side(int x0, int w, int H, int D, bool outerHigh)
    {
        switch (style)
        {
            case MODERN:
                Slats(x0, x0 + w, 0, H);
                FloatShelves(x0, w, H, 2, METAL, 1);
                break;
            case JAP: Kaidan(x0, w, H, D, outerHigh); break;
            case MID: OpenTower(x0, w, H, D); break;
            case SCAN: FloatShelves(x0, w, H, 0, TOP, 2); break;
            case LOFT: LoftTower(x0, w, H, Math.Min(D, 10)); break;
            default: CabinetTower(x0, w, H, D); break;
        }
    }

    void FloatShelves(int x0, int w, int H, int back, byte c, int t)
    {
        int sd = 7;
        int k = 0;
        foreach (double f in new[] { 0.42, 0.6, 0.78 })
        {
            int y = (int)(H * f);
            if (y + 8 > H) continue;
            B(x0 + 1, y, -back - sd, x0 + w - 1, y + t, -back, c);
            if (decor) ShelfDecor(x0 + 2, x0 + w - 2, y + t, -back - sd + 1, -back - 1, k++, Math.Min(8, (int)(H * 0.18)));
        }
    }

    void ShelfDecor(int x0, int x1, int y, int z0, int z1, int k, int maxH)
    {
        int zc = (z0 + z1) / 2;
        switch (k % 3)
        {
            case 0: if (x1 - x0 >= 5) Plant((x0 + x1) / 2, y, zc); break;
            case 1: Books(x0, Math.Min(x1, x0 + 7), y, zc - 2, zc + 2, maxH); break;
            default:
                Vase(x0 + 1, y, zc);
                if (x1 - x0 >= 8) Books(x0 + 4, Math.Min(x1, x0 + 8), y, zc - 2, zc + 2, maxH);
                break;
        }
    }

    /// <summary>Kaidan-dansu: a step chest whose steps go down towards the TV.</summary>
    void Kaidan(int x0, int w, int H, int D, bool outerHigh)
    {
        int s = 3, hs = Math.Max(6, H * 2 / 3 / s);
        for (int i = 0; i < s; i++)
        {
            int a = x0 + i * w / s, b = x0 + (i + 1) * w / s;
            int steps = outerHigh ? i + 1 : s - i;
            int h = hs * steps;
            B(a, 0, -D, b, h - 1, 0, CARC);
            B(a, h - 1, -D, b, h, 0, TOP);
            for (int k = 0; k < steps; k++)
            {
                int y0 = k * hs + 1, y1 = (k + 1) * hs - (k == steps - 1 ? 2 : 1);
                if (y1 - y0 < 2) continue;
                B(a + 1, y0, -D, b - 1, y1, -D + 1, FRONT);
                sh.Set((a + b) / 2, (y0 + y1) / 2, -D - 1, HANDLE);
            }
        }
    }

    void OpenTower(int x0, int w, int H, int D)
    {
        int x1 = x0 + w;
        B(x0, 0, -D, x0 + 1, H, 0, CARC);
        B(x1 - 1, 0, -D, x1, H, 0, CARC);
        B(x0, 0, -D, x1, 2, 0, CARC);
        B(x0, H - 2, -D, x1, H, 0, TOP);
        B(x0 + 1, 2, -1, x1 - 1, H - 2, 0, PANEL2);
        int k = 0;
        for (int y = 2; y + 8 < H - 2; y += 12)
        {
            if (y > 2) B(x0 + 1, y - 1, -D, x1 - 1, y, -1, CARC);
            if (decor) ShelfDecor(x0 + 2, x1 - 2, y, -D + 2, -2, k++ + 1, 9);
        }
    }

    void LoftTower(int x0, int w, int H, int D)
    {
        int x1 = x0 + w;
        foreach (int x in new[] { x0, x1 - 1 })
            foreach (int z in new[] { -D, -1 }) B(x, 0, z, x + 1, H, z + 1, METAL);
        int k = 0;
        for (int y = 2; y + 2 <= H; y += 11)
        {
            B(x0, y, -D, x1, y + 2, 0, TOP);
            B(x0, y - 1, -D, x1, y, -D + 1, METAL);
            if (decor && y + 10 < H) ShelfDecor(x0 + 2, x1 - 2, y + 2, -D + 2, -2, k++, 8);
        }
        B(x0, H - 2, -D, x1, H, 0, TOP);
    }

    void CabinetTower(int x0, int w, int H, int D)
    {
        int x1 = x0 + w;
        B(x0, 0, -D + 1, x1, 2, 0, LEG);
        B(x0, 2, -D, x1, H - 2, 0, CARC);
        Top(x0, H - 2, w, D, 2);
        int lowTop = 2 + (H - 4) / 3;
        int glassTop = style == SOV ? H - 2 - (H - 4) / 5 : H - 3;
        int n = w >= 16 ? 2 : 1;
        int fx0 = x0 + 1, fw = w - 2;
        for (int i = 0; i < n; i++)
        {
            int a = fx0 + i * (fw + 1) / n, b = fx0 + (i + 1) * (fw + 1) / n - 1;
            if (i < n - 1) B(b, 3, -D, b + 1, H - 3, -D + 1, CARC);
            bool hl = i == 1;
            if (style == SOV) PlainDoor(a, b, 3, lowTop - 1, D, hl);
            else Door(a, b, 3, lowTop - 1, D, hl);
            GlassDoor(a, b, lowTop, glassTop, D);
            if (style == SOV) PlainDoor(a, b, glassTop + 1, H - 3, D, hl);
        }
    }

    void GlassDoor(int a, int b, int y0, int y1, int D)
    {
        int z = -D;
        B(a, y0, z, b, y1, z + 1, FRONT);
        if (b - a < 4 || y1 - y0 < 4) return;
        B(a + 1, y0 + 1, z, b - 1, y1 - 1, z + 1, 0);
        B(a + 1, y0 + 1, z + 1, b - 1, y1 - 1, z + 2, GLASS);
        if (style == CLASSIC)
        {
            int m = (a + b) / 2;
            B(m, y0 + 1, z, m + 1, y1 - 1, z + 1, ACCENT);
            for (int y = y0 + 6; y < y1 - 3; y += 6) B(a + 1, y, z, b - 1, y + 1, z + 1, ACCENT);
        }
    }

    // ============================================================== small things

    void Sconce(int x, int y, int zWall, int L)
    {
        B(x, y, zWall - 2, x + 3, y + L, zWall, LAMPBODY);
        B(x + 1, y + 1, zWall - 2, x + 2, y + L - 1, zWall - 1, LAMP);
    }

    void Plant(int cx, int y, int cz)
    {
        B(cx - 1, y, cz - 1, cx + 2, y + 3, cz + 2, POT);
        for (int dy = 0; dy < 5; dy++)
            for (int dx = -3; dx <= 3; dx++)
                for (int dz = -3; dz <= 3; dz++)
                {
                    int r = Math.Abs(dx) + Math.Abs(dz);
                    int lim = dy == 0 ? 1 : dy == 4 ? 1 : dy == 2 ? 3 : 2;
                    if (r > lim) continue;
                    int h = Hash(dx + 5, dy + 5, dz + 5);
                    if (r > 0 && h % 5 == 0) continue;
                    sh.Set(cx + dx, y + 3 + dy, cz + dz, h % 3 == 0 ? PLANT2 : PLANT);
                }
    }

    void Vase(int cx, int y, int cz)
    {
        B(cx - 1, y, cz - 1, cx + 1, y + 4, cz + 1, GLASS);
        B(cx - 1, y + 4, cz - 1, cx, y + 6, cz, PLANT);
    }

    void Books(int x0, int x1, int y, int z0, int z1, int maxH)
    {
        if (maxH < 2 || z1 <= z0) return;
        int i = 0;
        for (int x = x0; x < x1; x++)
        {
            int h = Math.Min(maxH, 3 + Hash(x, y, 7) % 3);
            B(x, y, z0, x + 1, y + h, z1, (byte)(BOOK1 + Hash(x, y, 3) % 3));
            if (++i % 6 == 5) x++;
        }
    }

    // ============================================================== helpers

    void B(int x0, int y0, int z0, int x1, int y1, int z1, byte c)
    {
        if (x1 < x0) { int t = x0; x0 = x1; x1 = t; }
        if (y1 < y0) { int t = y0; y0 = y1; y1 = t; }
        if (z1 < z0) { int t = z0; z0 = z1; z1 = t; }
        sh.FillBox(x0, y0, z0, x1, y1, z1, c);
    }

    /// <summary>Face-connected straight line of tx × ty × tz boxes (one axis step at a time).</summary>
    void Line4(int x0, int y0, int z0, int x1, int y1, int z1, int tx, int ty, int tz, byte c)
    {
        int dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        int n = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz);
        int x = x0, y = y0, z = z0;
        B(x, y, z, x + tx, y + ty, z + tz, c);
        for (int i = 1; i <= n; i++)
        {
            double t = (double)i / n;
            double ex = x0 + dx * t - x, ey = y0 + dy * t - y, ez = z0 + dz * t - z;
            double ax = Math.Abs(ex), ay = Math.Abs(ey), az = Math.Abs(ez);
            if (ax >= ay && ax >= az) x += Math.Sign(ex);
            else if (ay >= az) y += Math.Sign(ey);
            else z += Math.Sign(ez);
            B(x, y, z, x + tx, y + ty, z + tz, c);
        }
    }

    static int Hash(int a, int b, int c) => (int)(((uint)(a * 73856093) ^ (uint)(b * 19349663) ^ (uint)(c * 83492791)) % 1000003);

    // ============================================================== palette

    void SetPalette(string woodName, string tvName)
    {
        int[] body, wood, panel;
        switch (style)
        {
            case JAP: body = new[] { 82, 52, 32 }; wood = new[] { 98, 64, 40 }; panel = new[] { 206, 176, 128 }; break;
            case MID: body = new[] { 120, 78, 46 }; wood = new[] { 120, 78, 46 }; panel = new[] { 150, 104, 64 }; break;
            case SCAN: body = new[] { 228, 226, 220 }; wood = new[] { 200, 164, 112 }; panel = new[] { 214, 214, 208 }; break;
            case LOFT: body = new[] { 44, 44, 46 }; wood = new[] { 130, 88, 54 }; panel = new[] { 130, 88, 54 }; break;
            case CLASSIC: body = new[] { 122, 56, 38 }; wood = new[] { 122, 56, 38 }; panel = new[] { 214, 204, 180 }; break;
            case SOV: body = new[] { 96, 48, 30 }; wood = new[] { 96, 48, 30 }; panel = new[] { 86, 44, 28 }; break;
            default: body = new[] { 84, 87, 87 }; wood = new[] { 132, 90, 36 }; panel = new[] { 132, 90, 36 }; break;
        }
        bool bodyIsWood = style == JAP || style == MID || style == CLASSIC || style == SOV;
        if (woodName != "Auto")
        {
            int[] w;
            switch (woodName)
            {
                case "Oak": w = new[] { 176, 132, 82 }; break;
                case "Birch": w = new[] { 214, 192, 150 }; break;
                case "Dark": w = new[] { 70, 46, 30 }; break;
                case "Cherry": w = new[] { 128, 58, 40 }; break;
                case "White": w = new[] { 230, 228, 222 }; break;
                case "Black": w = new[] { 36, 36, 38 }; break;
                case "Graphite": w = new[] { 84, 87, 87 }; break;
                default: w = new[] { 116, 78, 48 }; break;
            }
            wood = w;
            if (bodyIsWood) body = w;
            if (style == MODERN || style == MID || style == LOFT) panel = w;
        }
        P(CARC, Tint(body, 1.0));
        P(FRONT, Tint(body, style == MODERN ? 1.12 : 1.06));
        P(ACCENT, Tint(body, 0.72));
        P(TOP, Tint(wood, bodyIsWood ? 1.15 : 1.0));
        P(LEG, Tint(wood, 0.8));
        P(PANEL, Tint(panel, 1.0));
        P(PANEL2, Tint(panel, style == SOV ? 0.85 : 0.42));
        P(MOLD, Tint(panel, 1.1));
        P(HANDLE, style == MID || style == CLASSIC || style == SOV ? new[] { 186, 150, 70 } : style == JAP || style == LOFT ? new[] { 40, 40, 42 } : new[] { 160, 162, 166 });
        P(PAPER, new[] { 238, 230, 208 });
        P(SHADOW, new[] { 30, 26, 24 });
        P(METAL, style == LOFT ? new[] { 46, 46, 48 } : new[] { 74, 76, 80 });
        P(LAMP, new[] { 236, 232, 214 });
        P(LAMPBODY, new[] { 40, 43, 43 });
        P(PLANT, new[] { 70, 130, 56 });
        P(PLANT2, new[] { 48, 100, 44 });
        P(POT, style == SCAN || style == MODERN ? new[] { 214, 210, 200 } : new[] { 150, 82, 52 });
        P(BOOK1, new[] { 140, 42, 36 });
        P(BOOK2, new[] { 44, 72, 120 });
        P(BOOK3, new[] { 200, 180, 120 });
        P(GADGET, new[] { 26, 28, 30 });
        P(GLASS, new[] { 150, 186, 196 });
        P(GRILLE, new[] { 22, 22, 24 });
        P(BRICK, new[] { 150, 70, 50 });
        P(MORTAR, new[] { 190, 180, 166 });
        P(LOGO, new[] { 176, 178, 182 });
        int[][] bars = { new[] { 192, 192, 192 }, new[] { 192, 192, 0 }, new[] { 0, 192, 192 }, new[] { 0, 192, 0 }, new[] { 192, 0, 192 }, new[] { 192, 0, 0 }, new[] { 0, 0, 192 } };
        for (int i = 0; i < 7; i++) P((byte)(BAR0 + i), bars[i]);
        P(NOISE1, new[] { 120, 122, 124 });
        P(NOISE2, new[] { 220, 222, 224 });
        P(BLUE, new[] { 20, 60, 200 });
        P(NAVY, new[] { 10, 30, 80 });
        P(PURPLE, new[] { 60, 20, 110 });
        P(TVLED, new[] { 200, 36, 36 });

        int[] tb, tz;   // TV body, front bezel
        string tc = tvName;
        if (tc == "Auto") tc = kind == CRT ? (style == SOV ? "Wood" : "Grey") : "Black";
        switch (tc)
        {
            case "Silver": tb = new[] { 150, 152, 156 }; tz = new[] { 112, 114, 118 }; break;
            case "White": tb = new[] { 228, 228, 224 }; tz = new[] { 204, 204, 200 }; break;
            case "Wood": tb = new[] { 112, 70, 40 }; tz = new[] { 60, 58, 56 }; break;
            case "Grey": tb = new[] { 96, 98, 102 }; tz = new[] { 70, 72, 76 }; break;
            default: tb = new[] { 40, 43, 43 }; tz = new[] { 25, 28, 28 }; break;
        }
        P(TVBODY, tb);
        P(BEZEL, tz);
        P(SCREEN, kind == CRT ? new[] { 40, 48, 46 } : new[] { 8, 10, 12 });
        P(GLARE, kind == CRT ? new[] { 66, 76, 74 } : new[] { 38, 42, 50 });
    }

    void P(byte slot, int[] c) => sh.Palette[slot] = new byte[] { (byte)Clamp255(c[0]), (byte)Clamp255(c[1]), (byte)Clamp255(c[2]), 255 };

    static int Clamp255(int v) => v < 0 ? 0 : v > 255 ? 255 : v;

    static int[] Tint(int[] c, double f) => new[] { Clamp255((int)(c[0] * f)), Clamp255((int)(c[1] * f)), Clamp255((int)(c[2] * f)) };

    // ============================================================== picture
    // Same loader as the billboard: the model is projected from the chosen side, the voxel nearest
    // to the viewer wins; the picture is then scaled to the screen.

    sealed class Picture
    {
        public int W, H;
        public byte[] Px;                 // source palette index per pixel, row 0 = bottom, 0 = empty
        public VoxColor[] Palette;
        public Dictionary<byte, string> Materials;
    }

    sealed class Projections
    {
        public Picture[] Views = new Picture[6];
        public int Auto;
    }

    static readonly object cacheLock = new object();
    static readonly Dictionary<string, (long stamp, Projections pr)> cache = new Dictionary<string, (long, Projections)>(StringComparer.OrdinalIgnoreCase);

    static string[] PictureFiles()
    {
        var list = new List<string>();
        // Subfolders included: a model in a subfolder is listed by its path from models/.
        try { foreach (string f in ModelFiles.GetAllRecursive()) list.Add(ModelFiles.NameFromPath(f) + Path.GetExtension(f)); }
        catch { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        list.Insert(0, NoFiles);
        return list.ToArray();
    }

    void PreparePicture(Picture src)
    {
        int w, h;
        if (fitMode == 2) { w = sw; h = shh; }
        else
        {
            double s = fitMode == 1 ? Math.Min(sw / (double)src.W, shh / (double)src.H) : Math.Max(sw / (double)src.W, shh / (double)src.H);
            w = Math.Max(1, (int)Math.Round(src.W * s));
            h = Math.Max(1, (int)Math.Round(src.H * s));
        }
        pic = Resize(src, w, h);
        picOX = (sw - w) / 2;
        picOY = (shh - h) / 2;

        // colours of the visible part, most used first; the rest go to the nearest kept colour
        var counts = new long[256];
        for (int v = 0; v < shh; v++)
            for (int u = 0; u < sw; u++)
            {
                int pu = u - picOX, pv = v - picOY;
                if (pu < 0 || pv < 0 || pu >= pic.W || pv >= pic.H) continue;
                counts[pic.Px[pv * pic.W + pu]]++;
            }
        var used = new List<int>();
        for (int i = 1; i < 256; i++) if (counts[i] > 0) used.Add(i);
        used.Sort((a, b) => counts[b].CompareTo(counts[a]));
        int keep = Math.Min(used.Count, 255 - PIC0 + 1);
        picSlot = new byte[256];
        sh.Materials = new Dictionary<byte, string>();
        for (int k = 0; k < keep; k++)
        {
            int i = used[k];
            byte slot = (byte)(PIC0 + k);
            picSlot[i] = slot;
            VoxColor c = pic.Palette[i];
            sh.Palette[slot] = new byte[] { c.R, c.G, c.B, 255 };
            if (pic.Materials != null && pic.Materials.TryGetValue((byte)i, out string code) && !string.IsNullOrEmpty(code)) sh.Materials[slot] = code;
        }
        for (int k = keep; k < used.Count; k++)
        {
            VoxColor c = pic.Palette[used[k]];
            long bestD = long.MaxValue; byte best = PIC0;
            for (int q = 0; q < keep; q++)
            {
                VoxColor o = pic.Palette[used[q]];
                long d = (long)(c.R - o.R) * (c.R - o.R) + (long)(c.G - o.G) * (c.G - o.G) + (long)(c.B - o.B) * (c.B - o.B);
                if (d < bestD) { bestD = d; best = picSlot[used[q]]; }
            }
            picSlot[used[k]] = best;
        }
        if (sh.Materials.Count == 0) sh.Materials = null;
    }

    static Picture LoadPicture(string fileName, string view)
    {
        string path = Path.Combine(ModPaths.Models, fileName ?? "");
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
                if (cache.Count >= 2) cache.Clear();
                cache[path] = (stamp, pr);
            }
        }
        int idx = Array.IndexOf(ViewV, view) - 1;
        Picture src = pr.Views[idx < 0 ? pr.Auto : idx] ?? pr.Views[pr.Auto];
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
        CheckPlanes(NX, NY, NZ);
        var cS = new byte[NX * NY]; var dS = Fill(NX * NY, int.MinValue);
        var cN = new byte[NX * NY]; var dN = Fill(NX * NY, int.MaxValue);
        var cE = new byte[NZ * NY]; var dE = Fill(NZ * NY, int.MinValue);
        var cW = new byte[NZ * NY]; var dW = Fill(NZ * NY, int.MaxValue);
        var cT = new byte[NX * NZ]; var dT = Fill(NX * NZ, int.MinValue);
        var cB = new byte[NX * NZ]; var dB = Fill(NX * NZ, int.MaxValue);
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
                        Project(buf[q] + bx, buf[q + 2] + by, bz - buf[q + 1], c, NX, NZ, cS, dS, cN, dN, cE, dE, cW, dW, cT, dT, cB, dB);
                    }
                }
            }
        }
        return MakeViews(cS, cN, cE, cW, cT, cB, NX, NY, NZ, vf.Palette);
    }

    static Projections ReadCompactProjections(string path)
    {
        CompactModelFile.Info info = CompactModelFile.ReadInfo(path);
        if (info.VoxelCount <= 0)
            throw new InvalidOperationException(Lang.L("The picture model is empty.", "Модель картинки пуста."));
        int ox = info.MinX, oy = info.MinY, oz = info.MinZ;
        int NX = info.MaxX - ox + 1, NY = info.MaxY - oy + 1, NZ = info.MaxZ - oz + 1;
        CheckPlanes(NX, NY, NZ);
        var cS = new byte[NX * NY]; var dS = Fill(NX * NY, int.MinValue);
        var cN = new byte[NX * NY]; var dN = Fill(NX * NY, int.MaxValue);
        var cE = new byte[NZ * NY]; var dE = Fill(NZ * NY, int.MinValue);
        var cW = new byte[NZ * NY]; var dW = Fill(NZ * NY, int.MaxValue);
        var cT = new byte[NX * NZ]; var dT = Fill(NX * NZ, int.MinValue);
        var cB = new byte[NX * NZ]; var dB = Fill(NX * NZ, int.MaxValue);
        CompactModelFile.Visit(path, delegate (int vx, int vy, int vz, byte c)
        {
            if (c == 0) return;
            Project(vx - ox, vy - oy, vz - oz, c, NX, NZ, cS, dS, cN, dN, cE, dE, cW, dW, cT, dT, cB, dB);
        });
        var palette = new VoxColor[256];
        for (int i = 0; i < 256; i++)
        {
            byte[] p = info.Palette[i];
            palette[i] = new VoxColor(p[0], p[1], p[2], p[3]);
        }
        return MakeViews(cS, cN, cE, cW, cT, cB, NX, NY, NZ, palette);
    }

    static void CheckPlanes(int NX, int NY, int NZ)
    {
        const long planeLimit = 64L * 1024 * 1024;
        if ((long)NX * NY > planeLimit || (long)NZ * NY > planeLimit || (long)NX * NZ > planeLimit)
            throw new InvalidOperationException(Lang.L("The picture model is too big.", "Модель картинки слишком большая."));
    }

    static void Project(int x, int y, int z, byte c, int NX, int NZ, byte[] cS, int[] dS, byte[] cN, int[] dN, byte[] cE, int[] dE,
        byte[] cW, int[] dW, byte[] cT, int[] dT, byte[] cB, int[] dB)
    {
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

    static Projections MakeViews(byte[] cS, byte[] cN, byte[] cE, byte[] cW, byte[] cT, byte[] cB, int NX, int NY, int NZ, VoxColor[] palette)
    {
        var pr = new Projections();
        pr.Views[0] = Crop(cS, NX, NY, false, false, palette);
        pr.Views[1] = Crop(cN, NX, NY, true, false, palette);
        pr.Views[2] = Crop(cE, NZ, NY, true, false, palette);
        pr.Views[3] = Crop(cW, NZ, NY, false, false, palette);
        pr.Views[4] = Crop(cT, NX, NZ, false, true, palette);
        pr.Views[5] = Crop(cB, NX, NZ, true, true, palette);
        if (pr.Views[0] == null)
            throw new InvalidOperationException(Lang.L("The picture model is empty.", "Модель картинки пуста."));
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

    /// <summary>Resizes a picture; shrinking keeps the most common colour of each area.</summary>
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
                if (sx1 - sx0 == 1 && sy1 - sy0 == 1) { px[v * w + u] = p.Px[sy0 * p.W + sx0]; continue; }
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
}
