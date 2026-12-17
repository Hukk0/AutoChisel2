using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Sofas and armchairs: straight, corner (L), U-shaped or with a chaise; seat and back cushions with seams,
// arm styles (box, rolled, track, sloped, carved wooden scroll, curved shell), back styles (cushions,
// tight, camelback, channel tufted, carved wooden crest), bases (legs, tapered legs, bun feet, skirt,
// plinth, wooden frame), button tufting, piping, throw pillows and bolsters.
//
// Coordinate system: X = length, Z = depth, Y = up. The seats face -Z (front).
//
// Palette: 1 body / back panel, 2 seat cushions, 3 back cushions, 4 arms, 5 legs, 6 wooden frame,
//          7 pillows A, 8 pillows B, 9 buttons, 10 piping, 11 seams, 12 plinth / skirt hem
public class SofaGenerator : IShapeGenerator
{
    public string Name => "Sofa";
    public string DisplayName => Lang.L("Sofa / armchair", "Диван / кресло");
    public string Description => Lang.L(
        "Sofa or armchair: straight, corner, U-shaped or with a chaise; arm, back and base styles, cushions with seams, buttons, piping, pillows. Each part has its own color.",
        "Диван или кресло: прямой, угловой, П-образный или с оттоманкой; разные подлокотники, спинки и основания, подушки со швами, пуговицы, кант, декоративные подушки. Каждый элемент своим цветом.");

    private static readonly string[] Layouts = { "Straight", "Corner left", "Corner right", "U-shape", "Chaise left", "Chaise right" };
    private static readonly string[] LayoutsRu = { "Прямой", "Угловой влево", "Угловой вправо", "П-образный", "С оттоманкой слева", "С оттоманкой справа" };
    private static readonly string[] Arms = { "Box", "Rolled", "Track", "Sloped", "Wooden scroll", "Curved shell", "None" };
    private static readonly string[] ArmsRu = { "Прямоугольные", "Валики", "Тонкие", "Скошенные", "Резные деревянные", "Плавная оболочка", "Без подлокотников" };
    private static readonly string[] Backs = { "Cushions", "Tight", "Camelback", "Channel tufted", "Carved crest" };
    private static readonly string[] BacksRu = { "Подушки", "Цельная", "Горбатая (кэмелбэк)", "Вертикальная стёжка", "Резной деревянный гребень" };
    private static readonly string[] Bases = { "Legs", "Tapered legs", "Bun feet", "Skirt", "Plinth", "Wooden frame" };
    private static readonly string[] BasesRu = { "Ножки", "Тонкие ножки", "Точёные ножки", "Юбка до пола", "Цоколь", "Деревянная рама" };
    private static readonly string[] Fabrics = { "Charcoal", "Grey", "Light grey", "Beige", "Brown leather", "Cognac leather", "Green velvet", "Navy", "Burgundy", "Mustard", "White" };
    private static readonly string[] FabricsRu = { "Графит", "Серый", "Светло-серый", "Бежевый", "Коричневая кожа", "Коньячная кожа", "Зелёный бархат", "Тёмно-синий", "Бордовый", "Горчичный", "Белый" };
    private static readonly string[] Woods = { "Dark", "Walnut", "Oak", "Black", "Gold" };
    private static readonly string[] WoodsRu = { "Тёмное дерево", "Орех", "Дуб", "Чёрный", "Золото" };
    private static readonly string[] Accents = { "Mustard", "Red", "Blue", "White", "Black", "Green", "Orange", "Same as sofa" };
    private static readonly string[] AccentsRu = { "Горчичный", "Красный", "Синий", "Белый", "Чёрный", "Зелёный", "Оранжевый", "Как диван" };
    private static readonly string[] PillowKinds = { "Square", "Bolster", "Mixed" };
    private static readonly string[] PillowKindsRu = { "Квадратные", "Валики", "Вперемешку" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "layout", Label = Lang.L("Layout", "Форма"), Default = "Straight",
                             Type = ParameterType.Dropdown, DropdownValues = Layouts, DropdownLabels = Lang.L(Layouts, LayoutsRu) },
        new ShapeParameter { Id = "seats", Label = Lang.L("Seats (1 = armchair)", "Мест (1 = кресло)"), Default = 3, Min = 1, Max = 12 },
        new ShapeParameter { Id = "sideSeats", Label = Lang.L("Seats on the corner side", "Мест на угловой части"), Default = 1, Min = 1, Max = 8 },
        new ShapeParameter { Id = "seatWidth", Label = Lang.L("Seat width", "Ширина места"), Default = 14, Min = 4, Max = 16384 },
        new ShapeParameter { Id = "depth", Label = Lang.L("Depth", "Глубина"), Default = 22, Min = 6, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Back height", "Высота спинки"), Default = 20, Min = 6, Max = 16384 },
        new ShapeParameter { Id = "seatHeight", Label = Lang.L("Seat height", "Высота сиденья"), Default = 9, Min = 3, Max = 16384 },
        new ShapeParameter { Id = "armHeight", Label = Lang.L("Arm height", "Высота подлокотников"), Default = 14, Min = 4, Max = 16384 },
        new ShapeParameter { Id = "armWidth", Label = Lang.L("Arm width", "Ширина подлокотников"), Default = 4, Min = 1, Max = 8192 },
        new ShapeParameter { Id = "arms", Label = Lang.L("Arms", "Подлокотники"), Default = "Box",
                             Type = ParameterType.Dropdown, DropdownValues = Arms, DropdownLabels = Lang.L(Arms, ArmsRu) },
        new ShapeParameter { Id = "back", Label = Lang.L("Back", "Спинка"), Default = "Cushions",
                             Type = ParameterType.Dropdown, DropdownValues = Backs, DropdownLabels = Lang.L(Backs, BacksRu) },
        new ShapeParameter { Id = "base", Label = Lang.L("Base", "Основание"), Default = "Legs",
                             Type = ParameterType.Dropdown, DropdownValues = Bases, DropdownLabels = Lang.L(Bases, BasesRu) },
        new ShapeParameter { Id = "legHeight", Label = Lang.L("Leg height", "Высота ножек"), Default = 2, Min = 0, Max = 8192 },
        new ShapeParameter { Id = "fabric", Label = Lang.L("Upholstery", "Обивка"), Default = "Grey",
                             Type = ParameterType.Dropdown, DropdownValues = Fabrics, DropdownLabels = Lang.L(Fabrics, FabricsRu) },
        new ShapeParameter { Id = "wood", Label = Lang.L("Legs and frame", "Ножки и рама"), Default = "Dark",
                             Type = ParameterType.Dropdown, DropdownValues = Woods, DropdownLabels = Lang.L(Woods, WoodsRu) },
        new ShapeParameter { Id = "buttons", Label = Lang.L("Button tufting", "Каретная стяжка (пуговицы)"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "piping", Label = Lang.L("Contrast piping", "Контрастный кант"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "pillows", Label = Lang.L("Throw pillows", "Декоративных подушек"), Default = 2, Min = 0, Max = 12 },
        new ShapeParameter { Id = "pillowKind", Label = Lang.L("Pillow shape", "Форма подушек"), Default = "Square",
                             Type = ParameterType.Dropdown, DropdownValues = PillowKinds, DropdownLabels = Lang.L(PillowKinds, PillowKindsRu) },
        new ShapeParameter { Id = "accent", Label = Lang.L("Pillow color", "Цвет подушек"), Default = "Mustard",
                             Type = ParameterType.Dropdown, DropdownValues = Accents, DropdownLabels = Lang.L(Accents, AccentsRu) },
    };

    private const byte BODY = 1, SEAT = 2, BACKC = 3, ARM = 4, LEG = 5, WOOD = 6, PIL1 = 7, PIL2 = 8, BUTTON = 9, PIPE = 10, SEAM = 11, PLINTH = 12;

    // segment transform: x = ox + a*u + b*v, z = oz + c*u + d*v   (u along the seats, v from the front to the back)
    private int ox, oz, ta, tb, tc, td;
    private GeneratedShape shape;
    private int armKind, backKind, baseKind;
    private int legH, deckY, seatTop, armTop, backTop, armW, backT, cushT, D;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int layout = Math.Max(0, Array.IndexOf(Layouts, p.GetString("layout", "Straight")));
        int n = GeneratorTools.Clamp(p.GetInt("seats", 3), 1, 12);
        int m = GeneratorTools.Clamp(p.GetInt("sideSeats", 1), 1, 8);
        int sw = GeneratorTools.Clamp(p.GetInt("seatWidth", 14), 4, 16384);
        D = GeneratorTools.Clamp(p.GetInt("depth", 22), 6, 16384);
        backTop = GeneratorTools.Clamp(p.GetInt("height", 20), 6, 16384);
        seatTop = GeneratorTools.Clamp(p.GetInt("seatHeight", 9), 3, 16384);
        armTop = GeneratorTools.Clamp(p.GetInt("armHeight", 14), 4, 16384);
        armW = GeneratorTools.Clamp(p.GetInt("armWidth", 4), 1, 8192);
        armKind = Math.Max(0, Array.IndexOf(Arms, p.GetString("arms", "Box")));
        backKind = Math.Max(0, Array.IndexOf(Backs, p.GetString("back", "Cushions")));
        baseKind = Math.Max(0, Array.IndexOf(Bases, p.GetString("base", "Legs")));
        legH = GeneratorTools.Clamp(p.GetInt("legHeight", 2), 0, 8192);
        bool buttons = p.GetBool("buttons", false), piping = p.GetBool("piping", false);
        int pillows = GeneratorTools.Clamp(p.GetInt("pillows", 2), 0, 12);
        int pillowKind = Math.Max(0, Array.IndexOf(PillowKinds, p.GetString("pillowKind", "Square")));

        if (armKind == 6) armW = 0;
        if (armKind == 2) armW = Math.Max(1, Math.Min(armW, 2));
        if (baseKind == 3) legH = 0;
        if (baseKind == 1 && legH < 3) legH = 3;
        seatTop = Math.Max(seatTop, legH + 3);
        backTop = Math.Max(backTop, seatTop + 3);
        armTop = Math.Max(armTop, seatTop + 1);
        if (armKind == 5) armTop = Math.Min(armTop, backTop);
        D = Math.Max(D, 6);
        backT = Math.Max(2, D / 8);
        cushT = backKind == 0 ? Math.Max(2, Math.Min(5, D / 5)) : backKind == 4 ? 1 : 0;
        int cushH = Math.Max(2, Math.Min(4, (seatTop - legH) / 2));
        deckY = seatTop - cushH;
        if (backKind != 0) cushT = backKind == 4 ? 2 : 0;

        bool leftExt = layout == 1 || layout == 3 || layout == 4;
        bool rightExt = layout == 2 || layout == 3 || layout == 5;
        bool chaise = layout == 4 || layout == 5;
        bool cornerL = leftExt && !chaise, cornerR = rightExt && !chaise;
        int corner = backT + cushT;              // side back of a corner seat
        int De = chaise ? armW + sw : D;         // the extension's width (its "depth")
        int Lx = (cornerL ? D : armW) + n * sw + (cornerR ? D : armW);
        int Le = chaise ? Math.Max(sw, (int)Math.Round(D * 1.1)) : m * sw + armW;

        GeneratorTools.CheckVoxelBudget((long)(Lx + 2 * Le) * (D + Le) * backTop);
        shape = GeneratedShape.Sparse();
        SetPalette(p.GetString("fabric", "Grey"), p.GetString("wood", "Dark"), p.GetString("accent", "Mustard"));

        // ---------------- main run
        SetT(0, 0, 1, 0, 0, 1);
        Base(0, Lx, 0, D);
        // a chaise's outer arm is drawn along the chaise, from the main run's back to the chaise's front
        if (!leftExt && armW > 0) Arm(true, 0, Lx, 0, D, D);
        if (!rightExt && armW > 0) Arm(false, 0, Lx, 0, D, D);
        int s0 = cornerL ? corner : armW, s1 = cornerR ? Lx - corner : Lx - armW;
        BackPanel(0, Lx, D, s0, s1);
        // seat cushions: corner seats are square, the rest share the length
        var cuts = new List<int> { s0 };
        int inner0 = s0, inner1 = s1;
        if (cornerL) { inner0 = D; cuts.Add(D); }
        if (cornerR) inner1 = Lx - D;
        for (int i = 1; i < n; i++) cuts.Add(inner0 + (int)Math.Round((inner1 - inner0) * i / (double)n));
        if (cornerR) cuts.Add(inner1);
        cuts.Add(s1);
        cuts.Sort();
        int seatBack = D - backT - cushT;
        for (int i = 0; i + 1 < cuts.Count; i++) if (cuts[i + 1] > cuts[i]) Cushion(cuts[i], cuts[i + 1], 0, seatBack, i == 0, i + 2 == cuts.Count);
        BackCushions(cuts, D);
        if (buttons) Tuft(s0, s1, D, true);
        if (backKind == 3) Channels(s0, s1, D);

        // ---------------- extensions (corner pieces or chaise)
        for (int side = 0; side < 2; side++)
        {
            if (side == 0 && !leftExt) continue;
            if (side == 1 && !rightExt) continue;
            if (side == 0) SetT(De - 1, -1, 0, -1, -1, 0);
            else SetT(Lx - De, -1, 0, 1, -1, 0);
            Base(0, Le, 0, De);
            if (chaise)
            {
                // the arm on the outer side runs from the main run's back to the chaise's front
                if (armW > 0) ArmAlong(-D, Le, De);
                Cushion(0, Le, 0, De - armW, true, true);
            }
            else
            {
                if (armW > 0) Arm(false, 0, Le, 0, De, De);
                BackPanel(-(D - backT), Le, De, -(D - corner), Le - armW);
                var c2 = new List<int> { -(D - corner) };
                for (int i = 0; i <= m; i++) c2.Add((int)Math.Round((Le - armW) * i / (double)m));
                BackCushions(c2, De);
                for (int i = 1; i + 1 < c2.Count; i++) Cushion(c2[i], c2[i + 1], 0, De - backT - cushT, false, i + 2 == c2.Count);
                if (buttons) Tuft(-(D - corner), Le - armW, De, false);
                if (backKind == 3) Channels(-(D - corner), Le - armW, De);
            }
            Legs(0, Le, 0, De, false);
        }
        SetT(0, 0, 1, 0, 0, 1);
        Legs(0, Lx, 0, D, true);

        // ---------------- pillows on the main run, from the ends inwards
        if (pillows > 0)
        {
            int ps = Math.Max(3, Math.Min(sw - 2, Math.Min(backTop - seatTop - 1, (int)Math.Round(sw * 0.62))));
            var spots = new List<(int u, bool atLeft)>();
            int a0 = s0 + 1, a1 = s1 - 1;
            for (int i = 0; i < pillows; i++)
            {
                bool left = i % 2 == 0;
                int k = i / 2;
                int u = left ? a0 + k * (ps + 1) : a1 - ps + 1 - k * (ps + 1);
                if (pillows == 1) u = (a0 + a1 + 1 - ps) / 2;
                if (u < a0 || u + ps - 1 > a1) break;
                spots.Add((u, left));
            }
            int idx = 0;
            foreach (var (u, left) in spots)
            {
                bool bolster = pillowKind == 1 || (pillowKind == 2 && idx % 2 == 1);
                Pillow(u, ps, seatBack, (idx / 2) % 2 == 0 ? PIL1 : PIL2, bolster);
                idx++;
            }
        }
        if (piping) Piping();
        return shape;
    }

    // ------------------------------------------------------------------ parts

    private void SetT(int x, int z, int a, int b, int c, int d) { ox = x; oz = z; ta = a; tb = b; tc = c; td = d; }

    private void Put(int u, int y, int v, byte col)
    {
        if (y < 0) return;
        shape.Set(ox + ta * u + tb * v, y, oz + tc * u + td * v, col);
    }

    private byte Get(int u, int y, int v) => shape.Get(ox + ta * u + tb * v, y, oz + tc * u + td * v);

    private void BoxL(int u0, int y0, int v0, int u1, int y1, int v1, byte c)
    {
        for (int u = u0; u < u1; u++) for (int y = y0; y < y1; y++) for (int v = v0; v < v1; v++) Put(u, y, v, c);
    }

    /// <summary>Body under the cushions (and the hem, plinth or frame below it).</summary>
    private void Base(int u0, int u1, int v0, int v1)
    {
        int y0 = legH;
        if (baseKind == 3)
        {
            // skirt down to the floor with a dark hem line
            BoxL(u0, 1, v0, u1, deckY, v1, BODY);
            BoxL(u0 + 1, 0, v0 + 1, u1 - 1, 1, v1 - 1, PLINTH);
            return;
        }
        BoxL(u0, y0, v0, u1, deckY, v1, BODY);
        if (baseKind == 4 && legH > 0) BoxL(u0 + 2, 0, v0 + 2, u1 - 2, legH, v1 - 2, PLINTH);
        if (baseKind == 5)
        {
            // exposed wooden rail all round under the seat
            int r = Math.Min(2, Math.Max(1, deckY - legH));
            for (int u = u0; u < u1; u++) for (int y = legH; y < legH + r; y++) for (int v = v0; v < v1; v++)
                        if (u == u0 || u == u1 - 1 || v == v0 || v == v1 - 1) Put(u, y, v, WOOD);
        }
    }

    private void Legs(int u0, int u1, int v0, int v1, bool main)
    {
        if (baseKind == 3 || baseKind == 4 || legH == 0) return;
        int lw = Math.Max(1, Math.Min(3, D / 9));
        var us = new List<int> { u0 + 1, u1 - 1 - lw };
        int span = u1 - u0;
        int mids = Math.Max(0, span / 28);
        for (int i = 1; i <= mids; i++) us.Add(u0 + span * i / (mids + 1) - lw / 2);
        foreach (int u in us)
            foreach (int v in new[] { v0 + 1, v1 - 1 - lw })
            {
                switch (baseKind)
                {
                    case 1: // tapered, splayed
                        for (int y = 0; y < legH; y++)
                        {
                            int w = y < legH / 2 ? Math.Max(1, lw - 1) : lw;
                            Put(u, y, v, LEG);
                            for (int a = 0; a < w; a++) for (int b = 0; b < w; b++) Put(u + a, y, v + b, LEG);
                        }
                        break;
                    case 2: // turned bun feet, a bit bigger
                        for (int y = 0; y < legH; y++)
                        {
                            int g = y == legH / 2 || legH == 1 ? 1 : 0;
                            for (int a = -g; a < lw + g; a++) for (int b = -g; b < lw + g; b++) Put(u + a, y, v + b, LEG);
                        }
                        break;
                    case 5:
                        BoxL(u, 0, v, u + lw, legH, v + lw, WOOD);
                        break;
                    default:
                        BoxL(u, 0, v, u + lw, legH, v + lw, LEG);
                        break;
                }
            }
    }

    /// <summary>Seat cushion with a rounded front edge; seams show as dark grooves between cushions.</summary>
    private void Cushion(int u0, int u1, int v0, int v1, bool first, bool last, bool longCushion = false)
    {
        for (int u = u0; u < u1; u++)
            for (int v = v0; v < v1; v++)
                for (int y = deckY; y < seatTop; y++)
                {
                    bool edgeU = u == u0 || u == u1 - 1;
                    if (y == seatTop - 1 && v == v0 && seatTop - deckY >= 3) continue;           // rounded front edge
                    if (y == seatTop - 1 && edgeU && seatTop - deckY >= 2)
                    {
                        // groove between neighbouring cushions
                        if ((u == u0 && !first) || (u == u1 - 1 && !last)) { continue; }
                    }
                    byte c = SEAT;
                    if (edgeU && ((u == u0 && !first) || (u == u1 - 1 && !last)) && (v == v0 || y == seatTop - 2)) c = SEAM;
                    Put(u, y, v, c);
                }
    }

    private int BackTopAt(int uWorld, int len)
    {
        switch (backKind)
        {
            case 2:
                {
                    double t = len <= 1 ? 0.5 : uWorld / (double)(len - 1);
                    int hump = Math.Max(2, (backTop - seatTop) / 4);
                    return backTop + (int)Math.Round(hump * Math.Sin(Math.PI * Math.Max(0, Math.Min(1, t))));
                }
            case 4:
                {
                    // scalloped crest: a high middle and two lower shoulders
                    double t = len <= 1 ? 0.5 : uWorld / (double)(len - 1);
                    int h = Math.Max(3, (backTop - seatTop) * 2 / 5);
                    double s = Math.Abs(Math.Sin(Math.PI * 3 * t)) * 0.55 + Math.Sin(Math.PI * t) * 0.75;
                    return backTop + (int)Math.Round(h * s) - h / 2;
                }
            case 0: return backTop - 2;   // loose cushions rise above the frame
            default: return backTop;
        }
    }

    /// <summary>The back panel along v in [depth - backT, depth), and for tight / camel backs a padded front.</summary>
    private void BackPanel(int u0, int u1, int depth, int pad0, int pad1)
    {
        int len = u1 - u0;
        for (int u = u0; u < u1; u++)
        {
            int top = BackTopAt(u - u0, len);
            // the arms take the back's ends; the panel itself is upholstered (wood for a carved crest)
            for (int y = legH; y < top; y++)
                for (int v = depth - backT; v < depth; v++)
                {
                    bool roundCorner = y == top - 1 && v == depth - backT && backKind != 4;
                    if (roundCorner && top - legH > 4) continue;
                    byte c = BODY;
                    if (backKind == 4 && (y >= top - 2 || v == depth - 1)) c = WOOD;
                    if (baseKind == 5 && y < legH + 2) c = WOOD;
                    Put(u, y, v, c);
                }
            if (u < pad0 || u >= pad1) continue;
            if (backKind == 1 || backKind == 2 || backKind == 3)
            {
                // padded front of a tight back, slightly leaning
                int pad = Math.Max(2, Math.Min(4, depth / 6));
                for (int y = deckY; y < top - 1; y++)
                {
                    int lean = (y - deckY) / 5;
                    for (int v = depth - backT - pad + lean; v < depth - backT; v++)
                        if (Get(u, y, v) == 0 || Get(u, y, v) == BODY) Put(u, y, v, BACKC);
                }
            }
            else if (backKind == 4)
            {
                for (int y = deckY; y < top - 2; y++)
                    for (int v = depth - backT - 2; v < depth - backT; v++) Put(u, y, v, BACKC);
            }
        }
    }

    /// <summary>Loose back cushions, one per seat, leaning back.</summary>
    private void BackCushions(List<int> cuts, int depth)
    {
        if (backKind != 0) return;
        int top = backTop;
        for (int i = 0; i + 1 < cuts.Count; i++)
        {
            int u0 = cuts[i], u1 = cuts[i + 1];
            if (u1 - u0 < 2) continue;
            for (int u = u0; u < u1; u++)
                for (int y = deckY; y < top; y++)
                {
                    // plump at the bottom, thinner and leaning back at the top, rounded top corners
                    double f = (y - deckY) / (double)Math.Max(1, top - deckY);
                    int front = depth - backT - cushT - (f < 0.5 ? 1 : 0) + (int)Math.Round(f * 1.5);
                    bool edge = u == u0 || u == u1 - 1;
                    if (y == top - 1 && (edge || u == u0 + 1 || u == u1 - 2)) continue;
                    if (y == top - 2 && edge) continue;
                    for (int v = front; v < depth - backT; v++)
                    {
                        bool seam = (u == u0 && i > 0) || (u == u1 - 1 && i + 2 < cuts.Count);
                        byte c = seam && v == front ? SEAM : BACKC;
                        Put(u, y, v, c);
                    }
                }
        }
    }

    /// <summary>Arm at the start (u0 side) or the end (u1 side) of a run. Its back end is v = depth - 1.</summary>
    private void Arm(bool start, int u0, int u1, int v0, int v1, int depth)
    {
        int len = v1 - v0;
        for (int ao = -2; ao < armW; ao++)
            for (int v = v0; v < v1; v++)
                for (int y = 0; y < backTop + 8; y++)
                {
                    byte c = ArmVoxel(ao, y, depth - 1 - v, len);
                    if (c == 0) continue;
                    int u = start ? u0 + ao : u1 - 1 - ao;
                    Put(u, y, v, c);
                }
    }

    /// <summary>Arm on the outer side of a chaise: runs along u; its back end lies at the main run's back.</summary>
    private void ArmAlong(int u0, int u1, int width)
    {
        int len = u1 - u0;
        for (int ao = -2; ao < armW; ao++)
            for (int u = u0; u < u1; u++)
                for (int y = 0; y < backTop + 8; y++)
                {
                    byte c = ArmVoxel(ao, y, u - u0, len);
                    if (c == 0) continue;
                    Put(u, y, width - 1 - ao, c);
                }
    }

    /// <summary>ao: 0 = outermost column of the arm (negative = overhang), along: 0 at the back end.</summary>
    private byte ArmVoxel(int ao, int y, int along, int len)
    {
        if (y < legH) return 0;
        int front = len - 1 - along;   // 0 at the front face
        switch (armKind)
        {
            case 1: // rolled: a round roll overhanging outwards
                {
                    int r = Math.Max(2, (armW + 2) / 2);
                    int cy = armTop - r;
                    double cu = (armW - 1) / 2.0 - 0.5;
                    if (y >= cy)
                    {
                        double dx = ao - cu, dy = y + 0.5 - cy;
                        return dx * dx + dy * dy <= r * r ? ARM : (byte)0;
                    }
                    return ao >= 0 ? ARM : (byte)0;
                }
            case 3: // sloped down to the front
                {
                    int lo = seatTop + Math.Max(2, (armTop - seatTop) / 3);
                    int top = armTop - (int)Math.Round((armTop - lo) * Math.Max(0, Math.Min(1, (along - len * 0.3) / (len * 0.7))));
                    if (ao < 0 || y >= top) return 0;
                    if (y == top - 1 && ao == 0 && armW >= 3) return 0;
                    return ARM;
                }
            case 4: // wooden scroll: low upholstered arm, wooden rail on top curling out at the front
                {
                    int rail = Math.Max(1, Math.Min(2, armW / 2));
                    if (ao >= 0 && y < armTop - rail) return ARM;
                    if (y >= armTop - rail && y < armTop && ao >= -1) return WOOD;
                    // the curl: a short drop outwards at the front end
                    if (front <= 2 && ao >= -2 && ao < 1 && y >= armTop - rail - 2 && y < armTop) return WOOD;
                    return 0;
                }
            case 5: // curved shell: rises into the back, rounded at the front
                {
                    if (ao < 0) return 0;
                    double t = Math.Max(0, Math.Min(1, (len - 1 - along) / (double)Math.Max(1, len - 1)));
                    double top = backTop - (backTop - armTop) * Math.Min(1, t * 1.6);
                    int r = Math.Min(armTop - seatTop, Math.Max(2, len / 4));
                    if (front < r)
                    {
                        double d = r - front - 0.5;
                        top -= r - Math.Sqrt(Math.Max(0, r * r - d * d));
                    }
                    if (ao == 0 && y + 0.5 > top - 1) return 0;
                    return y + 0.5 <= top ? ARM : (byte)0;
                }
            case 6: return 0;
            default: // box and track
                {
                    if (ao < 0 || y >= armTop) return 0;
                    if (y == armTop - 1 && ao == 0 && armW >= 3) return 0;
                    if (baseKind == 5 && y < legH + 2) return WOOD;
                    return ARM;
                }
        }
    }

    /// <summary>Buttons in a diamond pattern on the front face of the back.</summary>
    private void Tuft(int u0, int u1, int depth, bool main)
    {
        int step = 4;
        for (int u = u0 + 1; u < u1 - 1; u++)
            for (int y = deckY + 3; y < backTop + 4; y++)
            {
                int row = (y - deckY - 3);
                if (row % 3 != 0) continue;
                if (((u - u0) + (row / 3 % 2) * (step / 2)) % step != 0) continue;
                for (int v = 0; v < depth; v++)
                {
                    byte c = Get(u, y, v);
                    if (c == 0) continue;
                    if (c == BACKC || (c == BODY && v >= depth - backT)) { if (Get(u, y + 1, v) != 0 || Get(u, y, v + 1) != 0) Put(u, y, v, BUTTON); }
                    break;
                }
            }
    }

    private void Channels(int u0, int u1, int depth)
    {
        for (int u = u0 + 3; u < u1 - 2; u += 4)
            for (int y = deckY + 1; y < backTop + 4; y++)
                for (int v = 0; v < depth; v++)
                {
                    byte c = Get(u, y, v);
                    if (c == 0) continue;
                    if (c == BACKC) Put(u, y, v, SEAM);
                    break;
                }
    }

    private void Pillow(int u, int ps, int vBack, byte col, bool bolster)
    {
        if (bolster)
        {
            // round bolster lying across, its round end facing the front
            double r = ps / 2.0;
            int len = Math.Max(2, Math.Min(5, ps / 2));
            for (int a = 0; a < ps; a++)
                for (int b = 0; b < ps; b++)
                {
                    double dx = a + 0.5 - r, dy = b + 0.5 - r;
                    if (dx * dx + dy * dy > r * r) continue;
                    bool rim = dx * dx + dy * dy > (r - 1) * (r - 1);
                    for (int v = vBack - len; v < vBack; v++) Put(u + a, seatTop + b, v, rim || v != vBack - len ? col : PIPE);
                }
            return;
        }
        // square pillow standing on the seat, leaning against the back, corners pinched
        for (int a = 0; a < ps; a++)
            for (int b = 0; b < ps; b++)
            {
                double ca = Math.Abs(a + 0.5 - ps / 2.0), cb = Math.Abs(b + 0.5 - ps / 2.0);
                if (ca + cb > ps * 0.82) continue;
                int lean = b * 2 / Math.Max(3, ps);
                int th = Math.Max(2, Math.Min(3, ps / 3));
                if (ca > ps / 2.0 - 1.2 || cb > ps / 2.0 - 1.2) th = Math.Max(1, th - 1);
                for (int k = 0; k < th; k++) Put(u + a, seatTop + b, vBack - 1 - k + lean, col);
            }
    }

    /// <summary>Outlines the top edges of arms and back panel in the piping color.</summary>
    private void Piping()
    {
        if (!shape.TryGetBounds(out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)) return;
        var marks = new List<(int, int, int)>();
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                for (int y = y1; y >= y0; y--)
                {
                    byte c = shape.Get(x, y, z);
                    if (c == 0) continue;
                    if ((c == ARM || c == BODY) && shape.Get(x, y + 1, z) == 0 &&
                        (shape.Get(x + 1, y, z) == 0 || shape.Get(x - 1, y, z) == 0 || shape.Get(x, y, z + 1) == 0 || shape.Get(x, y, z - 1) == 0))
                        marks.Add((x, y, z));
                    break;
                }
        foreach (var (x, y, z) in marks) shape.Set(x, y, z, PIPE);
    }

    private void SetPalette(string fabric, string wood, string accent)
    {
        byte[] f;
        switch (fabric)
        {
            case "Charcoal": f = new byte[] { 62, 64, 68 }; break;
            case "Light grey": f = new byte[] { 196, 196, 202 }; break;
            case "Beige": f = new byte[] { 196, 178, 150 }; break;
            case "Brown leather": f = new byte[] { 104, 62, 38 }; break;
            case "Cognac leather": f = new byte[] { 156, 88, 44 }; break;
            case "Green velvet": f = new byte[] { 46, 108, 72 }; break;
            case "Navy": f = new byte[] { 44, 62, 108 }; break;
            case "Burgundy": f = new byte[] { 118, 32, 44 }; break;
            case "Mustard": f = new byte[] { 200, 152, 54 }; break;
            case "White": f = new byte[] { 226, 226, 232 }; break;
            default: f = new byte[] { 140, 140, 144 }; break;
        }
        byte[] w;
        switch (wood)
        {
            case "Walnut": w = new byte[] { 104, 70, 44 }; break;
            case "Oak": w = new byte[] { 176, 136, 88 }; break;
            case "Black": w = new byte[] { 30, 30, 34 }; break;
            case "Gold": w = new byte[] { 214, 162, 56 }; break;
            default: w = new byte[] { 58, 40, 30 }; break;
        }
        byte[] a;
        switch (accent)
        {
            case "Red": a = new byte[] { 168, 36, 36 }; break;
            case "Blue": a = new byte[] { 52, 88, 150 }; break;
            case "White": a = new byte[] { 232, 232, 236 }; break;
            case "Black": a = new byte[] { 40, 40, 44 }; break;
            case "Green": a = new byte[] { 70, 128, 70 }; break;
            case "Orange": a = new byte[] { 214, 110, 40 }; break;
            case "Same as sofa": a = Mul(f, 1.12); break;
            default: a = new byte[] { 196, 146, 56 }; break;
        }
        shape.Palette[BODY] = C(Mul(f, 0.86));
        shape.Palette[SEAT] = C(f);
        shape.Palette[BACKC] = C(Mul(f, 1.07));
        shape.Palette[ARM] = C(Mul(f, 0.93));
        shape.Palette[LEG] = C(w);
        shape.Palette[WOOD] = C(Mul(w, 1.15));
        shape.Palette[PIL1] = C(a);
        shape.Palette[PIL2] = C(accent == "Same as sofa" ? Mul(f, 0.75) : Mul(a, 0.7));
        shape.Palette[BUTTON] = C(Mul(f, 0.55));
        bool light = f[0] + f[1] + f[2] > 420;
        shape.Palette[PIPE] = C(light ? new byte[] { 176, 160, 128 } : new byte[] { 210, 200, 180 });
        shape.Palette[SEAM] = C(Mul(f, 0.62));
        shape.Palette[PLINTH] = C(new byte[] { 36, 34, 34 });
    }

    private static byte[] Mul(byte[] c, double k) => new[] { (byte)Math.Min(255, c[0] * k), (byte)Math.Min(255, c[1] * k), (byte)Math.Min(255, c[2] * k) };
    private static byte[] C(byte[] c) => new byte[] { c[0], c[1], c[2], 255 };
}
