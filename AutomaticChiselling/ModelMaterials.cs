using System;
using System.Collections.Generic;
using System.IO;

namespace AutomaticChiselling;

/// <summary>What a model file keeps besides its voxels: its materials.</summary>
public sealed class ModelExtras
{
    /// <summary>Colour → block, as the player (or a palette) assigned them.</summary>
    public MaterialMapping Current;

    /// <summary>The blocks the model came with: a copy from the world, an imported schematic.</summary>
    public MaterialMapping Original;

    /// <summary>Per material: switched off or replaced by another block.</summary>
    public MaterialRuleSet Rules;

    /// <summary>Id in the online catalog of a model downloaded from there, else null.</summary>
    public string CatalogId;

    public bool IsEmpty => (Current == null || Current.IsEmpty) && (Original == null || Original.IsEmpty) && (Rules == null || Rules.IsEmpty) && string.IsNullOrEmpty(CatalogId);

    public ModelExtras Clone()
    {
        return new ModelExtras
        {
            Current = Current?.Clone(),
            Original = Original?.Clone(),
            Rules = Rules?.Clone(),
            CatalogId = CatalogId
        };
    }
}

/// <summary>
/// Materials of every model, by model name. They live inside the model file (.chisel), so a model sent to
/// someone else arrives with its materials, and a renamed or moved model keeps them without any bookkeeping.
/// A plain .vox can't hold them: its materials stay in memory until it is converted (the browser does that by
/// itself, see <see cref="VoxWithMaterials"/>) and then go into the new file.
/// Changes stay in memory until <see cref="FlushAll"/>.
/// </summary>
public static class ModelMaterials
{
    private sealed class Entry
    {
        public ModelExtras Extras = new ModelExtras();

        /// <summary>The extras as they were last read or written: what is in the file now.</summary>
        public byte[] Saved = Array.Empty<byte>();

        /// <summary>The file they were read from, and its length and time then.</summary>
        public string Path;

        public long Length;

        public long Mtime;
    }

    private static readonly object sync = new object();

    private static readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- reading

    /// <summary>The model's colour → block mapping (the stored object; null when it has none).</summary>
    public static MaterialMapping GetCurrent(string name)
    {
        lock (sync)
        {
            return string.IsNullOrEmpty(name) ? null : EntryOf(name).Extras.Current;
        }
    }

    /// <summary>The materials the model came with (the stored object; null when there are none).</summary>
    public static MaterialMapping GetOriginal(string name)
    {
        lock (sync)
        {
            return string.IsNullOrEmpty(name) ? null : EntryOf(name).Extras.Original;
        }
    }

    /// <summary>The model's material rules (the stored object; null when it has none).</summary>
    public static MaterialRuleSet GetRules(string name)
    {
        lock (sync)
        {
            return string.IsNullOrEmpty(name) ? null : EntryOf(name).Extras.Rules;
        }
    }

    /// <summary>The model's id in the online catalog, or null when it did not come from there.</summary>
    public static string GetCatalogId(string name)
    {
        lock (sync)
        {
            return string.IsNullOrEmpty(name) ? null : EntryOf(name).Extras.CatalogId;
        }
    }

    /// <summary>The model's material rules, created empty when it has none (to be filled; then <see cref="FlushAll"/>).</summary>
    public static MaterialRuleSet RulesFor(string name)
    {
        lock (sync)
        {
            if (string.IsNullOrEmpty(name))
            {
                return new MaterialRuleSet();
            }
            Entry e = EntryOf(name);
            return e.Extras.Rules ??= new MaterialRuleSet();
        }
    }

    /// <summary>
    /// For scripts: a copy of the blocks of the model's colours — the assigned ones, or else the ones it came
    /// with. Null when it has none.
    /// </summary>
    public static Dictionary<byte, string> Assigned(string name)
    {
        MaterialMapping m = GetCurrent(name);
        if (m == null || m.IsEmpty)
        {
            m = GetOriginal(name);
        }
        return (m == null || m.IsEmpty) ? null : new Dictionary<byte, string>(m.Assignments);
    }

    // ---------------------------------------------------------------- changing

    /// <summary>Sets the model's colour → block mapping (kept as given: pass a copy). Saved by <see cref="FlushAll"/>.</summary>
    public static void SetCurrent(string name, MaterialMapping mapping)
    {
        lock (sync)
        {
            if (!string.IsNullOrEmpty(name))
            {
                EntryOf(name).Extras.Current = mapping;
            }
        }
    }

    /// <summary>Sets the materials the model came with. Saved by <see cref="FlushAll"/>.</summary>
    public static void SetOriginal(string name, MaterialMapping mapping)
    {
        lock (sync)
        {
            if (!string.IsNullOrEmpty(name))
            {
                EntryOf(name).Extras.Original = mapping;
            }
        }
    }

    /// <summary>The model is gone: its materials are forgotten (a new model of the same name starts without any).</summary>
    public static void Forget(string name)
    {
        lock (sync)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }
            entries.Remove(name);
        }
    }

    /// <summary>The model's file was renamed or moved: its materials go with it (in the file they already did).</summary>
    public static void Rename(string oldName, string newName)
    {
        lock (sync)
        {
            if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName) || string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                return;
            }
            if (entries.Remove(oldName, out Entry e))
            {
                Stamp(e, ModelFiles.Find(newName));
                entries[newName] = e;
            }
        }
    }

    /// <summary>
    /// Writes every changed model's materials into its file. A .vox, or a model whose file does not exist yet,
    /// keeps them in memory until there is a file that can hold them. Returns how many models could not be
    /// written (their changes stay and are tried again next time).
    /// </summary>
    public static int FlushAll(Action<string> log = null)
    {
        lock (sync)
        {
            int failed = 0;
            foreach (KeyValuePair<string, Entry> kv in entries)
            {
                if (!Flush(kv.Key, kv.Value, log))
                {
                    failed++;
                }
            }
            return failed;
        }
    }

    /// <summary>Models kept as .vox that have materials, which a .vox can't hold: they are worth converting.</summary>
    public static List<string> VoxWithMaterials()
    {
        lock (sync)
        {
            List<string> list = new List<string>();
            foreach (KeyValuePair<string, Entry> kv in entries)
            {
                ModelExtras x = kv.Value.Extras;
                if ((x.Current == null || x.Current.IsEmpty) && (x.Rules == null || x.Rules.IsEmpty))
                {
                    continue;
                }
                string path = ModelFiles.Find(kv.Key);
                if (path != null && !ModelFiles.IsCompactName(path))
                {
                    list.Add(kv.Key);
                }
            }
            return list;
        }
    }

    /// <summary>
    /// Model files may have changed outside (copied in, replaced, converted): materials read from a file that
    /// is no longer the same are read again when next asked for. Unsaved changes are kept.
    /// </summary>
    public static void Refresh()
    {
        lock (sync)
        {
            List<string> stale = new List<string>();
            foreach (KeyValuePair<string, Entry> kv in entries)
            {
                Entry e = kv.Value;
                if (IsDirty(e))
                {
                    continue;
                }
                string path = ModelFiles.Find(kv.Key);
                if (!string.Equals(path, e.Path, StringComparison.OrdinalIgnoreCase) || !SameStamp(e, path))
                {
                    stale.Add(kv.Key);
                }
            }
            foreach (string name in stale)
            {
                entries.Remove(name);
            }
        }
    }

    // ---------------------------------------------------------------- inside

    private static Entry EntryOf(string name)
    {
        if (entries.TryGetValue(name, out Entry e))
        {
            return e;
        }
        e = new Entry();
        string path = ModelFiles.Find(name);
        Stamp(e, path);
        if (path != null && ModelFiles.IsCompactName(path))
        {
            try
            {
                e.Extras = CompactModelFile.ReadExtras(path) ?? new ModelExtras();
            }
            catch
            {
            }
        }
        e.Saved = CompactModelFile.EncodeExtras(e.Extras);
        entries[name] = e;
        return e;
    }

    private static bool IsDirty(Entry e)
    {
        return !CompactModelFile.EncodeExtras(e.Extras).AsSpan().SequenceEqual(e.Saved);
    }

    private static bool Flush(string name, Entry e, Action<string> log)
    {
        byte[] now = CompactModelFile.EncodeExtras(e.Extras);
        if (now.AsSpan().SequenceEqual(e.Saved))
        {
            return true;
        }
        string path = ModelFiles.Find(name);
        if (path == null || !ModelFiles.IsCompactName(path))
        {
            return true;
        }
        try
        {
            CompactModelFile.WriteExtras(path, e.Extras);
        }
        catch (Exception ex)
        {
            log?.Invoke("Can't save the materials of " + name + ": " + ex.Message);
            return false;
        }
        Stamp(e, path);
        e.Saved = now;
        return true;
    }

    private static void Stamp(Entry e, string path)
    {
        e.Path = path;
        e.Length = -1;
        e.Mtime = 0;
        if (path == null)
        {
            return;
        }
        try
        {
            FileInfo fi = new FileInfo(path);
            if (fi.Exists)
            {
                e.Length = fi.Length;
                e.Mtime = fi.LastWriteTimeUtc.Ticks;
            }
        }
        catch
        {
        }
    }

    private static bool SameStamp(Entry e, string path)
    {
        if (path == null)
        {
            return e.Length < 0;
        }
        try
        {
            FileInfo fi = new FileInfo(path);
            return fi.Exists && fi.Length == e.Length && fi.LastWriteTimeUtc.Ticks == e.Mtime;
        }
        catch
        {
            return false;
        }
    }
}
