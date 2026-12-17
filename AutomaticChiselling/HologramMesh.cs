using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// The hologram's faces, worked out on a worker thread. A face is 8 bytes (position, size, direction); the
/// vertex shader (<see cref="HologramShader"/>) makes the two triangles of it. A face used to be four full
/// vertices and six indices: 136 bytes on the graphics card and twice that in memory while it was made.
/// </summary>
internal sealed class HologramMesh
{
	/// <summary>
	/// One number per face, in cells from the hologram origin:
	/// x | y &lt;&lt; 16 | z &lt;&lt; 32 | (w - 1) &lt;&lt; 48 | (h - 1) &lt;&lt; 52 | direction &lt;&lt; 56.
	/// w and h run along y and z for ±X faces, x and z for ±Y, x and y for ±Z.
	/// Laid out one face plane after another (direction, then position along its axis), so the planes can be
	/// drawn far to near without touching the buffer.
	/// </summary>
	public ulong[] Quads;

	public int OriginX;

	public int OriginY;

	public int OriginZ;

	public float HeightBlocks;

	/// <summary>Edge of a cell in voxels: 1 at full detail, up to 16.</summary>
	public int CellSize;

	public FacePlanes Planes;

	public sealed class FacePlanes
	{
		public int Count;

		public byte[] Axis;

		/// <summary>Plane position along its axis, in voxels from the hologram origin.</summary>
		public int[] Plane;

		/// <summary>First vertex of the plane and how many it has (six per face).</summary>
		public int[] FirstVertex;

		public int[] VertexCount;
	}

	/// <summary>
	/// Big models are drawn from coarser cells, so the hologram stays at a few million faces. A cell is solid
	/// when any of its voxels is.
	/// </summary>
	private const long FaceBudget = 3000000L;

	private static readonly int[] DX = new int[6] { 1, -1, 0, 0, 0, 0 };

	private static readonly int[] DY = new int[6] { 0, 0, 1, -1, 0, 0 };

	private static readonly int[] DZ = new int[6] { 0, 0, 0, 0, 1, -1 };

	/// <summary>Per-thread arrays for one block.</summary>
	private sealed class Scratch
	{
		/// <summary>Cells of the block and of its ±X, ±Y neighbours' nearest layers: bits along z, at (x + 1) * 18 + y + 1.</summary>
		public readonly int[] Rows = new int[18 * 18];

		/// <summary>Bit y of entry x: the ±Z neighbour's cell next to the block is solid.</summary>
		public readonly int[] Front = new int[16];

		public readonly int[] Back = new int[16];

		/// <summary>Uncovered cells of 16 slices, 16 rows each.</summary>
		public readonly int[] Mask = new int[16 * 16];

		public readonly VoxelBlockData[] Neighbours = new VoxelBlockData[6];

		public readonly List<ulong> Quads = new List<ulong>();
	}

	/// <summary>
	/// Faces of the storage's current placement (its block data is computed first when needed). Null when there is
	/// nothing to show, or when <paramref name="cancelled"/> became true meanwhile.
	/// </summary>
	/// <param name="maxFaces">The most faces the graphics card can read from one buffer.</param>
	public static HologramMesh Build(VoxelsStorage storage, WorkProgress progress, long maxFaces, Func<bool> cancelled)
	{
		if (cancelled())
		{
			return null;
		}
		bool compute = !storage.IsModelReady;
		if (compute)
		{
			// New placement or rotation: the block data is rebuilt first (first half of the bar).
			progress.Stage(0f, 0.5f);
			storage.Progress = progress;
			storage.EnsureModel();
		}
		progress.Stage(compute ? 0.5f : 0f, 1f);
		IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks = storage.GetVoxelBlocksReadOnly();
		if (blocks == null || blocks.Count == 0 || cancelled())
		{
			return null;
		}
		int ox = int.MaxValue, oy = int.MaxValue, oz = int.MaxValue;
		int mx = int.MinValue, my = int.MinValue, mz = int.MinValue;
		KeyValuePair<BlockPos, VoxelBlockData>[] list = BlockLookup.Surface(blocks, out BlockLookup index);
		foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in list)
		{
			BlockPos p = kv.Key;
			ox = Math.Min(ox, p.X);
			oy = Math.Min(oy, p.Y);
			oz = Math.Min(oz, p.Z);
			mx = Math.Max(mx, p.X);
			my = Math.Max(my, p.Y);
			mz = Math.Max(mz, p.Z);
		}
		int[] spans = new int[3] { mx - ox + 1, my - oy + 1, mz - oz + 1 };
		int f = PickCellSize(list, index);
		// Positions are 16-bit numbers of cells.
		while (f < 16 && (long)Math.Max(spans[0], Math.Max(spans[1], spans[2])) * (16 / f) > 65536)
		{
			f *= 2;
		}
		ulong[][] perBlock;
		long total;
		while (true)
		{
			perBlock = BlockFaces(list, index, f, ox, oy, oz, progress, cancelled, out total);
			if (perBlock == null || total == 0)
			{
				return null;
			}
			if (total <= maxFaces && total <= int.MaxValue / 6)
			{
				break;
			}
			if (f >= 16)
			{
				return null;
			}
			f *= 2;
		}
		HologramMesh mesh = new HologramMesh
		{
			OriginX = ox,
			OriginY = oy,
			OriginZ = oz,
			HeightBlocks = Math.Max(1f, spans[1]),
			CellSize = f
		};
		mesh.LayOut(perBlock, (int)total, spans);
		progress.Report(0.99f);
		return cancelled() ? null : mesh;
	}

	/// <summary>
	/// Full-detail face count is estimated from a sample of about 1500 blocks; each coarser level
	/// divides it by about 4.
	/// </summary>
	private static int PickCellSize(KeyValuePair<BlockPos, VoxelBlockData>[] list, BlockLookup index)
	{
		if (list.Length * 64L <= FaceBudget)
		{
			return 1;
		}
		int step = Math.Max(1, list.Length / 1500);
		int samples = 0;
		long faces = 0;
		Scratch s = new Scratch();
		for (int i = 0; i < list.Length; i += step)
		{
			s.Quads.Clear();
			Greedy(list[i].Key, list[i].Value, index, 1, 0, 0, 0, s);
			faces += s.Quads.Count;
			samples++;
		}
		double estimate = (double)faces / Math.Max(1, samples) * list.Length;
		int f = 1;
		while (f < 8 && estimate / (f * f) > FaceBudget)
		{
			f *= 2;
		}
		return f;
	}

	/// <summary>The faces of every block (null = none). Returns null when cancelled.</summary>
	private static ulong[][] BlockFaces(KeyValuePair<BlockPos, VoxelBlockData>[] list, BlockLookup index, int f, int ox, int oy, int oz, WorkProgress progress, Func<bool> cancelled, out long total)
	{
		int n = 16 / f;
		ulong[][] perBlock = new ulong[list.Length][];
		int done = 0;
		long sum = 0;
		bool stopped = false;
		Parallel.For(0, list.Length, () => new Scratch(), delegate (int i, ParallelLoopState state, Scratch s)
		{
			BlockPos p = list[i].Key;
			s.Quads.Clear();
			Greedy(p, list[i].Value, index, f, (p.X - ox) * n, (p.Y - oy) * n, (p.Z - oz) * n, s);
			if (s.Quads.Count > 0)
			{
				perBlock[i] = s.Quads.ToArray();
				Interlocked.Add(ref sum, s.Quads.Count);
			}
			int d = Interlocked.Increment(ref done);
			if ((d & 255) == 0)
			{
				progress.Report(0.9f * d / list.Length);
				if (cancelled())
				{
					Volatile.Write(ref stopped, true);
					state.Stop();
				}
			}
			return s;
		}, delegate
		{
		});
		total = sum;
		return stopped ? null : perBlock;
	}

	/// <summary>The cells (x, y, 0..n-1) of a block as bits: a cell is f³ voxels, solid when any of them is.</summary>
	private static int CellRow(VoxelBlockData d, int x, int y, int f)
	{
		if (f == 1)
		{
			return (int)d.Row(x, y);
		}
		uint any = 0;
		for (int i = 0; i < f; i++)
		{
			for (int j = 0; j < f; j++)
			{
				any |= d.Row(x * f + i, y * f + j);
			}
		}
		int row = 0;
		uint cell = (1u << f) - 1;
		for (int z = 0; z * f < 16; z++)
		{
			if ((any >> (z * f) & cell) != 0)
			{
				row |= 1 << z;
			}
		}
		return row;
	}

	/// <summary>
	/// Exposed faces of one block's cells, greedily merged per direction and slice. (bx, by, bz) is the block's
	/// corner in cells from the hologram origin.
	/// </summary>
	private static void Greedy(BlockPos p, VoxelBlockData data, BlockLookup index, int f, int bx, int by, int bz, Scratch s)
	{
		VoxelBlockData[] nb = s.Neighbours;
		bool enclosed = data.VoxelCount == 4096;
		for (int d = 0; d < 6; d++)
		{
			nb[d] = index.At(p.X + DX[d], p.Y + DY[d], p.Z + DZ[d]);
			enclosed &= nb[d] != null && nb[d].VoxelCount == 4096;
		}
		if (enclosed)
		{
			return;     // most of a solid model: a full block between six full ones shows nothing
		}
		int n = 16 / f;
		const int R = 18;
		int[] rows = s.Rows;
		for (int x = 0; x < n; x++)
		{
			int front = 0, back = 0;
			for (int y = 0; y < n; y++)
			{
				rows[(x + 1) * R + y + 1] = CellRow(data, x, y, f);
				front |= ((nb[4] != null) ? (CellRow(nb[4], x, y, f) & 1) : 0) << y;
				back |= ((nb[5] != null) ? (CellRow(nb[5], x, y, f) >> (n - 1) & 1) : 0) << y;
			}
			s.Front[x] = front;
			s.Back[x] = back;
		}
		for (int k = 0; k < n; k++)
		{
			rows[(n + 1) * R + k + 1] = (nb[0] != null) ? CellRow(nb[0], 0, k, f) : 0;
			rows[k + 1] = (nb[1] != null) ? CellRow(nb[1], n - 1, k, f) : 0;
			rows[(k + 1) * R + n + 1] = (nb[2] != null) ? CellRow(nb[2], k, 0, f) : 0;
			rows[(k + 1) * R] = (nb[3] != null) ? CellRow(nb[3], k, n - 1, f) : 0;
		}
		int[] mask = s.Mask;
		for (int dir = 0; dir < 6; dir++)
		{
			int axis = dir >> 1;
			bool up = (dir & 1) == 0;
			int any = 0;
			if (axis == 2)
			{
				// Slices along z: rows are x, bits are y.
				Array.Clear(mask, 0, n * 16);
				for (int x = 0; x < n; x++)
				{
					int edge = up ? s.Front[x] : s.Back[x];
					for (int y = 0; y < n; y++)
					{
						int own = rows[(x + 1) * R + y + 1];
						int other = up ? ((own >> 1) | ((edge >> y & 1) << (n - 1))) : ((own << 1) | (edge >> y & 1));
						int open = own & ~other;
						any |= open;
						while (open != 0)
						{
							int z = BitOperations.TrailingZeroCount(open);
							open &= open - 1;
							mask[z * 16 + x] |= 1 << y;
						}
					}
				}
			}
			else
			{
				// Slices along x (rows are y) or along y (rows are x); bits are z.
				int next = ((axis == 0) ? R : 1) * (up ? 1 : -1);
				for (int j = 0; j < n; j++)
				{
					for (int k = 0; k < n; k++)
					{
						int c = (axis == 0) ? ((j + 1) * R + k + 1) : ((k + 1) * R + j + 1);
						int open = rows[c] & ~rows[c + next];
						mask[j * 16 + k] = open;
						any |= open;
					}
				}
			}
			if (any == 0)
			{
				continue;
			}
			for (int j = 0; j < n; j++)
			{
				for (int m = 0; m < n; m++)
				{
					int row;
					while ((row = mask[j * 16 + m]) != 0)
					{
						int c = BitOperations.TrailingZeroCount(row);
						int w = BitOperations.TrailingZeroCount(~(row >> c));
						int run = ((1 << w) - 1) << c;
						int h = 0;
						do
						{
							mask[j * 16 + m + h] &= ~run;
							h++;
						}
						while (m + h < n && (mask[j * 16 + m + h] & run) == run);
						(int x, int y, int z) = axis switch
						{
							0 => (j, m, c),
							1 => (m, j, c),
							_ => (m, c, j)
						};
						s.Quads.Add((ulong)(uint)(bx + x) | (ulong)(uint)(by + y) << 16 | (ulong)(uint)(bz + z) << 32
							| (ulong)(uint)(h - 1) << 48 | (ulong)(uint)(w - 1) << 52 | (ulong)(uint)dir << 56);
					}
				}
			}
		}
	}

	/// <summary>Plane number of a face. Positive faces sit one cell above the face's position.</summary>
	private static int PlaneKey(ulong quad, int[] planeBase)
	{
		int dir = (int)(quad >> 56);
		return planeBase[dir] + (int)(quad >> ((dir >> 1) * 16) & 0xFFFF) + (1 - (dir & 1));
	}

	/// <summary>Puts the blocks' faces into one array, plane after plane.</summary>
	private void LayOut(ulong[][] perBlock, int total, int[] spans)
	{
		int n = 16 / CellSize;
		int[] planeBase = new int[7];
		for (int d = 0; d < 6; d++)
		{
			planeBase[d + 1] = planeBase[d] + spans[d >> 1] * n + 1;
		}
		int[] perPlane = new int[planeBase[6]];
		foreach (ulong[] quads in perBlock)
		{
			if (quads != null)
			{
				foreach (ulong q in quads)
				{
					perPlane[PlaneKey(q, planeBase)]++;
				}
			}
		}
		int planeCount = 0;
		int[] cursor = new int[perPlane.Length];
		for (int k = 0, at = 0; k < perPlane.Length; k++)
		{
			cursor[k] = at;
			at += perPlane[k];
			if (perPlane[k] > 0)
			{
				planeCount++;
			}
		}
		Planes = new FacePlanes
		{
			Count = planeCount,
			Axis = new byte[planeCount],
			Plane = new int[planeCount],
			FirstVertex = new int[planeCount],
			VertexCount = new int[planeCount]
		};
		for (int k = 0, g = 0, d = 0; k < perPlane.Length; k++)
		{
			while (k >= planeBase[d + 1])
			{
				d++;
			}
			if (perPlane[k] > 0)
			{
				Planes.Axis[g] = (byte)(d >> 1);
				Planes.Plane[g] = (k - planeBase[d]) * CellSize;
				Planes.FirstVertex[g] = cursor[k] * 6;
				Planes.VertexCount[g] = perPlane[k] * 6;
				g++;
			}
		}
		ulong[] all = new ulong[total];
		Parallel.For(0, perBlock.Length, delegate (int i)
		{
			ulong[] quads = perBlock[i];
			if (quads == null)
			{
				return;
			}
			foreach (ulong q in quads)
			{
				all[Interlocked.Increment(ref cursor[PlaneKey(q, planeBase)]) - 1] = q;
			}
		});
		Quads = all;
	}
}
