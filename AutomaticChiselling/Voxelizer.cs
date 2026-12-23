using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;

namespace AutomaticChiselling;

public static class Voxelizer
{
	private class TextureData
	{
		public int W;

		public int H;

		public byte[] Pixels;
	}

	// Decoded textures live only for one voxelization: a static cache kept every texture of every imported
	// mesh (a 4K map is 64 MB) for the whole game session.
	private static TextureData LoadTexture(string path, Dictionary<string, TextureData> textureCache, Action<string> log = null)
	{
		if (string.IsNullOrEmpty(path))
		{
			return null;
		}
		if (!File.Exists(path))
		{
			return null;
		}
		if (textureCache.TryGetValue(path, out var value))
		{
			return value;
		}
		SKBitmap sKBitmap = null;
		try
		{
			sKBitmap = SKBitmap.Decode(path);
			if (sKBitmap == null)
			{
				log?.Invoke("[obj-import] SkiaSharp.Decode returned null for '" + Path.GetFileName(path) + "' (corrupt file or unsupported format).");
				return null;
			}
			int width = sKBitmap.Width;
			int height = sKBitmap.Height;
			if (width <= 0 || height <= 0)
			{
				log?.Invoke($"[obj-import] '{Path.GetFileName(path)}' decoded with invalid size {width}x{height}.");
				return null;
			}
			byte[] array = new byte[width * height * 4];
			for (int i = 0; i < height; i++)
			{
				int num = i * width * 4;
				for (int j = 0; j < width; j++)
				{
					SKColor pixel = sKBitmap.GetPixel(j, i);
					int num2 = num + j * 4;
					array[num2] = pixel.Red;
					array[num2 + 1] = pixel.Green;
					array[num2 + 2] = pixel.Blue;
					array[num2 + 3] = pixel.Alpha;
				}
			}
			TextureData textureData = new TextureData
			{
				W = width,
				H = height,
				Pixels = array
			};
			textureCache[path] = textureData;
			return textureData;
		}
		catch (Exception ex)
		{
			log?.Invoke($"[obj-import] decode threw {ex.GetType().Name} for '{Path.GetFileName(path)}': {ex.Message}");
			return null;
		}
		finally
		{
			sKBitmap?.Dispose();
		}
	}

	public static GeneratedShape Voxelize(ObjMesh mesh, VoxelizeSettings settings, out Func<string> status, Action<string> log = null)
	{
		status = null;
		if (mesh == null || mesh.Triangles.Count == 0 || mesh.Positions.Count == 0)
		{
			status = Lang.Live("Empty mesh.", "Пустой мэш.");
			return null;
		}
		ObjVec3[] array = new ObjVec3[mesh.Positions.Count];
		for (int i = 0; i < array.Length; i++)
		{
			if ((i & 4095) == 0) ModelMemoryWatch.Check();
			ObjVec3 objVec = mesh.Positions[i];
			if (settings.FlipY)
			{
				objVec.Y = 0f - objVec.Y;
			}
			if (settings.SwapYZ)
			{
				float y = objVec.Y;
				objVec.Y = objVec.Z;
				objVec.Z = y;
			}
			array[i] = objVec;
		}
		float x = array[0].X;
		float num = x;
		float y2 = array[0].Y;
		float num2 = y2;
		float z = array[0].Z;
		float num3 = z;
		for (int j = 1; j < array.Length; j++)
		{
			ObjVec3 objVec2 = array[j];
			if (objVec2.X < x)
			{
				x = objVec2.X;
			}
			if (objVec2.X > num)
			{
				num = objVec2.X;
			}
			if (objVec2.Y < y2)
			{
				y2 = objVec2.Y;
			}
			if (objVec2.Y > num2)
			{
				num2 = objVec2.Y;
			}
			if (objVec2.Z < z)
			{
				z = objVec2.Z;
			}
			if (objVec2.Z > num3)
			{
				num3 = objVec2.Z;
			}
		}
		float num4 = num - x;
		float num5 = num2 - y2;
		float num6 = num3 - z;
		float num7 = Math.Max(num4, Math.Max(num5, num6));
		if (num7 <= 0f)
		{
			status = Lang.Live("Mesh bbox is degenerate (all vertices coincident).", "У мэша вырожденные габариты (все вершины в одной точке).");
			return null;
		}
		int num8 = Math.Max(4, Math.Min(16384, settings.Resolution));
		float num9 = num7 / (float)num8;
		int sizeX = Math.Max(1, (int)Math.Ceiling(num4 / num9));
		int sizeY = Math.Max(1, (int)Math.Ceiling(num5 / num9));
		int sizeZ = Math.Max(1, (int)Math.Ceiling(num6 / num9));
		long num10 = (long)sizeX * (long)sizeY * sizeZ;
		long maxImportVoxels = ModSettings.Instance.MaxImportVoxels;
		double need = MemoryNeeded(mesh, array, num9);
		if (num10 > maxImportVoxels)
		{
			MemoryBudget.NoteVoxels(num10);
			// What raising the limit would cost.
			MemoryBudget.State memory = MemoryBudget.Now();
			MemoryBudget.Estimate estimate = need >= MemoryBudget.WorthTelling ? memory.EstimateFor(need) : null;
			status = Lang.Live("Grid too large: {0}×{1}×{2}, {3:N0} voxels (\"Max voxels\" is {4:N0}). Lower the resolution or raise the limit.",
				"Сетка слишком большая: {0}×{1}×{2}, {3:N0} вокселей («Макс. вокселей»: {4:N0}). Уменьшите разрешение или поднимите лимит.",
				sizeX, sizeY, sizeZ, num10, maxImportVoxels);
			if (estimate != null) status = Lang.Concat(status, () => " " + estimate.Describe());
			return null;
		}
		// Centring in the block envelope only pads the grid: voxels are written at their final place.
		int padX = 0, padY = 0, padZ = 0;
		if (settings.CenterInBlock)
		{
			padX = (16 - sizeX % 16) % 16;
			padY = (16 - sizeY % 16) % 16;
			padZ = (16 - sizeZ % 16) % 16;
		}
		VoxGrid voxGrid;
		try
		{
			voxGrid = new VoxGrid(sizeX + padX, sizeY + padY, sizeZ + padZ);
		}
		catch (OutOfMemoryException)
		{
			status = Lang.Live("Not enough memory for a {0}×{1}×{2} grid. Lower the resolution.", "Не хватает памяти для сетки {0}×{1}×{2}. Уменьшите разрешение.", sizeX, sizeY, sizeZ);
			return null;
		}
		GeneratedShape generatedShape = new GeneratedShape();
		generatedShape.Palette = new byte[256][];
		GeneratedShape generatedShape2 = generatedShape;
		for (int k = 0; k < 256; k++)
		{
			generatedShape2.Palette[k] = new byte[4] { 180, 180, 180, 255 };
		}
		TextureData[] array2 = new TextureData[mesh.Materials.Count];
		Dictionary<string, TextureData> textureCache = new Dictionary<string, TextureData>(StringComparer.OrdinalIgnoreCase);
		int num11 = 0;
		if (mesh.Materials.Count == 0)
		{
			log?.Invoke("[obj-import] No materials in .mtl — using default gray.");
		}
		for (int l = 0; l < mesh.Materials.Count; l++)
		{
			ObjMaterial objMaterial = mesh.Materials[l];
			if (string.IsNullOrEmpty(objMaterial.MapKdPath))
			{
				log?.Invoke($"[obj-import] '{objMaterial.Name}': no map_Kd in .mtl — using flat Kd ({objMaterial.KdR:F2},{objMaterial.KdG:F2},{objMaterial.KdB:F2}).");
				continue;
			}
			if (!File.Exists(objMaterial.MapKdPath))
			{
				log?.Invoke($"[obj-import] '{objMaterial.Name}': texture NOT FOUND at '{objMaterial.MapKdPath}' — falling back to flat Kd.");
				continue;
			}
			TextureData textureData = LoadTexture(objMaterial.MapKdPath, textureCache, log);
			if (textureData != null)
			{
				array2[l] = textureData;
				num11++;
				log?.Invoke($"[obj-import] '{objMaterial.Name}': loaded {Path.GetFileName(objMaterial.MapKdPath)} ({textureData.W}x{textureData.H}).");
			}
			else
			{
				log?.Invoke($"[obj-import] '{objMaterial.Name}': falling back to flat Kd ({objMaterial.KdR:F2},{objMaterial.KdG:F2},{objMaterial.KdB:F2}).");
			}
		}
		Stopwatch sw = Stopwatch.StartNew();
		Grid grid = new Grid
		{
			Mesh = mesh,
			Verts = array,
			MinX = x,
			MinY = y2,
			MinZ = z,
			VoxelSize = num9,
			SizeX = sizeX,
			SizeY = sizeY,
			SizeZ = sizeZ,
			OffX = padX / 2,
			OffY = padY / 2,
			OffZ = padZ / 2,
			Vox = voxGrid,
			SamplesPerVoxel = settings.SurfaceSamplesPerVoxel
		};
		log?.Invoke($"[obj-import] memory estimate {need / 1048576:N0} MB.");
		GeneratorTools.CheckBytes(need);
		BinTriangles(grid);
		if (num11 > 0 || mesh.HasVertexColors)
		{
			return VoxelizeTextured(grid, settings, array2, generatedShape2, sw, log, out status);
		}
		byte b = byte.MaxValue;
		generatedShape2.Palette[b] = new byte[4] { 200, 200, 200, 255 };
		byte b2 = 1;
		byte[] array3 = new byte[mesh.Materials.Count];
		for (int m = 0; m < mesh.Materials.Count; m++)
		{
			if (b2 >= b)
			{
				break;
			}
			ObjMaterial objMaterial2 = mesh.Materials[m];
			array3[m] = b2;
			generatedShape2.Palette[b2] = new byte[4]
			{
				(byte)Math.Clamp((int)(objMaterial2.KdR * 255f), 0, 255),
				(byte)Math.Clamp((int)(objMaterial2.KdG * 255f), 0, 255),
				(byte)Math.Clamp((int)(objMaterial2.KdB * 255f), 0, 255),
				255
			};
			b2++;
		}
		// Triangles with no material (all of STL, PLY without vertex colours, OBJ without .mtl) get
		// their own gray colour. Index 255 is the base block: it is never offered in the Colors window,
		// so a model painted only with it could not be given a material.
		byte surfaceFallback = b;
		if (b2 < b)
		{
			int matCount = mesh.Materials.Count;
			foreach (ObjTriangle tri in mesh.Triangles)
			{
				if (tri.MaterialIdx < 0 || tri.MaterialIdx >= matCount)
				{
					surfaceFallback = b2;
					generatedShape2.Palette[b2] = new byte[4] { 200, 200, 200, 255 };
					b2++;
					break;
				}
			}
		}
		// Each slab owns its X range of the grid, and walks its triangles in mesh order, so the first
		// triangle to reach a voxel still decides its material, exactly as in a single pass.
		int num12 = 0;
		SourceVoxels.Cell[][] packed = (voxGrid.Dense == null) ? new SourceVoxels.Cell[grid.SlabCount][] : null;
		ConcurrentBag<byte[]> pool = new ConcurrentBag<byte[]>();
		ParallelGrid.ForHeavyFirst(grid.SlabCount, (int s) => grid.SlabWork[s], delegate (int s)
		{
			SlabCells cells = (packed != null) ? new SlabCells(voxGrid, grid.SlabX[s], grid.SlabX[s + 1], pool) : null;
			Interlocked.Add(ref num12, SampleFlatSlab(grid, s, array3, surfaceFallback, cells));
			if (packed != null)
			{
				packed[s] = cells.Pack();
			}
		});
		pool = null;
		if (packed != null)
		{
			voxGrid.Join(packed);
		}
		long sampleMs = sw.ElapsedMilliseconds;
		if (num12 == 0)
		{
			status = Lang.Live("No voxels were marked (grid too coarse?). Increase resolution.", "Ни один воксель не отмечен (слишком грубая сетка?). Увеличьте разрешение.");
			return null;
		}
		Func<string> value = FinishShape(grid, generatedShape2, settings, b, out long num25, out long fillMs);
		log?.Invoke($"[obj-import] voxelized on {Environment.ProcessorCount} threads ({grid.SlabCount} slabs, {voxGrid.Describe()}): sampling {sampleMs} ms, interior fill {fillMs} ms, total {sw.ElapsedMilliseconds} ms.");
		status = Lang.Concat(Lang.Live("Voxelized: {0}×{1}×{2}, {3:N0} solid voxels, {4} materials.", "Вокселизовано: {0}×{1}×{2}, {3:N0} вокселей, материалов: {4}.", voxGrid.SX, voxGrid.SY, voxGrid.SZ, num25, b2 - 1), value);
		return generatedShape2;
	}

	/// <summary>
	/// The voxel grid being built. One dense array for small grids; otherwise only the 16³ cells that hold
	/// voxels, in the packed form a model has. Cells are owned by whole X columns of 16, so slabs aligned to 16
	/// never touch the same cell: each slab is drawn on its own and packed when it is done.
	/// </summary>
	private sealed class VoxGrid
	{
		/// <summary>
		/// Largest grid kept as one array (16 MB). Bigger grids use cells: they only cost memory where
		/// the model's surface is.
		/// </summary>
		private static long DenseLimit = 16L << 20;

		public readonly int SX;

		public readonly int SY;

		public readonly int SZ;

		public readonly byte[,,] Dense;

		/// <summary>The non-empty cells, sorted (null while the slabs are drawn, and in a dense grid).</summary>
		public SourceVoxels.Cell[] Cells;

		/// <summary>How many of them there were before the inside was filled.</summary>
		public int SurfaceCells;

		public readonly int CX;

		public readonly int CY;

		public readonly int CZ;

		public VoxGrid(int sx, int sy, int sz)
		{
			SX = sx;
			SY = sy;
			SZ = sz;
			CX = (sx + 15) >> 4;
			CY = (sy + 15) >> 4;
			CZ = (sz + 15) >> 4;
			if ((long)sx * sy * sz <= DenseLimit)
			{
				Dense = new byte[sx, sy, sz];
			}
		}

		public string Describe()
		{
			if (Dense != null)
			{
				return "dense grid";
			}
			return $"cells, {SurfaceCells:N0} of {(long)CX * CY * CZ:N0} on the surface";
		}

		/// <summary>Puts the cells the slabs came out with together.</summary>
		public void Join(SourceVoxels.Cell[][] slabs)
		{
			int n = 0;
			foreach (SourceVoxels.Cell[] s in slabs)
			{
				n += s.Length;
			}
			Cells = new SourceVoxels.Cell[n];
			n = 0;
			for (int i = 0; i < slabs.Length; i++)
			{
				slabs[i].CopyTo(Cells, n);
				n += slabs[i].Length;
				slabs[i] = null;
			}
			SurfaceCells = n;
		}

		/// <summary>Moves the voxels into the shape: as its canvas, or as sparse 16³ cells.</summary>
		public void MoveTo(GeneratedShape shape)
		{
			if (Dense != null)
			{
				shape.Voxels = Dense;
				return;
			}
			long n = 0;
			foreach (SourceVoxels.Cell c in Cells)
			{
				n += (long)c.Count * c.Run;
			}
			shape.SetSource(new SourceVoxels { Cells = SourceVoxels.MergeRuns(Cells), Count = n });
		}
	}

	/// <summary>The voxels of one slab while it is drawn: an array per 16³ cell the slab touches.</summary>
	private sealed class SlabCells
	{
		private readonly byte[][] cells;

		private readonly int c0, cy, cz;

		private readonly ConcurrentBag<byte[]> pool;

		public SlabCells(VoxGrid g, int x0, int x1, ConcurrentBag<byte[]> pool)
		{
			c0 = x0 >> 4;
			cy = g.CY;
			cz = g.CZ;
			cells = new byte[Math.Max(1, ((x1 + 15) >> 4) - c0) * cy * cz][];
			this.pool = pool;
		}

		/// <summary>Sets the voxel if it is empty. Returns true when it was set.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TrySet(int x, int y, int z, byte v)
		{
			byte[] cell = cells[(((x >> 4) - c0) * cy + (y >> 4)) * cz + (z >> 4)] ??= pool.TryTake(out byte[] old) ? old : new byte[4096];
			ref byte c = ref cell[((x & 15) * 16 + (y & 15)) * 16 + (z & 15)];
			if (c != 0)
			{
				return false;
			}
			c = v;
			return true;
		}

		/// <summary>The cells packed; their arrays go back to the pool.</summary>
		public SourceVoxels.Cell[] Pack()
		{
			List<SourceVoxels.Cell> list = new List<SourceVoxels.Cell>();
			Span<ulong> bits = stackalloc ulong[64];
			BitsCache cache = new BitsCache();
			for (int i = 0; i < cells.Length; i++)
			{
				if ((i & 4095) == 0) ModelMemoryWatch.Check();
				byte[] c = cells[i];
				if (c == null)
				{
					continue;
				}
				cells[i] = null;
				int n = SourceVoxels.BitsOf(c, bits);
				list.Add(PackCell(c0 + i / (cy * cz), i / cz % cy, i % cz, bits, n, c, cache));
				Array.Clear(c);
				pool.Add(c);
			}
			return list.ToArray();
		}
	}

	/// <summary>A cell in the form a model keeps, from its bits and a colour per local index.</summary>
	private static SourceVoxels.Cell PackCell(int x, int y, int z, ReadOnlySpan<ulong> bits, int count, byte[] colours, BitsCache cache)
	{
		int one = -1;
		for (int w = 0; w < 64; w++)
		{
			ulong word = bits[w];
			while (word != 0)
			{
				byte v = colours[(w << 6) | System.Numerics.BitOperations.TrailingZeroCount(word)];
				word &= word - 1;
				if (one < 0)
				{
					one = v;
				}
				else if (one != v)
				{
					return SourceVoxels.NewManyColours(x, y, z, bits, count, colours, cache);
				}
			}
		}
		return SourceVoxels.NewOneColour(x, y, z, bits, count, (byte)one, cache);
	}

	/// <summary>Mesh in grid space, plus its triangles binned into slabs along X (one slab per task).</summary>
	private sealed class Grid
	{
		public ObjMesh Mesh;

		public ObjVec3[] Verts;

		public float MinX;

		public float MinY;

		public float MinZ;

		public float VoxelSize;

		public int SizeX;

		public int SizeY;

		public int SizeZ;

		/// <summary>Where voxel (0, 0, 0) of the mesh grid lands in the (padded) output grid.</summary>
		public int OffX;

		public int OffY;

		public int OffZ;

		public VoxGrid Vox;

		public int SamplesPerVoxel;

		public int SlabCount;

		/// <summary>Slab s covers X from SlabX[s] (inclusive) to SlabX[s + 1].</summary>
		public int[] SlabX;

		/// <summary>Triangle indices per slab, in mesh order.</summary>
		public int[][] SlabTris;

		/// <summary>Rough sample count per slab, for scheduling heavy slabs first.</summary>
		public long[] SlabWork;
	}

	private static bool SkipTriangle(ObjMesh mesh, ObjTriangle t)
	{
		return t.MaterialIdx >= 0 && t.MaterialIdx < mesh.Materials.Count && mesh.Materials[t.MaterialIdx].Dissolve < 0.1f;
	}

	/// <summary>
	/// Bytes an import takes at its worst moment, with the preview and the saving after it: goes by the area of the
	/// mesh in voxels. Measured on two models at 1024…16384 (the real peak is 50–105% of this): the model
	/// itself grows with the area, the preview only up to a point, a bigger model gets a coarser one.
	/// </summary>
	private static double MemoryNeeded(ObjMesh mesh, ObjVec3[] verts, float voxelSize)
	{
		double area = SurfaceArea(mesh, verts, voxelSize);
		return area * 26.0 + Math.Min(area, 56e6) * 32.0;
	}

	private static double SurfaceArea(ObjMesh mesh, ObjVec3[] verts, float voxelSize)
	{
		double sum = 0.0;
		foreach (ObjTriangle t in mesh.Triangles)
		{
			ObjVec3 a = verts[t.P0], b = verts[t.P1], c = verts[t.P2];
			double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
			double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
			sum += Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2.0;
		}
		return sum / ((double)voxelSize * voxelSize);
	}

	private static void BinTriangles(Grid g)
	{
		// Slabs cover the output grid in whole columns of 16 voxels (one cell wide in chunked mode).
		int gx = g.Vox.SX;
		int columns = g.Vox.CX;
		int count = (g.Vox.Dense == null) ? columns : Math.Clamp(columns, 1, Environment.ProcessorCount * 8);
		long[] work = new long[count];
		int[] sx = new int[count + 1];
		for (int s = 0; s <= count; s++)
		{
			sx[s] = Math.Min(gx, (int)((long)columns * s / count) * 16);
		}
		List<int>[] lists = new List<int>[count];
		for (int s = 0; s < count; s++)
		{
			lists[s] = new List<int>();
		}
		List<ObjTriangle> tris = g.Mesh.Triangles;
		for (int t = 0; t < tris.Count; t++)
		{
			if ((t & 4095) == 0) ModelMemoryWatch.Check();
			ObjTriangle tri = tris[t];
			if (SkipTriangle(g.Mesh, tri))
			{
				continue;
			}
			float a = g.Verts[tri.P0].X;
			float b = g.Verts[tri.P1].X;
			float c = g.Verts[tri.P2].X;
			// One voxel of margin each side covers rounding in the sample interpolation.
			int lo = Math.Clamp((int)((Math.Min(a, Math.Min(b, c)) - g.MinX) / g.VoxelSize) - 1, 0, g.SizeX - 1) + g.OffX;
			int hi = Math.Clamp((int)((Math.Max(a, Math.Max(b, c)) - g.MinX) / g.VoxelSize) + 1, 0, g.SizeX - 1) + g.OffX;
			int s0 = SlabOf(sx, count, gx, lo);
			int s1 = SlabOf(sx, count, gx, hi);
			ObjVec3 pa = g.Verts[tri.P0], pb = g.Verts[tri.P1], pc = g.Verts[tri.P2];
			double edge = Math.Max(Distance(pa, pb), Math.Max(Distance(pa, pc), Distance(pb, pc))) / g.VoxelSize * g.SamplesPerVoxel + 2.0;
			long share = (long)(edge * edge / 2.0) / (s1 - s0 + 1) + 1;
			for (int s = s0; s <= s1; s++)
			{
				lists[s].Add(t);
				work[s] += share;
			}
		}
		g.SlabWork = work;
		g.SlabCount = count;
		g.SlabX = sx;
		g.SlabTris = new int[count][];
		for (int s = 0; s < count; s++)
		{
			g.SlabTris[s] = lists[s].ToArray();
		}
	}

	private static int SlabOf(int[] slabX, int count, int sizeX, int x)
	{
		int s = (int)((long)x * count / sizeX);
		while (s > 0 && x < slabX[s])
		{
			s--;
		}
		while (s + 1 < count && x >= slabX[s + 1])
		{
			s++;
		}
		return s;
	}

	/// <summary>Marks the voxels of the slab's triangles: in <paramref name="cells"/>, or in the dense grid when that is null.</summary>
	private static int SampleFlatSlab(Grid g, int slab, byte[] matIdx, byte fallback, SlabCells cells)
	{
		int xa = g.SlabX[slab] - g.OffX;
		int xb = g.SlabX[slab + 1] - g.OffX;
		int offX = g.OffX, offY = g.OffY, offZ = g.OffZ;
		byte[,,] dense = g.Vox.Dense;
		float minX = g.MinX, minY = g.MinY, minZ = g.MinZ, num9 = g.VoxelSize;
		int sizeX = g.SizeX, sizeY = g.SizeY, sizeZ = g.SizeZ;
		int marked = 0;
		foreach (int t in g.SlabTris[slab])
		{
			ObjTriangle triangle = g.Mesh.Triangles[t];
			ObjVec3 a = g.Verts[triangle.P0];
			ObjVec3 objVec3 = g.Verts[triangle.P1];
			ObjVec3 b3 = g.Verts[triangle.P2];
			float val = Distance(a, objVec3);
			float val2 = Distance(a, b3);
			float val3 = Distance(objVec3, b3);
			float num13 = Math.Max(val, Math.Max(val2, val3));
			int num14 = Math.Max(2, (int)Math.Ceiling(num13 / num9 * (float)g.SamplesPerVoxel));
			byte b4 = ((triangle.MaterialIdx >= 0 && triangle.MaterialIdx < matIdx.Length) ? matIdx[triangle.MaterialIdx] : fallback);
			for (int n = 0; n <= num14; n++)
			{
				if ((n & 255) == 0) ModelMemoryWatch.Check();
				float num15 = (float)n / (float)num14;
				if (!SlabJRange(a.X, objVec3.X, b3.X, num15, num14, num14 - n, minX, num9, xa, xb, sizeX, out int jFrom, out int jTo))
				{
					continue;
				}
				for (int num16 = jFrom; num16 <= jTo; num16++)
				{
					float num17 = (float)num16 / (float)num14;
					float num18 = 1f - num15 - num17;
					float num19 = a.X * num18 + objVec3.X * num15 + b3.X * num17;
					int num22 = (int)((num19 - minX) / num9);
					if (num22 < 0)
					{
						num22 = 0;
					}
					else if (num22 >= sizeX)
					{
						num22 = sizeX - 1;
					}
					if (num22 < xa || num22 >= xb)
					{
						continue;
					}
					float num20 = a.Y * num18 + objVec3.Y * num15 + b3.Y * num17;
					float num21 = a.Z * num18 + objVec3.Z * num15 + b3.Z * num17;
					int num23 = (int)((num20 - minY) / num9);
					int num24 = (int)((num21 - minZ) / num9);
					if (num23 < 0)
					{
						num23 = 0;
					}
					else if (num23 >= sizeY)
					{
						num23 = sizeY - 1;
					}
					if (num24 < 0)
					{
						num24 = 0;
					}
					else if (num24 >= sizeZ)
					{
						num24 = sizeZ - 1;
					}
					if (cells != null)
					{
						if (cells.TrySet(num22 + offX, num23 + offY, num24 + offZ, b4))
						{
							marked++;
						}
					}
					else if (dense[num22 + offX, num23 + offY, num24 + offZ] == 0)
					{
						dense[num22 + offX, num23 + offY, num24 + offZ] = b4;
						marked++;
					}
				}
			}
		}
		return marked;
	}

	/// <summary>Interior fill, the solid count and handing the voxels to the shape. Returns the watertight note.</summary>
	private static Func<string> FinishShape(Grid g, GeneratedShape shape, VoxelizeSettings settings, byte interiorColor, out long solid, out long fillMs)
	{
		Stopwatch sw = Stopwatch.StartNew();
		long interiorFilled = 0;
		if (settings.FillInterior)
		{
			interiorFilled = FillInterior(g.Vox, interiorColor);
		}
		fillMs = sw.ElapsedMilliseconds;
		Func<string> note = WatertightNote(settings.FillInterior, interiorFilled, g.SizeX, g.SizeY, g.SizeZ);
		solid = CountSolid(g.Vox);
		g.Vox.MoveTo(shape);
		return note;
	}

	private static long CountSolid(VoxGrid g)
	{
		long total = 0;
		if (g.Dense != null)
		{
			byte[,,] voxels = g.Dense;
			int plane = g.SY * g.SZ;
			Parallel.For(0, g.SX, () => 0L, delegate (int x, ParallelLoopState _, long local)
			{
				ReadOnlySpan<byte> row = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(voxels), (nint)((long)x * plane)), plane);
				return local + plane - row.Count((byte)0);
			}, delegate (long local)
			{
				Interlocked.Add(ref total, local);
			});
			return total;
		}
		foreach (SourceVoxels.Cell c in g.Cells)
		{
			total += (long)c.Count * c.Run;
		}
		return total;
	}

	/// <summary>Averaged colour of every surface voxel of one slab.</summary>
	private sealed class SlabColors
	{
		/// <summary>Cells the slab touched (number in the output grid) and where the voxels of each end.</summary>
		public (long cell, int end)[] Cells;

		/// <summary>Local index of every voxel in its cell.</summary>
		public ScratchSlice<ushort> Index;

		public ScratchSlice<int> Rgb;
	}

	private static GeneratedShape VoxelizeTextured(Grid g, VoxelizeSettings settings, TextureData[] matTextures, GeneratedShape shape, Stopwatch sw, Action<string> log, out Func<string> status)
	{
		int num = 13158600;
		SlabColors[] slabs = new SlabColors[g.SlabCount];
		using var averages = new ScratchBuffers();
		using (var pool = new SamplePool())
		{
			ParallelGrid.ForHeavyFirst(g.SlabCount, (int s) => g.SlabWork[s], delegate (int s)
			{
				slabs[s] = SampleTexturedSlab(g, s, matTextures, num, pool, averages);
			});
		}
		long num2 = 0L;
		foreach (SlabColors sc in slabs)
		{
			num2 += sc.Rgb.Span.Length;
		}
		long sampleMs = sw.ElapsedMilliseconds;
		if (num2 == 0)
		{
			status = Lang.Live("No voxels were marked (grid too coarse?). Increase resolution.", "Ни один воксель не отмечен (слишком грубая сетка?). Увеличьте разрешение.");
			return null;
		}
		// Median cut over the colour histogram: same boxes as cutting the full list of voxel colours.
		ModelMemoryWatch.Check();
		int[] hist = new int[1 << 24];
		Parallel.For(0, slabs.Length, delegate (int s)
		{
			int processed = 0;
			foreach (int rgb in slabs[s].Rgb.Span)
			{
				if ((processed++ & 65535) == 0) ModelMemoryWatch.Check();
				Interlocked.Increment(ref hist[rgb]);
			}
		});
		int distinct = 0;
		for (int i = 0; i < hist.Length; i++)
		{
			if ((i & 4095) == 0) ModelMemoryWatch.Check();
			if (hist[i] != 0)
			{
				distinct++;
			}
		}
		int[] colors = new int[distinct];
		int[] weights = new int[distinct];
		int d = 0;
		for (int i = 0; i < hist.Length; i++)
		{
			if ((i & 4095) == 0) ModelMemoryWatch.Check();
			if (hist[i] != 0)
			{
				colors[d] = i;
				weights[d++] = hist[i];
			}
		}
		hist = null;
		int maxColors = Math.Clamp(settings.MaxPaletteColors, 4, 254);
		byte[][] palette = MedianCutPalette(colors, weights, maxColors, num);
		shape.Palette = palette;
		ModelMemoryWatch.Check();
		byte[] nearest = new byte[1 << 24];
		ParallelGrid.ForRanges(colors.Length, 4096, delegate (int from, int to)
		{
			for (int i = from; i < to; i++)
			{
				if ((i & 4095) == 0) ModelMemoryWatch.Check();
				nearest[colors[i]] = NearestIdx(palette, maxColors, colors[i]);
			}
		});
		// Each slab only holds voxels of its own X columns.
		VoxGrid voxels = g.Vox;
		SourceVoxels.Cell[][] packed = (voxels.Dense == null) ? new SourceVoxels.Cell[slabs.Length][] : null;
		Parallel.For(0, slabs.Length, delegate (int s)
		{
			SlabColors sc = slabs[s];
			slabs[s] = null;
			Span<ushort> indices = sc.Index.Span;
			Span<int> rgb = sc.Rgb.Span;
			SourceVoxels.Cell[] cells = (packed != null) ? new SourceVoxels.Cell[sc.Cells.Length] : null;
			byte[] colours = new byte[4096];
			Span<ulong> bits = stackalloc ulong[64];
			BitsCache cache = new BitsCache();
			int i = 0, k = 0;
			foreach ((long cell, int end) in sc.Cells)
			{
				if ((k & 255) == 0) ModelMemoryWatch.Check();
				int cx = (int)(cell / ((long)voxels.CY * voxels.CZ)), cy = (int)(cell / voxels.CZ % voxels.CY), cz = (int)(cell % voxels.CZ);
				if (cells != null)
				{
					bits.Clear();
					int from = i;
					for (; i < end; i++)
					{
						int li = indices[i];
						bits[li >> 6] |= 1UL << (li & 63);
						colours[li] = nearest[rgb[i]];
					}
					cells[k++] = PackCell(cx, cy, cz, bits, end - from, colours, cache);
					continue;
				}
				for (; i < end; i++)
				{
					int li = indices[i];
					voxels.Dense[(cx << 4) + (li >> 8), (cy << 4) + ((li >> 4) & 15), (cz << 4) + (li & 15)] = nearest[rgb[i]];
				}
			}
			if (packed != null)
			{
				packed[s] = cells;
			}
		});
		averages.Dispose();
		nearest = null;
		if (packed != null)
		{
			voxels.Join(packed);
		}
		long paletteMs = sw.ElapsedMilliseconds - sampleMs;
		byte interiorColor = byte.MaxValue;
		Func<string> value3 = FinishShape(g, shape, settings, interiorColor, out long num28, out long fillMs);
		int num29 = 0;
		for (int n = 1; n <= maxColors; n++)
		{
			if (palette[n] != null)
			{
				num29++;
			}
		}
		log?.Invoke($"[obj-import] voxelized on {Environment.ProcessorCount} threads ({g.SlabCount} slabs, {voxels.Describe()}): sampling {sampleMs} ms, palette {paletteMs} ms ({distinct:N0} distinct colours), interior fill {fillMs} ms, total {sw.ElapsedMilliseconds} ms.");
		status = Lang.Concat(Lang.Live("Voxelized (textured): {0}×{1}×{2}, {3:N0} solid voxels, {4}/{5} colors (median-cut).", "Вокселизовано (с текстурами): {0}×{1}×{2}, {3:N0} вокселей, цветов {4}/{5} (median-cut).", voxels.SX, voxels.SY, voxels.SZ, num28, num29, maxColors), value3);
		return shape;
	}

	private static byte NearestIdx(byte[][] palette, int maxColors, int rgb)
	{
		int num30 = (rgb >> 16) & 0xFF;
		int num31 = (rgb >> 8) & 0xFF;
		int num32 = rgb & 0xFF;
		byte b2 = 1;
		int num33 = int.MaxValue;
		for (int num34 = 1; num34 <= maxColors; num34++)
		{
			byte[] array = palette[num34];
			if (array != null)
			{
				int num35 = array[0] - num30;
				int num36 = array[1] - num31;
				int num37 = array[2] - num32;
				int num38 = num35 * num35 + num36 * num36 + num37 * num37;
				if (num38 < num33)
				{
					num33 = num38;
					b2 = (byte)num34;
				}
			}
		}
		return b2;
	}

	private static SlabColors SampleTexturedSlab(Grid g, int slab, TextureData[] matTextures, int num, SamplePool pool, ScratchBuffers averages)
	{
		ObjMesh mesh = g.Mesh;
		ObjVec3[] verts = g.Verts;
		int xa = g.SlabX[slab] - g.OffX;
		int xb = g.SlabX[slab + 1] - g.OffX;
		int offX = g.OffX, offY = g.OffY, offZ = g.OffZ;
		float minX = g.MinX, minY = g.MinY, minZ = g.MinZ, voxelSize = g.VoxelSize;
		int sizeX = g.SizeX, sizeY = g.SizeY, sizeZ = g.SizeZ;
		SlabAcc dictionary = new SlabAcc(g.SlabX[slab] >> 4, (g.SlabX[slab + 1] + 15) >> 4, g.Vox.CY, g.Vox.CZ, pool);
		foreach (int t in g.SlabTris[slab])
		{
			ObjTriangle triangle = mesh.Triangles[t];
			ObjVec3 a = verts[triangle.P0];
			ObjVec3 objVec = verts[triangle.P1];
			ObjVec3 b = verts[triangle.P2];
			float val = Distance(a, objVec);
			float val2 = Distance(a, b);
			float val3 = Distance(objVec, b);
			float num3 = Math.Max(val, Math.Max(val2, val3));
			int num4 = Math.Max(2, (int)Math.Ceiling(num3 / voxelSize * (float)g.SamplesPerVoxel));
			TextureData textureData = null;
			int num5 = num;
			bool flag = triangle.UV0 >= 0 && triangle.UV1 >= 0 && triangle.UV2 >= 0 && triangle.UV0 < mesh.UVs.Count && triangle.UV1 < mesh.UVs.Count && triangle.UV2 < mesh.UVs.Count;
			if (triangle.MaterialIdx >= 0 && triangle.MaterialIdx < matTextures.Length)
			{
				if (flag)
				{
					textureData = matTextures[triangle.MaterialIdx];
				}
				if (textureData == null)
				{
					ObjMaterial objMaterial = mesh.Materials[triangle.MaterialIdx];
					num5 = (Math.Clamp((int)(objMaterial.KdR * 255f), 0, 255) << 16) | (Math.Clamp((int)(objMaterial.KdG * 255f), 0, 255) << 8) | Math.Clamp((int)(objMaterial.KdB * 255f), 0, 255);
				}
			}
			ObjVec2 objVec2 = default(ObjVec2);
			ObjVec2 objVec3 = default(ObjVec2);
			ObjVec2 objVec4 = default(ObjVec2);
			if (textureData != null)
			{
				objVec2 = mesh.UVs[triangle.UV0];
				objVec3 = mesh.UVs[triangle.UV1];
				objVec4 = mesh.UVs[triangle.UV2];
			}
			bool flag2 = textureData == null && mesh.HasVertexColors;
			ObjVec3 objVec5 = default(ObjVec3);
			ObjVec3 objVec6 = default(ObjVec3);
			ObjVec3 objVec7 = default(ObjVec3);
			if (flag2)
			{
				objVec5 = mesh.VertexColors[triangle.P0];
				objVec6 = mesh.VertexColors[triangle.P1];
				objVec7 = mesh.VertexColors[triangle.P2];
			}
			for (int i = 0; i <= num4; i++)
			{
				if ((i & 255) == 0) ModelMemoryWatch.Check();
				float num6 = (float)i / (float)num4;
				if (!SlabJRange(a.X, objVec.X, b.X, num6, num4, num4 - i, minX, voxelSize, xa, xb, sizeX, out int jFrom, out int jTo))
				{
					continue;
				}
				for (int j = jFrom; j <= jTo; j++)
				{
					float num7 = (float)j / (float)num4;
					float num8 = 1f - num6 - num7;
					float num9 = a.X * num8 + objVec.X * num6 + b.X * num7;
					int num12 = (int)((num9 - minX) / voxelSize);
					if (num12 < 0)
					{
						num12 = 0;
					}
					else if (num12 >= sizeX)
					{
						num12 = sizeX - 1;
					}
					if (num12 < xa || num12 >= xb)
					{
						continue;
					}
					float num10 = a.Y * num8 + objVec.Y * num6 + b.Y * num7;
					float num11 = a.Z * num8 + objVec.Z * num6 + b.Z * num7;
					int num13 = (int)((num10 - minY) / voxelSize);
					int num14 = (int)((num11 - minZ) / voxelSize);
					if (num13 < 0)
					{
						num13 = 0;
					}
					else if (num13 >= sizeY)
					{
						num13 = sizeY - 1;
					}
					if (num14 < 0)
					{
						num14 = 0;
					}
					else if (num14 >= sizeZ)
					{
						num14 = sizeZ - 1;
					}
					int num15;
					if (textureData != null)
					{
						float u = objVec2.X * num8 + objVec3.X * num6 + objVec4.X * num7;
						float v = objVec2.Y * num8 + objVec3.Y * num6 + objVec4.Y * num7;
						num15 = SampleTextureRGB(textureData, u, v, out var alpha);
						if (alpha < 128)
						{
							continue;
						}
					}
					else if (flag2)
					{
						int num16 = Math.Clamp((int)((objVec5.X * num8 + objVec6.X * num6 + objVec7.X * num7) * 255f), 0, 255);
						int num17 = Math.Clamp((int)((objVec5.Y * num8 + objVec6.Y * num6 + objVec7.Y * num7) * 255f), 0, 255);
						int num18 = Math.Clamp((int)((objVec5.Z * num8 + objVec6.Z * num6 + objVec7.Z * num7) * 255f), 0, 255);
						num15 = (num16 << 16) | (num17 << 8) | num18;
					}
					else
					{
						num15 = num5;
					}
					dictionary.Add(num12 + offX, num13 + offY, num14 + offZ, num15);
				}
			}
		}
		return dictionary.ToColors(averages);
	}

	/// <summary>
	/// Rows of a triangle's sample grid: the sample X moves linearly with j, so only the j range that
	/// can land in this slab's X columns is walked (with a margin; each sample is still checked).
	/// Without this, a triangle spanning many slabs was fully sampled once per slab.
	/// </summary>
	private static bool SlabJRange(float ax, float bx, float cx, float w1, int n, int jMax, float minX, float voxelSize, int xa, int xb, int sizeX, out int jFrom, out int jTo)
	{
		jFrom = 0;
		jTo = jMax;
		if (xa <= 0 && xb >= sizeX)
		{
			return true;
		}
		double lo = (xa <= 0) ? double.NegativeInfinity : (minX + (double)(xa - 1) * voxelSize);
		double hi = (xb >= sizeX) ? double.PositiveInfinity : (minX + (double)(xb + 1) * voxelSize);
		double A = ax * (1.0 - w1) + bx * (double)w1;
		double B = ((double)cx - ax) / n;
		if (Math.Abs(B) < 1E-12)
		{
			return A >= lo && A <= hi;
		}
		double t0 = (lo - A) / B;
		double t1 = (hi - A) / B;
		if (t0 > t1)
		{
			(t0, t1) = (t1, t0);
		}
		t0 = Math.Max(t0, -2.0);
		t1 = Math.Min(t1, jMax + 2.0);
		jFrom = Math.Max(0, (int)Math.Floor(t0) - 1);
		jTo = Math.Min(jMax, (int)Math.Ceiling(t1) + 1);
		return jFrom <= jTo;
	}

	/// <summary>Colour sums of the voxels of one 16³ cell. Reused: a slab needs thousands of them for a moment.</summary>
	private sealed class SamplePool : IDisposable
	{
		public readonly ScratchBuffers Buffers = new();
		public readonly ConcurrentBag<CellSums> Cells = new();
		public readonly ConcurrentBag<CellSums[]> Tables = new();
		// When a cell grows, reuse its old buffers for other cells of the same size.
		public readonly ConcurrentBag<(ScratchSlice<ushort> Index, ScratchSlice<uint> Sums)>[] Spare =
			[new(), new(), new(), new()];

		public void Dispose()
		{
			Buffers.Dispose();
			Cells.Clear();
			Tables.Clear();
		}
	}

	private sealed class CellSums
	{
		/// <summary>Entry of a voxel plus one, 0 = not met yet.</summary>
		public readonly ScratchSlice<ushort> Entry;

		/// <summary>Local index of every entry.</summary>
		public ScratchSlice<ushort> Index;

		/// <summary>Four numbers an entry: red, green, blue, samples.</summary>
		public ScratchSlice<uint> Sums;

		public int Count;
		private int level;

		public CellSums(SamplePool pool)
		{
			Entry = pool.Buffers.Allocate<ushort>(4096);
			Entry.Span.Clear();
			Reserve(pool);
		}

		private void Reserve(SamplePool pool)
		{
			if (level < pool.Spare.Length && pool.Spare[level].TryTake(out var pair))
			{
				(Index, Sums) = pair;
				return;
			}
			Index = pool.Buffers.Allocate<ushort>(256 << level);
			Sums = pool.Buffers.Allocate<uint>(1024 << level);
		}

		public void Grow(SamplePool pool)
		{
			var oldIndex = Index;
			var oldSums = Sums;
			level++;
			Reserve(pool);
			oldIndex.Span.CopyTo(Index.Span);
			oldSums.Span.CopyTo(Sums.Span);
			pool.Spare[level - 1].Add((oldIndex, oldSums));
		}
	}

	/// <summary>
	/// Colour sums of one slab's voxels, cell by cell: a per-cell index table replaces a hash lookup per
	/// sample, and a table only exists for cells the slab's triangles touch.
	/// </summary>
	private sealed class SlabAcc
	{
		/// <summary>255 * this still fits the sums; an average of that many samples no longer changes.</summary>
		private const uint MaxSamples = uint.MaxValue / 255;

		private readonly CellSums[] cells;

		private readonly SamplePool pool;

		private readonly int c0;

		private readonly int cy;

		private readonly int cz;

		public SlabAcc(int c0, int c1, int cy, int cz, SamplePool pool)
		{
			this.c0 = c0;
			this.cy = cy;
			this.cz = cz;
			this.pool = pool;
			int size = checked(Math.Max(1, c1 - c0) * cy * cz);
			cells = pool.Tables.TryTake(out var table) && table.Length == size ? table : new CellSums[size];
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Add(int x, int y, int z, int rgb)
		{
			CellSums c = cells[(((x >> 4) - c0) * cy + (y >> 4)) * cz + (z >> 4)] ??= Rent();
			int vi = ((x & 15) * 16 + (y & 15)) * 16 + (z & 15);
			int e = c.Entry.Span[vi] - 1;
			if (e < 0)
			{
				e = Enter(c, vi);
			}
			Span<uint> s = c.Sums.Span.Slice(e * 4, 4);
			if (s[3] < MaxSamples)
			{
				s[0] += (uint)((rgb >> 16) & 0xFF);
				s[1] += (uint)((rgb >> 8) & 0xFF);
				s[2] += (uint)(rgb & 0xFF);
				s[3]++;
			}
		}

		private CellSums Rent()
		{
			return pool.Cells.TryTake(out CellSums c) ? c : new CellSums(pool);
		}

		private int Enter(CellSums c, int vi)
		{
			int e = c.Count++;
			if (e == c.Index.Span.Length) c.Grow(pool);
			c.Entry.Span[vi] = (ushort)(e + 1);
			c.Index.Span[e] = (ushort)vi;
			c.Sums.Span.Slice(e * 4, 4).Clear();
			return e;
		}

		/// <summary>The averages; the sums go back to the pool.</summary>
		public SlabColors ToColors(ScratchBuffers averages)
		{
			int used = 0, count = 0;
			foreach (CellSums c in cells)
			{
				if (c != null)
				{
					used++;
					count += c.Count;
				}
			}
			SlabColors result = new SlabColors
			{
				Cells = new (long, int)[used],
				Index = averages.Allocate<ushort>(count),
				Rgb = averages.Allocate<int>(count)
			};
			var indices = result.Index.Span;
			var rgb = result.Rgb.Span;
			int at = 0, k = 0;
			for (int i = 0; i < cells.Length; i++)
			{
				if ((i & 4095) == 0) ModelMemoryWatch.Check();
				CellSums c = cells[i];
				if (c == null)
				{
					continue;
				}
				var sums = c.Sums.Span;
				c.Index.Span[..c.Count].CopyTo(indices[at..]);
				for (int e = 0; e < c.Count; e++)
				{
					uint n = sums[e * 4 + 3];
					rgb[at + e] = (int)(((sums[e * 4] / n) << 16) | ((sums[e * 4 + 1] / n) << 8) | (sums[e * 4 + 2] / n));
				}
				at += c.Count;
				result.Cells[k++] = ((long)c0 * cy * cz + i, at);
				c.Entry.Span.Clear();
				c.Count = 0;
				cells[i] = null;
				pool.Cells.Add(c);
			}
			pool.Tables.Add(cells);
			return result;
		}
	}

	private static int SampleTextureRGB(TextureData tex, float u, float v, out byte alpha)
	{
		u -= (float)Math.Floor(u);
		v -= (float)Math.Floor(v);
		int num = (int)(u * (float)tex.W);
		int num2 = (int)((1f - v) * (float)tex.H);
		if (num < 0)
		{
			num = 0;
		}
		else if (num >= tex.W)
		{
			num = tex.W - 1;
		}
		if (num2 < 0)
		{
			num2 = 0;
		}
		else if (num2 >= tex.H)
		{
			num2 = tex.H - 1;
		}
		int num3 = (num2 * tex.W + num) * 4;
		alpha = tex.Pixels[num3 + 3];
		return (tex.Pixels[num3] << 16) | (tex.Pixels[num3 + 1] << 8) | tex.Pixels[num3 + 2];
	}

	/// <summary>A median-cut box: distinct colours with how many voxels have each.</summary>
	private sealed class CutBox
	{
		public int[] Colors;

		public int[] Weights;

		public long Total;

		public int Range;

		public int Axis;

		public CutBox(int[] colors, int[] weights)
		{
			Colors = colors;
			Weights = weights;
			int rMin = 255, rMax = 0, gMin = 255, gMax = 0, bMin = 255, bMax = 0;
			for (int i = 0; i < colors.Length; i++)
			{
				int c = colors[i];
				Total += weights[i];
				int r = (c >> 16) & 0xFF;
				int g = (c >> 8) & 0xFF;
				int b = c & 0xFF;
				if (r < rMin) rMin = r;
				if (r > rMax) rMax = r;
				if (g < gMin) gMin = g;
				if (g > gMax) gMax = g;
				if (b < bMin) bMin = b;
				if (b > bMax) bMax = b;
			}
			Range = rMax - rMin;
			Axis = 0;
			if (gMax - gMin > Range)
			{
				Range = gMax - gMin;
				Axis = 1;
			}
			if (bMax - bMin > Range)
			{
				Range = bMax - bMin;
				Axis = 2;
			}
		}
	}

	/// <summary>Sort key: the split channel first, the other two break ties.</summary>
	private static int AxisKey(int rgb, int axis)
	{
		int r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF;
		return axis switch
		{
			1 => (g << 16) | (r << 8) | b,
			2 => (b << 16) | (r << 8) | g,
			_ => rgb,
		};
	}

	private static int FromAxisKey(int key, int axis)
	{
		int hi = (key >> 16) & 0xFF, mid = (key >> 8) & 0xFF, lo = key & 0xFF;
		return axis switch
		{
			1 => (mid << 16) | (hi << 8) | lo,
			2 => (mid << 16) | (lo << 8) | hi,
			_ => key,
		};
	}

	/// <summary>
	/// Median cut over a colour histogram. Gives the boxes that cutting the full per-voxel colour list
	/// would give (the box with the widest channel range is split at its middle voxel), but each step
	/// only touches the distinct colours of one box, and box ranges are computed once.
	/// </summary>
	internal static byte[][] MedianCutPalette(int[] colors, int[] weights, int maxColors, int defaultRgb)
	{
		byte[][] array = new byte[256][];
		for (int i = 0; i < 256; i++)
		{
			array[i] = new byte[4] { 180, 180, 180, 255 };
		}
		array[255] = new byte[4]
		{
			(byte)((defaultRgb >> 16) & 0xFF),
			(byte)((defaultRgb >> 8) & 0xFF),
			(byte)(defaultRgb & 0xFF),
			255
		};
		if (colors.Length == 0)
		{
			return array;
		}
		List<CutBox> list = new List<CutBox> { new CutBox(colors, weights) };
		while (list.Count < maxColors)
		{
			ModelMemoryWatch.Check();
			int num = -1;
			int num2 = 0;
			for (int j = 0; j < list.Count; j++)
			{
				CutBox box = list[j];
				if (box.Total > 1 && box.Range > num2)
				{
					num2 = box.Range;
					num = j;
				}
			}
			if (num < 0)
			{
				break;
			}
			CutBox cut = list[num];
			int axis = cut.Axis;
			int n = cut.Colors.Length;
			int[] keys = new int[n];
			int[] w = new int[n];
			for (int i = 0; i < n; i++)
			{
				keys[i] = AxisKey(cut.Colors[i], axis);
				w[i] = cut.Weights[i];
			}
			Array.Sort(keys, w);
			// First half takes exactly Total / 2 voxels; a colour on the boundary is shared.
			long half = cut.Total / 2;
			long cum = 0L;
			int k = 0;
			while (cum + w[k] < half)
			{
				cum += w[k];
				k++;
			}
			int firstW = (int)(half - cum);
			int secondW = w[k] - firstW;
			int[] c1 = new int[k + 1];
			int[] w1 = new int[k + 1];
			for (int i = 0; i < k; i++)
			{
				c1[i] = FromAxisKey(keys[i], axis);
				w1[i] = w[i];
			}
			c1[k] = FromAxisKey(keys[k], axis);
			w1[k] = firstW;
			int start2 = (secondW > 0) ? k : (k + 1);
			int[] c2 = new int[n - start2];
			int[] w2 = new int[n - start2];
			for (int i = start2; i < n; i++)
			{
				c2[i - start2] = FromAxisKey(keys[i], axis);
				w2[i - start2] = w[i];
			}
			if (secondW > 0)
			{
				w2[0] = secondW;
			}
			list[num] = new CutBox(c1, w1);
			list.Add(new CutBox(c2, w2));
		}
		int num19 = 1;
		foreach (CutBox item2 in list)
		{
			if (num19 >= 255)
			{
				break;
			}
			if (item2.Total == 0)
			{
				continue;
			}
			long num20 = 0L;
			long num21 = 0L;
			long num22 = 0L;
			for (int i = 0; i < item2.Colors.Length; i++)
			{
				int item3 = item2.Colors[i];
				long wt = item2.Weights[i];
				num20 += ((item3 >> 16) & 0xFF) * wt;
				num21 += ((item3 >> 8) & 0xFF) * wt;
				num22 += (item3 & 0xFF) * wt;
			}
			array[num19] = new byte[4]
			{
				(byte)(num20 / item2.Total),
				(byte)(num21 / item2.Total),
				(byte)(num22 / item2.Total),
				255
			};
			num19++;
		}
		for (int num23 = num19; num23 < 255; num23++)
		{
			array[num23] = null;
		}
		return array;
	}

	/// <summary>Fills empty cells that are not connected to the grid boundary (multi-core, see ParallelGrid).</summary>
	private static long FillInterior(VoxGrid g, byte interiorColor)
	{
		if (g.Dense == null)
		{
			g.Cells = CellFlood.Fill(g.Cells, g.CX, g.CY, g.CZ, interiorColor, out long inside);
			return inside;
		}
		byte[,,] voxels = g.Dense;
		int sx = g.SX, sy = g.SY, sz = g.SZ;
		ulong[] outside = ParallelGrid.FindOutside(new ParallelGrid.ByteGridSolid(voxels), sx, sy, sz, out long plane);
		long filled = 0;
		Parallel.For(0, sx, () => 0L, delegate (int x, ParallelLoopState _, long local)
		{
			ref byte r0 = ref MemoryMarshal.GetArrayDataReference(voxels);
			for (int y = 0; y < sy; y++)
			{
				long gi = ((long)x * sy + y) * sz;
				long oi = x * plane + (long)y * sz;
				for (int z = 0; z < sz; z++)
				{
					ref byte cell = ref Unsafe.Add(ref r0, (nint)(gi + z));
					if (cell == 0 && !ParallelGrid.GetBit(outside, oi + z))
					{
						cell = interiorColor;
						local++;
					}
				}
			}
			return local;
		}, delegate (long local)
		{
			Interlocked.Add(ref filled, local);
		});
		return filled;
	}

	private static float Distance(ObjVec3 a, ObjVec3 b)
	{
		float num = a.X - b.X;
		float num2 = a.Y - b.Y;
		float num3 = a.Z - b.Z;
		return (float)Math.Sqrt(num * num + num2 * num2 + num3 * num3);
	}

	private static Func<string> WatertightNote(bool fillRequested, long interiorFilled, int sx, int sy, int sz)
	{
		if (fillRequested && interiorFilled == 0 && Math.Min(sx, Math.Min(sy, sz)) >= 3)
		{
			return Lang.Live("  ! interior not filled — mesh may not be watertight (result is shell-only).", "  ! внутренность не заполнена — мэш, возможно, не замкнут (получилась только оболочка).");
		}
		return null;
	}
}
