using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Tables with their seating: dining, conference, coffee, bar counter, computer desk, executive desk,
// Japanese low table, picnic table. Top shapes (rectangle, rounded, racetrack, oval, round, square), legs
// (four, turned, pedestal, two pedestals, trestle, sled, panels, hairpin), chairs set round the table at any
// angle (ladder-back, upholstered, office, stool, armchair, floor cushion), tablecloth or runner, place
// settings, centrepiece, desk equipment (monitors, keyboard, computer, lamp, drawers), hanging lamps over a
// bar, a rug underneath.
//
// Coordinate system: X = length, Z = width, Y = up, the table centred on x = 0, z = 0.
//
// Palette: 1 table top, 2 top edge, 3 legs / frame, 4 chair frames, 5 chair seats, 6 cloth / runner,
//          7 dishes, 8 glasses / cups, 9 plants, 10 vase / pot, 11 monitor body, 12 screen, 13 keyboard,
//          14 computer case, 15 lamp light, 16 rug, 17 rug border, 18 drawers / handles
public class TableGenerator : IShapeGenerator
{
    public string Name => "Table";
    public string DisplayName => Lang.L("Table with chairs", "Стол со стульями");
    public string Description => Lang.L(
        "Dining, conference, coffee, bar, computer, executive, Japanese low or picnic table; top shapes, leg styles, chairs around it, cloth or runner, place settings, centrepiece, desk equipment, rug. Each part has its own color.",
        "Обеденный, переговорный, журнальный, барный, компьютерный, письменный, японский низкий стол или стол для пикника; формы столешницы, ножки, стулья вокруг, скатерть или дорожка, посуда, ваза, техника на столе, ковёр. Каждый элемент своим цветом.");

    private static readonly string[] Kinds = { "Dining", "Conference", "Coffee", "Bar counter", "Computer desk", "Executive desk", "Japanese low", "Picnic" };
    private static readonly string[] KindsRu = { "Обеденный", "Переговорный", "Журнальный", "Барная стойка", "Компьютерный", "Письменный (резной)", "Японский низкий", "Для пикника" };
    private static readonly string[] Tops = { "Auto", "Rectangle", "Rounded", "Racetrack", "Oval", "Round", "Square" };
    private static readonly string[] TopsRu = { "Авто", "Прямоугольник", "Скруглённый", "Беговая дорожка", "Овал", "Круг", "Квадрат" };
    private static readonly string[] Legs = { "Auto", "Four legs", "Turned legs", "Pedestal", "Two pedestals", "Trestle", "Sled", "Panels", "Hairpin" };
    private static readonly string[] LegsRu = { "Авто", "Четыре ножки", "Точёные ножки", "Одна тумба", "Две тумбы", "Козлы", "Полозья (Z)", "Боковые панели", "Шпильки" };
    private static readonly string[] Chairs = { "Auto", "Ladder-back", "Upholstered", "Office", "Stool", "Armchair", "Floor cushion", "None" };
    private static readonly string[] ChairsRu = { "Авто", "Деревянные", "Мягкие", "Офисные", "Табуреты", "Кресла", "Подушки на полу", "Без стульев" };
    private static readonly string[] Covers = { "None", "Tablecloth", "Runner" };
    private static readonly string[] CoversRu = { "Нет", "Скатерть", "Дорожка" };
    private static readonly string[] Woods = { "Walnut", "Oak", "Dark", "White", "Black", "Marble", "Glass" };
    private static readonly string[] WoodsRu = { "Орех", "Дуб", "Тёмное дерево", "Белый", "Чёрный", "Мрамор", "Стекло" };
    private static readonly string[] Fabrics = { "Beige", "White", "Grey", "Black", "Green", "Red", "Blue" };
    private static readonly string[] FabricsRu = { "Бежевая", "Белая", "Серая", "Чёрная", "Зелёная", "Красная", "Синяя" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "kind", Label = Lang.L("Table", "Стол"), Default = "Dining",
                             Type = ParameterType.Dropdown, DropdownValues = Kinds, DropdownLabels = Lang.L(Kinds, KindsRu) },
        new ShapeParameter { Id = "length", Label = Lang.L("Length (0 = auto)", "Длина (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "width", Label = Lang.L("Width (0 = auto)", "Ширина (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (0 = auto)", "Высота (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "top", Label = Lang.L("Top shape", "Форма столешницы"), Default = "Auto",
                             Type = ParameterType.Dropdown, DropdownValues = Tops, DropdownLabels = Lang.L(Tops, TopsRu) },
        new ShapeParameter { Id = "legs", Label = Lang.L("Legs", "Ножки"), Default = "Auto",
                             Type = ParameterType.Dropdown, DropdownValues = Legs, DropdownLabels = Lang.L(Legs, LegsRu) },
        new ShapeParameter { Id = "chairs", Label = Lang.L("Chairs (count)", "Стульев"), Default = 4, Min = 0, Max = 32 },
        new ShapeParameter { Id = "chair", Label = Lang.L("Chair style", "Вид стульев"), Default = "Auto",
                             Type = ParameterType.Dropdown, DropdownValues = Chairs, DropdownLabels = Lang.L(Chairs, ChairsRu) },
        new ShapeParameter { Id = "cover", Label = Lang.L("Cloth", "Скатерть"), Default = "None",
                             Type = ParameterType.Dropdown, DropdownValues = Covers, DropdownLabels = Lang.L(Covers, CoversRu) },
        new ShapeParameter { Id = "settings", Label = Lang.L("Plates and glasses", "Тарелки и бокалы"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "centerpiece", Label = Lang.L("Centrepiece (plant / equipment)", "Украшение / техника на столе"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "rug", Label = Lang.L("Rug", "Ковёр"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "wood", Label = Lang.L("Table top", "Столешница"), Default = "Walnut",
                             Type = ParameterType.Dropdown, DropdownValues = Woods, DropdownLabels = Lang.L(Woods, WoodsRu) },
        new ShapeParameter { Id = "fabric", Label = Lang.L("Upholstery / cloth", "Обивка / ткань"), Default = "Beige",
                             Type = ParameterType.Dropdown, DropdownValues = Fabrics, DropdownLabels = Lang.L(Fabrics, FabricsRu) },
    };

    private const byte TOP = 1, EDGE = 2, LEG = 3, CFRAME = 4, CSEAT = 5, CLOTH = 6, DISH = 7, CUP = 8, PLANT = 9, POT = 10,
        MON = 11, SCREEN = 12, KEYS = 13, CASE = 14, LIGHT = 15, RUG = 16, RUGB = 17, DRAWER = 18;

    private GeneratedShape shape;
    private int kind, topShape, L, Wd, H;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        kind = Math.Max(0, Array.IndexOf(Kinds, p.GetString("kind", "Dining")));
        topShape = Math.Max(0, Array.IndexOf(Tops, p.GetString("top", "Auto")));
        int legs = Math.Max(0, Array.IndexOf(Legs, p.GetString("legs", "Auto")));
        int chairStyle = Math.Max(0, Array.IndexOf(Chairs, p.GetString("chair", "Auto")));
        int cover = Math.Max(0, Array.IndexOf(Covers, p.GetString("cover", "None")));
        int nChairs = GeneratorTools.Clamp(p.GetInt("chairs", 4), 0, 32);
        bool settings = p.GetBool("settings", false), center = p.GetBool("centerpiece", true), rug = p.GetBool("rug", false);

        int[] dl = { 48, 96, 32, 48, 40, 48, 32, 44 }, dw = { 30, 30, 20, 12, 20, 26, 24, 20 }, dh = { 12, 12, 7, 18, 12, 12, 5, 12 };
        L = p.GetInt("length", 0); if (L <= 0) L = dl[kind];
        Wd = p.GetInt("width", 0); if (Wd <= 0) Wd = dw[kind];
        H = p.GetInt("height", 0); if (H <= 0) H = dh[kind];
        L = GeneratorTools.Clamp(L, 6, 16384); Wd = GeneratorTools.Clamp(Wd, 4, 16384); H = GeneratorTools.Clamp(H, 3, 16384);
        if (topShape == 0) topShape = kind == 1 ? 3 : kind == 2 ? 2 : 1;
        if (topShape == 5 || topShape == 6) Wd = L;
        if (legs == 0) legs = kind == 1 ? 4 : kind == 2 ? 8 : kind == 4 ? 6 : kind == 5 ? 7 : kind == 3 ? 7 : kind == 7 ? 5 : topShape == 5 ? 3 : 1;
        if (chairStyle == 0) chairStyle = kind == 1 || kind == 4 || kind == 5 ? 3 : kind == 3 ? 4 : kind == 6 ? 6 : kind == 2 ? 7 : 1;
        if (kind == 7) chairStyle = 7;   // the picnic table has its own benches

        GeneratorTools.CheckVoxelBudget((long)(L + 40) * (Wd + 40) * (H + 30));
        shape = GeneratedShape.Sparse();
        SetPalette(p.GetString("wood", "Walnut"), p.GetString("fabric", "Beige"));

        double u = Math.Max(1.0, Math.Min(L, Wd * 1.6) / 48.0);   // detail scale
        int tt = Math.Max(1, (int)Math.Round(1.5 * u));          // top thickness
        if (kind == 6) tt = Math.Max(1, (int)Math.Round(u));
        int y1 = H, y0 = H - tt;

        // ---- rug
        if (rug)
        {
            int m = (int)Math.Round(14 * u);
            int rx = L / 2 + m, rz = Wd / 2 + m;
            for (int x = -rx; x < rx; x++) for (int z = -rz; z < rz; z++)
                    shape.Set(x, 0, z, x < -rx + 2 || x >= rx - 2 || z < -rz + 2 || z >= rz - 2 ? RUGB : RUG);
        }
        int b = rug ? 1 : 0;
        y0 += b; y1 += b;

        // ---- top
        for (int x = -L / 2 - 1; x <= L / 2 + 1; x++)
            for (int z = -Wd / 2 - 1; z <= Wd / 2 + 1; z++)
            {
                if (!InTop(x, z, 0)) continue;
                bool edge = !InTop(x, z, -1);
                for (int y = y0; y < y1; y++) shape.Set(x, y, z, edge || (y < y1 - 1 && kind != 2) ? EDGE : TOP);
            }

        // ---- base
        Base(legs, b, y0, u);

        // ---- cloth or runner
        if (cover == 1)
        {
            int drop = Math.Max(2, (int)Math.Round(3 * u));
            for (int x = -L / 2 - 2; x <= L / 2 + 2; x++)
                for (int z = -Wd / 2 - 2; z <= Wd / 2 + 2; z++)
                {
                    if (InTop(x, z, 0)) { shape.Set(x, y1, z, CLOTH); continue; }
                    if (InTop(x, z, 1)) for (int y = y1 - drop; y <= y1; y++) shape.Set(x, y, z, CLOTH);
                }
        }
        else if (cover == 2)
        {
            int rw = Math.Max(2, Wd / 3);
            int drop = Math.Max(2, (int)Math.Round(3 * u));
            for (int x = -L / 2 - 1; x <= L / 2; x++)
                for (int z = -rw / 2; z < rw - rw / 2; z++)
                {
                    if (InTop(x, z, 0)) shape.Set(x, y1, z, (z == -rw / 2 + 1 || z == rw - rw / 2 - 2) && rw > 5 ? EDGE : CLOTH);
                    else if (InTop(x, z, 1)) for (int y = y1 - drop; y <= y1; y++) shape.Set(x, y, z, CLOTH);
                }
        }
        int ty = y1 + (cover > 0 ? 1 : 0);

        // ---- seating
        var seats = SeatPlaces(nChairs, chairStyle, u);
        foreach (var (px, pz, ang) in seats) Chair(px, pz, ang, chairStyle, b, u);
        if (kind == 7) PicnicBenches(b, u);

        // ---- things on the table
        if (settings && kind != 3)
            foreach (var (px, pz, ang) in seats)
            {
                double fx = Math.Cos(ang), fz = Math.Sin(ang);   // towards the table centre
                double inset = Math.Max(4, 5 * u);
                double qx = px + fx * (inset + 2), qz = pz + fz * (inset + 2);
                if (!InTop((int)Math.Floor(qx), (int)Math.Floor(qz), -2)) continue;
                Disc(qx, ty, qz, Math.Max(1.6, 2.2 * u), DISH);
                // glass to the right of the plate
                double gx = qx - fz * (3 * u + 1) + fx * 2, gz = qz + fx * (3 * u + 1) + fz * 2;
                int g = (int)Math.Round(Math.Max(2, 3 * u));
                if (InTop((int)Math.Floor(gx), (int)Math.Floor(gz), -1)) for (int y = ty; y < ty + g; y++) shape.Set((int)Math.Floor(gx), y, (int)Math.Floor(gz), CUP);
            }
        if (center) Things(ty, u, b);
        return shape;
    }

    // ------------------------------------------------------------------ top and base

    private bool InTop(int x, int z, int grow)
    {
        double cx = x + 0.5, cz = z + 0.5;
        double a = L / 2.0 + grow, c = Wd / 2.0 + grow;
        if (a <= 0 || c <= 0) return false;
        switch (topShape)
        {
            case 2: return RoundRect(cx, cz, a, c, Math.Min(a, c) * 0.35);
            case 3: return RoundRect(cx, cz, a, c, c);
            case 4: return cx * cx / (a * a) + cz * cz / (c * c) <= 1;
            case 5: return cx * cx + cz * cz <= a * a;
            default: return Math.Abs(cx) <= a && Math.Abs(cz) <= c;
        }
    }

    private static bool RoundRect(double x, double z, double a, double c, double r)
    {
        double ax = Math.Abs(x), az = Math.Abs(z);
        if (ax > a || az > c) return false;
        double dx = ax - (a - r), dz = az - (c - r);
        if (dx > 0 && dz > 0) return dx * dx + dz * dz <= r * r;
        return true;
    }

    private void Box(int x0, int y0, int z0, int x1, int y1, int z1, byte c) { if (x1 > x0 && y1 > y0 && z1 > z0) shape.FillBox(x0, y0, z0, x1, y1, z1, c); }

    private void Base(int legs, int b, int y0, double u)
    {
        int ls = Math.Max(2, (int)Math.Round(2 * u));
        // legs sit inside the top's outline: find the corners of the inscribed rectangle
        double ix = L / 2.0, iz = Wd / 2.0;
        if (topShape == 4 || topShape == 5) { ix *= 0.66; iz *= 0.66; }
        else if (topShape == 3) ix -= Wd * 0.3;
        int lx = (int)Math.Floor(ix) - ls - 1, lz = (int)Math.Floor(iz) - ls - 1;
        switch (legs)
        {
            case 2: // turned legs: bulbs and rings
            case 1:
                {
                    foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 })
                        {
                            int x = sx < 0 ? -lx - 1 : lx - ls + 1, z = sz < 0 ? -lz - 1 : lz - ls + 1;
                            for (int y = b; y < y0; y++)
                            {
                                int g = 0;
                                if (legs == 2)
                                {
                                    double t = (y - b) / (double)Math.Max(1, y0 - b);
                                    g = (t > 0.25 && t < 0.45) || t > 0.85 ? 1 : 0;
                                }
                                Box(x - g, y, z - g, x + ls + g, y + 1, z + ls + g, LEG);
                            }
                        }
                    // apron under the top
                    int ap = Math.Max(1, (int)Math.Round(u));
                    if (kind != 6 && y0 - b > 6)
                    {
                        Box(-lx, y0 - ap, -lz - 1, lx, y0, -lz, LEG); Box(-lx, y0 - ap, lz, lx, y0, lz + 1, LEG);
                        Box(-lx - 1, y0 - ap, -lz, -lx, y0, lz, LEG); Box(lx, y0 - ap, -lz, lx + 1, y0, lz, LEG);
                    }
                    break;
                }
            case 3: Pedestal(0, b, y0, u); break;
            case 4:
                {
                    int off = (int)Math.Round(L * 0.3);
                    Pedestal(-off, b, y0, u); Pedestal(off, b, y0, u);
                    break;
                }
            case 5: // trestle: a T at each end and a stretcher between
                {
                    int ex = lx - 1;
                    foreach (int s in new[] { -1, 1 })
                    {
                        int x = s < 0 ? -ex - ls : ex;
                        Box(x, b, -lz - 1, x + ls, b + 2, lz + 1, LEG);
                        Box(x, y0 - 2, -lz - 1, x + ls, y0, lz + 1, LEG);
                        Box(x, b, -ls / 2 - 1, x + ls, y0, ls / 2 + 1, LEG);
                    }
                    Box(-ex, b + (y0 - b) / 3, -1, ex, b + (y0 - b) / 3 + 2, 1, LEG);
                    break;
                }
            case 6: // sled: Z-shaped metal frames at the ends
                {
                    int ex = Math.Max(2, (int)Math.Floor(L / 2.0) - 3);
                    foreach (int s in new[] { -1, 1 })
                    {
                        int x = s * ex - (s > 0 ? ls : 0);
                        for (int z = -lz - 1; z <= lz; z++)
                        {
                            Set(x, b, z, ls, 1, LEG);
                            Set(x, y0 - 1, z, ls, 1, LEG);
                        }
                        // the diagonal of the Z
                        int h = y0 - 1 - b;
                        for (int k = 0; k <= h; k++)
                        {
                            int z = (int)Math.Round(-lz - 1 + (2 * lz + 1) * (k / (double)h));
                            Set(x, b + k, z, ls, 2, LEG);
                        }
                    }
                    break;
                }
            case 7: // solid side panels (waterfall), plus a back panel for desks
                {
                    int ex = (int)Math.Floor(L / 2.0) - 1;
                    int pt = Math.Max(1, (int)Math.Round(1.5 * u));
                    int pz = (int)Math.Floor(Wd / 2.0) - 1;
                    Box(-ex - 1, b, -pz, -ex - 1 + pt, y0, pz + 1, LEG);
                    Box(ex + 1 - pt, b, -pz, ex + 1, y0, pz + 1, LEG);
                    if (kind == 4 || kind == 5 || kind == 3)
                    {
                        // modesty / front panel along the back side (z > 0); executive desks get a pattern
                        Box(-ex - 1, b + (kind == 3 ? 0 : 2), pz - pt + 1, ex + 1, y0, pz + 1, kind == 5 ? EDGE : LEG);
                        if (kind == 5) Meander(-ex + 1, ex - 1, b + 3, y0 - 1, pz + 1);
                        if (kind == 3) Box(-ex - 1, b, pz + 1, ex + 1, b + 1, pz + 3, DRAWER);   // foot rail
                    }
                    if (kind == 4 || kind == 5)
                    {
                        // drawer pedestal on the right
                        int dw = Math.Max(6, L / 4);
                        Box(ex + 1 - pt - dw, b, -pz, ex + 1 - pt, y0, pz + 1, LEG);
                        int n = Math.Max(2, (y0 - b) / 4);
                        for (int i = 1; i < n; i++)
                        {
                            int yy = b + (y0 - b) * i / n;
                            Box(ex + 1 - pt - dw, yy, -pz - 1, ex + 1 - pt, yy + 1, -pz, DRAWER);
                        }
                        for (int i = 0; i < n; i++)
                        {
                            int yy = b + (y0 - b) * i / n + Math.Max(1, (y0 - b) / n / 2);
                            Box(ex + 1 - pt - dw / 2 - 1, yy, -pz - 1, ex + 1 - pt - dw / 2 + 1, yy + 1, -pz, EDGE);
                        }
                    }
                    break;
                }
            case 8: // hairpin: thin V legs, a lower glass shelf for coffee tables
                {
                    foreach (int sx in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 })
                        {
                            int x = sx < 0 ? -lx : lx - 1, z = sz < 0 ? -lz : lz - 1;
                            for (int y = b; y < y0; y++) { shape.Set(x, y, z, LEG); }
                            Box(x - 1, b, z - 1, x + 2, b + 1, z + 2, LEG);
                        }
                    if (kind == 2) { Box(-lx, b + (y0 - b) / 3, -lz, lx, b + (y0 - b) / 3 + 1, lz, EDGE); }
                    break;
                }
        }
    }

    private void Set(int x, int y, int z, int w, int h, byte c) => Box(x, y, z, x + w, y + h, z + 1, c);

    private void Pedestal(int cx, int b, int y0, double u)
    {
        double r = Math.Max(1.5, 2.2 * u);
        double foot = Math.Min(Math.Min(L, Wd) * 0.32, Math.Max(4, 8 * u));
        for (int y = b; y < y0; y++)
        {
            double t = (y - b) / (double)Math.Max(1, y0 - b);
            double rr = t < 0.12 ? foot * (1 - t / 0.12) + r * (t / 0.12) : r * (t > 0.85 ? 1.3 : 1);
            for (int x = (int)(cx - rr - 1); x <= cx + rr + 1; x++)
                for (int z = (int)(-rr - 1); z <= rr + 1; z++)
                {
                    double dx = x + 0.5 - cx, dz = z + 0.5;
                    if (dx * dx + dz * dz <= rr * rr) shape.Set(x, y, z, LEG);
                }
        }
    }

    /// <summary>Greek key band on the front of an executive desk (at z = zf, facing +z).</summary>
    private void Meander(int x0, int x1, int y0, int y1, int zf)
    {
        int h = Math.Min(6, y1 - y0);
        if (h < 4) return;
        int yb = y0 + (y1 - y0 - h) / 2;
        for (int x = x0; x < x1; x++)
        {
            int k = (x - x0) % 6;
            for (int y = yb; y < yb + h; y++)
            {
                int ly = y - yb;
                bool on = ly == 0 || ly == h - 1 ? false : (k == 0 && ly >= 1) || (ly == h - 2 && k <= 4) || (k == 4 && ly >= 2 && ly <= h - 2) || (ly == 2 && k >= 2 && k <= 4) || (k == 2 && ly == 3);
                if (on) shape.Set(x, y, zf, TOP);
            }
        }
    }

    // ------------------------------------------------------------------ seating

    /// <summary>Chair positions (front centre of the seat) and the direction to the table, in radians.</summary>
    private List<(double x, double z, double ang)> SeatPlaces(int n, int style, double u)
    {
        var list = new List<(double, double, double)>();
        if (n <= 0 || style == 7) return list;
        double tuck = style == 6 ? -1 : style == 4 ? 0 : Math.Max(2, 3 * u);
        if (kind == 4 || kind == 5)
        {
            // one or more desk chairs on the front side (-z)
            for (int i = 0; i < n; i++) list.Add(((i + 0.5) * L / n - L / 2.0 - (n == 1 ? L * 0.1 : 0), -Wd / 2.0 + tuck, Math.PI / 2));
            return list;
        }
        if (kind == 3)
        {
            // stools on the customer side (-z)
            for (int i = 0; i < n; i++) list.Add(((i + 0.5) * L / n - L / 2.0, -Wd / 2.0 - 2, Math.PI / 2));
            return list;
        }
        if (topShape == 4 || topShape == 5)
        {
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n + Math.PI / 2;
                double ex = Math.Cos(a) * L / 2.0, ez = Math.Sin(a) * Wd / 2.0;
                double len = Math.Sqrt(ex * ex + ez * ez);
                double px = ex - ex / len * tuck, pz = ez - ez / len * tuck;
                list.Add((px, pz, Math.Atan2(-ez, -ex)));
            }
            return list;
        }
        // rectangle-like: one at each end for six or more (and for any odd count), the rest along the sides
        int ends = n >= 6 || (n % 2 == 1 && n >= 3) ? (n % 2 == 1 ? 1 : 2) : 0;
        if (n == 1) ends = 0;
        int sides = n - ends;
        int a1 = (sides + 1) / 2, a2 = sides / 2;
        double span = L - (topShape == 3 ? Wd : Wd * 0.2);
        for (int i = 0; i < a1; i++) list.Add(((i + 0.5) * span / a1 - span / 2, -Wd / 2.0 + tuck, Math.PI / 2));
        for (int i = 0; i < a2; i++) list.Add(((i + 0.5) * span / a2 - span / 2, Wd / 2.0 - tuck, -Math.PI / 2));
        if (ends >= 1) list.Add((-L / 2.0 + tuck, 0, 0));
        if (ends >= 2) list.Add((L / 2.0 - tuck, 0, Math.PI));
        return list;
    }

    /// <summary>
    /// Builds a chair in its own frame (u across, v from the front edge of the seat backwards, y up) and
    /// stamps it into the world at (px, pz) turned so that its front faces the angle ang.
    /// </summary>
    private void Chair(double px, double pz, double ang, int style, int b, double u)
    {
        var vox = new Dictionary<(int, int, int), byte>();
        void Put(int a, int y, int c, byte col) { vox[(a, y, c)] = col; }
        void B(int a0, int y0, int c0, int a1, int y1, int c1, byte col) { for (int a = a0; a < a1; a++) for (int y = y0; y < y1; y++) for (int c = c0; c < c1; c++) Put(a, y, c, col); }

        int cw = (int)Math.Round((style == 4 ? 8 : style == 5 ? 14 : 12) * u), cd = (int)Math.Round((style == 4 ? 8 : style == 5 ? 13 : 11) * u);
        int sh = style == 4 ? Math.Max(4, H - (int)Math.Round(6 * u)) : style == 6 ? 1 : Math.Max(3, (int)Math.Round(H * 0.6));
        int bh = style == 4 ? 0 : sh + (int)Math.Round(11 * u);
        int h = cw / 2;
        int lw = Math.Max(1, (int)Math.Round(u));
        switch (style)
        {
            case 1: // ladder-back: four legs, a seat, rear legs run up into the back with slats
                foreach (int a in new[] { -h, h - lw }) { B(a, 0, 0, a + lw, sh - 1, lw, CFRAME); B(a, 0, cd - lw, a + lw, bh, cd, CFRAME); }
                B(-h, sh - 1, 0, h, sh, cd, CSEAT);
                for (int y = sh + 3; y < bh - 1; y += 3) B(-h + lw, y, cd - lw, h - lw, y + 2, cd, CFRAME);
                B(-h, bh - 1, cd - lw, h, bh, cd, CFRAME);
                B(-h, 2, 0, -h + lw, 3, cd, CFRAME); B(h - lw, 2, 0, h, 3, cd, CFRAME);   // side stretchers
                break;
            case 2: // upholstered: short dark legs, padded seat and a tall rounded back
                foreach (int a in new[] { -h + 1, h - 1 - lw }) foreach (int c in new[] { 1, cd - 1 - lw }) B(a, 0, c, a + lw, sh - 3, c + lw, CFRAME);
                B(-h, sh - 3, 0, h, sh, cd, CSEAT);
                for (int y = sh; y < bh; y++)
                {
                    double t = (y - sh) / (double)Math.Max(1, bh - sh);
                    int inset = t > 0.8 ? (int)Math.Round((t - 0.8) * 5 * h * 0.5) : 0;
                    int lean = (int)(t * 2);
                    B(-h + inset, y, cd - 3 + lean, h - inset, y + 1, cd + lean, CSEAT);
                }
                break;
            case 3: // office: five-star base on casters, gas lift, seat, curved back, arms
                {
                    int cy = sh - 2;
                    double r = Math.Max(3, cw * 0.45);
                    for (int k = 0; k < 5; k++)
                    {
                        double a = k * 2 * Math.PI / 5;
                        for (double t = 0; t <= r; t += 0.5) Put((int)Math.Floor(Math.Cos(a) * t), 1, (int)Math.Floor(cd / 2.0 + Math.Sin(a) * t), CFRAME);
                        Put((int)Math.Floor(Math.Cos(a) * r), 0, (int)Math.Floor(cd / 2.0 + Math.Sin(a) * r), CFRAME);
                    }
                    B(-1, 1, cd / 2 - 1, 1, cy, cd / 2 + 1, CFRAME);
                    B(-h, cy, 0, h, sh, cd, CSEAT);
                    for (int y = sh; y < bh; y++)
                    {
                        double t = (y - sh) / (double)Math.Max(1, bh - sh);
                        int inset = (int)Math.Round(Math.Sin(t * Math.PI) * -1 + (t > 0.75 ? (t - 0.75) * 8 : 0));
                        B(-h + 1 + Math.Max(0, inset), y, cd - 2 + (int)(t * 2), h - 1 - Math.Max(0, inset), y + 1, cd + (int)(t * 2), CSEAT);
                    }
                    B(-h - 1, sh + 3, 2, -h, sh + 4, cd - 2, CFRAME); B(h, sh + 3, 2, h + 1, sh + 4, cd - 2, CFRAME);
                    B(-h - 1, sh, cd / 2, -h, sh + 3, cd / 2 + 1, CFRAME); B(h, sh, cd / 2, h + 1, sh + 3, cd / 2 + 1, CFRAME);
                    break;
                }
            case 4: // bar stool: round seat, four legs, a footrest ring
                {
                    double r = cw / 2.0;
                    for (int a = -h; a < h; a++) for (int c = 0; c < cd; c++)
                        {
                            double da = a + 0.5, dc = c + 0.5 - cd / 2.0;
                            if (da * da + dc * dc <= r * r) { Put(a, sh - 1, c, CSEAT); Put(a, sh - 2, c, CSEAT); }
                        }
                    foreach (int a in new[] { -h + 1, h - 2 }) foreach (int c in new[] { 1, cd - 2 }) B(a, 0, c, a + 1, sh - 2, c + 1, CFRAME);
                    int fr = sh / 3;
                    B(-h + 1, fr, 1, h - 1, fr + 1, 2, CFRAME); B(-h + 1, fr, cd - 2, h - 1, fr + 1, cd - 1, CFRAME);
                    B(-h + 1, fr, 1, -h + 2, fr + 1, cd - 1, CFRAME); B(h - 2, fr, 1, h - 1, fr + 1, cd - 1, CFRAME);
                    break;
                }
            case 5: // armchair: a padded box with arms and back
                {
                    B(-h, 0, 0, h, 2, cd, CFRAME);
                    B(-h + 2, 2, 0, h - 2, sh, cd - 3, CSEAT);
                    B(-h, 2, 0, -h + 2, sh + 5, cd, CFRAME); B(h - 2, 2, 0, h, sh + 5, cd, CFRAME);
                    B(-h, 2, cd - 3, h, bh, cd, CFRAME);
                    break;
                }
            case 6: // floor cushion
                B(-h, 0, 0, h, 2, cd, CSEAT);
                Put(0, 2, cd / 2, CFRAME);
                break;
        }
        // stamp, turned: local +v points away from the table
        double fx = Math.Cos(ang), fz = Math.Sin(ang);   // towards the table
        double rx = -fz, rz = fx;                         // local +u
        int R = cw + cd + 2;
        int y0 = b;
        for (int x = (int)Math.Floor(px) - R; x <= (int)Math.Ceiling(px) + R; x++)
            for (int z = (int)Math.Floor(pz) - R; z <= (int)Math.Ceiling(pz) + R; z++)
            {
                double dx = x + 0.5 - px, dz = z + 0.5 - pz;
                double lu = dx * rx + dz * rz, lv = -(dx * fx + dz * fz);
                int a = (int)Math.Floor(lu), c = (int)Math.Floor(lv);
                for (int y = 0; y < bh + 2 || y < sh + 6; y++)
                    if (vox.TryGetValue((a, y, c), out byte col)) shape.Set(x, y + y0, z, col);
            }
    }

    private void PicnicBenches(int b, double u)
    {
        int bw = Math.Max(4, (int)Math.Round(6 * u));
        int sh = Math.Max(3, (int)Math.Round(H * 0.6));
        int gap = Math.Max(2, (int)Math.Round(3 * u));
        foreach (int s in new[] { -1, 1 })
        {
            int z0 = s < 0 ? -Wd / 2 - gap - bw : Wd / 2 + gap, z1 = z0 + bw;
            for (int z = z0; z < z1; z += 3) Box(-L / 2, b + sh - 1, z, L / 2, b + sh, Math.Min(z1, z + 2), TOP);
            // cross bearers joining the benches to the table legs
            foreach (int x in new[] { -L / 2 + 4, L / 2 - 6 }) Box(x, b + sh - 2, s < 0 ? z0 : -Wd / 2, x + 2, b + sh - 1, s < 0 ? Wd / 2 : z1, LEG);
        }
        // A-frames
        foreach (int x in new[] { -L / 2 + 4, L / 2 - 6 })
            for (int y = b; y < H + b - 1; y++)
            {
                double t = (y - b) / (double)(H - 1);
                int zz = (int)Math.Round((Wd / 2.0 + gap + bw * 0.5) * (1 - t));
                Box(x, y, zz - 1, x + 2, y + 1, zz + 1, LEG);
                Box(x, y, -zz - 1, x + 2, y + 1, -zz + 1, LEG);
            }
    }

    // ------------------------------------------------------------------ things on the table

    private void Disc(double cx, int y, double cz, double r, byte c)
    {
        for (int x = (int)Math.Floor(cx - r); x <= cx + r; x++)
            for (int z = (int)Math.Floor(cz - r); z <= cz + r; z++)
            {
                double dx = x + 0.5 - cx, dz = z + 0.5 - cz;
                if (dx * dx + dz * dz <= r * r) shape.Set(x, y, z, c);
            }
    }

    private void Things(int ty, double u, int b)
    {
        switch (kind)
        {
            case 4: case 5:
                {
                    // monitor(s) at the back, keyboard and mouse in front, computer on the floor, desk lamp
                    int mw = (int)Math.Round(Math.Min(L * 0.4, 16 * u)), mh = (int)Math.Round(10 * u);
                    int mz = Wd / 2 - 4;
                    int n = L >= 56 ? 2 : 1;
                    for (int i = 0; i < n; i++)
                    {
                        int cx = n == 1 ? 0 : (i == 0 ? -mw / 2 - 1 : mw / 2 + 1);
                        Box(cx - 2, ty, mz - 1, cx + 2, ty + 1, mz + 2, MON);
                        Box(cx - 1, ty + 1, mz, cx + 1, ty + 3, mz + 1, MON);
                        Box(cx - mw / 2, ty + 3, mz - 1, cx + mw / 2, ty + 3 + mh, mz + 1, MON);
                        Box(cx - mw / 2 + 1, ty + 4, mz - 1, cx + mw / 2 - 1, ty + 2 + mh, mz, SCREEN);
                    }
                    int kw = (int)Math.Round(12 * u), kz = -Wd / 2 + 3;
                    for (int x = -kw / 2; x < kw / 2; x++) for (int z = kz; z < kz + 4; z++) shape.Set(x, ty, z, (x + z) % 2 == 0 ? KEYS : MON);
                    Box(kw / 2 + 2, ty, kz + 1, kw / 2 + 4, ty + 1, kz + 3, MON);
                    // tower under the desk on the left
                    int tx = -L / 2 + 3;
                    Box(tx, b, -Wd / 2 + 4, tx + (int)Math.Round(5 * u), b + (int)Math.Round(11 * u), Wd / 2 - 2, CASE);
                    shape.Set(tx + 2, b + (int)Math.Round(9 * u), -Wd / 2 + 3, LIGHT);
                    // lamp on the left back corner
                    int lx = -L / 2 + 4, lz = Wd / 2 - 4;
                    Box(lx - 1, ty, lz - 1, lx + 2, ty + 1, lz + 2, MON);
                    for (int y = ty + 1; y < ty + (int)Math.Round(8 * u); y++) shape.Set(lx + (y - ty) / 4, y, lz, MON);
                    int hy = ty + (int)Math.Round(8 * u);
                    Box(lx + 1, hy, lz - 1, lx + 5, hy + 2, lz + 2, MON);
                    Box(lx + 2, hy - 1, lz, lx + 4, hy, lz + 1, LIGHT);
                    break;
                }
            case 3:
                {
                    // hanging lamps over the counter and a pair of glasses
                    int ceiling = ty + (int)Math.Round(22 * u);
                    int n = Math.Max(1, L / 24);
                    for (int i = 0; i < n; i++)
                    {
                        int x = (int)Math.Round((i + 0.5) * L / n - L / 2.0);
                        for (int y = ty + (int)Math.Round(12 * u); y < ceiling; y++) shape.Set(x, y, 0, LEG);
                        int sy = ty + (int)Math.Round(9 * u);
                        Box(x - 1, sy, -1, x + 2, sy + 3, 2, MON);
                        shape.Set(x, sy - 1, 0, LIGHT);
                    }
                    foreach (int x in new[] { -3, 3 }) for (int y = ty; y < ty + 3; y++) shape.Set(x, y, -2, CUP);
                    break;
                }
            case 2:
                {
                    // a book and a cup
                    Box(-4, ty, -2, 2, ty + 1, 3, POT); Box(-3, ty + 1, -1, 1, ty + 2, 2, DISH);
                    for (int y = ty; y < ty + 2; y++) shape.Set(4, y, 1, CUP);
                    break;
                }
            case 6:
                {
                    // tea set: a pot and cups
                    Disc(0.5, ty, 0.5, 2.2, POT); Disc(0.5, ty + 1, 0.5, 2.2, POT); Disc(0.5, ty + 2, 0.5, 1.2, POT);
                    foreach (var (x, z) in new[] { (-5, -3), (5, 3), (-5, 3), (5, -3) }) { shape.Set(x, ty, z, CUP); }
                    break;
                }
            case 7: break;
            default:
                {
                    // vase with a plant in the middle
                    double r = Math.Max(1.5, 2 * u);
                    int vh = (int)Math.Round(4 * u);
                    for (int y = ty; y < ty + vh; y++) Disc(0.5, y, 0.5, r * (y == ty + vh - 1 ? 0.8 : 1), POT);
                    double pr = Math.Max(2.5, 4 * u);
                    double cy = ty + vh + pr * 0.6;
                    for (int x = (int)(-pr - 1); x <= pr + 1; x++)
                        for (int z = (int)(-pr - 1); z <= pr + 1; z++)
                            for (int y = ty + vh; y < ty + vh + pr * 1.6; y++)
                            {
                                double dx = x + 0.5 - 0.5, dz = z + 0.5 - 0.5, dy = (y + 0.5 - cy) * 1.2;
                                if (dx * dx + dy * dy + dz * dz <= pr * pr && ((x * 7 + y * 13 + z * 5) & 3) != 0) shape.Set(x, y, z, PLANT);
                            }
                    break;
                }
        }
    }

    // ------------------------------------------------------------------ colors

    private void SetPalette(string wood, string fabric)
    {
        byte[] t, e, l;
        switch (wood)
        {
            case "Oak": t = new byte[] { 180, 138, 88 }; break;
            case "Dark": t = new byte[] { 74, 52, 38 }; break;
            case "White": t = new byte[] { 230, 230, 226 }; break;
            case "Black": t = new byte[] { 36, 36, 40 }; break;
            case "Marble": t = new byte[] { 222, 222, 218 }; break;
            case "Glass": t = new byte[] { 176, 200, 206 }; break;
            default: t = new byte[] { 120, 84, 52 }; break;
        }
        e = wood == "Marble" ? new byte[] { 160, 160, 156 } : wood == "Glass" ? new byte[] { 120, 124, 128 } : Mul(t, 0.82);
        l = wood == "Marble" || wood == "Glass" || wood == "White" ? new byte[] { 40, 40, 44 } : Mul(t, 0.7);
        byte[] f;
        switch (fabric)
        {
            case "White": f = new byte[] { 226, 226, 222 }; break;
            case "Grey": f = new byte[] { 130, 132, 136 }; break;
            case "Black": f = new byte[] { 40, 40, 44 }; break;
            case "Green": f = new byte[] { 60, 110, 70 }; break;
            case "Red": f = new byte[] { 150, 40, 40 }; break;
            case "Blue": f = new byte[] { 50, 80, 140 }; break;
            default: f = new byte[] { 196, 176, 140 }; break;
        }
        shape.Palette[TOP] = C(t);
        shape.Palette[EDGE] = C(e);
        shape.Palette[LEG] = C(l);
        shape.Palette[CFRAME] = C(kind == 1 || kind == 4 || kind == 5 ? new byte[] { 46, 46, 50 } : Mul(t, 0.75));
        shape.Palette[CSEAT] = C(f);
        shape.Palette[CLOTH] = C(Mix(f, new byte[] { 240, 240, 236 }, fabric == "Beige" ? 0.5 : 0.25));
        shape.Palette[DISH] = C(new byte[] { 238, 238, 234 });
        shape.Palette[CUP] = C(new byte[] { 190, 214, 222 });
        shape.Palette[PLANT] = C(new byte[] { 60, 150, 70 });
        shape.Palette[POT] = C(new byte[] { 200, 196, 186 });
        shape.Palette[MON] = C(new byte[] { 40, 40, 44 });
        shape.Palette[SCREEN] = C(new byte[] { 20, 24, 30 });
        shape.Palette[KEYS] = C(new byte[] { 70, 70, 76 });
        shape.Palette[CASE] = C(new byte[] { 200, 200, 204 });
        shape.Palette[LIGHT] = C(new byte[] { 250, 222, 130 });
        shape.Palette[RUG] = C(new byte[] { 190, 182, 170 });
        shape.Palette[RUGB] = C(new byte[] { 140, 120, 100 });
        shape.Palette[DRAWER] = C(Mul(l, 0.7));
    }

    private static byte[] Mul(byte[] c, double k) => new[] { (byte)Math.Min(255, c[0] * k), (byte)Math.Min(255, c[1] * k), (byte)Math.Min(255, c[2] * k) };
    private static byte[] Mix(byte[] a, byte[] b, double t) => new[] { (byte)(a[0] + (b[0] - a[0]) * t), (byte)(a[1] + (b[1] - a[1]) * t), (byte)(a[2] + (b[2] - a[2]) * t) };
    private static byte[] C(byte[] c) => new byte[] { c[0], c[1], c[2], 255 };
}
