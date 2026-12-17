using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// Converts between AutoChisel's .vox models (+ material mapping) and the game's WorldEdit schematic
/// format (.json, also used by Schematica). Chisel blocks keep their exact voxels and materials both ways;
/// regular blocks become full voxel blocks of their own material and come back as regular blocks.
/// </summary>
public static class SchematicConverter
{
    // ------------------------------------------------------------------ import: .json → .vox

    public sealed class ImportResult
    {
        public string Error;

        /// <summary>Model name without extension (in autochisel/models).</summary>
        public string ModelName;

        public MaterialMapping Mapping;

        public VoxelsStorage Storage;

        public int Blocks;

        public int ChiselBlocks;

        public int SkippedBlocks;

        public int Materials;

        /// <summary>Materials beyond the 255 colours a .vox can hold, merged into the closest colour.</summary>
        public int MergedMaterials;
    }

    private sealed class RawBlock
    {
        public int X;

        public int Y;

        public int Z;

        public string Code;

        public uint[] Cuboids;

        public string[] MatCodes;
    }

    private sealed class ParsedSchematic
    {
        public List<RawBlock> Blocks = new List<RawBlock>();

        public HashSet<string> Codes = new HashSet<string>(StringComparer.Ordinal);

        public string Error;
    }

    private enum Kind
    {
        Skip,
        Cube,
        Other
    }

    private sealed class CodeInfo
    {
        public Kind Kind;

        public byte[] Color;

        /// <summary>
        /// Voxels a plain block of this code fills (x*256 + y*16 + z), for stairs and slabs the game chisels
        /// from their collision boxes; null = the whole block.
        /// </summary>
        public bool[] Shape;

        public int ShapeVolume = 4096;
    }

    /// <summary>
    /// Reads a schematic, writes autochisel/models/&lt;name&gt;.chisel and returns its material mapping and the
    /// loaded model. Heavy parts run on worker threads; <paramref name="onDone"/> runs on the main thread.
    /// </summary>
    public static void ImportAsync(ICoreClientAPI capi, string jsonPath, string modelName, bool includeAllBlocks, Action<ImportResult> onDone, WorkProgress progress = null)
    {
        // 0–45 %: reading the .json, 45–85 %: voxels and the model file, 85–100 %: loading the new model.
        BackgroundWork.RunModel(capi, () => Parse(jsonPath, progress), delegate (ParsedSchematic parsed)
        {
            if (parsed.Error != null)
            {
                onDone(new ImportResult { Error = parsed.Error });
                return;
            }
            // Block classes and texture colours need the game: main thread, once per distinct code.
            Dictionary<string, CodeInfo> info = new Dictionary<string, CodeInfo>(StringComparer.Ordinal);
            foreach (string code in parsed.Codes)
            {
                info[code] = Classify(capi, code, includeAllBlocks);
            }
            BackgroundWork.RunModel(capi, () => BuildAndWrite(parsed, info, modelName, progress), onDone, delegate (Exception e)
            {
                onDone(new ImportResult { Error = e.Message });
            });
        }, delegate (Exception e)
        {
            onDone(new ImportResult { Error = e.Message });
        });
    }

    private static ParsedSchematic Parse(string jsonPath, WorkProgress progress = null)
    {
        ParsedSchematic result = new ParsedSchematic();
        string error = null;
        progress?.Stage(0f, 0.45f);
        BlockSchematic schematic = BlockSchematic.LoadFromFile(jsonPath, ref error);
        // The game reads the file in one go; the blocks after it are counted.
        progress?.Report(0.5f);
        if (schematic == null)
        {
            result.Error = error ?? "Can't read the file.";
            return result;
        }
        if (schematic.Indices == null || schematic.BlockIds == null || schematic.Indices.Count == 0)
        {
            result.Error = Lang.L("The schematic has no blocks.", "В схеме нет блоков.");
            return result;
        }
        Dictionary<int, AssetLocation> codes = schematic.BlockCodes ?? new Dictionary<int, AssetLocation>();
        HashSet<uint> seen = new HashSet<uint>();
        int count = Math.Min(schematic.Indices.Count, schematic.BlockIds.Count);
        for (int i = 0; i < count; i++)
        {
            uint index = schematic.Indices[i];
            if (progress != null && (i & 4095) == 0)
            {
                progress.Report(0.5f + 0.5f * i / count);
            }
            if (!codes.TryGetValue(schematic.BlockIds[i], out AssetLocation loc) || loc == null)
            {
                continue;
            }
            string code = loc.ToString();
            RawBlock raw = new RawBlock
            {
                X = (int)(index & 0x3FF),
                Y = (int)((index >> 20) & 0x3FF),
                Z = (int)((index >> 10) & 0x3FF),
                Code = code
            };
            if (schematic.BlockEntities != null && schematic.BlockEntities.TryGetValue(index, out string beData) && !string.IsNullOrEmpty(beData) && IsChiselCode(loc))
            {
                try
                {
                    TreeAttribute tree = schematic.DecodeBlockEntityData(beData);
                    if (tree["cuboids"] != null)
                    {
                        raw.Cuboids = BlockEntityMicroBlock.GetVoxelCuboids(tree);
                        raw.MatCodes = MaterialCodesOf(tree, codes);
                    }
                }
                catch
                {
                    raw.Cuboids = null;
                }
            }
            // A position can appear twice (block + liquid layer): the first solid entry wins, decided later.
            if (raw.Cuboids != null && raw.MatCodes != null)
            {
                foreach (string m in raw.MatCodes)
                {
                    if (m != null)
                    {
                        result.Codes.Add(m);
                    }
                }
            }
            else
            {
                raw.Cuboids = null;
                raw.MatCodes = null;
                result.Codes.Add(code);
            }
            result.Blocks.Add(raw);
            seen.Add(index);
        }
        return result;
    }

    private static bool IsChiselCode(AssetLocation loc)
    {
        string path = loc?.Path ?? "";
        return path.Contains("chiseled") || path.StartsWith("microblock", StringComparison.Ordinal);
    }

    private static string[] MaterialCodesOf(TreeAttribute tree, Dictionary<int, AssetLocation> codes)
    {
        if (tree["materialCodes"] is StringArrayAttribute mc && mc.value != null && mc.value.Length > 0)
        {
            return mc.value;
        }
        if (tree["materials"] is StringArrayAttribute sm && sm.value != null)
        {
            return sm.value;
        }
        if (tree["materials"] is IntArrayAttribute im && im.value != null)
        {
            string[] arr = new string[im.value.Length];
            for (int i = 0; i < arr.Length; i++)
            {
                arr[i] = codes.TryGetValue(im.value[i], out AssetLocation l) ? l?.ToString() : null;
            }
            return arr;
        }
        return null;
    }

    private static CodeInfo Classify(ICoreClientAPI capi, string code, bool includeAllBlocks)
    {
        CodeInfo ci = new CodeInfo { Kind = Kind.Skip };
        Block block = capi.World.GetBlock(new AssetLocation(code));
        if (block == null || block.Id == 0 || block.Code == null)
        {
            return ci;
        }
        try
        {
            // Exact match: "stairs" and "chair" contain "air" too.
            if (block.IsLiquid() || block.BlockMaterial == EnumBlockMaterial.Water || block.BlockMaterial == EnumBlockMaterial.Lava || block.Code.Path == "air")
            {
                return ci;
            }
        }
        catch
        {
            return ci;
        }
        ci.Color = MaterialColors.Get(capi, block) ?? new byte[4] { 180, 180, 180, 255 };
        if (CopyModeManager.IsChiselableFullBlock(capi, block) || BlockColorPicker.IsBlockChisellable(capi, block) || ExplicitlyChisellable(block))
        {
            ci.Kind = Kind.Cube;
            if (block.Attributes?["chiselShapeFromCollisionBox"].AsBool(false) == true)
            {
                ci.Shape = ShapeFromBoxes(block.CollisionBoxes, out ci.ShapeVolume);
            }
        }
        else if (includeAllBlocks && !(block is BlockMicroBlock))
        {
            ci.Kind = Kind.Other;
        }
        return ci;
    }

    private static bool ExplicitlyChisellable(Block block)
    {
        try
        {
            return block.Attributes?["canChisel"].AsBool(false) == true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Voxel mask of collision boxes (null when they fill the whole block or there are none).</summary>
    internal static bool[] ShapeFromBoxes(Cuboidf[] boxes, out int volume)
    {
        volume = 4096;
        if (boxes == null || boxes.Length == 0)
        {
            return null;
        }
        bool[] mask = new bool[4096];
        int n = 0;
        foreach (Cuboidf b in boxes)
        {
            if (b == null)
            {
                continue;
            }
            int x1 = Math.Clamp((int)Math.Round(b.X1 * 16f), 0, 16), x2 = Math.Clamp((int)Math.Round(b.X2 * 16f), 0, 16);
            int y1 = Math.Clamp((int)Math.Round(b.Y1 * 16f), 0, 16), y2 = Math.Clamp((int)Math.Round(b.Y2 * 16f), 0, 16);
            int z1 = Math.Clamp((int)Math.Round(b.Z1 * 16f), 0, 16), z2 = Math.Clamp((int)Math.Round(b.Z2 * 16f), 0, 16);
            for (int x = x1; x < x2; x++)
            {
                for (int y = y1; y < y2; y++)
                {
                    for (int z = z1; z < z2; z++)
                    {
                        int i = (x * 16 + y) * 16 + z;
                        if (!mask[i])
                        {
                            mask[i] = true;
                            n++;
                        }
                    }
                }
            }
        }
        if (n == 0 || n == 4096)
        {
            return null;
        }
        volume = n;
        return mask;
    }

    private static ImportResult BuildAndWrite(ParsedSchematic parsed, Dictionary<string, CodeInfo> info, string modelName, WorkProgress progress = null)
    {
        progress?.Stage(0.45f, 0.75f);
        ImportResult res = new ImportResult();
        // Voxels per material decide which materials keep their own palette slot when there are more than 255.
        Dictionary<string, long> volume = new Dictionary<string, long>(StringComparer.Ordinal);
        HashSet<long> taken = new HashSet<long>();
        List<RawBlock> kept = new List<RawBlock>();
        foreach (RawBlock raw in parsed.Blocks)
        {
            long key = ((long)raw.X << 40) | ((long)raw.Y << 20) | (uint)raw.Z;
            if (raw.Cuboids != null)
            {
                if (!taken.Add(key))
                {
                    continue;
                }
                kept.Add(raw);
                res.ChiselBlocks++;
                foreach (uint c in raw.Cuboids)
                {
                    BlockEntityMicroBlock.FromUint(c, out int x1, out int y1, out int z1, out int x2, out int y2, out int z2, out int mat);
                    if (mat < raw.MatCodes.Length && raw.MatCodes[mat] != null && info.TryGetValue(raw.MatCodes[mat], out CodeInfo ci) && ci.Kind != Kind.Skip)
                    {
                        Add(volume, raw.MatCodes[mat], (long)(x2 - x1) * (y2 - y1) * (z2 - z1));
                    }
                }
                continue;
            }
            if (!info.TryGetValue(raw.Code, out CodeInfo bi) || bi.Kind == Kind.Skip)
            {
                res.SkippedBlocks++;
                continue;
            }
            if (!taken.Add(key))
            {
                continue;
            }
            kept.Add(raw);
            Add(volume, raw.Code, bi.ShapeVolume);
        }
        if (kept.Count == 0)
        {
            res.Error = Lang.L("Nothing to import: no chisel blocks or full blocks in the schematic.", "Нечего импортировать: в схеме нет чизел-блоков и целых блоков.");
            return res;
        }
        // ---- palette: one slot per material, the biggest first; the rest join the closest colour
        List<string> order = volume.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
        Dictionary<string, byte> slotOf = new Dictionary<string, byte>(StringComparer.Ordinal);
        byte[][] palette = new byte[256][];
        for (int i = 0; i < 256; i++)
        {
            palette[i] = new byte[4] { 180, 180, 180, 255 };
        }
        HashSet<int> usedColours = new HashSet<int>();
        MaterialMapping mapping = new MaterialMapping { CaptureFacing = 3 };
        byte next = 1;
        foreach (string code in order)
        {
            if (next == 0)
            {
                break;
            }
            byte[] col = UniqueColour(info[code].Color, usedColours);
            palette[next] = col;
            slotOf[code] = next;
            mapping.Assign(next, new AssetLocation(code));
            next = (byte)((next == 255) ? 0 : (next + 1));
        }
        foreach (string code in order)
        {
            if (slotOf.ContainsKey(code))
            {
                continue;
            }
            slotOf[code] = ClosestSlot(info[code].Color, palette, mapping);
            res.MergedMaterials++;
        }
        res.Materials = order.Count;
        // ---- voxels: full blocks of one slot share one read-only cell
        GeneratedShape shape = GeneratedShape.Sparse();
        shape.Palette = palette;
        Dictionary<byte, byte[]> fullCells = new Dictionary<byte, byte[]>();
        int placed = 0;
        foreach (RawBlock raw in kept)
        {
            if (progress != null && (placed++ & 4095) == 0)
            {
                progress.Report((float)placed / Math.Max(1, kept.Count));
            }
            if (raw.Cuboids == null)
            {
                byte s = slotOf[raw.Code];
                bool[] mask = info[raw.Code].Shape;
                if (mask != null)
                {
                    // Stairs, slabs: the shape the game gives them when they are chiselled.
                    byte[] part = new byte[4096];
                    for (int i = 0; i < 4096; i++)
                    {
                        if (mask[i])
                        {
                            part[i] = s;
                        }
                    }
                    shape.SetCell(raw.X, raw.Y, raw.Z, part);
                    res.Blocks++;
                    continue;
                }
                if (!fullCells.TryGetValue(s, out byte[] cell))
                {
                    cell = new byte[4096];
                    Array.Fill(cell, s);
                    fullCells[s] = cell;
                }
                shape.SetCell(raw.X, raw.Y, raw.Z, cell);
                res.Blocks++;
                continue;
            }
            byte[] voxels = null;
            foreach (uint c in raw.Cuboids)
            {
                BlockEntityMicroBlock.FromUint(c, out int x1, out int y1, out int z1, out int x2, out int y2, out int z2, out int mat);
                if (mat >= raw.MatCodes.Length || raw.MatCodes[mat] == null || !slotOf.TryGetValue(raw.MatCodes[mat], out byte s))
                {
                    continue;
                }
                voxels ??= new byte[4096];
                for (int x = Math.Max(0, x1); x < Math.Min(16, x2); x++)
                {
                    for (int y = Math.Max(0, y1); y < Math.Min(16, y2); y++)
                    {
                        int row = (x * 16 + y) * 16;
                        for (int z = Math.Max(0, z1); z < Math.Min(16, z2); z++)
                        {
                            voxels[row + z] = s;
                        }
                    }
                }
            }
            if (voxels != null)
            {
                shape.SetCell(raw.X, raw.Y, raw.Z, voxels);
                res.Blocks++;
            }
        }
        if (shape.IsEmpty)
        {
            res.Error = Lang.L("Nothing to import.", "Нечего импортировать.");
            return res;
        }
        string models = ModPaths.Models;
        Directory.CreateDirectory(models);
        string name = ModelFiles.UniqueName(SanitizeFileName(modelName));
        // Block-aligned: partly filled edge blocks keep their place on the block grid.
        // The compact format: a schematic of whole blocks stays about as small as its .json.
        progress?.Stage(0.75f, 0.85f);
        VoxelsStorage storage = VoxelsStorage.FromSource(shape.ToSource(true), name,
            palette: CompactModelFile.ShapePalette(shape.Palette), aligned: true);
        storage.Progress = progress;
        storage.MaterialMapping = mapping.Clone();
        progress?.Stage(0.85f, 0.95f);
        storage.EnsureModel();
        progress?.Stage(0.95f, 1f);
        CompactModelFile.Write(ModelFiles.CompactPath(name), shape, blockAligned: true);
        progress?.Report(1f);
        storage.Progress = null;
        res.ModelName = name;
        res.Mapping = mapping;
        res.Storage = (storage.GetBlockCount() > 0) ? storage : null;
        return res;
    }

    private static void Add(Dictionary<string, long> d, string key, long v)
    {
        d[key] = d.TryGetValue(key, out long n) ? (n + v) : v;
    }

    /// <summary>
    /// The model loader merges palette slots of the same colour, so two materials that look alike
    /// (e.g. "stairs facing north" and "facing south") get colours one step apart.
    /// </summary>
    internal static byte[] UniqueColour(byte[] col, HashSet<int> used)
    {
        int r = col[0], g = col[1], b = col[2];
        for (int step = 0; step < 4096; step++)
        {
            int dr = (step % 3 == 0) ? (step / 3 % 7) - 3 : 0;
            int dg = (step % 3 == 1) ? (step / 3 % 7) - 3 : 0;
            int db = (step % 3 == 2) ? (step / 3 % 7) - 3 : 0;
            int rr = Math.Clamp(r + dr + step / 63, 0, 255);
            int gg = Math.Clamp(g + dg, 0, 255);
            int bb = Math.Clamp(b + db, 0, 255);
            int key = (rr << 16) | (gg << 8) | bb;
            if (used.Add(key))
            {
                return new byte[4] { (byte)rr, (byte)gg, (byte)bb, 255 };
            }
        }
        return new byte[4] { (byte)r, (byte)g, (byte)b, 255 };
    }

    private static byte ClosestSlot(byte[] col, byte[][] palette, MaterialMapping mapping)
    {
        var lab = BlockColorPicker.Lab(col[0], col[1], col[2]);
        byte best = 1;
        double bestD = double.MaxValue;
        foreach (byte idx in mapping.Assignments.Keys)
        {
            byte[] p = palette[idx];
            var l2 = BlockColorPicker.Lab(p[0], p[1], p[2]);
            double d = (lab.L - l2.L) * (lab.L - l2.L) + (lab.a - l2.a) * (lab.a - l2.a) + (lab.b - l2.b) * (lab.b - l2.b);
            if (d < bestD)
            {
                bestD = d;
                best = idx;
            }
        }
        return best;
    }

    // ------------------------------------------------------------------ export: model → .json

    public sealed class ExportResult
    {
        public string Error;

        public string FilePath;

        public int Blocks;

        public int ChiselBlocks;

        /// <summary>Colours that had no material and were picked automatically.</summary>
        public int AutoPicked;
    }

    /// <summary>What one palette index becomes in the world.</summary>
    private struct Target
    {
        public int BlockId;

        public string Code;

        public bool Chisellable;
    }

    /// <summary>
    /// Writes the model as placed (rotation, mirror, switched-off materials) to WorldEdit/&lt;name&gt;.json.
    /// <paramref name="mapping"/> should already have the material rules applied. Colours without a
    /// material are given one from the current palette first.
    /// </summary>
    public static void ExportAsync(ICoreClientAPI capi, VoxelsStorage storage, MaterialMapping mapping, string name, Action<ExportResult> onDone, WorkProgress progress = null)
    {
        if (storage == null)
        {
            onDone(new ExportResult { Error = Lang.L("No model.", "Нет модели.") });
            return;
        }
        // Work on a copy: the auto-picked colours must not end up in the player's mapping.
        MaterialMapping map = mapping?.Clone() ?? new MaterialMapping();
        int autoPicked = 0;
        List<byte> unassigned = new List<byte>();
        foreach (byte idx in storage.UsedPaletteIndices)
        {
            if (idx != 0 && !map.Assignments.ContainsKey(idx))
            {
                unassigned.Add(idx);
            }
        }
        if (unassigned.Count > 0)
        {
            MaterialMapping picked = new MaterialMapping();
            if (!BlockColorPicker.AutoPickFromPalette(capi, picked, unassigned, storage.Palette))
            {
                BlockColorPicker.AutoPick(capi, picked, unassigned, storage.Palette, BlockColorPicker.AllGameBlocks(capi));
            }
            foreach (KeyValuePair<byte, string> kv in picked.Assignments)
            {
                map.Assignments[kv.Key] = kv.Value;
                autoPicked++;
            }
        }
        Target[] targets = new Target[256];
        foreach (KeyValuePair<byte, string> kv in map.Assignments)
        {
            Block b = capi.World.GetBlock(new AssetLocation(kv.Value));
            if (b != null && b.Id != 0)
            {
                targets[kv.Key] = new Target
                {
                    BlockId = b.Id,
                    Code = b.Code.ToString(),
                    Chisellable = BlockColorPicker.IsBlockChisellable(capi, b) || CopyModeManager.IsChiselableFullBlock(capi, b)
                };
            }
        }
        Block chiselBlock = capi.World.GetBlock(new AssetLocation("chiseledblock"));
        if (chiselBlock == null || chiselBlock.Id == 0)
        {
            onDone(new ExportResult { Error = "game:chiseledblock not found" });
            return;
        }
        bool anyTarget = false;
        for (int i = 0; i < 256; i++)
        {
            anyTarget |= targets[i].BlockId != 0;
        }
        if (!anyTarget)
        {
            onDone(new ExportResult { Error = Lang.L("No materials assigned and none could be picked.", "Материалы не назначены и подобрать их не удалось.") });
            return;
        }
        bool fullAsPlain = ModSettings.Instance.ExportFullAsPlain;
        string fileBase = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? storage.GetFileName() : name);
        BackgroundWork.Run(capi, delegate
        {
            // 0–10 %: block data (when the model is not placed yet or colours were switched off), then the file.
            WorkProgress before = storage.Progress;
            if (progress != null)
            {
                progress.Stage(0f, 0.1f);
                storage.Progress = progress;
            }
            try
            {
                storage.EnsureModel();
            }
            finally
            {
                storage.Progress = before;
            }
            progress?.Stage(0.1f, 1f);
            // Fallback for voxels without a material: the model's most used material.
            int fallback = -1;
            int bestCount = -1;
            foreach (KeyValuePair<byte, int> kv in storage.GetPaletteUsage().BlocksPerIndex())
            {
                if (targets[kv.Key].BlockId != 0 && kv.Value > bestCount)
                {
                    bestCount = kv.Value;
                    fallback = kv.Key;
                }
            }
            for (int i = 1; i < 256 && fallback < 0; i++)
            {
                if (targets[i].BlockId != 0)
                {
                    fallback = i;
                }
            }
            ExportResult r = WriteSchematic(storage, targets, (byte)fallback, chiselBlock, fullAsPlain, fileBase, null, (progress == null) ? null : progress.Report);
            r.AutoPicked = autoPicked;
            return r;
        }, onDone, delegate (Exception e)
        {
            onDone(new ExportResult { Error = e.Message });
        });
    }

    /// <summary>
    /// The export without the game: every used colour gets a made-up block, the file goes to
    /// <paramref name="dir"/>. For the headless tests (time, memory, same file before and after a change).
    /// </summary>
    internal static ExportResult ExportForTest(VoxelsStorage storage, string dir, bool fullAsPlain, Action<float> progress = null)
    {
        storage.EnsureModel();
        Target[] targets = new Target[256];
        byte fallback = 0;
        foreach (byte idx in storage.UsedPaletteIndices)
        {
            if (idx == 0)
            {
                continue;
            }
            // Pairs of colours share a block, like a stone and its polished variant.
            targets[idx] = new Target { BlockId = 100 + idx / 2, Code = "game:test-material-" + idx / 2, Chisellable = true };
            if (fallback == 0)
            {
                fallback = idx;
            }
        }
        Block chisel = new Block { BlockId = 1, Code = new AssetLocation("game", "chiseledblock") };
        return WriteSchematic(storage, targets, fallback, chisel, fullAsPlain, "test", dir, progress);
    }

    /// <summary>Per-thread buffers of the export: one block's voxels, colours and material slots.</summary>
    private sealed class ExportScratch
    {
        public readonly bool[] Flags = new bool[4096];

        public readonly byte[] Cols = new byte[4096];

        public readonly int[] SlotGrid = new int[4096];

        public readonly bool[] Done = new bool[4096];

        /// <summary>Slot of a palette index in the block being written, -1 = not met yet.</summary>
        public readonly int[] SlotOf = new int[256];

        /// <summary>Palette index that opened each slot.</summary>
        public readonly int[] Ids = new int[256];

        public readonly int[] Count = new int[256];

        public readonly List<int> Mats = new List<int>();
    }

    private static ExportResult WriteSchematic(VoxelsStorage storage, Target[] targets, byte fallback, Block chiselBlock, bool fullAsPlain, string fileBase, string dir = null, Action<float> progress = null)
    {
        ExportResult res = new ExportResult();
        storage.EnsureModel();
        IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks = storage.GetVoxelBlocksReadOnly();
        if (blocks.Count == 0)
        {
            res.Error = Lang.L("The model is empty.", "Модель пустая.");
            return res;
        }
        int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
        foreach (BlockPos p in blocks.Keys)
        {
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            minZ = Math.Min(minZ, p.Z);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
            maxZ = Math.Max(maxZ, p.Z);
        }
        if (maxX - minX >= 1024 || maxY - minY >= 1024 || maxZ - minZ >= 1024)
        {
            res.Error = Lang.L("The schematic format holds at most 1024 blocks per side.", "Формат схемы вмещает не больше 1024 блоков по стороне.");
            return res;
        }
        BlockSchematic schematic = new BlockSchematic
        {
            GameVersion = GameVersion.ShortGameVersion,
            SizeX = maxX - minX + 1,
            SizeY = maxY - minY + 1,
            SizeZ = maxZ - minZ + 1,
            ReplaceMode = EnumReplaceMode.ReplaceAllNoAir
        };
        string chiselCode = chiselBlock.Code.ToShortString();
        schematic.BlockCodes[chiselBlock.Id] = chiselBlock.Code;
        // Same order the game packs in (Y, Z, X), so the file looks like one WorldEdit wrote. The packed
        // index (y, z, x) is that order.
        int n = blocks.Count;
        uint[] index = new uint[n];
        VoxelBlockData[] data = new VoxelBlockData[n];
        int at = 0;
        foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in blocks)
        {
            index[at] = (uint)(((kv.Key.Y - minY) << 20) | ((kv.Key.Z - minZ) << 10) | (kv.Key.X - minX));
            data[at++] = kv.Value;
        }
        Array.Sort(index, data);
        progress?.Invoke(0.03f);
        // Every block on its own, on all cores: a regular block's id, or the chisel block's packed data.
        int[] plainId = new int[n];
        int[][] materials = new int[n][];
        string[] entity = new string[n];
        int done = 0;
        Parallel.For(0, n, () => new ExportScratch(), delegate (int i, System.Threading.Tasks.ParallelLoopState _, ExportScratch s)
        {
            EncodeBlock(data[i], index[i], targets, fallback, fullAsPlain, chiselCode, schematic, s, out plainId[i], out materials[i], out entity[i]);
            if (progress != null && (i & 2047) == 0)
            {
                progress(0.03f + 0.72f * Math.Min(1f, (float)System.Threading.Interlocked.Add(ref done, 2048) / n));
            }
            return s;
        }, delegate
        {
        });
        // The file's lists, in block order; block codes in the order they are first used.
        Dictionary<int, AssetLocation> codeOf = new Dictionary<int, AssetLocation>();
        for (int i = 0; i < 256; i++)
        {
            if (targets[i].BlockId != 0 && !codeOf.ContainsKey(targets[i].BlockId))
            {
                codeOf[targets[i].BlockId] = new AssetLocation(targets[i].Code);
            }
        }
        long textSize = 0;
        for (int i = 0; i < n; i++)
        {
            if (plainId[i] != 0)
            {
                schematic.Indices.Add(index[i]);
                schematic.BlockIds.Add(plainId[i]);
                schematic.BlockCodes.TryAdd(plainId[i], codeOf[plainId[i]]);
                res.Blocks++;
                textSize += 16;
            }
            else if (entity[i] != null)
            {
                foreach (int id in materials[i])
                {
                    schematic.BlockCodes.TryAdd(id, codeOf[id]);
                }
                schematic.Indices.Add(index[i]);
                schematic.BlockIds.Add(chiselBlock.Id);
                schematic.BlockEntities[index[i]] = entity[i];
                res.Blocks++;
                res.ChiselBlocks++;
                textSize += 32 + entity[i].Length;
            }
        }
        plainId = null;
        materials = null;
        entity = null;
        data = null;
        progress?.Invoke(0.78f);
        dir ??= ModPaths.WorldEdit;
        Directory.CreateDirectory(dir);
        string file = UniqueName(dir, fileBase, ".json");
        string path = Path.Combine(dir, file + ".json");
        // The same text BlockSchematic.Save writes, but straight into the file: Save builds the whole file
        // as one string first, gigabytes of it for a big model.
        string tmp = path + ".tmp";
        try
        {
            using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (StreamWriter sw = new StreamWriter(new CountingStream(fs, textSize, progress, 0.78f, 1f)))
            using (Newtonsoft.Json.JsonTextWriter jw = new Newtonsoft.Json.JsonTextWriter(sw) { Formatting = Newtonsoft.Json.Formatting.None })
            {
                Newtonsoft.Json.JsonSerializer serializer = Newtonsoft.Json.JsonSerializer.CreateDefault();
                serializer.Formatting = Newtonsoft.Json.Formatting.None;
                serializer.Serialize(jw, schematic);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch (IOException ex)
        {
            try
            {
                File.Delete(tmp);
            }
            catch
            {
            }
            res.Error = "Failed exporting: " + ex.Message;
            return res;
        }
        progress?.Invoke(1f);
        res.FilePath = path;
        return res;
    }

    /// <summary>
    /// One block of the export: <paramref name="plainId"/> when it is written as a regular block, else
    /// <paramref name="entity"/> (the chisel block's data) with the block ids of its materials; neither
    /// when the block has nothing to write.
    /// </summary>
    private static void EncodeBlock(VoxelBlockData d, uint index, Target[] targets, byte fallback, bool fullAsPlain, string chiselCode, BlockSchematic schematic, ExportScratch s, out int plainId, out int[] materials, out string entity)
    {
        plainId = 0;
        materials = null;
        entity = null;
        if (d == null || d.VoxelCount == 0)
        {
            return;
        }
        // A whole block of one material that is written as that block: most of a solid model.
        if (d.VoxelCount == 4096 && d.IsOneColour(out byte only) && only != 0 && targets[only].BlockId != 0 && (fullAsPlain || !targets[only].Chisellable))
        {
            plainId = targets[only].BlockId;
            return;
        }
        d.CopyTo(s.Flags, s.Cols);
        bool[] flags = s.Flags;
        byte[] cols = s.Cols;
        // Block id of every voxel; voxels without a material take the block's main material.
        byte main = MainIndex(flags, cols, targets, fallback, s.Count);
        List<int> mats = s.Mats;
        mats.Clear();
        int[] slotGrid = s.SlotGrid;
        int[] slotOf = s.SlotOf;
        int[] ids = s.Ids;
        Array.Fill(slotOf, -1);
        bool allChisellable = true;
        int real = 0;
        for (int i = 0; i < 4096; i++)
        {
            byte idx;
            // No voxel (index 0 is not a colour).
            if (!flags[i] || (idx = cols[i]) == 0)
            {
                slotGrid[i] = -1;
                continue;
            }
            if (targets[idx].BlockId == 0)
            {
                idx = main;
            }
            int slot = slotOf[idx];
            if (slot < 0)
            {
                int id = targets[idx].BlockId;
                slot = mats.IndexOf(id);
                if (slot < 0)
                {
                    if (mats.Count >= 255)
                    {
                        slot = 0;
                    }
                    else
                    {
                        slot = mats.Count;
                        mats.Add(id);
                        ids[slot] = idx;
                        allChisellable &= targets[idx].Chisellable;
                    }
                }
                slotOf[idx] = slot;
            }
            slotGrid[i] = slot;
            real++;
        }
        if (mats.Count == 0)
        {
            return;
        }
        if (mats.Count == 1 && ((fullAsPlain && real == 4096) || !allChisellable))
        {
            plainId = mats[0];
            return;
        }
        materials = mats.ToArray();
        List<uint> cuboids = Cuboids(slotGrid, s.Done);
        SideFlags(slotGrid, out int solid, out int almost, out int emitAo);
        TreeAttribute tree = new TreeAttribute();
        tree.SetInt("posx", (int)(index & 1023));
        tree.SetInt("posy", (int)(index >> 20));
        tree.SetInt("posz", (int)((index >> 10) & 1023));
        tree.SetString("blockCode", chiselCode);
        tree["materials"] = new IntArrayAttribute(materials);
        tree.SetInt("decorRot", 0);
        tree.SetInt("rotation", 360 << 10);
        tree["cuboids"] = new IntArrayAttribute(cuboids.ToArray());
        tree.SetBytes("emitSideAo", new byte[1] { (byte)emitAo });
        tree.SetBytes("sideSolid", new byte[1] { (byte)solid });
        tree.SetBytes("sideAlmostSolid", new byte[1] { (byte)almost });
        tree.SetString("blockName", "");
        entity = schematic.StringEncodeTreeAttribute(tree);
    }

    /// <summary>Most used palette index of a block that has a material (or the model fallback).</summary>
    private static byte MainIndex(bool[] flags, byte[] cols, Target[] targets, byte fallback, int[] count)
    {
        Array.Clear(count);
        for (int i = 0; i < 4096; i++)
        {
            if (flags[i])
            {
                count[cols[i]]++;
            }
        }
        int best = -1;
        int bestN = 0;
        for (int i = 0; i < 256; i++)
        {
            if (count[i] > bestN && targets[i].BlockId != 0)
            {
                bestN = count[i];
                best = i;
            }
        }
        return (best < 0) ? fallback : (byte)best;
    }

    /// <summary>Passes writes through and reports how far along an expected size they are.</summary>
    private sealed class CountingStream : Stream
    {
        private readonly Stream inner;

        private readonly long expected;

        private readonly Action<float> progress;

        private readonly float from, to;

        private long written;

        private long nextReport;

        public CountingStream(Stream inner, long expected, Action<float> progress, float from, float to)
        {
            this.inner = inner;
            this.expected = Math.Max(1, expected);
            this.progress = progress;
            this.from = from;
            this.to = to;
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => written;

        public override long Position
        {
            get => written;
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            Count(count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer);
            Count(buffer.Length);
        }

        private void Count(int count)
        {
            written += count;
            if (progress != null && written >= nextReport)
            {
                nextReport = written + (1 << 20);
                progress(from + (to - from) * Math.Min(0.99f, (float)written / expected));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>Greedy boxes of one material slot each; voxel index (x * 16 + y) * 16 + z, -1 = empty.</summary>
    internal static List<uint> Cuboids(int[] slot)
    {
        return Cuboids(slot, new bool[4096]);
    }

    /// <param name="done">4096 flags to work in (cleared here), so a caller in a loop need not allocate them.</param>
    internal static List<uint> Cuboids(int[] slot, bool[] done)
    {
        List<uint> list = new List<uint>();
        Array.Clear(done);
        for (int x = 0; x < 16; x++)
        {
            for (int y = 0; y < 16; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    int i = (x * 16 + y) * 16 + z;
                    if (slot[i] < 0 || done[i])
                    {
                        continue;
                    }
                    int m = slot[i];
                    int z2 = z + 1;
                    while (z2 < 16 && Free(slot, done, x, y, z2, m))
                    {
                        z2++;
                    }
                    int y2 = y + 1;
                    while (y2 < 16 && RowFree(slot, done, x, y2, z, z2, m))
                    {
                        y2++;
                    }
                    int x2 = x + 1;
                    while (x2 < 16 && SlabFree(slot, done, x2, y, y2, z, z2, m))
                    {
                        x2++;
                    }
                    for (int a = x; a < x2; a++)
                    {
                        for (int b = y; b < y2; b++)
                        {
                            for (int c = z; c < z2; c++)
                            {
                                done[(a * 16 + b) * 16 + c] = true;
                            }
                        }
                    }
                    list.Add(BlockEntityMicroBlock.ToUint(x, y, z, x2, y2, z2, m));
                }
            }
        }
        return list;
    }

    private static bool Free(int[] slot, bool[] done, int x, int y, int z, int m)
    {
        int i = (x * 16 + y) * 16 + z;
        return slot[i] == m && !done[i];
    }

    private static bool RowFree(int[] slot, bool[] done, int x, int y, int z0, int z1, int m)
    {
        for (int z = z0; z < z1; z++)
        {
            if (!Free(slot, done, x, y, z, m))
            {
                return false;
            }
        }
        return true;
    }

    private static bool SlabFree(int[] slot, bool[] done, int x, int y0, int y1, int z0, int z1, int m)
    {
        for (int y = y0; y < y1; y++)
        {
            if (!RowFree(slot, done, x, y, z0, z1, m))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The same side flags the game computes for a chisel block (neighbour face culling, AO).</summary>
    private static void SideFlags(int[] slotGrid, out int solid, out int almost, out int emitAo)
    {
        int[] empty = new int[6];
        int[] emptyCenter = new int[6];
        for (int i = 0; i < 16; i++)
        {
            for (int j = 0; j < 16; j++)
            {
                for (int k = 0; k < 16; k++)
                {
                    if (slotGrid[(i * 16 + j) * 16 + k] >= 0)
                    {
                        continue;
                    }
                    bool cIJ = Math.Abs(j - 8) < 5 && Math.Abs(i - 8) < 5;
                    bool cJK = Math.Abs(j - 8) < 5 && Math.Abs(k - 8) < 5;
                    bool cKI = Math.Abs(k - 8) < 5 && Math.Abs(i - 8) < 5;
                    if (k == 0)
                    {
                        empty[BlockFacing.NORTH.Index]++;
                        if (cIJ) emptyCenter[BlockFacing.NORTH.Index]++;
                    }
                    if (i == 15)
                    {
                        empty[BlockFacing.EAST.Index]++;
                        if (cJK) emptyCenter[BlockFacing.EAST.Index]++;
                    }
                    if (k == 15)
                    {
                        empty[BlockFacing.SOUTH.Index]++;
                        if (cIJ) emptyCenter[BlockFacing.SOUTH.Index]++;
                    }
                    if (i == 0)
                    {
                        empty[BlockFacing.WEST.Index]++;
                        if (cJK) emptyCenter[BlockFacing.WEST.Index]++;
                    }
                    if (j == 15)
                    {
                        empty[BlockFacing.UP.Index]++;
                        if (cKI) emptyCenter[BlockFacing.UP.Index]++;
                    }
                    if (j == 0)
                    {
                        empty[BlockFacing.DOWN.Index]++;
                        if (cKI) emptyCenter[BlockFacing.DOWN.Index]++;
                    }
                }
            }
        }
        solid = 0;
        almost = 0;
        bool absorbs = false;
        for (int l = 0; l < 6; l++)
        {
            if (emptyCenter[l] < 5)
            {
                solid |= 1 << l;
            }
            if (empty[l] <= 32)
            {
                almost |= 1 << l;
            }
            absorbs |= empty[l] < 64;
        }
        emitAo = absorbs ? almost : 0;
    }

    // ------------------------------------------------------------------ helpers

    public static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "model";
        }
        StringBuilder sb = new StringBuilder();
        char[] invalid = Path.GetInvalidFileNameChars();
        foreach (char c in name.Trim())
        {
            sb.Append((Array.IndexOf(invalid, c) >= 0) ? '_' : c);
        }
        string s = sb.ToString().Trim(' ', '.');
        return string.IsNullOrEmpty(s) ? "model" : s;
    }

    /// <summary>Name (without extension) that does not exist yet in <paramref name="dir"/>.</summary>
    public static string UniqueName(string dir, string baseName, string ext)
    {
        // A model from a subfolder of models ("Фонтаны\fountain") is written by its own name.
        baseName = Path.GetFileName(baseName ?? "");
        string name = baseName;
        int n = 2;
        while (File.Exists(Path.Combine(dir, name + ext)))
        {
            name = baseName + "-" + n++;
        }
        return name;
    }
}
