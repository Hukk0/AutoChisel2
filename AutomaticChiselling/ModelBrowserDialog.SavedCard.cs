using System;
using System.IO;
using System.Linq;

namespace AutomaticChiselling;

public partial class ModelBrowserDialog
{
    // The file has already been committed. A cache failure must never be reported as a failed save.
    internal void PrepareSavedCard(string name, Func<VoxelsStorage> storage, Action finished, int? knownOps = null)
    {
        void Complete(StatsJobResult card, string key, string thumbKey)
        {
            try
            {
                NotifyModelSaved();
                if (card == null || card.Failed || !IsOpened()) return;
                ModelInfo row = models.FirstOrDefault(m => m.FileName == name);
                sessionMaterialMappings.TryGetValue(name, out var mapping);
                if (row == null || key != PreviewCache.ModelKey(row) + "|" + MappingSig(mapping)) return;
                ApplyStats(row, mapping, key, card);
                if (card.Thumb != null && ThumbKey(row) == thumbKey)
                {
                    var thumb = card.Thumb;
                    card.Thumb = null;
                    row.PreviewTexture?.Dispose();
                    row.PreviewTexture = ModelPreview.Upload(capi, thumb);
                    row.ThumbFor = thumbKey;
                    row.PreviewTried = row.PreviewTexture != null;
                }
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[AutoChisel] Saved model list refresh failed: " + e);
            }
            finally
            {
                card?.Dispose();
                MemoryRelease.Request(capi);
                finished?.Invoke();
            }
        }

        try
        {
            var file = new FileInfo(ModelFiles.CompactPath(name));
            var row = new ModelInfo { FileName = name, Extension = ModelFiles.CompactExt,
                MtimeTicks = file.LastWriteTimeUtc.Ticks, FileSize = ModelFiles.DataLength(file.FullName, file.Length) };
            sessionMaterialMappings.TryGetValue(name, out var assigned);
            var mapping = assigned?.Clone();
            string key = PreviewCache.ModelKey(row) + "|" + MappingSig(mapping);
            string thumbKey = ThumbKey(row);
            var look = ThumbLook(row);
            BackgroundWork.RunModel(capi, () =>
            {
                VoxelsStorage st = storage();
                if (st == null) return null;
                // Rendering exclusions changes the model. Never change an active placement or preview.
                if (look.Excluded?.Count > 0)
                    st = VoxelsStorage.FromSource(st.Source, name, palette: st.Palette, aligned: st.IsBlockAligned);
                try
                {
                    return MeasureCard(st, mapping, key, thumbKey, true, look,
                        mapping == null || mapping.IsEmpty ? knownOps : null);
                }
                finally { ModelPreview.Forget(st); }
            }, card => Complete(card, key, thumbKey), _ => Complete(null, key, thumbKey), modelListJob: true);
        }
        catch (Exception e)
        {
            capi.Logger.Warning("[AutoChisel] Saved model cache unavailable: " + e);
            Complete(null, null, null);
        }
    }
}
