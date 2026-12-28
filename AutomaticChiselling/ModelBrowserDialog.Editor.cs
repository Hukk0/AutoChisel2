using System;
using System.IO;

namespace AutomaticChiselling;

public partial class ModelBrowserDialog
{
    private ModelEditorDialog editor;

    /// <summary>Where the last saved version of an edited model is kept, one per model.</summary>
    private static string EditorBackups => System.IO.Path.Combine(ModPaths.Root, "editor_backup");

    /// <summary>
    /// Opens the full screen editor on a model shown in a preview. <paramref name="name"/>: its name in the library, null
    /// for one that was not saved yet (a generator's, an import): that one is saved as a new model, called
    /// <paramref name="newName"/> unless the player types another name.
    /// </summary>
    private void OpenEditor(VoxelsStorage storage, string name, string newName, MaterialMapping mapping, GpuModelView from)
    {
        if (storage == null || (editor != null && editor.IsOpened()))
        {
            return;
        }
        if (storage.Source.CellCount > ModelEditorDialog.MostCells)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("This model is too large for the editor.", "Эта модель слишком большая для редактора."));
            return;
        }
        MaterialMapping blocks = mapping?.Clone();
        string saved = null;
        ModelEditorDialog.Job job = new ModelEditorDialog.Job
        {
            Storage = storage,
            Name = name,
            NewName = newName,
            Mapping = blocks,
            Yaw = from.Yaw,
            Pitch = from.Pitch
        };
        bool aligned = storage.IsBlockAligned;
        job.Write = (src, palette, to, isNew) => WriteEdited(src, palette, aligned, job.Name, to, isNew, blocks);
        job.Saved = delegate (string file, bool isNew)
        {
            // From here on this is the model being edited.
            job.Name = file;
            if (!isNew)
            {
                saved = file;
                VoxelsStorage active = GetActiveStorage?.Invoke();
                if (active != null && string.Equals(active.GetFileName(), file, StringComparison.OrdinalIgnoreCase))
                {
                    capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("The model placed in the world is still the old one: load it again to get the changes.", "В мире стоит ещё прежняя модель: загрузите её заново, чтобы увидеть изменения."));
                }
            }
            else
            {
                capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("Saved model: {0}", "Модель сохранена: {0}"), file + ModelFiles.CompactExt));
            }
            ModelMaterials.Refresh();
            NotifyModelSaved();
            needsRecompose = true;
        };
        job.Closed = delegate
        {
            editor = null;
            if (saved == null || openMaterialDialog == null || !openMaterialDialog.IsOpened())
            {
                return;
            }
            // The Colours window under the editor still shows the model as it was: open it anew.
            openMaterialDialog.TryClose();
            openMaterialDialog = null;
            int i = models.FindIndex(m => string.Equals(m.FileName, saved, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                OpenMaterialAssignment(i);
            }
        };
        editor = new ModelEditorDialog(capi, job);
        OneTimeDialog.OpenAbove(capi, editor);
    }

    private void EditImport()
    {
        if (importSelectedIdx >= 0 && importSelectedIdx < importObjFiles.Count && !importSaving)
        {
            OpenEditor(cachedImportStorage, null, SanitizeFilename(System.IO.Path.GetFileNameWithoutExtension(importObjFiles[importSelectedIdx])), importPickedMapping, importGpu);
        }
    }

    private void EditGenerated()
    {
        if (CurrentGen is not IShapeGenerator gen || genBusy)
        {
            return;
        }
        string file = gen == pixelArtGen && generatorParams.TryGetValue("file", out object f) && f is string picture && !string.IsNullOrWhiteSpace(picture)
            ? System.IO.Path.GetFileNameWithoutExtension(picture) : gen.Name;
        MaterialMapping blocks = gen.SupportsColorPicker && ActivePreview.Mapping != null && !ActivePreview.Mapping.IsEmpty ? ActivePreview.Mapping
            : ActivePreview.Shape?.Materials is { Count: > 0 } own ? new MaterialMapping { Assignments = new System.Collections.Generic.Dictionary<byte, string>(own) } : null;
        OpenEditor(ActivePreview.Storage, null, SanitizeFilename(file), blocks, ActivePreview.Gpu);
    }

    /// <summary>Writes an edited model (worker thread). Returns the name it is in the library under.</summary>
    private static string WriteEdited(SourceVoxels src, byte[][] palette, bool aligned, string old, string to, bool isNew, MaterialMapping blocks)
    {
        if (!src.GetBounds(out int x, out int y, out int z, out _, out _, out _))
        {
            throw new InvalidOperationException(Lang.L("the model is empty", "модель пустая"));
        }
        // A free model starts at its own corner, as after an import; one from the world stays on the world's blocks.
        if (!aligned && ((x | y | z) & 15) != 0)
        {
            src = src.Recut(x, y, z);
        }
        ModelExtras extras = new ModelExtras
        {
            Current = (old != null ? ModelMaterials.GetCurrent(old)?.Clone() : null) ?? blocks,
            Original = old != null ? ModelMaterials.GetOriginal(old)?.Clone() : null,
            Rules = old != null ? ModelMaterials.GetRules(old)?.Clone() : null,
            CatalogId = old != null ? ModelMaterials.GetCatalogId(old) : null
        };
        string name = to;
        if (isNew)
        {
            // In the folder of the model it was made from.
            string folder = old != null ? ModelFiles.FolderOf(old) : "";
            name = ModelFiles.UniqueName(System.IO.Path.Combine(folder, SanitizeFilename(to)));
        }
        string path = ModelFiles.CompactPath(name), was = isNew ? null : ModelFiles.Find(name);
        if (was != null)
        {
            string keep = System.IO.Path.Combine(EditorBackups, name + System.IO.Path.GetExtension(was));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(keep));
            File.Copy(was, keep, overwrite: true);
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        CompactModelFile.Write(path, src, palette, aligned, "editor", null, extras.IsEmpty ? null : extras);
        if (was != null && !string.Equals(System.IO.Path.GetFullPath(was), System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            // It was a .vox: its copy is in the backups, and two files of one model would hide each other.
            File.Delete(was);
        }
        return name;
    }
}
