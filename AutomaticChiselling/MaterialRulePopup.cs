using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// One material of a model: switch it off, or replace it with another block found by name or code.
/// Opened by clicking a material in the Colours window's "Materials needed" list.
/// </summary>
public class MaterialRulePopup : OneTimeDialog
{
    private const int W = 600;

    private const int Rows = 13;

    private const int RowH = 28;

    private const int ListY = 156;

    private sealed class Entry
    {
        public Block Block;

        public string Name;

        public string Code;

        /// <summary>Lower-case name + code, what the search looks in.</summary>
        public string Hay;
    }

    /// <summary>Every block the chisel can use, built once per world (names in the game's language).</summary>
    private static List<Entry> index;

    /// <summary>Forgets the block list: its blocks hold the world it was built in (and have that world's ids).</summary>
    public static void ClearIndex()
    {
        index = null;
    }

    private readonly string code;

    private readonly string name;

    private readonly int count;

    private readonly MaterialRuleSet rules;

    private readonly List<Entry> suggestions;

    private readonly Action onChanged;

    /// <summary>Picks the block of one model colour instead of editing a material rule.</summary>
    private readonly bool pickMode;

    private readonly Action<string> onPicked;

    private List<Entry> results = new List<Entry>();

    private int offset;

    private string query = "";

    private ElementBounds listBounds;

    public override string ToggleKeyCombinationCode => null;

    /// <summary>Drawn above the model browser and the Colours window it was opened from.</summary>
    public override double DrawOrder => 0.25;

    public MaterialRulePopup(ICoreClientAPI capi, string code, int count, MaterialRuleSet rules, IEnumerable<Block> suggestions, Action onChanged)
        : base(capi)
    {
        this.code = code;
        this.count = count;
        this.rules = rules;
        this.onChanged = onChanged;
        Block b = capi.World.GetBlock(new AssetLocation(code));
        name = (b != null) ? NameOf(capi, b) : code;
        this.suggestions = new List<Entry>();
        HashSet<int> seen = new HashSet<int>();
        if (b != null)
        {
            seen.Add(b.Id);
        }
        foreach (Block s in suggestions)
        {
            if (s != null && s.Id != 0 && s.Code != null && seen.Add(s.Id))
            {
                this.suggestions.Add(MakeEntry(capi, s));
            }
        }
        this.suggestions.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase));
        Search();
        Compose();
    }

    /// <summary>
    /// Block for one colour of the model (a row of the Colours window). <paramref name="onPicked"/> gets the
    /// chosen block code, or null for "not assigned". Suggestions come closest colour first.
    /// </summary>
    public MaterialRulePopup(ICoreClientAPI capi, string title, string currentCode, byte[] colour, IEnumerable<Block> suggestions, Action<string> onPicked)
        : base(capi)
    {
        pickMode = true;
        this.onPicked = onPicked;
        code = currentCode ?? "";
        name = title;
        this.suggestions = new List<Entry>();
        HashSet<int> seen = new HashSet<int>();
        foreach (Block s in suggestions)
        {
            if (s != null && s.Id != 0 && s.Code != null && seen.Add(s.Id))
            {
                this.suggestions.Add(MakeEntry(capi, s));
            }
        }
        if (colour != null)
        {
            var target = BlockColorPicker.Lab(colour[0], colour[1], colour[2]);
            Dictionary<Entry, double> dist = new Dictionary<Entry, double>();
            foreach (Entry e in this.suggestions)
            {
                byte[] c = MaterialColors.Get(capi, e.Block);
                double d = double.MaxValue;
                if (c != null)
                {
                    var lab = BlockColorPicker.Lab(c[0], c[1], c[2]);
                    d = (lab.L - target.L) * (lab.L - target.L) + (lab.a - target.a) * (lab.a - target.a) + (lab.b - target.b) * (lab.b - target.b);
                }
                dist[e] = d;
            }
            this.suggestions.Sort((x, y) => dist[x].CompareTo(dist[y]));
        }
        else
        {
            this.suggestions.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase));
        }
        Search();
        Compose();
    }

    private static string NameOf(ICoreClientAPI capi, Block b)
    {
        try
        {
            string n = b.GetPlacedBlockName(capi.World, null);
            if (!string.IsNullOrWhiteSpace(n))
            {
                return n;
            }
        }
        catch
        {
        }
        return b.Code?.ToString() ?? "?";
    }

    private static Entry MakeEntry(ICoreClientAPI capi, Block b)
    {
        string n = NameOf(capi, b);
        string c = b.Code.ToString();
        return new Entry
        {
            Block = b,
            Name = n,
            Code = c,
            Hay = (n + " " + c).ToLowerInvariant()
        };
    }

    private static List<Entry> Index(ICoreClientAPI capi)
    {
        if (index != null)
        {
            return index;
        }
        List<Entry> list = new List<Entry>();
        foreach (Block b in capi.World.Blocks)
        {
            if (b == null || b.Id == 0 || b.Code == null)
            {
                continue;
            }
            try
            {
                if (b.IsLiquid())
                {
                    continue;
                }
                bool canChisel = b.Attributes?["canChisel"].AsBool(false) == true;
                if (!canChisel && !BlockColorPicker.IsBlockChisellable(capi, b, allowLight: true))
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }
            list.Add(MakeEntry(capi, b));
        }
        list.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase));
        return index = list;
    }

    /// <summary>Empty query: the palette, inventory and model blocks; otherwise every block whose name or code has all the words.</summary>
    private void Search()
    {
        offset = 0;
        string q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length == 0)
        {
            results = suggestions;
            return;
        }
        string[] words = q.Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        List<Entry> found = new List<Entry>();
        foreach (Entry e in Index(capi))
        {
            bool all = true;
            foreach (string w in words)
            {
                if (!e.Hay.Contains(w))
                {
                    all = false;
                    break;
                }
            }
            if (all && !string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase))
            {
                found.Add(e);
            }
        }
        results = found;
    }

    private void Compose()
    {
        if (pickMode)
        {
            ComposePick();
            return;
        }
        MaterialRule rule = rules.Get(code);
        bool disabled = rule?.Disabled ?? false;
        string replace = rule?.ReplaceWith;
        string replaceName = Lang.L("— keep —", "— как есть —");
        if (!string.IsNullOrEmpty(replace))
        {
            Block rb = capi.World.GetBlock(new AssetLocation(replace));
            replaceName = (rb != null) ? NameOf(capi, rb) : replace;
        }
        ElementBounds dlg = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
        int h = ListY + Rows * RowH + 54;
        ElementBounds bg = ElementBounds.Fixed(0.0, 0.0, W, h);
        listBounds = ElementBounds.Fixed(15.0, ListY, W - 30, Rows * RowH);
        CairoFont note = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.65, 0.75, 0.85, 0.9 });
        string title = name.Length > 40 ? name.Substring(0, 39) + "…" : name;
        GuiComposer c = capi.Gui.CreateCompo("autochisel_materialrule", dlg).AddShadedDialogBG(bg).AddDialogTitleBar(Lang.L("Material", "Материал") + " — " + title, delegate
        {
            TryClose();
        })
            .AddStaticText(code + "   ·   " + (disabled ? Lang.L("switched off", "выключен") : string.Format(Lang.L("{0} blocks", "{0} блоков"), count)), note, ElementBounds.Fixed(15.0, 40.0, W - 30, 18.0))
            // Switching off is the right click in the materials list.
            .AddStaticText(Lang.L("Replace with:", "Заменить на:"), CairoFont.WhiteSmallishText(), ElementBounds.Fixed(15.0, 68.0, 140.0, 22.0));
        // Up to the "No replacement" button, when there is one.
        AddChosenName(c, replaceName, string.IsNullOrEmpty(replace) ? W - 15 - 155 : W - 15 - 150 - 10 - 155);
        if (!string.IsNullOrEmpty(replace))
        {
            c.AddSmallButton(Lang.L("No replacement", "Без замены"), delegate
            {
                SetReplacement(null);
                return true;
            }, ElementBounds.Fixed(W - 15 - 150, 64.0, 150.0, 28.0), EnumButtonStyle.Small, "btnNoReplace");
        }
        ComposeSearchAndList(c, note, h);
    }

    /// <summary>Colour row of the Colours window: the block for it, chosen from the list or by search.</summary>
    private void ComposePick()
    {
        string current = Lang.L("— not assigned —", "— не назначен —");
        if (!string.IsNullOrEmpty(code))
        {
            Block cb = capi.World.GetBlock(new AssetLocation(code));
            current = (cb != null) ? NameOf(capi, cb) : code;
        }
        ElementBounds dlg = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
        int h = ListY + Rows * RowH + 54;
        ElementBounds bg = ElementBounds.Fixed(0.0, 0.0, W, h);
        listBounds = ElementBounds.Fixed(15.0, ListY, W - 30, Rows * RowH);
        CairoFont note = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.65, 0.75, 0.85, 0.9 });
        GuiComposer c = capi.Gui.CreateCompo("autochisel_materialrule", dlg).AddShadedDialogBG(bg).AddDialogTitleBar(Lang.L("Colour", "Цвет") + " — " + name, delegate
        {
            TryClose();
        })
            .AddStaticText(Lang.L("Block for this colour of the model. The list starts with the closest colours.", "Блок для этого цвета модели. Сверху — самые близкие по цвету."), note, ElementBounds.Fixed(15.0, 40.0, W - 30, 18.0))
            .AddStaticText(Lang.L("Now:", "Сейчас:"), CairoFont.WhiteSmallishText(), ElementBounds.Fixed(15.0, 68.0, 140.0, 22.0));
        AddChosenName(c, current, W - 15 - 155);
        // Unassigning is the row's "Clear" button in the Colours window.
        ComposeSearchAndList(c, note, h);
    }

    /// <summary>The block chosen now, beside its label; a name too long for the place scrolls under the mouse.</summary>
    private void AddChosenName(GuiComposer c, string text, double width)
    {
        // Level with the 28 high button on the right and the label.
        ElementBounds b = ElementBounds.Fixed(155.0, 64.0, width, 28.0);
        HoverText line = new HoverText(capi, CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold), b, () => b.PointInside(capi.Input.MouseX, capi.Input.MouseY));
        line.SetText(text);
        c.AddInteractiveElement(line, "chosen");
    }

    private void Pick(string newCode)
    {
        Action<string> cb = onPicked;
        TryClose();
        cb?.Invoke(newCode);
    }

    private void ComposeSearchAndList(GuiComposer c, CairoFont note, int h)
    {
        c.AddTextInput(ElementBounds.Fixed(15.0, 100.0, W - 30, 30.0), OnQueryChanged, CairoFont.TextInput(), "search")
            .AddDynamicText("", note, ElementBounds.Fixed(15.0, 134.0, W - 30, 18.0), "found");
        c.AddInset(listBounds, 2);
        CairoFont rowFont = CairoFont.WhiteSmallishText();
        for (int i = 0; i < Rows; i++)
        {
            int row = i;
            c.AddInteractiveElement(new HoverText(capi, rowFont, ElementBounds.Fixed(24.0, ListY + i * RowH, W - 48, RowH), () => RowAt(capi.Input.MouseX, capi.Input.MouseY) == row), "row" + i);
        }
        c.AddSmallButton(Lang.L("Done", "Готово"), delegate
        {
            TryClose();
            return true;
        }, ElementBounds.Fixed(W - 15 - 140, h - 44, 140.0, 32.0), EnumButtonStyle.Normal, "btnDone");
        SingleComposer = c.Compose();
        GuiElementTextInput input = SingleComposer.GetTextInput("search");
        input?.SetPlaceHolderText(Lang.L("Search by name or code…", "Поиск по названию или коду…"));
        input?.SetValue(query, setCaretPosToEnd: true);
        SingleComposer.FocusElement(input?.TabIndex ?? 0);
        FillRows();
    }

    private void OnQueryChanged(string text)
    {
        if (text == query)
        {
            return;
        }
        query = text ?? "";
        Search();
        FillRows();
    }

    private void FillRows()
    {
        if (SingleComposer == null)
        {
            return;
        }
        string replace = pickMode ? code : rules.Get(code)?.ReplaceWith;
        for (int i = 0; i < Rows; i++)
        {
            int k = offset + i;
            string text = "";
            if (k < results.Count)
            {
                Entry e = results[k];
                bool current = string.Equals(e.Code, replace, StringComparison.OrdinalIgnoreCase);
                text = (current ? "> " : "") + e.Name + "   (" + e.Code + ")";
            }
            (SingleComposer.GetElement("row" + i) as HoverText)?.SetText(text);
        }
        string found;
        if ((query ?? "").Trim().Length == 0)
        {
            found = (results.Count == 0)
                ? Lang.L("Type to search every block the chisel can use.", "Введите текст, чтобы искать среди всех блоков, которые можно чизлить.")
                : Lang.L("From the palette and inventory. Search covers all blocks. Click to pick.", "Из палитры и инвентаря. Поиск — по всем блокам. Клик — выбрать.");
        }
        else
        {
            found = string.Format(Lang.L("Found: {0}", "Найдено: {0}"), results.Count) + ((results.Count > Rows) ? Lang.L(" · wheel scrolls", " · прокрутка колесом") : "");
        }
        SingleComposer.GetDynamicText("found")?.SetNewText(found);
    }

    private void SetReplacement(string newCode)
    {
        MaterialRule r = rules.GetOrAdd(code);
        r.ReplaceWith = string.IsNullOrEmpty(newCode) ? null : newCode;
        Changed();
    }

    private void Changed()
    {
        onChanged?.Invoke();
        Compose();
    }

    private int RowAt(double x, double y)
    {
        if (listBounds == null || x < listBounds.absX || x >= listBounds.absX + listBounds.OuterWidth || y < listBounds.absY || y >= listBounds.absY + listBounds.OuterHeight)
        {
            return -1;
        }
        int i = (int)((y - listBounds.absY) / GuiElement.scaled(RowH));
        return (i >= 0 && i < Rows) ? i : -1;
    }

    public override void OnMouseDown(MouseEvent args)
    {
        int i = RowAt(args.X, args.Y);
        if (i >= 0)
        {
            args.Handled = true;
            int k = offset + i;
            if (k < results.Count)
            {
                if (pickMode)
                {
                    Pick(results[k].Code);
                }
                else
                {
                    SetReplacement(results[k].Code);
                }
            }
            return;
        }
        base.OnMouseDown(args);
    }

    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (RowAt(capi.Input.MouseX, capi.Input.MouseY) >= 0 || results.Count > Rows)
        {
            int max = Math.Max(0, results.Count - Rows);
            int step = (args.delta > 0) ? -3 : 3;
            int next = GameMath.Clamp(offset + step, 0, max);
            if (next != offset)
            {
                offset = next;
                FillRows();
            }
            args.SetHandled();
            return;
        }
        base.OnMouseWheel(args);
    }

    public override void OnRenderGUI(float deltaTime)
    {
        base.OnRenderGUI(deltaTime);
        int i = RowAt(capi.Input.MouseX, capi.Input.MouseY);
        if (i >= 0 && offset + i < results.Count)
        {
            double rh = GuiElement.scaled(RowH);
            capi.Render.RenderRectangle((float)listBounds.absX, (float)(listBounds.absY + i * rh), 60f, (float)listBounds.OuterWidth, (float)rh, ColorUtil.ToRgba(60, 140, 180, 255));
        }
    }

    public override bool CaptureAllInputs()
    {
        return true;
    }
}
