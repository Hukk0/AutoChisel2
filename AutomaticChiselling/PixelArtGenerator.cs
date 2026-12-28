using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;
using Vintagestory.API.Client;
using static AutomaticChiselling.PixelArtCore;

namespace AutomaticChiselling;

/// <summary>
/// Image → flat chisel picture, exactly as Chisel Wizard makes it (low pixel density): same block palette,
/// same block colours, same shrinking, same transparency cut, same best-fit and the same centring in
/// whole blocks. Thickness / backing / alignment are extras (their defaults give Chisel Wizard's result).
/// The picked blocks are saved with the model. Maths: <see cref="PixelArtCore"/>, palette: <see cref="WizzPalette"/>.
/// </summary>
public class PixelArtGenerator : IShapeGenerator
{
	/// <summary>Dropdown value: no block palette, the picture keeps its own colours.</summary>
	private const string ImageColoursKey = "@image";

	/// <summary>Dropdown values: dots of black, white, red, green and blue / of black and white (<see cref="Dither"/>).</summary>
	private const string RgbDotsKey = "@rgb";

	private const string GreyDotsKey = "@bw";

	/// <summary>The blocks of the dots, black and white first, and their colours (without the game: a model of these colours).</summary>
	private static readonly string[] DotBlocks = new string[5] { "creativeblock-64", "creativeblock-79", "creativeblock-32", "creativeblock-41", "creativeblock-53" };

	private static readonly Rgb[] DotColours = new Rgb[5] { new Rgb(0, 0, 0), new Rgb(214, 217, 217), new Rgb(178, 38, 38), new Rgb(80, 181, 38), new Rgb(35, 47, 181) };

	private const string PreferredPaletteKey = "bettersurv";

	/// <summary>Palette slots of a model: 1..254 (0 is empty, 255 is reserved).</summary>
	private const int MaxSlots = 254;

	private sealed class Prepared
	{
		public string[] Codes;

		/// <summary>Finds each colour's block, in the mode of the main settings.</summary>
		public BlockMatcher Matcher;

		/// <summary>Average of the texture a chiselled face shows: the model's palette colour.</summary>
		public byte[][] Shown;

		/// <summary>Per block: the 2×2 texture pixels of each voxel inside a block (WizzPalette.VoxelColours).</summary>
		public uint[][] Voxels;
	}

	private static readonly Dictionary<string, Prepared> prepared = new Dictionary<string, Prepared>();

	/// <summary>Forgets the prepared palettes: their matchers hold blocks of the world they were built in.</summary>
	public static void ClearPrepared()
	{
		lock (prepared)
		{
			prepared.Clear();
		}
	}

	public string Name => Lang.T("Pixel art image");

	public string Description => Lang.L("Drop a PNG / JPG / BMP / GIF / WebP into autochisel/images/ and pick it below. The picture is shrunk to the max size like Chisel Wizard does it, every voxel gets the closest block of the chosen palette (matched the way the main settings say; blocks are saved with the model) and the picture is centred in whole blocks. Transparent pixels become empty space. The two palettes of dots (dithering) draw the picture with only 5 or 2 blocks: from a distance the dots mix into all the other colours, the bigger the picture the better.", "Положите PNG / JPG / BMP / GIF / WebP в autochisel/images/ и выберите её ниже. Картинка уменьшается до макс. размера как в Chisel Wizard, каждому вокселю подбирается ближайший блок выбранной палитры (способ подбора — в главных настройках; блоки сохраняются вместе с моделью), картинка центрируется в целых блоках. Прозрачные пиксели становятся пустотой. Две палитры «точками» (дизеринг) рисуют картинку всего 5 или 2 блоками: издалека точки смешиваются во все остальные цвета, и чем больше картинка, тем лучше.");

	public string AssetFolderName => "images";

	public GeneratorAction Action => GeneratorAction.Save;

	public bool SupportsColorPicker => false;

	private static string[] AlignDisplay => new string[3]
	{
		Lang.T("Front"),
		Lang.T("Center"),
		Lang.T("Back")
	};

	public ShapeParameter[] Parameters
	{
		get
		{
			string[] source = GeneratorAssets.ListFiles("images");
			string[] supported = new string[6] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };
			string[] files = (from n in source.Where((string p) => supported.Contains(Path.GetExtension(p).ToLowerInvariant())).Select(Path.GetFileName)
				orderby n
				select n).ToArray();
			string[] fileValues = (files.Length == 0) ? new string[1] { Lang.T("(no images — drop one into autochisel/images/)") } : files;
			List<string> palKeys = new List<string>();
			List<string> palNames = new List<string>();
			foreach (MaterialPaletteData p in MaterialPalettes.Visible())
			{
				palKeys.Add(p.key);
				palNames.Add(MaterialPalettes.DisplayName(p));
			}
			palKeys.Add(RgbDotsKey);
			palNames.Add(Lang.L("RGB dots (dithering)", "RGB точками (дизеринг)"));
			palKeys.Add(GreyDotsKey);
			palNames.Add(Lang.L("Black & white dots (dithering)", "Ч/Б точками (дизеринг)"));
			palKeys.Add(ImageColoursKey);
			palNames.Add(Lang.L("Image colours (no blocks)", "Цвета картинки (без блоков)"));
			string palDefault = palKeys.Contains(PreferredPaletteKey) ? PreferredPaletteKey : (MaterialPalettes.Current()?.key ?? palKeys[0]);
			if (!palKeys.Contains(palDefault))
			{
				palDefault = palKeys[0];
			}
			return new ShapeParameter[7]
			{
				new ShapeParameter
				{
					Id = "file",
					Label = Lang.T("Image"),
					Type = ParameterType.Dropdown,
					Default = fileValues[0],
					DropdownValues = fileValues
				},
				new ShapeParameter
				{
					Id = "block_palette",
					Label = Lang.L("Block palette", "Палитра блоков"),
					Type = ParameterType.Dropdown,
					Default = palDefault,
					DropdownValues = palKeys.ToArray(),
					DropdownLabels = palNames.ToArray()
				},
				new ShapeParameter
				{
					Id = "palette_colors",
					Label = Lang.T("Palette colors"),
					Default = MaxSlots,
					Min = 2,
					Max = MaxSlots
				},
				new ShapeParameter
				{
					Id = "max_size",
					Label = Lang.T("Max size"),
					Default = 64,
					Min = 1,
					Max = 16384
				},
				new ShapeParameter
				{
					Id = "image_depth",
					Label = Lang.T("Thickness"),
					Default = 1,
					Min = 1,
					Max = 16
				},
				new ShapeParameter
				{
					Id = "backing",
					Label = Lang.T("Backing"),
					Default = 0,
					Min = 0,
					Max = 15
				},
				new ShapeParameter
				{
					Id = "alignment",
					Label = Lang.T("Alignment"),
					Type = ParameterType.Dropdown,
					Default = AlignDisplay[0],
					DropdownValues = AlignDisplay
				}
			};
		}
	}

	/// <summary>Builds the palette the way Chisel Wizard does (block search, game assets: main thread only).</summary>
	public void PrepareOnMainThread(ICoreClientAPI capi, Dictionary<string, object> p)
	{
		string key = p.GetString("block_palette", PreferredPaletteKey);
		if (capi == null || key == ImageColoursKey)
		{
			return;
		}
		BlockMatcher matcher;
		if (IsDots(key))
		{
			matcher = BlockMatcher.Create(capi, FindDotBlocks(capi, key == GreyDotsKey));
		}
		else
		{
			MaterialPaletteData palette = MaterialPalettes.Find(key);
			if (palette == null)
			{
				return;
			}
			// The same blocks and match as the other tools ("All blocks" keeps its curated order preference).
			matcher = BlockMatcher.Create(capi, MaterialPalettes.Blocks(capi, palette), palette.key == MaterialPalettes.AllBlocksKey);
		}
		int n = matcher.Count;
		Prepared result = new Prepared
		{
			Codes = new string[n],
			Matcher = matcher,
			Shown = new byte[n][],
			Voxels = new uint[n][]
		};
		for (int i = 0; i < n; i++)
		{
			Vintagestory.API.Common.Block b = matcher.Blocks[i];
			result.Codes[i] = b.Code.ToString();
			result.Voxels[i] = WizzPalette.VoxelColours(capi, b);
			PixelArtCore.Rgb m = WizzPalette.AvgBlockColour(capi, b);
			result.Shown[i] = MaterialColors.Get(capi, b) ?? new byte[4] { (byte)m.R, (byte)m.G, (byte)m.B, 255 };
		}
		lock (prepared)
		{
			prepared[key] = result;
		}
	}

	private static bool IsDots(string key)
	{
		return key == RgbDotsKey || key == GreyDotsKey;
	}

	/// <summary>
	/// The blocks of the dots, black and white first. Where creative blocks may not be used, the closest of the
	/// survival blocks (black and white: those of the "Black & White (Survival)" palette).
	/// </summary>
	private static List<Vintagestory.API.Common.Block> FindDotBlocks(ICoreClientAPI capi, bool grey)
	{
		List<Vintagestory.API.Common.Block> found = new List<Vintagestory.API.Common.Block>();
		bool creative = MaterialPalettes.CreativeBlocksAllowed(capi);
		BlockMatcher others = null;
		for (int i = 0; i < (grey ? 2 : DotBlocks.Length); i++)
		{
			string code = creative ? DotBlocks[i] : ((i == 0) ? "rock-basalt" : ((i == 1) ? "sand-chalk" : null));
			Vintagestory.API.Common.Block block = (code == null) ? null : capi.World.GetBlock(new Vintagestory.API.Common.AssetLocation("game", code));
			if (block == null || block.Id == 0)
			{
				others ??= BlockMatcher.Create(capi, MaterialPalettes.Blocks(capi, new MaterialPaletteData { key = MaterialPalettes.AllBlocksKey }));
				int best = others.Best(DotColours[i].R, DotColours[i].G, DotColours[i].B);
				block = (best < 0) ? null : others.Blocks[best];
			}
			if (block != null && !found.Contains(block))
			{
				found.Add(block);
			}
		}
		return found;
	}

	/// <summary>
	/// Bytes a picture of this many voxels (one layer) takes at its worst moment, with the preview and the saving after
	/// it (measured at 4096…16384): the picture itself grows with its area, the preview only up to a point.
	/// </summary>
	private static double MemoryNeeded(double area)
	{
		return area * 42.0 + Math.Min(area, 67e6) * 20.0;
	}

	public GeneratedShape Generate(Dictionary<string, object> p)
	{
		string fileName = p.GetString("file");
		int maxSize = Math.Max(1, Math.Min(16384, p.GetInt("max_size", 64)));
		string paletteKey = p.GetString("block_palette", PreferredPaletteKey);
		int depth = Math.Max(1, Math.Min(16, p.GetInt("image_depth", 1)));
		int backing = Math.Max(0, Math.Min(15, p.GetInt("backing")));
		string[] alignDisplay = AlignDisplay;
		int align = Math.Max(0, Array.IndexOf(alignDisplay, p.GetString("alignment", alignDisplay[0])));
		if (depth + backing > 16)
		{
			backing = Math.Max(0, 16 - depth);
		}
		string path = Path.Combine(GeneratorAssets.FolderPath("images"), fileName ?? "");
		if (string.IsNullOrEmpty(fileName) || !File.Exists(path))
		{
			return GeneratedShape.Empty(1, 1, 1);
		}
		int padW, padH;
		bool[] solid;
		Rgb[] colour;
		try
		{
			ModelMemoryWatch.Check();
			using SKBitmap bmp = SKBitmap.Decode(path);
			if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0)
			{
				return GeneratedShape.Empty(1, 1, 1);
			}
			WizzSize(bmp.Width, bmp.Height, maxSize, out int w, out int h);
			MemoryBudget.NoteNeed(MemoryNeeded((double)w * h));
			WizzShrink(bmp, w, h, out padW, out padH, out solid, out colour);
		}
		catch (OperationCanceledException) { throw; }
		catch
		{
			return GeneratedShape.Empty(1, 1, 1);
		}
		Prepared pal = null;
		if (paletteKey != ImageColoursKey)
		{
			lock (prepared)
			{
				prepared.TryGetValue(paletteKey, out pal);
			}
			if (pal != null && pal.Matcher.Count < (IsDots(paletteKey) ? 2 : 1))
			{
				pal = null;
			}
		}
		// "Palette colors": how many different blocks / colours the picture keeps (254 = all, a model's maximum).
		int maxColors = Math.Clamp(p.GetInt("palette_colors", MaxSlots), 2, MaxSlots);
		int limit = Math.Min(maxColors, (backing > 0) ? (MaxSlots - 1) : MaxSlots);
		int[] pick = new int[solid.Length];
		Rgb[] targets;
		if (IsDots(paletteKey))
		{
			// (a handful of blocks: "Palette colors" has nothing to cut here)
			limit = maxColors = MaxSlots;
			bool grey = paletteKey == GreyDotsKey;
			targets = (pal != null) ? pal.Shown.Select(s => new Rgb(s[0], s[1], s[2])).ToArray() : DotColours.Take(grey ? 2 : DotColours.Length).ToArray();
			Dither(solid, colour, padW, padH, targets, grey, pick);
		}
		else if (pal != null)
		{
			// Each voxel takes the best-fitting block; one cache entry per distinct colour.
			targets = pal.Shown.Select(s => new Rgb(s[0], s[1], s[2])).ToArray();
			Dictionary<int, int> cache = new Dictionary<int, int>();
			for (int i = 0; i < solid.Length; i++)
			{
				if ((i & 4095) == 0) ModelMemoryWatch.Check();
				if (!solid[i])
				{
					pick[i] = -1;
					continue;
				}
				int k = (colour[i].R << 16) | (colour[i].G << 8) | colour[i].B;
				if (!cache.TryGetValue(k, out int t))
				{
					t = pal.Matcher.Best(colour[i].R, colour[i].G, colour[i].B);
					cache[k] = t;
				}
				pick[i] = t;
			}
		}
		else
		{
			// No palette: the picture's own colours (Chisel Wizard keeps every colour; a model holds 254).
			CountColours(solid, colour, out int[] colours, out int[] amounts);
			targets = MedianCut(colours, amounts, (backing > 0) ? Math.Min(limit, maxColors - 1) : limit).ToArray();
			// Looked up once for every colour, not for every voxel.
			Dictionary<int, int> cache = new Dictionary<int, int>(colours.Length);
			foreach (int c in colours)
			{
				if ((cache.Count & 4095) == 0) ModelMemoryWatch.Check();
				cache[c] = WizzBestFit(targets, new Rgb(c >> 16, (c >> 8) & 0xFF, c & 0xFF));
			}
			for (int i = 0; i < solid.Length; i++)
			{
				if ((i & 4095) == 0) ModelMemoryWatch.Check();
				pick[i] = solid[i] ? cache[ColourKey(colour[i])] : -1;
			}
		}
		if (!pick.Any(t => t >= 0))
		{
			return GeneratedShape.Empty(1, 1, 1);
		}
		int backingTarget = (backing <= 0) ? -1 : IsDots(paletteKey) ? 0 : ((pal != null) ? pal.Matcher.Best(90, 90, 90) : WizzBestFit(targets, new Rgb(90, 90, 90)));
		int[] counts = new int[targets.Length];
		for (int i = 0; i < pick.Length; i++)
		{
			if ((i & 65535) == 0) ModelMemoryWatch.Check();
			int t = pick[i];
			if (t >= 0)
			{
				counts[t]++;
			}
		}
		List<int> used = Enumerable.Range(0, targets.Length).Where(t => counts[t] > 0).OrderByDescending(t => counts[t]).ToList();
		// The backing block counts toward the colour limit.
		int pictureLimit = (backingTarget >= 0 && !used.Take(limit).Contains(backingTarget) && limit >= maxColors) ? (limit - 1) : limit;
		if (used.Count > pictureLimit)
		{
			// Too many blocks: the most used ones stay, the other voxels pick again among them by their own colour.
			bool[] keep = new bool[targets.Length];
			foreach (int t in used.Take(pictureLimit))
			{
				keep[t] = true;
			}
			Dictionary<int, int> again = new Dictionary<int, int>();
			for (int i = 0; i < pick.Length; i++)
			{
				if ((i & 4095) == 0) ModelMemoryWatch.Check();
				if (pick[i] < 0 || keep[pick[i]])
				{
					continue;
				}
				int k = (colour[i].R << 16) | (colour[i].G << 8) | colour[i].B;
				if (!again.TryGetValue(k, out int t))
				{
					t = (pal != null) ? pal.Matcher.Best(colour[i].R, colour[i].G, colour[i].B, keep) : Nearest(targets, keep, colour[i].R, colour[i].G, colour[i].B);
					again[k] = t;
				}
				pick[i] = t;
			}
			used = used.Take(pictureLimit).ToList();
		}
		if (backingTarget >= 0 && !used.Contains(backingTarget))
		{
			used.Add(backingTarget);
		}
		byte[] slotOf = new byte[targets.Length];
		GeneratedShape shape = GeneratedShape.Sparse();
		shape.Palette = new byte[256][];
		// Saved on the block grid, so the margins Chisel Wizard centres the picture with are kept.
		shape.BlockAligned = true;
		if (pal != null)
		{
			shape.Materials = new Dictionary<byte, string>();
		}
		for (int k = 0; k < used.Count; k++)
		{
			byte slot = (byte)(k + 1);
			int t = used[k];
			slotOf[t] = slot;
			if (pal != null)
			{
				byte[] s = pal.Shown[t];
				shape.Palette[slot] = new byte[4] { s[0], s[1], s[2], 255 };
				shape.Materials[slot] = pal.Codes[t];
			}
			else
			{
				shape.Palette[slot] = new byte[4] { (byte)targets[t].R, (byte)targets[t].G, (byte)targets[t].B, 255 };
			}
		}
		byte backingSlot = (backingTarget >= 0) ? slotOf[backingTarget] : (byte)0;
		int total = depth + backing;
		int z0 = Math.Max(0, align switch
		{
			1 => (16 - total) / 2,
			2 => 16 - total,
			_ => 0
		});
		int zBack = z0 + depth;
		for (int j = 0; j < padH; j++)
		{
			ModelMemoryWatch.Check();
			for (int i = 0; i < padW; i++)
			{
				int t = pick[j * padW + i];
				if (t < 0)
				{
					continue;
				}
				// Chisel Wizard: image row j (top = 0) → voxel y = 15 - j inside its block row.
				int vy = padH - 1 - j;
				shape.FillBox(i, vy, z0, i + 1, vy + 1, z0 + depth, slotOf[t]);
				if (backingSlot > 0)
				{
					shape.FillBox(i, vy, zBack, i + 1, vy + 1, zBack + backing, backingSlot);
				}
			}
		}
		return shape;
	}

	/// <summary>
	/// ChiselWiz ImageDesign.RedrawPreviewBitmap: 2×2 pixels per voxel, taken from the picked block's texture
	/// at the voxel's place inside its block; empty voxels stay transparent.
	/// </summary>
	private static uint[] DrawPreview(int[] pick, int padW, int padH, Prepared pal, Rgb[] targets)
	{
		int w = padW * 2;
		uint[] img = new uint[w * padH * 2];
		for (int i = 0; i < padW; i++)
		{
			ModelMemoryWatch.Check();
			for (int j = 0; j < padH; j++)
			{
				int t = pick[j * padW + i];
				if (t < 0)
				{
					continue;
				}
				uint c0, c1, c2, c3;
				uint[] vox = pal?.Voxels[t];
				if (vox != null)
				{
					int o = ((i % 16) * 16 + (j % 16)) * 4;
					c0 = vox[o];
					c1 = vox[o + 1];
					c2 = vox[o + 2];
					c3 = vox[o + 3];
				}
				else if (pal == null)
				{
					c0 = c1 = c2 = c3 = 0xFF000000u | ((uint)targets[t].R << 16) | ((uint)targets[t].G << 8) | (uint)targets[t].B;
				}
				else
				{
					continue;
				}
				int y = j * 2;
				img[y * w + i * 2] = c0;
				img[y * w + i * 2 + 1] = c1;
				img[(y + 1) * w + i * 2] = c2;
				img[(y + 1) * w + i * 2 + 1] = c3;
			}
		}
		return img;
	}
}
