using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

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
/// A plain .vox can't hold them: its materials wait in the json files older versions kept for every model
/// (material_mappings.json, original_materials.json, material_rules.json) until it is converted.
/// <see cref="Migrate"/> turns .acm files into .chisel and moves the materials from those json files into the
/// models (a .bak copy of each json file is kept).
/// Changes stay in memory until <see cref="FlushAll"/>.
/// </summary>
public static class ModelMaterials
{
    private sealed class Entry
    {
        public ModelExtras Extras = new ModelExtras();

        /// <summary>The extras as they were last read or written: what is in the file (or the json files) now.</summary>
        public byte[] Saved = Array.Empty<byte>();

        /// <summary>The file they were read from, and its length and time then.</summary>
        public string Path;

        public long Length;

        public long Mtime;
    }

    private static readonly object sync = new object();

    private static readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

    private static Legacy legacy;

    private static Legacy Old => legacy ??= Legacy.Load();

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
            if (Old.Remove(name))
            {
                Old.Save();
            }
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
            if (Old.Rename(oldName, newName))
            {
                Old.Save();
            }
        }
    }

    /// <summary>
    /// Writes every changed model's materials: into its file, or for a .vox into the old json files. A model
    /// whose file does not exist yet keeps them in memory until it does. Returns how many models could not
    /// be written (their changes stay and are tried again next time).
    /// </summary>
    public static int FlushAll(Action<string> log = null)
    {
        lock (sync)
        {
            return FlushLocked(log);
        }
    }

    /// <summary>Models kept as .vox that have materials, which a .vox can't hold: they are worth converting.</summary>
    public static List<string> VoxWithMaterials()
    {
        lock (sync)
        {
            List<string> list = new List<string>();
            foreach (string name in Old.Names())
            {
                string path = ModelFiles.Find(name);
                ModelExtras x = Old.Get(name);
                if (path != null && path.EndsWith(ModelFiles.VoxExt, StringComparison.OrdinalIgnoreCase) && x != null
                    && ((x.Current != null && !x.Current.IsEmpty) || (x.Rules != null && !x.Rules.IsEmpty)))
                {
                    list.Add(name);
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

    /// <summary>
    /// Older versions' files: every .acm becomes .chisel (the same file; the new name only), and materials
    /// kept in the json files move into the models that can hold them. Cheap when there is nothing to do.
    /// </summary>
    public static void Migrate(Action<string> log = null)
    {
        lock (sync)
        {
            string models = ModPaths.Models;
            if (!Directory.Exists(models))
            {
                return;
            }
            string[] acms;
            try
            {
                acms = Directory.GetFiles(models, "*" + CompactModelFile.LegacyExtension, SearchOption.AllDirectories);
            }
            catch
            {
                acms = Array.Empty<string>();
            }
            foreach (string acm in acms)
            {
                if (!acm.EndsWith(CompactModelFile.LegacyExtension, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string target = Path.ChangeExtension(acm, CompactModelFile.Extension);
                if (File.Exists(target))
                {
                    continue;
                }
                try
                {
                    File.Move(acm, target);
                    entries.Remove(ModelFiles.NameFromPath(acm));
                }
                catch (Exception ex)
                {
                    log?.Invoke("Can't rename " + acm + ": " + ex.Message);
                }
            }
            List<string> names = Old.Names();
            if (names.Count == 0)
            {
                return;
            }
            foreach (string name in names)
            {
                if (ModelFiles.Find(name) == null)
                {
                    // Materials of a model that is gone (the .bak copy still has them).
                    Old.Remove(name);
                }
            }
            FlushLocked(log);
        }
    }

    // ---------------------------------------------------------------- inside

    /// <summary>
    /// Flushes every entry. Models the json files still hold materials for, whose file can hold them now (an
    /// .acm renamed, a .vox converted), are read first, which takes the json materials in; once in the file
    /// (or when the file had its own), the json copy is dropped.
    /// </summary>
    private static int FlushLocked(Action<string> log)
    {
        List<string> adopt = new List<string>();
        foreach (string name in Old.Names())
        {
            string path = ModelFiles.Find(name);
            if (path != null && ModelFiles.IsCompactName(path))
            {
                EntryOf(name);
                adopt.Add(name);
            }
        }
        int failed = 0;
        foreach (KeyValuePair<string, Entry> kv in entries)
        {
            if (!Flush(kv.Key, kv.Value, log))
            {
                failed++;
            }
        }
        foreach (string name in adopt)
        {
            if (entries.TryGetValue(name, out Entry e) && !IsDirty(e))
            {
                Old.Remove(name);
            }
        }
        Old.Save();
        return failed;
    }

    private static Entry EntryOf(string name)
    {
        if (entries.TryGetValue(name, out Entry e))
        {
            return e;
        }
        e = new Entry();
        string path = ModelFiles.Find(name);
        Stamp(e, path);
        ModelExtras inFile = null;
        bool compact = path != null && ModelFiles.IsCompactName(path);
        if (compact)
        {
            try
            {
                inFile = CompactModelFile.ReadExtras(path);
            }
            catch
            {
            }
        }
        ModelExtras old = Old.Get(name);
        e.Extras = inFile ?? new ModelExtras();
        e.Saved = CompactModelFile.EncodeExtras(compact ? inFile : old);
        // What the file does not have yet comes from the json files (a model of an older version, or a .vox);
        // for a model file that is a change, written by the next flush.
        if (old != null)
        {
            if ((e.Extras.Current == null || e.Extras.Current.IsEmpty) && old.Current != null && !old.Current.IsEmpty)
            {
                e.Extras.Current = old.Current.Clone();
            }
            if ((e.Extras.Original == null || e.Extras.Original.IsEmpty) && old.Original != null && !old.Original.IsEmpty)
            {
                e.Extras.Original = old.Original.Clone();
            }
            if ((e.Extras.Rules == null || e.Extras.Rules.IsEmpty) && old.Rules != null && !old.Rules.IsEmpty)
            {
                e.Extras.Rules = old.Rules.Clone();
            }
        }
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
        if (path == null)
        {
            return true;
        }
        if (ModelFiles.IsCompactName(path))
        {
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
            Old.Remove(name);
        }
        else
        {
            Old.Set(name, e.Extras);
        }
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

    /// <summary>The json files older versions kept every model's materials in; now only for .vox models.</summary>
    private sealed class Legacy
    {
        private Dictionary<string, MaterialMapping> current = new Dictionary<string, MaterialMapping>(StringComparer.OrdinalIgnoreCase);

        private Dictionary<string, MaterialMapping> original = new Dictionary<string, MaterialMapping>(StringComparer.OrdinalIgnoreCase);

        private Dictionary<string, MaterialRuleSet> rules = new Dictionary<string, MaterialRuleSet>(StringComparer.OrdinalIgnoreCase);

        private bool changed;

        private static string CurrentFile => ModPaths.MappingsFile;

        private static string OriginalFile => Path.Combine(ModPaths.Root, "original_materials.json");

        private static string RulesFile => ModPaths.MaterialRulesFile;

        public static Legacy Load()
        {
            Legacy l = new Legacy();
            foreach (KeyValuePair<string, MaterialMapping> kv in Read<Dictionary<string, MaterialMapping>>(CurrentFile) ?? new Dictionary<string, MaterialMapping>())
            {
                if (kv.Value != null && !kv.Value.IsEmpty)
                {
                    l.current[kv.Key] = kv.Value;
                }
            }
            foreach (KeyValuePair<string, MaterialMapping> kv in Read<Dictionary<string, MaterialMapping>>(OriginalFile) ?? new Dictionary<string, MaterialMapping>())
            {
                if (kv.Value != null && !kv.Value.IsEmpty)
                {
                    l.original[kv.Key] = kv.Value;
                }
            }
            foreach (KeyValuePair<string, MaterialRuleSet> kv in Read<Dictionary<string, MaterialRuleSet>>(RulesFile) ?? new Dictionary<string, MaterialRuleSet>())
            {
                if (kv.Value?.ByCode == null)
                {
                    continue;
                }
                // Read again into a set that compares codes without case, as the rules are looked up.
                MaterialRuleSet set = new MaterialRuleSet();
                foreach (KeyValuePair<string, MaterialRule> r in kv.Value.ByCode)
                {
                    if (r.Value != null)
                    {
                        set.ByCode[r.Key] = r.Value;
                    }
                }
                if (!set.IsEmpty)
                {
                    l.rules[kv.Key] = set;
                }
            }
            return l;
        }

        /// <summary>Reads a json file; the first time it is about to change, a .bak copy is left next to it.</summary>
        private static T Read<T>(string file) where T : class
        {
            try
            {
                if (!File.Exists(file))
                {
                    return null;
                }
                string bak = file + ".bak";
                if (!File.Exists(bak))
                {
                    File.Copy(file, bak);
                }
                return JsonConvert.DeserializeObject<T>(File.ReadAllText(file));
            }
            catch
            {
                return null;
            }
        }

        public List<string> Names()
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.UnionWith(current.Keys);
            set.UnionWith(original.Keys);
            set.UnionWith(rules.Keys);
            return new List<string>(set);
        }

        public ModelExtras Get(string name)
        {
            current.TryGetValue(name, out MaterialMapping c);
            original.TryGetValue(name, out MaterialMapping o);
            rules.TryGetValue(name, out MaterialRuleSet r);
            if (c == null && o == null && r == null)
            {
                return null;
            }
            return new ModelExtras { Current = c, Original = o, Rules = r };
        }

        public void Set(string name, ModelExtras x)
        {
            Remove(name);
            if (x.Current != null && !x.Current.IsEmpty)
            {
                current[name] = x.Current.Clone();
            }
            if (x.Original != null && !x.Original.IsEmpty)
            {
                original[name] = x.Original.Clone();
            }
            if (x.Rules != null && !x.Rules.IsEmpty)
            {
                rules[name] = x.Rules.Clone();
            }
            changed = true;
        }

        public bool Remove(string name)
        {
            bool any = current.Remove(name) | original.Remove(name) | rules.Remove(name);
            changed |= any;
            return any;
        }

        public bool Rename(string oldName, string newName)
        {
            ModelExtras x = Get(oldName);
            if (x == null)
            {
                return false;
            }
            Remove(oldName);
            Set(newName, x);
            return true;
        }

        /// <summary>Writes the files that changed; a file with nothing left in it is removed.</summary>
        public void Save()
        {
            if (!changed)
            {
                return;
            }
            changed = false;
            Write(CurrentFile, current);
            Write(OriginalFile, original);
            Write(RulesFile, rules);
        }

        private static void Write<T>(string file, Dictionary<string, T> data)
        {
            try
            {
                if (data.Count == 0)
                {
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                    }
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(data, Formatting.Indented));
                File.Move(tmp, file, overwrite: true);
            }
            catch
            {
            }
        }
    }
}
