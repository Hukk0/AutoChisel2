using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

public static class BlockColorPicker
{
    private static readonly string[][] CuratedIncludeTiers = new string[5][]
    {
        new string[1] { "creativeblock-*" },
        new string[1] { "snowblock" },
        new string[3] { "rawclay-*-none", "daub-*-normal", "rammed-light-*" },
        new string[1] { "rock-*" },
        new string[5] { "sand-*", "soil-*-none", "packeddirt", "gravel-*", "strawbedding" }
    };

    private static readonly string[] CuratedExcludes = new string[50]
    {
        "cobblestone-*", "planks-*", "log-*", "debarkedlog-*", "plaster-*", "daub-*-cracked", "daub-*-wattle", "rockpolished-*", "lichenrockpolished-*", "mossyrockpolished-*",
        "polishedrockold-*", "polishedrockslab-*", "*brick*", "ore-*", "*-ore-*", "loose-*", "coalpile-*", "glass-*", "glassslab-*", "windowsglass-*",
        "sign-*", "signpost-*", "display-*", "labeledchest-*", "chest-*", "molds-*", "torch-*", "lantern-*", "lamp-*", "flower-*",
        "mushroom-*", "tallgrass-*", "vines-*", "tallplant-*", "smallflower-*", "berrybush-*", "sapling-*", "carpet-*", "pottedplant-*", "rock-tuff",
        "rock-scoria", "crackedrock-*", "muddygravel", "sludgygravel", "dirtygravel-*", "cobblestone-coral", "sand-*-*", "gravel-*-*-*", "planks-rotten*", "planks-aged*"
    };

    public static byte[] SampleBlockColor(ICoreClientAPI capi, Block block, BlockPos pos)
    {
        if (capi == null || block == null)
        {
            return null;
        }
        try
        {
            int num = block.GetColor(capi, pos);
            if (num == -1)
            {
                try
                {
                    num = block.GetColorWithoutTint(capi, pos);
                }
                catch
                {
                    num = -1;
                }
                if (num == -1)
                {
                    string text = block.Code?.Path ?? "";
                    if (text == "snowblock")
                    {
                        return new byte[4] { 255, 255, 255, 255 };
                    }
                    return null;
                }
            }
            byte b = (byte)(num & 0xFF);
            byte b2 = (byte)((num >> 8) & 0xFF);
            byte b3 = (byte)((num >> 16) & 0xFF);
            byte b4 = (byte)((num >> 24) & 0xFF);
            if (b4 == 0)
            {
                b4 = byte.MaxValue;
            }
            return new byte[4] { b, b2, b3, b4 };
        }
        catch
        {
            return null;
        }
    }

    public static BlockPos PlayerSamplePos(ICoreClientAPI capi)
    {
        EntityPos entityPos = capi?.World?.Player?.Entity?.Pos;
        if (entityPos == null)
        {
            return new BlockPos(0, 0, 0, 0);
        }
        return new BlockPos((int)entityPos.X, (int)entityPos.Y, (int)entityPos.Z, 0);
    }

    // "Немодифицированная" геометрия целого блока в системе чизел-блоков: один кубоид на весь
    // воксель (x1=y1=z1=0, x2=y2=z2=16, индекс материала 0) — значение 16773120 в "cuboids".
    internal const uint FullUnmodifiedCuboid = 16773120u;

    // Коды всех материалов, из которых состоит уже зачизеленный ПРЕДМЕТ (itemstack), а не
    // Block.Code самого чизел-блока — тот одинаковый у всех вариантов (напр. "game:chiseledblock"),
    // поэтому по нему нельзя ни отобразить, ни сопоставить материал.
    public static string[] GetAllMaterialCodesFromItemStack(ICoreClientAPI capi, ItemStack stack)
    {
        if (stack?.Attributes == null)
        {
            return null;
        }
        try
        {
            if (stack.Attributes["materials"] is StringArrayAttribute strMats && strMats.value != null && strMats.value.Length > 0)
            {
                return strMats.value;
            }
            if (stack.Attributes["materials"] is IntArrayAttribute intMats && intMats.value != null && intMats.value.Length > 0)
            {
                string[] result = new string[intMats.value.Length];
                for (int i = 0; i < intMats.value.Length; i++)
                {
                    result[i] = capi.World.GetBlock(intMats.value[i])?.Code?.ToString();
                }
                return result;
            }
            if (stack.Attributes["materialCodes"] is StringArrayAttribute matCodes && matCodes.value != null && matCodes.value.Length > 0)
            {
                return matCodes.value;
            }
        }
        catch
        {
        }
        return null;
    }

    public static uint[] GetVoxelCuboidsFromItemStack(ItemStack stack)
    {
        if (!(stack?.Attributes is TreeAttribute tree))
        {
            return null;
        }
        try
        {
            return BlockEntityMicroBlock.GetVoxelCuboids(tree);
        }
        catch
        {
            return null;
        }
    }

    // Чизел-предмет считается "эквивалентом целого блока материала" только если у него ровно
    // один материал и геометрия полностью целая (не отрезано, не вырезано ничего).
    // Многоматериальные/недостроенные чизел-предметы не подменяются — они не представляют
    // ни один материал однозначно, поэтому не должны попадать в список материалов.
    public static bool TryGetHomogeneousChiselMaterial(ICoreClientAPI capi, Block block, ItemStack stack, out AssetLocation materialCode)
    {
        materialCode = null;
        if (block?.Code == null || !block.Code.Path.Contains("chiseled") || stack == null)
        {
            return false;
        }
        string[] allMats = GetAllMaterialCodesFromItemStack(capi, stack);
        uint[] cuboids = GetVoxelCuboidsFromItemStack(stack);
        if (allMats != null && allMats.Length == 1 && !string.IsNullOrEmpty(allMats[0])
            && cuboids != null && cuboids.Length == 1 && cuboids[0] == FullUnmodifiedCuboid)
        {
            materialCode = new AssetLocation(allMats[0]);
            return true;
        }
        return false;
    }

    /// <summary>
    /// A chisel item's materials as the chisel adds them to a block (ItemChisel.SetToolMode): block ids in the
    /// item's own order, only those with quota left. False when the item has no such data (the game would fail on it).
    /// </summary>
    public static bool TryGetChiselStackMaterials(ItemStack stack, out List<int> ids)
    {
        ids = null;
        if (!(stack?.Block is BlockChisel) || stack.Attributes == null)
        {
            return false;
        }
        int[] mats = (stack.Attributes["materials"] as IntArrayAttribute)?.value;
        int[] avail = (stack.Attributes["availMaterialQuantities"] as IntArrayAttribute)?.value;
        if (mats == null || avail == null || avail.Length < mats.Length)
        {
            return false;
        }
        ids = new List<int>(mats.Length);
        for (int i = 0; i < mats.Length; i++)
        {
            if (mats[i] != 0 && avail[i] > 0)
            {
                ids.Add(mats[i]);
            }
        }
        return ids.Count > 0;
    }

    public static bool IsBlockChisellable(ICoreClientAPI capi, Block block, bool allowLight = false)
    {
        if (block == null || capi == null)
        {
            return false;
        }
        try
        {
            try
            {
                if (!allowLight && block.LightHsv[2] > 0)
                {
                    return false;
                }
            }
            catch
            {
            }
            string text = block.Code?.Path ?? "";
            if (text == "snowblock")
            {
                return true;
            }
            BlockPos pos = new BlockPos(0, 0, 0, 0);
            // With the player the game knows creative mode, where the chisel takes every cube material; without
            // it a "stonewood" server rule would reject sand, soil, glass, plaster… the player can chisel.
            return ItemChisel.IsValidChiselingMaterial(capi, pos, block, capi.World?.Player);
        }
        catch
        {
            return false;
        }
    }

    public static List<Block> InventoryBlocks(ICoreClientAPI capi)
    {
        List<Block> result = new List<Block>();
        HashSet<int> seen = new HashSet<int>();
        IPlayerInventoryManager playerInventoryManager = capi?.World?.Player?.InventoryManager;
        if (playerInventoryManager == null)
        {
            return result;
        }
        IInventory ownInventory = playerInventoryManager.GetOwnInventory("hotbar");
        if (ownInventory != null)
        {
            foreach (ItemSlot item in ownInventory)
            {
                Consider(item?.Itemstack);
            }
        }
        IInventory ownInventory2 = playerInventoryManager.GetOwnInventory("backpack");
        if (ownInventory2 != null)
        {
            foreach (ItemSlot item2 in ownInventory2)
            {
                Consider(item2?.Itemstack);
            }
        }
        return result;
        void Consider(ItemStack stack)
        {
            if (stack != null && stack.Class == EnumItemClass.Block)
            {
                Block block = stack.Block;
                if (block != null && !(block.Code == null) && block.BlockId != 0)
                {
                    try
                    {
                        if (block.IsLiquid())
                        {
                            return;
                        }
                    }
                    catch
                    {
                        return;
                    }
                    if (block.Code.Path.Contains("chiseled"))
                    {
                        // У всех чизел-предметов одинаковый Block.Code — реальный материал (и то,
                        // можно ли вообще считать предмет "целым блоком материала") лежит в attributes.
                        // Не-однородные/подрезанные экземпляры пропускаем: они не материал.
                        if (!TryGetHomogeneousChiselMaterial(capi, block, stack, out AssetLocation matLoc))
                        {
                            return;
                        }
                        Block matBlock = capi.World.GetBlock(matLoc);
                        if (matBlock == null || matBlock.Code == null || matBlock.BlockId == 0)
                        {
                            return;
                        }
                        if (IsBlockChisellable(capi, matBlock) && seen.Add(matBlock.BlockId))
                        {
                            result.Add(matBlock);
                        }
                        return;
                    }
                    if (IsBlockChisellable(capi, block) && seen.Add(block.BlockId))
                    {
                        result.Add(block);
                    }
                }
            }
        }
    }

    public static List<Block> AllGameBlocks(ICoreClientAPI capi)
    {
        List<Block> list = new List<Block>();
        if (capi?.World?.Blocks == null)
        {
            return list;
        }
        bool flag = MaterialPalettes.CreativeBlocksAllowed(capi);
        HashSet<int> hashSet = new HashSet<int>();
        string[][] curatedIncludeTiers = CuratedIncludeTiers;
        string[][] array = curatedIncludeTiers;
        string[][] array2 = array;
        foreach (string[] patterns in array2)
        {
            foreach (Block block in capi.World.Blocks)
            {
                if (block == null || block.BlockId == 0 || block.Code == null || hashSet.Contains(block.BlockId))
                {
                    continue;
                }
                try
                {
                    if (block.IsLiquid())
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }
                if (IsBlockChisellable(capi, block))
                {
                    string path = block.Code.Path;
                    if (!string.IsNullOrEmpty(path) && !path.Contains("air") && MatchesAny(path, patterns) && !MatchesAny(path, CuratedExcludes) && (flag || !path.StartsWith("creativeblock-", StringComparison.Ordinal)))
                    {
                        hashSet.Add(block.BlockId);
                        list.Add(block);
                    }
                }
            }
        }
        return list;
    }

    private static bool MatchesAny(string code, string[] patterns)
    {
        foreach (string pattern in patterns)
        {
            if (WildcardMatch(code, pattern))
            {
                return true;
            }
        }
        return false;
    }

    private static bool WildcardMatch(string text, string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }
        if (!pattern.Contains("*"))
        {
            return text == pattern;
        }
        string pattern2 = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        try
        {
            return Regex.IsMatch(text, pattern2);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Picks blocks of the palette chosen in the settings (Chisel Wizard style palettes).</summary>
    public static bool AutoPickFromPalette(ICoreClientAPI capi, MaterialMapping mapping, IList<byte> usedIndices, byte[][] palette, MaterialPaletteData materialPalette = null)
    {
        materialPalette ??= MaterialPalettes.Current();
        List<Block> pool = MaterialPalettes.Blocks(capi, materialPalette);
        if (pool.Count == 0)
        {
            return false;
        }
        // "All blocks" is in curated order (common materials first), so earlier blocks are preferred like before.
        AutoPick(capi, mapping, usedIndices, palette, pool, rankPenalty: materialPalette?.key == MaterialPalettes.AllBlocksKey);
        return true;
    }

    /// <summary>
    /// Every colour gets its own closest block of the pool, matched the way the settings say
    /// (AutoChisel or Chisel Wizard, see <see cref="BlockMatcher"/>).
    /// </summary>
    /// <param name="rankPenalty">Earlier blocks of the pool are preferred (curated tiers); off for palettes.</param>
    public static void AutoPick(ICoreClientAPI capi, MaterialMapping mapping, IList<byte> usedIndices, byte[][] palette, IList<Block> pool, bool rankPenalty = true)
    {
        if (capi == null || mapping == null || usedIndices == null || palette == null || pool == null || pool.Count == 0)
        {
            return;
        }
        BlockMatcher matcher = BlockMatcher.Create(capi, pool, rankPenalty);
        if (matcher.Count == 0)
        {
            return;
        }
        foreach (byte usedIndex in usedIndices)
        {
            if (usedIndex >= palette.Length || palette[usedIndex] == null)
            {
                continue;
            }
            byte[] c = palette[usedIndex];
            int t = matcher.Best(c[0], c[1], c[2]);
            if (t >= 0)
            {
                mapping.Assign(usedIndex, matcher.Blocks[t].Code.Clone());
            }
        }
    }

    private static (double L, double a, double b) RgbToLab(byte r, byte g, byte b)
    {
        double num = SrgbToLinear((double)(int)r / 255.0);
        double num2 = SrgbToLinear((double)(int)g / 255.0);
        double num3 = SrgbToLinear((double)(int)b / 255.0);
        double num4 = num * 0.4124564 + num2 * 0.3575761 + num3 * 0.1804375;
        double num5 = num * 0.2126729 + num2 * 0.7151522 + num3 * 0.072175;
        double num6 = num * 0.0193339 + num2 * 0.119192 + num3 * 0.9503041;
        double num7 = LabF(num4 / 0.95047);
        double num8 = LabF(num5 / 1.0);
        double num9 = LabF(num6 / 1.08883);
        double item = 116.0 * num8 - 16.0;
        double item2 = 500.0 * (num7 - num8);
        double item3 = 200.0 * (num8 - num9);
        return (L: item, a: item2, b: item3);
    }

    private static double SrgbToLinear(double v)
    {
        return (v <= 0.04045) ? (v / 12.92) : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    private static double LabF(double t)
    {
        return (t > 0.008856451679035631) ? Math.Pow(t, 1.0 / 3.0) : ((903.2962962962963 * t + 16.0) / 116.0);
    }

    public static byte[][] BuildPaletteOverride(ICoreClientAPI capi, MaterialMapping mapping, IList<byte> usedIndices)
    {
        byte[][] array = new byte[256][];
        if (capi == null || mapping == null || mapping.IsEmpty || usedIndices == null)
        {
            return array;
        }
        foreach (byte usedIndex in usedIndices)
        {
            if (mapping.TryGet(usedIndex, out var loc))
            {
                Block block = capi.World.GetBlock(loc);
                if (block != null)
                {
                    array[usedIndex] = MaterialColors.Get(capi, block);
                }
            }
        }
        return array;
    }

    /// <summary>The blocks behind <see cref="BuildPaletteOverride"/>'s colours, per palette index; null when there are none.</summary>
    public static Block[] BuildPaletteBlocks(ICoreClientAPI capi, IReadOnlyDictionary<byte, string> assignments)
    {
        if (capi == null || assignments == null || assignments.Count == 0)
        {
            return null;
        }
        Block[] array = new Block[256];
        foreach (KeyValuePair<byte, string> kv in assignments)
        {
            array[kv.Key] = capi.World.GetBlock(new AssetLocation(kv.Value));
        }
        return array;
    }

    /// <summary>CIE Lab of an RGB colour (public for the material tools).</summary>
    public static (double L, double a, double b) Lab(byte r, byte g, byte b)
    {
        return RgbToLab(r, g, b);
    }
}