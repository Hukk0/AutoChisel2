using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using ActionConsumable = Vintagestory.API.Common.ActionConsumable;

namespace AutomaticChiselling;

/// <summary>
/// "Builder" tab: what Start does — break the extra blocks, place whole blocks, then chisel. Speeds are in
/// Settings, the model's materials (palette, switching off, replacing) in the Colours window of the Models tab,
/// conversion in its own tab.
/// </summary>
public partial class ModelBrowserDialog
{
    public const int TAB_BUILDER = 6;

    /// <summary>The model that is loaded in the world (null when none).</summary>
    public Func<VoxelsStorage> GetActiveStorage;

    /// <summary>True while breaking, building or chiselling runs.</summary>
    public Func<bool> IsRunActive;

    /// <summary>The loaded model's material rules or mapping changed: rebuild its preview.</summary>
    public Action OnMaterialRulesChanged;

    public Action OnToggleBlockProjection;

    public Func<bool> IsBlockProjectionVisible;

    /// <summary>Blocks / chisel form of the projection switched.</summary>
    public Action OnProjectionModeChanged;

    /// <summary>A schematic was imported: make the new model the loaded one.</summary>
    public Action<VoxelsStorage, MaterialMapping> OnModelImported;

    private float lastBuilderScroll;

    private static readonly double[] NoteColor = new double[4] { 0.65, 0.75, 0.85, 0.85 };

    private void OnBuilderScrollChanged(float value)
    {
        lastBuilderScroll = value;
        GuiElementContainer c = base.SingleComposer?.GetContainer("builder-content");
        if (c != null)
        {
            c.Bounds.fixedY = 3f - value;
            c.Bounds.CalcWorldBounds();
        }
    }

    private int BuildBuilderTab(GuiComposer comp)
    {
        GuiElementContainer container = comp.GetContainer("builder-content");
        ModSettings s = ModSettings.Instance;
        const double X = TabLeft;
        const double Right = TabRight;
        double y = TabTextTop;
        CairoFont head = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
        CairoFont label = CairoFont.WhiteSmallishText();
        CairoFont note = CairoFont.WhiteDetailText().WithColor(NoteColor);
        string lBreak = Lang.T("Breaking extra blocks");
        string lBuild = Lang.L("Builder", "Строитель");
        string lPlace = Lang.L("Place other blocks (stairs, doors…)", "Ставить остальные блоки (ступени, двери…)");
        string lFill = Lang.L("Fill positions without a material", "Заливать позиции без материала");
        string lExact = Lang.L("Exact turn of materials", "Точный поворот материалов");
        string lMixed = Lang.L("Use cut and mixed chisel blocks", "Брать подрезанные и смешанные чизл-блоки");
        string lThen = Lang.L("Chisel after building", "Чизлить после стройки");
        string lShapes = Lang.L("Projection as chisel shapes", "Проекция чизл-формой");
        string lRepair = Lang.L("Repair the chisel with fire clay", "Чинить зубило огнеупорной глиной");
        string lProtect = Lang.L("Don't let the chisel break", "Не давать сломать зубило");
        string lHard = Lang.L("Chisel too hard blocks, then break them", "Чизлить блоки не по тиру и ломать");
        string lShare = Lang.L("Shared build: parts", "Общая стройка: частей");
        string lMyPart = Lang.L("My part (1 = bottom)", "Моя часть (1 = низ)");
        string lDirection = Lang.L("Direction", "Направление");
        double shareValW = ValueBoxW("16", Lang.T("OFF"));
        // The rows of the shared build follow each other without notes between them: one column for the three.
        double ctrlX = ControlColumn(X, Right, Math.Max(StepperW(shareValW), ValueButtonW(ShareByText(false), ShareByText(true))), (lShare, head, 0.0), (lMyPart, label, 0.0), (ShareByLabel, label, 0.0));
        y += AddWrapped(container, Lang.L(
            "Start runs the phases that are on, one after another:\n1. Break the blocks inside the model's box that are not part of it.\n2. Place one whole block at every model position.\n3. Chisel the shape and the other materials.\nSpeeds and the server-lag pause are in Settings.",
            "Старт выполняет включённые фазы по очереди:\n1. Ломает блоки в коробке модели, которые не входят в модель.\n2. Ставит целый блок в каждую позицию модели.\n3. Вырезает форму и добавляет остальные материалы.\nСкорости и пауза при лагах сервера — в Настройках."), X, y, Right - X, label) + 18.0;

        // ---- sharing the build between players
        y += AddShareRows(container, y, X, Right, ctrlX, shareValW, lShare, lMyPart, head, label, note) + 18.0;

        // ---- 1. breaking
        ctrlX = InlineX("1. " + lBreak, head, X);
        y += AddRowLabel(container, "1. " + lBreak, X, y, ctrlX, head, Right);
        AddToggle(container, ctrlX, y, s.BreakExtraBlocks, delegate
        {
            s.BreakExtraBlocks = !s.BreakExtraBlocks;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, Lang.T("Before chiselling, the mod breaks every block inside the model's box that is not part of the model (top layer first). Blocks the tool in hand is too weak for, and claimed land, are skipped. Turn off if the area is already clear."), X, y, Right - X, note) + 12.0;
        ctrlX = InlineX(lHard, label, X);
        y += AddRowLabel(container, lHard, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.BreakChiselTooHard, delegate
        {
            s.BreakChiselTooHard = !s.BreakChiselTooHard;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, s.BreakChiselTooHard
            ? Lang.L("ON: a block the tool in hand is too weak for is first made a chisel block with the chisel, then broken — a chisel block needs no mining tier. Only blocks the chisel takes on this server (its \"microblockChiseling\" setting); the others are still skipped.", "ВКЛ: блок, который инструмент в руке не берёт, сначала превращается зубилом в чизл-блок, затем ломается — чизл-блоку тир не нужен. Только блоки, которые зубило берёт на этом сервере (настройка «microblockChiseling»); остальные по-прежнему пропускаются.")
            : Lang.L("OFF: blocks the tool in hand is too weak for are skipped.", "ВЫКЛ: блоки не по тиру пропускаются."), X, y, Right - X, note) + 18.0;

        // ---- 2. building
        ctrlX = InlineX("2. " + lBuild, head, X);
        y += AddRowLabel(container, "2. " + lBuild, X, y, ctrlX, head, Right);
        AddToggle(container, ctrlX, y, s.BuilderEnabled, delegate
        {
            s.BuilderEnabled = !s.BuilderEnabled;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, Lang.L(
            "Places one whole block at every model position — the material with the most voxels there, after your material replacements; stairs and slabs only where nothing else is. While building you see a block projection (like WorldEdit), during chiselling the usual view. Off = chisel only, as before.",
            "Ставит в каждую позицию модели целый блок — материал, которого там больше всего (с учётом ваших замен); ступени и плиты — только там, где другого нет. Во время стройки видна блочная проекция (как в WorldEdit), во время чизла — обычный вид. Выключен = только чизл, как раньше."), X, y, Right - X, note) + 12.0;
        ctrlX = InlineX(lDirection, label, X);
        y += AddRowLabel(container, lDirection, X, y, ctrlX, label, Right);
        AddValueButton(container, ctrlX, y, DirectionText(s.BuildTopDown), DirectionText(!s.BuildTopDown), delegate
        {
            s.BuildTopDown = !s.BuildTopDown;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, (s.BuildTopDown
            ? Lang.L("Building and chiselling start at the top layer. Sand, gravel and blocks the chisel can't work with (doors, torches…) are still placed last, bottom up: they need something to hold them.", "Стройка и чизл начинаются с верхнего слоя. Песок, гравий и нечизлимые блоки (двери, факелы…) всё равно ставятся в конце и снизу вверх: им нужна опора.")
            : Lang.L("Building and chiselling start at the bottom layer. Sand and gravel are placed last.", "Стройка и чизл начинаются с нижнего слоя. Песок и гравий ставятся в конце."))
            + " " + Lang.L("Extra blocks are always broken from the top. Applies from the next Start.", "Лишние блоки всегда ломаются сверху. Действует со следующего Старта."), X, y, Right - X, note) + 10.0;
        ctrlX = InlineX(lPlace, label, X);
        y += AddRowLabel(container, lPlace, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.BuilderPlaceNonChisel, delegate
        {
            s.BuilderPlaceNonChisel = !s.BuilderPlaceNonChisel;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, Lang.L("Blocks the chisel can't work with (doors, vessels… from an imported schematic) are placed as they are. The chisel phase never touches them.", "Блоки, которые нельзя чизлить (двери, сосуды… из импортированной схемы), ставятся как есть. Фаза чизла их не трогает."), X, y, Right - X, note) + 10.0;
        ctrlX = InlineX(lFill, label, X);
        y += AddRowLabel(container, lFill, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.BuilderFillUnassigned, delegate
        {
            s.BuilderFillUnassigned = !s.BuilderFillUnassigned;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, Lang.L("Positions whose colours have no material get the model's most used material. Off: they are left empty.", "Позиции, цветам которых не назначен материал, получают самый частый материал модели. Выключено: они остаются пустыми."), X, y, Right - X, note) + 10.0;
        ctrlX = InlineX(lMixed, label, X);
        y += AddRowLabel(container, lMixed, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.UseMixedChiselBlocks, delegate
        {
            s.UseMixedChiselBlocks = !s.UseMixedChiselBlocks;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, Lang.L(
            "A chisel block that is cut, or holds several materials, counts as any material it holds — only when no whole block or whole chisel block of that material is left. The builder places it, the chisel phase cuts it to the model; added to a block, it brings all its materials along. Off = only whole single-material chisel blocks count.",
            "Подрезанный чизл-блок или блок из нескольких материалов считается любым своим материалом — только когда целых блоков и целых чизл-блоков этого материала не осталось. Строитель ставит его, фаза чизла обтёсывает по модели; при добавлении в блок он приносит все свои материалы. Выключено = подходят только целые одноматериальные чизл-блоки."), X, y, Right - X, note) + 18.0;

        // ---- 3. chiselling
        ctrlX = InlineX("3. " + lThen, head, X);
        y += AddRowLabel(container, "3. " + lThen, X, y, ctrlX, head, Right);
        AddToggle(container, ctrlX, y, s.BuilderThenChisel, delegate
        {
            s.BuilderThenChisel = !s.BuilderThenChisel;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, s.BuilderThenChisel
            ? Lang.L("ON: after building the chisel phase starts by itself — one Start, one projection placement.", "ВКЛ: после стройки сама начинается фаза чизла — один Старт, одна установка проекции.")
            : Lang.L("OFF: build only. The model stays at its place; turn the builder off and press Start later to chisel it.", "ВЫКЛ: только стройка. Модель остаётся на месте; выключите строитель и нажмите Старт позже, чтобы зачизлить."), X, y, Right - X, note) + 12.0;
        ctrlX = InlineX(lExact, label, X);
        y += AddRowLabel(container, lExact, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.ExactMaterialTurn, delegate
        {
            s.ExactMaterialTurn = !s.ExactMaterialTurn;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, Lang.L(
            "Survival: planks, logs, slabs and stairs always drop facing one way. When the model needs another turn as an added material, chiselling stops and asks for it: place the block that way, click it once with the chisel, pick it up. Off = the carried turn is used: same shape, but the pattern may lie the other way.",
            "Выживание: доски, брёвна, плиты и ступени всегда выпадают одним поворотом. Когда модели нужен другой поворот как добавляемый материал, чизл останавливается и просит его: поставьте блок этой стороной, кликните по нему зубилом один раз и заберите. Выключено = берётся поворот, который есть: форма та же, но узор может лежать иначе."), X, y, Right - X, note) + 12.0;
        ctrlX = InlineX(lRepair, label, X);
        y += AddRowLabel(container, lRepair, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.RepairChisel, delegate
        {
            s.RepairChisel = !s.RepairChisel;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        if (s.RepairChisel)
        {
            y += AddRepairLimits(container, y, X, Right, label);
        }
        int clayUsed = ChiselRepair.ClayFor(s.RepairStartPercent, s.RepairStopPercent);
        y += AddWrapped(container, Lang.L(
            $"When the chisel in hand drops to {s.RepairStartPercent} % durability, chiselling pauses and the chisel is crafted with fire clay in the crafting grid (as by hand) until it is back at about {s.RepairStopPercent} %. The clay fills the whole grid, but one craft uses up only one and removes half of the wear: {s.RepairStartPercent} → {s.RepairStopPercent} % takes {clayUsed} clay. Carry at least 8, with less each clay repairs less. Iron, meteoric iron and steel chisels only. At high speeds the repair starts a little earlier, so that strokes on their way don't break the chisel. No fire clay in the inventory — the repair is skipped and chiselling goes on. The crafting grid must be empty.",
            $"Когда прочность зубила в руке падает до {s.RepairStartPercent} %, чизл приостанавливается и зубило крафтится с огнеупорной глиной в сетке крафта (как вручную), пока не станет около {s.RepairStopPercent} %. Глина занимает всю сетку, но за крафт тратится только одна, и она убирает половину износа: {s.RepairStartPercent} → {s.RepairStopPercent} % — глины нужно {clayUsed}. Держите при себе хотя бы 8: если меньше, каждая чинит слабее. Только железное, метеоритное и стальное зубило. На высокой скорости починка начинается чуть раньше, чтобы удары, которые ещё в пути, не сломали зубило. Нет огнеупорной глины в инвентаре — починка пропускается, чизл продолжается. Сетка крафта должна быть пустой."), X, y, Right - X, note) + 12.0;
        ctrlX = InlineX(lProtect, label, X);
        y += AddRowLabel(container, lProtect, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.RepairChiselProtect, delegate
        {
            s.RepairChiselProtect = !s.RepairChiselProtect;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        int pauseAt = Math.Min(s.RepairStartPercent, (int)Math.Round(ChiselRepair.PauseAt * 100f));
        string protectNote = !s.RepairChiselProtect
            ? Lang.L("OFF: chiselling goes on until the chisel breaks (with repair on: when it can't be repaired).", "ВЫКЛ: чизл идёт, пока зубило не сломается (при включённой починке — если починить нельзя).")
            : s.RepairChisel
                ? Lang.L($"ON: a chisel at {pauseAt} % that can't be repaired (no fire clay, busy crafting grid, a chisel the clay doesn't take) pauses chiselling. Put clay into the inventory or take another chisel — chiselling goes on by itself.", $"ВКЛ: если зубило на {pauseAt} % и починить его нельзя (нет огнеупорной глины, занята сетка крафта, зубило не чинится глиной), чизл встаёт на паузу. Положите глину в инвентарь или возьмите другое зубило — чизл продолжится сам.")
                : Lang.L("ON (repair off): chiselling pauses when the chisel has 5 % left (at least about a second of chiselling). Take another chisel or repair this one — chiselling goes on by itself.", "ВКЛ (починка выключена): чизл встаёт на паузу, когда у зубила остаётся 5 % прочности (не меньше, чем примерно на секунду работы). Возьмите другое зубило или почините это — чизл продолжится сам.");
        y += AddWrapped(container, protectNote, X, y, Right - X, note) + 18.0;

        // ---- projection
        ctrlX = InlineX(lShapes, head, X);
        y += AddRowLabel(container, lShapes, X, y, ctrlX, head, Right);
        AddToggle(container, ctrlX, y, s.ProjectionChiselShapes, delegate
        {
            s.ProjectionChiselShapes = !s.ProjectionChiselShapes;
            s.Save(capi);
            OnProjectionModeChanged?.Invoke();
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, s.ProjectionChiselShapes
            ? Lang.L("ON: every position is drawn with the model's own chisel shape and all its materials, like Schematica's \"chisel form\" — you see the finished model before anything is built.", "ВКЛ: каждая позиция рисуется настоящей чизл-формой модели со всеми её материалами, как «Форма чизел» в Schematica — видно готовую модель ещё до стройки.")
            : Lang.L("OFF: whole blocks — exactly what the builder will place.", "ВЫКЛ: целые блоки — ровно то, что поставит строитель."), X, y, Right - X, note) + 12.0;
        bool shown = IsBlockProjectionVisible?.Invoke() ?? false;
        string projText = shown ? Lang.L("Hide block projection", "Скрыть блочную проекцию") : Lang.L("Show block projection", "Показать блочную проекцию");
        container.Add(new GuiElementTextButton(capi, projText, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            OnToggleBlockProjection?.Invoke();
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(X, y, ButtonW(projText, 260.0), 32.0)));
        y += 38.0;
        y += AddWrapped(container, Lang.L("Shows the loaded model at its confirmed position — whole blocks or chisel shapes, see the switch above (replaced materials included, switched-off ones left out, positions already built right hidden). Shown by itself after confirming the position while the builder is on.", "Показывает загруженную модель на подтверждённой позиции — целыми блоками или чизл-формой, см. переключатель выше (с заменами материалов, без отключённых, уже правильно построенные позиции скрыты). При включённом строителе появляется сама после подтверждения позиции."), X, y, Right - X, note);
        return (int)Math.Ceiling(y + TabEndText);
    }

    /// <summary>"Repair from" and "Repair up to", in percent of durability. Returns the height used.</summary>
    private double AddRepairLimits(GuiElementContainer container, double y0, double X, double Right, CairoFont label)
    {
        ModSettings s = ModSettings.Instance;
        string lFrom = Lang.L("Start the repair at", "Начинать починку при");
        string lTo = Lang.L("Repair up to", "Чинить до");
        double valW = ValueBoxW("95 %");
        double ctrlX = ControlColumn(X, Right, StepperW(valW), (lFrom, label, 0.0), (lTo, label, 0.0));
        double y = y0;
        void Row(string text, int value, int min, int max, Action<int> set)
        {
            void Set(int v)
            {
                set(Math.Clamp(v, min, max));
                s.Save(capi);
                SetupDialog();
            }
            y += AddRowLabel(container, text, X, y, ctrlX, label, Right);
            AddStepper(container, ctrlX, y, valW, value + " %", delegate
            {
                Set((value - 1) / 5 * 5);
                return true;
            }, delegate
            {
                OpenNumberInputPopup(text + ", %", value, min, max, isInt: true, v => Set((int)Math.Round(v)));
                return true;
            }, delegate
            {
                Set((value / 5 + 1) * 5);
                return true;
            });
            y += CtrlH + 6.0;
        }
        // A start above the end moves the end up with it (ModSettings.Clamp).
        Row(lFrom, s.RepairStartPercent, 1, ModSettings.MaxRepairStartPercent, v => s.RepairStartPercent = v);
        Row(lTo, s.RepairStopPercent, s.RepairStartPercent + ModSettings.RepairMinGapPercent, ModSettings.MaxRepairStopPercent, v => s.RepairStopPercent = v);
        return y - y0;
    }

    private static string ShareByLabel => Lang.L("Split by", "Делить");

    private static string ShareByText(bool byBlocks) => byBlocks ? Lang.L("block count", "по числу блоков") : Lang.L("height", "по высоте");

    private static string DirectionText(bool topDown) => topDown ? Lang.L("top down", "сверху вниз") : Lang.L("bottom up", "снизу вверх");

    private static double ValueButtonW(string a, string b) => Math.Max(ButtonW(a, 80.0), ButtonW(b, 80.0));

    /// <summary>Button that shows one of two values and switches to the other; as wide as the longer one.</summary>
    private void AddValueButton(GuiElementContainer container, double x, double y, string value, string other, ActionConsumable onClick)
    {
        container.Add(new FixedSizeTextButton(capi, value, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), onClick, ElementBounds.Fixed(x, y, ValueButtonW(value, other), CtrlH), EnumButtonStyle.Small));
    }

    /// <summary>
    /// "Shared build" rows: how many players share the model, which part is this player's and how it is split,
    /// with every part's layers and block count for the loaded model. Returns the height used.
    /// </summary>
    private double AddShareRows(GuiElementContainer container, double y0, double X, double Right, double ctrlX, double valW, string lShare, string lMyPart, CairoFont head, CairoFont label, CairoFont note)
    {
        ModSettings s = ModSettings.Instance;
        double y = y0;
        void Changed()
        {
            s.Save(capi);
            // The projection shows only this player's part: redraw it.
            OnProjectionModeChanged?.Invoke();
            SetupDialog();
        }
        y += AddRowLabel(container, lShare, X, y, ctrlX, head, Right);
        AddStepper(container, ctrlX, y, valW, s.ShareParts <= 1 ? Lang.T("OFF") : s.ShareParts.ToString(), delegate
        {
            s.ShareParts = Math.Max(1, s.ShareParts - 1);
            s.SharePart = Math.Min(s.SharePart, s.ShareParts);
            Changed();
            return true;
        }, delegate
        {
            OpenNumberInputPopup(lShare, s.ShareParts, 1.0, ModSettings.MaxShareParts, isInt: true, delegate (double v)
            {
                s.ShareParts = Math.Clamp((int)Math.Round(v), 1, ModSettings.MaxShareParts);
                s.SharePart = Math.Min(s.SharePart, s.ShareParts);
                Changed();
            });
            return true;
        }, delegate
        {
            s.ShareParts = Math.Min(ModSettings.MaxShareParts, s.ShareParts + 1);
            Changed();
            return true;
        });
        y += CtrlH + 6.0;
        if (s.ShareParts <= 1)
        {
            y += AddWrapped(container, Lang.L(
                "OFF: you break, build and chisel the whole model. Set 2 or more to share it with other players: the model is cut into that many equal parts, bottom first, and each player takes one.",
                "ВЫКЛ: вы ломаете, строите и чизлите всю модель. Поставьте 2 и больше, чтобы делить её с другими игроками: модель режется на столько равных частей, считая снизу, каждый игрок берёт свою."), X, y, Right - X, note);
            return y - y0;
        }
        y += AddRowLabel(container, lMyPart, X, y, ctrlX, label, Right);
        AddStepper(container, ctrlX, y, valW, s.SharePart.ToString(), delegate
        {
            s.SharePart = Math.Max(1, s.SharePart - 1);
            Changed();
            return true;
        }, delegate
        {
            OpenNumberInputPopup(lMyPart, s.SharePart, 1.0, s.ShareParts, isInt: true, delegate (double v)
            {
                s.SharePart = Math.Clamp((int)Math.Round(v), 1, s.ShareParts);
                Changed();
            });
            return true;
        }, delegate
        {
            s.SharePart = Math.Min(s.ShareParts, s.SharePart + 1);
            Changed();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddRowLabel(container, ShareByLabel, X, y, ctrlX, label, Right);
        AddValueButton(container, ctrlX, y, ShareByText(s.ShareByBlocks), ShareByText(!s.ShareByBlocks), delegate
        {
            s.ShareByBlocks = !s.ShareByBlocks;
            Changed();
            return true;
        });
        y += CtrlH + 6.0;
        string text = (s.ShareByBlocks
            ? Lang.L("Every part has the same number of model blocks, so a part may start and end in the middle of a layer.", "В каждой части одинаковое число блоков модели, поэтому часть может начинаться и кончаться посреди слоя.")
            : Lang.L("Every part has the same number of layers; how many blocks are in them depends on the model.", "В каждой части одинаковое число слоёв; сколько в них блоков — зависит от модели."))
            + "\n" + string.Format(Lang.L(
            "Every player loads the same model at the same place (same rotation, offset, switched-off materials), sets the same number of parts and the same way to split, and picks another part. Breaking, building and chiselling here only touch part {0} of {1}; the projection shows only it. Applies from the next Start.",
            "Каждый игрок загружает ту же модель на то же место (тот же поворот, сдвиг и отключённые материалы), ставит то же число частей и тот же способ деления и выбирает свою часть. Ломка, стройка и чизл здесь касаются только части {0} из {1}; проекция показывает только её. Действует со следующего Старта."), s.SharePart, s.ShareParts);
        VoxelsStorage st = GetActiveStorage?.Invoke();
        // Only a computed model: reading its blocks must not make the dialog wait for the computation.
        ModelPart[] parts = (st != null && st.IsModelReady) ? BuildShare.PartsOf(st, s.ShareParts, s.ShareByBlocks) : null;
        if (parts != null)
        {
            text += "\n" + Lang.L("Loaded model:", "Загруженная модель:");
            for (int k = 1; k <= parts.Length; k++)
            {
                ModelPart p = parts[k - 1];
                string what = (p.Blocks == 0)
                    ? Lang.L("no blocks", "нет блоков")
                    : string.Format(Lang.L("Y {0}, {1} blocks", "Y {0}, блоков: {1}"), (p.MinY == p.MaxY) ? p.MinY.ToString() : (p.MinY + "…" + p.MaxY), p.Blocks);
                text += "\n" + k + ": " + what + ((k == s.SharePart) ? Lang.L("  ← my part", "  ← моя часть") : "");
            }
        }
        y += AddWrapped(container, text, X, y, Right - X, note);
        return y - y0;
    }
}
