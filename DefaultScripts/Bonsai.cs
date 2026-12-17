using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Bonsai in a pot: classical styles (formal / informal upright, slanting, windswept, semi-cascade, cascade,
// literati, broom, twin trunk, forest planting), foliage as pine pads, juniper clouds, maple, sakura or
// azalea, glazed pots of several shapes, moss, stones, exposed roots, deadwood, optional stand.
//
// Coordinate system: X = pot length, Z = pot depth, Y = up. Front = -Z. Cascades fall to +X.
// Everything scales from the pot length ("size"); the other sizes have 0 = automatic.
//
// Palette: 1 pot, 2 pot rim and feet, 3 soil, 4 moss, 5 trunk, 6 branches, 7 foliage (lit), 8 foliage (shade),
//          9 flowers / accent leaves, 10 stones, 11 stand, 12 stand shelf, 13 roots, 14 deadwood
public class BonsaiGenerator : IShapeGenerator
{
    public string Name => "Bonsai";
    public string DisplayName => Lang.L("Bonsai", "Бонсай");
    public string Description => Lang.L(
        "Bonsai tree in a pot: upright, slanting, cascade, literati, broom, twin trunk or a forest planting; pine pads, juniper clouds, maple, sakura or azalea; pot shapes, moss, stones, roots, a stand. Each part has its own color.",
        "Бонсай в горшке: прямой, наклонный, каскад, бундзинги, метла, двойной ствол или лесная посадка; подушки сосны, облака можжевельника, клён, сакура или азалия; формы горшков, мох, камни, корни, подставка. Каждый элемент своим цветом.");

    private static readonly string[] Styles = { "Informal upright", "Formal upright", "Slanting", "Windswept", "Semi-cascade", "Cascade", "Literati", "Broom", "Twin trunk", "Forest" };
    private static readonly string[] StylesRu = { "Неформальный (моёги)", "Формальный прямой (тёккан)", "Наклонный (сякан)", "Ветреный (фукинагаси)", "Полукаскад (хан-кэнгай)", "Каскад (кэнгай)", "Литератор (бундзинги)", "Метла (хокидати)", "Двойной ствол (сокан)", "Лес (ёсэ-уэ)" };
    private static readonly string[] Foliages = { "Pine pads", "Juniper clouds", "Maple green", "Maple autumn", "Sakura", "Azalea" };
    private static readonly string[] FoliagesRu = { "Подушки сосны", "Облака можжевельника", "Клён зелёный", "Клён осенний", "Сакура", "Азалия" };
    private static readonly string[] Pots = { "Rectangle", "Oval", "Round", "Square", "Hexagon", "Slab", "Cascade pot" };
    private static readonly string[] PotsRu = { "Прямоугольный", "Овальный", "Круглый", "Квадратный", "Шестигранный", "Плоский поднос", "Высокий (для каскада)" };
    private static readonly string[] Glazes = { "Dark grey", "Brown clay", "Terracotta", "Black", "Blue glaze", "Green glaze", "Cream glaze" };
    private static readonly string[] GlazesRu = { "Тёмно-серый", "Коричневая глина", "Терракота", "Чёрный", "Синяя глазурь", "Зелёная глазурь", "Кремовая глазурь" };
    private static readonly string[] Stands = { "None", "Low slab", "Table" };
    private static readonly string[] StandsRu = { "Нет", "Низкая дощечка", "Столик с полкой" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "size", Label = Lang.L("Pot length", "Длина горшка"), Default = 14, Min = 6, Max = 16384 },
        new ShapeParameter { Id = "style", Label = Lang.L("Style", "Стиль"), Default = "Informal upright",
                             Type = ParameterType.Dropdown, DropdownValues = Styles, DropdownLabels = Lang.L(Styles, StylesRu) },
        new ShapeParameter { Id = "foliage", Label = Lang.L("Foliage", "Листва"), Default = "Pine pads",
                             Type = ParameterType.Dropdown, DropdownValues = Foliages, DropdownLabels = Lang.L(Foliages, FoliagesRu) },
        new ShapeParameter { Id = "height", Label = Lang.L("Tree height (0 = auto)", "Высота дерева (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "trunk", Label = Lang.L("Trunk thickness (0 = auto)", "Толщина ствола (0 = авто)"), Default = 0, Min = 0, Max = 8192 },
        new ShapeParameter { Id = "branches", Label = Lang.L("Branches / trees in forest", "Ветвей / деревьев в лесу"), Default = 5, Min = 0, Max = 24 },
        new ShapeParameter { Id = "padSize", Label = Lang.L("Foliage size, %", "Размер кроны, %"), Default = 100, Min = 30, Max = 250 },
        new ShapeParameter { Id = "density", Label = Lang.L("Foliage density, %", "Густота листвы, %"), Default = 100, Min = 10, Max = 100 },
        new ShapeParameter { Id = "pot", Label = Lang.L("Pot shape", "Форма горшка"), Default = "Rectangle",
                             Type = ParameterType.Dropdown, DropdownValues = Pots, DropdownLabels = Lang.L(Pots, PotsRu) },
        new ShapeParameter { Id = "glaze", Label = Lang.L("Pot color", "Цвет горшка"), Default = "Dark grey",
                             Type = ParameterType.Dropdown, DropdownValues = Glazes, DropdownLabels = Lang.L(Glazes, GlazesRu) },
        new ShapeParameter { Id = "potHeight", Label = Lang.L("Pot height (0 = auto)", "Высота горшка (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "rim", Label = Lang.L("Pot rim", "Бортик горшка"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "feet", Label = Lang.L("Pot feet", "Ножки горшка"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "moss", Label = Lang.L("Moss", "Мох"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "stones", Label = Lang.L("Stones", "Камни"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "roots", Label = Lang.L("Exposed roots", "Корни наружу"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "deadwood", Label = Lang.L("Deadwood (jin)", "Сухие ветви (дзин)"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "stand", Label = Lang.L("Stand", "Подставка"), Default = "None",
                             Type = ParameterType.Dropdown, DropdownValues = Stands, DropdownLabels = Lang.L(Stands, StandsRu) },
        new ShapeParameter { Id = "mirror", Label = Lang.L("Mirror", "Зеркально"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "seed", Label = Lang.L("Variant (seed)", "Вариант (зерно)"), Default = 1, Min = 0, Max = 9999 },
    };

    private const byte POT = 1, RIM = 2, SOIL = 3, MOSS = 4, TRUNK = 5, BRANCH = 6, LEAF = 7, SHADE = 8, FLOWER = 9,
        STONE = 10, STAND = 11, SHELF = 12, ROOT = 13, DEAD = 14;

    private struct V { public double X, Y, Z; public V(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V operator +(V a, V b) => new V(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new V(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double k) => new V(a.X * k, a.Y * k, a.Z * k);
        public double Len => Math.Sqrt(X * X + Y * Y + Z * Z); }

    private GeneratedShape shape;
    private Random rng;
    private int potShape, W, D, wall, potTop, groundY, sx;   // sx = mirror sign
    private int foliage;
    private double density, branchW;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        W = GeneratorTools.Clamp(p.GetInt("size", 14), 6, 16384);
        int style = Math.Max(0, Array.IndexOf(Styles, p.GetString("style", "Informal upright")));
        foliage = Math.Max(0, Array.IndexOf(Foliages, p.GetString("foliage", "Pine pads")));
        potShape = Math.Max(0, Array.IndexOf(Pots, p.GetString("pot", "Rectangle")));
        int glaze = Math.Max(0, Array.IndexOf(Glazes, p.GetString("glaze", "Dark grey")));
        int standType = Math.Max(0, Array.IndexOf(Stands, p.GetString("stand", "None")));
        bool rim = p.GetBool("rim", true), feet = p.GetBool("feet", true), moss = p.GetBool("moss", true);
        bool stones = p.GetBool("stones", false), roots = p.GetBool("roots", true), dead = p.GetBool("deadwood", false);
        sx = p.GetBool("mirror", false) ? -1 : 1;
        int nb = GeneratorTools.Clamp(p.GetInt("branches", 5), 0, 24);
        double padK = GeneratorTools.Clamp(p.GetInt("padSize", 100), 30, 250) / 100.0;
        density = GeneratorTools.Clamp(p.GetInt("density", 100), 10, 100) / 100.0;
        rng = new Random(GeneratorTools.Clamp(p.GetInt("seed", 1), 0, 9999) * 7919 + 17);

        double u = W / 14.0;

        D = potShape == 2 || potShape == 3 || potShape == 4 || potShape == 6 ? W : Math.Max(4, (int)Math.Round(W * (potShape == 5 ? 0.62 : potShape == 1 ? 0.64 : 0.56)));
        int potH = p.GetInt("potHeight", 0);
        // a forest wants a shallow pot, a cascade pot is a bit taller than wide
        if (potH <= 0) potH = potShape == 6 ? (int)Math.Round(W * 0.9) : potShape == 5 || style == 9 ? Math.Max(1, (int)Math.Round(W * 0.09)) : Math.Max(3, (int)Math.Round(W * (potShape == 2 || potShape == 3 || potShape == 4 ? 0.3 : 0.25)));
        potH = Math.Min(potH, 16384);
        wall = Math.Max(1, (int)Math.Round(u * 0.8));
        int feetH = feet && potShape != 5 ? Math.Max(1, (int)Math.Round(u)) : 0;

        int treeH = p.GetInt("height", 0);
        if (treeH <= 0) treeH = (int)Math.Round(W * (style == 6 ? 1.45 : style == 9 ? 1.05 : style == 5 ? 1.25 : style == 4 ? 1.0 : style == 7 ? 1.0 : 0.95));
        treeH = GeneratorTools.Clamp(treeH, 4, 16384);
        double trunkW = p.GetInt("trunk", 0);
        if (trunkW <= 0) trunkW = Math.Max(1, Math.Round(W / (style == 6 ? 11.0 : style == 9 ? 13.0 : style == 5 || style == 4 ? 5.5 : 7.0)));
        branchW = Math.Max(1, trunkW * 0.4);

        double crownR = treeH * 0.3 * padK;
        GeneratorTools.CheckVoxelBudget((long)((double)W * D * (potH + 2) + Math.Max((double)W * W * treeH * 0.5 * padK * padK, crownR * crownR * crownR + trunkW * trunkW * treeH * 0.4)));

        shape = GeneratedShape.Sparse();
        SetPalette(glaze);

        // ---- stand
        int standH = 0;
        int margin = Math.Max(1, (int)Math.Round(u * 1.2));
        int hx = W / 2 + margin + (rim ? 1 : 0), hz = D / 2 + margin + (rim ? 1 : 0);
        if (standType == 1)
        {
            int t = Math.Max(1, (int)Math.Round(u * 0.8));
            int f = Math.Max(1, (int)Math.Round(u * 0.6));
            int fw = Math.Max(1, (int)Math.Round(u * 1.2));
            foreach (int ex in new[] { -1, 1 }) foreach (int ez in new[] { -1, 1 })
                Box(ex < 0 ? -hx + 1 : hx - 1 - fw, 0, ez < 0 ? -hz + 1 : hz - 1 - fw, ex < 0 ? -hx + 1 + fw : hx - 1, f, ez < 0 ? -hz + 1 + fw : hz - 1, STAND);
            Box(-hx, f, -hz, hx, f + t, hz, SHELF);
            standH = f + t;
        }
        else if (standType == 2)
        {
            int legH = Math.Max(4, (int)Math.Round(W * (style == 5 ? 1.2 : 0.7)));
            int leg = Math.Max(1, (int)Math.Round(u * 1.4));
            int t = Math.Max(1, (int)Math.Round(u * 1.1));
            foreach (int ex in new[] { -1, 1 }) foreach (int ez in new[] { -1, 1 })
                Box(ex < 0 ? -hx : hx - leg, 0, ez < 0 ? -hz : hz - leg, ex < 0 ? -hx + leg : hx, legH + t, ez < 0 ? -hz + leg : hz, STAND);
            int shelfY = Math.Max(1, legH / 3);
            int st = Math.Max(1, t - 1);
            Box(-hx + leg, shelfY, -hz + leg, hx - leg, shelfY + st, hz - leg, SHELF);
            Box(-hx, legH, -hz, hx, legH + t, hz, STAND);
            // apron under the top
            int ap = Math.Max(1, (int)Math.Round(u));
            Box(-hx + leg, legH - ap, -hz, hx - leg, legH, -hz + 1, STAND);
            Box(-hx + leg, legH - ap, hz - 1, hx - leg, legH, hz, STAND);
            standH = legH + t;
        }
        groundY = 0;

        // ---- pot
        int baseY = standH;
        if (feetH > 0)
        {
            int fs = Math.Max(1, (int)Math.Round(u * 1.2));
            double fx = W / 2.0 - wall - fs / 2.0 - 0.5, fz = D / 2.0 - wall - fs / 2.0 - 0.5;
            if (potShape == 1 || potShape == 2 || potShape == 4) { fx *= 0.72; fz *= 0.72; }
            foreach (int ex in new[] { -1, 1 }) foreach (int ez in new[] { -1, 1 })
            {
                int cx = (int)Math.Floor(ex * fx - fs / 2.0 + 0.5), cz = (int)Math.Floor(ez * fz - fs / 2.0 + 0.5);
                Box(cx, baseY, cz, cx + fs, baseY + feetH, cz + fs, RIM);
            }
        }
        int y0 = baseY + feetH;
        potTop = y0 + potH - 1;
        for (int y = y0; y <= potTop; y++)
        {
            bool top = y == potTop;
            int grow = top && rim ? 1 : 0;
            // slightly tapered body: the bottom row is one voxel smaller (round, oval, cascade pots)
            int shrink = y == y0 && potH >= 3 && potShape != 5 ? 1 : 0;
            for (int x = -W / 2 - 2; x <= W / 2 + 2; x++)
                for (int z = -D / 2 - 2; z <= D / 2 + 2; z++)
                {
                    if (!InPot(x, z, grow - shrink)) continue;
                    bool inner = InPot(x, z, -wall);
                    byte c = !inner ? (top && rim ? RIM : POT) : SOIL;
                    shape.Set(x, y, z, c);
                }
        }
        // soil surface with moss, a small mound in the middle
        int soilY = potTop;
        for (int x = -W / 2; x <= W / 2; x++)
            for (int z = -D / 2; z <= D / 2; z++)
            {
                if (!InPot(x, z, -wall)) continue;
                bool m = moss && Smooth(x, z, Math.Max(2.0, u * 2.5), 3) < 0.6;
                shape.Set(x, soilY, z, m ? MOSS : SOIL);
                double r = Math.Sqrt((x + 0.5) * (x + 0.5) / (W * W * 0.04) + (z + 0.5) * (z + 0.5) / (D * D * 0.05));
                if (r < 1.0 && Noise(x, z, 5) < 0.85 && potShape != 6 && style != 9) shape.Set(x, soilY + 1, z, m ? MOSS : SOIL);
                else if (moss && Noise(x, z, 7) < 0.08) shape.Set(x, soilY + 1, z, MOSS);
            }
        int treeBase = soilY + 1;

        if (stones)
        {
            int n = style == 9 ? 3 : 2;
            for (int i = 0; i < n; i++)
            {
                double sxp = (rng.NextDouble() * 0.6 + 0.15) * (i % 2 == 0 ? -1 : 1) * W / 2.0;
                double szp = (rng.NextDouble() - 0.5) * D * 0.5;
                double r = Math.Max(1.0, u * (1.0 + rng.NextDouble() * 0.8));
                Blob(new V(sxp, treeBase, szp), r * 1.2, r * 0.8, r, STONE, 0.15);
            }
        }

        // ---- trees
        if (style == 9)
        {
            int n = Math.Max(2, nb);
            var spots = new List<(double x, double z, double h)>();
            for (int i = 0; i < n; i++)
            {
                double f = n == 1 ? 0.5 : i / (double)(n - 1);
                // tallest tree off-centre, the others shorter towards the ends, staggered in depth
                double x = (f - 0.5) * (W - 3 * wall - 2) + (rng.NextDouble() - 0.5) * 1.5 * u;
                double z = ((i % 3) - 1) * D * 0.2 + (rng.NextDouble() - 0.5) * u;
                double d = Math.Abs(f - 0.38);
                double h = treeH * (1.0 - d * 0.9) * (0.85 + rng.NextDouble() * 0.2);
                spots.Add((x, z, Math.Max(4, h)));
            }
            spots.Sort((a, b) => b.h.CompareTo(a.h));
            foreach (var s in spots)
            {
                double tw = Math.Max(1, Math.Round(trunkW * s.h / treeH));
                var pts = new List<V> { new V(s.x, treeBase - 1, s.z), new V(s.x + (rng.NextDouble() - 0.5) * u, treeBase + s.h * 0.5, s.z),
                    new V(s.x + (rng.NextDouble() - 0.5) * u * 1.4, treeBase + s.h, s.z + (rng.NextDouble() - 0.5) * u) };
                var path = Spline(pts);
                Tube(path, t => tw * (1 - t) + Math.Max(1, tw * 0.5) * t, TRUNK);
                int k = Math.Max(1, (int)Math.Round(s.h / (treeH / 3.0)));
                for (int b = 0; b < k; b++)
                {
                    double t = 0.55 + 0.3 * b / Math.Max(1, k);
                    var at = At(path, t);
                    double ang = (b % 2 == 0 ? 0 : Math.PI) + (rng.NextDouble() - 0.5);
                    double L = Math.Max(1.5, s.h * 0.22 * (1 - 0.3 * b / Math.Max(1, k)));
                    Branch(at, ang, L, 0.0, padK * 0.8, 1);
                }
                var top = path[path.Count - 1];
                Pad(top + new V(0, 0.5, 0), Math.Max(1.5, s.h * 0.17 * padK), Math.Max(1.5, s.h * 0.15 * padK), 0, 0);
            }
            if (roots) Roots(new V(spots[0].x, treeBase, spots[0].z), trunkW, W * 0.18);
            return shape;
        }

        double hw = W / 2.0;
        var ctrl = new List<V>();
        double side = sx;
        switch (style)
        {
            case 1: // formal upright
                ctrl.Add(new V(0, 0, 0)); ctrl.Add(new V(0.02 * treeH, 0.4 * treeH, 0)); ctrl.Add(new V(-0.02 * treeH, 0.75 * treeH, 0)); ctrl.Add(new V(0, treeH, 0));
                break;
            case 2: // slanting
                ctrl.Add(new V(-0.18 * W * side, 0, 0)); ctrl.Add(new V(-0.08 * W * side, 0.3 * treeH, 0)); ctrl.Add(new V(0.18 * treeH * side, 0.65 * treeH, 0.03 * treeH)); ctrl.Add(new V(0.36 * treeH * side, 0.92 * treeH, 0));
                break;
            case 3: // windswept
                ctrl.Add(new V(-0.22 * W * side, 0, 0)); ctrl.Add(new V(-0.1 * W * side, 0.3 * treeH, 0)); ctrl.Add(new V(0.25 * treeH * side, 0.6 * treeH, 0)); ctrl.Add(new V(0.55 * treeH * side, 0.78 * treeH, 0));
                break;
            case 4: // semi-cascade: up, then out over the rim, ends about at rim height
                ctrl.Add(new V(-0.1 * W * side, 0, 0)); ctrl.Add(new V(0, 0.45 * treeH, 0)); ctrl.Add(new V((hw * 0.7) * side, 0.5 * treeH, 0.03 * W));
                ctrl.Add(new V((hw + 0.3 * treeH) * side, 0.22 * treeH, 0)); ctrl.Add(new V((hw + 0.55 * treeH) * side, 0.05 * treeH, 0));
                break;
            case 5: // cascade: up a little, over the rim and down below the pot
                {
                    double drop = treeBase - (standType == 2 ? standH * 0.45 : standType == 1 ? Math.Max(groundY + 2, treeBase - treeH * 1.3) : groundY + 2);
                    drop = Math.Max(drop, treeH * 0.6);
                    ctrl.Add(new V(-0.1 * W * side, 0, 0)); ctrl.Add(new V(0, 0.3 * treeH, 0)); ctrl.Add(new V(hw * 0.6 * side, 0.38 * treeH, 0.02 * W));
                    ctrl.Add(new V((hw + 0.15 * treeH) * side, 0.05 * treeH, 0)); ctrl.Add(new V((hw + 0.3 * treeH) * side, -drop * 0.55, -0.03 * W));
                    ctrl.Add(new V((hw + 0.38 * treeH) * side, -drop, 0));
                    break;
                }
            case 6: // literati: tall, thin and wandering
                ctrl.Add(new V(-0.05 * W * side, 0, 0)); ctrl.Add(new V(0.12 * treeH * side, 0.3 * treeH, 0.02 * treeH)); ctrl.Add(new V(-0.04 * treeH * side, 0.6 * treeH, -0.03 * treeH));
                ctrl.Add(new V(0.14 * treeH * side, 0.85 * treeH, 0)); ctrl.Add(new V(0.08 * treeH * side, treeH, 0));
                break;
            case 7: // broom: straight to the crown
                ctrl.Add(new V(0, 0, 0)); ctrl.Add(new V(0, 0.42 * treeH, 0));
                break;
            default: // informal upright (and twin trunk): an S curve
                ctrl.Add(new V(0, 0, 0)); ctrl.Add(new V(0.17 * treeH * side, 0.25 * treeH, 0.04 * treeH)); ctrl.Add(new V(-0.1 * treeH * side, 0.55 * treeH, -0.04 * treeH));
                ctrl.Add(new V(0.08 * treeH * side, 0.8 * treeH, 0)); ctrl.Add(new V(0, treeH, 0));
                break;
        }
        for (int i = 0; i < ctrl.Count; i++) ctrl[i] = ctrl[i] + new V(0, treeBase - 1, 0);
        var trunk = Spline(ctrl);
        double tipW = style == 7 ? trunkW * 0.8 : Math.Max(1, trunkW * 0.35);
        // nebari: a flared base
        Tube(trunk, t => t < 0.06 ? trunkW + (0.06 - t) / 0.06 * Math.Max(0.6, trunkW * 0.35) : trunkW * (1 - t) + tipW * t, TRUNK);
        if (roots) Roots(trunk[0] + new V(0, 1, 0), trunkW, W * 0.22);

        if (style == 8)
        {
            // second, smaller trunk from the same base, leaning the other way
            var c2 = new List<V> { trunk[0] + new V(-trunkW * 0.7 * side, 0, 0.3), new V(-(0.1 * treeH + trunkW) * side, treeBase + 0.28 * treeH, 0.04 * treeH),
                new V(-0.2 * treeH * side, treeBase + 0.5 * treeH, 0.02 * treeH), new V(-0.27 * treeH * side, treeBase + 0.68 * treeH, 0) };
            var t2 = Spline(c2);
            double w2 = Math.Max(1, trunkW * 0.7);
            Tube(t2, t => w2 * (1 - t) + Math.Max(1, w2 * 0.4) * t, TRUNK);
            double away = side > 0 ? Math.PI : 0;
            for (int b = 0; b < Math.Max(1, nb / 2); b++)
            {
                double t = 0.55 + 0.35 * b / Math.Max(1, nb / 2);
                Branch(At(t2, t), away + (b % 2 == 0 ? 0.0 : 0.6 * side), treeH * 0.25 * (1 - 0.3 * t), 0, padK * 0.85, 1);
            }
            Pad(t2[t2.Count - 1] + new V(0, 0.5, 0), treeH * 0.17 * padK, treeH * 0.15 * padK, 0, 0);
        }

        if (style == 7)
        {
            // broom: many branches fanning up to a domed crown
            var top = trunk[trunk.Count - 1];
            int n = Math.Max(4, nb + 3);
            for (int i = 0; i < n; i++)
            {
                double a = i * 2 * Math.PI / n + rng.NextDouble() * 0.4;
                double r = treeH * 0.32;
                var end = top + new V(Math.Cos(a) * r, treeH * (0.32 + rng.NextDouble() * 0.12), Math.Sin(a) * r * 0.8);
                var mid = top + new V(Math.Cos(a) * r * 0.35, treeH * 0.18, Math.Sin(a) * r * 0.3);
                Tube(Spline(new List<V> { top, mid, end }), t => Math.Max(1, trunkW * 0.6 * (1 - t) + 1 * t), BRANCH);
            }
            // umbrella crown: wide and flat, loose underneath so the fan of branches shows
            Foliage(top + new V(0, treeH * 0.4, 0), treeH * 0.52 * padK, treeH * 0.3 * padK, treeH * 0.44 * padK, 0, 0.45, 0.8);
        }
        else if (style == 5 || style == 4)
        {
            // crown above the pot, then pads along the falling trunk
            var crown = At(trunk, style == 5 ? 0.22 : 0.3);
            Pad(crown + new V(0, Math.Max(1, trunkW * 0.5), 0), W * 0.24 * padK, W * 0.2 * padK, 0, 0);
            int n = Math.Max(1, nb);
            for (int i = 0; i < n; i++)
            {
                double t = 0.45 + 0.5 * i / Math.Max(1, n - 1 + 0.0001) * (n == 1 ? 0 : 1);
                if (n == 1) t = 0.75;
                var at = At(trunk, Math.Min(0.96, t));
                double ang = (i % 2 == 0 ? -0.5 : 0.5) * Math.PI;   // to the front and the back
                double L = W * 0.4 * (1 - 0.25 * i / Math.Max(1, n));
                Branch(at, ang, L, -0.15, padK * 1.15, 1);
            }
            Pad(trunk[trunk.Count - 1] + new V(0, 0.5, 0), W * 0.32 * padK, W * 0.28 * padK, 0, 0);
        }
        else
        {
            double lo = style == 6 ? 0.72 : style == 3 ? 0.35 : 0.3, hi = style == 6 ? 0.9 : 0.86;
            int n = style == 6 ? Math.Min(nb, 3) : nb;
            // classical order: first branch left or right, then the other side, then a back branch
            double[] order = { 0, Math.PI, Math.PI * 0.5, 0.15 * Math.PI, Math.PI * 0.85, -0.35 * Math.PI };
            for (int i = 0; i < n; i++)
            {
                double t = n == 1 ? (lo + hi) / 2 : lo + (hi - lo) * i / (n - 1);
                var at = At(trunk, t);
                double ang = order[i % order.Length] + (rng.NextDouble() - 0.5) * 0.5;
                if (sx < 0) ang = Math.PI - ang;
                if (style == 3) ang = (sx > 0 ? 0 : Math.PI) + (i % 2 == 0 ? -0.6 : 0.6) * (0.4 + rng.NextDouble() * 0.5);
                double L = treeH * (style == 6 ? 0.22 : 0.42) * (1 - 0.55 * i / Math.Max(1, n)) * (0.85 + rng.NextDouble() * 0.25);
                Branch(at, ang, L, style == 3 ? 0.05 : -0.08, padK, style == 3 ? 1.6 : 1);
            }
            var tip = trunk[trunk.Count - 1];
            double ar = treeH * (style == 6 ? 0.2 : 0.22) * padK;
            Pad(tip + new V(0, 0.5, 0), Math.Max(1.5, ar * (style == 3 ? 1.3 : 1)), Math.Max(1.5, ar * 0.9), style == 3 ? (sx > 0 ? 0 : Math.PI) : 0, style == 3 ? 1 : 0);
        }

        if (dead)
        {
            // a bleached spike above the apex and a stripe of bare wood up the trunk
            var tip = trunk[trunk.Count - 1];
            var jin = new List<V> { tip, tip + new V(0.05 * treeH * sx, 0.12 * treeH, 0), tip + new V(-0.03 * treeH * sx, 0.22 * treeH, 0.02 * treeH) };
            Tube(Spline(jin), t => Math.Max(1, tipW * (1 - t)), DEAD, true);
            for (int i = 0; i < trunk.Count; i++)
            {
                double t = i / (double)(trunk.Count - 1);
                if (t < 0.1 || t > 0.8) continue;
                var q = trunk[i];
                double w = trunkW * (1 - t) + tipW * t;
                int x = (int)Math.Floor(q.X), y = (int)Math.Floor(q.Y), z = (int)Math.Floor(q.Z - w / 2.0 + 0.5) - 0;
                if (shape.Get(x, y, z) == TRUNK) shape.Set(x, y, z, DEAD);
            }
        }
        return shape;
    }

    // ------------------------------------------------------------------ parts

    private void Branch(V from, double ang, double L, double droop, double padK, double stretch)
    {
        if (L < 1) return;
        var dir = new V(Math.Cos(ang), 0, Math.Sin(ang));
        var mid = from + dir * (L * 0.5) + new V(0, L * (droop - 0.02), 0);
        var end = from + dir * L + new V(0, L * (droop + 0.12), 0);
        var path = Spline(new List<V> { from, mid, end });
        double bw = Math.Min(branchW, Math.Max(1, L / 6));
        Tube(path, t => bw * (1 - t) + 1 * t, BRANCH);
        // a twig to the side halfway
        if (L > 6)
        {
            var side = new V(-dir.Z, 0, dir.X) * (rng.Next(2) == 0 ? 1 : -1);
            var a = At(path, 0.55);
            var tw = a + side * (L * 0.25) + dir * (L * 0.15) + new V(0, L * 0.05, 0);
            Tube(Spline(new List<V> { a, tw }), t => Math.Max(1, bw * 0.6 * (1 - t)), BRANCH);
            if (L > 14) Pad(tw + new V(0, 0.5, 0), L * 0.22 * padK, L * 0.18 * padK, ang, 0);
        }
        double ra = Math.Max(1.5, L * 0.5 * padK * stretch), rc = Math.Max(1.5, L * 0.38 * padK);
        Pad(end + new V(0, 0.5, 0), ra, rc, ang, 0);
    }

    /// <summary>A foliage pad: flat dome for pine, rounder cloud for juniper / azalea, loose crown for maple / sakura.</summary>
    private void Pad(V c, double ra, double rc, double ang, int unused)
    {
        double ry;
        switch (foliage)
        {
            case 0: ry = Math.Max(1.0, Math.Min(ra, rc) * 0.42); break;
            case 1: case 5: ry = Math.Max(1.2, Math.Min(ra, rc) * 0.62); break;
            default: ry = Math.Max(1.2, Math.Min(ra, rc) * 0.7); break;
        }
        Foliage(c, ra, ry, rc, ang, foliage == 0 ? 0.35 : foliage == 1 || foliage == 5 ? 0.55 : 0.8);
    }

    private void Foliage(V c, double ra, double ry, double rc, double ang, double below, double fill = 1.0)
    {
        double ca = Math.Cos(ang), sa = Math.Sin(ang);
        double R = Math.Max(ra, rc) + 1;
        int x0 = (int)Math.Floor(c.X - R), x1 = (int)Math.Ceiling(c.X + R);
        int z0 = (int)Math.Floor(c.Z - R), z1 = (int)Math.Ceiling(c.Z + R);
        int yb = (int)Math.Floor(c.Y - ry * below), yt = (int)Math.Ceiling(c.Y + ry);
        bool sparse = foliage >= 2 && foliage <= 4;
        var cells = new List<(int, int, int)>();
        var set = new HashSet<(int, int, int)>();
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                for (int y = yb; y <= yt; y++)
                {
                    double dx = x + 0.5 - c.X, dz = z + 0.5 - c.Z, dy = y + 0.5 - c.Y;
                    double a = dx * ca + dz * sa, b = -dx * sa + dz * ca;
                    double vy = dy >= 0 ? dy / ry : dy / Math.Max(0.6, ry * below);
                    double e = a * a / (ra * ra) + b * b / (rc * rc) + vy * vy;
                    // lumpy edge
                    double lim = 1.0 + (Noise3(x, y, z, 11) - 0.5) * 0.35;
                    if (e > lim) continue;
                    if (sparse && Noise3(x, y, z, 13) > 0.55 * density + 0.05 * (1 - e)) continue;
                    double dn = density * (dy < 0 ? fill : 1.0);
                    if (!sparse && dn < 1 && Noise3(x, y, z, 13) > dn) continue;
                    if (y <= groundY - 1 + 0) continue;
                    byte cur = shape.Get(x, y, z);
                    if (cur == POT || cur == RIM || cur == SOIL || cur == MOSS || cur == STAND || cur == SHELF || cur == STONE) continue;
                    cells.Add((x, y, z)); set.Add((x, y, z));
                }
        foreach (var (x, y, z) in cells)
        {
            byte col;
            double n = Noise3(x, y, z, 17);
            bool lit = !set.Contains((x, y + 1, z));
            switch (foliage)
            {
                case 2: col = n < 0.18 ? FLOWER : lit && n < 0.7 ? LEAF : SHADE; break;
                case 3: col = n < 0.3 ? FLOWER : n < 0.65 ? LEAF : SHADE; break;
                case 4: col = n < 0.1 ? FLOWER : n < 0.6 ? LEAF : SHADE; break;
                case 5: col = lit && n < 0.4 ? FLOWER : lit ? LEAF : SHADE; break;
                default: col = lit ? LEAF : SHADE; break;
            }
            shape.Set(x, y, z, col);
        }
    }

    private void Roots(V b, double tw, double reach)
    {
        int n = 5;
        for (int i = 0; i < n; i++)
        {
            double a = i * 2 * Math.PI / n + rng.NextDouble() * 0.7;
            double r = reach * (0.6 + rng.NextDouble() * 0.5);
            var end = b + new V(Math.Cos(a) * r, -1.2, Math.Sin(a) * r * D / W);
            var mid = b + new V(Math.Cos(a) * r * 0.45, -0.2, Math.Sin(a) * r * 0.45 * D / W);
            var path = Spline(new List<V> { b, mid, end });
            Tube(path, t => Math.Max(1, tw * 0.7 * (1 - t)), ROOT, false, true);
        }
    }

    private void Blob(V c, double rx, double ry, double rz, byte col, double rough)
    {
        for (int x = (int)Math.Floor(c.X - rx); x <= (int)Math.Ceiling(c.X + rx); x++)
            for (int z = (int)Math.Floor(c.Z - rz); z <= (int)Math.Ceiling(c.Z + rz); z++)
                for (int y = (int)Math.Floor(c.Y); y <= (int)Math.Ceiling(c.Y + ry); y++)
                {
                    double dx = (x + 0.5 - c.X) / rx, dy = (y + 0.5 - c.Y) / ry, dz = (z + 0.5 - c.Z) / rz;
                    if (dx * dx + dy * dy + dz * dz > 1 + (Noise3(x, y, z, 23) - 0.5) * rough * 2) continue;
                    shape.Set(x, y, z, col);
                }
    }

    // ------------------------------------------------------------------ geometry

    private bool InPot(int x, int z, int grow)
    {
        double cx = x + 0.5, cz = z + 0.5;
        double a = W / 2.0 + grow, b = D / 2.0 + grow;
        if (a <= 0.5 || b <= 0.5) return false;
        switch (potShape)
        {
            case 1: return cx * cx / (a * a) + cz * cz / (b * b) <= 1.0;
            case 2: return cx * cx + cz * cz <= a * a;
            case 4:
                {
                    // regular hexagon with points along X, measured by its apothem so walls keep their thickness
                    double ax = Math.Abs(cx), az = Math.Abs(cz);
                    double ap = W / 2.0 * 0.866 + grow;
                    return az <= ap && ax * 0.866 + az * 0.5 <= ap;
                }
            default:
                {
                    if (Math.Abs(cx) > a || Math.Abs(cz) > b) return false;
                    // cut corners for a softer rectangle
                    double k = Math.Max(0.0, Math.Min(a, b) * 0.12);
                    return Math.Abs(cx) + Math.Abs(cz) <= a + b - k;
                }
        }
    }

    private void Box(int x0, int y0, int z0, int x1, int y1, int z1, byte c) => shape.FillBox(x0, y0, z0, x1, y1, z1, c);

    private static List<V> Spline(List<V> cp)
    {
        var o = new List<V>();
        if (cp.Count == 1) { o.Add(cp[0]); return o; }
        for (int i = 0; i < cp.Count - 1; i++)
        {
            V p0 = cp[Math.Max(0, i - 1)], p1 = cp[i], p2 = cp[i + 1], p3 = cp[Math.Min(cp.Count - 1, i + 2)];
            int steps = Math.Max(2, (int)Math.Ceiling((p2 - p1).Len * 4));
            for (int s = 0; s < steps; s++)
            {
                double t = s / (double)steps, t2 = t * t, t3 = t2 * t;
                o.Add(p0 * (-0.5 * t3 + t2 - 0.5 * t) + p1 * (1.5 * t3 - 2.5 * t2 + 1) + p2 * (-1.5 * t3 + 2 * t2 + 0.5 * t) + p3 * (0.5 * t3 - 0.5 * t2));
            }
        }
        o.Add(cp[cp.Count - 1]);
        return o;
    }

    private static V At(List<V> path, double t) => path[Math.Max(0, Math.Min(path.Count - 1, (int)Math.Round(t * (path.Count - 1))))];

    /// <summary>Tapered tube along a dense path. Thin parts are square sections kept face-connected.</summary>
    private void Tube(List<V> path, Func<double, double> width, byte c, bool keep = false, bool under = false)
    {
        (int, int, int)? prev = null;
        V ball = path[0]; double ballR = 0;
        for (int i = 0; i < path.Count; i++)
        {
            double t = path.Count == 1 ? 0 : i / (double)(path.Count - 1);
            double w = Math.Max(1, width(t));
            var q = path[i];
            if (w < 2.6)
            {
                int n = Math.Max(1, (int)Math.Round(w));
                int bx = (int)Math.Floor(q.X - (n - 1) / 2.0), by = (int)Math.Floor(q.Y - (n - 1) / 2.0 * 0), bz = (int)Math.Floor(q.Z - (n - 1) / 2.0);
                if (prev.HasValue)
                {
                    var (px, py, pz) = prev.Value;
                    // step one axis at a time so the line stays face-connected
                    while (px != bx || py != by || pz != bz)
                    {
                        if (px != bx) px += Math.Sign(bx - px);
                        else if (py != by) py += Math.Sign(by - py);
                        else pz += Math.Sign(bz - pz);
                        Cube(px, py, pz, n, c, keep, under);
                    }
                }
                else Cube(bx, by, bz, n, c, keep, under);
                prev = (bx, by, bz);
            }
            else
            {
                double r = w / 2.0;
                for (int x = (int)Math.Floor(q.X - r); x <= (int)Math.Ceiling(q.X + r); x++)
                    for (int y = (int)Math.Floor(q.Y - r); y <= (int)Math.Ceiling(q.Y + r); y++)
                    {
                        double dx = x + 0.5 - q.X, dy = y + 0.5 - q.Y, left = r * r - dx * dx - dy * dy;
                        if (left < 0) continue;
                        double half = Math.Sqrt(left);
                        // the ball of the previous step is painted already: only what sticks out of it is new
                        int skip0 = int.MaxValue, skip1 = int.MinValue;
                        if (ballR > 0)
                        {
                            double ex = x + 0.5 - ball.X, ey = y + 0.5 - ball.Y, was = ballR * ballR - ex * ex - ey * ey;
                            if (was > 0) { was = Math.Sqrt(was); skip0 = (int)Math.Ceiling(ball.Z - was + 0.5); skip1 = (int)Math.Floor(ball.Z + was - 1.5); }
                        }
                        for (int z = (int)Math.Floor(q.Z - half - 0.5); z <= (int)Math.Ceiling(q.Z + half); z++)
                        {
                            if (z >= skip0 && z <= skip1) { z = skip1; continue; }
                            double dz = z + 0.5 - q.Z;
                            if (dx * dx + dy * dy + dz * dz <= r * r) Put(x, y, z, c, keep, under);
                        }
                    }
                ball = q; ballR = r;
                prev = ((int)Math.Floor(q.X), (int)Math.Floor(q.Y), (int)Math.Floor(q.Z));
            }
        }
    }

    private void Cube(int x, int y, int z, int n, byte c, bool keep, bool under)
    {
        for (int a = 0; a < n; a++) for (int b = 0; b < n; b++) for (int d = 0; d < n; d++) Put(x + a, y + b, z + d, c, keep, under);
    }

    private void Put(int x, int y, int z, byte c, bool keep, bool under)
    {
        if (y < groundY) return;
        byte cur = shape.Get(x, y, z);
        if (cur == POT || cur == RIM || cur == STAND || cur == SHELF) return;   // wood never cuts the pot
        if (keep && cur != 0 && cur != LEAF && cur != SHADE && cur != FLOWER) return;
        if (under && cur == TRUNK) return;
        shape.Set(x, y, z, c);
    }

    private static double Hash(int x, int y, int z, int s)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 + s * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }
    }
    private int salt;
    private double Noise(int x, int z, int s) => Hash(x, 0, z, s + salt);
    private double Noise3(int x, int y, int z, int s) => Hash(x, y, z, s + salt);

    /// <summary>Value noise over cells of the given size: patches instead of speckles.</summary>
    private double Smooth(int x, int z, double cell, int s)
    {
        double fx = x / cell, fz = z / cell;
        int ix = (int)Math.Floor(fx), iz = (int)Math.Floor(fz);
        double tx = fx - ix, tz = fz - iz;
        tx = tx * tx * (3 - 2 * tx); tz = tz * tz * (3 - 2 * tz);
        double a = Hash(ix, 0, iz, s + salt), b = Hash(ix + 1, 0, iz, s + salt), c = Hash(ix, 0, iz + 1, s + salt), d = Hash(ix + 1, 0, iz + 1, s + salt);
        return (a * (1 - tx) + b * tx) * (1 - tz) + (c * (1 - tx) + d * tx) * tz;
    }

    private void SetPalette(int glaze)
    {
        salt = rng.Next(1, 100000);
        byte[][] pots =
        {
            new byte[] { 77, 69, 59, 255 }, new byte[] { 110, 74, 50, 255 }, new byte[] { 176, 98, 62, 255 }, new byte[] { 30, 28, 36, 255 },
            new byte[] { 58, 92, 140, 255 }, new byte[] { 78, 116, 88, 255 }, new byte[] { 214, 204, 180, 255 }
        };
        var pc = pots[glaze];
        shape.Palette[POT] = pc;
        shape.Palette[RIM] = new byte[] { (byte)(pc[0] * 0.78), (byte)(pc[1] * 0.78), (byte)(pc[2] * 0.78), 255 };
        shape.Palette[SOIL] = new byte[] { 92, 70, 48, 255 };
        shape.Palette[MOSS] = new byte[] { 120, 138, 76, 255 };
        shape.Palette[TRUNK] = new byte[] { 121, 86, 58, 255 };
        shape.Palette[BRANCH] = new byte[] { 140, 104, 70, 255 };
        shape.Palette[STONE] = new byte[] { 150, 148, 140, 255 };
        shape.Palette[STAND] = new byte[] { 52, 40, 34, 255 };
        shape.Palette[SHELF] = new byte[] { 84, 60, 44, 255 };
        shape.Palette[ROOT] = new byte[] { 104, 74, 50, 255 };
        shape.Palette[DEAD] = new byte[] { 226, 222, 210, 255 };
        switch (foliage)
        {
            case 0: L(new byte[] { 120, 146, 92 }, new byte[] { 78, 104, 66 }, new byte[] { 150, 170, 110 }); break;
            case 1: L(new byte[] { 108, 140, 70 }, new byte[] { 70, 100, 52 }, new byte[] { 140, 160, 96 }); break;
            case 2: L(new byte[] { 118, 168, 70 }, new byte[] { 82, 128, 52 }, new byte[] { 170, 196, 90 }); break;
            case 3: L(new byte[] { 214, 110, 52 }, new byte[] { 168, 52, 40 }, new byte[] { 230, 176, 64 }); break;
            case 4: L(new byte[] { 238, 176, 196 }, new byte[] { 214, 132, 162 }, new byte[] { 250, 236, 240 }); break;
            default: L(new byte[] { 98, 138, 64 }, new byte[] { 64, 98, 48 }, new byte[] { 222, 82, 140 }); break;
        }
        // Maple and sakura look best with a darker, greyer bark.
        if (foliage >= 2 && foliage <= 4) shape.Palette[TRUNK] = new byte[] { 92, 74, 60, 255 };
    }

    private void L(byte[] lit, byte[] shade, byte[] flower)
    {
        shape.Palette[LEAF] = new byte[] { lit[0], lit[1], lit[2], 255 };
        shape.Palette[SHADE] = new byte[] { shade[0], shade[1], shade[2], 255 };
        shape.Palette[FLOWER] = new byte[] { flower[0], flower[1], flower[2], 255 };
    }
}
