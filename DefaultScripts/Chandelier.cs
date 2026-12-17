// ============================================================================
// Chandelier — hanging lights, chiseled after the real ones:
//   Dutch (Flemish) brass chandelier: a big ball, a turned stem, tiers of S-scroll arms;
//   wagon wheel: an iron ring with spokes on chains; Gothic corona: an openwork iron hoop with
//   prickets and cresting; Maria Theresa crystal: arms with festoons of beads and prism drops;
//   Empire basket: a tent and a basket of crystal strands round a ring of candles; Sputnik;
//   modern LED rings on wires; an alabaster bowl on chains; a cascade of small lanterns;
//   hospital / office ceiling strip lights and troffers; a rustic wooden cross with candles.
// Candles: height and thickness can be set, lit or not; or candle bulbs; or empty cups; or (Game)
// seats for the game's lanterns: the model is block aligned, every lantern gets an empty block and
// stands on an 8x8 plate (4..11 of the top face below) or hangs from a 2x2 one (7..8 of the face
// above), as blocktypes/metal/lantern.json wants.
// The metal thickness (1-4 voxels) sets arms, rings and chain links.
// Coordinates: X / Z = plan, Y = up; the bottom of the chandelier is y = 0, the ceiling rose is the
// top. The axis runs through (C, C): C = 0.5 for an odd metal thickness, 1.0 for an even one, so
// every part stays symmetric. In game mode everything is shifted by 7: the axis is a block's middle.
// ============================================================================

using System;
using System.Collections.Generic;
using AutomaticChiselling;

public class ChandelierGenerator : IShapeGenerator
{
    public string Name => "Chandelier";
    public string DisplayName => Lang.L("Chandelier", "Люстра");
    public string Description => Lang.L(
        "Chandeliers: Dutch brass with a ball and S-arms, wagon wheel, Gothic corona, Maria Theresa crystal, Empire basket, Sputnik, LED rings, alabaster bowl, a cascade of small lanterns, hospital ceiling strips, a rustic wooden cross. Candle height and thickness, metal thickness, tiers and arms can be set; lights can be off; 'Game' leaves seats for the game's lanterns.",
        "Люстры: голландская латунная с шаром и S-рожками, колесо, готическая корона, хрустальная «Мария Терезия», ампир-корзина, «спутник», LED-кольца, алебастровая чаша, каскад фонариков, больничные потолочные полосы, деревянный крест. Настраиваются высота и толщина свечей, толщина металла, ярусы и рожки; свет можно выключить; «Игровые» оставляют места под фонари из игры.");

    static readonly string[] Types = { "Dutch", "Wheel", "Corona", "Crystal", "Empire", "Sputnik", "Rings", "Bowl", "Lanterns", "Strips", "Cross" };
    static readonly string[] TypesEn = { "Dutch brass", "Wagon wheel (iron ring on chains)", "Gothic corona (openwork hoop, prickets)",
        "Crystal (Maria Theresa)", "Empire basket (crystal tent and basket)", "Sputnik", "Modern LED rings", "Alabaster bowl on chains",
        "Cascade of small lanterns", "Ceiling strip lights (hospital, office)", "Rustic wooden cross" };
    static readonly string[] TypesRu = { "Голландская латунная", "Колесо (железный обод на цепях)", "Готическая корона (ажурный обод, свечи на шипах)",
        "Хрустальная (Мария Терезия)", "Ампир (хрустальный шатёр и корзина)", "«Спутник»", "Современная из LED-колец", "Алебастровая чаша на цепях",
        "Каскад маленьких фонариков", "Потолочные полосы (больница, офис)", "Деревянный крест (рустик)" };
    static readonly string[] Lights = { "Candles", "Bulbs", "Game", "None" };
    static readonly string[] LightsEn = { "Candles", "Candle bulbs", "None: seats for game lanterns", "No candles (empty cups)" };
    static readonly string[] LightsRu = { "Свечи", "Лампы-свечи", "Без света: места под игровые фонари", "Без свечей (пустые розетки)" };
    static readonly string[] Metals = { "Auto", "Brass", "Gold", "Iron", "Bronze", "Silver", "Copper", "White" };
    static readonly string[] MetalsEn = { "Auto", "Brass", "Gold", "Black iron", "Bronze", "Silver (chrome)", "Copper", "White" };
    static readonly string[] MetalsRu = { "Авто", "Латунь", "Золото", "Чёрное железо", "Бронза", "Серебро (хром)", "Медь", "Белый" };
    static readonly string[] Crystals = { "Clear", "Amber", "Smoky", "Blue", "Rose" };
    static readonly string[] CrystalsRu = { "Прозрачный", "Янтарный", "Дымчатый", "Голубой", "Розовый" };
    static readonly string[] Glows = { "Auto", "Warm", "White", "Cool", "Off" };
    static readonly string[] GlowsEn = { "Auto", "Warm (candle)", "White", "Cool", "Off (unlit)" };
    static readonly string[] GlowsRu = { "Авто", "Тёплый (свеча)", "Белый", "Холодный", "Выключен" };
    static readonly string[] Layouts = { "Auto", "Ring", "Spiral", "Steps", "Random", "Grid" };
    static readonly string[] LayoutsEn = { "Auto", "Ring", "Spiral cascade", "Two levels", "Random heights", "Grid (troffers for strips)" };
    static readonly string[] LayoutsRu = { "Авто", "Кольцом", "Спиральный каскад", "В два уровня", "Вразнобой", "Сеткой (для полос — панели)" };

    public ShapeParameter[] Parameters => new[]
    {
        Drop("type", Lang.L("Type", "Вид"), "Dutch", Types, Lang.L(TypesEn, TypesRu)),
        Drop("light", Lang.L("Lights", "Свечи"), "Candles", Lights, Lang.L(LightsEn, LightsRu)),
        Slider("size", Lang.L("Diameter / length (0 = auto)", "Диаметр / длина (0 = авто)"), 16384),
        Slider("drop", Lang.L("Chain length (0 = auto)", "Длина цепи (0 = авто)"), 16384),
        Slider("tiers", Lang.L("Tiers / rows (0 = auto)", "Ярусов / рядов (0 = авто)"), 4),
        Slider("arms", Lang.L("Lights per tier (0 = auto)", "Рожков / ламп на ярус (0 = авто)"), 24),
        Slider("candleh", Lang.L("Candle height (0 = auto)", "Высота свечей (0 = авто)"), 2048),
        Slider("candlew", Lang.L("Candle thickness (0 = auto)", "Толщина свечей (0 = авто)"), 256),
        Slider("iron", Lang.L("Metal thickness (0 = auto)", "Толщина металла (0 = авто)"), 256),
        Drop("metal", Lang.L("Metal", "Металл"), "Auto", Metals, Lang.L(MetalsEn, MetalsRu)),
        Drop("crystal", Lang.L("Crystal / glass", "Хрусталь / стекло"), "Clear", Crystals, Lang.L(Crystals, CrystalsRu)),
        Drop("glow", Lang.L("Light colour", "Цвет света"), "Auto", Glows, Lang.L(GlowsEn, GlowsRu)),
        Drop("layout", Lang.L("Layout (lanterns, strips)", "Расстановка (фонарики, полосы)"), "Auto", Layouts, Lang.L(LayoutsEn, LayoutsRu)),
        Slider("spacing", Lang.L("Spacing (0 = auto)", "Шаг (0 = авто)"), 8192),
    };

    static ShapeParameter Drop(string id, string label, string def, string[] values, string[] labels) =>
        new ShapeParameter { Id = id, Label = label, Type = ParameterType.Dropdown, Default = def, DropdownValues = values, DropdownLabels = labels };
    static ShapeParameter Slider(string id, string label, int max) => new ShapeParameter { Id = id, Label = label, Default = 0, Min = 0, Max = max };

    const byte METAL = 1, METAL2 = 2, METAL3 = 3, CANDLE = 4, LIGHT = 5, WICK = 6, CRYSTAL = 7, CRYSTAL2 = 8, WOOD = 9, WOOD2 = 10,
        ALAB = 11, ALAB2 = 12, HOUSE = 13, CABLE = 14, PANE = 15, LOUVRE = 16;

    const int DUTCH = 0, WHEEL = 1, CORONA = 2, CRYSTALT = 3, EMPIRE = 4, SPUTNIK = 5, RINGS = 6, BOWL = 7, LANTERNS = 8, STRIPS = 9, CROSS = 10;
    const int L_CANDLES = 0, L_BULBS = 1, L_GAME = 2, L_NONE = 3;
    const int TOP = 0, HANG = 1;

    static readonly int[] AutoD = { 48, 64, 72, 48, 40, 48, 64, 36, 56, 48, 56 };
    static readonly int[] AutoTiers = { 2, 1, 1, 2, 1, 1, 3, 1, 1, 1, 1 };
    static readonly int[] AutoArms = { 8, 8, 12, 6, 8, 18, 3, 3, 7, 3, 8 };
    static readonly int[] AutoIron = { 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1 };
    static readonly double[] AutoDrop = { 0.35, 0.25, 0.25, 0.3, 0.2, 0.75, 0.5, 0.3, 0.0, 0.0, 0.25 };
    static readonly string[] AutoMetal = { "Brass", "Iron", "Iron", "Gold", "Gold", "Gold", "Iron", "Bronze", "Iron", "White", "Iron" };

    GeneratedShape sh;
    int type, lightMode, D, tiers, arms, candleH, candleW, iron, drop, layout, spacing;
    bool game, lit, dropSet;
    double C, TR;       // axis (0.5 or 1.0) and the radius of bars of the chosen metal thickness
    int OX;             // shift of the model in X and Z (7 in game mode)
    readonly List<int[]> reserved = new List<int[]>();

    static int Idx(string[] a, string v) => Math.Max(0, Array.IndexOf(a, v));
    static int Odd(double v) => Math.Max(1, 2 * (int)Math.Floor(v / 2) + 1);
    static int Hash(int a, int b, int c) => (int)(((uint)(a * 73856093) ^ (uint)(b * 19349663) ^ (uint)(c * 83492791)) % 1000003);
    static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        type = Idx(Types, p.GetString("type", "Dutch"));
        lightMode = Idx(Lights, p.GetString("light", "Candles"));
        game = lightMode == L_GAME && (type == DUTCH || type == WHEEL || type == CORONA || type == CRYSTALT || type == CROSS || type == LANTERNS);
        if (lightMode == L_GAME && !game) lightMode = L_CANDLES;
        OX = game ? 7 : 0;
        reserved.Clear();
        D = p.GetInt("size", 0);
        D = D > 0 ? GeneratorTools.Clamp(D, 12, 16384) : AutoD[type];
        // a huge chandelier gets bars and candles as thick as it is big
        double huge = D > 256 && !game ? D / (double)AutoD[type] : 1;
        iron = p.GetInt("iron", 0);
        iron = iron > 0 ? GeneratorTools.Clamp(iron, 1, 256) : (int)Math.Round(AutoIron[type] * huge);
        C = iron % 2 == 1 ? 0.5 : 1.0;
        // (a 2-voxel bar needs a radius over 0.866: a point at a voxel corner must still catch the 8 voxels round it)
        TR = iron == 1 ? 0.5 : iron == 2 ? 0.9 : iron == 3 ? 1.2 : iron / 2.0 - 0.4;
        tiers = p.GetInt("tiers", 0);
        tiers = tiers > 0 ? GeneratorTools.Clamp(tiers, 1, 4) : AutoTiers[type];
        arms = p.GetInt("arms", 0);
        arms = arms > 0 ? GeneratorTools.Clamp(arms, type == SPUTNIK ? 6 : 1, 24) : AutoArms[type];
        if (type == DUTCH || type == CRYSTALT || type == WHEEL || type == CORONA || type == EMPIRE) arms = Math.Max(3, arms);
        if (game && type != LANTERNS) arms = arms > 4 ? 8 : 4;
        candleW = p.GetInt("candlew", 0);
        candleW = candleW > 0 ? GeneratorTools.Clamp(candleW, 1, 256) : D >= 40 ? (int)Math.Round(2 * huge) : 1;
        candleH = p.GetInt("candleh", 0);
        candleH = candleH > 0 ? GeneratorTools.Clamp(candleH, 2, 2048) : Math.Max(3, (int)Math.Round(D * 0.11));
        drop = p.GetInt("drop", 0);
        dropSet = drop > 0;
        drop = drop > 0 ? GeneratorTools.Clamp(drop, 1, 16384) : (int)Math.Round(D * AutoDrop[type]);
        layout = Idx(Layouts, p.GetString("layout", "Auto"));
        spacing = GeneratorTools.Clamp(p.GetInt("spacing", 0), 0, 8192);

        long est = (long)D * D * (D + drop) / 2 + (long)tiers * arms * (4000 + (candleW > 4 ? 2L * candleW * candleW * candleH : 0)) + 200000;
        if (type == STRIPS) est = (long)D * D * Math.Max(1, arms) * Math.Max(1, tiers) + 100000;
        GeneratorTools.CheckVoxelBudget(est);

        sh = GeneratedShape.Sparse();
        SetPalette(p.GetString("metal", "Auto"), p.GetString("crystal", "Clear"), p.GetString("glow", "Auto"));

        int top;
        switch (type)
        {
            case WHEEL: top = Wheel(); break;
            case CORONA: top = Corona(); break;
            case CRYSTALT: top = Tiered(true); break;
            case EMPIRE: top = Empire(); break;
            case SPUTNIK: top = Sputnik(); break;
            case RINGS: top = Rings(); break;
            case BOWL: top = Bowl(); break;
            case LANTERNS: top = Lanterns(); break;
            case STRIPS: top = Strips(); break;
            case CROSS: top = Cross(); break;
            default: top = Tiered(false); break;
        }
        if (top >= 0)
        {
            // suspension up to the ceiling rose: a chain (a rod for the Sputnik)
            int len = type == RINGS ? 0 : type == SPUTNIK ? Math.Max(drop, D / 2 + 4) : drop;
            int y1 = top + len - 1;
            if (game) y1 = (y1 + 4 + 15) / 16 * 16 - 4;   // the rose's top row is the top row of a block
            if (type == SPUTNIK) Rev(top, y1 + 1, t => C == 0.5 ? 1.2 : 1.0, METAL, 0, 0, C, C);
            else Chain(C, C, top, y1);
            Rose(y1 + 1);
        }
        if (game)
        {
            foreach (int[] c in reserved) sh.FillBox(c[0] * 16, c[1] * 16, c[2] * 16, c[0] * 16 + 16, c[1] * 16 + 16, c[2] * 16 + 16, 0);
            sh.BlockAligned = true;
        }
        return sh;
    }

    // ================================================================== primitives

    void Set(int x, int y, int z, byte c) { if (y >= 0 && c != 0) sh.Set(x + OX, y, z + OX, c); }
    int Get(int x, int y, int z) => y < 0 ? 0 : sh.Get(x + OX, y, z + OX);

    void Box(int x0, int y0, int z0, int x1, int y1, int z1, byte c)
    {
        if (y0 < 0) y0 = 0;
        if (x1 > x0 && y1 > y0 && z1 > z0) sh.FillBox(x0 + OX, y0, z0 + OX, x1 + OX, y1, z1 + OX, c);
    }

    /// <summary>First column of a run of w voxels centred on c (c is x.5 for odd w, whole for even w).</summary>
    static int Lo(double c, int w) => (int)Math.Floor(c - w / 2.0 + 0.01);

    /// <summary>A centre for something w voxels wide near x: a voxel middle for odd w, a voxel edge for even w.</summary>
    static double Cen(double x, int w) => w % 2 == 1 ? Math.Floor(x) + 0.5 : Math.Round(x);

    /// <summary>Distance in plan: 0 round, 1 square, 2 octagon.</summary>
    static double Dist(double dx, double dz, int m)
    {
        double ax = Math.Abs(dx), az = Math.Abs(dz);
        switch (m)
        {
            case 1: return Math.Max(ax, az);
            case 2: return Math.Max(Math.Max(ax, az), (ax + az) * 0.7071);
            default: return Math.Sqrt(dx * dx + dz * dz);
        }
    }

    delegate byte Paint(int x, int y, int z, double dx, double dz, double d, double R);

    /// <summary>
    /// Solid (or a shell when shell &gt; 0) of revolution round the vertical axis through (cx, cz): radius r(t),
    /// t = 0..1 over rows y0..y1-1. caps: 1 closes the bottom row, 2 the top row of a shell.
    /// </summary>
    void Rev(int y0, int y1, Func<double, double> r, byte c, int m = 0, double shell = 0, double cx = 0.5, double cz = 0.5, Paint paint = null, int caps = 0)
    {
        if (y1 <= y0) return;
        int span = y1 - y0;
        // a ring one voxel thick by distance only touches along edges at the diagonals
        if (shell > 0 && m != 1) shell = Math.Max(shell, 1.45);
        int bx = (int)Math.Floor(cx), bz = (int)Math.Floor(cz);
        for (int y = Math.Max(0, y0); y < y1; y++)
        {
            double t = (y - y0 + 0.5) / span;
            double R = r(t);
            if (R <= 0) continue;
            double inner = R - shell;
            if (shell > 0)
            {
                // the ring reaches under / over its neighbours' outer layer, or the rows only touch at edges
                if (y > y0) inner = Math.Min(inner, r((y - y0 - 0.5) / span) - 1.0);
                if (y < y1 - 1) inner = Math.Min(inner, r((y - y0 + 1.5) / span) - 1.0);
                if ((caps & 1) != 0 && y == y0) inner = -1;
                if ((caps & 2) != 0 && y == y1 - 1) inner = -1;
            }
            int b = (int)Math.Ceiling(R) + 2;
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

    // the previous ball of the bar being drawn (stampR = 0: none): its inside is painted already and is skipped
    double stampX, stampY, stampZ, stampR;

    void Ball(double px, double py, double pz, double r, byte c)
    {
        int x0 = (int)Math.Floor(px - r), x1 = (int)Math.Floor(px + r);
        int y0 = (int)Math.Floor(py - r), y1 = (int)Math.Floor(py + r);
        int z0 = (int)Math.Floor(pz - r), z1 = (int)Math.Floor(pz + r);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                double dx = x + 0.5 - px, dy = y + 0.5 - py, left = r * r + 1e-9 - dx * dx - dy * dy;
                if (left < 0) continue;
                double half = Math.Sqrt(left);
                int za = Math.Max(z0, (int)Math.Floor(pz - half) - 1), zb = Math.Min(z1, (int)Math.Floor(pz + half) + 1);
                int skip0 = int.MaxValue, skip1 = int.MinValue;
                if (stampR > 0)
                {
                    double ex = x + 0.5 - stampX, ey = y + 0.5 - stampY, was = stampR * stampR - ex * ex - ey * ey;
                    if (was > 0) { was = Math.Sqrt(was); skip0 = (int)Math.Ceiling(stampZ - was + 0.5); skip1 = (int)Math.Floor(stampZ + was - 1.5); }
                }
                for (int z = za; z <= zb; z++)
                {
                    if (z >= skip0 && z <= skip1) { z = skip1; continue; }
                    double dz = z + 0.5 - pz;
                    if (dx * dx + dy * dy + dz * dz <= r * r + 1e-9) Set(x, y, z, c);
                }
            }
    }

    /// <summary>A bar between two points: r &lt;= 0.55 is one voxel thick (face-connected steps), else a round bar of radius r.</summary>
    void Seg(double x0, double y0, double z0, double x1, double y1, double z1, double r, byte c, bool chained = false)
    {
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
            double f = i / (double)m, x = x0 + (x1 - x0) * f, y = y0 + (y1 - y0) * f, z = z0 + (z1 - z0) * f;
            if (stampR > 0 && (i < m || chained))
            {
                // thick bars: steps of r / 40 are far below one voxel on the surface
                double gap = r > 10 ? r / 40 : 0, d2 = (x - stampX) * (x - stampX) + (y - stampY) * (y - stampY) + (z - stampZ) * (z - stampZ);
                if (d2 <= gap * gap) continue;
            }
            Ball(x, y, z, r, c);
            stampX = x; stampY = y; stampZ = z; stampR = r;
        }
        if (!chained) stampR = 0;
    }

    void Path(List<double[]> pts, double r, byte c)
    {
        stampR = 0;
        for (int i = 1; i < pts.Count; i++) Seg(pts[i - 1][0], pts[i - 1][1], pts[i - 1][2], pts[i][0], pts[i][1], pts[i][2], r, c, true);
        stampR = 0;
    }

    static double[] BezPt(double[] p0, double[] p1, double[] p2, double[] p3, double t)
    {
        double a = (1 - t) * (1 - t) * (1 - t), b = 3 * (1 - t) * (1 - t) * t, d = 3 * (1 - t) * t * t, e = t * t * t;
        return new[] { a * p0[0] + b * p1[0] + d * p2[0] + e * p3[0], a * p0[1] + b * p1[1] + d * p2[1] + e * p3[1] };
    }

    /// <summary>Points of a cubic Bezier in the vertical plane through (ox, oz) along (ux, uz); control points are (s along u, y).</summary>
    static List<double[]> BezPts(double ox, double oz, double ux, double uz, double[] p0, double[] p1, double[] p2, double[] p3)
    {
        double len = Math.Abs(p1[0] - p0[0]) + Math.Abs(p1[1] - p0[1]) + Math.Abs(p2[0] - p1[0]) + Math.Abs(p2[1] - p1[1]) + Math.Abs(p3[0] - p2[0]) + Math.Abs(p3[1] - p2[1]);
        int steps = Math.Max(8, (int)(len * 1.5));
        var pts = new List<double[]>();
        for (int i = 0; i <= steps; i++)
        {
            var q = BezPt(p0, p1, p2, p3, i / (double)steps);
            pts.Add(new[] { ox + q[0] * ux, q[1], oz + q[0] * uz });
        }
        return pts;
    }

    void Bez(double ox, double oz, double ux, double uz, double[] p0, double[] p1, double[] p2, double[] p3, double th, byte c) =>
        Path(BezPts(ox, oz, ux, uz, p0, p1, p2, p3), th, c);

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

    /// <summary>A horizontal ring of bar radius r round the axis at height yl.</summary>
    void Ring(double R, double yl, byte c, double r)
    {
        var pts = new List<double[]>();
        int steps = Math.Max(24, (int)(R * 8));
        for (int i = 0; i <= steps; i++)
        {
            double a = 2 * Math.PI * i / steps;
            pts.Add(new[] { C + R * Math.Cos(a), yl, C + R * Math.Sin(a) });
        }
        Path(pts, r, c);
    }

    /// <summary>A string of beads (crystal) along points: the colours alternate.</summary>
    void Beads(List<double[]> pts)
    {
        double run = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            double[] a = pts[i - 1], b = pts[i];
            run += Math.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1]) + (b[2] - a[2]) * (b[2] - a[2]));
            Seg(a[0], a[1], a[2], b[0], b[1], b[2], 0.5, ((int)(run / 1.5) & 1) == 0 ? CRYSTAL : CRYSTAL2);
        }
    }

    /// <summary>A chain or a cable hanging at a slant: links shown as alternating dark and light steps.</summary>
    void SlantChain(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0));
        int k = Math.Max(1, (int)Math.Round(len / 2));
        double r = iron > 4 ? TR * 0.6 : iron >= 3 ? 0.9 : 0.5;
        for (int i = 0; i < k; i++)
        {
            double f0 = i / (double)k, f1 = (i + 1) / (double)k;
            Seg(x0 + (x1 - x0) * f0, y0 + (y1 - y0) * f0, z0 + (z1 - z0) * f0, x0 + (x1 - x0) * f1, y0 + (y1 - y0) * f1, z0 + (z1 - z0) * f1, r, (i & 1) == 0 ? METAL : METAL2);
        }
    }

    // bar rows: a bar on row y (centre line y + C) covers rows y + BotOff .. y + TopOff
    int TopOff => iron / 2;
    int BotOff => -((iron - 1) / 2);
    double YL(int row) => row + C;

    /// <summary>A vertical chain of links from row y0 up to row y1 (both included), alternate links turned by 90 degrees.</summary>
    void Chain(double cx, double cz, int y0, int y1)
    {
        if (y1 < y0) return;
        int lw = iron == 1 ? 3 : iron == 2 ? 4 : iron == 3 ? 5 : iron + 2;
        int kk = iron > 6 ? iron / 2 - (iron / 2 + iron) % 2 : iron % 2 == 1 ? 1 : 2;   // the link's bar thickness keeps the axis parity
        int bar = iron > 6 ? Math.Max(1, iron / 4) : 1;   // thickness of a link's outline
        int lh = lw + 1;
        int ux = Lo(cx, lw), uz = Lo(cz, lw), vx = Lo(cx, kk), vz = Lo(cz, kk);
        int y = y0, k = 0;
        while (y + lh - 1 <= y1)
        {
            for (int r = 0; r < lh; r++)
                for (int u = 0; u < lw; u++)
                {
                    if (r >= bar && r < lh - bar && u >= bar && u < lw - bar) continue;
                    for (int v = 0; v < kk; v++)
                    {
                        if ((k & 1) == 0) Set(ux + u, y + r, vz + v, METAL2);
                        else Set(vx + v, y + r, uz + u, METAL2);
                    }
                }
            y += lh - bar; k++;
        }
        for (; y <= y1; y++)
            for (int a = 0; a < kk; a++)
                for (int b = 0; b < kk; b++) Set(vx + a, y, vz + b, METAL2);
    }

    /// <summary>The ceiling rose: rows y..y+2, widest at the top.</summary>
    void Rose(int y)
    {
        double rr = Math.Max(2.45, D * 0.07);
        Rev(y, y + 1, t => Math.Max(C == 0.5 ? 1.2 : 1.0, rr * 0.4), METAL, 0, 0, C, C);
        Rev(y + 1, y + 2, t => rr * 0.75, METAL, 0, 0, C, C);
        Rev(y + 2, y + 3, t => rr, METAL2, 0, 0, C, C);
    }

    // ================================================================== lights

    /// <summary>
    /// A light whose cup sits on row y at (x, z): a drip pan, a socket and a candle with its flame (or a candle
    /// bulb, or nothing); in game mode a seat for a game lantern. Returns the row above its top.
    /// pan: the drip pan's colour (glass for the crystal chandelier); pricket: a spike instead of a socket.
    /// </summary>
    int Light(double x, int y, double z, byte pan = METAL, bool pricket = false)
    {
        if (game) return y + GameSeat(x, y, z, TOP);
        int cw = candleW;
        double cx = Cen(x, cw), cz = Cen(z, cw);
        double cr = cw == 1 ? 0.5 : cw / 2.0;
        int yy = y;
        Rev(yy, yy + 1, t => cr + 1.6, pan, 0, 0, cx, cz); yy++;                    // drip pan (bobeche)
        if (pricket)
        {
            Rev(yy, yy + 1, t => cw <= 2 ? cr * 0.75 : cr - 0.49, METAL, 0, 0, cx, cz);   // the spike the candle is pushed on
            yy++;
        }
        else
        {
            int nz = Math.Max(1, candleH / 5);
            Rev(yy, yy + nz, t => cr + 0.75, METAL, 0, 0, cx, cz); yy += nz;      // socket
        }
        if (lightMode == L_NONE)
        {
            if (pricket) return yy;                                                   // a bare spike
            Rev(yy, yy + 1, t => cr + 0.75, METAL, 0, 1.0, cx, cz);                    // the socket's open lip
            return yy + 1;
        }
        if (lightMode == L_BULBS)
        {
            int sl = Math.Max(2, candleH * 2 / 3);
            Rev(yy, yy + sl, t => cr, CANDLE, 0, 0, cx, cz); yy += sl;              // the sleeve
            int bh = cw + 2;
            Rev(yy, yy + bh, t => (cr + 0.6) * Math.Sin(Math.PI * (0.25 + 0.75 * t)) + 0.35, LIGHT, 0, 0, cx, cz);   // flame bulb
            return yy + bh;
        }
        Rev(yy, yy + candleH, t => cr, CANDLE, 0, 0, cx, cz,
            (px, py, pz, dx, dz, d, R) => py == yy + candleH - 1 && cw >= 3 && d > R - 1 && Hash(px, py, pz) % 3 == 0 ? (byte)0 : CANDLE);   // a melted rim
        yy += candleH;
        if (!lit)
        {
            if (cw % 2 == 1) Set((int)Math.Floor(cx), yy, (int)Math.Floor(cz), WICK);
            return yy + (cw % 2 == 1 ? 1 : 0);
        }
        int fh = cw <= 2 ? (candleH >= 8 && cw == 1 ? 2 : 1) : cw <= 4 ? 2 : cw;
        for (int k = 0; k < fh; k++)
        {
            double fr = cw > 4 ? Math.Max(0.75, cr * 0.7 * Math.Sin(Math.PI * Math.Sqrt((k + 0.5) / fh) * 0.95 + 0.1)) : k == fh - 1 ? (cw % 2 == 1 ? 0.5 : 0.75) : (cw % 2 == 1 ? 1.0 : 0.75);
            Rev(yy + k, yy + k + 1, t => fr, LIGHT, 0, 0, cx, cz);
        }
        return yy + fh;
    }

    /// <summary>
    /// Game mode: a seat for a game lantern. Standing (TOP): a stem up to the next block boundary, a stepped
    /// capital and a plate in the top row of that block (the 8x8 middle the lantern needs); the lantern stands
    /// in the block above. Hanging: a rod down to the block boundary at or below the bar and a plate in the bottom
    /// row of that block (the 2x2 middle); the lantern hangs in the block below. Returns the rows taken.
    /// </summary>
    int GameSeat(double x, int ay, double z, int mode)
    {
        double cx = Cen(x, iron % 2 == 1 ? 1 : 2), cz = Cen(z, iron % 2 == 1 ? 1 : 2);
        double stem = C == 0.5 ? 0.5 : 0.75;
        if (mode == TOP)
        {
            int ys = (int)Math.Ceiling(ay / 16.0) * 16;
            if (ys - 1 > ay) Rev(ay, ys - 1, t => stem + 0.5, METAL, 0, 0, cx, cz);
            for (int k = 1; k <= 3; k++)
            {
                int yk = ys - 1 - k;
                double rk = 4.45 - k;
                if (yk >= ay) Rev(yk, yk + 1, t => rk, k == 1 ? METAL3 : METAL, 1, 0, cx, cz);
            }
            Rev(ys - 1, ys, t => 4.45, METAL3, 1, 0, cx, cz);
            Reserve(cx, ys, cz);
            return ys + 16 - ay;
        }
        else
        {
            int ys = FloorDiv(ay, 16) * 16;
            if (ay > ys) Rev(ys, ay + 1, t => stem, METAL, 0, 0, cx, cz);
            Rev(ys, ys + 1, t => 1.45, METAL3, 1, 0, cx, cz);
            Rev(ys + 1, ys + 2, t => 2.3, METAL, 0, 0, cx, cz);
            Reserve(cx, ys - 16, cz);
            return ay - ys + 16;
        }
    }

    void Reserve(double x, int y, double z)
    {
        reserved.Add(new[] { FloorDiv((int)Math.Floor(x) + OX, 16), FloorDiv(y, 16), FloorDiv((int)Math.Floor(z) + OX, 16) });
    }

    /// <summary>Plan positions (offsets from the axis) for n lights at radius R: in game mode the middles of the blocks round the axis.</summary>
    List<double[]> Spots(int n, double R, double phase)
    {
        var list = new List<double[]>();
        if (game)
        {
            int k = Math.Max(1, (int)Math.Round(R / 16));
            double g = 16 * k;
            list.Add(new[] { g, 0.0 }); list.Add(new[] { 0.0, g }); list.Add(new[] { -g, 0.0 }); list.Add(new[] { 0.0, -g });
            if (n > 4) { list.Add(new[] { g, g }); list.Add(new[] { -g, g }); list.Add(new[] { -g, -g }); list.Add(new[] { g, -g }); }
            return list;
        }
        for (int i = 0; i < n; i++)
        {
            double a = phase + 2 * Math.PI * i / n;
            list.Add(new[] { R * Math.Cos(a), R * Math.Sin(a) });
        }
        return list;
    }

    // ================================================================== Dutch and crystal

    /// <summary>
    /// Dutch brass chandelier (crystal = false): a finial, a big ball, a turned stem with collars, tiers of S-scroll
    /// arms with candles, an urn and a ring on top. Maria Theresa (crystal = true): glass balusters on the stem,
    /// glass drip pans, festoons of beads between the arms, prism drops under the cups, strands from the crown.
    /// </summary>
    int Tiered(bool crystal)
    {
        double R = D / 2.0;
        double rs = Math.Max(TR + 0.6, D * 0.035);                // stem radius
        double rB = crystal ? Math.Max(2.0, D * 0.07) : Math.Max(2.5, D * 0.1);
        int fin = Math.Max(3, (int)Math.Round(D * 0.08));
        int y;
        if (crystal)
        {
            // a big pointed glass drop at the bottom
            Rev(0, fin, t => 0.5 + rB * Math.Pow(t, 0.9), CRYSTAL2, 0, 0, C, C);
            Ball(C, fin + rB * 0.6, C, rB, CRYSTAL);
            y = (int)Math.Floor(fin + rB * 1.6);
        }
        else
        {
            // a turned finial, then the ball with a band round it
            Rev(0, 1, t => C == 0.5 ? 0.5 : 0.75, METAL2, 0, 0, C, C);
            Rev(1, fin, t => 0.8 + (rs + 0.5) * Math.Sin(Math.PI * Math.Min(1, t * 1.15)), METAL, 0, 0, C, C);
            double yb = fin + rB - 0.8;
            Ball(C, yb, C, rB, METAL);
            int ye = (int)Math.Floor(yb);
            Rev(ye, ye + 1, t => rB + 0.4, METAL2, 0, 1.45, C, C);
            y = (int)Math.Floor(yb + rB) - 1;
        }
        int nT = tiers;
        var collars = new List<int>();
        var cupsAll = new List<List<double[]>>();   // per tier: x, y (pan row), z
        int prevCollar = y, prevTop = y;
        double prevR = 0;
        double cupR = (candleW == 1 ? 0.5 : candleW / 2.0) + 1.6;
        int gridR = Math.Max(16, (int)Math.Round(R / 16) * 16);
        for (int i = 0; i < nT; i++)
        {
            double Ri = game ? Math.Max(16, gridR - 16 * i) : R * (nT == 1 ? 1 : 1 - 0.38 * i / (nT - 1));
            Ri = Math.Max(Ri, rs + cupR + 2);
            double dip = Math.Max(2, Ri * 0.38), rise = Math.Max(3, Ri * 0.3);
            int yc;
            if (i == 0) yc = y + Math.Max(2, (int)Math.Round(rB * 0.35));
            else
            {
                yc = prevCollar + Math.Max(6, (int)Math.Round(D * 0.3));
                // an arm reaching over the lights below must clear them
                if (Ri > prevR - cupR - 2) yc = Math.Max(yc, prevTop + (int)Math.Ceiling(dip + TR) + 2);
            }
            collars.Add(yc);
            // collar: a moulded ring on the stem
            Rev(yc - 1, yc + 2, t => rs + 0.7 + 0.6 * Math.Sin(Math.PI * t), METAL2, 0, 0, C, C);
            var spots = Spots(arms, Ri, i * Math.PI / arms);
            var cups = new List<double[]>();
            int topI = yc;
            foreach (double[] s in spots)
            {
                double reach = Math.Sqrt(s[0] * s[0] + s[1] * s[1]);
                double ux = s[0] / reach, uz = s[1] / reach;
                int cy = yc + (int)Math.Round(rise);
                // S-arm: out of the collar dipping down, then curving up into the cup
                var pts = BezPts(C, C, ux, uz, new[] { rs - 0.5, YL(yc) }, new[] { reach * 0.45, YL(yc) - dip }, new[] { reach * 0.97, YL(yc) - dip * 0.75 }, new[] { reach, cy + 0.5 });
                Path(pts, TR, METAL);
                if (crystal)
                    for (int k = 2; k < pts.Count - 2; k += 3)                // beads threaded on the arm: on top of its top voxel
                    {
                        int bx = (int)Math.Floor(pts[k][0]), by = (int)Math.Floor(pts[k][1]), bz = (int)Math.Floor(pts[k][2]);
                        if (Get(bx, by, bz) == 0) continue;
                        while (Get(bx, by + 1, bz) != 0) by++;
                        Set(bx, by + 1, bz, CRYSTAL);
                    }
                // a scroll under the arm, anchored in the stem
                double sr = Math.Max(1.2, Math.Min(3.0, reach * 0.12));
                if (reach >= 10) Curl(C, C, ux, uz, rs - 0.5 + sr, YL(yc) - sr - 0.5, sr, sr * 0.3, Math.PI, -0.85, 0.5, METAL);
                int lt = Light(C + s[0], cy, C + s[1], crystal ? CRYSTAL : METAL);
                topI = Math.Max(topI, lt);
                cups.Add(new[] { C + s[0], cy, C + s[1] });
            }
            cupsAll.Add(cups);
            prevCollar = yc; prevR = Ri; prevTop = Math.Max(prevTop, topI);
        }
        // the stem with urns between the collars, a crown on top
        int yTop = Math.Max(prevCollar + Math.Max(6, (int)Math.Round(D * 0.22)), crystal ? prevTop + 2 : 0);
        Rev(y, yTop, t => rs, crystal ? METAL : METAL, 0, 0, C, C);
        var marks = new List<int>(collars) { yTop };
        int from = y;
        foreach (int m in marks)
        {
            int a = from + 2, b = m - 2;
            if (b - a >= 4)
            {
                if (crystal)
                {
                    // glass balusters between metal rings
                    Rev(a, b, t => rs + 0.3 + rs * 0.9 * Math.Pow(Math.Sin(Math.PI * t), 1.5), CRYSTAL, 0, 0, C, C,
                        (px, py, pz, dx, dz, d, RR) => d > RR - 1 && ((py + (int)Math.Floor(Math.Atan2(dz, dx) * 3)) & 1) == 0 ? CRYSTAL2 : CRYSTAL);
                    Rev(a - 1, a, t => rs + 0.7, METAL, 0, 0, C, C);
                    Rev(b, b + 1, t => rs + 0.7, METAL, 0, 0, C, C);
                }
                else
                    Rev(a, b, t => rs + rs * 0.8 * Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 0.8)), 2), METAL, 0, 0, C, C);   // urn
            }
            from = m;
        }
        // crown: a small finial cup and the eye the chain hangs from
        Rev(yTop - 2, yTop, t => rs + 0.8 * (1 - t), METAL3, 0, 0, C, C);
        Rev(yTop, yTop + 2, t => C == 0.5 ? 1.2 : 1.0, METAL2, 0, 0, C, C);
        int top = yTop + 2;
        if (crystal && !game)
        {
            int n = cupsAll.Count;
            for (int i = 0; i < n; i++)
            {
                var cups = cupsAll[i];
                for (int k = 0; k < cups.Count; k++)
                {
                    double[] a = cups[k], b = cups[(k + 1) % cups.Count];
                    // a festoon of beads from pan to pan, sagging between them
                    double ax = a[0] - C, az = a[2] - C, bx = b[0] - C, bz = b[2] - C;
                    double la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz);
                    double ex0 = C + ax * (la + cupR - 0.6) / la, ez0 = C + az * (la + cupR - 0.6) / la;
                    double ex1 = C + bx * (lb + cupR - 0.6) / lb, ez1 = C + bz * (lb + cupR - 0.6) / lb;
                    double chord = Math.Sqrt((ex1 - ex0) * (ex1 - ex0) + (ez1 - ez0) * (ez1 - ez0));
                    double sag = Math.Max(2, chord * 0.35);
                    var pts = new List<double[]>();
                    int steps = Math.Max(8, (int)(chord * 2));
                    for (int j = 0; j <= steps; j++)
                    {
                        double f = j / (double)steps;
                        double yy = a[1] + 0.5 - sag * (1 - (2 * f - 1) * (2 * f - 1));
                        pts.Add(new[] { ex0 + (ex1 - ex0) * f, yy, ez0 + (ez1 - ez0) * f });
                    }
                    Beads(pts);
                    // a prism drop hanging from the pan's rim
                    Prism(ex0, (int)a[1] - 1, ez0);
                }
            }
            // strands from the crown down to the top tier's pans
            var topCups = cupsAll[n - 1];
            foreach (double[] a in topCups)
            {
                double ax = a[0] - C, az = a[2] - C, la = Math.Sqrt(ax * ax + az * az);
                double ux = ax / la, uz = az / la;
                var pts = BezPts(C, C, ux, uz, new[] { rs + 0.8, yTop - 1.5 }, new[] { la * 0.4, yTop - 2.5 }, new[] { la * 0.8, a[1] + 3.0 }, new[] { la + cupR - 0.8, a[1] + 0.5 });
                Beads(pts);
            }
        }
        return top;
    }

    /// <summary>A crystal pendant hanging from row y + 1 at (x, z): a bead, a link and a long prism with a wider middle.</summary>
    void Prism(double x, int y, double z)
    {
        int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
        int ph = Math.Max(2, D / 14);
        Set(ix, y, iz, CRYSTAL2);
        for (int k = 1; k <= ph; k++) Set(ix, y - k, iz, CRYSTAL);
        if (ph >= 3)
        {
            int ym = y - 1 - ph / 2;
            Set(ix + 1, ym, iz, CRYSTAL2); Set(ix - 1, ym, iz, CRYSTAL2);
            Set(ix, ym, iz + 1, CRYSTAL2); Set(ix, ym, iz - 1, CRYSTAL2);
        }
    }

    // ================================================================== wheel and corona

    /// <summary>Wagon wheel: an outer and an inner iron ring, spokes and a hub, candles on the rim; chains to a ring above.</summary>
    int Wheel()
    {
        double R = D / 2.0;
        int fin = Math.Max(2, (int)Math.Round(D * 0.05));
        int yr = fin + 1;                                   // the rings' row
        var spots = Spots(arms, R, 0);
        double Ro = game ? GameRingR(spots) : R;
        Ring(Ro, YL(yr), METAL, TR);
        double Ri = Math.Max(TR + 3, Ro * 0.42);
        Ring(Ri, YL(yr), METAL, TR);
        int ns = arms % 3 == 0 && !game ? 3 : 4;
        double ph = game ? Math.PI / 4 : Math.PI / arms;    // spokes and chains between the lights
        for (int i = 0; i < ns; i++)
        {
            double a = ph + 2 * Math.PI * i / ns;
            Seg(C, YL(yr), C, C + Ro * Math.Cos(a), YL(yr), C + Ro * Math.Sin(a), TR, METAL);
        }
        // the hub with a turned knob under it
        double hr = TR + 1.3;
        Rev(yr + BotOff - 1, yr + TopOff + 2, t => hr * (0.7 + 0.3 * Math.Sin(Math.PI * t)), METAL2, 0, 0, C, C);
        Rev(0, yr + BotOff - 1, t => 0.8 + hr * 0.6 * Math.Sin(Math.PI * Math.Min(1, 0.3 + t)), METAL, 0, 0, C, C);
        int cupY = yr + TopOff + 1;
        int lightTop = cupY;
        foreach (double[] s in spots)
        {
            if (game) BarTo(Ro, s, yr);
            lightTop = Math.Max(lightTop, Light(C + s[0], cupY, C + s[1]));
        }
        if (tiers >= 2 && !game)
            foreach (double[] s in Spots(Math.Max(3, arms / 2), Ri, Math.PI / Math.Max(3, arms / 2)))
                lightTop = Math.Max(lightTop, Light(C + s[0], cupY, C + s[1]));
        if (game)
        {
            // hung by its hub: chains from the rim would pass through the lanterns' blocks
            Rev(yr + TopOff + 2, lightTop, t => C == 0.5 ? 0.5 : 0.75, METAL, 0, 0, C, C);
            return lightTop;
        }
        // chains from the rim to a ring above the candles
        int yg = Math.Max(lightTop + 3, yr + (int)Math.Round(Ro * 0.7));
        double gr = Math.Max(1.5, TR + 1.0);
        Rev(yg, yg + 2, t => gr + 0.45, METAL, 0, 1.0, C, C, caps: 1);      // closed underneath: the hook rod stands on it
        for (int i = 0; i < ns; i++)
        {
            double a = ph + 2 * Math.PI * i / ns;
            SlantChain(C + (Ro - 0.3) * Math.Cos(a), YL(yr), C + (Ro - 0.3) * Math.Sin(a), C + gr * Math.Cos(a), yg + 0.5, C + gr * Math.Sin(a));
        }
        Rev(yg, yg + 3, t => C == 0.5 ? 0.5 : 0.75, METAL, 0, 0, C, C);       // the hook rod goes through the ring
        return yg + 3;
    }

    /// <summary>Game mode ring radius passing under the seats' plates.</summary>
    double GameRingR(List<double[]> spots)
    {
        double g = Math.Abs(spots[0][0]);
        return spots.Count > 4 && g <= 16 ? g * 1.15 : g;
    }

    /// <summary>Game mode: a bar from the ring at the seat's angle to the seat's middle (a seat off the ring).</summary>
    void BarTo(double Ro, double[] s, int yr)
    {
        double l = Math.Sqrt(s[0] * s[0] + s[1] * s[1]);
        Seg(C + s[0] / l * Ro, YL(yr), C + s[1] / l * Ro, C + s[0], YL(yr), C + s[1], TR, METAL);
    }

    /// <summary>
    /// Gothic corona: a broad iron hoop pierced with round openings between posts, a cresting of points on its
    /// top edge, candles on prickets along it, little knobs hanging under it; chains to a crown ring above.
    /// </summary>
    int Corona()
    {
        double R = D / 2.0;
        int bh = Math.Max(4, (int)Math.Round(D * 0.1));
        if (game) bh = Math.Min(bh, 8);                     // the turrets stay under the lanterns' blocks
        int yr = 5;
        var spots = Spots(arms, R, 0);
        double Ro = game ? GameRingR(spots) : R;
        double pw = Math.Max(5, bh + 1);
        int y0 = yr, y1 = yr + bh;
        Rev(y0, y1, t => Ro + 0.5, METAL, 0, 1.45, C, C, (x, y, z, dx, dz, d, RR) =>
        {
            if (y == y0 || y == y1 - 1) return METAL2;
            double u = (Math.Atan2(dz, dx) + Math.PI) * Ro;
            double lu = ((u % pw) + pw) % pw - pw / 2;
            double lv = y - (y0 + y1 - 1) / 2.0;
            double hr = Math.Max(0.6, (bh - 2) / 2.0 - 0.1);
            return lu * lu + lv * lv < hr * hr ? (byte)0 : METAL;
        });
        // cresting: points along the top edge
        int nc = Math.Max(8, (int)Math.Round(2 * Math.PI * Ro / (pw / 2)));
        // (points are taken at the middle of the band's thickness, so each stands right on top of it)
        double Rm = Ro - 0.22;
        for (int i = 0; i < nc; i++)
        {
            double a = 2 * Math.PI * (i + 0.5) / nc;
            int x = (int)Math.Floor(C + Rm * Math.Cos(a)), z = (int)Math.Floor(C + Rm * Math.Sin(a));
            Set(x, y1, z, METAL);
            if ((i & 1) == 0) Set(x, y1 + 1, z, METAL3);
        }
        // little towers through the hoop between the candles (the Romanesque "Heavenly Jerusalem" coronas), each with a
        // pointed roof on top and a pendant knob under it
        for (int i = 0; i < arms; i++)
        {
            double a = 2 * Math.PI * (i + 0.5) / arms;
            double tx = Math.Floor(C + Rm * Math.Cos(a)) + 0.5, tz = Math.Floor(C + Rm * Math.Sin(a)) + 0.5;
            Rev(y0 - 1, y1 + 2, t => 1.45, METAL2, 1, 0, tx, tz,
                (x, y, z, dx, dz, d, RR) => y == y1 && (Math.Abs(dx) < 0.1 || Math.Abs(dz) < 0.1) && d > 0.5 ? (byte)0 : METAL2);   // windows
            Rev(y1 + 2, y1 + 3, t => 1.0, METAL, 0, 0, tx, tz);
            Set((int)Math.Floor(tx), y1 + 3, (int)Math.Floor(tz), METAL3);
            Rev(y0 - 3, y0 - 1, t => 0.5, METAL, 0, 0, tx, tz);
            Rev(y0 - 4, y0 - 3, t => 1.0, METAL3, 0, 0, tx, tz);
        }
        int lightTop = y1;
        foreach (double[] s in spots)
        {
            if (game) BarTo(Ro, s, y1 - 1);
            lightTop = Math.Max(lightTop, Light(C + s[0], y1, C + s[1], METAL, true));
        }
        if (game)
        {
            // hung by spokes and a central rod: chains from the hoop would pass through the lanterns' blocks
            for (int i = 0; i < 4; i++)
            {
                double a = Math.PI / 4 + i * Math.PI / 2;
                Seg(C, YL(y1 - 1), C, C + Ro * Math.Cos(a), YL(y1 - 1), C + Ro * Math.Sin(a), TR, METAL);
            }
            Rev(y1 - 2, lightTop, t => C == 0.5 ? 1.2 : 1.0, METAL, 0, 0, C, C);
            return lightTop;
        }
        int nch = arms % 3 == 0 ? 3 : 4;
        int yg = Math.Max(lightTop + 3, y1 + (int)Math.Round(Ro * 0.75));
        double gr = Math.Max(2.45, D * 0.06);
        // the crown: a small hoop with points
        Rev(yg, yg + 2, t => gr + 0.45, METAL, 0, 1.45, C, C);
        for (int i = 0; i < 8; i++)
        {
            double a = 2 * Math.PI * i / 8;
            Set((int)Math.Floor(C + (gr - 0.27) * Math.Cos(a)), yg + 2, (int)Math.Floor(C + (gr - 0.27) * Math.Sin(a)), METAL3);
        }
        for (int i = 0; i < nch; i++)
        {
            double a = Math.PI / arms + 2 * Math.PI * i / nch;
            SlantChain(C + Ro * Math.Cos(a), y1 - 0.5, C + Ro * Math.Sin(a), C + gr * Math.Cos(a), yg + 0.5, C + gr * Math.Sin(a));
        }
        // spokes of the crown to the hook
        Seg(C - gr, yg + 0.5, C, C + gr, yg + 0.5, C, 0.5, METAL);
        Seg(C, yg + 0.5, C - gr, C, yg + 0.5, C + gr, 0.5, METAL);
        Rev(yg, yg + 3, t => C == 0.5 ? 0.5 : 0.75, METAL, 0, 0, C, C);
        return yg + 3;
    }

    // ================================================================== Empire basket

    /// <summary>
    /// Empire basket: a crown ring near the top, a tent of bead strands down to the main ring with the candles,
    /// a basket of strands under it gathering to a small ring and a big drop; bulbs on a rod inside.
    /// </summary>
    int Empire()
    {
        double R = D / 2.0;
        int hb = Math.Max(5, (int)Math.Round(R * 0.95));    // basket depth
        int ht = Math.Max(5, (int)Math.Round(R * 0.85));    // tent height
        int dropH = Math.Max(3, (int)Math.Round(D * 0.1));
        int yb = dropH;                                     // bottom ring
        int yr = yb + hb;                                   // main ring
        int yc = yr + 2 + ht;                               // crown ring
        double Rc = Math.Max(2.45, R * 0.35), Rb = Math.Max(1.45, R * 0.1);
        // big drop under the basket
        Rev(0, dropH, t => 0.5 + Rb * Math.Pow(t, 0.8), CRYSTAL2, 0, 0, C, C);
        Rev(yb, yb + 1, t => Rb + 0.5, METAL, 0, 0, C, C);
        // main ring: a band two rows high
        Rev(yr, yr + 2, t => R + 0.45, METAL, 0, 1.45, C, C, (x, y, z, dx, dz, d, RR) => y == yr ? METAL2 : METAL);
        // crown ring
        Rev(yc, yc + 1, t => Rc + 0.45, METAL, 0, 1.45, C, C);
        int ns = Math.Max(12, arms * 3);
        for (int i = 0; i < ns; i++)
        {
            double a = 2 * Math.PI * (i + 0.5) / ns, ux = Math.Cos(a), uz = Math.Sin(a);
            // tent: from the crown out and down to the ring, hanging a little slack
            Beads(BezPts(C, C, ux, uz, new[] { Rc - 0.3, yc + 0.5 }, new[] { Rc + (R - Rc) * 0.45, yc - ht * 0.55 }, new[] { R - 0.6, yr + ht * 0.25 }, new[] { R - 0.2, yr + 1.5 }));
            // basket: from the ring down and in to the small bottom ring
            Beads(BezPts(C, C, ux, uz, new[] { R - 0.2, yr + 0.5 }, new[] { R * 1.02, yr - hb * 0.6 }, new[] { Rb + (R - Rb) * 0.35, yb + 0.5 }, new[] { Rb - 0.2, yb + 0.5 }));
        }
        // a rod down the middle with the bulbs, spokes to the crown ring
        Rev(yb, yc + 1, t => C == 0.5 ? 0.5 : 0.75, METAL, 0, 0, C, C);
        Seg(C - Rc, yc + 0.5, C, C + Rc, yc + 0.5, C, 0.5, METAL);
        Seg(C, yc + 0.5, C - Rc, C, yc + 0.5, C + Rc, 0.5, METAL);
        Ball(C, yr - hb * 0.35, C, Math.Max(1.5, R * 0.18), LIGHT);
        // candles on short brackets out of the main ring, clear of the strands
        double cupR = (candleW == 1 ? 0.5 : candleW / 2.0) + 1.6;
        double Rl = R + cupR + 0.5;
        foreach (double[] s in Spots(arms, Rl, 0))
        {
            double ux = s[0] / Rl, uz = s[1] / Rl;
            Seg(C + ux * (R - 0.5), YL(yr + 1), C + uz * (R - 0.5), C + s[0], YL(yr + 1), C + s[1], TR, METAL);
            Light(C + s[0], yr + 1 + TopOff + 1, C + s[1]);
        }
        Rev(yc + 1, yc + 3, t => C == 0.5 ? 0.5 : 0.75, METAL, 0, 0, C, C);
        return yc + 3;
    }

    // ================================================================== Sputnik, rings, bowl

    /// <summary>Sputnik: a ball with rods radiating every way, a bulb on a socket at the end of each.</summary>
    int Sputnik()
    {
        double R = D / 2.0;
        double rS = Math.Max(2.5, D * 0.07), br = Math.Max(1.2, D * 0.035);
        double yS = R + br + 1;
        Ball(C, yS, C, rS, METAL);
        double golden = Math.PI * (3 - Math.Sqrt(5));
        for (int i = 0; i < arms; i++)
        {
            double y = 1 - 2 * (i + 0.5) / arms, r = Math.Sqrt(Math.Max(0, 1 - y * y));
            double phi = i * golden;
            double dx = r * Math.Cos(phi), dz = r * Math.Sin(phi);
            if (y > 0.92) continue;                         // the down rod is there
            double L = R - br;
            Seg(C + dx * (rS - 0.5), yS + y * (rS - 0.5), C + dz * (rS - 0.5), C + dx * L, yS + y * L, C + dz * L, TR, METAL);
            Ball(C + dx * L, yS + y * L, C + dz * L, Math.Max(0.9, br * 0.6), METAL3);   // socket
            Ball(C + dx * (L + br * 0.8), yS + y * (L + br * 0.8), C + dz * (L + br * 0.8), br, LIGHT);
        }
        return (int)Math.Floor(yS + rS);
    }

    /// <summary>LED rings: tiers of flat rings, the largest on top, a light strip on the underside, each on three wires to the rose.</summary>
    int Rings()
    {
        double R = D / 2.0;
        int rw = Math.Max(2, (int)Math.Round(D * 0.035)), rh = Math.Max(2, (int)Math.Round(D * 0.03));
        int gap = Math.Max(3, (int)Math.Round(D * 0.12));
        int n = tiers;
        var ys = new int[n];
        var rads = new double[n];
        for (int i = 0; i < n; i++)
        {
            int k = n - 1 - i;                              // ring 0 is the largest, at the top
            ys[i] = k * gap;
            rads[i] = R * (1 - 0.27 * i);
        }
        int yTopRing = ys[0] + rh;
        int yH = yTopRing + Math.Max(4, drop);
        // a wide flat canopy: the wires drop almost straight, not into a cone
        double cr = Math.Max(2.45, R * 0.4);
        Rev(yH, yH + 1, t => cr, METAL, 0, 0, C, C);
        Rev(yH + 1, yH + 2, t => cr + 0.5, METAL2, 0, 0, C, C);
        for (int i = 0; i < n; i++)
        {
            double Ri = rads[i];
            int y0 = ys[i];
            Rev(y0, y0 + rh, t => Ri + rw / 2.0, METAL, 0, rw, C, C, (x, y, z, dx, dz, d, RR) => y == y0 ? LIGHT : METAL);
            double re = Math.Max(0.6, Math.Min(cr - 1.0, Ri * 0.6 - 0.5 * i));    // where the wire meets the canopy
            for (int j = 0; j < 3; j++)
            {
                double a = Math.PI / 2 + i * 0.7 + j * 2 * Math.PI / 3;
                Seg(C + Ri * Math.Cos(a), y0 + rh - 0.5, C + Ri * Math.Sin(a), C + re * Math.Cos(a), yH + 0.5, C + re * Math.Sin(a), 0.5, CABLE);
            }
        }
        return -1;
    }

    /// <summary>Alabaster bowl: a shallow translucent dish with a metal rim and a knob under it, on three chains; bulbs inside on a rod.</summary>
    int Bowl()
    {
        double R = D / 2.0;
        int kh = 2;
        int hb = Math.Max(4, (int)Math.Round(R * 0.55));
        int y0 = kh;
        Rev(0, kh, t => 0.8 + 0.8 * t, METAL, 0, 0, C, C);                  // the knob
        Rev(y0, y0 + hb, t => (R - 0.3) * Math.Sqrt(Math.Max(0.04, 1 - (1 - t) * (1 - t))) + 0.3, ALAB, 0, 1.45, C, C,
            (x, y, z, dx, dz, d, RR) => Hash(x / 2, y, z / 2) % 5 == 0 || Math.Abs(Math.Sin(Math.Atan2(dz, dx) * 3 + y * 0.6)) < 0.08 ? ALAB2 : ALAB, 1);
        int rim = y0 + hb;
        Rev(rim, rim + 2, t => R + 0.45, METAL, 0, 1.45, C, C, (x, y, z, dx, dz, d, RR) => y == rim ? METAL2 : METAL);
        int yg = rim + 2 + Math.Max(4, (int)Math.Round(R * 0.8));
        double gr = 1.5;
        Rev(yg, yg + 2, t => gr + 0.45, METAL, 0, 1.0, C, C, caps: 1);      // closed underneath: the hook rod stands on it
        for (int i = 0; i < 3; i++)
        {
            double a = Math.PI / 2 + 2 * Math.PI * i / 3;
            SlantChain(C + R * Math.Cos(a), rim + 1.5, C + R * Math.Sin(a), C + gr * Math.Cos(a), yg + 0.5, C + gr * Math.Sin(a));
        }
        // bulbs on a rod from the ring
        int yl = y0 + hb / 2;
        Rev(yl, yg, t => C == 0.5 ? 0.5 : 0.75, METAL, 0, 0, C, C);
        Ball(C, yl + 0.5, C, Math.Max(1.5, R * 0.16), LIGHT);
        Rev(yg, yg + 3, t => C == 0.5 ? 0.5 : 0.75, METAL, 0, 0, C, C);       // the hook rod goes through the ring
        return yg + 3;
    }

    // ================================================================== lanterns, strips, cross

    /// <summary>
    /// A cascade of small lanterns from a ceiling plate: in a ring, a spiral cascade, two levels, random heights or a
    /// grid. In game mode the plate keeps hanging seats for the game's small lanterns, one block each.
    /// </summary>
    int Lanterns()
    {
        double R = D / 2.0;
        int lw = Odd(Math.Max(5, D * 0.13));
        int lh = lw + 5;                                    // a small lantern's height with its ring
        int lay = layout == 0 ? 2 : layout;                 // Auto: spiral cascade
        int n = Math.Max(1, arms);
        var pos = new List<double[]>();                     // x, z offsets and a step down (in steps of stepV voxels, or blocks in game mode)
        int L0 = Math.Max(3, (int)Math.Round(D * 0.12)) + (dropSet ? drop : 0);
        int stepV = 1;
        if (lay == 5)
        {
            int cols = n, rows = Math.Max(1, tiers);
            double sp = game ? 16 : spacing > 0 ? spacing : lw * 2 + 3;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    double u = c - (cols - 1) / 2.0, v = r - (rows - 1) / 2.0;
                    if (game) { u = Math.Floor(u + 0.5); v = Math.Floor(v + 0.5); }     // whole blocks from the middle one
                    pos.Add(new[] { u * sp, v * sp, 0 });
                }
        }
        else
        {
            bool centre = n >= 6;
            int ring = centre ? n - 1 : n;
            List<double[]> sp = game ? GameRingSpots(ring) : Spots(ring, spacing > 0 ? spacing : R * 0.75, 0);
            stepV = lay == 2 ? Math.Max(3, (int)Math.Round(D * 0.1)) : lay == 3 ? Math.Max(3, (int)Math.Round(D * 0.3)) : 1;
            int range = game ? 3 : Math.Max(2, (int)Math.Round(D * 0.4));
            int maxS = 0;
            for (int i = 0; i < sp.Count; i++)
            {
                int s = lay == 2 ? i : lay == 3 ? i % 2 : lay == 4 ? Hash(i, 3, 7) % range : 0;
                maxS = Math.Max(maxS, s);
                pos.Add(new[] { sp[i][0], sp[i][1], s });
            }
            if (centre) pos.Add(new[] { 0.0, 0.0, lay == 2 ? maxS + 1 : game ? 1 : Math.Max(1, (int)Math.Round(D * 0.3 / stepV)) });
        }
        // heights: the ceiling plate above the lowest lantern
        int maxStep = 0;
        foreach (double[] q in pos) maxStep = Math.Max(maxStep, (int)q[2]);
        // game: the plate is the top two rows of block maxStep + 1 (+ the chain length in blocks); a lantern s steps down
        // hangs from the bottom row of block maxStep + 1 - s and takes the block under it, the lowest one is block 0
        int extra = game && dropSet ? drop / 16 : 0;
        int yP = game ? 16 * (maxStep + 2 + extra) - 2 : L0 + maxStep * stepV + lh;   // the plate's bottom row
        // the ceiling rail the cords hang from: a ring (a square in game mode) with spokes and a rose, or bars for the grid
        int cw = C == 0.5 ? 1 : 2;                      // cord width (game: keeps the 2x2 middle of the block)
        if (!game) cw = 1;
        if (lay == 5)
        {
            double mx = 0;
            var zs = new SortedSet<int>();
            foreach (double[] q in pos) { mx = Math.Max(mx, Math.Abs(q[0])); zs.Add(Lo(Cen(C + q[1], cw), cw)); }
            int xa = Lo(Cen(C - mx, cw), cw) - 1, xb = Lo(Cen(C + mx, cw), cw) + cw + 1;
            foreach (int z in zs) Box(xa, yP, z, xb, yP + 2, z + cw, METAL);                     // a bar along each row
            int za = zs.Min, zb = zs.Max + cw;
            Box(xa, yP + 1, za, xa + cw, yP + 2, zb, METAL);                                    // and two across them
            Box(xb - cw, yP + 1, za, xb, yP + 2, zb, METAL);
            Box(xa - 1, yP + 1, za - 1, xa + cw + 1, yP + 2, za + cw + 1, METAL2);              // ceiling cups at the corners
            Box(xb - cw - 1, yP + 1, zb - cw - 1, xb + 1, yP + 2, zb + 1, METAL2);
        }
        else
        {
            double pr = 0;
            foreach (double[] q in pos)
                pr = Math.Max(pr, game ? Math.Max(Math.Abs(q[0]), Math.Abs(q[1])) : Math.Sqrt(q[0] * q[0] + q[1] * q[1]));
            if (pr > 0)
            {
                if (game)
                {
                    // a square rail through the block middles for every ring of blocks that has lanterns
                    var rings = new SortedSet<int>();
                    foreach (double[] q in pos) { int k = (int)Math.Round(Math.Max(Math.Abs(q[0]), Math.Abs(q[1]))); if (k > 0) rings.Add(k); }
                    foreach (int k in rings) Rev(yP, yP + 2, t => k + cw / 2.0, METAL, 1, cw, C, C);
                }
                else Rev(yP, yP + 2, t => pr + 1.0, METAL, 0, 2.0, C, C, (x, y, z, dx, dz, d, RR) => y == yP ? METAL2 : METAL);
                int nsp = game ? 4 : Math.Max(3, Math.Min(6, pos.Count / 2));
                for (int i = 0; i < nsp; i++)
                {
                    double a = (game ? Math.PI / 4 : Math.PI / Math.Max(1, pos.Count)) + 2 * Math.PI * i / nsp;
                    double rr = game ? pr * Math.Sqrt(2) : pr;
                    Seg(C, yP + 1.5, C, C + rr * Math.Cos(a), yP + 1.5, C + rr * Math.Sin(a), cw == 1 ? 0.5 : 0.9, METAL);
                }
            }
            Rev(yP, yP + 2, t => Math.Max(2.45, D * 0.06) - 1.0 + t, METAL2, 0, 0, C, C);    // the middle rose
        }
        foreach (double[] q in pos)
        {
            double x = C + q[0], z = C + q[1];
            if (game)
            {
                int ay = 16 * (maxStep + 1 - (int)q[2]);
                Rev(ay + 1, yP, t => cw == 1 ? 0.5 : 0.75, CABLE, 0, 0, Cen(x, cw), Cen(z, cw));
                GameSeat(x, ay, z, HANG);
                continue;
            }
            int yl = yP - L0 - (int)q[2] * stepV;          // the lantern's top: its hook is the row under it
            double cx = Cen(x, 1), cz = Cen(z, 1);
            Rev(yl, yP, t => 0.5, CABLE, 0, 0, cx, cz);     // its cord
            SmallLantern(cx, yl, cz, lw);
        }
        return -1;
    }

    /// <summary>Game mode positions round the middle block: 4 or 8 neighbours, more on the next ring.</summary>
    static List<double[]> GameRingSpots(int n)
    {
        var all = new List<double[]>
        {
            new[] { 16.0, 0 }, new[] { 16.0, 16 }, new[] { 0.0, 16 }, new[] { -16.0, 16 }, new[] { -16.0, 0 }, new[] { -16.0, -16 }, new[] { 0.0, -16 }, new[] { 16.0, -16 },
            new[] { 32.0, 0 }, new[] { 32.0, 32 }, new[] { 0.0, 32 }, new[] { -32.0, 32 }, new[] { -32.0, 0 }, new[] { -32.0, -32 }, new[] { 0.0, -32 }, new[] { 32.0, -32 },
        };
        if (n <= 4) return new List<double[]> { all[0], all[2], all[4], all[6] };
        return all.GetRange(0, Math.Min(n, all.Count));
    }

    /// <summary>
    /// A small hanging lantern (lw + 5 rows) whose ring is row yTop - 1 at (cx, cz): a stepped cap with eaves, a glazed
    /// body with corner posts and a middle bar, a base and a finial.
    /// </summary>
    void SmallLantern(double cx, int yTop, double cz, int lw)
    {
        int h = lw / 2;
        int x0 = (int)Math.Floor(cx), z0 = (int)Math.Floor(cz);
        int y = yTop - 1;
        Set(x0, y, z0, METAL); y--;                                  // ring
        Rev(y, y + 1, t => 1.0, METAL, 1, 0, cx, cz); y--;           // cap top
        Rev(y, y + 1, t => h + 0.45, METAL, 1, 0, cx, cz,            // the eaves, darker at the rim
            (x, yy, z, dx, dz, d, RR) => d > RR - 1 ? METAL2 : METAL); y--;
        int bh = lw;
        for (int k = 0; k < bh; k++, y--)
            for (int dx = -h + 1; dx <= h - 1; dx++)
                for (int dz = -h + 1; dz <= h - 1; dz++)
                {
                    bool post = Math.Abs(dx) == h - 1 && Math.Abs(dz) == h - 1;
                    bool edge = Math.Abs(dx) == h - 1 || Math.Abs(dz) == h - 1;
                    bool bar = edge && h >= 3 && (dx == 0 || dz == 0);           // a glazing bar down the middle of each face
                    Set(x0 + dx, y, z0 + dz, post || bar ? METAL : edge ? PANE : LIGHT);
                }
        Rev(y, y + 1, t => h - 0.55, METAL, 1, 0, cx, cz); y--;      // base
        Set(x0, y, z0, METAL3);                                      // finial
    }

    /// <summary>
    /// Ceiling strips: long narrow fittings with an opal diffuser in rows, or (Grid) troffers with a louvre in a
    /// grid. Surface mounted; with a chain length they hang on two wires each.
    /// </summary>
    int Strips()
    {
        bool troffer = layout == 5;
        int L = D;
        int sw = troffer ? Math.Max(8, Odd(L / 2.0)) : Math.Max(4, (int)Math.Round(L * 0.1));
        int cols = troffer ? Math.Max(1, arms) : 1;
        int rows = troffer ? Math.Max(1, tiers) : Math.Max(1, arms);
        int sp = spacing > 0 ? spacing : (troffer ? sw + Math.Max(4, sw / 2) : sw * 3);
        int spL = troffer ? (spacing > 0 ? spacing : L + Math.Max(4, sw / 2)) : 0;
        int hang = dropSet ? drop : 0;
        int bodyH = troffer ? 3 : 3;
        int yTop = bodyH + hang;                     // model top row + 1
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int x0 = (int)Math.Round((c - (cols - 1) / 2.0) * spL) - L / 2;
                int z0 = (int)Math.Round((r - (rows - 1) / 2.0) * sp) - sw / 2;
                int x1 = x0 + L, z1 = z0 + sw;
                // housing
                Box(x0, 1, z0, x1, bodyH, z1, HOUSE);
                for (int x = x0; x < x1; x++)
                    for (int z = z0; z < z1; z++)
                    {
                        bool end = x == x0 || x == x1 - 1, side = z == z0 || z == z1 - 1;
                        byte cc;
                        if (troffer)
                        {
                            // parabolic louvre: cross blades every 3, a spine along the middle
                            bool blade = (x - x0) % 3 == 0 || Math.Abs(z - (z0 + z1 - 1) / 2.0) < 0.6;
                            cc = end || side ? HOUSE : blade ? LOUVRE : LIGHT;
                        }
                        else
                        {
                            // an opal diffuser wrapping round the bottom: lit sides one row up, a rounded lower edge
                            cc = end ? (side ? (byte)0 : HOUSE) : side ? (byte)0 : LIGHT;
                            if (side && !end) Set(x, 1, z, LIGHT);
                        }
                        Set(x, 0, z, cc);
                    }
                if (hang > 0)
                {
                    foreach (int xw in new[] { x0 + L / 6, x1 - 1 - L / 6 })
                    {
                        int zw = (z0 + z1) / 2;
                        for (int y = bodyH; y < yTop; y++) Set(xw, y, zw, CABLE);
                        Rev(yTop - 1, yTop, t => 1.45, HOUSE, 0, 0, xw + 0.5, zw + 0.5);   // ceiling cup
                    }
                }
            }
        return -1;
    }

    /// <summary>
    /// Rustic cross: two crossed wooden beams with a turned hub, iron straps, candles standing on the beams;
    /// four chains from the beam ends to a ring above.
    /// </summary>
    int Cross()
    {
        double R = D / 2.0;
        int bw = C == 0.5 ? Odd(Math.Max(3, D * 0.07)) : Math.Max(2, 2 * (int)Math.Round(D * 0.035));
        int hl = game ? Math.Max(16, (int)Math.Round(R / 16) * 16) + bw / 2 + 2 : (int)Math.Round(R);
        int hubB = Math.Max(3, (int)Math.Round(D * 0.08));
        int yr = hubB + 1;
        int lo = Lo(C, bw);
        // beams
        Box(lo - hl, yr, lo, lo + bw + hl, yr + bw, lo + bw, WOOD);
        Box(lo, yr, lo - hl, lo + bw, yr + bw, lo + bw + hl, WOOD);
        // darker end grain and iron straps near the ends
        foreach (int s in new[] { -1, 1 })
        {
            int e = s > 0 ? lo + bw + hl - 1 : lo - hl;
            Box(e, yr, lo, e + 1, yr + bw, lo + bw, WOOD2);
            Box(lo, yr, e, lo + bw, yr + bw, e + 1, WOOD2);
            int st = s > 0 ? e - 3 : e + 3;
            Box(st, yr - 1, lo - 1, st + 1, yr + bw + 1, lo + bw + 1, METAL);
            Box(lo - 1, yr - 1, st, lo + bw + 1, yr + bw + 1, st + 1, METAL);
        }
        // turned hub through the crossing, a finial under it
        double hr = bw * 0.75 + 0.6;
        Rev(yr - hubB, yr + bw + hubB, t => hr * (0.55 + 0.45 * Math.Sin(Math.PI * t)), WOOD2, 0, 0, C, C);
        Rev(0, yr - hubB, t => 0.8 + hr * 0.5 * t, WOOD, 0, 0, C, C);
        // candles on the beams
        int per = game ? Math.Max(1, (hl - bw / 2 - 2) / 16) : Math.Max(1, (int)Math.Round(arms / 4.0));
        if (game && arms <= 4) per = 1;
        int lightTop = yr + bw;
        for (int d = 0; d < 4; d++)
        {
            int dx = d == 0 ? 1 : d == 2 ? -1 : 0, dz = d == 1 ? 1 : d == 3 ? -1 : 0;
            for (int j = 1; j <= per; j++)
            {
                double s = game ? (game && arms <= 4 ? 16 * Math.Max(1, (hl - bw / 2 - 2) / 16) : 16 * j) : (hl - 3) * (per == 1 ? 0.92 : 0.45 + 0.5 * (j - 1) / (per - 1));
                lightTop = Math.Max(lightTop, Light(C + dx * s, yr + bw, C + dz * s));
            }
        }
        if (game)
        {
            Rev(yr + bw, lightTop, t => C == 0.5 ? 1.2 : 1.0, WOOD2, 0, 0, C, C);
            return lightTop;
        }
        int yg = Math.Max(lightTop + 3, yr + bw + (int)Math.Round(R * 0.7));
        double gr = Math.Max(1.5, TR + 1.0);
        Rev(yg, yg + 2, t => gr + 0.45, METAL, 0, 1.0, C, C, caps: 1);      // closed underneath: the hook rod stands on it
        for (int d = 0; d < 4; d++)
        {
            double a = d * Math.PI / 2;
            double ex = hl - 1.5;
            SlantChain(C + ex * Math.Cos(a), yr + bw - 0.5, C + ex * Math.Sin(a), C + gr * Math.Cos(a), yg + 0.5, C + gr * Math.Sin(a));
        }
        Rev(yg, yg + 3, t => C == 0.5 ? 0.5 : 0.75, METAL, 0, 0, C, C);       // the hook rod goes through the ring
        return yg + 3;
    }

    // ================================================================== palette

    void SetPalette(string metal, string crystal, string glow)
    {
        if (metal == "Auto") metal = AutoMetal[type];
        int[] m, m2, m3;
        switch (metal)
        {
            case "Gold": m = new[] { 212, 172, 72 }; m2 = new[] { 150, 114, 40 }; m3 = new[] { 244, 214, 130 }; break;
            case "Iron": m = new[] { 46, 46, 48 }; m2 = new[] { 28, 28, 30 }; m3 = new[] { 88, 88, 92 }; break;
            case "Bronze": m = new[] { 116, 86, 54 }; m2 = new[] { 78, 56, 36 }; m3 = new[] { 160, 124, 82 }; break;
            case "Silver": m = new[] { 186, 190, 194 }; m2 = new[] { 128, 132, 136 }; m3 = new[] { 230, 232, 236 }; break;
            case "Copper": m = new[] { 178, 104, 66 }; m2 = new[] { 122, 66, 40 }; m3 = new[] { 220, 150, 110 }; break;
            case "White": m = new[] { 232, 230, 224 }; m2 = new[] { 190, 188, 182 }; m3 = new[] { 250, 250, 246 }; break;
            default: m = new[] { 180, 140, 64 }; m2 = new[] { 124, 92, 40 }; m3 = new[] { 226, 192, 112 }; break;
        }
        P(METAL, m); P(METAL2, m2); P(METAL3, m3);
        int[] c1, c2;
        switch (crystal)
        {
            case "Amber": c1 = new[] { 232, 180, 90 }; c2 = new[] { 196, 132, 50 }; break;
            case "Smoky": c1 = new[] { 150, 150, 156 }; c2 = new[] { 106, 106, 114 }; break;
            case "Blue": c1 = new[] { 150, 196, 236 }; c2 = new[] { 96, 150, 206 }; break;
            case "Rose": c1 = new[] { 236, 180, 196 }; c2 = new[] { 204, 130, 156 }; break;
            default: c1 = new[] { 214, 232, 238 }; c2 = new[] { 168, 204, 220 }; break;
        }
        P(CRYSTAL, c1); P(CRYSTAL2, c2);
        if (glow == "Auto") glow = type == RINGS || type == STRIPS ? "White" : "Warm";
        lit = glow != "Off";
        int[] g;
        switch (glow)
        {
            case "White": g = new[] { 246, 246, 236 }; break;
            case "Cool": g = new[] { 206, 228, 255 }; break;
            case "Off": g = new[] { 208, 206, 198 }; break;
            default: g = new[] { 255, 204, 110 }; break;
        }
        P(LIGHT, g);
        P(CANDLE, new[] { 238, 230, 210 });
        P(WICK, new[] { 48, 40, 34 });
        P(WOOD, new[] { 112, 80, 52 });
        P(WOOD2, new[] { 78, 54, 34 });
        P(ALAB, lit ? Mix(new[] { 236, 224, 198 }, g, 0.25) : new[] { 232, 222, 200 });
        P(ALAB2, lit ? Mix(new[] { 206, 188, 156 }, g, 0.2) : new[] { 200, 186, 160 });
        P(HOUSE, new[] { 236, 236, 232 });
        P(CABLE, new[] { 40, 40, 42 });
        P(PANE, lit ? Mix(g, new[] { 226, 232, 228 }, 0.5) : new[] { 170, 186, 190 });
        P(LOUVRE, new[] { 196, 198, 202 });
    }

    void P(byte slot, int[] c) => sh.Palette[slot] = new byte[] { (byte)Clamp255(c[0]), (byte)Clamp255(c[1]), (byte)Clamp255(c[2]), 255 };
    static int Clamp255(int v) => v < 0 ? 0 : v > 255 ? 255 : v;
    static int[] Mix(int[] a, int[] b, double f) => new[] { Clamp255((int)(a[0] * (1 - f) + b[0] * f)), Clamp255((int)(a[1] * (1 - f) + b[1] * f)), Clamp255((int)(a[2] * (1 - f) + b[2] * f)) };
}
