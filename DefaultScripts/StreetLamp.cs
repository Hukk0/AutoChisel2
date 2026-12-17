// ============================================================================
// StreetLamp — lamp posts of many kinds and eras:
//   Victorian gas lamp with a ladder bar (London), Paris candelabra with 3-5 lanterns,
//   bishop's crook with a hanging teardrop, New York bracket arm with a scroll brace,
//   Washington Twin-20 globes, park globe, acorn, Stalinist torchere with globes on a granite
//   pedestal, Japanese "suzuran" (lily of the valley) lamp, cobra head and double-arm road
//   lights, Soviet concrete pole with an RKU light, village wooden pole on a concrete stub with
//   insulators and an enamel dish, medieval timber post with a hanging oil lantern, wrought
//   iron post with scrolls, modern LED blade, park bollard, high mast with floodlights,
//   solar street light (panel on top, battery box), Japanese stone lantern (tōrō).
// The light head and the pole can be swapped: lanterns (4-sided, hexagonal Schinkel, Berlin
// wide hat, oil box, hurricane, Moroccan pierced, Chinese paper), acorn, globe, teardrop, lily
// bell, reflector with a glass bowl, enamel dish, industrial cage, cobra, RKU, shoebox LED,
// floodlight; cast fluted, smooth, tapered octagonal, square, twisted forged, concrete, log,
// timber. Decorations: flower baskets, banners (a pattern or a picture from models/), a sign.
// The light (bulbs, mantles, flames, LED panels) has its own colour for a glowing block;
// glass panes and opal globes have their own colours too; "Off" shows the lamps unlit.
// Sizes follow the type, not the height: a taller pole is only a longer pole.
//
// "Game lantern" mode draws no chiseled head: the post becomes a stand for the game's lanterns
// (and chandeliers). The model is block aligned, every lantern gets an empty block cell, and the
// supports follow the game's attachment areas (blocktypes/metal/lantern.json): standing needs
// the 8x8 middle (4..11) of the top face below, hanging the 2x2 middle (7..8) of the face above.
//
// Coordinates: X / Z = plan, Y = up, ground at y = 0. The pole axis runs through the middle
// of voxel column (0, 0), so odd widths stay symmetric. Single arms reach out along +X.
// In game lantern mode everything is shifted by 7 voxels: the axis is the middle of a block.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using AutomaticChiselling;
using Newtonsoft.Json;

public class StreetLampGenerator : IShapeGenerator
{
    public string Name => "StreetLamp";
    public string DisplayName => Lang.L("Street lamp post", "Фонарный столб");
    public string Description => Lang.L(
        "Lamp posts: Victorian gas lamp, Paris candelabra, bishop's crook, bracket arm, Twin-20 globes, park globe, acorn, Stalinist torchere, Japanese lily of the valley, cobra head, double-arm road light, Soviet concrete pole, village wooden pole, medieval post with a lantern, wrought iron, modern LED, bollard, high mast, solar light, Japanese stone lantern, an arch with an openwork wheel. Heads and poles can be swapped; flower baskets, banners (a picture from models/ too), a street sign. 'Game lantern' makes a stand for the game's lanterns.",
        "Фонарные столбы: викторианский газовый, парижский канделябр, посох, кронштейн, двойной с шарами, парковый шар, жёлудь, сталинский торшер, японский «ландыш», «кобра», двухконсольный, советская бетонная опора, деревянный деревенский, средневековый с фонарём, кованый, современный LED, столбик, мачта, на солнечной батарее, японский каменный торо, арка с ажурным колесом. Светильник и столб меняются; кашпо с цветами, баннеры (и с картинкой из models/), табличка. «Игровой фонарь» — стойка под фонари из игры.");

    static readonly string[] Types = { "Victorian", "Candelabra", "Crook", "MastArm", "TwinGlobes", "Globe", "Acorn", "Stalin", "Suzuran",
        "Cobra", "DoubleArm", "Soviet", "Wooden", "Medieval", "Forged", "Modern", "Bollard", "HighMast", "Solar", "Toro", "Arch" };
    static readonly string[] TypesEn = { "Victorian gas lamp", "Paris candelabra (3-5 lanterns)", "Bishop's crook (hanging teardrop)",
        "Bracket arm with a scroll brace (New York)", "Twin globes (Washington Twin-20)", "Globe on a post (park)", "Acorn (historic district)",
        "Stalinist torchere with globes", "Lily of the valley (Japanese suzuran)", "Cobra head (modern road light)", "Double-arm road light",
        "Soviet concrete pole with an RKU light", "Wooden utility pole (village)", "Medieval timber post with a hanging lantern",
        "Wrought iron with scrolls", "Modern LED", "Park bollard", "High mast with floodlights", "Solar street light (panel on top)",
        "Japanese stone lantern (tōrō)", "Arch with an openwork wheel (hanging lantern)" };
    static readonly string[] TypesRu = { "Викторианский", "Парижский канделябр (3–5 фонарей)", "Посох (подвесная «капля»)",
        "Кронштейн с кованой распоркой (Нью-Йорк)", "Двойной с шарами (Вашингтон, Twin-20)", "Шар на столбе (парковый)", "Жёлудь (исторический квартал)",
        "Сталинский торшер с шарами", "Ландыш (японский судзуран)", "«Кобра» (современный дорожный)", "Двухконсольный (шоссе)",
        "Советская бетонная опора с РКУ", "Деревянный столб (деревня)", "Средневековый деревянный с подвесным фонарём",
        "Кованый с завитками", "Современный LED", "Парковый столбик", "Высокая мачта с прожекторами", "На солнечной батарее (панель сверху)",
        "Японский каменный фонарь (торо)", "Арка с ажурным колесом (подвесной фонарь)" };
    static readonly string[] Heads = { "Auto", "Victorian", "Hexagonal", "Acorn", "Globe", "Teardrop", "Lily", "Bell", "Dish", "Bamag", "Oil",
        "Cobra", "RKU", "Shoebox", "Flood", "Storm", "Cage", "Moroccan", "Paper" };
    static readonly string[] HeadsEn = { "Auto", "Victorian lantern (4 sides)", "Hexagonal lantern (Schinkel, Berlin)", "Acorn", "Globe", "Teardrop",
        "Lily bell", "Reflector with a glass bowl", "Enamel dish shade", "Gas lantern with a wide hat (Berlin)", "Oil lantern (box)",
        "Cobra head", "Soviet RKU (glass bowl)", "Flat LED (shoebox)", "Floodlight", "Hurricane lantern (kerosene)", "Industrial cage lamp",
        "Moroccan pierced lantern", "Chinese paper lantern" };
    static readonly string[] HeadsRu = { "Авто", "Викторианский фонарь (4 грани)", "Шестигранный (шинкелевский, Берлин)", "Жёлудь", "Шар", "Капля",
        "Колокольчик ландыша", "Отражатель со стеклянной чашей", "Эмалированная тарелка", "Газовый с широкой шляпой (Берлин)", "Масляный фонарь (ящик)",
        "«Кобра»", "РКУ (советский, стеклянная чаша)", "Плоский LED", "Прожектор", "Керосиновая «летучая мышь»", "Индустриальный в решётке",
        "Марокканский резной", "Китайский бумажный" };
    static readonly string[] Lamps = { "Chiseled", "Game" };
    static readonly string[] LampsEn = { "Chiseled", "None: a stand for game lanterns" };
    static readonly string[] LampsRu = { "Чизленный", "Без фонаря: стойка под игровые фонари" };
    const string Pattern = "(pattern)";
    static readonly string[] Poles = { "Auto", "Cast", "Smooth", "Tapered", "Square", "Twisted", "Concrete", "Log", "Timber" };
    static readonly string[] PolesEn = { "Auto", "Cast iron, fluted", "Smooth tube", "Tapered octagonal", "Square tube", "Twisted forged bar", "Concrete", "Log", "Timber" };
    static readonly string[] PolesRu = { "Авто", "Чугунный литой", "Гладкая труба", "Конический гранёный", "Квадратная труба", "Кованый витой", "Бетонный", "Бревно", "Брус" };
    static readonly string[] Colors = { "Auto", "Black", "DarkGreen", "Galvanized", "Graphite", "Brown", "Blue", "White", "Bronze" };
    static readonly string[] ColorsRu = { "Авто", "Чёрный", "Тёмно-зелёный", "Оцинкованный", "Графит", "Коричневый", "Синий", "Белый", "Бронза" };
    static readonly string[] Gilds = { "Auto", "No", "Yes" };
    static readonly string[] GildsRu = { "Авто", "Нет", "Да" };
    static readonly string[] Glows = { "Auto", "Warm", "Sodium", "White", "Cool", "Off" };
    static readonly string[] GlowsEn = { "Auto", "Warm (gas)", "Orange (sodium)", "White (LED)", "Cool", "Off (unlit)" };
    static readonly string[] GlowsRu = { "Авто", "Тёплый (газ)", "Оранжевый (натрий)", "Белый (LED)", "Холодный", "Выключен" };
    static readonly string[] Decors = { "None", "Flowers", "Banners", "Sign" };
    static readonly string[] DecorsEn = { "None", "Flower baskets", "Banners", "Street name sign" };
    static readonly string[] DecorsRu = { "Нет", "Кашпо с цветами", "Баннеры", "Табличка с названием улицы" };

    public ShapeParameter[] Parameters
    {
        get
        {
            string[] pics = PictureFiles();
            var picLabels = (string[])pics.Clone();
            picLabels[0] = Lang.L("(pattern)", "(узор)");
            return new[]
            {
                Drop("type", Lang.L("Type", "Вид"), "Victorian", Types, Lang.L(TypesEn, TypesRu)),
                Drop("lamp", Lang.L("Lamp", "Фонарь"), "Chiseled", Lamps, Lang.L(LampsEn, LampsRu)),
                new ShapeParameter { Id = "height", Label = Lang.L("Pole height (0 = auto)", "Высота столба (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
                new ShapeParameter { Id = "reach", Label = Lang.L("Arm reach (0 = auto)", "Вылет кронштейна (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
                new ShapeParameter { Id = "lights", Label = Lang.L("Lights (0 = auto)", "Светильников (0 = авто)"), Default = 0, Min = 0, Max = 12 },
                Drop("head", Lang.L("Light head", "Светильник"), "Auto", Heads, Lang.L(HeadsEn, HeadsRu)),
                new ShapeParameter { Id = "headsize", Label = Lang.L("Head width (0 = auto)", "Ширина светильника (0 = авто)"), Default = 0, Min = 0, Max = 4096 },
                Drop("pole", Lang.L("Pole", "Столб"), "Auto", Poles, Lang.L(PolesEn, PolesRu)),
                Drop("color", Lang.L("Metal colour", "Цвет металла"), "Auto", Colors, Lang.L(Colors, ColorsRu)),
                Drop("gilding", Lang.L("Gilded details", "Позолота деталей"), "Auto", Gilds, Lang.L(Gilds, GildsRu)),
                Drop("glow", Lang.L("Light", "Свет"), "Auto", Glows, Lang.L(GlowsEn, GlowsRu)),
                Drop("decor", Lang.L("Decoration", "Украшение"), "None", Decors, Lang.L(DecorsEn, DecorsRu)),
                Drop("picture", Lang.L("Banner picture (models/)", "Картинка на баннерах (models/)"), Pattern, pics, picLabels),
                Drop("view", Lang.L("Picture view", "Вид картинки"), "Auto", ViewV, Lang.L(ViewEn, ViewRu)),
            };
        }
    }

    static readonly string[] ViewV = { "Auto", "South", "North", "East", "West", "Top", "Bottom" };
    static readonly string[] ViewEn = { "Auto (thinnest side)", "From south (+Z)", "From north (−Z)", "From east (+X)", "From west (−X)", "From above", "From below" };
    static readonly string[] ViewRu = { "Авто (тонкая сторона)", "С юга (+Z)", "С севера (−Z)", "С востока (+X)", "С запада (−X)", "Сверху", "Снизу" };

    static ShapeParameter Drop(string id, string label, string def, string[] values, string[] labels) =>
        new ShapeParameter { Id = id, Label = label, Type = ParameterType.Dropdown, Default = def, DropdownValues = values, DropdownLabels = labels };

    const byte POLE = 1, POLE2 = 2, TRIM = 3, GLASS = 4, LIGHT = 5, HOUSING = 6, CONC = 7, CONC2 = 8, WOOD = 9, WOOD2 = 10,
        STONE = 11, STONE2 = 12, INSUL = 13, CABLE = 14, FLOWER1 = 15, FLOWER2 = 16, LEAF = 17, BASKET = 18, BANNER1 = 19, BANNER2 = 20,
        SIGN = 21, SIGNTXT = 22, GLOBE = 23, ENAMEL = 24, RED = 25, PANEL = 26, PANEL2 = 27, PAPER = 28, PAPER2 = 29, MOSS = 30,
        BRASS = 31, BRASS2 = 32;
    const byte PIC0 = 40;   // banner picture colours from here on

    const int VICTORIAN = 0, CANDELABRA = 1, CROOK = 2, MASTARM = 3, TWIN = 4, GLOBEPOST = 5, ACORNPOST = 6, STALIN = 7, SUZURAN = 8,
        COBRA = 9, DOUBLE = 10, SOVIET = 11, WOODEN = 12, MEDIEVAL = 13, FORGED = 14, MODERN = 15, BOLLARD = 16, HIGHMAST = 17,
        SOLAR = 18, TORO = 19, ARCH = 20;
    const int H_VIC = 1, H_HEX = 2, H_ACORN = 3, H_GLOBE = 4, H_TEAR = 5, H_LILY = 6, H_BELL = 7, H_DISH = 8, H_BAMAG = 9, H_OIL = 10,
        H_COBRA = 11, H_RKU = 12, H_SHOE = 13, H_FLOOD = 14, H_STORM = 15, H_CAGE = 16, H_MOROC = 17, H_PAPER = 18, H_GAME = 40;
    const int P_CAST = 1, P_SMOOTH = 2, P_TAPER = 3, P_SQUARE = 4, P_TWIST = 5, P_CONC = 6, P_LOG = 7, P_TIMBER = 8;
    const int TOP = 0, HANG = 1, SIDE = 2;

    // Defaults per type. AutoH is also the type's scale: thicknesses, head and arm sizes come from it,
    // so changing the height only makes the pole longer.
    static readonly int[] AutoH = { 64, 72, 72, 88, 80, 56, 60, 96, 64, 128, 128, 128, 112, 56, 60, 96, 16, 192, 112, 40, 64 };
    static readonly int[] AutoHead = { H_VIC, H_VIC, H_TEAR, H_HEX, H_GLOBE, H_GLOBE, H_ACORN, H_GLOBE, H_LILY, H_COBRA, H_COBRA, H_RKU, H_DISH,
        H_OIL, H_VIC, H_SHOE, H_GLOBE, H_FLOOD, H_SHOE, H_OIL, H_VIC };
    static readonly int[] AutoPole = { P_CAST, P_CAST, P_CAST, P_CAST, P_CAST, P_SMOOTH, P_CAST, P_CAST, P_SMOOTH, P_TAPER, P_TAPER, P_CONC, P_LOG,
        P_TIMBER, P_TWIST, P_SQUARE, P_SMOOTH, P_TAPER, P_TAPER, P_SQUARE, P_CAST };
    static readonly int[] AutoLights = { 1, 3, 1, 1, 2, 1, 1, 5, 4, 1, 2, 1, 1, 1, 1, 1, 1, 6, 1, 1, 1 };
    static readonly double[] HeadK = { 0.15, 0.125, 0.13, 0.11, 0.15, 0.22, 0.17, 0.11, 0.11, 0.075, 0.075, 0.075, 0.085, 0.13, 0.12, 0.09, 0.45, 0.04,
        0.1, 0.3, 0.15 };
    static readonly string[] AutoColor = { "Black", "DarkGreen", "Black", "DarkGreen", "Black", "Graphite", "Black", "Bronze", "DarkGreen",
        "Galvanized", "Galvanized", "Galvanized", "Galvanized", "Black", "Black", "Graphite", "Graphite", "Galvanized", "Galvanized", "Graphite", "Black" };
    static readonly string[] AutoGlow = { "Warm", "Warm", "Warm", "Warm", "Warm", "White", "Warm", "Warm", "Warm", "Sodium", "Sodium", "Sodium",
        "Warm", "Warm", "Warm", "White", "White", "White", "White", "Warm", "Warm" };

    GeneratedShape sh;
    bool drawing = true;
    int type, H, S, n, headKind, poleKind, w, reachP, decor;
    bool headSet, poleSet;
    double rb;          // pole radius from the type's scale
    int decoTop;        // decorations stay below this row (arms and hanging heads are above it)
    bool game;          // stand for game lanterns: no chiseled heads, block aligned
    int OX;             // shift of the whole model in X and Z (7 in game mode: the axis is a block's middle)
    readonly List<int[]> reserved = new List<int[]>();   // block cells kept empty for game lanterns
    Picture banner;     // picture for the banners, or null for the pattern
    byte[] picSlot;

    static int Idx(string[] a, string v) => Math.Max(0, Array.IndexOf(a, v));
    static int Odd(double v) => Math.Max(1, 2 * (int)Math.Floor(v / 2) + 1);
    static int Hash(int a, int b, int c) => (int)(((uint)(a * 73856093) ^ (uint)(b * 19349663) ^ (uint)(c * 83492791)) % 1000003);

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        type = Idx(Types, p.GetString("type", "Victorian"));
        S = AutoH[type];
        game = p.GetString("lamp", "Chiseled") == "Game";
        OX = game ? 7 : 0;
        reserved.Clear();
        n = p.GetInt("lights", 0);
        n = n > 0 ? GeneratorTools.Clamp(n, 1, 12) : AutoLights[type];
        // arms keep the type's size, so a much lower pole would put them underground
        bool armed = !(type == BOLLARD || type == TORO || ((type == VICTORIAN || type == GLOBEPOST || type == ACORNPOST) && n == 1));
        int minH = type == BOLLARD ? 6 : armed ? Math.Max(16, (int)(S * 0.45)) : 16;
        H = p.GetInt("height", 0);
        H = H > 0 ? GeneratorTools.Clamp(H, minH, 16384) : AutoH[type];
        int hk = Idx(Heads, p.GetString("head", "Auto"));
        headSet = hk > 0;
        headKind = headSet ? hk : AutoHead[type];
        int pk = Idx(Poles, p.GetString("pole", "Auto"));
        poleSet = pk > 0;
        poleKind = poleSet ? pk : AutoPole[type];
        int hs = p.GetInt("headsize", 0);
        w = hs > 0 ? Odd(GeneratorTools.Clamp(hs, 3, 4096)) : Math.Max(type == SUZURAN ? 5 : 7, Odd(S * HeadK[type]));
        if (type == STALIN && hs <= 0) w = Math.Max(7, w);
        reachP = GeneratorTools.Clamp(p.GetInt("reach", 0), 0, 16384);
        reachP = Math.Min(reachP, Math.Max(16, H * 2));   // arms much wider than the lamp is tall end up underground
        decor = Idx(Decors, p.GetString("decor", "None"));
        rb = S < 80 ? 1.5 : S < 150 ? 2.3 : 3.2;
        if (game)
        {
            // a game lantern takes a whole block: whole blocks for the height, arms reaching to block middles
            headKind = H_GAME;
            headSet = false;
            w = 9;
            H = Math.Max(type == BOLLARD ? 32 : 48, (int)Math.Round(H / 16.0) * 16);
            if (reachP > 0) reachP = Math.Max(16, (int)Math.Round(reachP / 16.0) * 16);
        }
        else if (type != TORO)
        {
            // a head taller than about half the lamp leaves no room for the post and the arms
            double fit = type == BOLLARD ? 0.75 : 0.55;
            w = Math.Min(w, Math.Max(3, Odd(H * 0.6)));
            while (w > 3 && Measure(headKind, w, TOP) > H * fit) w -= 2;
            // even the smallest head is too tall: the lamp grows to fit it
            int mh = Measure(headKind, w, TOP);
            if (mh > H * fit) H = (int)Math.Ceiling(mh / fit);
        }

        double pw = 2 * rb + 10;
        long est = (long)(H * pw * pw) + (long)n * w * w * w * 3 + (long)(reachP + H) * 40 + 100000;
        GeneratorTools.CheckVoxelBudget(est);

        sh = GeneratedShape.Sparse();
        SetPalette(p.GetString("color", "Auto"), p.GetString("gilding", "Auto"), p.GetString("glow", "Auto"));
        banner = null;
        string picFile = p.GetString("picture", Pattern);
        if (decor == 2 && !string.IsNullOrEmpty(picFile) && picFile != Pattern)
            banner = LoadPicture(picFile, p.GetString("view", "Auto"));
        decoTop = (int)(H * 0.72);
        drawing = true;

        switch (type)
        {
            case VICTORIAN: if (n > 1) Candelabra(); else Victorian(); break;
            case CANDELABRA: Candelabra(); break;
            case CROOK: Crook(); break;
            case MASTARM: MastArm(); break;
            case TWIN: Twin(); break;
            case GLOBEPOST: case ACORNPOST: if (n > 1) Twin(); else PostTop(); break;
            case STALIN: Stalin(); break;
            case SUZURAN: Suzuran(); break;
            case COBRA: case DOUBLE: Davit(); break;
            case SOVIET: Soviet(); break;
            case WOODEN: Wooden(); break;
            case MEDIEVAL: Medieval(); break;
            case FORGED: Forged(); break;
            case MODERN: Modern(); break;
            case BOLLARD: Bollard(); break;
            case HIGHMAST: HighMast(); break;
            case SOLAR: Solar(); break;
            case TORO: Toro(); break;
            case ARCH: Arch(); break;
        }
        // decorations stay below the game lanterns' blocks
        if (game) foreach (int[] c in reserved) decoTop = Math.Min(decoTop, c[1] * 16 - 3);
        if (decor > 0 && H >= 32) Decor();
        if (game)
        {
            // the lanterns' blocks stay empty, whatever an arm or a decoration put there
            foreach (int[] c in reserved) sh.FillBox(c[0] * 16, c[1] * 16, c[2] * 16, c[0] * 16 + 16, c[1] * 16 + 16, c[2] * 16 + 16, 0);
            sh.BlockAligned = true;
        }
        return sh;
    }

    // ================================================================== primitives

    void Set(int x, int y, int z, byte c) { if (drawing && y >= 0 && c != 0) sh.Set(x + OX, y, z + OX, c); }

    void Box(int x0, int y0, int z0, int x1, int y1, int z1, byte c)
    {
        if (!drawing) return;
        if (y0 < 0) y0 = 0;
        if (x1 > x0 && y1 > y0 && z1 > z0) sh.FillBox(x0 + OX, y0, z0 + OX, x1 + OX, y1, z1 + OX, c);
    }

    static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);

    /// <summary>Game mode: a reach that ends in a block's middle (whole blocks from the axis).</summary>
    double Reach(double rr) => game ? Math.Max(16, Math.Round(rr / 16) * 16) : rr;

    /// <summary>Game mode: lanterns sit in block cells, so arms go along the axes only (2 or 4).</summary>
    int Arms(int a) => game && a > 2 ? 4 : a;

    /// <summary>Distance in plan: 0 round, 1 square, 2 octagon, 3 hexagon (flat sides facing ±Z).</summary>
    static double Dist(double dx, double dz, int m)
    {
        double ax = Math.Abs(dx), az = Math.Abs(dz);
        switch (m)
        {
            case 1: return Math.Max(ax, az);
            case 2: return Math.Max(Math.Max(ax, az), (ax + az) * 0.7071);
            case 3: return Math.Max(az, ax * 0.866 + az * 0.5);
            default: return Math.Sqrt(dx * dx + dz * dz);
        }
    }

    delegate byte Paint(int x, int y, int z, double dx, double dz, double d, double R);

    /// <summary>
    /// Solid (or a shell when shell &gt; 0) of revolution around the vertical axis through (cx, cz): radius r(t),
    /// t = 0..1 over rows y0..y1-1. caps: 1 closes the bottom row, 2 the top row of a shell.
    /// </summary>
    void Rev(int y0, int y1, Func<double, double> r, byte c, int m = 0, double shell = 0, double cx = 0.5, double cz = 0.5, Paint paint = null, int caps = 0)
    {
        if (!drawing || y1 <= y0) return;
        int span = y1 - y0;
        // a ring one voxel thick by distance only touches along edges at the diagonals: round and octagonal shells need 1.45
        if (shell > 0 && (m == 0 || m == 2)) shell = Math.Max(shell, 1.45);
        int bx = (int)Math.Floor(cx), bz = (int)Math.Floor(cz);
        for (int y = Math.Max(0, y0); y < y1; y++)
        {
            double t = (y - y0 + 0.5) / span;
            double R = r(t);
            if (R <= 0) continue;
            double inner = R - shell;
            if (shell > 0)
            {
                // close the steps between rows of different radius: the ring must reach under / over the
                // outer layer of its neighbours, or the rows only touch at edges and fall apart
                if (y > y0) inner = Math.Min(inner, r((y - y0 - 0.5) / span) - 1.0);
                if (y < y1 - 1) inner = Math.Min(inner, r((y - y0 + 1.5) / span) - 1.0);
                if ((caps & 1) != 0 && y == y0) inner = -1;
                if ((caps & 2) != 0 && y == y1 - 1) inner = -1;
            }
            int b = (int)Math.Ceiling(m == 3 ? R / 0.866 : R) + 2;   // hexagon corners reach past R
            for (int x = bx - b; x <= bx + b; x++)
                for (int z = bz - b; z <= bz + b; z++)
                {
                    double dx = x + 0.5 - cx, dz = z + 0.5 - cz;
                    double d = Dist(dx, dz, m);
                    if (d > R + 1e-9) continue;
                    if (shell > 0 && d <= inner) continue;
                    byte cc = paint != null ? paint(x, y, z, dx, dz, d, R) : c;
                    if (cc != 0) Set(x, y, z, cc);
                }
        }
    }

    void Ball(double px, double py, double pz, double r, byte c)
    {
        int x0 = (int)Math.Floor(px - r), x1 = (int)Math.Floor(px + r);
        int y0 = (int)Math.Floor(py - r), y1 = (int)Math.Floor(py + r);
        int z0 = (int)Math.Floor(pz - r), z1 = (int)Math.Floor(pz + r);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                for (int z = z0; z <= z1; z++)
                {
                    double dx = x + 0.5 - px, dy = y + 0.5 - py, dz = z + 0.5 - pz;
                    if (dx * dx + dy * dy + dz * dz <= r * r + 1e-9) Set(x, y, z, c);
                }
    }

    /// <summary>A bar between two points: r &lt;= 0.55 is one voxel thick (face-connected steps), else a round bar of radius r.</summary>
    void Seg(double x0, double y0, double z0, double x1, double y1, double z1, double r, byte c)
    {
        if (!drawing) return;
        double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0));
        if (r <= 0.55)
        {
            int steps = Math.Max(1, (int)Math.Ceiling(len * 3));
            int px = (int)Math.Floor(x0), py = (int)Math.Floor(y0), pz = (int)Math.Floor(z0);
            Set(px, py, pz, c);
            for (int i = 1; i <= steps; i++)
            {
                double f = i / (double)steps;
                int x = (int)Math.Floor(x0 + (x1 - x0) * f), y = (int)Math.Floor(y0 + (y1 - y0) * f), z = (int)Math.Floor(z0 + (z1 - z0) * f);
                while (px != x || py != y || pz != z)
                {
                    if (py != y) py += Math.Sign(y - py); else if (px != x) px += Math.Sign(x - px); else pz += Math.Sign(z - pz);
                    Set(px, py, pz, c);
                }
            }
            return;
        }
        int m = Math.Max(1, (int)Math.Ceiling(len * 4));
        for (int i = 0; i <= m; i++)
        {
            double f = i / (double)m;
            Ball(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, z0 + (z1 - z0) * f, r, c);
        }
    }

    void Path(List<double[]> pts, double r, byte c)
    {
        for (int i = 1; i < pts.Count; i++) Seg(pts[i - 1][0], pts[i - 1][1], pts[i - 1][2], pts[i][0], pts[i][1], pts[i][2], r, c);
    }

    static double[] BezPt(double[] p0, double[] p1, double[] p2, double[] p3, double t)
    {
        double a = (1 - t) * (1 - t) * (1 - t), b = 3 * (1 - t) * (1 - t) * t, d = 3 * (1 - t) * t * t, e = t * t * t;
        return new[] { a * p0[0] + b * p1[0] + d * p2[0] + e * p3[0], a * p0[1] + b * p1[1] + d * p2[1] + e * p3[1] };
    }

    /// <summary>Cubic Bezier in the vertical plane through (ox, oz) along (ux, uz); control points are (s along u, y).</summary>
    void Bez(double ox, double oz, double ux, double uz, double[] p0, double[] p1, double[] p2, double[] p3, double th, byte c)
    {
        double len = Math.Abs(p1[0] - p0[0]) + Math.Abs(p1[1] - p0[1]) + Math.Abs(p2[0] - p1[0]) + Math.Abs(p2[1] - p1[1]) + Math.Abs(p3[0] - p2[0]) + Math.Abs(p3[1] - p2[1]);
        int steps = Math.Max(8, (int)(len * 1.5));
        var pts = new List<double[]>();
        for (int i = 0; i <= steps; i++)
        {
            var q = BezPt(p0, p1, p2, p3, i / (double)steps);
            pts.Add(new[] { ox + q[0] * ux, q[1], oz + q[0] * uz });
        }
        Path(pts, th, c);
    }

    /// <summary>Spiral in the vertical plane along u: centre (cs, cy), radius r0 -> r1, from angle a0 turning by 'turns' (negative = clockwise).</summary>
    void Curl(double ox, double oz, double ux, double uz, double cs, double cy, double r0, double r1, double a0, double turns, double th, byte c)
    {
        int steps = Math.Max(12, (int)(Math.Abs(turns) * 2 * Math.PI * Math.Max(r0, r1) * 2.5));
        var pts = new List<double[]>();
        for (int i = 0; i <= steps; i++)
        {
            double f = i / (double)steps, a = a0 + turns * 2 * Math.PI * f, rr = r0 + (r1 - r0) * f;
            double s = cs + rr * Math.Cos(a), y = cy + rr * Math.Sin(a);
            pts.Add(new[] { ox + s * ux, y, oz + s * uz });
        }
        Path(pts, th, c);
    }

    /// <summary>A ball, urn or spike on top of a post, rows y0..y1-1.</summary>
    void Finial(int y0, int y1, double cx = 0.5, double cz = 0.5)
    {
        int h = y1 - y0;
        if (h <= 0) return;
        if (h < 3) { Rev(y0, y1, t => 0.5, TRIM, 0, 0, cx, cz); return; }
        Rev(y0, y0 + 1, t => 1.5, TRIM, 0, 0, cx, cz);
        int bh = h - 2;
        Rev(y0 + 1, y0 + 1 + bh, t => 0.6 + 1.0 * Math.Sin(Math.PI * t), TRIM, 0, 0, cx, cz);
        Rev(y0 + 1 + bh, y1, t => 0.5, TRIM, 0, 0, cx, cz);
    }

    /// <summary>How many solid voxels the model already has from the axis outwards along (dx, dz) at row y.</summary>
    int Ext(int y, int dx, int dz)
    {
        int k = 0;
        while (k < 64 && sh.Get(dx * (k + 1) + OX, y, dz * (k + 1) + OX) != 0) k++;
        return k;
    }

    // ================================================================== poles

    /// <summary>Pole from row y0 up to y1 (exclusive) with its own base; rB / rT = shaft radius at the bottom / top.</summary>
    void Pole(int kind, int y0, int y1, double rB, double rT, bool capital)
    {
        int span = y1 - y0;
        if (span <= 0) return;
        switch (kind)
        {
            case P_CAST:
                {
                    // a plinth, a moulded urn-shaped base, a fluted shaft with a ring, a flared capital
                    // the base keeps the type's size; a taller pole only gets a longer shaft
                    int bs = Math.Min(span, Math.Max(20, S - (y0 > 0 ? y0 : 0)));
                    int bh = bs >= 20 ? GeneratorTools.Clamp((int)Math.Round(bs * 0.16), 4, 30) : Math.Max(1, span / 5);
                    double rP = rB + Math.Max(1.6, rB * 0.85);
                    int pr = bh >= 8 ? 2 : 1;
                    Rev(y0, y0 + pr, t => rP + 0.45, POLE2, 1);
                    if (bh > pr) Rev(y0 + pr, y0 + pr + 1, t => rP + 0.2, TRIM);
                    int u0 = y0 + pr + 1, u1 = y0 + bh - 1;
                    double hiR = rP - 0.2, loR = rB + 0.45;
                    Rev(u0, u1, t => loR + (hiR - loR) * (t < 0.3 ? 1 : Math.Pow(1 - (t - 0.3) / 0.7, 1.8)), POLE);
                    if (bh > pr + 1) Rev(Math.Max(u0, u1), y0 + bh, t => rB + 1.0, TRIM);
                    int s0 = y0 + bh;
                    int top = capital ? Math.Max(s0, y1 - 2) : y1;
                    Rev(s0, top, t => rB + (rT - rB) * t, POLE, 0, 0, 0.5, 0.5,
                        (x, y, z, dx, dz, d, R) => R >= 2.2 && d > R - 1 && ((x + z) & 1) == 0 ? POLE2 : POLE);
                    if (top - s0 > 24)
                    {
                        int ym = s0 + (top - s0) * 45 / 100;
                        Rev(ym, ym + 1, t => rB + (rT - rB) * 0.45 + 0.9, TRIM);
                    }
                    if (capital && y1 - top == 2)
                    {
                        Rev(top, top + 1, t => rT + 0.6, TRIM);
                        Rev(top + 1, y1, t => rT + 1.2, TRIM);
                    }
                    break;
                }
            case P_SMOOTH:
                {
                    Rev(y0, y0 + 1, t => Math.Floor(rB) + 1.45, POLE2, 1);
                    int fl = Math.Min(3, span - 1);
                    Rev(y0 + 1, y0 + 1 + fl, t => rB + 1.0 * (1 - t) + 0.2, POLE);
                    Rev(y0 + 1 + fl, y1, t => rB + (rT - rB) * t, POLE);
                    break;
                }
            case P_TAPER:
                {
                    double pr = Math.Floor(rB) + 2;
                    Rev(y0, y0 + 1, t => pr + 0.45, POLE2, 1);
                    foreach (int sx in new[] { -1, 1 })
                        foreach (int sz in new[] { -1, 1 }) Set((int)(sx * (pr - 1)), y0 + 1, (int)(sz * (pr - 1)), TRIM);
                    Rev(y0 + 1, y1, t => rB + (rT - rB) * t + 0.15, POLE, 2);
                    if (span > 40)
                    {
                        // service hatch on the -Z side
                        int hy = y0 + 4, hy1 = hy + Math.Max(3, Math.Min(span, S) / 16);
                        Rev(hy, hy1, t => rB + 0.15, POLE2, 2, 0, 0.5, 0.5, (x, y, z, dx, dz, d, R) => dz <= -(Math.Floor(R) - 0.1) && Math.Abs(dx) < 1.0 ? POLE2 : (byte)0);
                    }
                    break;
                }
            case P_SQUARE:
                Rev(y0, y0 + 1, t => Math.Floor(rB) + 1.45, POLE2, 1);
                Rev(y0 + 1, y1, t => rB + (rT - rB) * t, POLE, 1);
                break;
            case P_TWIST:
                {
                    double fr = Math.Floor(rB);
                    Rev(y0, y1, t => rB + (rT - rB) * t, POLE, 1, 0, 0.5, 0.5, (x, y, z, dx, dz, d, R) =>
                    {
                        if (d < R - 1) return POLE;
                        int k = (int)Math.Round((Math.Atan2(dz, dx) + Math.PI) / (Math.PI / 4)) & 7;
                        return ((y + k) & 3) == 0 ? POLE2 : POLE;   // a helical stripe reads as a twisted bar
                    });
                    if (span > 10) Rev(y0 + 4, y0 + 5, t => fr + 1.45, TRIM, 1);
                    if (span > 20) Rev(y1 - 3, y1 - 2, t => fr + 1.45, TRIM, 1);
                    if (span > 10)
                        for (int i = 0; i < 4; i++)
                        {
                            // four legs from the collar curling out onto the ground
                            double a = Math.PI / 4 + i * Math.PI / 2, ux = Math.Cos(a), uz = Math.Sin(a);
                            Bez(0.5, 0.5, ux, uz, new[] { fr, y0 + 4.5 }, new[] { fr + 2.5, y0 + 4.5 }, new[] { fr + 3.5, y0 + 2.5 }, new[] { fr + 3.2, y0 + 0.5 }, 0.5, POLE);
                            Curl(0.5, 0.5, ux, uz, fr + 2.2, y0 + 1.5, 1.0, 0.4, 0, 0.75, 0.5, POLE);
                        }
                    break;
                }
            case P_CONC:
                {
                    // rectangular, narrowing upward, with through holes and dirt at the foot
                    double hz = Math.Min(rT, rB);
                    int iz = (int)Math.Floor(hz + 0.05);
                    for (int y = Math.Max(0, y0); y < y1; y++)
                    {
                        double t = (y - y0 + 0.5) / span;
                        int ix = (int)Math.Floor(rB + (rT - rB) * t + 0.05);
                        for (int x = -ix; x <= ix; x++)
                            for (int z = -iz; z <= iz; z++)
                            {
                                bool face = Math.Abs(z) == iz;
                                int k = (y - y0) % 14;
                                bool hole = face && x == 0 && ix >= 2 && y - y0 > 8 && (k == 10 || k == 11);
                                bool dirt = y - y0 < 3 && (Math.Abs(x) == ix || face) && Hash(x, y, z) % 3 == 0;
                                Set(x, y, z, hole || dirt ? CONC2 : CONC);
                            }
                    }
                    break;
                }
            case P_LOG:
                Rev(y0, y1, t => rB + (rT - rB) * t, WOOD, 0, 0, 0.5, 0.5, (x, y, z, dx, dz, d, R) => d > R - 1 && Hash(x, y / 3, z) % 6 == 0 ? WOOD2 : WOOD);
                break;
            case P_TIMBER:
                {
                    // rough stone footing, then a squared post with darker arrises
                    double fw = Math.Floor(rB) + 2;
                    int fh = Math.Min(3, span / 6 + 1);
                    for (int y = y0; y < y0 + fh; y++)
                    {
                        double R = fw + 0.45 - (y == y0 + fh - 1 && fh > 1 ? 1 : 0);
                        Rev(y, y + 1, t => R, STONE, 1, 0, 0.5, 0.5, (x, yy, z, dx, dz, d, RR) => Hash(x / 2, yy, z / 2) % 3 == 0 ? STONE2 : STONE);
                    }
                    Rev(y0 + fh, y1, t => rB + (rT - rB) * t, WOOD, 1, 0, 0.5, 0.5,
                        (x, y, z, dx, dz, d, R) => Math.Abs(Math.Abs(dx) - Math.Abs(dz)) < 0.5 && d > R - 1 ? WOOD2 : WOOD);
                    break;
                }
        }
    }

    // ================================================================== heads

    const double FloodTilt = 50 * Math.PI / 180;   // floodlights aim this far below the horizon

    static bool Directional(int k) => k == H_COBRA || k == H_RKU || k == H_SHOE || k == H_FLOOD;

    /// <summary>Rows the head takes above ay (standing) or below it (hanging), without drawing.</summary>
    int Measure(int kind, int ww, int mode)
    {
        bool was = drawing;
        drawing = false;
        int h = Head(kind, ww, 0.5, 1000, 0.5, mode, 1, 0);
        drawing = was;
        return h;
    }

    /// <summary>
    /// A light head at (ax, ay, az). TOP: stands on row ay (the post ends at ay - 1); HANG: hangs from the bar at
    /// row ay (its top row is ay - 1); SIDE: at the end of an arm along (ux, uz) whose centre row is ay.
    /// Returns the rows taken above ay (TOP) or below it.
    /// </summary>
    int Head(int kind, int ww, double ax, int ay, double az, int mode, double ux, double uz)
    {
        ax = Math.Floor(ax) + 0.5; az = Math.Floor(az) + 0.5;
        if (kind == H_GAME) return GameSeat(ax, ay, az, mode);
        double ul = Math.Sqrt(ux * ux + uz * uz);
        if (ul < 1e-6) { ux = 1; uz = 0; } else { ux /= ul; uz /= ul; }
        if (Directional(kind))
        {
            SideExt(kind, ww, out int L, out int lo, out int hi);
            switch (mode)
            {
                case TOP:
                    // centred over the post on a short stem
                    Rev(ay, ay - lo + 1, t => 0.5, POLE, 0, 0, ax, az);
                    SideHead(kind, ww, ax - ux * L / 2.0, ay - lo, az - uz * L / 2.0, ux, uz);
                    return hi - lo + 1;
                case HANG: SideHead(kind, ww, ax, ay - 1, az, ux, uz); return 1 - lo;
                default: SideHead(kind, ww, ax, ay, az, ux, uz); return -lo;
            }
        }
        if (mode == SIDE) mode = HANG;
        switch (kind)
        {
            case H_HEX: return Vic(ww, ax, ay, az, mode, true);
            case H_ACORN: return Acorn(ww, ax, ay, az, mode);
            case H_GLOBE: return GlobeHead(ww, ax, ay, az, mode);
            case H_TEAR: return Tear(ww, ax, ay, az, mode);
            case H_LILY: return Lily(ww, ax, ay, az, mode);
            case H_BELL: return Bell(ww, ax, ay, az, mode);
            case H_DISH: return Dish(ww, ax, ay, az, mode);
            case H_BAMAG: return Bamag(ww, ax, ay, az, mode);
            case H_OIL: return Oil(ww, ax, ay, az, mode);
            case H_STORM: return Storm(ww, ax, ay, az, mode);
            case H_CAGE: return Cage(ww, ax, ay, az, mode);
            case H_MOROC: return Moroccan(ww, ax, ay, az, mode);
            case H_PAPER: return PaperLantern(ww, ax, ay, az, mode);
            default: return Vic(ww, ax, ay, az, mode, false);
        }
    }

    /// <summary>
    /// Game mode: a seat for a game lantern instead of a head. Standing (TOP): a stem up to the next block
    /// boundary and a 9x9 plate in the top row of that block (covers the 8x8 middle the lantern needs); the
    /// lantern stands in the block above. Hanging: a rod down to the block boundary at or below the bar and a
    /// small plate in the bottom row of that block (covers the 2x2 middle); the lantern hangs in the block below.
    /// The lantern's block is kept empty. Returns 16 when measuring, else the rows taken above / below ay.
    /// </summary>
    int GameSeat(double ax, int ay, double az, int mode)
    {
        if (!drawing) return 16;
        if (mode == TOP)
        {
            int ys = (int)Math.Ceiling(ay / 16.0) * 16;
            if (ys - 1 > ay) Rev(ay, ys - 1, t => 1.0, POLE, 0, 0, ax, az);
            // a stepped capital under the plate
            for (int k = 1; k <= 3; k++)
            {
                int yk = ys - 1 - k;
                double rk = 4.45 - k;
                if (yk >= ay) Rev(yk, yk + 1, t => rk, k == 1 ? TRIM : POLE, 1, 0, ax, az);
            }
            Rev(ys - 1, ys, t => 4.45, TRIM, 1, 0, ax, az);
            Reserve(ax, ys, az);
            return ys + 16 - ay;
        }
        else
        {
            int ys = FloorDiv(ay, 16) * 16;
            if (ay > ys) Rev(ys, ay + 1, t => 0.5, POLE, 0, 0, ax, az);
            Rev(ys, ys + 1, t => 1.45, TRIM, 1, 0, ax, az);
            Rev(ys + 1, ys + 2, t => 2.3, TRIM, 0, 0, ax, az);
            Reserve(ax, ys - 16, az);
            return ay - ys + 16;
        }
    }

    /// <summary>Keeps the block cell holding model point (x, y, z) empty for a game lantern.</summary>
    void Reserve(double x, int y, double z)
    {
        reserved.Add(new[] { FloorDiv((int)Math.Floor(x) + OX, 16), FloorDiv(y, 16), FloorDiv((int)Math.Floor(z) + OX, 16) });
    }

    /// <summary>Hurricane (kerosene) lantern: fuel tank, a bulging glass globe in a wire guard, side air tubes, a vented cap and a bail.</summary>
    int Storm(int ww, double cx, int ay, double cz, int mode)
    {
        int half = Math.Max(2, ww / 2);
        double R = half + 0.35;
        int bt = Math.Max(2, (int)Math.Round(ww * 0.3)), gh = Math.Max(4, (int)Math.Round(ww * 1.0)), ch = 2;
        int h = (mode == TOP ? 1 : 0) + bt + gh + ch + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        if (mode == TOP) { Rev(y, y + 1, t => Math.Max(1.0, R * 0.45), TRIM, 0, 0, cx, cz); y += 1; }
        int t0 = y;
        Rev(y, y + bt, t => R * (0.8 + 0.2 * Math.Sin(Math.PI * Math.Min(1, t * 1.4))), POLE, 0, 0, cx, cz); y += bt;
        int g0 = y, g1 = y + gh;
        double gR = Math.Max(1.5, R * 0.72);
        Rev(g0, g1, t => gR * (0.62 + 0.38 * Math.Sin(Math.PI * t)), GLASS, 0, 1.45, cx, cz);
        Rev((g0 + g1) / 2, (g0 + g1) / 2 + 1, t => gR + 0.6, POLE, 0, 1.0, cx, cz);                                // the guard ring
        Rev(g0, g0 + Math.Max(1, gh / 3), t => 0.5, ENAMEL, 0, 0, cx, cz);                                        // wick
        Rev(g0 + Math.Max(1, gh / 3), g0 + Math.Max(2, gh * 2 / 3), t => Math.Max(0.5, gR * 0.3), LIGHT, 0, 0, cx, cz);   // flame
        y = g1;
        Rev(y, y + 1, t => gR * 0.75 + 0.5, POLE, 0, 0, cx, cz);
        Rev(y + 1, y + 2, t => gR * 0.5 + 0.3, POLE, 0, 0, cx, cz, (x, yy, z, dx, dz, d, RR) => d > RR - 1 && ((x + z) & 1) == 0 ? TRIM : POLE);
        int top = y + ch;
        // side air tubes from the tank up to the cap
        foreach (int s in new[] { -1, 1 })
        {
            double tx = cx + s * (R - 0.5);
            Seg(tx, t0 + bt - 0.5, cz, tx, top - 1.5, cz, 0.5, POLE);
            Seg(tx, top - 1.5, cz, cx + s * (gR * 0.75), top - 1.5, cz, 0.5, POLE);
        }
        // the bail: an arch over the cap
        Seg(cx - R + 0.5, top - 0.5, cz, cx - R + 0.5, top + 0.5, cz, 0.5, TRIM);
        Seg(cx + R - 0.5, top - 0.5, cz, cx + R - 0.5, top + 0.5, cz, 0.5, TRIM);
        Seg(cx - R + 0.5, top + 1.5, cz, cx + R - 0.5, top + 1.5, cz, 0.5, TRIM);
        if (mode != TOP) Rev(top, top + 2, t => 0.5, POLE, 0, 0, cx, cz);
        return h;
    }

    /// <summary>Industrial cage lamp: a bulb in a wire guard of ribs and rings under (or over) a small metal shade.</summary>
    int Cage(int ww, double cx, int ay, double cz, int mode)
    {
        int half = Math.Max(2, ww / 2);
        double R = half + 0.35;
        int gh = Math.Max(4, (int)Math.Round(ww * 1.0)), sh2 = Math.Max(2, (int)Math.Round(ww * 0.3));
        int h = 2 + gh + sh2 + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        bool up = mode == TOP;
        if (up)
        {
            Foot(cx, y, cz, mode, half); y += 2;
            Rev(y, y + 1, t => R * 0.55, HOUSING, 0, 0, cx, cz);   // socket cup under the bulb
        }
        else
        {
            Rev(y, y + 2, t => 0.5, POLE, 0, 0, cx, cz); y += 2;   // the guard's bottom knob
        }
        int g0 = y, g1 = y + gh;
        // ribs along the axes and two rings, following a rounded profile
        Rev(g0, g1, t => R * (0.55 + 0.45 * Math.Sin(Math.PI * Math.Min(1, up ? 0.15 + t : 0.15 + (1 - t)))), POLE, 0, 1.45, cx, cz, (x, yy, z, dx, dz, d, RR) =>
        {
            bool rib = Math.Abs(dx) < 0.6 || Math.Abs(dz) < 0.6;   // diagonal wires would only touch along edges
            bool ring = yy == g0 || yy == g1 - 1 || yy == (g0 + g1) / 2;
            return rib || ring ? POLE : (byte)0;
        }, 3);
        int bc = (g0 + g1) / 2;
        int br = Math.Max(1, gh / 4);
        for (int yy = bc - br; yy <= bc + br; yy++)
        {
            double f = 1 - Math.Pow((yy + 0.5 - (bc + 0.5)) / (br + 0.5), 2);
            Rev(yy, yy + 1, t => Math.Max(0.5, R * 0.42 * Math.Sqrt(Math.Max(0, f)) + 0.3), LIGHT, 0, 0, cx, cz);
        }
        Rev(up ? g0 : bc + br + 1, up ? bc - br : g1, t => 0.5, TRIM, 0, 0, cx, cz);   // socket stem to the bulb
        y = g1;
        if (up)
        {
            Rev(y, y + sh2, t => R * (0.5 - 0.3 * t) + 0.5, HOUSING, 0, 0, cx, cz); y += sh2;
            Crown(cx, y, cz, mode);
        }
        else
        {
            // the shade: a shallow cone, wide at the bottom
            Rev(y, y + sh2, t => (R + 1.0) * (1 - t) + 1.0 * t + 0.3, HOUSING, 0, 0, cx, cz); y += sh2;
            Crown(cx, y, cz, mode);
        }
        return h;
    }

    /// <summary>Moroccan pierced lantern: a brass body (cone, drum, onion dome) with a lattice of holes that glow.</summary>
    int Moroccan(int ww, double cx, int ay, double cz, int mode)
    {
        int half = Math.Max(2, ww / 2);
        double R = half + 0.35;
        int bh = Math.Max(2, (int)Math.Round(ww * 0.35)), dh = Math.Max(3, (int)Math.Round(ww * 0.9)), oh = Math.Max(3, (int)Math.Round(ww * 0.7));
        int h = 2 + bh + dh + oh + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        Foot(cx, y, cz, mode, half); y += 2;
        int y0 = y;
        Func<int, double, byte> holes = (yy, a) =>
        {
            int u = (int)Math.Round(a / (2 * Math.PI) * Math.Max(8, 2 * Math.PI * R));
            return ((u + yy) & 3) == 0 && ((u - yy) & 3) == 0 ? LIGHT : BRASS;
        };
        Rev(y, y + bh, t => R * (0.45 + 0.55 * t), BRASS, 2, 1.0, cx, cz, (x, yy, z, dx, dz, d, RR) => d > RR - 1 ? holes(yy, Math.Atan2(dz, dx)) : BRASS, 1);
        y += bh;
        int d0 = y;
        Rev(y, y + dh, t => R, BRASS, 2, 1.0, cx, cz, (x, yy, z, dx, dz, d, RR) =>
            yy == d0 || yy == d0 + dh - 1 ? BRASS2 : holes(yy, Math.Atan2(dz, dx)));
        Rev(y0 + 1, y + dh, t => Math.Max(0.5, R * 0.3), LIGHT, 0, 0, cx, cz);   // the lamp stands on the bottom
        // bands at both ends of the drum reach in over the cone's rim
        Rev(d0, d0 + 1, t => R, BRASS2, 2, 2.5, cx, cz);
        Rev(d0 + dh - 1, d0 + dh, t => R, BRASS2, 2, 2.5, cx, cz);
        y += dh;
        // the dome is closed underneath, so it sits on the drum
        Rev(y, y + oh, t => R * (t < 0.3 ? 1.08 : 1.08 * Math.Pow(Math.Max(0, 1 - (t - 0.3) / 0.7), 1.3)) + 0.3, BRASS, 2, 1.0, cx, cz,
            (x, yy, z, dx, dz, d, RR) => d > RR - 1 && yy > y && yy < y + oh - 1 ? holes(yy, Math.Atan2(dz, dx)) : BRASS, 3);
        y += oh;
        if (mode == TOP) { Rev(y, y + 1, t => 0.5, BRASS, 0, 0, cx, cz); Rev(y + 1, y + 2, t => 0.5, BRASS, 0, 0, cx, cz); }
        else Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Chinese paper lantern: a round ribbed red body between gilded caps, a tassel below when it hangs.</summary>
    int PaperLantern(int ww, double cx, int ay, double cz, int mode)
    {
        int half = Math.Max(2, ww / 2);
        double R = half + 0.35;
        int gh = Math.Max(4, (int)Math.Round(ww * 0.95)), tas = mode == TOP ? 0 : Math.Max(2, ww / 3);
        int h = tas + 1 + gh + 1 + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        if (tas > 0)
        {
            for (int k = 0; k < tas; k++) Set((int)Math.Floor(cx), y + k, (int)Math.Floor(cz), k == 0 ? PAPER2 : PAPER2);
            Rev(y, y + 1, t => 1.0, PAPER2, 0, 0, cx, cz);
            y += tas;
        }
        Rev(y, y + 1, t => R * 0.45 + 0.3, TRIM, 0, 0, cx, cz); y += 1;
        int g0 = y;
        Rev(y, y + gh, t => R * Math.Sqrt(Math.Max(0, 1 - Math.Pow(2 * t - 1, 2) * 0.75)) + 0.3, PAPER, 0, 1.45, cx, cz, (x, yy, z, dx, dz, d, RR) =>
            d > RR - 1 && Math.Cos(Math.Atan2(dz, dx) * Math.Max(6, half * 2)) > 0.82 ? PAPER2 : PAPER, 3);
        Rev(g0, g0 + gh, t => 0.5, TRIM, 0, 0, cx, cz);                                   // the frame's middle wire
        Rev(g0 + gh / 3, g0 + gh * 2 / 3 + 1, t => Math.Max(0.5, R * 0.3), LIGHT, 0, 0, cx, cz);
        y += gh;
        Rev(y, y + 1, t => R * 0.45 + 0.3, TRIM, 0, 0, cx, cz); y += 1;
        if (mode == TOP) { Rev(y, y + 2, t => 0.5, TRIM, 0, 0, cx, cz); Rev(g0 - 1, g0, t => 0.5, TRIM, 0, 0, cx, cz); }
        else Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Bottom 2 rows: a cup on the post (standing) or a small drop (hanging).</summary>
    void Foot(double cx, int y, double cz, int mode, double half)
    {
        if (mode == TOP)
        {
            Rev(y, y + 1, t => Math.Max(0.5, half * 0.3), TRIM, 0, 0, cx, cz);
            Rev(y + 1, y + 2, t => Math.Max(1.0, half * 0.5), TRIM, 0, 0, cx, cz);
        }
        else
        {
            Rev(y, y + 1, t => 0.5, TRIM, 0, 0, cx, cz);
            Rev(y + 1, y + 2, t => 1.0, TRIM, 0, 0, cx, cz);
        }
    }

    /// <summary>Top 2 rows: a finial (standing) or the hook it hangs from.</summary>
    void Crown(double cx, int y, double cz, int mode)
    {
        if (mode == TOP) { Rev(y, y + 1, t => 1.0, TRIM, 0, 0, cx, cz); Rev(y + 1, y + 2, t => 0.5, TRIM, 0, 0, cx, cz); }
        else Rev(y, y + 2, t => 0.5, POLE, 0, 0, cx, cz);
    }

    static bool Corner(double dx, double dz, double R, bool hex)
    {
        if (!hex) return Math.Abs(Math.Abs(dx) - Math.Abs(dz)) < 0.6 && Math.Max(Math.Abs(dx), Math.Abs(dz)) > R - 1.6;
        double a = Math.Atan2(dz, dx), k = Math.Round(a / (Math.PI / 3)) * (Math.PI / 3);
        return Math.Abs(a - k) * Math.Sqrt(dx * dx + dz * dz) < 0.75;
    }

    /// <summary>Victorian 4-sided lantern widening upward (or the hexagonal Schinkel one): glass between corner bars, a roof, a crown.</summary>
    int Vic(int ww, double cx, int ay, double cz, int mode, bool hex)
    {
        int half = ww / 2;
        int gh = Math.Max(4, (int)Math.Round(ww * (hex ? 1.15 : 1.25)));
        int rh = Math.Max(2, (int)Math.Round(ww * (hex ? 0.5 : 0.45)));
        int h = 2 + 1 + gh + 1 + rh + 1 + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        int m = hex ? 3 : 1;
        double b0 = half * (hex ? 0.5 : 0.62), b1 = half;
        Foot(cx, y, cz, mode, half); y += 2;
        Rev(y, y + 1, t => b0 + 0.45, POLE, m, 0, cx, cz); y += 1;
        int g0 = y, g1 = y + gh;
        Rev(g0, g1, t => b0 + (b1 - b0) * t + 0.45, GLASS, m, 1, cx, cz, (x, yy, z, dx, dz, d, R) =>
            yy == g0 || yy == g1 - 1 || Corner(dx, dz, R, hex) ? POLE : GLASS, 3);
        Rev(g0, g0 + Math.Max(2, gh / 3), t => half >= 5 ? 1.0 : 0.5, LIGHT, 0, 0, cx, cz);   // gas mantles
        y = g1;
        Rev(y, y + 1, t => b1 + 1.45, TRIM, m, 0, cx, cz); y += 1;
        if (hex) Rev(y, y + rh, t => (b1 + 0.6) * Math.Pow(1 - t, 1.4) + 0.9, POLE, m, 0, cx, cz);
        else Rev(y, y + rh, t => (b1 + 0.5) * (1 - t) + 1.0 * t + 0.45, POLE, m, 0, cx, cz);
        y += rh;
        Rev(y, y + 1, t => 1.5, TRIM, 0, 0, cx, cz); y += 1;
        Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Acorn: opal globe widest low down, a ribbed crown with a finial.</summary>
    int Acorn(int ww, double cx, int ay, double cz, int mode)
    {
        int half = ww / 2;
        double R = half + 0.35;
        int gh = Math.Max(4, (int)Math.Round(ww * 1.3)), ch = Math.Max(2, (int)Math.Round(ww * 0.35));
        int h = 2 + gh + 1 + ch + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        Foot(cx, y, cz, mode, half); y += 2;
        Func<double, double> f = t => t < 0.35 ? 0.62 + 0.38 * Math.Sin(Math.PI / 2 * t / 0.35) : 1 - 0.58 * Math.Pow((t - 0.35) / 0.65, 1.6);
        Rev(y, y + gh, t => R * f(t), GLOBE, 0, 1.45, cx, cz, null, 1);
        Rev(y, y + (int)(gh * 0.6), t => Math.Max(0.5, R * 0.28), LIGHT, 0, 0, cx, cz);
        Rev(y + (int)(gh * 0.6), y + gh, t => 0.5, TRIM, 0, 0, cx, cz);
        y += gh;
        Rev(y, y + 1, t => R * 0.42 + 1.0, TRIM, 0, 0, cx, cz); y += 1;
        Rev(y, y + ch, t => R * 0.42 * (1 - t) + 0.6, POLE, 0, 0, cx, cz, (x, yy, z, dx, dz, d, RR) =>
            d > RR - 1 && Math.Cos(Math.Atan2(dz, dx) * 4) > 0.4 ? TRIM : POLE);
        y += ch;
        Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Opal globe on a collar (or under a small cap when hanging), the lamp on a socket inside.</summary>
    int GlobeHead(int ww, double cx, int ay, double cz, int mode)
    {
        int half = ww / 2;
        double R = half + 0.35;
        int gh = ww;
        int h = 2 + gh + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        Foot(cx, y, cz, mode, half); y += 2;
        Rev(y, y + gh, t => R * Math.Sqrt(Math.Max(0, 1 - (2 * t - 1) * (2 * t - 1))) + 0.3, GLOBE, 0, 1.45, cx, cz, null, 3);
        int mid = y + gh / 2, lr = Math.Max(1, gh / 5);
        Rev(mid - lr, mid + lr + 1, t => Math.Max(0.5, R * 0.3), LIGHT, 0, 0, cx, cz);
        if (mode == TOP) Rev(y, mid - lr, t => 0.5, TRIM, 0, 0, cx, cz);
        else Rev(mid + lr + 1, y + gh, t => 0.5, TRIM, 0, 0, cx, cz);
        y += gh;
        if (mode == TOP) { Rev(y, y + 1, t => Math.Max(1.0, R * 0.25), TRIM, 0, 0, cx, cz); Rev(y + 1, y + 2, t => 0.5, TRIM, 0, 0, cx, cz); }
        else { Rev(y, y + 1, t => Math.Max(1.0, R * 0.4), POLE, 0, 0, cx, cz); Rev(y + 1, y + 2, t => 0.5, POLE, 0, 0, cx, cz); }
        return h;
    }

    /// <summary>Teardrop: glass bulb, rounded below and narrowing up into a domed crown.</summary>
    int Tear(int ww, double cx, int ay, double cz, int mode)
    {
        int half = ww / 2;
        double R = half + 0.35;
        int gh = Math.Max(4, (int)Math.Round(ww * 1.15)), ch = Math.Max(2, (int)Math.Round(ww * 0.4));
        int h = 2 + gh + 1 + ch + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        Foot(cx, y, cz, mode, half); y += 2;
        Func<double, double> f = t => t < 0.38 ? Math.Sqrt(Math.Max(0, 1 - Math.Pow((0.38 - t) / 0.4, 2))) : 1 - 0.42 * Math.Pow((t - 0.38) / 0.62, 1.3);
        Rev(y, y + gh, t => R * f(t) + 0.2, GLASS, 0, 1.45, cx, cz, null, 1);
        Rev(y + gh / 3, y + gh * 2 / 3, t => Math.Max(0.5, R * 0.3), LIGHT, 0, 0, cx, cz);
        Rev(y + gh * 2 / 3, y + gh, t => 0.5, TRIM, 0, 0, cx, cz);
        if (mode == TOP) Rev(y, y + gh / 3, t => 0.5, TRIM, 0, 0, cx, cz);
        y += gh;
        Rev(y, y + 1, t => R * 0.58 + 1.0, TRIM, 0, 0, cx, cz); y += 1;
        Rev(y, y + ch, t => R * 0.6 * Math.Sqrt(Math.Max(0, 1 - t * t * 0.85)) + 0.5, POLE, 0, 0, cx, cz);
        y += ch;
        Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Lily of the valley bell: open below with a scalloped rim, the bulb on a stalk inside.</summary>
    int Lily(int ww, double cx, int ay, double cz, int mode)
    {
        int half = ww / 2;
        double R = half + 0.35;
        int bh = Math.Max(3, (int)Math.Round(ww * 0.85));
        int h = 1 + bh + 1 + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        // the flared rim reaches in under the bell's lowest row, or big bells lose it
        Rev(y, y + 1, t => R + 0.3, GLOBE, 0, Math.Max(1.45, R * 0.05 + 1.45), cx, cz, (x, yy, z, dx, dz, d, RR) => Math.Cos(Math.Atan2(dz, dx) * 6) > -0.3 ? GLOBE : (byte)0);
        Rev(y + 1, y + 1 + bh, t => R * (0.95 - 0.5 * Math.Pow(t, 1.3)), GLOBE, 0, 1.0, cx, cz, null, 2);
        int lt = y + 1 + Math.Max(1, bh / 3);
        Rev(y, y + 1, t => 0.5, TRIM, 0, 0, cx, cz);                        // pistil / post contact
        Rev(y + 1, lt, t => Math.Max(0.5, R * 0.3), LIGHT, 0, 0, cx, cz);
        Rev(lt, y + 1 + bh, t => 0.5, TRIM, 0, 0, cx, cz);
        y += 1 + bh;
        Rev(y, y + 1, t => R * 0.45 + 0.3, POLE, 0, 0, cx, cz); y += 1;    // calyx
        Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Metal reflector dome over a glass bowl (early 20th century pendant).</summary>
    int Bell(int ww, double cx, int ay, double cz, int mode)
    {
        int half = ww / 2;
        double R = half + 0.35;
        int bd = Math.Max(2, (int)Math.Round(ww * 0.3)), dh = Math.Max(2, (int)Math.Round(ww * 0.42));
        int h = bd + 1 + dh + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        Rev(y, y + bd, t => R * 0.72 * Math.Sqrt(Math.Max(0, 1 - (1 - t) * (1 - t))) + 0.3, GLASS, 0, 1.45, cx, cz, null, 1);
        y += bd;
        Rev(y - Math.Max(1, bd / 2), y, t => Math.Max(0.5, R * 0.3), LIGHT, 0, 0, cx, cz);
        Rev(y, y + 1, t => R, TRIM, 0, 0, cx, cz); y += 1;
        Rev(y, y + dh, t => R * (1 - 0.72 * Math.Pow(t, 1.4)), HOUSING, 0, 1.0, cx, cz, null, 2);
        y += dh;
        Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Flat enamel dish shade, white inside, the bulb under it (village lamp).</summary>
    int Dish(int ww, double cx, int ay, double cz, int mode)
    {
        int half = ww / 2;
        double R = half + 0.35;
        int dd = Math.Max(2, (int)Math.Round(ww * 0.22));
        int h = 1 + dd + 2 + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        Rev(y + 1, y + 1 + dd, t => R * (1 - 0.62 * t), HOUSING, 0, 2.0, cx, cz, (x, yy, z, dx, dz, d, RR) => d > RR - 1.0 || yy == y + dd ? HOUSING : ENAMEL, 2);
        Rev(y, y + 1, t => 0.5, LIGHT, 0, 0, cx, cz);
        Rev(y + 1, y + dd, t => 1.0, LIGHT, 0, 0, cx, cz);
        y += 1 + dd;
        Rev(y, y + 2, t => 1.0, HOUSING, 0, 0, cx, cz); y += 2;
        Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Berlin gas lantern: short octagonal glass body under a wide flat hat.</summary>
    int Bamag(int ww, double cx, int ay, double cz, int mode)
    {
        int half = ww / 2;
        double R = half + 0.35;
        int gh = Math.Max(3, (int)Math.Round(ww * 0.7)), hh = Math.Max(2, (int)Math.Round(ww * 0.3));
        int h = 2 + 1 + gh + hh + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        Foot(cx, y, cz, mode, half); y += 2;
        Rev(y, y + 1, t => R * 0.55, POLE, 2, 0, cx, cz); y += 1;
        int g1 = y + gh;
        int g0 = y;
        Rev(y, g1, t => R * 0.6, GLASS, 2, 1.0, cx, cz, (x, yy, z, dx, dz, d, RR) => yy == g0 || yy == g1 - 1 || Math.Abs(dx) < 0.6 || Math.Abs(dz) < 0.6 ? POLE : GLASS, 1);
        Rev(y, y + Math.Max(1, gh * 6 / 10), t => half >= 5 ? 1.0 : 0.5, LIGHT, 0, 0, cx, cz);
        y = g1;
        Rev(y, y + hh, t => (R + 1.2) * (1 - t) + R * 0.25 * t, HOUSING, 2, 0, cx, cz); y += hh;
        Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Box lantern of an old street: straight sides, corner posts, a candle, a pyramid roof.</summary>
    int Oil(int ww, double cx, int ay, double cz, int mode)
    {
        int half = ww / 2;
        int bh = Math.Max(3, (int)Math.Round(ww * 1.1)), rh = Math.Max(2, half + 1);
        int h = 2 + 1 + bh + rh + 2;
        if (!drawing) return h;
        int y = mode == TOP ? ay : ay - h;
        Foot(cx, y, cz, mode, half); y += 2;
        Rev(y, y + 1, t => half + 0.45, POLE, 1, 0, cx, cz); y += 1;
        int b1 = y + bh;
        Rev(y, b1, t => half - 0.55, GLASS, 1, 1, cx, cz, (x, yy, z, dx, dz, d, R) => yy == b1 - 1 || Corner(dx, dz, R, false) ? POLE : GLASS);
        int ch = Math.Max(1, bh / 3);
        Rev(y, y + ch, t => half >= 4 ? 1.0 : 0.5, ENAMEL, 0, 0, cx, cz);   // candle
        Rev(y + ch, y + ch + 2, t => 0.5, LIGHT, 0, 0, cx, cz);             // flame
        y = b1;
        Rev(y, y + rh, t => (half + 0.45) * (1 - t) + 0.45, POLE, 1, 0, cx, cz); y += rh;
        Crown(cx, y, cz, mode);
        return h;
    }

    /// <summary>Length along the arm and the rows below / above the arm's centre row for the directional heads.</summary>
    static void SideExt(int kind, int ww, out int L, out int lo, out int hi)
    {
        switch (kind)
        {
            case H_RKU:
                {
                    L = Math.Max(6, (int)Math.Round(ww * 1.6));
                    int hh = Math.Max(3, (int)Math.Round(ww * 0.4)), bd = Math.Max(2, (int)Math.Round(ww * 0.3));
                    lo = -1 - bd; hi = hh - 2; return;
                }
            case H_SHOE:
                {
                    L = Math.Max(5, (int)Math.Round(ww * 1.5));
                    int hh = ww >= 11 ? 3 : 2;
                    lo = -((hh - 1) / 2); hi = lo + hh - 1; return;
                }
            case H_FLOOD:
                {
                    int d = Math.Max(3, ww / 2 + 1), fh = Math.Max(3, (int)Math.Round(ww * 0.7));
                    double T = FloodTilt;
                    L = (int)Math.Ceiling((d + 1) * Math.Cos(T) + fh / 2.0 * Math.Sin(T)) + 1;
                    lo = -(int)Math.Ceiling(fh / 2.0 * Math.Cos(T) + (d + 1) * Math.Sin(T));
                    hi = (int)Math.Ceiling(fh / 2.0 * Math.Cos(T)) + 1;
                    return;
                }
            default:
                {
                    L = Math.Max(6, (int)Math.Round(ww * 1.9));
                    int hh = Math.Max(3, (int)Math.Round(ww * 0.38));
                    lo = -1; hi = hh - 2; return;
                }
        }
    }

    /// <summary>Draws a directional head whose root is at (ax, yc, az) and which extends along (ux, uz).</summary>
    void SideHead(int kind, int ww, double ax, int yc, double az, double ux, double uz)
    {
        if (!drawing) return;
        SideExt(kind, ww, out int L, out int lo, out int hi);
        int B = L + ww + 2;
        int bx = (int)Math.Floor(ax), bz = (int)Math.Floor(az);
        // at a slant thin parts would only touch along voxel edges: widen them a little
        bool slant = Math.Abs(ux) > 0.05 && Math.Abs(uz) > 0.05;
        for (int x = bx - B; x <= bx + B; x++)
            for (int z = bz - B; z <= bz + B; z++)
            {
                double px = x + 0.5 - ax, pz = z + 0.5 - az;
                double s = px * ux + pz * uz, q = -px * uz + pz * ux;
                if (slant) q = Math.Sign(q) * Math.Max(0, Math.Abs(q) - 0.3);
                if (s < -1 || s > L + 2) continue;
                for (int y = yc + lo - 1; y <= yc + hi + 1; y++)
                {
                    byte c = SideVoxel(kind, ww, L, s, q, y - yc);
                    if (c != 0) Set(x, y, z, c);
                }
            }
    }

    static byte SideVoxel(int kind, int ww, int L, double s, double q, int dy)
    {
        double half = ww / 2.0, aq = Math.Abs(q);
        switch (kind)
        {
            case H_SHOE:
                {
                    // flat LED blade, chamfered on top, the light panel underneath
                    int hh = ww >= 11 ? 3 : 2, lo = -((hh - 1) / 2), top = lo + hh - 1;
                    if (s < -0.01 || s > L || aq > half - 0.4 || dy < lo || dy > top) return 0;
                    if (dy == top && (aq > half - 1.4 || s > L - 1)) return 0;
                    if (dy == lo && aq <= half - 1.4 && s >= 1 && s <= L - 1) return LIGHT;
                    return HOUSING;
                }
            case H_FLOOD:
                {
                    // box projector tilted down on a short yoke
                    int d = Math.Max(3, ww / 2 + 1), fh = Math.Max(3, (int)Math.Round(ww * 0.7));
                    double T = FloodTilt, cT = Math.Cos(T), sT = Math.Sin(T);
                    double sf = s * cT - dy * sT, v = s * sT + dy * cT;
                    if (sf >= -0.6 && sf < 1.2 && Math.Abs(v) <= 0.8 && aq <= 0.8) return HOUSING;
                    if (sf < 1 || sf > d + 1 || Math.Abs(v) > fh / 2.0 || aq > half) return 0;
                    if (sf > d && Math.Abs(v) <= fh / 2.0 - 1 && aq <= half - 1) return LIGHT;
                    return HOUSING;
                }
            case H_RKU:
                {
                    int hh = Math.Max(3, (int)Math.Round(ww * 0.4)), bd = Math.Max(2, (int)Math.Round(ww * 0.3));
                    double neckL = Math.Max(1.5, L * 0.14), neckW = Math.Max(0.6, half * 0.3);
                    if (s < -0.01) return 0;
                    if (s < neckL) return aq <= neckW + 0.01 && dy >= -1 && dy <= 1 ? HOUSING : (byte)0;
                    double sp = (s - neckL) / (L - neckL);
                    double sC = neckL + 0.58 * (L - neckL), rbw = half * 0.78;
                    double rb2 = Math.Sqrt((s - sC) * (s - sC) + q * q);
                    if (dy < -1)
                    {
                        // glass bowl under the housing
                        int k = -1 - dy;
                        double rr = rbw * Math.Sqrt(Math.Max(0, 1 - Math.Pow(k / (bd + 0.6), 2)));
                        return rb2 <= rr ? GLOBE : (byte)0;
                    }
                    if (sp > 1) return 0;
                    double W = half * (0.7 + 0.3 * Math.Sqrt(Math.Max(0, 1 - Math.Pow((sp - 0.5) / 0.5, 2))));
                    if (sp > 0.85) W *= Math.Sqrt(Math.Max(0, 1 - Math.Pow((sp - 0.85) / 0.15, 2)));
                    if (aq > W) return 0;
                    int rows = Math.Max(1, (int)Math.Round(hh * (0.45 + 0.55 * Math.Sqrt(Math.Max(0, 1 - Math.Pow((sp - 0.5) / 0.55, 2))))));
                    int top = -1 + rows - 1;
                    if (dy > top) return 0;
                    if (dy == top && rows > 1 && aq > W - 1.0) return 0;
                    if (dy == -1 && rb2 <= rbw - 0.5) return LIGHT;
                    return HOUSING;
                }
            default:
                {
                    // cobra head: a narrow neck on the arm, the body widest a little forward of the middle, a flat lens below
                    int hh = Math.Max(3, (int)Math.Round(ww * 0.38));
                    double neckL = Math.Max(1.5, L * 0.16), neckW = Math.Max(0.6, half * 0.3);
                    if (s < -0.01) return 0;
                    if (s < neckL) return aq <= neckW + 0.01 && dy >= -1 && dy <= 1 ? HOUSING : (byte)0;
                    double sp = (s - neckL) / (L - neckL);
                    if (sp > 1) return 0;
                    double W = half * Math.Sqrt(Math.Max(0, 1 - Math.Pow((sp - 0.42) / 0.58, 2)));
                    if (aq > W) return 0;
                    int rows = Math.Max(1, (int)Math.Round(hh * (0.5 + 0.5 * Math.Sqrt(Math.Max(0, 1 - Math.Pow((sp - 0.35) / 0.65, 2))))));
                    int top = -1 + rows - 1;
                    if (dy < -1 || dy > top) return 0;
                    if (dy == top && rows > 1 && aq > W - 1.0) return 0;
                    if (dy == -1 && aq <= W - 1.0 && sp > 0.1 && sp < 0.88) return LIGHT;
                    return HOUSING;
                }
        }
    }

    // ================================================================== lamp types

    void Victorian()
    {
        int hh = Measure(headKind, w, TOP);
        int top = Math.Max(H / 2, H - hh);
        Pole(poleKind, 0, top, rb, rb, true);
        // ladder bar under the lantern: lamplighters leaned their ladders on it
        int ly = top - 4;
        int lx = Math.Max(4, w / 2 + 2);
        if (ly > H / 3)
        {
            Seg(0.5 - lx, ly + 0.5, 0.5, 0.5 + lx, ly + 0.5, 0.5, 0.5, POLE);
            Rev(ly, ly + 1, t => 1.0, TRIM, 0, 0, 0.5 - lx, 0.5);
            Rev(ly, ly + 1, t => 1.0, TRIM, 0, 0, 0.5 + lx, 0.5);
            decoTop = Math.Min(decoTop, ly - 3);
        }
        Head(headKind, w, 0.5, top, 0.5, TOP, 1, 0);
    }

    void Candelabra()
    {
        bool topHead = n % 2 == 1;
        int arms = Arms(topHead ? n - 1 : n);
        int hh = Measure(headKind, w, TOP);
        int top = topHead ? Math.Max(H / 2, H - hh) : H - 4;
        int seat = topHead ? top - hh / 2 : H - hh;
        int rise = Math.Max(3, (int)Math.Round(S * 0.05));
        int armY = seat - rise - 1;
        double rr = reachP > 0 ? reachP : Math.Max(w * 0.9 + 2, S * 0.19);
        rr = Reach(Math.Max(rr, rb + w / 2 + 2));
        double th = S >= 120 ? 1.0 : 0.5;
        Pole(poleKind, 0, top, rb, rb, topHead);
        for (int i = 0; i < arms; i++)
        {
            double a = arms == 2 ? i * Math.PI : 2 * Math.PI * i / arms;
            double ux = Math.Cos(a), uz = Math.Sin(a);
            // arm: out from the collar, sweeping up to the lantern seat
            Bez(0.5, 0.5, ux, uz, new[] { 0.0, armY + 0.5 }, new[] { rr * 0.55, armY + 0.5 }, new[] { rr, armY + 0.5 }, new[] { rr, seat - 0.5 }, th, POLE);
            // brace under the arm, curled where it meets the post
            double yb = armY - Math.Min(Math.Max(4, rr * 0.45), armY * 0.45);
            double ps = Math.Floor(rb) + 1.0;
            Bez(0.5, 0.5, ux, uz, new[] { ps, yb }, new[] { ps, armY - rise * 0.4 }, new[] { rr * 0.3, armY - 0.5 }, new[] { rr * 0.62, armY - 0.2 }, 0.5, POLE);
            Curl(0.5, 0.5, ux, uz, ps + 1.3, yb, 1.3, 0.5, Math.PI, -1.0, 0.5, POLE);
            double hx = 0.5 + rr * ux, hz = 0.5 + rr * uz;
            Rev(seat - 1, seat, t => Math.Max(1.0, w * 0.2), TRIM, 0, 0, Math.Floor(hx) + 0.5, Math.Floor(hz) + 0.5);
            Head(headKind, w, hx, seat, hz, TOP, ux, uz);
            decoTop = Math.Min(decoTop, (int)yb - 3);
        }
        if (arms > 0) Rev(armY - 1, armY + 2, t => rb + 1.0, TRIM);
        if (topHead) Head(headKind, w, 0.5, top, 0.5, TOP, 1, 0);
        else Finial(top, H);
    }

    void Crook()
    {
        // the bend is a half ellipse: half the reach across, at most a fifth of the height tall
        double rcx = reachP > 0 ? reachP / 2.0 : Math.Max(w * 0.55 + 1.5, S * 0.11);
        rcx = Math.Max(rcx, (w / 2.0 + rb + 2) / 2);
        if (game) rcx = Reach(2 * rcx) / 2;
        double rcy = Math.Max(2.5, Math.Min(rcx, Math.Min(S * 0.2, H * 0.3)));
        double th = S >= 100 ? 1.0 : 0.5;
        double cy = H - 1.5 - rcy;             // centre of the bend
        int pTop = (int)Math.Floor(cy);
        Pole(poleKind, 0, pTop + 1, rb, rb, false);
        var arc = new List<double[]>();
        int steps = Math.Max(24, (int)((rcx + rcy) * 4));
        for (int i = 0; i <= steps; i++)
        {
            double a = Math.PI - Math.PI * i / steps;
            arc.Add(new[] { 0.5 + rcx + rcx * Math.Cos(a), cy + rcy * Math.Sin(a), 0.5 });
        }
        Path(arc, th, POLE);
        Seg(0.5 + 2 * rcx, cy, 0.5, 0.5 + 2 * rcx, cy - 2, 0.5, th, POLE);
        // scroll inside the bend, starting just under the top of it
        if (Math.Min(rcx, rcy) >= 4)
        {
            double r0 = Math.Min(rcx * 0.8, rcy * 0.62) - th * 0.5 - 0.3;
            double cyS = cy + rcy - th * 0.5 - 0.3 - r0;
            Curl(0.5, 0.5, 1, 0, rcx, cyS, r0, 0.7, Math.PI / 2, 1.15, 0.5, POLE);
        }
        int ay = (int)Math.Floor(cy - 2);
        int hh = Head(headKind, w, 0.5 + 2 * rcx, ay, 0.5, HANG, 1, 0);
        decoTop = Math.Min(decoTop, ay - hh - 3);
    }

    /// <summary>
    /// Arch: the post turns up into a round-cornered arch over to the lantern side, an openwork wheel (a ring with a
    /// quatrefoil) fills the arch, the lantern hangs from the far leg; a small scroll hook on the back and a collar.
    /// Two lights: two arches back to back. In game mode the arch fills the top block and the hanging plate is the
    /// bottom row of that block, as on a hand-built post with a large game lantern.
    /// </summary>
    void Arch()
    {
        double rr = reachP > 0 ? reachP : Math.Max(w + 5, S * 0.25);
        rr = Math.Max(rr, rb + w / 2.0 + 3);
        if (game) rr = Reach(rr);
        double th = S >= 100 ? 1.0 : 0.5;
        double yTop = H - (th > 0.5 ? 1.0 : 0.5);                      // centre line of the arch's top bar
        double archH = game ? 15 : Math.Max(6, Math.Min(rr, H * 0.35));
        double rc = Math.Max(1.5, Math.Min(rr, archH) * 0.3);          // corner radius
        int pTop = (int)Math.Floor(yTop - archH * 0.6);
        Pole(poleKind, 0, pTop + 1, rb, rb, false);
        double yEnd = game ? H - 16 + 0.5 : yTop - archH;              // the far leg's end: the head hangs from it
        int sides = n >= 2 ? 2 : 1;
        int ay = (int)Math.Floor(yEnd), hh = 0;
        for (int k = 0; k < sides; k++)
        {
            double s = k == 0 ? 1 : -1;
            // the arch in (u, y), u along the arm: up from the post, round a corner, across, round the far corner, down
            var uv = new List<double[]> { new[] { 0.0, pTop + 0.5 }, new[] { 0.0, yTop - rc } };
            int cs = Math.Max(6, (int)(rc * 4));
            for (int i = 1; i <= cs; i++) { double a = Math.PI - Math.PI / 2 * i / cs; uv.Add(new[] { rc + rc * Math.Cos(a), yTop - rc + rc * Math.Sin(a) }); }
            for (int i = 0; i <= cs; i++) { double a = Math.PI / 2 - Math.PI / 2 * i / cs; uv.Add(new[] { rr - rc + rc * Math.Cos(a), yTop - rc + rc * Math.Sin(a) }); }
            uv.Add(new[] { rr, yEnd });
            var pts = new List<double[]>();
            foreach (double[] q in uv) pts.Add(new[] { 0.5 + s * q[0], q[1], 0.5 });
            Path(pts, th, POLE);
            // the openwork wheel under the top bar: a ring with a quatrefoil and a boss in the middle
            double Rw = Math.Min(rr, archH) / 2;
            double uc = rr / 2, yc = yTop - Rw;
            Circle(0.5 + s * uc, yc, Rw, th, POLE);
            if (Rw >= 4)
            {
                double rp = Rw * 0.414, dp = Rw - rp;
                for (int j = 0; j < 4; j++)
                {
                    double a = Math.PI / 4 + j * Math.PI / 2;
                    Circle(0.5 + s * (uc + dp * Math.Cos(a)), yc + dp * Math.Sin(a), rp, 0.5, POLE);
                }
                // the boss fills the gap the four lobes leave in the middle, so it touches them
                double br = (Rw - 2 * rp) + 0.7;
                for (int dx = -(int)br - 1; dx <= (int)br + 1; dx++)
                    for (int dy = -(int)br - 1; dy <= (int)br + 1; dy++)
                    {
                        int vx = (int)Math.Floor(0.5 + s * uc) + dx, vy = (int)Math.Floor(yc) + dy;
                        double ex = vx + 0.5 - (0.5 + s * uc), ey = vy + 0.5 - yc;
                        if (ex * ex + ey * ey <= br * br) Set(vx, vy, 0, TRIM);
                    }
            }
            else
            {
                Seg(0.5 + s * (uc - Rw), yc, 0.5, 0.5 + s * (uc + Rw), yc, 0.5, 0.5, POLE);
                Seg(0.5 + s * uc, yc - Rw, 0.5, 0.5 + s * uc, yc + Rw, 0.5, 0.5, POLE);
            }
            hh = Head(headKind, w, 0.5 + s * rr, ay, 0.5, HANG, s, 0);
        }
        // a collar on the post and (one arch) a little scroll hook on its back
        int yc0 = Math.Max(2, pTop - Math.Max(6, (int)(archH * 0.7)));
        Rev(yc0, yc0 + 2, t => rb + 1.0, TRIM, 0, 0, 0.5, 0.5);
        if (sides == 1)
        {
            double hr = Math.Max(1.2, Math.Min(2.5, archH * 0.15));
            Curl(0.5, 0.5, -1, 0, rb + hr, pTop - hr - 1, hr, 0.5, Math.PI, -1.1, 0.5, POLE);
        }
        decoTop = Math.Min(decoTop, Math.Min(yc0 - 2, ay - hh - 3));
    }

    /// <summary>A circle in the vertical XY plane (z = 0.5) round (cx, cy).</summary>
    void Circle(double cx, double cy, double r, double th, byte c)
    {
        var pts = new List<double[]>();
        int steps = Math.Max(16, (int)(r * 8));
        for (int i = 0; i <= steps; i++)
        {
            double a = 2 * Math.PI * i / steps;
            pts.Add(new[] { cx + r * Math.Cos(a), cy + r * Math.Sin(a), 0.5 });
        }
        Path(pts, th, c);
    }

    void MastArm()
    {
        double rr = reachP > 0 ? reachP : Math.Max(w + 4, S * 0.3);
        rr = Math.Max(rr, rb + w / 2 + 3);
        if (game) rr = Reach(rr - 1) + 1;     // the head hangs one voxel in from the tip
        int armY = H - 6;
        double th = S >= 120 ? 1.0 : 0.5;
        Pole(poleKind, 0, H - 3, rb, rb, false);
        Finial(H - 3, H);
        Seg(0.5, armY + 0.5, 0.5, 0.5 + rr, armY + 0.5, 0.5, th, POLE);
        Rev(armY, armY + 1, t => 1.0, TRIM, 0, 0, 0.5 + rr + 1, 0.5);       // knob at the tip
        // curved brace under the arm with two scrolls in between
        double ps = Math.Floor(rb) + 1.0;
        double yb = armY - Math.Min(Math.Max(6, rr * 0.45), armY * 0.45);
        Bez(0.5, 0.5, 1, 0, new[] { ps, yb }, new[] { ps + rr * 0.15, armY - 1.0 }, new[] { rr * 0.45, armY - 0.5 }, new[] { rr * 0.7, armY - 0.2 }, 0.5, POLE);
        double sr = Math.Max(1.2, Math.Min(3.0, (armY - yb) * 0.22));
        Curl(0.5, 0.5, 1, 0, ps + sr, armY - 0.5 - sr, sr, 0.5, Math.PI / 2, -1.0, 0.5, POLE);
        Curl(0.5, 0.5, 1, 0, rr * 0.42, armY - 0.5 - sr * 0.8, sr * 0.8, 0.4, Math.PI / 2, 1.0, 0.5, POLE);
        int hh = Head(headKind, w, 0.5 + rr - 1, armY, 0.5, HANG, 1, 0);
        decoTop = Math.Min(decoTop, Math.Min((int)yb - 3, armY - hh - 3));
    }

    void Twin()
    {
        bool topHead = n % 2 == 1;
        int arms = Arms(topHead ? n - 1 : n);
        int hh = Measure(headKind, w, TOP);
        if (arms == 0) { PostTop(); return; }
        double rr = reachP > 0 ? reachP : (topHead ? w + 2 : w * 0.6 + 3);
        rr = Reach(Math.Max(rr, rb + w / 2 + 2));
        int rise = Math.Max(4, (int)Math.Round(w * 0.5));
        int topSeat = H - hh;
        int seat = topHead ? topSeat - rise : topSeat;
        int y0 = seat - rise;
        int poleTop = topHead ? topSeat : y0 + 2;
        double th = S >= 64 ? 1.0 : 0.5;
        Pole(poleKind, 0, poleTop, rb, rb, false);
        for (int i = 0; i < arms; i++)
        {
            double a = arms == 2 ? i * Math.PI : 2 * Math.PI * i / arms;
            double ux = Math.Cos(a), uz = Math.Sin(a);
            // out from the post, curving up under the globe
            Bez(0.5, 0.5, ux, uz, new[] { 0.0, y0 + 0.5 }, new[] { rr * 0.6, y0 + 0.5 }, new[] { rr, y0 + rise * 0.3 }, new[] { rr, seat - 0.5 }, th, POLE);
            double hx = 0.5 + rr * ux, hz = 0.5 + rr * uz;
            Rev(seat - 1, seat, t => Math.Max(1.0, w * 0.22), TRIM, 0, 0, Math.Floor(hx) + 0.5, Math.Floor(hz) + 0.5);
            Head(headKind, w, hx, seat, hz, TOP, ux, uz);
        }
        Rev(y0 - 1, y0 + 2, t => rb + 0.9, TRIM);
        if (topHead) Head(headKind, w, 0.5, topSeat, 0.5, TOP, 1, 0);
        else Finial(poleTop, Math.Min(H, poleTop + Math.Max(6, (int)(w * 0.8))));
        decoTop = Math.Min(decoTop, y0 - 4);
    }

    void PostTop()
    {
        int hh = Measure(headKind, w, TOP);
        int top = Math.Max(H / 3, H - hh);
        double r0 = poleKind == P_SMOOTH && !poleSet ? rb + 0.8 : rb;
        Pole(poleKind, 0, top, r0, rb, true);
        Head(headKind, w, 0.5, top, 0.5, TOP, 1, 0);
        decoTop = Math.Min(decoTop, top - 4);
    }

    void Stalin()
    {
        // granite pedestal: plinth, die with sunk panels, cornice
        int ped = Math.Max(6, (int)Math.Round(S * 0.15));
        int P = Odd(Math.Max(9, S * 0.15)) / 2;
        Rev(0, 2, t => P + 0.45, STONE2, 1);
        Rev(2, ped - 2, t => P - 1 + 0.45, STONE, 1, 0, 0.5, 0.5, (x, y, z, dx, dz, d, R) =>
            d > R - 1 && Math.Min(Math.Abs(dx), Math.Abs(dz)) < R - 2.4 && y > 3 && y < ped - 4 ? STONE2 : STONE);
        Rev(ped - 2, ped, t => P + 0.45, STONE2, 1);

        bool topHead = n % 2 == 1;
        int arms = Arms(topHead ? n - 1 : n);
        int wt = topHead ? w + 2 : w;
        int hhT = Measure(headKind, wt, TOP), hh = Measure(headKind, w, TOP);
        double rr = reachP > 0 ? reachP : Math.Max(w + 3, S * 0.18);
        rr = Reach(Math.Max(rr, rb + w / 2 + 2));
        int topSeat = H - hhT;
        int seat = topSeat - Math.Max(2, hh / 3);
        int capY = Math.Max(ped + 6, seat - Math.Max(6, (int)(Math.Min(rr, S * 0.4) * 0.6)));
        double th = S >= 80 ? 1.0 : 0.5;
        Pole(poleKind, ped, capY, rb, rb, true);
        for (int i = 0; i < arms; i++)
        {
            double a = arms == 2 ? i * Math.PI : 2 * Math.PI * i / arms;
            double ux = Math.Cos(a), uz = Math.Sin(a);
            // lyre arm: out and down from the capital, then up into the cup
            double dip = Math.Min(rr * 0.35, (capY - ped) * 0.5);
            Bez(0.5, 0.5, ux, uz, new[] { 0.0, capY + 0.5 }, new[] { rr * 0.55, capY - dip }, new[] { rr, capY - dip * 0.3 }, new[] { rr, seat - 0.5 }, th, POLE);
            double hx = 0.5 + rr * ux, hz = 0.5 + rr * uz;
            Rev(seat - 1, seat, t => Math.Max(1.0, w * 0.25), TRIM, 0, 0, Math.Floor(hx) + 0.5, Math.Floor(hz) + 0.5);
            Head(headKind, w, hx, seat, hz, TOP, ux, uz);
        }
        if (topHead)
        {
            Rev(capY, topSeat, t => 1.0, POLE);
            if (topSeat - capY > 4) Rev(capY + 2, capY + 3, t => 1.6, TRIM);
            Head(headKind, wt, 0.5, topSeat, 0.5, TOP, 1, 0);
        }
        else Finial(capY, Math.Min(H, capY + 6));
        decoTop = Math.Min(decoTop, capY - (int)(rr * 0.35) - 4);
    }

    void Suzuran()
    {
        int stems = n >= 2 ? 2 : 1;
        int per = game ? 1 : (n + stems - 1) / stems;   // game lanterns: one at each stalk's tip
        double rr = reachP > 0 ? reachP : per * (w + 1) + 2;
        rr = Reach(Math.Max(rr, rb + w / 2 + 2 + (per - 1) * (w + 1)));   // every bell needs its own place on the stalk
        int yS = H - 3 - Math.Max(3, Math.Min((int)(rr * 0.22), S / 4));
        double rise = (H - 2 - yS) / 0.75;
        double th = S >= 100 ? 1.0 : 0.5;
        Pole(poleKind, 0, yS + 1, rb, rb, false);
        Finial(yS + 1, Math.Min(H, yS + 4));
        int lowest = H;
        for (int i = 0; i < stems; i++)
        {
            double ux = i == 0 ? 1 : -1;
            var p0 = new[] { 0.0, yS + 0.5 };
            var p1 = new[] { rr * 0.2, yS + 0.5 + rise };
            var p2 = new[] { rr * 0.6, yS + 0.5 + rise };
            var p3 = new[] { rr, yS + 0.5 - Math.Min(rr * 0.15, S * 0.15) };
            Bez(0.5, 0.5, ux, 0, p0, p1, p2, p3, th, POLE);
            for (int k = 0; k < per && i * per + k < n; k++)
            {
                // bells hang along the falling end of the stalk, like the flower
                double sTarget = rr - k * (w + 1);
                double bestY = p3[1], bestD = 1e9;
                for (int j = 0; j <= 200; j++)
                {
                    var q = BezPt(p0, p1, p2, p3, j / 200.0);   // s grows along the stalk, so one point per s
                    double dd = Math.Abs(q[0] - sTarget);
                    if (dd < bestD) { bestD = dd; bestY = q[1]; }
                }
                // a short hanger in the head's own column down from the stalk
                int ay = (int)Math.Floor(bestY) - (th > 0.6 ? 1 : 0);
                double hx = Math.Floor(0.5 + ux * sTarget) + 0.5;
                Seg(hx, bestY, 0.5, hx, ay + 0.5, 0.5, 0.5, POLE);
                int hh = Head(headKind, w, hx, ay, 0.5, HANG, ux, 0);
                lowest = Math.Min(lowest, ay - hh);
            }
        }
        // a pair of cast leaves where the stalks spring from the post
        int lh = Math.Max(5, w);
        int yl = yS - lh - 1;
        int pr = (int)Math.Floor(rb);
        foreach (int sz in new[] { -1, 1 })
            for (int k = 0; k < lh; k++)
            {
                double f = (k + 0.5) / lh;
                int wd = (int)Math.Round(1.6 * Math.Sin(Math.PI * f));
                int zc = sz * (pr + 1 + (int)Math.Round(k * 0.35));
                for (int j = -wd; j <= wd; j++) Set(0, yl + k, zc + sz * j, LEAF);
                Set(0, yl + k, zc - sz, LEAF);
            }
        decoTop = Math.Min(decoTop, Math.Min(yl - 2, lowest - 3));
    }

    void Davit()
    {
        int arms = Arms(n);
        double rr = reachP > 0 ? reachP : Math.Max(w * 1.2, S * 0.25);
        rr = Math.Max(rr, 6);
        double bend = Math.Max(4, S * 0.06);
        rr = Reach(Math.Max(rr, bend + 2));
        double th = S >= 160 ? 1.5 : 1.0;
        int yEnd = H - 3 - (int)(w * 0.2);
        double rise = Math.Min(rr * 0.05, S * 0.08);
        double yBend = yEnd - bend - rise;
        if (yBend < H * 0.4) { bend = Math.Max(2, yEnd - rise - H * 0.4); yBend = yEnd - bend - rise; }
        int pTop = (int)Math.Floor(yBend);
        double rbb = S >= 100 ? 3.2 : 2.3;
        Pole(poleKind, 0, pTop + 1, rbb, 1.5, false);
        for (int i = 0; i < arms; i++)
        {
            double a = arms == 2 ? i * Math.PI : 2 * Math.PI * i / arms;
            double ux = Math.Cos(a), uz = Math.Sin(a);
            // up out of the pole and over in a quarter circle, then out, rising a little
            Bez(0.5, 0.5, ux, uz, new[] { 0.0, yBend }, new[] { 0.0, yBend + bend * 0.55 }, new[] { bend * 0.45, yBend + bend }, new[] { bend, yBend + bend }, th, POLE);
            Seg(0.5 + bend * ux, yBend + bend, 0.5 + bend * uz, 0.5 + rr * ux, yEnd + 0.5, 0.5 + rr * uz, th, POLE);
            Head(headKind, w, 0.5 + rr * ux, yEnd, 0.5 + rr * uz, SIDE, ux, uz);
        }
    }

    void Soviet()
    {
        double rr = reachP > 0 ? reachP : Math.Max(w * 1.3, S * 0.2);
        rr = Reach(Math.Max(rr, 7));
        int pTop = H - 2;
        double r0 = poleKind == P_CONC ? (S >= 96 ? 2.45 : 1.45) : rb;
        double r1 = poleKind == P_CONC ? 1.45 : rb;
        Pole(poleKind, 0, pTop, r0, r1, false);
        double th = S >= 96 ? 1.0 : 0.5;
        int c0 = pTop - 14, c1 = pTop - 5;
        double fx = Math.Floor(r1) + 1;
        int yEnd = H - 3;
        int arms = Arms(n);
        for (int i = 0; i < arms; i++)
        {
            double a = arms == 2 ? i * Math.PI : 2 * Math.PI * i / arms;
            double ux = Math.Cos(a), uz = Math.Sin(a);
            // the console: a pipe clamped along the pole, bent out and slightly up
            Seg(0.5 + fx * ux, c0 + 0.5, 0.5 + fx * uz, 0.5 + fx * ux, c1 + 0.5, 0.5 + fx * uz, 0.5, POLE);
            Bez(0.5, 0.5, ux, uz, new[] { fx, c1 + 0.5 }, new[] { fx, c1 + 5.0 }, new[] { fx + rr * 0.25, yEnd + 0.5 }, new[] { rr, yEnd + 0.5 }, th, POLE);
            Head(headKind, w, 0.5 + rr * ux, yEnd, 0.5 + rr * uz, SIDE, ux, uz);
        }
        // clamp bands
        foreach (int c in new[] { c0, c1 }) Rev(c, c + 1, t => Math.Floor(r1) + 1.45, CABLE, 1, 1);
    }

    void Wooden()
    {
        double rr = reachP > 0 ? reachP : Math.Max(w + 4, S * 0.16);
        double rl = S >= 150 ? 3.2 : 2.3;
        bool log = poleKind == P_LOG;
        int ph = (int)Math.Floor(rl);
        int stubH = GeneratorTools.Clamp((int)Math.Round(Math.Min(H, S) * 0.2), 8, 48);
        // the log stands on a concrete stub ("pasynok") strapped to it with wire
        Pole(poleKind, log ? 3 : 0, H - 1, rl, log ? rl - 0.25 : rl, false);
        if (log) Stub(ph, stubH, rl);
        rr = Reach(Math.Max(rr, ph + w / 2 + 3));
        // cross-arm with insulators, along Z, bolted to the -X side
        int ty = H - 6;
        int tl = Math.Max(7, (int)Math.Round(S * 0.11));
        Box(-ph - 2, ty, -tl, -ph + 1, ty + 2, tl + 1, WOOD2);   // reaches into the pole, which tapers
        foreach (int z in new[] { -tl + 1, -tl / 3, tl / 3, tl - 1 }) Insulator(-ph - 1, ty + 2, z);
        foreach (int sz in new[] { -1, 1 })
            Seg(-ph - 0.5, ty - 0.5, 0.5 + sz * tl * 0.6, -ph - 0.5, ty - tl * 0.6, 0.5 + sz * 0.5, 0.5, CABLE);
        // lamp bracket on the +X side: a pipe clamped to the pole, bent out and down
        int yb = Math.Max(H / 3, ty - 12 - (int)(w * 0.3));
        double fx = ph + 1;
        int arms = Arms(n);
        for (int i = 0; i < arms; i++)
        {
            double a = arms == 2 ? i * Math.PI : 2 * Math.PI * i / arms;
            double ux = Math.Cos(a), uz = Math.Sin(a);
            Seg(0.5 + fx * ux, yb + 0.5, 0.5 + fx * uz, 0.5 + fx * ux, yb + 5.5, 0.5 + fx * uz, 0.5, POLE);
            // clamps tie the pipe to the pole at any angle
            foreach (double cyy in new[] { yb + 0.5, yb + 5.5 })
                Seg(0.5, cyy, 0.5, 0.5 + fx * ux, cyy, 0.5 + fx * uz, 0.5, CABLE);
            Bez(0.5, 0.5, ux, uz, new[] { fx, yb + 5.5 }, new[] { fx, yb + 9.0 }, new[] { rr * 0.5, yb + 10.0 }, new[] { rr, yb + 9.5 }, 0.5, POLE);
            Seg(0.5 + rr * ux, yb + 9.5, 0.5 + rr * uz, 0.5 + rr * ux, yb + 7.5, 0.5 + rr * uz, 0.5, POLE);
            int hh = Head(headKind, w, 0.5 + rr * ux, yb + 7, 0.5 + rr * uz, HANG, ux, uz);
            decoTop = Math.Min(decoTop, Math.Min(yb - 3, yb + 7 - hh - 3));
        }
    }

    void Stub(int ph, int stubH, double rl)
    {
        int x0 = -ph - 3, x1 = -ph;
        Box(x0, 0, -1, x1, stubH, 2, CONC);
        Func<int, int, bool> inside = (x, z) => (x >= x0 && x < x1 && z >= -1 && z <= 1) || x * x + z * z <= rl * rl;
        foreach (int by in new[] { stubH - 3, stubH / 2 + 1 })
            for (int x = x0 - 1; x <= ph + 1; x++)
                for (int z = -ph - 1; z <= ph + 1; z++)
                {
                    if (inside(x, z)) continue;
                    if (inside(x + 1, z) || inside(x - 1, z) || inside(x, z + 1) || inside(x, z - 1)) Set(x, by, z, CABLE);
                }
    }

    void Insulator(int x, int y, int z)
    {
        Set(x, y, z, CABLE);                                           // pin
        Rev(y + 1, y + 2, t => 1.5, INSUL, 0, 0, x + 0.5, z + 0.5);    // skirt
        Set(x, y + 2, z, INSUL);
        Rev(y + 3, y + 4, t => 1.0, INSUL, 0, 0, x + 0.5, z + 0.5);    // head with the wire groove
    }

    void Medieval()
    {
        double rr = reachP > 0 ? reachP : Math.Max(w + 5, S * 0.28);
        double rp = S >= 80 ? 2.45 : 1.45;
        int ph = (int)Math.Floor(rp);
        rr = Math.Max(rr, ph + w / 2 + 3);
        if (game) rr = Reach(rr - 1) + 1;     // the chain hangs one voxel in from the beam's end
        int armY = H - 6;
        bool timber = poleKind == P_TIMBER;
        Pole(poleKind, 0, H - 2, rp, rp, false);
        // cap on the post
        Rev(H - 2, H - 1, t => ph + 0.45, timber ? WOOD2 : TRIM, 1);
        Rev(H - 1, H, t => 0.5, timber ? WOOD2 : TRIM, 1);
        byte beam = timber || poleKind == P_LOG ? WOOD : POLE;
        int[][] dirs = { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } };
        int cnt = Math.Min(n, 4);
        int chain = Math.Max(2, w / 2);
        int hh = 0;
        for (int i = 0; i < cnt; i++)
        {
            int dx = dirs[i][0], dz = dirs[i][1];
            int L = (int)Math.Round(rr);
            // the beam, two rows high and as wide as the post
            for (int s = ph + 1; s <= L; s++)
                for (int q = -ph; q <= ph; q++)
                    for (int k = 0; k < 2; k++) Set(dx * s - dz * q, armY + k, dz * s + dx * q, beam);
            // a diagonal brace under it
            int bl = Math.Min(Math.Max(3, L / 2), armY * 6 / 10);
            for (int k = 0; k <= bl; k++)
            {
                int s = ph + 1 + k, y = armY - bl + k;
                for (int q = -ph; q <= ph; q++)
                {
                    Set(dx * s - dz * q, y, dz * s + dx * q, beam);
                    Set(dx * s - dz * q, y + 1, dz * s + dx * q, beam);
                }
            }
            // iron hook and chain at the tip
            int hs = L - 1;
            for (int k = 1; k <= chain; k++) Set(dx * hs, armY - k, dz * hs, CABLE);
            hh = Head(headKind, w, 0.5 + dx * hs, armY - chain, 0.5 + dz * hs, HANG, dx, dz);
            decoTop = Math.Min(decoTop, armY - bl - 3);
        }
        decoTop = Math.Min(decoTop, armY - chain - hh - 3);
    }

    void Forged()
    {
        double rr = reachP > 0 ? reachP : Math.Max(w + 5, S * 0.3);
        rr = Math.Max(rr, rb + w / 2 + 3);
        if (game) rr = Reach(rr - 1) + 1;     // the head hangs one voxel in from the tip
        int yB = H - Math.Min((int)(H * 0.45), Math.Max(11, (int)Math.Round(S * 0.22)));
        Pole(poleKind, 0, H - 3, rb, rb, false);
        Rev(H - 3, H - 2, t => 1.0, TRIM);
        Rev(H - 2, H, t => 0.5, TRIM);                                   // spear finial
        Seg(0.5, yB + 0.5, 0.5, 0.5 + rr, yB + 0.5, 0.5, 0.5, POLE);    // the bar
        Rev(yB, yB + 1, t => 1.0, TRIM, 0, 0, 0.5 + rr + 1, 0.5);       // knob at the tip
        double ps = Math.Floor(rb) + 1.0;
        // a big C-scroll from high on the post out over the bar, rolling into a volute that sits on the bar
        double vr = Math.Max(1.8, Math.Min(3.5, (H - 4 - yB) * 0.3));
        double vx = rr * 0.62, vy = yB + 1 + vr;
        Bez(0.5, 0.5, 1, 0, new[] { ps, H - 4.5 }, new[] { rr * 0.35, H - 3.0 }, new[] { vx + vr * 1.2, H - 3.0 }, new[] { vx + vr, vy }, 0.5, POLE);
        Curl(0.5, 0.5, 1, 0, vx, vy, vr, 0.6, 0, -1.25, 0.5, POLE);
        // a smaller reversed scroll near the post
        double sr = Math.Max(1.4, vr * 0.6);
        Curl(0.5, 0.5, 1, 0, ps + sr, yB + 1 + sr, sr, 0.5, -Math.PI / 2, 1.1, 0.5, POLE);
        // a brace under the bar curling against the post
        double yb2 = yB - Math.Min(Math.Max(5, rr * 0.5), yB * 0.45);
        double br = Math.Max(1.4, Math.Min(2.5, rr * 0.1));
        Bez(0.5, 0.5, 1, 0, new[] { ps + br, yb2 - br }, new[] { rr * 0.25, yb2 - br }, new[] { rr * 0.3, yB - 0.5 }, new[] { rr * 0.55, yB - 0.2 }, 0.5, POLE);
        Curl(0.5, 0.5, 1, 0, ps + br, yb2, br, 0.5, -Math.PI / 2, -1.0, 0.5, POLE);
        int hh = Head(headKind, w, 0.5 + rr - 1, yB, 0.5, HANG, 1, 0);
        decoTop = Math.Min(decoTop, Math.Min((int)yb2 - 3, yB - hh - 3));
    }

    void Modern()
    {
        double rr = reachP > 0 ? reachP : Math.Max(w * 0.8 + 3, S * 0.2);
        int top = H - 2;
        double rp = S >= 120 ? 2.45 : 1.45;
        int ph = (int)Math.Floor(rp);
        rr = Reach(Math.Max(rr, ph + 2));
        Pole(poleKind, 0, top, rp, rp, false);
        Rev(top, top + 1, t => ph + 0.45, POLE2, 1);
        int armY = top - 2;
        int arms = Arms(n);
        for (int i = 0; i < arms; i++)
        {
            double a = arms == 2 ? i * Math.PI : 2 * Math.PI * i / arms;
            double ux = Math.Cos(a), uz = Math.Sin(a);
            // a slim blade arm, two rows high
            foreach (double yy in new[] { armY + 0.5, armY + 1.5 })
                Seg(0.5 + ph * ux, yy, 0.5 + ph * uz, 0.5 + rr * ux, yy, 0.5 + rr * uz, 0.5, POLE);
            Head(headKind, w, 0.5 + rr * ux, armY, 0.5 + rr * uz, SIDE, ux, uz);
        }
    }

    void Bollard()
    {
        double rp = S >= 28 ? 3.2 : 2.3;
        if (game)
        {
            // a short post with a capital; the lantern stands on it
            int topG = H - 16;
            if (poleSet) Pole(poleKind, 0, topG, rp, rp, false);
            else { Rev(0, 1, t => rp + 0.6, POLE2); Rev(1, topG - 3, t => rp, POLE); Rev(topG - 3, topG - 2, t => rp + 0.9, POLE); }
            Head(H_GAME, w, 0.5, topG - 2, 0.5, TOP, 1, 0);
            return;
        }
        if (headSet)
        {
            int hh = Measure(headKind, w, TOP);
            int top = Math.Max(H / 2, H - hh);
            Pole(poleKind, 0, top, poleSet ? rb : rp * 0.7, poleSet ? rb : rp * 0.7, false);
            Head(headKind, w, 0.5, top, 0.5, TOP, 1, 0);
            return;
        }
        // a short post with a louvred light band and a flat cap
        int cap = 2;
        int lh = Math.Max(3, (int)Math.Round(Math.Min(H * 0.5, S * 0.32)));
        int b1 = Math.Max(2, H - lh - cap);
        if (poleSet) Pole(poleKind, 0, b1, rp, rp, false);
        else { Rev(0, 1, t => rp + 0.6, POLE2); Rev(1, b1, t => rp, POLE); }
        for (int y = b1; y < H - cap; y++)
        {
            // louvres stick out, the light shows between them
            bool lamp = (y - b1) % 2 == 1;
            Rev(y, y + 1, t => lamp ? rp : rp + 0.9, lamp ? LIGHT : POLE);
        }
        Rev(H - cap, H - cap + 1, t => rp + 0.9, POLE);
        Rev(H - cap + 1, H, t => rp - 0.4, POLE2);
    }

    void HighMast()
    {
        int cnt = Arms(n);
        double rr = reachP > 0 ? reachP : Math.Max(6, cnt * (w + 1) / (2 * Math.PI) + 1);
        rr = Reach(rr);
        int yR = H - 6;
        double r0 = S >= 120 ? 4.1 : 3.2;
        Pole(poleKind, 0, yR, r0, 1.5, false);
        // head frame: a ring on four spokes, a cap with an aviation light on top
        var ring = new List<double[]>();
        int steps = Math.Max(24, (int)(rr * 8));
        for (int i = 0; i <= steps; i++)
        {
            double a = 2 * Math.PI * i / steps;
            ring.Add(new[] { 0.5 + rr * Math.Cos(a), yR + 0.5, 0.5 + rr * Math.Sin(a) });
        }
        Path(ring, 0.5, POLE);
        for (int i = 0; i < 4; i++)
        {
            double a = Math.PI / 4 + i * Math.PI / 2;
            Seg(0.5, yR + 0.5, 0.5, 0.5 + rr * Math.Cos(a), yR + 0.5, 0.5 + rr * Math.Sin(a), 0.5, POLE);
        }
        Rev(yR, yR + 3, t => 2.3 * (1 - t * 0.6), POLE);
        Rev(yR + 3, yR + 4, t => 0.5, POLE);
        Rev(yR + 4, yR + 6, t => 0.5, RED);
        for (int i = 0; i < cnt; i++)
        {
            double a = 2 * Math.PI * i / cnt;
            // a clamp on the ring where the head hangs, so it always meets the ring line
            Rev(yR, yR + 1, t => 1.5, POLE, 0, 0, Math.Floor(0.5 + rr * Math.Cos(a)) + 0.5, Math.Floor(0.5 + rr * Math.Sin(a)) + 0.5);
            // floodlights hang under the ring, aimed out and down; other heads hang from it
            Head(headKind, w, 0.5 + rr * Math.Cos(a), Directional(headKind) ? yR - 1 : yR, 0.5 + rr * Math.Sin(a), SIDE, Math.Cos(a), Math.Sin(a));
        }
    }

    void Solar()
    {
        // split solar street light: a tilted panel on a bracket at the top, a battery box clamped to the pole,
        // an LED head on a rising arm. The panel tilts by 30 degrees, rising towards +X.
        double tilt = 30 * Math.PI / 180, ca = Math.Cos(tilt), ta = Math.Tan(tilt);
        int pl = Odd(Math.Max(9, S * 0.22)), pw = Odd(Math.Max(7, S * 0.15));   // panel along the slope / across it
        int hl = pl / 2, hz = pw / 2;
        double run = hl * ca;
        // the panel, the arm and the head must fit above the ground
        H = Math.Max(H, (int)Math.Ceiling(2 * run * ta) + 12 + Math.Max(6, (int)Math.Round(S * 0.1)) + Measure(headKind, w, SIDE));
        if (game) H = (H + 15) / 16 * 16;
        double yc = H - 2 - run * ta;                  // top surface over the axis
        int ty0 = (int)Math.Floor(yc);
        int ph = (int)Math.Floor(rb);
        int pTop = ty0 - 1;                            // the pole's top row meets the rails under the panel
        Pole(poleKind, 0, pTop, rb, Math.Max(1.0, rb - 0.8), false);
        int ix = (int)Math.Ceiling(run) + 1;
        for (int x = -ix; x <= ix; x++)
        {
            double s = x / ca;                         // distance along the slope
            if (Math.Abs(s) > hl + 0.5) continue;
            int top = (int)Math.Floor(yc + x * ta);
            int si = (int)Math.Round(s) + hl;
            for (int z = -hz; z <= hz; z++)
            {
                bool frame = Math.Abs(s) > hl - 0.5 || Math.Abs(z) == hz;
                bool grid = si % 4 == 0 || (z + hz) % 4 == 0;
                Set(x, top, z, frame || grid ? PANEL2 : PANEL);
                Set(x, top - 1, z, PANEL2);
            }
        }
        // bracket: a cross bar on the pole top, two rails under the panel, a strut to its low edge
        int ry = pTop - 1;
        int rz = Math.Max(1, hz - 2);
        Seg(0.5, ry + 0.5, 0.5 - rz, 0.5, ry + 0.5, 0.5 + rz, 0.5, POLE2);
        foreach (int z in new[] { -rz, rz })
            Seg(0.5 - run + 1.5, yc - (run - 1.5) * ta - 2, z + 0.5, 0.5 + run - 1.5, yc + (run - 1.5) * ta - 2, z + 0.5, 0.5, POLE2);
        Seg(0.5, pTop - 5.5, 0.5, 0.5 - run * 0.6, yc - run * 0.6 * ta - 1.5, 0.5, 0.5, POLE2);

        // arms with the heads, well below the panel's low edge
        int armY = (int)Math.Floor(yc - run * ta) - Math.Max(6, (int)Math.Round(S * 0.1));
        double rr = reachP > 0 ? reachP : Math.Max(w * 0.5 + 4, S * 0.12);
        rr = Reach(Math.Max(rr, ph + 3));
        double th = S >= 96 ? 1.0 : 0.5;
        int arms = Arms(n);
        int lowest = armY;
        for (int i = 0; i < arms; i++)
        {
            double a = arms == 2 ? i * Math.PI : 2 * Math.PI * i / arms;
            double ux = Math.Cos(a), uz = Math.Sin(a);
            Seg(0.5 + ph * ux, armY - 2.5, 0.5 + ph * uz, 0.5 + rr * ux, armY + 0.5, 0.5 + rr * uz, th, POLE);
            int hh = Head(headKind, w, 0.5 + rr * ux, armY, 0.5 + rr * uz, SIDE, ux, uz);
            lowest = Math.Min(lowest, armY - hh);
        }
        // battery box around the pole, below the arms, offset away from the first arm
        int bbh = Math.Max(5, (int)Math.Round(S * 0.07));
        int by1 = Math.Min(armY - 4, lowest - 2), by0 = by1 - bbh;
        if (by0 > H / 3)
        {
            Box(-ph - 4, by0, -ph - 2, ph + 2, by1, ph + 3, POLE2);
            Box(-ph - 5, by1 - 1, -ph - 3, ph + 3, by1, ph + 4, TRIM);   // the lid
            Box(-ph - 5, by0 + 2, -1, -ph - 4, by1 - 2, 2, TRIM);       // a latch on the door
        }
        else by0 = armY;
        decoTop = Math.Min(decoTop, Math.Min(by0, lowest) - 3);
    }

    void Toro()
    {
        // Kasuga-style stone lantern, hexagonal: kiso (base), sao (shaft with a fushi knot), chūdai (platform),
        // hibukuro (fire box with windows), kasa (roof with warabite corners), ukebana and hōju (lotus and jewel).
        // The head width scales it; the height only changes the shaft.
        double T = S * w / (double)Odd(S * HeadK[TORO]);
        // proportions of a Kasuga lantern: the roof about twice as wide as the fire box, the base and the platform
        // a little narrower than the roof, a slim shaft
        double Rk = Math.Max(3.5, T * 0.16), Rs = Math.Max(1.5, T * 0.065), Rc = Math.Max(3.5, T * 0.15), Rh = Math.Max(2.5, T * 0.115), Rr = Math.Max(4.5, T * 0.21);
        if (game) Rc = Math.Max(Rc, 5.5);    // the platform carries a game lantern: it needs the 8x8 middle
        int kb = Math.Max(2, (int)Math.Round(T * 0.1)), ch = Math.Max(2, (int)Math.Round(T * 0.09)), hb = Math.Max(4, (int)Math.Round(T * 0.2));
        int kh = Math.Max(3, (int)Math.Round(T * 0.18)), hj = Math.Max(5, (int)Math.Round(T * 0.15));
        int sao = game ? Math.Max(2, H - 16 - kb - ch) : Math.Max(2, H - kb - ch - hb - kh - hj);
        Paint weathered = (x, y, z, dx, dz, d, R) => d > R - 1 && Hash(x, y, z) % 7 == 0 ? STONE2 : STONE;

        // kiso: a slab with a rounded top
        Rev(0, kb, t => t < 0.6 ? Rk : Rk * 0.8, STONE, 3, 0, 0.5, 0.5, weathered);
        int y = kb;
        // sao: round, a little wider at both ends, with the knot in the middle
        Rev(y, y + sao, t => Rs + (t < 0.08 || t > 0.92 ? 0.6 : 0), STONE, 0, 0, 0.5, 0.5, weathered);
        if (sao >= 6) Rev(y + sao / 2, y + sao / 2 + 1, t => Rs + 0.9, STONE2);
        y += sao;
        // chūdai: flaring out in steps, lotus petals carved under it
        for (int k = 0; k < ch; k++)
        {
            double f = ch == 1 ? 1 : k / (double)(ch - 1);
            double R0 = Rc * (0.62 + 0.38 * f);
            Rev(y + k, y + k + 1, t => R0, STONE, 3, 0, 0.5, 0.5, (x, yy, z, dx, dz, d, R) =>
                k == 0 && d > R - 1 && Math.Cos(Math.Atan2(dz, dx) * 12) > 0.6 ? STONE2 : STONE);
        }
        y += ch;
        decoTop = Math.Min(decoTop, kb + sao - 2);
        if (game)
        {
            // the platform's top row is the block boundary; the lantern stands on it
            Reserve(0.5, y, 0.5);
            return;
        }

        // hibukuro: a hexagonal shell with a solid top and bottom row, a candle inside
        int h0 = y;
        double faceHalf = Rh * 0.577;
        Rev(h0, h0 + hb, t => Rh, STONE, 3, 1.0, 0.5, 0.5, (x, yy, z, dx, dz, d, R) =>
        {
            int r = yy - h0;
            if (r == 0 || r == hb - 1) return STONE;
            int f = (int)Math.Round((Math.Atan2(dz, dx) - Math.PI / 2) / (Math.PI / 3));
            f = ((f % 6) + 6) % 6;
            double nt = Math.PI / 2 + f * Math.PI / 3;
            double tg = -dx * Math.Sin(nt) + dz * Math.Cos(nt);
            if (f == 0 || f == 3) return Math.Abs(tg) < faceHalf * 0.62 ? (byte)0 : STONE;     // fire windows front and back
            double cy = (hb - 1) / 2.0, rw = Math.Max(1.0, Math.Min(faceHalf * 0.6, (hb - 2) * 0.42));
            double q = Math.Sqrt(tg * tg + (r - cy) * (r - cy));
            if (f == 1 || f == 4) return q < rw ? (byte)0 : STONE;                               // round sun and moon windows
            return q < rw + 0.4 && q > rw - 0.8 ? STONE2 : STONE;                                 // carved rings on the rest
        }, 3);
        Rev(h0 + 1, h0 + 1 + Math.Max(1, hb / 2), t => Math.Max(0.5, Rh * 0.22), LIGHT);
        y += hb;

        // kasa: a concave hexagonal roof, the corners curl up; moss on top
        int k0 = y;
        for (int k = 0; k < kh; k++)
        {
            double f = kh == 1 ? 0 : k / (double)(kh - 1);
            double R0 = 1.2 + (Rr - 1.2) * Math.Pow(1 - f, 1.8);
            double fn = kh == 1 ? 1 : (k + 1) / (double)(kh - 1);
            double Rn = k == kh - 1 ? 0 : 1.2 + (Rr - 1.2) * Math.Pow(Math.Max(0, 1 - fn), 1.8);
            Rev(y + k, y + k + 1, t => R0, STONE, 3, 0, 0.5, 0.5, (x, yy, z, dx, dz, d, R) =>
                d > Rn - 0.3 && k > 0 && Hash(x, yy, z) % 7 == 0 ? MOSS : d > R - 1 && Hash(x, yy, z) % 6 == 0 ? STONE2 : STONE);
        }
        // warabite: the corners roll up a little
        for (int i = 0; i < 6; i++)
        {
            double a = i * Math.PI / 3, e = Rr / 0.866 - 0.9;
            int tx = (int)Math.Floor(0.5 + e * Math.Cos(a)), tz = (int)Math.Floor(0.5 + e * Math.Sin(a));
            int tx2 = (int)Math.Floor(0.5 + (e - 1) * Math.Cos(a)), tz2 = (int)Math.Floor(0.5 + (e - 1) * Math.Sin(a));
            Set(tx, k0, tz, STONE);
            Set(tx, k0 + 1, tz, STONE);
            Set(tx2, k0 + 1, tz2, STONE);
            if (Rr >= 10) Set(tx, k0 + 2, tz, STONE);
        }
        y += kh;

        // ukebana and hōju
        double Rj = Math.Max(1.5, T * 0.06);
        Rev(y, y + 1, t => 1.0, STONE);
        Rev(y + 1, y + 2, t => Rj + 0.3, STONE, 0, 0, 0.5, 0.5, (x, yy, z, dx, dz, d, R) => Math.Cos(Math.Atan2(dz, dx) * 8) > 0.5 ? STONE2 : STONE);
        int jr = hj - 3;
        Rev(y + 2, y + 2 + jr, t => Rj * Math.Pow(Math.Sin(Math.PI * (0.25 + 0.6 * t)), 0.8) + 0.3, STONE);
        Rev(y + 2 + jr, y + 3 + jr, t => 0.5, STONE);
    }

    // ================================================================== decorations

    void Decor()
    {
        switch (decor)
        {
            case 1:
                {
                    // hanging flower baskets on both sides (±Z)
                    int y = Math.Min((int)Math.Round(H * 0.42), decoTop - 4);
                    double r = Math.Max(2.3, Math.Min(H, S) / 24.0);
                    if (y - (int)Math.Ceiling(r) < 4) return;
                    foreach (int s in new[] { -1, 1 })
                    {
                        int e = Ext(y + 3, 0, s);
                        int zc = s * (e + 2 + (int)Math.Ceiling(r));
                        Seg(0.5, y + 3.5, 0.5, 0.5, y + 3.5, zc + 0.5, 0.5, POLE);
                        Rev(y + 3, y + 4, t => 1.0, TRIM, 0, 0, 0.5, zc + s + 0.5);
                        Seg(0.5, y + 3.5, zc + 0.5, 0.5, y + 1.5, zc + 0.5, 0.5, POLE);
                        Basket(0.5, y, zc + 0.5, r);
                    }
                    break;
                }
            case 2:
                {
                    // a pair of banners on brackets (±X)
                    int yt = Math.Min((int)Math.Round(H * 0.72), decoTop - 1);
                    int yb = (int)Math.Round(H * 0.44);
                    if (yt - yb < 8) yb = yt - 8;
                    if (yb < 4) return;
                    int bw = Math.Max(5, (int)Math.Round(Math.Min(H, S) * 0.09));
                    int bh = yt - yb + 1;
                    Picture pic = null;
                    int pox = 0, poy = 0;
                    if (banner != null)
                    {
                        // the picture sets the banner's width (up to twice its height) and fits inside it
                        bw = GeneratorTools.Clamp((int)Math.Round(bh * banner.W / (double)banner.H), 3, Math.Max(bw, bh * 2));
                        pic = PreparePicture(banner, bw, bh);
                        pox = (bw - pic.W) / 2; poy = (bh - pic.H) / 2;
                    }
                    foreach (int s in new[] { -1, 1 })
                    {
                        int e = Math.Max(Ext(yt, s, 0), Ext(yb, s, 0));
                        Func<int, int> X = k => s > 0 ? e + 1 + k : -(e + 1 + k);
                        for (int k = -1; k <= bw + 1; k++) { Set(X(k), yt + 1, 0, POLE); Set(X(k), yb - 1, 0, POLE); }
                        Set(X(bw + 2), yt + 1, 0, TRIM); Set(X(bw + 2), yb - 1, 0, TRIM);
                        int my = (yt + yb) / 2, mk = (bw + 1) / 2;
                        for (int k = 1; k <= bw; k++)
                            for (int y = yb; y <= yt; y++)
                            {
                                if (pic != null)
                                {
                                    // both banners read the right way round from the south (+Z)
                                    int u = (s > 0 ? k - 1 : bw - k) - pox, v = y - yb - poy;
                                    byte pc = u >= 0 && v >= 0 && u < pic.W && v < pic.H ? pic.Px[v * pic.W + u] : (byte)0;
                                    Set(X(k), y, 0, pc != 0 ? picSlot[pc] : BANNER1);
                                    continue;
                                }
                                bool edge = k == bw || y == yb || y == yt;
                                bool emblem = Math.Abs(k - mk) + Math.Abs(y - my) <= Math.Max(1, bw / 3) && Math.Abs(k - mk) + Math.Abs(y - my) >= Math.Max(1, bw / 3) - 1;
                                Set(X(k), y, 0, edge || emblem ? BANNER2 : BANNER1);
                            }
                    }
                    break;
                }
            case 3:
                {
                    // street name plate sticking out along +Z
                    int y = Math.Min(Math.Max(6, (int)Math.Round(H * 0.3)), decoTop - 6);
                    if (y < 4) return;
                    int e = Math.Max(Ext(y, 0, 1), Ext(y + 4, 0, 1));
                    int sw = Math.Max(11, Odd(Math.Min(H, S) * 0.2));
                    int z0 = e + 1;
                    for (int k = 0; k < sw; k++)
                        for (int j = 0; j < 5; j++)
                        {
                            bool border = k == 0 || k == sw - 1 || j == 0 || j == 4;
                            bool letter = !border && k >= 2 && k <= sw - 3 && LetterPx(k - 2, 3 - j);
                            Set(0, y + j, z0 + k, border || letter ? SIGNTXT : SIGN);
                        }
                    break;
                }
        }
    }

    static readonly int[] Glyphs = { 0x1ED, 0x0ED, 0x1EF, 0x1F7, 0x1D2, 0x17D };   // 3x3 letter shapes, top row first

    static bool LetterPx(int k, int row)
    {
        int col = k % 4;
        if (col == 3) return false;
        int g = Glyphs[Hash(k / 4, 11, 5) % Glyphs.Length];
        int bit = 8 - (row * 3 + col);
        return ((g >> bit) & 1) != 0;
    }

    void Basket(double cx, int y, double cz, double r)
    {
        int k = (int)Math.Ceiling(r);
        // bowl below the rim (row y), flowers heaped above, greens trailing over the edge
        Rev(y - k, y + 1, t => r * Math.Sqrt(Math.Max(0, 1 - (1 - t) * (1 - t))) + 0.3, BASKET, 0, 0, cx, cz);
        int mh = Math.Max(2, (int)Math.Round(r * 0.8));
        Rev(y + 1, y + 1 + mh, t => (r + 0.6) * Math.Sqrt(Math.Max(0, 1 - t * t)) + 0.3, LEAF, 0, 0, cx, cz, (x, yy, z, dx, dz, d, R) =>
        {
            int h = Hash(x, yy, z) % 7;
            return h == 0 || h == 2 ? FLOWER1 : h == 1 ? FLOWER2 : LEAF;
        });
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4 + 0.3;
            int tx = (int)Math.Floor(cx + (r + 0.4) * Math.Cos(a)), tz = (int)Math.Floor(cz + (r + 0.4) * Math.Sin(a));
            int len = 1 + Hash(i, y, 7) % 3;
            for (int j = 0; j <= len; j++) Set(tx, y + 1 - j, tz, j == len ? FLOWER1 : LEAF);
        }
    }

    // ================================================================== palette

    void SetPalette(string color, string gild, string glow)
    {
        if (color == "Auto") color = AutoColor[type];
        int[] m;
        switch (color)
        {
            case "DarkGreen": m = new[] { 38, 70, 52 }; break;
            case "Galvanized": m = new[] { 152, 156, 158 }; break;
            case "Graphite": m = new[] { 70, 72, 76 }; break;
            case "Brown": m = new[] { 78, 56, 42 }; break;
            case "Blue": m = new[] { 42, 64, 106 }; break;
            case "White": m = new[] { 224, 224, 218 }; break;
            case "Bronze": m = new[] { 92, 74, 52 }; break;
            default: m = new[] { 40, 42, 44 }; break;
        }
        bool dark = m[0] + m[1] + m[2] < 300;
        P(POLE, m);
        P(POLE2, dark ? Tint(m, 1.5) : Tint(m, 0.8));
        bool gold = gild == "Yes" || (gild == "Auto" && type == STALIN);
        P(TRIM, gold ? new[] { 200, 162, 64 } : dark ? Tint(m, 1.9) : Tint(m, 1.12));
        P(HOUSING, headKind == H_DISH ? new[] { 64, 98, 82 } : m);

        if (glow == "Auto") glow = AutoGlow[type];
        int[] g;
        switch (glow)
        {
            case "Sodium": g = new[] { 250, 164, 64 }; break;
            case "White": g = new[] { 246, 246, 236 }; break;
            case "Cool": g = new[] { 200, 226, 255 }; break;
            default: g = new[] { 252, 214, 120 }; break;
        }
        if (glow == "Off")
        {
            // unlit: a grey bulb or mantle, clear glass, milky opal globes
            P(LIGHT, new[] { 172, 168, 156 });
            P(GLASS, new[] { 168, 184, 188 });
            P(GLOBE, new[] { 222, 222, 214 });
        }
        else
        {
            P(LIGHT, g);
            P(GLASS, Mix(g, new[] { 226, 232, 228 }, 0.55));
            P(GLOBE, Mix(g, new[] { 244, 242, 234 }, 0.75));
        }
        P(PANEL, new[] { 30, 46, 92 });
        P(PANEL2, new[] { 176, 180, 184 });
        P(PAPER, new[] { 204, 42, 36 });
        P(PAPER2, new[] { 140, 24, 22 });
        P(MOSS, new[] { 80, 112, 52 });
        P(BRASS, new[] { 172, 132, 62 });
        P(BRASS2, new[] { 122, 90, 42 });
        P(ENAMEL, new[] { 232, 232, 226 });
        P(CONC, new[] { 170, 168, 160 });
        P(CONC2, new[] { 118, 116, 110 });
        if (type == WOODEN) { P(WOOD, new[] { 92, 70, 52 }); P(WOOD2, new[] { 66, 50, 38 }); }
        else { P(WOOD, new[] { 136, 100, 66 }); P(WOOD2, new[] { 102, 74, 50 }); }
        if (type == STALIN) { P(STONE, new[] { 120, 104, 98 }); P(STONE2, new[] { 92, 82, 80 }); }
        else if (type == TORO) { P(STONE, new[] { 148, 146, 138 }); P(STONE2, new[] { 112, 110, 104 }); }
        else { P(STONE, new[] { 132, 128, 118 }); P(STONE2, new[] { 104, 100, 94 }); }
        P(INSUL, new[] { 222, 222, 214 });
        P(CABLE, new[] { 36, 36, 38 });
        P(FLOWER1, new[] { 206, 48, 70 });
        P(FLOWER2, new[] { 236, 150, 196 });
        P(LEAF, new[] { 66, 122, 54 });
        P(BASKET, new[] { 62, 48, 36 });
        P(BANNER1, new[] { 164, 38, 42 });
        P(BANNER2, new[] { 226, 196, 100 });
        P(SIGN, new[] { 36, 78, 156 });
        P(SIGNTXT, new[] { 238, 238, 238 });
        P(RED, new[] { 226, 44, 36 });
    }

    void P(byte slot, int[] c) => sh.Palette[slot] = new byte[] { (byte)Clamp255(c[0]), (byte)Clamp255(c[1]), (byte)Clamp255(c[2]), 255 };
    static int Clamp255(int v) => v < 0 ? 0 : v > 255 ? 255 : v;
    static int[] Tint(int[] c, double f) => new[] { Clamp255((int)(c[0] * f)), Clamp255((int)(c[1] * f)), Clamp255((int)(c[2] * f)) };
    static int[] Mix(int[] a, int[] b, double f) => new[] { Clamp255((int)(a[0] * (1 - f) + b[0] * f)), Clamp255((int)(a[1] * (1 - f) + b[1] * f)), Clamp255((int)(a[2] * (1 - f) + b[2] * f)) };

    // ================================================================== banner picture
    // Same loader as the billboard and the TV: the model is projected from the chosen side, the voxel nearest
    // to the viewer wins; the picture is then scaled to the banner.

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
        try { foreach (string f in ModelFiles.GetAllRecursive()) list.Add(ModelFiles.NameFromPath(f) + System.IO.Path.GetExtension(f)); }
        catch { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        list.Insert(0, Pattern);
        return list.ToArray();
    }

    /// <summary>Fits the picture into w x h keeping its shape and gives its colours palette slots from PIC0 on.</summary>
    Picture PreparePicture(Picture src, int w, int h)
    {
        double s = Math.Min(w / (double)src.W, h / (double)src.H);
        Picture pic = Resize(src, Math.Max(1, Math.Min(w, (int)Math.Round(src.W * s))), Math.Max(1, Math.Min(h, (int)Math.Round(src.H * s))));
        // colours, most used first; the rest go to the nearest kept colour
        var counts = new long[256];
        foreach (byte c in pic.Px) counts[c]++;
        var used = new List<int>();
        for (int i = 1; i < 256; i++) if (counts[i] > 0) used.Add(i);
        used.Sort((a, b) => counts[b].CompareTo(counts[a]));
        int keep = Math.Min(used.Count, 255 - PIC0 + 1);
        picSlot = new byte[256];
        var mats = new Dictionary<byte, string>();
        for (int k = 0; k < keep; k++)
        {
            int i = used[k];
            byte slot = (byte)(PIC0 + k);
            picSlot[i] = slot;
            VoxColor c = pic.Palette[i];
            sh.Palette[slot] = new byte[] { c.R, c.G, c.B, 255 };
            if (pic.Materials != null && pic.Materials.TryGetValue((byte)i, out string code) && !string.IsNullOrEmpty(code)) mats[slot] = code;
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
        if (mats.Count > 0) sh.Materials = mats;
        return pic;
    }

    static Picture LoadPicture(string fileName, string view)
    {
        string path = System.IO.Path.Combine(ModPaths.Models, fileName ?? "");
        if (!string.IsNullOrEmpty(fileName) && !File.Exists(path))
            path = ModelFiles.Find(ModelName(fileName)) ?? path;
        if (string.IsNullOrEmpty(fileName) || !File.Exists(path))
            throw new InvalidOperationException(Lang.L(
                "Pick a banner picture: put a model (e.g. pixel art, .vox or .chisel) into autochisel/models.",
                "Выберите картинку для баннеров: положите модель (пиксель-арт, .vox или .chisel) в autochisel/models."));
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
        return ModelFiles.IsModelFile(fileName) ? fileName.Substring(0, fileName.Length - System.IO.Path.GetExtension(fileName).Length) : fileName;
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
