using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Path = System.IO.Path;

namespace AutomaticChiselling;

/// <summary>
/// "Converter" tab: our models → WorldEdit .json, .vox ↔ compact .chisel, and WorldEdit / Schematica .json →
/// model, each as a list with buttons per file. A model is loaded by itself for the export, the loaded one
/// is exported as it is placed now.
/// </summary>
public partial class ModelBrowserDialog
{
    public const int TAB_CONVERT = 7;

    /// <summary>Width of the drawn arrow plus the gap before the format name on a convert button.</summary>
    private const double ConvertArrowW = 16.0;

    private const double ConvertArrowGap = 5.0;

    private static double ArrowButtonW(string ext, double min)
    {
        return Math.Ceiling(Math.Max(min, TextW(CairoFont.ButtonText(), ext) + ConvertArrowW + ConvertArrowGap + 28.0));
    }

    /// <summary>"Convert to &lt;ext&gt;" button: a drawn arrow, then the format name, centred together.</summary>
    private void AddArrowButton(GuiElementContainer container, string ext, double x, double y, double w, Action onClick)
    {
        // Leading spaces push the centred name right to make room for the arrow.
        CairoFont font = CairoFont.ButtonText();
        font.UnscaledFontsize = FixedSizeTextButton.WordSize;
        double spaceW = Math.Max(1.0, TextW(font, " "));
        int spaces = (int)Math.Ceiling((ConvertArrowW + ConvertArrowGap) / spaceW);
        string label = new string(' ', spaces) + ext;
        container.Add(new FixedSizeTextButton(capi, label, font, CairoFont.ButtonPressedText(), delegate
        {
            onClick();
            return true;
        }, ElementBounds.Fixed(x, y, w, CtrlH), convertBusy ? EnumButtonStyle.Small : EnumButtonStyle.Normal));
        double textW = TextW(font, label);
        double ax = x + (w - textW) / 2.0;
        container.Add(new TitleIcon(capi, ElementBounds.Fixed(ax - 2.0, y + (CtrlH - 20.0) / 2.0, 20.0, 20.0), DrawConvertArrowIcon, () => false));
    }

    /// <summary>Right arrow: a thick shaft and a triangular head.</summary>
    private static void DrawConvertArrowIcon(Context ctx, double x, double y, double s)
    {
        double cy = y + s / 2.0;
        double shaft = s * 0.16;
        double headX = x + s * 0.52;
        ctx.NewPath();
        ctx.Rectangle(x + s * 0.04, cy - shaft / 2.0, headX - x - s * 0.04 + 0.5, shaft);
        ctx.Fill();
        ctx.NewPath();
        ctx.MoveTo(headX, y + s * 0.16);
        ctx.LineTo(x + s * 0.96, cy);
        ctx.LineTo(headX, y + s * 0.84);
        ctx.ClosePath();
        ctx.Fill();
    }

    private float lastConvertScroll;

    private bool convertBusy;

    private string convertStatus;

    /// <summary>The .json file whose delete button was pressed once (the second press deletes).</summary>
    private string pendingJsonDelete;

    /// <summary>Same for a .vox model (its name).</summary>
    private string pendingVoxDelete;

    private void OnConvertScrollChanged(float value)
    {
        lastConvertScroll = value;
        GuiElementContainer c = base.SingleComposer?.GetContainer("convert-content");
        if (c != null)
        {
            c.Bounds.fixedY = 3f - value;
            c.Bounds.CalcWorldBounds();
        }
    }

    private int BuildConvertTab(GuiComposer comp)
    {
        GuiElementContainer container = comp.GetContainer("convert-content");
        ModSettings s = ModSettings.Instance;
        // The file rows span the whole container, right up to the scrollbar, like the rows of the Models tab.
        const double RowW = ModelRowW;
        // Free space in a row around its text and buttons: the same on the left, on the right, above and below.
        const double RowPad = 6.0;
        // Everything else lines up with what is inside the rows.
        const double X = RowPad;
        const double Right = RowW - RowPad;
        double y = TabTextTop;
        CairoFont head = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
        CairoFont label = CairoFont.WhiteSmallishText();
        CairoFont note = CairoFont.WhiteDetailText().WithColor(NoteColor);
        CairoFont small = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.62, 0.7, 1.0 });
        string lPlain = Lang.L("Whole blocks as regular blocks", "Целые блоки — обычными блоками");
        string lAll = Lang.L("Keep other blocks (stairs, doors…)", "Сохранять остальные блоки (ступени, двери…)");
        double ctrlX;
        if (!string.IsNullOrEmpty(convertStatus))
        {
            y += AddWrapped(container, convertStatus, X, y, Right - X, CairoFont.WhiteSmallishText().WithColor(new double[4] { 0.85, 1.0, 0.75, 1.0 })) + 12.0;
        }
        VoxelsStorage active = GetActiveStorage?.Invoke();

        // ---- model → .json / .vox / .chisel
        container.Add(new GuiElementStaticText(capi, Lang.L("Models → WorldEdit .json, .vox, compact .chisel", "Модели → WorldEdit .json, .vox, компактный .chisel"), EnumTextOrientation.Left, ElementBounds.Fixed(X, y, Right - X, 22.0), head));
        y += 26.0;
        y += AddWrapped(container, Lang.L(
            "The mod keeps its models in the compact .chisel format: the same voxels, colours and palette as a .vox, in a file tens to hundreds of times smaller that loads and saves without filling the memory, with the model's materials inside — send the file to someone and it arrives with its materials. \"→ .chisel\" converts a .vox (checked voxel for voxel; the .vox then goes to the recycle bin); a .vox you assign materials to is converted by itself, as a .vox can't keep them. \"→ .vox\" writes a plain MagicaVoxel file (without materials) to autochisel/exports.",
            "Мод хранит модели в компактном формате .chisel: те же воксели, цвета и палитра, что в .vox, но файл в десятки–сотни раз меньше, загрузка и сохранение не забивают память, а материалы модели лежат внутри — отправьте файл кому-нибудь, и он придёт с материалами. «→ .chisel» переводит .vox (сверяется воксель в воксель; сам .vox после этого уходит в корзину); .vox, которому назначили материалы, переводится сам — в .vox их не сохранить. «→ .vox» пишет обычный файл MagicaVoxel (без материалов) в autochisel/exports."), X, y, Right - X, note) + 10.0;
        y += AddWrapped(container, Lang.L(
            "Writes the model to VintagestoryData/WorldEdit/<name>.json with its materials and your replacements (switched-off materials left out). The loaded model is written as it is placed now (rotation, mirror). Chisel blocks keep their exact shape; colours without a material get one from the current palette. Paste with WorldEdit (/we import) or Schematica.",
            "Пишет модель в VintagestoryData/WorldEdit/<имя>.json с её материалами и вашими заменами (без отключённых материалов). Загруженная модель пишется так, как стоит сейчас (поворот, зеркало). Чизел-блоки сохраняют точную форму; цветам без материала он подбирается из текущей палитры. Вставка — WorldEdit (/we import) или Schematica."), X, y, Right - X, note) + 10.0;
        ctrlX = InlineX(lPlain, label, X);
        y += AddRowLabel(container, lPlain, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.ExportFullAsPlain, delegate
        {
            s.ExportFullAsPlain = !s.ExportFullAsPlain;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, s.ExportFullAsPlain
            ? Lang.L("ON: an uncut block of one material is written as that block (lighter file, normal blocks in the world).", "ВКЛ: нетронутый блок одного материала пишется как этот блок (файл легче, в мире обычные блоки).")
            : Lang.L("OFF: every block is a chisel block.", "ВЫКЛ: каждый блок — чизел-блок."), X, y, Right - X, note) + 10.0;
        // Every model, subfolders included (the Models tab shows one folder at a time).
        if (allModels.Count == 0)
        {
            y += AddWrapped(container, Lang.L("No models found.", "Модели не найдены."), X, y, Right - X, label) + 10.0;
        }
        string toJson = ".json";
        double toJsonW = ArrowButtonW(toJson, 96.0);
        string toVoxFile = ".vox";
        string toCompact = ".chisel";
        double toFormatW = Math.Max(ArrowButtonW(toVoxFile, 96.0), ArrowButtonW(toCompact, 96.0));
        string delText = Lang.L("Delete", "Удалить");
        string sureText = Lang.L("Sure?", "Точно?");
        double delW = Math.Max(ButtonW(delText, 90.0), ButtonW(sureText, 90.0));
        // The text ends where the three buttons begin.
        double modelTextW = RowW - toJsonW - toFormatW - delW - RowPad * 4.0 - 10.0;
        foreach (ModelInfo mi in allModels)
        {
            string name = mi.FileName;
            bool compact = ModelFiles.IsCompactName(mi.Extension);
            bool isLoaded = active != null && string.Equals(active.GetFileName(), name, StringComparison.OrdinalIgnoreCase);
            List<string> parts = new List<string>();
            if (isLoaded)
            {
                parts.Add(Lang.L("loaded", "загружена"));
            }
            if (mi.StatsLoaded && !mi.LoadFailed)
            {
                parts.Add($"{mi.SizeX}×{mi.SizeY}×{mi.SizeZ}");
                parts.Add(string.Format(Lang.L("{0} blocks", "блоков {0}"), mi.BlockCount));
            }
            int assigned = MappingFor(name)?.AssignedCount ?? 0;
            parts.Add(assigned > 0 ? string.Format(Lang.L("{0} materials", "материалов {0}"), assigned) : Lang.L("no materials yet", "материалы не назначены"));
            parts.Add(mi.Extension + " " + FormatSize(mi.FileSize));
            AddFileRow(container, 0.0, y, RowW, isLoaded, name, string.Join(" · ", parts), label, small, modelTextW);
            double bx = Right - toJsonW;
            AddArrowButton(container, toJson, bx, y + 6.0, toJsonW, delegate
            {
                ExportModel(name);
            });
            bx -= toFormatW + 6.0;
            AddArrowButton(container, compact ? toVoxFile : toCompact, bx, y + 6.0, toFormatW, delegate
            {
                if (compact)
                {
                    ExportModelAsVox(name);
                }
                else
                {
                    CompactModel(name);
                }
            });
            bx -= delW + 6.0;
            bool confirming = string.Equals(pendingVoxDelete, name, StringComparison.OrdinalIgnoreCase);
            AddDeleteButton(container, bx, y + 6.0, delW, confirming ? sureText : delText, confirming, delegate
            {
                DeleteModelFile(name);
            });
            y += 44.0;
        }
        y += 18.0;

        // ---- .json → model
        container.Add(new GuiElementStaticText(capi, Lang.L("WorldEdit / Schematica .json → model (.chisel)", "WorldEdit / Schematica .json → модель (.chisel)"), EnumTextOrientation.Left, ElementBounds.Fixed(X, y, Right - X, 22.0), head));
        y += 26.0;
        y += AddWrapped(container, Lang.L(
            "Turns a schematic into a model with its materials already assigned and loads it: chisel blocks keep their voxels, whole blocks become blocks of their material, stairs and slabs keep their shape. Then place it like any model — build, chisel, or both.",
            "Превращает схему в модель с уже назначенными материалами и загружает её: чизел-блоки сохраняют воксели, целые блоки становятся блоками своего материала, ступени и плиты — своей формой. Дальше ставьте её как любую модель — стройкой, чизлом или обоими."), X, y, Right - X, note) + 10.0;
        ctrlX = InlineX(lAll, label, X);
        y += AddRowLabel(container, lAll, X, y, ctrlX, label, Right);
        AddToggle(container, ctrlX, y, s.ImportAllBlocks, delegate
        {
            s.ImportAllBlocks = !s.ImportAllBlocks;
            s.Save(capi);
            SetupDialog();
            return true;
        });
        y += CtrlH + 6.0;
        y += AddWrapped(container, s.ImportAllBlocks
            ? Lang.L("ON: blocks that can't be chiselled (doors, vessels, lamps…) are kept as full blocks; only the builder places them (with \"Place other blocks\" on).", "ВКЛ: блоки, которые нельзя чизлить (двери, сосуды, лампы…), сохраняются как полные блоки; ставит их только строитель (при включённом «Ставить остальные блоки»).")
            : Lang.L("OFF: only chisel blocks and blocks the chisel accepts are imported.", "ВЫКЛ: импортируются только чизел-блоки и блоки, которые можно чизлить."), X, y, Right - X, note) + 10.0;
        string[] files = ModPaths.GetAllSchematicFiles();
        if (files.Length == 0)
        {
            y += AddWrapped(container, Lang.L("No .json files in VintagestoryData/WorldEdit or VintagestoryData/Schematics.", "В VintagestoryData/WorldEdit и VintagestoryData/Schematics нет файлов .json."), X, y, Right - X, label);
            return (int)Math.Ceiling(y + TabEndText);
        }
        string toVox = ".chisel";
        double toVoxW = ArrowButtonW(toVox, 110.0);
        foreach (string file in files)
        {
            string rel = file;
            try
            {
                rel = Path.GetRelativePath(GamePaths.DataPath, file);
            }
            catch
            {
            }
            long size = 0;
            DateTime when = DateTime.MinValue;
            try
            {
                FileInfo fi = new FileInfo(file);
                size = fi.Length;
                when = fi.LastWriteTime;
            }
            catch
            {
            }
            string captured = file;
            bool confirming = string.Equals(pendingJsonDelete, file, StringComparison.OrdinalIgnoreCase);
            AddFileRow(container, 0.0, y, RowW, false, Path.GetFileNameWithoutExtension(file), $"{rel} · {FormatSize(size)} · {when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}", label, small, RowW - toVoxW - delW - RowPad * 3.0 - 10.0);
            double bx = Right - toVoxW;
            AddArrowButton(container, toVox, bx, y + 6.0, toVoxW, delegate
            {
                pendingJsonDelete = null;
                ImportSchematic(captured);
            });
            bx -= delW + 6.0;
            AddDeleteButton(container, bx, y + 6.0, delW, confirming ? sureText : delText, confirming, delegate
            {
                DeleteSchematic(captured);
            });
            y += 44.0;
        }
        return (int)Math.Ceiling(y - 4.0 + TabEndRow); // the step of a 40 px row is 44
    }

    private void AddDeleteButton(GuiElementContainer container, double x, double y, double w, string text, bool confirming, Action onClick)
    {
        CairoFont font = CairoFont.ButtonText().WithColor(confirming ? new double[4] { 1.0, 0.55, 0.45, 1.0 } : new double[4] { 0.85, 0.8, 0.75, 1.0 });
        container.Add(new FixedSizeTextButton(capi, text, font, CairoFont.ButtonPressedText(), delegate
        {
            onClick();
            return true;
        }, ElementBounds.Fixed(x, y, w, CtrlH), confirming ? EnumButtonStyle.Normal : EnumButtonStyle.Small));
    }

    /// <summary>
    /// First press asks, the second one moves models/&lt;name&gt;.vox to the recycle bin and forgets its
    /// materials, rules and saved progress. The loaded model can't be deleted while it is being built or chiselled.
    /// </summary>
    private void DeleteModelFile(string name)
    {
        pendingJsonDelete = null;
        if (!string.Equals(pendingVoxDelete, name, StringComparison.OrdinalIgnoreCase))
        {
            pendingVoxDelete = name;
            SetupDialog();
            return;
        }
        pendingVoxDelete = null;
        VoxelsStorage active = GetActiveStorage?.Invoke();
        if (active != null && string.Equals(active.GetFileName(), name, StringComparison.OrdinalIgnoreCase) && (IsRunActive?.Invoke() ?? false))
        {
            convertStatus = string.Format(Lang.L("{0} is being built or chiselled now: stop the run first.", "{0} сейчас строится или чизлится: сначала остановите работу."), name);
            SetupDialog();
            return;
        }
        string shown = name + ModelFiles.ExtensionOf(name);
        try
        {
            bool recycled = true;
            ModelFiles.Delete(name, delegate (string path)
            {
                recycled &= RecycleOrDelete(path);
            });
            if (sessionMaterialMappings.Remove(name))
            {
                SavePersistedMappings();
            }
            ChiselConveyor.DeleteProgressFile(name);
            OriginalMaterials.Remove(name);
            convertStatus = string.Format(recycled ? Lang.L("{0} moved to the recycle bin.", "{0} перемещён в корзину.") : Lang.L("{0} deleted.", "{0} удалён."), shown);
        }
        catch (Exception ex)
        {
            convertStatus = string.Format(Lang.L("Can't delete {0}: {1}", "Не удалось удалить {0}: {1}"), shown, ex.Message);
            capi.Logger.Warning("[AutoChisel] Delete failed for " + shown + ": " + ex.Message);
        }
        NotifyModelSaved();
        SetupDialog();
    }

    /// <summary>Moves a file to the recycle bin; deletes it where there is none. True when it was recycled.</summary>
    private static bool RecycleOrDelete(string path)
    {
        bool recycled = false;
        try
        {
            SendToRecycleBin(path);
            recycled = !File.Exists(path);
        }
        catch
        {
        }
        if (!recycled && File.Exists(path))
        {
            File.Delete(path);
        }
        return recycled;
    }

    /// <summary>.vox models whose conversion failed this session: not tried again by itself.</summary>
    private readonly HashSet<string> autoConvertFailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// "→ .chisel": converts models/&lt;name&gt;.vox into the compact format on a worker thread. The new file is
    /// compared with the .vox voxel for voxel before the .vox is moved to the recycle bin; the materials
    /// (kept in memory for the .vox) then go into the new file, and saved progress stays with
    /// the model (it goes by its name).
    /// </summary>
    private void CompactModel(string name)
    {
        if (convertBusy || string.IsNullOrEmpty(name))
        {
            return;
        }
        string voxPath = Path.Combine(ModPaths.Models, name) + ModelFiles.VoxExt;
        if (!File.Exists(voxPath))
        {
            return;
        }
        pendingJsonDelete = null;
        pendingVoxDelete = null;
        convertBusy = true;
        convertStatus = string.Format(Lang.L("Converting {0} to .chisel…", "Перевод {0} в .chisel…"), name + ModelFiles.VoxExt);
        if (IsOpened())
        {
            SetupDialog();
        }
        WorkProgress progress = StartConvertProgress(string.Format(Lang.L("Converting {0} to .chisel", "Перевод {0} в .chisel"), name + ModelFiles.VoxExt));
        BackgroundWork.RunModel(capi, () => ModelConvert.VoxToCompact(voxPath, ModelFiles.CompactPath(name), progress.Report, true), delegate (ModelConvert.Result r)
        {
            OnLoadFinished?.Invoke(progress);
            convertBusy = false;
            bool recycled = false;
            string keep = null;
            try
            {
                recycled = RecycleOrDelete(voxPath);
            }
            catch (Exception ex)
            {
                keep = ex.Message;
            }
            convertStatus = string.Format(Lang.L("{0}: {1} → {2} ({3:N0} voxels, checked against the .vox).", "{0}: {1} → {2} (вокселей {3:N0}, сверено с .vox)."), name + ModelFiles.CompactExt, FormatSize(r.SizeBefore), FormatSize(r.SizeAfter), r.Voxels)
                + " " + ((keep != null)
                    ? string.Format(Lang.L("The .vox could not be removed: {0}", "Не удалось убрать .vox: {0}"), keep)
                    : (recycled ? Lang.L("The .vox is in the recycle bin.", "Файл .vox в корзине.") : Lang.L("The .vox was deleted.", "Файл .vox удалён.")));
            string savedStatus = convertStatus;
            // The materials the .vox could not hold go into the new file; the next .vox with materials, if any, is converted.
            ModelMaterials.Refresh();
            SavePersistedMappings();
            PrepareSavedCard(name, r.CardSource, () => capi.ShowChatMessage("[Auto Chisel 2] " + savedStatus));
            if (IsOpened())
            {
                SetupDialog();
            }
        }, delegate (Exception ex)
        {
            OnLoadFinished?.Invoke(progress);
            convertBusy = false;
            autoConvertFailed.Add(name);
            convertStatus = string.Format(Lang.L("Can't convert {0}: {1}", "Не удалось перевести {0}: {1}"), name + ModelFiles.VoxExt, ex.Message);
            capi.Logger.Warning("[AutoChisel] " + convertStatus);
            if (ModelMaterials.VoxWithMaterials().Contains(name))
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + convertStatus + " " + Lang.L("Its materials are kept only until the game is closed: convert it in the Converter tab.", "Её материалы хранятся только до выхода из игры: переведите её на вкладке «Конвертер»."));
            }
            if (IsOpened())
            {
                SetupDialog();
            }
            // A .vox that got materials meanwhile had to wait.
            SavePersistedMappings();
        });
    }

    /// <summary>"→ .vox": writes the model as a plain MagicaVoxel file into autochisel/exports.</summary>
    private void ExportModelAsVox(string name)
    {
        if (convertBusy || string.IsNullOrEmpty(name))
        {
            return;
        }
        string modelPath = ModelFiles.Find(name);
        if (modelPath == null)
        {
            return;
        }
        pendingJsonDelete = null;
        pendingVoxDelete = null;
        convertBusy = true;
        convertStatus = string.Format(Lang.L("Writing {0}.vox…", "Запись {0}.vox…"), name);
        SetupDialog();
        string dir = ModelFiles.Exports;
        WorkProgress progress = StartConvertProgress(string.Format(Lang.L("Writing {0}.vox", "Запись {0}.vox"), name));
        BackgroundWork.Run(capi, delegate
        {
            Directory.CreateDirectory(dir);
            string file = SchematicConverter.UniqueName(dir, name, ModelFiles.VoxExt);
            return ModelConvert.ToVox(modelPath, Path.Combine(dir, file) + ModelFiles.VoxExt, progress.Report);
        }, delegate (ModelConvert.Result r)
        {
            OnLoadFinished?.Invoke(progress);
            convertBusy = false;
            convertStatus = string.Format(Lang.L("Saved exports/{0}: {1:N0} voxels, {2}.", "Сохранено exports/{0}: вокселей {1:N0}, {2}."), Path.GetFileName(r.FilePath), r.Voxels, FormatSize(r.SizeAfter));
            capi.ShowChatMessage("[Auto Chisel 2] " + convertStatus);
            if (IsOpened())
            {
                SetupDialog();
            }
            // A .vox that got materials meanwhile had to wait.
            SavePersistedMappings();
        }, delegate (Exception ex)
        {
            OnLoadFinished?.Invoke(progress);
            convertBusy = false;
            convertStatus = string.Format(Lang.L("Can't write {0}: {1}", "Не удалось записать {0}: {1}"), name + ModelFiles.VoxExt, ex.Message);
            capi.Logger.Warning("[AutoChisel] " + convertStatus);
            if (IsOpened())
            {
                SetupDialog();
            }
            // A .vox that got materials meanwhile had to wait.
            SavePersistedMappings();
        });
    }

    /// <summary>
    /// Progress of a conversion, shown the way a model load is: a line on screen with the percentage and
    /// chat lines as it goes. The caller reports into the result and hands it to OnLoadFinished at the end.
    /// </summary>
    private WorkProgress StartConvertProgress(string label)
    {
        WorkProgress progress = new WorkProgress { Label = label };
        OnLoadStarted?.Invoke(progress);
        return progress;
    }

    private void AddFileRow(GuiElementContainer container, double x, double y, double w, bool highlight, string title, string detail, CairoFont label, CairoFont small, double textW)
    {
        container.Add(new GuiElementCustomDraw(capi, ElementBounds.Fixed(x, y, w, 40.0), delegate (Context ctx, ImageSurface surface, ElementBounds b)
        {
            if (highlight)
            {
                ctx.SetSourceRGBA(0.16, 0.2, 0.15, 0.85);
            }
            else
            {
                ctx.SetSourceRGBA(0.12, 0.13, 0.15, 0.7);
            }
            RoundRect(ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight, 3.0);
            ctx.Fill();
        }));
        // Room left for the buttons on the right.
        container.Add(new GuiElementStaticText(capi, Ellipsize(label, title, textW), EnumTextOrientation.Left, ElementBounds.Fixed(x + 6.0, y + 2.0, textW + 10.0, 20.0), label));
        container.Add(new GuiElementStaticText(capi, Ellipsize(small, detail, textW), EnumTextOrientation.Left, ElementBounds.Fixed(x + 6.0, y + 22.0, textW + 10.0, 16.0), small));
    }

    private MaterialMapping MappingFor(string modelName)
    {
        if (string.IsNullOrEmpty(modelName))
        {
            return null;
        }
        return sessionMaterialMappings.TryGetValue(modelName, out MaterialMapping m) ? m : null;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1048576)
        {
            return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
        return Math.Max(1L, bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB";
    }

    /// <summary>Exports a model by name: the loaded one as placed, any other one loaded for this from its file.</summary>
    private void ExportModel(string name)
    {
        if (convertBusy || string.IsNullOrEmpty(name))
        {
            return;
        }
        pendingJsonDelete = null;
        pendingVoxDelete = null;
        convertBusy = true;
        convertStatus = string.Format(Lang.L("Exporting {0}…", "Экспорт {0}…"), name);
        SetupDialog();
        VoxelsStorage active = GetActiveStorage?.Invoke();
        if (active != null && string.Equals(active.GetFileName(), name, StringComparison.OrdinalIgnoreCase))
        {
            RunExport(active, name);
            return;
        }
        LoadStorageAsync(name, delegate (VoxelsStorage st)
        {
            if (st == null)
            {
                convertBusy = false;
                convertStatus = string.Format(Lang.L("Export failed: can't read {0}.", "Экспорт не удался: не читается {0}."), name + ModelFiles.ExtensionOf(name));
                if (IsOpened())
                {
                    SetupDialog();
                }
                SavePersistedMappings();
                return;
            }
            st.MaterialMapping = MappingFor(name)?.Clone() ?? new MaterialMapping();
            // Switched-off materials are left out of the model itself, like for the loaded one.
            st.SetExcludedIndices(MaterialRulesStore.For(name).ExcludedIndices(st.MaterialMapping));
            RunExport(st, name);
        });
    }

    private void RunExport(VoxelsStorage st, string name)
    {
        MaterialMapping effective = MaterialRotation.Apply(capi, MaterialRulesStore.For(st.GetFileName()).Apply(st.MaterialMapping ?? new MaterialMapping()), st);
        WorkProgress progress = StartConvertProgress(string.Format(Lang.L("Exporting {0} to .json", "Экспорт {0} в .json"), name));
        SchematicConverter.ExportAsync(capi, st, effective, name, delegate (SchematicConverter.ExportResult r)
        {
            OnLoadFinished?.Invoke(progress);
            convertBusy = false;
            if (r.Error != null)
            {
                convertStatus = Lang.L("Export failed: ", "Экспорт не удался: ") + r.Error;
            }
            else
            {
                string fname = Path.GetFileName(r.FilePath);
                convertStatus = string.Format(Lang.L("Saved WorldEdit/{0}: {1} blocks, {2} of them chisel blocks.", "Сохранено WorldEdit/{0}: блоков {1}, из них чизел-блоков {2}."), fname, r.Blocks, r.ChiselBlocks)
                    + ((r.AutoPicked > 0) ? (" " + string.Format(Lang.L("{0} colours had no material and were picked from the palette.", "{0} цветам без материала он подобран из палитры."), r.AutoPicked)) : "");
                capi.ShowChatMessage("[Auto Chisel 2] " + convertStatus + " " + string.Format(Lang.L("Paste: /we import {0}", "Вставка: /we import {0}"), Path.GetFileNameWithoutExtension(fname)));
            }
            if (IsOpened())
            {
                SetupDialog();
            }
            // A .vox that got materials meanwhile had to wait.
            SavePersistedMappings();
        }, progress);
    }

    private void ImportSchematic(string file)
    {
        if (convertBusy)
        {
            return;
        }
        convertBusy = true;
        convertStatus = string.Format(Lang.L("Importing {0}…", "Импорт {0}…"), Path.GetFileName(file));
        SetupDialog();
        string name = Path.GetFileNameWithoutExtension(file);
        WorkProgress progress = StartConvertProgress(string.Format(Lang.L("Importing {0}", "Импорт {0}"), Path.GetFileName(file)));
        SchematicConverter.ImportAsync(capi, file, name, ModSettings.Instance.ImportAllBlocks, delegate (SchematicConverter.ImportResult r)
        {
            OnLoadFinished?.Invoke(progress);
            convertBusy = false;
            if (r.Error != null)
            {
                convertStatus = Lang.L("Import failed: ", "Импорт не удался: ") + r.Error;
            }
            else
            {
                RegisterMappingForFile(r.ModelName, r.Mapping);
                OriginalMaterials.Set(r.ModelName, r.Mapping);
                convertStatus = string.Format(Lang.L("Imported as models/{0}.chisel: {1} blocks ({2} chisel blocks), {3} materials.", "Импортировано в models/{0}.chisel: блоков {1} (чизел-блоков {2}), материалов {3}."), r.ModelName, r.Blocks, r.ChiselBlocks, r.Materials);
                if (r.MergedMaterials > 0)
                {
                    convertStatus += " " + string.Format(Lang.L("{0} materials over the 255-colour limit were merged into the closest colour.", "{0} материалов сверх лимита 255 цветов слиты с ближайшим цветом."), r.MergedMaterials);
                }
                if (r.SkippedBlocks > 0)
                {
                    convertStatus += " " + string.Format(Lang.L("{0} blocks skipped (air, liquids, unknown or other blocks).", "Пропущено блоков: {0} (воздух, жидкости, неизвестные или прочие блоки)."), r.SkippedBlocks);
                }
                string savedStatus = convertStatus;
                PrepareSavedCard(r.ModelName, () => r.Storage, () =>
                {
                    capi.ShowChatMessage("[Auto Chisel 2] " + savedStatus);
                    if (r.Storage != null && !(IsRunActive?.Invoke() ?? false))
                    {
                        OnModelImported?.Invoke(r.Storage, r.Mapping);
                        capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("Loaded — right-click a block with an empty hand to place it.", "Загружено — ПКМ пустой рукой по блоку, чтобы поставить."));
                    }
                });
            }
            if (IsOpened())
            {
                SetupDialog();
            }
            // A .vox that got materials meanwhile had to wait.
            SavePersistedMappings();
        }, progress);
    }

    /// <summary>Separate method: where the VisualBasic library is missing only this call fails.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void SendToRecycleBin(string file)
    {
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }

    /// <summary>First press asks, the second one moves the file to the recycle bin (deletes it where there is none).</summary>
    private void DeleteSchematic(string file)
    {
        pendingVoxDelete = null;
        if (!string.Equals(pendingJsonDelete, file, StringComparison.OrdinalIgnoreCase))
        {
            pendingJsonDelete = file;
            SetupDialog();
            return;
        }
        pendingJsonDelete = null;
        string fname = Path.GetFileName(file);
        try
        {
            if (File.Exists(file))
            {
                bool recycled = false;
                try
                {
                    SendToRecycleBin(file);
                    recycled = !File.Exists(file);
                }
                catch
                {
                }
                if (!recycled && File.Exists(file))
                {
                    File.Delete(file);
                }
                convertStatus = string.Format(recycled ? Lang.L("{0} moved to the recycle bin.", "{0} перемещён в корзину.") : Lang.L("{0} deleted.", "{0} удалён."), fname);
            }
        }
        catch (Exception ex)
        {
            convertStatus = string.Format(Lang.L("Can't delete {0}: {1}", "Не удалось удалить {0}: {1}"), fname, ex.Message);
            capi.Logger.Warning("[AutoChisel] Delete failed for " + file + ": " + ex.Message);
        }
        SetupDialog();
    }
}
