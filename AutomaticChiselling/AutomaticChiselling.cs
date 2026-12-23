using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

public class AutomaticChiselling : ModSystem
{
    private ICoreClientAPI capi;

    private VoxelsStorage storage;

    private ChiselConveyor conveyor;

    private ProgressHud progressHud;

    private ModelBrowserDialog browserDialog;

    private HologramRenderer hologram;

    private bool previewMode = false;

    private ModelAllign allign = ModelAllign.Center;

    private Vec3i blocksOffset = new Vec3i(0, 0, 0);

    private Vec3i voxelsOffset = new Vec3i(0, 0, 0);

    private bool voxelShiftMode = false;

    private bool carveMode = false;

    private bool additiveOverlay = false;

    private CopyModeManager copyMode;

    private CopyModeHud copyHud;

    // ---- builder: places whole blocks before the chisel phase (or on its own)
    private BlockBuilder builder;

    private BlockProjectionRenderer blockProjection;

    /// <summary>Plan of the last start / projection (main materials per position, chisel mapping).</summary>
    private BuildPlan currentPlan;

    private readonly JobToken planToken = new JobToken();

    /// <summary>Own token, so showing the projection does not cancel the highlight refresh.</summary>
    private readonly JobToken projectionToken = new JobToken();

    private bool BuilderBusy => builder != null && builder.IsActive;

    private bool AnyRunActive => (conveyor != null && conveyor.ChisellingActive()) || BuilderBusy;

    private long lastCopyRmbMs = 0L;

    private long lastCopyLmbMs = 0L;

    private const long COPY_CLICK_COOLDOWN_MS = 250L;

    private static int hLMDID = 500;

    private static int hLMBID = 501;

    private int CarveState => carveMode ? ((!additiveOverlay) ? 1 : 2) : 0;

    public override void StartClientSide(ICoreClientAPI api)
    {
        capi = api;
        // The static caches are keyed by block id, which another world numbers differently.
        WorldCaches.Clear();
        Patchs.PatchAll(capi);
        progressHud = new ProgressHud(capi);
        progressHud.OnStartClicked = OnHudStart;
        progressHud.OnPauseClicked = OnHudPause;
        progressHud.OnStopClicked = OnHudStop;        progressHud.OnCenterToggleClicked = OnHudCenterToggle;
        progressHud.OnVoxelShiftToggleClicked = OnHudVoxelShiftToggle;
        progressHud.OnCarveToggleClicked = OnHudCarveToggle;
        progressHud.OnMirrorHToggleClicked = OnHudMirrorHToggle;
        progressHud.OnMirrorVToggleClicked = OnHudMirrorVToggle;
        progressHud.OnCoordsClicked = OnHudCoords;
        progressHud.IsVoxelShiftOn = () => voxelShiftMode;
        progressHud.IsMirrorHOn = () => storage != null && storage.GetMirrorHAxis() != 0;
        progressHud.IsMirrorVOn = () => storage != null && storage.GetMirrorVert();
        progressHud.IsSeeThroughOn = () => hologram?.SeeThrough == true;
        browserDialog =new ModelBrowserDialog(capi, OnModelSelectedFromBrowser, OnGeneratedModel);
        browserDialog.OnStartCopyMode = OnStartCopyModeRequested;
        browserDialog.OnLoadStarted = StartLoadProgress;
        browserDialog.OnLoadFinished = StopLoadProgress;
        browserDialog.OnModelRenamed = delegate (string oldName, string newName)
        {
            MaterialRulesStore.Rename(oldName, newName);
            OriginalMaterials.Rename(oldName, newName);
            if (storage != null && storage.GetFileName() == oldName)
            {
                storage.SetFileName(newName);
            }
        };
        browserDialog.GetActiveStorage = () => storage;
        browserDialog.IsRunActive = () => AnyRunActive;
        browserDialog.OnMaterialRulesChanged = OnMaterialRulesChanged;
        browserDialog.OnToggleBlockProjection = ToggleBlockProjection;
        browserDialog.IsBlockProjectionVisible = () => blockProjection != null && blockProjection.Visible;
        browserDialog.OnProjectionModeChanged = OnProjectionModeChanged;
        browserDialog.OnModelImported = delegate (VoxelsStorage imported, MaterialMapping mapping)
        {
            ApplyLoadedModel(imported, mapping);
        };
        builder = new BlockBuilder(capi);
        builder.OnProgressChanged += OnBuilderProgress;
        builder.OnCompleted += OnBuilderCompleted;
        builder.OnReachStateChanged += OnReachStateChanged;
        builder.OnMaterialMissingChanged += OnMaterialMissing;
        // Loose rock guard (builder and chisel phase): no chisel or hammer to go on with.
        RockGuard.MissingChanged += OnRockGuardMissing;
        builder.OnServerLagChanged += OnServerLag;
        builder.OnPositionDone += delegate (BlockPos p)
        {
            blockProjection?.Remove(p);
        };
        blockProjection = new BlockProjectionRenderer(capi);
        hologram = new HologramRenderer(capi);
        hologram.SeeThrough = ModSettings.Instance.HologramSeeThrough;
        progressHud.OnSeeThroughToggleClicked = delegate
        {
            hologram.SeeThrough = !hologram.SeeThrough;
            ModSettings.Instance.HologramSeeThrough = hologram.SeeThrough;
            ModSettings.Instance.Save(capi);
        };
        copyMode = new CopyModeManager(capi);
        copyHud = new CopyModeHud(capi);
        copyHud.OnSaveClicked = OnCopyHudSave;
        copyHud.OnCancelClicked = OnCopyHudCancel;
        copyHud.OnResizeClicked = OnCopyHudResize;
        copyMode.OnStateChanged += delegate
        {
            if (copyMode.State == CopyModeState.Inactive)
            {
                copyHud.Hide();
                EndCopying();
            }
            else
            {
                copyHud.Update(copyMode.State, copyMode.SelectionBlockCount);
            }
        };
        capi.Event.ReloadShader += delegate
        {
            IShaderProgram shaderProgram = HologramShader.Register(capi);
            hologram.SetShader(shaderProgram);
            return shaderProgram != null;
        };
        capi.Input.InWorldAction += OnInWorldAction;
        capi.Event.LevelFinalize += TryAutoRestore;
        capi.Input.RegisterHotKey("autochisel_browser", "Auto Chisel 2: Open Model Browser", GlKeys.Z, HotkeyType.GUIOrOtherControls, altPressed: false, ctrlPressed: false, shiftPressed: true);
        capi.Input.SetHotKeyHandler("autochisel_browser", OnToggleBrowser);
        capi.Input.RegisterHotKey("autochisel_rotatecw", "Auto Chisel 2: Rotate Y-axis CW", GlKeys.Right, HotkeyType.GUIOrOtherControls);
        capi.Input.RegisterHotKey("autochisel_rotateccw", "Auto Chisel 2: Rotate Y-axis CCW", GlKeys.Left, HotkeyType.GUIOrOtherControls);
        capi.Input.RegisterHotKey("autochisel_tiltup", "Auto Chisel 2: Tilt X-axis Up", GlKeys.Up, HotkeyType.GUIOrOtherControls);
        capi.Input.RegisterHotKey("autochisel_tiltdown", "Auto Chisel 2: Tilt X-axis Down", GlKeys.Down, HotkeyType.GUIOrOtherControls);
        capi.Input.RegisterHotKey("autochisel_rollcw", "Auto Chisel 2: Roll Z-axis CW", GlKeys.Right, HotkeyType.GUIOrOtherControls, altPressed: false, ctrlPressed: false, shiftPressed: true);
        capi.Input.RegisterHotKey("autochisel_rollccw", "Auto Chisel 2: Roll Z-axis CCW", GlKeys.Left, HotkeyType.GUIOrOtherControls, altPressed: false, ctrlPressed: false, shiftPressed: true);
        capi.Input.SetHotKeyHandler("autochisel_rotatecw", OnRotateCW);
        capi.Input.SetHotKeyHandler("autochisel_rotateccw", OnRotateCCW);
        capi.Input.SetHotKeyHandler("autochisel_tiltup", OnTiltUp);
        capi.Input.SetHotKeyHandler("autochisel_tiltdown", OnTiltDown);
        capi.Input.SetHotKeyHandler("autochisel_rollcw", OnRollCW);
        capi.Input.SetHotKeyHandler("autochisel_rollccw", OnRollCCW);
    }

    private void OnInWorldAction(EnumEntityAction action, bool on, ref EnumHandling handling)
    {
        if (!on || AnyRunActive)
        {
            return;
        }
        ItemSlot activeHotbarSlot = capi.World.Player.InventoryManager.ActiveHotbarSlot;
        if (activeHotbarSlot == null || !activeHotbarSlot.Empty)
        {
            return;
        }
        BlockSelection blockSelection = capi.World.Player.Entity.BlockSelection;
        // A hologram placed by coordinates may be far away, with no block under the cursor: LMB confirms it anyway.
        if (blockSelection == null && action == EnumEntityAction.LeftMouseDown && previewMode && storage != null
            && (copyMode == null || copyMode.State == CopyModeState.Inactive))
        {
            ConfirmPlacement();
            handling = EnumHandling.PreventDefault;
            return;
        }
        if (blockSelection == null)
        {
            return;
        }
        if (copyMode != null && copyMode.State != CopyModeState.Inactive)
        {
            long elapsedMilliseconds = capi.ElapsedMilliseconds;
            switch (action)
            {
                case EnumEntityAction.RightMouseDown:
                    handling = EnumHandling.PreventDefault;
                    if (elapsedMilliseconds - lastCopyRmbMs >= 250)
                    {
                        lastCopyRmbMs = elapsedMilliseconds;
                        copyMode.OnRightClick(blockSelection.Position);
                    }
                    break;
                case EnumEntityAction.LeftMouseDown:
                    handling = EnumHandling.PreventDefault;
                    if (elapsedMilliseconds - lastCopyLmbMs >= 250)
                    {
                        lastCopyLmbMs = elapsedMilliseconds;
                        copyMode.OnLeftClick(blockSelection.Position);
                    }
                    break;
            }
        }
        else
        {
            if (storage == null)
            {
                return;
            }
            if (RestoredWaiting)
            {
                return;
            }
            switch (action)
            {
                case EnumEntityAction.RightMouseDown:
                    // Like a wand: the model goes into the block next to the clicked face, not into the clicked block.
                    ShowHologramAt(blockSelection.Position.AddCopy(blockSelection.Face ?? BlockFacing.UP));
                    handling = EnumHandling.PreventDefault;
                    break;
                case EnumEntityAction.LeftMouseDown:
                    if (previewMode)
                    {
                        ConfirmPlacement();
                        handling = EnumHandling.PreventDefault;
                    }
                    break;
            }
        }
    }

    private void OnStartCopyModeRequested(string filenameHint)
    {
        if (AnyRunActive)
        {
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Stop the run before copying.", "[Auto Chisel 2] Остановите работу, прежде чем копировать."));
            return;
        }
        if (!copying)
        {
            copying = true;
            hologramBeforeCopy = previewMode && storage != null;
        }
        hologram?.SetVisible(v: false);
        previewMode = false;
        highlightToken.Next();
        ClearHighlights();
        // Both bars stand at the top of the screen: the model's one waits until copying ends.
        progressHud?.SetCovered(true);
        copyMode.PendingFilename = filenameHint ?? "copy";
        copyMode.Arm();
        copyHud.Show(copyMode.State, 0);
    }

    /// <summary>The copy bar is open (the loaded model, if any, is put aside).</summary>
    private bool copying;

    /// <summary>The model's hologram was shown and not confirmed yet when copying started.</summary>
    private bool hologramBeforeCopy;

    /// <summary>Copying was saved or cancelled: the loaded model comes back as it was.</summary>
    private void EndCopying()
    {
        if (!copying)
        {
            return;
        }
        copying = false;
        progressHud?.SetCovered(false);
        if (storage == null || AnyRunActive)
        {
            return;
        }
        if (hologramBeforeCopy)
        {
            previewMode = true;
            hologram.SetVisible(v: true);
        }
        else if (placedInWorld)
        {
            RefreshHighlightsAsync();
        }
    }

    private void OnCopyHudSave()
    {
        if (copyMode == null)
        {
            return;
        }
        if (copyMode.IsSaving)
        {
            capi.ShowChatMessage(Lang.T("Still working on the previous request…"));
            return;
        }
        if (copyMode.State != CopyModeState.Selected)
        {
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Select two corners first.", "[Auto Chisel 2] Сначала выделите два угла."));
            return;
        }
        capi.ShowChatMessage(Lang.T("[Auto Chisel 2] Saving selection…"));
        int lastShown = 0;
        Action<int> progress = delegate (int percent)
        {
            if (percent >= lastShown + 25 && percent < 100)
            {
                lastShown = percent - percent % 25;
                capi.ShowChatMessage(string.Format(Lang.T("Copying selection: {0}%"), lastShown));
            }
        };
        if (ModSettings.Instance.CopyAsWorldEdit)
        {
            // WorldEdit-style copy: a .json schematic in VintagestoryData/WorldEdit, no model is loaded.
            copyMode.SaveWorldEditAsync(delegate (CopyModeManager.SaveResult res)
            {
                if (res.Error != null || res.JsonPath == null)
                {
                    capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Save failed: ", "[Auto Chisel 2] Не удалось сохранить: ") + (res.Error ?? "?"));
                    return;
                }
                capi.ShowChatMessage(string.Format(Lang.L("[Auto Chisel 2] Saved WorldEdit schematic WorldEdit/{0} ({1} blocks). Paste: /we import {2}", "[Auto Chisel 2] Сохранена схема WorldEdit/{0} (блоков: {1}). Вставка: /we import {2}"), res.FileName, res.Blocks, System.IO.Path.GetFileNameWithoutExtension(res.FileName)));
                browserDialog?.OnCopySaved();
                copyHud.Hide();
            }, progress);
            return;
        }
        copyMode.SaveSelectionAsync(delegate (CopyModeManager.SaveResult res)
        {
            if (res.Error != null || res.FileName == null)
            {
                capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Save failed: ", "[Auto Chisel 2] Не удалось сохранить: ") + (res.Error ?? "?"));
                return;
            }
            string text = res.FileName;
            MaterialMapping mapping = res.Mapping;
            string text2 = ModelFiles.NameOf(text);
            if (mapping != null)
            {
                browserDialog?.RegisterMappingForFile(text2, mapping);
                // The blocks the world really had: restorable later from the Colours window.
                OriginalMaterials.Set(text2, mapping);
            }
            string savedMessage = "[Auto Chisel 2] " + ((mapping != null && !mapping.IsEmpty)
                ? string.Format(Lang.L("Saved model: {0} (with {1} pre-mapped materials)", "Модель сохранена: {0} (материалов назначено заранее: {1})"), text, mapping.AssignedCount)
                : string.Format(Lang.L("Saved model: {0}", "Модель сохранена: {0}"), text));
            browserDialog?.OnCopySaved();
            copyHud.Hide();
            if (browserDialog != null)
                browserDialog.PrepareSavedCard(text2, res.CardSource, () => capi.ShowChatMessage(savedMessage));
            else
                capi.ShowChatMessage(savedMessage);
        }, progress);
    }

    private void OnCopyHudCancel()
    {
        copyMode?.Cancel();
        copyHud.Hide();
    }

    private void OnCopyHudResize(BlockFacing facing, int delta)
    {
        if (copyMode == null)
        {
            return;
        }
        copyMode.ExpandFace(facing, delta * ModSettings.Instance.CopyResizeStep);
        copyHud.Update(copyMode.State, copyMode.SelectionBlockCount);
    }

    /// <summary>
    /// The model has a place in the world: right-clicked there, or restored from saved progress. Until then
    /// Start and Stop are hidden — the model would be built wherever its last offset happens to be.
    /// </summary>
    private bool placedInWorld;

    private void SetPlaced(bool on)
    {
        placedInWorld = on;
        progressHud?.SetStartStopVisible(on);
    }

    /// <summary>
    /// The loaded model has saved progress and the player has not chosen another place: Start goes on there.
    /// </summary>
    private bool resumeSaved;

    /// <summary>The unfinished model brought back on entering the world, until Start or Stop.</summary>
    private VoxelsStorage restoredStorage;

    /// <summary>
    /// An unfinished run is waiting for Start, as after a pause: a right click on a chest or an arrow key must not
    /// move its model (Stop unloads it).
    /// </summary>
    private bool RestoredWaiting => restoredStorage != null && restoredStorage == storage && !AnyRunActive;

    /// <summary>Saved progress belongs to one world: at the same coordinates of another one there is something else.</summary>
    private static string WorldId => ChiselProgress.CurrentWorld;

    /// <summary>After loading a model: placed if it has saved progress (Start resumes there), else the right-click hint.</summary>
    private void ShowPlacementState()
    {
        bool resumable = storage != null && ChiselConveyor.LoadProgress(storage.GetFileName(), WorldId) != null;
        resumeSaved = resumable;
        SetPlaced(resumable);
        progressHud?.SetWarning("hologram", resumable
            ? Lang.L("Start continues at the saved place — or right-click a block to place the model again", "Старт продолжит с сохранённого места — или нажмите ПКМ по блоку, чтобы поставить заново")
            : Lang.L("Right-click a block with an empty hand to place the model", "Нажмите ПКМ пустой рукой по блоку, чтобы поставить модель"), 50);
    }

    /// <param name="keepFacing">Moved by coordinates: the model keeps the side it faces instead of turning to the player's view.</param>
    private void ShowHologramAt(BlockPos pos, bool keepFacing = false)
    {
        resumeSaved = false;
        SetPlaced(true);
        blocksOffset = pos.ToVec3i();
        if (!keepFacing)
        {
            ApplyAutoFacing();
        }
        storage.SetBlockVoxelsOffsetAndAllign(blocksOffset, voxelsOffset, allign);
        ClearHighlights();
        HideBlockProjection();
        hologram.SetModel(storage);
        hologram.SetVisible(v: true);
        previewMode = true;
        StartHologramProgress();
    }

    /// <summary>
    /// HUD "Coordinates": the model goes to typed coordinates — the block a right click would put it in — and
    /// the hologram is shown there to turn and confirm as usual. Coordinates are as the game shows them (F3):
    /// X and Z from the world spawn, Y as it is. A fraction is the voxel shift inside the block (1/16 = one voxel),
    /// so a shifted model is written out and placed again exactly.
    /// </summary>
    private void OnHudCoords()
    {
        if (storage == null)
        {
            progressHud?.SetTransientMessage("notice", Lang.T("No model loaded"), 65, 2500);
            return;
        }
        if (AnyRunActive || startPending)
        {
            progressHud?.SetTransientMessage("notice", Lang.L("Stop the run before moving the model", "Остановите работу, прежде чем переносить модель"), 65, 3000);
            return;
        }
        string initial = placedInWorld ? CoordsText(" ") : CoordsText(PlayerBlockPos(), new Vec3i(0, 0, 0), " ");
        TextInputPopup popup = new TextInputPopup(capi, Lang.L("Place at X Y Z (as in F3; .5 = half a block; ~ = from you)", "Поставить в X Y Z (как в F3; .5 = полблока; ~ = от вас)"), initial, Lang.L("Place", "Поставить"));
        popup.OnSave = delegate (string text)
        {
            if (storage == null || AnyRunActive)
            {
                return;
            }
            if (!TryParseCoords(text, out BlockPos pos, out Vec3i sub))
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("Coordinates: type three numbers X Y Z, e.g. \"120 64 -35\", \"120.25 64 -35.5\" or \"~ ~ ~5\".", "Координаты: введите три числа X Y Z, например «120 64 -35», «120.25 64 -35.5» или «~ ~ ~5»."));
                return;
            }
            // The fractions are the shift inside the block, to the voxel.
            voxelsOffset = sub;
            // A model already in the world keeps its turn; a new one faces away from the player, as with a right click.
            ShowHologramAt(pos, keepFacing: placedInWorld);
            int dist = (int)Math.Round(capi.World.Player.Entity.Pos.DistanceTo(new Vec3d(pos.X + 0.5, pos.Y, pos.Z + 0.5)));
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("Hologram at {0} ({1} blocks from you): arrows to rotate, LMB to confirm.", "Голограмма в {0} ({1} блоков от вас): стрелки — поворот, ЛКМ — подтвердить."), CoordsText(" "), dist));
        };
        popup.TryOpen();
    }

    /// <summary>
    /// The block the model stands at: the placed block plus the whole blocks of the voxel shift (16 voxels a block).
    /// This is what the coordinates show, so they follow the shift.
    /// </summary>
    private BlockPos PlacementAnchor()
    {
        return new BlockPos(blocksOffset.X + FloorDiv16(voxelsOffset.X), blocksOffset.Y + FloorDiv16(voxelsOffset.Y), blocksOffset.Z + FloorDiv16(voxelsOffset.Z), 0);
    }

    /// <summary>The voxel shift left after taking its whole blocks out (0…15 on every axis).</summary>
    private Vec3i SubBlockShift()
    {
        return new Vec3i(voxelsOffset.X - FloorDiv16(voxelsOffset.X) * 16, voxelsOffset.Y - FloorDiv16(voxelsOffset.Y) * 16, voxelsOffset.Z - FloorDiv16(voxelsOffset.Z) * 16);
    }

    private static int FloorDiv16(int v) => (int)Math.Floor(v / 16.0);

    /// <summary>The model's place in the game's coordinates, the voxel shift as fractions: "20054.1875 120 1597".</summary>
    private string CoordsText(string sep)
    {
        return CoordsText(PlacementAnchor(), SubBlockShift(), sep);
    }

    private string CoordsText(BlockPos block, Vec3i sub, string sep)
    {
        Vec3i l = block.ToLocalPosition(capi);
        return Coord(l.X, sub.X) + sep + Coord(l.Y, sub.Y) + sep + Coord(l.Z, sub.Z);
    }

    /// <summary>Block plus voxels/16, exact (sixteenths need at most 4 decimals), without trailing zeros.</summary>
    private static string Coord(int block, int voxels)
    {
        return (block + voxels / 16.0).ToString("0.####", CultureInfo.InvariantCulture);
    }

    private BlockPos PlayerBlockPos()
    {
        EntityPos p = capi.World.Player.Entity.Pos;
        return new BlockPos((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z), 0);
    }

    /// <summary>
    /// "X Y Z" in the game's shown coordinates; "~" or "~5" counts from the player's block. A fraction is the shift
    /// inside the block, rounded to the voxel (1/16): -35.25 is block -36 plus 12 voxels, as the game counts.
    /// Gives the world block and that shift. Numbers go between spaces or semicolons; with neither, commas
    /// separate them too (otherwise a comma is a decimal point: "120,5 64 -35").
    /// </summary>
    private bool TryParseCoords(string text, out BlockPos pos, out Vec3i sub)
    {
        pos = null;
        sub = null;
        text = (text ?? "").Trim();
        string[] parts = text.Split(new[] { ' ', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
        {
            parts = text.Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }
        if (parts.Length != 3)
        {
            return false;
        }
        Vec3i me = PlayerBlockPos().ToLocalPosition(capi);
        int[] origin = new int[3] { me.X, me.Y, me.Z };
        int[] block = new int[3];
        int[] vox = new int[3];
        for (int i = 0; i < 3; i++)
        {
            string t = parts[i].Replace(',', '.');
            bool rel = t.StartsWith("~");
            if (rel)
            {
                t = t.Substring(1);
            }
            double n = 0.0;
            if (t.Length > 0 && !double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out n))
            {
                return false;
            }
            if ((!rel && t.Length == 0) || double.IsNaN(n) || Math.Abs(n) > 1e8)
            {
                return false;
            }
            long total = (long)Math.Round(((rel ? origin[i] : 0) + n) * 16.0, MidpointRounding.AwayFromZero);
            block[i] = (int)Math.Floor(total / 16.0);
            vox[i] = (int)(total - (long)block[i] * 16);
        }
        // The inverse of the game's own ToLocalPosition, whatever offset it uses.
        Vec3i zero = new BlockPos(0, 0, 0, 0).ToLocalPosition(capi);
        pos = new BlockPos(block[0] - zero.X, block[1] - zero.Y, block[2] - zero.Z, 0);
        sub = new Vec3i(vox[0], vox[1], vox[2]);
        return true;
    }

    private void ApplyAutoFacing()
    {
        if (storage != null && capi?.World?.Player?.Entity != null)
        {
            BlockFacing opposite = BlockFacing.HorizontalFromYaw(capi.World.Player.Entity.Pos.Yaw).Opposite;
            int autoFacing = ((opposite == BlockFacing.NORTH) ? 1 : ((opposite == BlockFacing.EAST) ? 2 : ((opposite != BlockFacing.SOUTH) ? 4 : 3)));
            storage.SetAutoFacing(autoFacing);
        }
    }

    private string BuildHologramHint()
    {
        if (voxelShiftMode)
        {
            return Lang.T("Shift: ←→ ↑↓ move, Ctrl+↑↓ depth, LMB confirms the place");
        }
        return Lang.T("Arrows turn the model, LMB confirms the place");
    }

    private void ConfirmPlacement()
    {
        hologram.SetVisible(v: false);
        previewMode = false;
        hologramProgressShown = false;
        RefreshHighlightsAsync();
        progressHud?.SetWarning("hologram", Lang.T("Place confirmed — press Start"), 50);
        // With the builder on, the confirmed position shows what will be built, block by block.
        if (ModSettings.Instance.BuilderEnabled)
        {
            ShowBlockProjection();
        }
    }

    // ------------------------------------------------------------------ builder: rules, plan, projection

    /// <summary>The loaded model's material rules (replacements, switched-off materials).</summary>
    private MaterialRuleSet CurrentRules => (storage == null) ? new MaterialRuleSet() : MaterialRulesStore.For(storage.GetFileName());

    /// <summary>Puts the rules' switched-off materials into the model (it is rebuilt without them).</summary>
    private void ApplyRulesToStorage()
    {
        if (storage == null)
        {
            return;
        }
        storage.SetExcludedIndices(CurrentRules.ExcludedIndices(storage.MaterialMapping));
    }

    /// <summary>Mapping as it is built and chiselled: rules applied, planks and logs turned with the model.</summary>
    private MaterialMapping EffectiveMapping()
    {
        if (storage?.MaterialMapping == null)
        {
            return null;
        }
        return MaterialRotation.Apply(capi, CurrentRules.Apply(storage.MaterialMapping), storage);
    }

    private void OnMaterialRulesChanged()
    {
        if (storage == null || AnyRunActive)
        {
            return;
        }
        ApplyRulesToStorage();
        ClearHighlights();
        UpdatePreview();
        if (blockProjection != null && blockProjection.Visible)
        {
            ShowBlockProjection();
        }
    }

    /// <summary>Plans the build for the current placement in the background (main materials, chisel mapping).</summary>
    private void ComputePlan(Action<BuildPlan> onReady, Action onFailed = null)
    {
        VoxelsStorage s = storage;
        if (s == null)
        {
            onFailed?.Invoke();
            return;
        }
        int v = planToken.Next();
        MaterialMapping effective = EffectiveMapping();
        BuildPlanner.ComputeAsync(capi, s, effective, delegate (BuildPlan plan)
        {
            if (!planToken.IsCurrent(v) || storage != s)
            {
                onFailed?.Invoke();
                return;
            }
            // Built at this very placement before: the ready chisel blocks placed then stay skipped.
            if (BuiltHere(s))
            {
                plan.ReadyPlaced.UnionWith(readyPlaced);
            }
            currentPlan = plan;
            onReady(plan);
        }, delegate
        {
            onFailed?.Invoke();
        });
    }

    private void ShowBlockProjection()
    {
        if (storage == null || blockProjection == null)
        {
            return;
        }
        if (AnyRunActive && currentPlan != null)
        {
            // Mid-run the projection shows the plan being built: settings changed since count from the next Start.
            if (conveyor == null || !conveyor.ChisellingActive())
            {
                ProjectPlan(currentPlan);
            }
            return;
        }
        RunWhenModelReady(projectionToken, delegate
        {
            ComputePlan(delegate (BuildPlan plan)
            {
                if (previewMode || (conveyor != null && conveyor.ChisellingActive()))
                {
                    return;
                }
                ProjectPlan(plan);
                if (plan.NoMaterial > 0)
                {
                    progressHud?.SetTransientMessage("builder", string.Format(Lang.L("{0} positions have no material assigned", "{0} позиций без назначенного материала"), plan.NoMaterial), 55, 4000);
                }
            });
        });
    }

    private readonly JobToken projectionItemsToken = new JobToken();

    private BuildPlan projectedPlan;

    /// <summary>
    /// Shows a plan in the projection, as whole blocks or as chisel shapes (setting). Positions the world already
    /// has right are left out.
    /// </summary>
    private void ProjectPlan(BuildPlan plan)
    {
        if (blockProjection == null || plan == null)
        {
            return;
        }
        projectedPlan = plan;
        int v = projectionItemsToken.Next();
        VoxelsStorage s = storage;
        bool shapes = ModSettings.Instance.ProjectionChiselShapes;
        // Visible right away so the toggle reads "shown" while the shapes are worked out.
        blockProjection.Visible = true;
        ProjectionPlanner.ComputeAsync(capi, s, EffectiveMapping(), plan, shapes, delegate (List<ProjectionItem> items)
        {
            if (!projectionItemsToken.IsCurrent(v) || storage != s || !blockProjection.Visible)
            {
                return;
            }
            blockProjection.SetItems(items);
        });
    }

    /// <summary>Blocks / chisel form switched in the Builder tab: redraw the projection if it is shown.</summary>
    private void OnProjectionModeChanged()
    {
        if (blockProjection == null || !blockProjection.Visible || storage == null)
        {
            return;
        }
        if (AnyRunActive && projectedPlan != null)
        {
            ProjectPlan(projectedPlan);
            return;
        }
        ShowBlockProjection();
    }

    private void HideBlockProjection()
    {
        planToken.Next();
        projectionToken.Next();
        projectionItemsToken.Next();
        projectedPlan = null;
        if (blockProjection != null)
        {
            blockProjection.Visible = false;
            blockProjection.Clear();
        }
    }

    private void ToggleBlockProjection()
    {
        if (blockProjection == null)
        {
            return;
        }
        if (blockProjection.Visible)
        {
            HideBlockProjection();
            return;
        }
        if (storage == null)
        {
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Load a model first.", "[Auto Chisel 2] Сначала загрузите модель."));
            return;
        }
        if (!placedInWorld && !previewMode)
        {
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Right-click a block to place the model first.", "[Auto Chisel 2] Сначала поставьте модель: нажмите ПКМ по блоку."));
            return;
        }
        if (previewMode)
        {
            ConfirmPlacement();
            if (!ModSettings.Instance.BuilderEnabled)
            {
                ShowBlockProjection();
            }
            return;
        }
        ShowBlockProjection();
    }

    /// <summary>
    /// One Start: plan the build, then the builder phase (if on), then the chisel phase (if wanted).
    /// <paramref name="startChisel"/> creates and starts the conveyor.
    /// </summary>
    private void RunPipeline(Action startChisel)
    {
        BeginStartWhenReady(delegate
        {
            startPending = true;
            progressHud?.SetWarning("prepare", Lang.L("Planning…", "Планирование…"), 60);
            ComputePlan(delegate (BuildPlan plan)
            {
                startPending = false;
                progressHud?.SetWarning("prepare", null);
                if (storage == null || AnyRunActive)
                {
                    return;
                }
                ModSettings s = ModSettings.Instance;
                ModelPart part = plan.Part;
                if (part != null)
                {
                    capi.ShowChatMessage("[Auto Chisel 2] " + (part.Blocks == 0
                        ? string.Format(Lang.L("Shared build: part {0} of {1} has no model blocks — the model is too small for that many parts.", "Общая стройка: в части {0} из {1} нет блоков модели — модель слишком мала для стольких частей."), s.SharePart, s.ShareParts)
                        : string.Format(Lang.L("Shared build: part {0} of {1}, layers Y {2}…{3}, {4} blocks.", "Общая стройка: часть {0} из {1}, слои Y {2}…{3}, блоков: {4}."), s.SharePart, s.ShareParts, part.MinY, part.MaxY, part.Blocks)));
                }
                // The whole run keeps the part and the direction it started with.
                runPart = part?.Region;
                runTopDown = plan.TopDown;
                // This part just built at this very placement (build only): this Start chisels, it does not build again.
                runBuilt = built && BuiltHere(storage) && builtShare == ChiselProgress.ShareKeyNow();
                built = false;
                bool pastBreaking = resumeBuilding && BuiltHere(storage) && builtShare == ChiselProgress.ShareKeyNow();
                resumeBuilding = false;
                resumeSaved = false;
                if (s.BuilderEnabled && !runBuilt)
                {
                    Action then = s.BuilderThenChisel ? startChisel : null;
                    // Order: break the extra blocks, place, then chisel.
                    if (s.BreakExtraBlocks && !carveMode && !pastBreaking)
                    {
                        StartBreakBeforeBuild(plan, then);
                    }
                    else
                    {
                        StartBuilder(plan, then);
                    }
                    return;
                }
                HideBlockProjection();
                startChisel();
            }, delegate
            {
                startPending = false;
                progressHud?.SetWarning("prepare", null);
            });
        });
    }

    private Action afterBuild;

    /// <summary>The builder's own projection: what is still to be placed.</summary>
    private void ShowPlanProjection(BuildPlan plan)
    {
        ProjectPlan(plan);
    }

    /// <summary>
    /// Phase 1 of a build: a conveyor that only breaks the extra blocks in the model's box; when it is done the
    /// builder starts. The block projection already shows what will be placed.
    /// </summary>
    private void StartBreakBeforeBuild(BuildPlan plan, Action then)
    {
        CleanupConveyor();
        // Where a block has to go but another one stands (soil where a brick belongs), break it first:
        // the builder skips occupied places.
        List<BlockPos> occupied = new List<BlockPos>();
        foreach (BuildEntry e in plan.Entries)
        {
            if (BlockBuilder.NeedsClearing(capi.World.BlockAccessor.GetBlock(e.Pos), e))
            {
                occupied.Add(e.Pos);
            }
        }
        ChiselConveyor c = new ChiselConveyor(capi, storage)
        {
            BreakOnly = true,
            PreserveSurroundings = false,
            AdditiveOverlay = false,
            AlsoBreak = occupied
        };
        c.OnProgressChanged += OnProgressChanged;
        c.OnReachStateChanged += OnReachStateChanged;
        c.OnChiselMissingChanged += OnChiselMissing;
        c.OnHammerMissingChanged += OnHammerMissing;
        c.OnServerLagChanged += OnServerLag;
        c.OnBreakingDone += delegate
        {
            if (conveyor != c)
            {
                return;
            }
            CleanupConveyor();
            if (storage != null)
            {
                StartBuilder(plan, then);
            }
        };
        conveyor = c;
        ConfigureConveyorMaterials(c);
        hologram.SetVisible(v: false);
        previewMode = false;
        ShowPlanProjection(plan);
        c.StartConveyor();
        SaveRun(ChiselProgress.StageBreak, 0f);
        if (!c.ChisellingActive())
        {
            // Nothing to break.
            CleanupConveyor();
            StartBuilder(plan, then);
            return;
        }
        progressHud.ShowChiseling();
    }

    private void StartBuilder(BuildPlan plan, Action then)
    {
        afterBuild = then;
        hologram.SetVisible(v: false);
        previewMode = false;
        ShowPlanProjection(plan);
        if (plan.NonChiselLeftOut > 0)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("{0} non-chisel blocks are not placed (turn on \"Place other blocks\" in the Builder tab).", "{0} нечизлимых блоков не ставятся (включите «Ставить остальные блоки» во вкладке Строитель)."), plan.NonChiselLeftOut));
        }
        progressHud.ShowChiseling();
        SaveRun(ChiselProgress.StageBuild, 0f);
        builder.Start(plan);
    }

    // ------------------------------------------------------------------ saving the breaking and building stages

    private long lastRunSaveMs;

    private float lastRunSavePercent;

    private const int RunSaveEveryMs = 5000;

    /// <summary>Overlay mode: what the saved run had carved already, kept while the builder works.</summary>
    private List<string> savedOverlay;

    /// <summary>
    /// Saves a run that has not come to the chisel yet (the chisel conveyor saves itself). Both stages look at the
    /// world when they start, so going on later does only what is left.
    /// </summary>
    private void SaveRun(string stage, float percent)
    {
        if (storage == null)
        {
            return;
        }
        lastRunSaveMs = capi.ElapsedMilliseconds;
        lastRunSavePercent = percent;
        ChiselProgress p = ChiselProgress.Of(storage, carveMode, additiveOverlay);
        p.Stage = stage;
        p.Percent = percent;
        p.Built = stage == ChiselProgress.StageBuilt;
        p.ReadyPlaced = ChiselProgress.PackPositions(currentPlan?.ReadyPlaced);
        p.OverlayCarvedBlocks = additiveOverlay ? savedOverlay : null;
        p.Save(capi);
    }

    /// <summary>The breaking before a build, or the build, is saved as it stands; nothing for the other stages.</summary>
    private void SaveRunNow()
    {
        if (BuilderBusy)
        {
            SaveRun(ChiselProgress.StageBuild, builder.ProgressPercent);
        }
        else if (conveyor != null && conveyor.BreakOnly && conveyor.ChisellingActive())
        {
            SaveRun(ChiselProgress.StageBreak, conveyor.ProgressPercent);
        }
    }

    private void SaveRunSometimes()
    {
        float percent = BuilderBusy ? builder.ProgressPercent : (conveyor?.ProgressPercent ?? 0f);
        // Waiting for a material or for the player to come closer: nothing new to write.
        if (percent != lastRunSavePercent && capi.ElapsedMilliseconds - lastRunSaveMs >= RunSaveEveryMs)
        {
            SaveRunNow();
        }
    }

    /// <summary>Text of the bar for a saved run: "Building 37%".</summary>
    private static string SavedLabel(ChiselProgress p, float percent)
    {
        string what = p.Stage switch
        {
            ChiselProgress.StageBreak => Lang.T("Breaking"),
            ChiselProgress.StageBuild => Lang.L("Building", "Стройка"),
            _ => Lang.T("Chiselling"),
        };
        return what + " " + (int)percent + "%";
    }

    private void OnBuilderProgress(float percent)
    {
        SaveRunSometimes();
        progressHud?.UpdateProgress(percent, builder?.GetEstimatedRemainingSeconds() ?? -1, builder?.ProgressLabel);
    }

    private void OnBuilderCompleted()
    {
        HideBlockProjection();
        progressHud?.SetWarning("reach", null);
        progressHud?.SetWarning("material", null);
        progressHud?.SetWarning("lag", null);
        Action next = afterBuild;
        afterBuild = null;
        if (storage != null)
        {
            SetBuilt(storage, currentPlan?.ReadyPlaced, ChiselProgress.ShareKeyNow());
        }
        if (next != null && storage != null)
        {
            runBuilt = true;
            built = false;
            // Phase change: the block projection goes, the chisel phase shows its own highlights.
            next();
            return;
        }
        // Build only: the model stays loaded at its position, so it can be chiselled later with Start.
        // That next Start skips the builder (see RunPipeline).
        SaveRun(ChiselProgress.StageBuilt, 100f);
        ShowBuilt();
    }

    /// <summary>The HUD after a build without chiselling, also when it is brought back on entering the world.</summary>
    private void ShowBuilt()
    {
        progressHud?.ShowModelLoaded();
        RefreshHighlightsAsync();
        progressHud?.SetWarning("hologram", Lang.L("Built. Start chisels the shape, Stop removes the model", "Построено. Старт — обтесать форму, Стоп — убрать модель"), 50);
    }

    /// <summary>The build at <see cref="builtPlacement"/> is finished: the next Start chisels, it does not build again.</summary>
    private bool built;

    /// <summary>The run going on now is past its build (saved with the chisel phase).</summary>
    private bool runBuilt;

    /// <summary>The saved run was already placing blocks: going on does not break first once more.</summary>
    private bool resumeBuilding;

    /// <summary>The model, its placement and the part of a shared build the builder worked on last.</summary>
    private VoxelsStorage builtStorage;

    private string builtPlacement;

    private string builtShare;

    /// <summary>Ready chisel blocks placed there.</summary>
    private HashSet<BlockPos> readyPlaced = new HashSet<BlockPos>();

    private void SetBuilt(VoxelsStorage s, ICollection<BlockPos> ready, string share, bool finished = true)
    {
        built = finished;
        builtStorage = s;
        builtPlacement = ChiselProgress.PlacementKey(s);
        builtShare = share;
        readyPlaced = new HashSet<BlockPos>(ready ?? new HashSet<BlockPos>());
    }

    private bool BuiltHere(VoxelsStorage s)
    {
        return s != null && builtStorage == s && builtPlacement == ChiselProgress.PlacementKey(s);
    }

    /// <summary>
    /// A finished build waiting for the chisel gives way to another model: without this its panel would come back
    /// on every visit to the world.
    /// </summary>
    private void ForgetBuilt(VoxelsStorage next)
    {
        if (built && storage != null && builtStorage == storage && storage.GetFileName() != next?.GetFileName())
        {
            DeleteOwnProgress();
        }
        built = false;
        builtStorage = null;
        readyPlaced = new HashSet<BlockPos>();
    }

    /// <summary>Part and direction of the run that was started last.</summary>
    private ShareRegion? runPart;

    private bool runTopDown;

    /// <summary>The chisel phase found nothing to do: the work is done, so it ends like a finished run.</summary>
    private void NothingToChisel()
    {
        OnChiselingCompleted();
        capi.ShowChatMessage("[Auto Chisel 2] " + Lang.T("Model already complete — nothing to chisel"));
    }

    private readonly JobToken highlightToken = new JobToken();

    private readonly JobToken loadToken = new JobToken();

    private readonly JobToken startToken = new JobToken();

    private bool startPending = false;

    /// <summary>
    /// Runs <paramref name="action"/> on the main thread once the storage's block data is computed.
    /// The computation happens on a worker thread, so the game keeps rendering meanwhile.
    /// A newer request with the same token cancels the older one.
    /// </summary>
    private void RunWhenModelReady(JobToken token, Action action, Action onCancelled = null)
    {
        VoxelsStorage s = storage;
        if (s == null)
        {
            onCancelled?.Invoke();
            return;
        }
        int v = token.Next();
        if (s.IsModelReady)
        {
            action();
            return;
        }
        BackgroundWork.RunModel(capi, delegate
        {
            s.EnsureModel();
            return true;
        }, delegate
        {
            if (token.IsCurrent(v) && storage == s)
            {
                action();
            }
            else
            {
                onCancelled?.Invoke();
            }
        }, delegate
        {
            onCancelled?.Invoke();
        });
    }

    private void RefreshHighlightsAsync()
    {
        RunWhenModelReady(highlightToken, delegate
        {
            if (!previewMode && storage != null)
            {
                HiLightModelBlocks(storage.GetModelHighlightList());
                HiLightModelDimension(storage.GetDimensionsHighlightList());
            }
        });
    }

    private VoxelsStorage RestoreStorage(ChiselProgress progress)
    {
        VoxelsStorage voxelsStorage;
        if (!string.IsNullOrEmpty(progress.GeneratorName) && progress.GeneratorParams != null)
        {
            IShapeGenerator shapeGenerator = ScriptLoader.LoadUserGenerators(capi).Append(new PixelArtGenerator()).FirstOrDefault((IShapeGenerator g) => g.Name == progress.GeneratorName);
            if (shapeGenerator == null)
            {
                return null;
            }
            try
            {
                GeneratedShape shape;
                lock (shapeGenerator)
                {
                    shapeGenerator.PrepareOnMainThread(capi, progress.GeneratorParams);
                    shape = shapeGenerator.Generate(progress.GeneratorParams);
                }
                voxelsStorage = VoxelArrayConverter.FromShape(shape, shapeGenerator.Name, shapeGenerator.Name, progress.GeneratorParams);
            }
            catch
            {
                return null;
            }
        }
        else
        {
            voxelsStorage = new VoxelsStorage(progress.ModelFileName);
            if (voxelsStorage.SourceVoxelCount == 0)
            {
                return null;
            }
        }
        if (voxelsStorage != null && progress.MaterialAssignments != null && progress.MaterialAssignments.Count > 0)
        {
            MaterialMapping materialMapping = new MaterialMapping
            {
                Assignments = new Dictionary<byte, string>(progress.MaterialAssignments)
            };
            voxelsStorage.MaterialMapping = materialMapping;
        }
        if (voxelsStorage != null && progress.ExcludedIndices != null && progress.ExcludedIndices.Count > 0)
        {
            voxelsStorage.SetExcludedIndices(progress.ExcludedIndices);
        }
        return voxelsStorage;
    }

    private void TryAutoRestore()
    {
        ChiselProgress chiselProgress;
        try
        {
            ChiselProgress.CurrentWorld = capi.World.SavegameIdentifier;
            chiselProgress = ChiselConveyor.FindProgressFile(WorldId);
        }
        catch (Exception)
        {
            return;
        }
        if (chiselProgress == null)
        {
            return;
        }
        Vec3i restoredBlocks = new Vec3i(chiselProgress.StartX, chiselProgress.StartY, chiselProgress.StartZ);
        Vec3i restoredVoxels = new Vec3i(chiselProgress.OffsetVoxX, chiselProgress.OffsetVoxY, chiselProgress.OffsetVoxZ);
        ModelAllign restoredAllign = (Enum.TryParse<ModelAllign>(chiselProgress.Alignment, out var result) ? result : allign);
        bool restoredOverlay = chiselProgress.AdditiveOverlay != 0;
        int v = loadToken.Next();
        // Loading (or regenerating) the model and computing it is the slow part: do it off the main thread.
        BackgroundWork.RunModel(capi, delegate
        {
            VoxelsStorage voxelsStorage = RestoreStorage(chiselProgress);
            if (voxelsStorage == null)
            {
                return null;
            }
            voxelsStorage.SetAutoFacing(chiselProgress.PlacementNearFace);
            voxelsStorage.SetRotations(chiselProgress.RotationX, chiselProgress.RotationY, chiselProgress.RotationZ);
            voxelsStorage.SetFrontCardinal(chiselProgress.FrontCardinal);
            voxelsStorage.SetMirrorHAxis(chiselProgress.MirrorHAxis);
            voxelsStorage.SetMirrorVert(chiselProgress.MirrorVert != 0);
            voxelsStorage.SetCenterInBlockEnvelope(chiselProgress.CenterInEnvelope != 0);
            voxelsStorage.SetBlockVoxelsOffsetAndAllign(restoredBlocks, restoredVoxels, restoredAllign);
            voxelsStorage.EnsureModel();
            return voxelsStorage;
        }, delegate (VoxelsStorage restored)
        {
            if (!loadToken.IsCurrent(v) || storage != null || AnyRunActive)
            {
                return;
            }
            FinishAutoRestore(chiselProgress, restored, restoredBlocks, restoredVoxels, restoredAllign, restoredOverlay);
        });
    }

    private void FinishAutoRestore(ChiselProgress chiselProgress, VoxelsStorage restored, Vec3i restoredBlocks, Vec3i restoredVoxels, ModelAllign restoredAllign, bool restoredOverlay)
    {
        try
        {
            if (restored == null || restored.GetBlockCount() == 0)
            {
                return;
            }
            storage = restored;
            blocksOffset = restoredBlocks;
            voxelsOffset = restoredVoxels;
            allign = restoredAllign;
            additiveOverlay = restoredOverlay;
            carveMode = chiselProgress.Carve != 0 || additiveOverlay;
            float num = (chiselProgress.Percent >= 0f) ? chiselProgress.Percent : ((chiselProgress.TotalOperations > 0) ? ((float)chiselProgress.CurrentIndex / (float)chiselProgress.TotalOperations * 100f) : 0f);
            progressHud?.SetCenterEnabled(storage.GetCenterInBlockEnvelope());
            progressHud?.SetCarveState(CarveState);
            SetPlaced(true);
            if (chiselProgress.Stage == ChiselProgress.StageBuilt)
            {
                // As it was left: built, with every button there, and Start chisels.
                SetBuilt(storage, ChiselProgress.UnpackPositions(chiselProgress.ReadyPlaced), chiselProgress.Share);
                ShowBuilt();
                return;
            }
            resumeSaved = true;
            restoredStorage = restored;
            string label = SavedLabel(chiselProgress, num);
            progressHud.ShowModelLoaded();
            progressHud.UpdateProgress(num, -1, label);
            progressHud.ShowPaused();
            HiLightModelBlocks(storage.GetModelHighlightList());
            HiLightModelDimension(storage.GetDimensionsHighlightList());
            string name = ModelFiles.NameOf(chiselProgress.ModelFileName);
            progressHud.SetWarning("hologram", string.Format(Lang.L("Model \"{0}\" is not finished: Start continues, Stop removes it", "Модель «{0}» не закончена: Старт — продолжить, Стоп — убрать"), name), 50);
            capi.ShowChatMessage(string.Format(Lang.L("[Auto Chisel 2] Unfinished model: {0} ({1}). Press Start to continue.", "[Auto Chisel 2] Незаконченная модель: {0} ({1}). Нажмите Старт, чтобы продолжить."), name, label));
        }
        catch (Exception)
        {
        }
    }

    private void OnHudStart()
    {
        if (storage == null)
        {
            progressHud?.SetTransientMessage("notice", Lang.T("No model loaded"), 65, 2500);
            return;
        }
        if (startPending)
        {
            progressHud?.SetTransientMessage("notice", Lang.T("Still working on the previous request…"), 65, 2000);
            return;
        }
        if (!placedInWorld && !AnyRunActive)
        {
            progressHud?.SetWarning("hologram", Lang.L("Right-click a block with an empty hand to place the model", "Нажмите ПКМ пустой рукой по блоку, чтобы поставить модель"), 50);
            return;
        }
        progressHud?.SetWarning("hologram", null);
        restoredStorage = null;
        if (BuilderBusy)
        {
            if (builder.IsPaused)
            {
                builder.Resume();
                progressHud.ShowChiseling();
            }
            return;
        }
        if (conveyor != null && conveyor.ChisellingActive())
        {
            conveyor.ResumeConveyor();
            progressHud.ShowChiseling();
            return;
        }
        ChiselProgress chiselProgress = resumeSaved ? ChiselConveyor.LoadProgress(storage.GetFileName(), WorldId) : null;
        if (chiselProgress != null)
        {
            blocksOffset = new Vec3i(chiselProgress.StartX, chiselProgress.StartY, chiselProgress.StartZ);
            voxelsOffset = new Vec3i(chiselProgress.OffsetVoxX, chiselProgress.OffsetVoxY, chiselProgress.OffsetVoxZ);
            if (Enum.TryParse<ModelAllign>(chiselProgress.Alignment, out var result))
            {
                allign = result;
            }
            storage.SetAutoFacing(chiselProgress.PlacementNearFace);
            storage.SetRotations(chiselProgress.RotationX, chiselProgress.RotationY, chiselProgress.RotationZ);
            storage.SetFrontCardinal(chiselProgress.FrontCardinal);
            storage.SetMirrorHAxis(chiselProgress.MirrorHAxis);
            storage.SetMirrorVert(chiselProgress.MirrorVert != 0);
            storage.SetCenterInBlockEnvelope(chiselProgress.CenterInEnvelope != 0);
            additiveOverlay = chiselProgress.AdditiveOverlay != 0;
            carveMode = chiselProgress.Carve != 0 || additiveOverlay;
            if (chiselProgress.MaterialAssignments != null && chiselProgress.MaterialAssignments.Count > 0)
            {
                storage.MaterialMapping = new MaterialMapping
                {
                    Assignments = new Dictionary<byte, string>(chiselProgress.MaterialAssignments)
                };
            }
            if (chiselProgress.ExcludedIndices != null)
            {
                storage.SetExcludedIndices(chiselProgress.ExcludedIndices);
            }
            else
            {
                ApplyRulesToStorage();
            }
            storage.SetBlockVoxelsOffsetAndAllign(blocksOffset, voxelsOffset, allign);
            progressHud?.SetCenterEnabled(storage.GetCenterInBlockEnvelope());
            progressHud?.SetCarveState(CarveState);
            savedOverlay = chiselProgress.OverlayCarvedBlocks;
            SetBuilt(storage, ChiselProgress.UnpackPositions(chiselProgress.ReadyPlaced), chiselProgress.Share, finished: chiselProgress.Built);
            resumeBuilding = chiselProgress.Stage == ChiselProgress.StageBuild;
            int resumeIndex = chiselProgress.CurrentIndex;
            RunPipeline(delegate
            {
                StartConveyorResume(resumeIndex);
            });
        }
        else
        {
            savedOverlay = null;
            resumeBuilding = false;
            // Saved at another place, or before the model was turned or moved: this run writes its own.
            DeleteOwnProgress();
            ApplyRulesToStorage();
            RunPipeline(StartConveyorFresh);
        }
    }

    /// <summary>Material mapping and skipped positions for the chisel phase, from the last plan.</summary>
    private void ConfigureConveyorMaterials(ChiselConveyor c)
    {
        if (storage?.MaterialMapping != null && currentPlan?.ChiselMapping != null)
        {
            c.MappingOverride = currentPlan.ChiselMapping;
        }
        // Whole non-chisel blocks are skipped only when the builder places them; otherwise the chisel does them as before.
        ModSettings s = ModSettings.Instance;
        bool builderPlacesThem = s.BuilderEnabled && s.BuilderPlaceNonChisel;
        HashSet<BlockPos> skip = null;
        if (builderPlacesThem && currentPlan?.NonChiselPositions != null && currentPlan.NonChiselPositions.Count > 0)
        {
            skip = new HashSet<BlockPos>(currentPlan.NonChiselPositions);
        }
        // Ready chisel blocks the builder placed already have the model's shape (perhaps hollow inside): left as they are.
        if (currentPlan?.ReadyPlaced != null && currentPlan.ReadyPlaced.Count > 0)
        {
            skip ??= new HashSet<BlockPos>();
            skip.UnionWith(currentPlan.ReadyPlaced);
        }
        c.SkipPositions = skip;
        c.Built = runBuilt;
        c.ReadyPlaced = currentPlan?.ReadyPlaced;
        // Shared build: breaking and chiselling stay in this player's part.
        c.Part = runPart;
        c.TopDown = runTopDown;
    }

    private void BeginStartWhenReady(Action start)
    {
        if (startPending)
        {
            progressHud?.SetTransientMessage("notice", Lang.T("Still working on the previous request…"), 65, 2000);
            return;
        }
        if (storage != null && !storage.IsModelReady)
        {
            progressHud?.SetWarning("prepare", Lang.T("Preparing model…"), 60);
        }
        startPending = true;
        RunWhenModelReady(startToken, delegate
        {
            startPending = false;
            progressHud?.SetWarning("prepare", null);
            if (storage != null && !AnyRunActive)
            {
                start();
            }
        }, delegate
        {
            startPending = false;
            progressHud?.SetWarning("prepare", null);
        });
    }

    private void StartConveyorResume(int resumeIndex)
    {
        {
            CleanupConveyor();
            conveyor = new ChiselConveyor(capi, storage);
            conveyor.PreserveSurroundings = carveMode;
            conveyor.AdditiveOverlay = additiveOverlay;
            conveyor.OnProgressChanged += OnProgressChanged;
            conveyor.OnCompleted += OnChiselingCompleted;
            conveyor.OnReachStateChanged += OnReachStateChanged;
            conveyor.OnChiselMissingChanged += OnChiselMissing;
            conveyor.OnHammerMissingChanged += OnHammerMissing;
            conveyor.OnMaterialMissingChanged += OnMaterialMissing;
            conveyor.OnMaterialWrongSideChanged += OnMaterialWrongSide;
            conveyor.OnVerificationStatusChanged += OnVerificationStatus;
            conveyor.OnMouseBusyChanged += OnMouseBusy;
            conveyor.OnServerLagChanged += OnServerLag;
            ConfigureConveyorMaterials(conveyor);
            HideBlockProjection();
            conveyor.ResumeFromIndex(resumeIndex);
            if (!conveyor.ChisellingActive())
            {
                NothingToChisel();
            }
            else
            {
                hologram.SetVisible(v: false);
                previewMode = false;
                progressHud.ShowChiseling();
            }
        }
    }

    private void StartConveyorFresh()
    {
        {
            CleanupConveyor();
            conveyor = new ChiselConveyor(capi, storage);
            conveyor.PreserveSurroundings = carveMode;
            conveyor.AdditiveOverlay = additiveOverlay;
            conveyor.OnProgressChanged += OnProgressChanged;
            conveyor.OnCompleted += OnChiselingCompleted;
            conveyor.OnReachStateChanged += OnReachStateChanged;
            conveyor.OnChiselMissingChanged += OnChiselMissing;
            conveyor.OnHammerMissingChanged += OnHammerMissing;
            conveyor.OnMaterialMissingChanged += OnMaterialMissing;
            conveyor.OnMaterialWrongSideChanged += OnMaterialWrongSide;
            conveyor.OnVerificationStatusChanged += OnVerificationStatus;
            conveyor.OnMouseBusyChanged += OnMouseBusy;
            conveyor.OnServerLagChanged += OnServerLag;
            ConfigureConveyorMaterials(conveyor);
            HideBlockProjection();
            conveyor.StartConveyor();
            if (conveyor.TotalOperations == 0)
            {
                NothingToChisel();
            }
            else
            {
                hologram.SetVisible(v: false);
                previewMode = false;
                progressHud.ShowChiseling();
            }
        }
    }

    private void OnHudPause()
    {
        if (BuilderBusy)
        {
            builder.Pause();
            SaveRunNow();
            progressHud?.SetWarning("reach", null);
            progressHud?.SetWarning("material", null);
            progressHud?.SetWarning("lag", null);
            progressHud.ShowPaused();
            return;
        }
        if (conveyor != null && conveyor.ChisellingActive())
        {
            conveyor.PauseConveyor();
            SaveRunNow();
            progressHud?.SetWarning("reach", null);
            progressHud?.SetWarning("chisel", null);
            progressHud?.SetWarning("hammer", null);
            progressHud?.SetWarning("material", null);
            progressHud?.SetWarning("wrongside", null);
            progressHud?.SetWarning("mouse", null);
            progressHud.ShowPaused();
        }
    }

    private void OnHudCenterToggle()
    {
        if (storage == null)
        {
            progressHud?.SetTransientMessage("notice", Lang.T("No model loaded"), 65, 2500);
            return;
        }
        if (AnyRunActive)
        {
            progressHud?.SetTransientMessage("center", Lang.T("Centering can't be changed while chiselling"), 80, 3000);
            return;
        }
        bool flag = !storage.GetCenterInBlockEnvelope();
        storage.SetCenterInBlockEnvelope(flag);
        storage.SetBlockVoxelsOffsetAndAllign(blocksOffset, voxelsOffset, allign);
        ClearHighlights();
        UpdatePreview();
        progressHud?.SetCenterEnabled(flag);
        progressHud?.SetTransientMessage("center", flag ? Lang.T("Centering: ON") : Lang.T("Centering: OFF"), 60, 1500);
    }

    private void OnHudVoxelShiftToggle()
    {
        if (storage == null)
        {
            progressHud?.SetTransientMessage("notice", Lang.T("No model loaded"), 65, 2500);
            return;
        }
        if (AnyRunActive)
        {
            progressHud?.SetTransientMessage("shift", Lang.T("Can't change that while chiselling"), 80, 3000);
            return;
        }
        voxelShiftMode = !voxelShiftMode;
        if (previewMode)
        {
            progressHud?.SetWarning("hologram", BuildHologramHint(), 50);
        }
        progressHud?.SetTransientMessage("shift", voxelShiftMode ? Lang.T("Voxel-shift mode: ON") : Lang.T("Voxel-shift mode: OFF"), 60, 1800);
    }

    private void OnHudCarveToggle()
    {
        if (storage == null)
        {
            this.progressHud?.SetTransientMessage("notice", Lang.T("No model loaded"), 65, 2500);
            return;
        }
        if (AnyRunActive)
        {
            this.progressHud?.SetTransientMessage("carve", Lang.T("Can't change that while chiselling"), 80, 3000);
            return;
        }
        bool flag = additiveOverlay;
        int num = (CarveState + 1) % 3;
        carveMode = num != 0;
        additiveOverlay = num == 2;
        if (additiveOverlay != flag)
        {
            ClearHighlights();
            UpdatePreview();
        }
        this.progressHud?.SetCarveState(num);
        ProgressHud progressHud = this.progressHud;
        if (progressHud != null)
        {
            bool flag2 = false;
            if (1 == 0)
            {
            }
            string text = num switch
            {
                1 => Lang.T("Carve into blocks: ON — the blocks around are kept"),
                2 => Lang.T("Overlay: ON — adds the shape onto the block, keeps the rest"),
                _ => Lang.T("Carve into blocks: OFF — extra blocks in the area will be broken"),
            };
            if (1 == 0)
            {
            }
            string text2 = text;
            bool flag3 = false;
            progressHud.SetTransientMessage("carve", text2, 60, 2500);
        }
    }

    private void OnHudMirrorHToggle()
    {
        DoMirrorToggle(horizontal: true);
    }

    private void OnHudMirrorVToggle()
    {
        DoMirrorToggle(horizontal: false);
    }

    private void DoMirrorToggle(bool horizontal)
    {
        if (storage == null)
        {
            progressHud?.SetTransientMessage("notice", Lang.T("No model loaded"), 65, 2500);
            return;
        }
        if (AnyRunActive)
        {
            progressHud?.SetTransientMessage("mirror", Lang.T("Can't change that while chiselling"), 80, 3000);
            return;
        }
        if (horizontal)
        {
            storage.ToggleMirrorH(ScreenHorizontalWorldAxis());
        }
        else
        {
            storage.ToggleMirrorVert();
        }
        storage.SetBlockVoxelsOffsetAndAllign(blocksOffset, voxelsOffset, allign);
        ClearHighlights();
        UpdatePreview();
        bool flag = (horizontal ? (storage.GetMirrorHAxis() != 0) : storage.GetMirrorVert());
        progressHud?.SetTransientMessage("mirror", (!horizontal) ? (flag ? Lang.T("Mirror V: ON") : Lang.T("Mirror V: OFF")) : (flag ? Lang.T("Mirror H: ON") : Lang.T("Mirror H: OFF")), 60, 2500);
    }

    private int ScreenHorizontalWorldAxis()
    {
        if (capi?.World?.Player?.Entity == null)
        {
            return 1;
        }
        BlockFacing blockFacing = BlockFacing.HorizontalFromYaw(capi.World.Player.Entity.Pos.Yaw);
        return (blockFacing == BlockFacing.NORTH || blockFacing == BlockFacing.SOUTH) ? 1 : 3;
    }

    /// <summary>Deletes the loaded model's saved progress, unless it was saved in another world.</summary>
    private void DeleteOwnProgress()
    {
        string name = storage.GetFileName();
        if (ChiselConveyor.LoadProgress(name, WorldId) != null)
        {
            ChiselConveyor.DeleteProgressFile(name);
        }
    }

    private void OnHudStop()
    {
        afterBuild = null;
        restoredStorage = null;
        if (BuilderBusy)
        {
            builder.Stop();
        }
        HideBlockProjection();
        currentPlan = null;
        if (conveyor != null && conveyor.ChisellingActive())
        {
            conveyor.StopConveyor();
            CleanupConveyor();
        }
        if (storage != null)
        {
            DeleteOwnProgress();
        }
        built = false;
        builtStorage = null;
        readyPlaced = new HashSet<BlockPos>();
        loadToken.Next();
        startToken.Next();
        highlightToken.Next();
        startPending = false;
        hologram.SetModel(null);
        storage = null;
        hologram.SetVisible(v: false);
        previewMode = false;
        SetPlaced(false);
        MemoryRelease.Request(capi);
        progressHud.ClearAllWarnings();
        progressHud.Hide();
        ClearHighlights();
    }

    private bool OnToggleBrowser(KeyCombination kc)
    {
        if (browserDialog == null)
        {
            capi?.ShowChatMessage(Lang.L("[Auto Chisel 2] The mod window is not ready. Re-enter the world.", "[Auto Chisel 2] Окно мода не готово. Перезайдите в мир."));
            capi?.Logger.Warning("[AutoChisel] OnToggleBrowser: browserDialog is null");
            return true;
        }
        // The browser may be open while chiselling (e.g. to change the speed); loading another model stays blocked.
        try
        {
            if (browserDialog.IsOpened())
            {
                browserDialog.TryClose();
            }
            else
            {
                browserDialog.TryOpen();
            }
        }
        catch (Exception ex)
        {
            capi.Logger.Error("[AutoChisel] Browser toggle failed: " + ex);
            capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Cannot open the window: ", "[Auto Chisel 2] Не удалось открыть окно: ") + ex.Message);
        }
        return true;
    }

    private void OnGeneratedModel(VoxelsStorage generatedStorage)
    {
        if (AnyRunActive)
        {
            capi.ShowChatMessage(Lang.T("[Auto Chisel 2] Stop chiselling before loading another model."));
            return;
        }
        {
            loadToken.Next();
            startToken.Next();
            startPending = false;
            ForgetBuilt(generatedStorage);
            // The window's preview is done with; chiselling can take hours and has no use for it.
            ModelPreview.Forget(generatedStorage);
            storage = generatedStorage;
            ApplyRulesToStorage();
            HideBlockProjection();
            currentPlan = null;
            voxelsOffset = new Vec3i(0, 0, 0);
            previewMode = false;
            hologram.SetModel(null);
            hologram.SetVisible(v: false);
            highlightToken.Next();
            ClearHighlights();
            progressHud?.ClearAllWarnings();
            progressHud?.SetCenterEnabled(storage.GetCenterInBlockEnvelope());
            progressHud?.SetCarveState(CarveState);
            progressHud.ShowModelLoaded();
            hologramBeforeCopy = false;
            ShowPlacementState();
            MemoryRelease.Request(capi);
        }
    }

    private void OnModelSelectedFromBrowser(string filename, MaterialMapping mapping)
    {
        if (AnyRunActive)
        {
            capi.ShowChatMessage(Lang.T("[Auto Chisel 2] Stop chiselling before loading another model."));
            return;
        }
        int v = loadToken.Next();
        bool overlay = additiveOverlay;
        MaterialMapping mappingCopy = mapping?.Clone();
        // Reading the file and building the block data happen on a worker thread; the HUD shows percent.
        WorkProgress progress = new WorkProgress();
        StartLoadProgress(progress);
        BackgroundWork.RunModel(capi, delegate
        {
            progress.Stage(0f, 0.6f);
            VoxelsStorage voxelsStorage = new VoxelsStorage(filename, progress);
            if (voxelsStorage.SourceVoxelCount == 0)
            {
                return null;
            }
            voxelsStorage.MaterialMapping = mappingCopy ?? new MaterialMapping();
            voxelsStorage.SetFrontCardinal(mappingCopy?.CaptureFacing ?? 3);
            progress.Stage(0.6f, 1f);
            voxelsStorage.EnsureModel();
            return voxelsStorage;
        }, delegate (VoxelsStorage loaded)
        {
            StopLoadProgress(progress);
            if (!loadToken.IsCurrent(v))
            {
                return;
            }
            if (AnyRunActive)
            {
                return;
            }
            if (loaded == null || loaded.GetBlockCount() == 0)
            {
                capi.ShowChatMessage(string.Format(Lang.L("[Auto Chisel 2] Model '{0}' is empty or failed to load.", "[Auto Chisel 2] Модель «{0}» пустая или не загрузилась."), filename));
                return;
            }
            ApplyLoadedModel(loaded, null);
        }, delegate (Exception ex)
        {
            StopLoadProgress(progress);
            if (loadToken.IsCurrent(v))
            {
                capi.ShowChatMessage(Lang.L("[Auto Chisel 2] Error loading model: ", "[Auto Chisel 2] Ошибка загрузки модели: ") + ex.Message);
            }
        });
    }

    // ------------------------------------------------------------------ progress of loading / hologram

    private WorkProgress loadProgress;

    private long loadStartMs;

    private int loadChatShown;

    private long loadChatMs;

    private bool hologramProgressShown;

    private long progressTickId;

    private void StartLoadProgress(WorkProgress progress)
    {
        loadProgress = progress;
        loadStartMs = capi.ElapsedMilliseconds;
        loadChatShown = 0;
        loadChatMs = loadStartMs;
        progressHud?.SetWarning("loading", ProgressLine(progress, 0), 60);
        EnsureProgressTicker();
    }

    /// <summary>"Loading model… 40%", or the job's own name for conversions and exports.</summary>
    private static string ProgressLine(WorkProgress progress, int pct)
    {
        return (progress.Label != null) ? (progress.Label + "… " + pct + "%") : string.Format(Lang.T("Loading model… {0}%"), pct);
    }

    private void StopLoadProgress(WorkProgress progress)
    {
        if (progress == null || loadProgress == progress)
        {
            loadProgress = null;
            progressHud?.SetWarning("loading", null);
        }
    }

    /// <summary>Shows "Building hologram… N%" until the mesh is on screen, then the placement hint.</summary>
    private void StartHologramProgress()
    {
        hologramProgressShown = true;
        progressHud?.SetWarning("hologram", string.Format(Lang.T("Building hologram… {0}%"), 0), 50);
        EnsureProgressTicker();
    }

    private void EnsureProgressTicker()
    {
        if (progressTickId == 0)
        {
            progressTickId = capi.World.RegisterGameTickListener(OnProgressTick, 200);
        }
    }

    private void OnProgressTick(float dt)
    {
        if (loadProgress != null)
        {
            int pct = loadProgress.Percent;
            string label = loadProgress.Label;
            progressHud?.SetWarning("loading", ProgressLine(loadProgress, pct), 60);
            // Like copying: a chat line every 25 % for loads that take a while. Conversions and exports can
            // run for minutes: every 10 %, but not more often than every two seconds.
            long now = capi.ElapsedMilliseconds;
            int step = (label != null) ? 10 : 25;
            if (now - loadStartMs >= 1000 && pct >= loadChatShown + step && pct < 100 && (label == null || now - loadChatMs >= 2000))
            {
                loadChatShown = pct - pct % step;
                loadChatMs = now;
                capi.ShowChatMessage((label != null) ? ("[Auto Chisel 2] " + label + ": " + loadChatShown + "%") : string.Format(Lang.T("[Auto Chisel 2] Loading model: {0}%"), loadChatShown));
            }
        }
        if (hologramProgressShown)
        {
            if (hologram.IsBuilding)
            {
                progressHud?.SetWarning("hologram", string.Format(Lang.T("Building hologram… {0}%"), hologram.Progress.Percent), 50);
            }
            else
            {
                hologramProgressShown = false;
                progressHud?.SetWarning("hologram", previewMode ? BuildHologramHint() : null, 50);
            }
        }
        if (loadProgress == null && !hologramProgressShown)
        {
            capi.World.UnregisterGameTickListener(progressTickId);
            progressTickId = 0L;
        }
    }

    /// <summary>Makes an already loaded storage the active model (main thread).</summary>
    private void ApplyLoadedModel(VoxelsStorage loaded, MaterialMapping mapping)
    {
        if (loaded == null || AnyRunActive)
        {
            return;
        }
        loadToken.Next();
        startToken.Next();
        startPending = false;
        ForgetBuilt(loaded);
        restoredStorage = null;
        storage = loaded;
        if (mapping != null)
        {
            storage.MaterialMapping = mapping.Clone();
            storage.SetFrontCardinal(mapping.CaptureFacing);
        }
        else if (storage.MaterialMapping == null)
        {
            storage.MaterialMapping = new MaterialMapping();
        }
        ApplyRulesToStorage();
        HideBlockProjection();
        currentPlan = null;
        voxelsOffset = new Vec3i(0, 0, 0);
        previewMode = false;
        hologramProgressShown = false;
        loadProgress = null;
        // The hologram kept the previous model (and its mesh) alive until the new one was placed.
        hologram.SetModel(null);
        hologram.SetVisible(v: false);
        highlightToken.Next();
        ClearHighlights();
        progressHud?.ClearAllWarnings();
        progressHud?.SetCenterEnabled(storage.GetCenterInBlockEnvelope());
        progressHud?.SetCarveState(CarveState);
        progressHud.ShowModelLoaded();
        hologramBeforeCopy = false;
        ShowPlacementState();
        MemoryRelease.Request(capi);
    }

    private void OnRockGuardMissing(string text)
    {
        progressHud?.SetWarning("support", text, 92);
    }

    public override void Dispose()
    {
        RockGuard.MissingChanged -= OnRockGuardMissing;
        if (conveyor != null && conveyor.ChisellingActive())
        {
            conveyor.PauseConveyor();
        }
        try
        {
            SaveRunNow();
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[AutoChisel] Saving the run on leaving failed: " + ex.Message);
        }
        builder?.Stop();
        blockProjection?.Dispose();
        progressHud?.Hide();
        copyHud?.Hide();
        copying = false;
        copyMode?.Cancel();
        browserDialog?.Dispose();
        hologram?.Dispose();
        capi.Input.InWorldAction -= OnInWorldAction;
        capi.Event.LevelFinalize -= TryAutoRestore;
        Patchs.UnpatchAll();
        // Static caches would keep the world being left (blocks, stacks, the api) in memory until the game is closed.
        WorldCaches.Clear();
        base.Dispose();
    }

    private void DoTransform(string action)
    {
        if (storage != null && !AnyRunActive && !RestoredWaiting)
        {
            switch (action)
            {
                case "rotateCW":
                    storage.RotateY_CW();
                    break;
                case "rotateCCW":
                    storage.RotateY_CCW();
                    break;
                case "tiltUp":
                    storage.RotateX_CW();
                    break;
                case "tiltDown":
                    storage.RotateX_CCW();
                    break;
                case "rollCW":
                    storage.RotateZ_CW();
                    break;
                case "rollCCW":
                    storage.RotateZ_CCW();
                    break;
            }
            UpdatePreview();
        }
    }

    private void UpdatePreview()
    {
        if (storage != null)
        {
            storage.SetBlockVoxelsOffsetAndAllign(blocksOffset, voxelsOffset, allign);
            if (previewMode)
            {
                hologram.SetModel(storage);
                StartHologramProgress();
                return;
            }
            RefreshHighlightsAsync();
        }
    }

    private bool OnRotateCW(KeyCombination kc)
    {
        return voxelShiftMode ? DoVoxelShiftView(1, 0, 0) : DoHotkeyTransform("rotateCW");
    }

    private bool OnRotateCCW(KeyCombination kc)
    {
        return voxelShiftMode ? DoVoxelShiftView(-1, 0, 0) : DoHotkeyTransform("rotateCCW");
    }

    private bool OnTiltUp(KeyCombination kc)
    {
        if (!voxelShiftMode)
        {
            return DoHotkeyTransform("tiltUp");
        }
        return IsCtrlDown() ? DoVoxelShiftView(0, 0, 1) : DoVoxelShift(0, 1, 0);
    }

    private bool OnTiltDown(KeyCombination kc)
    {
        if (!voxelShiftMode)
        {
            return DoHotkeyTransform("tiltDown");
        }
        return IsCtrlDown() ? DoVoxelShiftView(0, 0, -1) : DoVoxelShift(0, -1, 0);
    }

    private bool OnRollCW(KeyCombination kc)
    {
        return voxelShiftMode ? DoVoxelShiftView(1, 0, 0) : DoHotkeyTransform("rollCW");
    }

    private bool OnRollCCW(KeyCombination kc)
    {
        return voxelShiftMode ? DoVoxelShiftView(-1, 0, 0) : DoHotkeyTransform("rollCCW");
    }

    private bool IsCtrlDown()
    {
        try
        {
            return capi.Input.KeyboardKeyState[3] || capi.Input.KeyboardKeyState[4];
        }
        catch
        {
            return false;
        }
    }

    private bool DoHotkeyTransform(string action)
    {
        if (storage == null || AnyRunActive || RestoredWaiting || copying)
        {
            return false;
        }
        DoTransform(action);
        return true;
    }

    private bool DoVoxelShift(int dx, int dy, int dz)
    {
        if (storage == null || AnyRunActive || RestoredWaiting || copying)
        {
            return false;
        }
        int step = ModSettings.Instance.VoxelShiftStep;
        voxelsOffset = new Vec3i(voxelsOffset.X + dx * step, voxelsOffset.Y + dy * step, voxelsOffset.Z + dz * step);
        storage.SetBlockVoxelsOffsetAndAllign(blocksOffset, voxelsOffset, allign);
        ClearHighlights();
        UpdatePreview();
        // Where the model is now, in the game's coordinates (to pass on for a shared build).
        progressHud?.SetTransientMessage("shift", CoordsText("   "), 60, 2500);
        return true;
    }

    private bool DoVoxelShiftView(int rightAmt, int upAmt, int fwdAmt)
    {
        EntityPlayer entityPlayer = capi?.World?.Player?.Entity;
        if (entityPlayer == null)
        {
            return DoVoxelShift(rightAmt, upAmt, fwdAmt);
        }
        BlockFacing blockFacing = BlockFacing.HorizontalFromYaw(entityPlayer.Pos.Yaw);
        int x = blockFacing.Normali.X;
        int z = blockFacing.Normali.Z;
        int dx = rightAmt * -z + fwdAmt * x;
        int dz = rightAmt * x + fwdAmt * z;
        return DoVoxelShift(dx, upAmt, dz);
    }

    private void OnProgressChanged(float percent)
    {
        int remainingSec = conveyor?.GetEstimatedRemainingSeconds() ?? (-1);
        progressHud.UpdateProgress(percent, remainingSec, conveyor?.ProgressLabel);
        SaveRunSometimes();
    }

    private void OnReachStateChanged(bool blocked)
    {
        progressHud?.SetWarning("reach", blocked ? Lang.T("Paused — move closer to the model") : null, 100);
    }

    private void OnChiselMissing(bool missing)
    {
        progressHud?.SetWarning("chisel", missing ? Lang.T("Take a chisel in your hand") : null, 90);
    }

    private void OnHammerMissing(bool missing)
    {
        progressHud?.SetWarning("hammer", missing ? Lang.T("Take a hammer in your left hand") : null, 90);
    }

    private void OnMaterialMissing(string blockName)
    {
        bool cursor = blockName == BlockBuilder.CursorBusy;
        if (cursor || BuilderBusy)
        {
            OnMouseBusy(cursor);
        }
        if (cursor)
        {
            blockName = null;
        }
        progressHud?.SetWarning("material", string.IsNullOrEmpty(blockName) ? null : string.Format(Lang.T("Not in your inventory: '{0}'"), blockName), 90);
    }

    private void OnMaterialWrongSide(string message)
    {
        progressHud?.SetWarning("wrongside", string.IsNullOrEmpty(message) ? null : message, 90);
    }

    private void OnServerLag(int delayMs)
    {
        progressHud?.SetWarning("lag", (delayMs > 0) ? string.Format(Lang.T("Paused — server delay {0} ms"), delayMs) : null, 80);
    }

    private void OnMouseBusy(bool busy)
    {
        progressHud?.SetWarning("mouse", busy ? Lang.T("Put away the item on your cursor — it blocks the work") : null, 95);
    }

    private void OnVerificationStatus(int pass, int remaining)
    {
        if (remaining <= 0)
        {
            progressHud?.SetWarning("verify", null);
            return;
        }
        string text = ((pass == 0) ? string.Format(Lang.T("Waiting for the server — {0} left to fix"), remaining) : string.Format(Lang.T("Checking, pass {0} — {1} left to fix"), pass, remaining));
        progressHud?.SetWarning("verify", text, 70);
    }

    private void CleanupConveyor()
    {
        if (conveyor != null)
        {
            conveyor.OnProgressChanged -= OnProgressChanged;
            conveyor.OnCompleted -= OnChiselingCompleted;
            conveyor.OnReachStateChanged -= OnReachStateChanged;
            conveyor.OnChiselMissingChanged -= OnChiselMissing;
            conveyor.OnHammerMissingChanged -= OnHammerMissing;
            conveyor.OnMaterialMissingChanged -= OnMaterialMissing;
            conveyor.OnMaterialWrongSideChanged -= OnMaterialWrongSide;
            conveyor.OnVerificationStatusChanged -= OnVerificationStatus;
            conveyor.OnMouseBusyChanged -= OnMouseBusy;
            conveyor.OnServerLagChanged -= OnServerLag;
            conveyor.ReleaseInventory();
            conveyor = null;
        }
        progressHud?.SetWarning("lag", null);
        progressHud?.SetWarning("reach", null);
        progressHud?.SetWarning("chisel", null);
        progressHud?.SetWarning("hammer", null);
        progressHud?.SetWarning("material", null);
        progressHud?.SetWarning("wrongside", null);
        progressHud?.SetWarning("verify", null);
        progressHud?.SetWarning("mouse", null);
        progressHud?.SetWarning("support", null);
    }

    private void OnChiselingCompleted()
    {
        int num = conveyor?.SkippedAirBlocks ?? 0;
        if (storage != null)
        {
            // Also when there was nothing to chisel after the build: the file still said "building".
            DeleteOwnProgress();
        }
        built = false;
        builtStorage = null;
        readyPlaced = new HashSet<BlockPos>();
        HideBlockProjection();
        currentPlan = null;
        progressHud.ClearAllWarnings();
        progressHud.Hide();
        ClearHighlights();
        CleanupConveyor();
        hologram.SetModel(null);
        hologram.SetVisible(v: false);
        previewMode = false;
        storage = null;
        MemoryRelease.Request(capi);
        if (num > 0)
        {
            capi.ShowChatMessage(string.Format(Lang.L("[Auto Chisel 2] {0} block position(s) had no block to chisel and were skipped. Fill the model footprint with the base block, then run again.", "[Auto Chisel 2] Пропущено позиций без блока: {0}. Заполните место модели основным блоком и запустите снова."), num));
        }
    }

    private void HiLightModelBlocks(List<BlockPos> blockPosList)
    {
        List<int> colors = new List<int> { ColorUtil.ToRgba(100, 0, 250, 0) };
        capi.World.HighlightBlocks(capi.World.Player, hLMBID, blockPosList, colors);
    }

    private void HiLightModelDimension(List<BlockPos> blockPosList)
    {
        List<int> colors = new List<int> { ColorUtil.ToRgba(100, 0, 0, 250) };
        capi.World.HighlightBlocks(capi.World.Player, hLMDID, blockPosList, colors, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Cube);
    }

    private void ClearHighlights()
    {
        capi.World.HighlightBlocks(capi.World.Player, hLMDID, new List<BlockPos>(), EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Cube);
        capi.World.HighlightBlocks(capi.World.Player, hLMBID, new List<BlockPos>(), EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Cube);
    }
}
