using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// Model thumbnails and rotatable 3D previews.
/// The expensive part (finding surface voxels) is cached per model version; drawing is a small
/// software rasterizer with a depth buffer, so it can run on a worker thread. Only the final
/// texture upload (<see cref="Upload"/>) needs the main thread.
/// </summary>
public static class ModelPreview
{
	/// <summary>Surface voxels of a model in world-voxel coordinates.</summary>
	public sealed class SurfaceModel
	{
		public int Count;

		// Large surfaces use 2-byte offsets from (OX, OY, OZ) if the span fits.
		// Small or unusually wide surfaces use ordinary int arrays.
		private ModelPage<ushort> x16;

		private ModelPage<ushort> y16;

		private ModelPage<ushort> z16;

		private int[] x32;

		private int[] y32;

		private int[] z32;

		private int ox;

		private int oy;

		private int oz;

		/// <summary>Allocates positions for <paramref name="count"/> points lying in [min, max] on each axis.</summary>
		internal void AllocPositions(int count, int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
		{
			ox = minX;
			oy = minY;
			oz = minZ;
			if (count >= 32768 && (long)maxX - minX < 65536 && (long)maxY - minY < 65536 && (long)maxZ - minZ < 65536)
			{
				x16 = new ModelPage<ushort>(count);
				y16 = new ModelPage<ushort>(count);
				z16 = new ModelPage<ushort>(count);
			}
			else
			{
				x32 = new int[count];
				y32 = new int[count];
				z32 = new int[count];
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal void SetPos(int i, int x, int y, int z)
		{
			if (x16 != null)
			{
				x16[i] = (ushort)(x - ox);
				y16[i] = (ushort)(y - oy);
				z16[i] = (ushort)(z - oz);
			}
			else
			{
				x32[i] = x;
				y32[i] = y;
				z32[i] = z;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int GetX(int i)
		{
			return (x16 != null) ? (ox + x16[i]) : x32[i];
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int GetY(int i)
		{
			return (y16 != null) ? (oy + y16[i]) : y32[i];
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int GetZ(int i)
		{
			return (z16 != null) ? (oz + z16[i]) : z32[i];
		}

		public byte[] Mat;

		public byte[] Faces;

		public int MinX;

		public int MinY;

		public int MinZ;

		public int MaxX;

		public int MaxY;

		public int MaxZ;

		public byte[][] Palette;

		public int SourceVersion;

		/// <summary>Edge of one point in voxels: 1 for the full model, 2..16 for coarser levels.</summary>
		public int CellSize = 1;

		/// <summary>
		/// Coarse levels only: for each point, 8 face masks — those of its voxel nearest to a viewer
		/// looking from each octant (index = (+X?1:0) | (+Y?2:0) | (+Z?4:0)). A point that merges the
		/// outer and inner side of a wall is then shaded like the side that is actually in front.
		/// </summary>
		public byte[] OctantFaces;

		/// <summary>
		/// Coarse levels only: for each point, 6 materials, one per face direction in face-bit order
		/// (+X, -X, +Y, -Y, +Z, -Z): the most common material among its voxels that show that face.
		/// A point merging a thin wall then shows the front colour from the front and the back colour
		/// from the back, instead of whichever side has more voxels of one colour.
		/// </summary>
		public byte[] FaceMat;

		internal SurfaceModel[] Lods;

		/// <summary>The block data the surface was made from, for slicing the preview. Not kept alive by the surface.</summary>
		private WeakReference<IReadOnlyDictionary<BlockPos, VoxelBlockData>> blocks;

		internal IReadOnlyDictionary<BlockPos, VoxelBlockData> Blocks
		{
			get => (blocks != null && blocks.TryGetTarget(out var b)) ? b : null;
			set => blocks = new WeakReference<IReadOnlyDictionary<BlockPos, VoxelBlockData>>(value);
		}
	}

	/// <summary>Coarsest level: one point per 16³ block.</summary>
	private const int MaxLodLevel = 4;

	/// <summary>
	/// The model at a coarser level of detail: every 2^level³ group of surface voxels becomes one
	/// point (most common material, all faces). Built once per level and cached on the model.
	/// Big models are drawn from these, so a 300 px preview never touches millions of voxels.
	/// </summary>
	public static SurfaceModel GetLod(SurfaceModel m, int level)
	{
		if (m == null || level <= 0 || (m.CellSize != 1 && m.Lods == null))
		{
			return m;
		}
		level = Math.Min(level, MaxLodLevel);
		lock (m)
		{
			if (m.Lods == null)
			{
				m.Lods = new SurfaceModel[MaxLodLevel + 1];
			}
			if (m.CellSize > 1)
			{
				// Too big for full detail: it starts at a coarser level, with all the levels above it (BuildCoarse).
				return m.Lods[level] ?? m;
			}
			return m.Lods[level] ??= BuildLod(m, level);
		}
	}

	// Keep complete groups of points together. Appending a group never copies
	// earlier groups, even for a very large surface.
	private sealed class LodPart(ScratchBuffers memory)
	{
		private const int Group = 2048;
		private readonly List<ScratchSlice<byte>> chunks = new();
		private ScratchSlice<byte> current;
		public int Count { get; private set; }

		public void Add(int x, int y, int z, byte mat, byte faces, Vector256<int> octant, ReadOnlySpan<byte> materials)
		{
			int i = Count++ & (Group - 1);
			if (i == 0)
			{
				current = memory.Allocate<byte>(Group * 28);
				chunks.Add(current);
			}
			Span<byte> b = current.Span;
			var coords = MemoryMarshal.Cast<byte, int>(b[..(Group * 12)]);
			coords[i * 3] = x;
			coords[i * 3 + 1] = y;
			coords[i * 3 + 2] = z;
			b[Group * 12 + i] = mat;
			b[Group * 13 + i] = faces;
			for (int o = 0; o < 8; o++) b[Group * 14 + i * 8 + o] = (byte)octant[o];
			var side = b.Slice(Group * 22 + i * 6, 6);
			if (materials.IsEmpty) side.Fill(mat);
			else materials.CopyTo(side);
		}

		public void CopyTo(SurfaceModel lod, int offset)
		{
			int left = Count;
			foreach (var chunk in chunks)
			{
				int n = Math.Min(left, Group);
				Span<byte> b = chunk.Span;
				var coords = MemoryMarshal.Cast<byte, int>(b[..(Group * 12)]);
				for (int i = 0; i < n; i++)
					lod.SetPos(offset + i, coords[i * 3], coords[i * 3 + 1], coords[i * 3 + 2]);
				b.Slice(Group * 12, n).CopyTo(lod.Mat.AsSpan(offset));
				b.Slice(Group * 13, n).CopyTo(lod.Faces.AsSpan(offset));
				b.Slice(Group * 14, n * 8).CopyTo(lod.OctantFaces.AsSpan(offset * 8));
				b.Slice(Group * 22, n * 6).CopyTo(lod.FaceMat.AsSpan(offset * 6));
				left -= n;
				offset += n;
			}
		}
	}

	/// <summary>Makes the points of one coarser level out of surface voxels, block by block. One per thread.</summary>
	private sealed class LodBuilder
	{
		public readonly LodPart Part;

		private readonly int s;

		private readonly int cs;

		private readonly int[] keys = new int[4096];

		private readonly byte[] cellFaces;

		// Per cell one number for each of the eight directions the model can be looked at from: how far the
		// foremost voxel lies that way, and its faces.
		private readonly Vector256<int>[] octScore;

		private readonly Vector256<int>[] octFaces;

		/// <summary>How far a voxel lies towards each octant: the sum of these for its three local coordinates.</summary>
		private static readonly Vector256<int>[] Towards = MakeTowards();

		/// <summary>Score of a cell without a voxel.</summary>
		private static readonly Vector256<int> Nothing = Vector256.Create(int.MinValue);

		private static Vector256<int>[] MakeTowards()
		{
			Vector256<int>[] t = new Vector256<int>[48];
			Span<int> v = stackalloc int[8];
			for (int axis = 0; axis < 3; axis++)
			{
				for (int at = 0; at < 16; at++)
				{
					for (int o = 0; o < 8; o++)
					{
						v[o] = ((o >> axis & 1) != 0) ? at : (-at);
					}
					t[axis * 16 + at] = Vector256.Create<int>(v);
				}
			}
			return t;
		}

		private readonly int[] dirCount = new int[6];

		private readonly int[] dirBestCount = new int[6];

		private readonly byte[] dirBestMat = new byte[6];

		public LodBuilder(int level, ScratchBuffers memory)
		{
			Part = new LodPart(memory);
			s = level;
			cs = 16 >> s;
			cellFaces = new byte[cs * cs * cs];
			octScore = new Vector256<int>[cs * cs * cs];
			octFaces = new Vector256<int>[cs * cs * cs];
			Array.Fill(octScore, Nothing);
		}

		/// <summary>The surface voxels of one block (local index, material, faces); the block's corner is (baseX, baseY, baseZ).</summary>
		public void Add(int baseX, int baseY, int baseZ, ReadOnlySpan<ushort> index, ReadOnlySpan<byte> mat, ReadOnlySpan<byte> faces)
		{
			int len = index.Length;
			bool sorted = true;
			for (int k = 0; k < len; k++)
			{
				int lx = index[k] >> 8, ly = (index[k] >> 4) & 15, lz = index[k] & 15;
				int c = (((lx >> s) * cs + (ly >> s)) * cs) + (lz >> s);
				byte f = faces[k];
				// cell | material | face bits: sorting groups each cell's voxels by material.
				keys[k] = (c << 14) | (mat[k] << 6) | (f & 63);
				sorted &= k == 0 || keys[k] >> 6 >= keys[k - 1] >> 6;
				cellFaces[c] |= f;
				// Voxel furthest towards each octant = the one in front for a viewer there; of several, all their faces.
				Vector256<int> score = Towards[lx] + Towards[16 + ly] + Towards[32 + lz];
				ref Vector256<int> best = ref octScore[c];
				ref Vector256<int> shown = ref octFaces[c];
				Vector256<int> its = Vector256.Create((int)f);
				Vector256<int> kept = Vector256.AndNot(shown, Vector256.GreaterThan(score, best));
				shown = kept | (its & Vector256.GreaterThanOrEqual(score, best));
				best = Vector256.Max(score, best);
			}
			if (mat.Slice(0, len).IndexOfAnyExcept(mat[0]) < 0)
			{
				// One colour, as most blocks are: nothing to count, only the cells in their order.
				for (int c = 0; c < cellFaces.Length; c++)
				{
					if (octScore[c] != Nothing)
					{
						Finish(c, baseX, baseY, baseZ, mat[0]);
					}
				}
				return;
			}
			if (!sorted)
			{
				Array.Sort(keys, 0, len);
			}
			int q = 0;
			while (q < len)
			{
				int cell = keys[q] >> 14;
				int bestMat = 0, bestRun = 0;
				Array.Clear(dirBestCount);
				while (q < len && keys[q] >> 14 == cell)
				{
					int key = keys[q] >> 6;
					int runMat = key & 0xFF;
					int runStart = q;
					Array.Clear(dirCount);
					while (q < len && keys[q] >> 6 == key)
					{
						int fb = keys[q] & 63;
						for (int d = 0; d < 6; d++)
						{
							dirCount[d] += (fb >> d) & 1;
						}
						q++;
					}
					if (q - runStart > bestRun)
					{
						bestRun = q - runStart;
						bestMat = runMat;
					}
					for (int d = 0; d < 6; d++)
					{
						if (dirCount[d] > dirBestCount[d])
						{
							dirBestCount[d] = dirCount[d];
							dirBestMat[d] = (byte)runMat;
						}
					}
				}
				for (int d = 0; d < 6; d++)
				{
					if (dirBestCount[d] == 0) dirBestMat[d] = (byte)bestMat;
				}
				Finish(cell, baseX, baseY, baseZ, (byte)bestMat, dirBestMat);
			}
		}

		private void Finish(int cell, int baseX, int baseY, int baseZ, byte material, ReadOnlySpan<byte> materials = default)
		{
			Part.Add(baseX + (cell / (cs * cs) << s), baseY + (cell / cs % cs << s),
				baseZ + (cell % cs << s), material, cellFaces[cell], octFaces[cell], materials);
			cellFaces[cell] = 0;
			octScore[cell] = Nothing;
			octFaces[cell] = default;
		}
	}

	private static SurfaceModel BuildLod(SurfaceModel m, int s)
	{
		int n = m.Count;
		// BuildSurface emits the voxels block by block, so each 16³ block is one contiguous run.
		List<int> starts = new List<int>();
		int pbx = int.MinValue, pby = int.MinValue, pbz = int.MinValue;
		for (int i = 0; i < n; i++)
		{
			int bx = m.GetX(i) >> 4, by = m.GetY(i) >> 4, bz = m.GetZ(i) >> 4;
			if (bx != pbx || by != pby || bz != pbz)
			{
				starts.Add(i);
				pbx = bx;
				pby = by;
				pbz = bz;
			}
		}
		starts.Add(n);
		int runs = starts.Count - 1;
		int parts = Math.Max(1, Math.Min(runs, Environment.ProcessorCount * 4));
		using var memory = new ScratchBuffers();
		LodPart[] results = new LodPart[parts];
		Parallel.For(0, parts, delegate (int p)
		{
			LodBuilder builder = new LodBuilder(s, memory);
			ushort[] index = new ushort[4096];
			int r0 = (int)((long)runs * p / parts);
			int r1 = (int)((long)runs * (p + 1) / parts);
			for (int r = r0; r < r1; r++)
			{
				if ((r & 255) == 0) ModelMemoryWatch.Check();
				int a = starts[r];
				int len = starts[r + 1] - a;
				for (int k = 0; k < len; k++)
				{
					index[k] = (ushort)((m.GetX(a + k) & 15) << 8 | (m.GetY(a + k) & 15) << 4 | (m.GetZ(a + k) & 15));
				}
				builder.Add((m.GetX(a) >> 4) << 4, (m.GetY(a) >> 4) << 4, (m.GetZ(a) >> 4) << 4, index.AsSpan(0, len), m.Mat.AsSpan(a, len), m.Faces.AsSpan(a, len));
			}
			results[p] = builder.Part;
		});
		SurfaceModel lod = JoinParts(results, s, m);
		lod.Palette = m.Palette;
		lod.SourceVersion = m.SourceVersion;
		return lod;
	}

	/// <summary>One level from its parts; the bounds (in voxels) come from <paramref name="m"/>.</summary>
	private static SurfaceModel JoinParts(LodPart[] results, int s, SurfaceModel m)
	{
		int total = 0;
		foreach (LodPart part2 in results)
		{
			total = checked(total + part2.Count);
		}
		SurfaceModel lod = new SurfaceModel
		{
			Count = total,
			Mat = new byte[total],
			Faces = new byte[total],
			OctantFaces = new byte[total * 8],
			FaceMat = new byte[total * 6],
			MinX = m.MinX,
			MinY = m.MinY,
			MinZ = m.MinZ,
			MaxX = m.MaxX,
			MaxY = m.MaxY,
			MaxZ = m.MaxZ,
			CellSize = 1 << s
		};
		// Points snap down to cell corners, never below the 16-block of the minimum.
		lod.AllocPositions(total, FloorDiv(m.MinX, 16) * 16, FloorDiv(m.MinY, 16) * 16, FloorDiv(m.MinZ, 16) * 16, m.MaxX, m.MaxY, m.MaxZ);
		int[] offsets = new int[results.Length];
		for (int p = 1; p < results.Length; p++) offsets[p] = offsets[p - 1] + results[p - 1].Count;
		Parallel.For(0, results.Length, p => results[p].CopyTo(lod, offsets[p]));
		return lod;
	}

	/// <summary>Most surface voxels a preview keeps one by one (the graphics card does not get more either).</summary>
	internal static long MaxFullSurface = 24_000_000;

	/// <summary>
	/// The surface of a model too big for full detail: level <paramref name="level"/> and all coarser ones, made
	/// directly from the blocks. Every single surface voxel of a ball a thousand blocks wide would take gigabytes,
	/// and the preview never shows them.
	/// </summary>
	private static SurfaceModel BuildCoarse(KeyValuePair<BlockPos, VoxelBlockData>[] list, BlockLookup lookup, int level)
	{
		int parts = Math.Max(1, Math.Min(list.Length, Environment.ProcessorCount * 4));
		using var memory = new ScratchBuffers();
		LodPart[][] results = new LodPart[MaxLodLevel + 1][];
		for (int l = level; l <= MaxLodLevel; l++)
		{
			results[l] = new LodPart[parts];
		}
		SurfaceModel bounds = new SurfaceModel
		{
			MinX = int.MaxValue,
			MinY = int.MaxValue,
			MinZ = int.MaxValue,
			MaxX = int.MinValue,
			MaxY = int.MinValue,
			MaxZ = int.MinValue
		};
		Parallel.For(0, parts, delegate (int p)
		{
			LodBuilder[] builders = new LodBuilder[MaxLodLevel + 1];
			for (int l = level; l <= MaxLodLevel; l++)
			{
				builders[l] = new LodBuilder(l, memory);
			}
			VoxelSurface.Scratch scratch = new VoxelSurface.Scratch();
			byte[] mat = new byte[4096];
			int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
			int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
			int end = (int)((long)list.Length * (p + 1) / parts);
			for (int i = (int)((long)list.Length * p / parts); i < end; i++)
			{
				if ((i & 255) == 0) ModelMemoryWatch.Check();
				BlockPos pos = list[i].Key;
				VoxelBlockData data = list[i].Value;
				int n = lookup.Enclosed(pos, data) ? 0 : VoxelSurface.Find(pos, data, lookup, scratch);
				if (n == 0)
				{
					continue;
				}
				int bx = pos.X * 16, by = pos.Y * 16, bz = pos.Z * 16;
				for (int k = 0; k < n; k++)
				{
					int li = scratch.Index[k];
					mat[k] = data.ColourOfSet(li);
					int x = bx + (li >> 8), y = by + ((li >> 4) & 15), z = bz + (li & 15);
					minX = Math.Min(minX, x);
					maxX = Math.Max(maxX, x);
					minY = Math.Min(minY, y);
					maxY = Math.Max(maxY, y);
					minZ = Math.Min(minZ, z);
					maxZ = Math.Max(maxZ, z);
				}
				for (int l = level; l <= MaxLodLevel; l++)
				{
					builders[l].Add(bx, by, bz, scratch.Index.AsSpan(0, n), mat.AsSpan(0, n), scratch.Faces.AsSpan(0, n));
				}
			}
			for (int l = level; l <= MaxLodLevel; l++)
			{
				results[l][p] = builders[l].Part;
			}
			lock (bounds)
			{
				bounds.MinX = Math.Min(bounds.MinX, minX);
				bounds.MinY = Math.Min(bounds.MinY, minY);
				bounds.MinZ = Math.Min(bounds.MinZ, minZ);
				bounds.MaxX = Math.Max(bounds.MaxX, maxX);
				bounds.MaxY = Math.Max(bounds.MaxY, maxY);
				bounds.MaxZ = Math.Max(bounds.MaxZ, maxZ);
			}
		});
		SurfaceModel[] lods = new SurfaceModel[MaxLodLevel + 1];
		for (int l = level; l <= MaxLodLevel; l++)
		{
			lods[l] = JoinParts(results[l], l, bounds);
			results[l] = null;
		}
		lods[level].Lods = lods;
		return lods[level];
	}

	private static int FloorDiv(int a, int b)
	{
		return (a >= 0) ? (a / b) : (-((-a + b - 1) / b));
	}

	private static readonly ConditionalWeakTable<VoxelsStorage, SurfaceModel> cache = new ConditionalWeakTable<VoxelsStorage, SurfaceModel>();

	/// <summary>One lock per storage, so jobs that want the same surface at once wait for one build instead of each making its own.</summary>
	private static readonly ConditionalWeakTable<VoxelsStorage, object> gates = new ConditionalWeakTable<VoxelsStorage, object>();

	/// <summary>
	/// Lets the storage's surface go: up to a few hundred MB for a big model, held as long as the storage.
	/// It is built again if a preview asks for it.
	/// </summary>
	public static void Forget(VoxelsStorage storage)
	{
		lock (cache)
		{
			cache.Remove(storage);
		}
	}

	/// <summary>Surface of the storage's current model, cached until the model changes. Thread-safe.</summary>
	public static SurfaceModel GetSurface(VoxelsStorage storage)
	{
		if (storage == null)
		{
			return null;
		}
		lock (gates.GetValue(storage, _ => new object()))
		{
			return CachedSurface(storage);
		}
	}

	private static SurfaceModel CachedSurface(VoxelsStorage storage)
	{
		storage.EnsureModel();
		int modelVersion = storage.ModelVersion;
		lock (cache)
		{
			if (cache.TryGetValue(storage, out var value) && value.SourceVersion == modelVersion)
			{
				return value;
			}
		}
		IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks = storage.GetVoxelBlocksReadOnly();
		SurfaceModel surfaceModel = BuildSurface(blocks);
		if (surfaceModel == null)
		{
			return null;
		}
		surfaceModel.Palette = storage.Palette;
		surfaceModel.Blocks = blocks;
		surfaceModel.SourceVersion = modelVersion;
		if (surfaceModel.CellSize > 1)
		{
			foreach (SurfaceModel lod in surfaceModel.Lods)
			{
				if (lod != null)
				{
					lod.Palette = storage.Palette;
					lod.SourceVersion = modelVersion;
				}
			}
		}
		lock (cache)
		{
			cache.AddOrUpdate(storage, surfaceModel);
		}
		return surfaceModel;
	}

	private static SurfaceModel BuildSurface(IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks)
	{
		if (blocks == null || blocks.Count == 0)
		{
			return null;
		}
		KeyValuePair<BlockPos, VoxelBlockData>[] shown = BlockLookup.Surface(blocks, out BlockLookup lookup);
		if (shown.Length * 4096L > MaxFullSurface)
		{
			double size = VoxelSurface.Estimate(shown, lookup);
			int level = 0;
			while (level < MaxLodLevel && size > MaxFullSurface)
			{
				level++;
				// A level joins about four points of a surface into one; the first one fewer, as coarse cells also
				// hold the voxels just behind the steps of a slope.
				size /= (level == 1) ? 2.8 : 4.0;
			}
			if (level > 0)
			{
				return BuildCoarse(shown, lookup, level);
			}
		}
		using var memory = new ScratchBuffers(1 << 20);
		List<VoxelSurface.BlockFaces> list = VoxelSurface.Compute(shown, lookup, memory);
		int num = 0;
		foreach (VoxelSurface.BlockFaces item in list)
		{
			num += item.SurfaceCount;
		}
		if (num == 0)
		{
			return null;
		}
		int bx0 = int.MaxValue, by0 = int.MaxValue, bz0 = int.MaxValue;
		int bx1 = int.MinValue, by1 = int.MinValue, bz1 = int.MinValue;
		foreach (VoxelSurface.BlockFaces item in list)
		{
			bx0 = Math.Min(bx0, item.Pos.X);
			by0 = Math.Min(by0, item.Pos.Y);
			bz0 = Math.Min(bz0, item.Pos.Z);
			bx1 = Math.Max(bx1, item.Pos.X);
			by1 = Math.Max(by1, item.Pos.Y);
			bz1 = Math.Max(bz1, item.Pos.Z);
		}
		SurfaceModel surfaceModel = new SurfaceModel
		{
			Count = num,
			Mat = new byte[num],
			Faces = new byte[num],
			MinX = int.MaxValue,
			MinY = int.MaxValue,
			MinZ = int.MaxValue,
			MaxX = int.MinValue,
			MaxY = int.MinValue,
			MaxZ = int.MinValue
		};
		// Coarser levels snap points down to their 16-block, so the origin is a block corner too.
		surfaceModel.AllocPositions(num, bx0 * 16, by0 * 16, bz0 * 16, bx1 * 16 + 15, by1 * 16 + 15, bz1 * 16 + 15);
		// Each block writes its points at a precomputed offset, so blocks are copied in parallel
		// and the point order stays the same (block by block).
		int[] offsets = new int[list.Count];
		int off = 0;
		for (int b = 0; b < list.Count; b++)
		{
			offsets[b] = off;
			off += list[b].SurfaceCount;
		}
		object gate = new object();
		ParallelGrid.ForRanges(list.Count, 64, delegate (int from, int to)
		{
			int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
			int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
			for (int bi = from; bi < to; bi++)
			{
				if ((bi & 255) == 0) ModelMemoryWatch.Check();
				VoxelSurface.BlockFaces item2 = list[bi];
				int num2 = offsets[bi];
				int num3 = item2.Pos.X * 16;
				int num4 = item2.Pos.Y * 16;
				int num5 = item2.Pos.Z * 16;
				var index = item2.Index.Span;
				var faces = item2.Faces.Span;
				VoxelBlockData data = item2.Data;
				for (int s = 0; s < item2.SurfaceCount; s++)
				{
					int li = index[s];
					int num6 = num3 + (li >> 8);
					int num7 = num4 + ((li >> 4) & 15);
					int num8 = num5 + (li & 15);
					surfaceModel.SetPos(num2, num6, num7, num8);
					surfaceModel.Mat[num2] = data.ColourOfSet(li);
					surfaceModel.Faces[num2] = faces[s];
					num2++;
					if (num6 < minX) minX = num6;
					if (num6 > maxX) maxX = num6;
					if (num7 < minY) minY = num7;
					if (num7 > maxY) maxY = num7;
					if (num8 < minZ) minZ = num8;
					if (num8 > maxZ) maxZ = num8;
				}
			}
			lock (gate)
			{
				surfaceModel.MinX = Math.Min(surfaceModel.MinX, minX);
				surfaceModel.MinY = Math.Min(surfaceModel.MinY, minY);
				surfaceModel.MinZ = Math.Min(surfaceModel.MinZ, minZ);
				surfaceModel.MaxX = Math.Max(surfaceModel.MaxX, maxX);
				surfaceModel.MaxY = Math.Max(surfaceModel.MaxY, maxY);
				surfaceModel.MaxZ = Math.Max(surfaceModel.MaxZ, maxZ);
			}
		});
		return surfaceModel;
	}

	// ------------------------------------------------------------------ public sync API (main thread)

	public static LoadedTexture CreatePreviewTexture(ICoreClientAPI capi, VoxelsStorage storage, int texSize = 100)
	{
		try
		{
			return Upload(capi, RenderFlat(GetSurface(storage), texSize));
		}
		catch
		{
			return null;
		}
	}

	public static LoadedTexture CreatePreviewTexture3D(ICoreClientAPI capi, VoxelsStorage storage, int texSize, double yaw, double pitch, byte[][] paletteOverride)
	{
		try
		{
			return Upload(capi, Render3D(GetSurface(storage), texSize, yaw, pitch, paletteOverride));
		}
		catch
		{
			return null;
		}
	}

	public static LoadedTexture CreatePreviewTexture3D(ICoreClientAPI capi, VoxelsStorage storage, int texSize, double yaw, double pitch)
	{
		return CreatePreviewTexture3D(capi, storage, texSize, yaw, pitch, null);
	}

	/// <summary>Uploads a rendered surface as a GUI texture and disposes the surface. Main thread only.</summary>
	public static LoadedTexture Upload(ICoreClientAPI capi, ImageSurface surface)
	{
		if (surface == null)
		{
			return null;
		}
		try
		{
			LoadedTexture intoTexture = new LoadedTexture(capi);
			capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: true, ref intoTexture);
			return intoTexture;
		}
		finally
		{
			surface.Dispose();
		}
	}

	// ------------------------------------------------------------------ rendering (any thread)

	/// <summary>Front view thumbnail (looks along the shorter horizontal axis).</summary>
	public static ImageSurface RenderFlat(SurfaceModel m, int texSize = 100, byte[][] paletteOverride = null)
	{
		if (m == null || m.Count == 0)
		{
			return null;
		}
		// Coarsest level that still leaves at least texSize cells across: finer detail can't show.
		int maxDim = Math.Max(m.MaxX - m.MinX, Math.Max(m.MaxY - m.MinY, m.MaxZ - m.MinZ)) + 1;
		int level = 0;
		while (level < MaxLodLevel && maxDim >> level + 1 >= texSize)
		{
			level++;
		}
		m = GetLod(m, level);
		int cell = m.CellSize;
		int gx0 = FloorDiv(m.MinX, cell);
		int gy0 = FloorDiv(m.MinY, cell);
		int gz0 = FloorDiv(m.MinZ, cell);
		int num = FloorDiv(m.MaxX, cell) - gx0 + 1;
		int num2 = FloorDiv(m.MaxY, cell) - gy0 + 1;
		int num3 = FloorDiv(m.MaxZ, cell) - gz0 + 1;
		bool flag = num3 > num;
		int num4 = (flag ? num3 : num);
		int num5 = (flag ? num : num3);
		long num6 = (long)num4 * (long)num2;
		if (num6 > 20000000)
		{
			return null;
		}
		using var raster = new ScratchBuffers(65536);
		var array = raster.Allocate<int>((int)num6).Span;
		var array2 = raster.Allocate<byte>((int)num6).Span;
		array.Fill(int.MaxValue);
		// Seen from the positive side (+X or +Z), like the 3D previews: pictures (pixel art, walls copied
		// from the world) read the right way from there. Coarse points: the colour of the side facing the viewer.
		byte[] faceMat = m.FaceMat;
		int viewDir = flag ? 0 : 4;
		for (int j = 0; j < m.Count; j++)
		{
			int num7 = FloorDiv(m.GetX(j), cell) - gx0;
			int num8 = FloorDiv(m.GetY(j), cell) - gy0;
			int num9 = FloorDiv(m.GetZ(j), cell) - gz0;
			// Seen from +X, +Z is on the left; seen from +Z, +X is on the right (right-handed world).
			int num10 = (flag ? (num4 - 1 - num9) : num7);
			// Depth: smaller is nearer the viewer.
			int num11 = (flag ? (num - 1 - num7) : (num3 - 1 - num9));
			int num12 = num10 * num2 + num8;
			if (num11 < array[num12])
			{
				array[num12] = num11;
				array2[num12] = (faceMat != null) ? faceMat[j * 6 + viewDir] : m.Mat[j];
			}
		}
		int[] array3 = new int[texSize * texSize];
		float val = (float)texSize / (float)num4;
		float val2 = (float)texSize / (float)num2;
		float num13 = Math.Min(val, val2) * 0.9f;
		float num14 = ((float)texSize - (float)num4 * num13) / 2f;
		float num15 = ((float)texSize - (float)num2 * num13) / 2f;
		byte[][] palette = m.Palette;
		for (int k = 0; k < num4; k++)
		{
			for (int l = 0; l < num2; l++)
			{
				int num16 = k * num2 + l;
				if (array[num16] == int.MaxValue)
				{
					continue;
				}
				int num17 = array[num16];
				byte b = array2[num16];
				double num18 = 0.6;
				double num19 = 0.6;
				double num20 = 0.6;
				// Assigned materials show their block colour, like the 3D preview.
				byte[] pc = (paletteOverride != null && b < paletteOverride.Length) ? paletteOverride[b] : null;
				if (pc == null && palette != null && b < palette.Length)
				{
					pc = palette[b];
				}
				if (pc != null)
				{
					num18 = (double)(int)pc[0] / 255.0;
					num19 = (double)(int)pc[1] / 255.0;
					num20 = (double)(int)pc[2] / 255.0;
				}
				double num21 = 1.0 - (double)num17 / (double)Math.Max(1, num5) * 0.5;
				num18 *= num21;
				num19 *= num21;
				num20 *= num21;
				bool flag2 = k > 0 && array[num16 - num2] != int.MaxValue;
				bool flag3 = k < num4 - 1 && array[num16 + num2] != int.MaxValue;
				bool flag4 = l > 0 && array[num16 - 1] != int.MaxValue;
				bool flag5 = l < num2 - 1 && array[num16 + 1] != int.MaxValue;
				int num22 = (flag2 ? 1 : 0) + (flag3 ? 1 : 0) + (flag4 ? 1 : 0) + (flag5 ? 1 : 0);
				if (num22 < 4)
				{
					double num23 = 0.85 + 0.15 * ((double)num22 / 4.0);
					num18 *= num23;
					num19 *= num23;
					num20 *= num23;
				}
				int color = Pixel(num18, num19, num20);
				double x = num14 + (float)k * num13;
				double y = num15 + (float)(num2 - 1 - l) * num13;
				double num24 = Math.Max(num13, 1f);
				FillRect(array3, texSize, x, y, num24, num24, color, null, 0f);
			}
		}
		return ToSurface(array3, texSize);
	}

	/// <summary>Rotatable 3D view. Matches the look of the old Cairo renderer.</summary>
	/// <param name="hide">Palette indices left out of the drawing (a quick look while the model is rebuilt without them).</param>
	public static ImageSurface Render3D(SurfaceModel m, int texSize, double yaw, double pitch, byte[][] paletteOverride, bool[] hide = null)
	{
		if (m == null || m.Count == 0)
		{
			return null;
		}
		double cosY = Math.Cos(yaw);
		double sinY = Math.Sin(yaw);
		double cosP = Math.Cos(pitch);
		double sinP = Math.Sin(pitch);
		double cx = (double)(m.MinX + m.MaxX) * 0.5;
		double cy = (double)(m.MinY + m.MaxY) * 0.5;
		double cz = (double)(m.MinZ + m.MaxZ) * 0.5;

		// Pick the level of detail from the projected bounding box: a point should cover about
		// one pixel. Smaller points would only overdraw each other.
		double boxW = 0.0, boxH = 0.0;
		for (int corner = 0; corner < 8; corner++)
		{
			double ox = (((corner & 1) != 0) ? (m.MaxX + 1) : m.MinX) - cx;
			double oy = (((corner & 2) != 0) ? (m.MaxY + 1) : m.MinY) - cy;
			double oz = (((corner & 4) != 0) ? (m.MaxZ + 1) : m.MinZ) - cz;
			double sx = oz * sinY - ox * cosY;
			double rz = ox * sinY + oz * cosY;
			double sy = oy * cosP - rz * sinP;
			boxW = Math.Max(boxW, Math.Abs(sx) * 2.0);
			boxH = Math.Max(boxH, Math.Abs(sy) * 2.0);
		}
		double approxScale = Math.Min(texSize / Math.Max(1.0, boxW), texSize / Math.Max(1.0, boxH)) * 0.88;
		int level = 0;
		while (level < MaxLodLevel && approxScale * (1 << level + 1) <= 1.0)
		{
			level++;
		}
		SurfaceModel d = GetLod(m, level);
		int count = d.Count;
		double half = (d.CellSize - 1) * 0.5;

		// Pass 1: rotate, collect screen bounds.
		float fcosY = (float)cosY, fsinY = (float)sinY, fcosP = (float)cosP, fsinP = (float)sinP;
		float ocx = (float)(cx - half), ocy = (float)(cy - half), ocz = (float)(cz - half);
		using var projected = new ScratchBuffers(65536);
		Span<float> px = projected.Allocate<float>(count).Span;
		Span<float> py = projected.Allocate<float>(count).Span;
		Span<float> pz = projected.Allocate<float>(count).Span;
		float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
		for (int i = 0; i < count; i++)
		{
			if ((i & 4095) == 0) ModelMemoryWatch.Check();
			float x = d.GetX(i) - ocx;
			float y = d.GetY(i) - ocy;
			float z = d.GetZ(i) - ocz;
			// The world is right-handed: seen from -Z with Y up, +X is on the LEFT.
			// (x * cos - z * sin) would show the model mirrored.
			float sx = z * fsinY - x * fcosY;
			float rz = x * fsinY + z * fcosY;
			float sy = -(y * fcosP - rz * fsinP);
			float depth = y * fsinP + rz * fcosP;
			px[i] = sx;
			py[i] = sy;
			pz[i] = depth;
			if (sx < minX) minX = sx;
			if (sx > maxX) maxX = sx;
			if (sy < minY) minY = sy;
			if (sy > maxY) maxY = sy;
			if (depth < minZ) minZ = depth;
			if (depth > maxZ) maxZ = depth;
		}
		// Same framing as before: fit the drawn points, not the box, with a 12 % margin.
		double scale = Math.Min(texSize / Math.Max(1.0, maxX - minX + d.CellSize - 1), texSize / Math.Max(1.0, maxY - minY + d.CellSize - 1)) * 0.88;
		double splat = scale * d.CellSize + 1.1;
		double offX = texSize * 0.5 - (minX + maxX) * 0.5 * scale - scale * d.CellSize * 0.5;
		double offY = texSize * 0.5 - (minY + maxY) * 0.5 * scale - scale * d.CellSize * 0.5;
		double depthRange = Math.Max(1E-06, maxZ - minZ);

		// Face brightness depends only on the face mask and the view: 64 entries per frame.
		double up = cosP;
		double frontZ = sinY * sinP + cosY * cosP;
		float[] faceShade = new float[64];
		for (int f = 0; f < 64; f++)
		{
			faceShade[f] = (float)(((f & 4) != 0 && up > 0.15) ? 1.25 : ((((f & 0x10) == 0 || !(frontZ > 0.2)) && ((f & 0x20) == 0 || !(-frontZ > 0.2))) ? (((f & 1) == 0 && (f & 2) == 0) ? 0.75 : 0.9) : 1.05));
		}
		// Material colours resolved once instead of per voxel.
		float[] matR = new float[256], matG = new float[256], matB = new float[256];
		byte[][] palette = m.Palette;
		for (int mi = 0; mi < 256; mi++)
		{
			byte[] c = null;
			if (paletteOverride != null && mi < paletteOverride.Length)
			{
				c = paletteOverride[mi];
			}
			if (c == null && palette != null && mi < palette.Length)
			{
				c = palette[mi];
			}
			matR[mi] = (c != null) ? (c[0] / 255f) : 0.6f;
			matG[mi] = (c != null) ? (c[1] / 255f) : 0.6f;
			matB[mi] = (c != null) ? (c[2] / 255f) : 0.6f;
		}

		// A coarse point mixes several voxels (e.g. the outer and inner side of a wall): shade it
		// like its voxel nearest to the viewer, as the full-detail drawing would show.
		byte[] octant = d.OctantFaces;
		int oct = 0;
		if (octant != null)
		{
			// direction towards the viewer (smaller depth is closer)
			oct = ((-sinY * cosP > 0.0) ? 1 : 0) | ((-sinP > 0.0) ? 2 : 0) | ((-cosY * cosP > 0.0) ? 4 : 0);
		}
		// Coarse points carry a colour per side: use the visible side that faces the viewer most.
		byte[] faceMat = d.FaceMat;
		int[] dirOrder = null;
		if (faceMat != null)
		{
			double tx = -sinY * cosP, ty = -sinP, tz = -cosY * cosP;
			double[] dot = { tx, -tx, ty, -ty, tz, -tz };
			dirOrder = new int[] { 0, 1, 2, 3, 4, 5 };
			Array.Sort(dirOrder, (a, b) => dot[b].CompareTo(dot[a]));
		}

		// Pass 2: splat with a depth buffer.
		int[] pixels = new int[texSize * texSize];
		float[] zbuf = new float[texSize * texSize];
		Array.Fill(zbuf, float.MaxValue);
		for (int k = 0; k < count; k++)
		{
			if ((k & 4095) == 0) ModelMemoryWatch.Check();
			int faces = ((octant != null) ? octant[k * 8 + oct] : d.Faces[k]) & 63;
			byte mat = d.Mat[k];
			if (dirOrder != null)
			{
				int dir = dirOrder[0];
				for (int oi = 0; oi < 6; oi++)
				{
					if (((faces >> dirOrder[oi]) & 1) != 0)
					{
						dir = dirOrder[oi];
						break;
					}
				}
				mat = faceMat[k * 6 + dir];
			}
			if (hide != null && hide[mat])
			{
				continue;
			}
			float shade = faceShade[faces] * (float)(1.0 - (pz[k] - minZ) / depthRange * 0.25);
			int color = Pixel(Math.Min(1f, matR[mat] * shade), Math.Min(1f, matG[mat] * shade), Math.Min(1f, matB[mat] * shade));
			FillRect(pixels, texSize, offX + px[k] * scale, offY + py[k] * scale, splat, splat, color, zbuf, pz[k]);
		}
		return ToSurface(pixels, texSize);
	}

	private static int Pixel(double r, double g, double b)
	{
		int num = (int)Math.Round(Math.Clamp(r, 0.0, 1.0) * 255.0);
		int num2 = (int)Math.Round(Math.Clamp(g, 0.0, 1.0) * 255.0);
		int num3 = (int)Math.Round(Math.Clamp(b, 0.0, 1.0) * 255.0);
		return (-16777216) | (num << 16) | (num2 << 8) | num3;
	}

	private static void FillRect(int[] pixels, int size, double x, double y, double w, double h, int color, float[] depth, float d)
	{
		int num = Math.Max(0, (int)Math.Floor(x));
		int num2 = Math.Max(0, (int)Math.Floor(y));
		int num3 = Math.Min(size, (int)Math.Ceiling(x + w));
		int num4 = Math.Min(size, (int)Math.Ceiling(y + h));
		if (num3 <= num)
		{
			num3 = Math.Min(size, num + 1);
		}
		if (num4 <= num2)
		{
			num4 = Math.Min(size, num2 + 1);
		}
		for (int i = num2; i < num4; i++)
		{
			int num5 = i * size;
			for (int j = num; j < num3; j++)
			{
				int num6 = num5 + j;
				if (depth == null)
				{
					pixels[num6] = color;
				}
				else if (d <= depth[num6])
				{
					depth[num6] = d;
					pixels[num6] = color;
				}
			}
		}
	}

	/// <summary>A flat picture (0xAARRGGBB, row 0 = top) fitted into a square, pixels kept sharp.</summary>
	public static ImageSurface RenderImage(uint[] image, int w, int h, int texSize)
	{
		if (image == null || w <= 0 || h <= 0)
		{
			return null;
		}
		int[] pixels = new int[texSize * texSize];
		double scale = Math.Min((double)texSize / w, (double)texSize / h) * 0.94;
		int dw = Math.Max(1, (int)(w * scale)), dh = Math.Max(1, (int)(h * scale));
		int ox = (texSize - dw) / 2, oy = (texSize - dh) / 2;
		for (int y = 0; y < dh; y++)
		{
			int sy = Math.Min(h - 1, (int)(y / scale));
			for (int x = 0; x < dw; x++)
			{
				int sx = Math.Min(w - 1, (int)(x / scale));
				uint c = image[sy * w + sx];
				if ((c >> 24) != 0)
				{
					pixels[(oy + y) * texSize + ox + x] = (int)c;
				}
			}
		}
		return ToSurface(pixels, texSize);
	}

	private static ImageSurface ToSurface(int[] pixels, int size)
	{
		ImageSurface imageSurface = new ImageSurface(Format.Argb32, size, size);
		imageSurface.Flush();
		int stride = imageSurface.Stride;
		IntPtr dataPtr = imageSurface.DataPtr;
		for (int i = 0; i < size; i++)
		{
			Marshal.Copy(pixels, i * size, dataPtr + i * stride, size);
		}
		imageSurface.MarkDirty();
		return imageSurface;
	}
}
