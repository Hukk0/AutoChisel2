using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

public class ModSettings
{
    private static ModSettings _instance;

    /// <summary>In singleplayer the integrated server sets the real limit, the lag pause guards it.</summary>
    public const int MaxChiselOpsSP = 10000;

    /// <summary>Multiplayer limits while <see cref="ServerSpeedUnlocked"/> is off: speeds servers normally accept.</summary>
    public const int SafeChiselOpsMP = 40;

    public const int SafeBreakMP = 4;

    public const int SafePlaceMP = 4;

    /// <summary>Limit of every multiplayer speed while <see cref="ServerSpeedUnlocked"/> is on.</summary>
    public const int MaxUnlockedMP = 10000;

    public const int MaxBreakSP = 10000;

    /// <summary>
    /// Multiplayer speeds may go above the safe limits. The unlocked speeds are stored apart from the safe ones,
    /// so switching off goes straight back to the safe speeds. Switching on raises nothing by itself: they start at
    /// the safe values and keep whatever the player sets.
    /// </summary>
    public bool ServerSpeedUnlocked { get; set; } = false;

    public int UnlockedChiselOpsMP { get; set; } = SafeChiselOpsMP;

    public int UnlockedBreakMP { get; set; } = SafeBreakMP;

    public int UnlockedPlaceMP { get; set; } = SafePlaceMP;

    /// <summary>Chisel packets per second for the current kind of game, with the unlock applied.</summary>
    public int ChiselRate(bool singlePlayer) => Math.Max(1, singlePlayer ? ChiselOpsPerSecondSP : ServerSpeedUnlocked ? UnlockedChiselOpsMP : ChiselOpsPerSecondMP);

    /// <summary>Broken blocks per second for the current kind of game, with the unlock applied.</summary>
    public int BreakRate(bool singlePlayer) => Math.Max(1, singlePlayer ? BreakPerSecondSP : ServerSpeedUnlocked ? UnlockedBreakMP : BreakPerSecondMP);

    /// <summary>Placed blocks per second for the current kind of game, with the unlock applied.</summary>
    public int PlaceRate(bool singlePlayer) => Math.Max(1, singlePlayer ? PlacePerSecondSP : ServerSpeedUnlocked ? UnlockedPlaceMP : PlacePerSecondMP);

    /// <summary>Chisel packets sent per second.</summary>
    public int ChiselOpsPerSecondSP { get; set; } = 1000;

    public int ChiselOpsPerSecondMP { get; set; } = SafeChiselOpsMP;

    /// <summary>Break the blocks inside the model's box that are not part of the model before chiselling.</summary>
    public bool BreakExtraBlocks { get; set; } = true;

    /// <summary>
    /// A block the tool in hand is too weak for is first made a chisel block (when the chisel and the server's
    /// settings allow it), then broken as a chisel block.
    /// </summary>
    public bool BreakChiselTooHard { get; set; } = false;

    /// <summary>Blocks broken per second.</summary>
    public int BreakPerSecondSP { get; set; } = 1000;

    public int BreakPerSecondMP { get; set; } = SafeBreakMP;

    /// <summary>Breaking and chiselling pause while the server has been silent longer than this (ms).</summary>
    public int LagPauseMs { get; set; } = 300;

    /// <summary>Reach while <see cref="ServerSpeedUnlocked"/> is off: at most the vanilla survival picking range.</summary>
    public const float SafeReach = 4.5f;

    /// <summary>Limit of the reach while <see cref="ServerSpeedUnlocked"/> is on.</summary>
    public const float MaxUnlockedReach = 300f;

    public float ReachDistance { get; set; } = SafeReach;

    /// <summary>Reach while <see cref="ServerSpeedUnlocked"/> is on, stored apart like the unlocked speeds.</summary>
    public float UnlockedReachDistance { get; set; } = SafeReach;

    /// <summary>Reach in blocks with the server limit applied (in every game: the server checks chisel packets in singleplayer too).</summary>
    [JsonIgnore]
    public float Reach => ServerSpeedUnlocked ? UnlockedReachDistance : ReachDistance;

    /// <summary>Voxel-shift mode: how many voxels one arrow press moves the model.</summary>
    public int VoxelShiftStep { get; set; } = 1;

    public const int MaxVoxelShiftStep = 256;

    /// <summary>16384³: the largest model (1024 blocks per side).</summary>
    public const long LargestVoxelLimit = 4398046511104L;

    /// <summary>Copy mode: how many blocks the + and − buttons of the top bar move a side of the selection.</summary>
    public int CopyResizeStep { get; set; } = 1;

    public const int MaxCopyResizeStep = 256;

    public Lang.Language Language { get; set; } = Lang.Language.English;

    public bool AutoLoadPreviews { get; set; } = true;

    /// <summary>Previews of models with chosen blocks show the blocks' textures instead of their flat colours (button on the preview).</summary>
    public bool PreviewBlockTextures { get; set; } = false;

    /// <summary>Order of the editor's palette: 0 = as in the model, 1 = by hue, 2 = by brightness.</summary>
    public int EditorPaletteOrder { get; set; } = 0;

    /// <summary>Another online catalog of models: an https address, or a folder on this computer (null = the mod's own catalog).</summary>
    public string CatalogUrl { get; set; }

    /// <summary>Another service that takes models for the catalog (null = the mod's own).</summary>
    public string CatalogUploadUrl { get; set; }

    /// <summary>The author's name last used when a model was published (null = the player's name is offered).</summary>
    public string PublishAuthor { get; set; }

    /// <summary>How colours find their blocks in every tool (palettes, inventory, pixel art, mesh import, schematics).</summary>
    public ColorMatchMode ColorMatch { get; set; } = ColorMatchMode.AutoChisel;

    /// <summary>Palettes may pick creative blocks in survival too (servers where they can be got).</summary>
    public bool CreativeBlocksInSurvival { get; set; } = false;

    /// <summary>Mesh import: block palette the model's colours are matched to (null = keep the model's colours).</summary>
    public string ImportPaletteKey { get; set; }

    /// <summary>Copy mode: regular full-cube blocks are copied as full chisel blocks of their material.</summary>
    public bool CopyRegularBlocks { get; set; } = false;

    /// <summary>Copy mode: every save gets a random readable name (amber-fox-…) instead of the typed one.</summary>
    public bool CopyRandomName { get; set; } = false;

    /// <summary>Copy mode saves a WorldEdit schematic (.json in VintagestoryData/WorldEdit) instead of a .vox model.</summary>
    public bool CopyAsWorldEdit { get; set; } = false;

    public long MaxImportVoxels { get; set; } = 300000L;

    /// <summary>Hologram shows every face (far to near) instead of only the nearest ones.</summary>
    public bool HologramSeeThrough { get; set; } = false;

    // ---- builder (places whole blocks before chiselling, or on its own)

    /// <summary>Start runs the builder: one block of the main material is placed at every model position.</summary>
    public bool BuilderEnabled { get; set; } = false;

    /// <summary>After the builder is done the chisel phase starts (off = build only).</summary>
    public bool BuilderThenChisel { get; set; } = true;

    /// <summary>
    /// Cut chisel blocks, and ones of several materials, count as the material they hold: the builder places
    /// them when no whole block is left, and the chisel phase adds them to a block (all their materials come along).
    /// </summary>
    public bool UseMixedChiselBlocks { get; set; } = false;

    /// <summary>
    /// Survival: a material that must face another way than the carried one (planks we, slab east…) is asked for, so
    /// the pattern stays as in the model. Off = the carried turn is used.
    /// </summary>
    public bool ExactMaterialTurn { get; set; } = true;

    /// <summary>The builder also places blocks the chisel cannot work with (stairs, doors, glass panes…).</summary>
    public bool BuilderPlaceNonChisel { get; set; } = false;

    /// <summary>
    /// Positions without an assigned material (unassigned colours) get the model's most common material.
    /// Off by default.
    /// </summary>
    public bool BuilderFillUnassigned { get; set; } = false;

    /// <summary>The block projection shows the model's chisel shapes (like Schematica's "chisel form") instead of whole blocks.</summary>
    public bool ProjectionChiselShapes { get; set; } = false;

    /// <summary>
    /// While chiselling, a chisel worn down to <see cref="RepairStartPercent"/> is repaired with fire clay in the
    /// crafting grid until it is back at <see cref="RepairStopPercent"/> (or the clay runs out). Without fire clay
    /// the repair is skipped and chiselling goes on.
    /// </summary>
    public bool RepairChisel { get; set; } = false;

    /// <summary>The repair starts at this durability, in percent.</summary>
    public int RepairStartPercent { get; set; } = 20;

    /// <summary>…and ends at this one.</summary>
    public int RepairStopPercent { get; set; } = 80;

    public const int MaxRepairStartPercent = 90;

    /// <summary>Each clay takes away half of the wear: a full chisel is never reached.</summary>
    public const int MaxRepairStopPercent = 95;

    public const int RepairMinGapPercent = 5;

    /// <summary>
    /// Chiselling pauses instead of wearing the chisel to breaking. With <see cref="RepairChisel"/>: at 20 % (or
    /// <see cref="RepairStartPercent"/> when that is lower) when
    /// the repair isn't possible (no fire clay, busy crafting grid, a chisel the clay recipe doesn't take).
    /// Without it: at 5 % left (at least about a second of chiselling). Goes on by itself once fixed.
    /// </summary>
    public bool RepairChiselProtect { get; set; } = true;

    /// <summary>
    /// Shared build: the model is cut into this many equal parts, bottom first (1 = no sharing), and breaking,
    /// building and chiselling here only touch part <see cref="SharePart"/>. Each player loads the same model at
    /// the same place and takes another part.
    /// </summary>
    public int ShareParts { get; set; } = 1;

    /// <summary>This player's part, 1 = the bottom one.</summary>
    public int SharePart { get; set; } = 1;

    /// <summary>The parts have equal numbers of blocks instead of equal heights.</summary>
    public bool ShareByBlocks { get; set; } = false;

    /// <summary>Building and chiselling go from the top layer down instead of from the bottom up.</summary>
    public bool BuildTopDown { get; set; } = false;

    public const int MaxShareParts = 16;

    /// <summary>Blocks per second the builder places.</summary>
    public int PlacePerSecondSP { get; set; } = 1000;

    public int PlacePerSecondMP { get; set; } = SafePlaceMP;

    public const int MaxPlaceSP = 10000;

    /// <summary>Key of the material palette used by "Auto: palette" (Chisel Wizard format).</summary>
    public string PaletteKey { get; set; } = "bettersurv";

    /// <summary>
    /// The Colours window's palette list choice per model: "@own" (default), "@inventory" or a palette key.
    /// A model without an entry shows "@own".
    /// </summary>
    public Dictionary<string, string> ColoursSourceByModel { get; set; } = new Dictionary<string, string>();

    /// <summary>JSON import: blocks that are not chisel blocks or plain cubes (stairs, doors…) are kept as full cubes.</summary>
    public bool ImportAllBlocks { get; set; } = true;

    /// <summary>JSON export: a block made of one material without cuts is written as a plain block.</summary>
    public bool ExportFullAsPlain { get; set; } = true;

    /// <summary>Saved settings per generator (key: generator name; value: parameter id → value as text).
    /// Applied when that generator is opened; the reset button removes the entry.</summary>
    public Dictionary<string, Dictionary<string, string>> GeneratorPresets { get; set; } = new Dictionary<string, Dictionary<string, string>>();

    public static ModSettings Instance
    {
        get
        {
            if (_instance == null)
            {
                _instance = Load();
            }
            return _instance;
        }
    }

    private static string FilePath => Path.Combine(ModPaths.Root, "settings.json");

    private static ModSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string value = File.ReadAllText(FilePath);
                ModSettings modSettings = JsonConvert.DeserializeObject<ModSettings>(value);
                if (modSettings != null)
                {
                    return Clamp(modSettings);
                }
            }
        }
        catch
        {
        }
        return new ModSettings();
    }

    public void Save(ICoreClientAPI capi = null)
    {
        try
        {
            Clamp(this);
            Directory.CreateDirectory(ModPaths.Root);
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(this, Formatting.Indented));
        }
        catch (Exception ex)
        {
            capi?.Logger.Warning("[AutoChisel] Failed to save settings: " + ex.Message);
        }
    }

    private static ModSettings Clamp(ModSettings s)
    {
        s.ChiselOpsPerSecondSP = Math.Clamp(s.ChiselOpsPerSecondSP, 1, MaxChiselOpsSP);
        s.ChiselOpsPerSecondMP = Math.Clamp(s.ChiselOpsPerSecondMP, 1, SafeChiselOpsMP);
        s.BreakPerSecondSP = Math.Clamp(s.BreakPerSecondSP, 1, MaxBreakSP);
        s.BreakPerSecondMP = Math.Clamp(s.BreakPerSecondMP, 1, SafeBreakMP);
        s.LagPauseMs = Math.Clamp(s.LagPauseMs, 100, 5000);
        s.PlacePerSecondSP = Math.Clamp(s.PlacePerSecondSP, 1, MaxPlaceSP);
        s.PlacePerSecondMP = Math.Clamp(s.PlacePerSecondMP, 1, SafePlaceMP);
        s.UnlockedChiselOpsMP = Math.Clamp(s.UnlockedChiselOpsMP, 1, MaxUnlockedMP);
        s.UnlockedBreakMP = Math.Clamp(s.UnlockedBreakMP, 1, MaxUnlockedMP);
        s.UnlockedPlaceMP = Math.Clamp(s.UnlockedPlaceMP, 1, MaxUnlockedMP);
        s.VoxelShiftStep = Math.Clamp(s.VoxelShiftStep, 1, MaxVoxelShiftStep);
        s.CopyResizeStep = Math.Clamp(s.CopyResizeStep, 1, MaxCopyResizeStep);
        s.ShareParts = Math.Clamp(s.ShareParts, 1, MaxShareParts);
        s.SharePart = Math.Clamp(s.SharePart, 1, s.ShareParts);
        s.RepairStartPercent = Math.Clamp(s.RepairStartPercent, 1, MaxRepairStartPercent);
        s.RepairStopPercent = Math.Clamp(s.RepairStopPercent, s.RepairStartPercent + RepairMinGapPercent, MaxRepairStopPercent);
        // Settings from before the limit had one reach up to 300: a larger one moves to the unlocked reach.
        if (s.ReachDistance > SafeReach && s.UnlockedReachDistance <= SafeReach)
        {
            s.UnlockedReachDistance = s.ReachDistance;
        }
        s.ReachDistance = Math.Clamp(s.ReachDistance, 1f, SafeReach);
        s.UnlockedReachDistance = Math.Clamp(s.UnlockedReachDistance, 1f, MaxUnlockedReach);
        if (s.MaxImportVoxels < 1000)
        {
            s.MaxImportVoxels = 1000L;
        }
        if (s.MaxImportVoxels > LargestVoxelLimit)
        {
            s.MaxImportVoxels = LargestVoxelLimit;
        }
        return s;
    }
}