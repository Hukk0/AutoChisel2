// ============================================================================
// Fence — a fence of N sections between posts, with an optional gate in the
// same style: a wicket, double swing gates, both, or a sliding gate.
//
// Infill types: picket, privacy boards, board-on-board, horizontal slats, louver,
// ranch rails, palisade, wattle, corrugated sheet, chain link, 3D welded mesh,
// wrought iron with spears, brick wall, stone wall, concrete panels, gabion,
// lattice, Japanese bamboo screen, glass, art forging, palace railing, balustrade,
// brick with forged windows, laser-cut panels, brick piers with bowed forging,
// modern metal with a Greek key band, security chain link with razor wire,
// cast-iron floral grille (Summer Garden), hedge, sheet with forged decor,
// forged peacock fans, craftsman wood lattice.
// Posts: wood, log, metal pipe, masonry pier, concrete, round brick column,
// round tube, white classical pilaster; caps: flat, pyramid, ball, lantern,
// spike, urn, obelisk, gable roof, bud, roof with forged finial, dome.
// A masonry plinth can go under the infill. Above the gate: forged crest with a
// medallion, wooden pergola or a green arch.
//
// "Ends: start post only" makes a section that joins the next copy seamlessly.
//
// Coordinates: X = along the fence, Y = up, Z = across (the front faces -Z), the fence
// plane is around z = 0.
// ============================================================================

using System;
using System.Collections.Generic;
using AutomaticChiselling;

public class FenceGenerator : IShapeGenerator
{
    public string Name => "Fence";
    public string DisplayName => Lang.L("Fence and gates", "Забор и ворота");
    public string Description => Lang.L(
        "A fence of separate sections between posts, with a gate in the same style. 32 infill types (picket, boards, slats, corrugated sheet, chain link, 3D mesh, wrought iron, art forging, cast iron, brick, stone, concrete panels, gabion, hedge, bamboo, glass...), posts, caps, plinth, a crest or pergola over the gate.",
        "Забор из отдельных секций между столбами и ворота в том же стиле. 32 вида заполнения (штакетник, доски, ламели, профнастил, рабица, 3D-сетка, ковка, чугунное литьё, кирпич, камень, бетонные плиты, габион, живая изгородь, бамбук, стекло...), столбы, навершия, цоколь, фронтон или пергола над воротами.");

    static readonly string[] Types = { "Picket", "Privacy", "BoardOnBoard", "Slats", "Louver", "Ranch", "Palisade", "Wattle", "Corrugated",
        "ChainLink", "Mesh3D", "WroughtIron", "Brick", "Stone", "Concrete", "Gabion", "Lattice", "Bamboo", "Glass",
        "ArtForging", "Palace", "Balustrade", "BrickForging", "LaserCut",
        "BowedForging", "Meander", "Security", "CastIron", "Hedge", "SheetForging", "Peacock", "Craftsman" };
    static readonly string[] TypesEn = { "Picket", "Privacy (solid boards)", "Board-on-board", "Horizontal slats (modern)", "Louver (jalousie)", "Ranch rails",
        "Palisade (pointed logs)", "Wattle (woven)", "Corrugated sheet", "Chain link", "3D welded mesh", "Wrought iron with spears", "Brick wall", "Stone wall",
        "Concrete panels", "Gabion (stones in mesh)", "Lattice (trellis)", "Bamboo screen (Japanese)", "Glass",
        "Art forging (scrolls, medallion, gilded crest)", "Palace railing (tall gilded spears)", "Stone balustrade", "Brick wall with forged arched windows",
        "Decorative laser-cut panels", "Brick piers with bowed forged panels", "Modern metal with a Greek key band", "Security: chain link with razor wire",
        "Cast-iron floral grille (Summer Garden)", "Hedge (living fence)", "Metal sheet with forged decor", "Forged peacock fans on a plinth",
        "Craftsman wood with square lattice" };
    static readonly string[] TypesRu = { "Штакетник", "Глухой из досок", "Шахматка (доски внахлёст)", "Горизонтальные ламели (модерн)", "Жалюзи",
        "Ранчо (жерди)", "Частокол из брёвен", "Плетень", "Профнастил", "Сетка-рабица", "3D-сетка (сварная)", "Кованый с пиками", "Кирпичная стена",
        "Каменная кладка", "Бетонные плиты (еврозабор)", "Габион (камни в сетке)", "Решётка-трельяж", "Бамбуковый (японский)", "Стеклянный",
        "Художественная ковка (завитки, медальон, золочёный гребень)", "Дворцовая ограда (высокие золочёные пики)", "Каменная балюстрада",
        "Кирпичная стена с коваными арочными окнами", "Декоративные лазерные панели", "Кирпичные столбы с выпуклой ковкой",
        "Современный металл с меандром", "Охранный: рабица с колючей спиралью", "Чугунная решётка с цветами (Летний сад)", "Живая изгородь",
        "Металлический лист с кованым декором", "Кованые «павлиньи хвосты» на цоколе", "Деревянный с квадратной решёткой (крафтсман)" };
    static readonly string[] Posts = { "Auto", "None", "Wood", "Log", "Metal", "Pier", "Concrete", "Column", "Tube", "Classic" };
    static readonly string[] PostsRu = { "Авто", "Без столбов", "Деревянный брус", "Бревно", "Металлическая труба", "Кирпичный / каменный столб", "Бетонный",
        "Круглая кирпичная колонна", "Круглая труба", "Белый классический пилон" };
    static readonly string[] Caps = { "Auto", "None", "Flat", "Pyramid", "Ball", "Lantern", "Spike", "Urn", "Obelisk", "Gable", "Bud", "Finial", "Dome" };
    static readonly string[] CapsRu = { "Авто", "Нет", "Плоская крышка", "Пирамида", "Шар", "Фонарь", "Пика", "Ваза", "Обелиск",
        "Двускатная крыша", "Луковка", "Шатёр с кованым навершием", "Купол" };
    static readonly string[] Overs = { "Auto", "None", "Crest", "Pergola", "GreenArch" };
    static readonly string[] OversEn = { "Auto", "Nothing", "Forged crest with a medallion", "Wooden pergola", "Green arch" };
    static readonly string[] OversRu = { "Авто", "Ничего", "Кованый фронтон с медальоном", "Деревянная пергола", "Зелёная арка" };
    static readonly string[] Swings = { "Outward", "Inward" };
    static readonly string[] SwingsRu = { "Наружу (вперёд)", "Внутрь (назад)" };
    static readonly string[] Plinths = { "Auto", "None", "Low", "High" };
    static readonly string[] PlinthsRu = { "Авто", "Нет", "Низкий", "Высокий" };
    static readonly string[] Gates = { "None", "Wicket", "Double", "Both", "Sliding" };
    static readonly string[] GatesRu = { "Нет", "Калитка", "Распашные ворота", "Ворота + калитка", "Откатные ворота" };
    static readonly string[] GatePos = { "Middle", "Start", "End" };
    static readonly string[] GatePosRu = { "В середине", "В начале", "В конце" };
    static readonly string[] GateTops = { "Auto", "Straight", "Arch", "Concave" };
    static readonly string[] GateTopsRu = { "Авто", "Прямой", "Арка", "Вогнутый" };
    static readonly string[] Ends = { "Both", "Start", "None" };
    static readonly string[] EndsRu = { "Столбы с обеих сторон", "Только начальный (для стыковки секций)", "Без крайних столбов" };
    static readonly string[] Woods = { "Natural", "Weathered", "Dark", "White", "Green", "RedBrown" };
    static readonly string[] WoodsRu = { "Натуральное", "Серое старое", "Тёмное", "Крашеное белое", "Крашеное зелёное", "Красно-коричневое" };
    static readonly string[] Metals = { "Auto", "Black", "Green", "Brown", "Galvanized", "Blue", "Red", "White", "Gold", "Bronze", "Corten" };
    static readonly string[] MetalsRu = { "Авто", "Чёрный", "Зелёный", "Коричневый", "Оцинкованный", "Синий", "Красный", "Белый", "Золото", "Бронза", "Кортен (ржавая сталь)" };
    static readonly string[] Masons = { "Auto", "RedBrick", "BrownBrick", "GreyStone", "Sandstone", "Concrete", "DarkStone", "Granite", "Marble", "Clinker",
        "YellowBrick", "SplitBlock", "SplitSand", "Tile" };
    static readonly string[] MasonsRu = { "Авто", "Красный кирпич", "Коричневый кирпич", "Серый камень", "Песчаник", "Бетон", "Тёмный камень", "Гранит", "Мрамор", "Клинкер",
        "Жёлтый кирпич", "Серый рваный блок", "Жёлтый рваный камень", "Облицовочная плитка" };

    public ShapeParameter[] Parameters => new[]
    {
        Drop("type", Lang.L("Fence type", "Вид забора"), "Picket", Types, Lang.L(TypesEn, TypesRu)),
        new ShapeParameter { Id = "sections", Label = Lang.L("Sections", "Секций"), Default = 2, Min = 1, Max = 512 },
        new ShapeParameter { Id = "span", Label = Lang.L("Section length (0 = auto)", "Длина секции (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (0 = auto)", "Высота (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        Drop("posts", Lang.L("Posts", "Столбы"), "Auto", Posts, Lang.L(Posts, PostsRu)),
        Drop("cap", Lang.L("Post caps", "Навершия столбов"), "Auto", Caps, Lang.L(Caps, CapsRu)),
        Drop("plinth", Lang.L("Plinth under the infill", "Цоколь под пролётом"), "Auto", Plinths, Lang.L(Plinths, PlinthsRu)),
        Drop("gate", Lang.L("Gate", "Ворота"), "None", Gates, Lang.L(Gates, GatesRu)),
        Drop("gatepos", Lang.L("Gate position", "Где ворота"), "Middle", GatePos, Lang.L(GatePos, GatePosRu)),
        new ShapeParameter { Id = "gatewidth", Label = Lang.L("Gate width (0 = auto)", "Ширина ворот (0 = авто)"), Default = 0, Min = 0, Max = 16384 },
        Drop("gatetop", Lang.L("Gate top", "Верх ворот"), "Auto", GateTops, Lang.L(GateTops, GateTopsRu)),
        Drop("over", Lang.L("Above the gate", "Над воротами"), "Auto", Overs, Lang.L(OversEn, OversRu)),
        new ShapeParameter { Id = "gateopen", Label = Lang.L("Gates open, % (0 = closed)", "Ворота открыты, % (0 = закрыты)"), Default = 0, Min = 0, Max = 100 },
        new ShapeParameter { Id = "wicketopen", Label = Lang.L("Wicket open, % (0 = closed)", "Калитка открыта, % (0 = закрыта)"), Default = 0, Min = 0, Max = 100 },
        Drop("swing", Lang.L("Leaves open", "Створки открываются"), "Outward", Swings, Lang.L(Swings, SwingsRu)),
        Drop("ends", Lang.L("End posts", "Крайние столбы"), "Both", Ends, Lang.L(Ends, EndsRu)),
        Drop("wood", Lang.L("Wood", "Дерево"), "Natural", Woods, Lang.L(Woods, WoodsRu)),
        Drop("metal", Lang.L("Metal / sheet colour", "Цвет металла / листа"), "Auto", Metals, Lang.L(Metals, MetalsRu)),
        Drop("masonry", Lang.L("Masonry", "Кладка"), "Auto", Masons, Lang.L(Masons, MasonsRu)),
    };

    static ShapeParameter Drop(string id, string label, string def, string[] values, string[] labels) =>
        new ShapeParameter { Id = id, Label = label, Type = ParameterType.Dropdown, Default = def, DropdownValues = values, DropdownLabels = labels };

    const byte POST = 1, POSTCAP = 2, RAIL = 3, BOARD = 4, BOARD2 = 5, IRON = 6, IRON2 = 7, MASON = 8, MORTAR = 9, MASON3 = 10, CAPSTONE = 11,
        SHEET = 12, SHEETB = 13, GLASS = 14, STONE1 = 15, STONE2 = 16, STONE3 = 17, WIRE = 18, BAMBOO = 19, BAMBOOL = 20, BAMBOON = 21, ROPE = 22,
        LAMP = 23, HINGE = 24, CONC = 25, CONC2 = 26, MASON4 = 27, LEAF1 = 28, LEAF2 = 29, LEAF3 = 30, COL1 = 31, COL2 = 32, COLW = 33, COLW2 = 34,
        ROOF = 35;

    const int PICKET = 0, PRIVACY = 1, BOB = 2, SLATS = 3, LOUVER = 4, RANCH = 5, PALISADE = 6, WATTLE = 7, CORRUGATED = 8, CHAIN = 9, MESH = 10,
        IRONF = 11, BRICK = 12, STONE = 13, CONCRETE = 14, GABION = 15, LATTICE = 16, BAMBOOF = 17, GLASSF = 18,
        ART = 19, PALACE = 20, BALUS = 21, BRICKF = 22, LASER = 23,
        BOWED = 24, MEANDER = 25, SECURITY = 26, CASTIRON = 27, HEDGE = 28, SHEETF = 29, PEACOCK = 30, CRAFTSMAN = 31;
    const int P_NONE = 0, P_WOOD = 1, P_LOG = 2, P_METAL = 3, P_PIER = 4, P_CONC = 5, P_COLUMN = 6, P_TUBE = 7, P_CLASSIC = 8;
    const int C_NONE = 0, C_FLAT = 1, C_PYR = 2, C_BALL = 3, C_LANTERN = 4, C_SPIKE = 5, C_URN = 6, C_OBELISK = 7,
        C_GABLE = 8, C_BUD = 9, C_FINIAL = 10, C_DOME = 11;
    const int O_NONE = 0, O_CREST = 1, O_PERGOLA = 2, O_GREEN = 3;
    const int NoMir = int.MinValue;

    static readonly int[] AutoH = { 20, 32, 32, 32, 32, 20, 40, 20, 32, 28, 30, 36, 32, 28, 40, 24, 28, 32, 20, 40, 48, 24, 40, 36,
        40, 32, 40, 44, 28, 40, 40, 28 };
    static readonly int[] AutoSpan = { 48, 48, 48, 64, 48, 64, 48, 48, 48, 48, 40, 48, 48, 48, 48, 32, 32, 48, 32, 48, 48, 48, 48, 40,
        40, 48, 48, 48, 48, 40, 36, 40 };
    static readonly int[] AutoPost = { P_WOOD, P_WOOD, P_WOOD, P_PIER, P_WOOD, P_WOOD, P_NONE, P_LOG, P_METAL, P_METAL, P_METAL, P_PIER, P_PIER, P_PIER, P_CONC, P_NONE, P_WOOD, P_LOG, P_METAL,
        P_PIER, P_PIER, P_PIER, P_PIER, P_METAL, P_PIER, P_PIER, P_METAL, P_COLUMN, P_NONE, P_PIER, P_TUBE, P_WOOD };

    GeneratedShape sh;
    int type, H, postKind, capKind, plinthH, zShift, masonPattern;   // masonPattern: 0 brick, 1 stone, 2 big blocks, 3 split-face blocks
    int over, gateW, Hp;               // what stands above the gate, main gate width, pergola height
    int mir = NoMir, curveZ;           // mir: x + x' of the mirror line while drawing symmetric ornaments
    bool postsAuto;
    Action pending;                    // drawn after all posts (things above the gate)
    double gateOpen, wicketOpen;
    bool swingOut;

    static int Idx(string[] a, string v) => Math.Max(0, Array.IndexOf(a, v));

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        type = Idx(Types, p.GetString("type", "Picket"));
        int n = GeneratorTools.Clamp(p.GetInt("sections", 2), 1, 512);
        int span = p.GetInt("span", 0); span = span > 0 ? GeneratorTools.Clamp(span, 4, 16384) : AutoSpan[type];
        H = p.GetInt("height", 0); H = H > 0 ? GeneratorTools.Clamp(H, 6, 16384) : AutoH[type];
        int po = Idx(Posts, p.GetString("posts", "Auto"));
        postsAuto = po == 0;
        postKind = po == 0 ? AutoPost[type] : po - 1;
        int co = Idx(Caps, p.GetString("cap", "Auto"));
        capKind = co > 0 ? co - 1 : AutoCap();
        bool masonryType = type == BRICK || type == STONE || type == CONCRETE || type == GABION || type == BALUS || type == BRICKF || type == BOWED || type == HEDGE;
        int pl = Idx(Plinths, p.GetString("plinth", "Auto"));
        int plinth = masonryType ? 0 : pl == 0 ? (type == IRONF || type == PALACE || type == CASTIRON || type == PEACOCK ? 2
            : type == ART || type == MEANDER || type == SHEETF ? 1 : 0) : pl - 1;
        gateOpen = GeneratorTools.Clamp(p.GetInt("gateopen", 0), 0, 100) / 100.0;
        wicketOpen = GeneratorTools.Clamp(p.GetInt("wicketopen", 0), 0, 100) / 100.0;
        swingOut = p.GetString("swing", "Outward") != "Inward";
        plinthH = plinth == 1 ? 4 : plinth == 2 ? Math.Max(6, H / 4) : 0;
        int gate = Idx(Gates, p.GetString("gate", "None"));
        int gpos = Idx(GatePos, p.GetString("gatepos", "Middle"));
        int gwP = GeneratorTools.Clamp(p.GetInt("gatewidth", 0), 0, 16384);
        int gt = Idx(GateTops, p.GetString("gatetop", "Auto"));
        int gateTop = gt > 0 ? gt - 1 : (type == IRONF || type == BRICK || type == STONE || type == ART || type == PALACE || type == BALUS || type == BRICKF
            || type == BOWED || type == SHEETF || type == CASTIRON ? 1 : 0);   // 0 straight, 1 arch, 2 concave
        int ends = Idx(Ends, p.GetString("ends", "Both"));
        int ov = Idx(Overs, p.GetString("over", "Auto"));
        over = ov > 0 ? ov - 1 : type == PALACE ? O_CREST : type == HEDGE ? O_GREEN : type == CRAFTSMAN ? O_PERGOLA : O_NONE;
        if (gate == 0 || gate == 4) over = O_NONE;
        gateW = MainGateW(gate, gwP);
        Hp = H + Math.Max(8, H / 3) + (gateTop != 0 ? Math.Max(2, gateW / 6) : 0);
        pending = null;
        mir = NoMir; curveZ = 0; zShift = 0;

        long est = (long)n * (span + 16) * (H + 16) * 14 + (gate > 0 ? 200L * (H + 16) * 14 : 0) + (over != O_NONE ? 40L * (gateW + 40) * (H + 40) : 0);
        GeneratorTools.CheckVoxelBudget(est);

        sh = GeneratedShape.Sparse();
        SetPalette(p.GetString("wood", "Natural"), p.GetString("metal", "Auto"), p.GetString("masonry", "Auto"));

        int pw = PostW(postKind);
        int gpw = GatePostW();

        // units: section indices, -1 = gate
        var units = new List<int>();
        for (int i = 0; i < n; i++) units.Add(i);
        if (gate > 0) units.Insert(gpos == 1 ? 0 : gpos == 2 ? n : (n + 1) / 2, -1);

        int x = 0;
        for (int k = 0; k < units.Count; k++)
        {
            bool isGate = units[k] == -1, prevGate = k > 0 && units[k - 1] == -1;
            if (k > 0 || ends != 2)
            {
                if (isGate || prevGate) { Post(x, gpw, GatePostKind(), over == O_PERGOLA && (isGate || gate != 3)); x += gpw; }
                else { Post(x, pw, postKind); x += pw; }
            }
            if (isGate) x = Gate(x, gate, gwP, gateTop, gpw);
            else { Section(x, x + span); x += span; }
        }
        if (ends == 0)
        {
            bool lastGate = units[units.Count - 1] == -1;
            if (lastGate) Post(x, gpw, GatePostKind(), over == O_PERGOLA && gate != 3); else Post(x, pw, postKind);
        }
        pending?.Invoke();
        pending = null;
        return sh;
    }

    int MainGateW(int gate, int gwP)
    {
        if (gwP > 0) return gwP;
        switch (gate)
        {
            case 1: return GeneratorTools.Clamp(H / 2 + 6, 14, 24);
            case 4: return Math.Max(40, H * 3 / 2);
            default: return Math.Max(32, H * 3 / 2 / 2 * 2);
        }
    }

    int AutoCap()
    {
        switch (postKind)
        {
            case P_WOOD: return type == CRAFTSMAN ? C_FLAT : C_PYR;
            case P_LOG: return C_NONE;
            case P_COLUMN: return C_BUD;
            case P_TUBE: return C_DOME;
            case P_CLASSIC: return C_URN;
            case P_PIER:
                switch (type)
                {
                    case IRONF: return C_PYR;
                    case ART: case PALACE: case BALUS: return C_URN;
                    case BRICKF: return C_LANTERN;
                    case BOWED: return C_GABLE;
                    case SHEETF: return C_FINIAL;
                    default: return C_FLAT;
                }
            default: return type == SECURITY ? C_NONE : C_FLAT;
        }
    }

    int PostW(int kind)
    {
        switch (kind)
        {
            case P_WOOD: return 4;
            case P_LOG: return 4;
            case P_METAL: return 3;
            case P_PIER: return H >= 40 ? 16 : 12;
            case P_CONC: return 6;
            case P_COLUMN: return H >= 40 ? 14 : 12;
            case P_TUBE: return 4;
            case P_CLASSIC: return H >= 40 ? 18 : 14;
            default: return 0;
        }
    }

    int GatePostKind()
    {
        if (postsAuto && type == PALACE) return P_CLASSIC;
        if (postKind == P_NONE) return type == GABION ? P_METAL : type == HEDGE ? P_CONC : P_LOG;
        return postKind;
    }

    int GatePostW()
    {
        switch (GatePostKind())
        {
            case P_WOOD: return 6;
            case P_LOG: return 6;
            case P_METAL: return 4;
            case P_CONC: return 8;
            case P_TUBE: return 6;
            case P_COLUMN: return PostW(P_COLUMN) + 2;
            case P_CLASSIC: return PostW(P_CLASSIC);
            default: return PostW(P_PIER);
        }
    }

    // ============================================================== sections

    void Section(int x0, int x1)
    {
        int y0 = 0;
        if (plinthH > 0)
        {
            int t = Math.Max(6, Thick(type) + 4);
            MasonBox(x0, 0, -t / 2, x1, plinthH, t - t / 2);
            B(x0, plinthH, -t / 2 - 1, x1, plinthH + 1, t - t / 2 + 1, CAPSTONE);
            y0 = plinthH + 1;
        }
        Infill(type, x0, x1, y0, x => H, false);
    }

    static int Thick(int t)
    {
        switch (t)
        {
            case BRICK: case BRICKF: case BALUS: case BOWED: return 8;
            case HEDGE: return 10;
            case STONE: return 10;
            case GABION: return 12;
            case CONCRETE: return 6;
            default: return 4;
        }
    }

    int MinTop(Func<int, int> top, int x0, int x1)
    {
        int m = int.MaxValue;
        for (int x = x0; x < x1; x++) m = Math.Min(m, top(x));
        return m == int.MaxValue ? H : m;
    }

    /// <summary>Infill of one type in x [x0, x1), from y0 up to top(x) (exclusive).</summary>
    void Infill(int t, int x0, int x1, int y0, Func<int, int> top, bool gate)
    {
        if (x1 <= x0) return;
        int hMin = MinTop(top, x0, x1) - y0;
        if (hMin < 3) return;
        switch (t)
        {
            case PICKET:
                {
                    foreach (double f in new[] { 0.22, 0.72 }) { int ry = y0 + (int)(hMin * f); B(x0, ry, 0, x1, ry + 2, 1, RAIL); }
                    int pw = 3, gap = 2;
                    int count = Math.Max(1, (x1 - x0 + gap) / (pw + gap));
                    int s = x0 + (x1 - x0 - (count * (pw + gap) - gap)) / 2;
                    for (int i = 0; i < count; i++)
                    {
                        int px = s + i * (pw + gap), tt = top(px + 1);
                        B(px, y0 + 1, -1, px + pw, tt - 1, 0, BOARD);
                        Set(px + 1, tt - 1, -1, BOARD);
                    }
                    break;
                }
            case PRIVACY:
                foreach (double f in new[] { 0.18, 0.78 }) { int ry = y0 + (int)(hMin * f); B(x0, ry, 0, x1, ry + 2, 1, RAIL); }
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x);
                    B(x, y0, -1, x + 1, tt - 1, 0, Mod(x - x0, 4) == 3 ? BOARD2 : BOARD);
                    B(x, tt - 1, -2, x + 1, tt, 1, RAIL);
                }
                break;
            case BOB:
                foreach (double f in new[] { 0.18, 0.78 }) { int ry = y0 + (int)(hMin * f); B(x0, ry, 1, x1, ry + 2, 2, RAIL); }
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x), m = Mod(x - x0, 6);
                    if (m < 4) B(x, y0, -1, x + 1, tt - 1, 0, BOARD);
                    if (m >= 3 || m == 0) B(x, y0, 0, x + 1, tt - 1, 1, BOARD2);
                    B(x, tt - 1, -2, x + 1, tt, 2, RAIL);
                }
                break;
            case SLATS:
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x);
                    bool side = x - x0 < 2 || x1 - x <= 2;
                    if (side) { B(x, y0, -1, x + 1, tt, 1, IRON); continue; }
                    B(x, y0, -1, x + 1, y0 + 2, 1, IRON);
                    B(x, tt - 2, -1, x + 1, tt, 1, IRON);
                    for (int y = y0 + 2; y < tt - 2; y++)
                    {
                        int k = Mod(y - y0 - 2, 3);
                        if (k == 2) continue;
                        Set(x, y, -1, k == 0 ? BOARD2 : BOARD);
                        Set(x, y, 0, k == 0 ? BOARD2 : BOARD);
                    }
                }
                break;
            case LOUVER:
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x);
                    B(x, y0, -1, x + 1, y0 + 2, 2, RAIL);
                    B(x, tt - 2, -1, x + 1, tt, 2, RAIL);
                    for (int y = y0 + 2; y < tt - 2; y++) Set(x, y, -1 + Mod(y - y0 - 2, 3), BOARD);
                }
                break;
            case RANCH:
                {
                    int nr = hMin >= 18 ? 3 : 2;
                    for (int i = 0; i < nr; i++)
                    {
                        int ry = y0 + (hMin - 3) * (i + 1) / nr;
                        B(x0, ry, -1, x1, ry + 3, 1, RAIL);
                    }
                    break;
                }
            case PALISADE:
                {
                    B(x0, y0 + hMin * 2 / 3, 2, x1, y0 + hMin * 2 / 3 + 2, 3, RAIL);
                    B(x0, y0 + hMin / 4, 2, x1, y0 + hMin / 4 + 2, 3, RAIL);
                    for (int lx = x0; lx < x1; lx += 4)
                    {
                        int lw = Math.Min(4, x1 - lx);
                        int tt = top(lx + lw / 2) - Hash(lx, 1, 1) % 3;
                        byte c = Hash(lx, 2, 2) % 3 == 0 ? BOARD2 : BOARD;
                        if (lw < 3) { B(lx, y0, -1, lx + lw, tt, 1, c); continue; }
                        B(lx, y0, -1, lx + lw, tt - 3, 1, c);
                        B(lx + 1, y0, -2, lx + lw - 1, tt - 3, 2, c);
                        B(lx + 1, tt - 3, -1, lx + lw - 1, tt, 1, c);
                        Set(lx + 1, tt - 1, -1, POSTCAP);
                    }
                    break;
                }
            case WATTLE:
                {
                    for (int x = x0; x < x1; x++)
                    {
                        int tt = top(x), seg = (x - x0) / 8;
                        for (int y = y0 + 1; y < tt; y++)
                            Set(x, y, (seg + y - y0) % 2 == 0 ? -1 : 0, Mod(y, 2) == 0 ? BOARD : BOARD2);
                    }
                    for (int sx = x0 + 7; sx + 2 <= x1 - 2; sx += 8) B(sx, y0, -1, sx + 2, top(sx) + 2, 1, POST);
                    break;
                }
            case CORRUGATED:
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x);
                    int zf = Mod(x - x0, 4) < 2 ? -1 : 0;
                    B(x, y0, zf, x + 1, tt - 1, zf + 1, SHEET);
                    B(x, y0, zf + 1, x + 1, tt - 1, zf + 2, SHEETB);
                    B(x, tt - 1, -2, x + 1, tt, 2, SHEET);
                }
                if (!gate)
                    foreach (double f in new[] { 0.2, 0.8 }) { int ry = y0 + (int)(hMin * f); B(x0, ry, 2, x1, ry + 2, 4, IRON); }
                break;
            case CHAIN:
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x);
                    for (int y = y0 + 1; y < tt - 2; y++)
                        if (Mod(x + y, 6) == 0 || Mod(x - y, 6) == 0) Set(x, y, 0, WIRE);
                    B(x, tt - 2, -1, x + 1, tt, 1, IRON);
                    Set(x, y0, 0, WIRE);
                }
                break;
            case MESH:
                {
                    var folds = new List<int> { y0 + hMin / 4, y0 + hMin * 3 / 4 };
                    if (hMin >= 30) folds.Add(y0 + hMin / 2);
                    for (int x = x0; x < x1; x++)
                    {
                        int tt = top(x);
                        bool vert = Mod(x - x0, 5) == 2;
                        foreach (int yf in folds) Set(x, yf, -1, WIRE);
                        Set(x, y0 + 1, 0, WIRE);
                        Set(x, tt - 1, 0, WIRE);
                        if (!vert) continue;
                        for (int y = y0 + 1; y < tt + 2; y++)
                        {
                            int d = int.MaxValue;
                            foreach (int yf in folds) d = Math.Min(d, Math.Abs(y - yf));
                            Set(x, y, d <= 1 ? -1 : 0, WIRE);
                            if (d == 2) Set(x, y, -1, WIRE);
                        }
                    }
                    break;
                }
            case IRONF:
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x), r2 = tt - 7;
                    Set(x, y0 + 2, 0, IRON); Set(x, y0 + 3, 0, IRON);
                    Set(x, r2, 0, IRON); Set(x, r2 + 1, 0, IRON);
                    int m = Mod(x - x0, 4);
                    if (m == 2)
                    {
                        bool tall = ((x - x0) / 4) % 2 == 0;
                        int tip = tall ? tt : tt - 3;
                        B(x, y0, 0, x + 1, tip - 2, 1, IRON);
                        B(x - 1, tip - 3, 0, x + 2, tip - 2, 1, IRON2);
                        Set(x, tip - 2, 0, IRON2);
                        Set(x, tip - 1, 0, IRON2);
                    }
                    else if (r2 - 4 > y0 + 4 && (m == 3 || m == 0 || m == 1))
                    {
                        // a ring between the bars under the top rail
                        int cx = x - (m == 3 ? -1 : m == 0 ? 0 : 1);   // ring centre column
                        int ry = r2 - 3;
                        for (int dy = -1; dy <= 1; dy++)
                            if (!(x == cx && dy == 0)) Set(x, ry + dy, 0, IRON);
                    }
                }
                break;
            case BRICK:
            case STONE:
                {
                    int th = Thick(t);
                    int tt = MinTop(top, x0, x1);
                    MasonBox(x0, y0, -th / 2, x1, tt - 1, th - th / 2);
                    B(x0, tt - 1, -th / 2 - 1, x1, tt, th - th / 2 + 1, CAPSTONE);
                    if (t == STONE)
                        for (int x = x0; x < x1; x += 6)
                            if (Hash(x, 5, 5) % 2 == 0) B(x, tt, -th / 2, Math.Min(x1, x + 6), tt + 1, th - th / 2, CAPSTONE);
                    break;
                }
            case CONCRETE:
                {
                    int tt = MinTop(top, x0, x1);
                    B(x0, y0, -2, x1, tt, 2, CONC);
                    if (x1 - x0 < 8 || tt - y0 < 10) break;
                    Outline(x0, x1, y0, tt, -3, 2);
                    int gy0 = y0 + (tt - y0) / 3, gy1 = tt - 2;
                    B(x0 + 2, gy0, -3, x1 - 2, gy0 + 1, -2, CONC2);
                    for (int x = x0 + 2 + 8; x < x1 - 4; x += 8) B(x, gy0, -3, x + 1, gy1, -2, CONC2);
                    for (int y = gy0 + 6; y < gy1 - 2; y += 6) B(x0 + 2, y, -3, x1 - 2, y + 1, -2, CONC2);
                    break;
                }
            case GABION:
                {
                    int tt = MinTop(top, x0, x1);
                    for (int x = x0; x < x1; x++)
                        for (int y = y0; y < tt; y++)
                            for (int z = -5; z < 5; z++)
                            {
                                int h = Hash(x >> 1, y >> 1, (z + 8) >> 1) % 3;
                                Set(x, y, z, h == 0 ? STONE1 : h == 1 ? STONE2 : STONE3);
                            }
                    for (int x = x0; x < x1; x++)
                        for (int y = y0; y <= tt; y++)
                        {
                            bool line = Mod(x - x0, 6) == 0 || x == x1 - 1 || Mod(y - y0, 6) == 0 || y == tt;
                            if (!line) continue;
                            if (y < tt) { Set(x, y, -6, WIRE); Set(x, y, 5, WIRE); }
                        }
                    for (int x = x0; x < x1; x++)
                        for (int z = -6; z <= 5; z++)
                            if (Mod(x - x0, 6) == 0 || Mod(z, 6) == 0 || z == -6 || z == 5) Set(x, tt, z, WIRE);
                    break;
                }
            case LATTICE:
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x);
                    bool side = x - x0 < 2 || x1 - x <= 2;
                    if (side) { B(x, y0, -1, x + 1, tt, 1, RAIL); continue; }
                    B(x, y0, -1, x + 1, y0 + 2, 1, RAIL);
                    B(x, tt - 2, -2, x + 1, tt, 2, RAIL);
                    for (int y = y0 + 2; y < tt - 2; y++)
                    {
                        if (Mod(x + y, 6) < 2) Set(x, y, -1, BOARD);
                        if (Mod(x - y, 6) < 2) Set(x, y, 0, BOARD2);
                    }
                }
                break;
            case BAMBOOF:
                {
                    for (int x = x0; x < x1; x++)
                    {
                        int pi = (x - x0) / 2;
                        int tt = top(x) - Hash(pi, 3, 3) % 2;
                        for (int y = y0; y < tt; y++)
                        {
                            byte c = Mod(y + pi * 3, 9) == 0 ? BAMBOON : pi % 2 == 0 ? BAMBOO : BAMBOOL;
                            Set(x, y, -1, c); Set(x, y, 0, c);
                        }
                    }
                    foreach (double f in new[] { 0.2, 0.5, 0.82 })
                    {
                        int by = y0 + (int)(hMin * f);
                        B(x0, by, -2, x1, by + 2, -1, BAMBOOL);
                        for (int x = x0 + 4; x < x1 - 2; x += 8) { Set(x, by, -3, ROPE); Set(x, by + 1, -3, ROPE); Set(x + 1, by, -3, ROPE); }
                    }
                    break;
                }
            case ART:
                {
                    // art forging: bars, a ring band at the bottom, S-scrolls between the bars,
                    // a medallion with a gilded rosette, and a gilded crest arching over the section
                    int h = hMin, crest = Math.Max(4, h / 5);
                    int rb = y0 + 1, rm = y0 + Math.Max(6, h / 5);
                    int span = x1 - x0;
                    Func<int, int> rt = x => top(x) - crest;
                    Func<int, int> arc = x => rt(x) + 2 + (int)Math.Round((crest - 3) * Math.Sin(Math.PI * (x - x0 + 0.5) / span));
                    int prevArc = arc(x0);
                    for (int x = x0; x < x1; x++)
                    {
                        Set(x, rb, 0, IRON); Set(x, rb + 1, 0, IRON);
                        Set(x, rm, 0, IRON);
                        Set(x, rt(x), 0, IRON); Set(x, rt(x) + 1, 0, IRON);
                        int a = arc(x);
                        for (int y = Math.Min(a, prevArc); y <= Math.Max(a, prevArc); y++) Set(x, y, 0, IRON2);
                        prevArc = a;
                        if (Mod(x - x0, 6) == 3)
                        {
                            B(x, rb, 0, x + 1, a, 1, IRON);
                            Set(x, a + 1, 0, IRON2);
                        }
                    }
                    for (int g = x0; g + 6 <= x1; g += 6)
                    {
                        double cx = g + 3 + 3;          // gap centre between bars at g+3 and g+9
                        if (cx + 2 >= x1) break;
                        int band = rm - rb - 2;
                        if (band >= 3) Ring(cx + 0.5, rb + 2 + band / 2.0, Math.Min(2, (band - 1) / 2.0), IRON);
                        int fy0 = rm + 1, fy1 = rt(g + 6);
                        if (fy1 - fy0 >= 10)
                        {
                            double my = (fy0 + fy1) / 2.0;
                            Ring(cx + 0.5, my + 2.5, 2, IRON);
                            Ring(cx + 0.5, my - 2.5, 2, IRON);
                        }
                    }
                    int R = Math.Min((rt((x0 + x1) / 2) - rm) / 2 - 1, span / 6);
                    if (R >= 4) Medallion((x0 + x1) / 2.0, (rm + rt((x0 + x1) / 2)) / 2.0 + 0.5, R);
                    break;
                }
            case PALACE:
                {
                    // palace railing: tall bars with big gilded spears, two rails with a ring band
                    // under the spears, a ring band at the foot, and a medallion in the middle
                    for (int x = x0; x < x1; x++)
                    {
                        int tt = top(x), r1 = tt - 12, r2 = tt - 7;
                        foreach (int y in new[] { y0 + 1, y0 + 5, r1, r2 }) Set(x, y, 0, IRON);
                        int m = Mod(x - x0, 4);
                        if (m == 2)
                        {
                            bool tall = ((x - x0) / 4) % 2 == 0;
                            int tip = tall ? tt : tt - 2;
                            B(x, y0 + 1, 0, x + 1, tip - 4, 1, IRON);
                            B(x - 1, tip - 4, 0, x + 2, tip - 3, 1, IRON2);
                            B(x - 1, tip - 3, 0, x + 2, tip - 2, 1, IRON2);
                            Set(x, tip - 2, 0, IRON2); Set(x, tip - 1, 0, IRON2);
                            Set(x, tip - 5, 0, IRON2);
                        }
                        else
                        {
                            if (r2 - r1 >= 4) { Set(x, r1 + 2, 0, m == 0 ? IRON2 : IRON); if (m != 0) { Set(x, r1 + 1, 0, IRON); Set(x, r1 + 3, 0, IRON); } }
                            if (m != 0) { Set(x, y0 + 2, 0, IRON); Set(x, y0 + 4, 0, IRON); } else Set(x, y0 + 3, 0, IRON2);
                        }
                    }
                    int R = Math.Min((top((x0 + x1) / 2) - 12 - (y0 + 5)) / 2 - 1, (x1 - x0) / 6);
                    if (R >= 4) Medallion((x0 + x1) / 2.0, (y0 + 5 + top((x0 + x1) / 2) - 12) / 2.0 + 0.5, R);
                    break;
                }
            case BALUS:
                {
                    int tt = MinTop(top, x0, x1);
                    B(x0, y0, -4, x1, y0 + 3, 4, CAPSTONE);
                    B(x0, tt - 3, -4, x1, tt - 1, 4, CAPSTONE);
                    B(x0, tt - 1, -3, x1, tt, 3, CAPSTONE);
                    int hb = tt - 3 - (y0 + 3);
                    if (hb < 6) break;
                    int bw = hb >= 30 ? 6 : 4, pitch = bw + 2;
                    int count = Math.Max(1, (x1 - x0 - 2) / pitch);
                    int s = x0 + (x1 - x0 - count * pitch) / 2 + 1;
                    double[] f = { 0.1, 0.17, 0.42, 0.5, 0.74, 0.8, 0.88, 1.01 };
                    int[] narrow = { 0, 2, 0, 2, 2, 0, 2, 0 };     // how much narrower than the full width
                    for (int i = 0; i < count; i++)
                    {
                        int bx = s + i * pitch;
                        for (int r = 0; r < hb; r++)
                        {
                            double q = (r + 0.5) / hb;
                            int k = 0;
                            while (k < f.Length - 1 && q > f[k]) k++;
                            int w = bw - narrow[k] - (bw == 6 && narrow[k] > 0 && (k == 3 || k == 6) ? 2 : 0);
                            int o = (bw - w) / 2;
                            B(bx + o, y0 + 3 + r, -w / 2, bx + o + w, y0 + 4 + r, w - w / 2, MASON);
                        }
                    }
                    break;
                }
            case BRICKF:
                {
                    int tt = MinTop(top, x0, x1);
                    MasonBox(x0, y0, -4, x1, tt - 1, 4);
                    B(x0, tt - 1, -5, x1, tt, 5, CAPSTONE);
                    int n = Math.Max(1, (x1 - x0) / 24);
                    for (int i = 0; i < n; i++)
                    {
                        int wx0 = x0 + (x1 - x0) * i / n + 4, wx1 = x0 + (x1 - x0) * (i + 1) / n - 4, ww = wx1 - wx0;
                        if (ww < 6) continue;
                        double r = ww / 2.0, cx = wx0 + r;
                        int wy0 = y0 + (tt - y0) * 2 / 5, wyTop = tt - 5;
                        double spring = wyTop - r;
                        if (spring - wy0 < 4) continue;
                        for (int x = wx0; x < wx1; x++)
                            for (int y = wy0; y < wyTop; y++)
                            {
                                double dx = x + 0.5 - cx, dy = y + 0.5 - spring;
                                if (y + 0.5 > spring && dx * dx + dy * dy > r * r) continue;
                                B(x, y, -4, x + 1, y + 1, 4, 0);
                                bool edgeArc = y + 0.5 > spring && dx * dx + dy * dy > (r - 1) * (r - 1);
                                if (Mod(x - wx0, 3) == 1 || y == wy0 || y == (int)spring || edgeArc) Set(x, y, 0, edgeArc ? IRON2 : IRON);
                            }
                        B(wx0 - 1, wy0 - 1, -5, wx1 + 1, wy0, 5, CAPSTONE);
                        int kx = (int)cx;
                        B(kx - 1, wyTop - 1, -5, kx + 1, wyTop + 2, 5, CAPSTONE);
                    }
                    break;
                }
            case LASER:
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x);
                    bool side = x - x0 < 2 || x1 - x <= 2;
                    if (side) { B(x, y0, -1, x + 1, tt, 1, IRON); continue; }
                    B(x, y0, -1, x + 1, y0 + 2, 1, IRON);
                    B(x, tt - 2, -1, x + 1, tt, 1, IRON);
                    for (int y = y0 + 2; y < tt - 2; y++)
                    {
                        // quatrefoil rosettes (four petals around a solid cross) in staggered rows,
                        // small diamonds between them
                        int u = x - x0 - 2, v = y - y0 - 2, row = FloorDiv(v, 12);
                        double cu = Mod(u + (row % 2 == 0 ? 0 : 6), 12) - 5.5, cv = Mod(v, 12) - 5.5;
                        double d2 = cu * cu + cv * cv;
                        bool hole = d2 <= 22 && Math.Abs(cu) > 0.6 && Math.Abs(cv) > 0.6
                            || Math.Abs(cu) + Math.Abs(cv) >= 10;
                        if (!hole) Set(x, y, 0, SHEET);
                    }
                }
                break;
            case BOWED:
                {
                    // brick base with a sill of bricks on edge, then a forged panel with an arched top that
                    // bows out to the front (drawn flat, then every row is pushed forward along a sine)
                    int tt0 = MinTop(top, x0, x1), span = x1 - x0;
                    int pb = y0;
                    if (!gate)
                    {
                        pb = y0 + Math.Max(5, (tt0 - y0) / 5);
                        MasonBox(x0, y0, -4, x1, pb, 4);
                        for (int x = x0; x < x1; x++)
                            B(x, pb, -6, x + 1, pb + 2, 5, Mod(x - x0, 3) == 2 ? MORTAR : Hash(x / 3, 4, 4) % 3 == 0 ? MASON3 : MASON);
                        pb += 2;
                    }
                    int crest = gate ? 0 : Math.Max(3, (tt0 - y0) / 10);
                    Func<int, int> rt = x => top(x) - 4 - crest + (int)Math.Round(crest * Math.Sin(Math.PI * (x - x0 + 0.5) / span));
                    int ph = MinTop(rt, x0, x1) - pb;
                    if (ph < 8) break;
                    int bulge = gate ? 0 : GeneratorTools.Clamp(ph / 6, 1, 4);
                    GeneratedShape keep = sh, tmp = GeneratedShape.Sparse();
                    sh = tmp;
                    int pr = rt(x0);
                    for (int x = x0; x < x1; x++)
                    {
                        int r = rt(x);
                        Set(x, pb, 0, IRON); Set(x, pb + 3, 0, IRON);
                        for (int y = Math.Min(r, pr); y <= Math.Max(r, pr); y++) { Set(x, y, 0, IRON); Set(x, y - 4, 0, IRON); }
                        pr = r;
                        int m = Mod(x - x0, 3);
                        if (m == 1)
                        {
                            int tip = r + (((x - x0) / 3) % 2 == 0 ? 4 : 3);
                            B(x, pb, 0, x + 1, tip - 1, 1, IRON);
                            B(x - 1, tip - 2, 0, x + 2, tip - 1, 1, IRON2);
                            Set(x, tip - 1, 0, IRON2);
                        }
                        else if (m == 2) Set(x, r - 2, 0, IRON2);
                    }
                    double R = Math.Min((ph - 8) / 4.0, span / 6.5);
                    if (R >= 2)
                    {
                        mir = x0 + x1 - 1;
                        double cxm = x0 + span / 2.0;
                        double cyU = pb + 4 + (ph - 8) * 0.64, cyL = pb + 4 + (ph - 8) * 0.3;
                        Volute(cxm - R, cyU, R, 0, 1.2, 1, IRON);
                        Volute(cxm - R * 0.9, cyL, R * 0.9, 0, 1.2, -1, IRON);
                        Flower(cxm - R, cyU, Math.Max(1.2, R * 0.35));
                        Flower(cxm - R * 0.9, cyL, Math.Max(1.2, R * 0.3));
                        mir = NoMir;
                    }
                    sh = keep;
                    if (tmp.TryGetBounds(out int ax, out int ay, out int az, out int bx, out int by, out int bz))
                    {
                        Func<int, int> zb = y => -(int)Math.Round(bulge * Math.Sin(Math.PI * Math.Min(1.0, Math.Max(0.0, (y - pb + 0.5) / ph))));
                        for (int x = ax; x <= bx; x++)
                            for (int y = ay; y <= by; y++)
                            {
                                int zz = zb(y), zp = zb(y - 1);
                                for (int z = az; z <= bz; z++)
                                {
                                    byte col = tmp.Get(x, y, z);
                                    if (col == 0) continue;
                                    sh.Set(x, y, z + zz, col);
                                    if (zz != zp && tmp.Get(x, y - 1, z) != 0) sh.Set(x, y, z + zp, col);
                                }
                            }
                    }
                    break;
                }
            case MEANDER:
                {
                    // modern frame with plain bars and a band of square spirals (Greek key) under the top rail
                    int tt = MinTop(top, x0, x1);
                    int hb = GeneratorTools.Clamp((tt - y0) * 2 / 7, 7, 12);
                    int bb = tt - 3 - hb;
                    if (bb - y0 < 5) { hb = 0; bb = tt - 2; }
                    for (int x = x0; x < x1; x++)
                    {
                        int tx = top(x);
                        bool side = x - x0 < 2 || x1 - x <= 2;
                        if (side) { B(x, y0, -1, x + 1, tx, 1, IRON); continue; }
                        B(x, y0, -1, x + 1, y0 + 2, 1, IRON);
                        B(x, tt - 2, -1, x + 1, tx, 1, IRON);
                        if (hb > 0) Set(x, bb, 0, IRON);
                        if (Mod(x - x0 - 2, 5) == 2) B(x, y0 + 2, 0, x + 1, bb, 1, IRON);
                    }
                    if (hb > 0 && x1 - x0 - 4 >= hb)
                    {
                        // free-standing key spirals, each hanging on a short stub from the band rail
                        int sw = hb - 2, cw = sw + 2, inner = x1 - x0 - 4;
                        int nc = Math.Max(1, inner / cw);
                        int s = x0 + 2 + (inner - nc * cw) / 2 + 1;
                        for (int i = 0; i < nc; i++)
                        {
                            bool flip = i % 2 == 1;
                            int sx = s + i * cw;
                            SquareSpiral(sx, bb + 2, sw, sw - 1, flip, IRON);
                            int stub = flip ? sx + sw - 1 : sx;
                            Set(stub, bb + 1, 0, IRON);
                            Set(flip ? sx : sx + sw - 1, tt - 3, 0, IRON);
                        }
                    }
                    break;
                }
            case SECURITY:
                {
                    // chain link with a coil of razor wire on top
                    Infill(CHAIN, x0, x1, y0, top, gate);
                    if (gate) break;
                    int tt = MinTop(top, x0, x1);
                    double R = GeneratorTools.Clamp(H / 10, 3, 5);
                    Coil(x0, x1, tt + R, R, 1, IRON2);
                    Coil(x0, x1, tt + R, R, -1, IRON2);
                    break;
                }
            case CASTIRON:
                {
                    // cast-iron grille: a stem with a fleur-de-lis in the middle, two big volutes with flowers
                    // on each side, small scrolls on the edge bars, buds on top; mirror-symmetric
                    int tt = MinTop(top, x0, x1), h = tt - y0, w = x1 - x0;
                    B(x0, y0, 0, x1, y0 + 2, 1, IRON);
                    if (h < 14 || w < 10)
                    {
                        for (int x = x0 + 1; x < x1; x += 3) B(x, y0, 0, x + 1, tt, 1, IRON);
                        break;
                    }
                    int stemX = x0 + (w - 1) / 2;
                    int barTop = y0 + (int)(h * 0.72) - 1;
                    double R1 = Math.Min(w * 0.21, h * 0.22), R2 = R1 * 0.85, R3 = Math.Max(1.5, R1 * 0.65), R4 = Math.Max(1.5, R1 * 0.55);
                    int yS = y0 + (int)(h * 0.84), yT = tt - 1;
                    double cyL = y0 + 2 + R1 * 1.15, cyU = y0 + h * 0.66;
                    mir = x0 + x1 - 1;
                    B(x0, y0, 0, x0 + 1, barTop + 1, 1, IRON);
                    B(stemX, y0, 0, stemX + 1, yS, 1, IRON);
                    Volute(stemX + 0.5 - R1, cyL, R1, 0, 1.25, 1, IRON);
                    Volute(stemX + 0.5 - R2, cyU, R2, 0, 1.25, -1, IRON);
                    Volute(x0 + 0.5 + R3, barTop + 0.5, R3, Math.PI, 1.2, -1, IRON);
                    Volute(x0 + 0.5 + R4, y0 + h * 0.42, R4, Math.PI, 1.2, 1, IRON);
                    // long S-stem from the bottom by the post into the lower volute, a leaf spray up the middle
                    Curve(q => Bez(x0 + 1.5, y0 + 2.5, stemX - R1 * 2.2, y0 + 2, stemX + 0.5 - R1 * 1.7, cyL - R1 * 0.7, q), 0, 1, IRON);
                    Curve(q => Bez(stemX + 0.5, cyL + R1 * 0.9, stemX - R1 * 0.9, (cyL + cyU) / 2, stemX + 0.5 - R2 * 1.6, cyU - R2 * 0.6, q), 0, 1, IRON);
                    LeafDot((int)Math.Floor(stemX - R1 * 0.55), (int)Math.Floor((cyL + cyU) / 2) + 1);
                    Flower(stemX + 0.5 - R1, cyL, Math.Max(1.2, R1 * 0.34));
                    Flower(stemX + 0.5 - R2, cyU, Math.Max(1.2, R2 * 0.34));
                    // fleur-de-lis on the stem
                    B(stemX, yS, 0, stemX + 1, yT + 1, 1, IRON2);
                    B(stemX - 2, yS, 0, stemX + 1, yS + 1, 1, IRON2);
                    Curve(q => Bez(stemX - 1.5, yS + 0.5, stemX - 4, yS + 2, stemX - 2, Math.Min(yT, yS + 5) + 0.5, q), 0, 1,IRON2);
                    // a bud over the upper volute
                    double rTop = R2 * (1 - 0.7 * 0.75 / 1.15);
                    int budX = (int)Math.Floor(stemX + 0.5 - R2), budY = (int)Math.Floor(cyU + rTop);
                    if (budY + 4 <= yT)
                    {
                        B(budX, budY - 1, 0, budX + 1, budY + 3, 1, IRON);
                        B(budX - 1, budY + 3, 0, budX + 2, budY + 4, 1, IRON2);
                        Set(budX, budY + 4, 0, IRON2);
                    }
                    mir = NoMir;
                    break;
                }
            case HEDGE:
                Greenery(x0, x1, y0, MinTop(top, x0, x1), -5, 5);
                break;
            case SHEETF:
                {
                    // a framed metal sheet with an arched top and forged decor laid on its front:
                    // spears in the middle, scrolls, a vine with leaves, rivets under the top rail
                    int span = x1 - x0;
                    int crest = gate ? 0 : Math.Max(2, span / 8);
                    Func<int, int> rt = x => top(x) - crest + (int)Math.Round(crest * Math.Sin(Math.PI * (x - x0 + 0.5) / span));
                    for (int x = x0; x < x1; x++)
                    {
                        int r = rt(x);
                        bool side = x - x0 < 2 || x1 - x <= 2;
                        if (side) { B(x, y0, -1, x + 1, r, 1, IRON); continue; }
                        B(x, y0, -1, x + 1, y0 + 2, 1, IRON);
                        B(x, r - 2, -1, x + 1, r, 1, IRON);
                        B(x, y0 + 2, 0, x + 1, r - 2, 1, SHEET);
                    }
                    int yb = y0 + 2, yt = MinTop(rt, x0, x1) - 2, hh = yt - yb;
                    if (hh < 10 || span < 14) break;
                    curveZ = -1;
                    mir = x0 + x1 - 1;
                    int cxs = x0 + (span - 1) / 2;
                    for (int x = x0 + 4; x <= cxs; x += 4) Set(x, rt(x) - 4, -1, IRON2);
                    int ySp = yb + hh / 5;
                    int barL = cxs;
                    for (int i = 0; i < 3; i++)
                    {
                        int bx = cxs - i * 3;
                        if (bx - 1 < x0 + 3) break;
                        barL = bx;
                        int tip = yb + (int)(hh * (0.72 - 0.08 * i));
                        B(bx, ySp, -1, bx + 1, tip - 1, 0, IRON2);
                        B(bx - 1, tip - 2, -1, bx + 2, tip - 1, 0, IRON2);
                        Set(bx, tip - 1, -1, IRON2);
                    }
                    B(barL, ySp, -1, cxs + 1, ySp + 1, 0, IRON2);
                    double r1 = Math.Min(hh * 0.14, (barL - x0 - 3) / 2.0);
                    if (r1 >= 1.5) Volute(barL + 0.5 - r1, ySp + 0.5, r1, 0, 1.1, -1, IRON2);
                    double rv = Math.Min(hh * 0.13, (cxs - x0 - 10) / 2.0);
                    if (rv >= 1.5)
                    {
                        double vx = x0 + 3.5 + rv;
                        Volute(vx, yb + hh * 0.5, rv, -Math.PI / 2, 1.2, 1, IRON2);
                        Volute(vx, yb + hh * 0.8, rv * 0.85, Math.PI / 2, 1.2, -1, IRON2);
                        Curve(q => Bez(vx, yb + hh * 0.5 - rv, vx - rv * 1.2, yb + hh * 0.65, vx, yb + hh * 0.8 + rv * 0.85, q), 0, 1,IRON2);
                        LeafDot((int)vx + 1, (int)(yb + hh * 0.66));
                        LeafDot((int)vx - 1, (int)(yb + hh * 0.34));
                    }
                    mir = NoMir; curveZ = 0;
                    break;
                }
            case PEACOCK:
                {
                    // a low band of short bars, then a fan of curved rays from the bottom centre, each ending
                    // in an outward curl; the rays near the posts are the tallest
                    int tt = MinTop(top, x0, x1), w = x1 - x0;
                    int b2 = y0 + GeneratorTools.Clamp((tt - y0) / 6, 3, 6);
                    for (int x = x0; x < x1; x++)
                    {
                        Set(x, y0, 0, IRON); Set(x, b2, 0, IRON);
                        if (Mod(x - x0, 3) == 1) B(x, y0, 0, x + 1, b2, 1, IRON);
                    }
                    int h = tt - b2;
                    if (h < 10 || w < 10) break;
                    mir = x0 + x1 - 1;
                    int stemX = x0 + (w - 1) / 2;
                    double cx = x0 + w / 2.0;
                    int sTop = b2 + (int)(h * 0.5);
                    B(stemX, b2, 0, stemX + 1, sTop, 1, IRON);
                    B(stemX - 1, sTop, 0, stemX + 2, sTop + 1, 1, IRON2);
                    Set(stemX, sTop + 1, 0, IRON2); Set(stemX, sTop + 2, 0, IRON2);
                    int nr = GeneratorTools.Clamp(w / 7, 3, 8);
                    for (int i = 1; i <= nr; i++)
                    {
                        double f = i / (double)nr, r = 1.6 + f * 2.2;
                        // ray ends spread by angle from the vertical, out to the edges of the panel
                        double th = f * 72 * Math.PI / 180, sn = Math.Sin(th), cs = Math.Cos(th);
                        double L = Math.Min((h - 2 * r - 3) / Math.Max(cs, 0.05), (w / 2.0 - 2 * r - 2) / Math.Max(sn, 0.05));
                        double ex = stemX + 0.5 - L * sn, ey = b2 + 0.5 + L * cs;
                        // nearly straight rays fanning out from the base, bowed slightly upward
                        Curve(q => Bez(stemX + 0.5, b2 + 0.5, stemX + 0.5 + (ex - stemX - 0.5) * 0.3, b2 + (ey - b2) * 0.8, ex, ey, q), 0, 1, IRON);
                        Volute(ex - r, ey, r, 0, 1.1, 1, IRON);
                    }
                    mir = NoMir;
                    break;
                }
            case CRAFTSMAN:
                {
                    int tt = MinTop(top, x0, x1);
                    if (!gate)
                    {
                        // bottom rail, square lattice, top rail and a cap board
                        B(x0, y0, -1, x1, y0 + 2, 1, RAIL);
                        B(x0, tt - 4, -1, x1, tt - 2, 1, RAIL);
                        B(x0, tt - 2, -2, x1, tt, 2, POSTCAP);
                        for (int x = x0; x < x1; x++)
                            for (int y = y0 + 2; y < tt - 4; y++)
                                if (Mod(x - x0, 4) == 1 || Mod(y - y0 - 2, 4) == 3) Set(x, y, 0, BOARD);
                        break;
                    }
                    // gate: frame, vertical slats, a top panel with small square windows
                    for (int x = x0; x < x1; x++)
                        if (x - x0 < 2 || x1 - x <= 2) B(x, y0, -1, x + 1, tt, 1, RAIL);
                    B(x0, y0, -1, x1, y0 + 2, 1, RAIL);
                    B(x0, tt - 2, -1, x1, tt, 1, RAIL);
                    int band = GeneratorTools.Clamp((tt - y0) / 5, 4, 7), yb = tt - 2 - band;
                    if (yb - 2 - y0 < 4) break;
                    B(x0, yb - 2, -1, x1, yb, 1, RAIL);
                    B(x0 + 2, yb, 0, x1 - 2, tt - 2, 1, BOARD2);
                    int nw = GeneratorTools.Clamp((x1 - x0 - 4) / 8, 1, 3), wy = yb + (band - 2) / 2;
                    for (int i = 0; i < nw; i++)
                    {
                        int wx = x0 + 2 + (x1 - x0 - 4) * (2 * i + 1) / (2 * nw) - 1;
                        B(wx, wy, 0, wx + 2, wy + 2, 1, 0);
                    }
                    for (int x = x0 + 2; x < x1 - 2; x++)
                        if (Mod(x - x0 - 2, 3) < 2) B(x, y0 + 2, 0, x + 1, yb - 2, 1, BOARD);
                    break;
                }
            default: // glass
                for (int x = x0; x < x1; x++)
                {
                    int tt = top(x);
                    bool side = x - x0 < 1 || x1 - x <= 1;
                    if (side) { B(x, y0, -1, x + 1, tt, 1, IRON); continue; }
                    B(x, y0, -1, x + 1, y0 + 2, 1, IRON);
                    B(x, tt - 2, -1, x + 1, tt, 1, IRON);
                    B(x, y0 + 2, 0, x + 1, tt - 2, 1, GLASS);
                }
                break;
        }
    }

    void Outline(int x0, int x1, int y0, int y1, int z, int w)
    {
        B(x0, y0, z, x1, y0 + w, z + 1, CONC2);
        B(x0, y1 - w, z, x1, y1, z + 1, CONC2);
        B(x0, y0, z, x0 + w, y1, z + 1, CONC2);
        B(x1 - w, y0, z, x1, y1, z + 1, CONC2);
    }

    /// <summary>One-voxel circle in the fence plane (z = 0).</summary>
    void Ring(double cx, double cy, double r, byte c)
    {
        for (int x = (int)Math.Floor(cx - r - 1); x <= (int)Math.Ceiling(cx + r + 1); x++)
            for (int y = (int)Math.Floor(cy - r - 1); y <= (int)Math.Ceiling(cy + r + 1); y++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                if (Math.Abs(Math.Sqrt(dx * dx + dy * dy) - r) < 0.55) Set(x, y, 0, c);
            }
    }

    /// <summary>Round medallion: outer ring, gilded inner ring, a gilded rosette with arms to the rim.</summary>
    void Medallion(double cx, double cy, int R)
    {
        for (int x = (int)Math.Floor(cx - R - 1); x <= (int)Math.Ceiling(cx + R + 1); x++)
            for (int y = (int)Math.Floor(cy - R - 1); y <= (int)Math.Ceiling(cy + R + 1); y++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy, d = Math.Sqrt(dx * dx + dy * dy);
                if (d < R + 0.5) Set(x, y, 0, 0);
                if (d <= R && (Math.Abs(dx) <= 0.5 || Math.Abs(dy) <= 0.5)) Set(x, y, 0, d < R - 2.5 ? IRON2 : IRON);
                else if (d <= R - 3 && Math.Abs(Math.Abs(dx) - Math.Abs(dy)) <= 0.5 && d >= 1) Set(x, y, 0, IRON2);
            }
        Ring(cx, cy, R, IRON);
        if (R >= 6) Ring(cx, cy, R - 2, IRON2);
        Ring(cx, cy, 1.2, IRON2);
    }

    static double[] Bez(double ax, double ay, double bx, double by, double cx, double cy, double t)
    {
        double u = 1 - t;
        return new[] { u * u * ax + 2 * u * t * bx + t * t * cx, u * u * ay + 2 * u * t * by + t * t * cy };
    }

    /// <summary>Face-connected 1-voxel curve in the plane z = curveZ; f(t) gives continuous (x, y).</summary>
    void Curve(Func<double, double[]> f, double t0, double t1, byte c)
    {
        double len = 0;
        double[] q0 = f(t0);
        for (int i = 1; i <= 48; i++)
        {
            var q = f(t0 + (t1 - t0) * i / 48);
            len += Math.Abs(q[0] - q0[0]) + Math.Abs(q[1] - q0[1]);
            q0 = q;
        }
        int n = Math.Max(8, (int)(len * 4));
        int px = 0, py = 0;
        bool first = true;
        for (int i = 0; i <= n; i++)
        {
            var q = f(t0 + (t1 - t0) * i / n);
            int ix = (int)Math.Floor(q[0]), iy = (int)Math.Floor(q[1]);
            if (!first && ix == px && iy == py) continue;
            if (!first && ix != px && iy != py) Set(ix, py, curveZ, c);
            Set(ix, iy, curveZ, c);
            px = ix; py = iy; first = false;
        }
    }

    /// <summary>Scroll: starts on radius r0 at angle a0 and winds inward (dir +1 = counter-clockwise).</summary>
    void Volute(double cx, double cy, double r0, double a0, double turns, int dir, byte c, double rEnd = 0.3)
    {
        Curve(t =>
        {
            double r = r0 * (1 - (1 - rEnd) * t), a = a0 + dir * t * turns * 2 * Math.PI;
            return new[] { cx + r * Math.Cos(a), cy + r * Math.Sin(a) };
        }, 0, 1, c);
    }

    /// <summary>Gilded flower: a disc with five notches and a dark centre.</summary>
    void Flower(double cx, double cy, double r)
    {
        for (int x = (int)Math.Floor(cx - r - 1); x <= (int)Math.Ceiling(cx + r + 1); x++)
            for (int y = (int)Math.Floor(cy - r - 1); y <= (int)Math.Ceiling(cy + r + 1); y++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy, d = Math.Sqrt(dx * dx + dy * dy);
                if (d > r + 0.3) continue;
                bool notch = r >= 2 && d > r - 0.9 && Math.Abs(Math.Sin(2.5 * Math.Atan2(dy, dx))) < 0.3;
                if (!notch) Set(x, y, curveZ, d < 1.0 ? IRON : IRON2);
            }
    }

    void LeafDot(int x, int y)
    {
        Set(x, y, curveZ, IRON2); Set(x - 1, y, curveZ, IRON2); Set(x + 1, y, curveZ, IRON2);
        Set(x, y - 1, curveZ, IRON2); Set(x, y + 1, curveZ, IRON2);
    }

    /// <summary>Rectangular spiral (Greek key) of 1-voxel lines with 1-voxel gaps in a w x h cell.</summary>
    void SquareSpiral(int ax, int ay, int w, int h, bool flip, byte c)
    {
        int L = 0, R = w - 1, Bo = 0, T = h - 1, x = 0, y = 0;
        Seg(ax, ay, w, flip, x, y, R, y, c); x = R;
        for (int k = 0; k < 12; k++)
        {
            if (T - y < 2) break;
            Seg(ax, ay, w, flip, x, y, x, T, c); y = T;
            if (x - L < 2) break;
            Seg(ax, ay, w, flip, x, y, L, y, c); x = L;
            Bo += 2;
            if (y - Bo < 2) break;
            Seg(ax, ay, w, flip, x, y, x, Bo, c); y = Bo;
            R -= 2;
            if (R - x < 2) break;
            Seg(ax, ay, w, flip, x, y, R, y, c); x = R;
            T -= 2; L += 2;
        }
    }

    void Seg(int ax, int ay, int w, bool flip, int xa, int ya, int xb, int yb, byte c)
    {
        int lo = Math.Min(xa, xb), hi = Math.Max(xa, xb);
        if (flip) { int t = w - 1 - hi; hi = w - 1 - lo; lo = t; }
        B(ax + lo, ay + Math.Min(ya, yb), 0, ax + hi + 1, ay + Math.Max(ya, yb) + 1, 1, c);
    }

    /// <summary>One helix of a razor wire coil running along x.</summary>
    void Coil(int x0, int x1, double cy, double R, int sy, byte c)
    {
        double P = 2 * R + 2;
        int px = 0, py = 0, pz = 0;
        bool first = true;
        for (double t = x0; t < x1; t += 0.25)
        {
            double th = 2 * Math.PI * (t - x0) / P;
            int ix = (int)Math.Floor(t), iy = (int)Math.Round(cy + sy * R * Math.Cos(th)), iz = (int)Math.Round(R * Math.Sin(th));
            if (first) Set(ix, iy, iz, c);
            else if (ix != px || iy != py || iz != pz) Line4(px, py, pz, ix, iy, iz, 1, 1, 1, c);
            px = ix; py = iy; pz = iz; first = false;
        }
    }

    byte LeafCol(int x, int y, int z)
    {
        int k = Hash(x, y, z + 100) % 7;
        return k < 3 ? LEAF1 : k < 5 ? LEAF2 : LEAF3;
    }

    /// <summary>Clipped hedge: a leafy box with rounded top edges and tufts on the faces.</summary>
    void Greenery(int x0, int x1, int y0, int y1, int z0, int z1)
    {
        for (int x = x0; x < x1; x++)
            for (int y = y0; y < y1; y++)
                for (int z = z0; z < z1; z++)
                {
                    int dTop = y1 - 1 - y, dz = Math.Min(z - z0, z1 - 1 - z);
                    if (dTop + dz < 2) continue;
                    Set(x, y, z, LeafCol(x, y, z));
                }
        for (int x = x0; x < x1; x++)
        {
            for (int y = y0; y < y1 - 2; y++)
            {
                if (Hash(x, y, 31) % 4 == 0) Set(x, y, z0 - 1, LeafCol(x, y, z0 - 1));
                if (Hash(x, y, 37) % 4 == 0) Set(x, y, z1, LeafCol(x, y, z1));
            }
            for (int z = z0 + 2; z < z1 - 2; z++)
                if (Hash(x, z, 41) % 4 == 0) Set(x, y1, z, LeafCol(x, y1, z));
        }
    }

    /// <summary>Horizontal disc of radius r around (cx, cz) at height y.</summary>
    void Disc(double cx, double cz, int y, double r, byte c)
    {
        for (int x = (int)Math.Floor(cx - r - 1); x <= (int)Math.Ceiling(cx + r); x++)
            for (int z = (int)Math.Floor(cz - r - 1); z <= (int)Math.Ceiling(cz + r); z++)
            {
                double dx = x + 0.5 - cx, dz = z + 0.5 - cz;
                if (dx * dx + dz * dz <= r * r + 0.3) Set(x, y, z, c);
            }
    }

    // ============================================================== posts

    /// <summary>A post at x [x0, x0 + w); a tall post (pergola) reaches Hp and gets no cap.</summary>
    void Post(int x0, int w, int kind, bool tall = false)
    {
        if (w <= 0 || kind == P_NONE) return;
        int z0 = -w / 2, z1 = z0 + w, x1 = x0 + w;
        int top;
        switch (kind)
        {
            case P_WOOD: case P_LOG: case P_TUBE: case P_CONC: top = H + 2; break;
            case P_METAL: top = H + 1; break;
            case P_CLASSIC: top = H + Math.Max(6, H / 6); break;
            default: top = H + Math.Max(4, H / 8); break;
        }
        if (tall) top = Math.Max(top, Hp);
        switch (kind)
        {
            case P_WOOD: B(x0, 0, z0, x1, top, z1, POST); break;
            case P_LOG:
                B(x0 + 1, 0, z0, x1 - 1, top, z1, POST);
                B(x0, 0, z0 + 1, x1, top, z1 - 1, POST);
                break;
            case P_TUBE:
                B(x0 + 1, 0, z0, x1 - 1, top, z1, IRON);
                B(x0, 0, z0 + 1, x1, top, z1 - 1, IRON);
                break;
            case P_METAL: B(x0, 0, z0, x1, top, z1, IRON); break;
            case P_CONC: B(x0, 0, z0, x1, top, z1, CONC); B(x0 + w / 2, 2, z0, x0 + w / 2 + 1, top - 2, z0 + 1, CONC2); break;
            case P_COLUMN: Column(x0, z0, w, top); break;
            case P_CLASSIC: Pilaster(x0, z0, w, top); break;
            default:
                MasonBox(x0 - 1, 0, z0 - 1, x1 + 1, 3, z1 + 1);
                MasonBox(x0, 3, z0, x1, top - 1, z1);
                B(x0 - 1, top - 1, z0 - 1, x1 + 1, top, z1 + 1, CAPSTONE);
                break;
        }
        if (type == SECURITY && (kind == P_METAL || kind == P_TUBE) && !tall)
        {
            // V-shaped arms that hold the razor wire coil
            int cx = x0 + w / 2, R = GeneratorTools.Clamp(H / 10, 3, 5);
            Line4(cx, top, 0, cx, top + 2 * R + 1, -(R + 2), 1, 1, 1, IRON);
            Line4(cx, top, 0, cx, top + 2 * R + 1, R + 2, 1, 1, 1, IRON);
            return;
        }
        if (tall) return;
        int ck = capKind;
        if (kind == P_LOG && ck == C_PYR) ck = C_NONE;
        Cap(x0, top, z0, w, kind, ck);
    }

    /// <summary>Round brick column: granite block, white base ring, brick shaft with a white band, dentil capital.</summary>
    void Column(int x0, int z0, int w, int top)
    {
        int x1 = x0 + w, z1 = z0 + w;
        double cx = x0 + w / 2.0, cz = z0 + w / 2.0, R = w / 2.0;
        B(x0 - 1, 0, z0 - 1, x1 + 1, 3, z1 + 1, CAPSTONE);
        Disc(cx, cz, 3, R + 0.4, COLW);
        Disc(cx, cz, 4, R, COLW2);
        int s0 = 5, s1 = top - 6;
        int band = s0 + (s1 - s0) * 2 / 3;
        double rs = R - 0.5;
        for (int y = s0; y < s1; y++)
        {
            bool isBand = y == band || y == band + 1;
            double rr = isBand ? R : rs;
            int row = FloorDiv(y - s0, 3), shift = Mod(row, 2) * 2;
            for (int x = (int)Math.Floor(cx - rr - 1); x <= (int)Math.Ceiling(cx + rr); x++)
                for (int z = (int)Math.Floor(cz - rr - 1); z <= (int)Math.Ceiling(cz + rr); z++)
                {
                    double dx = x + 0.5 - cx, dz = z + 0.5 - cz;
                    if (dx * dx + dz * dz > rr * rr + 0.3) continue;
                    byte c;
                    if (isBand) c = COLW;
                    else if (Mod(y - s0, 3) == 2) c = COLW2;
                    else
                    {
                        int u = (int)Math.Floor((Math.Atan2(dz, dx) + Math.PI) * rs);
                        c = Mod(u + shift, 4) == 3 ? COLW2 : Hash(FloorDiv(u + shift, 4), row, 5) % 3 == 0 ? COL2 : COL1;
                    }
                    Set(x, y, z, c);
                }
        }
        Disc(cx, cz, s1, R + 0.3, COLW);
        Disc(cx, cz, s1 + 1, R + 0.6, COLW);
        for (int y = s1 + 2; y < s1 + 4; y++)
            for (int x = (int)Math.Floor(cx - R - 2); x <= (int)Math.Ceiling(cx + R + 1); x++)
                for (int z = (int)Math.Floor(cz - R - 2); z <= (int)Math.Ceiling(cz + R + 1); z++)
                {
                    double dx = x + 0.5 - cx, dz = z + 0.5 - cz, d = Math.Sqrt(dx * dx + dz * dz);
                    if (d <= R + 0.3) Set(x, y, z, COLW);
                    else if (d <= R + 1.3 && Mod((int)Math.Floor((Math.Atan2(dz, dx) + Math.PI) * (R + 1) / 1.5), 2) == 0) Set(x, y, z, COLW2);
                }
        Disc(cx, cz, s1 + 4, R + 1.4, COLW);
        Disc(cx, cz, s1 + 5, R + 1.0, COLW2);
    }

    /// <summary>White classical pilaster: stepped base, fluted shaft over a sunk panel with a gilded diamond, cornice.</summary>
    void Pilaster(int x0, int z0, int w, int top)
    {
        int x1 = x0 + w, z1 = z0 + w;
        B(x0 - 2, 0, z0 - 2, x1 + 2, 3, z1 + 2, COLW2);
        B(x0 - 1, 3, z0 - 1, x1 + 1, 5, z1 + 1, COLW);
        B(x0, 5, z0, x1, top - 5, z1, COLW);
        int ps = 5 + (top - 10) / 3;
        double pu = (w - 1) / 2.0, pv = (7 + ps - 1) / 2.0, hu = Math.Max(1, (w - 7) / 2.0), hv = Math.Max(1, (ps - 10) / 2.0);
        for (int u = 2; u <= w - 3; u++)
            for (int y = 7; y < top - 7; y++)
            {
                if (y >= ps + 2)
                {
                    bool flute = u < w / 2 ? Mod(u, 3) == 0 : Mod(w - 1 - u, 3) == 0;
                    if (flute) PilasterFace(x0, z0, w, u, y, true);
                }
                else if (y < ps)
                {
                    bool border = u == 2 || u == w - 3 || y == 7 || y == ps - 1;
                    if (border) PilasterFace(x0, z0, w, u, y, true);
                    else if (Math.Abs(u - pu) / hu + Math.Abs(y - pv) / hv <= 1) PilasterFace(x0, z0, w, u, y, false);
                }
            }
        B(x0 - 1, top - 5, z0 - 1, x1 + 1, top - 3, z1 + 1, COLW2);
        B(x0 - 2, top - 3, z0 - 2, x1 + 2, top - 1, z1 + 2, COLW);
        B(x0 - 1, top - 1, z0 - 1, x1 + 1, top, z1 + 1, COLW2);
    }

    /// <summary>One cell u (across the face) at height y on all four faces: a groove, or a gilded inlay.</summary>
    void PilasterFace(int x0, int z0, int w, int u, int y, bool groove)
    {
        int x1 = x0 + w - 1, z1 = z0 + w - 1;
        var face = new[] { (x0 + u, z0, x0 + u, z0 + 1), (x0 + u, z1, x0 + u, z1 - 1), (x0, z0 + u, x0 + 1, z0 + u), (x1, z0 + u, x1 - 1, z0 + u) };
        foreach (var f in face)
        {
            if (groove) { Set(f.Item1, y, f.Item2, 0); Set(f.Item3, y, f.Item4, COLW2); }
            else Set(f.Item1, y, f.Item2, IRON2);
        }
    }

    void Cap(int x0, int y, int z0, int w, int kind, int ck)
    {
        int x1 = x0 + w, z1 = z0 + w;
        bool big = w >= 8;
        byte c = kind == P_METAL ? IRON2 : kind == P_TUBE ? IRON : kind == P_PIER ? CAPSTONE : kind == P_CONC ? CONC2
            : kind == P_COLUMN || kind == P_CLASSIC ? COLW : POSTCAP;
        if (kind == P_PIER && (ck == C_URN || ck == C_OBELISK) && (type == ART || type == PALACE)) c = MASON3;
        switch (ck)
        {
            case C_FLAT:
                if (big) B(x0 - 2, y, z0 - 2, x1 + 2, y + 2, z1 + 2, c);
                else B(x0 - 1, y, z0 - 1, x1 + 1, y + 1, z1 + 1, c);
                break;
            case C_PYR:
                {
                    int yy = y, i = 0;
                    if (big) { B(x0 - 2, y, z0 - 2, x1 + 2, y + 1, z1 + 2, c); yy++; i = -1; }
                    while (true)
                    {
                        int a = x0 + i, b = x1 - i;
                        if (b - a < 1) break;
                        B(a, yy, z0 + i, b, yy + 1, z1 - i, c);
                        yy++; i++;
                        if (b - a <= 2) break;
                    }
                    break;
                }
            case C_BALL:
                {
                    int yy = y;
                    if (big) { B(x0 - 1, y, z0 - 1, x1 + 1, y + 1, z1 + 1, c); yy++; }
                    double r = Math.Max(1.5, w / 3.0);
                    double cx = (x0 + x1) / 2.0, cz = (z0 + z1) / 2.0;
                    int nw = Math.Max(1, w / 4);
                    B((int)Math.Floor(cx) - nw / 2 - (w % 2 == 0 ? 0 : 0), yy, (int)Math.Floor(cz) - nw / 2, (int)Math.Floor(cx) - nw / 2 + Math.Max(1, nw), yy + 1, (int)Math.Floor(cz) - nw / 2 + Math.Max(1, nw), c);
                    double cy = yy + 1 + r;
                    for (int x = (int)(cx - r - 1); x <= (int)(cx + r + 1); x++)
                        for (int yv = yy + 1; yv <= (int)(cy + r + 1); yv++)
                            for (int z = (int)(cz - r - 1); z <= (int)(cz + r + 1); z++)
                            {
                                double dx = x + 0.5 - cx, dy = yv + 0.5 - cy, dz = z + 0.5 - cz;
                                if (dx * dx + dy * dy + dz * dz <= (r + 0.25) * (r + 0.25)) Set(x, yv, z, c);
                            }
                    break;
                }
            case C_LANTERN:
                {
                    int lw = big ? 6 : 4, lh = lw + 1;
                    int lx0 = x0 + (w - lw) / 2, lz0 = z0 + (w - lw) / 2, lx1 = lx0 + lw, lz1 = lz0 + lw;
                    B(lx0 - 1, y, lz0 - 1, lx1 + 1, y + 1, lz1 + 1, IRON2);
                    B(lx0 + 1, y + 1, lz0 + 1, lx1 - 1, y + 1 + lh, lz1 - 1, LAMP);
                    foreach (int x in new[] { lx0, lx1 - 1 })
                        foreach (int z in new[] { lz0, lz1 - 1 }) B(x, y + 1, z, x + 1, y + 1 + lh, z + 1, IRON2);
                    int yy = y + 1 + lh;
                    for (int i = -1; lx1 - i - (lx0 + i) >= 1; i++)
                    {
                        B(lx0 + i, yy, lz0 + i, lx1 - i, yy + 1, lz1 - i, IRON2);
                        yy++;
                        if (lx1 - i - (lx0 + i) <= 2) break;
                    }
                    break;
                }
            case C_URN:
                {
                    // round vase on a square foot: radius per row as a fraction of the half width
                    double R = Math.Max(1.5, w / 2.0 - (big ? 1 : 0.5));
                    double cx = (x0 + x1) / 2.0, cz = (z0 + z1) / 2.0;
                    int yy = y;
                    if (big) { B(x0 - 1, y, z0 - 1, x1 + 1, y + 1, z1 + 1, c); yy++; }
                    int sq = Math.Max(2, (int)(R * 1.4) / 2 * 2);
                    B((int)(cx - sq / 2.0), yy, (int)(cz - sq / 2.0), (int)(cx - sq / 2.0) + sq, yy + 1, (int)(cz - sq / 2.0) + sq, c);
                    yy++;
                    double[] prof = big ? new[] { 0.35, 0.55, 0.8, 0.95, 1.0, 0.95, 0.75, 0.45, 0.65, 0.3 } : new[] { 0.4, 0.8, 1.0, 0.8, 0.5, 0.7 };
                    foreach (double f in prof)
                    {
                        double r = Math.Max(0.6, R * f);
                        for (int x = (int)Math.Floor(cx - r - 1); x <= (int)Math.Ceiling(cx + r); x++)
                            for (int z = (int)Math.Floor(cz - r - 1); z <= (int)Math.Ceiling(cz + r); z++)
                            {
                                double dx = x + 0.5 - cx, dz = z + 0.5 - cz;
                                if (dx * dx + dz * dz <= r * r + 0.3) Set(x, yy, z, c);
                            }
                        yy++;
                    }
                    break;
                }
            case C_OBELISK:
                {
                    int yy = y;
                    if (big) { B(x0 - 1, y, z0 - 1, x1 + 1, y + 1, z1 + 1, c); yy++; }
                    int s = Math.Max(2, w / 2 / 2 * 2);
                    int i = 0;
                    for (int ww = s; ww >= 2; ww -= 2)
                    {
                        int a = x0 + (w - ww) / 2, za = z0 + (w - ww) / 2;
                        int rows = ww == s ? Math.Max(2, w / 3) : Math.Max(2, w / 4);
                        B(a, yy, za, a + ww, yy + rows, za + ww, c);
                        yy += rows; i++;
                    }
                    Set(x0 + w / 2, yy, z0 + w / 2, c);
                    break;
                }
            case C_SPIKE:
                {
                    int cx = x0 + w / 2, cz = z0 + w / 2;
                    B(x0, y, z0, x1, y + 1, z1, c);
                    Set(cx, y + 1, cz, IRON2);
                    B(cx - 1, y + 2, cz, cx + 2, y + 3, cz + 1, IRON2);
                    B(cx, y + 2, cz - 1, cx + 1, y + 3, cz + 2, IRON2);
                    Set(cx, y + 3, cz, IRON2);
                    Set(cx, y + 4, cz, IRON2);
                    break;
                }
            case C_GABLE:
                {
                    // two-slope roof with the ridge along the fence
                    int ov = big ? 2 : 1, step = big ? 2 : 1, za = z0 - ov, zb = z1 + ov, yy = y;
                    while (zb - za > 2)
                    {
                        B(x0 - ov, yy, za, x1 + ov, yy + 1, zb, ROOF);
                        yy++; za += step; zb -= step;
                    }
                    if (zb > za) B(x0 - ov, yy, za, x1 + ov, yy + 1, zb, ROOF);
                    break;
                }
            case C_FINIAL:
                {
                    // low hip roof and a forged finial with two loops and a gilded spear
                    int yy = y, i = big ? -2 : -1;
                    while (true)
                    {
                        int a = x0 + i, b = x1 - i;
                        if (b - a < 1) break;
                        B(a, yy, z0 + i, b, yy + 1, z1 - i, ROOF);
                        yy++;
                        if (b - a <= 2) break;
                        i += big ? 2 : 1;
                    }
                    int cx = x0 + w / 2, cz = z0 + w / 2, fh = Math.Max(5, w / 2 + 2);
                    B(cx, yy, cz, cx + 1, yy + fh, cz + 1, IRON);
                    int ym = yy + fh / 2 - 1;
                    foreach (int sx in new[] { -1, 1 })
                    {
                        Set(cx + sx, ym, cz, IRON); Set(cx + 2 * sx, ym, cz, IRON); Set(cx + 2 * sx, ym + 1, cz, IRON);
                        Set(cx + 2 * sx, ym + 2, cz, IRON); Set(cx + sx, ym + 2, cz, IRON);
                    }
                    B(cx - 1, yy + fh, cz, cx + 2, yy + fh + 1, cz + 1, IRON2);
                    Set(cx, yy + fh + 1, cz, IRON2);
                    Set(cx, yy + fh + 2, cz, IRON2);
                    break;
                }
            case C_BUD:
                {
                    // onion bud on a drum (Summer Garden columns)
                    double cx = (x0 + x1) / 2.0, cz = (z0 + z1) / 2.0, R = w / 2.0;
                    byte body = kind == P_COLUMN || kind == P_CLASSIC ? COLW2 : c;
                    double[] prof = { 0.75, 0.75, 0.6, 0.8, 0.92, 0.9, 0.78, 0.6, 0.42, 0.26, 0.14 };
                    int yy = y;
                    for (int i = 0; i < prof.Length; i++) { Disc(cx, cz, yy, Math.Max(0.5, R * prof[i]), i < 2 ? c : body); yy++; }
                    Set((int)Math.Floor(cx), yy, (int)Math.Floor(cz), body);
                    break;
                }
            case C_DOME:
                {
                    double cx = (x0 + x1) / 2.0, cz = (z0 + z1) / 2.0, R = w / 2.0 + (big ? 0.5 : 0);
                    int rows = Math.Max(2, (int)Math.Ceiling(R)) + 1;
                    for (int k = 0; k < rows; k++)
                    {
                        double f = k / (double)rows;
                        Disc(cx, cz, y + k, Math.Max(0.5, R * Math.Sqrt(1 - f * f)), c);
                    }
                    break;
                }
        }
    }

    // ============================================================== gates

    int Gate(int x0, int gate, int gwP, int gateTop, int gpw)
    {
        int gt = GateInfill();
        if (gate == 1)
        {
            int w = gateW;
            Func<int, int> top = TopFn(x0, x0 + w, gateTop);
            SwingLeaf(x0 + 1, x0 + w - 1, top, gt, true, wicketOpen);
            Hinge(x0, top);
            Overhead(x0, x0 + w, top, gpw);
            return x0 + w;
        }
        if (gate == 2 || gate == 3)
        {
            int w = gateW;
            Func<int, int> top = TopFn(x0, x0 + w, gateTop);
            int m = x0 + w / 2;
            SwingLeaf(x0 + 1, m, top, gt, true, gateOpen);
            SwingLeaf(m + 1, x0 + w - 1, top, gt, false, gateOpen);
            Hinge(x0, top);
            Hinge(x0 + w - 1, top);
            Overhead(x0, x0 + w, top, gpw);
            int x = x0 + w;
            if (gate == 3)
            {
                Post(x, gpw, GatePostKind(), over == O_PERGOLA);
                x += gpw;
                int ww = GeneratorTools.Clamp(H / 2 + 6, 14, 24);
                Func<int, int> top2 = TopFn(x, x + ww, gateTop);
                SwingLeaf(x + 1, x + ww - 1, top2, gt, false, wicketOpen);
                Hinge(x + ww - 1, top2);
                x += ww;
            }
            return x;
        }
        // sliding gate: the leaf runs on a beam behind the posts, the beam sticks out past the next post
        {
            int w = gateW;
            Func<int, int> top = TopFn(x0, x0 + w, 0);
            zShift = gpw / 2 + 3;
            int off = (int)Math.Round(gateOpen * w);
            Leaf(x0 - 2 + off, x0 + w + 2 + off, y => top(y - off), gt, true, 3);
            int tail = w / 2;
            B(x0 - 2, 1, -1, x0 + w + tail, 3, 2, IRON);
            foreach (int rx in new[] { x0 + w + 3, x0 + w + tail - 5 })
            {
                B(rx, 0, -2, rx + 3, 1, 3, HINGE);
                Set(rx + 1, 1, -2, HINGE);
            }
            zShift = 0;
            return x0 + w;
        }
    }

    /// <summary>Queues what stands over the opening [a, b) (drawn after the posts so they don't cut it).</summary>
    void Overhead(int a, int b, Func<int, int> top, int gpw)
    {
        if (over == O_NONE) return;
        int maxTop = H;
        for (int x = a; x < b; x++) maxTop = Math.Max(maxTop, top(x));
        int o = over;
        pending += () =>
        {
            if (o == O_CREST) Crest(a, b, maxTop);
            else if (o == O_PERGOLA) Pergola(a - gpw, b + gpw, gpw);
            else GreenArch(a - gpw, b + gpw, gpw, maxTop);
        };
    }

    /// <summary>Forged crest over the gate: side bars, base bar, gilded arch, scrolls, a medallion and a finial.</summary>
    void Crest(int a, int b, int yb)
    {
        int w = b - a;
        if (w < 8) return;
        int ch = Math.Max(6, w / 3);
        B(a, H - 2, 0, a + 1, yb, 1, IRON);
        B(b - 1, H - 2, 0, b, yb, 1, IRON);
        B(a, yb, 0, b, yb + 2, 1, IRON);
        Func<double, double[]> arc = t => new[] { a + 0.5 + t * (w - 1), yb + 1.5 + (ch - 2) * Math.Sin(Math.PI * t) };
        Curve(arc, 0, 1, IRON);
        Curve(t => { var q = arc(t); return new[] { q[0], q[1] + 1 }; }, 0, 1, IRON2);
        int stemX = a + (w - 1) / 2;
        int peak = (int)Math.Floor(yb + 1.5 + ch - 2);
        int mR = Math.Max(2, Math.Min((ch - 4) / 3, w / 10));
        double mcx = a + w / 2.0, mcy = yb + 3 + mR;
        mir = a + b - 1;
        B(stemX, yb + 2, 0, stemX + 1, peak, 1, IRON);
        double R = Math.Min((ch - 4) * 0.35, (w / 2.0 - mR - 2) / 2.2);
        if (R >= 2)
        {
            Volute(mcx - mR - 0.5 - R, mcy, R, 0, 1.15, 1, IRON);
            double R2 = R * 0.6;
            Volute(a + 1.5 + R2, yb + 2.5 + R2, R2, Math.PI, 1.1, -1, IRON);
            Flower(mcx - mR - 0.5 - R, mcy, Math.Max(1.2, R * 0.3));
        }
        B(stemX - 1, peak + 2, 0, stemX + 1, peak + 3, 1, IRON2);
        mir = NoMir;
        Set(stemX, peak + 2, 0, IRON2);
        for (int y = peak + 3; y <= peak + 5; y++) { Set(stemX, y, 0, IRON2); Set(a + b - 1 - stemX, y, 0, IRON2); }
        Medallion(mcx, mcy, mR);
    }

    /// <summary>Wooden pergola on the two tall gate posts: two beams along the fence, rafters across.</summary>
    void Pergola(int sx0, int sx1, int gpw)
    {
        int zf = -gpw / 2, zb = zf + gpw, ov = Math.Max(4, gpw);
        int ya = Hp - 4, yt = Hp;
        foreach (int z in new[] { zf - 2, zb })
        {
            B(sx0 - ov, ya, z, sx1 + ov, yt, z + 2, POST);
            foreach (int ex in new[] { sx0 - ov, sx1 + ov - 1 })
            {
                int inn = ex == sx0 - ov ? 1 : -1;
                B(ex, ya, z, ex + 1, ya + 2, z + 2, 0);
                B(ex + inn, ya, z, ex + inn + 1, ya + 1, z + 2, 0);
            }
        }
        int len = sx1 - sx0 + 2 * ov - 4;
        int nr = Math.Max(2, len / 6 + 1);
        for (int i = 0; i < nr; i++)
        {
            int x = sx0 - ov + 1 + (len - 0) * i / (nr - 1);
            B(x, yt, zf - 6, x + 2, yt + 3, zb + 6, RAIL);
            B(x, yt, zf - 6, x + 2, yt + 1, zf - 5, 0);
            B(x, yt, zb + 5, x + 2, yt + 1, zb + 6, 0);
        }
    }

    /// <summary>Leafy arch over the gate, standing on the gate posts.</summary>
    void GreenArch(int sx0, int sx1, int gpw, int ys)
    {
        double cx = (sx0 + sx1) / 2.0, ri = (sx1 - sx0) / 2.0 - gpw, ro = (sx1 - sx0) / 2.0 + 1;
        int legY = H / 2;
        for (int x = sx0 - 1; x <= sx1; x++)
            for (int y = legY; y <= ys + (int)ro + 1; y++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - ys, d2 = dx * dx + dy * dy;
                bool inArch = dy >= 0 ? d2 <= ro * ro && d2 >= ri * ri : Math.Abs(dx) >= ri && Math.Abs(dx) <= ro;
                if (!inArch) continue;
                for (int z = -5; z < 5; z++) Set(x, y, z, LeafCol(x, y, z));
                if (Hash(x, y, 51) % 3 == 0) Set(x, y, -6, LeafCol(x, y, -6));
                if (Hash(x, y, 53) % 3 == 0) Set(x, y, 5, LeafCol(x, y, 5));
            }
    }

    Func<int, int> TopFn(int x0, int x1, int kind)
    {
        if (kind == 0) return x => H;
        double cx = (x0 + x1 - 1) / 2.0, hw = Math.Max(1, (x1 - x0) / 2.0);
        double rise = Math.Max(2, (x1 - x0) / 6.0);
        return x =>
        {
            double u = Math.Min(1, Math.Abs(x - cx) / hw);
            double a = Math.Sqrt(1 - u * u);
            return H + (int)Math.Round(kind == 1 ? rise * a : rise * (1 - a));
        };
    }

    /// <summary>
    /// A leaf opened by a fraction of 90° around its hinge: drawn closed into a scratch shape, then every
    /// cell around the swung position samples the closed leaf (inverse rotation), so no holes appear.
    /// The axis is the leaf's hinge edge on the side it swings to.
    /// </summary>
    void SwingLeaf(int a, int b, Func<int, int> top, int gt, bool hingeLow, double open)
    {
        if (open <= 0.001) { Leaf(a, b, top, gt, hingeLow); return; }
        GeneratedShape keep = sh, tmp = GeneratedShape.Sparse();
        sh = tmp;
        Leaf(a, b, top, gt, hingeLow);
        sh = keep;
        if (!tmp.TryGetBounds(out int mnx, out int mny, out int mnz, out int mxx, out int mxy, out int mxz)) return;
        double th = open * Math.PI / 2, c = Math.Cos(th), s = Math.Sin(th);
        int sx = hingeLow ? 1 : -1, sz = swingOut ? -1 : 1;
        double hx = hingeLow ? a : b, hz = swingOut ? -1 : 1;
        double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
        foreach (int cxr in new[] { mnx, mxx + 1 })
            foreach (int czr in new[] { mnz, mxz + 1 })
            {
                double u = sx * (cxr - hx), v = czr - hz;
                double X = hx + sx * (u * c - sz * v * s), Z = hz + sz * u * s + v * c;
                minX = Math.Min(minX, X); maxX = Math.Max(maxX, X); minZ = Math.Min(minZ, Z); maxZ = Math.Max(maxZ, Z);
            }
        for (int X = (int)Math.Floor(minX) - 1; X <= (int)Math.Ceiling(maxX) + 1; X++)
            for (int Z = (int)Math.Floor(minZ) - 1; Z <= (int)Math.Ceiling(maxZ) + 1; Z++)
            {
                double dxp = sx * (X + 0.5 - hx), dzp = Z + 0.5 - hz;
                double u = c * dxp + sz * s * dzp, v = -sz * s * dxp + c * dzp;
                int ix = (int)Math.Floor(hx + sx * u), iz = (int)Math.Floor(hz + v);
                if (ix < mnx || ix > mxx || iz < mnz || iz > mxz) continue;
                for (int y = mny; y <= mxy; y++)
                {
                    byte col = tmp.Get(ix, y, iz);
                    if (col != 0) sh.Set(X, y, Z, col);
                }
            }
    }

    int GateInfill()
    {
        switch (type)
        {
            case BALUS: case BRICKF: return ART;
            case BRICK: case STONE: return IRONF;
            case CONCRETE: return CORRUGATED;
            case GABION: return SLATS;
            case HEDGE: return PRIVACY;
            default: return type;
        }
    }

    static bool MetalFrame(int t) => t == SLATS || t == CORRUGATED || t == CHAIN || t == MESH || t == IRONF || t == GLASSF || t == ART || t == PALACE || t == LASER
        || t == SECURITY || t == BOWED || t == CASTIRON || t == PEACOCK;
    static bool OpenTopIron(int t) => t == IRONF || t == ART || t == PALACE || t == BOWED || t == CASTIRON || t == PEACOCK;

    /// <summary>One gate leaf in x [a, b): frame + the fence's infill; Z-brace on wooden leaves.</summary>
    void Leaf(int a, int b, Func<int, int> top, int gt, bool hingeLow, int y0 = 1)
    {
        if (b - a < 4) return;
        if (gt == SHEETF || gt == CRAFTSMAN || gt == MEANDER)
            Infill(gt, a, b, y0, top, true);   // these draw their own frame
        else if (MetalFrame(gt))
        {
            bool iron = OpenTopIron(gt);
            for (int x = a; x < b; x++)
            {
                bool side = x - a < 2 || b - x <= 2;
                int tt = top(x);
                if (side) B(x, y0, -1, x + 1, iron ? tt - 4 : tt, 1, IRON);
                else
                {
                    B(x, y0, -1, x + 1, y0 + 2, 1, IRON);
                    if (!iron) B(x, tt - 2, -1, x + 1, tt, 1, IRON);
                }
            }
            if (gt == SLATS || gt == GLASSF || gt == LASER) Infill(gt, a + 2, b - 2, y0 + 2, x => top(x) - 2, true);
            else if (iron) Infill(gt, a + 2, b - 2, y0 + 2, top, true);
            else Infill(gt, a + 2, b - 2, y0 + 2, x => top(x) - 2, true);
        }
        else if (gt == RANCH)
        {
            int tt = MinTop(top, a, b);
            B(a, y0, -1, a + 2, tt, 1, RAIL);
            B(b - 2, y0, -1, b, tt, 1, RAIL);
            foreach (int ry in new[] { y0 + 1, (y0 + tt) / 2 - 1, tt - 3 }) B(a, ry, -1, b, ry + 3, 1, RAIL);
            Line4(hingeLow ? a + 2 : b - 4, y0 + 4, -1, hingeLow ? b - 4 : a + 2, tt - 3, -1, 2, 2, 2, BOARD2);
        }
        else
        {
            Infill(gt, a, b, y0, top, true);
            int bz = gt == BOB || gt == WATTLE || gt == BAMBOOF ? 1 : gt == LOUVER || gt == PALISADE ? 3 : 0;
            if (gt == LATTICE) bz = 1;
            int r1 = y0 + 2, r2 = MinTop(top, a, b) - 5;
            B(a, r1, bz, b, r1 + 2, bz + 1, RAIL);
            B(a, r2, bz, b, r2 + 2, bz + 1, RAIL);
            Line4(hingeLow ? a : b - 2, r1 + 2, bz, hingeLow ? b - 2 : a, r2 - 1, bz, 2, 1, 1, RAIL);
        }
        // latch / handle on the free side
        int lx = hingeLow ? b - 2 : a + 1, ly = y0 + (MinTop(top, a, b) - y0) / 2;
        B(lx, ly, -3, lx + 1, ly + 3, -2, HINGE);
        B(lx, ly + 1, -2, lx + 1, ly + 2, -1, HINGE);
    }

    /// <summary>Hinge knuckles filling the gap column x between a leaf and its post.</summary>
    void Hinge(int x, Func<int, int> top)
    {
        int h = H - 2;
        foreach (int y in new[] { 1 + h / 5, 1 + h * 4 / 5 - 2 }) B(x, y, -1, x + 1, y + 3, 1, HINGE);
    }

    // ============================================================== masonry

    void MasonBox(int x0, int y0, int z0, int x1, int y1, int z1)
    {
        for (int x = x0; x < x1; x++)
            for (int y = y0; y < y1; y++)
                for (int z = z0; z < z1; z++)
                {
                    bool fx = z == z0 || z == z1 - 1, fz = x == x0 || x == x1 - 1;
                    if (!fx && !fz && y != y1 - 1) { Set(x, y, z, MORTAR); continue; }
                    Set(x, y, z, MasonAt(fx ? x : z, y));
                }
    }

    byte MasonAt(int u, int y)
    {
        switch (masonPattern)
        {
            case 0:
                {
                    if (Mod(y, 3) == 2) return MORTAR;
                    int row = FloorDiv(y, 3), shift = Mod(row, 2) * 3;
                    if (Mod(u + shift, 7) == 6) return MORTAR;
                    return Hash(FloorDiv(u + shift, 7), row, 9) % 4 == 0 ? MASON3 : MASON;
                }
            case 1:
                {
                    if (Mod(y, 5) == 4) return MORTAR;
                    int row = FloorDiv(y, 5), shift = Hash(row, 1, 4) % 9;
                    if (Mod(u + shift, 9) == 8) return MORTAR;
                    int k = Hash(FloorDiv(u + shift, 9), row, 3) % 3;
                    return k == 0 ? MASON3 : k == 1 ? MASON : CAPSTONE;
                }
            case 3:
                {
                    // split-face blocks: long blocks with a rough face of mixed tones
                    if (Mod(y, 5) == 4) return MORTAR;
                    int row = FloorDiv(y, 5), shift = Mod(row, 2) * 5;
                    if (Mod(u + shift, 10) == 9) return MORTAR;
                    int k = Hash(u, y, 11) % 6;
                    return k < 2 ? MASON : k < 4 ? MASON3 : k == 4 ? MASON4 : MASON;
                }
            default:
                if (Mod(y, 16) == 15 || Mod(u, 32) == 31) return MORTAR;
                return MASON;
        }
    }

    // ============================================================== helpers

    void B(int x0, int y0, int z0, int x1, int y1, int z1, byte c)
    {
        if (x1 < x0) { int t = x0; x0 = x1; x1 = t; }
        if (y1 < y0) { int t = y0; y0 = y1; y1 = t; }
        if (z1 < z0) { int t = z0; z0 = z1; z1 = t; }
        sh.FillBox(x0, y0, z0 + zShift, x1, y1, z1 + zShift, c);
        if (mir != NoMir) sh.FillBox(mir - x1 + 1, y0, z0 + zShift, mir - x0 + 1, y1, z1 + zShift, c);
    }

    void Set(int x, int y, int z, byte c)
    {
        sh.Set(x, y, z + zShift, c);
        if (mir != NoMir) sh.Set(mir - x, y, z + zShift, c);
    }

    void Line4(int x0, int y0, int z0, int x1, int y1, int z1, int tx, int ty, int tz, byte c)
    {
        int dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        int n = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz);
        int x = x0, y = y0, z = z0;
        B(x, y, z, x + tx, y + ty, z + tz, c);
        for (int i = 1; i <= n; i++)
        {
            double t = (double)i / n;
            double ex = x0 + dx * t - x, ey = y0 + dy * t - y, ez = z0 + dz * t - z;
            double ax = Math.Abs(ex), ay = Math.Abs(ey), az = Math.Abs(ez);
            if (ax >= ay && ax >= az) x += Math.Sign(ex);
            else if (ay >= az) y += Math.Sign(ey);
            else z += Math.Sign(ez);
            B(x, y, z, x + tx, y + ty, z + tz, c);
        }
    }

    static int Mod(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }
    static int FloorDiv(int a, int m) => (a - Mod(a, m)) / m;
    static int Hash(int a, int b, int c) => (int)(((uint)(a * 73856093) ^ (uint)(b * 19349663) ^ (uint)(c * 83492791)) % 1000003);

    // ============================================================== palette

    void SetPalette(string wood, string metal, string mason)
    {
        int[] w;
        switch (wood)
        {
            case "Weathered": w = new[] { 128, 122, 112 }; break;
            case "Dark": w = new[] { 84, 58, 40 }; break;
            case "White": w = new[] { 226, 224, 216 }; break;
            case "Green": w = new[] { 64, 104, 66 }; break;
            case "RedBrown": w = new[] { 122, 58, 40 }; break;
            default: w = new[] { 154, 112, 70 }; break;
        }
        P(BOARD, Tint(w, 1.0));
        P(BOARD2, Tint(w, 0.8));
        P(RAIL, Tint(w, 0.9));
        P(POST, Tint(w, 0.78));
        P(POSTCAP, Tint(w, 0.62));

        if (metal == "Auto")
            metal = type == CORRUGATED || type == MESH ? "Green" : type == CHAIN || type == GLASSF || type == GABION || type == SECURITY || type == CASTIRON ? "Galvanized"
                : type == LASER ? "Corten" : type == SHEETF || type == PEACOCK ? "Brown" : "Black";
        int[] m;
        switch (metal)
        {
            case "Gold": m = new[] { 190, 154, 60 }; break;
            case "Bronze": m = new[] { 120, 86, 52 }; break;
            case "Corten": m = new[] { 140, 74, 40 }; break;
            case "Green": m = new[] { 53, 136, 60 }; break;
            case "Brown": m = new[] { 96, 62, 42 }; break;
            case "Galvanized": m = new[] { 150, 154, 156 }; break;
            case "Blue": m = new[] { 50, 84, 140 }; break;
            case "Red": m = new[] { 136, 46, 38 }; break;
            case "White": m = new[] { 222, 222, 216 }; break;
            default: m = new[] { 44, 47, 47 }; break;
        }
        bool sheet = type == CORRUGATED || (type == CONCRETE);
        P(SHEET, m);
        P(SHEETB, new[] { 180, 171, 142 });
        P(IRON, sheet && metal != "Black" ? new[] { 79, 81, 76 } : m);
        P(IRON2, metal == "Black" || metal == "Bronze" || (type == SHEETF && metal != "Gold") ? new[] { 196, 160, 64 } : metal == "Gold" ? new[] { 226, 196, 96 } : Tint(m, 1.25));
        if (type == LASER) P(IRON, Tint(m, 0.7));
        if (type == SHEETF) P(IRON, Tint(m, 0.6));
        P(WIRE, m);
        P(ROOF, metal == "Black" ? new[] { 72, 46, 40 } : Tint(m, 0.85));

        if (mason == "Auto")
            mason = type == STONE || type == IRONF || type == SLATS ? "GreyStone" : type == ART || type == PALACE || type == CASTIRON ? "Granite"
                : type == BALUS ? "Marble" : type == BRICKF || type == BOWED ? "Clinker" : type == LASER ? "DarkStone"
                : type == MEANDER ? "SplitBlock" : type == SHEETF ? "SplitSand" : type == PEACOCK ? "Tile" : "RedBrick";
        int[] a, mo, a3, cap, a4 = null;
        switch (mason)
        {
            case "YellowBrick": a = new[] { 206, 166, 98 }; mo = new[] { 176, 160, 134 }; a3 = new[] { 190, 146, 82 }; cap = new[] { 196, 192, 182 }; masonPattern = 0; break;
            case "SplitBlock": a = new[] { 130, 128, 122 }; mo = new[] { 84, 82, 78 }; a3 = new[] { 112, 110, 104 }; a4 = new[] { 148, 146, 140 }; cap = new[] { 158, 156, 150 }; masonPattern = 3; break;
            case "SplitSand": a = new[] { 206, 182, 124 }; mo = new[] { 150, 128, 88 }; a3 = new[] { 186, 160, 102 }; a4 = new[] { 224, 202, 146 }; cap = new[] { 214, 200, 164 }; masonPattern = 3; break;
            case "Tile": a = new[] { 126, 82, 68 }; mo = new[] { 90, 62, 52 }; a3 = new[] { 142, 96, 80 }; cap = new[] { 170, 160, 150 }; masonPattern = 2; break;
            case "Granite": a = new[] { 128, 104, 96 }; mo = new[] { 92, 78, 74 }; a3 = new[] { 148, 126, 118 }; cap = new[] { 160, 150, 146 }; masonPattern = 1; break;
            case "Marble": a = new[] { 228, 226, 220 }; mo = new[] { 196, 194, 188 }; a3 = new[] { 238, 236, 232 }; cap = new[] { 214, 212, 206 }; masonPattern = 2; break;
            case "Clinker": a = new[] { 96, 50, 38 }; mo = new[] { 62, 44, 36 }; a3 = new[] { 112, 60, 44 }; cap = new[] { 74, 70, 66 }; masonPattern = 0; break;
            case "BrownBrick": a = new[] { 98, 70, 54 }; mo = new[] { 76, 51, 35 }; a3 = new[] { 88, 62, 48 }; cap = new[] { 76, 51, 35 }; masonPattern = 0; break;
            case "GreyStone": a = new[] { 114, 110, 95 }; mo = new[] { 86, 84, 74 }; a3 = new[] { 128, 124, 108 }; cap = new[] { 138, 134, 120 }; masonPattern = 1; break;
            case "Sandstone": a = new[] { 196, 170, 120 }; mo = new[] { 160, 138, 98 }; a3 = new[] { 208, 184, 136 }; cap = new[] { 214, 196, 150 }; masonPattern = 1; break;
            case "Concrete": a = new[] { 180, 171, 142 }; mo = new[] { 160, 152, 126 }; a3 = new[] { 190, 182, 154 }; cap = new[] { 196, 188, 160 }; masonPattern = 2; break;
            case "DarkStone": a = new[] { 72, 72, 74 }; mo = new[] { 50, 50, 52 }; a3 = new[] { 86, 86, 88 }; cap = new[] { 98, 98, 100 }; masonPattern = 1; break;
            default: a = new[] { 150, 66, 46 }; mo = new[] { 196, 188, 172 }; a3 = new[] { 132, 56, 40 }; cap = new[] { 120, 118, 112 }; masonPattern = 0; break;
        }
        P(MASON, a); P(MORTAR, mo); P(MASON3, a3); P(CAPSTONE, cap);
        P(MASON4, a4 ?? Tint(a, 1.12));
        P(LEAF1, new[] { 70, 118, 46 });
        P(LEAF2, new[] { 92, 140, 56 });
        P(LEAF3, new[] { 54, 96, 38 });
        P(COL1, new[] { 212, 168, 92 });
        P(COL2, new[] { 188, 140, 72 });
        P(COLW, new[] { 228, 226, 218 });
        P(COLW2, new[] { 186, 184, 176 });
        P(CONC, new[] { 180, 171, 142 });
        P(CONC2, new[] { 194, 186, 158 });
        P(GLASS, new[] { 170, 204, 214 });
        P(STONE1, new[] { 140, 136, 126 });
        P(STONE2, new[] { 112, 108, 100 });
        P(STONE3, new[] { 170, 166, 156 });
        P(BAMBOO, new[] { 178, 170, 96 });
        P(BAMBOOL, new[] { 204, 194, 124 });
        P(BAMBOON, new[] { 130, 120, 64 });
        P(ROPE, new[] { 60, 48, 36 });
        P(LAMP, new[] { 214, 217, 217 });
        P(HINGE, new[] { 36, 36, 38 });
    }

    void P(byte slot, int[] c) => sh.Palette[slot] = new byte[] { (byte)Clamp255(c[0]), (byte)Clamp255(c[1]), (byte)Clamp255(c[2]), 255 };
    static int Clamp255(int v) => v < 0 ? 0 : v > 255 ? 255 : v;
    static int[] Tint(int[] c, double f) => new[] { Clamp255((int)(c[0] * f)), Clamp255((int)(c[1] * f)), Clamp255((int)(c[2] * f)) };
}
