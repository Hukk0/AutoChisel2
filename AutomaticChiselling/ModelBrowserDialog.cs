using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Cairo;
using Newtonsoft.Json;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using ActionConsumable = Vintagestory.API.Common.ActionConsumable;
using Block = Vintagestory.API.Common.Block;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

public partial class ModelBrowserDialog : GuiDialog
{
    private sealed class CachedStats
    {
        public long TotalVoxels;

        public int BlockCount;

        public int ChiselOps;

        public int SizeX;

        public int SizeY;

        public int SizeZ;

        public float ChiselsNeeded;

        public string TimeEstimateSP;

        public bool IsColored;

        public List<byte> UsedPaletteIndices;

        public byte[][] Palette;
    }

    internal class GenStats
    {
        public long TotalVoxels;

        public int BlockCount;

        public int ChiselOps;

        public float ChiselsNeeded;

        public int SizeX;

        public int SizeY;

        public int SizeZ;

        public string TimeEstimate;
    }

    private const int CHISEL_DURABILITY = 6000;

    private const double DURABILITY_PER_OP = 1.0 / 3.0;

    private const float OPS_PER_SEC_SP = 120f;

    private const int DLG_W = 820;

    private const int INSET_H = 550;

    private const int ROW_H = 140;

    private const int TAB_H = 30;

    private const int TRASH_W = 40;

    private List<ModelInfo> models = new List<ModelInfo>();

    private Action<string, MaterialMapping> onModelSelected;

    private Action<VoxelsStorage> onGeneratedModel;

    private int nextStatsIndex = 0;

    private long bgTickId = 0L;

    private bool needsRecompose = false;

    private long lastRecomposeMs = 0L;

    private const long RECOMPOSE_THROTTLE_MS = 400L;

    private ElementBounds insetClipBounds;

    private double rowsStartYOffset = 0.0;

    private int pendingDeleteIdx = -1;

    /// <summary>Popup opened over this dialog (rename); while it is open this dialog ignores mouse input.</summary>
    private GuiDialog modalPopup;

    /// <summary>True only when the current mouse press went down on this dialog with no popup open, so a
    /// release that ends a drag/click in the popup is never taken as a click on a row here.</summary>
    private bool pressStartedHere;

    private bool ModalPopupOpen => modalPopup != null && modalPopup.IsOpened();

    /// <summary>The current press opened or picked in a dropdown list.</summary>
    private bool pressWentToChoice;

    /// <summary>What a pick in a dropdown leaves for the release of that press (opening a popup).</summary>
    private Action afterChoicePress;

    private string pendingDeleteName = null;

    private static readonly Dictionary<string, CachedStats> statsCache = new Dictionary<string, CachedStats>();

    private const int MAX_PREVIEWS_PER_FRAME = 2;

    private ElementBounds genInsetBounds;

    private ElementBounds genPreviewBoxBounds;

    /// <summary>The models' colour → block mappings: they live in the model files (<see cref="ModelMaterials"/>).</summary>
    private readonly CurrentMappings sessionMaterialMappings = new CurrentMappings();

    /// <summary>Dictionary-like access to <see cref="ModelMaterials"/>' mappings; changes are written by SavePersistedMappings.</summary>
    private sealed class CurrentMappings
    {
        public bool TryGetValue(string name, out MaterialMapping mapping)
        {
            mapping = ModelMaterials.GetCurrent(name);
            return mapping != null;
        }

        public MaterialMapping this[string name]
        {
            get => ModelMaterials.GetCurrent(name);
            set => ModelMaterials.SetCurrent(name, value);
        }

        /// <summary>Clears the model's mapping (its other materials stay). True when it had one.</summary>
        public bool Remove(string name)
        {
            bool had = ModelMaterials.GetCurrent(name) != null;
            ModelMaterials.SetCurrent(name, null);
            return had;
        }
    }

    private int currentTab = 0;

    public Action<string> OnStartCopyMode;

    public Action<string, string> OnModelRenamed;

    private string copyFilenameInput = "copy";

    /// <summary>The Copy tab already put a random name into the field (random names on).</summary>
    private bool copyNameRandomized;

    private List<string> importObjFiles = new List<string>();

    private int importSelectedIdx = -1;

    private readonly VoxelizeSettings importSettings = new VoxelizeSettings
    {
        Resolution = 64,
        FillInterior = true,
        FlipY = false,
        SwapYZ = false
    };

    private GeneratedShape importPreviewShape;

    private LoadedTexture importPreviewTexture;

    /// <summary>Import status, formatted when shown so it follows a language switch.</summary>
    private Func<string> importStatus;
    private string ImportStatusText => importStatus?.Invoke() ?? "";

    private bool importSaveAsVox = true;

    // With "Auto-render previews" off, a preview is drawn only after a click on its box:
    // these hold the model the click was for (a new model needs a new click).
    private string importRenderOnDemandFor;

    // Generators (tab + name) whose preview was switched on with a click: it stays on for them while the
    // browser is open, through tab switches and parameter changes.
    private readonly HashSet<string> genRenderOnDemand = new HashSet<string>();

    private string GenRenderKey => CurrentGen is IShapeGenerator g ? (currentTab == 5 ? "5|" : "1|") + g.Name : null;

    private bool ImportRenderAllowed => ModSettings.Instance.AutoLoadPreviews || (importRenderOnDemandFor != null && importRenderOnDemandFor == importLastBuiltFor);

    private bool GenRenderAllowed => ModSettings.Instance.AutoLoadPreviews || (GenRenderKey is string key && genRenderOnDemand.Contains(key));

    private static string ClickToRenderText => Lang.L("Click to show the 3D preview", "Нажмите, чтобы показать 3D-превью");

    /// <summary>Draws the "click to show" hint centred in a preview box.</summary>
    private static void DrawClickToRenderHint(Context ctx, double x, double y, double w, double h, double fontSize = 13.0)
    {
        ctx.SetSourceRGBA(0.6, 0.7, 0.85, 0.85);
        ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Normal);
        ctx.SetFontSize(GuiElement.scaled(fontSize));
        // Word-wrap into the box so the small model-list slot fits it too.
        List<string> lines = new List<string>();
        string line = "";
        foreach (string word in ClickToRenderText.Split(' '))
        {
            string tryLine = (line.Length == 0) ? word : (line + " " + word);
            if (line.Length > 0 && ctx.TextExtents(tryLine).Width > w - GuiElement.scaled(8.0))
            {
                lines.Add(line);
                line = word;
            }
            else
            {
                line = tryLine;
            }
        }
        if (line.Length > 0)
        {
            lines.Add(line);
        }
        double lineH = GuiElement.scaled(fontSize) * 1.3;
        double top = y + (h - lineH * lines.Count) / 2.0 + lineH * 0.8;
        for (int i = 0; i < lines.Count; i++)
        {
            TextExtents te = ctx.TextExtents(lines[i]);
            ctx.MoveTo(x + (w - te.Width) / 2.0, top + i * lineH);
            ctx.ShowText(lines[i]);
        }
    }

    private ElementBounds importPreviewBoxBounds;

    private ElementBounds importInsetBounds;

    private string importLastBuiltFor = "";

    private GpuModelView importGpu;

    private double importPreviewYaw = GpuModelView.DefaultYaw;

    private double importPreviewPitch = GpuModelView.DefaultPitch;

    private string importTextureKey = "";

    private bool importDragging = false;

    private double importDragStartX;

    private double importDragStartY;

    private double importDragStartYaw;

    private double importDragStartPitch;

    private long importLastDragRebuildMs = 0L;

    private MaterialMapping importPickedMapping;

    private VoxelsStorage cachedImportStorage;
    private bool importReleased;
    private bool genDragging = false;

    private double genDragStartX;

    private double genDragStartY;

    private double genDragStartYaw;

    private double genDragStartPitch;

    private long genLastDragRebuildMs = 0L;

    private List<IShapeGenerator> generators = new List<IShapeGenerator>();

    private int selectedGenerator = -1;

    private Dictionary<string, object> generatorParams => ActivePreview.Parameters;

    private bool saveGeneratedToVox = false;

    private float lastGenScroll = 0f;

    // Scroll positions kept while the dialog rebuilds itself (every setting change recomposes it).
    private float lastSettingsScroll = 0f;

    private float lastImportScroll = 0f;

    private int lastComposedTab = -1;

    private int lastComposedGenView = int.MinValue;

    private int lastComposedGenTab = int.MinValue;

    private float lastModelsScroll = 0f;

    private readonly PixelArtGenerator pixelArtGen = new PixelArtGenerator();

    public const int TAB_PIXELART = 5;

    private MaterialAssignmentDialog openMaterialDialog;

    private readonly List<(GuiElementTextInput input, string value)> pendingTextInputValues = new List<(GuiElementTextInput, string)>();

    private bool genPromptCopied;

    private static readonly int[] PALETTE_STEPS = new int[13]
    {
        4, 6, 8, 12, 16, 24, 32, 48, 64, 96,
        128, 192, 254
    };

    private IShapeGenerator CurrentGen
    {
        get
        {
            object obj;
            if (currentTab != 5)
            {
                obj = ((selectedGenerator >= 0 && selectedGenerator < generators.Count) ? generators[selectedGenerator] : null);
            }
            else
            {
                IShapeGenerator shapeGenerator = pixelArtGen;
                obj = shapeGenerator;
            }
            return (IShapeGenerator)obj;
        }
    }

    private bool IsGeneratorTab => currentTab == 1 || currentTab == 5;

    public override string ToggleKeyCombinationCode => "autochisel_browser";

    private static float EstimateChiselsNeeded(int ops)
    {
        return (float)Math.Ceiling((double)ops * (1.0 / 3.0) / 6000.0 * 10.0) / 10f;
    }

    private static int MappingSig(MaterialMapping mm)
    {
        if (mm == null || mm.Assignments == null || mm.Assignments.Count == 0)
        {
            return 0;
        }
        int num = 17;
        foreach (KeyValuePair<byte, string> item in mm.Assignments.OrderBy((KeyValuePair<byte, string> k) => k.Key))
        {
            // Stable across runs: the signature is part of the on-disk stats key.
            num = num * 31 + item.Key * 7 + ((item.Value != null) ? (int)PreviewCache.StableHash(item.Value) : 0);
        }
        return num;
    }

    /// <summary>
    /// Writes changed materials into their model files. A .vox can't hold them: such a model is converted to
    /// .chisel (one at a time, like "→ .chisel" does), and its materials go into the new file. Until then they are
    /// only in memory, so this goes on with the browser closed, and every conversion calls it when it is done.
    /// </summary>
    private void SavePersistedMappings()
    {
        try
        {
            ModelMaterials.FlushAll(msg => capi.Logger.Warning("[AutoChisel] " + msg));
            if (!convertBusy)
            {
                string next = ModelMaterials.VoxWithMaterials().FirstOrDefault(n => !autoConvertFailed.Contains(n));
                if (next != null)
                {
                    CompactModel(next);
                }
            }
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[AutoChisel] Failed to save material mappings: " + ex.Message);
        }
    }

    public ModelBrowserDialog(ICoreClientAPI capi, Action<string, MaterialMapping> onSelected, Action<VoxelsStorage> onGenerated)
        : base(capi)
    {
        previewLifetime = new BrowserPreviewLifetime(
            (callback, ms) => capi.Event.RegisterCallback(callback, ms, true),
            id => capi.Event.UnregisterCallback(id), ReleasePreviews);
        onModelSelected = onSelected;
        onGeneratedModel = onGenerated;
        LoadGenerators();
    }

    private bool generatorsLoading;

    /// <summary>The generators were asked for while they were being loaded.</summary>
    private bool generatorsAskedAgain;

    /// <summary>
    /// Loads user generators. Unchanged scripts come from cache instantly; otherwise compilation runs
    /// on a worker thread and the generator tab refreshes when it is done.
    /// </summary>
    private void LoadGenerators()
    {
        if (generatorsLoading)
        {
            // The script this call is about may have come too late for the load under way.
            generatorsAskedAgain = true;
            return;
        }
        if (ScriptLoader.LoadedGenerators() is List<IShapeGenerator> loaded)
        {
            SetGenerators(loaded);
            KeepGeneratorParams(ActivePreview.ParametersFor);
            return;
        }
        generatorsLoading = true;
        generatorsAskedAgain = false;
        BackgroundWork.Run(capi, () => ScriptLoader.LoadUserGenerators(capi), delegate (List<IShapeGenerator> list)
        {
            generatorsLoading = false;
            SetGenerators(list);
            KeepGeneratorParams(ActivePreview.ParametersFor);
            generatorState.Signature = null;
            AfterGeneratorsLoaded();
        }, delegate
        {
            generatorsLoading = false;
            AfterGeneratorsLoaded();
        });
    }

    private void AfterGeneratorsLoaded()
    {
        if (generatorsAskedAgain)
        {
            LoadGenerators();
        }
        // The other tabs show nothing of the generators: what the player does there goes on undisturbed.
        if (IsOpened() && (currentTab == 1 || currentTab == TAB_CATALOG))
        {
            SetupDialog();
        }
    }

    /// <summary>Replaces the generators, sorted by their shown names; the selected one stays selected when its place changes.</summary>
    private void SetGenerators(List<IShapeGenerator> list)
    {
        string selected = (selectedGenerator >= 0 && selectedGenerator < generators.Count) ? PresetKey(generators[selectedGenerator]) : null;
        generators.Clear();
        generators.AddRange(list.OrderBy(g => g.DisplayName ?? g.Name, ChoiceNameOrder));
        int at = (selected == null) ? -1 : generators.FindIndex(g => PresetKey(g) == selected);
        if (at >= 0)
        {
            selectedGenerator = at;
        }
    }

    private void ResetGeneratorParams()
    {
        generatorDeleteArmed = null;
        generatorParams.Clear();
        IShapeGenerator currentGen = CurrentGen;
        ActivePreview.ParametersFor = PresetKey(currentGen);
        if (currentGen != null)
        {
            ShapeParameter[] parameters = currentGen.Parameters;
            ShapeParameter[] array = parameters;
            ShapeParameter[] array2 = array;
            foreach (ShapeParameter shapeParameter in array2)
            {
                generatorParams[shapeParameter.Id] = shapeParameter.Default;
            }
            ApplyGeneratorPreset(currentGen);
        }
    }

    /// <summary>After the scripts are reloaded (every time the browser opens): the same generator keeps what was
    /// set in it (scale, item, …), a parameter it did not have gets its default; another generator starts afresh.</summary>
    private void KeepGeneratorParams(string prevGen)
    {
        IShapeGenerator gen = CurrentGen;
        if (gen == null || prevGen == null || PresetKey(gen) != prevGen || generatorParams.Count == 0)
        {
            ResetGeneratorParams();
            return;
        }
        Dictionary<string, object> kept = new Dictionary<string, object>(generatorParams);
        generatorParams.Clear();
        foreach (ShapeParameter p in gen.Parameters)
        {
            bool ok = kept.TryGetValue(p.Id, out object v) && v != null;
            if (ok && p.Type == ParameterType.Dropdown)
            {
                ok = p.DropdownValues != null && Array.IndexOf(p.DropdownValues, v as string) >= 0;
            }
            generatorParams[p.Id] = ok ? v : p.Default;
        }
    }

    private static string PresetKey(IShapeGenerator gen) => gen?.Name ?? "";

    /// <summary>Puts the saved settings of <paramref name="gen"/> (if any) over its defaults; a value that no
    /// longer parses for its parameter is skipped.</summary>
    private void ApplyGeneratorPreset(IShapeGenerator gen)
    {
        Dictionary<string, Dictionary<string, string>> presets = ModSettings.Instance.GeneratorPresets;
        if (presets == null || !presets.TryGetValue(PresetKey(gen), out Dictionary<string, string> saved) || saved == null)
        {
            return;
        }
        foreach (ShapeParameter p in gen.Parameters)
        {
            if (!saved.TryGetValue(p.Id, out string text) || text == null)
            {
                continue;
            }
            switch (p.Type)
            {
                case ParameterType.Checkbox:
                    if (bool.TryParse(text, out bool b))
                    {
                        generatorParams[p.Id] = b;
                    }
                    break;
                case ParameterType.Dropdown:
                    if (p.DropdownValues != null && Array.IndexOf(p.DropdownValues, text) >= 0)
                    {
                        generatorParams[p.Id] = text;
                    }
                    break;
                case ParameterType.TextInput:
                case ParameterType.ItemPicker:
                    generatorParams[p.Id] = text;
                    break;
                default:
                    if (int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n))
                    {
                        generatorParams[p.Id] = Math.Clamp(n, Math.Min(p.Min, p.Max), Math.Max(p.Min, p.Max));
                    }
                    break;
            }
        }
    }

    /// <summary>The current generator's settings as saved text.</summary>
    private Dictionary<string, string> CurrentParamsAsText(IShapeGenerator gen)
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        foreach (ShapeParameter p in gen.Parameters)
        {
            if (generatorParams.TryGetValue(p.Id, out object v) && v != null)
            {
                d[p.Id] = v is bool b ? (b ? "true" : "false") : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        return d;
    }

    private void SaveGeneratorPreset()
    {
        IShapeGenerator gen = CurrentGen;
        if (gen == null)
        {
            return;
        }
        ModSettings s = ModSettings.Instance;
        s.GeneratorPresets ??= new Dictionary<string, Dictionary<string, string>>();
        s.GeneratorPresets[PresetKey(gen)] = CurrentParamsAsText(gen);
        s.Save(capi);
    }

    /// <summary>Pixel art keeps its last settings (image, size, block palette…) without a save button: whatever
    /// is set is stored whenever the tab is drawn and differs from what was stored.</summary>
    private void AutoSavePixelArtSettings()
    {
        // Only when the params really are pixel art's (all of its ids present), never another generator's leftovers.
        if (currentTab == TAB_PIXELART && CurrentGen == pixelArtGen && pixelArtGen.Parameters.All(p => generatorParams.ContainsKey(p.Id)) && !GeneratorPresetMatches())
        {
            SaveGeneratorPreset();
        }
    }

    /// <summary>Back to the generator's defaults; its saved settings are forgotten too.</summary>
    private void ResetGeneratorToDefaults()
    {
        IShapeGenerator gen = CurrentGen;
        if (gen == null)
        {
            return;
        }
        ModSettings s = ModSettings.Instance;
        if (s.GeneratorPresets != null && s.GeneratorPresets.Remove(PresetKey(gen)))
        {
            s.Save(capi);
        }
        ResetGeneratorParams();
    }

    /// <summary>True when the current generator has saved settings equal to what is set now (the save icon lights up).</summary>
    private bool GeneratorPresetMatches()
    {
        IShapeGenerator gen = CurrentGen;
        if (gen == null || ModSettings.Instance.GeneratorPresets == null || !ModSettings.Instance.GeneratorPresets.TryGetValue(PresetKey(gen), out Dictionary<string, string> saved) || saved == null)
        {
            return false;
        }
        Dictionary<string, string> now = CurrentParamsAsText(gen);
        return now.Count == saved.Count && now.All(kv => saved.TryGetValue(kv.Key, out string v) && v == kv.Value);
    }

    private int ParamInt(string id, int fallback)
    {
        if (!generatorParams.TryGetValue(id, out var value) || value == null)
        {
            return fallback;
        }
        if (value is int result)
        {
            return result;
        }
        if (value is bool flag)
        {
            return flag ? 1 : 0;
        }
        int.TryParse(value.ToString(), out var result2);
        return result2;
    }

    private bool ParamBool(string id, bool fallback)
    {
        if (!generatorParams.TryGetValue(id, out var value) || value == null)
        {
            return fallback;
        }
        if (value is bool result)
        {
            return result;
        }
        if (value is int num)
        {
            return num != 0;
        }
        bool.TryParse(value.ToString(), out var result2);
        return result2;
    }

    private string ParamString(string id, string fallback)
    {
        if (!generatorParams.TryGetValue(id, out var value) || value == null)
        {
            return fallback;
        }
        return value.ToString();
    }

    private void ScanFileList()
    {
        // Rows of files that did not change are kept with their numbers and pictures: one deleted, renamed or added
        // model must not make the whole list load again.
        Dictionary<string, ModelInfo> known = new Dictionary<string, ModelInfo>();
        foreach (ModelInfo model in allModels)
        {
            if (!known.TryAdd(PreviewCache.ModelKey(model) + model.Extension, model))
            {
                model.PreviewTexture?.Dispose();
            }
        }
        models.Clear();
        allModels.Clear();
        nextStatsIndex = 0;
        scanGeneration++;
        statsJobRunning = false;
        if (currentFolder.Length > 0 && !Directory.Exists(System.IO.Path.Combine(ModPaths.Models, currentFolder)))
        {
            currentFolder = "";
        }
        // Materials that waited for their file are written; those of files changed outside are read again.
        ModelMaterials.FlushAll(msg => capi.Logger.Warning("[AutoChisel] " + msg));
        ModelMaterials.Refresh();
        foreach (string text in ModelFiles.GetAllRecursive())
        {
            try
            {
                FileInfo fileInfo = new FileInfo(text);
                ModelInfo row = new ModelInfo
                {
                    FileName = ModelFiles.NameFromPath(text),
                    Extension = System.IO.Path.GetExtension(text).ToLowerInvariant(),
                    // The model without its materials: changing them keeps the caches made from its voxels.
                    FileSize = ModelFiles.DataLength(text, fileInfo.Length),
                    MtimeTicks = fileInfo.LastWriteTimeUtc.Ticks,
                    StatsLoaded = false,
                    TimeEstimateSP = "..."
                };
                if (known.Remove(PreviewCache.ModelKey(row) + row.Extension, out ModelInfo old))
                {
                    row = KeepRow(old, row);
                }
                allModels.Add(row);
            }
            catch
            {
            }
        }
        foreach (ModelInfo gone in known.Values)
        {
            gone.PreviewTexture?.Dispose();
        }
        // The list shows the open folder's own models; stats are worked out only for those.
        foreach (ModelInfo m in allModels)
        {
            if (string.Equals(ModelFiles.FolderOf(m.FileName), currentFolder, StringComparison.OrdinalIgnoreCase))
            {
                models.Add(m);
            }
        }
        // Every model's cache entries are kept, not only the open folder's.
        PreviewCache.Prune(allModels, ThumbKey);
        ScanFolders();
    }

    /// <summary>
    /// The row to show for an unchanged file: the old one while its numbers hold for the model's materials. Its picture
    /// stays only in the open folder and only if it was drawn with the same materials.
    /// </summary>
    private ModelInfo KeepRow(ModelInfo old, ModelInfo fresh)
    {
        LoadedTexture picture = old.PreviewTexture;
        string pictureFor = old.ThumbFor;
        old.PreviewTexture = null;
        old.ThumbFor = null;
        // Work under way for the old list is dropped, so a missing picture is asked for again.
        old.PreviewTried = false;
        ModelInfo row = (old.StatsLoaded && !old.LoadFailed && old.StatsFor == StatsKey(old)) ? old : fresh;
        if (picture != null && picture.TextureId != 0 && pictureFor == ThumbKey(row)
            && string.Equals(ModelFiles.FolderOf(row.FileName), currentFolder, StringComparison.OrdinalIgnoreCase))
        {
            row.PreviewTexture = picture;
            row.ThumbFor = pictureFor;
            row.PreviewTried = true;
        }
        else
        {
            picture?.Dispose();
        }
        return row;
    }

    /// <summary>Key of a model's numbers: the file and the materials it has now.</summary>
    private string StatsKey(ModelInfo m)
    {
        sessionMaterialMappings.TryGetValue(m.FileName, out MaterialMapping mapping);
        return PreviewCache.ModelKey(m) + "|" + MappingSig(mapping);
    }

    /// <summary>Mapping as the model is placed: its colour → block mapping with the material rules applied.</summary>
    private MaterialMapping EffectiveMappingFor(string modelName)
    {
        if (!sessionMaterialMappings.TryGetValue(modelName, out MaterialMapping mm) || mm == null || mm.IsEmpty)
        {
            return null;
        }
        MaterialRuleSet rules = MaterialRulesStore.Peek(modelName);
        return (rules == null) ? mm : rules.Apply(mm);
    }

    /// <summary>
    /// Thumbnail key: the file plus the materials it is drawn with, so a new palette or a switched-off
    /// material draws a new thumbnail.
    /// </summary>
    private string ThumbKey(ModelInfo m)
    {
        // "view2": thumbnails are seen from +X / +Z since then (older cached ones were mirrored).
        return PreviewCache.ModelKey(m) + "|" + MappingSig(EffectiveMappingFor(m.FileName)) + "|view2";
    }

    /// <summary>Block colours and switched-off colours for a thumbnail (needs the game: main thread).</summary>
    private (byte[][] Override, HashSet<byte> Excluded) ThumbLook(ModelInfo m)
    {
        MaterialMapping eff = EffectiveMappingFor(m.FileName);
        byte[][] ov = (eff != null && !eff.IsEmpty) ? BlockColorPicker.BuildPaletteOverride(capi, eff, AllPaletteIndices) : null;
        HashSet<byte> excluded = null;
        if (sessionMaterialMappings.TryGetValue(m.FileName, out MaterialMapping mm) && mm != null)
        {
            excluded = MaterialRulesStore.Peek(m.FileName)?.ExcludedIndices(mm);
        }
        return (ov, excluded);
    }

    /// <summary>The model's materials changed: its thumbnail is drawn again.</summary>
    private void InvalidateThumb(ModelInfo m)
    {
        if (m == null)
        {
            return;
        }
        m.PreviewTexture?.Dispose();
        m.PreviewTexture = null;
        m.PreviewTried = false;
        needsRecompose = true;
    }

    /// <summary>
    /// The model's materials changed in the Colours window: the thumbnail is drawn again from the model that
    /// window already has in memory (reading a big file again would take seconds of every core). The old
    /// thumbnail stays until the new one is ready.
    /// </summary>
    private void RefreshThumbFrom(ModelInfo m, VoxelsStorage st)
    {
        if (m == null)
        {
            return;
        }
        if (st == null)
        {
            InvalidateThumb(m);
            return;
        }
        m.PreviewTried = true;
        int gen = scanGeneration;
        string thumbKey = ThumbKey(m);
        byte[][] ov = ThumbLook(m).Override;
        int v = m.ThumbToken.Next();
        BackgroundWork.RunModel(capi, delegate
        {
            ImageSurface cached = PreviewCache.LoadThumb(thumbKey);
            if (cached != null)
            {
                return cached;
            }
            // The window's model already leaves the switched-off materials out.
            ImageSurface rendered = ModelPreview.RenderFlat(ModelPreview.GetSurface(st), 100, ov);
            PreviewCache.SaveThumb(thumbKey, rendered);
            return rendered;
        }, delegate (ImageSurface img)
        {
            if (gen != scanGeneration || img == null || !m.ThumbToken.IsCurrent(v))
            {
                img?.Dispose();
                return;
            }
            m.PreviewTexture?.Dispose();
            m.PreviewTexture = ModelPreview.Upload(capi, img);
            m.ThumbFor = thumbKey;
        });
    }

    private static ImageSurface RenderThumb(VoxelsStorage st, byte[][] ov, HashSet<byte> excluded)
    {
        if (excluded != null && excluded.Count > 0)
        {
            st.SetExcludedIndices(excluded);
        }
        return ModelPreview.RenderFlat(ModelPreview.GetSurface(st), 100, ov);
    }

    /// <summary>Bumped whenever the model list is rescanned, so late background results are dropped.</summary>
    private int scanGeneration;

    private bool statsJobRunning;

    private int thumbJobsRunning;

    private const int MAX_THUMB_JOBS = 2;

    /// <summary>Loads a model and renders its thumbnail on a worker thread.</summary>
    private void RequestThumbnail(ModelInfo m)
    {
        m.PreviewTried = true;
        thumbJobsRunning++;
        int gen = scanGeneration;
        string thumbKey = ThumbKey(m);
        var look = ThumbLook(m);
        string name = m.FileName;
        BackgroundWork.RunModel(capi, delegate
        {
            ImageSurface cached = PreviewCache.LoadThumb(thumbKey);
            if (cached != null)
            {
                return cached;
            }
            VoxelsStorage voxelsStorage = new VoxelsStorage(name);
            ImageSurface rendered = (voxelsStorage.SourceVoxelCount == 0) ? null : RenderThumb(voxelsStorage, look.Override, look.Excluded);
            PreviewCache.SaveThumb(thumbKey, rendered);
            return rendered;
        }, delegate (ImageSurface img)
        {
            thumbJobsRunning--;
            if (gen != scanGeneration || img == null)
            {
                img?.Dispose();
                return;
            }
            m.PreviewTexture?.Dispose();
            m.PreviewTexture = ModelPreview.Upload(capi, img);
            m.ThumbFor = thumbKey;
            // The row is drawn once: redraw it so the "click to show" hint under the picture goes away.
            needsRecompose = true;
        }, delegate
        {
            thumbJobsRunning--;
        }, modelListJob: true);
    }

    internal sealed class StatsJobResult : IDisposable
    {
        public bool Failed;

        public long TotalVoxels;

        public int BlockCount;

        public int ChiselOps;

        public Vec3i Dims;

        public bool IsColored;

        public List<byte> UsedPaletteIndices;

        public byte[][] Palette;

        /// <summary>Thumbnail rendered from the same load, when none was cached.</summary>
        public ImageSurface Thumb;

        public void Dispose()
        {
            Thumb?.Dispose();
        }
    }

    internal static StatsJobResult MeasureCard(VoxelsStorage voxelsStorage, MaterialMapping jobMapping,
        string key, string thumbKey, bool wantThumb, (byte[][] Override, HashSet<byte> Excluded) look, int? knownOps = null)
    {
        if (voxelsStorage.SourceVoxelCount == 0 || voxelsStorage.GetBlockCount() == 0)
        {
            return new StatsJobResult
            {
                Failed = true
            };
        }
        int chiselOps = knownOps ?? ChiselConveyor.CountChiselOperations(voxelsStorage, jobMapping);
        StatsJobResult result = new StatsJobResult
        {
            TotalVoxels = voxelsStorage.GetTotalVoxelCount(),
            BlockCount = voxelsStorage.OriginalBlockCount,
            ChiselOps = chiselOps,
            Dims = voxelsStorage.GetModelDimensions(),
            IsColored = voxelsStorage.IsColored,
            UsedPaletteIndices = new List<byte>(voxelsStorage.UsedPaletteIndices),
            Palette = voxelsStorage.Palette
        };
        PreviewCache.PutStats(key, new PreviewCache.Stats
        {
            TotalVoxels = result.TotalVoxels,
            BlockCount = result.BlockCount,
            ChiselOps = result.ChiselOps,
            SizeX = result.Dims.X,
            SizeY = result.Dims.Y,
            SizeZ = result.Dims.Z,
            IsColored = result.IsColored,
            UsedPaletteIndices = result.UsedPaletteIndices,
            Palette = result.Palette
        });
        if (wantThumb && PreviewCache.LoadThumb(thumbKey) is ImageSurface cachedThumb)
        {
            result.Thumb = cachedThumb;
        }
        else if (wantThumb)
        {
            result.Thumb = RenderThumb(voxelsStorage, look.Override, look.Excluded);
            PreviewCache.SaveThumb(thumbKey, result.Thumb);
        }
        return result;
    }

    private void BackgroundComputeTick(float dt)
    {
        // Saved cards are already prepared. Other files can wait until the list is visible.
        if ((currentTab != 0 && currentTab != TAB_CONVERT) || !IsOpened()) return;
        if (statsJobRunning)
        {
            return;
        }
        while (nextStatsIndex < models.Count && models[nextStatsIndex].StatsLoaded) nextStatsIndex++;
        if (nextStatsIndex >= models.Count)
        {
            capi.World.UnregisterGameTickListener(bgTickId);
            bgTickId = 0L;
            return;
        }
        ModelInfo modelInfo = models[nextStatsIndex];
        MaterialMapping value;
        MaterialMapping materialMapping = (sessionMaterialMappings.TryGetValue(modelInfo.FileName, out value) ? value : null);
        string key = modelInfo.FileName + "|" + modelInfo.MtimeTicks + "|" + modelInfo.FileSize + "|" + MappingSig(materialMapping);
        if (statsCache.TryGetValue(key, out var value2))
        {
            if (materialMapping != null)
            {
                modelInfo.MaterialMapping = materialMapping.Clone();
            }
            modelInfo.TotalVoxels = value2.TotalVoxels;
            modelInfo.BlockCount = value2.BlockCount;
            modelInfo.ChiselOps = value2.ChiselOps;
            modelInfo.ChiselsNeeded = value2.ChiselsNeeded;
            modelInfo.SizeX = value2.SizeX;
            modelInfo.SizeY = value2.SizeY;
            modelInfo.SizeZ = value2.SizeZ;
            modelInfo.TimeEstimateSP = value2.TimeEstimateSP;
            modelInfo.IsColored = value2.IsColored;
            modelInfo.UsedPaletteIndices = ((value2.UsedPaletteIndices != null) ? new List<byte>(value2.UsedPaletteIndices) : new List<byte>());
            modelInfo.Palette = value2.Palette;
            modelInfo.StatsLoaded = true;
            modelInfo.StatsFor = key;
            nextStatsIndex++;
            needsRecompose = true;
            return;
        }
        // Measured in an earlier session and the file has not changed since.
        if (PreviewCache.TryGetStats(key, out PreviewCache.Stats disk))
        {
            ApplyStats(modelInfo, materialMapping, key, new StatsJobResult
            {
                TotalVoxels = disk.TotalVoxels,
                BlockCount = disk.BlockCount,
                ChiselOps = disk.ChiselOps,
                Dims = new Vec3i(disk.SizeX, disk.SizeY, disk.SizeZ),
                IsColored = disk.IsColored,
                UsedPaletteIndices = (disk.UsedPaletteIndices != null) ? new List<byte>(disk.UsedPaletteIndices) : new List<byte>(),
                Palette = disk.Palette
            });
            return;
        }
        // Loading and measuring the model is slow for big files: do it on a worker thread, one at a time.
        statsJobRunning = true;
        int gen = scanGeneration;
        MaterialMapping jobMapping = materialMapping?.Clone();
        string thumbKey = ThumbKey(modelInfo);
        // The thumbnail comes from the same load, unless it is cached or thumbnails are off.
        bool wantThumb = modelInfo.PreviewTexture == null || modelInfo.PreviewTexture.TextureId == 0;
        var look = wantThumb ? ThumbLook(modelInfo) : default;
        string fileName = modelInfo.FileName;
        BackgroundWork.RunModel(capi, () =>
            MeasureCard(new VoxelsStorage(fileName), jobMapping, key, thumbKey, wantThumb, look),
            delegate (StatsJobResult res)
        {
            statsJobRunning = false;
            if (gen != scanGeneration)
            {
                res.Thumb?.Dispose();
                return;
            }
            if (res.Thumb != null)
            {
                if (modelInfo.PreviewTexture == null || modelInfo.PreviewTexture.TextureId == 0)
                {
                    modelInfo.PreviewTexture?.Dispose();
                    modelInfo.PreviewTexture = ModelPreview.Upload(capi, res.Thumb);
                    modelInfo.ThumbFor = thumbKey;
                    modelInfo.PreviewTried = true;
                }
                else
                {
                    res.Thumb.Dispose();
                }
            }
            ApplyStats(modelInfo, materialMapping, key, res);
        }, delegate
        {
            statsJobRunning = false;
            if (gen == scanGeneration)
            {
                ApplyStats(modelInfo, materialMapping, key, new StatsJobResult
                {
                    Failed = true
                });
            }
        }, modelListJob: true);
    }

    private void ApplyStats(ModelInfo modelInfo, MaterialMapping materialMapping, string key, StatsJobResult res)
    {
        if (res.Failed)
        {
            modelInfo.LoadFailed = true;
        }
        else
        {
            if (materialMapping != null)
            {
                modelInfo.MaterialMapping = materialMapping.Clone();
            }
            int chiselOps = res.ChiselOps;
            modelInfo.TotalVoxels = res.TotalVoxels;
            modelInfo.BlockCount = res.BlockCount;
            modelInfo.ChiselOps = chiselOps;
            modelInfo.ChiselsNeeded = EstimateChiselsNeeded(chiselOps);
            modelInfo.SizeX = res.Dims.X;
            modelInfo.SizeY = res.Dims.Y;
            modelInfo.SizeZ = res.Dims.Z;
            modelInfo.TimeEstimateSP = FormatTime(ChiselConveyor.EstimateSeconds(capi, chiselOps));
            modelInfo.IsColored = res.IsColored;
            modelInfo.UsedPaletteIndices = res.UsedPaletteIndices;
            modelInfo.Palette = res.Palette;
            statsCache[key] = new CachedStats
            {
                TotalVoxels = modelInfo.TotalVoxels,
                BlockCount = modelInfo.BlockCount,
                ChiselOps = modelInfo.ChiselOps,
                ChiselsNeeded = modelInfo.ChiselsNeeded,
                SizeX = modelInfo.SizeX,
                SizeY = modelInfo.SizeY,
                SizeZ = modelInfo.SizeZ,
                TimeEstimateSP = modelInfo.TimeEstimateSP,
                IsColored = modelInfo.IsColored,
                UsedPaletteIndices = new List<byte>(modelInfo.UsedPaletteIndices),
                Palette = modelInfo.Palette
            };
        }
        modelInfo.StatsLoaded = true;
        modelInfo.StatsFor = key;
        if (nextStatsIndex < models.Count && models[nextStatsIndex] == modelInfo) nextStatsIndex++;
        needsRecompose = true;
    }

    private static string FormatTime(int s)
    {
        bool ru = Lang.IsRussian;
        if (s < 60)
        {
            return $"~{Math.Max(1, s)} {(ru ? "с" : "sec")}";
        }
        if (s < 3600)
        {
            return $"~{s / 60} {(ru ? "мин" : "min")}";
        }
        int value = s / 3600;
        int num = s % 3600 / 60;
        if (ru)
        {
            return (num > 0) ? $"~{value} ч {num} мин" : $"~{value} ч";
        }
        return (num > 0) ? $"~{value}h {num}m" : $"~{value}h";
    }

    private void SetupDialog()
    {
        if (previewLifetime.Closed) return;
        AutoSavePixelArtSettings();
        choiceBoxes.Clear();
        ElementBounds bounds =ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
        ElementBounds elementBounds = ElementBounds.Fixed(0.0, GuiStyle.TitleBarHeight, 820.0, 30.0);
        double num = GuiStyle.TitleBarHeight + 30.0 + 5.0;
        ElementBounds elementBounds2 = ElementBounds.Fixed(0.0, num, 820.0, 550.0);
        ElementBounds elementBounds3 = elementBounds2.RightCopy().WithFixedWidth(20.0);
        insetClipBounds = elementBounds2.ForkContainingChild(GuiStyle.HalfPadding, GuiStyle.HalfPadding, GuiStyle.HalfPadding, GuiStyle.HalfPadding);
        ElementBounds bounds2 = elementBounds2.ForkContainingChild(GuiStyle.HalfPadding, GuiStyle.HalfPadding, GuiStyle.HalfPadding, GuiStyle.HalfPadding);
        // Models tab inside a subfolder: a bar pinned to the top of the inset (back, path), the list scrolls below it.
        // The Catalog tab has its search line there.
        double headerH = (currentTab == TAB_CATALOG) ? CatalogHeaderH : ModelsHeaderHeight;
        ElementBounds modelsHeaderBounds = ElementBounds.Fixed(0.0, num, 820.0, Math.Max(1.0, headerH));
        ElementBounds modelsListBounds = ElementBounds.Fixed(0.0, num + headerH, 820.0, 550.0 - headerH);
        ElementBounds modelsBarBounds = modelsListBounds.RightCopy().WithFixedWidth(20.0);
        if ((currentTab == 0 || currentTab == TAB_CATALOG) && headerH > 0.0)
        {
            insetClipBounds = modelsListBounds.ForkContainingChild(GuiStyle.HalfPadding, 0.0, GuiStyle.HalfPadding, GuiStyle.HalfPadding);
            bounds2 = modelsListBounds.ForkContainingChild(GuiStyle.HalfPadding, 0.0, GuiStyle.HalfPadding, GuiStyle.HalfPadding);
        }
        // Tab buttons span exactly the content width and sit halfway between the title bar and
        // the content (same padded coordinates as the content, so the edges line up).
        double pad = GuiStyle.ElementToDialogPadding;
        double tabH = 26.0;
        double tabGap = 6.0;
        // Seven tabs, then square catalog, folder and settings buttons. The row spans the content and the
        // scrollbar column, so the settings button's right edge is the scrollbar's right edge.
        const double rowW = 840.0;
        double tabY = ((GuiStyle.TitleBarHeight - pad) + num) / 2.0 - tabH / 2.0;
        // Each tab is as wide as its label in bold (the open tab is drawn bold) plus padding, and the space left
        // over is shared equally, so a long translation ("Импорт меша") never touches its neighbours.
        string[] tabLabels = { Lang.T("Models"), Lang.T("Generators"), Lang.T("Import Mesh"), Lang.T("Pixel Art"), Lang.T("Copy"), Lang.L("Builder", "Строитель"), Lang.L("Converter", "Конвертер") };
        double tabsAvail = rowW - 3.0 * tabH - 9.0 * tabGap;
        CairoFont tabFont = CairoFont.SmallButtonText(EnumButtonStyle.Normal);
        double[] tabWs = tabLabels.Select(t => TextW(tabFont, t) + 20.0).ToArray();
        double tabsSum = tabWs.Sum();
        for (int ti = 0; ti < tabWs.Length; ti++)
        {
            tabWs[ti] = tabsSum <= tabsAvail ? tabWs[ti] + (tabsAvail - tabsSum) / tabWs.Length : tabWs[ti] * tabsAvail / tabsSum;
        }
        ElementBounds[] tabBounds = new ElementBounds[tabWs.Length];
        double tabX = 0.0;
        for (int ti = 0; ti < tabWs.Length; ti++)
        {
            tabBounds[ti] = ElementBounds.Fixed(tabX, tabY, tabWs[ti], tabH);
            tabX += tabWs[ti] + tabGap;
        }
        ElementBounds bounds4 = tabBounds[0];
        ElementBounds bounds5 = tabBounds[1];
        ElementBounds bounds6 = tabBounds[2];
        ElementBounds bounds7 = tabBounds[3];
        ElementBounds bounds8 = tabBounds[4];
        ElementBounds boundsBuilder = tabBounds[5];
        ElementBounds bounds9 = tabBounds[6];
        ElementBounds boundsCatalog = ElementBounds.Fixed(rowW - 3.0 * tabH - 2.0 * tabGap, tabY, tabH, tabH);
        ElementBounds boundsCatalogIcon = ElementBounds.Fixed(rowW - 3.0 * tabH - 2.0 * tabGap + 3.0, tabY + 3.0, tabH - 6.0, tabH - 6.0);
        ElementBounds boundsFolder = ElementBounds.Fixed(rowW - 2.0 * tabH - tabGap, tabY, tabH, tabH);
        ElementBounds boundsFolderIcon = ElementBounds.Fixed(rowW - 2.0 * tabH - tabGap + 3.0, tabY + 3.0, tabH - 6.0, tabH - 6.0);
        ElementBounds boundsSettings = ElementBounds.Fixed(rowW - tabH, tabY, tabH, tabH);
        ElementBounds boundsSettingsIcon = ElementBounds.Fixed(rowW - tabH + 3.0, tabY + 3.0, tabH - 6.0, tabH - 6.0);
        ElementBounds bounds3 = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding).WithSizing(ElementSizing.FitToChildren).WithChildren(elementBounds, elementBounds2, elementBounds3, bounds4, boundsCatalog, boundsCatalogIcon, bounds5, bounds6, bounds7, bounds8, boundsBuilder, bounds9, boundsFolder, boundsFolderIcon, boundsSettings, boundsSettingsIcon, modelsHeaderBounds, modelsListBounds, modelsBarBounds);
        bool sameTab = currentTab == lastComposedTab;
        lastComposedTab = currentTab;
        GuiComposer guiComposer = capi.Gui.CreateCompo("modelbrowser", bounds).AddShadedDialogBG(bounds3).AddDialogTitleBar("Auto Chisel 2", delegate
        {
            TryClose();
        })
            .BeginChildElements();
        AddTitleIcons(guiComposer);
        guiComposer.AddSmallButton(Lang.T("Models"), delegate
        {
            SwitchTab(0);
            return true;
        }, bounds4, (currentTab == 0) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabModels");
        guiComposer.AddSmallButton(Lang.T("Generators"), delegate
        {
            SwitchTab(1);
            return true;
        }, bounds5, (currentTab == 1) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabGenerators");
        guiComposer.AddSmallButton(Lang.T("Import Mesh"), delegate
        {
            SwitchTab(2);
            return true;
        }, bounds6, (currentTab == 2) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabImport");
        guiComposer.AddSmallButton(Lang.T("Pixel Art"), delegate
        {
            SwitchTab(5);
            return true;
        }, bounds7, (currentTab == 5) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabPixel");
        guiComposer.AddSmallButton(Lang.T("Copy"), delegate
        {
            SwitchTab(4);
            return true;
        }, bounds8, (currentTab == 4) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabCopy");
        guiComposer.AddSmallButton(Lang.L("Builder", "Строитель"), delegate
        {
            SwitchTab(TAB_BUILDER);
            return true;
        }, boundsBuilder, (currentTab == TAB_BUILDER) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabBuilder");
        guiComposer.AddSmallButton(Lang.L("Converter", "Конвертер"), delegate
        {
            SwitchTab(TAB_CONVERT);
            return true;
        }, bounds9, (currentTab == TAB_CONVERT) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabConvert");
        AddCatalogButton(guiComposer, boundsCatalog, boundsCatalogIcon);
        AddFolderButton(guiComposer, boundsFolder, boundsFolderIcon);
        AddSettingsTabButton(guiComposer, boundsSettings, boundsSettingsIcon);
        guiComposer.AddInset(elementBounds2, 3);
        if (currentTab == 0)
        {
            int num2 = 0;
            foreach (ModelInfo model in models)
            {
                if (model.StatsLoaded)
                {
                    num2++;
                }
            }
            bool flag = models.Count > 0 && num2 < models.Count;
            bool emptyHere = models.Count == 0 && folders.Count == 0;
            float num3 = (float)((flag ? 40.0 : 0.0) + FolderNavHeight + Math.Max(models.Count, emptyHere ? 1 : 0) * 140.0);
            modelsHeaderBar = null;
            if (headerH > 0.0)
            {
                AddModelsHeader(guiComposer, modelsHeaderBounds);
            }
            guiComposer.BeginClip(insetClipBounds).AddContainer(bounds2, "scroll-content").EndClip()
                .AddVerticalScrollbar(OnNewScrollbarValue, modelsBarBounds, "scrollbar")
                .EndChildElements();
            GuiElementContainer container = guiComposer.GetContainer("scroll-content");
            double fixedY2 = 0.0;
            rowsStartYOffset = 0.0;
            folderRowsTop = 0.0;
            if (models.Count == 0)
            {
                fixedY2 = AddFolderRows(container, 0.0);
                rowsStartYOffset = fixedY2;
                if (emptyHere)
                {
                    string emptyText = (currentFolder.Length == 0) ? Lang.L("No models found.", "Модели не найдены.") : Lang.L("This folder is empty.", "В этой папке нет моделей.");
                    // In the middle of the frame, the button of the catalog under the text.
                    CairoFont emptyFont = CairoFont.WhiteSmallText();
                    bool withCatalog = currentFolder.Length == 0;
                    double emptyTextH = TextH(emptyFont, emptyText, ModelRowW);
                    double emptyY = MiddleOf(headerH, emptyTextH + (withCatalog ? 12.0 + 32.0 : 0.0));
                    container.Add(new GuiElementStaticText(capi, emptyText, EnumTextOrientation.Center, ElementBounds.Fixed(0.0, emptyY, ModelRowW, emptyTextH + 2.0), emptyFont));
                    if (withCatalog)
                    {
                        double catalogW = CatalogButtonW();
                        AddOpenCatalogButton(container, (ModelRowW - catalogW) / 2.0, emptyY + emptyTextH + 12.0, catalogW, ofGenerators: false);
                    }
                }
            }
            else
            {
                if (flag)
                {
                    ElementBounds bounds11 = ElementBounds.Fixed(0.0, 0.0, ModelRowW, 36.0);
                    float progressPct = (float)num2 / (float)models.Count;
                    int capturedLoaded = num2;
                    int capturedTotal = models.Count;
                    string loadingText = Lang.T("Loading model stats…");
                    container.Add(new GuiElementCustomDraw(capi, bounds11, delegate (Context ctx, ImageSurface surface, ElementBounds b)
                    {
                        ctx.SetSourceRGBA(0.18, 0.18, 0.2, 0.7);
                        RoundRect(ctx, b.drawX + 2.0, b.drawY + 2.0, b.InnerWidth - 4.0, b.InnerHeight - 4.0, 3.0);
                        ctx.Fill();
                        double y = b.drawY + b.InnerHeight - GuiElement.scaled(9.0);
                        double num18 = b.InnerWidth - 12.0;
                        double barH = GuiElement.scaled(4.0);
                        ctx.SetSourceRGBA(0.3, 0.3, 0.3, 0.6);
                        RoundRect(ctx, b.drawX + 6.0, y, num18, barH, 2.0);
                        ctx.Fill();
                        ctx.SetSourceRGBA(0.55, 0.85, 0.55, 0.95);
                        RoundRect(ctx, b.drawX + 6.0, y, num18 * (double)progressPct, barH, 2.0);
                        ctx.Fill();
                        ctx.SetSourceRGBA(0.95, 0.88, 0.7, 1.0);
                        ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Bold);
                        ctx.SetFontSize(GuiElement.scaled(13.0));
                        string text = $"{loadingText}  {capturedLoaded} / {capturedTotal}";
                        TextExtents textExtents = ctx.TextExtents(text);
                        // centre the glyphs between the box top and the progress bar
                        double mid = b.drawY + (GuiElement.scaled(2.0) + (y - b.drawY)) / 2.0;
                        ctx.MoveTo(b.drawX + (b.InnerWidth - textExtents.Width) / 2.0, mid - textExtents.YBearing - textExtents.Height / 2.0);
                        ctx.ShowText(text);
                    }));
                    fixedY2 = 40.0;
                }
                // Back row and subfolders come before the models.
                fixedY2 = AddFolderRows(container, fixedY2);
                rowsStartYOffset = fixedY2;
                ElementBounds rowBounds = ElementBounds.Fixed(0.0, fixedY2, ModelRowW, 140.0);
                for (int num4 = 0; num4 < models.Count; num4++)
                {
                    AddModelRow(container, models[num4], num4, ref rowBounds);
                }
            }
            base.SingleComposer = guiComposer.Compose();
            float val = lastModelsScroll;
            GuiElementScrollbar scrollbar = base.SingleComposer.GetScrollbar("scrollbar");
            if (scrollbar != null)
            {
                float visibleH = (float)(550.0 - headerH);
                scrollbar.SetHeights(visibleH, num3);
                float val2 = Math.Max(0f, num3 - visibleH);
                float num5 = (scrollbar.CurrentYPosition = Math.Max(0f, Math.Min(val, val2)));
                float num7 = num5;
                float value = num7;
                OnNewScrollbarValue(value);
            }
            else
            {
                OnNewScrollbarValue(0f);
            }
            return;
        }
        if (currentTab == TAB_CATALOG)
        {
            ComposeCatalogTab(guiComposer, modelsHeaderBounds, insetClipBounds, bounds2, modelsBarBounds, sameTab);
            return;
        }
        if (currentTab == 3)
        {
            guiComposer.BeginClip(insetClipBounds).AddContainer(bounds2, "settings-content").EndClip()
                .AddVerticalScrollbar(OnSettingsScrollChanged, elementBounds3, "settings-scrollbar");
            guiComposer.EndChildElements();
            int num8 = BuildSettingsTab(guiComposer, elementBounds2);
            base.SingleComposer = guiComposer.Compose();
            RestoreScroll("settings-scrollbar", num8, sameTab ? lastSettingsScroll : 0f, OnSettingsScrollChanged);
            return;
        }
        if (currentTab == 2)
        {
            // Before the scroll container: that one covers the whole inset and swallows every click inside it.
            guiComposer.AddContainer(InfoPanelIn(elementBounds2), "import-info");
            guiComposer.BeginClip(insetClipBounds).AddContainer(bounds2, "import-scroll").EndClip()
                .AddVerticalScrollbar(OnImportScrollChanged, elementBounds3, "import-scrollbar");
            guiComposer.EndChildElements();
            int num9 = BuildImportTab(guiComposer, elementBounds2);
            base.SingleComposer = guiComposer.Compose();
            RestoreScroll("import-scrollbar", num9, sameTab ? lastImportScroll : 0f, OnImportScrollChanged);
            return;
        }
        if (currentTab == 4)
        {
            guiComposer.BeginClip(insetClipBounds).AddContainer(bounds2, "copy-content").EndClip()
                .AddVerticalScrollbar(OnCopyScrollChanged, elementBounds3, "copy-scrollbar");
            guiComposer.EndChildElements();
            int copyH = BuildCopyTab(guiComposer);
            base.SingleComposer = guiComposer.Compose();
            RestoreScroll("copy-scrollbar", copyH, sameTab ? lastCopyScroll : 0f, OnCopyScrollChanged);
            return;
        }
        if (currentTab == TAB_BUILDER)
        {
            guiComposer.BeginClip(insetClipBounds).AddContainer(bounds2, "builder-content").EndClip()
                .AddVerticalScrollbar(OnBuilderScrollChanged, elementBounds3, "builder-scrollbar");
            guiComposer.EndChildElements();
            int builderH = BuildBuilderTab(guiComposer);
            base.SingleComposer = guiComposer.Compose();
            RestoreScroll("builder-scrollbar", builderH, sameTab ? lastBuilderScroll : 0f, OnBuilderScrollChanged);
            return;
        }
        if (currentTab == TAB_CONVERT)
        {
            guiComposer.BeginClip(insetClipBounds).AddContainer(bounds2, "convert-content").EndClip()
                .AddVerticalScrollbar(OnConvertScrollChanged, elementBounds3, "convert-scrollbar");
            guiComposer.EndChildElements();
            int convertH = BuildConvertTab(guiComposer);
            base.SingleComposer = guiComposer.Compose();
            RestoreScroll("convert-scrollbar", convertH, sameTab ? lastConvertScroll : 0f, OnConvertScrollChanged);
            return;
        }
        // Model info and the action button sit under the preview (they do not scroll with the settings). Added before
        // the scroll container: that one covers the whole inset and swallows every click inside it.
        if (currentTab == 5 || selectedGenerator >= 0)
        {
            guiComposer.AddContainer(InfoPanelIn(elementBounds2), "gen-info");
        }
        guiComposer.BeginClip(insetClipBounds).AddContainer(bounds2, "gen-content").EndClip()
            .AddVerticalScrollbar(OnGenScrollChanged, elementBounds3, "gen-scrollbar");
        if (currentTab == 5 || selectedGenerator >= 0)
        {
            genPreviewBoxBounds = PreviewBoxIn(elementBounds2);
            guiComposer.AddStaticCustomDraw(genPreviewBoxBounds, delegate (Context ctx, ImageSurface s, ElementBounds b)
            {
                ctx.SetSourceRGBA(0.08, 0.08, 0.1, 0.85);
                RoundRect(ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight, 4.0);
                ctx.Fill();
                if (ActivePreview.Texture == null && (ActivePreview.Released || (!GenRenderAllowed && ActivePreview.Storage != null)))
                {
                    DrawClickToRenderHint(ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight);
                }
            });
        }
        else
        {
            genPreviewBoxBounds = null;
        }
        guiComposer.EndChildElements();
        UpdateGeneratorPreview();
        genInsetBounds = elementBounds2;
        GuiElementContainer container2 = guiComposer.GetContainer("gen-content");
        int num14 = BuildGeneratorUI(container2, (currentTab == 5 || selectedGenerator >= 0) ? guiComposer.GetContainer("gen-info") : null);
        base.SingleComposer = guiComposer.Compose();
        ApplyPendingTextInputValues();
        float num15 = lastGenScroll;
        bool flag2 = currentTab == lastComposedGenTab && selectedGenerator == lastComposedGenView;
        GuiElementScrollbar scrollbar2 = base.SingleComposer.GetScrollbar("gen-scrollbar");
        if (scrollbar2 != null)
        {
            scrollbar2.SetHeights(550f, num14);
            float val3 = Math.Max(0f, num14 - 550);
            float num5 = (scrollbar2.CurrentYPosition = (flag2 ? Math.Max(0f, Math.Min(num15, val3)) : 0f));
            float num17 = num5;
            float value2 = num17;
            OnGenScrollChanged(value2);
        }
        else
        {
            OnGenScrollChanged(flag2 ? num15 : 0f);
        }
        lastComposedGenTab = currentTab;
        lastComposedGenView = selectedGenerator;
    }

    private void OnGenScrollChanged(float value)
    {
        lastGenScroll = value;
        GuiElementContainer guiElementContainer = base.SingleComposer?.GetContainer("gen-content");
        if (guiElementContainer != null)
        {
            guiElementContainer.Bounds.fixedY = 3f - value;
            guiElementContainer.Bounds.CalcWorldBounds();
        }
    }

    /// <summary>Sets a 550 px tab scrollbar's content height and puts it back at <paramref name="pos"/>.</summary>
    private void RestoreScroll(string key, float totalHeight, float pos, Action<float> apply)
    {
        GuiElementScrollbar bar = base.SingleComposer.GetScrollbar(key);
        pos = Math.Max(0f, Math.Min(pos, totalHeight - 550f));
        if (bar != null)
        {
            bar.SetHeights(550f, totalHeight);
            bar.CurrentYPosition = pos;
        }
        apply(pos);
    }

    private void OnSettingsScrollChanged(float value)
    {
        lastSettingsScroll = value;
        GuiElementContainer guiElementContainer = base.SingleComposer?.GetContainer("settings-content");
        if (guiElementContainer != null)
        {
            guiElementContainer.Bounds.fixedY = 3f - value;
            guiElementContainer.Bounds.CalcWorldBounds();
        }
    }

    private void OnImportScrollChanged(float value)
    {
        lastImportScroll = value;
        GuiElementContainer guiElementContainer = base.SingleComposer?.GetContainer("import-scroll");
        if (guiElementContainer != null)
        {
            guiElementContainer.Bounds.fixedY = 3f - value;
            guiElementContainer.Bounds.CalcWorldBounds();
        }
    }

    private void AddModelRow(GuiElementContainer scrollArea, ModelInfo m, int idx, ref ElementBounds rowBounds)
    {
        ElementBounds bounds = rowBounds.FlatCopy();
        LoadedTexture previewTex = m.PreviewTexture;
        bool clickHint = false;   // list thumbnails are always drawn by themselves
        scrollArea.Add(new GuiElementCustomDraw(capi, bounds, delegate (Context ctx, ImageSurface surface, ElementBounds b)
        {
            ctx.SetSourceRGBA(0.18, 0.18, 0.2, 0.7);
            RoundRect(ctx, b.drawX + 2.0, b.drawY + 3.0, b.InnerWidth - 4.0, b.InnerHeight - 6.0, 3.0);
            ctx.Fill();
            double num11 = b.drawX + 6.0;
            double num12 = b.drawY + 6.0;
            double num13 = b.InnerHeight - 12.0;
            ctx.SetSourceRGBA(0.1, 0.1, 0.12, 0.9);
            RoundRect(ctx, num11, num12, num13, num13, 3.0);
            ctx.Fill();
            if ((previewTex == null || previewTex.TextureId == 0) && clickHint)
            {
                DrawClickToRenderHint(ctx, num11, num12, num13, num13, 10.0);
            }
            else if (previewTex == null || previewTex.TextureId == 0)
            {
                ctx.SetSourceRGBA(0.35, 0.35, 0.4, 0.7);
                ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Bold);
                ctx.SetFontSize(GuiElement.scaled(10.0));
                TextExtents textExtents = ctx.TextExtents(m.Extension);
                ctx.MoveTo(num11 + (num13 - textExtents.Width) / 2.0, num12 + (num13 + textExtents.Height) / 2.0);
                ctx.ShowText(m.Extension);
            }
        }));
        double num = 160.0;
        // Text column runs up to the Load / Colors buttons.
        double num2 = ActionColX - 10.0 - 110.0 - 10.0 - num;
        CairoFont nameFont = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
        scrollArea.Add(new GuiElementStaticText(capi, FitName(nameFont, ModelFiles.LeafOf(m.FileName), m.Extension, num2), EnumTextOrientation.Left, ElementBounds.Fixed(num, rowBounds.fixedY + 10.0, num2, 22.0), nameFont));
        if (m.StatsLoaded && m.LoadFailed)
        {
            scrollArea.Add(new GuiElementStaticText(capi, Lang.L("Failed to load (the file is missing, corrupted, or empty)", "Не удалось загрузить (файл отсутствует, повреждён или пуст)"), EnumTextOrientation.Left, ElementBounds.Fixed(num, rowBounds.fixedY + 50.0, num2, 16.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.95, 0.45, 0.45, 1.0 })));
        }
        else if (m.StatsLoaded)
        {
            scrollArea.Add(new GuiElementStaticText(capi, $"{m.SizeX} × {m.SizeZ} × {m.SizeY}  {Lang.T("voxels")}", EnumTextOrientation.Left, ElementBounds.Fixed(num, rowBounds.fixedY + 36.0, num2, 16.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.78, 0.98, 1.0 })));
            scrollArea.Add(new GuiElementStaticText(capi, $"{m.ChiselsNeeded:F1} {Lang.T("chisel-steel")}   ·   {m.BlockCount:N0} {Lang.T("blocks")}", EnumTextOrientation.Left, ElementBounds.Fixed(num, rowBounds.fixedY + 58.0, num2, 16.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.97, 0.85, 0.45, 1.0 })));
            // Worked out on every draw so it follows the speed settings (and the language) right away.
            string text = $"{FormatTime(ChiselConveyor.EstimateSeconds(capi, m.ChiselOps))}   ·   {m.ChiselOps:N0} {Lang.T("ops")}   ·   {m.TotalVoxels:N0} {Lang.T("voxels")}";
            text = Ellipsize(CairoFont.WhiteDetailText(), text, num2);
            scrollArea.Add(new GuiElementStaticText(capi, text, EnumTextOrientation.Left, ElementBounds.Fixed(num, rowBounds.fixedY + 80.0, num2, 16.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.9, 0.55, 1.0 })));
            if (m.IsColored && m.UsedPaletteIndices != null && m.UsedPaletteIndices.Count > 0)
            {
                int count = m.UsedPaletteIndices.Count;
                int num3 = ((m.MaterialMapping != null) ? m.UsedPaletteIndices.Count((byte key) => m.MaterialMapping.Assignments.ContainsKey(key)) : 0);
                byte[][] paletteCopy = m.Palette;
                List<byte> usedCopy = new List<byte>(m.UsedPaletteIndices);
                int swatchCount = Math.Min(usedCopy.Count, 16);
                double swatchSize = 14.0;
                double gap = 3.0;
                double num4 = (double)swatchCount * (swatchSize + gap);
                ElementBounds bounds2 = ElementBounds.Fixed(num, rowBounds.fixedY + 108.0, num4, swatchSize);
                scrollArea.Add(new GuiElementCustomDraw(capi, bounds2, delegate (Context ctx, ImageSurface surface, ElementBounds b)
                {
                    for (int i = 0; i < swatchCount; i++)
                    {
                        byte b2 = usedCopy[i];
                        double x = b.drawX + (double)i * (swatchSize + gap);
                        double drawY = b.drawY;
                        if (paletteCopy != null && b2 < paletteCopy.Length && paletteCopy[b2] != null)
                        {
                            byte[] array = paletteCopy[b2];
                            ctx.SetSourceRGBA((double)(int)array[0] / 255.0, (double)(int)array[1] / 255.0, (double)(int)array[2] / 255.0, 1.0);
                        }
                        else
                        {
                            ctx.SetSourceRGBA(0.5, 0.5, 0.5, 1.0);
                        }
                        RoundRect(ctx, x, drawY, swatchSize, swatchSize, 2.0);
                        ctx.Fill();
                        ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.9);
                        RoundRect(ctx, x, drawY, swatchSize, swatchSize, 2.0);
                        ctx.LineWidth = 1.0;
                        ctx.Stroke();
                    }
                }));
                double num5 = num + num4 + 10.0;
                double fixedWidth = Math.Max(20.0, num + num2 - num5);
                string text2 = $"{num3} / {count} {Lang.T("assigned")}";
                double[] color = ((num3 != count || count <= 0) ? new double[4] { 0.75, 0.72, 0.85, 1.0 } : new double[4] { 0.55, 0.9, 0.65, 1.0 });
                scrollArea.Add(new GuiElementStaticText(capi, text2, EnumTextOrientation.Left, ElementBounds.Fixed(num5, rowBounds.fixedY + 108.0, fixedWidth, 16.0), CairoFont.WhiteDetailText().WithColor(color)));
            }
        }
        else
        {
            scrollArea.Add(new GuiElementStaticText(capi, $"{Lang.T("Loading stats…")} ({m.FileSize / 1024} KB)", EnumTextOrientation.Left, ElementBounds.Fixed(num, rowBounds.fixedY + 50.0, num2, 16.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.5, 0.5, 0.5, 1.0 })));
        }
        int capturedIdx = idx;
        double num6 = 110.0;
        double num7 = 32.0;
        double fixedX = ActionColX - 10.0 - num6;
        if (m.StatsLoaded && m.LoadFailed)
        {
            AddActionColumn(scrollArea, capturedIdx, rowBounds.fixedY);
        }
        else if (m.StatsLoaded)
        {
            double num8 = (140.0 - (num7 * 2.0 + 12.0)) / 2.0;
            double num9 = num8 + num7 + 12.0;
            scrollArea.Add(new GuiElementTextButton(capi, Lang.T("Load"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
            {
                OnSelectModel(capturedIdx);
                return true;
            }, ElementBounds.Fixed(fixedX, rowBounds.fixedY + num8, num6, num7), EnumButtonStyle.Small));
            // Every model gets Colours: a model without colours shows its one material there.
            scrollArea.Add(new GuiElementTextButton(capi, Lang.T("Colors"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
            {
                OpenMaterialAssignment(capturedIdx);
                return true;
            }, ElementBounds.Fixed(fixedX, rowBounds.fixedY + num9, num6, num7), EnumButtonStyle.Small));
            AddActionColumn(scrollArea, capturedIdx, rowBounds.fixedY);
        }
        else
        {
            double num10 = 60.0;
            scrollArea.Add(new GuiElementStaticText(capi, "—", EnumTextOrientation.Center, ElementBounds.Fixed(fixedX, rowBounds.fixedY + num10, num6, 20.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.4, 0.4, 0.45, 0.8 })));
        }
        rowBounds = rowBounds.BelowCopy();
    }

    // ---- one margin for every tab: 10 px from the frame on the left, on top and before the scrollbar.
    // The scrolled containers start 5 px inside the 820-px frame (3 px from its top), so in their coordinates:

    /// <summary>Left edge of a tab's contents.</summary>
    private const double TabLeft = 5.0;

    /// <summary>Right edge of a tab's contents, 10 px before the scrollbar.</summary>
    private const double TabRight = 805.0;

    /// <summary>Top of a tab's contents.</summary>
    private const double TabTop = 7.0;

    /// <summary>Top of a tab that starts with a line of text: its letters (not its line box) start where a button would.</summary>
    private const double TabTextTop = TabTop - 4.0;

    // Scroll height of a tab = the bottom of its last element + one of these, so the gap under it, scrolled to the
    // end, is the same as the gap at its sides: 10 px, and 6 px for rows that span the whole width.
    private const double TabEndControl = 12.0;
    private const double TabEndText = 8.0;
    private const double TabEndRow = 7.0;

    /// <summary>Right edge of the settings column beside a preview, 10 px before the preview.</summary>
    private const double TabColRight = 455.0;

    /// <summary>The margin itself; also the gap between the settings column and the preview.</summary>
    private const double PreviewGap = 10.0;

    /// <summary>Side of the square preview in the top right corner of the frame (820 − 470 − 10).</summary>
    private const double PreviewSide = 340.0;

    /// <summary>The preview box inside the frame, with <see cref="PreviewGap"/> above it and on its right.</summary>
    private static ElementBounds PreviewBoxIn(ElementBounds frame)
    {
        return frame.ForkContainingChild(820.0 - PreviewGap - PreviewSide, PreviewGap, PreviewGap, 550.0 - PreviewGap - PreviewSide);
    }

    /// <summary>The panel under the preview: model info and the action button.</summary>
    private static ElementBounds InfoPanelIn(ElementBounds frame)
    {
        return frame.ForkContainingChild(820.0 - PreviewGap - PreviewSide, InfoPanelTop, PreviewGap, 0.0);
    }

    /// <summary>Top of the info panel under the generator / import preview (inset coordinates).</summary>
    private const double InfoPanelTop = PreviewGap + PreviewSide + 10.0;

    /// <summary>Width of the info panel under the preview (same as the preview).</summary>
    private const double InfoPanelW = PreviewSide;

    private int BuildGeneratorUI(GuiElementContainer area, GuiElementContainer info)
    {
        int pageCount = generators.Count + 1;
        double y = currentTab == TAB_PIXELART ? TabTextTop : TabTop;
        pendingTextInputValues.Clear();
        if (currentTab != 5 && selectedGenerator < 0)
        {
            BuildOwnGeneratorPage(area, ref y, Wrap);
            return (int)Math.Ceiling(y + TabEndControl);
        }
        IShapeGenerator currentGen = CurrentGen;
        if (currentGen == null)
        {
            return (int)(y + 10.0);
        }
        if (currentTab == 5)
        {
            CairoFont titleFont = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
            // Left, with the note close under it: the same place as the title of the mesh import tab.
            area.Add(new GuiElementStaticText(capi, Ellipsize(titleFont, currentGen.DisplayName ?? currentGen.Name, TabColRight - TabLeft), EnumTextOrientation.Left, ElementBounds.Fixed(TabLeft, y, TabColRight - TabLeft, 22.0), titleFont));
        }
        else
        {
            area.Add(new FixedSizeTextButton(capi, "<", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
            {
                selectedGenerator = Wrap(selectedGenerator - 1);
                ResetGeneratorParams();
                SetupDialog();
                return true;
            }, ElementBounds.Fixed(TabLeft, y, 32.0, 28.0), EnumButtonStyle.Small));
            // < name > save reset share, over the whole settings column. The generators of the mod have no "share"; the rest
            // keeps its place then: an arrow that moved would put another button under the mouse.
            AddGeneratorChoiceBox(area, TabLeft + 36.0, y, 266.0);
            CairoFont titleFont2 = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
            titleFont2 = ChoiceFontFor(titleFont2, currentGen.DisplayName ?? currentGen.Name, 230.0);
            string genTitle = Ellipsize(titleFont2, currentGen.DisplayName ?? currentGen.Name, 230.0);
            area.Add(new GuiElementStaticText(capi, genTitle, EnumTextOrientation.Center, ChoiceTextBounds(titleFont2, genTitle, TabLeft + 36.0, y, 266.0), titleFont2));
            area.Add(new FixedSizeTextButton(capi, ">", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
            {
                selectedGenerator = Wrap(selectedGenerator + 1);
                ResetGeneratorParams();
                SetupDialog();
                return true;
            }, ElementBounds.Fixed(TabLeft + 306.0, y, 32.0, 28.0), EnumButtonStyle.Small));
        }
        // Save this generator's settings (applied next time it is opened) / back to its defaults.
        // Pixel art needs neither: it remembers its settings by itself (see AutoSavePixelArtSettings).
        if (currentTab != TAB_PIXELART)
        {
            AddGenIconButton(area, TabColRight - 104.0, y, DrawSaveIcon, GeneratorPresetMatches, delegate
            {
                SaveGeneratorPreset();
                SetupDialog();
            });
            AddGenIconButton(area, TabColRight - 68.0, y, DrawResetIcon, () => false, delegate
            {
                ResetGeneratorToDefaults();
                SetupDialog();
            });
            AddGeneratorSharing(area, currentGen, TabColRight - 32.0, y);
        }
        bool isPixelArt = currentTab == TAB_PIXELART;
        y += isPixelArt ? 26.0 : 40.0;
        GuiElementStaticText guiElementStaticText = new GuiElementStaticText(capi, currentGen.Description, EnumTextOrientation.Left, ElementBounds.Fixed(TabLeft, y, TabColRight - TabLeft, 96.0), CairoFont.WhiteDetailText().WithColor(isPixelArt ? new double[4] { 0.65, 0.75, 0.85, 0.85 } : new double[4] { 0.6, 0.7, 0.8, 0.8 }));
        area.Add(guiElementStaticText);
        guiElementStaticText.Bounds.CalcWorldBounds();
        double num = guiElementStaticText.GetTextHeight() / (double)Math.Max(0.0001f, RuntimeEnv.GUIScale);
        y += num + 6.0;
        y += AddPreviewLifetimeNote(area, y) + (isPixelArt ? 12.0 : 8.0);
        ShapeParameter[] parameters = currentGen.Parameters;
        bool flag = false;
        ShapeParameter[] array = parameters;
        ShapeParameter[] array2 = array;
        // Lay the rows out from the real text: controls start right after the longest label,
        // every "- value +" fits its largest value, and a label that is still too long gets "…".
        const double ColX = TabLeft;
        const double ColRight = TabColRight;
        CairoFont paramFont = CairoFont.WhiteSmallishText();
        CairoFont choiceFont = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
        List<string> valueSamples = new List<string>();
        // Room every dropdown needs for its own longest choice (plus the ▾ mark).
        Dictionary<string, double> dropMidOf = new Dictionary<string, double>();
        // The longest choice of all, uncapped: the fields take it when the labels leave the room.
        double longestChoiceW = 0.0;
        foreach (ShapeParameter p0 in array2)
        {
            if (p0.Type == ParameterType.Dropdown)
            {
                string[] shown = (p0.DropdownLabels != null && p0.DropdownValues != null && p0.DropdownLabels.Length == p0.DropdownValues.Length) ? p0.DropdownLabels : (p0.DropdownValues ?? Array.Empty<string>());
                double w = 64.0;
                foreach (string opt in shown)
                {
                    w = Math.Max(w, TextW(choiceFont, opt ?? "") + 36.0);
                }
                longestChoiceW = Math.Max(longestChoiceW, Math.Ceiling(w));
                // Capped so the label column keeps a fair share of the row: longer names are drawn smaller (ChoiceFontFor);
                // the box grows a little more only for a name that does not fit at the smallest size either.
                double cap = Math.Max(180.0, Math.Min(200.0, (w - 36.0) * 0.73 + 32.0));
                dropMidOf[p0.Id ?? ""] = Math.Ceiling(Math.Min(w, cap));
            }
            else if (p0.Type != ParameterType.Checkbox && p0.Type != ParameterType.TextInput && p0.Type != ParameterType.ItemPicker)
            {
                valueSamples.Add(p0.Max.ToString());
                valueSamples.Add(p0.Min.ToString());
                valueSamples.Add(ParamInt(p0.Id, p0.Min).ToString());
            }
        }
        double genValW = ValueBoxW(valueSamples.ToArray());
        double DropMid(ShapeParameter p1) => dropMidOf.TryGetValue(p1.Id ?? "", out double w) ? w : 100.0;
        // A short text field (a code: MaxLength up to 12) is sized to fit it; a long one fills the row.
        bool ShortText(ShapeParameter p1) => p1.MaxLength > 0 && p1.MaxLength <= 12;
        double ShortTextW(ShapeParameter p1) => Math.Ceiling(Math.Max(64.0, TextW(CairoFont.ButtonText(), new string('0', p1.MaxLength)) + 24.0));
        // The value box of a typed number fits its range and what is typed now, not MaxLength zeros.
        double TypedNumberW(ShapeParameter p1) => ValueBoxW(
            p1.NumMin > double.MinValue ? p1.NumMin.ToString("0.###") : "-999",
            p1.NumMax < double.MaxValue ? p1.NumMax.ToString("0.###") : "9999",
            ParamString(p1.Id, (p1.Default as string) ?? ""));
        double CtrlWOf(ShapeParameter p1) => p1.Type switch
        {
            ParameterType.Checkbox => ToggleW(),
            ParameterType.Dropdown => StepBtnW * 2.0 + StepGap * 2.0 + DropMid(p1),
            ParameterType.TextInput => p1.Step > 0.0 ? StepperW(Math.Min(180.0, TypedNumberW(p1))) : ShortText(p1) ? ShortTextW(p1) : 160.0,
            ParameterType.ItemPicker => 160.0,
            _ => StepperW(genValW)
        };
        double widestCtrl = array2.Length == 0 ? 0.0 : array2.Max(CtrlWOf);
        // One control column for every row (forms guidelines: keep the column straight); a label that does not
        // fit beside it goes on its own line above its control.
        double ctrlX = ControlColumn(ColX, ColRight, widestCtrl, array2.Select((ShapeParameter p2) => (p2.Label ?? p2.Id, paramFont, 0.0)).ToArray());
        // Lists and long texts are as wide as the widest one here; "- value +", ON/OFF and short values keep their own
        // small size and stand in the middle of that width, so everything shares one axis.
        double FieldWOf(ShapeParameter p1) => p1.Type == ParameterType.Checkbox ? 0.0
            : p1.Type == ParameterType.Dropdown ? StepperW(longestChoiceW)
            : p1.Type == ParameterType.ItemPicker || (p1.Type == ParameterType.TextInput && p1.Step <= 0.0 && !ShortText(p1)) ? LongFieldW
            : CtrlWOf(p1);
        double fieldW = Math.Max(120.0, Math.Min(array2.Length == 0 ? 0.0 : array2.Max(FieldWOf), ColRight - ctrlX));
        double fieldMidW = fieldW - StepBtnW * 2.0 - StepGap * 2.0;
        // One size for every "- value +" of the page: "-" and "+" make straight columns.
        double stepMidW = Math.Min(fieldMidW, array2.Where(p1 => p1.Type == ParameterType.TextInput && p1.Step > 0.0).Select(TypedNumberW).Append(genValW).Max());
        double stepX = MiddleX(ctrlX, fieldW, StepperW(stepMidW));
        foreach (ShapeParameter shapeParameter in array2)
        {
            string pId = shapeParameter.Id;
            y += AddRowLabel(area, shapeParameter.Label ?? pId, ColX, y, ctrlX, paramFont, ColRight, centerTall: true);
            double labelTrail = rowLabelTrail;
            double num3 = 20.0;
            if (shapeParameter.Type == ParameterType.Checkbox)
            {
                string id = pId;
                object obj = shapeParameter.Default;
                int num4;
                if (obj is bool)
                {
                    flag = (bool)obj;
                    num4 = 1;
                }
                else
                {
                    num4 = 0;
                }
                bool flag2 = ParamBool(id, (byte)(num4 & (flag ? 1 : 0)) != 0);
                AddToggle(area, MiddleX(ctrlX, fieldW, ToggleW()), y, flag2, delegate
                {
                    generatorParams[pId] = !ParamBool(pId, fallback: false);
                    SetupDialog();
                    return true;
                });
            }
            else if (shapeParameter.Type == ParameterType.Dropdown)
            {
                string value = ParamString(pId, "");
                string[] array3 = shapeParameter.DropdownValues ?? new string[1] { "(none)" };
                int num5 = Array.IndexOf(array3, value);
                if (num5 < 0)
                {
                    num5 = 0;
                    if (array3.Length != 0)
                    {
                        generatorParams[pId] = array3[0];
                    }
                }
                string[] labels = shapeParameter.DropdownLabels;
                string[] shownNames = array3.Select((string v, int k) => (labels != null && labels.Length == array3.Length && labels[k] != null) ? labels[k] : (v ?? "")).ToArray();
                if (currentTab != TAB_PIXELART && array3.Length > 0)
                {
                    // "None" first, then alphabetical, the list and the arrows alike; copies, so the script's own arrays stay as they are.
                    string[] unsortedValues = array3, unsortedNames = shownNames;
                    int[] order = Enumerable.Range(0, array3.Length)
                        .OrderBy(k => IsNoneChoice(unsortedValues[k], unsortedNames[k]) ? 0 : 1)
                        .ThenBy(k => unsortedNames[k], ChoiceNameOrder).ToArray();
                    array3 = order.Select(k => unsortedValues[k]).ToArray();
                    shownNames = order.Select(k => unsortedNames[k]).ToArray();
                    num5 = Array.IndexOf(order, num5);
                }
                double dropMidW = fieldMidW;
                int ic = num5;
                int lc = array3.Length;
                string[] vc = array3;
                area.Add(new FixedSizeTextButton(capi, "<", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
                {
                    generatorParams[pId] = vc[(ic - 1 + lc) % lc];
                    SetupDialog();
                    return true;
                }, ElementBounds.Fixed(ctrlX, y, StepBtnW, CtrlH), EnumButtonStyle.Small));
                AddChoiceBox(area, "param:" + pId, ctrlX + StepBtnW + StepGap, y, dropMidW, CtrlH, shownNames, num5, delegate (int k)
                {
                    generatorParams[pId] = vc[k];
                    SetupDialog();
                });
                CairoFont nameFont = ChoiceFontFor(choiceFont, shownNames[num5], dropMidW - 30.0);
                string text = Ellipsize(nameFont, shownNames[num5], dropMidW - 30.0);
                area.Add(new GuiElementStaticText(capi, text, EnumTextOrientation.Center, ChoiceTextBounds(nameFont, text, ctrlX + StepBtnW + StepGap, y, dropMidW), nameFont));
                area.Add(new FixedSizeTextButton(capi, ">", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
                {
                    generatorParams[pId] = vc[(ic + 1) % lc];
                    SetupDialog();
                    return true;
                }, ElementBounds.Fixed(ctrlX + StepBtnW + StepGap * 2.0 + dropMidW, y, StepBtnW, CtrlH), EnumButtonStyle.Small));
            }
            else if (shapeParameter.Type == ParameterType.TextInput && shapeParameter.Step > 0.0)
            {
                // a number: "- value +", the value still opens the text box
                ShapeParameter numP = shapeParameter;
                string shownNum = ParamString(pId, (numP.Default as string) ?? "");
                double valW = stepMidW;
                AddStepper(area, stepX, y, valW, Ellipsize(ValueFont, string.IsNullOrEmpty(shownNum) ? "…" : shownNum, valW - 12.0), delegate
                {
                    StepNumber(numP, -1);
                    return true;
                }, delegate
                {
                    OpenTextInputPopup(numP.Id, numP.Label ?? numP.Id);
                    return true;
                }, delegate
                {
                    StepNumber(numP, 1);
                    return true;
                });
            }
            else if (shapeParameter.Type == ParameterType.TextInput)
            {
                string text2 = ParamString(pId, (shapeParameter.Default as string) ?? "");
                string text3 = text2;
                if (string.IsNullOrEmpty(text3))
                {
                    text3 = Lang.T("(type here)");
                }
                double inputW = ShortText(shapeParameter) ? Math.Min(fieldW, ShortTextW(shapeParameter)) : fieldW;
                text3 = Ellipsize(CairoFont.ButtonText(), text3, inputW - 20.0);
                string capturedPId = pId;
                string capturedLabel = shapeParameter.Label;
                area.Add(new FixedSizeTextButton(capi, text3, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
                {
                    OpenTextInputPopup(capturedPId, capturedLabel);
                    return true;
                }, ElementBounds.Fixed(MiddleX(ctrlX, fieldW, inputW), y, inputW, CtrlH), EnumButtonStyle.Small));
            }
            else if (shapeParameter.Type == ParameterType.ItemPicker)
            {
                string value = ParamString(pId, (shapeParameter.Default as string) ?? "");
                string shown = string.IsNullOrWhiteSpace(value) ? Lang.L("(choose)", "(выбрать)") : CollectiblePickerPopup.DisplayName(capi, value);
                double inputW = fieldW;
                shown = Ellipsize(CairoFont.ButtonText(), shown, inputW - 20.0);
                string capturedPId = pId;
                string capturedLabel = shapeParameter.Label ?? pId;
                area.Add(new FixedSizeTextButton(capi, shown, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
                {
                    new CollectiblePickerPopup(capi, capturedLabel, ParamString(capturedPId, ""), delegate (string picked)
                    {
                        generatorParams[capturedPId] = picked ?? "";
                        UpdateGeneratorPreview();
                        needsRecompose = true;
                    }).TryOpen();
                    return true;
                }, ElementBounds.Fixed(ctrlX, y, inputW, CtrlH), EnumButtonStyle.Small));
            }
            else
            {
                int num6 = ParamInt(pId, (shapeParameter.Default is int num7) ? num7 : shapeParameter.Min);
                int pMin = shapeParameter.Min;
                int pMax = shapeParameter.Max;
                string capturedPId2 = pId;
                string capturedLabel2 = shapeParameter.Label;
                int capturedPMin = pMin;
                int capturedPMax = pMax;
                AddStepper(area, stepX, y, stepMidW, num6.ToString(), delegate
                {
                    generatorParams[pId] = Math.Max(pMin, ParamInt(pId, pMin) - 1);
                    SetupDialog();
                    return true;
                }, delegate
                {
                    OpenNumberInputPopup(capturedLabel2, ParamInt(capturedPId2, capturedPMin), capturedPMin, capturedPMax, isInt: true, delegate (double v)
                    {
                        generatorParams[capturedPId2] = (int)v;
                        SetupDialog();
                    });
                    return true;
                }, delegate
                {
                    generatorParams[pId] = Math.Min(pMax, ParamInt(pId, pMin) + 1);
                    SetupDialog();
                    return true;
                });
            }
            y += Math.Max(38.0, num3 + 12.0) + labelTrail;
        }
        y += 8.0;
        // Model info + the action button live under the preview (falls back to the settings column without one).
        GuiElementContainer panel = info ?? area;
        double ix = info != null ? 0.0 : TabLeft;
        double iw = info != null ? InfoPanelW : 440.0;
        double iy = info != null ? 0.0 : y + 10.0;
        // Under the preview everything is centred on the preview's width.
        EnumTextOrientation align = info != null ? EnumTextOrientation.Center : EnumTextOrientation.Left;
        if (ActivePreview.Stats != null)
        {
            panel.Add(new GuiElementStaticText(capi, $"{ActivePreview.Stats.SizeX} x {ActivePreview.Stats.SizeZ} x {ActivePreview.Stats.SizeY}  {Lang.T("voxels")}", align, ElementBounds.Fixed(ix, iy, iw, 18.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.6, 0.78, 0.95, 1.0 })));
            iy += 22.0;
            panel.Add(new GuiElementStaticText(capi, Ellipsize(CairoFont.WhiteDetailText(), $"{ActivePreview.Stats.ChiselsNeeded:F1} {Lang.T("chisel-steel")}   ·   {ActivePreview.Stats.BlockCount:N0} {Lang.T("blocks")}", iw), align, ElementBounds.Fixed(ix, iy, iw, 18.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.95, 0.87, 0.5, 1.0 })));
            iy += 22.0;
            panel.Add(new GuiElementStaticText(capi, Ellipsize(CairoFont.WhiteDetailText(), $"{FormatTime(ChiselConveyor.EstimateSeconds(capi, ActivePreview.Stats.ChiselOps))}   ·   {ActivePreview.Stats.ChiselOps:N0} {Lang.T("ops")}", iw), align, ElementBounds.Fixed(ix, iy, iw, 18.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.5, 0.88, 0.5, 1.0 })));
            iy += 22.0;
            panel.Add(new GuiElementStaticText(capi, $"{ActivePreview.Stats.TotalVoxels:N0} {Lang.T("voxels total")}", align, ElementBounds.Fixed(ix, iy, iw, 16.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.5, 0.55, 0.6, 0.8 })));
            iy += 26.0;
        }
        else
        {
            iy += AddWrapped(panel, Lang.T(ActivePreview.Status ?? "Computing stats…") + (ActivePreview.Computing ? MemoryNote(ActivePreview.Job) : ""), ix, iy, iw, CairoFont.WhiteDetailText().WithColor(new double[4] { 0.5, 0.5, 0.5, 0.7 }), align) + 6.0;
            iy += AddVoxelLimitButton(panel, ActivePreview.Status, ActivePreview.Job, ix, iy, iw, info != null);
            iy += 4.0;
        }
        string text4 = ((currentGen.Action == GeneratorAction.SaveAndLoad) ? Lang.L("Save · Load", "Сохранить · Загрузить") : Lang.T("Save"));
        double genBtnW = Math.Min(iw, ButtonW(text4, 240.0));
        panel.Add(new GuiElementTextButton(capi, text4, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            OnGenerate();
            return true;
        }, ElementBounds.Fixed(info != null ? ix + (iw - genBtnW) / 2.0 : ix, iy, genBtnW, 34.0)));
        iy += 44.0;
        if (info == null)
        {
            y = iy;
        }
        // the last row step already holds 10 px under its control
        return (int)Math.Ceiling(y - 8.0 - 10.0 + TabEndControl);
        int Wrap(int v)
        {
            return ((v + 1) % pageCount + pageCount) % pageCount - 1;
        }
    }

    private void BuildOwnGeneratorPage(GuiElementContainer area, ref double y, Func<int, int> wrap)
    {
        // Centred in the frame (405 is the middle of the container).
        double num = 255.0;
        area.Add(new FixedSizeTextButton(capi, "<", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            selectedGenerator = wrap(selectedGenerator - 1);
            genPromptCopied = false;
            ResetGeneratorParams();
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(num, y, 32.0, 28.0), EnumButtonStyle.Small));
        AddGeneratorChoiceBox(area, num + 36.0, y, 228.0);
        // Until the first list is there: why there is nothing else to choose.
        string pageTitle = (generatorsLoading && generators.Count == 0) ? Lang.L("Loading generators…", "Загрузка генераторов…") : Lang.T("Your own generator");
        CairoFont pageTitleFont = ChoiceFontFor(CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold), pageTitle, 192.0);
        area.Add(new GuiElementStaticText(capi, Ellipsize(pageTitleFont, pageTitle, 192.0), EnumTextOrientation.Center, ElementBounds.Fixed(num + 40.0, TextTop(pageTitleFont, y), 204.0, LineH(pageTitleFont) + 2.0), pageTitleFont));
        area.Add(new FixedSizeTextButton(capi, ">", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            selectedGenerator = wrap(selectedGenerator + 1);
            genPromptCopied = false;
            ResetGeneratorParams();
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(num + 300.0 - 32.0, y, 32.0, 28.0), EnumButtonStyle.Small));
        // The same gap above the name row, under it and between the boxes; the same margin inside the box.
        y += 28.0 + PreviewGap;
        double num2 = 145.0;
        const double Pad = 16.0;
        const double TextY = 44.0;
        const double BtnH = 36.0; // drawn height of a 32 high text button
        const double InnerW = 520.0 - Pad * 2.0;
        // Box height follows its text so a longer translation never runs into the buttons.
        CairoFont aiNote = CairoFont.WhiteDetailText().WithColor(NoteColor);
        string aiText = Lang.T("No coding needed — let an AI write the generator for you:\n1. Click \"Open scripts folder\" and attach README.txt to a chat with Claude, ChatGPT or Gemini.\n2. Click \"Copy AI prompt\", paste it into the chat, and describe the shape you want.\n3. Save the .cs file the AI returns into the scripts folder — it shows up here next time you open this window.");
        double aiTextH = TextH(aiNote, aiText, InnerW);
        double box2H = TextY + aiTextH + 12.0 + BtnH + 8.0 + BtnH + Pad;
        area.Add(new GuiElementCustomDraw(capi, ElementBounds.Fixed(num2, y, 520.0, box2H), delegate (Context ctx, ImageSurface s, ElementBounds b)
        {
            ctx.SetSourceRGBA(0.18, 0.18, 0.2, 0.7);
            RoundRect(ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight, 3.0);
            ctx.Fill();
        }));
        area.Add(new GuiElementStaticText(capi, Lang.T("No script? Generate one with AI"), EnumTextOrientation.Center, ElementBounds.Fixed(num2, y + 12.0, 520.0, 26.0), CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold)));
        area.Add(new GuiElementStaticText(capi, aiText, EnumTextOrientation.Left, ElementBounds.Fixed(num2 + Pad, y + TextY, InnerW, aiTextH + 2.0), aiNote));
        double num3 = y + box2H - BtnH - Pad;
        double fixedY = num3 - BtnH - 8.0;
        area.Add(new GuiElementTextButton(capi, Lang.T("Open scripts folder"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            OpenScriptsFolder();
            return true;
        }, ElementBounds.Fixed(num2 + Pad, fixedY, InnerW, 32.0)));
        area.Add(new GuiElementTextButton(capi, genPromptCopied ? Lang.T("Copied!") : Lang.T("Copy AI prompt"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            CopyGeneratorPrompt();
            return true;
        }, ElementBounds.Fixed(num2 + Pad, num3, InnerW, 32.0)));
        y += box2H + PreviewGap;
        // Somebody may have made it already.
        string readyText = Lang.L("Download a generator another player has shared, or share your own: the arrow pointing up in the row of the floppy disk.", "Скачайте генератор, которым поделился другой игрок, или поделитесь своим: значок со стрелкой вверх в ряду с дискеткой.");
        double readyTextH = TextH(aiNote, readyText, InnerW);
        double readyH = TextY + readyTextH + 12.0 + BtnH + Pad;
        area.Add(new GuiElementCustomDraw(capi, ElementBounds.Fixed(num2, y, 520.0, readyH), delegate (Context ctx, ImageSurface s, ElementBounds b)
        {
            ctx.SetSourceRGBA(0.18, 0.18, 0.2, 0.7);
            RoundRect(ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight, 3.0);
            ctx.Fill();
        }));
        area.Add(new GuiElementStaticText(capi, Lang.L("Ready-made generators", "Готовые генераторы"), EnumTextOrientation.Center, ElementBounds.Fixed(num2, y + 12.0, 520.0, 26.0), CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold)));
        area.Add(new GuiElementStaticText(capi, readyText, EnumTextOrientation.Left, ElementBounds.Fixed(num2 + Pad, y + TextY, InnerW, readyTextH + 2.0), aiNote));
        area.Add(new GuiElementTextButton(capi, Lang.L("Catalog", "Каталог"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            OpenCatalog(ofGenerators: true);
            return true;
        }, ElementBounds.Fixed(num2 + Pad, y + readyH - BtnH - Pad, InnerW, 32.0)));
        y += readyH;
    }

    private void OpenScriptsFolder()
    {
        try
        {
            Process.Start("explorer.exe", ModPaths.Scripts);
        }
        catch (Exception ex)
        {
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Couldn't open the folder: ", "[Auto Chisel 2] Не удалось открыть папку: ") + ex.Message);
        }
    }

    private void CopyGeneratorPrompt()
    {
        try
        {
            capi.Forms.SetClipboardText(Lang.T(Lang.GeneratorPromptEn));
            genPromptCopied = true;
            SetupDialog();
        }
        catch (Exception ex)
        {
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Copy failed: ", "[Auto Chisel 2] Не удалось скопировать: ") + ex.Message);
        }
    }

    /// <summary>Reads a typed number ("2,5", "2.5", "×2"); false when it is not one.</summary>
    private static bool TryParseNumber(string s, out double v)
    {
        s = (s ?? "").Trim().Replace(',', '.').Replace("×", "").Replace("x", "").Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
    }

    /// <summary>"-" / "+" of a number field: to the next multiple of its step that way, within its range.</summary>
    private void StepNumber(ShapeParameter p, int dir)
    {
        if (!TryParseNumber(ParamString(p.Id, (p.Default as string) ?? ""), out double v) && !TryParseNumber(p.Default as string, out v))
        {
            v = p.NumMin > double.MinValue ? p.NumMin : 0.0;
        }
        // going down, the step of the value just below (10 - 0.5 = 9.5, not 10 - 5)
        double at = Math.Abs(dir < 0 ? v - 1e-9 : v);
        double step = p.Step;
        if (p.StepGrows && at > 0.0)
        {
            step *= Math.Pow(10.0, Math.Floor(Math.Log10(at)));
            if (p.NumMin > 0.0)
            {
                step = Math.Max(step, p.NumMin);
            }
        }
        double k = v / step;
        double next = (dir > 0 ? Math.Floor(k + 1e-9) + 1.0 : Math.Ceiling(k - 1e-9) - 1.0) * step;
        next = Math.Round(Math.Max(p.NumMin, Math.Min(p.NumMax, next)), 6);
        generatorParams[p.Id] = next.ToString("0.###", CultureInfo.CurrentCulture);
        SetupDialog();
    }

    private void OpenTextInputPopup(string paramId, string label)
    {
        string initial = ParamString(paramId, "");
        TextInputPopup textInputPopup = new TextInputPopup(capi, label, initial);
        textInputPopup.OnSave = delegate (string text)
        {
            generatorParams[paramId] = text ?? "";
            UpdateGeneratorPreview();
            needsRecompose = true;
        };
        textInputPopup.TryOpen();
    }

    private void OpenNumberInputPopup(string label, double current, double min, double max, bool isInt, Action<double> onApply)
    {
        string initial = (isInt ? ((int)Math.Round(current)).ToString() : current.ToString("0.###"));
        TextInputPopup textInputPopup = new TextInputPopup(capi, label, initial);
        textInputPopup.OnSave = delegate (string text)
        {
            if (text != null)
            {
                string s = text.Trim().Replace(',', '.');
                if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var result))
                {
                    result = Math.Max(min, Math.Min(max, result));
                    if (isInt)
                    {
                        result = Math.Round(result);
                    }
                    onApply(result);
                }
            }
        };
        textInputPopup.TryOpen();
    }

    private void ApplyPendingTextInputValues()
    {
        foreach (var (guiElementTextInput, text) in pendingTextInputValues)
        {
            try
            {
                guiElementTextInput.SetValue(text);
            }
            catch
            {
            }
        }
        pendingTextInputValues.Clear();
    }

    private void SwitchTab(int tab)
    {
        pendingDeleteIdx = -1;
        generatorDeleteArmed = null;
        pendingJsonDelete = null;
        pendingVoxDelete = null;
        currentTab = tab;
        genPromptCopied = false;
        if (IsGeneratorTab)
        {
            KeepGeneratorParams(ActivePreview.ParametersFor);
        }
        SetupDialog();
    }

    private int BuildImportTab(GuiComposer comp, ElementBounds insetBounds)
    {
        importInsetBounds = insetBounds;
        RescanObjFolder();
        importPreviewBoxBounds = PreviewBoxIn(insetBounds);
        GuiElementContainer container = comp.GetContainer("import-scroll");
        if (importObjFiles.Count > 0 && (importSelectedIdx < 0 || importSelectedIdx >= importObjFiles.Count))
        {
            importSelectedIdx = 0;
        }
        RebuildImportPreviewIfNeeded();
        comp.AddStaticCustomDraw(importPreviewBoxBounds, delegate (Context ctx, ImageSurface s, ElementBounds b)
        {
            ctx.SetSourceRGBA(0.08, 0.08, 0.1, 0.85);
            RoundRect(ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight, 4.0);
            ctx.Fill();
            if (importPreviewTexture == null && (importReleased || (!ImportRenderAllowed && importPreviewShape != null)))
            {
                DrawClickToRenderHint(ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight);
            }
        });
        GuiElementContainer info = comp.GetContainer("import-info");
        const double ColX = TabLeft;
        const double ColRight = TabColRight;
        const double ColW = ColRight - ColX;
        CairoFont rowFont = CairoFont.WhiteSmallishText();
        double num5 = TabTextTop;
        container.Add(new GuiElementStaticText(capi, Lang.T("Import mesh → voxel"), EnumTextOrientation.Left, ElementBounds.Fixed(ColX, num5, ColW, 22.0), CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold)));
        num5 += 26.0;
        num5 += AddWrapped(container, Lang.T("Drop .obj/.stl/.ply/.gltf/.glb into autochisel/mesh_imports/ (.obj also takes .mtl + textures). Colors come from OBJ/glTF materials & textures (any format SkiaSharp decodes) or PLY/glTF per-vertex colors, sampled and quantized to the palette via median-cut. STL is colorless (gray)."), ColX, num5, ColW, CairoFont.WhiteDetailText().WithColor(new double[4] { 0.65, 0.75, 0.85, 0.85 })) + 12.0;
        num5 += AddPreviewLifetimeNote(container, num5) + 12.0;
        if (importObjFiles.Count == 0)
        {
            num5 += AddWrapped(container, Lang.T("No .obj/.stl/.ply/.gltf/.glb files found in autochisel/mesh_imports/."), ColX, num5, ColW, CairoFont.WhiteSmallishText().WithColor(new double[4] { 1.0, 0.75, 0.5, 1.0 })) + 10.0;
            container.Add(new FixedSizeTextButton(capi, Lang.T("Open Folder"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
            {
                OpenObjFolder();
                return true;
            }, ElementBounds.Fixed(ColX, num5, ButtonW(Lang.T("Open Folder"), 140.0), CtrlH), EnumButtonStyle.Small));
            return (int)Math.Ceiling(num5 + CtrlH + TabEndControl);
        }
        double impValW = ValueBoxW("16384", "254", importSettings.Resolution.ToString(), importSettings.MaxPaletteColors.ToString());
        double resetAngleW = ButtonW(Lang.T("Reset angle"), 120.0);
        double fileSelW = StepBtnW * 2.0 + StepGap * 2.0 + 170.0;
        double ctrlX = ControlColumn(ColX, ColRight, Math.Max(Math.Max(fileSelW, StepperW(impValW)), Math.Max(ToggleW(), resetAngleW)),
            (Lang.T("File"), rowFont, 0.0),
            (Lang.T("Resolution (voxels)"), rowFont, 0.0),
            (Lang.T("Palette colors"), rowFont, 0.0),
            (Lang.L("Block palette", "Палитра блоков"), rowFont, 0.0),
            (Lang.T("Fill interior"), rowFont, 0.0),
            (Lang.T("Flip Y axis"), rowFont, 0.0),
            (Lang.T("Swap Y ↔ Z axes"), rowFont, 0.0),
            (Lang.T("Center in block"), rowFont, 0.0),
            (Lang.T("View angle"), rowFont, 0.0));
        double fileMidW = Math.Max(80.0, ColRight - ctrlX - StepBtnW * 2.0 - StepGap * 2.0);
        // The small controls stand in the middle of the width the lists take.
        double fieldW = StepperW(fileMidW);
        double stepX = MiddleX(ctrlX, fieldW, StepperW(impValW));
        double toggleX = MiddleX(ctrlX, fieldW, ToggleW());
        if (importSelectedIdx < 0 || importSelectedIdx >= importObjFiles.Count)
        {
            importSelectedIdx = 0;
        }
        num5 += AddRowLabel(container, Lang.T("File"), ColX, num5, ctrlX, rowFont);
        string fileNameWithoutExtension = ImportDisplayName(importObjFiles[importSelectedIdx]);
        CairoFont fileFont = ChoiceFontFor(rowFont, fileNameWithoutExtension, fileMidW - 30.0);
        fileNameWithoutExtension = FitName(fileFont, fileNameWithoutExtension, "", fileMidW - 30.0);
        container.Add(new FixedSizeTextButton(capi, "<", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            importSelectedIdx = (importSelectedIdx - 1 + importObjFiles.Count) % importObjFiles.Count;
            InvalidateImportPreview();
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(ctrlX, num5, StepBtnW, CtrlH), EnumButtonStyle.Small));
        AddChoiceBox(container, "import-file", ctrlX + StepBtnW + StepGap, num5, fileMidW, CtrlH, importObjFiles.Select(ImportDisplayName).ToArray(), importSelectedIdx, delegate (int k)
        {
            importSelectedIdx = k;
            InvalidateImportPreview();
            SetupDialog();
        });
        container.Add(new GuiElementStaticText(capi, fileNameWithoutExtension ?? "", EnumTextOrientation.Center, ChoiceTextBounds(fileFont, fileNameWithoutExtension, ctrlX + StepBtnW + StepGap, num5, fileMidW), fileFont));
        container.Add(new FixedSizeTextButton(capi, ">", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            importSelectedIdx = (importSelectedIdx + 1) % importObjFiles.Count;
            InvalidateImportPreview();
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(ctrlX + StepBtnW + StepGap * 2.0 + fileMidW, num5, StepBtnW, CtrlH), EnumButtonStyle.Small));
        num5 += 38.0;
        // Block palette: the model's colours are matched to its blocks (Chisel Wizard's best fit); "<" / ">" switch.
        num5 += AddRowLabel(container, Lang.L("Block palette", "Палитра блоков"), ColX, num5, ctrlX, rowFont);
        List<(string key, string name)> palOptions = ImportPaletteOptions();
        int palIdx = Math.Max(0, palOptions.FindIndex(o => string.Equals(o.key, ModSettings.Instance.ImportPaletteKey, StringComparison.OrdinalIgnoreCase)));
        container.Add(new FixedSizeTextButton(capi, "<", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            PickImportPalette(palOptions[(palIdx - 1 + palOptions.Count) % palOptions.Count].key);
            return true;
        }, ElementBounds.Fixed(ctrlX, num5, StepBtnW, CtrlH), EnumButtonStyle.Small));
        AddChoiceBox(container, "import-palette", ctrlX + StepBtnW + StepGap, num5, fileMidW, CtrlH, palOptions.Select(o => o.name).ToArray(), palIdx, delegate (int k)
        {
            PickImportPalette(palOptions[k].key);
        });
        CairoFont palFont = ChoiceFontFor(rowFont, palOptions[palIdx].name, fileMidW - 30.0);
        string palName = FitName(palFont, palOptions[palIdx].name, "", fileMidW - 30.0);
        container.Add(new GuiElementStaticText(capi, palName, EnumTextOrientation.Center, ChoiceTextBounds(palFont, palName, ctrlX + StepBtnW + StepGap, num5, fileMidW), palFont));
        container.Add(new FixedSizeTextButton(capi, ">", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            PickImportPalette(palOptions[(palIdx + 1) % palOptions.Count].key);
            return true;
        }, ElementBounds.Fixed(ctrlX + StepBtnW + StepGap * 2.0 + fileMidW, num5, StepBtnW, CtrlH), EnumButtonStyle.Small));
        num5 += 38.0;
        num5 += AddRowLabel(container, Lang.T("Palette colors"), ColX, num5, ctrlX, rowFont);
        AddStepper(container, stepX, num5, impValW, importSettings.MaxPaletteColors.ToString(), delegate
        {
            importSettings.MaxPaletteColors = StepPaletteColors(importSettings.MaxPaletteColors, -1);
            InvalidateImportPreview();
            SetupDialog();
            return true;
        }, delegate
        {
            OpenNumberInputPopup(Lang.T("Palette colors"), importSettings.MaxPaletteColors, 2.0, 254.0, isInt: true, delegate (double v)
            {
                importSettings.MaxPaletteColors = Math.Clamp((int)v, 2, 254);
                InvalidateImportPreview();
                SetupDialog();
            });
            return true;
        }, delegate
        {
            importSettings.MaxPaletteColors = StepPaletteColors(importSettings.MaxPaletteColors, 1);
            InvalidateImportPreview();
            SetupDialog();
            return true;
        });
        num5 += 38.0;
        num5 += AddRowLabel(container, Lang.T("Resolution (voxels)"), ColX, num5, ctrlX, rowFont);
        AddStepper(container, stepX, num5, impValW, importSettings.Resolution.ToString(), delegate
        {
            importSettings.Resolution = Math.Max(8, importSettings.Resolution - 8);
            InvalidateImportPreview();
            SetupDialog();
            return true;
        }, delegate
        {
            OpenNumberInputPopup(Lang.T("Resolution (voxels)"), importSettings.Resolution, 8.0, 16384.0, isInt: true, delegate (double v)
            {
                importSettings.Resolution = (int)v;
                InvalidateImportPreview();
                SetupDialog();
            });
            return true;
        }, delegate
        {
            importSettings.Resolution = Math.Min(16384, importSettings.Resolution + 8);
            InvalidateImportPreview();
            SetupDialog();
            return true;
        });
        num5 += 38.0;
        num5 += AddRowLabel(container, Lang.T("Fill interior"), ColX, num5, ctrlX, rowFont);
        AddToggle(container, toggleX, num5, importSettings.FillInterior, delegate
        {
            importSettings.FillInterior = !importSettings.FillInterior;
            InvalidateImportPreview();
            SetupDialog();
            return true;
        });
        num5 += 38.0;
        num5 += AddRowLabel(container, Lang.T("Flip Y axis"), ColX, num5, ctrlX, rowFont);
        AddToggle(container, toggleX, num5, importSettings.FlipY, delegate
        {
            importSettings.FlipY = !importSettings.FlipY;
            InvalidateImportPreview();
            SetupDialog();
            return true;
        });
        num5 += 38.0;
        num5 += AddRowLabel(container, Lang.T("Swap Y ↔ Z axes"), ColX, num5, ctrlX, rowFont);
        AddToggle(container, toggleX, num5, importSettings.SwapYZ, delegate
        {
            importSettings.SwapYZ = !importSettings.SwapYZ;
            InvalidateImportPreview();
            SetupDialog();
            return true;
        });
        num5 += 38.0;
        num5 += AddRowLabel(container, Lang.T("Center in block"), ColX, num5, ctrlX, rowFont);
        AddToggle(container, toggleX, num5, importSettings.CenterInBlock, delegate
        {
            importSettings.CenterInBlock = !importSettings.CenterInBlock;
            InvalidateImportPreview();
            SetupDialog();
            return true;
        });
        num5 += 42.0;
        num5 += AddRowLabel(container, Lang.T("View angle"), ColX, num5, ctrlX, rowFont);
        container.Add(new FixedSizeTextButton(capi, Lang.T("Reset angle"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            importPreviewYaw = GpuModelView.DefaultYaw;
            importPreviewPitch = GpuModelView.DefaultPitch;
            if (importGpu != null)
            {
                importGpu.Yaw = importPreviewYaw;
                importGpu.Pitch = importPreviewPitch;
                importGpu.ResetView();
            }
            ApplyAutoView(cachedImportStorage?.GetModelDimensions(), importGpu, ref importPreviewYaw, ref importPreviewPitch, ref importViewKind, true);
            RebuildImportTextureOnly();
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(MiddleX(ctrlX, fieldW, resetAngleW), num5, resetAngleW, CtrlH), EnumButtonStyle.Small));
        num5 += 38.0;
        // Model info and the action button sit under the preview (they do not scroll with the settings).
        if (info != null)
        {
            double iy = 0.0;
            string statusText = ImportStatusText;
            if (!string.IsNullOrEmpty(statusText))
            {
                iy += AddWrapped(info, statusText, 0.0, iy, InfoPanelW, CairoFont.WhiteDetailText().WithColor(new double[4] { 0.8, 0.9, 0.6, 0.9 }), EnumTextOrientation.Center) + 8.0;
                iy += AddVoxelLimitButton(info, statusText, importBusy ? null : importJob, 0.0, iy, InfoPanelW, center: true);
            }
            double saveW = Math.Min(InfoPanelW, ButtonW(Lang.T("Save"), 240.0));
            info.Add(new GuiElementTextButton(capi, Lang.T("Save"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
            {
                OnImportGenerate();
                return true;
            }, ElementBounds.Fixed((InfoPanelW - saveW) / 2.0, iy, saveW, 34.0)));
        }
        return (int)Math.Ceiling(num5 - 10.0 + TabEndControl);
    }

    // Name shown in the import list: path relative to mesh_imports, without extension (e.g. "animals/cow").
    private static string ImportDisplayName(string fullPath)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(fullPath);
        try
        {
            string root = System.IO.Path.GetFullPath(ModPaths.MeshImports).TrimEnd('\\', '/');
            string dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(fullPath)) ?? "";
            if (dir.Length > root.Length && dir.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                string sub = dir.Substring(root.Length).Trim('\\', '/').Replace('\\', '/');
                if (sub.Length > 0)
                {
                    return sub + "/" + name;
                }
            }
        }
        catch
        {
        }
        return name;
    }

    private void RescanObjFolder()
    {
        importObjFiles.Clear();
        try
        {
            if (Directory.Exists(ModPaths.MeshImports))
            {
                List<string> list = new List<string>();
                string[] supportedExtensions = MeshImporter.SupportedExtensions;
                string[] array = supportedExtensions;
                string[] array2 = array;
                foreach (string text in array2)
                {
                    list.AddRange(Directory.GetFiles(ModPaths.MeshImports, "*" + text, SearchOption.AllDirectories));
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
                importObjFiles.AddRange(list);
            }
        }
        catch
        {
        }
    }

    /// <summary>"Model colours" first, then the palettes shown in menus.</summary>
    private static List<(string key, string name)> ImportPaletteOptions()
    {
        List<(string, string)> list = new List<(string, string)> { (null, Lang.L("Model colours", "Цвета модели")) };
        foreach (MaterialPaletteData p in MaterialPalettes.Visible())
        {
            list.Add((p.key, MaterialPalettes.DisplayName(p)));
        }
        return list;
    }

    private void PickImportPalette(string key)
    {
        ModSettings.Instance.ImportPaletteKey = key;
        ModSettings.Instance.Save(capi);
        importReleased = false;
        ApplyImportPalette();
        SetupDialog();
    }

    /// <summary>
    /// Matches every colour of the voxelized model to the closest block of the chosen palette, the way Chisel
    /// Wizard matches pixels (same blocks, colours and distance). The result is shown in the preview and saved
    /// with the model; "Model colours" clears it.
    /// </summary>
    private void ApplyImportPalette()
    {
        GeneratedShape shape = importPreviewShape;
        MaterialPaletteData pal = MaterialPalettes.Find(ModSettings.Instance.ImportPaletteKey);
        importPickedMapping = null;
        if (pal != null && shape?.Palette != null)
        {
            // 0 is empty, 255 is the base block (never coloured).
            List<byte> indices = (cachedImportStorage?.UsedPaletteIndices ?? Enumerable.Range(1, 254).Select(i => (byte)i).ToList())
                .Where(i => i != 0 && i != 255).ToList();
            MaterialMapping mapping = new MaterialMapping();
            // The same pick as everywhere else (mode from the main settings).
            if (!BlockColorPicker.AutoPickFromPalette(capi, mapping, indices, shape.Palette, pal))
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("The palette has no blocks that can be chiselled here.", "В палитре нет блоков, которые здесь можно чизлить."));
            }
            importPickedMapping = mapping.IsEmpty ? null : mapping;
        }
        RebuildImportTextureOnly();
    }

    /// <summary>The block match mode changed: previews made with the old match are redone.</summary>
    private void OnColorMatchChanged()
    {
        generatorState.Signature = pixelState.Signature = null;
        if (importPreviewShape != null && MaterialPalettes.Find(ModSettings.Instance.ImportPaletteKey) != null)
        {
            ApplyImportPalette();
        }
    }

    private void InvalidateImportPreview(bool replacing = true)
    {
        importWork.Cancel();
        importBusy = importTexBusy = importTexDirty = false;
        importJob = null;
        if (cachedImportStorage != null && !importSaving) ModelPreview.Forget(cachedImportStorage);
        if (replacing && (importPreviewShape != null || cachedImportStorage != null)) MemoryRelease.Request(capi);
        importGpu?.Track(null);
        importGpu?.SetPalette(null);
        importReleased = false;
        importPreviewShape = null;
        importPreviewTexture?.Dispose();
        importPreviewTexture = null;
        cachedImportStorage = null;
        importStatus = null;
        importPickedMapping = null;
    }

    private void RebuildImportPreviewIfNeeded()
    {
        if (importSelectedIdx < 0 || importSelectedIdx >= importObjFiles.Count)
        {
            InvalidateImportPreview();
            importLastBuiltFor = "";
            return;
        }
        string text = importObjFiles[importSelectedIdx];
        string text2 = $"{text}|{importSettings.Resolution}|{importSettings.FillInterior}|{importSettings.FlipY}|{importSettings.SwapYZ}|{importSettings.MaxPaletteColors}|{importSettings.SurfaceSamplesPerVoxel}|{importSettings.CenterInBlock}";
        if (text2 == importLastBuiltFor && (importReleased || importPreviewShape != null || importBusy || text2 == importFailedFor))
        {
            // Same model: only the picture follows the auto-render setting / a click on the box.
            if (importPreviewShape != null && !importBusy)
            {
                if (ImportRenderAllowed && importPreviewTexture == null && !importTexBusy)
                {
                    RebuildImportTextureOnly();
                }
                else if (!ImportRenderAllowed && importPreviewTexture != null)
                {
                    importPreviewTexture.Dispose();
                    importPreviewTexture = null;
                }
            }
            return;
        }
        // Keep the camera for a changed resolution, but release the old surface and its GPU buffers.
        bool keepOld = importLastBuiltFor != null && importLastBuiltFor.StartsWith(text + "|", StringComparison.Ordinal);
        if (!keepOld)
        {
            // A slice belongs to its model; with other settings of the same file it stays.
            importGpu?.ResetCut();
        }
        InvalidateImportPreview();
        importLastBuiltFor = text2;
        importFailedFor = null;
        importBusy = true;
        var job = importJob = new MemoryBudget.Job();
        importStatus = Lang.Live("Reading mesh…", "Чтение меша…");
        void SetPhase(Func<string> label)
        {
            BackgroundWork.Post(capi, () =>
            {
                if (importJob != job || !importBusy) return;
                importStatus = Lang.Concat(label, () => MemoryNote(job));
                needsRecompose = true;
            });
        }
        VoxelizeSettings settings = new VoxelizeSettings
        {
            Resolution = importSettings.Resolution,
            FillInterior = importSettings.FillInterior,
            FlipY = importSettings.FlipY,
            SwapYZ = importSettings.SwapYZ,
            SurfaceSamplesPerVoxel = importSettings.SurfaceSamplesPerVoxel,
            MaxPaletteColors = importSettings.MaxPaletteColors,
            CenterInBlock = importSettings.CenterInBlock
        };
        bool skipRender = !ImportRenderAllowed;
        double yaw = importPreviewYaw;
        double pitch = importPreviewPitch;
        string name = System.IO.Path.GetFileNameWithoutExtension(text);
        Action<string> log = delegate (string msg)
        {
            capi.Logger?.Notification("[AutoChisel] " + msg);
        };
        // Parsing and voxelizing a mesh is heavy; keep it off the main thread.
        importWork.Run(capi, delegate
        {
            MemoryBudget.Begin(job);
            ImportJobResult importJobResult = new ImportJobResult();
            string error;
            ObjMesh objMesh = MeshImporter.Parse(text, out error, log);
            ModelMemoryWatch.Check();
            if (objMesh == null)
            {
                importJobResult.Status = Lang.LiveT("Mesh parse failed: ", error);
                return importJobResult;
            }
            Func<string> status;
            SetPhase(Lang.LiveT("Voxelizing…"));
            GeneratedShape generatedShape = Voxelizer.Voxelize(objMesh, settings, out status, log);
            ModelMemoryWatch.Check();
            if (generatedShape == null)
            {
                importJobResult.Status = System.Threading.Volatile.Read(ref job.VoxelsWanted) > 0 ? status : Lang.Concat(status ?? Lang.LiveT("Voxelization failed."), Lang.Live("  (mesh: {0:N0} tris)", "  (мэш: {0:N0} треуг.)", objMesh.Triangles.Count));
                return importJobResult;
            }
            importJobResult.Shape = generatedShape;
            importJobResult.Status = Lang.Concat(status, Lang.Live("  ·  mesh: {0:N0} tris / {1} materials", "  ·  мэш: {0:N0} треуг. / {1} матер.", objMesh.Triangles.Count, objMesh.Materials.Count));
            if (!skipRender)
            {
                SetPhase(Lang.Live("Preparing preview…", "Подготовка превью…"));
                VoxelsStorage voxelsStorage = VoxelArrayConverter.FromShape(generatedShape, name);
                if (voxelsStorage != null && voxelsStorage.GetBlockCount() > 0)
                {
                    importJobResult.Storage = voxelsStorage;
                    importJobResult.Image = ModelPreview.Render3D(ModelPreview.GetSurface(voxelsStorage), 300, yaw, pitch, null);
                }
            }
            return importJobResult;
        }, delegate (ImportJobResult res)
        {
            importBusy = false;
            importStatus = res.Status;
            importPreviewShape = res.Shape;
            if (res.Shape == null)
            {
                importFailedFor = text2;
            }
            cachedImportStorage = res.Storage;
            // A new file starts at its own view (head-on for a flat picture); a re-voxelized one keeps the player's angle.
            ApplyAutoView(res.Storage?.GetModelDimensions(), importGpu, ref importPreviewYaw, ref importPreviewPitch, ref importViewKind, !keepOld);
            // Model colours for the new model only; the palette pick below replaces them before it is shown.
            importGpu?.SetPaletteFor(res.Storage, null);
            importPreviewTexture?.Dispose();
            importPreviewTexture = ModelPreview.Upload(capi, res.Image);
            if (res.Shape != null && ModSettings.Instance.ImportPaletteKey != null)
            {
                // Re-draws the preview with the palette's blocks.
                ApplyImportPalette();
            }
            else if (importPreviewTexture != null && (yaw != importPreviewYaw || pitch != importPreviewPitch))
            {
                RebuildImportTextureOnly();
            }
            needsRecompose = true;
        }, delegate (Exception ex)
        {
            importBusy = false;
            importFailedFor = text2;
            importStatus = Lang.LiveT("Voxelization failed.", " " + ex.Message);
            needsRecompose = true;
        });
    }

    private sealed class ImportJobResult : IDisposable
    {
        public GeneratedShape Shape;

        public VoxelsStorage Storage;

        public ImageSurface Image;

        public Func<string> Status;

        public void Dispose()
        {
            Image?.Dispose();
        }
    }

    private readonly LatestModelJob importWork = new();

    private bool importBusy;

    private string importFailedFor;

    private bool importTexBusy;

    private bool importTexDirty;

    /// <summary>Re-renders the import preview (rotation / colour pick) on a worker thread.</summary>
    private void RebuildImportTextureOnly()
    {
        if (!ImportRenderAllowed || importPreviewShape == null)
        {
            importPreviewTexture?.Dispose();
            importPreviewTexture = null;
            return;
        }
        GeneratedShape shape = importPreviewShape;
        VoxelsStorage st = cachedImportStorage;
        MaterialMapping mapping = ((importPickedMapping != null && !importPickedMapping.IsEmpty) ? importPickedMapping : null);
        byte[][] ov = ((mapping != null) ? BlockColorPicker.BuildPaletteOverride(capi, mapping, AllPaletteIndices) : null);
        // The card view gets its colours now, even while a software picture is still being drawn:
        // otherwise a new model would show up in its raw colours until that job ends.
        importGpu?.SetPaletteFor(st, ov, null, BlockColorPicker.BuildPaletteBlocks(capi, mapping?.Assignments));
        if (importTexBusy)
        {
            importTexDirty = true;
            return;
        }
        importTexBusy = true;
        importTexDirty = false;
        string name = ((importSelectedIdx >= 0 && importSelectedIdx < importObjFiles.Count) ? System.IO.Path.GetFileNameWithoutExtension(importObjFiles[importSelectedIdx]) : "preview");
        double yaw = importPreviewYaw;
        double pitch = importPreviewPitch;
        importWork.Run(capi, delegate
        {
            VoxelsStorage voxelsStorage = st ?? VoxelArrayConverter.FromShape(shape, name);
            if (voxelsStorage == null || voxelsStorage.GetBlockCount() == 0)
            {
                return (null, null);
            }
            return (voxelsStorage, ModelPreview.Render3D(ModelPreview.GetSurface(voxelsStorage), 300, yaw, pitch, ov));
        }, delegate ((VoxelsStorage storage, ImageSurface image) r)
        {
            importTexBusy = false;
            if (shape != importPreviewShape)
            {
                r.image?.Dispose();
            }
            else
            {
                cachedImportStorage = r.storage;
                importPreviewTexture?.Dispose();
                importPreviewTexture = ModelPreview.Upload(capi, r.image);
            }
            if (importTexDirty)
            {
                RebuildImportTextureOnly();
            }
        }, delegate
        {
            importTexBusy = false;
            if (importTexDirty)
            {
                RebuildImportTextureOnly();
            }
        });
    }

    private void OnImportGenerate()
    {
        if (importSelectedIdx < 0 || importSelectedIdx >= importObjFiles.Count)
        {
            return;
        }
        if (importSaving)
        {
            capi.ShowChatMessage(Lang.T("Still working on the previous request…"));
            return;
        }
        if (importPreviewShape == null)
        {
            if (importReleased)
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + ImportStatusText);
                return;
            }
            RebuildImportPreviewIfNeeded();
            SetupDialog();
            return;
        }
        string path = importObjFiles[importSelectedIdx];
        string fileNameWithoutExtension = System.IO.Path.GetFileNameWithoutExtension(path);
        GeneratedShape shape = importPreviewShape;
        VoxelsStorage preview = cachedImportStorage;
        MaterialMapping picked = importPickedMapping?.Clone();
        string text2 = SanitizeFilename(fileNameWithoutExtension) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ModelFiles.CompactExt;
        importSaving = true;
        importStatus = Lang.LiveT("Saving…");
        SetupDialog();
        BackgroundWork.RunModel(capi, delegate
        {
            if (shape.IsEmpty)
            {
                return Lang.Live("Generated shape is empty.", "Получилась пустая фигура.");
            }
            CompactModelFile.Write(System.IO.Path.Combine(ModPaths.Models, text2), shape);
            return null;
        }, delegate (Func<string> err)
        {
            if (err != null)
            {
                importSaving = false;
                importStatus = err;
                SetupDialog();
                ReleaseIfClosed();
                return;
            }
            string name = ModelFiles.NameOf(text2);
            if (picked != null && !picked.IsEmpty) RegisterMappingForFile(name, picked);
            PrepareSavedCard(name, () => preview ?? VoxelArrayConverter.FromShape(shape, name), () =>
            {
                importSaving = false;
                bool samePreview = shape == importPreviewShape;
                if (samePreview)
                {
                    importWork.Cancel();
                    importTexBusy = false;
                    importReleased = true;
                    importPreviewShape = null;
                    cachedImportStorage = null;
                    KeepPicture(importGpu, ref importPreviewTexture);
                    importGpu?.Dispose();
                    importGpu = null;
                    importTexDirty = false;
                }
                FinishImportSave(text2, picked, samePreview);
                ReleaseIfClosed();
            });
        }, delegate (Exception ex)
        {
            importSaving = false;
            importStatus = Lang.Concat(() => SaveFailedText, Lang.Live(ex.Message, null));
            capi.ShowChatMessage("[Auto Chisel 2] " + SaveFailedText + ex.Message);
            SetupDialog();
            ReleaseIfClosed();
        });
    }

    /// <summary>A saved model is unloaded, but its preview must not change: the last frame of the card view stays as the picture.</summary>
    private static void KeepPicture(GpuModelView gpu, ref LoadedTexture picture)
    {
        LoadedTexture last = gpu?.TakePicture();
        if (last != null)
        {
            picture?.Dispose();
            picture = last;
        }
    }

    /// <summary>If saving outlasted the grace period, the saved model can now be released too.</summary>
    private void ReleaseIfClosed()
    {
        if (previewLifetime.Expired)
        {
            ReleasePreviews();
        }
    }

    private bool importSaving;

    private static string SaveFailedText => Lang.L("Save failed: ", "Не удалось сохранить: ");

    private void FinishImportSave(string file, MaterialMapping picked, bool showStatus)
    {
        bool mapped = picked != null && !picked.IsEmpty;
        Func<string> status = mapped
            ? Lang.Live("Saved: {0} (with {1} pre-mapped materials). Open the Models tab to load it.", "Сохранено: {0} (материалов назначено заранее: {1}). Откройте вкладку «Модели», чтобы загрузить.", file, picked.AssignedCount)
            : Lang.Live("Saved: {0}. Open the Models tab to load it.", "Сохранено: {0}. Откройте вкладку «Модели», чтобы загрузить.", file);
        if (showStatus) importStatus = status;
        capi.ShowChatMessage("[Auto Chisel 2] " + status());
        if (IsOpened()) SetupDialog();
    }

    private void OpenObjFolder()
    {
        try
        {
            Process.Start("explorer.exe", ModPaths.MeshImports);
        }
        catch
        {
        }
    }

    private float lastCopyScroll;

    private void OnCopyScrollChanged(float value)
    {
        lastCopyScroll = value;
        GuiElementContainer c = base.SingleComposer?.GetContainer("copy-content");
        if (c != null)
        {
            c.Bounds.fixedY = 3f - value;
            c.Bounds.CalcWorldBounds();
        }
    }

    /// <summary>Copy tab content; returns its height for the scrollbar.</summary>
    private int BuildCopyTab(GuiComposer comp)
    {
        GuiElementContainer container = comp.GetContainer("copy-content");
        const double X = TabLeft;
        const double W = TabRight - TabLeft;
        double num = TabTextTop;
        container.Add(new GuiElementStaticText(capi, Lang.T("Copy world → voxel"), EnumTextOrientation.Left, ElementBounds.Fixed(X, num, W, 22.0), CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold)));
        num += 26.0;
        num += AddWrapped(container, Lang.T("Select two world corners with an empty hand: 1st RMB = first corner, 2nd RMB = second corner, then RMB moves them in turn; LMB moves the first one. The − and + buttons on the top bar move the sides, Save writes the model to autochisel/models/. Chisel blocks are copied as they are; stairs, slabs, plants and other non-cube blocks become empty space."), X, num, W, CairoFont.WhiteDetailText().WithColor(new double[4] { 0.65, 0.75, 0.85, 0.85 })) + 14.0;
        CairoFont copyLabelFont = CairoFont.WhiteSmallishText();
        string weLabel = Lang.L("WorldEdit (.json)", "Как WorldEdit (.json)");
        string randomLabel = Lang.L("Random name", "Случайное имя");
        CairoFont copyNoteFont = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.65, 0.8, 0.8 });
        double randomX = InlineX(randomLabel, copyLabelFont, X);
        num += AddRowLabel(container, randomLabel, X, num, randomX, copyLabelFont);
        bool randomOn = ModSettings.Instance.CopyRandomName;
        if (randomOn && !copyNameRandomized)
        {
            copyFilenameInput = CopyModeManager.RandomName();
            copyNameRandomized = true;
        }
        AddToggle(container, randomX, num, randomOn, delegate
        {
            ModSettings.Instance.CopyRandomName = !ModSettings.Instance.CopyRandomName;
            ModSettings.Instance.Save(capi);
            // ON writes a random name into the field (shown below); OFF goes back to "copy".
            copyFilenameInput = ModSettings.Instance.CopyRandomName ? CopyModeManager.RandomName() : "copy";
            copyNameRandomized = ModSettings.Instance.CopyRandomName;
            SetupDialog();
            return true;
        });
        if (randomOn)
        {
            // Square button with a drawn ↻ on top (the icon goes after the button so it renders over it).
            double rx = randomX + ToggleW() + 8.0;
            container.Add(new FixedSizeTextButton(capi, "", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
            {
                copyFilenameInput = CopyModeManager.RandomName();
                SetupDialog();
                return true;
            }, ElementBounds.Fixed(rx, num, CtrlH, CtrlH), EnumButtonStyle.Small));
            container.Add(new TitleIcon(capi, ElementBounds.Fixed(rx + 3.0, num + 3.0, CtrlH - 6.0, CtrlH - 6.0), DrawRefreshIcon, () => false));
        }
        num += CtrlH + 6.0;
        num += AddWrapped(container, randomOn
            ? Lang.L("ON: the name below is random and a new one is picked after every save. You can still edit it.",
                     "ВКЛ: имя ниже случайное, после каждого сохранения выбирается новое. Его можно и отредактировать.")
            : Lang.L("OFF: the name below is used for every save (the date is added).",
                     "ВЫКЛ: для каждого сохранения берётся имя ниже (к нему добавляется дата)."), X, num, W, copyNoteFont) + 10.0;
        double copyCtrlX = InlineX(Lang.T("Filename"), copyLabelFont, X);
        num += AddRowLabel(container, Lang.T("Filename"), X, num, copyCtrlX, copyLabelFont);
        string text = (string.IsNullOrEmpty(copyFilenameInput) ? Lang.T("(type here)") : copyFilenameInput);
        // The field grows with the name, up to the right edge of the text column.
        double nameMaxW = Math.Max(160.0, TabRight - copyCtrlX);
        text = Ellipsize(CairoFont.ButtonText(), text, nameMaxW - 28.0);
        double nameW = Math.Min(nameMaxW, ButtonW(text, 160.0));
        container.Add(new FixedSizeTextButton(capi, text, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            TextInputPopup textInputPopup = new TextInputPopup(capi, Lang.T("Filename (without extension)"), copyFilenameInput);
            textInputPopup.OnSave = delegate (string text2)
            {
                copyFilenameInput = (string.IsNullOrWhiteSpace(text2) ? "copy" : text2.Trim());
                SetupDialog();
            };
            textInputPopup.TryOpen();
            return true;
        }, ElementBounds.Fixed(copyCtrlX, num, nameW, CtrlH), EnumButtonStyle.Small));
        num += CtrlH + 10.0;
        copyCtrlX = InlineX(weLabel, copyLabelFont, X);
        num += AddRowLabel(container, weLabel, X, num, copyCtrlX, copyLabelFont);
        AddToggle(container, copyCtrlX, num, ModSettings.Instance.CopyAsWorldEdit, delegate
        {
            ModSettings.Instance.CopyAsWorldEdit = !ModSettings.Instance.CopyAsWorldEdit;
            ModSettings.Instance.Save(capi);
            SetupDialog();
            return true;
        });
        num += CtrlH + 6.0;
        if (ModSettings.Instance.CopyAsWorldEdit)
        {
            num += AddWrapped(container, Lang.L(
                "ON: the selection is saved like the WorldEdit wand copy — every block as it is (chisel blocks, stairs, chests with their contents, liquids, decors) to VintagestoryData/WorldEdit/<name>-<date>.json. No model is made. Paste with /we import <name> (or Schematica); the Converter tab turns it into a model. Creatures are not copied. Max 1023 blocks per side (game limit).",
                "ВКЛ: выделение сохраняется как копирование волшебной палочкой WorldEdit — все блоки как есть (чизел-блоки, ступени, сундуки с содержимым, жидкости, декор) в VintagestoryData/WorldEdit/<имя>-<дата>.json. Модель не создаётся. Вставка — /we import <имя> (или Schematica); во вкладке «Конвертер» её можно превратить в модель. Существа не копируются. Не больше 1023 блоков по стороне (ограничение игры)."), X, num, W, copyNoteFont) + 14.0;
        }
        else
        {
            num += AddWrapped(container, Lang.L("OFF: the selection becomes a model (.chisel).", "ВЫКЛ: из выделения делается модель (.chisel)."), X, num, W, copyNoteFont) + 10.0;
            double regularX = InlineX(Lang.T("Regular blocks"), copyLabelFont, X);
            num += AddRowLabel(container, Lang.T("Regular blocks"), X, num, regularX, copyLabelFont);
            AddToggle(container, regularX, num, ModSettings.Instance.CopyRegularBlocks, delegate
            {
                ModSettings.Instance.CopyRegularBlocks = !ModSettings.Instance.CopyRegularBlocks;
                ModSettings.Instance.Save(capi);
                SetupDialog();
                return true;
            });
            num += CtrlH + 6.0;
            num += AddWrapped(container, ModSettings.Instance.CopyRegularBlocks
                ? Lang.T("ON: regular blocks the chisel accepts (stone, planks, logs…) are copied as full chisel blocks of their material, as if already chiseled. Blocks that cannot be chiseled (crates, coal piles, chests…) and lamps become empty space; creative light blocks are copied. Each regular block is 4096 voxels, so large selections take time and memory.")
                : Lang.T("OFF: only chisel blocks are copied; regular blocks become empty space."), X, num, W, copyNoteFont) + 14.0;
        }
        container.Add(new GuiElementTextButton(capi, Lang.T("Start copy mode"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            OnCopyStart();
            return true;
        }, ElementBounds.Fixed(X, num, ButtonW(Lang.T("Start copy mode"), 260.0), 32.0)));
        num += 38.0;
        num += AddWrapped(container, Lang.T("Closes this window and arms the in-world selector. A floating bar will appear on top."), X, num, W, CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.65, 0.8, 0.8 }));
        return (int)Math.Ceiling(num + TabEndText);
    }

    private void OnCopyStart()
    {
        TryClose();
        OnStartCopyMode?.Invoke(copyFilenameInput);
    }

    /// <summary>A copy was saved: with random names on, the Copy tab gets a fresh name for the next one.</summary>
    public void OnCopySaved()
    {
        if (ModSettings.Instance.CopyRandomName)
        {
            copyFilenameInput = CopyModeManager.RandomName();
        }
    }

    public void NotifyModelSaved()
    {
        ScanFileList();
        if (bgTickId != 0)
        {
            capi.World.UnregisterGameTickListener(bgTickId);
        }
        bgTickId = IsOpened() ? capi.World.RegisterGameTickListener(BackgroundComputeTick, 50) : 0;
    }

    public void RegisterMappingForFile(string voxFileNameNoExt, MaterialMapping mapping)
    {
        if (!string.IsNullOrEmpty(voxFileNameNoExt) && mapping != null && !mapping.IsEmpty)
        {
            sessionMaterialMappings[voxFileNameNoExt] = mapping.Clone();
            SavePersistedMappings();
        }
    }

    private int BuildSettingsTab(GuiComposer comp, ElementBounds insetBounds)
    {
        ModSettings s = ModSettings.Instance;
        bool isSinglePlayer = capi.IsSinglePlayer;
        GuiElementContainer container = comp.GetContainer("settings-content");
        const double X = TabLeft;
        const double Right = TabRight;
        const double Indent = 18.0;
        const double TextWidth = Right - X;
        CairoFont head = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
        CairoFont label = CairoFont.WhiteSmallishText();
        CairoFont note = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.65, 0.75, 0.85, 0.85 });
        string langText = (s.Language == Lang.Language.Russian) ? Lang.T("Russian") : Lang.T("English");
        double langW = Math.Max(ButtonW(Lang.T("Russian"), 140.0), ButtonW(Lang.T("English"), 140.0));
        // One width for every number of the tab.
        double valW = ValueBoxW("10000", s.Reach.ToString("0.0"), ModSettings.MaxUnlockedReach.ToString("0.0"));
        string unlockName = Lang.L("Unlock server speed", "Снять лимит на сервере");
        // Rows that follow each other share a column; a row with its own note below has the control right after its label.
        double speedX = ControlColumn(X, Right, StepperW(valW),
            (Lang.T("Ops per second (singleplayer)"), label, 0.0),
            (Lang.T("Ops per second (multiplayer)"), label, 0.0),
            (Lang.T("Blocks per second (singleplayer)"), label, 0.0),
            (Lang.T("Blocks per second (multiplayer)"), label, 0.0));
        double ctrlX = ControlColumn(X, Right, langW, (Lang.T("Language"), head, 0.0), (Lang.L("Block match", "Подбор блоков"), head, 0.0));
        double num = TabTop;
        num += AddRowLabel(container, Lang.T("Language"), X, num, ctrlX, head, Right);
        container.Add(new FixedSizeTextButton(capi, langText, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            s.Language = ((s.Language != Lang.Language.Russian) ? Lang.Language.Russian : Lang.Language.English);
            s.Save(capi);
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(ctrlX, num, langW, CtrlH), EnumButtonStyle.Small));
        num += CtrlH + 14.0;
        DrawColorMatchRow(container, s, ref num, X, ctrlX, TextWidth, head, note);
        // ---- multiplayer speed limits: safe ones, or unlocked up to 10000 (each mode keeps its own three speeds)
        bool fast = s.ServerSpeedUnlocked;
        ctrlX = InlineX(unlockName, head, X);
        num += AddRowLabel(container, unlockName, X, num, ctrlX, head, Right);
        AddToggle(container, ctrlX, num, fast, delegate
        {
            s.ServerSpeedUnlocked = !s.ServerSpeedUnlocked;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        num += CtrlH + 6.0;
        num += AddWrapped(container, string.Format(Lang.L("Off: on a server at most {0} chisel operations, {1} broken and {2} placed blocks per second, and the reach distance is at most {4} in any game. On: each speed can be set up to {3} and the reach up to {5}, and the values you set are remembered. Singleplayer speeds do not depend on this.", "Выключено: на сервере не больше {0} операций зубила, {1} сломанных и {2} поставленных блоков в секунду, а дистанция взаимодействия — не больше {4} в любой игре. Включено: каждую скорость можно поднять до {3}, дистанцию — до {5}, выбранные значения запоминаются. Скорости одиночной игры от этого не зависят."), ModSettings.SafeChiselOpsMP, ModSettings.SafeBreakMP, ModSettings.SafePlaceMP, ModSettings.MaxUnlockedMP, ModSettings.SafeReach.ToString("0.0"), ModSettings.MaxUnlockedReach.ToString("0")), X, num, TextWidth, note) + 4.0;
        num += AddWrapped(container, Lang.L("Careful: if you turn this on and set high speeds, the anti-cheat on your server may ban you. Use it on your own server or with the admins' permission.", "Осторожно: если включить это и поставить большие значения, античит на вашем сервере может вас забанить. Включайте на своём сервере или с разрешения админов."), X, num, TextWidth, CairoFont.WhiteDetailText().WithColor(new double[4] { 1.0, 0.75, 0.5, 0.9 })) + 22.0;
        // ---- chisel speed
        container.Add(new GuiElementStaticText(capi, Lang.T("Chisel speed"), EnumTextOrientation.Left, ElementBounds.Fixed(X, num, TextWidth, 22.0), head));
        num += 26.0;
        num += AddWrapped(container, Lang.T("How many chisel operations are sent per second. Higher = faster, but can lag or desync on a busy server. The row for the current game is highlighted."), X, num, TextWidth, note) + 10.0;
        DrawNumberRow(container, ref num, X, speedX, valW, Lang.T("Ops per second (singleplayer)"), () => s.ChiselOpsPerSecondSP, v => s.ChiselOpsPerSecondSP = Math.Clamp(v, 1, ModSettings.MaxChiselOpsSP), 1, ModSettings.MaxChiselOpsSP, 100, isSinglePlayer);
        DrawNumberRow(container, ref num, X, speedX, valW, Lang.T("Ops per second (multiplayer)"), () => fast ? s.UnlockedChiselOpsMP : s.ChiselOpsPerSecondMP, v => { if (fast) s.UnlockedChiselOpsMP = v; else s.ChiselOpsPerSecondMP = v; }, 1, fast ? ModSettings.MaxUnlockedMP : ModSettings.SafeChiselOpsMP, fast ? 10 : 5, !isSinglePlayer);
        num += 18.0;
        // ---- breaking speed (on/off is in the Builder tab)
        container.Add(new GuiElementStaticText(capi, Lang.L("Breaking speed", "Скорость ломания"), EnumTextOrientation.Left, ElementBounds.Fixed(X, num, TextWidth, 22.0), head));
        num += 26.0;
        num += AddWrapped(container, Lang.L("Extra blocks in the model's box are broken before building and chiselling (switched on and off in the Builder tab).", "Лишние блоки в коробке модели ломаются до стройки и чизла (включается во вкладке Строитель)."), X, num, TextWidth, note) + 10.0;
        DrawNumberRow(container, ref num, X, speedX, valW, Lang.T("Blocks per second (singleplayer)"), () => s.BreakPerSecondSP, v => s.BreakPerSecondSP = Math.Clamp(v, 1, ModSettings.MaxBreakSP), 1, ModSettings.MaxBreakSP, 10, isSinglePlayer);
        DrawNumberRow(container, ref num, X, speedX, valW, Lang.T("Blocks per second (multiplayer)"), () => fast ? s.UnlockedBreakMP : s.BreakPerSecondMP, v => { if (fast) s.UnlockedBreakMP = v; else s.BreakPerSecondMP = v; }, 1, fast ? ModSettings.MaxUnlockedMP : ModSettings.SafeBreakMP, fast ? 10 : 1, !isSinglePlayer);
        num += AddWrapped(container, Lang.L("Blocks that did not break get up to 2 more tries.", "Несломанные блоки получают ещё до 2 попыток."), X, num, TextWidth, note) + 22.0;
        // ---- building speed
        container.Add(new GuiElementStaticText(capi, Lang.L("Building speed", "Скорость стройки"), EnumTextOrientation.Left, ElementBounds.Fixed(X, num, TextWidth, 22.0), head));
        num += 26.0;
        num += AddWrapped(container, Lang.L("Whole blocks the builder places per second (Builder tab). Out of reach it waits for you; a block missing from the inventory is reported and the others go on.", "Сколько целых блоков в секунду ставит строитель (вкладка Строитель). Вне досягаемости ждёт вас; недостающий в инвентаре блок показывается, остальные ставятся дальше."), X, num, TextWidth, note) + 10.0;
        DrawNumberRow(container, ref num, X, speedX, valW, Lang.T("Blocks per second (singleplayer)"), () => s.PlacePerSecondSP, v => s.PlacePerSecondSP = Math.Clamp(v, 1, ModSettings.MaxPlaceSP), 1, ModSettings.MaxPlaceSP, 10, isSinglePlayer);
        DrawNumberRow(container, ref num, X, speedX, valW, Lang.T("Blocks per second (multiplayer)"), () => fast ? s.UnlockedPlaceMP : s.PlacePerSecondMP, v => { if (fast) s.UnlockedPlaceMP = v; else s.PlacePerSecondMP = v; }, 1, fast ? ModSettings.MaxUnlockedMP : ModSettings.SafePlaceMP, fast ? 10 : 1, !isSinglePlayer);
        num += 14.0;
        // ---- shared lag pause (value on the heading row)
        DrawNumberRow(container, ref num, X, InlineX(Lang.T("Pause at server delay, ms"), head, X), valW, Lang.T("Pause at server delay, ms"), () => s.LagPauseMs, v => s.LagPauseMs = Math.Clamp(v, 100, 5000), 100, 5000, 50, highlight: false, font: head);
        num += AddWrapped(container, Lang.L("Breaking, building and chiselling pause while the server has not answered for longer than this, and go on by themselves once it answers again.", "Ломание, стройка и чизл встают на паузу, пока сервер не отвечает дольше этого, и сами продолжают, когда он ответит."), X, num, TextWidth, note) + 22.0;
        // ---- reach (value on the heading row)
        ctrlX = InlineX(Lang.T("Reach distance"), head, X);
        num += AddRowLabel(container, Lang.T("Reach distance"), X, num, ctrlX, head, Right);
        // Off: the safe reach, at most 4.5; on: the unlocked one, up to 300 (each mode keeps its own value).
        float reachMax = fast ? ModSettings.MaxUnlockedReach : ModSettings.SafeReach;
        Action<float> setReach = v =>
        {
            v = Math.Clamp((float)Math.Round(v, 1), 1f, reachMax);
            if (fast) s.UnlockedReachDistance = v; else s.ReachDistance = v;
            s.Save(capi);
            SetupDialog();
        };
        AddStepper(container, ctrlX, num, valW, s.Reach.ToString("0.0"), delegate
        {
            setReach(s.Reach - 0.5f);
            return true;
        }, delegate
        {
            OpenNumberInputPopup(Lang.T("Reach distance"), s.Reach, 1.0, reachMax, isInt: false, v => setReach((float)v));
            return true;
        }, delegate
        {
            setReach(s.Reach + 0.5f);
            return true;
        });
        num += CtrlH + 6.0;
        num += AddWrapped(container, string.Format(Lang.L(
            "How far (in blocks) from your eyes to the nearest edge of a block the mod breaks, builds and chisels — measured the way the server measures it. Farther away everything waits for you. Without \"{0}\" at most {1} (the game's own reach); with it up to {2}, but the server still rejects what is beyond its own reach. Ignored in Creative.",
            "Как далеко (в блоках) от глаз до ближайшего края блока мод ломает, строит и чизлит — считается так же, как на сервере. Дальше всё ждёт вас. Без «{0}» не больше {1} (дальность самой игры); с ним до {2}, но сервер всё равно отклоняет то, что дальше его собственной дальности. В Креативе не учитывается."),
            unlockName, ModSettings.SafeReach.ToString("0.0"), ModSettings.MaxUnlockedReach.ToString("0")), X, num, TextWidth, note) + 22.0;
        // ---- voxel-shift step (value on the heading row)
        DrawNumberRow(container, ref num, X, InlineX(Lang.L("Shift step, voxels", "Шаг сдвига, вокселей"), head, X), valW, Lang.L("Shift step, voxels", "Шаг сдвига, вокселей"), () => s.VoxelShiftStep, v => s.VoxelShiftStep = Math.Clamp(v, 1, ModSettings.MaxVoxelShiftStep), 1, ModSettings.MaxVoxelShiftStep, 1, highlight: false, font: head);
        num += AddWrapped(container, Lang.L("How many voxels one arrow press moves the model in voxel-shift mode. 16 = one block.", "На сколько вокселей модель сдвигается одним нажатием стрелки в режиме сдвига. 16 = один блок."), X, num, TextWidth, note) + 22.0;
        // ---- copy mode: step of the + and − buttons (value on the heading row)
        DrawNumberRow(container, ref num, X, InlineX(Lang.L("Copy step, blocks", "Шаг копирования, блоков"), head, X), valW, Lang.L("Copy step, blocks", "Шаг копирования, блоков"), () => s.CopyResizeStep, v => s.CopyResizeStep = Math.Clamp(v, 1, ModSettings.MaxCopyResizeStep), 1, ModSettings.MaxCopyResizeStep, 1, highlight: false, font: head);
        num += AddWrapped(container, Lang.L("How many blocks one press of + or − on the top bar moves a side of the selection while copying.", "На сколько блоков одно нажатие + или − на верхней панели двигает сторону выделения при копировании."), X, num, TextWidth, note) + 22.0;
        // ---- mesh import voxel limit (value on the heading row)
        ctrlX = InlineX(Lang.T("Max voxels"), head, X);
        num += AddRowLabel(container, Lang.T("Max voxels"), X, num, ctrlX, head, Right);
        string voxText = s.MaxImportVoxels.ToString("N0");
        container.Add(new FixedSizeTextButton(capi, voxText, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            OpenNumberInputPopup(Lang.T("Max voxels"), s.MaxImportVoxels, 1000.0, ModSettings.LargestVoxelLimit, isInt: true, delegate (double v)
            {
                s.MaxImportVoxels = (long)v;
                s.Save(capi);
                SetupDialog();
            });
            return true;
        }, ElementBounds.Fixed(ctrlX, num, ButtonW(voxText, 140.0), CtrlH), EnumButtonStyle.Small));
        num += CtrlH + 6.0;
        num += AddWrapped(container, Lang.L("The largest model mesh import may make, in voxels.", "Самая большая модель, которую может сделать импорт мэша, в вокселях."), X, num, TextWidth, note) + 4.0;
        num += AddWrapped(container, Lang.T("Careful: if you don't have enough memory, the game will crash."), X, num, TextWidth, CairoFont.WhiteDetailText().WithColor(new double[4] { 1.0, 0.75, 0.5, 0.9 })) + 22.0;
        ctrlX = InlineX(Lang.T("Auto-render previews"), label, X);
        num += AddRowLabel(container, Lang.T("Auto-render previews"), X, num, ctrlX, label, Right);
        AddToggle(container, ctrlX, num, s.AutoLoadPreviews, delegate
        {
            s.AutoLoadPreviews = !s.AutoLoadPreviews;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        num += CtrlH + 8.0;
        num += AddWrapped(container, Lang.L("Draws the 3D previews by itself: generators, pixel art and mesh import. Big models can load the GPU/CPU heavily. Turn off to draw a preview only when you click its box. Model list thumbnails are always shown.", "Сам рисует 3D-превью: генераторы, пиксель-арт и импорт мэша. Большие модели могут сильно грузить видеокарту и процессор. Выключите, чтобы превью рисовалось только по клику на его окошко. Миниатюры в списке моделей показываются всегда."), X, num, TextWidth, note);
        return (int)Math.Ceiling(num + TabEndText);
    }

    /// <summary>Settings row: how colours find their blocks in every tool.</summary>
    private void DrawColorMatchRow(GuiElementContainer container, ModSettings s, ref double num, double X, double ctrlX, double TextWidth, CairoFont head, CairoFont note)
    {
        num += AddRowLabel(container, Lang.L("Block match", "Подбор блоков"), X, num, ctrlX, head, X + TextWidth);
        bool wizzMatch = s.ColorMatch == ColorMatchMode.ChiselWizard;
        string matchName = wizzMatch ? "Chisel Wizard" : "Auto Chisel 2";
        container.Add(new FixedSizeTextButton(capi, matchName, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            s.ColorMatch = (s.ColorMatch == ColorMatchMode.ChiselWizard) ? ColorMatchMode.AutoChisel : ColorMatchMode.ChiselWizard;
            s.Save(capi);
            OnColorMatchChanged();
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(ctrlX, num, ButtonW("Chisel Wizard", 120.0), CtrlH), EnumButtonStyle.Small));
        num += CtrlH + 8.0;
        num += AddWrapped(container, wizzMatch
            ? Lang.L("Chisel Wizard: its block search, its block colour (one pixel of the texture) and its RGB distance. The same blocks as Chisel Wizard picks.", "Chisel Wizard: его поиск блоков, его цвет блока (один пиксель текстуры) и его RGB-расстояние. Те же блоки, что выбирает Chisel Wizard.")
            : Lang.L("Auto Chisel 2: the closest block by the colour a chiselled face really shows, measured the way the eye sees it (Lab). Closer colours, a few less different blocks.", "Auto Chisel 2: ближайший блок по цвету, который реально виден на чизленной грани, с расстоянием как видит глаз (Lab). Цвета точнее, разных блоков чуть меньше."), X, num, TextWidth, note) + 4.0;
        num += AddWrapped(container, Lang.L("Used everywhere: palettes in the Colours tab, inventory pick, pixel art, mesh import and schematic conversion.", "Работает везде: палитры во вкладке цветов, подбор из инвентаря, пиксель-арт, импорт мэша и конвертер схематик."), X, num, TextWidth, note) + 22.0;
    }

    /// <summary>Label + "- value +" stepper; the row for the game being played can be highlighted.</summary>
    private void DrawNumberRow(GuiElementContainer area, ref double y, double x, double ctrlX, double valueW, string name, Func<int> get, Action<int> set, int min, int max, int step, bool highlight, CairoFont font = null)
    {
        font ??= CairoFont.WhiteSmallishText();
        if (highlight)
        {
            font = font.WithColor(new double[4] { 0.85, 1.0, 0.75, 1.0 });
        }
        y += AddRowLabel(area, name, x, y, ctrlX, font, centerTall: true);
        double labelTrail = rowLabelTrail;
        AddStepper(area, ctrlX, y, valueW, get().ToString(), delegate
        {
            set(get() - step);
            ModSettings.Instance.Save(capi);
            SetupDialog();
            return true;
        }, delegate
        {
            OpenNumberInputPopup(name, get(), min, max, isInt: true, delegate (double v)
            {
                set((int)v);
                ModSettings.Instance.Save(capi);
                SetupDialog();
            });
            return true;
        }, delegate
        {
            set(get() + step);
            ModSettings.Instance.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 8.0 + labelTrail;
    }

    private bool OnOpenFolder()
    {
        string arguments = currentTab switch
        {
            1 => ModPaths.Scripts,
            2 => ModPaths.MeshImports,
            TAB_PIXELART => GeneratorAssets.FolderPath("images"),
            TAB_CONVERT => ModPaths.WorldEdit,
            TAB_CATALOG => catalogGenerators ? ModPaths.CatalogScripts : System.IO.Path.Combine(ModPaths.Models, Catalog.Folder),
            0 => System.IO.Path.Combine(ModPaths.Models, currentFolder),
            _ => ModPaths.Root
        };
        if (!Directory.Exists(arguments))
        {
            try
            {
                Directory.CreateDirectory(arguments);
            }
            catch
            {
            }
        }
        try
        {
            Process.Start("explorer.exe", arguments);
        }
        catch
        {
        }
        return true;
    }

    private sealed class GenPreviewResult : IDisposable
    {
        public GeneratedShape Shape;

        public VoxelsStorage Storage;

        public ImageSurface Image;

        public int Ops;

        public long TotalVoxels;

        public int BlockCount;

        public Vec3i Dims;

        public string Error;

        public void Dispose()
        {
            Image?.Dispose();
        }
    }

    private MemoryBudget.Job importJob;
    private int swapNoteShown;

    private static string MemoryNote(MemoryBudget.Job job) => job?.Note() ?? "";

    private bool genBusy;

    private static readonly byte[] AllPaletteIndices = Enumerable.Range(0, 256).Select((int i) => (byte)i).ToArray();

    private string GenSignature(IShapeGenerator gen)
    {
        return currentTab + "|" + gen.Name + "|" + string.Join(",", from kv in generatorParams
                                                                    orderby kv.Key
                                                                    select kv.Key + "=" + kv.Value);
    }

    /// <summary>Lets the generator read game data on the main thread; a failing script does not stop generation.</summary>
    private void PrepareGenerator(IShapeGenerator gen, Dictionary<string, object> p)
    {
        try
        {
            gen.PrepareOnMainThread(capi, p);
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[AutoChisel] Generator prepare failed: " + ex.Message);
        }
    }

    /// <summary>
    /// Runs a generator; calls are serialised per instance because scripts may keep state in fields.
    /// Every result (scripts, pixel art, QR) is held to the "Max voxels" limit, even when the script checks nothing.
    /// </summary>
    private static GeneratedShape RunGenerator(IShapeGenerator gen, Dictionary<string, object> p)
    {
        GeneratedShape shape;
        lock (gen)
        {
            shape = gen.Generate(p);
        }
        ModelMemoryWatch.Check();
        if (shape != null && !shape.IsEmpty)
        {
            GeneratorTools.CheckVoxelBudget(shape.CountSolid());
        }
        return shape;
    }

    /// <summary>
    /// Regenerates the preview only when the generator or its parameters changed. Generation, stats and
    /// rendering run on a worker thread; the old preview stays until the new one arrives.
    /// </summary>
    private void UpdateGeneratorPreview()
    {
        var state = ActivePreview;
        IShapeGenerator currentGen = CurrentGen;
        if (currentGen == null)
        {
            state.Release();
            return;
        }
        string text = currentGen.Name + "|" + string.Join(",", generatorParams.Select((KeyValuePair<string, object> kv) => kv.Key + "=" + kv.Value));
        if (state.MappingSignature != text)
        {
            state.MappingSignature = text;
            state.Mapping = null;
        }
        string sig = GenSignature(currentGen);
        if (sig == state.Signature)
        {
            // Same shape: only the picture follows the auto-render setting / a click on the box.
            if (GenRenderAllowed && state.Texture == null && state.Storage != null && state.ShapeSignature == sig && !state.Rendering)
            {
                RebuildGeneratorTextureOnly();
            }
            else if (!GenRenderAllowed && state.Texture != null)
            {
                state.Texture.Dispose();
                state.Texture = null;
            }
            return;
        }
        state.Released = false;
        state.CancelRender();
        state.Signature = sig;
        state.Stats = null;
        state.Status = Lang.T("Computing preview…");
        state.Computing = true;
        var job = state.Job = new MemoryBudget.Job();
        int v = state.Token.Next();
        Dictionary<string, object> paramsCopy = new Dictionary<string, object>(generatorParams);
        double yaw = state.Yaw;
        double pitch = state.Pitch;
        bool render = GenRenderAllowed;
        byte[][] overrideAll = ((state.Mapping != null && !state.Mapping.IsEmpty) ? BlockColorPicker.BuildPaletteOverride(capi, state.Mapping, AllPaletteIndices) : null);
        PrepareGenerator(currentGen, paramsCopy);
        state.Generation.Run(capi, delegate
        {
            MemoryBudget.Begin(job);
            GeneratedShape generatedShape = RunGenerator(currentGen, paramsCopy);
            if (generatedShape == null || generatedShape.IsEmpty)
            {
                return new GenPreviewResult
                {
                    Error = Lang.L("The generator returned an empty result.", "Генератор ничего не выдал.")
                };
            }
            if (!state.Token.IsCurrent(v))
            {
                return null;
            }
            VoxelsStorage voxelsStorage = VoxelArrayConverter.FromShape(generatedShape, currentGen.Name);
            if (voxelsStorage == null || voxelsStorage.GetBlockCount() == 0)
            {
                return new GenPreviewResult
                {
                    Error = Lang.L("The generated shape is empty.", "Сгенерированная фигура пустая.")
                };
            }
            if (!state.Token.IsCurrent(v))
            {
                return null;
            }
            int ops = ChiselConveyor.CountChiselOperations(voxelsStorage);
            ImageSurface image = render ? ModelPreview.Render3D(ModelPreview.GetSurface(voxelsStorage), 280, yaw, pitch, overrideAll) : null;
            return new GenPreviewResult
            {
                Shape = generatedShape,
                Storage = voxelsStorage,
                Image = image,
                Ops = ops,
                TotalVoxels = voxelsStorage.GetTotalVoxelCount(),
                BlockCount = voxelsStorage.OriginalBlockCount,
                Dims = voxelsStorage.GetModelDimensions()
            };
        }, delegate (GenPreviewResult res)
        {
            if (!state.Token.IsCurrent(v))
            {
                res?.Image?.Dispose();
                return;
            }
            if (res == null)
            {
                return;
            }
            state.Computing = false;
            if (res.Error != null)
            {
                state.Texture?.Dispose();
                state.Texture = null;
                state.Storage = null;
                state.Shape = null;
                state.Status = res.Error;
                needsRecompose = true;
                return;
            }
            state.Storage = res.Storage;
            state.Shape = res.Shape;
            state.ShapeSignature = sig;
            // The old model keeps its colours until the new one is shown.
            state.Gpu?.SetPaletteFor(res.Storage, overrideAll, null, PreviewBlocks(state));
            // A picture is shown head-on, a model at an angle (the picture drawn above is redone below if this turns the camera).
            ApplyAutoView(res.Dims, state.Gpu, ref state.Yaw, ref state.Pitch, ref state.ViewKind, false);
            state.Texture?.Dispose();
            state.Texture = (res.Image != null) ? ModelPreview.Upload(capi, res.Image) : null;
            state.Status = null;
            state.Stats = new GenStats
            {
                TotalVoxels = res.TotalVoxels,
                BlockCount = res.BlockCount,
                ChiselOps = res.Ops,
                ChiselsNeeded = EstimateChiselsNeeded(res.Ops),
                SizeX = res.Dims.X,
                SizeY = res.Dims.Y,
                SizeZ = res.Dims.Z,
                TimeEstimate = FormatTime(ChiselConveyor.EstimateSeconds(capi, res.Ops))
            };
            if (state == ActivePreview && res.Image != null && (yaw != state.Yaw || pitch != state.Pitch))
            {
                RebuildGeneratorTextureOnly();
            }
            needsRecompose = true;
        }, delegate (Exception ex)
        {
            if (state.Token.IsCurrent(v))
            {
                state.Computing = false;
                state.Texture?.Dispose();
                state.Texture = null;
                state.Storage = null;
                state.Shape = null;
                state.Status = Lang.L("Generator error: ", "Ошибка генератора: ") + ex.Message;
                needsRecompose = true;
            }
        });
    }

    /// <summary>Forces the next UpdateGeneratorPreview to regenerate even if params look unchanged.</summary>
    private void InvalidateGeneratorPreview()
    {
        ActivePreview.Signature = null;
    }

    /// <summary>The blocks the generator's model gets: picked by the player, or by the generator itself (pixel art).</summary>
    private Block[] PreviewBlocks(GeneratorPreview state)
    {
        return BlockColorPicker.BuildPaletteBlocks(capi, (state.Mapping != null && !state.Mapping.IsEmpty) ? state.Mapping.Assignments : state.Shape?.Materials);
    }

    private byte[][] BuildGenPaletteOverride(VoxelsStorage storage)
    {
        if (ActivePreview.Mapping == null || ActivePreview.Mapping.IsEmpty)
        {
            return null;
        }
        return BlockColorPicker.BuildPaletteOverride(capi, ActivePreview.Mapping, storage.UsedPaletteIndices);
    }

    /// <summary>Re-renders the generator preview (rotation / colour pick). Coalesces rapid requests.</summary>
    private void RebuildGeneratorTextureOnly()
    {
        var state = ActivePreview;
        VoxelsStorage st = state.Storage;
        if (st == null || !GenRenderAllowed)
        {
            return;
        }
        if (state.Rendering)
        {
            state.RenderAgain = true;
            return;
        }
        state.Rendering = true;
        state.RenderAgain = false;
        double yaw = state.Yaw;
        double pitch = state.Pitch;
        byte[][] ov = BuildGenPaletteOverride(st);
        state.Gpu?.SetPaletteFor(st, ov, null, PreviewBlocks(state));
        state.Render.Run(capi, () => ModelPreview.Render3D(ModelPreview.GetSurface(st), 280, yaw, pitch, ov), delegate (ImageSurface img)
        {
            state.Rendering = false;
            if (st == state.Storage && img != null)
            {
                state.Texture?.Dispose();
                state.Texture = ModelPreview.Upload(capi, img);
            }
            else
            {
                img?.Dispose();
            }
            if (state == ActivePreview && state.RenderAgain)
            {
                RebuildGeneratorTextureOnly();
            }
        }, delegate
        {
            state.Rendering = false;
            if (state == ActivePreview && state.RenderAgain)
            {
                RebuildGeneratorTextureOnly();
            }
        });
    }

    private sealed class GenerateResult
    {
        public string FileName;

        public string Error;

        public string SaveError;

        public GeneratedShape Shape;

        public VoxelsStorage Storage;

        /// <summary>Blocks the generator picked itself (e.g. pixel art with a block palette).</summary>
        public MaterialMapping Materials;
    }

    /// <summary>
    /// Generate · Save (· Load). Runs on a worker thread; reuses the shape already generated for the
    /// preview when the parameters did not change.
    /// </summary>
    private void OnGenerate()
    {
        var state = ActivePreview;
        IShapeGenerator currentGen = CurrentGen;
        if (currentGen == null)
        {
            return;
        }
        if (genBusy || state.Computing)
        {
            capi.ShowChatMessage(Lang.T("Still working on the previous request…"));
            return;
        }
        genBusy = true;
        Dictionary<string, object> paramsCopy = new Dictionary<string, object>(generatorParams);
        string sig = GenSignature(currentGen);
        GeneratedShape reuse = ((state.ShapeSignature == sig) ? state.Shape : null);
        VoxelsStorage preview = reuse != null ? state.Storage : null;
        int? knownOps = preview != null ? state.Stats?.ChiselOps : null;
        bool saveAndLoad = currentGen.Action == GeneratorAction.SaveAndLoad;
        MaterialMapping pickedMapping = ((currentGen.SupportsColorPicker && state.Mapping != null && !state.Mapping.IsEmpty) ? state.Mapping.Clone() : null);
        // Pixel art is named after its picture (cat.png → cat-<time>.chisel), other generators after themselves.
        string baseName = currentGen.Name;
        if (currentGen == pixelArtGen && paramsCopy.TryGetValue("file", out object imgFile) && imgFile is string imgName && !string.IsNullOrWhiteSpace(imgName))
        {
            baseName = System.IO.Path.GetFileNameWithoutExtension(imgName);
        }
        capi.ShowChatMessage(Lang.T("[Auto Chisel 2] Generating, please wait…"));
        if (reuse == null)
        {
            PrepareGenerator(currentGen, paramsCopy);
        }
        BackgroundWork.RunModel(capi, delegate
        {
            MemoryBudget.Begin(new MemoryBudget.Job());
            GeneratedShape generatedShape = reuse ?? RunGenerator(currentGen, paramsCopy);
            if (generatedShape == null || generatedShape.IsEmpty)
            {
                return new GenerateResult
                {
                    Error = Lang.L("The generator returned an empty result.", "Генератор ничего не выдал.")
                };
            }
            GenerateResult generateResult = new GenerateResult { Shape = generatedShape };
            if (generatedShape.Materials != null && generatedShape.Materials.Count > 0)
            {
                generateResult.Materials = new MaterialMapping
                {
                    Assignments = new Dictionary<byte, string>(generatedShape.Materials)
                };
            }
            try
            {
                string text = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                generateResult.FileName = SanitizeFilename(baseName) + "-" + text + ModelFiles.CompactExt;
                CompactModelFile.Write(System.IO.Path.Combine(ModPaths.Models, generateResult.FileName), generatedShape, generatedShape.BlockAligned);
            }
            catch (Exception ex)
            {
                ModelMemoryWatch.Check();
                generateResult.SaveError = ex.Message;
                return generateResult;
            }
            generateResult.Storage = preview;
            return generateResult;
        }, delegate (GenerateResult res)
        {
            if (res.Error != null || res.SaveError != null)
            {
                genBusy = false;
                ReleaseIfClosed();
            }
            if (res.Error != null)
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + res.Error);
                return;
            }
            if (res.SaveError != null)
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + SaveFailedText + res.SaveError);
                return;
            }
            string fileName = res.FileName;
            pickedMapping ??= res.Materials;
            string name = ModelFiles.NameOf(fileName);
            if (pickedMapping != null) RegisterMappingForFile(name, pickedMapping);
            PrepareSavedCard(name, () =>
            {
                res.Storage ??= VoxelArrayConverter.FromShape(res.Shape, baseName, currentGen.Name, paramsCopy);
                return res.Storage;
            }, () =>
            {
                genBusy = false;
                if (state.Signature == sig)
                {
                    state.CancelWork();
                    state.Status = null;
                    state.Released = true;
                    state.Storage = null;
                    state.Shape = null;
                    state.ShapeSignature = null;
                    KeepPicture(state.Gpu, ref state.Texture);
                    state.Gpu?.Dispose();
                    state.Gpu = null;
                    needsRecompose = true;
                }
                capi.ShowChatMessage("[Auto Chisel 2] " + (pickedMapping == null
                    ? string.Format(Lang.L("Saved model: {0}", "Модель сохранена: {0}"), fileName)
                    : string.Format(Lang.L("Saved model: {0} (with {1} pre-mapped materials)", "Модель сохранена: {0} (материалов назначено заранее: {1})"), fileName, pickedMapping.AssignedCount)));
                if (saveAndLoad && res.Storage != null)
                {
                    res.Storage.SetGeneratorIdentity(baseName, currentGen.Name, paramsCopy);
                    TryClose();
                    onGeneratedModel?.Invoke(res.Storage);
                }
                ReleaseIfClosed();
            }, knownOps);
        }, delegate (Exception ex2)
        {
            genBusy = false;
            ReleaseIfClosed();
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Generator error: ", "[Auto Chisel 2] Ошибка генератора: ") + ex2.Message);
        });
    }

    private static string SanitizeFilename(string s)
    {
        if (string.IsNullOrEmpty(s))
        {
            return "generated";
        }
        char[] invalidFileNameChars = System.IO.Path.GetInvalidFileNameChars();
        char[] array = s.ToCharArray();
        for (int i = 0; i < array.Length; i++)
        {
            if (Array.IndexOf(invalidFileNameChars, array[i]) >= 0 || array[i] == ' ')
            {
                array[i] = '_';
            }
        }
        return new string(array);
    }

    private void OnNewScrollbarValue(float value)
    {
        lastModelsScroll = value;
        GuiElementContainer guiElementContainer = base.SingleComposer?.GetContainer("scroll-content");
        if (guiElementContainer != null)
        {
            guiElementContainer.Bounds.fixedY = 3f - value;
            guiElementContainer.Bounds.CalcWorldBounds();
        }
    }

    private bool OnSelectModel(int index)
    {
        if (index < 0 || index >= models.Count)
        {
            return false;
        }
        pendingDeleteIdx = -1;
        ModelInfo modelInfo = models[index];
        TryClose();
        onModelSelected?.Invoke(modelInfo.FileName, modelInfo.MaterialMapping);
        return true;
    }

    private void AddActionColumn(GuiElementContainer scrollArea, int idx, double rowY)
    {
        double fixedX = ActionColX;
        scrollArea.Add(new GuiElementCustomDraw(capi, ElementBounds.Fixed(fixedX, rowY, 40.0, 140.0), delegate (Context ctx, ImageSurface surface, ElementBounds b)
        {
            DrawActionColumn(ctx, b, pendingDeleteIdx == idx, ofModel: true);
        }));
        if (idx >= 0 && idx < models.Count)
        {
            AddMoveChoice(scrollArea, models[idx], fixedX, rowY);
        }
    }

    /// <summary>Icons in a list row's right column: rename and delete; a model also has "move to folder" and "publish".</summary>
    private void DrawActionColumn(Context ctx, ElementBounds b, bool armed, bool ofModel = false)
    {
        double cx = b.drawX + b.InnerWidth / 2.0;
        double cy = b.drawY + b.InnerHeight / 2.0;
        // Two icons 42 apart or four ActionIconStep apart: `edge` is from the middle to the lowest one.
        double step = GuiElement.scaled(ActionIconStep);
        double edge = ofModel ? step * 1.5 : GuiElement.scaled(21.0);
        ctx.SetSourceRGBA(0.5, 0.45, 0.35, 0.35);
        ctx.LineWidth = 1.0;
        ctx.MoveTo(b.drawX + 0.5, b.drawY + GuiElement.scaled(14.0));
        ctx.LineTo(b.drawX + 0.5, b.drawY + b.InnerHeight - GuiElement.scaled(14.0));
        ctx.Stroke();
        if (ofModel)
        {
            DrawActionIcon(ctx, cx, cy - edge, DrawMoveIcon);
            DrawActionIcon(ctx, cx, cy + step / 2.0, DrawPublishIcon);
        }
        DrawActionIcon(ctx, cx, ofModel ? cy - step / 2.0 : cy - edge, DrawPencilIcon);
        if (armed)
        {
            // The first click on the bin: the second one deletes.
            ctx.SetSourceRGBA(0.55, 0.16, 0.13, 0.55);
            RoundRect(ctx, cx - GuiElement.scaled(15.0), cy + edge - GuiElement.scaled(15.0), GuiElement.scaled(30.0), GuiElement.scaled(30.0), GuiElement.scaled(5.0));
            ctx.Fill();
        }
        DrawActionIcon(ctx, cx, cy + edge, DrawTrashIcon, armed);
    }

    /// <summary>One icon of the action column: the same beige silhouette as the folder and the gear by the tabs.</summary>
    private static void DrawActionIcon(Context ctx, double cx, double cy, Action<Context, double, double, double> draw, bool armed = false)
    {
        double s = 2.0 * Math.Round(GuiElement.scaled(9.0));
        double[] c = GuiStyle.DialogDefaultTextColor;
        if (armed)
        {
            ctx.SetSourceRGBA(1.0, 0.55, 0.48, 1.0);
        }
        else
        {
            ctx.SetSourceRGBA(c[0], c[1], c[2], c[3]);
        }
        ctx.Save();
        // An even size on whole pixels, so that the straight edges stay sharp.
        draw(ctx, Math.Round(cx - s / 2.0), Math.Round(cy - s / 2.0), s);
        ctx.Restore();
    }

    /// <summary>Distance between the four icons of a model row's action column (unscaled).</summary>
    private const double ActionIconStep = 31.0;

    private bool OnDeleteModel(int index)
    {
        if (index < 0 || index >= models.Count)
        {
            return false;
        }
        if (pendingDeleteIdx != index || models[index].FileName != pendingDeleteName)
        {
            pendingDeleteIdx = index;
            pendingDeleteName = models[index].FileName;
            SetupDialog();
            return true;
        }
        ModelInfo modelInfo = models[index];
        string fileName = modelInfo.FileName;
        pendingDeleteIdx = -1;
        pendingDeleteName = null;
        try
        {
            ModelFiles.Delete(fileName);
            if (sessionMaterialMappings.Remove(fileName))
            {
                SavePersistedMappings();
            }
            ChiselConveyor.DeleteProgressFile(fileName);
            OriginalMaterials.Remove(fileName);
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Deleted: ", "[Auto Chisel 2] Удалено: ") + fileName + modelInfo.Extension);
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[AutoChisel] Delete failed for " + fileName + ": " + ex.Message);
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Delete failed: ", "[Auto Chisel 2] Не удалось удалить: ") + ex.Message);
        }
        NotifyModelSaved();
        SetupDialog();
        return true;
    }

    private void OnPublishModel(int index)
    {
        if (index < 0 || index >= models.Count || models[index].LoadFailed)
        {
            return;
        }
        pendingDeleteIdx = -1;
        pendingDeleteName = null;
        string name = models[index].FileName;
        ModelExtras extras = new ModelExtras
        {
            Current = MappingFor(name)?.Clone(),
            Original = ModelMaterials.GetOriginal(name)?.Clone(),
            Rules = ModelMaterials.GetRules(name)?.Clone()
        };
        Func<string> refusal = (ModelMaterials.GetCatalogId(name) != null) ? Lang.Live("This model came from the catalog: it is already there.", "Эта модель скачана из каталога: она там уже есть.") : null;
        string file = ModelFiles.Find(name);
        OpenPublish(new PublishPopup(capi, generator: false, ModelFiles.LeafOf(name), null, (offer, cancel) => Catalog.Publish(file, extras, offer, cancel), refusal));
    }

    private void OnRenameModel(int index)
    {
        if (index >= 0 && index < models.Count)
        {
            pendingDeleteIdx = -1;
            pendingDeleteName = null;
            string oldName = models[index].FileName;
            // Only the name is edited: the model stays in its folder.
            TextInputPopup textInputPopup = new TextInputPopup(capi, Lang.T("Rename (without extension)"), ModelFiles.LeafOf(oldName));
            textInputPopup.OnSave = delegate (string text)
            {
                RenameModelFile(oldName, text);
            };
            modalPopup = textInputPopup;
            pressStartedHere = false;
            textInputPopup.TryOpen();
        }
    }

    private void RenameModelFile(string oldName, string newRaw)
    {
        try
        {
            string text = SanitizeFilename(newRaw ?? "");
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }
            // The new name stays in the old one's subfolder (SanitizeFilename already turned any \ or / into _).
            string folder = ModelFiles.FolderOf(oldName);
            if (folder.Length > 0)
            {
                text = System.IO.Path.Combine(folder, text);
            }
            if (text == oldName)
            {
                return;
            }
            string path = ModPaths.Models;
            string text2 = ModelFiles.Find(oldName);
            if (text2 == null)
            {
                return;
            }
            // The file keeps its format (extension); a name taken by a model of either format is refused.
            string ext = System.IO.Path.GetExtension(text2);
            string text3 = System.IO.Path.Combine(path, text) + ext;
            bool flag = !string.Equals(text, oldName, StringComparison.Ordinal) && string.Equals(text, oldName, StringComparison.OrdinalIgnoreCase);
            if (!flag && ModelFiles.Exists(text))
            {
                capi.ShowChatMessage(string.Format(Lang.L("[Auto Chisel 2] A model named \"{0}\" already exists — pick another name.", "[Auto Chisel 2] Модель «{0}» уже есть — выберите другое имя."), text));
                return;
            }
            if (flag)
            {
                string text4 = System.IO.Path.Combine(path, oldName + ".rename-tmp") + ext;
                File.Move(text2, text4);
                File.Move(text4, text3);
            }
            else
            {
                File.Move(text2, text3);
            }
            // The materials are in the file and moved with it; the in-memory copy follows the name.
            ModelMaterials.Rename(oldName, text);
            ChiselConveyor.RenameProgressFile(oldName, text);
            OnModelRenamed?.Invoke(oldName, text);
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Renamed: ", "[Auto Chisel 2] Переименовано: ") + $"{oldName}{ext} → {text}{ext}");
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[AutoChisel] Rename failed for " + oldName + ": " + ex.Message);
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Rename failed: ", "[Auto Chisel 2] Не удалось переименовать: ") + ex.Message);
        }
        NotifyModelSaved();
        SetupDialog();
    }

    private readonly JobToken dialogLoadToken = new JobToken();

    /// <summary>Loads a model file, computes it and warms the preview cache on a worker thread.</summary>
    /// <summary>A model load started from this window (Colors / Preview) begins and ends; used for the % display.</summary>
    public Action<WorkProgress> OnLoadStarted;

    public Action<WorkProgress> OnLoadFinished;

    /// <param name="excluded">Switched-off colours, left out before the block data is built (so it is built once).</param>
    private void LoadStorageAsync(string fileName, Action<VoxelsStorage> onLoaded, ICollection<byte> excluded = null)
    {
        int v = dialogLoadToken.Next();
        WorkProgress progress = new WorkProgress();
        OnLoadStarted?.Invoke(progress);
        BackgroundWork.RunModel(capi, delegate
        {
            // 0–60 %: read the file, 60–85 %: block data, 85–90 %: preview surface, 90–100 %: colour sets.
            progress.Stage(0f, 0.6f);
            VoxelsStorage voxelsStorage = new VoxelsStorage(fileName, progress);
            if (voxelsStorage.SourceVoxelCount == 0)
            {
                return null;
            }
            if (excluded != null && excluded.Count > 0)
            {
                voxelsStorage.SetExcludedIndices(excluded);
            }
            progress.Stage(0.6f, 0.85f);
            if (voxelsStorage.GetBlockCount() == 0)
            {
                return null;
            }
            progress.Stage(0.85f, 0.9f);
            ModelPreview.GetSurface(voxelsStorage);
            progress.Stage(0.9f, 1f);
            voxelsStorage.GetPaletteUsage(progress.Report);
            progress.Report(1f);
            return voxelsStorage;
        }, delegate (VoxelsStorage st)
        {
            OnLoadFinished?.Invoke(progress);
            if (dialogLoadToken.IsCurrent(v))
            {
                onLoaded(st);
            }
        }, delegate
        {
            OnLoadFinished?.Invoke(progress);
            if (dialogLoadToken.IsCurrent(v))
            {
                onLoaded(null);
            }
        });
    }

    private void OpenMaterialAssignment(int index)
    {
        if (index < 0 || index >= models.Count)
        {
            return;
        }
        ModelInfo mi = models[index];
        pendingDeleteIdx = -1;
        if (mi.LoadFailed)
        {
            return;
        }
        HashSet<byte> excluded = (mi.MaterialMapping != null) ? MaterialRulesStore.Peek(mi.FileName)?.ExcludedIndices(mi.MaterialMapping) : null;
        LoadStorageAsync(mi.FileName, delegate (VoxelsStorage storage)
        {
            if (storage == null)
            {
                return;
            }
            // Cached stats of a model without colours may have no material list: take it from the loaded model.
            if (mi.UsedPaletteIndices == null || mi.UsedPaletteIndices.Count == 0 || mi.Palette == null)
            {
                mi.UsedPaletteIndices = new List<byte>(storage.UsedPaletteIndices);
                mi.Palette = storage.Palette;
            }
            if (mi.UsedPaletteIndices.Count == 0)
            {
                return;
            }
            OpenMaterialAssignmentDialog(mi, storage);
        }, excluded);
    }

    private bool recountRunning;

    private (ModelInfo mi, VoxelsStorage storage, MaterialMapping mapping)? recountPending;

    /// <summary>
    /// Recounts chisel operations for a new colour assignment in the background. A recount on a big
    /// model takes seconds on all cores, so only one runs at a time; changes made meanwhile are
    /// merged into a single follow-up recount with the latest assignment.
    /// </summary>
    private void QueueOpsRecount(ModelInfo mi, VoxelsStorage storage, MaterialMapping mapping)
    {
        if (recountRunning)
        {
            recountPending = (mi, storage, mapping);
            return;
        }
        recountRunning = true;
        string fileName = mi.FileName;
        // The new count is stored on disk under the new colours, so the next start does not load the model again.
        string statsKey = PreviewCache.ModelKey(mi) + "|" + MappingSig(mapping);
        PreviewCache.Stats snapshot = mi.StatsLoaded && !mi.LoadFailed ? new PreviewCache.Stats
        {
            TotalVoxels = mi.TotalVoxels,
            BlockCount = mi.BlockCount,
            SizeX = mi.SizeX,
            SizeY = mi.SizeY,
            SizeZ = mi.SizeZ,
            IsColored = mi.IsColored,
            UsedPaletteIndices = (mi.UsedPaletteIndices != null) ? new List<byte>(mi.UsedPaletteIndices) : new List<byte>(),
            Palette = mi.Palette
        } : null;
        BackgroundWork.RunModel(capi, delegate
        {
            int ops;
            // Reuse the model already loaded for this window instead of reading the file again.
            if (storage != null)
            {
                ops = ChiselConveyor.CountChiselOperations(storage, mapping);
            }
            else
            {
                VoxelsStorage voxelsStorage2 = new VoxelsStorage(fileName);
                if (voxelsStorage2.SourceVoxelCount == 0)
                {
                    return -1;
                }
                voxelsStorage2.MaterialMapping = mapping;
                ops = ChiselConveyor.CountChiselOperations(voxelsStorage2);
            }
            if (snapshot != null && ops >= 0)
            {
                snapshot.ChiselOps = ops;
                PreviewCache.PutStats(statsKey, snapshot);
            }
            return ops;
        }, delegate (int num)
        {
            // Skip a result that a newer change of the same model is about to replace.
            bool superseded = recountPending.HasValue && recountPending.Value.mi == mi;
            if (num >= 0 && !superseded)
            {
                mi.ChiselOps = num;
                mi.ChiselsNeeded = EstimateChiselsNeeded(num);
                mi.TimeEstimateSP = FormatTime(ChiselConveyor.EstimateSeconds(capi, num));
                needsRecompose = true;
            }
            RunPendingRecount();
        }, delegate
        {
            RunPendingRecount();
        });
    }

    private void RunPendingRecount()
    {
        recountRunning = false;
        if (recountPending.HasValue)
        {
            var next = recountPending.Value;
            recountPending = null;
            QueueOpsRecount(next.mi, next.storage, next.mapping);
        }
    }

    private void OpenMaterialAssignmentDialog(ModelInfo mi, VoxelsStorage storage)
    {
        ModelInfo captured = mi;
        (openMaterialDialog = new MaterialAssignmentDialog(capi, mi.FileName, mi.UsedPaletteIndices, mi.Palette, mi.MaterialMapping, delegate (MaterialMapping updated)
        {
            mi.MaterialMapping = updated;
            sessionMaterialMappings[mi.FileName] = updated.Clone();
            SavePersistedMappings();
            QueueOpsRecount(mi, storage, updated.Clone());
            RefreshThumbFrom(mi, storage);
            // The same model loaded in the world gets the new materials too (not during a run).
            VoxelsStorage active = GetActiveStorage?.Invoke();
            if (active != null && string.Equals(active.GetFileName(), mi.FileName, StringComparison.OrdinalIgnoreCase) && !(IsRunActive?.Invoke() ?? false))
            {
                active.MaterialMapping = updated.Clone();
                OnMaterialRulesChanged?.Invoke();
            }
            needsRecompose = true;
        }, storage, delegate
        {
            MaterialAssignmentDialog materialAssignmentDialog = openMaterialDialog;
            openMaterialDialog = null;
            materialAssignmentDialog?.TryClose();
            TryClose();
            onModelSelected?.Invoke(captured.FileName, captured.MaterialMapping);
        }, delegate
        {
            QueueOpsRecount(mi, storage, mi.MaterialMapping?.Clone());
            RefreshThumbFrom(mi, storage);
            VoxelsStorage active = GetActiveStorage?.Invoke();
            if (active != null && string.Equals(active.GetFileName(), mi.FileName, StringComparison.OrdinalIgnoreCase))
            {
                OnMaterialRulesChanged?.Invoke();
            }
            needsRecompose = true;
        }, mi.SizeX, mi.SizeY, mi.SizeZ)
        {
            OnEdit = view => OpenEditor(storage, mi.FileName, null, mi.MaterialMapping, view)
        }).TryOpen();
    }

    /// <summary>The "Creative blocks" switch (Colours window) as last seen here.</summary>
    private int seenCreativeVersion;

    public override void OnRenderGUI(float deltaTime)
    {
        if (seenCreativeVersion != MaterialPalettes.CreativeVersion)
        {
            // Pixel art and mesh import pick their palette blocks again.
            seenCreativeVersion = MaterialPalettes.CreativeVersion;
            OnColorMatchChanged();
        }
        int notes = HashCode.Combine(ActivePreview.Job?.NoteKey, importJob?.NoteKey);
        if (swapNoteShown != notes)
        {
            swapNoteShown = notes;
            needsRecompose |= ActivePreview.Computing || importBusy;
        }
        if (needsRecompose)
        {
            long elapsedMilliseconds = capi.ElapsedMilliseconds;
            if (bgTickId == 0L || elapsedMilliseconds - lastRecomposeMs >= 400)
            {
                needsRecompose = false;
                lastRecomposeMs = elapsedMilliseconds;
                SetupDialog();
            }
        }
        base.OnRenderGUI(deltaTime);
        importGpu ??= new GpuModelView(capi);
        ActivePreview.Gpu ??= new GpuModelView(capi) { Yaw = ActivePreview.Yaw, Pitch = ActivePreview.Pitch };
        importGpu.Expand ??= EditImport;
        ActivePreview.Gpu.Expand ??= EditGenerated;
        if (GenRenderKey is string cutKey && cutKey != ActivePreview.CutKey)
        {
            // Another generator: its model is shown whole. Other parameters keep the slice.
            ActivePreview.CutKey = cutKey;
            ActivePreview.Gpu.ResetCut();
        }
        // The graphics card view follows whichever model the software preview currently shows.
        ActivePreview.Gpu.Track((ActivePreview.Texture != null) ? ActivePreview.Storage : null);
        importGpu.Track((importPreviewTexture != null) ? cachedImportStorage : null);
        // One camera for both pictures: the card view starts at the angle the first picture was drawn at
        // (no jump when it takes over), and later pictures are drawn at the angle it was turned to.
        SyncPreviewCamera(ActivePreview.Gpu, ref ActivePreview.Yaw, ref ActivePreview.Pitch);
        SyncPreviewCamera(importGpu, ref importPreviewYaw, ref importPreviewPitch);
        if (IsGeneratorTab && genPreviewBoxBounds != null && ActivePreview.Gpu.Render(genPreviewBoxBounds))
        {
        }
        else if (IsGeneratorTab && !ActivePreview.Gpu.Loading && ActivePreview.Texture != null && ActivePreview.Texture.TextureId != 0 && genPreviewBoxBounds != null)
        {
            double num = GuiElement.scaled(5.0);
            double num2 = genPreviewBoxBounds.absX + num;
            double num3 = genPreviewBoxBounds.absY + num;
            double num4 = genPreviewBoxBounds.OuterWidth - num * 2.0;
            double num5 = genPreviewBoxBounds.OuterHeight - num * 2.0;
            capi.Render.Render2DTexturePremultipliedAlpha(ActivePreview.Texture.TextureId, (float)num2, (float)num3, (float)num4, (float)num5);
        }
        if (currentTab == 2 && importPreviewBoxBounds != null && importGpu.Render(importPreviewBoxBounds))
        {
        }
        else if (currentTab == 2 && !importGpu.Loading && importPreviewTexture != null && importPreviewTexture.TextureId != 0 && importPreviewBoxBounds != null)
        {
            double num6 = GuiElement.scaled(5.0);
            double num7 = importPreviewBoxBounds.absX + num6;
            double num8 = importPreviewBoxBounds.absY + num6;
            double num9 = importPreviewBoxBounds.OuterWidth - num6 * 2.0;
            double num10 = importPreviewBoxBounds.OuterHeight - num6 * 2.0;
            capi.Render.Render2DTexturePremultipliedAlpha(importPreviewTexture.TextureId, (float)num7, (float)num8, (float)num9, (float)num10);
        }
        RenderChoiceList();
        if (currentTab == TAB_CATALOG && IsOpened())
        {
            RenderCatalogPictures();
            return;
        }
        if (currentTab != 0 || !IsOpened() || base.SingleComposer == null)
        {
            return;
        }
        GuiElementContainer container = base.SingleComposer.GetContainer("scroll-content");
        if (container == null || insetClipBounds == null)
        {
            return;
        }
        double absX = insetClipBounds.absX;
        double absY = insetClipBounds.absY;
        double outerWidth = insetClipBounds.OuterWidth;
        double outerHeight = insetClipBounds.OuterHeight;
        int num11 = 0;
        // Model list thumbnails are small flat pictures (cached on disk): always shown, whatever the
        // "Auto-render previews" setting says (that one is for the generator / import 3D previews).
        for (int i = 0; i < models.Count; i++)
        {
            if (num11 >= 2 || thumbJobsRunning >= MAX_THUMB_JOBS)
            {
                break;
            }
            ModelInfo modelInfo = models[i];
            if (!modelInfo.PreviewTried && modelInfo.StatsLoaded && !modelInfo.LoadFailed && (modelInfo.PreviewTexture == null || modelInfo.PreviewTexture.TextureId == 0))
            {
                double num12 = container.Bounds.absY + GuiElement.scaled(rowsStartYOffset) + (double)i * GuiElement.scaled(140.0);
                double num13 = GuiElement.scaled(126.0);
                double num14 = num12 + GuiElement.scaled(7.0);
                if (!(num14 + num13 < absY) && !(num14 > absY + outerHeight))
                {
                    num11++;
                    RequestThumbnail(modelInfo);
                }
            }
        }
        capi.Render.GlScissor((int)absX, (int)((double)capi.Render.FrameHeight - absY - outerHeight), (int)outerWidth, (int)outerHeight);
        capi.Render.GlScissorFlag(enable: true);
        for (int j = 0; j < models.Count; j++)
        {
            ModelInfo modelInfo2 = models[j];
            if (modelInfo2.PreviewTexture != null && modelInfo2.PreviewTexture.TextureId != 0)
            {
                double num15 = container.Bounds.absY + GuiElement.scaled(rowsStartYOffset) + (double)j * GuiElement.scaled(140.0);
                double num16 = GuiElement.scaled(126.0);
                double num17 = container.Bounds.absX + GuiElement.scaled(7.0);
                double num18 = num15 + GuiElement.scaled(7.0);
                if (!(num18 + num16 < absY) && !(num18 > absY + outerHeight))
                {
                    capi.Render.Render2DTexturePremultipliedAlpha(modelInfo2.PreviewTexture.TextureId, (float)num17, (float)num18, (float)num16, (float)num16);
                }
            }
        }
        PumpFolderThumbQueue();
        RenderFolderThumbs(container, absY, outerHeight);
        capi.Render.GlScissorFlag(enable: false);
    }

    public override void OnGuiOpened()
    {
        previewLifetime.Open(Environment.TickCount64);
        base.OnGuiOpened();
        pendingDeleteIdx = -1;
        generatorDeleteArmed = null;
        pendingDeleteName = null;
        lastModelsScroll = 0f;
        LoadGenerators();
        ScanFileList();
        if (currentTab == TAB_CATALOG)
        {
            LoadCatalog(again: false);
        }
        SetupDialog();
        if (bgTickId != 0)
        {
            capi.World.UnregisterGameTickListener(bgTickId);
        }
        bgTickId = capi.World.RegisterGameTickListener(BackgroundComputeTick, 50);
    }

    public override void OnGuiClosed()
    {
        CloseChoiceList();
        importDragging = genDragging = false;
        previewLifetime.Close(Environment.TickCount64);
        CloseCatalog();
        base.OnGuiClosed();
        if (bgTickId != 0)
        {
            capi.World.UnregisterGameTickListener(bgTickId);
            bgTickId = 0L;
        }
    }

    private void ReleasePreviews()
    {
        bool hadPreview = importPreviewShape != null || cachedImportStorage != null || importWork.Running ||
            generatorState.HasPreview || pixelState.HasPreview;
        genRenderOnDemand.Clear();
        importRenderOnDemandFor = null;
        // File writes have a separate lifetime and finish even when this window closes.
        importWork.Cancel();
        importBusy = importTexBusy = importTexDirty = false;
        if (!importSaving)
        {
            if (importReleased)
            {
                importPreviewTexture?.Dispose();
                importPreviewTexture = null;
            }
            else
            {
                InvalidateImportPreview(replacing: false);
                importLastBuiltFor = "";
            }
            importFailedFor = null;
        }
        generatorState.Release();
        pixelState.Release();
        importGpu?.Dispose();
        importGpu = null;
        if (hadPreview && !importSaving && !genBusy)
            previewLifetime.AfterRelease(() => MemoryRelease.CollectAfterPreview(capi, previewLifetime),
                importWork, generatorState.Generation, generatorState.Render, pixelState.Generation, pixelState.Render);
    }

    // The kind of camera (head-on along an axis, or the usual angle) last picked for each preview's model.
    private string importViewKind;

    /// <summary>
    /// Every preview starts head-on for a flat picture and at the usual angle for anything else.
    /// Only a change of that kind (or <paramref name="force"/>) moves the camera, so a model re-made with
    /// new settings keeps the angle the player turned it to.
    /// </summary>
    private static void ApplyAutoView(Vec3i dims, GpuModelView gpu, ref double yaw, ref double pitch, ref string kind, bool force)
    {
        if (dims == null)
        {
            return;
        }
        GpuModelView.FlatPictureView(dims.X, dims.Y, dims.Z, out double y, out double p);
        string k = y.ToString("R") + "|" + p.ToString("R");
        if (!force && k == kind)
        {
            return;
        }
        kind = k;
        yaw = y;
        pitch = p;
        if (gpu != null)
        {
            gpu.Yaw = y;
            gpu.Pitch = p;
        }
    }

    /// <summary>The graphics card view of the open tab's preview, when it has a model.</summary>
    private static void SyncPreviewCamera(GpuModelView gpu, ref double yaw, ref double pitch)
    {
        if (gpu.HasModel)
        {
            yaw = gpu.Yaw;
            pitch = gpu.Pitch;
        }
        else
        {
            gpu.Yaw = yaw;
            gpu.Pitch = pitch;
        }
    }

    private (GpuModelView view, ElementBounds box) ActiveGpuPreview()
    {
        if (currentTab == 2 && importGpu != null && importGpu.HasModel)
        {
            return (importGpu, importPreviewBoxBounds);
        }
        if (IsGeneratorTab && ActivePreview.Gpu != null && ActivePreview.Gpu.HasModel)
        {
            return (ActivePreview.Gpu, genPreviewBoxBounds);
        }
        return (null, null);
    }

    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (ModalPopupOpen)
        {
            return;
        }
        if (ChoiceMouseWheel(args))
        {
            return;
        }
        var (view, box) = ActiveGpuPreview();
        if (view != null && view.OnMouseWheel(args, box))
        {
            return;
        }
        base.OnMouseWheel(args);
    }

    public override void OnMouseDown(MouseEvent args)
    {
        if (ModalPopupOpen)
        {
            pressStartedHere = false;
            return;
        }
        pressStartedHere = true;
        pressWentToChoice = false;
        afterChoicePress = null;
        if (TitleIconMouseDown(args))
        {
            return;
        }
        if (ChoiceMouseDown(args))
        {
            // Its release must not also click the row under the list.
            pressWentToChoice = true;
            return;
        }
        var (gpu, gpuBox) = ActiveGpuPreview();
        if (gpu != null && gpu.OnMouseDown(args, gpuBox))
        {
            return;
        }
        // A saved preview keeps just its small picture. Only rebuild geometry on an explicit interaction.
        if (importReleased && currentTab == 2 && importPreviewBoxBounds != null && IsInside(importPreviewBoxBounds, args.X, args.Y))
        {
            importReleased = false;
            importRenderOnDemandFor = importLastBuiltFor;
            SetupDialog();
            args.Handled = true;
            return;
        }
        if (ActivePreview.Released && IsGeneratorTab && genPreviewBoxBounds != null && IsInside(genPreviewBoxBounds, args.X, args.Y))
        {
            ActivePreview.Released = false;
            if (GenRenderKey is string key) genRenderOnDemand.Add(key);
            InvalidateGeneratorPreview();
            SetupDialog();
            args.Handled = true;
            return;
        }
        // Auto-render off: a click on an empty preview box renders this model's preview.
        if (currentTab == 2 && importPreviewBoxBounds != null && IsInside(importPreviewBoxBounds, args.X, args.Y) && !ImportRenderAllowed && importPreviewShape != null)
        {
            importRenderOnDemandFor = importLastBuiltFor;
            RebuildImportTextureOnly();
            SetupDialog();
            args.Handled = true;
            return;
        }
        if (IsGeneratorTab && genPreviewBoxBounds != null && IsInside(genPreviewBoxBounds, args.X, args.Y) && !GenRenderAllowed && ActivePreview.Storage != null)
        {
            if (GenRenderKey is string key)
            {
                genRenderOnDemand.Add(key);
            }
            RebuildGeneratorTextureOnly();
            SetupDialog();
            args.Handled = true;
            return;
        }
        if (currentTab == 2 && importPreviewBoxBounds != null && IsInside(importPreviewBoxBounds, args.X, args.Y))
        {
            importDragging = true;
            importDragStartX = args.X;
            importDragStartY = args.Y;
            importDragStartYaw = importPreviewYaw;
            importDragStartPitch = importPreviewPitch;
            args.Handled = true;
        }
        else if (IsGeneratorTab && genPreviewBoxBounds != null && IsInside(genPreviewBoxBounds, args.X, args.Y))
        {
            genDragging = true;
            genDragStartX = args.X;
            genDragStartY = args.Y;
            genDragStartYaw = ActivePreview.Yaw;
            genDragStartPitch = ActivePreview.Pitch;
            args.Handled = true;
        }
        else
        {
            base.OnMouseDown(args);
        }
    }

    public override void OnMouseMove(MouseEvent args)
    {
        if (ModalPopupOpen)
        {
            return;
        }
        if (ChoiceMouseMove(args))
        {
            return;
        }
        if ((importGpu != null && importGpu.OnMouseMove(args, importPreviewBoxBounds)) || (ActivePreview.Gpu != null && ActivePreview.Gpu.OnMouseMove(args, genPreviewBoxBounds)))
        {
            return;
        }
        if (importDragging)
        {
            double num = (double)args.X - importDragStartX;
            double num2 = (double)args.Y - importDragStartY;
            importPreviewYaw = importDragStartYaw - num * (Math.PI / 300.0);
            importPreviewPitch = importDragStartPitch - num2 * (Math.PI / 300.0);
            ClampPitch(ref importPreviewPitch);
            long elapsedMilliseconds = capi.ElapsedMilliseconds;
            if (elapsedMilliseconds - importLastDragRebuildMs >= 33)
            {
                importLastDragRebuildMs = elapsedMilliseconds;
                RebuildImportTextureOnly();
            }
            args.Handled = true;
        }
        else if (genDragging)
        {
            double num3 = (double)args.X - genDragStartX;
            double num4 = (double)args.Y - genDragStartY;
            ActivePreview.Yaw = genDragStartYaw - num3 * (Math.PI / 300.0);
            ActivePreview.Pitch = genDragStartPitch - num4 * (Math.PI / 300.0);
            ClampPitch(ref ActivePreview.Pitch);
            long elapsedMilliseconds2 = capi.ElapsedMilliseconds;
            if (elapsedMilliseconds2 - genLastDragRebuildMs >= 33)
            {
                genLastDragRebuildMs = elapsedMilliseconds2;
                RebuildGeneratorTextureOnly();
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
        bool startedHere = pressStartedHere;
        pressStartedHere = false;
        if (ModalPopupOpen || !startedHere)
        {
            // The press began in the rename popup (text selection, Save/Cancel) — not a click on this window.
            return;
        }
        if (ChoiceMouseUp(args))
        {
            return;
        }
        if (pressWentToChoice)
        {
            pressWentToChoice = false;
            args.Handled = true;
            Action after = afterChoicePress;
            afterChoicePress = null;
            after?.Invoke();
            return;
        }
        if ((importGpu != null && importGpu.OnMouseUp(args)) || (ActivePreview.Gpu != null && ActivePreview.Gpu.OnMouseUp(args)))
        {
            return;
        }
        if (importDragging)
        {
            importDragging = false;
            RebuildImportTextureOnly();
            args.Handled = true;
            return;
        }
        if (genDragging)
        {
            genDragging = false;
            RebuildGeneratorTextureOnly();
            args.Handled = true;
            return;
        }
        if (currentTab == 0 && IsOpened() && base.SingleComposer != null && insetClipBounds != null)
        {
            GuiElementContainer container = base.SingleComposer.GetContainer("scroll-content");
            if (HeaderMouseUp(args))
            {
                args.Handled = true;
                return;
            }
            if (container != null && FolderMouseUp(args, container))
            {
                args.Handled = true;
                return;
            }
            // Rows scrolled under the pinned bar (or below the list) are not clickable.
            bool inList = args.Y >= insetClipBounds.absY && args.Y < insetClipBounds.absY + insetClipBounds.OuterHeight;
            if (container != null && inList)
            {
                double absY = insetClipBounds.absY;
                double outerHeight = insetClipBounds.OuterHeight;
                double num = GuiElement.scaled(126.0);
                double num2 = container.Bounds.absX + GuiElement.scaled(7.0);
                double num3 = container.Bounds.absX + GuiElement.scaled(ActionColX);
                double num4 = GuiElement.scaled(40.0);
                double num5 = GuiElement.scaled(140.0);
                for (int i = 0; i < models.Count; i++)
                {
                    if (!models[i].StatsLoaded)
                    {
                        continue;
                    }
                    double num6 = container.Bounds.absY + GuiElement.scaled(rowsStartYOffset) + (double)i * num5;
                    if (!(num6 + num5 < absY) && !(num6 > absY + outerHeight) && (double)args.X >= num3 && (double)args.X < num3 + num4 && (double)args.Y >= num6 && (double)args.Y < num6 + num5)
                    {
                        // Four icons: move (its list opens on the press), rename, publish, delete.
                        double mid = num6 + num5 / 2.0;
                        double step = GuiElement.scaled(ActionIconStep);
                        if ((double)args.Y < mid - step)
                        {
                        }
                        else if ((double)args.Y < mid)
                        {
                            OnRenameModel(i);
                        }
                        else if ((double)args.Y < mid + step)
                        {
                            OnPublishModel(i);
                        }
                        else
                        {
                            OnDeleteModel(i);
                        }
                        args.Handled = true;
                        return;
                    }
                }
                for (int j = 0; j < models.Count; j++)
                {
                    if (!models[j].StatsLoaded || models[j].LoadFailed)
                    {
                        continue;
                    }
                    double num7 = container.Bounds.absY + GuiElement.scaled(rowsStartYOffset) + (double)j * GuiElement.scaled(140.0);
                    double num8 = num7 + GuiElement.scaled(7.0);
                    if (!(num8 + num < absY) && !(num8 > absY + outerHeight) && (double)args.X >= num2 && (double)args.X < num2 + num && (double)args.Y >= num8 && (double)args.Y < num8 + num)
                    {
                        ModelInfo modelInfo = models[j];
                        {
                            OpenMaterialAssignment(j);
                            args.Handled = true;
                        }
                        return;
                    }
                }
            }
        }
        base.OnMouseUp(args);
    }

    private static void ClampPitch(ref double p)
    {
        if (p > 1.5207963267948965)
        {
            p = 1.5207963267948965;
        }
        if (p < -1.5207963267948965)
        {
            p = -1.5207963267948965;
        }
    }

    private static bool IsInside(ElementBounds b, double x, double y)
    {
        return x >= b.absX && x < b.absX + b.OuterWidth && y >= b.absY && y < b.absY + b.OuterHeight;
    }

    private static int StepPaletteColors(int current, int dir)
    {
        int num = 0;
        int num2 = Math.Abs(PALETTE_STEPS[0] - current);
        for (int i = 1; i < PALETTE_STEPS.Length; i++)
        {
            int num3 = Math.Abs(PALETTE_STEPS[i] - current);
            if (num3 < num2)
            {
                num2 = num3;
                num = i;
            }
        }
        int num4 = Math.Clamp(num + dir, 0, PALETTE_STEPS.Length - 1);
        return PALETTE_STEPS[num4];
    }

    // ------------------------------------------------------------------ layout helpers
    // Sizes come from the real text at the current GUI scale, so a longer translation moves the
    // layout instead of overlapping it. All results are in unscaled GUI pixels.

    private const double StepBtnW = 32.0;

    private const double StepGap = 4.0;

    private const double CtrlH = 28.0;

    private const double LabelGap = 14.0;

    /// <summary>Width of a field for a long text or an item name.</summary>
    private const double LongFieldW = 280.0;

    private static double GuiScale => Math.Max(0.0001, RuntimeEnv.GUIScale);

    /// <summary>Width of one line of text.</summary>
    internal static double TextW(CairoFont font, string text)
    {
        try
        {
            return font.GetTextExtents(text ?? "").XAdvance / GuiScale;
        }
        catch
        {
            return (text?.Length ?? 0) * 9.0;
        }
    }

    /// <summary>Height of <paramref name="text"/> wrapped to <paramref name="width"/>.</summary>
    private double TextH(CairoFont font, string text, double width)
    {
        try
        {
            return capi.Gui.Text.GetMultilineTextHeight(font, text ?? "", GuiElement.scaled(width), EnumLinebreakBehavior.Default) / GuiScale;
        }
        catch
        {
            return 18.0 * Math.Max(1.0, Math.Ceiling(TextW(font, text) / Math.Max(1.0, width)));
        }
    }

    /// <summary>Height of one line of <paramref name="font"/>.</summary>
    private double LineH(CairoFont font) => TextH(font, "Ag", 1000.0);

    /// <summary>
    /// Top for one line of <paramref name="font"/> so its letters sit in the middle of a control row at <paramref name="y"/>.
    /// The game cuts the text's position to whole pixels, the added half pixel turns that into rounding.
    /// </summary>
    private static double TextTop(CairoFont font, double y) => y + CtrlH / 2.0 + (0.5 - VanillaWidgets.CapMiddle(font)) / GuiScale;

    /// <summary>Cuts the end of <paramref name="text"/> with "…" so it fits on one line.</summary>
    internal static string Ellipsize(CairoFont font, string text, double maxWidth)
    {
        text ??= "";
        if (TextW(font, text) <= maxWidth)
        {
            return text;
        }
        int lo = 0, hi = text.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (TextW(font, text.Substring(0, mid).TrimEnd() + "…") <= maxWidth)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return text.Substring(0, lo).TrimEnd() + "…";
    }

    /// <summary>Adds wrapped text and returns the height it really takes.</summary>
    private double AddWrapped(GuiElementContainer area, string text, double x, double y, double width, CairoFont font, EnumTextOrientation orientation = EnumTextOrientation.Left)
    {
        double h = Math.Max(16.0, TextH(font, text, width));
        area.Add(new GuiElementStaticText(capi, text, orientation, ElementBounds.Fixed(x, y, width, h + 2.0), font));
        return h;
    }

    /// <summary>
    /// Under a voxel-limit message: a button that raises "Max voxels" to what this very model needs and makes it
    /// again. When that is not known (or is over the largest limit there is), a link-like button that opens the
    /// "Max voxels" input right here. Returns the height used (0 when not shown).
    /// </summary>
    private double AddVoxelLimitButton(GuiElementContainer area, string status, MemoryBudget.Job job, double x, double y, double width, bool center = false)
    {
        if (!GeneratorTools.MentionsVoxelLimit(status))
        {
            return 0.0;
        }
        ModSettings s = ModSettings.Instance;
        void Raise(long limit)
        {
            s.MaxImportVoxels = limit;
            s.Save(capi);
            // Both are made again with the new limit.
            ActivePreview.Signature = null;
            importFailedFor = null;
            SetupDialog();
        }
        long wanted = job?.VoxelsWanted ?? 0;
        if (wanted > s.MaxImportVoxels && wanted <= ModSettings.LargestVoxelLimit)
        {
            // (the message right above names the number; with it in the button a big one does not fit)
            string raise = Lang.L("Raise the limit", "Поднять лимит");
            double raiseW = Math.Min(width, ButtonW(raise, 200.0));
            area.Add(new FixedSizeTextButton(capi, raise, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
            {
                Raise(wanted);
                return true;
            }, ElementBounds.Fixed(center ? x + (width - raiseW) / 2.0 : x, y, raiseW, CtrlH), EnumButtonStyle.Small));
            return CtrlH + 10.0;
        }
        string text = string.Format(Lang.L("Change \"Max voxels\" (now {0:N0}) →", "Изменить «Макс. вокселей» (сейчас {0:N0}) →"), s.MaxImportVoxels);
        double linkW = Math.Min(width, ButtonW(text, 200.0));
        area.Add(new GuiElementTextButton(capi, text, CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.75, 1.0, 1.0 }), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.75, 0.88, 1.0, 1.0 }), delegate
        {
            OpenNumberInputPopup(Lang.T("Max voxels"), s.MaxImportVoxels, 1000.0, ModSettings.LargestVoxelLimit, isInt: true, v => Raise((long)v));
            return true;
        }, ElementBounds.Fixed(center ? x + (width - linkW) / 2.0 : x, y, linkW, 22.0), EnumButtonStyle.None));
        return 28.0;
    }

    /// <summary>Extra height a <c>centerTall</c> row label hangs below its control row; the caller adds it after the row step.</summary>
    private double rowLabelTrail;

    /// <summary>
    /// Row label left of the controls at <paramref name="ctrlX"/>. When it does not fit beside the control column
    /// it goes on its own line above the control instead (wrapping across the full width up to <paramref name="right"/>,
    /// default <paramref name="x"/> + 440), so the control column stays straight and nothing is cut. Returns how far
    /// the caller must move its control down (0 when the label fits beside it); the caller adds it to y first.
    /// </summary>
    private double AddRowLabel(GuiElementContainer area, string text, double x, double y, double ctrlX, CairoFont font, double right = 0.0, bool centerTall = false)
    {
        rowLabelTrail = 0.0;
        text ??= "";
        double w = Math.Max(20.0, ctrlX - LabelGap + 4.0 - x);
        double oneLine = LineH(font);
        if (TextW(font, text) <= w + 4.0)
        {
            area.Add(new GuiElementStaticText(capi, text, EnumTextOrientation.Left, ElementBounds.Fixed(x, TextTop(font, y), w + 8.0, oneLine + 2.0), font));
            return 0.0;
        }
        // Wrap inside the label column (our own line breaks: at spaces, and inside a too-long word after its
        // hyphens), up to five lines; the control is then centred on the label block.
        List<string> lines = WrapLabelLines(font, text, w - 2.0);
        if (lines != null && lines.Count <= 5)
        {
            text = string.Join("\n", lines);
            double hc = lines.Count * oneLine;
            {
                double extraC, topC;
                if (centerTall)
                {
                    // Control centred on the whole label block; what hangs below the control row is
                    // left in rowLabelTrail for the caller to add after its row step.
                    extraC = Math.Max(0.0, Math.Ceiling(hc / 2.0 - CtrlH / 2.0 + 2.0));
                    topC = y + extraC + CtrlH / 2.0 - hc / 2.0;
                    rowLabelTrail = Math.Max(0.0, Math.Ceiling(topC + hc + 6.0 - (y + extraC + 38.0)));
                }
                else if (hc <= CtrlH + 16.0)
                {
                    extraC = Math.Max(0.0, Math.Ceiling(hc / 2.0 - CtrlH / 2.0 + 2.0));
                    topC = y + extraC + CtrlH / 2.0 - hc / 2.0;
                }
                else
                {
                    extraC = Math.Ceiling(hc - CtrlH - 2.0);
                    topC = y + 2.0;
                }
                area.Add(new GuiElementStaticText(capi, text, EnumTextOrientation.Left, ElementBounds.Fixed(x, topC, w + 4.0, hc + 4.0), font));
                return extraC;
            }
        }
        // Otherwise the label takes its own line above the control, across the full width.
        double fullW = (right > x ? right : x + 440.0) - x;
        double h = TextH(font, text, fullW);
        area.Add(new GuiElementStaticText(capi, text, EnumTextOrientation.Left, ElementBounds.Fixed(x, y + 2.0, fullW, h + 4.0), font));
        return Math.Ceiling(h + 6.0);
    }

    /// <summary>
    /// Greedy word wrap of <paramref name="text"/> to <paramref name="maxW"/>: breaks at spaces, and a word wider than
    /// the line also after its hyphens ("длинный-|короткий"). Null when a piece still does not fit (the game's own
    /// wrapper would then tear it mid-word and drop letters).
    /// </summary>
    private static List<string> WrapLabelLines(CairoFont font, string text, double maxW)
    {
        // Pieces: (text, joined to the previous piece without a space).
        List<(string piece, bool glued)> pieces = new List<(string, bool)>();
        foreach (string word in text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (TextW(font, word) <= maxW || word.IndexOf('-') <= 0)
            {
                pieces.Add((word, false));
                continue;
            }
            int start = 0;
            bool first = true;
            for (int i = 0; i < word.Length; i++)
            {
                if (word[i] == '-' && i > start && i < word.Length - 1)
                {
                    pieces.Add((word.Substring(start, i + 1 - start), !first));
                    first = false;
                    start = i + 1;
                }
            }
            pieces.Add((word.Substring(start), !first));
        }
        List<string> lines = new List<string>();
        string line = "";
        foreach (var (piece, glued) in pieces)
        {
            if (TextW(font, piece) > maxW)
            {
                return null;
            }
            string candidate = line.Length == 0 ? piece : (glued ? line + piece : line + " " + piece);
            if (line.Length == 0 || TextW(font, candidate) <= maxW)
            {
                line = candidate;
            }
            else
            {
                lines.Add(line);
                line = piece;
            }
        }
        if (line.Length > 0)
        {
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>
    /// X where a group of label + control rows puts its controls: right after the longest label,
    /// but never so far right that <paramref name="widestControl"/> would not fit before <paramref name="right"/>.
    /// </summary>
    private static double ControlColumn(double x, double right, double widestControl, params (string text, CairoFont font, double indent)[] labels)
    {
        double longest = 0.0;
        foreach (var (text, font, indent) in labels)
        {
            longest = Math.Max(longest, indent + TextW(font, text));
        }
        double maxLabel = Math.Max(60.0, right - x - LabelGap - widestControl);
        return Math.Ceiling(x + Math.Min(longest, maxLabel) + LabelGap);
    }

    /// <summary>X of a control that stands right after its own label (the usual place in a settings list: the two read as one).</summary>
    private static double InlineX(string label, CairoFont font, double x)
    {
        return ControlColumn(x, TabRight, 260.0, (label, font, 0.0));
    }

    /// <summary>X of something <paramref name="w"/> wide in the middle of a field.</summary>
    private static double MiddleX(double fieldX, double fieldW, double w)
    {
        return fieldX + Math.Max(0.0, Math.Floor((fieldW - w) / 2.0));
    }

    /// <summary>Font for the chosen name in a list box: a long name is drawn smaller (down to 0.7) so it fits whole; only what is longer still gets "…".</summary>
    private static CairoFont ChoiceFontFor(CairoFont font, string text, double maxWidth)
    {
        double w = TextW(font, text ?? "");
        if (w <= maxWidth)
        {
            return font;
        }
        // in small steps: glyph widths are hinted and do not shrink exactly with the size
        CairoFont small = font;
        for (double k = Math.Min(0.96, maxWidth / w); ; k -= 0.03)
        {
            small = font.Clone();
            small.UnscaledFontsize = font.UnscaledFontsize * Math.Max(0.7, k);
            if (k <= 0.7 || TextW(small, text) <= maxWidth)
            {
                return small;
            }
        }
    }

    /// <summary>Place of the chosen name in a list box: the middle of the box, or left of its ▾ mark when the name is too long for that.</summary>
    private ElementBounds ChoiceTextBounds(CairoFont font, string text, double x, double y, double w)
    {
        bool fits = TextW(font, text ?? "") <= w - 56.0;
        return ElementBounds.Fixed(x + 4.0, TextTop(font, y), w - (fits ? 8.0 : 24.0), LineH(font) + 2.0);
    }

    private static CairoFont ValueFont => CairoFont.ButtonText().WithWeight(FontWeight.Bold);

    /// <summary>Width of the value box of a "- value +" control that fits every sample.</summary>
    private static double ValueBoxW(params string[] samples)
    {
        double w = 48.0;
        foreach (string s in samples)
        {
            w = Math.Max(w, TextW(ValueFont, s) + 22.0);
        }
        return Math.Ceiling(w);
    }

    private static double StepperW(double valueW)
    {
        return StepBtnW * 2.0 + StepGap * 2.0 + valueW;
    }

    /// <summary>Adds "- value +"; returns its width.</summary>
    private double AddStepper(GuiElementContainer area, double x, double y, double valueW, string value, ActionConsumable minus, ActionConsumable edit, ActionConsumable plus)
    {
        area.Add(new FixedSizeTextButton(capi, "-", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), minus, ElementBounds.Fixed(x, y, StepBtnW, CtrlH), EnumButtonStyle.Small));
        area.Add(new FixedSizeTextButton(capi, value, ValueFont, CairoFont.ButtonPressedText().WithWeight(FontWeight.Bold), edit, ElementBounds.Fixed(x + StepBtnW + StepGap, y, valueW, CtrlH), EnumButtonStyle.Small));
        area.Add(new FixedSizeTextButton(capi, "+", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), plus, ElementBounds.Fixed(x + StepBtnW + StepGap * 2.0 + valueW, y, StepBtnW, CtrlH), EnumButtonStyle.Small));
        return StepperW(valueW);
    }

    /// <summary>Width of an ON/OFF button in the current language.</summary>
    internal static double ToggleW()
    {
        return Math.Ceiling(Math.Max(55.0, Math.Max(TextW(CairoFont.ButtonText(), Lang.T("ON")), TextW(CairoFont.ButtonText(), Lang.T("OFF"))) + 22.0));
    }

    private void AddToggle(GuiElementContainer area, double x, double y, bool on, ActionConsumable onClick)
    {
        area.Add(new FixedSizeTextButton(capi, on ? Lang.T("ON") : Lang.T("OFF"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), onClick, ElementBounds.Fixed(x, y, ToggleW(), CtrlH), EnumButtonStyle.Small));
    }

    /// <summary>Button width that fits its caption (at least <paramref name="min"/>).</summary>
    private static double ButtonW(string text, double min)
    {
        return Math.Ceiling(Math.Max(min, TextW(CairoFont.ButtonText(), text) + 28.0));
    }

    /// <summary>Model list row width: fills the list area up to the scrollbar.</summary>
    private const double ModelRowW = 810.0;

    /// <summary>Left edge of the rename / delete icon column in a model row.</summary>
    private const double ActionColX = ModelRowW - 40.0;

    /// <summary>
    /// Fits <paramref name="name"/> + <paramref name="suffix"/> into <paramref name="maxWidth"/>
    /// (unscaled px), cutting the middle so both the start and the end of the name stay visible.
    /// </summary>
    private static string FitName(CairoFont font, string name, string suffix, double maxWidth)
    {
        name ??= "";
        try
        {
            double limit = GuiElement.scaled(maxWidth);
            if (font.GetTextExtents(name + suffix).XAdvance <= limit)
            {
                return name + suffix;
            }
            string Cut(int keep)
            {
                int head = (keep * 3 + 4) / 5;
                return name.Substring(0, head) + "…" + name.Substring(name.Length - (keep - head)) + suffix;
            }
            int lo = 0, hi = name.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (font.GetTextExtents(Cut(mid)).XAdvance <= limit)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return Cut(lo);
        }
        catch
        {
            return TruncateName(name, 40) + suffix;
        }
    }

    private static string TruncateName(string name, int maxChars = 12)
    {
        if (string.IsNullOrEmpty(name) || name.Length <= maxChars)
        {
            return name;
        }
        if (maxChars <= 3)
        {
            return new string('.', maxChars);
        }
        return name.Substring(0, maxChars) + "...";
    }

    private static void RoundRect(Context ctx, double x, double y, double w, double h, double r)
    {
        ctx.NewPath();
        ctx.Arc(x + w - r, y + r, r, -Math.PI / 2.0, 0.0);
        ctx.Arc(x + w - r, y + h - r, r, 0.0, Math.PI / 2.0);
        ctx.Arc(x + r, y + h - r, r, Math.PI / 2.0, Math.PI);
        ctx.Arc(x + r, y + r, r, Math.PI, 4.71238898038469);
        ctx.ClosePath();
    }

    public override void Dispose()
    {
        previewLifetime.Dispose();
        importGpu?.Dispose();
        generatorState.Release();
        pixelState.Release();
        if (bgTickId != 0)
        {
            capi.World.UnregisterGameTickListener(bgTickId);
        }
        foreach (ModelInfo model in allModels)
        {
            model.PreviewTexture?.Dispose();
        }
        importWork.Cancel();
        catalogDisposed = true;
        CloseCatalog();
        DisposeFolderThumbs();
        importPreviewTexture?.Dispose();
        DisposeChoiceTextures();
        choiceListBg?.Dispose();
        choiceHoverTex?.Dispose();
        choiceScrollbar?.Dispose();
        choiceScrollbar = null;
        base.Dispose();
    }
}
