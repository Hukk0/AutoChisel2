using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// Chisel Wizard's block palette, ported as is (ChiselWiz Palette / PaletteEntry): which blocks a palette
/// holds and the colour each block is matched by. Main thread only (block search, game assets).
/// </summary>
public static class WizzPalette
{
	private static readonly string[] ChiselTextureKeys = new string[7] { "north", "east", "south", "west", "up", "down", "brick" };

	private static readonly Dictionary<int, PixelArtCore.Rgb> colourCache = new Dictionary<int, PixelArtCore.Rgb>();

	/// <summary>Forgets the cached colours. Block ids differ between worlds, so call this on every world load.</summary>
	public static void ClearCache()
	{
		lock (colourCache)
		{
			colourCache.Clear();
		}
		lock (voxelCache)
		{
			voxelCache.Clear();
		}
	}

	/// <summary>
	/// The palette's blocks, Chisel Wizard's way. The built-in "All blocks" (not a Chisel Wizard palette)
	/// is the curated list of common chisel materials.
	/// </summary>
	public static List<Block> Blocks(ICoreClientAPI capi, MaterialPaletteData data)
	{
		if (data == null)
		{
			return new List<Block>();
		}
		if (data.key == MaterialPalettes.AllBlocksKey)
		{
			return BlockColorPicker.AllGameBlocks(capi);
		}
		HashSet<Block> set = new HashSet<Block>();
		// Chisel Wizard looks only at the palette's flag; AutoChisel also drops creative blocks in
		// survival unless the player allowed them in the settings.
		bool creativeOk = data.allowCreativeBlocks && MaterialPalettes.CreativeBlocksAllowed(capi);
		foreach (string text in data.include ?? Array.Empty<string>())
		{
			set.AddRange(from block in capi.World.SearchBlocks(text)
				where IsValidChiselingMaterial(capi, block) && (creativeOk || !IsCreativeBlock(block))
				select block);
		}
		foreach (string text2 in data.except ?? Array.Empty<string>())
		{
			set.ExceptWith(capi.World.SearchBlocks(text2));
		}
		return set.ToList();
	}

	/// <summary>
	/// The game's own rule (server's "microblockChiseling" setting, canChisel attribute, cube shape, decor,
	/// creative, water/lava). A chisel block itself is no palette material.
	/// </summary>
	public static bool IsValidChiselingMaterial(ICoreClientAPI api, Block block)
	{
		if (block == null || block is BlockChisel)
		{
			return false;
		}
		try
		{
			// No world position here: a material is checked, not a placed block (same as BlockColorPicker).
			return ItemChisel.IsValidChiselingMaterial(api, new BlockPos(0, 0, 0, 0), block, api.World?.Player);
		}
		catch
		{
			return false;
		}
	}

	/// <summary>ChiselWiz Palette.IsCreativeBlock.</summary>
	public static bool IsCreativeBlock(Block block)
	{
		if (block?.Code == null)
		{
			return false;
		}
		string text = block.Code.ToString();
		string text2 = block.Code.Path ?? "";
		return text2.StartsWith("creativeblock", StringComparison.OrdinalIgnoreCase) || text.StartsWith("creative:", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// ChiselWiz PaletteEntry: the first chisel face texture (with its blended overlays) shrunk to 1×1 by
	/// Skia's default sampling. Stays (0,0,0) when that texture cannot be read, like in Chisel Wizard.
	/// </summary>
	public static PixelArtCore.Rgb AvgBlockColour(ICoreClientAPI capi, Block block)
	{
		lock (colourCache)
		{
			if (colourCache.TryGetValue(block.Id, out PixelArtCore.Rgb hit))
			{
				return hit;
			}
		}
		PixelArtCore.Rgb result = default;
		try
		{
			result = ComputeAvg(capi, block);
		}
		catch
		{
		}
		lock (colourCache)
		{
			colourCache[block.Id] = result;
		}
		return result;
	}

	private static PixelArtCore.Rgb ComputeAvg(ICoreClientAPI capi, Block block)
	{
		List<CompositeTexture> list = ChiselTextures(block);
		if (list.Count == 0)
		{
			return default;
		}
		// Only the first texture decides the colour (Chisel Wizard sets AvgBlockColour at j == 0).
		CompositeTexture compositeTexture = list[0];
		using SKBitmap sKBitmap = GetBitmap(capi, compositeTexture.Base);
		if (sKBitmap == null)
		{
			return default;
		}
		ApplyOverlays(capi, sKBitmap, compositeTexture);
		using SKBitmap one = sKBitmap.Resize(new SKImageInfo(1, 1), SKSamplingOptions.Default);
		SKColor c = one.GetPixel(0, 0);
		return new PixelArtCore.Rgb(c.Red, c.Green, c.Blue);
	}

	/// <summary>
	/// ChiselWiz PaletteEntry.VoxelTextures as Chisel Wizard draws its preview: for the voxel at (x % 16, y % 16)
	/// of a block, the 2×2 texture pixels it shows, as 0xAARRGGBB at [((x * 16 + y) * 4) + k]
	/// (k: top-left, top-right, bottom-left, bottom-right). Null when the block has no readable texture.
	/// </summary>
	public static uint[] VoxelColours(ICoreClientAPI capi, Block block)
	{
		lock (voxelCache)
		{
			if (voxelCache.TryGetValue(block.Id, out uint[] hit))
			{
				return hit;
			}
		}
		uint[] result = null;
		try
		{
			result = ComputeVoxelColours(capi, block);
		}
		catch
		{
		}
		lock (voxelCache)
		{
			voxelCache[block.Id] = result;
		}
		return result;
	}

	/// <summary>Average of <see cref="VoxelColours"/>: the colour a chiselled face of the block shows. Null without textures.</summary>
	public static byte[] ShownColour(ICoreClientAPI capi, Block block)
	{
		uint[] v = VoxelColours(capi, block);
		if (v == null)
		{
			return null;
		}
		long r = 0, g = 0, b = 0;
		foreach (uint c in v)
		{
			r += (c >> 16) & 0xFF;
			g += (c >> 8) & 0xFF;
			b += c & 0xFF;
		}
		return new byte[4] { (byte)(r / v.Length), (byte)(g / v.Length), (byte)(b / v.Length), 255 };
	}

	private static readonly Dictionary<int, uint[]> voxelCache = new Dictionary<int, uint[]>();

	private static uint[] ComputeVoxelColours(ICoreClientAPI capi, Block block)
	{
		List<CompositeTexture> list = ChiselTextures(block);
		// LayeredVoxelTextureArray.Flatten keeps the first readable layer (the others only add a match penalty).
		foreach (CompositeTexture tex in list)
		{
			using SKBitmap bmp = GetBitmap(capi, tex.Base);
			if (bmp == null)
			{
				continue;
			}
			ApplyOverlays(capi, bmp, tex);
			if (tex.Rotation != 0)
			{
				using SKBitmap rotated = new SKBitmap(bmp.Height, bmp.Width);
				using (SKCanvas canvas = new SKCanvas(rotated))
				{
					canvas.RotateDegrees(-tex.Rotation, bmp.Width / 2, bmp.Height / 2);
					canvas.DrawBitmap(bmp, 0f, 0f);
				}
				return ArrayFromBitmap(rotated);
			}
			return ArrayFromBitmap(bmp);
		}
		return null;
	}

	/// <summary>ChiselWiz VoxelTexture.ArrayFromBitmap (alpha forced to 255).</summary>
	private static uint[] ArrayFromBitmap(SKBitmap bitmap)
	{
		uint[] a = new uint[16 * 16 * 4];
		for (int i = 0; i < 16; i++)
		{
			for (int j = 0; j < 16; j++)
			{
				int o = (i * 16 + j) * 4;
				a[o] = Argb(bitmap.GetPixel(i * 2, j * 2));
				a[o + 1] = Argb(bitmap.GetPixel(i * 2 + 1, j * 2));
				a[o + 2] = Argb(bitmap.GetPixel(i * 2, j * 2 + 1));
				a[o + 3] = Argb(bitmap.GetPixel(i * 2 + 1, j * 2 + 1));
			}
		}
		return a;
	}

	private static uint Argb(SKColor c)
	{
		return 0xFF000000u | ((uint)c.Red << 16) | ((uint)c.Green << 8) | c.Blue;
	}

	/// <summary>The chisel face textures in Chisel Wizard's order (PaletteEntry.InitVoxelTextures).</summary>
	private static List<CompositeTexture> ChiselTextures(Block block)
	{
		HashSet<CompositeTexture> hashSet = new HashSet<CompositeTexture>();
		foreach (string chiselTextureKey in ChiselTextureKeys)
		{
			string key = block.Textures.ContainsKey("inside-" + chiselTextureKey) ? ("inside-" + chiselTextureKey) : chiselTextureKey;
			if (!block.Textures.TryGetValue(key, out var value))
			{
				continue;
			}
			hashSet.Add(value);
			if (value.Alternates != null)
			{
				foreach (CompositeTexture item in value.Alternates)
				{
					hashSet.Add(item);
				}
			}
		}
		if (hashSet.Count == 0 && block.Textures.Count > 0)
		{
			hashSet.Add(block.Textures.Values.First());
		}
		return hashSet.ToList();
	}

	private static void ApplyOverlays(ICoreClientAPI capi, SKBitmap sKBitmap, CompositeTexture compositeTexture)
	{
		if (compositeTexture.BlendedOverlays == null || compositeTexture.BlendedOverlays.Length == 0)
		{
			return;
		}
		foreach (BlendedOverlayTexture blendedOverlayTexture in compositeTexture.BlendedOverlays)
		{
			using SKBitmap sKBitmap2 = GetBitmap(capi, blendedOverlayTexture.Base);
			for (int l = 0; l < sKBitmap.Width; l++)
			{
				for (int m = 0; m < sKBitmap.Height; m++)
				{
					SKColor pixel = sKBitmap.GetPixel(l, m);
					int colorBase = ColorUtil.ColorFromRgba(pixel.Red, pixel.Green, pixel.Blue, pixel.Alpha);
					SKColor pixel2 = sKBitmap2.GetPixel(l, m);
					int colorOver = ColorUtil.ColorFromRgba(pixel2.Red, pixel2.Green, pixel2.Blue, pixel2.Alpha);
					byte[] array5 = ColorUtil.ToRGBABytes(ColorUtil.ReverseColorBytes(ColorBlend.Blend(blendedOverlayTexture.BlendMode, colorBase, colorOver)));
					sKBitmap.SetPixel(l, m, new SKColor(array5[0], array5[1], array5[2], byte.MaxValue));
				}
			}
		}
	}

	/// <summary>ChiselWiz TextureLoader.GetBitmap.</summary>
	private static SKBitmap GetBitmap(ICoreClientAPI capi, AssetLocation loc)
	{
		if (loc == null)
		{
			return null;
		}
		IAsset asset = capi.Assets.TryGet(loc.CopyWithPathPrefixAndAppendixOnce("textures/", ".png"));
		if (asset == null)
		{
			return null;
		}
		return SKBitmap.Decode(asset.Data);
	}
}
