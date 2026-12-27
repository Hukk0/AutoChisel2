using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// The textures the game draws chiselled blocks with, for the preview: up to 256 materials copied on the graphics card
/// out of the game's block atlas into one texture array, and the tables that tell which layer a face shows.
/// The choice follows BlockEntityMicroBlock.VoxelMaterial.FromBlock: "inside-" textures below the block's own
/// surface, random variants and tiled textures by the block's position. Main thread only.
/// </summary>
internal sealed class BlockTextureSet : IDisposable
{
	/// <summary>Rows of the material table: 6 faces × (outer, inside), then one row about the whole material.</summary>
	public const int Rows = 13;

	/// <summary>Width of the list of layers; longer lists go on in the next row.</summary>
	public const int ListWidth = 1024;

	private const int MaxSize = 128;

	private const long MaxBytes = 96L << 20;

	/// <summary>One picture in the atlas, in pixels.</summary>
	private readonly record struct Piece(int Atlas, int X, int Y, int W, int H);

	/// <summary>What one face shows: the pieces to choose from and how (0 by x y z, 1 by x z, 2 + turn: tiles).</summary>
	private readonly record struct Choice(Piece[] Pieces, int How, int TilesWidth);

	/// <summary>Texture array, material table (256 × <see cref="Rows"/>, RGBA32UI) and list of layers (R16UI).</summary>
	public int Layers { get; private set; }

	public int Table { get; private set; }

	public int List { get; private set; }

	/// <summary>Materials that are glass or ice: those are drawn after everything else, see-through. Null when there are none.</summary>
	public bool[] Translucent { get; private set; }

	/// <summary>Meshes of the materials the chisel can't take (<see cref="PreviewWholeBlocks"/>). Null when there are none.</summary>
	public MeshData[] Whole { get; private set; }

	private readonly Dictionary<int, (int w, int h)> atlasSize = new Dictionary<int, (int, int)>();

	/// <summary>The textures of the blocks (index = palette index, null = none), or null when nothing can be shown.</summary>
	public static BlockTextureSet Create(ICoreClientAPI capi, Block[] blocks)
	{
		GL.GetInteger(GetPName.MaxArrayTextureLayers, out int maxLayers);
		maxLayers = Math.Min(maxLayers, 65535);
		// Hundreds of materials with many variants each may not fit: then fewer variants are shown.
		foreach (int variants in new[] { 64, 8, 1 })
		{
			BlockTextureSet set = new BlockTextureSet();
			try
			{
				if (set.Fill(capi, blocks, variants, maxLayers, last: variants == 1))
				{
					return set;
				}
			}
			catch
			{
				set.Dispose();
				throw;
			}
			set.Dispose();
		}
		return null;
	}

	private bool Fill(ICoreClientAPI capi, Block[] blocks, int maxVariants, int maxLayers, bool last)
	{
		uint[] table = new uint[256 * Rows * 4];
		List<ushort> list = new List<ushort>();
		Dictionary<Piece, ushort> layerOf = new Dictionary<Piece, ushort>();
		List<Piece> pieces = new List<Piece>();
		bool full = false;
		int Layer(Piece p)
		{
			if (layerOf.TryGetValue(p, out ushort l))
			{
				return l;
			}
			if (pieces.Count >= maxLayers)
			{
				full = true;
				return -1;
			}
			layerOf[p] = l = (ushort)pieces.Count;
			pieces.Add(p);
			return l;
		}
		Dictionary<Block, int> done = new Dictionary<Block, int>();
		for (int m = 0; m < Math.Min(256, blocks.Length); m++)
		{
			Block block = blocks[m];
			if (block == null || block.Id == 0)
			{
				continue;
			}
			if (done.TryGetValue(block, out int same))
			{
				for (int row = 0; row < Rows; row++)
				{
					Array.Copy(table, (row * 256 + same) * 4, table, (row * 256 + m) * 4, 4);
				}
				if (Translucent != null)
				{
					Translucent[m] = Translucent[same];
				}
				if (Whole != null)
				{
					Whole[m] = Whole[same];
				}
				continue;
			}
			Choice[] faces;
			MeshData mesh;
			Piece? soilSide = null, soilTop = null;
			try
			{
				faces = Faces(capi, block, maxVariants);
				mesh = PreviewWholeBlocks.MeshOf(capi, block);
				if (block.RenderPass == EnumChunkRenderPass.TopSoil && block.Textures.TryGetValue("specialSecondTexture", out CompositeTexture grass) && grass.Baked?.BakedName != null)
				{
					// As in chunktopsoil.fsh: the grass over the sides, and beside it in the atlas the one over the top.
					Piece g = Cut(capi.BlockTextureAtlas[grass.Baked.BakedName]);
					int w = faces[0].Pieces.Length > 0 ? Math.Min(faces[0].Pieces[0].W, g.W) : g.W;
					soilSide = g with { W = w };
					soilTop = g with { X = (g.W >= w * 2) ? (g.X + w) : g.X, W = w };
				}
			}
			catch (Exception e)
			{
				// A block with unusual textures keeps its flat colour.
				capi.Logger?.Debug("[AutoChisel] No preview textures for " + block.Code + ": " + e.Message);
				continue;
			}
			for (int f = 0; f < 12; f++)
			{
				Choice c = faces[f];
				int[] layers = c.Pieces.Select(Layer).ToArray();
				if (layers.Length == 0 || layers.Contains(-1))
				{
					continue;
				}
				if (layers.All(l => l == layers[0]))
				{
					layers = new int[1] { layers[0] };
				}
				int at = (f * 256 + m) * 4;
				table[at] = (uint)list.Count;
				table[at + 1] = (uint)layers.Length;
				table[at + 2] = (uint)c.How;
				table[at + 3] = (uint)Math.Clamp(c.TilesWidth, 1, layers.Length);
				list.AddRange(layers.Select(l => (ushort)l));
			}
			bool clear = SeeThrough(block.RenderPass);
			if (clear)
			{
				Translucent ??= new bool[256];
				Translucent[m] = true;
			}
			if (mesh != null)
			{
				Whole ??= new MeshData[256];
				Whole[m] = mesh;
			}
			int about = (12 * 256 + m) * 4;
			table[about] = Tint(capi, block);
			// Bit 1: the weak reflection of chunktransparent.fsh (mode 0), other kinds are not shown.
			table[about + 1] = (clear ? 1u : 0u) | ((clear && block.VertexFlags.Reflective && (block.VertexFlags.All >> 29 & 7) == 0) ? 2u : 0u) | ((mesh != null) ? 4u : 0u);
			table[about + 2] = soilSide.HasValue ? (uint)(Layer(soilSide.Value) + 1) : 0u;
			table[about + 3] = soilTop.HasValue ? (uint)(Layer(soilTop.Value) + 1) : 0u;
			done[block] = m;
		}
		if (pieces.Count == 0)
		{
			return true;
		}
		int size = 16;
		foreach (Piece p in pieces)
		{
			while (size < MaxSize && size < Math.Max(p.W, p.H))
			{
				size *= 2;
			}
		}
		while (size > 32 && Bytes(size, pieces.Count) > MaxBytes)
		{
			size /= 2;
		}
		if (!last && (full || Bytes(size, pieces.Count) > MaxBytes))
		{
			return false;
		}
		CopyPieces(pieces, size);
		UploadTables(table, list);
		return true;
	}

	internal static bool SeeThrough(EnumChunkRenderPass pass)
	{
		return pass is EnumChunkRenderPass.Transparent or EnumChunkRenderPass.BlendNoCull or EnumChunkRenderPass.Liquid;
	}

	private static long Bytes(int size, int layers)
	{
		return (long)size * size * 4 * layers * 4 / 3;
	}

	/// <summary>The twelve choices of a block: [face * 2] on its surface, [face * 2 + 1] inside; faces as BlockFacing numbers them.</summary>
	private Choice[] Faces(ICoreClientAPI capi, Block block, int maxVariants)
	{
		int variants = 1;
		if (block.HasAlternates)
		{
			foreach (CompositeTexture t in block.Textures.Values)
			{
				variants = Math.Max(variants, t.Baked?.BakedVariants?.Length ?? 0);
			}
			variants = Math.Min(variants, maxVariants);
		}
		ITexPositionSource[] source = new ITexPositionSource[variants];
		for (int v = 0; v < variants; v++)
		{
			source[v] = capi.Tesselator.GetTextureSource(block, v, returnNullWhenMissing: true);
		}
		TextureAtlasPosition Missing(ITexPositionSource s)
		{
			return ((block.Textures.Count > 0) ? s[block.Textures.First().Key] : null) ?? capi.BlockTextureAtlas.UnknownTexturePosition;
		}
		int how = (block.RandomizeAxes == EnumRandomizeAxes.XYZ) ? 0 : 1;
		Choice[] result = new Choice[12];
		for (int f = 0; f < 6; f++)
		{
			string code = BlockFacing.ALLFACES[f].Code;
			BakedCompositeTexture[] tiles = block.HasTiles ? block.FastTextureVariants?[f] : null;
			if (tiles != null && tiles.Length > 0)
			{
				Piece[] pieces = tiles.Select(t => Cut((t.TextureSubId >= 0) ? capi.BlockTextureAtlas.Positions[t.TextureSubId] : capi.BlockTextureAtlas.UnknownTexturePosition)).ToArray();
				result[f * 2] = new Choice((maxVariants == 1) ? pieces[..1] : pieces, 2 + Turn(tiles[0]), tiles[0].TilesWidth);
			}
			else
			{
				result[f * 2] = new Choice(source.Select(s => Cut(s[code] ?? Missing(s))).ToArray(), how, 1);
			}
			result[f * 2 + 1] = (source[0]["inside-" + code] == null) ? result[f * 2] : new Choice(source.Select(s => Cut(s["inside-" + code])).ToArray(), how, 1);
		}
		return result;
	}

	/// <summary>Quarter turns of a tiled texture, written after "@" in its name (BakedCompositeTexture.GetTiledTexturesSelector).</summary>
	private static int Turn(BakedCompositeTexture tile)
	{
		string path = tile.BakedName?.Path ?? "";
		int at = path.IndexOf('@');
		return (at > 0 && int.TryParse(path.AsSpan(at + 1), out int degrees)) ? (degrees / 90 & 3) : 0;
	}

	/// <summary>Climate and season colour where the player stands, 0xBBGGRR; white for a block without one.</summary>
	internal static uint Tint(ICoreClientAPI capi, Block block)
	{
		if (block.ClimateColorMapResolved == null && block.SeasonColorMapResolved == null)
		{
			return 0xFFFFFF;
		}
		BlockPos pos = BlockColorPicker.PlayerSamplePos(capi);
		return (uint)capi.World.ApplyColorMapOnRgba(block.ClimateColorMapResolved, block.SeasonColorMapResolved, -1, pos.X, pos.Y, pos.Z, flipRb: false) & 0xFFFFFF;
	}

	private Piece Cut(TextureAtlasPosition t)
	{
		if (!atlasSize.TryGetValue(t.atlasTextureId, out (int w, int h) size))
		{
			GL.GetInteger(GetPName.TextureBinding2D, out int prev);
			GL.BindTexture(TextureTarget.Texture2D, t.atlasTextureId);
			GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureWidth, out size.w);
			GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureHeight, out size.h);
			GL.BindTexture(TextureTarget.Texture2D, prev);
			atlasSize[t.atlasTextureId] = size;
		}
		int x1 = (int)MathF.Round(t.x1 * size.w), x2 = (int)MathF.Round(t.x2 * size.w);
		int y1 = (int)MathF.Round(t.y1 * size.h), y2 = (int)MathF.Round(t.y2 * size.h);
		if (x2 <= x1 || y2 <= y1)
		{
			throw new InvalidOperationException("empty atlas position");
		}
		return new Piece(t.atlasTextureId, x1, y1, x2 - x1, y2 - y1);
	}

	// ------------------------------------------------------------------ onto the card

	private void CopyPieces(List<Piece> pieces, int size)
	{
		GL.GetInteger(GetPName.TextureBinding2DArray, out int prevTex);
		GL.GetInteger(GetPName.ReadFramebufferBinding, out int prevRead);
		GL.GetInteger(GetPName.DrawFramebufferBinding, out int prevDraw);
		bool scissor = GL.IsEnabled(EnableCap.ScissorTest);
		bool[] mask = new bool[4];
		GL.GetBoolean(GetPName.ColorWritemask, mask);
		int read = GL.GenFramebuffer(), draw = GL.GenFramebuffer();
		try
		{
			Layers = GL.GenTexture();
			GL.BindTexture(TextureTarget.Texture2DArray, Layers);
			int levels = 1 + (int)Math.Log2(size);
			for (int l = 0; l < levels; l++)
			{
				GL.TexImage3D(TextureTarget.Texture2DArray, l, PixelInternalFormat.Rgba8, size >> l, size >> l, pieces.Count, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
			}
			GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMaxLevel, levels - 1);
			GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
			// Close up the pixels stay sharp, as in the game.
			GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
			GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
			GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
			if (Anisotropic)
			{
				// Walls seen nearly edge-on stay readable.
				GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMaxAnisotropy, 8f);
			}
			GL.Disable(EnableCap.ScissorTest);
			GL.ColorMask(true, true, true, true);
			GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, read);
			GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, draw);
			GL.ReadBuffer(ReadBufferMode.ColorAttachment0);
			GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
			int atlas = 0;
			for (int i = 0; i < pieces.Count; i++)
			{
				Piece p = pieces[i];
				if (p.Atlas != atlas)
				{
					atlas = p.Atlas;
					GL.FramebufferTexture2D(FramebufferTarget.ReadFramebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, atlas, 0);
				}
				GL.FramebufferTextureLayer(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.ColorAttachment0, Layers, 0, i);
				bool shrink = p.W > size || p.H > size;
				GL.BlitFramebuffer(p.X, p.Y, p.X + p.W, p.Y + p.H, 0, 0, size, size, ClearBufferMask.ColorBufferBit, shrink ? BlitFramebufferFilter.Linear : BlitFramebufferFilter.Nearest);
			}
			GL.GenerateMipmap(GenerateMipmapTarget.Texture2DArray);
		}
		finally
		{
			GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, prevRead);
			GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, prevDraw);
			GL.DeleteFramebuffer(read);
			GL.DeleteFramebuffer(draw);
			GL.BindTexture(TextureTarget.Texture2DArray, prevTex);
			GL.ColorMask(mask[0], mask[1], mask[2], mask[3]);
			if (scissor)
			{
				GL.Enable(EnableCap.ScissorTest);
			}
		}
	}

	private static bool? anisotropic;

	private static bool Anisotropic
	{
		get
		{
			if (anisotropic == null)
			{
				anisotropic = false;
				GL.GetInteger(GetPName.NumExtensions, out int n);
				for (int i = 0; i < n && anisotropic == false; i++)
				{
					anisotropic = GL.GetString(StringNameIndexed.Extensions, i)?.EndsWith("_texture_filter_anisotropic") == true;
				}
			}
			return anisotropic.Value;
		}
	}

	private void UploadTables(uint[] table, List<ushort> list)
	{
		GL.GetInteger(GetPName.TextureBinding2D, out int prev);
		GL.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
		Table = NumberTexture();
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba32ui, 256, Rows, 0, PixelFormat.RgbaInteger, PixelType.UnsignedInt, table);
		int rows = Math.Max(1, (list.Count + ListWidth - 1) / ListWidth);
		ushort[] data = new ushort[rows * ListWidth];
		list.CopyTo(data);
		List = NumberTexture();
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R16ui, ListWidth, rows, 0, PixelFormat.RedInteger, PixelType.UnsignedShort, data);
		GL.BindTexture(TextureTarget.Texture2D, prev);
	}

	private static int NumberTexture()
	{
		int t = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, t);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
		return t;
	}

	public void Dispose()
	{
		foreach (int t in new[] { Layers, Table, List })
		{
			if (t != 0)
			{
				GL.DeleteTexture(t);
			}
		}
		Layers = Table = List = 0;
	}
}
