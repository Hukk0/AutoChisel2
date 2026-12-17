using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace AutomaticChiselling;

/// <summary>
/// Interior fill for a grid of 16³ cells of which only the non-empty ones are listed, column by column along z.
/// The stretch of empty cells between two listed ones (a gap) is one node of the flood, inside or outside as a
/// whole, and a listed cell gets a 4096-bit "outside" mask. So the memory and the work follow the model's
/// surface, not the volume of its bounding box. Runs on all cores.
///
/// The flood runs on the cell grid rounded up to whole cells. The extra voxels past the real grid
/// edge are all empty, so they only join the outside and the result inside the grid is the same as a
/// flood bounded by the grid itself.
/// </summary>
internal abstract class CellFlood
{
	protected readonly int nx, ny, nz;

	/// <summary>Listed cells first[c] .. first[c + 1] - 1 are in column c = x * ny + y, ascending by z.</summary>
	protected readonly int[] first;

	protected readonly int[] zOf;

	private readonly int[] columnOf;

	/// <summary>
	/// 64 words a listed cell, bit li = x &lt;&lt; 8 | y &lt;&lt; 4 | z: what the outside reaches. While the flood
	/// runs this also holds bits of solid voxels that were reached from a neighbour; they do not count.
	/// </summary>
	private readonly ScratchSlice<ulong> outside;

	/// <summary>The cell waits in a work list.</summary>
	private readonly int[] queued;

	/// <summary>Gap j of column c (before its listed cell j; the last one is behind them all) is at first[c] + c + j: 1 = outside.</summary>
	private readonly int[] gapOutside;

	private const long GapItem = 1L << 62;

	private const ulong LowZ = 0x0001000100010001UL;

	private const ulong HighZ = 0x8000800080008000UL;

	/// <summary>Solid voxels of listed cell m as bits.</summary>
	protected abstract void Solid(int m, Span<ulong> bits);

	protected CellFlood(int nx, int ny, int nz, int[] first, int[] zOf, ScratchBuffers scratch)
	{
		this.nx = nx;
		this.ny = ny;
		this.nz = nz;
		this.first = first;
		this.zOf = zOf;
		int columns = nx * ny;
		columnOf = new int[zOf.Length];
		for (int c = 0; c < columns; c++)
		{
			if ((c & 4095) == 0) ModelMemoryWatch.Check();
			Array.Fill(columnOf, c, first[c], first[c + 1] - first[c]);
		}
		outside = scratch.Allocate<ulong>(checked(zOf.Length * 64));
		outside.Span.Clear();
		queued = new int[zOf.Length];
		gapOutside = new int[zOf.Length + columns];
	}

	// ---------------------------------------------------------------- the flood

	protected void Flood()
	{
		List<long> work = new List<long>();
		SeedBoundary(work);
		while (work.Count > 0)
		{
			ModelMemoryWatch.Check();
			// Every thread follows its share of the front for a while, then what is left is dealt out again.
			List<long> next = new List<long>();
			long[] items = work.ToArray();
			int parts = Math.Clamp(items.Length / 64, 1, Environment.ProcessorCount * 4);
			void Part(int p)
			{
				int from = (int)((long)items.Length * p / parts), to = (int)((long)items.Length * (p + 1) / parts);
				List<long> local = new List<long>(to - from);
				local.AddRange(items.AsSpan(from, to - from));
				for (int budget = Math.Max(2048, (to - from) * 2); budget > 0 && local.Count > 0; budget--)
				{
					if ((budget & 255) == 0) ModelMemoryWatch.Check();
					long item = local[local.Count - 1];
					local.RemoveAt(local.Count - 1);
					if ((item & GapItem) != 0)
					{
						SpreadGap((int)(item >> 20) & 0x3FFFFFFF, (int)(item & 0xFFFFF), local);
					}
					else
					{
						SpreadCell((int)item, local);
					}
				}
				if (local.Count > 0)
				{
					lock (next)
					{
						next.AddRange(local);
					}
				}
			}
			if (parts == 1)
			{
				Part(0);
			}
			else
			{
				Parallel.For(0, parts, Part);
			}
			work = next;
		}
	}

	private int GapFrom(int c, int j)
	{
		return (j == 0) ? 0 : (zOf[first[c] + j - 1] + 1);
	}

	private int GapTo(int c, int j)
	{
		int m = first[c] + j;
		return (m == first[c + 1]) ? nz : zOf[m];
	}

	protected bool GapIsOutside(int c, int j)
	{
		return gapOutside[first[c] + c + j] != 0;
	}

	/// <summary>Bits of listed cell m that the outside reaches (bits of its solid voxels mean nothing).</summary>
	protected ReadOnlySpan<ulong> Outside(int m)
	{
		return outside.Span.Slice(m * 64, 64);
	}

	private void ReachGap(int c, int j, List<long> work)
	{
		ref int state = ref gapOutside[first[c] + c + j];
		if (Volatile.Read(ref state) == 0 && Interlocked.Exchange(ref state, 1) == 0)
		{
			work.Add(GapItem | ((long)c << 20) | (uint)j);
		}
	}

	/// <summary>The outside touches these voxels of listed cell m (word w of it).</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private bool Touch(int m, int w, ulong bits)
	{
		ref ulong word = ref outside.Span[m * 64 + w];
		if ((bits & ~Volatile.Read(ref word)) == 0)
		{
			return false;
		}
		Interlocked.Or(ref word, bits);
		return true;
	}

	private void Queue(int m, List<long> work)
	{
		if (Interlocked.Exchange(ref queued[m], 1) == 0)
		{
			work.Add(m);
		}
	}

	/// <summary>The outside touches a whole side of listed cell m: axis 0/1/2 at local coordinate 0 or 15.</summary>
	private void TouchSide(int m, int axis, bool high, List<long> work)
	{
		bool any = false;
		switch (axis)
		{
		case 0:
			for (int k = 0; k < 4; k++)
			{
				any |= Touch(m, (high ? 60 : 0) + k, ulong.MaxValue);
			}
			break;
		case 1:
			for (int x = 0; x < 16; x++)
			{
				any |= Touch(m, x * 4 + (high ? 3 : 0), high ? 0xFFFF000000000000UL : 0xFFFFUL);
			}
			break;
		default:
			for (int w = 0; w < 64; w++)
			{
				any |= Touch(m, w, high ? HighZ : LowZ);
			}
			break;
		}
		if (any)
		{
			Queue(m, work);
		}
	}

	/// <summary>Everything on the edge of the grid touches the outside on its outer sides.</summary>
	private void SeedBoundary(List<long> work)
	{
		for (int x = 0; x < nx; x++)
		{
			ModelMemoryWatch.Check();
			for (int y = 0; y < ny; y++)
			{
				int c = x * ny + y, n = first[c + 1] - first[c];
				bool side = x == 0 || x == nx - 1 || y == 0 || y == ny - 1;
				for (int j = 0; j <= n; j++)
				{
					int from = GapFrom(c, j), to = GapTo(c, j);
					if (from < to && (side || from == 0 || to == nz))
					{
						ReachGap(c, j, work);
					}
				}
				if (n == 0)
				{
					continue;
				}
				if (zOf[first[c]] == 0)
				{
					TouchSide(first[c], 2, false, work);
				}
				if (zOf[first[c + 1] - 1] == nz - 1)
				{
					TouchSide(first[c + 1] - 1, 2, true, work);
				}
				for (int m = first[c]; side && m < first[c + 1]; m++)
				{
					if (x == 0)
					{
						TouchSide(m, 0, false, work);
					}
					if (x == nx - 1)
					{
						TouchSide(m, 0, true, work);
					}
					if (y == 0)
					{
						TouchSide(m, 1, false, work);
					}
					if (y == ny - 1)
					{
						TouchSide(m, 1, true, work);
					}
				}
			}
		}
	}

	/// <summary>First listed cell of column c at or behind z.</summary>
	private int At(int c, int z)
	{
		int lo = first[c], hi = first[c + 1];
		while (lo < hi)
		{
			int mid = (lo + hi) >>> 1;
			if (zOf[mid] < z)
			{
				lo = mid + 1;
			}
			else
			{
				hi = mid;
			}
		}
		return lo;
	}

	private void SpreadGap(int c, int j, List<long> work)
	{
		int from = GapFrom(c, j), to = GapTo(c, j);
		if (j > 0)
		{
			TouchSide(first[c] + j - 1, 2, true, work);
		}
		if (first[c] + j < first[c + 1])
		{
			TouchSide(first[c] + j, 2, false, work);
		}
		int x = c / ny, y = c % ny;
		if (x > 0)
		{
			SpreadGapTo(c - ny, 0, true, from, to, work);
		}
		if (x + 1 < nx)
		{
			SpreadGapTo(c + ny, 0, false, from, to, work);
		}
		if (y > 0)
		{
			SpreadGapTo(c - 1, 1, true, from, to, work);
		}
		if (y + 1 < ny)
		{
			SpreadGapTo(c + 1, 1, false, from, to, work);
		}
	}

	/// <summary>Cells from .. to - 1 beside column c are outside: so are its gaps there, and its listed cells are touched.</summary>
	private void SpreadGapTo(int c, int axis, bool high, int from, int to, List<long> work)
	{
		int m = At(c, from);
		int z = from;
		while (true)
		{
			int end = (m < first[c + 1]) ? Math.Min(zOf[m], to) : to;
			if (z < end)
			{
				ReachGap(c, m - first[c], work);
			}
			if (m >= first[c + 1] || zOf[m] >= to)
			{
				return;
			}
			TouchSide(m, axis, high, work);
			z = zOf[m] + 1;
			m++;
		}
	}

	private void SpreadCell(int m, List<long> work)
	{
		// (from here on a touch queues the cell again, so none is missed)
		Interlocked.Exchange(ref queued[m], 0);
		Span<ulong> free = stackalloc ulong[64], cur = stackalloc ulong[64];
		Solid(m, free);
		for (int w = 0; w < 64; w++)
		{
			free[w] = ~free[w];
			cur[w] = Volatile.Read(ref outside.Span[m * 64 + w]) & free[w];
		}
		// Grow through the free voxels of the cell, sweeping up and down until nothing changes.
		bool changed = true;
		for (bool up = true; changed; up = !up)
		{
			changed = false;
			for (int i = 0; i < 64; i++)
			{
				int w = up ? i : (63 - i);
				ulong f = free[w];
				ulong v = cur[w];
				if (v == f)
				{
					continue;
				}
				ulong n = v;
				if (w >= 4)
				{
					n |= cur[w - 4];
				}
				if (w < 60)
				{
					n |= cur[w + 4];
				}
				if ((w & 3) != 0)
				{
					n |= cur[w - 1] >> 48;
				}
				if ((w & 3) != 3)
				{
					n |= cur[w + 1] << 48;
				}
				n &= f;
				while (true)
				{
					ulong g = (n | ((n << 1) & ~LowZ) | ((n >> 1) & ~HighZ) | (n << 16) | (n >> 16)) & f;
					if (g == n)
					{
						break;
					}
					n = g;
				}
				if (n != v)
				{
					cur[w] = n;
					changed = true;
				}
			}
		}
		for (int w = 0; w < 64; w++)
		{
			Touch(m, w, cur[w]);
		}
		// What reached the sides goes on into the neighbours.
		int c = columnOf[m], z = zOf[m], x = c / ny, y = c % ny;
		Span<ulong> side = stackalloc ulong[64];
		side.Clear();
		ulong any = 0;
		if (z > 0)
		{
			for (int w = 0; w < 64; w++)
			{
				any |= side[w] = (cur[w] & LowZ) << 15;
			}
			Pass(c, z - 1, side, any, work);
		}
		if (z + 1 < nz)
		{
			any = 0;
			for (int w = 0; w < 64; w++)
			{
				any |= side[w] = (cur[w] & HighZ) >> 15;
			}
			Pass(c, z + 1, side, any, work);
		}
		if (y > 0)
		{
			side.Clear();
			any = 0;
			for (int w = 0; w < 64; w += 4)
			{
				any |= side[w + 3] = cur[w] << 48;
			}
			Pass(c - 1, z, side, any, work);
		}
		if (y + 1 < ny)
		{
			side.Clear();
			any = 0;
			for (int w = 0; w < 64; w += 4)
			{
				any |= side[w] = cur[w + 3] >> 48;
			}
			Pass(c + 1, z, side, any, work);
		}
		if (x > 0)
		{
			side.Clear();
			any = 0;
			for (int k = 0; k < 4; k++)
			{
				any |= side[60 + k] = cur[k];
			}
			Pass(c - ny, z, side, any, work);
		}
		if (x + 1 < nx)
		{
			side.Clear();
			any = 0;
			for (int k = 0; k < 4; k++)
			{
				any |= side[k] = cur[60 + k];
			}
			Pass(c + ny, z, side, any, work);
		}
	}

	/// <summary>The outside reaches these voxels of cell z in column c.</summary>
	private void Pass(int c, int z, ReadOnlySpan<ulong> bits, ulong any, List<long> work)
	{
		if (any == 0)
		{
			return;
		}
		int m = At(c, z);
		if (m == first[c + 1] || zOf[m] != z)
		{
			ReachGap(c, m - first[c], work);
			return;
		}
		bool touched = false;
		for (int w = 0; w < 64; w++)
		{
			if (bits[w] != 0)
			{
				touched |= Touch(m, w, bits[w]);
			}
		}
		if (touched)
		{
			Queue(m, work);
		}
	}

	// ---------------------------------------------------------------- a grid of arrays

	private sealed class ByteCells : CellFlood
	{
		private readonly byte[][] cells;

		public ByteCells(byte[][] cells, int nx, int ny, int nz, int[] first, int[] zOf, ScratchBuffers scratch)
			: base(nx, ny, nz, first, zOf, scratch)
		{
			this.cells = cells;
		}

		protected override void Solid(int m, Span<ulong> bits)
		{
			SourceVoxels.BitsOf(cells[(long)columnOf[m] * nz + zOf[m]], bits);
		}

		public long Fill(byte interiorColor)
		{
			Flood();
			long filled = 0;
			byte[] full = Full(interiorColor);
			ParallelGrid.ForRanges(nx * ny, 64, delegate (int a, int b)
			{
				long local = 0;
				Span<ulong> bits = stackalloc ulong[64];
				for (int c = a; c < b; c++)
				{
					for (int j = 0; j <= first[c + 1] - first[c]; j++)
					{
						if (!GapIsOutside(c, j))
						{
							int from = GapFrom(c, j), to = GapTo(c, j);
							for (int z = from; z < to; z++)
							{
								cells[(long)c * nz + z] = full;
								local += 4096;
							}
						}
					}
					for (int m = first[c]; m < first[c + 1]; m++)
					{
						byte[] cell = cells[(long)c * nz + zOf[m]];
						Solid(m, bits);
						ReadOnlySpan<ulong> o = Outside(m);
						for (int w = 0; w < 64; w++)
						{
							ulong inside = ~(bits[w] | o[w]);
							local += BitOperations.PopCount(inside);
							while (inside != 0)
							{
								cell[(w << 6) | BitOperations.TrailingZeroCount(inside)] = interiorColor;
								inside &= inside - 1;
							}
						}
					}
				}
				Interlocked.Add(ref filled, local);
			});
			return filled;
		}
	}

	/// <summary>
	/// For a grid with an array per 16³ cell (null = empty): cell (cx, cy, cz) at (cx * ny + cy) * nz + cz,
	/// voxel (x * 16 + y) * 16 + z inside it. Fills every empty voxel not connected to the outside with
	/// <paramref name="interiorColor"/>. Empty cells that end up inside all point at one shared array (they
	/// are never written later). Returns the number of voxels filled.
	/// </summary>
	public static long Fill(byte[][] cells, int nx, int ny, int nz, byte interiorColor)
	{
		int[] first = new int[nx * ny + 1];
		List<int> z = new List<int>();
		for (int c = 0; c < nx * ny; c++)
		{
			if ((c & 4095) == 0) ModelMemoryWatch.Check();
			for (int cz = 0; cz < nz; cz++)
			{
				if (cells[(long)c * nz + cz] != null)
				{
					z.Add(cz);
				}
			}
			first[c + 1] = z.Count;
		}
		using var scratch = new ScratchBuffers(65536);
		return new ByteCells(cells, nx, ny, nz, first, z.ToArray(), scratch).Fill(interiorColor);
	}

	// ---------------------------------------------------------------- a list of source cells

	private sealed class SourceCells : CellFlood
	{
		private readonly SourceVoxels.Cell[] cells;

		public SourceCells(SourceVoxels.Cell[] cells, int nx, int ny, int nz, int[] first, int[] zOf, ScratchBuffers scratch)
			: base(nx, ny, nz, first, zOf, scratch)
		{
			this.cells = cells;
		}

		protected override void Solid(int m, Span<ulong> bits)
		{
			SourceVoxels.Cell c = cells[m];
			if (!c.Bits.Empty)
			{
				c.Bits.CopyTo(bits);
				return;
			}
			bits.Clear();
			for (int k = 0; k < c.Count; k++)
			{
				int li = c.Idx[k];
				bits[li >> 6] |= 1UL << (li & 63);
			}
		}

		public SourceVoxels.Cell[] Fill(byte interiorColor, out long filled)
		{
			Flood();
			int columns = nx * ny;
			int parts = Math.Clamp(columns / 16, 1, Environment.ProcessorCount * 8);
			List<SourceVoxels.Cell>[] made = new List<SourceVoxels.Cell>[parts];
			long sum = 0;
			Parallel.For(0, parts, delegate (int p)
			{
				List<SourceVoxels.Cell> list = new List<SourceVoxels.Cell>();
				BitsCache cache = new BitsCache();
				byte[] colours = new byte[4096];
				byte[] col = new byte[4096];
				ushort[] idx = new ushort[4096];
				Span<ulong> bits = stackalloc ulong[64];
				long local = 0;
				int end = (int)((long)columns * (p + 1) / parts);
				for (int c = (int)((long)columns * p / parts); c < end; c++)
				{
					if ((c & 15) == 0) ModelMemoryWatch.Check();
					int x = c / ny, y = c % ny, n = first[c + 1] - first[c];
					for (int j = 0; j <= n; j++)
					{
						int from = GapFrom(c, j), to = GapTo(c, j);
						if (from < to && !GapIsOutside(c, j))
						{
							list.Add(SourceVoxels.NewUniform(x, y, from, interiorColor, to - from));
							local += (to - from) * 4096L;
						}
						if (j == n)
						{
							break;
						}
						int m = first[c] + j;
						SourceVoxels.Cell cell = cells[m];
						Solid(m, bits);
						ReadOnlySpan<ulong> o = Outside(m);
						int add = 0;
						for (int w = 0; w < 64; w++)
						{
							add += BitOperations.PopCount(~(bits[w] | o[w]));
						}
						if (add == 0)
						{
							list.Add(cell);
							continue;
						}
						local += add;
						int had = SourceVoxels.Expand(cell, idx, col);
						bool one = col.AsSpan(0, had).IndexOfAnyExcept(interiorColor) < 0;
						if (!one)
						{
							Array.Fill(colours, (byte)0);
							for (int k = 0; k < had; k++)
							{
								colours[idx[k]] = col[k];
							}
						}
						for (int w = 0; w < 64; w++)
						{
							ulong inside = ~(bits[w] | o[w]);
							bits[w] |= inside;
							while (!one && inside != 0)
							{
								colours[(w << 6) | BitOperations.TrailingZeroCount(inside)] = interiorColor;
								inside &= inside - 1;
							}
						}
						list.Add(one
							? SourceVoxels.NewOneColour(x, y, zOf[m], bits, had + add, interiorColor, cache)
							: SourceVoxels.NewManyColours(x, y, zOf[m], bits, had + add, colours, cache));
					}
				}
				made[p] = list;
				Interlocked.Add(ref sum, local);
			});
			filled = sum;
			int total = 0;
			foreach (List<SourceVoxels.Cell> l in made)
			{
				ModelMemoryWatch.Check();
				total += l.Count;
			}
			SourceVoxels.Cell[] all = new SourceVoxels.Cell[total];
			total = 0;
			foreach (List<SourceVoxels.Cell> l in made)
			{
				ModelMemoryWatch.Check();
				l.CopyTo(all, total);
				total += l.Count;
			}
			return SourceVoxels.MergeRuns(all);
		}
	}

	/// <summary>
	/// The same for the sorted cells of a model (none of them a run) in a grid of nx x ny x nz cells. Returns the
	/// cells with the inside filled; the given ones are not changed.
	/// </summary>
	public static SourceVoxels.Cell[] Fill(SourceVoxels.Cell[] cells, int nx, int ny, int nz, byte interiorColor, out long filled)
	{
		int[] first = new int[nx * ny + 1];
		int[] z = new int[cells.Length];
		int at = 0;
		for (int c = 0; c < nx * ny; c++)
		{
			if ((c & 4095) == 0) ModelMemoryWatch.Check();
			for (; at < cells.Length && cells[at].X * ny + cells[at].Y == c; at++)
			{
				z[at] = cells[at].Z;
			}
			first[c + 1] = at;
		}
		using var scratch = new ScratchBuffers(65536);
		return new SourceCells(cells, nx, ny, nz, first, z, scratch).Fill(interiorColor, out filled);
	}

	// ---------------------------------------------------------------- shared full cells

	private static readonly byte[][] SharedFull = new byte[256][];

	/// <summary>One read-only 4096-voxel cell of a single colour, shared by every such cell.</summary>
	internal static byte[] Full(byte color)
	{
		byte[] c = Volatile.Read(ref SharedFull[color]);
		if (c == null)
		{
			c = new byte[4096];
			Array.Fill(c, color);
			c = Interlocked.CompareExchange(ref SharedFull[color], c, null) ?? c;
		}
		return c;
	}

	/// <summary>True for an array handed out by <see cref="Full"/>.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal static bool IsShared(byte[] cell)
	{
		return ReferenceEquals(cell, Volatile.Read(ref SharedFull[cell[0]]));
	}
}
