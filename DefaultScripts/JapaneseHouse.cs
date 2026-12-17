using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Japanese-style house built from hand-made references (a Himeji-like shoin house, a Kyoto
// machiya shop, a kura storehouse, a tiled shop with a porch).
//
// Coordinate system: X = width, Y = up, Z = depth. The entrance is on the -Z side.
//
// Shapes: the main block is along X at the front; wings run back (+Z) from it and can have
// fewer floors; their roofs run into the main roof.
//   "Rectangle"  main block only
//   "L-shape"    one wing at the +X end
//   "U-shape"    wings at both ends, an open yard between them
//   "T-shape"    one wing in the middle
//   "Courtyard"  a second block at the back joined by both wings: a closed ring around an empty yard
//   "Staggered"  (from a two-storey house with a side wing) annexes in a chain to the +X side, each
//                shifted forward or back by whole bays, touching or joined by a covered passage
// Roofs: "Irimoya" (hip-and-gable), "Kirizuma" (gable), "Yosemune" (hip).
// Wall styles:
//   "Shoin"    oak posts, white plaster, shoji and lattice windows, boarded upper floors
//   "Machiya"  dark timber, koshi slat lattice on the ground floor, mushiko slot windows above
//   "Kura"     thick plaster walls, dark namako base with a white grid, small barred windows
//              with little tile hoods, plaster flaring up into the eaves
//   "Monastery" (from a monastery guest house) white board siding, glass windows with mullions
//              and a sill board, fretwork lattice panels on both sides of each window
//   "Farmhouse" (minka) dark posts, plaster over a dark board wainscot, paper lattice windows
//   "Painted"  (pavilion) grey stone posts, plaster panels painted with blossoming branches and
//              koi, a red band along the foot of the wall
//   "Log"      (kitchen house) horizontal logs crossing at the corners, small woven windows
// Tiles:
//   "Hongawara"  round tiles: 4-voxel tubes every 5 voxels down the slope, flat channels
//                between them, round end discs with a dark centre along the eaves
//   "Ribbed"     simple 2x2 ribs every 8 voxels
//   "Flat"       smooth tiles
//   "Wood shingle" thin boards in courses across the slope (kokerabuki)
//   "Thatch"     thick straw with courses and a blunt eave (kayabuki)
// Ridges: tiled, or dark with the ends curling up like horns (monastery style).
//
// Upper floors can get an opening for stairs from the stair generators.
//
// Enclosure (optional, from a walled temple residence): a tsuiji-bei wall round the whole house, a
// stone footing, plaster with three lines under a small tiled roof hipped round the corners, and a
// roofed gate in front of the entrance.
//
// Interior (optional): each floor is split into rooms of about 6 blocks along the long side, in two
// rows when the house is deep. Rooms are divided by sliding panels (plain, gold, ink landscape or
// shoji) with a pierced transom above, and one bay of every partition stays open. Each room gets a
// purpose (guest room with an alcove, living room, study, bedroom, storeroom, kitchen, hearth room,
// altar hall, shop, tea room) chosen by the wall style, the least used one first, so neighbouring
// rooms differ; furniture is kept clear of doorways and tall pieces stay off windows. The front door
// opens onto an earth floor (doma), with a stove in farmhouses and town houses.
//
// Palette: 1 posts & beams, 2 dark timber (lattice, boards, rafters), 3 plaster,
//          4 roof tiles (base), 5 round tiles / ribs / ridge, 6 stone, 7 floor boards,
//          8 glass, 9 shoji paper, 10 accent band, 11 tile end discs, 12 namako base,
//          13 siding lines, 14 blossom pink, 15 paint red, 16 logs, 17 log seams,
//          18 lantern paper, 19 dark ridges, 20 red lacquer, 21 tatami, 22 tatami borders,
//          23 sliding panel paper, 24 gold leaf, 25 dark gold, 26 indigo cloth, 27 red cloth,
//          28 earth floor, 29 glazed pottery, 30 greenery, 31 enclosure tiles, 32 enclosure ribs,
//          33 enclosure footing, 34 enclosure plaster, 35 enclosure lines
public class JapaneseHouseGenerator : IShapeGenerator
{
    public string Name => "Japanese House";
    public string DisplayName => Lang.L("Japanese House", "Японский дом");
    public string Description => Lang.L(
        "Japanese house: shoin, machiya, kura, monastery, farmhouse, painted pavilion or log walls; curved roof with round tiles, wood shingles or thatch; pent roofs, balcony, porch, veranda with railing, hanging lanterns, round gable window. Rectangle, L, U, T, courtyard or staggered plan, three roof types, adjustable window frequency. Optional interior: rooms with sliding panels, tatami and furniture. Optional enclosure wall with a roofed gate.",
        "Японский дом: стены сёин, мати-я, кура, монастырские, крестьянские, расписные или бревенчатые; изогнутая крыша с черепицей, гонтом или соломой; навесы-хисаси, балкон, крыльцо, веранда с перилами, фонари, круглое окно в щипце. Прямоугольный, Г, П, Т-образный, каре с двором или корпуса уступами, три типа крыши, частота окон настраивается. Интерьер по желанию: комнаты с раздвижными перегородками, татами и мебелью. По желанию ограда с крытыми воротами.");

    private static readonly string[] Shapes   = { "Rectangle", "L-shape", "U-shape", "T-shape", "Courtyard", "Staggered" };
    private static readonly string[] ShapesRu = { "Прямоугольный", "Г-образный", "П-образный", "Т-образный", "Каре с двором", "Уступами (корпуса со сдвигом)" };
    private static readonly string[] Roofs    = { "Irimoya", "Kirizuma", "Yosemune" };
    private static readonly string[] RoofsRu  = { "Иримоя (со щипцом)", "Киридзума (двускатная)", "Ёсэмунэ (вальмовая)" };
    private static readonly string[] Styles   = { "Shoin", "Machiya", "Kura", "Monastery", "Farmhouse", "Painted", "Log" };
    private static readonly string[] StylesRu = { "Сёин (со штукатуркой)", "Мати-я (городской дом)", "Кура (склад)",
                                                  "Монастырский (обшивка, окна с решётками)", "Крестьянский (минка)", "Расписной павильон", "Бревенчатый (кухня)" };
    private static readonly string[] Tiles    = { "Hongawara", "Ribbed", "Flat", "Wood shingle", "Thatch" };
    private static readonly string[] TilesRu  = { "Хонгавара (круглая)", "С рёбрами", "Гладкая", "Деревянный гонт", "Соломенная" };
    private static readonly string[] TileCols   = { "Dark grey", "Grey", "Brown", "Red", "Black", "Orange" };
    private static readonly string[] TileColsRu = { "Тёмно-серая", "Серая", "Коричневая", "Красная", "Чёрная", "Рыжая" };
    private static readonly string[] Ridges   = { "Tiled", "Dark, curled ends" };
    private static readonly string[] RidgesRu = { "Черепичные", "Тёмные с загнутыми концами" };
    private static readonly string[] Pents    = { "None", "Front", "All sides" };
    private static readonly string[] PentsRu  = { "Нет", "По фасаду", "Со всех сторон" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "shape", Label = Lang.L("Shape", "Форма"), Default = "Rectangle",
                             Type = ParameterType.Dropdown, DropdownValues = Shapes, DropdownLabels = Lang.L(Shapes, ShapesRu) },
        new ShapeParameter { Id = "style", Label = Lang.L("Wall style", "Стиль стен"), Default = "Shoin",
                             Type = ParameterType.Dropdown, DropdownValues = Styles, DropdownLabels = Lang.L(Styles, StylesRu) },
        new ShapeParameter { Id = "baysX",  Label = Lang.L("Bays along X", "Пролётов по X"),        Default = 5,  Min = 1, Max = 512 },
        new ShapeParameter { Id = "baysZ",  Label = Lang.L("Bays along Z", "Пролётов по Z"),        Default = 3,  Min = 1, Max = 512 },
        new ShapeParameter { Id = "floors", Label = Lang.L("Floors", "Этажей"),                     Default = 2,  Min = 1, Max = 256 },
        new ShapeParameter { Id = "wingBaysX",  Label = Lang.L("Wing width, bays", "Крыло: ширина, пролётов"),   Default = 2, Min = 1, Max = 512 },
        new ShapeParameter { Id = "wingBaysZ",  Label = Lang.L("Wing length, bays (yard depth)", "Крыло: длина, пролётов (глубина двора)"), Default = 3, Min = 1, Max = 512 },
        new ShapeParameter { Id = "wingFloors", Label = Lang.L("Wing floors", "Крыло: этажей"),                 Default = 1, Min = 1, Max = 256 },
        new ShapeParameter { Id = "bay",    Label = Lang.L("Bay size", "Размер пролёта"),           Default = 32, Min = 16, Max = 128 },
        new ShapeParameter { Id = "floorHeight", Label = Lang.L("Floor height", "Высота этажа"),    Default = 64, Min = 32, Max = 256 },
        new ShapeParameter { Id = "plinth", Label = Lang.L("Plinth height", "Высота цоколя"),       Default = 12, Min = 4, Max = 64 },
        new ShapeParameter { Id = "veranda", Label = Lang.L("Veranda width (engawa)", "Ширина веранды (энгава)"), Default = 0, Min = 0, Max = 64 },
        new ShapeParameter { Id = "roof",   Label = Lang.L("Roof", "Крыша"), Default = "Irimoya",
                             Type = ParameterType.Dropdown, DropdownValues = Roofs, DropdownLabels = Lang.L(Roofs, RoofsRu) },
        new ShapeParameter { Id = "tiles",  Label = Lang.L("Tiles", "Черепица"), Default = "Hongawara",
                             Type = ParameterType.Dropdown, DropdownValues = Tiles, DropdownLabels = Lang.L(Tiles, TilesRu) },
        new ShapeParameter { Id = "tileColor", Label = Lang.L("Tile colour", "Цвет черепицы"), Default = "Dark grey",
                             Type = ParameterType.Dropdown, DropdownValues = TileCols, DropdownLabels = Lang.L(TileCols, TileColsRu) },
        new ShapeParameter { Id = "pitch",    Label = Lang.L("Roof pitch %", "Уклон крыши %"),       Default = 65, Min = 20, Max = 150 },
        new ShapeParameter { Id = "curve",    Label = Lang.L("Roof curve %", "Изгиб крыши %"),       Default = 50, Min = 0,  Max = 90 },
        new ShapeParameter { Id = "overhang", Label = Lang.L("Eave overhang", "Вынос карниза"),      Default = 24, Min = 4,  Max = 96 },
        new ShapeParameter { Id = "upturn",   Label = Lang.L("Upturned corners", "Подъём углов"),    Default = 8,  Min = 0,  Max = 48 },
        new ShapeParameter { Id = "roofThickness", Label = Lang.L("Roof thickness", "Толщина крыши"), Default = 6, Min = 2, Max = 24 },
        new ShapeParameter { Id = "ridge",    Label = Lang.L("Ridge height", "Высота конька"),       Default = 10, Min = 2,  Max = 48 },
        new ShapeParameter { Id = "ornaments", Label = Lang.L("Ridge ornaments", "Украшения конька"), Default = true,  Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "pent",   Label = Lang.L("Pent roofs (hisashi)", "Навесы между этажами"), Default = "None",
                             Type = ParameterType.Dropdown, DropdownValues = Pents, DropdownLabels = Lang.L(Pents, PentsRu) },
        new ShapeParameter { Id = "balcony",  Label = Lang.L("Upper balcony", "Балкон наверху"),     Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "porch",    Label = Lang.L("Entrance porch", "Крыльцо с козырьком"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "roundWindow", Label = Lang.L("Round gable window", "Круглое окно в щипце"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "accent",    Label = Lang.L("Accent band", "Цветной пояс"),         Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "post",     Label = Lang.L("Post size", "Толщина столбов"),        Default = 8,  Min = 4,  Max = 32 },
        new ShapeParameter { Id = "windowRate", Label = Lang.L("Window frequency %", "Частота окон %"), Default = 50, Min = 0, Max = 100 },
        new ShapeParameter { Id = "ridgeStyle", Label = Lang.L("Ridges", "Коньки"), Default = "Tiled",
                             Type = ParameterType.Dropdown, DropdownValues = Ridges, DropdownLabels = Lang.L(Ridges, RidgesRu) },
        new ShapeParameter { Id = "hornLength", Label = Lang.L("Curled ridge ends: length", "Загнутые концы коньков: длина"), Default = 12, Min = 0, Max = 64 },
        new ShapeParameter { Id = "verandaRail", Label = Lang.L("Veranda railing", "Перила веранды"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "lanterns", Label = Lang.L("Hanging lanterns", "Подвесные фонари"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "stairOpening", Label = Lang.L("Stair opening in upper floors", "Проём под лестницу в перекрытиях"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "annexes", Label = Lang.L("Staggered: annexes", "Уступами: пристроек"), Default = 1, Min = 1, Max = 4 },
        new ShapeParameter { Id = "stagger", Label = Lang.L("Staggered: shift, bays (- forward, + back)", "Уступами: сдвиг, пролётов (− вперёд, + назад)"), Default = -1, Min = -8, Max = 8 },
        new ShapeParameter { Id = "breezeway", Label = Lang.L("Staggered: covered passage between blocks", "Уступами: крытый проход между корпусами"), Default = 0, Min = 0, Max = 128 },
        new ShapeParameter { Id = "interior", Label = Lang.L("Interior: rooms and furniture", "Интерьер: комнаты и мебель"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "interiorSeed", Label = Lang.L("Interior variant", "Вариант интерьера"), Default = 1, Min = 0, Max = 999 },
        new ShapeParameter { Id = "enclosure", Label = Lang.L("Enclosure wall with a gate", "Ограда с воротами"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "enclosureGap", Label = Lang.L("Enclosure: distance from the house", "Ограда: отступ от дома"), Default = 32, Min = 4, Max = 128 },
        new ShapeParameter { Id = "enclosureHeight", Label = Lang.L("Enclosure: wall height", "Ограда: высота стены"), Default = 44, Min = 20, Max = 96 },
    };

    private const byte POST = 1, DARK = 2, PLASTER = 3, TILE = 4, RIB = 5, STONE = 6, FLOOR = 7, GLASS = 8,
                       PAPER = 9, ACCENT = 10, ENDC = 11, NAMAKO = 12,
                       LINEC = 13, PINK = 14, PAINT = 15, LOGC = 16, LOGD = 17, LANT = 18, RIDGEC = 19, LACQ = 20,
                       TATAMI = 21, HERI = 22, FUSUMA = 23, GOLDC = 24, GOLDD = 25, INDIGO = 26, CLOTH = 27, EARTH = 28,
                       CERAMIC = 29, GREENC = 30, WTILE = 31, WRIB = 32, WBASE = 33, WPLAST = 34, STRIPE = 35;
    private const int IRIMOYA = 0, KIRIZUMA = 1, YOSEMUNE = 2;
    private const int SHOIN = 0, MACHIYA = 1, KURA = 2, MONASTERY = 3, FARM = 4, PAINTED = 5, LOG = 6;
    private const int HONGAWARA = 0, RIBBED = 1, FLAT = 2, SHINGLE = 3, THATCH = 4;
    private const int PLAIN = 0, DOOR = 1, SHOJI = 2, WINDOW = 3, BOARDS = 4, UPWINDOW = 5,
                      KOSHI = 6, MUSHIKO = 7, KURAWALL = 8, KURAWIN = 9,
                      CLAP = 10, MWINDOW = 11, WAINSCOT = 12, FARMWIN = 13, MURAL = 14, LOGWALL = 15, LOGWIN = 16;

    private class Blk
    {
        public int x0, z0, x1, z1, floors, yBase;
        public bool[] attached = new bool[4];   // sides -X, +X, -Z, +Z running into another block
        public bool ridgeX;                     // ridge runs along X
        public int ex0, ez0, ex1, ez1;          // roof area (eaves, or extended into a neighbour)
        public int[,] top;                      // roof surface y per column
        public double[,] du, dv;                // distance to the roof ends / to the eaves
        public bool[,] hipFace;
        public double D, H;
    }

    private GeneratedShape shape;
    private List<Blk> blocks;
    private int B, P, FH, fh, beamH, O, th, roofType, upturn, veranda, style, tiles, pent, ridgeH, wallHalf;
    private double pitch, curve;
    private bool accent, ornaments, balcony, porch, roundWindow;
    private byte frame, nageshiC, faceC;
    private int curFloor, curOut, curSeed;
    private double winRate;
    private bool darkRidge, lanterns, vRail, stairOpen;
    private int hornL;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int shapeKind = Math.Max(0, Array.IndexOf(Shapes, p.GetString("shape", "Rectangle")));
        style   = Math.Max(0, Array.IndexOf(Styles, p.GetString("style", "Shoin")));
        int bx  = GeneratorTools.Clamp(p.GetInt("baysX", 5), 1, 512);
        int bz  = GeneratorTools.Clamp(p.GetInt("baysZ", 3), 1, 512);
        int fl  = GeneratorTools.Clamp(p.GetInt("floors", 2), 1, 256);
        int wbx = Math.Min(bx, GeneratorTools.Clamp(p.GetInt("wingBaysX", 2), 1, 512));
        int wbz = GeneratorTools.Clamp(p.GetInt("wingBaysZ", 3), 1, 512);
        int wfl = GeneratorTools.Clamp(p.GetInt("wingFloors", 1), 1, 256);
        B       = GeneratorTools.Clamp(p.GetInt("bay", 32), 16, 128);
        FH      = GeneratorTools.Clamp(p.GetInt("floorHeight", 64), 32, 256);
        fh      = GeneratorTools.Clamp(p.GetInt("plinth", 12), 4, 64);
        veranda = GeneratorTools.Clamp(p.GetInt("veranda", 0), 0, 64);
        roofType = Math.Max(0, Array.IndexOf(Roofs, p.GetString("roof", "Irimoya")));
        tiles   = Math.Max(0, Array.IndexOf(Tiles, p.GetString("tiles", "Hongawara")));
        int tileColor = Math.Max(0, Array.IndexOf(TileCols, p.GetString("tileColor", "Dark grey")));
        pitch   = GeneratorTools.Clamp(p.GetInt("pitch", 65), 20, 150) / 100.0;
        curve   = GeneratorTools.Clamp(p.GetInt("curve", 50), 0, 90) / 100.0;
        O       = GeneratorTools.Clamp(p.GetInt("overhang", 24), 4, 96);
        upturn  = GeneratorTools.Clamp(p.GetInt("upturn", 8), 0, 48);
        th      = GeneratorTools.Clamp(p.GetInt("roofThickness", 6), 2, 24);
        ridgeH  = GeneratorTools.Clamp(p.GetInt("ridge", 10), 2, 48);
        ornaments = p.GetBool("ornaments", true);
        pent    = Math.Max(0, Array.IndexOf(Pents, p.GetString("pent", "None")));
        balcony = p.GetBool("balcony", false);
        porch   = p.GetBool("porch", false);
        roundWindow = p.GetBool("roundWindow", false);
        accent  = p.GetBool("accent", false);
        P       = GeneratorTools.Clamp(p.GetInt("post", 8), 4, 32);
        winRate   = GeneratorTools.Clamp(p.GetInt("windowRate", 50), 0, 100) / 100.0;
        darkRidge = p.GetString("ridgeStyle", "Tiled") == "Dark, curled ends";
        hornL     = GeneratorTools.Clamp(p.GetInt("hornLength", 12), 0, 64);
        vRail     = p.GetBool("verandaRail", false);
        lanterns  = p.GetBool("lanterns", false);
        stairOpen = p.GetBool("stairOpening", false);
        interior  = p.GetBool("interior", false);
        interiorSeed = GeneratorTools.Clamp(p.GetInt("interiorSeed", 1), 0, 999);
        wallBays.Clear(); corridors.Clear(); roleUse.Clear();
        P = Math.Min(P, B / 3) & ~1;
        if (P < 2) P = 2;
        beamH = Math.Max(4, Math.Min(8, FH / 8));
        if (tiles == THATCH) th = Math.Max(th, 12);

        // style-dependent parts
        wallHalf = style == KURA ? Math.Max(4, P / 2) : style == LOG ? 3 : 2;
        frame    = style == SHOIN || style == MONASTERY ? POST : style == MACHIYA || style == FARM ? DARK
                 : style == PAINTED ? STONE : style == LOG ? LOGC : PLASTER;
        nageshiC = style == KURA || style == PAINTED ? PLASTER : style == MONASTERY ? POST : style == LOG ? LOGD : DARK;
        faceC    = style == KURA || style == MONASTERY ? PLASTER : style == LOG ? LOGC : DARK;
        if (style == KURA) O = Math.Min(O, 12);   // storehouses have short plastered eaves

        blocks = new List<Blk>();
        var main = new Blk { x0 = 0, z0 = 0, x1 = bx * B, z1 = bz * B, floors = fl };
        blocks.Add(main);
        int zw0 = bz * B, zw1 = (bz + wbz) * B;   // wings run back (+Z) from the main block
        Func<int, int, Blk> wing = (xa, xb) => new Blk { x0 = xa, z0 = zw0, x1 = xb, z1 = zw1, floors = wfl, attached = { [2] = true } };
        switch (shapeKind)
        {
            case 1:   // L: one wing at the +X end
                blocks.Add(wing((bx - wbx) * B, bx * B));
                break;
            case 2:   // U: wings at both ends, open yard between them
            {
                int w = Math.Min(wbx, Math.Max(1, (bx - 1) / 2));
                blocks.Add(wing(0, w * B));
                blocks.Add(wing((bx - w) * B, bx * B));
                break;
            }
            case 3:   // T: one wing in the middle
            {
                int w = Math.Min(wbx, bx);
                int s = (bx - w) / 2;
                blocks.Add(wing(s * B, (s + w) * B));
                break;
            }
            case 4:   // courtyard: front and back blocks joined by two side wings, an empty yard inside
            {
                int w = Math.Min(wbx, Math.Max(1, (bx - 1) / 2));
                var left = wing(0, w * B); left.attached[3] = true;
                var right = wing((bx - w) * B, bx * B); right.attached[3] = true;
                blocks.Add(left);
                blocks.Add(right);
                blocks.Add(new Blk { x0 = 0, z0 = zw1, x1 = bx * B, z1 = zw1 + bz * B, floors = fl });
                break;
            }
            case 5:   // staggered: annexes in a chain to +X, each shifted along Z, touching or joined by a covered passage
            {
                int nA  = GeneratorTools.Clamp(p.GetInt("annexes", 1), 1, 4);
                int st  = GeneratorTools.Clamp(p.GetInt("stagger", -1), -8, 8);
                int gap = GeneratorTools.Clamp(p.GetInt("breezeway", 0), 0, 128);
                if (gap > 0) gap = Math.Max(16, gap);
                int aw = GeneratorTools.Clamp(p.GetInt("wingBaysX", 2), 1, 512) * B, ad = wbz * B;
                var prev = main;
                for (int i = 0; i < nA; i++)
                {
                    int x0 = prev.x1 + gap;
                    int z0 = Math.Max(prev.z0 + B - ad, Math.Min(prev.z1 - B, prev.z0 + st * B));   // keep at least one bay of contact
                    var a = new Blk { x0 = x0, z0 = z0, x1 = x0 + aw, z1 = z0 + ad, floors = wfl };
                    blocks.Add(a);
                    if (gap > 0)
                    {
                        int oz0 = Math.Max(prev.z0, z0), oz1 = Math.Min(prev.z1, z0 + ad);
                        int c0 = oz0 + (((oz1 - oz0) / B - 1) / 2) * B;
                        corridors.Add(new Rect(prev.x1, x0, c0, c0 + B) { ya = fh + Math.Min(prev.floors, wfl) * FH });
                    }
                    prev = a;
                }
                break;
            }
        }

        long est = 0;
        foreach (var b in blocks)
        {
            long w = b.x1 - b.x0 + 2 * O, d = b.z1 - b.z0 + 2 * O;
            est += w * d * (th + 4) + (w + d) * 2 * ridgeH * 8;
            est += 2L * (b.x1 - b.x0 + b.z1 - b.z0) * (fh + b.floors * FH) * wallHalf * 2;
            est += (long)(b.x1 - b.x0) * (b.z1 - b.z0) * 3 * b.floors;
            est += 2L * (b.x1 - b.x0 + b.z1 - b.z0 + 4 * veranda) * (fh * 8 + veranda * 3);
        }
        GeneratorTools.CheckVoxelBudget(est);

        shape = GeneratedShape.Sparse();
        shape.Palette[POST]    = new byte[] { 176, 136,  86, 255 };   // debarked oak
        shape.Palette[DARK]    = style == SHOIN || style == FARM || style == MONASTERY ? new byte[] { 96, 64, 42, 255 } : new byte[] { 52, 40, 34, 255 };   // walnut / ebony
        shape.Palette[PLASTER] = new byte[] { 232, 226, 210, 255 };
        shape.Palette[STONE]   = new byte[] { 150, 140, 134, 255 };
        shape.Palette[FLOOR]   = new byte[] { 128, 112,  92, 255 };
        shape.Palette[GLASS]   = new byte[] { 170, 205, 225, 255 };
        shape.Palette[PAPER]   = new byte[] { 244, 240, 226, 255 };
        shape.Palette[ACCENT]  = new byte[] {  70,  92, 140, 255 };
        shape.Palette[ENDC]    = new byte[] {  50,  50,  55, 255 };   // basalt
        shape.Palette[NAMAKO]  = new byte[] {  64,  66,  70, 255 };
        shape.Palette[LINEC]   = new byte[] { 196, 190, 176, 255 };
        shape.Palette[PINK]    = new byte[] { 236, 164, 176, 255 };
        shape.Palette[PAINT]   = new byte[] { 196,  64,  48, 255 };
        shape.Palette[LOGC]    = new byte[] { 160,  96,  70, 255 };   // larch
        shape.Palette[LOGD]    = new byte[] { 104,  60,  44, 255 };
        shape.Palette[LANT]    = new byte[] { 246, 214, 140, 255 };
        shape.Palette[RIDGEC]  = new byte[] {  62,  66,  76, 255 };   // slate
        shape.Palette[LACQ]    = new byte[] { 170,  64,  44, 255 };
        shape.Palette[TATAMI]  = new byte[] { 196, 188, 128, 255 };
        shape.Palette[HERI]    = new byte[] {  58,  64,  50, 255 };
        shape.Palette[FUSUMA]  = new byte[] { 228, 218, 192, 255 };
        shape.Palette[GOLDC]   = new byte[] { 212, 176,  84, 255 };
        shape.Palette[GOLDD]   = new byte[] { 176, 140,  60, 255 };
        shape.Palette[INDIGO]  = new byte[] {  58,  78, 128, 255 };
        shape.Palette[CLOTH]   = new byte[] { 156,  58,  52, 255 };
        shape.Palette[EARTH]   = new byte[] { 118,  96,  74, 255 };
        shape.Palette[CERAMIC] = new byte[] { 112,  76,  50, 255 };
        shape.Palette[GREENC]  = new byte[] {  78, 112,  62, 255 };
        if (style == PAINTED) shape.Palette[STONE] = new byte[] { 120, 120, 122, 255 };   // chert posts
        if (tiles == SHINGLE)     { shape.Palette[TILE] = new byte[] {  92,  62,  40, 255 }; shape.Palette[RIB] = new byte[] {  70,  46,  30, 255 }; }   // walnut boards
        else if (tiles == THATCH) { shape.Palette[TILE] = new byte[] { 196, 170, 104, 255 }; shape.Palette[RIB] = new byte[] { 160, 134,  76, 255 }; }   // straw
        else if (tileColor == 1)  { shape.Palette[TILE] = new byte[] { 104, 104, 106, 255 }; shape.Palette[RIB] = new byte[] { 124, 124, 126, 255 }; }   // andesite
        else if (tileColor == 2)  { shape.Palette[TILE] = new byte[] { 140,  98,  64, 255 }; shape.Palette[RIB] = new byte[] { 158, 112,  74, 255 }; }   // brown daub
        else if (tileColor == 3)  { shape.Palette[TILE] = new byte[] { 160,  80,  56, 255 }; shape.Palette[RIB] = new byte[] { 178,  94,  66, 255 }; }   // red clay
        else if (tileColor == 4)  { shape.Palette[TILE] = new byte[] {  40,  40,  44, 255 }; shape.Palette[RIB] = new byte[] {  58,  58,  64, 255 }; }   // black clay
        else if (tileColor == 5)  { shape.Palette[TILE] = new byte[] { 190, 110,  60, 255 }; shape.Palette[RIB] = new byte[] { 206, 124,  70, 255 }; }   // tan clay
        else                      { shape.Palette[TILE] = new byte[] {  58,  66,  62, 255 }; shape.Palette[RIB] = new byte[] {  78,  88,  80, 255 }; }   // kimberlite
        // the enclosure wall is tiled like the house, or in dark grey tiles under shingles or thatch
        bool tiled = tiles != SHINGLE && tiles != THATCH;
        shape.Palette[WTILE]  = tiled ? shape.Palette[TILE] : new byte[] { 66, 70, 74, 255 };
        shape.Palette[WRIB]   = tiled ? shape.Palette[RIB]  : new byte[] { 86, 90, 96, 255 };
        shape.Palette[WBASE]  = new byte[] { 128, 122, 116, 255 };   // granite
        shape.Palette[WPLAST] = new byte[] { 226, 220, 204, 255 };
        shape.Palette[STRIPE] = new byte[] { 196, 188, 168, 255 };

        foreach (var b in blocks) b.yBase = fh + b.floors * FH;
        foreach (var b in blocks) PrepareRoof(b);

        foreach (var b in blocks) Plinth(b, b == main);
        foreach (var c in corridors) Breezeway(c);
        foreach (var b in blocks) Walls(b, b == main);
        if (interior) for (int i = 0; i < blocks.Count; i++) Interior(blocks[i], i, i == 0);
        foreach (var b in blocks) PentRoofs(b, b == main);
        if (balcony) Balcony(main);
        if (porch) Porch(main);
        for (int i = 0; i < blocks.Count; i++) Roof(i);
        if (vRail && veranda >= 8) foreach (var b in blocks) VerandaRail(b);
        if (lanterns) foreach (var b in blocks) Lanterns(b);
        if (stairOpen) foreach (var b in blocks) StairOpening(b);
        if (p.GetBool("enclosure", false) && shape.TryGetBounds(out int ex0, out _, out int ez0, out int ex1, out _, out int ez1))
        {
            // round the whole house at a distance, the gate in front of the entrance steps
            int gap = GeneratorTools.Clamp(p.GetInt("enclosureGap", 32), 4, 128);
            int hW  = GeneratorTools.Clamp(p.GetInt("enclosureHeight", 44), 20, 96);
            int nb = (main.x1 - main.x0) / B;
            int gx = main.x0 + (nb / 2) * B + B / 2;
            int gh = Math.Max(10, Math.Min(24, B / 2));
            int ax0 = Math.Min(ex0 - gap - EnTw / 2, gx - gh - 40), ax1 = Math.Max(ex1 + 1 + gap + EnTw / 2, gx + gh + 40);
            Enclosure(ax0, ax1, ez0 - gap - EnTw / 2, ez1 + 1 + gap + EnTw / 2, hW, gx, gh, gap);
            // stepping stones from the gate to the steps
            int zTo = -P / 2 - 2 - veranda - 5 * ((fh - 1) / 4);
            for (int z = ez0 - gap + 4; z + 8 <= zTo - 2; z += 12) Put(gx - 6, gx + 6, 0, 2, z, z + 8, STONE);
        }
        return shape;
    }

    // ---------- enclosure wall ----------

    private const int EnTw = 12;   // thickness of the enclosure wall

    // Enclosure wall (tsuiji-bei): a stone footing, a plastered wall with three lines under the top, a
    // small tiled roof with eave tiles on both faces, hipped round the corners. In the front wall a
    // roofed gate (munamon): two posts and a lintel under a raised gable roof along the wall, the wall
    // rising to it either side. (ax0..ax1, az0..az1): the wall's centre line; gx, gh: the gate's centre
    // and half its opening; gap: free ground inside, for the open leaves.
    private void Enclosure(int ax0, int ax1, int az0, int az1, int hW, int gx, int gh, int gap)
    {
        int tw = EnTw, co = 8, hw = tw / 2 + co;
        int yTop = hW, baseH = Math.Max(4, hW / 5);
        const int gp = 8;
        int yG = yTop + 10;
        int ge0 = gx - gh - gp - 8, ge1 = gx + gh + gp + 8;
        int hwG = hw + 6;
        for (int side = 0; side < 4; side++)
        {
            bool alongX = side >= 2;
            int line = side == 0 ? ax0 : side == 1 ? ax1 : side == 2 ? az0 : az1;
            int a0 = (alongX ? ax0 : az0) - tw / 2, a1 = (alongX ? ax1 : az1) + tw / 2;
            var pieces = side == 2 ? new[] { new[] { a0, gx - gh }, new[] { gx + gh, a1 } } : new[] { new[] { a0, a1 } };
            foreach (var pc in pieces)
            {
                Wall(alongX, line, pc[0], pc[1], 0, baseH, -tw / 2 - 1, tw / 2 + 1, WBASE);
                Wall(alongX, line, pc[0], pc[1], baseH, yTop, -tw / 2, tw / 2, WPLAST);
                if (hW >= 30)
                    for (int k = 0; k < 3; k++) { int yl = yTop - 4 - 4 * k; Wall(alongX, line, pc[0], pc[1], yl, yl + 1, -tw / 2, tw / 2, STRIPE); }
            }
        }
        Put(ge0, gx - gh - gp, yTop, yG, az0 - tw / 2, az0 + tw / 2, WPLAST);
        Put(gx + gh + gp, ge1, yTop, yG, az0 - tw / 2, az0 + tw / 2, WPLAST);
        foreach (int px in new[] { gx - gh - gp, gx + gh })
            Put(px, px + gp, 0, yG, az0 - tw / 2 - 1, az0 + tw / 2 + 1, POST);
        Put(gx - gh - gp, gx + gh + gp, yG - 6, yG, az0 - tw / 2 - 1, az0 + tw / 2 + 1, DARK);
        Put(gx - gh, gx + gh, 0, 2, az0 - tw / 2, az0 + tw / 2, STONE);
        if (gap > gh + 6)
        {
            int zl = az0 + tw / 2 + 1;
            Put(gx - gh, gx - gh + 2, 2, yG - 7, zl, zl + gh, DARK);
            Put(gx + gh - 2, gx + gh, 2, yG - 7, zl, zl + gh, DARK);
        }
        for (int x = ax0 - hw - 1; x <= ax1 + hw + 1; x++)
            for (int z = az0 - hwG - 1; z <= az1 + hw + 1; z++)
            {
                double px = x + 0.5, pz = z + 0.5;
                if (x >= ge0 && x < ge1 && Math.Abs(pz - az0) < hwG)
                {
                    double dz = Math.Abs(pz - az0);
                    int tg = yG + 2 + (int)Math.Round((hwG - dz) * 0.62);
                    CapColumn(x, z, tg, x, dz > hwG - 1, dz < 1, dz > tw / 2, yG);
                    if (x < ge0 + 2 || x >= ge1 - 2)
                    {
                        Put(x, x + 1, tg - 4, tg + 1, z, z + 1, DARK);
                        for (int yy = yG; yy < tg - 4; yy++) Put(x, x + 1, yy, yy + 1, z, z + 1, yy < yG + 2 ? DARK : WPLAST);
                        if (dz < 1) Put(x, x + 1, tg, tg + 9, z, z + 1, WRIB);
                    }
                    continue;
                }
                double dxo = Math.Max(ax0 - px, px - ax1), dzo = Math.Max(az0 - pz, pz - az1);
                double dist; bool sideX;
                if (dxo > 0 || dzo > 0) { dist = Math.Max(Math.Max(dxo, 0), Math.Max(dzo, 0)); sideX = dzo >= dxo; }
                else
                {
                    double l = Math.Min(px - ax0, ax1 - px), f = Math.Min(pz - az0, az1 - pz);
                    dist = Math.Min(l, f); sideX = f <= l;
                }
                if (dist > hw) continue;
                int tc = yTop + 2 + (int)Math.Round((hw - dist) * 0.62);
                CapColumn(x, z, tc, sideX ? x : z, dist > hw - 1, dist < 1, dist > tw / 2, yTop);
            }
    }

    private void CapColumn(int x, int z, int top, int along, bool eave, bool ridge, bool over, int yFrom)
    {
        Put(x, x + 1, over ? top - 3 : yFrom, top, z, z + 1, WTILE);
        int c = Mod(along, 5);
        int rh = c == 0 ? 0 : (c == 1 || c == 4) ? 2 : 3;
        if (rh > 0) Put(x, x + 1, top, top + rh, z, z + 1, WRIB);
        if (eave && rh > 0)
        {
            Put(x, x + 1, top - 3, top, z, z + 1, WRIB);
            if (c == 2 || c == 3) Put(x, x + 1, top - 2, top, z, z + 1, ENDC);
        }
        if (ridge) Put(x, x + 1, top, top + 5, z, z + 1, WRIB);
        if (over && !eave && Mod(along, 4) < 2) Put(x, x + 1, top - 5, top - 3, z, z + 1, DARK);
    }

    // Bresenham-style choice: with rate r, bay k gets a window when the running count steps up.
    private bool WinAt(int k, int n)
    {
        if (winRate <= 0) return false;
        if (n == 1) return winRate >= 0.5;
        return Math.Floor((k + 1) * winRate + 1e-9) > Math.Floor(k * winRate + 1e-9);
    }

    private static bool WinAtRate(int k, int n, double r)
    {
        if (r <= 0) return false;
        if (n == 1) return r >= 0.5;
        return Math.Floor((k + 1) * r + 1e-9) > Math.Floor(k * r + 1e-9);
    }

    // Key-pattern fretwork, a 6 x 6 tile.
    private static readonly string[] FretTile = { "######", "#.....", "#.###.", "#.#.#.", "#...#.", "#####." };
    private static bool Fret(int u, int v) { return FretTile[5 - Mod(v, 6)][Mod(u, 6)] == '#'; }

    // Horizontal logs, 8 voxels a course with a dark seam.
    private void LogCourses(bool alongX, int line, int i0, int i1, int y0, int y1)
    {
        for (int y = y0; y < y1; y++)
            Wall(alongX, line, i0, i1, y, y + 1, -wallHalf, wallHalf, Mod(y - fh, 8) == 7 ? LOGD : LOGC);
    }

    // Painting on a plaster panel [a0,a1) x [y0,y1): a blossoming branch, or now and then a pair of koi.
    private void Paint(bool alongX, int line, int a0, int a1, int y0, int y1, int seed)
    {
        int W = a1 - a0, H = y1 - y0;
        if (W < 10 || H < 10) return;
        var rnd = new Random(seed);
        int wh = wallHalf;
        Action<int, int, byte> dot = (a, y, c) =>
        {
            if (a >= a0 && a < a1 && y >= y0 && y < y1) Wall(alongX, line, a, a + 1, y, y + 1, -wh, wh, c);
        };
        if (W >= 20 && H >= 14 && rnd.Next(4) == 0)
        {
            // two koi circling each other
            double L = Math.Min(W * 0.55, H * 1.1), Wf = L * 0.34;
            var fish = new[] { new { cx = a0 + W * 0.36, cy = y0 + H * 0.6, ang = -0.5, c = PAINT },
                               new { cx = a0 + W * 0.64, cy = y0 + H * 0.4, ang = Math.PI - 0.5, c = ENDC } };
            foreach (var f in fish)
            {
                double ca = Math.Cos(f.ang), sa = Math.Sin(f.ang);
                for (int a = a0; a < a1; a++)
                    for (int y = y0; y < y1; y++)
                    {
                        double dx = a + 0.5 - f.cx, dy = y + 0.5 - f.cy;
                        double u = dx * ca + dy * sa, v = -dx * sa + dy * ca;
                        double hu = L / 2;
                        bool body = (u / hu) * (u / hu) + (v / (Wf / 2)) * (v / (Wf / 2)) <= 1 && u > -hu * 0.75;
                        bool tail = u <= -hu * 0.6 && u >= -hu * 1.25 && Math.Abs(v) <= (-u - hu * 0.6) * 0.9 + 0.6;
                        if (!body && !tail) continue;
                        byte c = f.c;
                        if (body && f.c == PAINT && Mod((int)(u * 0.5) + (int)(v * 0.7), 3) == 0) c = PLASTER;   // white patches
                        if (body && Math.Abs(u - hu * 0.62) < 1 && Math.Abs(v - Wf * 0.18) < 1) c = f.c == ENDC ? PLASTER : ENDC;   // eye
                        dot(a, y, c);
                    }
            }
            return;
        }
        // a branch from one side, with twigs and clusters of blossom
        bool fromLeft = rnd.Next(2) == 0;
        double x = fromLeft ? a0 : a1 - 1, yy = y0 + H * (0.25 + rnd.NextDouble() * 0.35);
        double ang = (fromLeft ? 0 : Math.PI) + (fromLeft ? 1 : -1) * (0.15 + rnd.NextDouble() * 0.35);
        int len = (int)(W * (0.75 + rnd.NextDouble() * 0.2));
        var tips = new List<double[]>();
        var twigs = new List<double[]>();
        for (int i = 0; i < len; i++)
        {
            ang += (rnd.NextDouble() - 0.5) * 0.3;
            x += Math.Cos(ang); yy += Math.Sin(ang);
            int t = i < len * 0.4 ? 2 : 1;
            for (int k = 0; k < t; k++) dot((int)x, (int)yy + k, ENDC);
            if (i > len * 0.25 && rnd.Next(7) == 0) twigs.Add(new[] { x, yy, ang + (rnd.Next(2) == 0 ? 0.8 : -0.8), len * 0.3 });
            if (i > len * 0.3 && rnd.Next(4) == 0) tips.Add(new[] { x + rnd.Next(-2, 3), yy + rnd.Next(-2, 3) });
        }
        tips.Add(new[] { x, yy });
        foreach (var tw in twigs)
        {
            double tx = tw[0], ty = tw[1], ta = tw[2];
            for (int i = 0; i < tw[3]; i++) { ta += (rnd.NextDouble() - 0.5) * 0.3; tx += Math.Cos(ta); ty += Math.Sin(ta); dot((int)tx, (int)ty, ENDC); }
            tips.Add(new[] { tx, ty });
        }
        foreach (var tp in tips)
        {
            int bx = (int)tp[0], by = (int)tp[1];
            dot(bx, by, PAINT);
            dot(bx - 1, by, PINK); dot(bx + 1, by, PINK); dot(bx, by - 1, PINK); dot(bx, by + 1, PINK);
            if (rnd.Next(2) == 0) { dot(bx + 1, by + 1, PINK); dot(bx - 1, by - 1, PINK); }
        }
    }

    // Railing along the outer edge of the veranda, open in front of the entrance steps.
    private void VerandaRail(Blk b)
    {
        int m = P / 2 + 2;
        int vx0 = b.x0 - m - veranda, vx1 = b.x1 + m + veranda, vz0 = b.z0 - m - veranda, vz1 = b.z1 + m + veranda;
        int y = fh;
        int n = (b.x1 - b.x0) / B;
        int gap0 = b.x0 + (n / 2) * B, gap1 = gap0 + B;
        bool isMain = b == blocks[0];
        for (int side = 0; side < 4; side++)
        {
            bool alongX = side >= 2;
            int a0 = alongX ? vx0 : vz0, a1 = alongX ? vx1 : vz1;
            int line = side == 0 ? vx0 : side == 1 ? vx1 - 2 : side == 2 ? vz0 : vz1 - 2;
            for (int a = a0; a < a1; a++)
            {
                if (isMain && side == 2 && a >= gap0 && a < gap1) continue;
                if (InCorridor(alongX ? a : line, alongX ? line : a, 3)) continue;   // open where the covered passage runs
                bool hidden = false;
                foreach (var o in blocks)
                {
                    if (o == b) continue;
                    int px = alongX ? a : line, pz = alongX ? line : a;
                    if (px >= o.x0 - m - veranda && px < o.x1 + m + veranda && pz >= o.z0 - m - veranda && pz < o.z1 + m + veranda) hidden = true;
                }
                if (hidden) continue;
                int x0 = alongX ? a : line, z0 = alongX ? line : a;
                Put(x0, x0 + (alongX ? 1 : 2), y + 12, y + 14, z0, z0 + (alongX ? 2 : 1), DARK);                 // handrail
                Put(x0, x0 + (alongX ? 1 : 2), y + 4, y + 5, z0, z0 + (alongX ? 2 : 1), DARK);                   // lower rail
                if (Mod(a - a0, 4) == 0) Put(x0, x0 + (alongX ? 1 : 2), y, y + 12, z0, z0 + (alongX ? 2 : 1), DARK);   // balusters
                if (Mod(a - a0, B) < 2) Put(x0, x0 + 2, y, y + 16, z0, z0 + 2, frame);                            // posts
            }
        }
    }

    // A lantern hanging under each outer roof corner of a block.
    private void Lanterns(Blk b)
    {
        int half = Math.Max(P / 2, wallHalf);
        int d = Math.Max(6, O * 2 / 3);
        foreach (int cx in new[] { b.x0 - half - d, b.x1 + half + d - 1 })
            foreach (int cz in new[] { b.z0 - half - d, b.z1 + half + d - 1 })
            {
                int t = TopAt(b, cx, cz);
                if (t == int.MinValue) continue;
                bool insideOther = false;
                foreach (var o in blocks) if (o != b && cx >= o.x0 - half && cx < o.x1 + half && cz >= o.z0 - half && cz < o.z1 + half) insideOther = true;
                if (insideOther) continue;
                int yl = t - th - 10;
                Put(cx, cx + 1, yl, t - th, cz, cz + 1, DARK);
                Put(cx - 2, cx + 3, yl - 2, yl, cz - 2, cz + 3, DARK);
                Put(cx - 3, cx + 4, yl - 9, yl - 2, cz - 2, cz + 3, LANT);
                Put(cx - 2, cx + 3, yl - 9, yl - 2, cz - 3, cz + 4, LANT);
                Put(cx - 3, cx + 4, yl - 6, yl - 5, cz - 3, cz + 4, LACQ);
                Put(cx - 2, cx + 3, yl - 11, yl - 9, cz - 2, cz + 3, DARK);
                Put(cx, cx + 1, yl - 14, yl - 11, cz, cz + 1, LACQ);
            }
    }

    // Opening 1 x 3 blocks in every upper floor at the back-left corner, with a rail round it,
    // ready for a straight flight from the stair generators.
    private void StairOpening(Blk b)
    {
        if (b.floors < 2) return;
        int half = Math.Max(P / 2, wallHalf);
        int x0 = b.x0 + half + 1, x1 = Math.Min(b.x1 - half - 1, x0 + 16);
        int z1 = b.z1 - half - 1, z0 = Math.Max(b.z0 + half + 1, z1 - 48);
        if (x1 - x0 < 12 || z1 - z0 < 24) return;
        for (int f = 1; f < b.floors; f++)
        {
            int y = fh + f * FH;
            Put(x0, x1, y - beamH - 1, y, z0, z1, 0);                   // the slab and the ceiling battens under it
            Put(x1, x1 + 2, y + 12, y + 14, z0 - 2, z1, DARK);          // rail along the open side
            Put(x0, x1 + 2, y + 12, y + 14, z0 - 2, z0, DARK);          // and across the end
            foreach (int pz in new[] { z0 - 2, (z0 + z1) / 2, z1 - 2 }) Put(x1, x1 + 2, y, y + 12, pz, pz + 2, DARK);
            Put(x0, x0 + 2, y, y + 12, z0 - 2, z0, DARK);
        }
    }

    // ---------- staggered blocks: covered passage ----------

    private class Rect
    {
        public int x0, x1, z0, z1, ya;
        public Rect(int a, int b, int c, int d) { x0 = a; x1 = b; z0 = c; z1 = d; }
        public bool Hits(Rect o) => x0 < o.x1 && o.x0 < x1 && z0 < o.z1 && o.z0 < z1;
    }

    private class WallBay { public Blk b; public int f, side, s0, s1, type; }

    private readonly List<WallBay> wallBays = new List<WallBay>();
    private readonly List<Rect> corridors = new List<Rect>();

    private bool InCorridor(int x, int z, int pad)
    {
        foreach (var c in corridors)
            if (x >= c.x0 && x < c.x1 && z >= c.z0 - pad && z < c.z1 + pad) return true;
        return false;
    }

    // Open walkway between two blocks: a board floor on stone footings, posts, a low gable roof
    // that stays under the eaves of both blocks.
    private void Breezeway(Rect c)
    {
        int half = Math.Max(P / 2, wallHalf);
        int xa = c.x0 + half, xb = c.x1 - half;
        int z0 = c.z0 + P / 2, z1 = c.z1 - P / 2;
        if (xb <= xa) return;
        Put(c.x0, c.x1, fh - 3, fh, z0, z1, FLOOR);
        Put(xa, xb, 0, fh - 3, z0, z0 + 3, STONE);
        Put(xa, xb, 0, fh - 3, z1 - 3, z1, STONE);
        int hw = (z1 - z0) / 2 + 6;
        int yE = Math.Min(fh + (int)((FH - beamH) * 0.8), c.ya - th - 3 - hw / 2);
        yE = Math.Max(fh + 20, yE);
        double cz = (z0 + z1) / 2.0;
        var px = new List<int> { xa };
        for (int x = xa + B; x < xb - 8; x += B) px.Add(x);
        if (xb - 4 > xa + 6) px.Add(xb - 4);
        foreach (int x in px)
        {
            Put(x, x + 4, fh, yE, z0, z0 + 4, frame);
            Put(x, x + 4, fh, yE, z1 - 4, z1, frame);
        }
        Put(xa, xb, yE - 4, yE, z0, z0 + 4, frame);
        Put(xa, xb, yE - 4, yE, z1 - 4, z1, frame);
        for (int x = xa; x < xb; x += 6) Put(x, x + 2, yE - 3, yE, z0, z1, DARK);   // tie beams
        for (int x = xa; x < xb; x++)
            for (int z = (int)Math.Floor(cz - hw); z < cz + hw; z++)
            {
                double dz = Math.Abs(z + 0.5 - cz);
                int top = yE + (int)Math.Round((hw - dz) * 0.5);
                TileColumn(null, x, z, top, 3, x, dz > hw - 1, hw - dz);
                if (dz < 2) Put(x, x + 1, top, top + 3, z, z + 1, darkRidge ? RIDGEC : RIB);
                if (dz > (z1 - z0) / 2.0 && Mod(x, 4) < 2) Put(x, x + 1, top - 5, top - 3, z, z + 1, DARK);
            }
    }

    // ---------- interior ----------

    private const int R_ZASHIKI = 0, R_LIVING = 1, R_STUDY = 2, R_BED = 3, R_STORE = 4, R_KITCHEN = 5,
                      R_IRORI = 6, R_ALTAR = 7, R_SHOP = 8, R_TEA = 9;

    private class Room
    {
        public Blk b; public int f, y, yn, yTop, role;
        public int rx0, rx1, rz0, rz1;       // between the wall / partition lines
        public int ux0, ux1, uz0, uz1;       // usable floor inside the walls
    }

    // Local frame on a room wall: u runs along the wall, v from the wall into the room.
    private struct Fr { public int side, line, a0; }

    private bool interior;
    private int interiorSeed;
    private Random rnd;
    private List<Rect> keep, occ;
    private readonly Dictionary<int, int> roleUse = new Dictionary<int, int>();
    private double ph1, ph2, ph3;

    private Rect HoleRect(Blk b)
    {
        int half = Math.Max(P / 2, wallHalf);
        int x0 = b.x0 + half + 1, x1 = Math.Min(b.x1 - half - 1, x0 + 16);
        int z1 = b.z1 - half - 1, z0 = Math.Max(b.z0 + half + 1, z1 - 48);
        if (b.floors < 2 || x1 - x0 < 12 || z1 - z0 < 24) return null;
        return new Rect(x0, x1, z0, z1);
    }

    private void Interior(Blk b, int bi, bool isMain)
    {
        int half = Math.Max(P / 2, wallHalf);
        int pt = Math.Max(2, P / 2);
        int nX = (b.x1 - b.x0) / B, nZ = (b.z1 - b.z0) / B;
        bool longX = nX >= nZ;
        int nL = longX ? nX : nZ, nS = longX ? nZ : nX;
        Rect hole = stairOpen ? HoleRect(b) : null;
        int ix0 = b.x0 + half, ix1 = b.x1 - half, iz0 = b.z0 + half, iz1 = b.z1 - half;
        for (int f = 0; f < b.floors; f++)
        {
            rnd = new Random(interiorSeed * 7919 + bi * 131 + f * 17 + 1);
            int y = fh + f * FH;
            int yBeam = y + FH - beamH;
            int yn = y + (int)((FH - beamH) * 0.72);
            keep = new List<Rect>();
            occ = new List<Rect>();

            // keep the way clear in front of doorways and open bays
            foreach (var wb in wallBays)
            {
                if (wb.b != b || wb.f != f || (wb.type != -1 && wb.type != DOOR)) continue;
                int dep = wb.type == -1 ? 20 : 28;
                if (wb.side == 0) keep.Add(new Rect(ix0, ix0 + dep, wb.s0, wb.s1));
                else if (wb.side == 1) keep.Add(new Rect(ix1 - dep, ix1, wb.s0, wb.s1));
                else if (wb.side == 2) keep.Add(new Rect(wb.s0, wb.s1, iz0, iz0 + dep));
                else keep.Add(new Rect(wb.s0, wb.s1, iz1 - dep, iz1));
            }
            if (hole != null)
            {
                if (f >= 1) keep.Add(new Rect(hole.x0 - 2, hole.x1 + 4, hole.z0 - 4, hole.z1));
                if (f + 1 < b.floors) keep.Add(new Rect(hole.x0 - 2, hole.x1 + 4, hole.z0 - 28, hole.z1));   // room for the flight up
            }
            Rect doma = isMain && f == 0 && style != KURA ? Doma(b, half) : null;
            if (doma != null) keep.Add(new Rect(doma.x0 - 4, doma.x1 + 4, doma.z0, doma.z1 + 10));

            // rooms: strips across the long side, two rows when the house is deep
            int[] cl = Cuts(nL, style == KURA);
            int[] cs = style != KURA && nS >= 2 && nS * B >= 112 ? new[] { 0, nS / 2, nS } : new[] { 0, nS };
            int[] cx = longX ? cl : cs, cz = longX ? cs : cl;
            var rooms = new List<Room>();
            for (int i = 0; i + 1 < cx.Length; i++)
                for (int j = 0; j + 1 < cz.Length; j++)
                {
                    var r = new Room { b = b, f = f, y = y, yn = yn, yTop = yBeam };
                    r.rx0 = b.x0 + cx[i] * B; r.rx1 = b.x0 + cx[i + 1] * B;
                    r.rz0 = b.z0 + cz[j] * B; r.rz1 = b.z0 + cz[j + 1] * B;
                    r.ux0 = r.rx0 + (i == 0 ? half : pt) + 1; r.ux1 = r.rx1 - (i + 2 == cx.Length ? half : pt) - 1;
                    r.uz0 = r.rz0 + (j == 0 ? half : pt) + 1; r.uz1 = r.rz1 - (j + 2 == cz.Length ? half : pt) - 1;
                    rooms.Add(r);
                }

            // ceiling: dark battens under the boards above; the top floor gets a board ceiling
            if (f == b.floors - 1) Put(ix0, ix1, yBeam, yBeam + 2, iz0, iz1, FLOOR);
            if (longX) for (int z = iz0 + 6; z < iz1 - 2; z += 8) Put(ix0, ix1, yBeam - 1, yBeam, z, z + 1, DARK);
            else       for (int x = ix0 + 6; x < ix1 - 2; x += 8) Put(x, x + 1, yBeam - 1, yBeam, iz0, iz1, DARK);

            // sliding partitions between the rooms, each with one bay open
            for (int i = 1; i + 1 < cx.Length; i++)
                for (int j = 0; j + 1 < cz.Length; j++)
                    Partition(b, false, b.x0 + cx[i] * B, b.z0 + cz[j] * B, b.z0 + cz[j + 1] * B, y, yn, yBeam, doma, hole);
            for (int j = 1; j + 1 < cz.Length; j++)
                for (int i = 0; i + 1 < cx.Length; i++)
                    Partition(b, true, b.z0 + cz[j] * B, b.x0 + cx[i] * B, b.x0 + cx[i + 1] * B, y, yn, yBeam, doma, hole);

            AssignRoles(rooms, b, isMain, f, doma);
            if (doma != null) DrawDoma(doma, b, half);
            foreach (var r in rooms)
            {
                bool mats = r.role == R_ZASHIKI || r.role == R_LIVING || r.role == R_STUDY || r.role == R_BED || r.role == R_TEA || r.role == R_ALTAR;
                if (mats) Tatami(r, doma);
            }
            foreach (var r in rooms) Furnish(r);
        }
    }

    // Room boundaries along a side of n bays, in bays: rooms of about 6 blocks.
    private int[] Cuts(int n, bool single)
    {
        var list = new List<int> { 0 };
        if (!single)
        {
            int r = Math.Max(1, (int)Math.Round(96.0 / B));
            int at = 0;
            while (n - at > r + r / 2)
            {
                int len = r + (r >= 2 ? rnd.Next(-1, 2) : 0);
                len = Math.Max(1, Math.Min(len, n - at - Math.Max(1, (r + 1) / 2)));
                at += len;
                list.Add(at);
            }
        }
        list.Add(n);
        return list.ToArray();
    }

    // Earth-floored entry (genkan / doma) inside the front door; wide and deep in farmhouses and town houses.
    private Rect Doma(Blk b, int half)
    {
        int n = (b.x1 - b.x0) / B, kd = n / 2;
        bool big = style == FARM || style == LOG || style == MACHIYA;
        int k0 = kd, k1 = kd + 1;
        if (big && n >= 3) { if (kd + 2 <= n) k1 = kd + 2; else k0 = kd - 1; }
        int depth = b.z1 - b.z0 - 2 * half;
        int dd = style == MACHIYA ? depth : big ? Math.Min(depth, 2 * B) : Math.Min(depth, Math.Max(20, B - P));
        return new Rect(b.x0 + k0 * B + P / 2, b.x0 + k1 * B - P / 2, b.z0 + half, b.z0 + half + dd);
    }

    private void DrawDoma(Rect d, Blk b, int half)
    {
        int drop = Math.Min(4, fh - 2);
        if (drop < 2) { Put(d.x0, d.x1, fh - 1, fh, d.z0, d.z1, EARTH); return; }
        int ys = fh - drop;
        Put(d.x0, d.x1, ys, fh, d.z0, d.z1, 0);
        Put(d.x0, d.x1, Math.Max(0, ys - 3), ys, d.z0, d.z1, EARTH);
        bool backOpen = d.z1 < b.z1 - half - 1;
        if (backOpen) Put(d.x0, d.x1, ys, fh, d.z1, d.z1 + 2, DARK);                // raised floor edge
        Put(d.x0 - 2, d.x0, ys, fh, d.z0, d.z1, DARK);
        Put(d.x1, d.x1 + 2, ys, fh, d.z0, d.z1, DARK);
        int cx = (d.x0 + d.x1) / 2;
        if (backOpen) Put(cx - 6, cx + 6, ys, ys + 2, d.z1 - 8, d.z1 - 1, STONE);  // step stone for shoes
        // kitchen corner at the back of a big earth floor: stove and water jar against one side
        if ((style == FARM || style == LOG || style == MACHIYA) && d.z1 - d.z0 >= 48 && d.x1 - d.x0 >= 40)
        {
            var fr = new Fr { side = 1, line = d.x1, a0 = d.z1 - 30 };
            Kamado(fr, ys);
            JarAt(new Fr { side = 1, line = d.x1, a0 = d.z1 - 44 }, 0, 1, ys, 12, true);
        }
    }

    private void AssignRoles(List<Room> rooms, Blk b, bool isMain, int f, Rect doma)
    {
        rooms.Sort((p, q) => ((q.ux1 - q.ux0) * (q.uz1 - q.uz0)).CompareTo((p.ux1 - p.ux0) * (p.uz1 - p.uz0)));
        int[] pool;
        int primary = -1;
        if (style == KURA) pool = new[] { R_STORE };
        else if (f == 0)
        {
            switch (style)
            {
                case MACHIYA:   primary = R_SHOP;   pool = new[] { R_LIVING, R_KITCHEN, R_ZASHIKI, R_STORE }; break;
                case MONASTERY: primary = R_ALTAR;  pool = new[] { R_LIVING, R_STUDY, R_KITCHEN }; break;
                case FARM:      primary = R_IRORI;  pool = new[] { R_STORE, R_BED, R_LIVING }; break;
                case LOG:       primary = R_IRORI;  pool = new[] { R_STORE, R_KITCHEN, R_BED }; break;
                case PAINTED:   primary = R_TEA;    pool = new[] { R_ZASHIKI, R_STUDY, R_LIVING }; break;
                default:        primary = R_ZASHIKI; pool = new[] { R_LIVING, R_STUDY, R_TEA, R_KITCHEN, R_STORE }; break;
            }
            if (!isMain) primary = -1;
        }
        else pool = style == FARM || style == LOG ? new[] { R_STORE, R_BED } : new[] { R_BED, R_STUDY, R_ZASHIKI, R_STORE };

        // the shop takes the biggest room on the street side
        if (primary == R_SHOP)
        {
            int best = -1;
            for (int i = 0; i < rooms.Count; i++) if (rooms[i].rz0 == b.z0) { best = i; break; }
            if (best > 0) { var t = rooms[best]; rooms.RemoveAt(best); rooms.Insert(0, t); }
        }
        // the other main rooms take the biggest room clear of the earth floor, at the back if possible
        else if (primary >= 0)
        {
            int best = -1;
            for (int pass = 0; pass < 2 && best < 0; pass++)
                for (int i = 0; i < rooms.Count; i++)
                {
                    var rm = rooms[i];
                    bool clear = doma == null || !new Rect(rm.ux0, rm.ux1, rm.uz0, rm.uz1).Hits(doma);
                    bool atBack = rm.rz1 == b.z1 || primary == R_IRORI;
                    if (clear && (atBack || pass == 1)) { best = i; break; }
                }
            if (best > 0) { var t = rooms[best]; rooms.RemoveAt(best); rooms.Insert(0, t); }
        }
        for (int i = 0; i < rooms.Count; i++)
        {
            int role;
            if (i == 0 && primary >= 0) role = primary;
            else
            {
                // the role used least so far, ties broken at random, so neighbouring rooms differ
                role = pool[0]; int bestUse = int.MaxValue;
                int start = rnd.Next(pool.Length);
                for (int k = 0; k < pool.Length; k++)
                {
                    int c = pool[(start + k) % pool.Length];
                    int use = roleUse.TryGetValue(c, out int u) ? u : 0;
                    if (use < bestUse) { bestUse = use; role = c; }
                }
            }
            rooms[i].role = role;
            roleUse[role] = (roleUse.TryGetValue(role, out int n0) ? n0 : 0) + 1;
        }
    }

    // ----- partitions (fusuma) -----

    private int PickFusuma()
    {
        int[] opts;
        switch (style)
        {
            case MACHIYA:   opts = new[] { 0, 3, 2 }; break;
            case MONASTERY: opts = new[] { 0, 1, 3 }; break;
            case FARM:      opts = new[] { 3, 0 }; break;
            case PAINTED:   opts = new[] { 1, 2, 0 }; break;
            case LOG:       opts = new[] { 4, 3 }; break;
            default:        opts = new[] { 0, 1, 2, 3 }; break;
        }
        return opts[rnd.Next(opts.Length)];
    }

    // Sliding panels on the bay lines between rooms: sill and lintel rails, a pierced transom above,
    // two panels per bay; one bay stays open as the doorway between the rooms.
    private void Partition(Blk b, bool alongX, int line, int a0, int a1, int y, int yn, int yBeam, Rect doma, Rect hole)
    {
        int n = (a1 - a0) / B;
        if (n <= 0) return;
        int fst = PickFusuma();
        ph1 = rnd.NextDouble() * 6.28; ph2 = rnd.NextDouble() * 6.28; ph3 = rnd.NextDouble() * 6.28;
        int open = (n - 1) / 2 + (n % 2 == 0 ? rnd.Next(2) : 0);
        if (n >= 3 && rnd.Next(3) == 0) open = rnd.Next(n);
        int pp = Math.Max(2, P / 2);
        Func<int, bool> blocked = k =>
        {
            var r = alongX ? new Rect(a0 + k * B, a0 + (k + 1) * B, line - 3, line + 3) : new Rect(line - 3, line + 3, a0 + k * B, a0 + (k + 1) * B);
            return (doma != null && r.Hits(doma)) || (hole != null && r.Hits(hole));
        };
        for (int k = 0; k <= n; k++)
        {
            bool l = k > 0 && blocked(k - 1), r = k < n && blocked(k);
            if ((k == 0 || l) && (k == n || r) && (l || r)) continue;
            int a = a0 + k * B;
            int px = alongX ? a : line, pz = alongX ? line : a;
            bool onOuter = px == b.x0 || px == b.x1 || pz == b.z0 || pz == b.z1;
            if (onOuter && style == LOG) continue;   // log walls have no posts to meet
            Wall(alongX, line, a - pp, a + pp, y, yBeam, -pp, pp, frame);
        }
        for (int k = 0; k < n; k++)
        {
            if (blocked(k)) continue;
            int s0 = a0 + k * B + pp, s1 = a0 + (k + 1) * B - pp;
            Wall(alongX, line, s0, s1, y, y + 1, -2, 2, DARK);          // sill rail
            Wall(alongX, line, s0, s1, yn, yn + 2, -2, 2, DARK);        // lintel
            Ranma(alongX, line, s0, s1, yn + 2, yBeam, fst);
            if (k == open)
            {
                keep.Add(alongX ? new Rect(s0, s1, line - 14, line + 14) : new Rect(line - 14, line + 14, s0, s1));
                continue;
            }
            Panels(alongX, line, s0, s1, y + 1, yn, fst);
        }
        occ.Add(alongX ? new Rect(a0, a1, line - pp - 1, line + pp + 1) : new Rect(line - pp - 1, line + pp + 1, a0, a1));
    }

    private void Panels(bool alongX, int line, int s0, int s1, int y0, int y1, int fst)
    {
        int w = s1 - s0, H = y1 - y0;
        int np = w >= 14 ? 2 : 1;
        int pw = w / np;
        for (int p = 0; p < np; p++)
        {
            int q0 = s0 + p * pw, q1 = p == np - 1 ? s1 : q0 + pw;
            for (int a = q0; a < q1; a++)
                for (int yy = y0; yy < y1; yy++)
                {
                    bool edge = a == q0 || a == q1 - 1 || yy == y0 || yy == y1 - 1;
                    byte c = edge ? (fst == 3 ? POST : DARK) : PanelColour(fst, a, yy - y0, H);
                    Wall(alongX, line, a, a + 1, yy, yy + 1, -1, 1, c);
                }
            if (fst != 3 && fst != 4)
            {
                int hy = y0 + H / 2, ha = p == 0 && np == 2 ? q1 - 4 : q0 + 2;
                Wall(alongX, line, ha, ha + 2, hy, hy + 2, -2, 2, ENDC);   // finger pull
            }
        }
    }

    private byte PanelColour(int fst, int a, int v, int H)
    {
        switch (fst)
        {
            case 1:   // gold leaf in squares
                return Mod(a, 8) == 0 || Mod(v, 8) == 0 ? GOLDD : GOLDC;
            case 2:   // ink landscape: a near and a far range of hills
            {
                double near = H * (0.28 + 0.10 * Math.Sin(a * 0.13 + ph1) + 0.06 * Math.Sin(a * 0.37 + ph2));
                double far  = H * (0.50 + 0.10 * Math.Sin(a * 0.07 + ph3) + 0.05 * Math.Sin(a * 0.23 + ph1));
                if (v < near) return RIDGEC;
                if (v < far) return LINEC;
                return FUSUMA;
            }
            case 3:   // shoji paper with a light lattice
                return Mod(a, 5) == 0 || Mod(v, 7) == 0 ? POST : PAPER;
            case 4:   // boards
                return Mod(a, 6) == 0 ? LOGD : LOGC;
            default:  // printed paper with a small repeating motif
                return Mod(a, 6) == 3 && Mod(v, 6) == 3 ? LINEC : FUSUMA;
        }
    }

    // Transom over the lintel: lattice, slats or a carved wave.
    private void Ranma(bool alongX, int line, int s0, int s1, int y0, int y1, int fst)
    {
        int h = y1 - y0;
        if (h <= 0) return;
        if (h < 5) { Wall(alongX, line, s0, s1, y0, y1, -1, 1, PLASTER); return; }
        for (int a = s0; a < s1; a++)
            for (int yy = y0; yy < y1; yy++)
            {
                bool edge = a == s0 || a == s1 - 1 || yy == y0 || yy == y1 - 1;
                bool solid;
                if (edge) solid = true;
                else if (fst == 3 || fst == 4) solid = Mod(a - s0, 3) == 0;
                else if (fst == 0) solid = Mod(a - s0, 3) == 0 || Mod(yy - y0, 3) == 0;
                else solid = Math.Abs((yy - y0) - (h / 2.0 + h / 3.0 * Math.Sin((a - s0) * 0.4 + ph1))) >= 1.3;
                if (solid) Wall(alongX, line, a, a + 1, yy, yy + 1, -1, 1, edge ? DARK : POST);
            }
    }

    // Tatami: 1 x 2 block mats with dark cloth borders on the long edges, laid in pairs that turn
    // from square to square; leftover strips stay boards.
    private void Tatami(Room r, Rect doma)
    {
        int nI = (r.ux1 - r.ux0) / 16, nJ = (r.uz1 - r.uz0) / 16;
        if (nI < 1 || nJ < 1) return;
        var used = new bool[nI, nJ];
        for (int i = 0; i < nI; i++)
            for (int j = 0; j < nJ; j++)
                if (doma != null && Cell(r, i, j, 1, 1).Hits(doma)) used[i, j] = true;
        for (int i = 0; i + 1 < nI; i += 2)
            for (int j = 0; j + 1 < nJ; j += 2)
            {
                if (used[i, j] || used[i + 1, j] || used[i, j + 1] || used[i + 1, j + 1]) continue;
                bool alongX = ((i + j) / 2) % 2 == 0;
                if (alongX) { Mat(r, i, j, 2, 1); Mat(r, i, j + 1, 2, 1); }
                else        { Mat(r, i, j, 1, 2); Mat(r, i + 1, j, 1, 2); }
                used[i, j] = used[i + 1, j] = used[i, j + 1] = used[i + 1, j + 1] = true;
            }
        for (int i = 0; i < nI; i++)
            for (int j = 0; j < nJ; j++)
            {
                if (used[i, j]) continue;
                if (i + 1 < nI && !used[i + 1, j]) { Mat(r, i, j, 2, 1); used[i, j] = used[i + 1, j] = true; }
                else if (j + 1 < nJ && !used[i, j + 1]) { Mat(r, i, j, 1, 2); used[i, j] = used[i, j + 1] = true; }
                else { Mat(r, i, j, 1, 1); used[i, j] = true; }
            }
    }

    private Rect Cell(Room r, int i, int j, int w, int d) => new Rect(r.ux0 + i * 16, r.ux0 + (i + w) * 16, r.uz0 + j * 16, r.uz0 + (j + d) * 16);

    private void Mat(Room r, int i, int j, int w, int d)
    {
        var c = Cell(r, i, j, w, d);
        int y = r.y - 1;
        Put(c.x0, c.x1, y, y + 1, c.z0, c.z1, TATAMI);
        if (w >= d) { Put(c.x0, c.x1, y, y + 1, c.z0, c.z0 + 1, HERI); Put(c.x0, c.x1, y, y + 1, c.z1 - 1, c.z1, HERI); }
        if (d >= w) { Put(c.x0, c.x0 + 1, y, y + 1, c.z0, c.z1, HERI); Put(c.x1 - 1, c.x1, y, y + 1, c.z0, c.z1, HERI); }
    }

    // ----- placing things -----

    private static Rect Grow(Rect r, int g) => new Rect(r.x0 - g, r.x1 + g, r.z0 - g, r.z1 + g);

    private bool Free(Rect r)
    {
        foreach (var k in keep) if (k.Hits(r)) return false;
        foreach (var o in occ) if (o.Hits(r)) return false;
        return true;
    }

    private void FB(Fr f, int u0, int u1, int v0, int v1, int y0, int y1, byte c)
    {
        switch (f.side)
        {
            case 0:  Put(f.line + v0, f.line + v1, y0, y1, f.a0 + u0, f.a0 + u1, c); break;
            case 1:  Put(f.line - v1, f.line - v0, y0, y1, f.a0 + u0, f.a0 + u1, c); break;
            case 2:  Put(f.a0 + u0, f.a0 + u1, y0, y1, f.line + v0, f.line + v1, c); break;
            default: Put(f.a0 + u0, f.a0 + u1, y0, y1, f.line - v1, f.line - v0, c); break;
        }
    }

    private static Rect FRect(Fr f, int u0, int u1, int v0, int v1)
    {
        switch (f.side)
        {
            case 0:  return new Rect(f.line + v0, f.line + v1, f.a0 + u0, f.a0 + u1);
            case 1:  return new Rect(f.line - v1, f.line - v0, f.a0 + u0, f.a0 + u1);
            case 2:  return new Rect(f.a0 + u0, f.a0 + u1, f.line + v0, f.line + v1);
            default: return new Rect(f.a0 + u0, f.a0 + u1, f.line - v1, f.line - v0);
        }
    }

    private static Fr Shift(Fr f, int u) => new Fr { side = f.side, line = f.line, a0 = f.a0 + u };

    private static Fr WallFrame(Room r, int side, out int len, out int depth)
    {
        bool zSide = side < 2;
        len = zSide ? r.uz1 - r.uz0 : r.ux1 - r.ux0;
        depth = zSide ? r.ux1 - r.ux0 : r.uz1 - r.uz0;
        int line = side == 0 ? r.ux0 : side == 1 ? r.ux1 : side == 2 ? r.uz0 : r.uz1;
        return new Fr { side = side, line = line, a0 = zSide ? r.uz0 : r.ux0 };
    }

    private static bool SolidType(int t) => t == PLAIN || t == BOARDS || t == KURAWALL || t == CLAP || t == WAINSCOT || t == MURAL || t == LOGWALL;

    // Is the wall behind [u0, u1) right for a piece: no doorway, and no window behind a tall piece.
    private bool WallOk(Room r, int side, Fr bf, int u0, int u1, bool tall)
    {
        bool outer = side == 0 ? r.rx0 == r.b.x0 : side == 1 ? r.rx1 == r.b.x1 : side == 2 ? r.rz0 == r.b.z0 : r.rz1 == r.b.z1;
        if (!outer) return true;
        int a0 = bf.a0 + u0, a1 = bf.a0 + u1;
        foreach (var wb in wallBays)
        {
            if (wb.b != r.b || wb.f != r.f || wb.side != side || wb.s1 <= a0 || wb.s0 >= a1) continue;
            if (wb.type == -1 || wb.type == DOOR || wb.type == SHOJI) return false;
            if (tall && !SolidType(wb.type)) return false;
        }
        return true;
    }

    // Put a piece w wide and d deep against a wall of the room; prefSide is tried first.
    private bool OnWall(Room r, int w, int d, bool tall, bool centre, int prefSide, out Fr fr)
    {
        int start = rnd.Next(4);
        for (int t = -1; t < 4; t++)
        {
            int side = t < 0 ? prefSide : (start + t) % 4;
            if (side < 0 || (t >= 0 && side == prefSide)) continue;
            Fr bf = WallFrame(r, side, out int len, out int depth);
            if (w > len - 2 || d > depth - 10) continue;
            int nPos = (len - w) / 2 + 1, off = rnd.Next(nPos);
            for (int q = 0; q < nPos; q++)
            {
                int u;
                if (centre)
                {
                    int k = (q + 1) / 2;
                    u = (len - w) / 2 + (q % 2 == 1 ? 2 * k : -2 * k);
                    if (u < 0 || u > len - w) continue;
                }
                else u = ((off + q) % nPos) * 2;
                var rc = FRect(bf, u, u + w, 0, d);
                if (!Free(rc) || !WallOk(r, side, bf, u, u + w, tall)) continue;
                fr = Shift(bf, u);
                occ.Add(Grow(rc, 2));
                return true;
            }
        }
        fr = default(Fr);
        return false;
    }

    // Put a group w x d near the middle of the room (turned when it fits better).
    private bool InCentre(Room r, int w, int d, out Fr fr)
    {
        int W = r.ux1 - r.ux0, D = r.uz1 - r.uz0;
        for (int tries = 0; tries < 14; tries++)
        {
            bool rot = (W < D) ^ (tries >= 7);
            int ww = rot ? d : w, dd = rot ? w : d;
            if (ww > W - 4 || dd > D - 4) continue;
            int jx = tries % 7 == 0 ? 0 : rnd.Next(-10, 11), jz = tries % 7 == 0 ? 0 : rnd.Next(-10, 11);
            int x0 = Math.Max(r.ux0 + 2, Math.Min(r.ux1 - ww - 2, r.ux0 + (W - ww) / 2 + jx));
            int z0 = Math.Max(r.uz0 + 2, Math.Min(r.uz1 - dd - 2, r.uz0 + (D - dd) / 2 + jz));
            var rc = new Rect(x0, x0 + ww, z0, z0 + dd);
            if (!Free(rc)) continue;
            fr = rot ? new Fr { side = 0, line = x0, a0 = z0 } : new Fr { side = 2, line = z0, a0 = x0 };
            occ.Add(Grow(rc, 2));
            return true;
        }
        fr = default(Fr);
        return false;
    }

    private byte PickCushion() { byte[] c = { CLOTH, INDIGO, LACQ, GREENC }; return c[rnd.Next(c.Length)]; }

    private void Furnish(Room r)
    {
        int W = r.ux1 - r.ux0, D = r.uz1 - r.uz0;
        if (W < 24 || D < 24) return;
        int y = r.y, H = r.yn - r.y;
        Fr f;
        byte cu = PickCushion();
        int back = r.rz1 == r.b.z1 ? 3 : -1;   // the back wall of the house, for the alcove and the altar
        switch (r.role)
        {
            case R_ZASHIKI:
            {
                foreach (int tw in new[] { 32, 26, 20 })
                    if (OnWall(r, tw, 12, true, true, back, out f)) { Tokonoma(f, tw, y, r.yn); break; }
                if (OnWall(r, 22, 8, true, false, back, out f)) Chigaidana(f, 22, y, r.yn);
                if (InCentre(r, 28, 34, out f)) TableGroup(f, y, 28, 14, cu);
                if (rnd.Next(2) == 0 && OnWall(r, 30, 4, true, false, -1, out f)) Byobu(f, 5, y, r.yn);
                if (OnWall(r, 5, 5, false, false, -1, out f)) Andon(f, 0, 0, y);
                break;
            }
            case R_LIVING:
                if (InCentre(r, 36, 36, out f)) SquareTable(f, y, cu);
                if (OnWall(r, 24, 8, true, false, -1, out f)) Tansu(f, 24, y, Math.Min(22, H - 4), rnd.Next(2) == 0);
                if (OnWall(r, 8, 8, false, false, -1, out f)) Hibachi(f, y);
                if (OnWall(r, 5, 5, false, false, -1, out f)) Andon(f, 0, 0, y);
                if (rnd.Next(2) == 0 && OnWall(r, 16, 6, true, false, -1, out f)) Bookshelf(f, 16, y, Math.Min(24, H - 4));
                break;
            case R_STUDY:
                if (OnWall(r, 20, 20, false, false, -1, out f)) Desk(f, y, cu);
                if (OnWall(r, 20, 6, true, false, -1, out f)) Bookshelf(f, 20, y, Math.Min(26, H - 4));
                if (rnd.Next(2) == 0 && OnWall(r, 16, 6, true, false, -1, out f)) Bookshelf(f, 16, y, Math.Min(26, H - 4));
                if (OnWall(r, 8, 8, false, false, -1, out f)) BookPile(f, y);
                if (OnWall(r, 5, 5, false, false, -1, out f)) Andon(f, 0, 0, y);
                break;
            case R_BED:
            {
                int nf = W >= 60 && D >= 60 ? 2 : 1;
                int fw = nf == 2 ? 36 : 16;
                if (OnWall(r, fw, 30, false, false, -1, out f)) { Futon(f, 0, y, PickCushion()); if (nf == 2) Futon(f, 20, y, PickCushion()); }
                if (OnWall(r, 30, 4, true, false, -1, out f)) Byobu(f, 5, y, r.yn);
                if (OnWall(r, 22, 4, true, false, -1, out f)) KimonoRack(f, y, PickCushion());
                if (rnd.Next(2) == 0) { if (OnWall(r, 14, 10, false, false, -1, out f)) FutonStack(f, y); }
                else if (OnWall(r, 24, 8, true, false, -1, out f)) Tansu(f, 24, y, Math.Min(20, H - 4), false);
                if (OnWall(r, 5, 5, false, false, -1, out f)) Andon(f, 0, 0, y);
                break;
            }
            case R_STORE:
                for (int i = 0; i < 9; i++)
                {
                    int k = rnd.Next(4);
                    if (k == 0 && OnWall(r, 22, 10, false, false, -1, out f)) Crates(f, 22, y);
                    else if (k == 1 && OnWall(r, 8, 8, false, false, -1, out f)) JarAt(f, 0, 0, y, 10 + rnd.Next(4), false);
                    else if (k == 2 && OnWall(r, 24, 12, false, false, -1, out f)) Nagamochi(f, y);
                    else if (k == 3 && OnWall(r, 24, 6, true, false, -1, out f)) Shelf(f, 24, y, true);
                }
                break;
            case R_KITCHEN:
                if (OnWall(r, 26, 12, false, false, -1, out f)) Kamado(f, y);
                if (OnWall(r, 10, 10, false, false, -1, out f)) JarAt(f, 0, 0, y, 12, true);
                if (OnWall(r, 24, 6, true, false, -1, out f)) Shelf(f, 24, y, false);
                if (OnWall(r, 20, 10, false, false, -1, out f)) WorkTable(f, y);
                if (OnWall(r, 8, 8, false, false, -1, out f)) JarAt(f, 0, 0, y, 9, false);
                break;
            case R_IRORI:
                if (InCentre(r, 36, 36, out f)) Irori(f, y, r.yTop, cu);
                if (OnWall(r, 24, 8, true, false, -1, out f)) Tansu(f, 24, y, Math.Min(22, H - 4), true);
                if (OnWall(r, 24, 6, true, false, -1, out f)) Shelf(f, 24, y, false);
                if (OnWall(r, 8, 8, false, false, -1, out f)) JarAt(f, 0, 0, y, 10, false);
                if (OnWall(r, 5, 5, false, false, -1, out f)) Andon(f, 0, 0, y);
                break;
            case R_ALTAR:
            {
                foreach (int aw in new[] { 40, 32, 26 })
                {
                    if (!OnWall(r, aw, 20, true, true, back, out f)) continue;
                    Altar(f, aw, y, r.yn);
                    // two lanterns hanging in front of the altar
                    var l1 = FRect(f, 2, 3, 24, 25); var l2 = FRect(f, aw - 3, aw - 2, 24, 25);
                    HangLantern(l1.x0, l1.z0, r.yTop); HangLantern(l2.x0, l2.z0, r.yTop);
                    occ.Add(Grow(FRect(f, 0, aw, 20, 30), 1));
                    break;
                }
                if (InCentre(r, 44, 26, out f)) CushionRows(f, 44, 26, y, cu);
                if (OnWall(r, 5, 5, false, false, -1, out f)) Andon(f, 0, 0, y);
                if (OnWall(r, 5, 5, false, false, -1, out f)) Andon(f, 0, 0, y);
                break;
            }
            case R_SHOP:
                if (OnWall(r, 24, 6, true, false, -1, out f)) GoodsShelf(f, 24, y, Math.Min(26, H - 4));
                if (OnWall(r, 24, 6, true, false, -1, out f)) GoodsShelf(f, 24, y, Math.Min(26, H - 4));
                if (InCentre(r, 30, 20, out f)) Counter(f, 30, y, cu);
                if (OnWall(r, 22, 10, false, false, -1, out f)) Crates(f, 22, y);
                break;
            case R_TEA:
            {
                foreach (int tw in new[] { 22, 18 })
                    if (OnWall(r, tw, 12, true, true, back, out f)) { Tokonoma(f, tw, y, r.yn); break; }
                if (InCentre(r, 30, 30, out f)) TeaGroup(f, y, cu);
                if (rnd.Next(2) == 0 && OnWall(r, 24, 4, true, false, -1, out f)) Byobu(f, 4, y, r.yn);
                if (OnWall(r, 5, 5, false, false, -1, out f)) Andon(f, 0, 0, y);
                break;
            }
        }
    }

    // ----- furniture, in the local frame (u along, v out from the wall or the group corner) -----

    private void Cushion(Fr f, int u, int v, int y, byte c)
    {
        FB(f, u, u + 8, v, v + 8, y, y + 2, c);
        FB(f, u + 3, u + 5, v + 3, v + 5, y + 2, y + 3, c);
    }

    private void Andon(Fr f, int u, int v, int y)
    {
        FB(f, u, u + 5, v, v + 5, y, y + 1, DARK);
        FB(f, u + 1, u + 4, v, v + 5, y + 2, y + 12, LANT);
        FB(f, u, u + 5, v + 1, v + 4, y + 2, y + 12, LANT);
        foreach (int a in new[] { u, u + 4 })
            foreach (int b in new[] { v, v + 4 })
                FB(f, a, a + 1, b, b + 1, y + 1, y + 13, DARK);
        FB(f, u, u + 5, v, v + 5, y + 13, y + 14, DARK);
    }

    // Low table with cushions along both long sides and a tea set.
    private void TableGroup(Fr f, int y, int tw, int td, byte cu)
    {
        int v0 = 10, v1 = 10 + td;
        FB(f, 0, tw, v0, v1, y + 6, y + 8, DARK);
        foreach (int a in new[] { 1, tw - 3 })
            foreach (int b in new[] { v0 + 1, v1 - 3 })
                FB(f, a, a + 2, b, b + 2, y, y + 6, DARK);
        int seats = tw >= 26 ? 2 : 1;
        for (int s = 0; s < seats; s++)
        {
            int u = seats == 1 ? tw / 2 - 4 : 2 + s * (tw - 12);
            Cushion(f, u, 0, y, cu);
            Cushion(f, u, v1 + 2, y, cu);
        }
        TeaSet(f, tw / 2, (v0 + v1) / 2, y + 8);
    }

    private void TeaSet(Fr f, int u, int v, int y)
    {
        FB(f, u - 1, u + 2, v - 1, v + 2, y, y + 3, ENDC);   // pot
        FB(f, u + 2, u + 3, v, v + 1, y + 1, y + 2, ENDC);   // spout
        FB(f, u - 4, u - 3, v - 2, v - 1, y, y + 1, PAPER);  // cups
        FB(f, u + 4, u + 5, v + 2, v + 3, y, y + 1, PAPER);
    }

    // Square low table with a cushion on each side.
    private void SquareTable(Fr f, int y, byte cu)
    {
        FB(f, 10, 26, 10, 26, y + 6, y + 8, DARK);
        foreach (int a in new[] { 11, 23 })
            foreach (int b in new[] { 11, 23 })
                FB(f, a, a + 2, b, b + 2, y, y + 6, DARK);
        Cushion(f, 14, 0, y, cu); Cushion(f, 14, 28, y, cu); Cushion(f, 0, 14, y, cu); Cushion(f, 28, 14, y, cu);
        TeaSet(f, 18, 18, y + 8);
    }

    private void TeaGroup(Fr f, int y, byte cu)
    {
        FB(f, 7, 23, 10, 20, y + 5, y + 7, POST);
        FB(f, 8, 10, 11, 13, y, y + 5, DARK); FB(f, 20, 22, 11, 13, y, y + 5, DARK);
        FB(f, 8, 10, 17, 19, y, y + 5, DARK); FB(f, 20, 22, 17, 19, y, y + 5, DARK);
        TeaSet(f, 15, 15, y + 7);
        Cushion(f, 11, 0, y, cu);
        Cushion(f, 11, 22, y, cu);
        Hibachi(Shift(f, 22), y, 12);
    }

    private void Hibachi(Fr f, int y, int v = 0)
    {
        FB(f, 0, 8, v, v + 8, y, y + 6, CERAMIC);
        FB(f, 1, 7, v + 1, v + 7, y + 5, y + 6, LINEC);           // ash
        FB(f, 3, 5, v + 3, v + 5, y + 5, y + 6, PAINT);           // embers
        FB(f, 2, 6, v + 2, v + 6, y + 6, y + 9, ENDC);            // kettle
        FB(f, 3, 5, v + 3, v + 5, y + 9, y + 10, DARK);
    }

    private void Tokonoma(Fr f, int w, int y, int yn)
    {
        int H = yn - y;
        FB(f, 0, w, 0, 12, y, y + 4, POST);                       // raised alcove floor
        FB(f, 0, w, 11, 12, y, y + 4, DARK);                      // lacquered edge
        FB(f, w - 2, w, 10, 12, y, yn, POST);                     // alcove post
        int yl = y + (int)(H * 0.82);
        FB(f, 0, w, 10, 12, yl, yl + 2, DARK);                    // lintel over the alcove
        FB(f, 0, w - 2, 10, 12, yl + 2, yn, PLASTER);
        // hanging scroll with a few ink strokes
        int c = w / 2, s0 = y + 10, s1 = Math.Min(yl - 3, y + 36);
        if (s1 - s0 >= 8)
        {
            FB(f, c - 4, c + 4, 0, 1, s0, s1, PAPER);
            FB(f, c - 5, c + 5, 0, 1, s0 - 1, s0, DARK);
            FB(f, c - 5, c + 5, 0, 1, s1, s1 + 1, DARK);
            for (int k = 0; k < 3; k++)
            {
                int len = 2 + rnd.Next(Math.Max(1, (s1 - s0) / 2));
                int top = s1 - 2 - rnd.Next(3);
                FB(f, c - 2 + k * 2, c - 1 + k * 2, 0, 2, top - len, top, ENDC);
            }
        }
        // vase with a flowering branch
        int vu = Math.Min(w - 6, c + 6);
        FB(f, vu, vu + 3, 5, 8, y + 4, y + 9, CERAMIC);
        FB(f, vu + 1, vu + 2, 6, 7, y + 9, y + 15, GREENC);
        FB(f, vu - 1, vu + 1, 6, 7, y + 13, y + 15, PINK);
        FB(f, vu + 2, vu + 4, 6, 7, y + 15, y + 17, PINK);
    }

    // Staggered shelves with a small cupboard under them.
    private void Chigaidana(Fr f, int w, int y, int yn)
    {
        FB(f, 0, w, 0, 8, y, y + 6, POST);
        FB(f, w / 2, w / 2 + 1, 7, 8, y + 1, y + 6, DARK);
        FB(f, 0, w, 0, 8, y + 6, y + 7, DARK);
        int y1 = y + 14, y2 = y + 20;
        FB(f, 0, w / 2 + 2, 0, 8, y1, y1 + 1, POST);
        FB(f, w / 2 - 2, w, 0, 8, y2, y2 + 1, POST);
        FB(f, w / 2 - 1, w / 2 + 1, 2, 4, y1 + 1, y2, DARK);
        if (y + 32 < yn) FB(f, 0, w, 0, 8, y + 26, y + 32, DARK);
        FB(f, 2, 6, 2, 6, y1 + 1, y1 + 4, LACQ);
        FB(f, w - 7, w - 2, 2, 6, y2 + 1, y2 + 2, INDIGO);
    }

    private void Chest(Fr f, int u0, int u1, int y, int h)
    {
        FB(f, u0, u1, 0, 8, y, y + h, POST);
        FB(f, u0, u1, 0, 8, y + h - 1, y + h, DARK);
        int mid = (u0 + u1) / 2;
        for (int yy = y + 5; yy < y + h - 1; yy += 5) FB(f, u0, u1, 7, 8, yy, yy + 1, DARK);
        if (u1 - u0 >= 14) FB(f, mid, mid + 1, 7, 8, y, y + h, DARK);
        for (int yy = y + 2; yy + 2 < y + h; yy += 5)
        {
            if (u1 - u0 >= 14) { FB(f, (u0 + mid) / 2, (u0 + mid) / 2 + 2, 8, 9, yy, yy + 1, ENDC); FB(f, (mid + u1) / 2, (mid + u1) / 2 + 2, 8, 9, yy, yy + 1, ENDC); }
            else FB(f, mid - 1, mid + 1, 8, 9, yy, yy + 1, ENDC);
        }
    }

    // Chest of drawers; the stepped kind climbs like a stair.
    private void Tansu(Fr f, int w, int y, int h, bool stepped)
    {
        if (h < 8) h = 8;
        if (!stepped) { Chest(f, 0, w, y, h); return; }
        int s = w / 3;
        Chest(f, 0, s, y, h);
        Chest(f, s, 2 * s, y, Math.Max(6, h * 2 / 3));
        Chest(f, 2 * s, w, y, Math.Max(5, h / 3));
    }

    private void Bookshelf(Fr f, int w, int y, int h)
    {
        if (h < 12) h = 12;
        byte[] cols = { INDIGO, CLOTH, PAPER, GREENC, POST, LACQ };
        FB(f, 0, w, 0, 1, y, y + h, DARK);
        FB(f, 0, 1, 0, 6, y, y + h, DARK);
        FB(f, w - 1, w, 0, 6, y, y + h, DARK);
        for (int ys = y; ys < y + h - 1; ys += 8)
        {
            FB(f, 0, w, 0, 6, ys, ys + 1, DARK);
            for (int u = 1; u < w - 1; u++)
            {
                if (rnd.Next(6) == 0) continue;
                int hh = Math.Min(4 + rnd.Next(3), y + h - ys - 2);
                if (hh > 0) FB(f, u, u + 1, 1, 5, ys + 1, ys + 1 + hh, cols[rnd.Next(cols.Length)]);
            }
        }
        FB(f, 0, w, 0, 6, y + h - 1, y + h, DARK);
    }

    private void BookPile(Fr f, int y)
    {
        byte[] cols = { INDIGO, CLOTH, PAPER, GREENC };
        int n = 2 + rnd.Next(3);
        for (int i = 0; i < n; i++) FB(f, 1 + (i % 2), 7 - (i % 2), 1, 7, y + i, y + i + 1, cols[rnd.Next(cols.Length)]);
    }

    // Low writing desk facing the wall, books and an ink stone on it, a cushion in front.
    private void Desk(Fr f, int y, byte cu)
    {
        FB(f, 0, 2, 0, 10, y, y + 8, DARK);
        FB(f, 18, 20, 0, 10, y, y + 8, DARK);
        FB(f, 0, 20, 0, 10, y + 8, y + 9, POST);
        FB(f, 2, 7, 2, 8, y + 9, y + 11, INDIGO);
        FB(f, 2, 7, 2, 8, y + 11, y + 12, PAPER);
        FB(f, 12, 15, 4, 6, y + 9, y + 10, ENDC);
        FB(f, 9, 10, 3, 8, y + 9, y + 10, DARK);   // brush
        Cushion(f, 6, 12, y, cu);
    }

    private void Futon(Fr f, int u, int y, byte cover)
    {
        FB(f, u, u + 16, 0, 30, y, y + 2, PAPER);
        FB(f, u, u + 16, 8, 30, y + 2, y + 3, cover);
        FB(f, u + 5, u + 11, 2, 6, y + 2, y + 4, LINEC);   // pillow
    }

    private void FutonStack(Fr f, int y)
    {
        for (int k = 0; k < 4; k++) FB(f, 0, 14, 0, 10, y + k * 3, y + k * 3 + 3, k % 2 == 0 ? INDIGO : PAPER);
    }

    // Folding screen: panels in a zigzag, gold with blossoms, pine or waves.
    private void Byobu(Fr f, int n, int y, int yn)
    {
        int h = Math.Min(22, yn - y - 2);
        if (h < 10) return;
        int motif = rnd.Next(3);
        for (int i = 0; i < n; i++)
        {
            int v = i % 2 == 0 ? 0 : 2;
            int u0 = i * 6;
            for (int u = u0; u < u0 + 6; u++)
                for (int yy = y; yy < y + h; yy++)
                {
                    bool edge = u == u0 || yy == y || yy == y + h - 1 || yy < y + 2;
                    byte c = edge ? DARK : GOLDC;
                    if (!edge)
                    {
                        int k = Mod(u * 7 + yy * 13 + i * 5, 23);
                        if (motif == 0 && k < 2 && yy > y + h / 3) c = PINK;
                        else if (motif == 1 && Math.Abs(yy - (y + h * 0.55 + 3 * Math.Sin(u * 0.5))) < 1.2) c = GREENC;
                        else if (motif == 2 && Mod(yy - y + (int)(2 * Math.Sin(u * 0.8)), 5) == 0 && yy < y + h / 2) c = INDIGO;
                    }
                    FB(f, u, u + 1, v, v + 1, yy, yy + 1, c);
                }
            FB(f, u0, u0 + 1, 0, 3, y, y + h, DARK);   // hinge stile
        }
    }

    private void KimonoRack(Fr f, int y, byte c)
    {
        FB(f, 0, 2, 0, 4, y, y + 1, DARK); FB(f, 20, 22, 0, 4, y, y + 1, DARK);
        FB(f, 0, 2, 1, 3, y, y + 26, DARK); FB(f, 20, 22, 1, 3, y, y + 26, DARK);
        FB(f, 0, 22, 1, 3, y + 24, y + 26, DARK);
        FB(f, 2, 20, 1, 2, y + 16, y + 23, c);       // sleeves
        FB(f, 7, 15, 1, 2, y + 3, y + 23, c);        // body
        FB(f, 7, 15, 1, 2, y + 11, y + 13, GOLDC);   // sash
        FB(f, 10, 12, 1, 2, y + 18, y + 23, PAPER);  // collar
    }

    private void Crates(Fr f, int w, int y)
    {
        for (int u = 0; u + 10 <= w; u += 11)
        {
            int n = 1 + rnd.Next(2);
            for (int k = 0; k < n; k++)
            {
                int yy = y + k * 8;
                FB(f, u, u + 10, 0, 10, yy, yy + 8, POST);
                FB(f, u, u + 10, 0, 10, yy + 7, yy + 8, DARK);
                FB(f, u, u + 1, 9, 10, yy, yy + 8, DARK); FB(f, u + 9, u + 10, 9, 10, yy, yy + 8, DARK);
            }
        }
    }

    private void JarAt(Fr f, int u, int v, int y, int h, bool ladle)
    {
        FB(f, u + 1, u + 7, v + 1, v + 7, y, y + h, CERAMIC);
        FB(f, u, u + 8, v + 1, v + 7, y + 2, y + h - 2, CERAMIC);
        FB(f, u + 1, u + 7, v, v + 8, y + 2, y + h - 2, CERAMIC);
        FB(f, u + 2, u + 6, v + 2, v + 6, y + h, y + h + 1, POST);
        if (ladle) FB(f, u + 4, u + 5, v + 1, v + 8, y + h + 1, y + h + 2, DARK);
    }

    private void Nagamochi(Fr f, int y)
    {
        FB(f, 0, 24, 0, 12, y, y + 10, DARK);
        FB(f, 0, 24, 0, 12, y + 9, y + 10, POST);
        FB(f, 3, 4, 0, 13, y, y + 10, ENDC);
        FB(f, 20, 21, 0, 13, y, y + 10, ENDC);
        FB(f, 11, 13, 12, 13, y + 6, y + 8, ENDC);   // lock
    }

    // Wall shelf on two brackets with bowls and jars (or boxes in a storeroom).
    private void Shelf(Fr f, int w, int y, bool boxes)
    {
        foreach (int u in new[] { 0, w - 2 }) FB(f, u, u + 2, 0, 6, y, y + 24, DARK);
        foreach (int ys in new[] { y + 12, y + 22 })
        {
            FB(f, 0, w, 0, 6, ys, ys + 1, POST);
            for (int u = 3; u + 3 < w - 2; u += 5)
            {
                if (rnd.Next(4) == 0) continue;
                if (boxes) FB(f, u, u + 4, 1, 5, ys + 1, ys + 4, rnd.Next(2) == 0 ? POST : CERAMIC);
                else if (rnd.Next(2) == 0) FB(f, u, u + 3, 1, 4, ys + 1, ys + 3, PLASTER);   // bowl
                else FB(f, u, u + 3, 1, 4, ys + 1, ys + 5, CERAMIC);                         // jar
            }
        }
    }

    private void WorkTable(Fr f, int y)
    {
        FB(f, 0, 20, 0, 10, y + 10, y + 12, POST);
        FB(f, 0, 2, 0, 10, y, y + 10, DARK); FB(f, 18, 20, 0, 10, y, y + 10, DARK);
        FB(f, 4, 12, 2, 7, y + 12, y + 13, LINEC);    // cutting board
        FB(f, 14, 17, 3, 6, y + 12, y + 14, PLASTER); // bowl
    }

    // Clay stove with two iron pots and the fire mouths facing the room.
    private void Kamado(Fr f, int y)
    {
        FB(f, 0, 26, 0, 12, y, y + 10, PLASTER);
        FB(f, 0, 26, 0, 12, y, y + 2, STONE);
        FB(f, 0, 26, 0, 12, y + 9, y + 10, STONE);
        foreach (int c in new[] { 7, 19 })
        {
            FB(f, c - 3, c + 3, 3, 9, y + 10, y + 13, ENDC);
            FB(f, c - 2, c + 2, 4, 8, y + 13, y + 14, POST);
            FB(f, c - 2, c + 2, 11, 12, y + 2, y + 6, ENDC);
            FB(f, c - 1, c + 1, 11, 12, y + 2, y + 3, PAINT);
        }
    }

    // Sunken hearth with a pot hook from the ceiling and a kettle; cushions round it.
    private void Irori(Fr f, int y, int yTop, byte cu)
    {
        int o = 8;
        FB(f, o, o + 20, o, o + 20, y - 1, y, DARK);
        FB(f, o + 2, o + 18, o + 2, o + 18, y - 3, y, 0);
        FB(f, o + 2, o + 18, o + 2, o + 18, y - 3, y - 2, LINEC);
        FB(f, o + 5, o + 15, o + 9, o + 11, y - 2, y - 1, DARK);    // logs
        FB(f, o + 8, o + 12, o + 8, o + 12, y - 2, y - 1, PAINT);
        int c = o + 10;
        FB(f, c - 1, c + 1, c - 1, c + 1, y + 20, yTop, DARK);    // hanging pole
        FB(f, c - 4, c + 4, c - 1, c + 1, y + 20, y + 23, POST);  // fish-shaped lever
        FB(f, c + 4, c + 6, c - 1, c + 1, y + 21, y + 24, POST);
        FB(f, c - 1, c + 1, c - 1, c + 1, y + 12, y + 20, ENDC);  // hook
        FB(f, c - 4, c + 4, c - 4, c + 4, y + 6, y + 12, ENDC);   // kettle
        FB(f, c + 4, c + 6, c - 1, c + 1, y + 8, y + 10, ENDC);
        FB(f, c - 2, c + 2, c - 2, c + 2, y + 12, y + 13, DARK);
        Cushion(f, c - 4, 0, y, cu);
        Cushion(f, c - 4, o + 20, y, cu);
        Cushion(f, 0, c - 4, y, cu);
        Cushion(f, o + 20, c - 4, y, cu);
    }

    // Altar platform with a gilded shrine, candles, incense and green offerings.
    private void Altar(Fr f, int w, int y, int yn)
    {
        int H = yn - y;
        int ph = Math.Max(6, Math.Min(10, H / 5));
        FB(f, 0, w, 0, 16, y, y + ph, LACQ);
        FB(f, 0, w, 0, 16, y + ph - 1, y + ph, GOLDC);
        FB(f, w / 2 - 8, w / 2 + 8, 16, 20, y, y + 3, LACQ);   // step
        int c = w / 2, ys = y + ph;
        int sh = Math.Max(10, Math.Min(18, H - ph - 8));
        FB(f, c - 7, c + 7, 2, 11, ys, ys + sh, GOLDC);
        FB(f, c, c + 1, 10, 11, ys + 2, ys + sh - 2, DARK);
        FB(f, c - 9, c + 9, 1, 13, ys + sh, ys + sh + 3, DARK);
        FB(f, c - 1, c + 1, 6, 8, ys + sh + 3, ys + sh + 6, GOLDC);
        foreach (int cu in new[] { c - 11, c + 9 })
        {
            FB(f, cu, cu + 3, 11, 14, ys, ys + 1, GOLDC);
            FB(f, cu + 1, cu + 2, 12, 13, ys + 1, ys + 5, LANT);
        }
        FB(f, c - 2, c + 2, 12, 15, ys, ys + 2, ENDC);   // incense burner
        foreach (int gu in new[] { 2, w - 5 })
        {
            FB(f, gu, gu + 3, 4, 7, ys, ys + 4, CERAMIC);
            FB(f, gu, gu + 3, 4, 7, ys + 4, ys + 8, GREENC);
        }
    }

    private void CushionRows(Fr f, int w, int d, int y, byte cu)
    {
        for (int v = 0; v + 8 <= d; v += 13)
            for (int u = 0; u + 8 <= w; u += 12) Cushion(f, u, v, y, cu);
    }

    private void HangLantern(int x, int z, int yTop)
    {
        Put(x, x + 1, yTop - 6, yTop, z, z + 1, DARK);
        Put(x - 2, x + 3, yTop - 7, yTop - 6, z - 2, z + 3, DARK);
        Put(x - 2, x + 3, yTop - 15, yTop - 7, z - 2, z + 3, LANT);
        Put(x - 2, x + 3, yTop - 16, yTop - 15, z - 2, z + 3, DARK);
    }

    // Shop shelving stocked with bolts of cloth and boxes.
    private void GoodsShelf(Fr f, int w, int y, int h)
    {
        if (h < 14) h = 14;
        byte[] cols = { INDIGO, CLOTH, GREENC, PAPER, GOLDC, LACQ };
        FB(f, 0, 1, 0, 6, y, y + h, DARK); FB(f, w - 1, w, 0, 6, y, y + h, DARK);
        for (int ys = y; ys < y + h - 1; ys += 7)
        {
            FB(f, 0, w, 0, 6, ys, ys + 1, DARK);
            for (int u = 1; u + 3 < w; u += 4)
                if (ys + 5 < y + h) FB(f, u, u + 3, 1, 6, ys + 1, ys + 4, cols[rnd.Next(cols.Length)]);
        }
        FB(f, 0, w, 0, 6, y + h - 1, y + h, DARK);
    }

    private void Counter(Fr f, int w, int y, byte cu)
    {
        FB(f, 0, w, 8, 16, y, y + 12, DARK);
        FB(f, 0, w, 7, 17, y + 12, y + 13, POST);
        FB(f, 3, 10, 10, 13, y + 13, y + 14, DARK);   // abacus
        for (int u = 4; u < 10; u += 2) FB(f, u, u + 1, 11, 12, y + 14, y + 15, PAPER);
        FB(f, w - 10, w - 3, 10, 14, y + 13, y + 16, INDIGO);   // folded cloth
        Cushion(f, w / 2 - 4, 0, y, cu);
    }

    // ---------- tiles ----------

    private static int Mod(int a, int m) => ((a % m) + m) % m;

    // Height of the tile relief at a position across the tile rows.
    private int Relief(int along)
    {
        if (tiles == HONGAWARA) { int c = Mod(along, 5); return c == 0 ? 0 : (c == 1 || c == 4) ? 2 : 3; }
        if (tiles == RIBBED) return Mod(along, 8) < 2 ? 2 : 0;
        return 0;
    }

    private bool TubeCentre(int along) => tiles == HONGAWARA && (Mod(along, 5) == 2 || Mod(along, 5) == 3);

    // Tile surface on one column: base shell, relief, and at the eave the round end disc.
    private void TileColumn(Blk b, int x, int z, int top, int thick, int along, bool eave, double down = -1)
    {
        Column(b, x, z, top - thick, top, TILE);
        if (tiles == SHINGLE || tiles == THATCH)
        {
            // courses across the slope instead of tile rows down it
            int per = tiles == SHINGLE ? 6 : 8;
            if (down >= 0 && Mod((int)down, per) == 0) Column(b, x, z, top, top + 1, RIB);
            if (eave) Column(b, x, z, top - thick, top - thick + 2, RIB);
            return;
        }
        int rh = Relief(along);
        if (rh > 0) Column(b, x, z, top, top + rh, RIB);
        if (eave && tiles == HONGAWARA && rh > 0)
        {
            Column(b, x, z, top - 3, top, RIB);                         // disc face below the tube
            if (TubeCentre(along)) Column(b, x, z, top - 2, top, ENDC);  // dark centre of the disc
        }
    }

    // ---------- plinth, floors, veranda, steps ----------

    private void Plinth(Blk b, bool isMain)
    {
        int m = P / 2 + 2;
        int ring = m + P / 2 + 2;
        int px0 = b.x0 - m, px1 = b.x1 + m, pz0 = b.z0 - m, pz1 = b.z1 + m;
        Put(px0, px1, 0, fh, pz0, pz0 + ring, STONE);
        Put(px0, px1, 0, fh, pz1 - ring, pz1, STONE);
        Put(px0, px0 + ring, 0, fh, pz0, pz1, STONE);
        Put(px1 - ring, px1, 0, fh, pz0, pz1, STONE);
        Put(b.x0, b.x1, fh - 3, fh, b.z0, b.z1, FLOOR);

        for (int f = 1; f < b.floors; f++)
        {
            int y = fh + f * FH;
            Put(b.x0, b.x1, y - beamH, y, b.z0, b.z1, FLOOR);
        }

        int edge = m;
        if (veranda > 0)
        {
            int vx0 = px0 - veranda, vx1 = px1 + veranda, vz0 = pz0 - veranda, vz1 = pz1 + veranda;
            Put(vx0, vx1, fh - 3, fh, vz0, pz0, FLOOR);
            Put(vx0, vx1, fh - 3, fh, pz1, vz1, FLOOR);
            Put(vx0, px0, fh - 3, fh, pz0, pz1, FLOOR);
            Put(px1, vx1, fh - 3, fh, pz0, pz1, FLOOR);
            for (int x = vx0; x <= vx1 - 4; x += B) { Put(x, x + 4, 0, fh - 3, vz0, vz0 + 4, POST); Put(x, x + 4, 0, fh - 3, vz1 - 4, vz1, POST); }
            for (int z = vz0; z <= vz1 - 4; z += B) { Put(vx0, vx0 + 4, 0, fh - 3, z, z + 4, POST); Put(vx1 - 4, vx1, 0, fh - 3, z, z + 4, POST); }
            Put(vx1 - 4, vx1, 0, fh - 3, vz0, vz0 + 4, POST);
            Put(vx1 - 4, vx1, 0, fh - 3, vz1 - 4, vz1, POST);
            edge += veranda;
        }

        if (!isMain) return;
        int n = (b.x1 - b.x0) / B;
        int sx0 = b.x0 + (n / 2) * B + P / 2 + 1, sx1 = sx0 + B - P - 2;
        int rise = 4, run = 5;
        int zEdge = b.z0 - edge;
        for (int k = 1; k * rise < fh; k++)
            Put(sx0, sx1, 0, fh - k * rise, zEdge - k * run, zEdge - (k - 1) * run, STONE);
    }

    // ---------- frame and walls ----------

    private void Walls(Blk b, bool isMain)
    {
        for (int side = 0; side < 4; side++)
        {
            bool alongX = side >= 2;
            int line = side == 0 ? b.x0 : side == 1 ? b.x1 : side == 2 ? b.z0 : b.z1;
            int a0 = alongX ? b.x0 : b.z0, a1 = alongX ? b.x1 : b.z1;
            int n = (a1 - a0) / B;
            int outward = (side == 0 || side == 2) ? -1 : 1;
            int half = Math.Max(P / 2, wallHalf);

            for (int f = 0; f < b.floors; f++)
            {
                int yb = fh + f * FH;
                int yBeam = yb + FH - beamH;
                int yn = yb + (int)((FH - beamH) * 0.72);
                for (int k = 0; k < n; k++)
                {
                    int s0 = a0 + k * B, s1 = s0 + B;
                    bool open = OpenAt(b, side, k, f);

                    Wall(alongX, line, s0 - half, s1 + half, yBeam, yBeam + beamH, -half, half, frame);
                    if (open)   // where blocks meet the rooms run through
                    {
                        wallBays.Add(new WallBay { b = b, f = f, side = side, s0 = s0, s1 = s1, type = -1 });
                        continue;
                    }
                    int i0 = s0 + P / 2, i1 = s1 - P / 2;
                    if (style == KURA || style == LOG) { i0 = s0; i1 = s1; }
                    if (style == LOG) LogCourses(alongX, line, i0, i1, yn, yBeam);
                    else
                    {
                        int band = style == KURA ? wallHalf + 2 : 3;
                        Wall(alongX, line, s0 - half, s1 + half, yn, yn + 2, -band, band, nageshiC);
                        Wall(alongX, line, i0, i1, yn + 2, yBeam, -wallHalf, wallHalf, accent ? ACCENT : PLASTER);
                        if (style == MONASTERY)
                            for (int y = yn + 5; y < yBeam; y += 4) Wall(alongX, line, i0, i1, y, y + 1, -wallHalf, wallHalf, LINEC);
                    }

                    bool front = isMain && side == 2;
                    bool door = front && f == 0 && k == n / 2;
                    bool balconyFloor = balcony && front && b.floors >= 2 && f == b.floors - 1;
                    bool win = WinAt(k, n);
                    bool win2 = WinAtRate(k, n, Math.Min(1, winRate * 2));          // ground floors are more open
                    int type;
                    if (door) type = DOOR;
                    else switch (style)
                    {
                        case KURA:      type = win && (f > 0 || b.floors == 1) ? KURAWIN : KURAWALL; break;
                        case MACHIYA:   type = f == 0 ? (win2 ? KOSHI : BOARDS) : win ? MUSHIKO : PLAIN; break;
                        case MONASTERY: type = win ? MWINDOW : CLAP; break;
                        case FARM:      type = f == 0 ? (win2 ? (k % 2 == 0 ? SHOJI : FARMWIN) : WAINSCOT) : win ? FARMWIN : WAINSCOT; break;
                        case PAINTED:   type = WinAtRate(k, n, Math.Max(0, winRate * 2 - 1)) ? WINDOW : MURAL; break;
                        case LOG:       type = win ? LOGWIN : LOGWALL; break;
                        default:
                            if (f == 0) type = (n > 2 && (k == 0 || k == n - 1)) || !win2 ? PLAIN : (k % 2 == 1) ? SHOJI : WINDOW;
                            else type = win ? UPWINDOW : BOARDS;
                            break;
                    }
                    if (balconyFloor && style != KURA && style != LOG) type = SHOJI;   // sliding doors onto the balcony
                    int mx = alongX ? (s0 + s1) / 2 : line + (half + 1) * outward, mz = alongX ? line + (half + 1) * outward : (s0 + s1) / 2;
                    if (f == 0 && InCorridor(mx, mz, 0)) type = DOOR;                  // doorway onto the covered passage
                    wallBays.Add(new WallBay { b = b, f = f, side = side, s0 = s0, s1 = s1, type = type });
                    curFloor = f;
                    curOut = outward;
                    curSeed = ((side * 131 + k) * 31 + f) * 17 + b.x0 * 7 + b.z0;
                    Infill(alongX, line, i0, i1, yb, yn, type);
                }
            }

            for (int k = 0; k <= n; k++)
            {
                int a = a0 + k * B;
                int px = alongX ? a : line, pz = alongX ? line : a;
                bool inside = false;
                foreach (var o in blocks)
                    if (o != b && px > o.x0 && px < o.x1 && pz > o.z0 && pz < o.z1) inside = true;
                if (inside) continue;
                int h2 = Math.Max(P / 2, wallHalf);
                if (style == LOG)
                {
                    // log walls: no posts, the logs cross at the corners and stick out
                    if (k != 0 && k != n) continue;
                    for (int y = fh; y < b.yBase; y += 8)
                    {
                        bool ax = Mod(y / 8, 2) == 0;
                        int e = 6;
                        Put(px - h2 - (ax ? e : 0), px + h2 + (ax ? e : 0), y, y + 7, pz - h2 - (ax ? 0 : e), pz + h2 + (ax ? 0 : e), LOGC);
                        Put(px - h2, px + h2, y + 7, y + 8, pz - h2, pz + h2, LOGD);
                    }
                    continue;
                }
                Put(px - h2, px + h2, 0, b.yBase, pz - h2, pz + h2, frame);
            }
        }
    }

    private void Infill(bool alongX, int line, int i0, int i1, int yb, int yn, int type)
    {
        int w = i1 - i0;
        int wh = wallHalf;
        switch (type)
        {
            case CLAP:
                // board siding: white with a fine line every 4 voxels, a board at the foot
                Wall(alongX, line, i0, i1, yb, yn, -wh, wh, PLASTER);
                for (int y = yb + 3; y < yn; y += 4) Wall(alongX, line, i0, i1, y, y + 1, -wh, wh, LINEC);
                Wall(alongX, line, i0, i1, yb, yb + 2, -wh - 1, wh + 1, POST);
                break;
            case MWINDOW:
            {
                Infill(alongX, line, i0, i1, yb, yn, CLAP);
                int ww = w < 16 ? w - 2 : Math.Max(8, (int)(w * 0.5)) & ~1;
                int c0 = i0 + (w - ww) / 2, c1 = c0 + ww;
                int s = yb + (int)((yn - yb) * 0.3), top = yn - 3;
                if (top - s < 8) break;
                int mid = (s + top) / 2;
                for (int a = c0; a < c1; a++)
                    for (int y = s; y < top; y++)
                    {
                        bool bar = a < c0 + 1 || a >= c1 - 1 || y < s + 1 || y >= top - 1 || (a - c0) % 4 == 0 || y == mid;
                        if (bar) Wall(alongX, line, a, a + 1, y, y + 1, -2, 2, POST);
                        else Wall(alongX, line, a, a + 1, y, y + 1, -1, 1, GLASS);
                    }
                int o0 = curOut < 0 ? -wh - 3 : -wh, o1 = curOut < 0 ? wh : wh + 3;
                Wall(alongX, line, c0 - 2, c1 + 2, s - 2, s, o0, o1, POST);                 // sill board
                // fretwork panels on both sides of the window
                int fw = Math.Min(6, c0 - i0 - 3);
                if (fw >= 5)
                    foreach (int p0 in new[] { c0 - 2 - fw, c1 + 2 })
                        for (int a = p0; a < p0 + fw; a++)
                            for (int y = s; y < top; y++)
                                Wall(alongX, line, a, a + 1, y, y + 1, -wh, wh, Fret(a - p0, y - s) ? DARK : PAPER);
                break;
            }
            case WAINSCOT:
            case FARMWIN:
            {
                // dark board wainscot under plaster; the window is a paper lattice above it
                int wt = yb + (int)((yn - yb) * 0.4);
                Wall(alongX, line, i0, i1, yb, wt, -wh, wh, DARK);
                for (int a = i0 + 3; a < i1; a += 4) Wall(alongX, line, a, a + 1, yb, wt, -wh, wh, ENDC);
                Wall(alongX, line, i0, i1, wt, wt + 2, -wh - 1, wh + 1, DARK);
                Wall(alongX, line, i0, i1, wt + 2, yn, -wh, wh, PLASTER);
                if (type == FARMWIN)
                {
                    int c0 = i0 + Math.Max(2, w / 6), c1 = i1 - Math.Max(2, w / 6), y0 = wt + 5, y1 = yn - 4;
                    for (int a = c0; a < c1; a++)
                        for (int y = y0; y < y1; y++)
                        {
                            bool bar = a < c0 + 1 || a >= c1 - 1 || y < y0 + 1 || y >= y1 - 1 || (a - c0) % 4 == 0 || (y - y0) % 4 == 0;
                            Wall(alongX, line, a, a + 1, y, y + 1, bar ? -2 : -1, bar ? 2 : 1, bar ? DARK : PAPER);
                        }
                }
                break;
            }
            case MURAL:
                // painted plaster panel over a red foot band
                Wall(alongX, line, i0, i1, yb, yb + 3, -wh, wh, PAINT);
                Wall(alongX, line, i0, i1, yb + 3, yn, -wh, wh, PLASTER);
                Wall(alongX, line, i0, i1, yb + 3, yb + 4, -wh - 1, wh + 1, STONE);
                Paint(alongX, line, i0 + 2, i1 - 2, yb + 6, yn - 2, curSeed);
                break;
            case LOGWALL:
            case LOGWIN:
            {
                LogCourses(alongX, line, i0, i1, yb, yn);
                if (type == LOGWIN && w >= 14)
                {
                    // small window with a square lattice of thin sticks
                    int ww = Math.Min(16, w - 8), c0 = i0 + (w - ww) / 2, c1 = c0 + ww;
                    int y1 = yn - 4, y0 = Math.Max(yb + 4, y1 - 12);
                    Wall(alongX, line, c0 - 2, c1 + 2, y0 - 2, y1 + 2, -wh, wh, LOGD);
                    for (int a = c0; a < c1; a++)
                        for (int y = y0; y < y1; y++)
                        {
                            bool stick = Mod(a - c0, 3) == 0 || Mod(y - y0, 3) == 0;
                            Wall(alongX, line, a, a + 1, y, y + 1, -wh, wh, 0);
                            if (stick) Wall(alongX, line, a, a + 1, y, y + 1, -1, 1, LOGD);
                        }
                }
                break;
            }
            case PLAIN:
                Wall(alongX, line, i0, i1, yb, yn, -wh, wh, PLASTER);
                Wall(alongX, line, i0, i1, yb, yb + 2, -wh - 1, wh + 1, DARK);
                break;
            case BOARDS:
                Wall(alongX, line, i0, i1, yb, yn, -wh, wh, DARK);
                break;
            case DOOR:
                Wall(alongX, line, i0, i1, yb, yb + 1, -wh - 1, wh + 1, DARK);
                if (style == KURA)   // heavy plastered door frame
                {
                    Wall(alongX, line, i0, i0 + 3, yb, yn, -wh - 2, wh + 2, PLASTER);
                    Wall(alongX, line, i1 - 3, i1, yb, yn, -wh - 2, wh + 2, PLASTER);
                }
                break;
            case SHOJI:
            {
                Wall(alongX, line, i0, i1, yb, yb + 4, -2, 2, DARK);
                int mid = i0 + w / 2;
                for (int a = i0; a < i1; a++)
                    for (int y = yb + 4; y < yn; y++)
                    {
                        bool bar = a < i0 + 2 || a >= i1 - 2 || a == mid || a == mid - 1
                                || (a - i0) % 6 == 0 || (y - yb - 4) % 8 == 0 || y >= yn - 2;
                        Wall(alongX, line, a, a + 1, y, y + 1, bar ? -2 : -1, bar ? 2 : 1, bar ? DARK : PAPER);
                    }
                break;
            }
            case WINDOW:
            case UPWINDOW:
            {
                bool up = type == UPWINDOW;
                byte fr = up ? POST : DARK;
                int sill = yb + (int)((yn - yb) * (up ? 0.25 : 0.4));
                Wall(alongX, line, i0, i1, yb, sill, -2, 2, up ? DARK : PLASTER);
                for (int a = i0; a < i1; a++)
                    for (int y = sill; y < yn; y++)
                    {
                        bool bar = a < i0 + 2 || a >= i1 - 2 || y < sill + 2 || y >= yn - 2
                                || (a - i0 - 2) % 5 == 4 || (y - sill - 2) % 7 == 6;
                        if (bar) Wall(alongX, line, a, a + 1, y, y + 1, -2, 2, fr);
                        else     Wall(alongX, line, a, a + 1, y, y + 1, -1, 1, GLASS);
                    }
                break;
            }
            case KOSHI:
            {
                // dense vertical slats in front, paper screens behind
                Wall(alongX, line, i0, i1, yb, yb + 3, -2, 2, DARK);
                Wall(alongX, line, i0, i1, yb + 3, yn, 0, 1, PAPER);
                for (int a = i0; a < i1; a++)
                    if ((a - i0) % 3 != 2) Wall(alongX, line, a, a + 1, yb + 3, yn, -2, 0, DARK);
                Wall(alongX, line, i0, i1, yn - 3, yn, -2, 2, DARK);
                break;
            }
            case MUSHIKO:
            {
                // plaster wall with a slot window of thick plaster bars
                int s0 = yb + (int)((yn - yb) * 0.3), s1 = yn - 4;
                Wall(alongX, line, i0, i1, yb, s0, -wh, wh, PLASTER);
                Wall(alongX, line, i0, i1, s1, yn, -wh, wh, PLASTER);
                for (int a = i0; a < i1; a++)
                {
                    bool bar = a < i0 + 3 || a >= i1 - 3 || (a - i0) % 4 < 2;
                    if (bar) Wall(alongX, line, a, a + 1, s0, s1, -wh, wh, PLASTER);
                    else     Wall(alongX, line, a, a + 1, s0, s1, 1, wh, DARK);
                }
                break;
            }
            case KURAWALL:
            case KURAWIN:
            {
                // namako base on the ground floor: dark tiles with a white diagonal grid, plaster above
                int baseTop = curFloor == 0 ? yb + (int)((yn - yb) * 0.4) : yb;
                for (int a = i0; a < i1; a++)
                    for (int y = yb; y < baseTop; y++)
                    {
                        bool grid = Mod(a + y, 6) == 0 || Mod(a - y, 6) == 0;
                        Wall(alongX, line, a, a + 1, y, y + 1, -wh, wh, grid ? PLASTER : NAMAKO);
                    }
                if (curFloor == 0) Wall(alongX, line, i0, i1, baseTop, baseTop + 2, -wh - 1, wh + 1, PLASTER);   // white moulding
                Wall(alongX, line, i0, i1, baseTop + 2, yn, -wh, wh, PLASTER);
                if (type == KURAWIN)
                {
                    int ww = Math.Min(12, w - 8), wy1 = yn - 4, wy0 = wy1 - Math.Min(14, (yn - baseTop) - 8);
                    int c0 = i0 + (w - ww) / 2, c1 = c0 + ww;
                    Wall(alongX, line, c0 - 2, c1 + 2, wy0 - 2, wy1 + 2, -wh - 2, wh + 2, PLASTER);  // thick frame
                    for (int a = c0; a < c1; a++)
                        Wall(alongX, line, a, a + 1, wy0, wy1, -wh - 2, wh + 2, Mod(a - c0, 3) == 1 ? DARK : (byte)0);
                    // little tile hood over the window, on the outside only
                    int h0 = curOut < 0 ? -wh - 6 : -wh, h1 = curOut < 0 ? wh : wh + 6;
                    Wall(alongX, line, c0 - 4, c1 + 4, wy1 + 2, wy1 + 4, h0, h1, TILE);
                    for (int a = c0 - 4; a < c1 + 4; a++)
                        if (Relief(a) > 0) Wall(alongX, line, a, a + 1, wy1 + 4, wy1 + 5, h0, h1, RIB);
                }
                break;
            }
        }
    }

    // Box in a wall plane: [a0, a1) along the wall, [o0, o1) across it relative to the line.
    // Colour 0 carves the box out (used for window openings).
    private void Wall(bool alongX, int line, int a0, int a1, int y0, int y1, int o0, int o1, byte c)
    {
        if (alongX) Put(a0, a1, y0, y1, line + o0, line + o1, c);
        else        Put(line + o0, line + o1, y0, y1, a0, a1, c);
    }

    // ---------- pent roofs, balcony, porch ----------

    // Narrow lean-to tile roofs (hisashi) at every floor boundary.
    private void PentRoofs(Blk b, bool isMain)
    {
        if (pent == 0 || b.floors < 2) return;
        int half = Math.Max(P / 2, wallHalf);
        int Dp = Math.Max(12, O * 2 / 3);
        int wx0 = b.x0 - half, wx1 = b.x1 + half, wz0 = b.z0 - half, wz1 = b.z1 + half;
        for (int f = 1; f < b.floors; f++)
        {
            bool skipFront = balcony && isMain && f == b.floors - 1;
            int yTop = fh + f * FH + 4;
            for (int x = wx0 - Dp; x < wx1 + Dp; x++)
                for (int z = wz0 - Dp; z < wz1 + Dp; z++)
                {
                    double px = x + 0.5, pz = z + 0.5;
                    double ox = Math.Max(0, Math.Max(wx0 - px, px - wx1));
                    double oz = Math.Max(0, Math.Max(wz0 - pz, pz - wz1));
                    double o;
                    bool rowsAlongX;
                    if (pent == 1)
                    {
                        if (!(z < wz0) || ox > 4) continue;     // front only, a little past the corners
                        o = oz; rowsAlongX = true;
                        if (skipFront) continue;
                    }
                    else
                    {
                        o = Math.Max(ox, oz);
                        rowsAlongX = oz >= ox;
                        if (skipFront && z < wz0 && oz >= ox) continue;
                    }
                    if (o <= 0 || o > Dp) continue;
                    bool hidden = false;
                    foreach (var other in blocks)
                        if (other != b && x >= other.x0 - half && x < other.x1 + half && z >= other.z0 - half && z < other.z1 + half) hidden = true;
                    if (hidden) continue;

                    int top = yTop - (int)Math.Round(o * 0.5);
                    int along = rowsAlongX ? x : z;
                    TileColumn(null, x, z, top, 3, along, o > Dp - 1);
                    if (Mod(along, 4) < 2) Put(x, x + 1, top - 5, top - 3, z, z + 1, DARK);   // rafters
                }
        }
    }

    // Upper-floor balcony on the front with a railing.
    private void Balcony(Blk b)
    {
        if (b.floors < 2) return;
        int half = Math.Max(P / 2, wallHalf);
        int Db = 16;
        int y = fh + (b.floors - 1) * FH;
        int zf = b.z0 - half - Db, zw = b.z0 - half;
        int x0 = b.x0 - half, x1 = b.x1 + half;
        Put(x0, x1, y - 3, y, zf, zw, FLOOR);
        int n = (b.x1 - b.x0) / B;
        for (int k = 0; k <= n; k++)
        {
            int px = b.x0 + k * B;
            Put(px - 1, px + 1, y - 9, y - 3, zf, zw, frame);                  // cantilever brackets
            Put(px - 2, px + 2, y, y + 14, zf, zf + 4, frame);                 // railing posts
        }
        Put(x0, x1, y + 12, y + 14, zf, zf + 3, DARK);                         // handrail
        Put(x0, x1, y + 2, y + 3, zf, zf + 2, DARK);
        for (int x = x0; x < x1; x += 3) Put(x, x + 1, y, y + 12, zf + 1, zf + 2, DARK);
        foreach (int sx in new[] { x0, x1 - 2 })                                // side railings
        {
            Put(sx, sx + 2, y + 12, y + 14, zf, zw, DARK);
            for (int z = zf; z < zw; z += 3) Put(sx, sx + 1, y, y + 12, z, z + 1, DARK);
        }
    }

    // Small gable canopy on two posts over the entrance.
    private void Porch(Blk b)
    {
        int half = Math.Max(P / 2, wallHalf);
        int n = (b.x1 - b.x0) / B;
        double cx = b.x0 + (n / 2) * B + B / 2.0;
        int hw = B / 2 + 6;
        int depth = 24 + veranda;
        int zw = b.z0 - half, zf = zw - depth;
        int yE = fh + (int)((FH - beamH) * 0.8);
        for (int x = (int)Math.Floor(cx - hw - 2); x < cx + hw + 2; x++)
            for (int z = zf - 2; z < zw; z++)
            {
                double dx = Math.Abs(x + 0.5 - cx);
                if (dx > hw + 2) continue;
                int top = yE + (int)Math.Round((hw + 2 - dx) * 0.6);
                TileColumn(null, x, z, top, 3, z, dx > hw + 1);
                if (dx < 2) Put(x, x + 1, top + 2, top + 5, z, z + 1, RIB);        // ridge
            }
        // posts, beam and a board gable at the front
        int pxl = (int)(cx - hw + 2), pxr = (int)(cx + hw - 6);
        Put(pxl, pxl + 4, 0, yE, zf, zf + 4, frame);
        Put(pxr, pxr + 4, 0, yE, zf, zf + 4, frame);
        Put(pxl, pxr + 4, yE - 4, yE, zf, zf + 4, frame);
        for (int x = pxl; x < pxr + 4; x++)
        {
            double dx = Math.Abs(x + 0.5 - cx);
            int top = yE + (int)Math.Round((hw + 2 - dx) * 0.6) - 3;
            if (top > yE) Put(x, x + 1, yE, top, zf, zf + 2, faceC);
        }
    }

    // ---------- roof ----------

    private void PrepareRoof(Blk b)
    {
        int w = b.x1 - b.x0, d = b.z1 - b.z0;
        bool attX = b.attached[0] || b.attached[1], attZ = b.attached[2] || b.attached[3];
        b.ridgeX = attX ? true : attZ ? false : w >= d;

        // an attached end runs into the neighbour block on that side, as far as its middle
        int midX = (b.x0 + b.x1) / 2, midZ = (b.z0 + b.z1) / 2;
        Blk nxm = NeighbourAt(b, b.x0 - 1, midZ), nxp = NeighbourAt(b, b.x1, midZ);
        Blk nzm = NeighbourAt(b, midX, b.z0 - 1), nzp = NeighbourAt(b, midX, b.z1);
        b.ex0 = b.x0 - (b.attached[0] && nxm != null ? (nxm.x1 - nxm.x0) / 2 : O);
        b.ex1 = b.x1 + (b.attached[1] && nxp != null ? (nxp.x1 - nxp.x0) / 2 : O);
        b.ez0 = b.z0 - (b.attached[2] && nzm != null ? (nzm.z1 - nzm.z0) / 2 : O);
        b.ez1 = b.z1 + (b.attached[3] && nzp != null ? (nzp.z1 - nzp.z0) / 2 : O);

        int nx = b.ex1 - b.ex0, nz = b.ez1 - b.ez0;
        b.top = new int[nx, nz]; b.du = new double[nx, nz]; b.dv = new double[nx, nz]; b.hipFace = new bool[nx, nz];
        b.D = (b.ridgeX ? (b.z1 - b.z0 + 2 * O) : (b.x1 - b.x0 + 2 * O)) / 2.0;
        b.H = pitch * b.D;
        double dG = b.D * 0.5;
        double Rc = Math.Max(6, O * 1.5);

        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                double px = b.ex0 + i + 0.5, pz = b.ez0 + j + 0.5;
                double dxm = b.attached[0] ? double.PositiveInfinity : px - b.ex0;
                double dxp = b.attached[1] ? double.PositiveInfinity : b.ex1 - px;
                double dzm = b.attached[2] ? double.PositiveInfinity : pz - b.ez0;
                double dzp = b.attached[3] ? double.PositiveInfinity : b.ez1 - pz;
                double dX = Math.Min(dxm, dxp), dZ = Math.Min(dzm, dzp);
                double du = b.ridgeX ? dX : dZ, dv = b.ridgeX ? dZ : dX;

                double hv = Prof(b, dv), hu = double.IsInfinity(du) ? double.PositiveInfinity : Prof(b, du);
                double h; bool hip = false;
                if (roofType == YOSEMUNE && hu < hv) { h = hu; hip = true; }
                else if (roofType == IRIMOYA && du < dG && hu < hv) { h = hu; hip = true; }
                else h = hv;

                double lift = 0;
                if (!double.IsInfinity(du))
                {
                    double a = Math.Max(0, 1 - du / Rc), c = Math.Max(0, 1 - dv / Rc);
                    lift = upturn * a * a * c * c;
                }
                b.top[i, j] = b.yBase + (int)Math.Round(h + lift);
                b.du[i, j] = du; b.dv[i, j] = dv; b.hipFace[i, j] = hip;
            }
    }

    private Blk NeighbourAt(Blk self, int x, int z)
    {
        foreach (var o in blocks)
            if (o != self && x >= o.x0 && x < o.x1 && z >= o.z0 && z < o.z1) return o;
        return null;
    }

    private double Prof(Blk b, double d)
    {
        double t = Math.Max(0, Math.Min(1, d / b.D));
        return b.H * ((1 - curve) * t + curve * t * t);
    }

    private int TopAt(Blk b, int x, int z)
    {
        int i = x - b.ex0, j = z - b.ez0;
        if (i < 0 || j < 0 || i >= b.top.GetLength(0) || j >= b.top.GetLength(1)) return int.MinValue;
        return b.top[i, j];
    }

    private bool Clipped(Blk self, int x, int y, int z)
    {
        if (self == null) return false;
        int selfTop = TopAt(self, x, z);
        int si = blocks.IndexOf(self);
        for (int oi = 0; oi < blocks.Count; oi++)
        {
            var o = blocks[oi];
            if (o == self) continue;
            int t = TopAt(o, x, z);
            if (t == int.MinValue) continue;
            bool otherWins = t > selfTop || (t == selfTop && oi < si);
            if (!otherWins) continue;
            bool inWalls = x >= o.x0 - P / 2 && x < o.x1 + P / 2 && z >= o.z0 - P / 2 && z < o.z1 + P / 2;
            if (inWalls && y < t) return true;
            if (y >= o.yBase && y < t - 1) return true;
        }
        return false;
    }

    private void Roof(int bi)
    {
        var b = blocks[bi];
        int nx = b.top.GetLength(0), nz = b.top.GetLength(1);
        double dG = b.D * 0.5;
        int half = Math.Max(P / 2, wallHalf);
        double vMid = b.ridgeX ? (b.z0 + b.z1) / 2.0 : (b.x0 + b.x1) / 2.0;
        int ridgeTop = b.yBase + (int)Math.Round(b.H);
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                int x = b.ex0 + i, z = b.ez0 + j;
                int top = b.top[i, j], bot = top - th;
                double du = b.du[i, j], dv = b.dv[i, j];
                bool hip = b.hipFace[i, j];

                int along = hip ? (b.ridgeX ? z : x) : (b.ridgeX ? x : z);
                bool eave = (hip ? du : dv) < 1.0;
                TileColumn(b, x, z, top, th, along, eave, hip ? du : dv);

                // stacked ridge (noshi): wide body, narrower cap, a round tile on top
                double e = b.D - dv;
                if (!hip && e < 4)
                {
                    int hgt = e < 2 ? ridgeH : e < 3 ? ridgeH - 2 : Math.Max(1, ridgeH - 5);
                    if (darkRidge) Column(b, x, z, top, top + hgt, RIDGEC);
                    else
                    {
                        Column(b, x, z, top, top + hgt, e < 2 ? TILE : RIB);
                        if (e < 2) Column(b, x, z, top + hgt - 2, top + hgt, RIB);
                    }
                }
                if (hip && Math.Abs(du - dv) < 2) Column(b, x, z, top, top + Math.Max(3, ridgeH / 2), darkRidge ? RIDGEC : RIB);
                if (darkRidge && (hip ? du : dv) < 2) Column(b, x, z, top - 3, top + 1, RIDGEC);   // dark edge along the eaves

                bool inWallsOuter = x >= b.x0 - half && x < b.x1 + half && z >= b.z0 - half && z < b.z1 + half;
                bool inWallsInner = x >= b.x0 + half && x < b.x1 - half && z >= b.z0 + half && z < b.z1 - half;

                if (style == KURA)
                {
                    // plaster swelling up from the wall into the eave
                    double ox = Math.Max(0, Math.Max(b.x0 - half - (x + 0.5), (x + 0.5) - (b.x1 + half)));
                    double oz = Math.Max(0, Math.Max(b.z0 - half - (z + 0.5), (z + 0.5) - (b.z1 + half)));
                    double o = Math.Max(ox, oz);
                    if (!inWallsOuter && o < 6) Column(b, x, z, b.yBase - (int)((6 - o) * 3) - 2, bot, PLASTER);
                }
                else if (!inWallsOuter && Mod(along, 4) < 2) Column(b, x, z, bot - 3, bot, DARK);   // rafter tails

                // gable boards above the walls (and the whole gable end for kirizuma)
                if (inWallsOuter && !inWallsInner)
                {
                    bool endWall = b.ridgeX ? (x < b.x0 + half || x >= b.x1 - half) : (z < b.z0 + half || z >= b.z1 - half);
                    if (roofType == KIRIZUMA && endWall && roundWindow)
                        GableFill(b, x, z, b.yBase, bot, b.ridgeX ? z : x, vMid, b.yBase + (ridgeTop - b.yBase) * 0.4, Math.Min(9, b.H * 0.25));
                    else Column(b, x, z, b.yBase, bot, faceC);
                }

                bool atJoin = (b.attached[0] && x < b.ex0 + 2) || (b.attached[1] && x >= b.ex1 - 2)
                           || (b.attached[2] && z < b.ez0 + 2) || (b.attached[3] && z >= b.ez1 - 2);
                if (atJoin) Column(b, x, z, b.yBase, bot, faceC);

                // irimoya: the vertical gable triangle set back from the roof end
                if (roofType == IRIMOYA && !double.IsInfinity(du) && du >= dG && du < dG + 2 && inWallsOuter)
                {
                    int y0 = b.yBase + (int)Math.Round(Prof(b, dG));
                    if (roundWindow) GableFill(b, x, z, y0, bot, b.ridgeX ? z : x, vMid, y0 + (ridgeTop - y0) * 0.4, Math.Min(9, (ridgeTop - y0) * 0.3));
                    else Column(b, x, z, y0, bot, faceC);
                }

                // ridge-end ornaments (onigawara) on top of the stacked ridge
                if (ornaments && roofType != YOSEMUNE && !double.IsInfinity(du) && e < 4)
                {
                    double end = roofType == IRIMOYA ? dG : 0;
                    int oh = Math.Max(6, (int)(b.H / 5));
                    if (darkRidge && e < 3 && hornL > 0)
                    {
                        // ridge end curling up and outward like a horn, from the level of the ridge
                        int baseY = ridgeTop + ridgeH;
                        if (du >= end && du < end + 2) Column(b, x, z, top, baseY + hornL / 3, RIDGEC);
                        else if (du < end && du >= end - hornL)
                        {
                            double d = (end - du) / hornL;
                            int yc = baseY + (int)Math.Round(hornL * (0.3 * d + 1.0 * d * d));
                            Column(b, x, z, Math.Max(yc - 3, top), yc, RIDGEC);
                        }
                    }
                    else if (!darkRidge)
                    {
                        if (du >= end && du < end + 3) Column(b, x, z, top, top + ridgeH + oh, RIB);
                        else if (du >= end + 3 && du < end + 5) Column(b, x, z, top + ridgeH + oh - 3, top + ridgeH + oh, RIB);
                    }
                }
            }
        if (darkRidge) CornerHorns(b);
    }

    // Dark hip ends curling up past the eave corners.
    private void CornerHorns(Blk b)
    {
        int L = hornL;
        if (L <= 0) return;
        foreach (int sx in new[] { -1, 1 })
            foreach (int sz in new[] { -1, 1 })
            {
                if ((sx < 0 && b.attached[0]) || (sx > 0 && b.attached[1]) || (sz < 0 && b.attached[2]) || (sz > 0 && b.attached[3])) continue;
                int cx = sx < 0 ? b.ex0 + 1 : b.ex1 - 2, cz = sz < 0 ? b.ez0 + 1 : b.ez1 - 2;
                bool covered = false;
                foreach (var o in blocks)
                    if (o != b && cx >= o.ex0 && cx < o.ex1 && cz >= o.ez0 && cz < o.ez1) covered = true;
                if (covered) continue;
                int t0 = TopAt(b, cx, cz);
                if (t0 == int.MinValue) continue;
                for (int k = 0; k < L; k++)
                {
                    double q = k / (double)L;
                    int off = (int)Math.Round(k * 0.45);
                    int y = t0 + (int)Math.Round(k * 0.6 + L * 1.1 * q * q);
                    int x = cx + sx * off, z = cz + sz * off;
                    Put(Math.Min(x, x + sx), Math.Max(x, x + sx) + 1, y, y + 2, Math.Min(z, z + sz), Math.Max(z, z + sz) + 1, RIDGEC);
                }
            }
    }

    // Gable face with a round lattice window.
    private void GableFill(Blk b, int x, int z, int y0, int y1, int a, double aC, double yC, double r)
    {
        for (int y = Math.Max(0, y0); y < y1; y++)
        {
            if (Clipped(b, x, y, z)) continue;
            double dd = Math.Sqrt((a + 0.5 - aC) * (a + 0.5 - aC) + (y + 0.5 - yC) * (y + 0.5 - yC));
            byte c;
            if (dd < r - 2) c = (Mod(a - (int)aC, 3) == 0 || Mod(y - (int)yC, 3) == 0) ? DARK : PAPER;
            else if (dd < r) c = DARK;
            else c = faceC;
            shape.FillBox(x, y, z, x + 1, y + 1, z + 1, c);
        }
    }

    private void Column(Blk b, int x, int z, int y0, int y1, byte c)
    {
        y0 = Math.Max(0, y0);
        int start = -1;
        for (int y = y0; y <= y1; y++)
        {
            bool solid = y < y1 && !Clipped(b, x, y, z);
            if (solid && start < 0) start = y;
            if (!solid && start >= 0) { shape.FillBox(x, start, z, x + 1, y, z + 1, c); start = -1; }
        }
    }

    // Bay k of an outer wall opens into another block on floor f.
    private bool OpenAt(Blk b, int side, int k, int f)
    {
        bool alongX = side >= 2;
        int line = side == 0 ? b.x0 : side == 1 ? b.x1 : side == 2 ? b.z0 : b.z1;
        int a0 = alongX ? b.x0 : b.z0;
        int outward = (side == 0 || side == 2) ? -1 : 1;
        int half = Math.Max(P / 2, wallHalf);
        int s0 = a0 + k * B, s1 = s0 + B;
        int mx = alongX ? (s0 + s1) / 2 : line + (half + 1) * outward;
        int mz = alongX ? line + (half + 1) * outward : (s0 + s1) / 2;
        foreach (var o in blocks)
            if (o != b && f < o.floors && mx >= o.x0 && mx < o.x1 && mz >= o.z0 && mz < o.z1) return true;
        return false;
    }

    // The doorway bay of the open stretch that contains bay k (the same bay seen from both blocks).
    private int OpenDoorFor(Blk b, int side, int k, int f)
    {
        int n = (side >= 2 ? b.x1 - b.x0 : b.z1 - b.z0) / B;
        int r0 = k, r1 = k;
        while (r0 > 0 && OpenAt(b, side, r0 - 1, f)) r0--;
        while (r1 < n - 1 && OpenAt(b, side, r1 + 1, f)) r1++;
        return r0 + (r1 - r0 + 1) / 2;
    }

    private void Put(int x0, int x1, int y0, int y1, int z0, int z1, byte c)
    {
        y0 = Math.Max(0, y0);
        if (x1 <= x0 || y1 <= y0 || z1 <= z0) return;
        shape.FillBox(x0, y0, z0, x1, y1, z1, c);
    }
}
