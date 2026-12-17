using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Joinery furniture in the style of chiselled log furniture: chairs, armchairs, thrones, stools, benches,
// settles, nightstands, bedside cabinets, tables, desks, beds, wardrobes, bookshelves, dressers, chests.
// Built from real joinery parts: legs and posts, aprons and stretchers between them (aligned to the
// inner face of the legs), seat and table boards with an overhang, frame-and-panel backs and doors,
// drawers with rails between them and knobs.
//
// Colours follow the wood grain, so each part can get a log of the right orientation: vertical members
// (legs, posts, stiles), members along X, members along Z, boards (seats, tops, shelves), panels.
//
// Coordinate system: X = width, Z = depth (the front faces -Z), Y = up. Sizes are given for scale 1
// (16 voxels = 1 block); scale multiplies every part, so scale 2 keeps the proportions at double detail.
//
// Palette: 1 vertical members (legs, posts), 2 members along X, 3 members along Z, 4 boards (seat, top,
//          shelves), 5 panels (backs, doors, drawer fronts), 6 metal (knobs, bands), 7 cushion, 8 mattress,
//          9 blanket, 10 pillow / sheet, 11 shadow (gaps), 12-14 book spines
public class WoodFurnitureGenerator : IShapeGenerator
{
    public string Name => "WoodFurniture";
    public string DisplayName => Lang.L("Wooden furniture", "Деревянная мебель");
    public string Description => Lang.L(
        "Joinery furniture piece: chair, tall chair, armchair, throne, stool, tall stool, low chair, bench, settle, nightstand, bedside cabinet, table, large table, desk, single and double bed, wardrobe, bookshelf, dresser, chest. Colours follow the grain: vertical parts, parts along X, parts along Z, boards, panels — give them logs of the matching orientation.",
        "Предмет столярной мебели: стул, стул с высокой спинкой, кресло, трон, табурет, высокий табурет, низкий стульчик, скамья, скамья со спинкой, тумбочка, прикроватная тумба с ящиками, стол, большой стол, письменный стол, кровать одно- и двуспальная, шкаф, стеллаж, комод, сундук. Цвета по направлению волокон: вертикальные детали, детали вдоль X, вдоль Z, доски, филёнки — назначайте им брёвна нужной ориентации.");

    private static readonly string[] Pieces = { "Chair", "Tall chair", "Armchair", "Throne", "Stool", "Tall stool", "Low chair", "Bench", "Settle",
        "Nightstand", "Bedside cabinet", "Table", "Large table", "Desk", "Single bed", "Double bed", "Wardrobe", "Bookshelf", "Dresser", "Chest" };
    private static readonly string[] PiecesRu = { "Стул", "Стул с высокой спинкой", "Кресло", "Трон", "Табурет", "Высокий табурет", "Низкий стульчик", "Скамья", "Скамья со спинкой",
        "Тумбочка", "Прикроватная тумба с ящиками", "Стол", "Большой стол", "Письменный стол", "Кровать односпальная", "Кровать двуспальная", "Шкаф", "Книжный стеллаж", "Комод", "Сундук" };
    private static readonly string[] Legs = { "Square", "Thick", "Turned", "Tapered" };
    private static readonly string[] LegsRu = { "Квадратные", "Толстые", "Точёные (с поясками)", "Сужающиеся книзу" };
    private static readonly string[] Stretchers = { "Auto", "None", "Low frame", "Two thin frames", "H-frame" };
    private static readonly string[] StretchersRu = { "Авто", "Нет", "Низкая обвязка", "Две тонкие обвязки", "Н-образная" };
    private static readonly string[] Backs = { "Auto", "Panel", "Vertical slats", "Ladder", "Spindles", "Cross" };
    private static readonly string[] BacksRu = { "Авто", "Филёнка", "Вертикальные рейки", "Лесенка", "Балясины", "Крест" };
    private static readonly string[] Crests = { "Auto", "None", "Finials", "Stepped arch", "Notched" };
    private static readonly string[] CrestsRu = { "Авто", "Нет", "Навершия на стойках", "Ступенчатая арка", "Зубцы" };
    private static readonly string[] DrawerOpts = { "Auto", "None", "1", "2", "3", "4" };
    private static readonly string[] DrawerOptsRu = { "Авто", "Нет", "1", "2", "3", "4" };
    private static readonly string[] Woods = { "Walnut", "Oak", "Pine", "Dark", "Birch", "Painted white", "Painted green" };
    private static readonly string[] WoodsRu = { "Орех", "Дуб", "Сосна", "Тёмное дерево", "Берёза", "Крашеное белое", "Крашеное зелёное" };
    private static readonly string[] Cloths = { "Red", "Green", "Blue", "Grey", "Beige", "Purple" };
    private static readonly string[] ClothsRu = { "Красный", "Зелёный", "Синий", "Серый", "Бежевый", "Фиолетовый" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "piece", Label = Lang.L("Piece", "Предмет"), Default = "Chair",
                             Type = ParameterType.Dropdown, DropdownValues = Pieces, DropdownLabels = Lang.L(Pieces, PiecesRu) },
        new ShapeParameter { Id = "scale", Label = Lang.L("Scale (detail)", "Масштаб (детализация)"), Default = 1, Min = 1, Max = 341 },
        new ShapeParameter { Id = "width", Label = Lang.L("Width (0 = auto)", "Ширина (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "depth", Label = Lang.L("Depth / length (0 = auto)", "Глубина / длина (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (0 = auto)", "Высота (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "legs", Label = Lang.L("Legs", "Ножки"), Default = "Square",
                             Type = ParameterType.Dropdown, DropdownValues = Legs, DropdownLabels = Lang.L(Legs, LegsRu) },
        new ShapeParameter { Id = "stretchers", Label = Lang.L("Stretchers", "Царги / обвязка ножек"), Default = "Auto",
                             Type = ParameterType.Dropdown, DropdownValues = Stretchers, DropdownLabels = Lang.L(Stretchers, StretchersRu) },
        new ShapeParameter { Id = "back", Label = Lang.L("Back / headboard", "Спинка / изголовье"), Default = "Auto",
                             Type = ParameterType.Dropdown, DropdownValues = Backs, DropdownLabels = Lang.L(Backs, BacksRu) },
        new ShapeParameter { Id = "crest", Label = Lang.L("Top decoration", "Верх спинки"), Default = "Auto",
                             Type = ParameterType.Dropdown, DropdownValues = Crests, DropdownLabels = Lang.L(Crests, CrestsRu) },
        new ShapeParameter { Id = "drawers", Label = Lang.L("Drawers", "Ящики"), Default = "Auto",
                             Type = ParameterType.Dropdown, DropdownValues = DrawerOpts, DropdownLabels = Lang.L(DrawerOpts, DrawerOptsRu) },
        new ShapeParameter { Id = "cushion", Label = Lang.L("Seat cushion", "Подушка на сиденье"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "bedding", Label = Lang.L("Mattress and bedding", "Матрас и постель"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "books", Label = Lang.L("Books on shelves", "Книги на полках"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "wood", Label = Lang.L("Wood (preview colour)", "Дерево (цвет превью)"), Default = "Walnut",
                             Type = ParameterType.Dropdown, DropdownValues = Woods, DropdownLabels = Lang.L(Woods, WoodsRu) },
        new ShapeParameter { Id = "cloth", Label = Lang.L("Cushion / blanket colour", "Цвет подушки / одеяла"), Default = "Red",
                             Type = ParameterType.Dropdown, DropdownValues = Cloths, DropdownLabels = Lang.L(Cloths, ClothsRu) },
    };

    private const byte POST = 1, RAILX = 2, RAILZ = 3, BOARD = 4, PANEL = 5, METAL = 6, CUSHION = 7, MATT = 8, BLANKET = 9, PILLOW = 10,
        SHADOW = 11, BOOK1 = 12, BOOK2 = 13, BOOK3 = 14;

    private GeneratedShape sh;
    private int k, lt, legStyle, stretch, back, crest, drawers;
    private bool cushion, bedding, books;

    private static int Idx(string[] a, string v) => Math.Max(0, Array.IndexOf(a, v));

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int piece = Idx(Pieces, p.GetString("piece", "Chair"));
        k = GeneratorTools.Clamp(p.GetInt("scale", 1), 1, 341);
        legStyle = Idx(Legs, p.GetString("legs", "Square"));
        stretch = Idx(Stretchers, p.GetString("stretchers", "Auto"));
        back = Idx(Backs, p.GetString("back", "Auto"));
        crest = Idx(Crests, p.GetString("crest", "Auto"));
        int dOpt = Idx(DrawerOpts, p.GetString("drawers", "Auto"));
        drawers = dOpt == 0 ? -1 : dOpt - 1;
        cushion = p.GetBool("cushion", false);
        bedding = p.GetBool("bedding", true);
        books = p.GetBool("books", true);
        lt = (legStyle == 1 ? 3 : 2) * k;

        // default sizes at scale 1 (width, depth, height), taken from a chiselled furniture set
        int[,] def =
        {
            { 14, 15, 22 }, { 14, 15, 26 }, { 14, 15, 22 }, { 16, 16, 30 }, { 12, 12, 12 }, { 12, 12, 16 }, { 16, 14, 12 }, { 46, 12, 10 }, { 46, 15, 21 },
            { 14, 14, 16 }, { 15, 15, 16 }, { 30, 14, 14 }, { 48, 32, 16 }, { 30, 16, 16 }, { 16, 31, 16 }, { 32, 31, 16 },
            { 30, 16, 40 }, { 30, 10, 32 }, { 30, 14, 16 }, { 24, 14, 12 },
        };
        int W = p.GetInt("width", 0), D = p.GetInt("depth", 0), H = p.GetInt("height", 0);
        if (W <= 0) W = def[piece, 0] * k;
        if (D <= 0) D = def[piece, 1] * k;
        if (H <= 0) H = def[piece, 2] * k;
        int min = 2 * lt + 2 * k;
        W = GeneratorTools.Clamp(W, min, 16384); D = GeneratorTools.Clamp(D, min, 16384); H = GeneratorTools.Clamp(H, 4 * k, 16384);
        GeneratorTools.CheckVoxelBudget((long)W * H * D / 2);

        sh = GeneratedShape.Sparse();
        switch (piece)
        {
            case 0: Chair(W, D, 7 * k, H, false, 0, 1, 1); break;
            case 1: Chair(W, D, 7 * k, H, false, 0, 1, 4); break;
            case 2: Chair(W, D, 7 * k, H, true, 12 * k, 1, 1); break;
            case 3: Chair(W, D, 8 * k, H, true, 14 * k, 1, 3); break;
            case 4: Table(W, D, H, k, 2, false); break;
            case 5: Table(W, D, H, k, 2, false, footRest: true); break;
            case 6: Chair(W, D, 4 * k, H, true, 7 * k, 1, 1); break;
            case 7: Table(W, D, H, k, 4, false); break;
            case 8: Chair(W, D, 7 * k, H, true, 12 * k, 1, 1); break;
            case 9: Table(W, D, H, 2 * k, 2, false); break;
            case 10: Cabinet(W, D, H, 0); break;
            case 11: Table(W, D, H, 2 * k, 2, true); break;
            case 12: Table(W, D, H, 2 * k, 4, true); break;
            case 13: Desk(W, D, H); break;
            case 14: Bed(W, D, H, false); break;
            case 15: Bed(W, D, H, true); break;
            case 16: Cabinet(W, D, H, 2); break;
            case 17: Cabinet(W, D, H, 3); break;
            case 18: Cabinet(W, D, H, 1); break;
            default: Chest(W, D, H); break;
        }
        SetPalette(p.GetString("wood", "Walnut"), p.GetString("cloth", "Red"));
        return sh;
    }

    // ================================================================== primitives

    private void B(int x0, int y0, int z0, int x1, int y1, int z1, byte c)
    {
        if (x1 > x0 && y1 > y0 && z1 > z0) sh.FillBox(x0, y0, z0, x1, y1, z1, c);
    }

    /// <summary>A member coloured by its grain: along its longest side.</summary>
    private void Beam(int x0, int y0, int z0, int x1, int y1, int z1)
    {
        int dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        B(x0, y0, z0, x1, y1, z1, dy >= dx && dy >= dz ? POST : dx >= dz ? RAILX : RAILZ);
    }

    /// <summary>A leg or post lt × lt; sx, sz = -1 / +1 tell which side is the outside (for the taper).</summary>
    private void Leg(int x, int z, int y0, int y1, int sx, int sz, int t = -1)
    {
        if (t < 0) t = lt;
        if (y1 <= y0) return;
        if (legStyle == 3 && t >= 2 * k && y1 - y0 >= 5 * k)
        {
            int mid = y0 + (y1 - y0) * 2 / 5;
            int ax = sx < 0 ? x : x + k, bx = sx < 0 ? x + t - k : x + t;
            int az = sz < 0 ? z : z + k, bz = sz < 0 ? z + t - k : z + t;
            B(ax, y0, az, bx, mid, bz, POST);
            B(x, mid, z, x + t, y1, z + t, POST);
        }
        else B(x, y0, z, x + t, y1, z + t, POST);
        if (legStyle == 2 && y1 - y0 >= 6 * k)
        {
            // turned legs: two collars and a foot
            foreach (double f in new[] { 0.22, 0.6 })
            {
                int yc = y0 + (int)Math.Round((y1 - y0) * f);
                B(x - k, yc, z - k, x + t + k, yc + k, z + t + k, POST);
            }
            if (y0 == 0) B(x - k, 0, z - k, x + t + k, k, z + t + k, POST);
        }
    }

    /// <summary>Rails between four legs at [x0, x1) × [z0, z1): height h, thickness t, on the inner face of the legs.</summary>
    private void Ring(int x0, int x1, int z0, int z1, int y, int h, int t, bool front = true, bool backSide = true, bool sides = true)
    {
        if (front) Beam(x0 + lt, y, z0 + lt - t, x1 - lt, y + h, z0 + lt);
        if (backSide) Beam(x0 + lt, y, z1 - lt, x1 - lt, y + h, z1 - lt + t);
        if (sides)
        {
            Beam(x0 + lt - t, y, z0 + lt, x0 + lt, y + h, z1 - lt);
            Beam(x1 - lt, y, z0 + lt, x1 - lt + t, y + h, z1 - lt);
        }
    }

    /// <summary>Stretchers low between the legs in the chosen (or default) style.</summary>
    private void LowStretchers(int x0, int x1, int z0, int z1, int legH, int def)
    {
        int st = stretch == 0 ? def : stretch;
        switch (st)
        {
            case 2:
                {
                    int y = Math.Max(k, Math.Min(3 * k, legH / 4));
                    int t = Math.Min(lt, 2 * k);
                    Ring(x0, x1, z0, z1, y, Math.Min(2 * k, Math.Max(k, legH / 6)), t);
                    break;
                }
            case 3:
                Ring(x0, x1, z0, z1, k, k, k);
                if (legH >= 8 * k) Ring(x0, x1, z0, z1, legH * 5 / 8 - k, k, k, sides: true);
                break;
            case 4:
                {
                    int y = Math.Max(k, Math.Min(3 * k, legH / 4));
                    int t = Math.Min(lt, 2 * k);
                    Ring(x0, x1, z0, z1, y, Math.Min(2 * k, Math.Max(k, legH / 6)), t, front: false, backSide: false);
                    int zc = (z0 + z1) / 2 - t / 2;
                    Beam(x0 + lt, y, zc, x1 - lt, y + k, zc + t);
                    break;
                }
        }
    }

    // ================================================================== seating

    /// <summary>
    /// A chair, armchair, throne, settle or low chair: legs, seat board, stretchers, back between the back
    /// legs, crest, arms. backDef / crestDef are the styles for "Auto".
    /// </summary>
    private void Chair(int W, int D, int seatY, int H, bool arms, int armY, int backDef, int crestDef)
    {
        int backTop = Math.Max(H, seatY + 4 * k);
        armY = Math.Min(armY, backTop - 2 * k);
        // seat board first: the legs pass through it
        B(0, seatY, 0, W, seatY + k, D, BOARD);
        if (cushion) B(lt, seatY + k, k, W - lt, seatY + 2 * k, D - lt, CUSHION);
        int frontTop = arms ? armY : seatY + k;
        Leg(0, 0, 0, frontTop, -1, -1); Leg(W - lt, 0, 0, frontTop, 1, -1);
        Leg(0, D - lt, 0, backTop, -1, 1); Leg(W - lt, D - lt, 0, backTop, 1, 1);
        // long seats get middle legs
        if (W > 34 * k)
        {
            int xm = W / 2 - lt / 2;
            Leg(xm, 0, 0, seatY, 0, -1); Leg(xm, D - lt, 0, seatY, 0, 1);
        }
        LowStretchers(0, W, 0, D, seatY, seatY >= 6 * k ? 3 : 2);
        // seat rails under the board of long seats
        if (W > 24 * k) Ring(0, W, 0, D, seatY - k, k, k);

        // back between the back legs, on their inner row
        int zb = D - lt;
        int x0 = lt, x1 = W - lt, yb0 = seatY + k, yb1 = backTop - k;
        int bs = back == 0 ? backDef : back;
        int cr = crest == 0 ? crestDef : crest;
        if (yb1 - yb0 >= 3 * k)
        {
            switch (bs)
            {
                case 1:
                    B(x0, yb0, zb, x1, yb1, zb + k, PANEL);
                    break;
                case 2:
                case 4:
                    {
                        Beam(x0, yb1 - 2 * k, zb, x1, yb1, zb + k);
                        Beam(x0, yb0 + k, zb, x1, yb0 + 2 * k, zb + k);
                        int sw = bs == 2 ? 2 * k : k, gap = bs == 2 ? k : k;
                        int n = Math.Max(1, (x1 - x0 + gap) / (sw + gap * 2));
                        for (int i = 0; i < n; i++)
                        {
                            int cx = x0 + (x1 - x0) * (2 * i + 1) / (2 * n) - sw / 2;
                            B(cx, yb0 + 2 * k, zb, cx + sw, yb1 - 2 * k, zb + k, POST);
                        }
                        break;
                    }
                case 3:
                    for (int y = yb1 - 2 * k; y >= yb0 + k; y -= 4 * k) Beam(x0, y, zb, x1, y + 2 * k, zb + k);
                    break;
                case 5:
                    {
                        Beam(x0, yb1 - 2 * k, zb, x1, yb1, zb + k);
                        Beam(x0, yb0, zb, x1, yb0 + k, zb + k);
                        int ya = yb0 + k, yc = yb1 - 2 * k;
                        int steps = Math.Max(x1 - x0, yc - ya);
                        for (int i = 0; i <= steps; i++)
                        {
                            int x = x0 + (int)Math.Round((x1 - x0 - k) * (double)i / steps);
                            int y = ya + (int)Math.Round((yc - ya - k) * (double)i / steps);
                            B(x, y, zb, x + k, y + k, zb + k, PANEL);
                            B(x1 - k - (x - x0), y, zb, x1 - (x - x0), y + k, zb + k, PANEL);
                        }
                        break;
                    }
            }
            Crest(cr, x0, x1, bs == 1 ? yb1 : yb1, zb, 0, D - lt, W, backTop);
        }
        // arms along Z on top of the front legs, meeting the back legs
        if (arms)
        {
            Beam(0, armY, 0, lt, armY + 2 * k, D - lt);
            Beam(W - lt, armY, 0, W, armY + 2 * k, D - lt);
            if (legStyle == 2) { B(0, armY + 2 * k, 0, lt, armY + 3 * k, 2 * k, POST); B(W - lt, armY + 2 * k, 0, W, armY + 3 * k, 2 * k, POST); }
        }
    }

    /// <summary>
    /// Decoration on top of a back or headboard between x0 and x1 at y (posts at zPost .. zPost + lt, at x = 0 and W - lt).
    /// </summary>
    private void Crest(int style, int x0, int x1, int y, int zb, int unused, int zPost, int W, int postTop)
    {
        switch (style)
        {
            case 2:
                // finials: the posts rise a little and end in a smaller knob
                foreach (int px in new[] { 0, W - lt })
                {
                    B(px, postTop, zPost, px + lt, postTop + k, zPost + lt, POST);
                    int a = Math.Max(0, (lt - k) / 2);
                    int s = lt - 2 * a;
                    B(px + a, postTop + k, zPost + a, px + a + s, postTop + 2 * k, zPost + a + s, POST);
                }
                break;
            case 3:
                {
                    // a stepped arch: regular steps of one unit, highest in the middle
                    int half = (x1 - x0) / 2;
                    int stepW = Math.Max(k, half / 3);
                    for (int x = x0; x < x1; x++)
                    {
                        int dEdge = Math.Min(x - x0, x1 - 1 - x);
                        int h = Math.Min(3, 1 + dEdge / stepW) * k;
                        B(x, y, zb, x + 1, y + h, zb + k, PANEL);
                    }
                    break;
                }
            case 4:
                {
                    // notches: teeth two units wide with one-unit gaps
                    B(x0, y, zb, x1, y + k, zb + k, PANEL);
                    for (int x = x0; x < x1; x++)
                        if (((x - x0) / k) % 3 != 2) B(x, y + k, zb, x + 1, y + 2 * k, zb + k, PANEL);
                    foreach (int px in new[] { 0, W - lt }) B(px, postTop, zPost, px + lt, postTop + k, zPost + lt, POST);
                    break;
                }
        }
    }

    // ================================================================== tables, stools, benches

    /// <summary>
    /// Top board (thickness topT) overhanging the legs by k, legs, apron right under the top, stretchers.
    /// </summary>
    private void Table(int W, int D, int H, int topT, int stretchDef, bool apronDrawers, bool footRest = false)
    {
        int legH = H - topT;
        B(0, legH, 0, W, H, D, BOARD);
        int x0 = k, x1 = W - k, z0 = k, z1 = D - k;
        if (cushion) B(x0, H, z0, x1, H + k, z1, CUSHION);
        Leg(x0, z0, 0, legH, -1, -1); Leg(x1 - lt, z0, 0, legH, 1, -1);
        Leg(x0, z1 - lt, 0, legH, -1, 1); Leg(x1 - lt, z1 - lt, 0, legH, 1, 1);
        if (W > 40 * k)
        {
            int xm = W / 2 - lt / 2;
            Leg(xm, z0, 0, legH, 0, -1); Leg(xm, z1 - lt, 0, legH, 0, 1);
        }
        int apronH = Math.Min(2 * k, Math.Max(k, legH / 6));
        if (legH >= 6 * k) Ring(x0, x1, z0, z1, legH - apronH, apronH, k);
        if (footRest)
        {
            int t = Math.Min(lt, 2 * k);
            Ring(x0, x1, z0, z1, Math.Max(k, legH / 3), k, t);
            if (stretch == 0) return;
        }
        LowStretchers(x0, x1, z0, z1, legH, stretchDef);
        int n = drawers < 0 ? 0 : drawers;
        if (apronDrawers && n == 0 && drawers < 0 && W >= 24 * k && D >= 12 * k) n = 0;
        if (n > 0 && legH >= 8 * k)
        {
            // drawers in the front apron
            int dy0 = legH - Math.Max(3 * k, apronH + k), dy1 = legH;
            Drawers(x0 + lt, x1 - lt, dy0, dy1, z0 + lt - k, 1, n);
        }
    }

    private void Desk(int W, int D, int H)
    {
        int topT = 2 * k, legH = H - topT;
        B(0, legH, 0, W, H, D, BOARD);
        int x0 = k, x1 = W - k, z0 = k, z1 = D - k;
        Leg(x0, z0, 0, legH, -1, -1); Leg(x1 - lt, z0, 0, legH, 1, -1);
        Leg(x0, z1 - lt, 0, legH, -1, 1); Leg(x1 - lt, z1 - lt, 0, legH, 1, 1);
        int apronH = 2 * k;
        Ring(x0, x1, z0, z1, legH - apronH, apronH, k, front: false);
        // pedestal of drawers on the right, a drawer in the middle, a footrest on the left
        int pw = Math.Max(8 * k, (x1 - x0) * 2 / 5);
        int xp = x1 - lt - pw;
        Leg(xp - lt, z0, 0, legH, -1, -1); Leg(xp - lt, z1 - lt, 0, legH, -1, 1);
        B(xp - k, k, z0 + lt, xp, legH, z1 - lt, PANEL);                       // inner side panel
        B(x1 - lt, k, z0 + lt, x1 - lt + k, legH, z1 - lt, PANEL);           // outer side panel
        B(xp - k, legH - k, z1 - lt, x1 - lt, legH, z1 - lt + k, RAILX);
        B(xp, k, z1 - lt, x1 - lt, legH - k, z1 - lt + k, PANEL);           // back panel
        B(xp, k, z0 + lt, x1 - lt, 2 * k, z1 - lt, BOARD);                    // bottom
        int rows = drawers < 0 ? 3 : Math.Max(1, drawers);
        Drawers(xp, x1 - lt, k, legH, z0 + lt - k, 1, rows);
        Drawers(x0 + lt, xp - lt, legH - 3 * k, legH, z0 + lt - k, 1, 1);
        Ring(x0, xp + lt, z0, z1, 2 * k, k, k, front: false, backSide: false, sides: true);
    }

    /// <summary>Drawer fronts in [x0, x1) × [y0, y1) on the plane z .. z + k with rails between them and knobs.</summary>
    private void Drawers(int x0, int x1, int y0, int y1, int z, int cols, int rows)
    {
        if (x1 - x0 < 2 * k || y1 - y0 < 2 * k) return;
        rows = Math.Max(1, Math.Min(rows, (y1 - y0) / (2 * k)));
        // frame rails between the drawers
        B(x0, y0, z, x1, y1, z + k, PANEL);
        for (int r = 0; r <= rows; r++)
        {
            int y = y0 + (y1 - y0) * r / rows;
            if (r > 0 && r < rows) Beam(x0, y - (k + 1) / 2 + (k > 1 ? 0 : 0), z - k, x1, y - (k + 1) / 2 + k, z);
        }
        for (int c = 1; c < cols; c++)
        {
            int x = x0 + (x1 - x0) * c / cols;
            Beam(x - k / 2 - (k == 1 ? 0 : 0), y0, z - k, x - k / 2 + k, y1, z);
        }
        // knobs in the middle of every front
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int ya = y0 + (y1 - y0) * r / rows, yb = y0 + (y1 - y0) * (r + 1) / rows;
                int xa = x0 + (x1 - x0) * c / cols, xb = x0 + (x1 - x0) * (c + 1) / cols;
                int ky = (ya + yb) / 2 - k / 2, kx = (xa + xb) / 2 - k / 2;
                int kw = xb - xa >= 12 * k ? 2 * k : k;
                if (kw == 2 * k) kx -= k / 2 + (k == 1 ? 0 : 0);
                B(kx, ky, z - k, kx + kw, ky + k, z, METAL);
            }
    }

    // ================================================================== cabinets

    /// <summary>
    /// A carcase on four corner posts with side and back panels, a top board overhanging by k, a plinth rail.
    /// kind: 0 bedside cabinet (drawers), 1 dresser (drawers), 2 wardrobe (doors), 3 bookshelf (shelves).
    /// </summary>
    private void Cabinet(int W, int D, int H, int kind)
    {
        int topT = kind == 2 ? 3 * k : 2 * k;
        int cx0 = k, cx1 = W - k, cz0 = k, cz1 = D;
        int yTop = H - topT;
        B(0, yTop, 0, W, H, D, BOARD);
        if (kind == 2) B(k, yTop - k, k, W - k, yTop, D, BOARD);   // cornice step
        int pt = lt;
        Leg(cx0, cz0, 0, yTop, -1, -1, pt); Leg(cx1 - pt, cz0, 0, yTop, 1, -1, pt);
        Leg(cx0, cz1 - pt, 0, yTop, -1, 1, pt); Leg(cx1 - pt, cz1 - pt, 0, yTop, 1, 1, pt);
        int yb = 2 * k;   // bottom of the front opening (a rail under it, feet below)
        // side and back panels set one unit in from the outside
        B(cx0 + k, yb - k, cz0 + pt, cx0 + 2 * k, yTop, cz1 - pt, PANEL);
        B(cx1 - 2 * k, yb - k, cz0 + pt, cx1 - k, yTop, cz1 - pt, PANEL);
        B(cx0 + pt, yb - k, cz1 - 2 * k, cx1 - pt, yTop, cz1 - k, PANEL);
        // rails: plinth and top front rails, bottom board
        Beam(cx0 + pt, k, cz0, cx1 - pt, yb, cz0 + k);
        Beam(cx0 + pt, yTop - k, cz0, cx1 - pt, yTop, cz0 + k);
        B(cx0 + pt, yb - k, cz0 + k, cx1 - pt, yb, cz1 - 2 * k, BOARD);
        int fx0 = cx0 + pt, fx1 = cx1 - pt, fy0 = yb, fy1 = yTop - k, fz = cz0;
        int innerW = fx1 - fx0;
        switch (kind)
        {
            case 0:
            case 1:
                {
                    int rows = drawers >= 0 ? Math.Max(1, drawers) : kind == 0 ? 2 : 3;
                    if (drawers == 0)
                    {
                        Door(fx0, fx1, fy0, fy1, fz, innerW >= 16 * k ? 2 : 1);
                        break;
                    }
                    Drawers(fx0, fx1, fy0, fy1, fz + k, innerW >= 20 * k ? 2 : 1, rows);
                    // the drawer fronts sit one unit back, between the posts
                    break;
                }
            case 2:
                {
                    int dTop = fy0;
                    if (drawers > 0)
                    {
                        dTop = fy0 + drawers * 4 * k;
                        Drawers(fx0, fx1, fy0, dTop, fz + k, 1, drawers);
                        Beam(fx0, dTop, fz, fx1, dTop + k, fz + k);
                        dTop += k;
                    }
                    Door(fx0, fx1, dTop, fy1, fz, innerW >= 16 * k ? 2 : 1);
                    // a hanging rail inside
                    Beam(fx0, fy1 - 3 * k, (cz0 + cz1) / 2, fx1, fy1 - 2 * k, (cz0 + cz1) / 2 + k);
                    break;
                }
            case 3:
                {
                    int shelves = Math.Max(1, (fy1 - fy0) / (8 * k));
                    var rnd = new Random(W * 31 + H * 17 + D);
                    for (int i = 0; i <= shelves; i++)
                    {
                        int y = fy0 + (fy1 - fy0) * i / (shelves + 1) - (i == 0 ? k : 0);
                        if (i > 0) B(fx0, y - k, cz0, fx1, y, cz1 - 2 * k, BOARD);
                        if (!books) continue;
                        int yNext = fy0 + (fy1 - fy0) * (i + 1) / (shelves + 1) - k;
                        int space = yNext - y;
                        int x = fx0 + k;
                        while (x < fx1 - k)
                        {
                            int bw = k * (1 + rnd.Next(2));
                            int bh = Math.Max(2 * k, Math.Min(space - k, space - k - rnd.Next(3) * k));
                            if (rnd.Next(7) == 0) { x += bw + k; continue; }   // a gap
                            if (x + bw > fx1 - k) break;
                            byte c = (byte)(BOOK1 + rnd.Next(3));
                            B(x, y, cz0 + 2 * k, x + bw, y + bh, cz1 - 2 * k, c);
                            x += bw;
                        }
                    }
                    break;
                }
        }
        // feet: the posts stand on the floor, the plinth rail leaves a gap below
    }

    /// <summary>Frame-and-panel doors: stiles and rails flush with the front, the panel one unit back, knobs at the meeting edge.</summary>
    private void Door(int x0, int x1, int y0, int y1, int z, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int a = x0 + (x1 - x0) * i / count, b = x0 + (x1 - x0) * (i + 1) / count;
            int fw = Math.Max(k, Math.Min(2 * k, (b - a) / 5));
            B(a + fw, y0 + fw, z + k, b - fw, y1 - fw, z + 2 * k, PANEL);
            Beam(a, y0, z, a + fw, y1, z + k); Beam(b - fw, y0, z, b, y1, z + k);
            Beam(a + fw, y0, z, b - fw, y0 + fw, z + k); Beam(a + fw, y1 - fw, z, b - fw, y1, z + k);
            if (i > 0) B(a, y0, z - 0, a + (k > 1 ? k / 2 : 0), y1, z + k, SHADOW);
            int hx = count == 1 ? b - fw - k : (i == 0 ? b - fw - k : a + fw);
            int hy = (y0 + y1) / 2;
            B(hx, hy - k, z - k, hx + k, hy + k, z, METAL);
        }
    }

    // ================================================================== chest

    private void Chest(int W, int D, int H)
    {
        int lidT = Math.Max(2 * k, H / 5), hb = H - lidT;
        int pt = 2 * k;
        // corner posts, panels between them, bottom
        foreach (int x in new[] { 0, W - pt })
            foreach (int z in new[] { 0, D - pt })
                B(x, 0, z, x + pt, hb, z + pt, POST);
        B(pt, k, 0, W - pt, hb, k, PANEL); B(pt, k, D - k, W - pt, hb, D, PANEL);
        B(0, k, pt, k, hb, D - pt, PANEL); B(W - k, k, pt, W, hb, D - pt, PANEL);
        Beam(pt, 0, 0, W - pt, k, k); Beam(pt, 0, D - k, W - pt, k, D);
        B(k, k, k, W - k, 2 * k, D - k, BOARD);
        // lid with a raised middle, overhanging a little at the front
        B(0, hb, -k, W, hb + lidT - k, D, BOARD);
        B(k, hb + lidT - k, 0, W - k, hb + lidT, D - k, BOARD);
        // iron bands round body and lid, a lock plate
        foreach (int xb in new[] { W / 4 - k / 2, W - W / 4 - k / 2 - k + (k == 1 ? 1 : 0) })
        {
            B(xb, 0, -k, xb + k, hb, 0, METAL);
            B(xb, hb, -2 * k, xb + k, hb + lidT - k, -k, METAL);
            B(xb, hb + lidT - k, -k, xb + k, hb + lidT - k + k, 0, METAL);
            B(xb, hb + lidT, 0, xb + k, hb + lidT + k, D - k, METAL);
            B(xb, 0, D, xb + k, hb + lidT - k, D + k, METAL);
        }
        int lx = W / 2 - k;
        B(lx, hb - 3 * k, -k, lx + 2 * k, hb, 0, METAL);
        B(lx, hb - 3 * k, -2 * k, lx + 2 * k, hb - 2 * k, -k, SHADOW);
    }

    // ================================================================== beds

    private void Bed(int W, int L, int H, bool dbl)
    {
        int pt = lt + k;                         // posts are a unit thicker than legs
        int headH = Math.Max(H, 10 * k), footH = Math.Max(8 * k, headH * 3 / 4);
        int baseY = 3 * k, baseT = 3 * k, mattY = baseY + baseT;
        // base frame: rails along the length plus end rails (drawn first, the posts go through it)
        B(0, baseY, pt, W, baseY + baseT, L - pt, RAILZ);
        Beam(pt, baseY, 0, W - pt, baseY + baseT, pt);
        Beam(pt, baseY, L - pt, W - pt, baseY + baseT, L);
        Leg(0, L - pt, 0, headH, -1, 1, pt); Leg(W - pt, L - pt, 0, headH, 1, 1, pt);
        Leg(0, 0, 0, footH, -1, -1, pt); Leg(W - pt, 0, 0, footH, 1, -1, pt);
        // headboard and footboard on the middle row of the posts
        int zh = L - pt + (pt - k) / 2, zf = (pt - k) / 2;
        int bs = back == 0 ? 1 : back;
        Board(bs, pt, W - pt, mattY, headH - 2 * k, zh);
        Board(bs == 5 ? 1 : bs, pt, W - pt, mattY, footH - 2 * k, zf);
        int cr = crest == 0 ? 1 : crest;
        if (cr != 1)
        {
            int keepLt = lt; lt = pt;
            Crest(cr, pt, W - pt, headH - 2 * k, zh, 0, L - pt, W, headH);
            lt = keepLt;
        }
        if (!bedding) { B(pt, mattY - k, pt, W - pt, mattY, L - pt, BOARD); return; }
        // mattress, pillows, blanket with a turned-down sheet
        int mT = 2 * k;
        B(0, mattY, pt, W, mattY + mT, L - pt, MATT);
        B(pt, mattY, L - pt, W - pt, mattY + mT, L - pt + (pt - k) / 2, MATT);
        int pz1 = L - pt, pz0 = pz1 - Math.Max(4 * k, (L - 2 * pt) / 4);
        int pillows = dbl ? 2 : 1;
        for (int i = 0; i < pillows; i++)
        {
            int a = k + (W - 2 * k) * i / pillows, b = k + (W - 2 * k) * (i + 1) / pillows;
            B(a + (i > 0 ? k : 0), mattY + mT, pz0, b - (i < pillows - 1 ? k : 0), mattY + mT + k, pz1, PILLOW);
        }
        int bz = pz0 - 2 * k;
        B(0, mattY + mT, pt, W, mattY + mT + k, bz, BLANKET);
        B(0, mattY + mT, bz, W, mattY + mT + k, bz + 2 * k, PILLOW);
        B(-k, mattY - k, pt, 0, mattY + mT + k, bz, BLANKET);
        B(W, mattY - k, pt, W + k, mattY + mT + k, bz, BLANKET);
    }

    /// <summary>Headboard / footboard filling between posts in the chosen back style.</summary>
    private void Board(int style, int x0, int x1, int y0, int y1, int z)
    {
        if (y1 - y0 < 2 * k) return;
        switch (style)
        {
            case 2:
            case 4:
                {
                    Beam(x0, y1 - 2 * k, z, x1, y1, z + k);
                    int sw = style == 2 ? 2 * k : k;
                    int n = Math.Max(1, (x1 - x0 + k) / (sw + 2 * k));
                    for (int i = 0; i < n; i++)
                    {
                        int cx = x0 + (x1 - x0) * (2 * i + 1) / (2 * n) - sw / 2;
                        B(cx, y0, z, cx + sw, y1 - 2 * k, z + k, POST);
                    }
                    break;
                }
            case 3:
                for (int y = y1 - 2 * k; y >= y0; y -= 4 * k) Beam(x0, y, z, x1, y + 2 * k, z + k);
                break;
            default:
                B(x0, y0, z, x1, y1, z + k, PANEL);
                break;
        }
    }

    // ================================================================== palette

    private void SetPalette(string wood, string cloth)
    {
        int[] b;
        switch (wood)
        {
            case "Oak": b = new[] { 168, 124, 76 }; break;
            case "Pine": b = new[] { 200, 162, 108 }; break;
            case "Dark": b = new[] { 74, 50, 34 }; break;
            case "Birch": b = new[] { 214, 192, 150 }; break;
            case "Painted white": b = new[] { 224, 222, 212 }; break;
            case "Painted green": b = new[] { 72, 112, 82 }; break;
            default: b = new[] { 112, 76, 50 }; break;
        }
        sh.Palette[POST] = Tint(b, 1.0, 0, 0, 0);
        sh.Palette[RAILX] = Tint(b, 1.1, 34, 12, -18);
        sh.Palette[RAILZ] = Tint(b, 0.95, -14, 10, 26);
        sh.Palette[BOARD] = Tint(b, 1.3, 6, 6, 0);
        sh.Palette[PANEL] = Tint(b, 0.68, 0, 0, 0);
        sh.Palette[METAL] = C(62, 62, 66);
        int[] c;
        switch (cloth)
        {
            case "Green": c = new[] { 60, 110, 64 }; break;
            case "Blue": c = new[] { 50, 76, 140 }; break;
            case "Grey": c = new[] { 120, 120, 124 }; break;
            case "Beige": c = new[] { 200, 180, 146 }; break;
            case "Purple": c = new[] { 108, 64, 130 }; break;
            default: c = new[] { 156, 40, 40 }; break;
        }
        sh.Palette[CUSHION] = C(c[0], c[1], c[2]);
        sh.Palette[BLANKET] = C(c[0] * 9 / 10, c[1] * 9 / 10, c[2] * 9 / 10 + 6);
        sh.Palette[MATT] = C(214, 206, 186);
        sh.Palette[PILLOW] = C(236, 236, 230);
        sh.Palette[SHADOW] = C(34, 26, 20);
        sh.Palette[BOOK1] = C(140, 42, 36);
        sh.Palette[BOOK2] = C(44, 72, 120);
        sh.Palette[BOOK3] = C(62, 104, 62);
    }

    private static byte[] Tint(int[] b, double f, int dr, int dg, int db) =>
        C((int)(b[0] * f) + dr, (int)(b[1] * f) + dg, (int)(b[2] * f) + db);

    private static byte[] C(int r, int g, int b) =>
        new byte[] { (byte)Math.Max(0, Math.Min(255, r)), (byte)Math.Max(0, Math.Min(255, g)), (byte)Math.Max(0, Math.Min(255, b)), 255 };
}
