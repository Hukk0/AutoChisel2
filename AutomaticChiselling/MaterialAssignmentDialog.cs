using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

public class MaterialAssignmentDialog : OneTimeDialog
{
    private struct SummaryEntry
    {
        public double[] Color;

        /// <summary>The line with its names whole.</summary>
        public string Text;

        /// <summary>The line with its names cut to a width, for when the whole one does not fit (the count stays in sight).</summary>
        public System.Func<CairoFont, double, string> Shorten;

        /// <summary>What the search looks in: names and codes.</summary>
        public string Hay;

        /// <summary>The material (block code); null for the "unassigned" line.</summary>
        public string Code;

        public bool Disabled;

        public int Count;
    }

    private class InventoryBlock
    {
        public string Code;

        public string Name;

        public Block Block;
    }

    private const int DLG_W = 1040;

    private const int ROW_H = 54;

    private const int HEADER_H = 108;

    private const int MAX_INSET_H = 324;

    private const int FOOTER_H = 10;

    private const int PV_SIZE = 300;

    private const int PV_MARGIN = 20;

    private readonly string modelName;

    private readonly List<byte> usedIndices;

    private readonly byte[][] palette;

    private readonly MaterialMapping mapping;

    private Action<MaterialMapping> onUpdated;

    private Action onLoadRequested;

    // Dropped when the window closes: the game keeps closed dialogs around, and with them the whole model.
    private VoxelsStorage storage;

    private List<InventoryBlock> candidates = new List<InventoryBlock>();

    private Dictionary<byte, int> colorBlockCounts = new Dictionary<byte, int>();

    // Counts come from a background job: the model may have to be rebuilt first (a switched-off material),
    // and on a big model that takes seconds. Until it is done the old numbers stay and "…" shows.
    private Dictionary<string, int> materialCounts = new Dictionary<string, int>();

    private int blockTotal;

    private bool countsBusy;

    private readonly JobToken countsToken = new JobToken();

    /// <summary>The model's surface from the last finished count job: drawn (minus switched-off colours) while a rebuild runs.</summary>
    private ModelPreview.SurfaceModel lastSurface;

    /// <summary>Block colours of the preview; rebuilt only when the materials change, not on every drag frame.</summary>
    private byte[][] previewOverride;

    /// <summary>The blocks of <see cref="previewOverride"/>, for the preview with textures.</summary>
    private Block[] previewBlocks;

    private sealed class Counts
    {
        public Dictionary<byte, int> PerIndex;

        public Dictionary<string, int> PerMaterial;

        public int Blocks;

        public ModelPreview.SurfaceModel Surface;
    }

    // Colour rows: only the visible ones exist as elements; scrolling refills them. A model with 200+
    // colours used to build a dropdown with every block per row, which took seconds on the main thread.
    private const int VisibleRows = 7;

    private int firstRow;

    /// <summary>What is typed into the search line: only the colours and materials with all its words are listed.</summary>
    private string filter = "";

    /// <summary>The window is about to be laid out again for a changed <see cref="filter"/>.</summary>
    private bool filterQueued;

    /// <summary>The colours that match <see cref="filter"/>, in the order of <see cref="usedIndices"/>; the rows show these.</summary>
    private List<byte> rowsShown = new List<byte>();

    private int rowSlots;

    private readonly List<ElementBounds> nameBoxes = new List<ElementBounds>();

    private readonly double[][] slotColours = new double[VisibleRows][];

    private const int SUMMARY_COLS = 3;

    private const int SUMMARY_CAPTION_H = 22;

    private const int SUMMARY_ENTRY_H = 20;

    private const int SUMMARY_Y = 102;

    private ElementBounds previewBoxBounds;

    private AsyncPreviewTexture preview;

    private LoadedTexture previewTexture => preview?.Texture;

    private GpuModelView gpuView;

    /// <summary>The preview's button to the editor was pressed.</summary>
    internal Action<GpuModelView> OnEdit;

    private double previewYaw = GpuModelView.DefaultYaw;

    private double previewPitch = GpuModelView.DefaultPitch;

    private bool dragging = false;

    private double dragStartX;

    private double dragStartY;

    private double dragStartYaw;

    private double dragStartPitch;

    private long lastDragRebuildMs = 0L;

    private float lastRowScroll = 0f;

    /// <summary>The "Materials needed" summary shows at most this many lines, then scrolls.</summary>
    private const int SummaryMaxLines = 8;

    private const int SummaryLineH = 20;

    private float lastSummaryScroll = 0f;

    // Areas and heights for mouse-wheel scrolling (0 total = area does not scroll).
    private ElementBounds summaryClipBounds;

    private float summaryVisH, summaryTotalH;

    private ElementBounds rowsAreaBounds;

    private float rowsVisH, rowsTotalH;

    public override string ToggleKeyCombinationCode => "autochisel_materials";

    /// <summary>The model's material rules (switched off / replaced) changed.</summary>
    private Action onRulesChanged;

    private readonly MaterialRuleSet rules;

    /// <summary>Clickable materials of the "Materials needed" list, in the list's own coordinates.</summary>
    private readonly List<(string code, int count, double x, double y, double w)> summaryHits = new List<(string, int, double, double, double)>();

    /// <summary>Every material of the model, also those the search hides.</summary>
    private List<string> materialCodes = new List<string>();

    /// <summary>The visible part of the "Materials needed" list (always set when the list exists).</summary>
    private ElementBounds summaryAreaBounds;

    private MaterialRulePopup rulePopup;

    public MaterialAssignmentDialog(ICoreClientAPI capi, string modelName, List<byte> usedIndices, byte[][] palette, MaterialMapping mapping, Action<MaterialMapping> onUpdated, VoxelsStorage storage = null, Action onLoadRequested = null, Action onRulesChanged = null, int sizeX = 0, int sizeY = 0, int sizeZ = 0)
        : base(capi)
    {
        // A flat picture (pixel art) is shown head-on instead of at the usual angle.
        GpuModelView.FlatPictureView(sizeX, sizeY, sizeZ, out previewYaw, out previewPitch);
        this.modelName = modelName;
        this.usedIndices = new List<byte>(usedIndices);
        this.palette = palette;
        this.mapping = mapping ?? new MaterialMapping();
        this.onUpdated = onUpdated;
        this.onLoadRequested = onLoadRequested;
        this.onRulesChanged = onRulesChanged;
        this.storage = storage;
        rules = MaterialRulesStore.For(modelName);
        ApplyRulesToStorage();
        ScanInventory();
        RefreshCounts();
        SetupDialog();
        RebuildPreviewTexture();
    }

    /// <summary>Switched-off materials leave the dialog's model (preview, counts) like they leave the placed one.
    /// This only records them; the model is rebuilt by the next background job that reads it.</summary>
    private void ApplyRulesToStorage()
    {
        storage?.SetExcludedIndices(rules.ExcludedIndices(mapping));
        previewOverride = null;
    }

    /// <summary>Block counts per colour and per material, worked out on a worker thread.</summary>
    private void RefreshCounts()
    {
        if (storage == null)
        {
            return;
        }
        int v = countsToken.Next();
        countsBusy = true;
        VoxelsStorage st = storage;
        MaterialMapping snap = mapping.Clone();
        BackgroundWork.RunModel(capi, delegate
        {
            // Rebuilds the model first when the switched-off colours changed.
            PaletteUsage usage = st.GetPaletteUsage();
            return new Counts
            {
                PerIndex = usage.BlocksPerIndex(),
                PerMaterial = usage.BlocksPerMaterial(snap),
                Blocks = st.GetBlockCount(),
                Surface = ModelPreview.GetSurface(st)
            };
        }, delegate (Counts c)
        {
            if (!countsToken.IsCurrent(v))
            {
                return;
            }
            countsBusy = false;
            colorBlockCounts = c.PerIndex;
            materialCounts = c.PerMaterial;
            blockTotal = c.Blocks;
            lastSurface = c.Surface;
            if (IsOpened())
            {
                SetupDialog();
                RebuildPreviewTexture();
            }
        }, delegate
        {
            if (countsToken.IsCurrent(v))
            {
                countsBusy = false;
            }
        });
    }

    private void RebuildPreviewTexture()
    {
        if (storage == null)
        {
            // No model, or the window was closed and let it go: nothing to draw, nothing to create.
            preview?.Clear();
            gpuView?.SetModel(null);
            return;
        }
        preview ??= new AsyncPreviewTexture(capi);
        gpuView ??= new GpuModelView(capi) { Yaw = previewYaw, Pitch = previewPitch };
        // Block colours need the game API (main thread); the drawing itself runs in the background.
        if (previewOverride == null)
        {
            MaterialMapping shown = rules.Apply(mapping);
            previewOverride = BlockColorPicker.BuildPaletteOverride(capi, shown, usedIndices);
            previewBlocks = BlockColorPicker.BuildPaletteBlocks(capi, shown?.Assignments);
        }
        byte[][] paletteOverride = previewOverride;
        VoxelsStorage st = storage;
        bool gpu = gpuView.Supported;
        double yaw = gpu ? gpuView.Yaw : previewYaw;
        double pitch = gpu ? gpuView.Pitch : previewPitch;
        ModelPreview.SurfaceModel old = lastSurface;
        if (old != null && !st.IsModelReady)
        {
            // The model is being rebuilt without the switched-off colours: meanwhile the old surface is drawn
            // without them, so the preview answers at once instead of waiting for the rebuild.
            bool[] hide = new bool[256];
            foreach (byte i in rules.ExcludedIndices(mapping))
            {
                hide[i] = true;
            }
            gpuView.ShowSurface(old);
            gpuView.SetPalette(paletteOverride, hide, previewBlocks);
            if (gpu && gpuView.HasModel)
            {
                return;
            }
            preview.Request(() => ModelPreview.Render3D(old, 290, yaw, pitch, paletteOverride, hide));
            return;
        }
        gpuView.SetModel(st);
        gpuView.SetPalette(paletteOverride, null, previewBlocks);
        if (gpu && gpuView.HasModel)
        {
            return;
        }
        preview.Request(() => ModelPreview.Render3D(ModelPreview.GetSurface(st), 290, yaw, pitch, paletteOverride));
    }

    private void AutoPickFromInventory()
    {
        List<Block> list = BlockColorPicker.InventoryBlocks(capi);
        if (list.Count == 0)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("No chisellable blocks in the hotbar or backpack.", "В хотбаре и рюкзаке нет блоков, которые можно чизлить."));
            SetupDialog();
            return;
        }
        BlockColorPicker.AutoPick(capi, mapping, usedIndices, palette, list);
        FinishAutoPick();
    }

    /// <summary>Picks from the palette chosen with the arrows above (Chisel Wizard style palettes).</summary>
    private void AutoPickFromPalette()
    {
        if (!BlockColorPicker.AutoPickFromPalette(capi, mapping, usedIndices, palette))
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("The palette has no blocks that can be chiselled here.", "В палитре нет блоков, которые здесь можно чизлить."));
            SetupDialog();
            return;
        }
        FinishAutoPick();
    }

    private void FinishAutoPick()
    {
        ScanInventory();
        MappingChanged();
    }

    /// <summary>The colour → block mapping changed: save it, the rules follow the new materials.</summary>
    private void MappingChanged()
    {
        ApplyRulesToStorage();
        onUpdated?.Invoke(mapping);
        RefreshCounts();
        SetupDialog();
        RebuildPreviewTexture();
    }

    private void RulesChanged()
    {
        MaterialRulesStore.Save();
        ApplyRulesToStorage();
        onRulesChanged?.Invoke();
        RefreshCounts();
        SetupDialog();
        RebuildPreviewTexture();
    }

    // The palette list: picking from the inventory and the model's own palette come first, then the palettes.
    private const string SrcInventory = "@inventory";

    private const string SrcOwn = "@own";

    private static List<(string key, string name)> Sources()
    {
        List<(string, string)> list = new List<(string, string)>
        {
            (SrcOwn, Lang.L("Default", "По умолчанию"))
        };
        List<MaterialPaletteData> palettes = MaterialPalettes.Visible();
        // "All blocks" right after the default, then the inventory, then the other palettes.
        foreach (MaterialPaletteData p in palettes)
        {
            if (MaterialPalettes.IsAllBlocks(p))
            {
                list.Add((p.key, MaterialPalettes.DisplayName(p)));
            }
        }
        list.Add((SrcInventory, Lang.L("Auto: from inventory", "Авто: из инвентаря")));
        foreach (MaterialPaletteData p in palettes)
        {
            if (!MaterialPalettes.IsAllBlocks(p))
            {
                list.Add((p.key, MaterialPalettes.DisplayName(p)));
            }
        }
        return list;
    }

    /// <summary>This model's choice in the palette list; a model never switched shows "Default".</summary>
    private string CurrentSource()
    {
        Dictionary<string, string> map = ModSettings.Instance.ColoursSourceByModel;
        return (map != null && map.TryGetValue(modelName, out string key) && !string.IsNullOrEmpty(key)) ? key : SrcOwn;
    }

    private void SaveSource(string key)
    {
        ModSettings.Instance.ColoursSourceByModel ??= new Dictionary<string, string>();
        ModSettings.Instance.ColoursSourceByModel[modelName] = key;
        ModSettings.Instance.Save(capi);
    }

    private void SwitchPalette(int delta)
    {
        List<(string key, string name)> list = Sources();
        int i = Math.Max(0, list.FindIndex(p => p.key == CurrentSource()));
        int n = list.Count;
        PickSource(list[((i + delta) % n + n) % n].key);
    }

    /// <summary>
    /// A palette or the inventory is applied at once. The model's own palette only shows its buttons:
    /// Restore brings its materials back, Remember stores the current ones as it.
    /// </summary>
    private void PickSource(string key)
    {
        if (key == SrcOwn)
        {
            SaveSource(SrcOwn);
            SetupDialog();
            return;
        }
        // The first time something else is applied, the materials the model has now are kept as its own
        // palette, so hand-picked ones can come back with Restore.
        if (!mapping.IsEmpty && !OriginalMaterials.Has(modelName))
        {
            OriginalMaterials.Set(modelName, mapping);
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("The previous materials are kept as the model's own palette (Restore brings them back).", "Прежние материалы запомнены как своя палитра модели (их вернёт «Вернуть»)."));
        }
        if (key == SrcInventory)
        {
            SaveSource(SrcInventory);
            AutoPickFromInventory();
            return;
        }
        // The shared palette setting follows too: the pick below and other tools read it.
        ModSettings.Instance.PaletteKey = key;
        SaveSource(key);
        AutoPickFromPalette();
    }

    /// <summary>
    /// Creative blocks in survival on/off (shared with the Settings tab). In survival a chosen palette is
    /// picked again at once, so the materials follow the switch.
    /// </summary>
    private void ToggleCreativeBlocks()
    {
        ModSettings.Instance.CreativeBlocksInSurvival = !ModSettings.Instance.CreativeBlocksInSurvival;
        ModSettings.Instance.Save(capi);
        MaterialPalettes.CreativeVersion++;
        string source = CurrentSource();
        bool survival = capi.World.Player?.WorldData?.CurrentGameMode != EnumGameMode.Creative;
        if (survival && source != SrcOwn && source != SrcInventory)
        {
            ModSettings.Instance.PaletteKey = source;
            AutoPickFromPalette();
            return;
        }
        SetupDialog();
    }

    /// <summary>The palette list is open (it lies over the materials list, so clicks there are its own).</summary>
    private bool PaletteListOpen => paletteListOpen;

    // The palette list is drawn by this window (the game's dropdown is as wide as its longest name and draws
    // its text once, so a long name could neither be cut to the box nor scroll).
    private List<(string key, string name)> paletteSources = new List<(string, string)>();

    private LoadedTexture[] paletteTextures = Array.Empty<LoadedTexture>();

    /// <summary>The middle of the letters in the name textures (see <see cref="VanillaWidgets.CapMiddle"/>).</summary>
    private double paletteTextMid;

    private ElementBounds paletteBoxBounds;

    private int paletteSelected;

    private bool paletteListOpen;

    private const double PaletteLineH = 30.0;

    /// <summary>The &lt; &gt; buttons beside the palette box: their width and the gap to the box (the open list spans them).</summary>
    private const double PalArrowW = 32.0;

    private const double PalArrowGap = 6.0;

    /// <summary>What the scrolling name belongs to: -1 the box, 0.. a list line, -2 nothing.</summary>
    private int marqueeId = -2;

    private long marqueeStart;

    /// <summary>What was typed into the open list's search line.</summary>
    private string paletteFilter = "";

    /// <summary>The palettes (indices into <see cref="paletteSources"/>) that match <see cref="paletteFilter"/>.</summary>
    private List<int> paletteVisible = new List<int>();

    private LoadedTexture paletteSearchTex;

    private string paletteSearchTexText;

    private LoadedTexture paletteEmptyTex;

    /// <summary>A list too long to show whole has a search line on top, as the lists of the model browser.</summary>
    private bool PaletteSearchable => paletteSources.Count > PaletteMaxRows;

    private static CairoFont PaletteFont() => CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);

    private static CairoFont PaletteHintFont() => CairoFont.WhiteSmallishText().WithColor(new double[4] { 1.0, 1.0, 1.0, 0.4 });

    private void DisposePaletteTextures()
    {
        foreach (LoadedTexture t in paletteTextures)
        {
            t?.Dispose();
        }
        paletteTextures = Array.Empty<LoadedTexture>();
        paletteSearchTex?.Dispose();
        paletteSearchTex = null;
        paletteEmptyTex?.Dispose();
        paletteEmptyTex = null;
    }

    /// <summary>Recomputes the matching palettes; the lit line moves to the first match when it no longer matches.</summary>
    private void RefreshPaletteFilter()
    {
        string f = paletteFilter.Trim();
        paletteVisible = new List<int>(paletteSources.Count);
        for (int i = 0; i < paletteSources.Count; i++)
        {
            if (f.Length == 0 || paletteSources[i].name.Contains(f, StringComparison.OrdinalIgnoreCase))
            {
                paletteVisible.Add(i);
            }
        }
        if (!paletteVisible.Contains(paletteLit))
        {
            paletteLit = (paletteVisible.Count > 0) ? paletteVisible[0] : -1;
        }
        ScrollPaletteToLit();
    }

    private void ScrollPaletteToLit()
    {
        int pos = paletteVisible.IndexOf(paletteLit);
        if (pos >= 0)
        {
            paletteScroll = GameMath.Clamp(paletteScroll, pos - PaletteMaxRows + 1, pos);
        }
        ClampPaletteScroll();
    }

    /// <summary>The search line's text: the hint while empty, else what was typed (its end when too long).</summary>
    private void EnsurePaletteSearchTexture(double width)
    {
        bool empty = paletteFilter.Length == 0;
        string shown = empty ? Lang.L("Type to search…", "Введите для поиска…") : paletteFilter + "_";
        if (paletteSearchTex != null && paletteSearchTexText == shown)
        {
            return;
        }
        paletteSearchTex?.Dispose();
        CairoFont font = empty ? PaletteHintFont() : CairoFont.WhiteSmallishText();
        string text = shown;
        while (text.Length > 1 && font.GetTextExtents(text).XAdvance > width)
        {
            text = text.Substring(1);
        }
        paletteSearchTex = capi.Gui.TextTexture.GenTextTexture(text, font);
        paletteSearchTexText = shown;
    }

    private void ClosePaletteList()
    {
        paletteListOpen = false;
        paletteFilter = "";
    }

    /// <summary>A name wider than its place: still at first, then it moves to its end, waits, and starts over.</summary>
    private double MarqueeShift(double over) => VanillaWidgets.MarqueeShift(capi, over, ref marqueeStart);

    /// <summary>A longer list shows this many lines and scrolls.</summary>
    private const int PaletteMaxRows = 12;

    /// <summary>First shown line of the open list.</summary>
    private int paletteScroll;

    /// <summary>The game's scrollbar on the right of a long open list.</summary>
    private ListScrollbar paletteScrollbar;

    private bool PaletteListScrolls => paletteVisible.Count > PaletteMaxRows;

    private void ClampPaletteScroll()
    {
        paletteScroll = GameMath.Clamp(paletteScroll, 0, Math.Max(0, paletteVisible.Count - PaletteMaxRows));
    }

    /// <summary>Draws a name texture cut to (x, w); the one under the mouse scrolls when it does not fit.</summary>
    private void DrawFittedName(LoadedTexture tex, double x, double y, double w, double h, int id, int hoveredId, float z)
    {
        if (tex == null || tex.TextureId == 0)
        {
            return;
        }
        double over = tex.Width - w;
        double shift = (over > 0 && id == hoveredId && id == marqueeId) ? MarqueeShift(over) : 0.0;
        double ty = Math.Round(y + h / 2.0 - paletteTextMid);
        capi.Render.GlScissor((int)x, (int)(capi.Render.FrameHeight - y - h), Math.Max(0, (int)w), (int)h);
        capi.Render.GlScissorFlag(enable: true);
        capi.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, (float)(x - shift), (float)ty, tex.Width, tex.Height, z);
        capi.Render.GlScissorFlag(enable: false);
    }

    /// <summary>Where the open list lies: <c>header</c> search lines, then <c>rows</c> names (one for "Nothing found").</summary>
    private (double x, double y, double w, double lineH, int rows, int header) PaletteListRect()
    {
        double s = GuiElement.scaled(1.0);
        int rows = GameMath.Clamp(paletteVisible.Count, 1, PaletteMaxRows);
        var span = VanillaWidgets.ListSpan(capi, paletteBoxBounds.absX, paletteBoxBounds.OuterWidth, PalArrowGap + PalArrowW);
        return (span.x, paletteBoxBounds.absY + paletteBoxBounds.OuterHeight + 2.0 * s, span.w, PaletteLineH * s, rows, PaletteSearchable ? 1 : 0);
    }

    /// <summary>The list line under the mouse (index into the palettes), -2 on the search line, or -1.</summary>
    private int PaletteItemAt(double mx, double my)
    {
        if (!paletteListOpen || paletteBoxBounds == null)
        {
            return -1;
        }
        var r = PaletteListRect();
        if (mx < r.x || mx >= r.x + r.w || my < r.y || my >= r.y + (r.rows + r.header) * r.lineH)
        {
            return -1;
        }
        int line = (int)((my - r.y) / r.lineH) - r.header;
        if (line < 0)
        {
            return -2;
        }
        if (PaletteScrollbarAt(mx, my))
        {
            return -1;
        }
        int pos = line + paletteScroll;
        return (pos < paletteVisible.Count) ? paletteVisible[pos] : -1;
    }

    private void RenderPaletteSelector()
    {
        if (paletteBoxBounds == null || paletteTextures.Length != paletteSources.Count || paletteSources.Count == 0)
        {
            return;
        }
        double s = GuiElement.scaled(1.0);
        double mx = capi.Input.MouseX, my = capi.Input.MouseY;
        int hovered = -2;
        if (paletteListOpen)
        {
            int it = PaletteItemAt(mx, my);
            if (it >= 0)
            {
                hovered = it;
            }
        }
        else if (IsInside(paletteBoxBounds, mx, my) && !(rulePopup?.IsOpened() ?? false))
        {
            hovered = -1;
        }
        if (hovered != marqueeId)
        {
            marqueeId = hovered;
            marqueeStart = capi.ElapsedMilliseconds;
        }
        ElementBounds b = paletteBoxBounds;
        DrawFittedName(paletteTextures[paletteSelected], b.absX + 8.0 * s, b.absY, b.OuterWidth - 30.0 * s, b.OuterHeight, -1, hovered, 60f);
        if (!paletteListOpen)
        {
            return;
        }
        var r = PaletteListRect();
        float zb = 300f;
        int bw = Math.Max(1, (int)r.w), bh = Math.Max(1, (int)((r.rows + r.header) * r.lineH));
        if (paletteListBg == null || paletteListBg.TextureId == 0 || paletteListBg.Width != bw || paletteListBg.Height != bh)
        {
            BuildPaletteListBackground(bw, bh);
        }
        capi.Render.Render2DTexturePremultipliedAlpha(paletteListBg.TextureId, (float)r.x, (float)r.y, bw, bh, zb);
        // Like the game's dropdown: the lit line follows the mouse and stays on the last line it was on.
        if (hovered >= 0)
        {
            paletteLit = hovered;
        }
        ClampPaletteScroll();
        if (r.header > 0)
        {
            EnsurePaletteSearchTexture(r.w - 16.0 * s);
            capi.Render.Render2DTexturePremultipliedAlpha(paletteSearchTex.TextureId, (float)(r.x + 8.0 * s), (float)Math.Round(r.y + r.lineH / 2.0 - paletteTextMid), paletteSearchTex.Width, paletteSearchTex.Height, zb + 2f);
            // Separator under the search line.
            capi.Render.RenderRectangle((float)(r.x + 4.0 * s), (float)(r.y + r.lineH - 1.0 * s), zb + 1f, (float)(r.w - 8.0 * s), (float)(1.0 * s), ColorUtil.ToRgba(120, 200, 200, 210));
        }
        double listY = r.y + r.header * r.lineH;
        if (paletteVisible.Count == 0)
        {
            paletteEmptyTex ??= capi.Gui.TextTexture.GenTextTexture(Lang.L("Nothing found", "Ничего не найдено"), PaletteHintFont());
            capi.Render.Render2DTexturePremultipliedAlpha(paletteEmptyTex.TextureId, (float)(r.x + 8.0 * s), (float)Math.Round(listY + r.lineH / 2.0 - paletteTextMid), paletteEmptyTex.Width, paletteEmptyTex.Height, zb + 2f);
        }
        bool scrolls = PaletteListScrolls;
        double barW = ListScrollbar.Width * s;
        double textW = r.w - (scrolls ? 12.0 * s + barW : 16.0 * s);
        for (int row = 0; row < r.rows; row++)
        {
            int pos = row + paletteScroll;
            if (pos >= paletteVisible.Count)
            {
                break;
            }
            int i = paletteVisible[pos];
            double ly = listY + row * r.lineH;
            DrawFittedName(paletteTextures[i], r.x + 8.0 * s, ly, textW, r.lineH, i, hovered, zb + 2f);
            if (i == paletteLit)
            {
                // As the game does: 1 px in from the edges, over the text.
                int hw = (int)(r.w - (scrolls ? 6.0 * s + barW : 2.0)), hh = (int)r.lineH - 2;
                VanillaWidgets.BuildListHoverTexture(capi, hw, hh, ref paletteHoverTex);
                capi.Render.Render2DTexturePremultipliedAlpha(paletteHoverTex.TextureId, (float)(r.x + 1.0), (float)(ly + 1.0), hw, hh, zb + 3f);
            }
        }
        if (scrolls)
        {
            // The game's scrollbar along the right edge of the lines.
            paletteScrollbar ??= new ListScrollbar(capi, delegate (float v)
            {
                paletteScroll = (int)Math.Round(v / (PaletteLineH * GuiElement.scaled(1.0)));
                ClampPaletteScroll();
            });
            double trackH = r.rows * r.lineH;
            paletteScrollbar.Layout(r.x + r.w - barW - 3.0 * s, listY + 2.0 * s, trackH - 4.0 * s, (float)trackH, (float)(paletteVisible.Count * r.lineH), (float)(paletteScroll * r.lineH));
            paletteScrollbar.Render(zb + 4f);
        }
    }

    /// <summary>The open list has a scrollbar and the point is on it.</summary>
    private bool PaletteScrollbarAt(double mx, double my)
    {
        return paletteListOpen && PaletteListScrolls && paletteScrollbar != null && paletteScrollbar.Contains(mx, my);
    }

    /// <summary>The game's list background: strong dialog colour, rounded, dark edge.</summary>
    private LoadedTexture paletteListBg;

    private LoadedTexture paletteHoverTex;

    private void BuildPaletteListBackground(int w, int h)
    {
        using ImageSurface surface = new ImageSurface(Format.Argb32, w, h);
        using Context ctx = new Context(surface);
        ctx.SetSourceRGBA(GuiStyle.DialogStrongBgColor);
        GuiElement.RoundRectangle(ctx, 0.0, 0.0, w, h, 1.0);
        ctx.FillPreserve();
        ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.5);
        ctx.LineWidth = 2.0;
        ctx.Stroke();
        paletteListBg ??= new LoadedTexture(capi);
        capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: false, ref paletteListBg);
    }

    private void OpenPaletteList()
    {
        paletteListOpen = true;
        paletteFilter = "";
        paletteLit = paletteSelected;
        RefreshPaletteFilter();
        // The chosen line in the middle of a long list.
        paletteScroll = paletteSelected - PaletteMaxRows / 2;
        ClampPaletteScroll();
    }

    /// <summary>The lit line: the chosen one on opening, then the last one the mouse was on (as in the game).</summary>
    private int paletteLit;

    /// <summary>The model's own materials (from the world copy or the schematic) become the mapping again.</summary>
    private void RestoreOwnPalette()
    {
        MaterialMapping own = OriginalMaterials.Get(modelName);
        if (own == null)
        {
            return;
        }
        mapping.Assignments.Clear();
        foreach (KeyValuePair<byte, string> kv in own.Assignments)
        {
            mapping.Assignments[kv.Key] = kv.Value;
        }
        mapping.CaptureFacing = own.CaptureFacing;
        ScanInventory();
        MappingChanged();
        capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("The model's own materials are back.", "Свои материалы модели возвращены."));
    }

    private void RememberOwnPalette()
    {
        if (mapping.IsEmpty)
        {
            return;
        }
        OriginalMaterials.Set(modelName, mapping);
        capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("These materials are remembered as the model's own palette.", "Эти материалы запомнены как своя палитра модели."));
        SetupDialog();
    }

    private void ScanInventory()
    {
        candidates.Clear();
        HashSet<int> hashSet = new HashSet<int>();
        foreach (Block item in ScanInventoryBlocks())
        {
            if (hashSet.Add(item.BlockId))
            {
                candidates.Add(new InventoryBlock
                {
                    Code = item.Code.ToString(),
                    Name = SafeName(item),
                    Block = item
                });
            }
        }
        // Уже зачизеленные предметы в инвентаре добавляются отдельно ScanInventoryBlocks() уже
        // подменёнными на их материал (см. Consider ниже) — сюда просто не долетают "сырые"
        // многоматериальные/обрезанные экземпляры, т.к. для них нет однозначного материала.
        foreach (KeyValuePair<byte, string> assignment in mapping.Assignments)
        {
            AssetLocation blockCode = new AssetLocation(assignment.Value);
            Block block = capi.World.GetBlock(blockCode);
            if (block != null && block.BlockId != 0 && hashSet.Add(block.BlockId))
            {
                candidates.Add(new InventoryBlock
                {
                    Code = assignment.Value,
                    Name = SafeName(block),
                    Block = block
                });
            }
        }
        candidates.Sort((InventoryBlock a, InventoryBlock b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    private List<Block> ScanInventoryBlocks()
    {
        List<Block> result = new List<Block>();
        HashSet<int> seen = new HashSet<int>();
        IPlayerInventoryManager inventoryManager = capi.World.Player.InventoryManager;
        IInventory ownInventory = inventoryManager.GetOwnInventory("hotbar");
        if (ownInventory != null)
        {
            foreach (ItemSlot item in ownInventory)
            {
                Consider(item?.Itemstack);
            }
        }
        IInventory ownInventory2 = inventoryManager.GetOwnInventory("backpack");
        if (ownInventory2 != null)
        {
            foreach (ItemSlot item2 in ownInventory2)
            {
                Consider(item2?.Itemstack);
            }
        }
        return result;
        void Consider(ItemStack stack)
        {
            if (stack != null && stack.Class == EnumItemClass.Block)
            {
                Block block = stack.Block;
                if (block != null && !(block.Code == null) && block.BlockId != 0)
                {
                    try
                    {
                        if (block.IsLiquid())
                        {
                            return;
                        }
                    }
                    catch
                    {
                        return;
                    }
                    if (block.Code.Path.Contains("chiseled"))
                    {
                        // Все варианты чизел-предмета делят один и тот же Block.Code
                        // ("game:chiseledblock" и т.п.) — реальный материал только в attributes.
                        // Показываем в списке только однородные, геометрически целые экземпляры
                        // (эквивалент целого блока материала); остальные не материал — пропускаем.
                        if (!BlockColorPicker.TryGetHomogeneousChiselMaterial(capi, block, stack, out AssetLocation matLoc))
                        {
                            return;
                        }
                        Block matBlock = capi.World.GetBlock(matLoc);
                        if (matBlock == null || matBlock.Code == null || matBlock.BlockId == 0)
                        {
                            return;
                        }
                        if (seen.Add(matBlock.BlockId))
                        {
                            result.Add(matBlock);
                        }
                        return;
                    }
                    if (seen.Add(block.BlockId))
                    {
                        result.Add(block);
                    }
                }
            }
        }
    }

    private string SafeName(Block block)
    {
        try
        {
            string placedBlockName = block.GetPlacedBlockName(capi.World, null);
            if (!string.IsNullOrWhiteSpace(placedBlockName))
            {
                return placedBlockName;
            }
        }
        catch
        {
        }
        return block.Code?.ToString() ?? "unknown";
    }

    private string ResolveBlockNameByCode(string code)
    {
        foreach (InventoryBlock candidate in candidates)
        {
            if (candidate.Code == code)
            {
                return candidate.Name;
            }
        }
        Block block = capi.World.GetBlock(new AssetLocation(code));
        return (block != null) ? SafeName(block) : code;
    }

    /// <summary>The name and its tail (count, "off") in the given width: only the name is cut.</summary>
    private static string FitLine(CairoFont font, string name, string tail, double width)
    {
        return ModelBrowserDialog.Ellipsize(font, name, width - ModelBrowserDialog.TextW(font, tail)) + tail;
    }

    /// <summary>"One → other" and the tail in the given width: each name gets half, or more when the other is short.</summary>
    private static string FitLine(CairoFont font, string name, string other, string tail, double width)
    {
        const string Arrow = " → ";
        double room = width - ModelBrowserDialog.TextW(font, Arrow + tail);
        double nameW = ModelBrowserDialog.TextW(font, name), otherW = ModelBrowserDialog.TextW(font, other);
        string left = ModelBrowserDialog.Ellipsize(font, name, Math.Max(room / 2.0, room - otherW));
        return left + Arrow + ModelBrowserDialog.Ellipsize(font, other, Math.Max(room / 2.0, room - nameW)) + tail;
    }

    private List<SummaryEntry> BuildSummaryEntries()
    {
        List<SummaryEntry> list = new List<SummaryEntry>();
        if (storage == null)
        {
            return list;
        }
        Dictionary<string, int> dictionary = materialCounts;
        string countText(int n) => countsBusy ? "×…" : $"×{n}";
        Dictionary<string, List<byte>> dictionary2 = new Dictionary<string, List<byte>>();
        foreach (byte usedIndex in usedIndices)
        {
            if (mapping.TryGet(usedIndex, out var loc))
            {
                string key = loc.ToString();
                if (!dictionary2.TryGetValue(key, out var value))
                {
                    List<byte> list2 = (dictionary2[key] = new List<byte>());
                    List<byte> list4 = list2;
                    value = list4;
                }
                value.Add(usedIndex);
            }
        }
        foreach (KeyValuePair<string, List<byte>> item in dictionary2)
        {
            int value3;
            int value2 = (dictionary.TryGetValue(item.Key, out value3) ? value3 : 0);
            double num = 0.0;
            double num2 = 0.0;
            double num3 = 0.0;
            int num4 = 0;
            foreach (byte item2 in item.Value)
            {
                if (palette != null && item2 < palette.Length && palette[item2] != null)
                {
                    num += (double)(int)palette[item2][0];
                    num2 += (double)(int)palette[item2][1];
                    num3 += (double)(int)palette[item2][2];
                    num4++;
                }
            }
            if (num4 > 0)
            {
                num /= (double)num4 * 255.0;
                num2 /= (double)num4 * 255.0;
                num3 /= (double)num4 * 255.0;
            }
            else
            {
                num = (num2 = (num3 = 0.7));
            }
            MaterialRule rule = rules.Get(item.Key);
            bool off = rule?.Disabled ?? false;
            string text = ResolveBlockNameByCode(item.Key);
            string line, hay = text + " " + item.Key;
            System.Func<CairoFont, double, string> shorten;
            if (off)
            {
                string tail = "  — " + Lang.L("off", "выкл");
                line = text + tail;
                shorten = (font, w) => FitLine(font, text, tail, w);
            }
            else if (!string.IsNullOrEmpty(rule?.ReplaceWith))
            {
                string other = ResolveBlockNameByCode(rule.ReplaceWith);
                string tail = "  " + countText(value2);
                line = text + " → " + other + tail;
                shorten = (font, w) => FitLine(font, text, other, tail, w);
                hay += " " + other + " " + rule.ReplaceWith;
            }
            else
            {
                string tail = "  " + countText(value2);
                line = text + tail;
                shorten = (font, w) => FitLine(font, text, tail, w);
            }
            list.Add(new SummaryEntry
            {
                Color = new double[4] { num, num2, num3, 1.0 },
                Text = line,
                Shorten = shorten,
                Hay = hay,
                Code = item.Key,
                Disabled = off,
                Count = value2
            });
        }
        list.Sort((SummaryEntry a, SummaryEntry b) => string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase));
        int num5 = usedIndices.Count((byte i) => !mapping.Assignments.ContainsKey(i));
        if (num5 > 0)
        {
            string line = string.Format(Lang.L("Colours not assigned: {0}", "Не назначено цветов: {0}"), num5);
            list.Add(new SummaryEntry
            {
                Color = new double[4] { 0.5, 0.5, 0.5, 1.0 },
                Text = line,
                Hay = line
            });
        }
        return list;
    }

    // ------------------------------------------------------------------ search

    /// <summary>All the words typed into the search line are in <paramref name="hay"/> (an empty line matches everything).</summary>
    private bool MatchesFilter(string hay)
    {
        foreach (string word in filter.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!hay.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The colours whose block (name or code) or own label (RGB, idx) matches the search.</summary>
    private List<byte> MatchingRows()
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return usedIndices;
        }
        List<byte> list = new List<byte>();
        foreach (byte b in usedIndices)
        {
            string code = mapping.TryGet(b, out var loc) ? loc.ToString() : null;
            string block = (code != null) ? (ResolveBlockNameByCode(code) + " " + code) : Lang.T("— not assigned —");
            var (r, g, bl) = ColourOf(b);
            if (MatchesFilter($"{block} RGB {r},{g},{bl} idx {b}"))
            {
                list.Add(b);
            }
        }
        return list;
    }

    private (byte r, byte g, byte b) ColourOf(byte index)
    {
        byte[] c = (palette != null && index < palette.Length) ? palette[index] : null;
        return (c != null) ? (c[0], c[1], c[2]) : ((byte)180, (byte)180, (byte)180);
    }

    /// <summary>
    /// The window is laid out again on the next frame, not here: this runs inside the search line's own key
    /// handling, and the new layout replaces that line.
    /// </summary>
    private void OnFilterChanged(string text)
    {
        text ??= "";
        if (text == filter)
        {
            return;
        }
        filter = text;
        lastRowScroll = 0f;
        lastSummaryScroll = 0f;
        if (filterQueued)
        {
            return;
        }
        filterQueued = true;
        capi.Event.EnqueueMainThreadTask(delegate
        {
            filterQueued = false;
            if (IsOpened())
            {
                SetupDialog();
            }
        }, "autochisel_materialfilter");
    }

    private void SetupDialog()
    {
        // The typed text, its cursor and the focus outlive the new layout.
        GuiElementTextInput oldSearch = base.SingleComposer?.GetTextInput("search");
        bool searchFocused = oldSearch?.HasFocus ?? false;
        int searchCaret = oldSearch?.CaretPosInLine ?? 0;
        summaryHits.Clear();
        // Sizes come from the whole lists, so the window keeps its size while the search narrows them.
        rowsShown = MatchingRows();
        int num = Math.Max(1, usedIndices.Count);
        int num2 = num * 54;
        // Right column: status text (2 lines, or 3 for the "no blocks" warning), preview, and the Select button.
        // The button (28 high) ends level with the bottom of the colour list;
        // the preview takes the height down to 8 above it.
        int statusH = (candidates.Count == 0) ? 58 : 38;
        int selectBtnOff = VisibleRows * ROW_H - 28;
        int previewH = (onLoadRequested != null) ? (selectBtnOff - 8 - statusH) : 300;
        int rightColH = (onLoadRequested != null) ? (selectBtnOff + 28) : (statusH + previewH);
        int num3 = Math.Min(num2, VisibleRows * 54);
        List<SummaryEntry> list = BuildSummaryEntries();
        materialCodes = list.Where(e => e.Code != null).Select(e => e.Code).ToList();
        List<SummaryEntry> found = list.Where(e => MatchesFilter(e.Hay)).ToList();
        int num4 = (list.Count + 3 - 1) / 3;
        bool summaryScrolls = num4 > SummaryMaxLines;
        int summaryLines = Math.Min(num4, SummaryMaxLines);
        int num5 = ((list.Count != 0) ? (22 + summaryLines * SummaryLineH + 8) : 0);
        summaryClipBounds = null;
        summaryAreaBounds = null;
        summaryVisH = summaryTotalH = 0f;
        int num6 = ((num5 == 0) ? 81 : (75 + num5 + 6));
        int num7 = rightColH;
        int num8 = Math.Max(num3, num7);
        int num9 = num6 + num8 + 10;
        ElementBounds bounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
        ElementBounds bounds2 = ElementBounds.Fixed(0.0, 0.0, 1040.0, num9);
        int num10 = 0;
        foreach (byte usedIndex in usedIndices)
        {
            if (mapping.Assignments.ContainsKey(usedIndex))
            {
                num10++;
            }
        }
        string text = modelName;
        if (text.Length > 22)
        {
            text = text.Substring(0, 22) + "…";
        }
        string text2 = (candidates.Count == 0)
            ? Lang.L("No blocks in hotbar/backpack — pick a palette, or move chisellable blocks to the inventory and reopen.", "В хотбаре и рюкзаке нет блоков — выберите палитру или положите чизлимые блоки в инвентарь и откройте окно снова.")
            : string.Format(Lang.L("{0} blocks in inventory · {1}/{2} colours assigned", "Блоков в инвентаре: {0} · назначено цветов: {1} из {2}"), candidates.Count, num10, usedIndices.Count);
        // The right column ends level with the materials box above (x = 1030), 10 px from the window edge.
        const double PreviewW = 320.0;
        int num11 = 710;
        // Rows + 20-px scrollbar, then the same 10-px gap before the preview as from the preview to the right edge.
        int num12 = num11 - 10 - 20 - 10;
        ElementBounds elementBounds = ElementBounds.Fixed(10.0, num6, num12, num3);
        ElementBounds bounds3 = elementBounds.RightCopy().WithFixedWidth(20.0);
        int previewY = num6 + statusH;
        previewBoxBounds = ElementBounds.Fixed(num11, previewY, PreviewW, previewH);
        GuiComposer guiComposer = capi.Gui.CreateCompo("autochisel_materials", bounds).AddShadedDialogBG(bounds2);
        // The title starts on the left edge of the search line, the materials box and the colour list (x = 10).
        guiComposer.AddInteractiveElement(new EdgeTitleBar(capi, Lang.T("Assign Materials") + " — " + text, 10.0, guiComposer, delegate
        {
            TryClose();
        }));
        // ---- status text above the preview, one fact per line
        guiComposer.AddStaticText((candidates.Count != 0) ? text2.Replace(" · ", "\n") : text2, CairoFont.WhiteDetailText().WithColor((candidates.Count != 0) ? new double[4] { 0.75, 0.82, 0.9, 1.0 } : new double[4] { 0.95, 0.6, 0.4, 1.0 }), EnumTextOrientation.Center, ElementBounds.Fixed(num11, num6 + 2, PreviewW, statusH - 4));
        // ---- one row right under the title bar: the palette list in the middle (click opens it, the arrows step
        // through it); the inventory and the model's own palette are entries of it. Own palette: Remember on the
        // left, Restore on the right.
        // 7 below the 31-px title bar, and 7 again from the row to the materials list (boxY = 73).
        const double RowY = 38.0;
        guiComposer.AddTextInput(ElementBounds.Fixed(10.0, RowY, 236.0, 28.0), OnFilterChanged, CairoFont.WhiteSmallishText(), "search");
        paletteSources = Sources();
        RefreshPaletteFilter();
        string currentSource = CurrentSource();
        paletteSelected = Math.Max(0, paletteSources.FindIndex(p => p.key == currentSource));
        CairoFont palFont = PaletteFont();
        DisposePaletteTextures();
        paletteTextMid = VanillaWidgets.CapMiddle(palFont);
        paletteTextures = new LoadedTexture[paletteSources.Count];
        for (int i = 0; i < paletteSources.Count; i++)
        {
            paletteTextures[i] = capi.Gui.TextTexture.GenTextTexture(paletteSources[i].name, palFont);
        }
        // The box fits the chosen name (plus the arrow), so the < > buttons sit right beside it. A longer
        // name scrolls when the mouse is on it.
        double nameW = palFont.GetTextExtents(paletteSources[paletteSelected].name).Width / GuiElement.scaled(1.0);
        double boxW = Math.Max(160.0, Math.Min(384.0, nameW + 40.0));
        double palX = 520.0 - boxW / 2.0;
        paletteBoxBounds = ElementBounds.Fixed(palX, RowY, boxW, 28.0);
        guiComposer.AddStaticCustomDraw(paletteBoxBounds, delegate (Context ctx, ImageSurface s, ElementBounds b)
        {
            VanillaWidgets.DrawDropDownBox(capi, ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight);
        });
        // The < > buttons take their top and height from the box.
        guiComposer.AddInteractiveElement(VanillaWidgets.BoxArrowButton(capi, "<", delegate
        {
            SwitchPalette(-1);
            return true;
        }, palX - PalArrowGap - PalArrowW, PalArrowW, paletteBoxBounds, CairoFont.SmallButtonText(EnumButtonStyle.Small)), "btnPalPrev");
        guiComposer.AddInteractiveElement(VanillaWidgets.BoxArrowButton(capi, ">", delegate
        {
            SwitchPalette(1);
            return true;
        }, palX + boxW + PalArrowGap, PalArrowW, paletteBoxBounds, CairoFont.SmallButtonText(EnumButtonStyle.Small)), "btnPalNext");
        if (currentSource == SrcOwn)
        {
            // Remember (floppy) / Restore (↺) as square icon buttons right after the > arrow, as in the generators.
            double iconX = palX + boxW + PalArrowGap + PalArrowW + 8.0;
            guiComposer.AddSmallButton("", delegate
            {
                RememberOwnPalette();
                return true;
            }, ElementBounds.Fixed(iconX, RowY, 32.0, 28.0), EnumButtonStyle.Small, "btnOwnRemember");
            guiComposer.AddInteractiveElement(new ModelBrowserDialog.TitleIcon(capi, ElementBounds.Fixed(iconX + 5.0, RowY + 3.0, 22.0, 22.0), ModelBrowserDialog.DrawSaveIcon, () => false));
            guiComposer.AddSmallButton("", delegate
            {
                RestoreOwnPalette();
                return true;
            }, ElementBounds.Fixed(iconX + 36.0, RowY, 32.0, 28.0), EnumButtonStyle.Small, "btnOwnRestore");
            guiComposer.AddInteractiveElement(new ModelBrowserDialog.TitleIcon(capi, ElementBounds.Fixed(iconX + 41.0, RowY + 3.0, 22.0, 22.0), ModelBrowserDialog.DrawResetIcon, () => false));
        }
        // ---- "Creative blocks ON/OFF" at the right end of the row (the same setting as in the Settings tab):
        // the toggle ends level with the materials box (x = 1030), its label stands right before it.
        bool creativeOn = ModSettings.Instance.CreativeBlocksInSurvival;
        double toggleW = ModelBrowserDialog.ToggleW();
        double toggleX = 1030.0 - toggleW;
        string creativeLabel = Lang.L("Creative blocks", "Креативные блоки");
        CairoFont creativeFont = CairoFont.WhiteSmallText();
        double creativeLabelW = Math.Ceiling(ModelBrowserDialog.TextW(creativeFont, creativeLabel)) + 4.0;
        double creativeHintX = toggleX - 8.0 - creativeLabelW;
        guiComposer.AddStaticText(creativeLabel, creativeFont, EnumTextOrientation.Right, ElementBounds.Fixed(creativeHintX, RowY + 5.0, creativeLabelW, 20.0));
        guiComposer.AddInteractiveElement(new FixedSizeTextButton(capi, creativeOn ? Lang.T("ON") : Lang.T("OFF"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            ToggleCreativeBlocks();
            return true;
        }, ElementBounds.Fixed(toggleX, RowY, toggleW, 28.0), EnumButtonStyle.Small), "btnCreative");
        if (list.Count > 0)
        {
            string value = (countsBusy && blockTotal == 0) ? "…" : blockTotal.ToString();
            // Lines are laid out relative to the top-left corner of the clipped list (box x + 2, box y + listTop).
            // Everything starts 8 px inside the box: the caption and the squares stand on one line with the
            // colour squares of the rows below.
            const double PadX = 6.0;
            // Three equal columns: the text of the last one may go up to 8 px before the scrollbar (or before the
            // right margin when there is none), and 12 px stay between a text and the next square.
            const double ColGap = 12.0;
            double colW = ((summaryScrolls ? 988.0 : 1012.0) - 8.0 + ColGap) / 3.0;
            double lineTextW = colW - 22.0 - ColGap;
            int boxX = 10;
            int boxY = 73;
            int listTop = 26;
            int visH = summaryLines * SummaryLineH;
            int totalH = Math.Max(visH, (found.Count + 2) / 3 * SummaryLineH);
            List<(double[] col, double rx, double ry, bool off)> swatches = new List<(double[], double, double, bool)>();
            for (int num18 = 0; num18 < found.Count; num18++)
            {
                double lx = PadX + num18 % 3 * colW;
                double ly = num18 / 3 * SummaryLineH;
                swatches.Add((found[num18].Color, lx, ly + 1, found[num18].Disabled));
                if (found[num18].Code != null)
                {
                    summaryHits.Add((found[num18].Code, found[num18].Count, lx, ly, colW - ColGap + 4.0));
                }
            }
            ElementBounds boxBounds = ElementBounds.Fixed(boxX, boxY, 1020.0, num5);
            guiComposer.AddStaticCustomDraw(boxBounds, delegate (Context ctx, ImageSurface s, ElementBounds b)
            {
                ctx.SetSourceRGBA(0.1, 0.12, 0.16, 0.55);
                ctx.Rectangle(b.drawX, b.drawY, b.InnerWidth, b.InnerHeight);
                ctx.Fill();
            });
            guiComposer.AddStaticText(string.Format(Lang.L("Materials needed — {0} blocks total", "Нужно материалов — всего блоков: {0}"), value), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.85, 0.9, 1.0, 1.0 }), ElementBounds.Fixed(18.0, 77.0, 500.0, 18.0));
            // The game ends right-aligned text about 3 px before its box: 3 more, so the letters end 8 px inside the panel.
            guiComposer.AddStaticText(Lang.L("LMB — replace · RMB — on/off · MMB — only this/invert", "ЛКМ — замена · ПКМ — вкл./выкл. · СКМ — только этот/инверсия"), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.65, 0.8, 0.85 }), EnumTextOrientation.Right, ElementBounds.Fixed(525.0, 77.0, 500.0, 18.0));
            // The lines live in a clipped container so a long list scrolls instead of stretching the dialog.
            ElementBounds clipBounds = ElementBounds.Fixed(2.0, listTop, summaryScrolls ? 994.0 : 1016.0, visH);
            ElementBounds contentBounds = ElementBounds.Fixed(0.0, 0.0, summaryScrolls ? 994.0 : 1016.0, totalH);
            boxBounds.WithChild(clipBounds);
            clipBounds.WithChild(contentBounds);
            guiComposer.BeginClip(clipBounds).AddContainer(contentBounds, "summary-content").EndClip();
            GuiElementContainer summaryContainer = guiComposer.GetContainer("summary-content");
            summaryContainer.Add(new GuiElementCustomDraw(capi, ElementBounds.Fixed(0.0, 0.0, summaryScrolls ? 994.0 : 1016.0, totalH), delegate (Context ctx, ImageSurface s, ElementBounds b)
            {
                double size = GuiElement.scaled(14.0);
                foreach (var item in swatches)
                {
                    double x = b.drawX + GuiElement.scaled(item.rx);
                    double y = b.drawY + GuiElement.scaled(item.ry);
                    ctx.SetSourceRGBA(item.col[0], item.col[1], item.col[2], item.off ? 0.35 : 1.0);
                    ctx.Rectangle(x, y, size, size);
                    ctx.Fill();
                    ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.8);
                    ctx.Rectangle(x, y, size, size);
                    ctx.LineWidth = 1.0;
                    ctx.Stroke();
                    if (item.off)
                    {
                        ctx.SetSourceRGBA(0.95, 0.35, 0.3, 0.95);
                        ctx.LineWidth = 2.0;
                        ctx.MoveTo(x, y);
                        ctx.LineTo(x + size, y + size);
                        ctx.Stroke();
                    }
                }
            }));
            CairoFont lineFont = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.82, 0.86, 0.92, 1.0 });
            CairoFont offFont = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.55, 0.58, 1.0 });
            for (int i = 0; i < found.Count; i++)
            {
                SummaryEntry e = found[i];
                // As high as the line and level with its colour square, whose middle is 8 below the line's top.
                HoverText line = new HoverText(capi, e.Disabled ? offFont : lineFont, ElementBounds.Fixed(PadX + i % 3 * colW + 22, i / 3 * SummaryLineH - 2, lineTextW, SummaryLineH), () => e.Code != null && !Covered && SummaryHitAt(capi.Input.MouseX, capi.Input.MouseY)?.code == e.Code);
                line.SetText(e.Text, e.Shorten);
                summaryContainer.Add(line);
            }
            summaryAreaBounds = clipBounds;
            if (summaryScrolls)
            {
                // Its right edge is the right edge of the hint above, 8 px inside the box.
                guiComposer.AddVerticalScrollbar(OnSummaryScrollChanged, ElementBounds.Fixed(boxX + 996, boxY + listTop, 16.0, visH), "summary-scrollbar");
                summaryClipBounds = clipBounds;
                summaryVisH = visH;
                summaryTotalH = totalH;
            }
        }
        guiComposer.AddInset(elementBounds, 3);
        guiComposer.AddStaticCustomDraw(previewBoxBounds, delegate (Context ctx, ImageSurface s, ElementBounds b)
        {
            ctx.SetSourceRGBA(0.08, 0.08, 0.1, 0.85);
            ctx.Rectangle(b.drawX, b.drawY, b.InnerWidth, b.InnerHeight);
            ctx.Fill();
        });
        if (onLoadRequested != null)
        {
            double num23 = num11 + (PreviewW - 160.0) / 2.0;
            int num24 = num6 + selectBtnOff;
            guiComposer.AddSmallButton(Lang.T("Load"), delegate
            {
                onLoadRequested?.Invoke();
                return true;
            }, ElementBounds.Fixed(num23, num24, 160.0, 28.0), EnumButtonStyle.Normal, "btnLoadFromMaterials");
        }
        if (num2 > num3)
        {
            guiComposer.AddVerticalScrollbar(OnScrollChanged, bounds3, "rows-scrollbar");
        }
        // 2 px on both sides: the scrollbar stands outside the frame and takes nothing from the rows.
        int rowW = num12 - 4;
        firstRow = Math.Max(0, Math.Min(firstRow, rowsShown.Count - VisibleRows));
        if (rowsShown.Count == 0 && usedIndices.Count > 0)
        {
            guiComposer.AddStaticText(Lang.L("Nothing found", "Ничего не найдено"), PaletteHintFont(), EnumTextOrientation.Center, ElementBounds.Fixed(12.0, num6 + 16.0, rowW, 24.0));
        }
        AddRowSlots(guiComposer, 12.0, num6 + 2.0, rowW);
        // Hint over "Creative blocks ON/OFF", added last so it is drawn over everything else.
        guiComposer.AddHoverText(Lang.L("Palettes and \"All blocks\" may pick creative blocks in survival too. Turn on if the server lets you get them. In creative mode they are always allowed.", "Палитры и «Все блоки» могут брать креативные блоки и в выживании. Включите, если на сервере их можно достать. В творческом режиме они разрешены всегда."), CairoFont.WhiteDetailText(), 300, ElementBounds.Fixed(creativeHintX, RowY, 1030.0 - creativeHintX, 28.0), "creativeHint");
        // The search line is not focused by itself: typed letters would stop moving the player.
        base.SingleComposer = guiComposer.Compose(focusFirstElement: false);
        GuiElementTextInput search = base.SingleComposer.GetTextInput("search");
        search.SetPlaceHolderText(Lang.L("Search: block, RGB…", "Поиск: блок, RGB…"));
        search.SetValue(filter);
        if (searchFocused)
        {
            base.SingleComposer.FocusElement(search.TabIndex);
            search.SetCaretPos(searchCaret);
        }
        FillRows();
        rowsAreaBounds = elementBounds;
        rowsVisH = num3;
        int shownH = Math.Max(num3, rowsShown.Count * ROW_H);
        rowsTotalH = (shownH > num3) ? shownH : 0;
        if (summaryTotalH > 0f)
        {
            GuiElementScrollbar summaryBar = base.SingleComposer.GetScrollbar("summary-scrollbar");
            if (summaryBar != null)
            {
                summaryBar.SetHeights(summaryVisH, summaryTotalH);
                float pos = Math.Max(0f, Math.Min(lastSummaryScroll, summaryTotalH - summaryVisH));
                summaryBar.CurrentYPosition = pos;
                OnSummaryScrollChanged(pos);
            }
        }
        else
        {
            lastSummaryScroll = 0f;
        }
        if (num2 > num3)
        {
            float val = lastRowScroll;
            GuiElementScrollbar scrollbar = base.SingleComposer.GetScrollbar("rows-scrollbar");
            if (scrollbar != null)
            {
                scrollbar.SetHeights(num3, shownH);
                float val2 = shownH - num3;
                float num26 = (scrollbar.CurrentYPosition = Math.Max(0f, Math.Min(val, val2)));
                float num28 = num26;
                float value2 = num28;
                OnScrollChanged(value2);
            }
        }
        else
        {
            lastRowScroll = 0f;
        }
    }

    private void OnScrollChanged(float value)
    {
        lastRowScroll = value;
        int first = Math.Max(0, Math.Min((int)Math.Round(value / ROW_H), rowsShown.Count - VisibleRows));
        if (first != firstRow)
        {
            firstRow = first;
            FillRows();
        }
    }

    private void OnSummaryScrollChanged(float value)
    {
        lastSummaryScroll = value;
        GuiElementContainer container = base.SingleComposer?.GetContainer("summary-content");
        if (container != null)
        {
            container.Bounds.fixedY = 0f - value;
            container.Bounds.CalcWorldBounds();
        }
    }

    /// <summary>Scrolls the area under the mouse by hand: with two scrollbars in one dialog the
    /// game would otherwise pick one regardless of where the cursor is.</summary>
    private bool TryWheelScroll(ElementBounds area, string scrollbarKey, float visH, float totalH, float step, Action<float> apply, MouseWheelEventArgs args)
    {
        if (area == null || totalH <= visH || !IsInside(area, capi.Input.MouseX, capi.Input.MouseY))
        {
            return false;
        }
        GuiElementScrollbar bar = base.SingleComposer?.GetScrollbar(scrollbarKey);
        if (bar == null)
        {
            return false;
        }
        float delta = (args.deltaPrecise != 0f) ? args.deltaPrecise : args.delta;
        float pos = Math.Max(0f, Math.Min(totalH - visH, bar.CurrentYPosition - delta * step));
        bar.CurrentYPosition = pos;
        apply(pos);
        args.SetHandled();
        return true;
    }

    /// <summary>
    /// The visible colour rows (at most <see cref="VisibleRows"/>): fixed frames, with texts and the colour
    /// swatch filled by <see cref="FillRows"/> for the rows scrolled into view.
    /// </summary>
    private void AddRowSlots(GuiComposer composer, double x0, double y0, int rowW)
    {
        nameBoxes.Clear();
        rowSlots = Math.Min(rowsShown.Count, VisibleRows);
        // The same 6 px to the right edge of the row as from its left edge to the swatch.
        double clearX = rowW - 6.0 - 110.0;
        CairoFont rgbFont = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.9, 0.9, 0.95, 1.0 });
        CairoFont idxFont = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.6, 0.65, 1.0 });
        // The block box starts after the widest caption of this model, with the same 8 px as before the Clear button.
        const double TextX = 54.0;
        captionW = Math.Max(captionW, MeasureCaptions(rgbFont));
        double nameX = Math.Ceiling(TextX + captionW + 8.0);
        double nameW = clearX - 8.0 - nameX;
        for (int s = 0; s < rowSlots; s++)
        {
            int slot = s;
            double ry = y0 + s * ROW_H;
            composer.AddStaticCustomDraw(ElementBounds.Fixed(x0, ry, rowW, 50.0), delegate (Context ctx, ImageSurface surface, ElementBounds bb)
            {
                ctx.SetSourceRGBA(0.12, 0.13, 0.15, 0.7);
                ctx.Rectangle(bb.drawX, bb.drawY, bb.InnerWidth, bb.InnerHeight);
                ctx.Fill();
                // The block box looks like the game's dropdown; clicking it opens the block choice.
                double s1 = GuiElement.scaled(1.0);
                VanillaWidgets.DrawDropDownBox(capi, ctx, bb.drawX + nameX * s1, bb.drawY + 11.0 * s1, nameW * s1, 28.0 * s1);
            });
            // 6 px to the row edges on the left, top and bottom (the row is 50 high).
            composer.AddInteractiveElement(new RedrawnPicture(capi, ElementBounds.Fixed(x0 + 6.0, ry + 6.0, 38.0, 38.0), delegate (Context ctx, ImageSurface surface, ElementBounds bb)
            {
                // Drawn on its own texture: coordinates start at 0, the size is whole pixels (an even frame).
                double[] c = slotColours[slot];
                if (c == null)
                {
                    return;
                }
                ctx.SetSourceRGBA(c[0], c[1], c[2], 1.0);
                ctx.Rectangle(0.0, 0.0, surface.Width, surface.Height);
                ctx.Fill();
                ctx.SetSourceRGBA(0.0, 0.0, 0.0, 1.0);
                ctx.Rectangle(0.75, 0.75, surface.Width - 1.5, surface.Height - 1.5);
                ctx.LineWidth = 1.5;
                ctx.Stroke();
            }), "swatch" + s);
            composer.AddDynamicText("", rgbFont, ElementBounds.Fixed(x0 + TextX, ry + 7.0, nameX - TextX, 16.0), "rgb" + s);
            composer.AddDynamicText("", idxFont, ElementBounds.Fixed(x0 + TextX, ry + 26.0, nameX - TextX, 14.0), "idx" + s);
            ElementBounds nb = ElementBounds.Fixed(x0 + nameX, ry + 11.0, nameW, 28.0);
            // Draws nothing (the frame is in the row background); added so the box gets screen coordinates for clicks.
            composer.AddStaticCustomDraw(nb, delegate
            {
            });
            nameBoxes.Add(nb);
            composer.AddInteractiveElement(new HoverText(capi, CairoFont.WhiteSmallishText(), ElementBounds.Fixed(x0 + nameX + 8.0, ry + 11.0, nameW - 30.0, 28.0), () => !Covered && NameSlotAt(capi.Input.MouseX, capi.Input.MouseY) == slot), "name" + s);
            composer.AddSmallButton(Lang.T("Clear"), delegate
            {
                if (firstRow + slot < rowsShown.Count)
                {
                    OnAssignmentChanged(rowsShown[firstRow + slot], null);
                }
                return true;
            }, ElementBounds.Fixed(x0 + clearX, ry + 11.0, 110.0, 28.0), EnumButtonStyle.Small, "clear" + s);
        }
    }

    /// <summary>Widest caption seen in this window, unscaled: it only grows, so the block boxes do not jump
    /// when materials are switched on and off and the counts change.</summary>
    private double captionW;

    /// <summary>Width of the longest of the two caption lines over all colours of the model, unscaled.</summary>
    private double MeasureCaptions(CairoFont font)
    {
        double w = font.GetTextExtents("RGB 255,255,255").XAdvance;
        foreach (byte b in usedIndices)
        {
            w = Math.Max(w, font.GetTextExtents(IdxCaption(b)).XAdvance);
        }
        return w / GuiElement.scaled(1.0);
    }

    /// <summary>"idx 12 · 345 blk"; without the count while it is not known.</summary>
    private string IdxCaption(byte b)
    {
        return (colorBlockCounts.TryGetValue(b, out int n) && n > 0) ? $"idx {b} · {n} {Lang.T("blk")}" : $"idx {b}";
    }

    /// <summary>Puts the rows from <see cref="firstRow"/> on into the visible slots.</summary>
    private void FillRows()
    {
        if (base.SingleComposer == null)
        {
            return;
        }
        for (int s = 0; s < rowSlots; s++)
        {
            int row = firstRow + s;
            string rgb = "", idx = "", name = "";
            slotColours[s] = null;
            if (row < rowsShown.Count)
            {
                byte b = rowsShown[row];
                var (r, g, bl) = ColourOf(b);
                slotColours[s] = new double[3] { r / 255.0, g / 255.0, bl / 255.0 };
                rgb = $"RGB {r},{g},{bl}";
                idx = IdxCaption(b);
                name = mapping.TryGet(b, out var loc) ? ResolveBlockNameByCode(loc.ToString()) : Lang.T("— not assigned —");
            }
            base.SingleComposer.GetDynamicText("rgb" + s)?.SetNewText(rgb);
            base.SingleComposer.GetDynamicText("idx" + s)?.SetNewText(idx);
            (base.SingleComposer.GetElement("name" + s) as HoverText)?.SetText(name);
            (base.SingleComposer.GetElement("swatch" + s) as RedrawnPicture)?.Redraw();
        }
    }

    /// <summary>Visible row whose block box is under the mouse, or -1.</summary>
    private int NameSlotAt(double mx, double my)
    {
        for (int s = 0; s < nameBoxes.Count; s++)
        {
            if (firstRow + s < rowsShown.Count && IsInside(nameBoxes[s], mx, my))
            {
                return s;
            }
        }
        return -1;
    }

    /// <summary>The block choice for one colour row: closest colours first, or search every block.</summary>
    private void OpenColourPicker(byte b)
    {
        string current = mapping.TryGet(b, out var loc) ? loc.ToString() : null;
        byte[] colour = (palette != null && b < palette.Length) ? palette[b] : null;
        string title = (colour != null) ? $"RGB {colour[0]},{colour[1]},{colour[2]} · idx {b}" : $"idx {b}";
        ShowPopup(new MaterialRulePopup(capi, title, current, colour, SuggestionBlocks(), delegate (string code)
        {
            OnAssignmentChanged(b, code);
        }));
    }

    /// <summary>Opens a popup after the click is fully handled: otherwise the game focuses the clicked window
    /// again and the popup ends up behind it.</summary>
    private void ShowPopup(MaterialRulePopup popup)
    {
        rulePopup?.TryClose();
        rulePopup = popup;
        capi.Event.EnqueueMainThreadTask(delegate
        {
            if (rulePopup == popup && IsOpened())
            {
                popup.TryOpen();
            }
        }, "autochisel_rulepopup");
    }

    /// <summary>The block of one colour; without a code the colour becomes "not assigned".</summary>
    private void OnAssignmentChanged(byte paletteIndex, string code)
    {
        if (string.IsNullOrEmpty(code))
        {
            mapping.Unassign(paletteIndex);
        }
        else
        {
            mapping.Assign(paletteIndex, new AssetLocation(code));
        }
        MappingChanged();
    }

    // ------------------------------------------------------------------ materials (rules)

    /// <summary>Blocks suggested as replacements before typing: the current palette, the inventory and the model's materials.</summary>
    private List<Block> SuggestionBlocks()
    {
        List<Block> list = new List<Block>();
        HashSet<int> seen = new HashSet<int>();
        void Add(Block b)
        {
            if (b != null && b.Id != 0 && seen.Add(b.Id))
            {
                list.Add(b);
            }
        }
        foreach (InventoryBlock c in candidates)
        {
            Add(c.Block);
        }
        // The palette this model has chosen (none for "Default" and the inventory).
        MaterialPaletteData current = MaterialPalettes.Find(CurrentSource());
        if (current != null && current.key != MaterialPalettes.AllBlocksKey)
        {
            foreach (Block b in MaterialPalettes.Blocks(capi, current))
            {
                Add(b);
            }
        }
        return list;
    }

    /// <summary>Switch off / replace one material (clicked in the "Materials needed" list).</summary>
    /// <summary>Right click in the materials list: a material switches off, or on again.</summary>
    private void ToggleMaterial(string code)
    {
        MaterialRule r = rules.GetOrAdd(code);
        r.Disabled = !r.Disabled;
        RulesChanged();
    }

    /// <summary>
    /// Middle click in the materials list, as in Schematica: on a material that is on, only it stays on (if it
    /// already is the only one, all come back on); on a material that is off, every material flips.
    /// All rules change at once, then the model is rebuilt one time.
    /// </summary>
    private void IsolateMaterial(string code)
    {
        List<string> all = materialCodes;
        if (all.Count == 0)
        {
            return;
        }
        bool Off(string c) => rules.Get(c)?.Disabled ?? false;
        if (Off(code))
        {
            foreach (string c in all)
            {
                MaterialRule r = rules.GetOrAdd(c);
                r.Disabled = !r.Disabled;
            }
        }
        else
        {
            bool onlyOne = all.All(c => c == code || Off(c));
            bool anyOff = all.Any(Off);
            foreach (string c in all)
            {
                bool off = !(onlyOne && anyOff) && c != code;
                if (off || Off(c))
                {
                    rules.GetOrAdd(c).Disabled = off;
                }
            }
        }
        RulesChanged();
    }

    private void OpenRulePopup(string code, int count)
    {
        ShowPopup(new MaterialRulePopup(capi, code, count, rules, SuggestionBlocks(), RulesChanged));
    }

    /// <summary>The material under the mouse in the "Materials needed" list, or null.</summary>
    private (string code, int count)? SummaryHitAt(double mx, double my)
    {
        if (summaryAreaBounds == null || summaryHits.Count == 0 || !IsInside(summaryAreaBounds, mx, my))
        {
            return null;
        }
        GuiElementContainer c = base.SingleComposer?.GetContainer("summary-content");
        if (c == null)
        {
            return null;
        }
        double s = GuiElement.scaled(1.0);
        double lx = (mx - c.Bounds.absX) / s;
        double ly = (my - c.Bounds.absY) / s;
        foreach (var h in summaryHits)
        {
            if (lx >= h.x && lx < h.x + h.w && ly >= h.y && ly < h.y + SummaryLineH)
            {
                return (h.code, h.count);
            }
        }
        return null;
    }

    /// <summary>The block choice or the open palette list lies over the window: nothing under it reacts to the mouse.</summary>
    private bool Covered => (rulePopup?.IsOpened() ?? false) || PaletteListOpen;

    public override void OnRenderGUI(float deltaTime)
    {
        base.OnRenderGUI(deltaTime);
        if (gpuView != null && gpuView.Expand == null && OnEdit != null)
        {
            GpuModelView shown = gpuView;
            shown.Expand = () => OnEdit?.Invoke(shown);
        }
        if (gpuView != null && gpuView.Render(previewBoxBounds))
        {
        }
        else if (previewTexture != null && previewTexture.TextureId != 0 && previewBoxBounds != null)
        {
            double num = GuiElement.scaled(5.0);
            // The software picture is square: centred, not stretched over the wider box.
            double side = Math.Min(previewBoxBounds.OuterWidth, previewBoxBounds.OuterHeight) - num * 2.0;
            double num2 = previewBoxBounds.absX + (previewBoxBounds.OuterWidth - side) / 2.0;
            double num3 = previewBoxBounds.absY + (previewBoxBounds.OuterHeight - side) / 2.0;
            capi.Render.Render2DTexturePremultipliedAlpha(previewTexture.TextureId, (float)num2, (float)num3, (float)side, (float)side);
        }
        RenderPaletteSelector();
        // Hovered material of the "Materials needed" list: it can be clicked.
        if (!Covered && SummaryHitAt(capi.Input.MouseX, capi.Input.MouseY).HasValue)
        {
            GuiElementContainer c = base.SingleComposer?.GetContainer("summary-content");
            double s = GuiElement.scaled(1.0);
            double ly = (capi.Input.MouseY - c.Bounds.absY) / s;
            double lx = (capi.Input.MouseX - c.Bounds.absX) / s;
            foreach (var h in summaryHits)
            {
                if (lx >= h.x && lx < h.x + h.w && ly >= h.y && ly < h.y + SummaryLineH)
                {
                    capi.Render.RenderRectangle((float)(c.Bounds.absX + h.x * s), (float)(c.Bounds.absY + h.y * s), 60f, (float)(h.w * s), (float)(SummaryLineH * s), ColorUtil.ToRgba(50, 140, 180, 255));
                    break;
                }
            }
        }
    }

    public override void OnKeyDown(KeyEvent args)
    {
        if (!paletteListOpen)
        {
            base.OnKeyDown(args);
            return;
        }
        // The open list takes every key: typed letters go to its search line, not to game hotkeys.
        args.Handled = true;
        switch ((GlKeys)args.KeyCode)
        {
        case GlKeys.Escape:
            ClosePaletteList();
            break;
        case GlKeys.Up:
        case GlKeys.Down:
            if (paletteVisible.Count > 0)
            {
                int pos = paletteVisible.IndexOf(paletteLit) + ((args.KeyCode == (int)GlKeys.Up) ? -1 : 1);
                paletteLit = paletteVisible[GameMath.Clamp(pos, 0, paletteVisible.Count - 1)];
                ScrollPaletteToLit();
            }
            break;
        case GlKeys.Enter:
        case GlKeys.KeypadEnter:
            PickListedPalette(paletteVisible.Contains(paletteLit) ? paletteLit : -1);
            break;
        case GlKeys.BackSpace:
            if (paletteFilter.Length > 0)
            {
                paletteFilter = paletteFilter.Substring(0, paletteFilter.Length - 1);
                RefreshPaletteFilter();
            }
            break;
        }
    }

    public override void OnKeyPress(KeyEvent args)
    {
        if (!paletteListOpen)
        {
            base.OnKeyPress(args);
            return;
        }
        if (PaletteSearchable && !char.IsControl(args.KeyChar) && paletteFilter.Length < 40)
        {
            paletteFilter += args.KeyChar;
            RefreshPaletteFilter();
        }
        args.Handled = true;
    }

    /// <summary>Closes the palette list; a line of it (-1 for none) becomes the model's palette.</summary>
    private void PickListedPalette(int item)
    {
        ClosePaletteList();
        if (item >= 0 && paletteSources[item].key != CurrentSource())
        {
            PickSource(paletteSources[item].key);
        }
    }

    public override void OnGuiClosed()
    {
        ClosePaletteList();
        rulePopup?.TryClose();
        base.OnGuiClosed();
        ReleaseModel();
    }

    /// <summary>
    /// The window is never opened again (a new one is made each time), so on close it lets go of the model,
    /// its surface and the preview's graphics card buffers. The callbacks go too: they hold the model as well.
    /// </summary>
    private void ReleaseModel()
    {
        countsToken.Next();
        countsBusy = false;
        preview?.Dispose();
        preview = null;
        gpuView?.Dispose();
        gpuView = null;
        lastSurface = null;
        previewOverride = null;
        storage = null;
        onUpdated = null;
        onLoadRequested = null;
        onRulesChanged = null;
        OnEdit = null;
        MemoryRelease.Request(capi);
    }

    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (paletteListOpen)
        {
            paletteScroll -= Math.Sign(args.delta);
            ClampPaletteScroll();
            args.SetHandled();
            return;
        }
        if (gpuView != null && gpuView.OnMouseWheel(args, previewBoxBounds))
        {
            return;
        }
        if (TryWheelScroll(summaryClipBounds, "summary-scrollbar", summaryVisH, summaryTotalH, 2 * SummaryLineH, OnSummaryScrollChanged, args)
            || TryWheelScroll(rowsAreaBounds, "rows-scrollbar", rowsVisH, rowsTotalH, 54f, OnScrollChanged, args))
        {
            return;
        }
        base.OnMouseWheel(args);
    }

    public override void OnMouseDown(MouseEvent args)
    {
        if (paletteListOpen)
        {
            // The scrollbar is grabbed, the list stays open.
            if (PaletteScrollbarAt(args.X, args.Y))
            {
                paletteScrollbar.MouseDown(args);
                return;
            }
            // Any other click closes the list (not one on its search line); a click on a line picks it.
            int item = PaletteItemAt(args.X, args.Y);
            args.Handled = true;
            if (item != -2)
            {
                PickListedPalette(item);
            }
            return;
        }
        if (paletteBoxBounds != null && IsInside(paletteBoxBounds, args.X, args.Y))
        {
            args.Handled = true;
            OpenPaletteList();
            return;
        }
        int slot = NameSlotAt(args.X, args.Y);
        if (slot >= 0)
        {
            args.Handled = true;
            OpenColourPicker(rowsShown[firstRow + slot]);
            return;
        }
        var hit = SummaryHitAt(args.X, args.Y);
        if (hit.HasValue)
        {
            args.Handled = true;
            if (args.Button == EnumMouseButton.Right)
            {
                ToggleMaterial(hit.Value.code);
            }
            else if (args.Button == EnumMouseButton.Middle)
            {
                IsolateMaterial(hit.Value.code);
            }
            else
            {
                OpenRulePopup(hit.Value.code, hit.Value.count);
            }
            return;
        }
        if (gpuView != null && gpuView.OnMouseDown(args, previewBoxBounds))
        {
            return;
        }
        if (previewBoxBounds != null && IsInside(previewBoxBounds, args.X, args.Y))
        {
            dragging = true;
            dragStartX = args.X;
            dragStartY = args.Y;
            dragStartYaw = previewYaw;
            dragStartPitch = previewPitch;
            args.Handled = true;
        }
        else
        {
            base.OnMouseDown(args);
        }
    }

    public override void OnMouseMove(MouseEvent args)
    {
        if (paletteListOpen && paletteScrollbar != null && paletteScrollbar.MouseMove(args))
        {
            return;
        }
        if (gpuView != null && gpuView.OnMouseMove(args, previewBoxBounds))
        {
            return;
        }
        if (dragging)
        {
            double num = (double)args.X - dragStartX;
            double num2 = (double)args.Y - dragStartY;
            previewYaw = dragStartYaw - num * (Math.PI / 300.0);
            previewPitch = dragStartPitch - num2 * (Math.PI / 300.0);
            if (previewPitch > 1.5207963267948965)
            {
                previewPitch = 1.5207963267948965;
            }
            if (previewPitch < -1.5207963267948965)
            {
                previewPitch = -1.5207963267948965;
            }
            long elapsedMilliseconds = capi.ElapsedMilliseconds;
            if (elapsedMilliseconds - lastDragRebuildMs >= 33)
            {
                lastDragRebuildMs = elapsedMilliseconds;
                RebuildPreviewTexture();
            }
            args.Handled = true;
        }
        else
        {
            base.OnMouseMove(args);
        }
    }

    public override void OnMouseUp(MouseEvent args)
    {
        if (paletteScrollbar != null && paletteScrollbar.MouseUp(args))
        {
            return;
        }
        if (gpuView != null && gpuView.OnMouseUp(args))
        {
            return;
        }
        if (dragging)
        {
            dragging = false;
            RebuildPreviewTexture();
            args.Handled = true;
        }
        else
        {
            base.OnMouseUp(args);
        }
    }

    public override void Dispose()
    {
        preview?.Dispose();
        gpuView?.Dispose();
        DisposePaletteTextures();
        paletteListBg?.Dispose();
        paletteHoverTex?.Dispose();
        paletteScrollbar?.Dispose();
        paletteScrollbar = null;
        base.Dispose();
    }

    private static bool IsInside(ElementBounds b, double x, double y)
    {
        return x >= b.absX && x < b.absX + b.OuterWidth && y >= b.absY && y < b.absY + b.OuterHeight;
    }
}
