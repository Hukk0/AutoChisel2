using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Fountains: classic tiered (bowls on balusters over a basin), pool with a tall plinth for a statue,
// wall fountain with a niche and spout, Japanese tsukubai, modern pool with jets, a cascade of stepped pools,
// birdbath. Basin shapes (round, octagon, square, quatrefoil), steps, paving, falling water curtains and jets.
// Water and falling water have their own colors, so a water or glass block can be assigned to them.
// The statue plinth is left flat on top for a statue model of your own.
//
// Coordinate system: X / Z = plan, Y = up; centred on x = 0, z = 0 (a wall fountain's wall is at +Z).
//
// Palette: 1 stone, 2 rim / trim, 3 basin inside, 4 water, 5 falling water and jets, 6 bronze,
//          7 paving A, 8 paving B, 9 moss / plants, 10 steps, 11 bamboo, 12 dark stone
public class FountainGenerator : IShapeGenerator
{
    public string Name => "Fountain";
    public string DisplayName => Lang.L("Fountain", "Фонтан");
    public string Description => Lang.L(
        "Fountain: classic tiered, pool with a statue plinth, wall fountain, Japanese tsukubai, modern jets, cascade or birdbath; basin shapes, steps, paving, water curtains and jets in their own colors.",
        "Фонтан: классический ярусный, бассейн с постаментом под статую, настенный, японский цукубаи, современный со струями, каскад или поилка для птиц; формы чаш, ступени, мощение, вода и струи отдельными цветами.");

    private static readonly string[] Styles = { "Tiered", "Statue pool", "Wall fountain", "Tsukubai", "Modern jets", "Cascade", "Birdbath" };
    private static readonly string[] StylesRu = { "Ярусный с чашами", "Бассейн с постаментом", "Настенный", "Цукубаи (японский)", "Современный со струями", "Каскад прудов", "Поилка для птиц" };
    private static readonly string[] Shapes = { "Round", "Octagon", "Square", "Quatrefoil" };
    private static readonly string[] ShapesRu = { "Круглый", "Восьмиугольный", "Квадратный", "Четырёхлистник" };
    private static readonly string[] Tops = { "Jet", "Pineapple", "Urn", "Sphere", "Obelisk", "Statue plinth" };
    private static readonly string[] TopsRu = { "Струя", "Ананас", "Урна", "Шар", "Обелиск", "Площадка под статую" };
    private static readonly string[] Stones = { "Light stone", "Sandstone", "Marble", "Granite", "Terracotta" };
    private static readonly string[] StonesRu = { "Светлый камень", "Песчаник", "Мрамор", "Гранит", "Терракота" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "style", Label = Lang.L("Type", "Тип"), Default = "Tiered",
                             Type = ParameterType.Dropdown, DropdownValues = Styles, DropdownLabels = Lang.L(Styles, StylesRu) },
        new ShapeParameter { Id = "size", Label = Lang.L("Basin size (0 = auto)", "Размер бассейна (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "shape", Label = Lang.L("Basin shape", "Форма бассейна"), Default = "Octagon",
                             Type = ParameterType.Dropdown, DropdownValues = Shapes, DropdownLabels = Lang.L(Shapes, ShapesRu) },
        new ShapeParameter { Id = "tiers", Label = Lang.L("Bowls / levels", "Чаш / уровней"), Default = 2, Min = 1, Max = 5 },
        new ShapeParameter { Id = "top", Label = Lang.L("Crowning", "Навершие"), Default = "Jet",
                             Type = ParameterType.Dropdown, DropdownValues = Tops, DropdownLabels = Lang.L(Tops, TopsRu) },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (0 = auto)", "Высота (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "steps", Label = Lang.L("Steps around", "Ступеней вокруг"), Default = 1, Min = 0, Max = 8 },
        new ShapeParameter { Id = "paving", Label = Lang.L("Paving around", "Мощение вокруг"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "water", Label = Lang.L("Water", "Вода"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "falls", Label = Lang.L("Falling water and jets", "Падающая вода и струи"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "stone", Label = Lang.L("Stone", "Камень"), Default = "Light stone",
                             Type = ParameterType.Dropdown, DropdownValues = Stones, DropdownLabels = Lang.L(Stones, StonesRu) },
    };

    private const byte STONE = 1, TRIM = 2, INNER = 3, WATER = 4, FALL = 5, BRONZE = 6, PAVE1 = 7, PAVE2 = 8, MOSS = 9, STEP = 10, BAMBOO = 11, DARK = 12;

    private GeneratedShape shape;
    private int basinShape;
    private bool water, falls;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int style = Math.Max(0, Array.IndexOf(Styles, p.GetString("style", "Tiered")));
        basinShape = Math.Max(0, Array.IndexOf(Shapes, p.GetString("shape", "Octagon")));
        int top = Math.Max(0, Array.IndexOf(Tops, p.GetString("top", "Jet")));
        int tiers = GeneratorTools.Clamp(p.GetInt("tiers", 2), 1, 5);
        int steps = GeneratorTools.Clamp(p.GetInt("steps", 1), 0, 8);
        bool paving = p.GetBool("paving", false);
        water = p.GetBool("water", true); falls = p.GetBool("falls", true);
        int[] ds = { 64, 128, 48, 32, 96, 64, 16 };
        int D = p.GetInt("size", 0); if (D <= 0) D = ds[style];
        D = GeneratorTools.Clamp(D, 8, 16384);
        int H = p.GetInt("height", 0);
        GeneratorTools.CheckVoxelBudget((long)D * D * Math.Max(8, D / 6) + (long)D * D * (H > 0 ? H : D) / 20);

        shape = GeneratedShape.Sparse();
        SetPalette(p.GetString("stone", "Light stone"));
        double R = D / 2.0;
        double u = Math.Max(1.0, D / 64.0);

        int y0 = 0;
        if (paving && style != 2)
        {
            int pr = (int)Math.Round(R + steps * 3 * u + 8 * u);
            int tile = Math.Max(2, (int)Math.Round(4 * u));
            for (int x = -pr; x < pr; x++) for (int z = -pr; z < pr; z++)
                    if (Dist(x + 0.5, z + 0.5, 0) <= pr) shape.Set(x, 0, z, ((Math.Floor((double)x / tile) + Math.Floor((double)z / tile)) % 2 == 0) ? PAVE1 : PAVE2);
            y0 = 1;
        }
        if (style != 2 && style != 3 && style != 6)
            for (int s = steps; s >= 1; s--)
            {
                double r = R + s * 3 * u;
                int sh = Math.Max(1, (int)Math.Round(1.5 * u));
                Prism(y0, y0 + (steps - s + 1) * sh, r, STEP, basinShape);
            }
        int baseY = y0 + steps * Math.Max(1, (int)Math.Round(1.5 * u));
        if (style == 2 || style == 3 || style == 6) baseY = y0;

        switch (style)
        {
            case 0: Tiered(baseY, R, tiers, top, H, u); break;
            case 1: StatuePool(baseY, R, top, H, u); break;
            case 2: WallFountain(baseY, R, tiers, H, u); break;
            case 3: Tsukubai(baseY, R, u); break;
            case 4: ModernJets(baseY, R, tiers, u); break;
            case 5: Cascade(baseY, R, tiers, u); break;
            case 6: Birdbath(baseY, R, H, u); break;
        }
        return shape;
    }

    // ------------------------------------------------------------------ shapes

    /// <summary>Normalised distance in the plan: equals the "radius" on the outline of the shape.</summary>
    private static double Dist(double x, double z, int shapeKind)
    {
        double ax = Math.Abs(x), az = Math.Abs(z);
        switch (shapeKind)
        {
            case 1: return Math.Max(Math.Max(ax, az), (ax + az) / 1.30656);   // octagon (sides tangent at r)
            case 2: return Math.Max(ax, az);
            case 3:
                {
                    // quatrefoil: four round lobes on the axes, pinched on the diagonals
                    double r0 = Math.Sqrt(x * x + z * z);
                    double ang = Math.Atan2(z, x);
                    double lobe = 0.86 + 0.14 * Math.Abs(Math.Cos(2 * ang));
                    return r0 / lobe;
                }
            default: return Math.Sqrt(x * x + z * z);
        }
    }

    /// <summary>A solid prism of the basin shape, radius r, between y0 and y1.</summary>
    private void Prism(int y0, int y1, double r, byte c, int sk, double cx = 0, double cz = 0, double inner = -1, byte? innerCol = null)
    {
        int b = (int)Math.Ceiling(r) + 1;
        for (int x = (int)Math.Floor(cx) - b; x <= (int)Math.Ceiling(cx) + b; x++)
            for (int z = (int)Math.Floor(cz) - b; z <= (int)Math.Ceiling(cz) + b; z++)
            {
                double d = Dist(x + 0.5 - cx, z + 0.5 - cz, sk);
                if (d > r) continue;
                bool inn = inner >= 0 && d <= inner;
                if (inn && innerCol == null) continue;
                for (int y = y0; y < y1; y++) shape.Set(x, y, z, inn ? innerCol.Value : c);
            }
    }

    /// <summary>Solid of revolution: radius r(t), t = 0..1 over y0..y1; shell &gt; 0 makes it a bowl wall.</summary>
    private void Lathe(int y0, int y1, Func<double, double> r, byte c, int sk = 0, double shell = 0)
    {
        int span = Math.Max(1, y1 - y0);
        for (int y = y0; y < y1; y++)
        {
            double R = r((y - y0 + 0.5) / span);
            if (R <= 0) continue;
            double inner = shell > 0 ? Math.Min(R - shell, Math.Min(y > y0 ? r((y - y0 - 0.5) / span) - 0.6 : R, y < y1 - 1 ? r((y - y0 + 1.5) / span) - 0.6 : R)) : -1;
            int b = (int)Math.Ceiling(R) + 1;
            for (int x = -b; x <= b; x++)
                for (int z = -b; z <= b; z++)
                {
                    double d = Dist(x + 0.5, z + 0.5, sk);
                    if (d > R || (shell > 0 && d <= inner)) continue;
                    shape.Set(x, y, z, c);
                }
        }
    }

    /// <summary>A basin: walls of thickness wt with a capping rim, a floor, water inside.</summary>
    private int Basin(int y0, double R, int wallH, double wt, int sk, bool waterIn = true)
    {
        Prism(y0, y0 + 1, R, STONE, sk);                                     // floor
        Prism(y0 + 1, y0 + wallH, R, STONE, sk, inner: R - wt);               // wall
        Prism(y0 + wallH, y0 + wallH + 1, R + 1, TRIM, sk, inner: R - wt - 0.5);   // rim with a small lip
        Prism(y0 + 1, y0 + 2, R - wt, INNER, sk);
        int wl = y0 + wallH - 1;
        if (water && waterIn) Prism(wl - 1, wl, R - wt, WATER, sk);
        return wl;   // the first empty layer above the water
    }

    /// <summary>Ring of falling water from radius r at height yTop down to yBottom, in streams.</summary>
    private void Curtain(double r, int yTop, int yBottom, double u, bool full = false)
    {
        if (!falls || yTop <= yBottom) return;
        double circ = 2 * Math.PI * r;
        int n = Math.Max(8, (int)(circ / (full ? 1.0 : 2.0)));
        for (int i = 0; i < n; i++)
        {
            if (!full && i % 2 == 1) continue;
            double a = 2 * Math.PI * i / n;
            for (int y = yBottom; y < yTop; y++)
            {
                // the stream leaves the rim outwards and falls nearly straight
                double t = (yTop - y) / (double)Math.Max(1, yTop - yBottom);
                double rr = r + 1.2 + Math.Sqrt(t) * 1.5 * u;
                shape.Set((int)Math.Floor(Math.Cos(a) * rr), y, (int)Math.Floor(Math.Sin(a) * rr), FALL);
            }
        }
    }

    private void Jet(double x, double z, int y0, int h, double spread)
    {
        if (!falls) return;
        for (int y = y0; y < y0 + h; y++) shape.Set((int)Math.Floor(x), y, (int)Math.Floor(z), FALL);
        // a little crown of spray at the top
        if (spread <= 0) return;
        int s = (int)Math.Ceiling(spread);
        for (int dx = -s; dx <= s; dx++)
            for (int dz = -s; dz <= s; dz++)
            {
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d > spread || ((dx * 3 + dz * 5) & 1) == 1) continue;
                int dy = (int)Math.Round(-d * d / Math.Max(1, spread));
                shape.Set((int)Math.Floor(x) + dx, y0 + h + dy, (int)Math.Floor(z) + dz, FALL);
            }
    }

    /// <summary>Baluster (vase-shaped column) from y0 to y1 with radius about r.</summary>
    private void Baluster(int y0, int y1, double r)
    {
        Lathe(y0, y1, t =>
        {
            if (t < 0.12) return r * 1.4;
            if (t < 0.2) return r * 0.8;
            if (t < 0.55) return r * (0.8 + 0.6 * Math.Sin((t - 0.2) / 0.35 * Math.PI * 0.5));
            if (t < 0.85) return r * (1.4 - 0.75 * (t - 0.55) / 0.3);
            return r * 1.25;
        }, STONE, 0);
    }

    private void Crown(int y, double r, int top, int H, double u)
    {
        switch (top)
        {
            case 1: // pineapple
                Lathe(y, y + (int)Math.Round(3 * u), t => r * 0.6, STONE);
                Lathe(y + (int)Math.Round(3 * u), y + (int)Math.Round(10 * u), t => r * (0.9 * Math.Sin(Math.PI * Math.Min(1, t * 0.9 + 0.1))) + 0.3, TRIM);
                for (int k = 0; k < 4; k++) shape.Set(k % 2 == 0 ? 0 : -1, y + (int)Math.Round(10 * u) + k / 2, 0, MOSS);
                break;
            case 2: // urn
                Lathe(y, y + (int)Math.Round(2 * u), t => r * 0.7, STONE);
                Lathe(y + (int)Math.Round(2 * u), y + (int)Math.Round(9 * u), t => r * (0.6 + 0.6 * Math.Sin(Math.PI * Math.Min(1, t * 1.1))), STONE, 0, 1.2);
                Lathe(y + (int)Math.Round(8 * u), y + (int)Math.Round(9 * u), t => r * 1.15, TRIM, 0, 1);
                if (water) Lathe(y + (int)Math.Round(7 * u), y + (int)Math.Round(8 * u), t => r * 0.9, WATER);
                break;
            case 3: // sphere
                Lathe(y, y + 1, t => r * 0.7, TRIM);
                double sr = r * 1.1;
                Lathe(y + 1, y + 1 + (int)Math.Round(2 * sr), t => Math.Sqrt(Math.Max(0, 1 - Math.Pow(2 * t - 1, 2))) * sr + 0.2, BRONZE);
                break;
            case 4: // obelisk
                {
                    int h = Math.Max(8, (int)Math.Round(H > 0 ? H * 0.3 : 20 * u));
                    Lathe(y, y + h, t => r * (1 - 0.6 * t), STONE, 2);
                    Lathe(y + h, y + h + Math.Max(2, h / 8), t => r * 0.4 * (1 - t) + 0.3, BRONZE, 2);
                    break;
                }
            case 5: // flat plinth for a statue
                Lathe(y, y + 1, t => r * 1.3, TRIM, 2);
                break;
            default:
                Lathe(y, y + (int)Math.Round(2 * u), t => r * 0.5, BRONZE);
                Jet(0, 0, y + (int)Math.Round(2 * u), (int)Math.Round(10 * u), 3 * u);
                Jet(-1, 0, y + (int)Math.Round(2 * u), (int)Math.Round(9 * u), 0);
                break;
        }
    }

    // ------------------------------------------------------------------ fountain types

    private void Tiered(int y0, double R, int tiers, int top, int H, double u)
    {
        int wallH = Math.Max(4, (int)Math.Round(R * 0.22));
        int wl = Basin(y0, R, wallH, Math.Max(2, 3 * u), basinShape);
        // stacked bowls on balusters, each smaller
        int y = y0 + 1;
        double stem = Math.Max(1.5, R * 0.09);
        int lastWater = wl;
        double prevR = R - 3 * u;
        int totalH = H > 0 ? H : (int)Math.Round(R * (0.9 + 0.35 * tiers));
        int perTier = Math.Max(6, (totalH - wallH) / (tiers + 1));
        for (int i = 0; i < tiers; i++)
        {
            double br = R * (i == 0 ? 0.5 : 0.5 * Math.Pow(0.62, i));
            br = Math.Max(3, br);
            int colTop = y + perTier;
            Baluster(y, colTop, stem * Math.Pow(0.85, i));
            int bh = Math.Max(3, (int)Math.Round(br * 0.4));
            // shallow bowl, flaring out, with a moulded lip
            Lathe(colTop, colTop + bh, t => stem * 1.2 + (br - stem * 1.2) * Math.Pow(t, 0.6), STONE, basinShape == 3 ? 3 : 0, 1.4);
            Lathe(colTop + bh, colTop + bh + 1, t => br + 0.8, TRIM, basinShape == 3 ? 3 : 0, 1.6);
            if (water) Lathe(colTop + bh - 1, colTop + bh, t => br - 1.4, WATER, basinShape == 3 ? 3 : 0);
            Curtain(br + 0.3, colTop + bh, lastWater, u, i == tiers - 1 && tiers > 1);
            lastWater = colTop + bh - 1;
            y = colTop + bh;
            prevR = br;
        }
        Crown(y, Math.Max(1.5, stem), top, H, u);
    }

    private void StatuePool(int y0, double R, int top, int H, double u)
    {
        // a wide low pool, an inner raised basin and a tall moulded plinth in the middle
        int wl = Basin(y0, R, Math.Max(3, (int)Math.Round(R * 0.09)), Math.Max(2, 3 * u), basinShape);
        double r2 = R * 0.38;
        int wl2 = Basin(y0, r2, Math.Max(5, (int)Math.Round(R * 0.15)), Math.Max(2, 3 * u), basinShape == 3 ? 1 : basinShape);
        double pr = R * 0.17;
        int ph = H > 0 ? H : (int)Math.Round(R * 0.85);
        int py = wl2 - 1;
        Prism(py, py + 2, pr + 2, TRIM, 2);
        Prism(py + 2, py + ph - 3, pr, STONE, 2);
        // fluting on the plinth faces
        for (int y = py + 4; y < py + ph - 5; y++)
            for (int k = -(int)pr + 2; k < pr - 2; k += 3)
                foreach (var (x, z) in new[] { (k, (int)Math.Ceiling(pr) - 1), (k, -(int)Math.Ceiling(pr)), ((int)Math.Ceiling(pr) - 1, k), (-(int)Math.Ceiling(pr), k) })
                    shape.Set(x, y, z, DARK);
        Prism(py + ph - 3, py + ph - 1, pr + 1.5, TRIM, 2);
        Prism(py + ph - 1, py + ph, pr + 2.5, TRIM, 2);
        // four spouts into the inner basin
        if (falls)
            for (int k = 0; k < 4; k++)
            {
                double a = k * Math.PI / 2;
                int sy = py + ph / 3;
                for (int s = 0; s <= (int)(r2 - pr - 2); s++)
                {
                    double d = pr + 1 + s;
                    int yy = sy - (int)Math.Round(s * s * 0.12);
                    if (yy < wl2) break;
                    shape.Set((int)Math.Floor(Math.Cos(a) * d), yy, (int)Math.Floor(Math.Sin(a) * d), FALL);
                }
                shape.Set((int)Math.Floor(Math.Cos(a) * (pr + 0.5)), sy, (int)Math.Floor(Math.Sin(a) * (pr + 0.5)), BRONZE);
            }
        Curtain(r2 + 0.5, wl2, wl, u, true);
        Crown(py + ph, pr * 0.8, top, H, u);
    }

    private void WallFountain(int y0, double R, int tiers, int H, double u)
    {
        int w = (int)Math.Round(R), wh = H > 0 ? H : (int)Math.Round(R * 1.6);
        int wt = Math.Max(3, (int)Math.Round(3 * u));
        int zb = (int)Math.Round(R * 0.15);
        // wall with a cornice and an arched niche
        shape.FillBox(-w, y0, zb, w, y0 + wh, zb + wt, STONE);
        shape.FillBox(-w - 1, y0 + wh, zb - 1, w + 1, y0 + wh + 2, zb + wt + 1, TRIM);
        int nw = (int)Math.Round(R * 0.45), nb = y0 + (int)Math.Round(wh * 0.25), nt = y0 + (int)Math.Round(wh * 0.8);
        for (int x = -nw; x < nw; x++)
            for (int y = nb; y < nt; y++)
            {
                double ax = (x + 0.5) / nw;
                int archTop = nt - nw + (int)Math.Round(Math.Sqrt(Math.Max(0, 1 - ax * ax)) * nw);
                if (y >= archTop) continue;
                shape.Set(x, y, zb, DARK);
            }
        // spout (a bronze mask) and the arc of water into the basin
        int sy = nb + (int)Math.Round((nt - nb) * 0.35);
        shape.FillBox(-2, sy - 1, zb - 2, 2, sy + 2, zb, BRONZE);
        // half basin in front of the wall
        double br = R * 0.75;
        int bh = Math.Max(4, (int)Math.Round(R * 0.25));
        for (int x = -(int)br - 1; x <= br + 1; x++)
            for (int z = -(int)br - 1; z < zb; z++)
            {
                double d = Dist(x + 0.5, z + 0.5 - zb, basinShape == 3 ? 0 : basinShape);
                if (d > br + 1) continue;
                bool wall = d > br - Math.Max(2, 2 * u);
                for (int y = y0; y < y0 + bh; y++) shape.Set(x, y, z, y == y0 || wall ? STONE : (y == y0 + bh - 2 && water ? WATER : (byte)0));
                if (wall || d > br) shape.Set(x, y0 + bh, z, TRIM);
                if (!wall && !(y0 + bh - 2 > y0) && water) shape.Set(x, y0 + 1, z, WATER);
            }
        if (falls)
        {
            int wl = y0 + bh - 2;
            for (int s = 0; ; s++)
            {
                int yy = sy - (int)Math.Round(s * s * 0.08);
                int z = zb - 3 - s;
                if (yy <= wl || z < zb - br) break;
                shape.Set(0, yy, z, FALL); shape.Set(-1, yy, z, FALL);
            }
        }
        // small side lion masks for a second tier
        if (tiers >= 2) foreach (int sx in new[] { -1, 1 }) shape.FillBox(sx * (nw + 4) - 1, sy, zb - 1, sx * (nw + 4) + 1, sy + 2, zb, BRONZE);
    }

    private void Tsukubai(int y0, double R, double u)
    {
        // low round stone basin, bamboo spout dripping into it, stones and moss around
        double br = R * 0.35;
        int bh = Math.Max(4, (int)Math.Round(R * 0.3));
        Lathe(y0, y0 + bh, t => br * (0.85 + 0.15 * Math.Sin(Math.PI * t)), STONE);
        Lathe(y0 + bh - Math.Max(2, bh / 3), y0 + bh, t => br * 0.55, INNER);
        if (water) Lathe(y0 + bh - 2, y0 + bh - 1, t => br * 0.55, WATER);
        for (int x = -(int)(br * 0.55) - 1; x <= br * 0.55 + 1; x++)
            for (int z = -(int)(br * 0.55) - 1; z <= br * 0.55 + 1; z++)
                if (Math.Sqrt((x + 0.5) * (x + 0.5) + (z + 0.5) * (z + 0.5)) <= br * 0.55) shape.Set(x, y0 + bh - 1, z, 0);
        // bamboo pipe from +X on two crossed supports
        int py = y0 + bh + (int)Math.Round(3 * u);
        int px0 = (int)Math.Round(br * 0.3), px1 = (int)Math.Round(R * 0.9);
        for (int x = px0; x < px1; x++) { shape.Set(x, py, 0, (x - px0) % 6 == 0 ? TRIM : BAMBOO); shape.Set(x, py, -1, BAMBOO); }
        foreach (int sx in new[] { (int)(px1 * 0.75) })
            for (int k = 0; k <= py - y0; k++) { shape.Set(sx + k / 3, y0 + k, 1, BAMBOO); shape.Set(sx - k / 3, y0 + k, 1, BAMBOO); }
        if (falls) for (int y = y0 + bh - 1; y < py; y++) shape.Set(px0, y, 0, FALL);
        // stones and moss on a pebble bed
        double gr = R * 0.95;
        for (int x = -(int)gr; x < gr; x++)
            for (int z = -(int)gr; z < gr; z++)
            {
                double d = Math.Sqrt((x + 0.5) * (x + 0.5) + (z + 0.5) * (z + 0.5));
                if (d > gr || d < br * 0.9) continue;
                shape.Set(x, y0, z, ((x * 7 + z * 13) & 7) < 2 ? MOSS : ((x + z) & 1) == 0 ? PAVE1 : PAVE2);
            }
        var stones = new[] { (-0.6, -0.4, 0.22), (0.1, -0.75, 0.18), (-0.75, 0.35, 0.16), (0.55, 0.6, 0.2) };
        foreach (var (sx, sz, sr) in stones)
        {
            double cx = sx * R, cz = sz * R, rr = sr * R;
            for (int x = (int)(cx - rr - 1); x <= cx + rr + 1; x++)
                for (int z = (int)(cz - rr - 1); z <= cz + rr + 1; z++)
                    for (int y = y0; y < y0 + rr; y++)
                    {
                        double dx = x + 0.5 - cx, dz = z + 0.5 - cz, dy = (y - y0 + 0.5) * 1.4;
                        if (dx * dx + dz * dz + dy * dy <= rr * rr) shape.Set(x, y, z, y >= y0 + rr * 0.6 - 1 && ((x + z) & 3) == 0 ? MOSS : DARK);
                    }
        }
    }

    private void ModernJets(int y0, double R, int tiers, double u)
    {
        int sk = basinShape;
        int wl = Basin(y0, R, Math.Max(3, (int)Math.Round(R * 0.08)), Math.Max(2, 2 * u), sk);
        // rings of jets, taller towards the middle
        int rings = Math.Max(1, tiers);
        for (int ring = 0; ring < rings; ring++)
        {
            double rr = (R - 4 * u) * (ring + 1) / (rings + 0.5);
            int n = Math.Max(4, (int)(2 * Math.PI * rr / Math.Max(4, 6 * u)));
            int h = (int)Math.Round((rings - ring) * 8 * u + 4 * u);
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                double x = Math.Cos(a) * rr, z = Math.Sin(a) * rr;
                shape.Set((int)Math.Floor(x), wl - 1, (int)Math.Floor(z), BRONZE);
                Jet(x, z, wl, h, 0);
            }
        }
        // a central sphere with a tall jet
        double sr = Math.Max(2, R * 0.1);
        Lathe(wl - 1, wl - 1 + (int)Math.Round(2 * sr), t => Math.Sqrt(Math.Max(0, 1 - Math.Pow(2 * t - 1, 2))) * sr + 0.2, BRONZE);
        Jet(0, 0, wl - 1 + (int)Math.Round(2 * sr), (int)Math.Round((rings + 2) * 8 * u), 3 * u);
    }

    private void Cascade(int y0, double R, int tiers, double u)
    {
        // square pools stepping down to the front (-z); water spills over each front edge as a sheet
        int n = Math.Max(2, tiers + 1);
        double w = R;
        double depth = R * 2 / n;
        int stepH = Math.Max(3, (int)Math.Round(R * 0.18));
        for (int i = 0; i < n; i++)
        {
            int zf = (int)Math.Round(-R + i * depth), zbk = (int)Math.Round(-R + (i + 1) * depth);
            int h = (i + 1) * stepH;
            int hw = (int)Math.Round(w * (1 - 0.12 * (n - 1 - i)));
            shape.FillBox(-hw, y0, zf, hw, y0 + h, zbk, STONE);
            shape.FillBox(-hw + 2, y0 + h - 2, zf + 2, hw - 2, y0 + h, zbk - (i == n - 1 ? 2 : 0), INNER);
            if (water) shape.FillBox(-hw + 2, y0 + h - 1, zf + 2, hw - 2, y0 + h, zbk - (i == n - 1 ? 2 : 0), WATER);
            shape.FillBox(-hw, y0 + h, zf, hw, y0 + h + 1, zf + 2, TRIM);
            shape.FillBox(-hw, y0 + h - 1, zf, -hw + 2, y0 + h + 1, zbk, TRIM);
            shape.FillBox(hw - 2, y0 + h - 1, zf, hw, y0 + h + 1, zbk, TRIM);
            if (i > 0 && falls)
            {
                // the sheet falling from this pool's front lip into the pool below
                int lw = Math.Max(2, hw / 3);
                for (int x = -lw; x < lw; x++)
                    for (int y = y0 + i * stepH; y < y0 + h; y++) shape.Set(x, y, zf - 1, FALL);
                shape.FillBox(-lw, y0 + h, zf, lw, y0 + h + 1, zf + 2, WATER);
            }
        }
        // the source: a spout in the back wall of the top pool
        int top = y0 + n * stepH;
        shape.FillBox(-(int)(w * 0.5), top, (int)R - 3, (int)(w * 0.5), top + stepH * 2, (int)R, STONE);
        shape.FillBox(-2, top + stepH, (int)R - 4, 2, top + stepH + 2, (int)R - 3, BRONZE);
        if (falls) for (int y = top; y < top + stepH; y++) { shape.Set(0, y, (int)R - 5, FALL); shape.Set(-1, y, (int)R - 5, FALL); }
    }

    private void Birdbath(int y0, double R, int H, double u)
    {
        int h = H > 0 ? H : (int)Math.Round(R * 1.4);
        Lathe(y0, y0 + 2, t => R * 0.55, STONE);
        Baluster(y0 + 2, y0 + h - 2, Math.Max(1.2, R * 0.16));
        Lathe(y0 + h - 2, y0 + h, t => R * (0.4 + 0.6 * t), STONE, 0, 1.2);
        Lathe(y0 + h, y0 + h + 1, t => R, TRIM, 0, 1.4);
        if (water) Lathe(y0 + h - 1, y0 + h, t => R - 1.4, WATER);
    }

    // ------------------------------------------------------------------ colors

    private void SetPalette(string stone)
    {
        byte[] s;
        switch (stone)
        {
            case "Sandstone": s = new byte[] { 206, 184, 140 }; break;
            case "Marble": s = new byte[] { 228, 228, 224 }; break;
            case "Granite": s = new byte[] { 110, 110, 112 }; break;
            case "Terracotta": s = new byte[] { 176, 104, 70 }; break;
            default: s = new byte[] { 178, 178, 170 }; break;
        }
        shape.Palette[STONE] = C(s);
        shape.Palette[TRIM] = C(Mul(s, 1.08));
        shape.Palette[INNER] = C(Mul(s, 0.7));
        shape.Palette[WATER] = C(new byte[] { 60, 120, 170 });
        shape.Palette[FALL] = C(new byte[] { 170, 210, 236 });
        shape.Palette[BRONZE] = C(new byte[] { 110, 120, 80 });
        shape.Palette[PAVE1] = C(new byte[] { 150, 146, 136 });
        shape.Palette[PAVE2] = C(new byte[] { 126, 122, 114 });
        shape.Palette[MOSS] = C(new byte[] { 90, 130, 64 });
        shape.Palette[STEP] = C(Mul(s, 0.88));
        shape.Palette[BAMBOO] = C(new byte[] { 150, 170, 80 });
        shape.Palette[DARK] = C(Mul(s, 0.6));
    }

    private static byte[] Mul(byte[] c, double k) => new[] { (byte)Math.Min(255, c[0] * k), (byte)Math.Min(255, c[1] * k), (byte)Math.Min(255, c[2] * k) };
    private static byte[] C(byte[] c) => new byte[] { c[0], c[1], c[2], 255 };
}
