using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Lamps and lanterns: table, floor, arc, desk lamps, light columns, candelabra, chandeliers, pendants,
// ceiling lights, Japanese andon and stone lanterns (kasuga and snow-viewing), street lamps, wall and box
// lanterns, round paper lanterns. The light itself (bulbs, flames, glowing panels) has its own color, so
// a glowing block can be assigned to it.
//
// Coordinate system: X / Z = plan, Y = up; the lamp stands around the vertical axis through x = 0, z = 0
// (between voxels, so even widths stay symmetric). Ceiling lamps hang from their top.
//
// Palette: 1 base / body, 2 metal / pole, 3 shade / glass, 4 light, 5 wood frame, 6 paper, 7 stone,
//          8 trim, 9 candle wax, 10 chain / cord, 11 roof / cap
public class LampGenerator : IShapeGenerator
{
    public string Name => "Lamp";
    public string DisplayName => Lang.L("Lamp / lantern", "Лампа / фонарь");
    public string Description => Lang.L(
        "Lamps and lanterns: table, floor, arc, desk, light column, candelabra, chandelier, pendant, ceiling light, andon, stone and snow lanterns, street lamp, wall, box and paper lanterns. The light has its own color for a glowing block.",
        "Лампы и фонари: настольная, напольная, дуговая, офисная, световая колонна, канделябр, люстра, подвес, потолочная, андон, каменный и снежный фонарь, уличный, настенный, кубический и бумажный фонарь. Свет отдельным цветом под светящийся блок.");

    private static readonly string[] Types = { "Table lamp", "Floor lamp", "Arc floor lamp", "Light column", "Desk lamp", "Candelabra", "Chandelier", "Pendant", "Ceiling light",
        "Andon", "Stone lantern", "Snow lantern", "Street lamp", "Wall lantern", "Box lantern", "Paper lantern" };
    private static readonly string[] TypesRu = { "Настольная лампа", "Торшер", "Дуговой торшер", "Световая колонна", "Офисная лампа", "Канделябр", "Люстра", "Подвесной светильник", "Потолочный светильник",
        "Андон (бумажный фонарь)", "Каменный фонарь (касуга)", "Снежный фонарь (юкими)", "Уличный фонарь", "Настенный фонарь", "Фонарь-куб", "Бумажный шар (тётин)" };
    private static readonly string[] Shades = { "Drum", "Empire", "Square", "Dome", "Globe", "Bell", "Flower", "Cross" };
    private static readonly string[] ShadesRu = { "Цилиндр", "Конус (ампир)", "Квадратный", "Купол", "Шар", "Колокол", "Цветок (потолок)", "Крест (потолок)" };
    private static readonly string[] Bases = { "Vase", "Column", "Ginger jar", "Cube" };
    private static readonly string[] BasesRu = { "Ваза", "Колонна", "Кувшин", "Куб" };
    private static readonly string[] Bodies = { "Brass", "Black iron", "White", "Bronze", "Dark wood", "Red wood", "Stone", "Blue ceramic" };
    private static readonly string[] BodiesRu = { "Латунь", "Чёрный металл", "Белый", "Бронза", "Тёмное дерево", "Красное дерево", "Камень", "Синяя керамика" };
    private static readonly string[] ShadeCols = { "Linen", "White", "Amber", "Green glass", "Red", "Black" };
    private static readonly string[] ShadeColsRu = { "Лён", "Белый", "Янтарный", "Зелёное стекло", "Красный", "Чёрный" };
    private static readonly string[] Glows = { "Warm", "White", "Orange", "Blue" };
    private static readonly string[] GlowsRu = { "Тёплый", "Белый", "Оранжевый", "Голубой" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "type", Label = Lang.L("Type", "Тип"), Default = "Table lamp",
                             Type = ParameterType.Dropdown, DropdownValues = Types, DropdownLabels = Lang.L(Types, TypesRu) },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (0 = auto)", "Высота (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "width", Label = Lang.L("Width (0 = auto)", "Ширина (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "lights", Label = Lang.L("Lights / arms (0 = auto)", "Ламп / рожков (0 = авто)"), Default = 0, Min = 0, Max = 24 },
        new ShapeParameter { Id = "shade", Label = Lang.L("Shade", "Абажур / плафон"), Default = "Empire",
                             Type = ParameterType.Dropdown, DropdownValues = Shades, DropdownLabels = Lang.L(Shades, ShadesRu) },
        new ShapeParameter { Id = "base", Label = Lang.L("Table lamp base", "Основание настольной"), Default = "Vase",
                             Type = ParameterType.Dropdown, DropdownValues = Bases, DropdownLabels = Lang.L(Bases, BasesRu) },
        new ShapeParameter { Id = "body", Label = Lang.L("Body color", "Цвет корпуса"), Default = "Brass",
                             Type = ParameterType.Dropdown, DropdownValues = Bodies, DropdownLabels = Lang.L(Bodies, BodiesRu) },
        new ShapeParameter { Id = "shadeColor", Label = Lang.L("Shade color", "Цвет абажура"), Default = "Linen",
                             Type = ParameterType.Dropdown, DropdownValues = ShadeCols, DropdownLabels = Lang.L(ShadeCols, ShadeColsRu) },
        new ShapeParameter { Id = "glow", Label = Lang.L("Light color", "Цвет света"), Default = "Warm",
                             Type = ParameterType.Dropdown, DropdownValues = Glows, DropdownLabels = Lang.L(Glows, GlowsRu) },
        new ShapeParameter { Id = "grid", Label = Lang.L("Lattice on panels", "Решётка на панелях"), Default = true, Type = ParameterType.Checkbox },
    };

    private const byte BODY = 1, METAL = 2, SHADE = 3, GLOW = 4, WOOD = 5, PAPER = 6, STONE = 7, TRIM = 8, WAX = 9, CORD = 10, ROOF = 11;

    private GeneratedShape shape;
    private int shadeKind;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int type = Math.Max(0, Array.IndexOf(Types, p.GetString("type", "Table lamp")));
        shadeKind = Math.Max(0, Array.IndexOf(Shades, p.GetString("shade", "Empire")));
        int baseKind = Math.Max(0, Array.IndexOf(Bases, p.GetString("base", "Vase")));
        bool grid = p.GetBool("grid", true);
        int[] dw = { 10, 14, 30, 10, 10, 14, 24, 10, 24, 12, 16, 24, 12, 8, 8, 10 };
        int[] dh = { 16, 44, 44, 44, 16, 30, 20, 26, 6, 24, 32, 22, 64, 14, 12, 16 };
        int[] dl = { 1, 1, 1, 1, 1, 3, 6, 1, 5, 1, 1, 1, 1, 1, 1, 1 };
        int W = p.GetInt("width", 0); if (W <= 0) W = dw[type];
        int H = p.GetInt("height", 0); if (H <= 0) H = dh[type];
        int n = p.GetInt("lights", 0); if (n <= 0) n = dl[type];
        W = GeneratorTools.Clamp(W, 4, 16384); H = GeneratorTools.Clamp(H, 4, 16384); n = GeneratorTools.Clamp(n, 1, 24);
        GeneratorTools.CheckVoxelBudget((long)W * W * H / 2 + 1000);

        shape = GeneratedShape.Sparse();
        SetPalette(p.GetString("body", "Brass"), p.GetString("shadeColor", "Linen"), p.GetString("glow", "Warm"), type);

        switch (type)
        {
            case 0: TableLamp(W, H, baseKind); break;
            case 1: FloorLamp(W, H); break;
            case 2: ArcLamp(W, H); break;
            case 3: LightColumn(W, H); break;
            case 4: DeskLamp(W, H); break;
            case 5: Candelabra(W, H, n); break;
            case 6: Chandelier(W, H, n); break;
            case 7: Pendant(W, H); break;
            case 8: CeilingLight(W, H, n); break;
            case 9: Andon(W, H, grid); break;
            case 10: StoneLantern(W, H); break;
            case 11: SnowLantern(W, H, n); break;
            case 12: StreetLamp(W, H, n); break;
            case 13: WallLantern(W, H, grid); break;
            case 14: BoxLantern(W, H, grid, 0); break;
            case 15: PaperLantern(W, H); break;
        }
        return shape;
    }

    // ------------------------------------------------------------------ primitives

    private void Set(int x, int y, int z, byte c) { if (y >= -32768) shape.Set(x, y, z, c); }
    private void Box(int x0, int y0, int z0, int x1, int y1, int z1, byte c) { if (x1 > x0 && y1 > y0 && z1 > z0) shape.FillBox(x0, y0, z0, x1, y1, z1, c); }
    /// <summary>Box centred on the axis: half sizes hx, hz.</summary>
    private void CBox(double hx, int y0, int y1, double hz, byte c) => Box((int)Math.Floor(-hx + 0.5), y0, (int)Math.Floor(-hz + 0.5), (int)Math.Ceiling(hx - 0.5), y1, (int)Math.Ceiling(hz - 0.5), c);

    /// <summary>Solid of revolution around the axis (or a square one): radius r(t), t = 0..1 over y0..y1. shell &gt; 0 makes it hollow.</summary>
    private void Lathe(int y0, int y1, Func<double, double> r, byte c, bool square = false, double shell = 0, double cx = 0, double cz = 0)
    {
        int span = Math.Max(1, y1 - y0);
        // a ring one voxel thick by distance leaks at the diagonals: round shells need 1.45
        if (shell > 0 && !square) shell = Math.Max(shell, 1.45);
        for (int y = y0; y < y1; y++)
        {
            double t = (y - y0 + 0.5) / span;
            double R = r(t);
            if (R <= 0) continue;
            // a hollow shell must also close the steps between rows of different radius
            double inner = R - shell;
            if (shell > 0)
            {
                if (y > y0) inner = Math.Min(inner, r((y - y0 - 0.5) / span) - 0.5);
                if (y < y1 - 1) inner = Math.Min(inner, r((y - y0 + 1.5) / span) - 0.5);
            }
            int b = (int)Math.Ceiling(R) + 1;
            for (int x = (int)Math.Floor(cx) - b; x <= (int)Math.Ceiling(cx) + b; x++)
                for (int z = (int)Math.Floor(cz) - b; z <= (int)Math.Ceiling(cz) + b; z++)
                {
                    double dx = x + 0.5 - cx, dz = z + 0.5 - cz;
                    double d = square ? Math.Max(Math.Abs(dx), Math.Abs(dz)) : Math.Sqrt(dx * dx + dz * dz);
                    if (d > R) continue;
                    if (shell > 0 && d <= inner) continue;
                    Set(x, y, z, c);
                }
        }
    }

    private void Line(double x0, double y0, double z0, double x1, double y1, double z1, byte c, int t = 1)
    {
        double len = Math.Max(Math.Abs(x1 - x0), Math.Max(Math.Abs(y1 - y0), Math.Abs(z1 - z0)));
        int n = Math.Max(1, (int)Math.Ceiling(len * 2));
        int px = int.MinValue, py = 0, pz = 0;
        for (int i = 0; i <= n; i++)
        {
            double f = i / (double)n;
            int x = (int)Math.Floor(x0 + (x1 - x0) * f), y = (int)Math.Floor(y0 + (y1 - y0) * f), z = (int)Math.Floor(z0 + (z1 - z0) * f);
            if (px != int.MinValue)
            {
                while (px != x || py != y || pz != z)
                {
                    if (px != x) px += Math.Sign(x - px); else if (py != y) py += Math.Sign(y - py); else pz += Math.Sign(z - pz);
                    Cube(px, py, pz, t, c);
                }
            }
            else Cube(x, y, z, t, c);
            px = x; py = y; pz = z;
        }
    }

    private void Cube(int x, int y, int z, int t, byte c) { for (int a = 0; a < t; a++) for (int b = 0; b < t; b++) for (int d = 0; d < t; d++) Set(x + a, y + b, z + d, c); }

    /// <summary>Shade from y0 to y1, radius rb at the bottom and rt at the top, by the chosen shade shape. Light inside near the bottom.</summary>
    private void Shade(int y0, int y1, double rb, double rt, bool lightInside = true)
    {
        int k = shadeKind;
        switch (k)
        {
            case 0: Lathe(y0, y1, t => rb, SHADE, false, 1); break;
            case 2: Lathe(y0, y1, t => rb + (rt - rb) * t, SHADE, true, 1); break;
            case 3: Lathe(y0, y1, t => rb * Math.Sqrt(Math.Max(0, 1 - t * t * 0.92)), SHADE, false, 1.2); break;
            case 4: Lathe(y0, y1, t => rb * Math.Sqrt(Math.Max(0, 1 - Math.Pow(2 * t - 1, 2))) + 0.3, SHADE, false, 1.2); break;
            case 5: Lathe(y0, y1, t => rb * (0.45 + 0.55 * Math.Pow(1 - t, 1.6)), SHADE, false, 1.2); break;
            default: Lathe(y0, y1, t => rb + (rt - rb) * t, SHADE, false, 1); break;
        }
        if (k == 4) { Lathe(y0, y0 + 1, t => Math.Max(1, rb * 0.35), GLOW); }
        if (lightInside) { int ly = y0 + Math.Max(1, (y1 - y0) / 3); CBox(1, ly, ly + 2, 1, GLOW); }
    }

    private void Flame(int x, int y, int z) { Set(x, y, z, GLOW); Set(x, y + 1, z, GLOW); }

    // ------------------------------------------------------------------ types

    private void TableLamp(int W, int H, int baseKind)
    {
        int bh = (int)Math.Round(H * 0.5), sh0 = (int)Math.Round(H * 0.5), sh1 = H;
        double R = W / 2.0;
        switch (baseKind)
        {
            case 0: Lathe(0, bh, t => R * (0.42 + 0.3 * Math.Sin(Math.PI * Math.Min(1, t * 1.15)) - 0.32 * Math.Max(0, t - 0.75) * 4 * 0.5) * 0.85, BODY); break;
            case 1: Lathe(0, 1, t => R * 0.55, TRIM); Lathe(1, bh, t => R * 0.28, BODY); break;
            case 2: Lathe(0, bh, t => R * (0.35 + 0.35 * Math.Sin(Math.PI * Math.Min(1, t * 1.05))), BODY); Lathe(bh - 1, bh, t => R * 0.25, TRIM); break;
            default: Lathe(0, bh, t => R * 0.45, BODY, true); break;
        }
        Lathe(0, 1, t => R * 0.5, TRIM);
        CBox(0.5, bh, sh0 + 2, 0.5, METAL);
        Shade(sh0, sh1, R, R * 0.6);
        CBox(0.5, sh1, sh1 + 1, 0.5, TRIM);   // finial
    }

    private void FloorLamp(int W, int H)
    {
        double R = W / 2.0;
        int shH = Math.Max(4, (int)Math.Round(H * 0.24));
        Lathe(0, 2, t => R * 0.6, BODY);
        Lathe(2, 3, t => R * 0.35, TRIM);
        CBox(1, 3, H - shH + 2, 1, METAL);
        for (int y = 3 + (H - shH) / 3; y < H - shH; y += (H - shH) / 3) Lathe(y, y + 1, t => 1.6, TRIM);
        Shade(H - shH, H, R, R * 0.65);
    }

    private void ArcLamp(int W, int H)
    {
        double R = W / 2.0;
        // heavy cube base at the left, arc over to the right, dome shade hanging there
        double bx = -R + 3;
        Box((int)bx - 3, 0, -3, (int)bx + 3, 4, 3, STONE);
        int top = H - 2;
        double hx = R - 4, hy = H * 0.62;
        double px = bx, py = 4;
        for (int i = 0; i <= 60; i++)
        {
            double a = Math.PI * i / 60.0;
            // half ellipse from the base up and over, coming down to the hanging point
            double x = bx + (hx - bx) * (1 - Math.Cos(a)) / 2;
            double y = i < 30 ? 4 + (top - 4) * Math.Sin(a) : hy + (top - hy) * Math.Sin(a);
            Line(px, py, 0, x, y, 0, METAL);
            px = x; py = y;
        }
        int sh = Math.Max(4, (int)Math.Round(W * 0.22));
        var keep = shadeKind; shadeKind = shadeKind == 0 || shadeKind == 1 ? 3 : shadeKind;
        int y1 = (int)Math.Floor(hy), y0 = y1 - sh;
        Lathe(y0, y1, t => sh * (0.4 + 0.75 * Math.Sqrt(Math.Max(0, 1 - t))), SHADE, false, 1.2, hx, 0);
        Lathe(y0, y0 + 1, t => Math.Max(1, sh * 0.35), GLOW, false, 0, hx, 0);
        shadeKind = keep;
    }

    private void LightColumn(int W, int H)
    {
        int hw = Math.Max(2, W / 2), d = Math.Max(2, W / 3);
        Box(-hw - 1, 0, -d - 1, hw + 1, 2, d + 1, WOOD);
        Box(-hw, 2, -d / 2, -hw + 2, H, d / 2 + 1, WOOD);
        Box(hw - 2, 2, -d / 2, hw, H, d / 2 + 1, WOOD);
        Box(-hw, H - 2, -d / 2, hw, H, d / 2 + 1, WOOD);
        // diffuser panel with the light strip behind it
        Box(-hw + 2, 2, 0, hw - 2, H - 2, 1, GLOW);
        Box(-hw + 2, 2, d / 2, hw - 2, H - 2, d / 2 + 1, SHADE);
    }

    private void DeskLamp(int W, int H)
    {
        double R = W / 2.0;
        Lathe(0, 1, t => R * 0.55, BODY);
        Lathe(1, 2, t => R * 0.3, TRIM);
        double jx = -R * 0.35, jy = H * 0.62, hx = R * 0.75, hy = H * 0.72;
        Line(0, 2, 0, jx, jy, 0, METAL);
        Line(-1, 2, 0, jx - 1, jy, 0, METAL);
        Cube((int)Math.Floor(jx) - 1, (int)Math.Floor(jy), -1, 2, TRIM);
        Line(jx, jy, 0, hx, hy, 0, METAL);
        // conical head pointing down and forward
        int hh = Math.Max(3, (int)Math.Round(H * 0.28));
        Lathe((int)hy - hh, (int)hy + 1, t => Math.Max(0.8, R * 0.55 * (1 - t) + 0.8), SHADE, false, 1, hx, 0);
        Lathe((int)hy - hh, (int)hy - hh + 1, t => Math.Max(0.8, R * 0.35), GLOW, false, 0, hx, 0);
    }

    private void Candelabra(int W, int H, int n)
    {
        double R = W / 2.0;
        int stemTop = (int)Math.Round(H * 0.62);
        Lathe(0, 2, t => R * 0.42, BODY);
        Lathe(2, 4, t => R * 0.3 * (1 - t * 0.5), BODY);
        Lathe(4, stemTop, t => 1.0, BODY);
        for (int y = 4 + (stemTop - 4) / 3; y < stemTop; y += Math.Max(2, (stemTop - 4) / 3)) Lathe(y, y + 1, t => 1.8, TRIM);
        int armY = stemTop - (int)Math.Round(H * 0.12);
        int cupY = (int)Math.Round(H * 0.78);
        int side = n / 2;
        double span = R - 1.5;
        for (int i = 1; i <= side; i++)
        {
            double ax = span * i / side;
            foreach (int s in new[] { -1, 1 })
            {
                double x = s * ax;
                // arm: out along X, then up to the cup
                Line(0, armY, 0, x, armY, 0, BODY);
                Line(x, armY, 0, x, cupY, 0, BODY);
                Candle(x, cupY, H);
            }
        }
        if (n % 2 == 1 || n == 1) { Lathe(stemTop, cupY + 1, t => 1.0, BODY); Candle(0, cupY + 1, H); }
    }

    private void Candle(double x, int y, int H)
    {
        int cx = (int)Math.Floor(x);
        Box(cx - 1, y, -1, cx + 2, y + 1, 2, TRIM);           // drip cup
        int ch = Math.Max(2, (int)Math.Round(H * 0.12));
        Box(cx, y + 1, 0, cx + 1, y + 1 + ch, 1, WAX);
        Flame(cx, y + 1 + ch, 0);
    }

    private void Chandelier(int W, int H, int n)
    {
        double R = W / 2.0;
        int top = H;
        // ceiling rose and chain
        Lathe(top - 1, top, t => Math.Max(2, R * 0.25), BODY);
        int bodyTop = (int)Math.Round(H * 0.55);
        for (int y = bodyTop; y < top - 1; y++) Set((y % 2 == 0) ? 0 : -1, y, (y % 2 == 0) ? 0 : 0, CORD);
        int bodyH = Math.Max(3, (int)Math.Round(H * 0.25));
        int b0 = bodyTop - bodyH;
        Lathe(b0, bodyTop, t => Math.Max(1.2, R * 0.2 * Math.Sin(Math.PI * Math.Min(1, t * 1.1 + 0.05))), BODY);
        Lathe(b0 - 1, b0, t => 1.0, TRIM);
        int tiers = n > 8 ? 2 : 1;
        int done = 0;
        for (int tr = 0; tr < tiers; tr++)
        {
            int cnt = tiers == 1 ? n : (tr == 0 ? (n * 2 + 2) / 3 : n - done);
            double rr = (tr == 0 ? R - 2 : R * 0.55);
            int armY = b0 + 1 + tr * Math.Max(2, bodyH / 2);
            for (int i = 0; i < cnt; i++)
            {
                double a = 2 * Math.PI * (i + tr * 0.5) / cnt;
                double x = Math.Cos(a) * rr, z = Math.Sin(a) * rr;
                double mx = Math.Cos(a) * rr * 0.55, mz = Math.Sin(a) * rr * 0.55;
                // S-arm: out and down, then up to the cup
                Line(0, armY, 0, mx, armY - 2, mz, METAL);
                Line(mx, armY - 2, mz, x, armY, z, METAL);
                Line(x, armY, z, x, armY + 1, z, METAL);
                int cx = (int)Math.Floor(x), cz = (int)Math.Floor(z);
                Box(cx - 1, armY + 1, cz - 1, cx + 2, armY + 2, cz + 2, TRIM);
                if (shadeKind == 0 || shadeKind == 1 || shadeKind == 2)
                {
                    // small shades over bulbs
                    Lathe(armY + 2, armY + 6, t => 2.2 - t * 0.9, SHADE, shadeKind == 2, 1, cx + 0.5, cz + 0.5);
                    Set(cx, armY + 2, cz, GLOW);
                }
                else
                {
                    Set(cx, armY + 2, cz, WAX); Set(cx, armY + 3, cz, WAX);
                    Flame(cx, armY + 4, cz);
                }
            }
            done += cnt;
        }
        // crystal drop under the body
        Set(0, b0 - 2, 0, SHADE); Set(-1, b0 - 2, 0, SHADE); Set(0, b0 - 3, 0, SHADE);
    }

    private void Pendant(int W, int H)
    {
        double R = W / 2.0;
        Lathe(H - 1, H, t => 2, BODY);
        int sh = Math.Max(4, (int)Math.Round(Math.Min(H * 0.35, W * 0.8)));
        for (int y = sh; y < H - 1; y++) Set(0, y, 0, CORD);
        var keep = shadeKind; if (shadeKind == 6 || shadeKind == 7) shadeKind = 3;
        if (shadeKind == 3)
        {
            Lathe(0, sh, t => R * Math.Sqrt(Math.Max(0.02, 1 - t * t * 0.95)) * 0.95 + 0.4, SHADE, false, 1.2);
            Lathe(0, 1, t => Math.Max(1, R * 0.35), GLOW);
            CBox(1, 1, 3, 1, GLOW);
        }
        else Shade(0, sh, R, R * 0.5);
        shadeKind = keep;
    }

    private void CeilingLight(int W, int H, int n)
    {
        double R = W / 2.0;
        int top = H;
        switch (shadeKind)
        {
            case 2: // square panel: wooden frame and a glowing diffuser
                {
                    int hw = (int)R;
                    Box(-hw, top - 3, -hw, hw, top, hw, WOOD);
                    Box(-hw + 1, top - 3, -hw + 1, hw - 1, top - 1, hw - 1, 0 == 1 ? WOOD : SHADE);
                    Box(-hw + 2, top - 3, -hw + 2, hw - 2, top - 2, hw - 2, GLOW);
                    Box(-hw + 3, top - 3, -hw + 3, hw - 3, top - 2, hw - 3, SHADE);
                    break;
                }
            case 7: // cross: rod and n lamp boxes around
                {
                    Lathe(top - 1, top, t => 1.5, BODY);
                    for (int y = top - (int)Math.Round(H * 0.5); y < top; y++) Set(0, y, 0, METAL);
                    int y0 = Math.Max(0, top - H);
                    double rr = R * 0.6;
                    Lathe(y0, y0 + 2, t => 2, METAL);
                    for (int i = 0; i < n; i++)
                    {
                        double a = 2 * Math.PI * i / n;
                        double x = Math.Cos(a) * rr, z = Math.Sin(a) * rr;
                        Line(0, y0 + 1, 0, x, y0 + 1, z, METAL);
                        Lathe(y0, y0 + 3, t => Math.Max(2, R * 0.28), SHADE, true, 1, x, z);
                        Lathe(y0 + 2, y0 + 3, t => Math.Max(1, R * 0.28 - 1), GLOW, true, 0, x, z);
                    }
                    break;
                }
            case 6: // flower: petals around a centre drum
                {
                    double pr = R * 0.35, cr = R * 0.32;
                    Lathe(top - 3, top, t => cr, BODY);
                    Lathe(top - 3, top - 2, t => cr - 1, GLOW);
                    for (int i = 0; i < n; i++)
                    {
                        double a = 2 * Math.PI * i / n;
                        double x = Math.Cos(a) * (cr + pr * 0.8), z = Math.Sin(a) * (cr + pr * 0.8);
                        Lathe(top - 1, top, t => pr, BODY, false, 1, x, z);
                        Lathe(top - 1, top, t => pr - 1, SHADE, false, 1, x, z);
                        Lathe(top - 2, top - 1, t => pr - 1, GLOW, false, 0, x, z);
                    }
                    break;
                }
            default: // round dish
                {
                    Lathe(top - 1, top, t => R, BODY);
                    Lathe(top - 3, top - 1, t => R - 1 - t, SHADE);
                    Lathe(top - 4, top - 3, t => R * 0.5, GLOW);
                    Lathe(top - 4, top - 3, t => R * 0.5 + 1, TRIM, false, 1);
                    break;
                }
        }
    }

    private void Andon(int W, int H, bool grid)
    {
        int hw = W / 2;
        int leg = Math.Max(1, H / 12);
        int p0 = leg, p1 = H - 1;
        // corner posts (2 thick on bigger lanterns), rails at the bottom, top and the panel bottom
        int pt = W >= 14 ? 2 : 1;
        foreach (int x in new[] { -hw, hw - pt }) foreach (int z in new[] { -hw, hw - pt }) Box(x, 0, z, x + pt, H, z + pt, WOOD);
        Frame(-hw, hw, p0, p0 + 1, WOOD);
        Frame(-hw, hw, p1, H, WOOD);
        if (H > 20) Frame(-hw, hw, p0 + 2, p0 + 3, WOOD);
        // paper panels on all four sides between the posts
        Panels(hw, pt, p0 + 1, p1, grid);
        // glowing top under the open frame, light inside
        Box(-hw + 1, p1 - 1, -hw + 1, hw - 1, p1, hw - 1, PAPER);
        CBox(1, p0 + 1, p0 + 3, 1, GLOW);
    }

    /// <summary>Square ring frame between -h..h in x and z.</summary>
    private void Frame(int a, int b, int y0, int y1, byte c)
    {
        Box(a, y0, a, b, y1, a + 1, c); Box(a, y0, b - 1, b, y1, b, c);
        Box(a, y0, a, a + 1, y1, b, c); Box(b - 1, y0, a, b, y1, b, c);
    }

    /// <summary>Paper panels on the four sides of the square -h..h, between the corner posts (pt thick).</summary>
    private void Panels(int h, int pt, int y0, int y1, bool grid)
    {
        int a = -h + pt, b = h - pt;
        for (int y = y0; y < y1; y++)
            for (int k = a; k < b; k++)
            {
                bool bar = grid && ((((k - a) % 4 == 3) && k < b - 1) || (y - y0) % 5 == 4);
                byte c = bar ? WOOD : PAPER;
                Set(k, y, -h, c); Set(k, y, h - 1, c); Set(-h, y, k, c); Set(h - 1, y, k, c);
            }
    }

    private void StoneLantern(int W, int H)
    {
        double R = W / 2.0;
        int y = 0;
        int b = Math.Max(2, H / 14);
        Lathe(y, y + b, t => R * 0.62, STONE, true); y += b;                                  // base
        Lathe(y, y + 1, t => R * 0.5, STONE); y += 1;                                         // lotus step
        int pil = (int)Math.Round(H * 0.32);
        Lathe(y, y + pil, t => Math.Max(1.2, R * 0.22), STONE); y += pil;                      // pillar
        Lathe(y, y + 1, t => R * 0.32, STONE); y += 1;
        int plat = Math.Max(2, H / 12);
        Lathe(y, y + plat, t => R * (0.32 + 0.22 * t), STONE, true); y += plat;               // platform (chudai)
        int box = (int)Math.Round(H * 0.22);
        FireBox(y, y + box, R * 0.38, true); y += box;
        Roof(y, R * 0.75, Math.Max(3, (int)Math.Round(H * 0.14)), out y);
        // jewel finial
        Lathe(y, y + 1, t => Math.Max(1, R * 0.15), STONE);
        Lathe(y + 1, y + Math.Max(3, H / 10), t => Math.Max(0.8, R * 0.2 * Math.Sin(Math.PI * Math.Min(1, t * 0.9 + 0.1))), ROOF);
    }

    private void SnowLantern(int W, int H, int n)
    {
        double R = W / 2.0;
        int legs = n < 3 ? 4 : Math.Min(6, n);
        int legH = (int)Math.Round(H * 0.4);
        double lr = R * 0.6;
        int y = legH;
        // legs: arch out from under the body to the ground
        for (int i = 0; i < legs; i++)
        {
            double a = 2 * Math.PI * (i + 0.5) / legs;
            double px = Math.Cos(a) * R * 0.22, pz = Math.Sin(a) * R * 0.22;
            double fx = Math.Cos(a) * lr, fz = Math.Sin(a) * lr;
            Line(px, y, pz, (px + fx) / 2 * 1.3, y * 0.5, (pz + fz) / 2 * 1.3, STONE, 2);
            Line((px + fx) / 2 * 1.3, y * 0.5, (pz + fz) / 2 * 1.3, fx, 0, fz, STONE, 2);
        }
        int plat = Math.Max(2, H / 9);
        Lathe(y, y + plat, t => R * (0.3 + 0.12 * t), STONE, true); y += plat;
        int box = (int)Math.Round(H * 0.24);
        FireBox(y, y + box, R * 0.32, true); y += box;
        Roof(y, R * 0.88, Math.Max(3, (int)Math.Round(H * 0.24)), out y);
        Lathe(y, y + 2, t => Math.Max(1, R * 0.1), ROOF);
    }

    /// <summary>Square fire box with a window on each side and the light inside.</summary>
    private void FireBox(int y0, int y1, double r, bool windows)
    {
        int h = (int)Math.Round(r);
        Box(-h, y0, -h, h, y1, h, STONE);
        Box(-h + 1, y0 + 1, -h + 1, h - 1, y1 - 1, h - 1, GLOW);
        if (!windows) return;
        int ww = Math.Max(1, h / 2), wy0 = y0 + 1, wy1 = y1 - 1;
        for (int y = wy0; y < wy1; y++)
            for (int k = -ww; k < ww; k++)
            {
                byte c = (k == -1 || k == 0) && ww > 2 ? STONE : GLOW;   // a mullion in the middle
                Set(k, y, -h, c); Set(k, y, h - 1, c); Set(-h, y, k, c); Set(h - 1, y, k, c);
            }
    }

    /// <summary>Pyramid roof with flared, upturned corners.</summary>
    private void Roof(int y0, double R, int h, out int yTop)
    {
        for (int k = 0; k < h; k++)
        {
            double t = k / (double)Math.Max(1, h - 1);
            double r = R * (1 - t) + Math.Max(1, R * 0.12) * t;
            int ri = (int)Math.Round(r);
            Box(-ri, y0 + k, -ri, ri, y0 + k + 1, ri, ROOF);
        }
        // upturned tips at the four eave corners
        int e = (int)Math.Round(R);
        foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 })
            {
                int x = sx < 0 ? -e : e - 1, z = sz < 0 ? -e : e - 1;
                Set(x, y0 + 1, z, ROOF);
                Set(x + sx, y0 + 1, z + sz, ROOF);
            }
        yTop = y0 + h;
    }

    private void StreetLamp(int W, int H, int n)
    {
        double R = W / 2.0;
        Box(-(int)(R * 0.5), 0, -(int)(R * 0.5), (int)(R * 0.5), 3, (int)(R * 0.5), BODY);
        Lathe(3, 6, t => R * 0.35 * (1 - t * 0.4), BODY);
        int headH = Math.Max(6, (int)Math.Round(H * 0.16));
        int poleTop = H - headH - 1;
        Lathe(6, poleTop, t => 1.0, METAL);
        Lathe(poleTop - 2, poleTop, t => 1.8, TRIM);
        if (n >= 2)
        {
            // cross arm with a lantern hanging at each end
            int armY = poleTop - 2;
            double ax = R * 1.4;
            Line(-ax, armY, 0, ax, armY, 0, METAL);
            Line(-ax * 0.5, armY - 3, 0, 0, armY - 6, 0, METAL);
            Line(ax * 0.5, armY - 3, 0, 0, armY - 6, 0, METAL);
            foreach (int s in new[] { -1, 1 }) Lantern(s * ax, armY - headH, armY, R * 0.42, true);
            Lantern(0, poleTop, H, R * 0.45, false);
        }
        else Lantern(0, poleTop, H, R * 0.45, false);
    }

    /// <summary>Victorian lantern: tapered glass box wider at the top, cap with a finial.</summary>
    private void Lantern(double cx, int y0, int y1, double r, bool hanging)
    {
        int h = y1 - y0;
        int glassH = Math.Max(3, (int)Math.Round(h * 0.6));
        Lathe(y0, y0 + 1, t => r * 0.7, METAL, true, 0, cx, 0);
        Lathe(y0 + 1, y0 + 1 + glassH, t => r * (0.7 + 0.3 * t), SHADE, true, 1, cx, 0);
        Lathe(y0 + 2, y0 + glassH, t => Math.Max(1, r * 0.35), GLOW, true, 0, cx, 0);
        // corner bars
        Lathe(y0 + 1, y0 + 1 + glassH, t => r * (0.7 + 0.3 * t), METAL, true, 0.6, cx, 0);
        int capY = y0 + 1 + glassH;
        Lathe(capY, y1, t => r * (1.15 - t), ROOF, true, 0, cx, 0);
        if (hanging) Line(cx, y1, 0, cx, y1 + 1, 0, METAL);
        else Set((int)Math.Floor(cx), y1, 0, TRIM);
    }

    private void WallLantern(int W, int H, bool grid)
    {
        // wall plate at +Z, bracket out, lantern box
        int hw = Math.Max(2, W / 2);
        int pz = hw + 3;
        Box(-2, H / 4, pz, 2, H - 2, pz + 1, METAL);
        Line(0, H - 4, pz, 0, H - 4, 0, METAL);
        Line(0, H - 4, pz - 1, 0, H - 7, pz - 1, METAL);
        BoxLantern(W, H - 3, grid, H / 6 - 1);
    }

    private void BoxLantern(int W, int H, bool grid, int y0)
    {
        int hw = Math.Max(2, W / 2);
        y0 = Math.Max(0, y0);
        int top = y0 + H;
        int capH = Math.Max(2, H / 5);
        int bodyTop = top - capH;
        Box(-hw, y0, -hw, hw, y0 + 1, hw, METAL);
        foreach (int x in new[] { -hw, hw - 1 }) foreach (int z in new[] { -hw, hw - 1 }) Box(x, y0, z, x + 1, bodyTop, z + 1, METAL);
        for (int y = y0 + 1; y < bodyTop; y++)
            for (int k = -hw + 1; k < hw - 1; k++)
            {
                bool bar = grid && k == 0 && hw > 2;
                byte c = bar ? METAL : SHADE;
                Set(k, y, -hw, c); Set(k, y, hw - 1, c); Set(-hw, y, k, c); Set(hw - 1, y, k, c);
            }
        // candle inside
        Box(-1, y0 + 1, -1, 1, y0 + 1 + Math.Max(1, (bodyTop - y0) / 3), 1, WAX);
        Box(-1, y0 + 1 + Math.Max(1, (bodyTop - y0) / 3), -1, 1, y0 + 3 + Math.Max(1, (bodyTop - y0) / 3), 1, GLOW);
        for (int k = 0; k < capH; k++) { int r = Math.Max(1, hw - k + 1); Box(-r, bodyTop + k, -r, r, bodyTop + k + 1, r, ROOF); }
        // handle ring
        Box(-1, top, 0, 1, top + 2, 1, METAL);
        Box(-2, top + 1, 0, -1, top + 2, 1, METAL); Box(1, top + 1, 0, 2, top + 2, 1, METAL);
    }

    private void PaperLantern(int W, int H)
    {
        double R = W / 2.0;
        int cap = Math.Max(1, H / 10);
        int b0 = cap, b1 = H - cap;
        Lathe(0, cap, t => R * 0.45, ROOF);
        Lathe(b1, H, t => R * 0.45, ROOF);
        // body: ellipsoid shell with darker ribs every other row
        for (int y = b0; y < b1; y++)
        {
            double t = (y - b0 + 0.5) / (b1 - b0);
            double r = Math.Max(R * 0.45, R * Math.Sqrt(Math.Max(0, 1 - Math.Pow(2 * t - 1, 2))));
            Lathe(y, y + 1, q => r, (y - b0) % 3 == 2 ? TRIM : PAPER, false, 1.2);
            Lathe(y, y + 1, q => Math.Max(0, r - 1.2), GLOW, false, 0.0);
        }
        // cord above, tassel below
        Set(0, H, 0, CORD); Set(0, H + 1, 0, CORD);
        Box(-1, -3, -1, 1, 0, 1, TRIM);
    }

    // ------------------------------------------------------------------ colors

    private void SetPalette(string body, string shadeCol, string glow, int type)
    {
        byte[] b;
        switch (body)
        {
            case "Black iron": b = new byte[] { 38, 38, 42 }; break;
            case "White": b = new byte[] { 230, 230, 226 }; break;
            case "Bronze": b = new byte[] { 140, 96, 56 }; break;
            case "Dark wood": b = new byte[] { 72, 50, 36 }; break;
            case "Red wood": b = new byte[] { 118, 62, 44 }; break;
            case "Stone": b = new byte[] { 140, 138, 130 }; break;
            case "Blue ceramic": b = new byte[] { 60, 96, 150 }; break;
            default: b = new byte[] { 210, 158, 60 }; break;
        }
        byte[] s;
        switch (shadeCol)
        {
            case "White": s = new byte[] { 236, 236, 232 }; break;
            case "Amber": s = new byte[] { 214, 160, 60 }; break;
            case "Green glass": s = new byte[] { 70, 130, 90 }; break;
            case "Red": s = new byte[] { 182, 46, 40 }; break;
            case "Black": s = new byte[] { 40, 40, 44 }; break;
            default: s = new byte[] { 214, 204, 180 }; break;
        }
        byte[] g;
        switch (glow)
        {
            case "White": g = new byte[] { 250, 250, 236 }; break;
            case "Orange": g = new byte[] { 250, 150, 50 }; break;
            case "Blue": g = new byte[] { 150, 200, 250 }; break;
            default: g = new byte[] { 252, 220, 120 }; break;
        }
        shape.Palette[BODY] = C(b);
        shape.Palette[METAL] = C(body == "Dark wood" || body == "Red wood" || body == "Stone" ? new byte[] { 50, 50, 54 } : Mul(b, 0.85));
        shape.Palette[SHADE] = C(s);
        shape.Palette[GLOW] = C(g);
        shape.Palette[WOOD] = C(body == "Brass" || body == "Bronze" || body == "White" || body == "Black iron" || body == "Blue ceramic" ? new byte[] { 118, 66, 46 } : b);
        shape.Palette[PAPER] = C(shadeCol == "Linen" ? new byte[] { 222, 196, 110 } : s);
        shape.Palette[STONE] = C(new byte[] { 138, 136, 126 });
        shape.Palette[TRIM] = C(type == 15 ? new byte[] { 200, 160, 60 } : Mul(b, 1.15));
        shape.Palette[WAX] = C(new byte[] { 236, 232, 220 });
        shape.Palette[CORD] = C(new byte[] { 50, 50, 54 });
        shape.Palette[ROOF] = C(type == 10 || type == 11 ? new byte[] { 120, 118, 110 } : type == 15 ? new byte[] { 36, 36, 38 } : Mul(b, 0.75));
        if (type == 15 && shadeCol == "Linen") shape.Palette[PAPER] = C(new byte[] { 200, 50, 40 });
    }

    private static byte[] Mul(byte[] c, double k) => new[] { (byte)Math.Min(255, c[0] * k), (byte)Math.Min(255, c[1] * k), (byte)Math.Min(255, c[2] * k) };
    private static byte[] C(byte[] c) => new byte[] { c[0], c[1], c[2], 255 };
}
