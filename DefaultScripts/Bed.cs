using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Beds: platform, wooden frame on legs, divan, four-poster, canopy, sleigh, bunk bed or a futon on a
// tatami mat; headboard and footboard styles; mattress, a duvet or quilt with the top folded back,
// pillows; optional nightstands with lamps, a rug and a bench at the foot.
//
// Coordinate system: X = width, Z = length, Y = up. The headboard is at +Z, the foot faces -Z (front).
//
// Palette: 1 frame, 2 headboard, 3 headboard padding, 4 mattress, 5 sheet, 6 blanket, 7 blanket fold /
//          pattern, 8 pillows, 9 legs and posts, 10 canopy fabric, 11 nightstands, 12 lamp shades,
//          13 lamp bases / handles, 14 rug, 15 rug border, 16 bench / ladder, 17 buttons
public class BedGenerator : IShapeGenerator
{
    public string Name => "Bed";
    public string DisplayName => Lang.L("Bed", "Кровать");
    public string Description => Lang.L(
        "Bed: platform, on legs, divan, four-poster, canopy, sleigh, bunk or futon; headboards, footboard, duvet with the top folded back, pillows, nightstands with lamps, rug, bench. Each part has its own color.",
        "Кровать: платформа, на ножках, бокс до пола, со столбами, с балдахином, «сани», двухъярусная или футон; изголовья, изножье, одеяло с отворотом, подушки, тумбочки с лампами, ковёр, банкетка. Каждый элемент своим цветом.");

    private static readonly string[] Frames = { "Platform", "Legs", "Divan", "Four-poster", "Canopy", "Sleigh", "Bunk", "Futon" };
    private static readonly string[] FramesRu = { "Платформа", "На ножках", "Бокс до пола", "Со столбами", "С балдахином", "«Сани»", "Двухъярусная", "Футон на татами" };
    private static readonly string[] Heads = { "Rounded panel", "Panel", "Upholstered", "Wingback", "Slatted", "Arched", "Iron" , "None" };
    private static readonly string[] HeadsRu = { "Панель со скруглением", "Прямая панель", "Мягкое с пуговицами", "С «ушами»", "Реечное", "Арка", "Кованое", "Нет" };
    private static readonly string[] Beddings = { "Duvet", "Rumpled", "Quilt", "Striped", "Sheet only" };
    private static readonly string[] BeddingsRu = { "Одеяло", "Мятое одеяло", "Лоскутное", "В полоску", "Только простыня" };
    private static readonly string[] Woods = { "Walnut", "Dark", "Oak", "White", "Black", "Grey" };
    private static readonly string[] WoodsRu = { "Орех", "Тёмное дерево", "Дуб", "Белый", "Чёрный", "Серый" };
    private static readonly string[] Cloths = { "Grey", "White", "Charcoal", "Blue", "Green", "Red", "Beige", "Pink", "Mustard" };
    private static readonly string[] ClothsRu = { "Серый", "Белый", "Графит", "Синий", "Зелёный", "Красный", "Бежевый", "Розовый", "Горчичный" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "frame", Label = Lang.L("Bed type", "Тип кровати"), Default = "Platform",
                             Type = ParameterType.Dropdown, DropdownValues = Frames, DropdownLabels = Lang.L(Frames, FramesRu) },
        new ShapeParameter { Id = "width", Label = Lang.L("Width", "Ширина"), Default = 30, Min = 8, Max = 16384 },
        new ShapeParameter { Id = "length", Label = Lang.L("Length", "Длина"), Default = 46, Min = 12, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Mattress top height", "Высота до верха матраса"), Default = 9, Min = 2, Max = 16384 },
        new ShapeParameter { Id = "headboard", Label = Lang.L("Headboard", "Изголовье"), Default = "Rounded panel",
                             Type = ParameterType.Dropdown, DropdownValues = Heads, DropdownLabels = Lang.L(Heads, HeadsRu) },
        new ShapeParameter { Id = "headHeight", Label = Lang.L("Headboard height", "Высота изголовья"), Default = 20, Min = 4, Max = 16384 },
        new ShapeParameter { Id = "footboard", Label = Lang.L("Footboard", "Изножье"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "bedding", Label = Lang.L("Bedding", "Постель"), Default = "Duvet",
                             Type = ParameterType.Dropdown, DropdownValues = Beddings, DropdownLabels = Lang.L(Beddings, BeddingsRu) },
        new ShapeParameter { Id = "cover", Label = Lang.L("Blanket covers, %", "Одеяло закрывает, %"), Default = 72, Min = 0, Max = 100 },
        new ShapeParameter { Id = "pillows", Label = Lang.L("Pillows", "Подушек"), Default = 2, Min = 0, Max = 6 },
        new ShapeParameter { Id = "nightstands", Label = Lang.L("Nightstands with lamps", "Тумбочки с лампами"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "rug", Label = Lang.L("Rug", "Ковёр"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "bench", Label = Lang.L("Bench at the foot", "Банкетка в ногах"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "wood", Label = Lang.L("Frame color", "Цвет рамы"), Default = "Walnut",
                             Type = ParameterType.Dropdown, DropdownValues = Woods, DropdownLabels = Lang.L(Woods, WoodsRu) },
        new ShapeParameter { Id = "blanket", Label = Lang.L("Blanket color", "Цвет одеяла"), Default = "Grey",
                             Type = ParameterType.Dropdown, DropdownValues = Cloths, DropdownLabels = Lang.L(Cloths, ClothsRu) },
        new ShapeParameter { Id = "accent", Label = Lang.L("Headboard / canopy color", "Цвет изголовья / балдахина"), Default = "Charcoal",
                             Type = ParameterType.Dropdown, DropdownValues = Cloths, DropdownLabels = Lang.L(Cloths, ClothsRu) },
        new ShapeParameter { Id = "seed", Label = Lang.L("Variant (seed)", "Вариант (зерно)"), Default = 1, Min = 0, Max = 9999 },
    };

    private const byte FRAME = 1, HEAD = 2, PAD = 3, MATT = 4, SHEET = 5, BLANKET = 6, FOLD = 7, PILLOW = 8, POST = 9, CANOPY = 10,
        STAND = 11, SHADE = 12, LAMP = 13, RUG = 14, RUGB = 15, BENCH = 16, BUTTON = 17;

    private GeneratedShape shape;
    private int W, L, frame, head, bedding, seed;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        frame = Math.Max(0, Array.IndexOf(Frames, p.GetString("frame", "Platform")));
        head = Math.Max(0, Array.IndexOf(Heads, p.GetString("headboard", "Rounded panel")));
        bedding = Math.Max(0, Array.IndexOf(Beddings, p.GetString("bedding", "Duvet")));
        W = GeneratorTools.Clamp(p.GetInt("width", 30), 8, 16384);
        L = GeneratorTools.Clamp(p.GetInt("length", 46), 12, 16384);
        int top = GeneratorTools.Clamp(p.GetInt("height", 9), 2, 16384);
        int headH = GeneratorTools.Clamp(p.GetInt("headHeight", 20), 4, 16384);
        bool foot = p.GetBool("footboard", false), stands = p.GetBool("nightstands", false), rug = p.GetBool("rug", false), bench = p.GetBool("bench", false);
        double cover = GeneratorTools.Clamp(p.GetInt("cover", 72), 0, 100) / 100.0;
        int pillows = GeneratorTools.Clamp(p.GetInt("pillows", 2), 0, 6);
        seed = GeneratorTools.Clamp(p.GetInt("seed", 1), 0, 9999);

        double u = Math.Max(1.0, W / 30.0);
        int hbT = Math.Max(2, (int)Math.Round(2 * u));                // headboard thickness
        int matT = Math.Max(2, Math.Min(5, top / 2));                  // mattress thickness
        if (frame == 7) { top = Math.Max(2, Math.Min(top, 4)); matT = Math.Max(2, top - 1); }
        if (frame == 1 || frame == 3 || frame == 4 || frame == 6) top = Math.Max(top, matT + 4);
        int deck = top - matT;                                          // mattress bottom
        int y0 = rug ? 1 : 0;

        int estH = frame == 6 ? top * 2 + 40 : frame >= 3 && frame <= 4 ? headH * 2 : headH;
        GeneratorTools.CheckVoxelBudget((long)(W + 30) * (L + 20) * (estH / 3 + 4));

        shape = GeneratedShape.Sparse();
        SetPalette(p.GetString("wood", "Walnut"), p.GetString("blanket", "Grey"), p.GetString("accent", "Charcoal"));

        if (rug)
        {
            int m = Math.Max(4, (int)Math.Round(6 * u));
            int rx0 = -m - (stands ? (int)Math.Round(4 * u) : 0), rx1 = W + m + (stands ? (int)Math.Round(4 * u) : 0);
            int rz0 = -m - (bench ? (int)Math.Round(10 * u) : 0), rz1 = L - (int)Math.Round(L * 0.25);
            int r = Math.Max(2, m / 2 + 1);
            for (int x = rx0; x < rx1; x++)
                for (int z = rz0; z < rz1; z++)
                {
                    if (!InRound(x, z, rx0, rz0, rx1, rz1, r)) continue;
                    bool border = !InRound(x, z, rx0 + 2, rz0 + 2, rx1 - 2, rz1 - 2, Math.Max(1, r - 2));
                    shape.Set(x, 0, z, border ? RUGB : RUG);
                }
        }

        // ---- bed levels (two for a bunk bed)
        int levels = frame == 6 ? 2 : 1;
        int bunkGap = Math.Max(top + 10, (int)Math.Round(top + 22 * u));
        int postW = Math.Max(2, (int)Math.Round(2 * u));
        for (int lv = 0; lv < levels; lv++)
        {
            int b = y0 + lv * bunkGap;
            Frame(b, deck, top, postW, lv);
            Sleeper(b, deck, top, cover, pillows, hbT, lv);
        }
        int yTop = y0 + (levels - 1) * bunkGap;

        // ---- headboard and footboard
        if (frame == 6)
        {
            // bunk: posts to the top, panels at both ends, guard rail and ladder
            int pt = yTop + top + Math.Max(4, (int)Math.Round(6 * u));
            foreach (int x in new[] { 0, W - postW }) foreach (int z in new[] { 0, L - postW }) Box(x, y0, z, x + postW, pt, z + postW, POST);
            for (int lv = 0; lv < levels; lv++)
            {
                int b = y0 + lv * bunkGap;
                Board(L - hbT, L, b + deck, b + top + Math.Max(3, (int)Math.Round(5 * u)), 0, W, head == 7 ? 1 : head, HEAD);
                Board(0, hbT, b + deck, b + top + Math.Max(2, (int)Math.Round(3 * u)), 0, W, head == 7 ? 1 : head, HEAD);
            }
            // guard rail along the upper bunk's front side (x = 0), open by the ladder
            int ladW = Math.Max(5, (int)Math.Round(8 * u));
            int gy = yTop + top + Math.Max(2, (int)Math.Round(4 * u));
            Box(0, gy - 1, ladW + postW, 1, gy, L - postW, POST);
            for (int z = ladW + postW + 3; z < L - postW; z += 4) Box(0, yTop + top, z, 1, gy, z + 1, POST);
            // ladder in front of the open end
            int lx0 = -2, lz0 = postW;
            Box(lx0, y0, lz0, lx0 + 1, gy + 1, lz0 + 1, BENCH);
            Box(lx0, y0, lz0 + ladW - 1, lx0 + 1, gy + 1, lz0 + ladW, BENCH);
            for (int y = y0 + 4; y < gy; y += 4) Box(lx0, y, lz0, lx0 + 1, y + 1, lz0 + ladW, BENCH);
        }
        else if (head != 7 || frame == 3 || frame == 4)
        {
            int hb = head == 7 ? 1 : head;
            int hTop = y0 + Math.Max(headH, top + 3);
            if (frame == 5) hTop = y0 + Math.Max(headH, top + 6);
            int hx0 = frame == 2 || frame == 0 ? -1 : 0, hx1 = W - hx0;
            if (frame == 7) { hx0 = 0; hx1 = W; hTop = y0 + Math.Min(headH, top + 8); }
            if (frame == 5) Sleigh(L - hbT, L, y0, hTop, true);
            else Board(L - hbT, L, y0 + (frame == 1 ? 0 : 0), hTop, hx0, hx1, hb, HEAD);
            if (foot || frame == 5)
            {
                int fTop = y0 + Math.Max(top + 2, (frame == 5 ? top + 4 : top + (hTop - y0 - top) / 3));
                if (frame == 5) Sleigh(0, hbT, y0, fTop, false);
                else Board(0, hbT, y0, fTop, hx0, hx1, hb == 2 || hb == 3 ? 1 : hb, HEAD);
            }
        }

        // ---- posts, canopy and curtains
        if (frame == 3 || frame == 4)
        {
            int pt = y0 + Math.Max(headH + 8, (int)Math.Round(top + 30 * u));
            foreach (int x in new[] { 0, W - postW })
                foreach (int z in new[] { 0, L - postW })
                {
                    Box(x, y0, z, x + postW, pt, z + postW, POST);
                    // finial
                    Box(x, pt, z, x + postW, pt + 1, z + postW, FRAME);
                }
            int rt = pt - 1;
            Box(0, rt - 1, 0, W, rt, postW, FRAME); Box(0, rt - 1, L - postW, W, rt, L, FRAME);
            Box(0, rt - 1, 0, postW, rt, L, FRAME); Box(W - postW, rt - 1, 0, W, rt, L, FRAME);
            if (frame == 4)
            {
                // fabric roof with a scalloped valance, curtains gathered at the posts
                Box(0, rt, 0, W, rt + 1, L, CANOPY);
                int val = Math.Max(2, (int)Math.Round(3 * u));
                for (int x = 0; x < W; x++)
                    for (int z = 0; z < L; z++)
                    {
                        bool edge = x == 0 || x == W - 1 || z == 0 || z == L - 1;
                        if (!edge) continue;
                        int k = (x + z) % 6;
                        int drop = val - (k == 0 || k == 5 ? 1 : 0);
                        for (int y = rt - drop; y < rt; y++) shape.Set(x < W / 2 ? x - (x == 0 ? 1 : 0) : x + (x == W - 1 ? 1 : 0), y, z == 0 ? -1 : z == L - 1 ? L : z, CANOPY);
                    }
                int cw = Math.Max(2, (int)Math.Round(3 * u));
                foreach (int x in new[] { -1, W }) foreach (int z in new[] { 0, L - cw - 1 })
                    {
                        int tie = y0 + top + Math.Max(3, (rt - y0 - top) / 3);
                        for (int y = y0 + 1; y < rt; y++)
                        {
                            // narrow at the tie, flaring above and below
                            int w = y < tie ? Math.Max(1, cw * (tie - y) / Math.Max(1, tie - y0) + 1) : Math.Max(1, cw * (y - tie) / Math.Max(1, rt - tie) + 1);
                            int za = z == 0 ? 0 : L - w, zb = z == 0 ? w : L;
                            Box(x, y, za, x + 1, y + 1, zb, CANOPY);
                        }
                        Box(x, tie, z == 0 ? 0 : L - 2, x + 1, tie + 1, z == 0 ? 2 : L, FOLD);
                    }
            }
        }

        // ---- nightstands with lamps
        if (stands)
        {
            int sw = Math.Max(6, (int)Math.Round(9 * u)), sd = Math.Max(6, (int)Math.Round(9 * u));
            int sh = Math.Max(5, top + (int)Math.Round(2 * u));
            int gap = 1;
            foreach (bool left in new[] { true, false })
            {
                int x0 = left ? -gap - sw - (frame == 2 || frame == 0 ? 1 : 0) : W + gap + (frame == 2 || frame == 0 ? 1 : 0);
                int z1 = L, z0 = L - sd;
                Box(x0, y0, z0 + 1, x0 + sw, y0 + sh - 1, z1, STAND);
                Box(x0, y0 + sh - 1, z0, x0 + sw, y0 + sh, z1, FRAME);
                // drawer seam and handle on the front
                int dy = y0 + sh / 2;
                Box(x0 + 1, dy, z0, x0 + sw - 1, dy + 1, z0 + 1, PAD);
                shape.Set(x0 + sw / 2, dy + 2, z0, LAMP);
                // lamp
                int lx = x0 + sw / 2, lz = z0 + sd / 2, ly = y0 + sh;
                int lb = Math.Max(1, (int)Math.Round(u));
                Box(lx - lb, ly, lz - lb, lx + lb + 1, ly + 1, lz + lb + 1, LAMP);
                int stem = Math.Max(3, (int)Math.Round(4 * u));
                Box(lx, ly + 1, lz, lx + 1, ly + 1 + stem, lz + 1, LAMP);
                int sr = Math.Max(2, (int)Math.Round(3 * u)), sH = Math.Max(3, (int)Math.Round(4 * u));
                for (int y = 0; y < sH; y++)
                {
                    double r = sr + 0.5 - y * 0.6 / Math.Max(1, sH - 1) * sr * 0.5;
                    for (int x = lx - sr - 1; x <= lx + sr + 1; x++)
                        for (int z = lz - sr - 1; z <= lz + sr + 1; z++)
                        {
                            double dx = x - lx, dz = z - lz;
                            if (dx * dx + dz * dz <= r * r) shape.Set(x, ly + stem + y - 1, z, SHADE);
                        }
                }
            }
        }

        // ---- bench at the foot
        if (bench)
        {
            int bw = Math.Max(6, W - (int)Math.Round(6 * u)), bd = Math.Max(4, (int)Math.Round(6 * u)), bh = Math.Max(4, top - 2);
            int bx = (W - bw) / 2, bz1 = -2, bz0 = bz1 - bd;
            foreach (int x in new[] { bx, bx + bw - 1 }) foreach (int z in new[] { bz0, bz1 - 1 }) Box(x, y0, z, x + 1, y0 + bh - 2, z + 1, POST);
            Box(bx, y0 + bh - 2, bz0, bx + bw, y0 + bh, bz1, BENCH);
            for (int x = bx + 2; x < bx + bw - 1; x += 3) shape.Set(x, y0 + bh - 1, bz0 + bd / 2, BUTTON);
        }
        return shape;
    }

    // ------------------------------------------------------------------ parts

    private void Frame(int b, int deck, int top, int postW, int level)
    {
        switch (frame)
        {
            case 0: // platform: a recessed dark plinth and a deck wider than the mattress
                Box(2, b, 2, W - 2, b + 1, L - 2, POST);
                Box(-1, b + 1, -1, W + 1, b + deck, L, FRAME);
                break;
            case 2: // divan: fabric box down to the floor
                Box(0, b + 1, 0, W, b + deck, L, PAD);
                Box(1, b, 1, W - 1, b + 1, L - 1, POST);
                break;
            case 5: // sleigh: solid side panels
                Box(0, b + 2, 0, W, b + deck, L, FRAME);
                Box(1, b, 1, W - 1, b + 2, L - 1, POST);
                break;
            case 7: // futon on a tatami mat
                {
                    int m = Math.Max(2, W / 10);
                    Box(-m, b, -m, W + m, b + 1, L + m, RUG);
                    for (int x = -m; x < W + m; x++) { shape.Set(x, b, -m, RUGB); shape.Set(x, b, L + m - 1, RUGB); }
                    for (int z = -m; z < L + m; z++) { shape.Set(-m, b, z, RUGB); shape.Set(W + m - 1, b, z, RUGB); }
                    break;
                }
            default: // wooden frame on legs (also four-poster, canopy, bunk)
                {
                    int legH = Math.Max(1, deck - 3);
                    int rail = Math.Max(2, deck - legH);
                    Box(0, b + legH, 0, W, b + legH + rail, 1, FRAME);
                    Box(0, b + legH, L - 1, W, b + legH + rail, L, FRAME);
                    Box(0, b + legH, 0, 1, b + legH + rail, L, FRAME);
                    Box(W - 1, b + legH, 0, W, b + legH + rail, L, FRAME);
                    // slats under the mattress
                    for (int z = 2; z < L - 2; z += 3) Box(1, b + deck - 1, z, W - 1, b + deck, z + 1, FRAME);
                    if (frame == 1)
                    {
                        int lw = Math.Max(2, postW);
                        foreach (int x in new[] { 0, W - lw }) foreach (int z in new[] { 0, L - lw, (L - lw) / 2 })
                                Box(x, b, z, x + lw, b + legH, z + lw, POST);
                    }
                    break;
                }
        }
    }

    /// <summary>Mattress, sheet, blanket with the fold, pillows.</summary>
    private void Sleeper(int b, int deck, int top, double cover, int pillows, int hbT, int level)
    {
        int m = frame == 7 ? 0 : 1;
        int x0 = m, x1 = W - m, z0 = m, z1 = L - (frame == 7 ? 0 : hbT);
        if (frame == 6) z0 = Math.Max(z0, 2);
        int yb = b + deck, yt = b + top;
        // mattress with rounded top edge and a sheet on top
        for (int x = x0; x < x1; x++)
            for (int z = z0; z < z1; z++)
                for (int y = yb; y < yt; y++)
                {
                    bool edgeX = x == x0 || x == x1 - 1, edgeZ = z == z0 || z == z1 - 1;
                    if (y == yt - 1 && edgeX && edgeZ) continue;
                    shape.Set(x, y, z, y == yt - 1 ? SHEET : MATT);
                }

        // pillows at the head, side by side
        int pz1 = z1 - 1;
        int pd = Math.Max(3, Math.Min(8, (int)Math.Round(L * 0.15)));
        int pAreaTop = yt;
        if (pillows > 0)
        {
            int rows = pillows > 3 ? 2 : 1;
            int perRow = (pillows + rows - 1) / rows;
            int gap = 1;
            int pw = Math.Max(3, (x1 - x0 - 2 - gap * (perRow - 1)) / perRow);
            int ph = Math.Max(2, Math.Min(4, (int)Math.Round(W / 10.0)));
            int placed = 0;
            for (int r = 0; r < rows; r++)
            {
                int inRow = Math.Min(perRow, pillows - placed);
                int total = inRow * pw + (inRow - 1) * gap;
                int sx = x0 + (x1 - x0 - total) / 2;
                int zb = pz1 - r * (pd - 1);
                for (int i = 0; i < inRow; i++)
                {
                    int px = sx + i * (pw + gap);
                    for (int x = px; x < px + pw; x++)
                        for (int z = zb - pd + 1; z <= zb; z++)
                            for (int y = yt; y < yt + ph + (r == 0 ? 1 : 0); y++)
                            {
                                bool ex = x == px || x == px + pw - 1, ez = z == zb - pd + 1 || z == zb;
                                int lift = r == 0 && z > zb - pd / 2 ? 1 : 0;   // propped against the headboard
                                if (y >= yt + ph - 1 + lift) continue;
                                if (ex && ez && y != yt) continue;
                                if ((ex || ez) && y >= yt + ph - 1 + lift - 1 && ph > 2) continue;
                                shape.Set(x, y, z, PILLOW);
                            }
                    placed++;
                }
            }
        }

        if (bedding == 4 || cover <= 0) return;
        // blanket: over the top from the foot up to `cover` of the length, hanging down the sides and the foot
        int coverZ = z0 + (int)Math.Round((z1 - z0) * cover);
        if (pillows > 0) coverZ = Math.Min(coverZ, pz1 - pd + 1);
        int drop = frame == 7 ? Math.Max(1, top - 1) : Math.Max(2, Math.Min(top - 1, (int)Math.Round((top - deck) * 1.2)));
        int foldW = Math.Max(2, (int)Math.Round(L * 0.07));
        var rnd = new Random(seed * 31 + 7);
        var bump = new Dictionary<(int, int), int>();
        if (bedding == 1)
            for (int i = 0; i < (W * L) / 40; i++)
            {
                int bx = rnd.Next(x0, x1), bz = rnd.Next(z0, Math.Max(z0 + 1, coverZ)), len = rnd.Next(3, 9);
                bool alongX = rnd.Next(2) == 0;
                for (int k = 0; k < len; k++) bump[(alongX ? bx + k : bx, alongX ? bz : bz + k)] = 1;
            }
        for (int x = x0 - 1; x <= x1; x++)
            for (int z = z0 - 1; z < coverZ; z++)
            {
                bool side = x == x0 - 1 || x == x1 || z == z0 - 1;
                if (side)
                {
                    // hanging edge
                    bool corner = (x == x0 - 1 || x == x1) && z == z0 - 1;
                    for (int y = yt - drop + (corner ? 1 : 0); y < yt; y++) shape.Set(x, y, z, BLANKET);
                    continue;
                }
                bool foldBand = z >= coverZ - foldW;
                byte c = BLANKET;
                if (foldBand) c = FOLD;
                else if (bedding == 2) c = (((x - x0) / 5 + (z - z0) / 5) % 2 == 0) ? BLANKET : FOLD;
                else if (bedding == 3) c = ((x - x0) / 3 % 2 == 0) ? BLANKET : FOLD;
                int h = 1 + (foldBand ? 1 : 0) + (bump.ContainsKey((x, z)) ? 1 : 0);
                for (int y = yt; y < yt + h; y++) shape.Set(x, y, z, c);
                // the blanket covers the sheet: replace the sheet layer under it
                shape.Set(x, yt - 1, z, MATT);
            }
    }

    /// <summary>Headboard or footboard across X between z0..z1 (exclusive), y from yb to yt.</summary>
    private void Board(int z0, int z1, int yb, int yt, int x0, int x1, int style, byte col)
    {
        int w = x1 - x0, h = yt - yb;
        int r = Math.Max(2, Math.Min(w, h) / 4);
        for (int x = x0; x < x1; x++)
            for (int y = yb; y < yt; y++)
            {
                int lx = x - x0, ly = y - yb, fromTop = yt - 1 - y;
                bool inside = true;
                byte c = col;
                switch (style)
                {
                    case 0: // rounded corners
                        {
                            int cx = lx < r ? r - lx : lx >= w - r ? lx - (w - r - 1) : 0;
                            int cy = fromTop < r ? r - fromTop : 0;
                            if (cx > 0 && cy > 0 && cx * cx + cy * cy > r * r + r) inside = false;
                            // inset border line
                            if (inside && (lx == 1 || lx == w - 2 || fromTop == 1) && ly > 1 && lx > 0 && lx < w - 1) c = PAD;
                            break;
                        }
                    case 2: case 3: // upholstered (and wingback): padded panel with a frame, buttons
                        {
                            bool rim = lx == 0 || lx == w - 1 || fromTop == 0;
                            c = rim ? col : PAD;
                            if (!rim && ly > 2 && (fromTop - 2) % 3 == 0 && ((lx + ((fromTop - 2) / 3 % 2) * 2) % 4 == 0)) c = BUTTON;
                            break;
                        }
                    case 4: // slatted: rails top and bottom, vertical slats
                        {
                            bool rail = fromTop < 2 || (ly >= h / 3 && ly < h / 3 + 1);
                            bool slat = lx % 3 == 0 || lx == w - 1;
                            inside = rail || slat || ly < h / 3;
                            break;
                        }
                    case 5: // arched top
                        {
                            double t = (lx + 0.5) / w * 2 - 1;
                            int archTop = (int)Math.Round(h - (h / 4.0) * t * t) - (h / 4);
                            inside = ly < archTop + h / 4 - (int)(h / 4 * Math.Abs(t) * 0.0) && ly < h - (int)Math.Round((h / 4.0) * t * t);
                            if (inside && ly >= h - (int)Math.Round((h / 4.0) * t * t) - 1) c = PAD;
                            break;
                        }
                    case 6: // iron: frame of thin bars with rings
                        {
                            bool post = lx < 2 || lx >= w - 2;
                            bool rail = fromTop == 0 || ly == h / 3 || ly == h / 3 + 1;
                            bool bar = (lx - 2) % 4 == 0 && ly > h / 3 && fromTop > 0;
                            // rings between the bars in the upper part
                            int ringC = h / 3 + (h - h / 3) / 2;
                            int cell = (lx - 2) / 4;
                            double rx = lx - (2 + cell * 4 + 2), ry = ly - ringC;
                            double rr = rx * rx + ry * ry;
                            bool ring = rr >= 1.5 && rr <= 4.2 && lx > 2 && lx < w - 2 && cell % 2 == 0;
                            inside = post || rail || bar || ring || ly < h / 3 && (lx < 2 || lx >= w - 2);
                            c = post ? POST : FRAME;
                            if (ly < h / 3 && !post) inside = false;
                            break;
                        }
                }
                if (!inside) continue;
                // padding and buttons only on the face towards the bed, the back stays plain
                int inner = z0 < L / 2 ? z1 - 1 : z0;
                for (int z = z0; z < z1; z++)
                    shape.Set(x, y, z, z == inner || (c != PAD && c != BUTTON) ? c : col);
            }
        if (style == 3)
        {
            // wings: short side panels coming forward at both ends of the top half
            int wing = Math.Max(2, (z1 - z0) * 2);
            int fwd = z0 < L / 2 ? 1 : -1;
            for (int y = yb + h / 3; y < yt; y++)
                for (int k = 0; k < wing; k++)
                {
                    int z = fwd > 0 ? z1 + k : z0 - 1 - k;
                    if (y >= yt - 1 - k / 2) continue;
                    shape.Set(x0, y, z, col); shape.Set(x0 + 1, y, z, PAD);
                    shape.Set(x1 - 1, y, z, col); shape.Set(x1 - 2, y, z, PAD);
                }
        }
        if (style == 2 || style == 3)
        {
            // padding: one more layer in front of the panel, inside the frame
            int z = z0 < L / 2 ? z1 : z0 - 1;
            for (int x = x0 + 1; x < x1 - 1; x++)
                for (int y = Math.Max(yb, yb + (yt - yb) / 3); y < yt - 1; y++)
                {
                    byte cc = shape.Get(x, y, z0 < L / 2 ? z1 - 1 : z0);
                    shape.Set(x, y, z, cc == BUTTON ? BUTTON : PAD);
                }
        }
    }

    /// <summary>Sleigh bed end: a solid board curling outwards at the top.</summary>
    private void Sleigh(int z0, int z1, int yb, int yt, bool headEnd)
    {
        int h = yt - yb;
        int curl = Math.Max(2, h / 4);
        for (int y = yb; y < yt; y++)
        {
            int k = y - (yt - curl);
            int lean = k > 0 ? (int)Math.Round(curl - Math.Sqrt(Math.Max(0, curl * curl - k * k)) + k * 0.5) : 0;
            for (int x = 0; x < W; x++)
                for (int z = z0; z < z1; z++)
                    shape.Set(x, y, headEnd ? z + lean : z - lean, y >= yt - 1 ? PAD : FRAME);
        }
    }

    private void Box(int x0, int y0, int z0, int x1, int y1, int z1, byte c)
    {
        if (x1 <= x0 || y1 <= y0 || z1 <= z0) return;
        shape.FillBox(x0, y0, z0, x1, y1, z1, c);
    }

    private static bool InRound(int x, int z, int x0, int z0, int x1, int z1, int r)
    {
        if (x < x0 || x >= x1 || z < z0 || z >= z1) return false;
        int dx = x < x0 + r ? x0 + r - x : x >= x1 - r ? x - (x1 - r - 1) : 0;
        int dz = z < z0 + r ? z0 + r - z : z >= z1 - r ? z - (z1 - r - 1) : 0;
        return dx * dx + dz * dz <= r * r;
    }

    private void SetPalette(string wood, string blanket, string accent)
    {
        byte[] w;
        switch (wood)
        {
            case "Dark": w = new byte[] { 62, 44, 32 }; break;
            case "Oak": w = new byte[] { 182, 142, 94 }; break;
            case "White": w = new byte[] { 226, 224, 218 }; break;
            case "Black": w = new byte[] { 34, 34, 38 }; break;
            case "Grey": w = new byte[] { 120, 122, 126 }; break;
            default: w = new byte[] { 110, 74, 48 }; break;
        }
        byte[] bl = Cloth(blanket), ac = Cloth(accent);
        shape.Palette[FRAME] = C(w);
        shape.Palette[HEAD] = C(accent == blanket ? Mul(ac, 0.8) : ac);
        shape.Palette[PAD] = C(Mul(ac, 1.18));
        shape.Palette[MATT] = C(new byte[] { 214, 212, 206 });
        shape.Palette[SHEET] = C(new byte[] { 236, 236, 232 });
        shape.Palette[BLANKET] = C(bl);
        shape.Palette[FOLD] = C(Mix(bl, new byte[] { 240, 240, 236 }, 0.55));
        shape.Palette[PILLOW] = C(new byte[] { 226, 226, 222 });
        shape.Palette[POST] = C(Mul(w, 0.8));
        shape.Palette[CANOPY] = C(Mix(ac, new byte[] { 240, 236, 228 }, 0.35));
        shape.Palette[STAND] = C(Mul(w, 0.92));
        shape.Palette[SHADE] = C(new byte[] { 238, 228, 200 });
        shape.Palette[LAMP] = C(new byte[] { 180, 150, 90 });
        shape.Palette[RUG] = C(new byte[] { 30, 140, 120 });
        shape.Palette[RUGB] = C(new byte[] { 20, 96, 84 });
        shape.Palette[BENCH] = C(Mul(ac, 1.05));
        shape.Palette[BUTTON] = C(Mul(ac, 0.6));
        if (frame == 7) { shape.Palette[RUG] = C(new byte[] { 190, 182, 122 }); shape.Palette[RUGB] = C(new byte[] { 40, 60, 40 }); }
    }

    private static byte[] Cloth(string n)
    {
        switch (n)
        {
            case "White": return new byte[] { 232, 232, 236 };
            case "Charcoal": return new byte[] { 62, 64, 68 };
            case "Blue": return new byte[] { 58, 92, 150 };
            case "Green": return new byte[] { 72, 120, 84 };
            case "Red": return new byte[] { 160, 44, 44 };
            case "Beige": return new byte[] { 200, 182, 150 };
            case "Pink": return new byte[] { 226, 160, 176 };
            case "Mustard": return new byte[] { 204, 156, 58 };
            default: return new byte[] { 120, 122, 126 };
        }
    }

    private static byte[] Mul(byte[] c, double k) => new[] { (byte)Math.Min(255, c[0] * k), (byte)Math.Min(255, c[1] * k), (byte)Math.Min(255, c[2] * k) };
    private static byte[] Mix(byte[] a, byte[] b, double t) => new[] { (byte)(a[0] + (b[0] - a[0]) * t), (byte)(a[1] + (b[1] - a[1]) * t), (byte)(a[2] + (b[2] - a[2]) * t) };
    private static byte[] C(byte[] c) => new byte[] { c[0], c[1], c[2], 255 };
}
