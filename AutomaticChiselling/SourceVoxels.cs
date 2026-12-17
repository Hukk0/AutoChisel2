using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Threading;
using System.Threading.Tasks;

namespace AutomaticChiselling;

/// <summary>
/// Source voxels of a model grouped into 16x16x16 cells. A cell keeps occupancy bits plus 4096 colours when
/// that is smaller than a list of (index, colour) pairs, so a model costs at most 3 bytes per voxel and about
/// 1.1 bytes per voxel where it is solid (a packed position plus colour took 9).
/// Local index inside a cell: x &lt;&lt; 8 | y &lt;&lt; 4 | z.
/// </summary>
internal sealed class SourceVoxels
{
	/// <summary>A cell with at least this many voxels is stored dense (4608 bytes = 1536 list entries).</summary>
	public const int DenseFrom = 1536;

	/// <summary>
	/// A cell is never changed once its source is ready: the same object may be in a shape, in the storage made
	/// from it and in a file being saved. (Its colours may even be the shape's own array.)
	/// </summary>
	public sealed class Cell
	{
		/// <summary>Cell coordinates (voxel coordinate &gt;&gt; 4).</summary>
		public int X;

		public int Y;

		public int Z;

		/// <summary>Voxels in this cell (in one of them when it stands for a run, see <see cref="Run"/>).</summary>
		public int Count;

		/// <summary>
		/// How many equal cells in a row this one stands for: (X, Y, Z), (X, Y, Z + 1) ... Only full cells of one
		/// colour have more than 1. The inside of a solid model is nothing but such cells: a ball a thousand blocks
		/// wide has over half a billion of them, and one object each would not fit into any memory.
		/// </summary>
		public int Run = 1;

		/// <summary>Dense cells: 64 words, one bit per local index.</summary>
		public ModelSlice<ulong> Bits;

		/// <summary>Dense: colour per local index. Sparse: colour per entry.</summary>
		public ModelSlice<byte> Col;

		/// <summary>Sparse cells: local indices, ascending.</summary>
		public ModelSlice<ushort> Idx;
	}

	/// <summary>A run of voxels. Where two batches share a position the earlier batch wins.</summary>
	public abstract class Batch
	{
		public abstract int Count { get; }

		/// <summary>Writes voxels from..from+pos.Length-1 as positions packed with VoxelsStorage.Pack, and their colours.</summary>
		public abstract void Fill(int from, Span<long> pos, Span<byte> col);
	}

	/// <summary>Batch over packed positions and colours already in memory.</summary>
	public sealed class ArrayBatch : Batch
	{
		private readonly long[] pos;

		private readonly byte[] col;

		private readonly int count;

		public ArrayBatch(long[] pos, byte[] col, int count)
		{
			this.pos = pos;
			this.col = col;
			this.count = count;
		}

		public override int Count => count;

		public override void Fill(int from, Span<long> p, Span<byte> c)
		{
			pos.AsSpan(from, p.Length).CopyTo(p);
			col.AsSpan(from, c.Length).CopyTo(c);
		}
	}

	private const int Piece = 1 << 16;

	/// <summary>Packed-position mask that drops the low 4 bits of every axis: the key of the voxel's cell.</summary>
	private const long CellMask = ~((0xFL << 42) | (0xFL << 21) | 0xFL);

	/// <summary>Sorted by X, then Y, then Z; see <see cref="Cell.Run"/>.</summary>
	public Cell[] Cells = Array.Empty<Cell>();

	public long Count;

	/// <summary>Number of cells with every run counted cell by cell.</summary>
	public long CellCount
	{
		get
		{
			long n = 0;
			foreach (Cell c in Cells)
			{
				n += c.Run;
			}
			return n;
		}
	}

	/// <summary>Bits of a full cell; shared by every full cell, never written.</summary>
	private static readonly ulong[] AllBits = CreateAllBits();

	/// <summary>Colours of a full one-colour cell, one shared array per colour, never written.</summary>
	private static readonly byte[][] UniformCol = new byte[256][];

	private static ulong[] CreateAllBits()
	{
		ulong[] bits = new ulong[64];
		Array.Fill(bits, ulong.MaxValue);
		return bits;
	}

	/// <summary>4096 times one colour; shared, never written.</summary>
	internal static byte[] Uniform(byte c)
	{
		byte[] col = Volatile.Read(ref UniformCol[c]);
		if (col == null)
		{
			col = new byte[4096];
			Array.Fill(col, c);
			col = Interlocked.CompareExchange(ref UniformCol[c], col, null) ?? col;
		}
		return col;
	}

	private static bool IsUniform(Cell c)
	{
		return c.Bits.Array == AllBits && c.Col.Array != null && c.Col.Array == UniformCol[c.Col[0]];
	}

	/// <summary>True for a full cell of one colour that points at the shared arrays.</summary>
	internal static bool IsUniformFull(Cell c)
	{
		return IsUniform(c);
	}

	/// <summary>A full cell of one colour (shared arrays, costs only the object).</summary>
	internal static Cell NewUniform(int x, int y, int z, byte colour, int run = 1)
	{
		return new Cell { X = x, Y = y, Z = z, Count = 4096, Run = run, Bits = AllBits, Col = Uniform(colour) };
	}

	/// <summary>A cell of one colour with at least this many voxels takes less room as bits than as a list.</summary>
	private const int OneColourBitsFrom = 180;

	/// <summary>A partly filled cell of one colour from its voxel bits (64 words; they are copied).</summary>
	internal static Cell NewOneColour(int x, int y, int z, ReadOnlySpan<ulong> bits, int count, byte colour, BitsCache cache = null)
	{
		if (count == 4096)
		{
			return NewUniform(x, y, z, colour);
		}
		Cell cell = new Cell { X = x, Y = y, Z = z, Count = count };
		if (count >= OneColourBitsFrom)
		{
			cell.Bits = cache == null ? bits.ToArray() : cache.Keep(bits);
			cell.Col = Uniform(colour);
			return cell;
		}
		Span<ushort> idx = stackalloc ushort[count];
		int k = 0;
		for (int w = 0; w < 64; w++)
		{
			ulong word = bits[w];
			while (word != 0)
			{
				idx[k++] = (ushort)((w << 6) | BitOperations.TrailingZeroCount(word));
				word &= word - 1;
			}
		}
		cell.Idx = cache == null ? idx.ToArray() : cache.Pages.Indices.Append(idx);
		Span<byte> col = stackalloc byte[count];
		col.Fill(colour);
		cell.Col = cache == null ? col.ToArray() : cache.Pages.Colours.Append(col);
		return cell;
	}

	/// <summary>A cell with voxels of several colours, from its bits and a colour per local index (both are copied).</summary>
	internal static Cell NewManyColours(int x, int y, int z, ReadOnlySpan<ulong> bits, int count, ReadOnlySpan<byte> colours, BitsCache cache = null)
	{
		Cell cell = new Cell { X = x, Y = y, Z = z, Count = count };
		if (count >= DenseFrom)
		{
			cell.Bits = count == 4096 ? AllBits : cache == null ? bits.ToArray() : cache.Pages.Masks.Append(bits);
			cell.Col = cache == null ? colours.ToArray() : cache.Pages.Colours.Append(colours);
			return cell;
		}
		Span<ushort> idx = stackalloc ushort[count];
		Span<byte> col = stackalloc byte[count];
		int k = 0;
		for (int w = 0; w < 64; w++)
		{
			ulong word = bits[w];
			while (word != 0)
			{
				int li = (w << 6) | BitOperations.TrailingZeroCount(word);
				word &= word - 1;
				idx[k] = (ushort)li;
				col[k++] = colours[li];
			}
		}
		cell.Idx = cache == null ? idx.ToArray() : cache.Pages.Indices.Append(idx);
		cell.Col = cache == null ? col.ToArray() : cache.Pages.Colours.Append(col);
		return cell;
	}

	/// <summary>The colours of this cell are a shared array of one colour.</summary>
	internal static bool HasSharedColour(Cell c)
	{
		return !c.Bits.Empty && c.Col.Array != null && c.Col.Array == Volatile.Read(ref UniformCol[c.Col[0]]);
	}

	/// <summary>
	/// Puts full cells of one colour that follow each other along z into one entry. The cells must be sorted.
	/// The given array may be reused; the given cells are not changed.
	/// </summary>
	internal static Cell[] MergeRuns(Cell[] cells)
	{
		int m = 0;
		for (int i = 0; i < cells.Length;)
		{
			Cell c = cells[i++];
			if (IsUniform(c))
			{
				int run = c.Run;
				while (i < cells.Length)
				{
					Cell n = cells[i];
					if (n.Col.Array != c.Col.Array || n.Bits.Array != AllBits || n.Z != c.Z + run || n.Y != c.Y || n.X != c.X)
					{
						break;
					}
					run += n.Run;
					i++;
				}
				if (run != c.Run)
				{
					c = new Cell { X = c.X, Y = c.Y, Z = c.Z, Count = 4096, Run = run, Bits = c.Bits, Col = c.Col };
				}
			}
			cells[m++] = c;
		}
		if (m < cells.Length)
		{
			Array.Resize(ref cells, m);
		}
		return cells;
	}

	/// <summary>
	/// A cell from its voxels: local indices ascending and one colour per voxel (or the same
	/// <paramref name="single"/> colour for all when <paramref name="col"/> is empty). Picks the same
	/// in-memory form as <see cref="Build"/>.
	/// </summary>
	internal static Cell NewCell(int x, int y, int z, ReadOnlySpan<ushort> idx, ReadOnlySpan<byte> col, byte single, CellPages masks = null)
	{
		int n = idx.Length;
		bool one = col.IsEmpty;
		Cell cell = new Cell { X = x, Y = y, Z = z, Count = n };
		if (one && n == 4096)
		{
			return NewUniform(x, y, z, single);
		}
		if (one && n >= OneColourBitsFrom)
		{
			Span<ulong> set = stackalloc ulong[64];
			set.Clear();
			for (int k = 0; k < n; k++)
			{
				set[idx[k] >> 6] |= 1UL << (idx[k] & 63);
			}
			cell.Bits = masks == null ? set.ToArray() : masks.Masks.Append(set);
			cell.Col = Uniform(single);
			return cell;
		}
		if (n >= DenseFrom)
		{
			Span<ulong> bits = stackalloc ulong[64];
			Span<byte> c = stackalloc byte[4096];
			bits.Clear();
			c.Clear();
			for (int k = 0; k < n; k++)
			{
				int li = idx[k];
				bits[li >> 6] |= 1UL << (li & 63);
				c[li] = one ? single : col[k];
			}
			cell.Bits = masks == null ? bits.ToArray() : masks.Masks.Append(bits);
			cell.Col = masks == null ? c.ToArray() : masks.Colours.Append(c);
			return cell;
		}
		cell.Idx = masks == null ? idx.ToArray() : masks.Indices.Append(idx);
		if (one)
		{
			Span<byte> fill = stackalloc byte[n];
			fill.Fill(single);
			cell.Col = masks == null ? fill.ToArray() : masks.Colours.Append(fill);
		}
		else
		{
			cell.Col = masks == null ? col.ToArray() : masks.Colours.Append(col);
		}
		return cell;
	}

	/// <summary>A full cell with a colour per voxel (4096, in local index order).</summary>
	internal static Cell NewFull(int x, int y, int z, ReadOnlySpan<byte> col, CellPages pages = null)
	{
		if (col.IndexOfAnyExcept(col[0]) < 0)
		{
			return NewUniform(x, y, z, col[0]);
		}
		return new Cell { X = x, Y = y, Z = z, Count = 4096, Bits = AllBits, Col = pages == null ? col.ToArray() : pages.Colours.Append(col) };
	}

	/// <summary>
	/// Writes the voxels of a cell as ascending local indices and their colours; returns how many.
	/// Both spans must hold 4096 entries.
	/// </summary>
	internal static int Expand(Cell c, Span<ushort> idx, Span<byte> col)
	{
		if (c.Bits.Empty)
		{
			int n = c.Count;
			c.Idx.CopyTo(idx);
			c.Col.CopyTo(col);
			return n;
		}
		int m = 0;
		var bits = c.Bits;
		var src = c.Col;
		for (int w = 0; w < 64; w++)
		{
			ulong word = bits[w];
			while (word != 0)
			{
				int li = (w << 6) | BitOperations.TrailingZeroCount(word);
				word &= word - 1;
				idx[m] = (ushort)li;
				col[m++] = src[li];
			}
		}
		return m;
	}

	/// <summary>Writes the voxels of a cell into the 4096 bytes of a shape's cell.</summary>
	internal static void CopyTo(Cell c, byte[] cell)
	{
		if (IsUniform(c))
		{
			Array.Fill(cell, c.Col[0]);
			return;
		}
		Span<ushort> idx = stackalloc ushort[4096];
		Span<byte> col = stackalloc byte[4096];
		int n = Expand(c, idx, col);
		for (int k = 0; k < n; k++)
		{
			cell[idx[k]] = col[k];
		}
	}

	/// <summary>Colour of the voxel with this local index, 0 when there is none.</summary>
	internal static byte ColourAt(Cell c, int li)
	{
		if (!c.Bits.Empty)
		{
			return ((c.Bits[li >> 6] >> (li & 63) & 1) != 0) ? c.Col[li] : (byte)0;
		}
		int lo = 0, hi = c.Count - 1;
		while (lo <= hi)
		{
			int k = (lo + hi) >> 1;
			int value = c.Idx[k];
			if (value == li) return c.Col[k];
			if (value < li) lo = k + 1;
			else hi = k - 1;
		}
		return 0;
	}

	/// <summary>
	/// The same voxels cut into cells that start at the given corner (which becomes 0, 0, 0): exactly the
	/// cells the loader builds from a .vox of this model.
	/// </summary>
	internal SourceVoxels Recut(int originX, int originY, int originZ, Action<float> progress = null)
	{
		return CellCutter.Cut(this, originX, originY, originZ, progress);
	}

	/// <summary>
	/// Sum of a hash of every voxel (position relative to the given origin, and colour). It does not depend
	/// on how the voxels are cut into cells or on their order, so two sources with the same voxels give the
	/// same value whatever file they came from.
	/// </summary>
	internal ulong VoxelHash(int originX, int originY, int originZ)
	{
		Cell[] cells = Cells;
		ulong total = 0;
		Parallel.For(0, cells.Length, () => 0UL, delegate (int i, ParallelLoopState _, ulong local)
		{
			Cell c = cells[i];
			// The cell may start below the origin; its voxels never do, so the sums are taken as 32-bit values.
			int bx = (c.X << 4) - originX;
			int by = (c.Y << 4) - originY;
			int bz = (c.Z << 4) - originZ;
			if (c.Run > 1)
			{
				byte colour = c.Col[0];
				for (int li = 0; li < 256; li++)
				{
					for (int z = bz; z < bz + 16 * c.Run; z++)
					{
						local += Mix((uint)(bx + (li >> 4)), (uint)(by + (li & 15)), (uint)z, colour);
					}
				}
				return local;
			}
			if (!c.Bits.Empty)
			{
				for (int w = 0; w < 64; w++)
				{
					ulong word = c.Bits[w];
					while (word != 0)
					{
						int li = (w << 6) | BitOperations.TrailingZeroCount(word);
						word &= word - 1;
						local += Mix((uint)(bx + (li >> 8)), (uint)(by + ((li >> 4) & 15)), (uint)(bz + (li & 15)), c.Col[li]);
					}
				}
				return local;
			}
			for (int k = 0; k < c.Count; k++)
			{
				int li = c.Idx[k];
				local += Mix((uint)(bx + (li >> 8)), (uint)(by + ((li >> 4) & 15)), (uint)(bz + (li & 15)), c.Col[k]);
			}
			return local;
		}, delegate (ulong local)
		{
			lock (cells)
			{
				total += local;
			}
		});
		return total;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static ulong Mix(ulong x, ulong y, ulong z, byte colour)
	{
		ulong h = (x << 42) ^ (y << 21) ^ z ^ ((ulong)colour << 56) ^ 0x9E3779B97F4A7C15UL;
		h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
		h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
		return h ^ (h >> 31);
	}
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static int LocalIndex(long p)
	{
		return (int)(((p >> 34) & 0xF00) | ((p >> 17) & 0xF0) | (p & 0xF));
	}

	private static void Add(Dictionary<long, int> d, long key, int n)
	{
		CollectionsMarshal.GetValueRefOrAddDefault(d, key, out _) += n;
	}

	/// <summary>Smallest x, y and z over all voxels (one more read of every batch). False when there are none.</summary>
	public static bool MinCorner(IReadOnlyList<Batch> batches, out int minX, out int minY, out int minZ, Action<float> progress = null)
	{
		var pieces = new List<(int batch, int from, int to)>();
		for (int b = 0; b < batches.Count; b++)
		{
			int n = batches[b].Count;
			for (int s = 0; s < n; s += Piece)
			{
				pieces.Add((b, s, Math.Min(n, s + Piece)));
			}
		}
		// Packed fields are biased to be non-negative, so each field's minimum is the axis minimum.
		long[] m = new long[3] { long.MaxValue, long.MaxValue, long.MaxValue };
		int done = 0;
		Parallel.For(0, pieces.Count, delegate (int p)
		{
			(int b, int from, int to) = pieces[p];
			int n = to - from;
			long[] pos = ArrayPool<long>.Shared.Rent(n);
			byte[] col = ArrayPool<byte>.Shared.Rent(n);
			long mx = long.MaxValue, my = long.MaxValue, mz = long.MaxValue;
			try
			{
				batches[b].Fill(from, pos.AsSpan(0, n), col.AsSpan(0, n));
				for (int i = 0; i < n; i++)
				{
					long pk = pos[i];
					mx = Math.Min(mx, pk >> 42);
					my = Math.Min(my, (pk >> 21) & 0x1FFFFF);
					mz = Math.Min(mz, pk & 0x1FFFFF);
				}
			}
			finally
			{
				ArrayPool<long>.Shared.Return(pos);
				ArrayPool<byte>.Shared.Return(col);
			}
			lock (m)
			{
				m[0] = Math.Min(m[0], mx);
				m[1] = Math.Min(m[1], my);
				m[2] = Math.Min(m[2], mz);
			}
			progress?.Invoke((float)Interlocked.Increment(ref done) / pieces.Count);
		});
		bool any = m[0] != long.MaxValue;
		long key = any ? ((m[0] << 42) | (m[1] << 21) | m[2]) : VoxelsStorage.Pack(0, 0, 0);
		minX = VoxelsStorage.UnpackX(key);
		minY = VoxelsStorage.UnpackY(key);
		minZ = VoxelsStorage.UnpackZ(key);
		return any;
	}

	/// <summary>
	/// Groups the voxels of <paramref name="batches"/> into cells, after moving them by minus
	/// (shiftX, shiftY, shiftZ). Reads every batch twice (count, then fill), so a batch can stream from
	/// disk. Inside one batch, parallel filling lets any copy of a repeated position win; pass
	/// <paramref name="sequential"/> for input that may repeat positions (small inputs always run in order).
	/// </summary>
	public static SourceVoxels Build(IReadOnlyList<Batch> batches, Action<float> progress = null, int shiftX = 0, int shiftY = 0, int shiftZ = 0, bool sequential = false)
	{
		// Subtracting a packed offset moves every field at once (no borrow: no voxel lies below the shift).
		long shift = VoxelsStorage.Pack(shiftX, shiftY, shiftZ) - VoxelsStorage.Pack(0, 0, 0);
		var pieces = new List<(int batch, int from, int to)>();
		int[] firstPiece = new int[batches.Count + 1];
		long total = 0;
		for (int b = 0; b < batches.Count; b++)
		{
			firstPiece[b] = pieces.Count;
			int n = batches[b].Count;
			for (int s = 0; s < n; s += Piece)
			{
				pieces.Add((b, s, Math.Min(n, s + Piece)));
			}
			total += n;
		}
		firstPiece[batches.Count] = pieces.Count;
		SourceVoxels result = new SourceVoxels();
		if (total == 0)
		{
			return result;
		}
		ParallelOptions opts = new ParallelOptions
		{
			MaxDegreeOfParallelism = (sequential || total < (1 << 21)) ? 1 : -1
		};
		int done = 0;
		float steps = pieces.Count * 2;
		// Pass 1: voxels per cell.
		Dictionary<long, int> counts = new Dictionary<long, int>();
		Parallel.For(0, pieces.Count, opts, () => new Dictionary<long, int>(), delegate (int p, ParallelLoopState _, Dictionary<long, int> local)
		{
			(int b, int from, int to) = pieces[p];
			int n = to - from;
			long[] pos = ArrayPool<long>.Shared.Rent(n);
			byte[] col = ArrayPool<byte>.Shared.Rent(n);
			try
			{
				batches[b].Fill(from, pos.AsSpan(0, n), col.AsSpan(0, n));
				long last = long.MinValue;
				int run = 0;
				for (int i = 0; i < n; i++)
				{
					long key = (pos[i] - shift) & CellMask;
					if (key != last)
					{
						if (run > 0)
						{
							Add(local, last, run);
						}
						last = key;
						run = 0;
					}
					run++;
				}
				if (run > 0)
				{
					Add(local, last, run);
				}
			}
			finally
			{
				ArrayPool<long>.Shared.Return(pos);
				ArrayPool<byte>.Shared.Return(col);
			}
			progress?.Invoke(Interlocked.Increment(ref done) / steps);
			return local;
		}, delegate (Dictionary<long, int> local)
		{
			lock (counts)
			{
				foreach (KeyValuePair<long, int> kv in local)
				{
					Add(counts, kv.Key, kv.Value);
				}
			}
		});
		long[] keys = new long[counts.Count];
		counts.Keys.CopyTo(keys, 0);
		Array.Sort(keys);
		Cell[] cells = new Cell[keys.Length];
		Dictionary<long, int> index = new Dictionary<long, int>(keys.Length);
		for (int i = 0; i < keys.Length; i++)
		{
			long key = keys[i];
			int n = counts[key];
			Cell cell = new Cell
			{
				X = VoxelsStorage.UnpackX(key) >> 4,
				Y = VoxelsStorage.UnpackY(key) >> 4,
				Z = VoxelsStorage.UnpackZ(key) >> 4
			};
			if (n >= DenseFrom)
			{
				cell.Bits = new ulong[64];
				cell.Col = new byte[4096];
			}
			else
			{
				cell.Idx = new ushort[n];
				cell.Col = new byte[n];
			}
			cells[i] = cell;
			index[key] = i;
		}
		counts = null;
		// Pass 2: fill, batch by batch so an earlier batch wins a shared position.
		int[] cursor = new int[cells.Length];
		for (int b = 0; b < batches.Count; b++)
		{
			Parallel.For(firstPiece[b], firstPiece[b + 1], opts, delegate (int p)
			{
				(int bi, int from, int to) = pieces[p];
				int n = to - from;
				long[] pos = ArrayPool<long>.Shared.Rent(n);
				byte[] col = ArrayPool<byte>.Shared.Rent(n);
				try
				{
					batches[bi].Fill(from, pos.AsSpan(0, n), col.AsSpan(0, n));
					long last = long.MinValue;
					int ci = 0;
					Cell cell = null;
					for (int i = 0; i < n; i++)
					{
						long pk = pos[i] - shift;
						long key = pk & CellMask;
						if (key != last)
						{
							ci = index[key];
							cell = cells[ci];
							last = key;
						}
						int li = LocalIndex(pk);
						if (!cell.Bits.Empty)
						{
							long bit = 1L << (li & 63);
							if ((Interlocked.Or(ref Unsafe.As<ulong, long>(ref cell.Bits.Array[li >> 6]), bit) & bit) == 0)
							{
								cell.Col.Array[li] = col[i];
							}
						}
						else
						{
							int k = Interlocked.Increment(ref cursor[ci]) - 1;
							cell.Idx.Array[k] = (ushort)li;
							cell.Col.Array[k] = col[i];
						}
					}
				}
				finally
				{
					ArrayPool<long>.Shared.Return(pos);
					ArrayPool<byte>.Shared.Return(col);
				}
				progress?.Invoke(Interlocked.Increment(ref done) / steps);
			});
		}
		// Sparse cells: sort by index, keep the first entry of a repeated position (it came from the earlier batch).
		long sum = 0;
		Parallel.For(0, cells.Length, () => 0L, delegate (int i, ParallelLoopState _, long local)
		{
			Cell cell = cells[i];
			if (!cell.Bits.Empty)
			{
				int c = 0;
				for (int w = 0; w < 64; w++)
				{
					c += BitOperations.PopCount(cell.Bits[w]);
				}
				cell.Count = c;
				// Full and of one colour (the bulk of a solid model): point at the shared arrays.
				Share(cell, cell.Col.Array);
				return local + c;
			}
			int n = cursor[i];
			Span<int> tmp = stackalloc int[n];
			for (int k = 0; k < n; k++)
			{
				tmp[k] = (cell.Idx[k] << 19) | (k << 8) | cell.Col[k];
			}
			tmp.Sort();
			int m = 0;
			int prev = -1;
			for (int k = 0; k < n; k++)
			{
				int idx = tmp[k] >> 19;
				if (idx == prev)
				{
					continue;
				}
				prev = idx;
				cell.Idx.Array[m] = (ushort)idx;
				cell.Col.Array[m++] = (byte)tmp[k];
			}
			if (m < cell.Idx.Length)
			{
				cell.Idx = cell.Idx.Array.AsSpan(0, m).ToArray();
				cell.Col = cell.Col.Array.AsSpan(0, m).ToArray();
			}
			cell.Count = m;
			return local + m;
		}, delegate (long local)
		{
			Interlocked.Add(ref sum, local);
		});
		result.Cells = MergeRuns(cells);
		result.Count = sum;
		return result;
	}

	/// <summary>
	/// Lets a cell kept as bits share what it can: the colour array when all its voxels have one colour, and the
	/// bits too when it is full (the bulk of a solid model).
	/// </summary>
	private static void Share(Cell cell, ReadOnlySpan<byte> col)
	{
		if (cell.Count == 0)
		{
			return;
		}
		int first = 0;
		while (cell.Bits[first] == 0)
		{
			first++;
		}
		byte colour = col[(first << 6) | BitOperations.TrailingZeroCount(cell.Bits[first])];
		if (cell.Count == 4096)
		{
			cell.Bits = AllBits;
			if (col.IndexOfAnyExcept(colour) < 0)
			{
				cell.Col = Uniform(colour);
			}
			return;
		}
		for (int w = first; w < 64; w++)
		{
			ulong word = cell.Bits[w];
			while (word != 0)
			{
				if (col[(w << 6) | BitOperations.TrailingZeroCount(word)] != colour)
				{
					return;
				}
				word &= word - 1;
			}
		}
		cell.Col = Uniform(colour);
	}

	/// <summary>One cell from the 4096 bytes of a shape's cell (0 = empty), or null when it is empty.</summary>
	internal static Cell FromBytes(int cx, int cy, int cz, byte[] src)
	{
		if (src[0] != 0 && src == CellFlood.Full(src[0]))
		{
			// Shared filled-interior cell: no need to look at its voxels.
			return NewUniform(cx, cy, cz, src[0]);
		}
		int first = src.AsSpan().IndexOfAnyExcept((byte)0);
		if (first < 0)
		{
			return null;
		}
		byte colour = src[first];
		if (first == 0 && src.AsSpan().IndexOfAnyExcept(colour) < 0)
		{
			return NewUniform(cx, cy, cz, colour);
		}
		Span<ulong> bits = stackalloc ulong[64];
		int n = BitsOf(src, bits);
		if (src.AsSpan().IndexOfAnyExcept(colour, (byte)0) < 0)
		{
			return NewOneColour(cx, cy, cz, bits, n, colour);
		}
		if (n < DenseFrom)
		{
			return NewManyColours(cx, cy, cz, bits, n, src);
		}
		// The colours stay the shape's own array.
		return new Cell { X = cx, Y = cy, Z = cz, Count = n, Bits = (n == 4096) ? AllBits : bits.ToArray(), Col = src };
	}

	/// <summary>Bit li of <paramref name="bits"/> = src[li] is not 0. Returns how many are.</summary>
	internal static int BitsOf(byte[] src, Span<ulong> bits)
	{
		int n = 0;
		for (int w = 0; w < 64; w++)
		{
			ulong word = 0;
			for (int q = 0; q < 4; q++)
			{
				Vector128<byte> v = Vector128.Create(src, w * 64 + q * 16);
				word |= (ulong)(~Vector128.ExtractMostSignificantBits(Vector128.Equals(v, Vector128<byte>.Zero)) & 0xFFFF) << (q * 16);
			}
			bits[w] = word;
			n += BitOperations.PopCount(word);
		}
		return n;
	}

	/// <summary>
	/// Source voxels straight from 16³ cells on the same grid (voxel index (x * 16 + y) * 16 + z, which
	/// is the local index used here; 0 = empty). No per-voxel list is built, so very large models fit:
	/// a full one-colour cell (the bulk of a filled interior) costs almost nothing, and the colours of a
	/// dense cell are the input array itself (copied only if this source is ever remapped).
	/// The input cells are never written.
	/// </summary>
	public static SourceVoxels FromCells(IReadOnlyList<(int cx, int cy, int cz, byte[] cell)> input, Action<float> progress = null)
	{
		Cell[] cells = new Cell[input.Count];
		long sum = 0;
		int done = 0;
		Parallel.For(0, input.Count, () => 0L, delegate (int i, ParallelLoopState _, long local)
		{
			(int cx, int cy, int cz, byte[] src) = input[i];
			Cell cell = FromBytes(cx, cy, cz, src);
			cells[i] = cell;
			if (progress != null && (Interlocked.Increment(ref done) & 1023) == 0)
			{
				progress((float)done / input.Count);
			}
			return local + (cell?.Count ?? 0);
		}, delegate (long local)
		{
			Interlocked.Add(ref sum, local);
		});
		// Empty cells would only cost time later.
		int m = 0;
		for (int i = 0; i < cells.Length; i++)
		{
			if (cells[i] != null)
			{
				cells[m++] = cells[i];
			}
		}
		if (m < cells.Length)
		{
			Array.Resize(ref cells, m);
		}
		SortCells(cells);
		return new SourceVoxels
		{
			Cells = MergeRuns(cells),
			Count = sum
		};
	}

	/// <summary>The cell order everything expects: by X, then Y, then Z.</summary>
	internal static void SortCells(Cell[] cells)
	{
		static long Key(Cell c) => VoxelsStorage.Pack(c.X << 4, c.Y << 4, c.Z << 4);
		int i = 1;
		while (i < cells.Length && Key(cells[i - 1]) < Key(cells[i]))
		{
			i++;
		}
		if (i >= cells.Length)
		{
			return;
		}
		long[] keys = new long[cells.Length];
		for (i = 0; i < cells.Length; i++)
		{
			keys[i] = Key(cells[i]);
		}
		Array.Sort(keys, cells);
	}

	/// <summary>The cells with an object for every single one, for code that takes them one by one.</summary>
	internal Cell[] SingleCells()
	{
		if (!Array.Exists(Cells, (Cell c) => c.Run > 1))
		{
			return Cells;
		}
		Cell[] all = new Cell[CellCount];
		int n = 0;
		foreach (Cell c in Cells)
		{
			for (int i = 0; i < c.Run; i++)
			{
				all[n++] = (c.Run == 1) ? c : NewUniform(c.X, c.Y, c.Z + i, c.Col[0]);
			}
		}
		return all;
	}

	/// <summary>The voxels whose colour is marked (or not marked) in <paramref name="marked"/>.</summary>
	internal SourceVoxels Only(bool[] marked, bool want)
	{
		Cell[] from = Cells;
		Cell[] cells = new Cell[from.Length];
		long sum = 0;
		Parallel.For(0, from.Length, () => 0L, delegate (int i, ParallelLoopState _, long local)
		{
			Cell c = from[i];
			if (c.Count == 0)
			{
				return local;
			}
			if (HasSharedColour(c))
			{
				if (marked[c.Col[0]] != want)
				{
					return local;
				}
				cells[i] = c;
				return local + (long)c.Count * c.Run;
			}
			Span<ushort> idx = stackalloc ushort[4096];
			Span<byte> col = stackalloc byte[4096];
			int n = Expand(c, idx, col);
			int m = 0;
			for (int k = 0; k < n; k++)
			{
				if (marked[col[k]] == want)
				{
					idx[m] = idx[k];
					col[m++] = col[k];
				}
			}
			if (m > 0)
			{
				cells[i] = (m == n) ? c : NewCell(c.X, c.Y, c.Z, idx.Slice(0, m), col.Slice(0, m), 0);
			}
			return local + m;
		}, delegate (long local)
		{
			Interlocked.Add(ref sum, local);
		});
		return new SourceVoxels { Cells = Array.FindAll(cells, (Cell c) => c != null), Count = sum };
	}

	/// <summary>Bit i of x/y/z is set when the cell has a voxel at that local coordinate.</summary>
	public static void Masks(Cell c, out int xm, out int ym, out int zm)
	{
		xm = 0;
		ym = 0;
		zm = 0;
		if (!c.Bits.Empty)
		{
			for (int w = 0; w < 64; w++)
			{
				ulong word = c.Bits[w];
				if (word == 0)
				{
					continue;
				}
				// A word is x = w >> 2, y = (w & 3) * 4 .. + 3, all 16 z each.
				xm |= 1 << (w >> 2);
				for (int r = 0; r < 4; r++)
				{
					int row = (int)((word >> (r * 16)) & 0xFFFF);
					if (row != 0)
					{
						ym |= 1 << ((w & 3) * 4 + r);
						zm |= row;
					}
				}
			}
			return;
		}
		for (int k = 0; k < c.Count; k++)
		{
			int li = c.Idx[k];
			xm |= 1 << (li >> 8);
			ym |= 1 << ((li >> 4) & 15);
			zm |= 1 << (li & 15);
		}
	}

	/// <summary>Bounding box of all voxels (false when empty).</summary>
	public bool GetBounds(out int minX, out int minY, out int minZ, out int maxX, out int maxY, out int maxZ)
	{
		int[] b = new int[6] { int.MaxValue, int.MaxValue, int.MaxValue, int.MinValue, int.MinValue, int.MinValue };
		Cell[] cells = Cells;
		// Only cells on the six outer planes can change a voxel bound.
		int left = int.MaxValue, bottom = int.MaxValue, back = int.MaxValue;
		int right = int.MinValue, top = int.MinValue, front = int.MinValue;
		for (int i = 0; i < cells.Length; i++)
		{
			if ((i & 4095) == 0) ModelMemoryWatch.Check();
			Cell c = cells[i];
			if (c.Count == 0) continue;
			left = Math.Min(left, c.X);
			bottom = Math.Min(bottom, c.Y);
			back = Math.Min(back, c.Z);
			right = Math.Max(right, c.X);
			top = Math.Max(top, c.Y);
			front = Math.Max(front, c.Z + c.Run - 1);
		}
		ParallelGrid.ForRanges(cells.Length, 128, (from, to) =>
		{
			int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue;
			int x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
			for (int i = from; i < to; i++)
			{
				if ((i & 1023) == 0) ModelMemoryWatch.Check();
				Cell c = cells[i];
				if (c.Count == 0 || (c.X != left && c.X != right && c.Y != bottom && c.Y != top &&
					c.Z != back && c.Z + c.Run - 1 != front)) continue;
				int xm = 65535, ym = 65535, zm = 65535;
				if (c.Count != 4096) Masks(c, out xm, out ym, out zm);
				x0 = Math.Min(x0, (c.X << 4) + BitOperations.TrailingZeroCount(xm));
				y0 = Math.Min(y0, (c.Y << 4) + BitOperations.TrailingZeroCount(ym));
				z0 = Math.Min(z0, (c.Z << 4) + BitOperations.TrailingZeroCount(zm));
				x1 = Math.Max(x1, (c.X << 4) + BitOperations.Log2((uint)xm));
				y1 = Math.Max(y1, (c.Y << 4) + BitOperations.Log2((uint)ym));
				z1 = Math.Max(z1, ((c.Z + c.Run - 1) << 4) + BitOperations.Log2((uint)zm));
			}
			lock (b)
			{
				b[0] = Math.Min(b[0], x0);
				b[1] = Math.Min(b[1], y0);
				b[2] = Math.Min(b[2], z0);
				b[3] = Math.Max(b[3], x1);
				b[4] = Math.Max(b[4], y1);
				b[5] = Math.Max(b[5], z1);
			}
		});
		minX = b[0];
		minY = b[1];
		minZ = b[2];
		maxX = b[3];
		maxY = b[4];
		maxZ = b[5];
		return minX <= maxX;
	}

	/// <summary>Which colours occur.</summary>
	public bool[] UsedColours()
	{
		bool[] used = new bool[256];
		Cell[] cells = Cells;
		Parallel.For(0, cells.Length, () => new bool[256], delegate (int i, ParallelLoopState _, bool[] seen)
		{
			Cell c = cells[i];
			if (c.Bits.Empty)
			{
				for (int k = 0; k < c.Count; k++)
				{
					seen[c.Col[k]] = true;
				}
				return seen;
			}
			if (HasSharedColour(c))
			{
				seen[c.Col[0]] = true;
				return seen;
			}
			for (int w = 0; w < 64; w++)
			{
				ulong word = c.Bits[w];
				while (word != 0)
				{
					seen[c.Col[(w << 6) | BitOperations.TrailingZeroCount(word)]] = true;
					word &= word - 1;
				}
			}
			return seen;
		}, delegate (bool[] seen)
		{
			lock (used)
			{
				for (int i = 0; i < 256; i++)
				{
					used[i] |= seen[i];
				}
			}
		});
		return used;
	}

	/// <summary>
	/// Replaces every colour c by map[c]. The old cell objects stay as they are (the shape a model was made from
	/// may hold the same ones).
	/// </summary>
	public void Remap(byte[] map)
	{
		Cell[] from = Cells;
		Cell[] cells = new Cell[from.Length];
		Parallel.For(0, cells.Length, () => new CellPages.Writer<byte>(131072), (i, _, pages) =>
		{
			Cell c = from[i];
			var cell = new Cell { X = c.X, Y = c.Y, Z = c.Z, Count = c.Count, Run = c.Run, Bits = c.Bits, Idx = c.Idx };
			if (HasSharedColour(c))
			{
				cell.Col = Uniform(map[c.Col[0]]);
			}
			else
			{
				Span<byte> col = stackalloc byte[c.Col.Length];
				c.Col.CopyTo(col);
				for (int k = 0; k < col.Length; k++) col[k] = map[col[k]];
				if (!cell.Bits.Empty) Share(cell, col);
				if (cell.Col.Empty) cell.Col = pages.Append(col);
			}
			cells[i] = cell;
			return pages;
		}, _ => { });
		Cells = MergeRuns(cells);
	}
}
