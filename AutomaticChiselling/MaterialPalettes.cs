using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace AutomaticChiselling;

/// <summary>One palette entry of a palettes.json file (Chisel Wizard format).</summary>
public class MaterialPaletteData
{
    public string key;

    public string name;

    public string[] include;

    public string[] except;

    public bool hideFromMenu;

    public bool allowCreativeBlocks = true;
}

/// <summary>
/// Material palettes: named block sets ("rock-*" minus "rock-tuff" …) that the automatic material pick
/// chooses from. Format and default set are the same as Chisel Wizard's, so its palettes can be reused.
/// File: autochisel/palettes.json (created from the bundled set, updated with it while the player
/// has not edited it). Chisel Wizard's own palette files are not read.
/// </summary>
public static class MaterialPalettes
{
    private const string DefaultResource = "AutoChisel.DefaultAssets.palettes.json";

    private static List<MaterialPaletteData> loaded;

    private static long loadedStamp;

    private static readonly Dictionary<string, List<Block>> resolved = new Dictionary<string, List<Block>>();

    /// <summary>Key of the built-in "All blocks" palette: every chisellable block, best-known materials first.</summary>
    public const string AllBlocksKey = "autochisel-allblocks";

    /// <summary>Name shown in menus (the built-in "All blocks" follows the game's language).</summary>
    public static string DisplayName(MaterialPaletteData p)
    {
        if (p == null)
        {
            return "—";
        }
        return (p.key == AllBlocksKey) ? Lang.L("All blocks", "Все блоки") : (p.name ?? p.key);
    }

    /// <summary>The palette takes every block ("*", nothing excepted).</summary>
    public static bool IsAllBlocks(MaterialPaletteData p)
    {
        if (p?.include == null || (p.except != null && Array.Exists(p.except, e => !string.IsNullOrWhiteSpace(e))))
        {
            return false;
        }
        return Array.Exists(p.include, i => i != null && (i.Trim() == "*" || i.Trim() == "*:*"));
    }

    /// <summary>All palettes (keys are made unique). Reloaded when the file changes.</summary>
    public static List<MaterialPaletteData> All()
    {
        EnsureFile();
        long stamp = Stamp();
        if (loaded != null && stamp == loadedStamp)
        {
            return loaded;
        }
        List<MaterialPaletteData> list = new List<MaterialPaletteData>();
        EnsureFile();
        list.AddRange(ReadList(ModPaths.PalettesFile));
        HashSet<string> keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<MaterialPaletteData> result = new List<MaterialPaletteData>();
        foreach (MaterialPaletteData p in list)
        {
            if (p == null || p.include == null || p.include.Length == 0)
            {
                continue;
            }
            string key = string.IsNullOrWhiteSpace(p.key) ? "palette" : p.key.Trim();
            string unique = key;
            int n = 2;
            while (!keys.Add(unique))
            {
                unique = key + "-" + n++;
            }
            p.key = unique;
            if (string.IsNullOrWhiteSpace(p.name))
            {
                p.name = unique;
            }
            result.Add(p);
        }
        // "All blocks" (the old Auto: from all blocks button) as one more palette, unless the file has one like it.
        if (!result.Exists(IsAllBlocks))
        {
            result.Add(new MaterialPaletteData
            {
                key = AllBlocksKey,
                name = Lang.L("All blocks", "Все блоки"),
                include = new string[1] { "*" }
            });
        }
        loaded = result;
        loadedStamp = stamp;
        lock (resolved)
        {
            resolved.Clear();
        }
        return loaded;
    }

    public static MaterialPaletteData Find(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }
        foreach (MaterialPaletteData p in All())
        {
            if (string.Equals(p.key, key, StringComparison.OrdinalIgnoreCase))
            {
                return p;
            }
        }
        return null;
    }

    /// <summary>The palette chosen in the settings, or the first one.</summary>
    public static MaterialPaletteData Current()
    {
        List<MaterialPaletteData> all = All();
        return Find(ModSettings.Instance.PaletteKey) ?? ((all.Count > 0) ? all[0] : null);
    }

    /// <summary>Palettes shown in menus (hidden ones only when currently selected).</summary>
    public static List<MaterialPaletteData> Visible()
    {
        List<MaterialPaletteData> list = new List<MaterialPaletteData>();
        string current = ModSettings.Instance.PaletteKey;
        foreach (MaterialPaletteData p in All())
        {
            if (!p.hideFromMenu || string.Equals(p.key, current, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(p);
            }
        }
        return list;
    }

    /// <summary>
    /// Creative blocks may be picked: always in creative mode, in survival only when the player
    /// turned it on in the settings. Every palette and "All blocks" follow it, in both match modes.
    /// </summary>
    /// <summary>Goes up when "Creative blocks" is switched, so open previews pick their blocks again.</summary>
    public static int CreativeVersion;

    public static bool CreativeBlocksAllowed(ICoreClientAPI capi)
    {
        return ModSettings.Instance.CreativeBlocksInSurvival || capi?.World?.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;
    }

    /// <summary>Chisellable blocks of a palette, in a stable order. Main thread (block search).</summary>
    public static List<Block> Blocks(ICoreClientAPI capi, MaterialPaletteData palette)
    {
        List<Block> list = new List<Block>();
        if (capi?.World?.Blocks == null || palette == null)
        {
            return list;
        }
        bool creative = CreativeBlocksAllowed(capi);
        bool wizz = BlockMatcher.WizzMode;
        string cacheKey = palette.key + "|" + creative + "|" + wizz;
        lock (resolved)
        {
            if (resolved.TryGetValue(cacheKey, out List<Block> hit))
            {
                return new List<Block>(hit);
            }
        }
        if (wizz)
        {
            // Chisel Wizard mode: its own block search and chisel check.
            try
            {
                list = WizzPalette.Blocks(capi, palette);
            }
            catch (Exception ex)
            {
                capi.Logger.Warning("[AutoChisel] Palette '" + palette.key + "' failed: " + ex.Message);
                list = new List<Block>();
            }
            lock (resolved)
            {
                resolved[cacheKey] = list;
            }
            return new List<Block>(list);
        }
        if (palette.key == AllBlocksKey)
        {
            list = BlockColorPicker.AllGameBlocks(capi);
            lock (resolved)
            {
                resolved[cacheKey] = list;
            }
            return new List<Block>(list);
        }
        Regex[] include = Compile(palette.include);
        Regex[] except = Compile(palette.except);
        foreach (Block block in capi.World.Blocks)
        {
            if (block == null || block.Id == 0 || block.Code == null)
            {
                continue;
            }
            string path = block.Code.Path;
            string full = block.Code.ToString();
            if (!Matches(include, path, full) || Matches(except, path, full))
            {
                continue;
            }
            bool isCreativeBlock = path.StartsWith("creativeblock", StringComparison.OrdinalIgnoreCase);
            if (isCreativeBlock && (!palette.allowCreativeBlocks || !creative))
            {
                continue;
            }
            try
            {
                if (block.IsLiquid() || !BlockColorPicker.IsBlockChisellable(capi, block))
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }
            list.Add(block);
        }
        lock (resolved)
        {
            resolved[cacheKey] = list;
        }
        return new List<Block>(list);
    }

    /// <summary>
    /// Forgets the resolved block lists. They hold Block objects of the world they were built in; another
    /// world numbers blocks differently, so a stale list puts the old world's ids (and colours) on the
    /// new world's blocks. Call on every world load.
    /// </summary>
    public static void ClearResolved()
    {
        lock (resolved)
        {
            resolved.Clear();
        }
    }

    /// <summary>True when the block belongs to the palette (wildcards only, no chisel test).</summary>
    public static bool Contains(MaterialPaletteData palette, Block block)
    {
        if (palette == null || block?.Code == null)
        {
            return false;
        }
        string path = block.Code.Path;
        string full = block.Code.ToString();
        return Matches(Compile(palette.include), path, full) && !Matches(Compile(palette.except), path, full);
    }

    private static bool Matches(Regex[] patterns, string path, string full)
    {
        foreach (Regex r in patterns)
        {
            if (r.IsMatch(path) || r.IsMatch(full))
            {
                return true;
            }
        }
        return false;
    }

    private static readonly Dictionary<string, Regex> regexCache = new Dictionary<string, Regex>();

    private static Regex[] Compile(string[] patterns)
    {
        if (patterns == null || patterns.Length == 0)
        {
            return Array.Empty<Regex>();
        }
        List<Regex> list = new List<Regex>(patterns.Length);
        lock (regexCache)
        {
            foreach (string p in patterns)
            {
                if (string.IsNullOrWhiteSpace(p))
                {
                    continue;
                }
                string pat = p.Trim();
                if (!regexCache.TryGetValue(pat, out Regex r))
                {
                    r = new Regex("^" + Regex.Escape(pat).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    regexCache[pat] = r;
                }
                list.Add(r);
            }
        }
        return list.ToArray();
    }

    /// <summary>Change marker of the palette file (write time).</summary>
    private static long Stamp()
    {
        try
        {
            if (File.Exists(ModPaths.PalettesFile))
            {
                return File.GetLastWriteTimeUtc(ModPaths.PalettesFile).Ticks;
            }
        }
        catch
        {
        }
        return 0L;
    }

    /// <summary>SHA-256 of the bundled palettes.json the mod wrote last time (next to the file).</summary>
    private static string InstalledHashFile => Path.Combine(Path.GetDirectoryName(ModPaths.PalettesFile), ".palettes_default");

    /// <summary>
    /// SHA-256 of earlier bundled palettes.json versions. A file with one of these hashes was never
    /// edited by the player and is replaced by the current bundled set.
    /// </summary>
    private static readonly HashSet<string> KnownOldDefaultHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "E3FF567C00C394636E0386E87528DAAC5226E25AE12D41898CFC87521420A77C" // the previous palette set: coconut, long names, density flags
    };

    private static bool fileChecked;

    /// <summary>
    /// Creates autochisel/palettes.json from the bundled set, and once per session updates it to the
    /// bundled set when the player never edited it (hash matches what the mod wrote or an older default).
    /// An edited file is left alone.
    /// </summary>
    private static void EnsureFile()
    {
        if (fileChecked && File.Exists(ModPaths.PalettesFile))
        {
            return;
        }
        try
        {
            byte[] bundled;
            using (Stream stream = typeof(MaterialPalettes).Assembly.GetManifestResourceStream(DefaultResource))
            {
                if (stream == null)
                {
                    fileChecked = true;
                    return;
                }
                using MemoryStream memory = new MemoryStream();
                stream.CopyTo(memory);
                bundled = memory.ToArray();
            }
            string bundledHash = Sha256(bundled);
            Directory.CreateDirectory(Path.GetDirectoryName(ModPaths.PalettesFile));
            if (File.Exists(ModPaths.PalettesFile))
            {
                string current = Sha256(File.ReadAllBytes(ModPaths.PalettesFile));
                if (!string.Equals(current, bundledHash, StringComparison.OrdinalIgnoreCase))
                {
                    string installed = File.Exists(InstalledHashFile) ? File.ReadAllText(InstalledHashFile).Trim() : null;
                    bool untouched = string.Equals(current, installed, StringComparison.OrdinalIgnoreCase) || KnownOldDefaultHashes.Contains(current);
                    if (!untouched)
                    {
                        fileChecked = true;
                        return;
                    }
                    File.WriteAllBytes(ModPaths.PalettesFile, bundled);
                }
            }
            else
            {
                File.WriteAllBytes(ModPaths.PalettesFile, bundled);
            }
            File.WriteAllText(InstalledHashFile, bundledHash);
        }
        catch
        {
        }
        fileChecked = true;
    }

    private static string Sha256(byte[] data)
    {
        using System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
    }

    /// <summary>Reads a plain list or a {"palettes": [...]} wrapper.</summary>
    private static List<MaterialPaletteData> ReadList(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new List<MaterialPaletteData>();
            }
            string text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text))
            {
                return new List<MaterialPaletteData>();
            }
            if (text.TrimStart().StartsWith("[", StringComparison.Ordinal))
            {
                return JsonConvert.DeserializeObject<List<MaterialPaletteData>>(text) ?? new List<MaterialPaletteData>();
            }
            Wrapper w = JsonConvert.DeserializeObject<Wrapper>(text);
            return w?.palettes ?? new List<MaterialPaletteData>();
        }
        catch
        {
            return new List<MaterialPaletteData>();
        }
    }

    private class Wrapper
    {
        public List<MaterialPaletteData> palettes;
    }
}
