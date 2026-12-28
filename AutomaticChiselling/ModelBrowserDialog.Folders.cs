using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// Subfolders of autochisel/models on the Models tab. The tab shows one folder at a time: a back row (inside
/// a subfolder), a row per subfolder with up to 4 or 9 thumbnails of the models in it, then the folder's own
/// models. Folder pictures come only from the thumbnail cache (a model gets one once its row has been shown),
/// so opening the tab never loads a model just for a folder picture.
/// </summary>
public partial class ModelBrowserDialog
{
    private sealed class FolderEntry
    {
        public string Name;

        /// <summary>Path from the models folder ("Фонтаны", "Фонтаны\Большие").</summary>
        public string RelPath;

        /// <summary>Models in the folder and its subfolders.</summary>
        public int ModelCount;

        public int SubfolderCount;

        /// <summary>2 (a 2×2 picture) or 3 (3×3).</summary>
        public int GridN = 2;

        /// <summary>Cached thumbnails exist for it: the grid is drawn instead of the folder glyph.</summary>
        public bool HasPictures;

        /// <summary>Models in it, its own ones first.</summary>
        public List<ModelInfo> Inside;

        public readonly List<LoadedTexture> Thumbs = new List<LoadedTexture>();

        /// <summary>The thumbnail keys the pictures were loaded from.</summary>
        public string ThumbsFor;
    }

    /// <summary>Folder-picture models with no cached thumbnail yet, drawn one at a time while the list is idle.</summary>
    private readonly List<(FolderEntry Folder, ModelInfo Model)> folderThumbQueue = new List<(FolderEntry, ModelInfo)>();

    private bool folderThumbJobRunning;

    /// <summary>Bigger models are not loaded just for a folder picture (their row draws the thumbnail when opened).</summary>
    private const long FolderThumbMaxFileSize = 64L * 1024 * 1024;

    private static int FolderPictureCount(int available) => (available >= 9) ? 9 : Math.Min(4, available);

    private List<string> CachedThumbKeys(FolderEntry entry)
    {
        List<string> keys = new List<string>();
        foreach (ModelInfo m in entry.Inside)
        {
            string key = ThumbKey(m);
            if (PreviewCache.HasThumb(key))
            {
                keys.Add(key);
                if (keys.Count >= 9)
                {
                    break;
                }
            }
        }
        return keys;
    }

    /// <summary>Height of the bar pinned over the model list inside a subfolder (back, path).</summary>
    private const double ModelsHeaderH = 44.0;

    /// <summary>The pinned bar is there only inside a subfolder (new folders come from a model's "move" list).</summary>
    private double ModelsHeaderHeight => (currentFolder.Length > 0) ? ModelsHeaderH : 0.0;

    /// <summary>The pinned bar's drawn part; a click on it goes back up.</summary>
    private ElementBounds modelsHeaderBar;

    /// <summary>Every folder under models (paths from it), for the "move to folder" list.</summary>
    private readonly List<string> allFolders = new List<string>();

    /// <summary>Every model, subfolders included; <see cref="models"/> holds the open folder's own ones.</summary>
    private readonly List<ModelInfo> allModels = new List<ModelInfo>();

    private readonly List<FolderEntry> folders = new List<FolderEntry>();

    /// <summary>Open folder on the Models tab, as a path from the models folder ("" = the models folder).</summary>
    private string currentFolder = "";

    /// <summary>Top of the back row / first folder row in the list (unscaled, list coordinates).</summary>
    private double folderRowsTop;

    /// <summary>Bumped on every folder scan, so pictures loaded for an older scan are dropped.</summary>
    private int folderThumbGen;

    /// <summary>Height of the folder rows together.</summary>
    private double FolderNavHeight => folders.Count * 140.0;

    private void DisposeFolderThumbs() => DisposeThumbs(folders);

    private static void DisposeThumbs(List<FolderEntry> entries)
    {
        foreach (FolderEntry f in entries)
        {
            foreach (LoadedTexture t in f.Thumbs)
            {
                t?.Dispose();
            }
            f.Thumbs.Clear();
        }
    }

    /// <summary>Lists the open folder's subfolders (after <see cref="allModels"/> is filled) and loads their pictures.</summary>
    private void ScanFolders()
    {
        // A folder's old pictures stay until its new ones are loaded.
        List<FolderEntry> before = new List<FolderEntry>(folders);
        folders.Clear();
        folderThumbQueue.Clear();
        int gen = ++folderThumbGen;
        allFolders.Clear();
        try
        {
            foreach (string d in Directory.GetDirectories(ModPaths.Models, "*", SearchOption.AllDirectories))
            {
                string rel = System.IO.Path.GetRelativePath(ModPaths.Models, d);
                if (!rel.Split(System.IO.Path.DirectorySeparatorChar).Any(p => p.StartsWith(".")))
                {
                    allFolders.Add(rel);
                }
            }
        }
        catch
        {
        }
        allFolders.Sort(StringComparer.CurrentCultureIgnoreCase);
        string dir = System.IO.Path.Combine(ModPaths.Models, currentFolder);
        string[] dirs;
        try
        {
            dirs = Directory.GetDirectories(dir);
        }
        catch
        {
            dirs = Array.Empty<string>();
        }
        Array.Sort(dirs, StringComparer.CurrentCultureIgnoreCase);
        foreach (string d in dirs)
        {
            string name = System.IO.Path.GetFileName(d);
            if (string.IsNullOrEmpty(name) || name.StartsWith("."))
            {
                continue;
            }
            string rel = System.IO.Path.GetRelativePath(ModPaths.Models, d);
            string prefix = rel + System.IO.Path.DirectorySeparatorChar;
            // The folder's own models first, then the ones deeper down.
            List<ModelInfo> inside = allModels.Where(m => m.FileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(m => string.Equals(ModelFiles.FolderOf(m.FileName), rel, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ToList();
            int subfolders = 0;
            try
            {
                subfolders = Directory.GetDirectories(d).Length;
            }
            catch
            {
            }
            FolderEntry entry = new FolderEntry
            {
                Name = name,
                RelPath = rel,
                ModelCount = inside.Count,
                SubfolderCount = subfolders,
                Inside = inside
            };
            folders.Add(entry);
            List<string> keys = CachedThumbKeys(entry);
            if (keys.Count > 0)
            {
                entry.HasPictures = true;
                entry.GridN = (FolderPictureCount(keys.Count) > 4) ? 3 : 2;
                FolderEntry old = before.Find(f => f.RelPath == rel && f.Thumbs.Count > 0);
                if (old != null)
                {
                    entry.Thumbs.AddRange(old.Thumbs);
                    entry.ThumbsFor = old.ThumbsFor;
                    entry.GridN = old.GridN;
                    old.Thumbs.Clear();
                }
                if (entry.ThumbsFor != string.Join("\n", keys.Take(FolderPictureCount(keys.Count))))
                {
                    LoadFolderThumbs(entry, keys, gen);
                }
            }
            // Thumbnails still missing for a full picture are drawn in the background.
            int wanted = FolderPictureCount(inside.Count);
            int queued = 0;
            foreach (ModelInfo m in inside)
            {
                if (keys.Count + queued >= wanted)
                {
                    break;
                }
                if (m.FileSize <= FolderThumbMaxFileSize && !PreviewCache.HasThumb(ThumbKey(m)))
                {
                    folderThumbQueue.Add((entry, m));
                    queued++;
                }
            }
        }
        DisposeThumbs(before);
    }

    /// <summary>Draws the next missing folder thumbnail when nothing else is loading (call every frame on the Models tab).</summary>
    private void PumpFolderThumbQueue()
    {
        if (folderThumbJobRunning || folderThumbQueue.Count == 0 || statsJobRunning || thumbJobsRunning > 0 || nextStatsIndex < models.Count)
        {
            return;
        }
        (FolderEntry entry, ModelInfo m) = folderThumbQueue[0];
        folderThumbQueue.RemoveAt(0);
        string thumbKey = ThumbKey(m);
        if (PreviewCache.HasThumb(thumbKey))
        {
            RefreshFolderEntry(entry);
            return;
        }
        folderThumbJobRunning = true;
        int gen = folderThumbGen;
        string fileName = m.FileName;
        var look = ThumbLook(m);
        BackgroundWork.Run(capi, delegate
        {
            VoxelsStorage st = new VoxelsStorage(fileName);
            if (st.SourceVoxelCount == 0)
            {
                return false;
            }
            using ImageSurface img = RenderThumb(st, look.Override, look.Excluded);
            PreviewCache.SaveThumb(thumbKey, img);
            return img != null;
        }, delegate (bool ok)
        {
            folderThumbJobRunning = false;
            if (ok && gen == folderThumbGen)
            {
                RefreshFolderEntry(entry);
            }
        }, delegate
        {
            folderThumbJobRunning = false;
        });
    }

    /// <summary>Loads the folder's picture again after a new thumbnail was cached.</summary>
    private void RefreshFolderEntry(FolderEntry entry)
    {
        if (!folders.Contains(entry))
        {
            return;
        }
        List<string> keys = CachedThumbKeys(entry);
        if (keys.Count == 0)
        {
            return;
        }
        LoadFolderThumbs(entry, keys, folderThumbGen);
    }

    /// <summary>A full 3×3 picture when 9 cached thumbnails are there, otherwise 2×2.</summary>
    private void LoadFolderThumbs(FolderEntry entry, List<string> keys, int gen)
    {
        int count = FolderPictureCount(keys.Count);
        List<string> take = keys.Take(count).ToList();
        BackgroundWork.Run(capi, delegate
        {
            List<ImageSurface> imgs = new List<ImageSurface>();
            foreach (string k in take)
            {
                ImageSurface img = PreviewCache.LoadThumb(k);
                if (img != null)
                {
                    imgs.Add(img);
                }
            }
            return imgs;
        }, delegate (List<ImageSurface> imgs)
        {
            if (gen != folderThumbGen || !folders.Contains(entry))
            {
                foreach (ImageSurface img in imgs)
                {
                    img.Dispose();
                }
                return;
            }
            foreach (LoadedTexture old in entry.Thumbs)
            {
                old?.Dispose();
            }
            entry.Thumbs.Clear();
            foreach (ImageSurface img in imgs)
            {
                entry.Thumbs.Add(ModelPreview.Upload(capi, img));
            }
            entry.ThumbsFor = string.Join("\n", take);
            int n = (imgs.Count > 4) ? 3 : 2;
            if (!entry.HasPictures || entry.GridN != n)
            {
                // The row's static part (glyph or empty grid cells) changes with it.
                entry.HasPictures = true;
                entry.GridN = n;
                needsRecompose = true;
            }
        }, delegate
        {
        });
    }

    /// <summary>Opens a folder of the Models tab ("" = the models folder itself).</summary>
    private void EnterFolder(string rel)
    {
        currentFolder = rel ?? "";
        pendingDeleteIdx = -1;
        pendingDeleteName = null;
        lastModelsScroll = 0f;
        NotifyModelSaved();
        SetupDialog();
    }

    private static string ModelCountText(int n)
    {
        if (!Lang.IsRussian)
        {
            return (n == 1) ? "1 model" : $"{n} models";
        }
        int m10 = n % 10;
        int m100 = n % 100;
        string word = (m10 == 1 && m100 != 11) ? "модель" : ((m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) ? "модели" : "моделей");
        return $"{n} {word}";
    }

    private static string FolderCountText(int n)
    {
        if (!Lang.IsRussian)
        {
            return (n == 1) ? "1 folder" : $"{n} folders";
        }
        int m10 = n % 10;
        int m100 = n % 100;
        string word = (m10 == 1 && m100 != 11) ? "папка" : ((m10 >= 2 && m10 <= 4 && (m100 < 12 || m100 > 14)) ? "папки" : "папок");
        return $"{n} {word}";
    }

    /// <summary>The bar pinned over the model list inside a subfolder: "‹ Back" and the path.</summary>
    private void AddModelsHeader(GuiComposer composer, ElementBounds headerBounds)
    {
        bool inFolder = currentFolder.Length > 0;
        string path = "models" + (inFolder ? "  ›  " + string.Join("  ›  ", currentFolder.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)) : "");
        string back = Lang.L("Back", "Назад");
        double pad = GuiStyle.HalfPadding;
        // As wide as the list rows below it.
        modelsHeaderBar = ElementBounds.Fixed(pad, pad, ModelRowW, ModelsHeaderH - pad - 4.0);
        headerBounds.WithChild(modelsHeaderBar);
        composer.AddStaticCustomDraw(modelsHeaderBar, delegate (Context ctx, ImageSurface surface, ElementBounds b)
        {
            double x = b.drawX + 2.0;
            double top = b.drawY + 1.0;
            double w = b.InnerWidth - 4.0;
            double h = b.InnerHeight - 2.0;
            ctx.SetSourceRGBA(0.18, 0.18, 0.2, 0.7);
            RoundRect(ctx, x, top, w, h, 3.0);
            ctx.Fill();
            double cy = top + h / 2.0;
            double tx = x + GuiElement.scaled(14.0);
            ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Normal);
            ctx.SetFontSize(GuiElement.scaled(13.0));
            TextExtents pe = ctx.TextExtents(path);
            double ty = cy - pe.YBearing - pe.Height / 2.0;
            if (inFolder)
            {
                double s = Math.Round(GuiElement.scaled(14.0));
                double ax = x + GuiElement.scaled(16.0);
                double[] c = GuiStyle.DialogDefaultTextColor;
                ctx.SetSourceRGBA(c[0], c[1], c[2], c[3]);
                DrawBackIcon(ctx, Math.Round(ax - s / 2.0), Math.Round(cy - s / 2.0), s);
                ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Bold);
                ctx.SetFontSize(GuiElement.scaled(14.0));
                TextExtents te = ctx.TextExtents(back);
                tx = ax + GuiElement.scaled(15.0);
                ty = cy - te.YBearing - te.Height / 2.0;
                ctx.MoveTo(tx, ty);
                ctx.ShowText(back);
                tx += te.XAdvance + GuiElement.scaled(18.0);
                ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Normal);
                ctx.SetFontSize(GuiElement.scaled(13.0));
            }
            ctx.SetSourceRGBA(0.7, 0.68, 0.6, 0.95);
            ctx.MoveTo(tx, ty);
            ctx.ShowText(path);
        });
    }

    /// <summary>A click on the pinned bar (inside a subfolder) goes one folder up.</summary>
    private bool HeaderMouseUp(MouseEvent args)
    {
        if (currentFolder.Length == 0 || modelsHeaderBar == null || !IsInside(modelsHeaderBar, args.X, args.Y))
        {
            return false;
        }
        EnterFolder(ModelFiles.FolderOf(currentFolder));
        return true;
    }

    /// <summary>Adds the folder rows at <paramref name="y"/>; returns where the models start.</summary>
    private double AddFolderRows(GuiElementContainer area, double y)
    {
        folderRowsTop = y;
        foreach (FolderEntry f in folders)
        {
            FolderEntry entry = f;
            area.Add(new GuiElementCustomDraw(capi, ElementBounds.Fixed(0.0, y, ModelRowW, 140.0), delegate (Context ctx, ImageSurface surface, ElementBounds b)
            {
                // Same background as a model row: the folder picture and the count already say it is a folder.
                ctx.SetSourceRGBA(0.18, 0.18, 0.2, 0.7);
                RoundRect(ctx, b.drawX + 2.0, b.drawY + 3.0, b.InnerWidth - 4.0, b.InnerHeight - 6.0, 3.0);
                ctx.Fill();
                double bx = b.drawX + 6.0;
                double by = b.drawY + 6.0;
                double bs = b.InnerHeight - 12.0;
                ctx.SetSourceRGBA(0.1, 0.1, 0.12, 0.9);
                RoundRect(ctx, bx, by, bs, bs, 3.0);
                ctx.Fill();
                if (!entry.HasPictures)
                {
                    double[] c = GuiStyle.DialogDefaultTextColor;
                    ctx.SetSourceRGBA(c[0], c[1], c[2], c[3]);
                    double s = Math.Round(bs * 0.5);
                    DrawFolderIcon(ctx, Math.Round(bx + (bs - s) / 2.0), Math.Round(by + (bs - s) / 2.0), s);
                }
                else
                {
                    // Empty cells of the grid, under the pictures drawn in OnRenderGUI.
                    int n = entry.GridN;
                    double gap = GuiElement.scaled(3.0);
                    double inner = bs - 2.0;
                    double cell = (inner - gap * (n - 1)) / n;
                    ctx.SetSourceRGBA(0.16, 0.16, 0.19, 0.9);
                    for (int i = 0; i < n * n; i++)
                    {
                        RoundRect(ctx, bx + 1.0 + (i % n) * (cell + gap), by + 1.0 + (i / n) * (cell + gap), cell, cell, 2.0);
                        ctx.Fill();
                    }
                }
            }));
            double tx = 160.0;
            double tw = ActionColX - 10.0 - tx;
            CairoFont nameFont = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
            area.Add(new GuiElementStaticText(capi, FitName(nameFont, f.Name, "", tw), EnumTextOrientation.Left, ElementBounds.Fixed(tx, y + 10.0, tw, 22.0), nameFont));
            string count = ModelCountText(f.ModelCount);
            if (f.SubfolderCount > 0)
            {
                count += "   ·   " + FolderCountText(f.SubfolderCount);
            }
            area.Add(new GuiElementStaticText(capi, count, EnumTextOrientation.Left, ElementBounds.Fixed(tx, y + 40.0, tw, 16.0), CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.78, 0.98, 1.0 })));
            // Rename / delete, as on a model row.
            area.Add(new GuiElementCustomDraw(capi, ElementBounds.Fixed(ActionColX, y, 40.0, 140.0), delegate (Context ctx, ImageSurface surface, ElementBounds b)
            {
                DrawActionColumn(ctx, b, armed: false);
            }));
            y += 140.0;
        }
        return y;
    }

    /// <summary>Draws the folder pictures (scissor already set to the list).</summary>
    private void RenderFolderThumbs(GuiElementContainer container, double clipTop, double clipH)
    {
        double y = container.Bounds.absY + GuiElement.scaled(folderRowsTop);
        double rowH = GuiElement.scaled(140.0);
        double box = GuiElement.scaled(126.0);
        double x0 = container.Bounds.absX + GuiElement.scaled(7.0);
        double gap = GuiElement.scaled(3.0);
        foreach (FolderEntry f in folders)
        {
            double top = y + GuiElement.scaled(7.0);
            y += rowH;
            if (f.Thumbs.Count == 0 || top + box < clipTop || top > clipTop + clipH)
            {
                continue;
            }
            int n = f.GridN;
            double cell = (box - gap * (n - 1)) / n;
            for (int i = 0; i < f.Thumbs.Count && i < n * n; i++)
            {
                LoadedTexture t = f.Thumbs[i];
                if (t == null || t.TextureId == 0)
                {
                    continue;
                }
                capi.Render.Render2DTexturePremultipliedAlpha(t.TextureId, (float)(x0 + (i % n) * (cell + gap)), (float)(top + (i / n) * (cell + gap)), (float)cell, (float)cell);
            }
        }
    }

    /// <summary>A click on a folder row: its pencil renames it, its bin deletes it, anywhere else opens it.</summary>
    private bool FolderMouseUp(MouseEvent args, GuiElementContainer container)
    {
        if (folders.Count == 0)
        {
            return false;
        }
        double clipTop = insetClipBounds.absY;
        if (args.Y < clipTop || args.Y > clipTop + insetClipBounds.OuterHeight)
        {
            return false;
        }
        double x0 = container.Bounds.absX;
        if (args.X < x0 || args.X >= x0 + GuiElement.scaled(ModelRowW))
        {
            return false;
        }
        double y = container.Bounds.absY + GuiElement.scaled(folderRowsTop);
        double rowH = GuiElement.scaled(140.0);
        double actionX = x0 + GuiElement.scaled(ActionColX);
        for (int k = 0; k < folders.Count; k++)
        {
            if (args.Y >= y && args.Y < y + rowH)
            {
                FolderEntry f = folders[k];
                if (args.X >= actionX)
                {
                    if (args.Y < y + rowH / 2.0)
                    {
                        OnRenameFolder(f);
                    }
                    else
                    {
                        OnDeleteFolder(f);
                    }
                }
                else
                {
                    EnterFolder(f.RelPath);
                }
                return true;
            }
            y += rowH;
        }
        return false;
    }

    // ------------------------------------------------------------------ folder and move actions

    private static string FolderDisplay(string rel)
    {
        return string.IsNullOrEmpty(rel) ? "models" : string.Join(" › ", rel.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
    }

    /// <summary>A folder name typed by the player, or null when nothing usable is left of it.</summary>
    private static string CleanFolderName(string raw)
    {
        string s = (raw ?? "").Trim();
        char[] bad = System.IO.Path.GetInvalidFileNameChars();
        char[] chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(bad, chars[i]) >= 0)
            {
                chars[i] = '_';
            }
        }
        // Windows drops trailing dots and spaces from folder names.
        s = new string(chars).Trim().TrimEnd('.', ' ');
        return (s.Length == 0 || s == "." || s == "..") ? null : s;
    }

    private void OpenTextPopup(string title, string initial, Action<string> onSave)
    {
        pendingDeleteIdx = -1;
        pendingDeleteName = null;
        TextInputPopup popup = new TextInputPopup(capi, title, initial);
        popup.OnSave = onSave;
        modalPopup = popup;
        pressStartedHere = false;
        popup.TryOpen();
    }

    /// <summary>Asks for a name and makes a folder in the open one; <paramref name="moveHere"/> (a model) then goes into it.</summary>
    private void OnNewFolder(string moveHere)
    {
        OpenTextPopup(Lang.L("New folder name", "Имя новой папки"), "", delegate (string text)
        {
            string name = CleanFolderName(text);
            if (name == null)
            {
                return;
            }
            string rel = (currentFolder.Length > 0) ? System.IO.Path.Combine(currentFolder, name) : name;
            try
            {
                Directory.CreateDirectory(System.IO.Path.Combine(ModPaths.Models, rel));
            }
            catch (Exception ex)
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("Can't create the folder: ", "Не удалось создать папку: ") + ex.Message);
                return;
            }
            if (moveHere != null)
            {
                MoveModelToFolder(moveHere, rel);
            }
            NotifyModelSaved();
            SetupDialog();
        });
    }

    /// <summary>
    /// The dropdown behind a model row's "move" icon: every folder, the model's own one lit, and "New folder…" at
    /// the end. A press on the icon opens it.
    /// </summary>
    private void AddMoveChoice(GuiElementContainer area, ModelInfo m, double colX, double rowY)
    {
        double iconH = 140.0 / 2.0 - ActionIconStep;
        GuiElementCustomDraw anchor = new GuiElementCustomDraw(capi, ElementBounds.Fixed(colX, rowY + 4.0, 40.0, iconH - 4.0), delegate
        {
        });
        area.Add(anchor);
        List<string> targets = new List<string> { "" };
        targets.AddRange(allFolders);
        string[] names = new string[targets.Count + 1];
        for (int i = 0; i < targets.Count; i++)
        {
            names[i] = FolderDisplay(targets[i]);
        }
        names[targets.Count] = Lang.L("+ New folder…", "+ Новая папка…");
        string own = ModelFiles.FolderOf(m.FileName);
        int selected = Math.Max(0, targets.FindIndex(t => string.Equals(t, own, StringComparison.OrdinalIgnoreCase)));
        string modelName = m.FileName;
        choiceBoxes.Add(new ChoiceBox
        {
            Id = "move:" + modelName,
            Element = anchor,
            Names = names,
            Selected = selected,
            ListW = 320.0,
            Searchable = names.Length > ChoiceMaxRows,
            Pick = delegate (int k)
            {
                if (k == targets.Count)
                {
                    // Picked on the press: a popup opened now ends up behind this window, which the game
                    // brings to the front for the press. It opens on the release instead (as rename does).
                    afterChoicePress = delegate
                    {
                        OnNewFolder(modelName);
                    };
                    return;
                }
                MoveModelToFolder(modelName, targets[k]);
                NotifyModelSaved();
                SetupDialog();
            }
        });
    }

    /// <summary>
    /// The model's name changed from <paramref name="oldName"/> to <paramref name="newName"/> (its file is already
    /// moved): materials, progress, colour rules, the loaded model and the browser cache follow it.
    /// </summary>
    private void FollowModelRename(ModelInfo m, string oldName, string newName)
    {
        string oldModelKey = (m != null) ? PreviewCache.ModelKey(m) : null;
        string oldThumbKey = (m != null) ? ThumbKey(m) : null;
        ModelMaterials.Rename(oldName, newName);
        ChiselConveyor.RenameProgressFile(oldName, newName);
        OnModelRenamed?.Invoke(oldName, newName);
        if (m != null)
        {
            m.FileName = newName;
            PreviewCache.MoveModel(oldModelKey, PreviewCache.ModelKey(m), oldThumbKey);
        }
    }

    /// <summary>Moves a model's files (both formats) into a folder (a path from models, "" = models itself).</summary>
    private void MoveModelToFolder(string name, string folderRel)
    {
        string newName = (folderRel.Length > 0) ? System.IO.Path.Combine(folderRel, ModelFiles.LeafOf(name)) : ModelFiles.LeafOf(name);
        if (string.Equals(newName, name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        if (ModelFiles.Exists(newName))
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("\"{0}\" already has a model named \"{1}\".", "В «{0}» уже есть модель «{1}»."), FolderDisplay(folderRel), ModelFiles.LeafOf(name)));
            return;
        }
        try
        {
            Directory.CreateDirectory(System.IO.Path.Combine(ModPaths.Models, folderRel));
            bool any = false;
            foreach (string from in ModelFiles.FilesOf(name))
            {
                File.Move(from, System.IO.Path.Combine(ModPaths.Models, newName) + System.IO.Path.GetExtension(from));
                any = true;
            }
            if (!any)
            {
                return;
            }
            FollowModelRename(allModels.FirstOrDefault(x => x.FileName == name), name, newName);
            SavePersistedMappings();
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("Moved {0} to {1}.", "{0} перемещена в {1}."), ModelFiles.LeafOf(name), FolderDisplay(folderRel)));
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[AutoChisel] Move failed for " + name + ": " + ex.Message);
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("Move failed: ", "Не удалось переместить: ") + ex.Message);
        }
    }

    private void OnRenameFolder(FolderEntry f)
    {
        OpenTextPopup(Lang.L("Rename folder", "Переименовать папку"), f.Name, delegate (string text)
        {
            string name = CleanFolderName(text);
            if (name == null || name == f.Name)
            {
                return;
            }
            string parent = ModelFiles.FolderOf(f.RelPath);
            string newRel = (parent.Length > 0) ? System.IO.Path.Combine(parent, name) : name;
            string from = System.IO.Path.Combine(ModPaths.Models, f.RelPath);
            string to = System.IO.Path.Combine(ModPaths.Models, newRel);
            bool caseOnly = string.Equals(name, f.Name, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && (Directory.Exists(to) || File.Exists(to)))
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("A folder named \"{0}\" already exists.", "Папка «{0}» уже есть."), name));
                return;
            }
            try
            {
                if (caseOnly)
                {
                    // Windows does not move a folder onto the same name in other letters: through a temporary name.
                    string tmp = from + ".rename-tmp";
                    Directory.Move(from, tmp);
                    Directory.Move(tmp, to);
                }
                else
                {
                    Directory.Move(from, to);
                }
                string prefix = f.RelPath + System.IO.Path.DirectorySeparatorChar;
                foreach (ModelInfo m in allModels.Where(x => x.FileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    FollowModelRename(m, m.FileName, newRel + m.FileName.Substring(f.RelPath.Length));
                }
                SavePersistedMappings();
            }
            catch (Exception ex)
            {
                capi.Logger.Warning("[AutoChisel] Folder rename failed for " + f.RelPath + ": " + ex.Message);
                capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("Can't rename the folder: ", "Не удалось переименовать папку: ") + ex.Message);
            }
            NotifyModelSaved();
            SetupDialog();
        });
    }

    /// <summary>Deletes a folder with everything in it, after its own warning (to the recycle bin where there is one).</summary>
    private void OnDeleteFolder(FolderEntry f)
    {
        pendingDeleteIdx = -1;
        pendingDeleteName = null;
        string full = System.IO.Path.Combine(ModPaths.Models, f.RelPath);
        int subfolders = 0;
        int otherFiles = 0;
        try
        {
            subfolders = Directory.GetDirectories(full, "*", SearchOption.AllDirectories).Length;
            otherFiles = Directory.GetFiles(full, "*", SearchOption.AllDirectories).Count(p => !ModelFiles.IsModelFile(p));
        }
        catch
        {
        }
        List<string> parts = new List<string> { ModelCountText(f.ModelCount) };
        if (subfolders > 0)
        {
            parts.Add(FolderCountText(subfolders));
        }
        if (otherFiles > 0)
        {
            parts.Add(string.Format(Lang.L("{0} other files", "других файлов: {0}"), otherFiles));
        }
        string message = string.Format(Lang.L(
            "Delete the folder \"{0}\" with everything in it: {1}? The files go to the recycle bin; material assignments and chiselling progress of these models are forgotten.",
            "Удалить папку «{0}» со всем содержимым: {1}? Файлы уйдут в корзину, назначенные материалы и прогресс резьбы этих моделей будут забыты."), f.Name, string.Join(", ", parts));
        ConfirmPopup popup = new ConfirmPopup(capi, Lang.L("Delete folder", "Удаление папки"), message, Lang.L("Delete all", "Удалить всё"), Lang.L("Cancel", "Отмена"));
        popup.OnConfirm = delegate
        {
            DeleteFolder(f);
        };
        modalPopup = popup;
        pressStartedHere = false;
        popup.TryOpen();
    }

    private void DeleteFolder(FolderEntry f)
    {
        string full = System.IO.Path.Combine(ModPaths.Models, f.RelPath);
        string prefix = f.RelPath + System.IO.Path.DirectorySeparatorChar;
        List<string> names = allModels.Where(x => x.FileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(x => x.FileName).ToList();
        try
        {
            bool recycled = false;
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(full, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                recycled = !Directory.Exists(full);
            }
            catch
            {
            }
            if (!recycled && Directory.Exists(full))
            {
                Directory.Delete(full, recursive: true);
            }
            foreach (string n in names)
            {
                sessionMaterialMappings.Remove(n);
                ChiselConveyor.DeleteProgressFile(n);
                OriginalMaterials.Remove(n);
            }
            SavePersistedMappings();
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(recycled ? Lang.L("Folder {0} moved to the recycle bin.", "Папка {0} перемещена в корзину.") : Lang.L("Folder {0} deleted.", "Папка {0} удалена."), f.Name));
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[AutoChisel] Folder delete failed for " + f.RelPath + ": " + ex.Message);
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("Can't delete the folder: ", "Не удалось удалить папку: ") + ex.Message);
        }
        NotifyModelSaved();
        SetupDialog();
    }
}
