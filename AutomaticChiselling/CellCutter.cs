using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace AutomaticChiselling;

/// <summary>
/// Cuts the voxels of a model into 16³ cells on a grid that is shifted against the one they are kept on.
/// The model's blocks and the cells of a saved file are made this way. Works column by column along z (on all
/// cores): where the model is solid, or empty, over many cells the whole stretch is passed in one step, so the
/// work and the memory follow the model's surface and not its volume.
/// </summary>
internal static class CellCutter
{
	/// <summary>Takes the cells of one range of columns, in order.</summary>
	public interface ISink
	{
		/// <summary><paramref name="run"/> full cells of one colour from (x, y, z) on along z.</summary>
		void Full(int x, int y, int z, int run, byte colour);

		/// <summary>
		/// One cell with <paramref name="count"/> voxels. <paramref name="col"/> holds a colour per local index, or
		/// is null when all voxels have <paramref name="colour"/>. The arrays are reused: copy what is kept.
		/// </summary>
		void Part(int x, int y, int z, ulong[] bits, int count, byte[] col, byte colour);
	}

	/// <summary>The cells of one column (x, y) of the source: first index and one past the last.</summary>
	private struct Column
	{
		public int From, To;
	}

	/// <summary>The source's columns by (x, y).</summary>
	private sealed class ColumnIndex
	{
		public readonly List<long> Keys = new List<long>();

		public readonly Dictionary<long, Column> Columns;

		public ColumnIndex(SourceVoxels.Cell[] cells)
		{
			for (int i = 0; i < cells.Length; i++)
			{
				if (i == 0 || cells[i].Y != cells[i - 1].Y || cells[i].X != cells[i - 1].X)
				{
					Keys.Add(Key(cells[i].X, cells[i].Y));
				}
			}
			Columns = new Dictionary<long, Column>(Keys.Count, KeyHash.Instance);
			int from = 0;
			for (int i = 1; i <= cells.Length; i++)
			{
				if (i == cells.Length || cells[i].Y != cells[i - 1].Y || cells[i].X != cells[i - 1].X)
				{
					Columns.Add(Key(cells[from].X, cells[from].Y), new Column { From = from, To = i });
					from = i;
				}
			}
		}
	}

	/// <summary>
	/// Hash for dictionaries of columns. The hash a long has of its own is x ^ y here: a square of 1000 x 1000
	/// columns shares a thousand hashes, and every look-up walks through a thousand columns.
	/// </summary>
	internal sealed class KeyHash : IEqualityComparer<long>
	{
		public static readonly KeyHash Instance = new KeyHash();

		public bool Equals(long a, long b)
		{
			return a == b;
		}

		public int GetHashCode(long key)
		{
			return (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 32);
		}
	}

	internal static long Key(int x, int y)
	{
		return ((long)x << 32) | (uint)(y ^ int.MinValue);
	}

	internal static int KeyX(long key)
	{
		return (int)(key >> 32);
	}

	internal static int KeyY(long key)
	{
		return (int)(uint)key ^ int.MinValue;
	}

	/// <summary>
	/// Cuts <paramref name="source"/> so that voxel (originX, originY, originZ) becomes (0, 0, 0) of cell
	/// (0, 0, 0). Every range of columns gets its own sink from <paramref name="newSink"/>; they come back in
	/// the order of the cells (x, then y, then z). The sinks are used from several threads, each by one at a time.
	/// </summary>
	public static T[] Run<T>(SourceVoxels source, int originX, int originY, int originZ, Func<T> newSink, Action<float> progress = null) where T : ISink
	{
		SourceVoxels.Cell[] cells = source.Cells;
		if (cells.Length == 0)
		{
			return Array.Empty<T>();
		}
		ColumnIndex index = new ColumnIndex(cells);
		int qx = originX >> 4, qy = originY >> 4, qz = originZ >> 4;
		int lx = originX & 15, ly = originY & 15, lz = originZ & 15;
		// A source column reaches into the columns below it on each shifted axis.
		long[] keys = new long[index.Keys.Count * ((lx > 0) ? 2 : 1) * ((ly > 0) ? 2 : 1)];
		int n = 0;
		foreach (long key in index.Keys)
		{
			int x = KeyX(key) - qx, y = KeyY(key) - qy;
			for (int dx = (lx > 0) ? 1 : 0; dx >= 0; dx--)
			{
				for (int dy = (ly > 0) ? 1 : 0; dy >= 0; dy--)
				{
					keys[n++] = Key(x - dx, y - dy);
				}
			}
		}
		Array.Sort(keys);
		n = 0;
		for (int i = 0; i < keys.Length; i++)
		{
			if (i == 0 || keys[i] != keys[i - 1])
			{
				keys[n++] = keys[i];
			}
		}
		int parts = Math.Clamp(n / 4, 1, Environment.ProcessorCount * 8);
		T[] sinks = new T[parts];
		int done = 0;
		Parallel.For(0, parts, delegate (int p)
		{
			T sink = newSink();
			Worker w = new Worker(cells, index.Columns, qx, qy, qz, lx, ly, lz);
			int to = (int)((long)n * (p + 1) / parts);
			for (int i = (int)((long)n * p / parts); i < to; i++)
			{
				w.Column(KeyX(keys[i]), KeyY(keys[i]), sink);
			}
			sinks[p] = sink;
			progress?.Invoke((float)Interlocked.Increment(ref done) / parts);
		});
		return sinks;
	}

	/// <summary>See <see cref="SourceVoxels.Recut"/>.</summary>
	internal static SourceVoxels Cut(SourceVoxels source, int originX, int originY, int originZ, Action<float> progress)
	{
		SourceVoxels.Cell[] from = source.Cells;
		SourceVoxels.Cell[] cells;
		if (((originX | originY | originZ) & 15) == 0)
		{
			// The same cells, only numbered from another corner.
			int qx = originX >> 4, qy = originY >> 4, qz = originZ >> 4;
			cells = new SourceVoxels.Cell[from.Length];
			Parallel.For(0, from.Length, delegate (int i)
			{
				SourceVoxels.Cell c = from[i];
				cells[i] = new SourceVoxels.Cell { X = c.X - qx, Y = c.Y - qy, Z = c.Z - qz, Count = c.Count, Run = c.Run, Bits = c.Bits, Col = c.Col, Idx = c.Idx };
			});
			return new SourceVoxels { Cells = cells, Count = source.Count };
		}
		CellSink[] sinks = Run(source, originX, originY, originZ, () => new CellSink(), progress);
		int n = 0;
		foreach (CellSink s in sinks)
		{
			n += s.Cells.Count;
		}
		cells = new SourceVoxels.Cell[n];
		n = 0;
		for (int i = 0; i < sinks.Length; i++)
		{
			sinks[i].Cells.CopyTo(cells, n);
			n += sinks[i].Cells.Count;
			sinks[i] = null;
		}
		return new SourceVoxels { Cells = cells, Count = source.Count };
	}

	private sealed class CellSink : ISink
	{
		public readonly List<SourceVoxels.Cell> Cells = new List<SourceVoxels.Cell>();

		private readonly BitsCache cache = new BitsCache();

		public void Full(int x, int y, int z, int run, byte colour)
		{
			Cells.Add(SourceVoxels.NewUniform(x, y, z, colour, run));
		}

		public void Part(int x, int y, int z, ulong[] bits, int count, byte[] col, byte colour)
		{
			Cells.Add((col == null) ? SourceVoxels.NewOneColour(x, y, z, bits, count, colour, cache) : SourceVoxels.NewManyColours(x, y, z, bits, count, col, cache));
		}
	}

	/// <summary>Cuts columns one after another; one per thread.</summary>
	private sealed class Worker
	{
		private readonly SourceVoxels.Cell[] cells;

		private readonly Dictionary<long, Column> columns;

		private readonly int qx, qy, qz, lx, ly, lz;

		// The up to four source columns a column is made of: by (x + 1 ? 2 : 0) + (y + 1 ? 1 : 0).
		private readonly int[] at = new int[4];

		private readonly int[] end = new int[4];

		private readonly ulong[] bits = new ulong[64];

		private readonly byte[] col = new byte[4096];

		private readonly ulong[] listBits = new ulong[64];
		private readonly byte[] readColours = new byte[4096];
		private readonly ushort[] listIndices = new ushort[4096];

		private readonly byte[] listCol = new byte[4096];

		/// <summary>Colour of the cell being put together: -1 = no voxel yet, -2 = several (they are in <see cref="col"/>).</summary>
		private int colour;

		public Worker(SourceVoxels.Cell[] cells, Dictionary<long, Column> columns, int qx, int qy, int qz, int lx, int ly, int lz)
		{
			this.cells = cells;
			this.columns = columns;
			this.qx = qx;
			this.qy = qy;
			this.qz = qz;
			this.lx = lx;
			this.ly = ly;
			this.lz = lz;
		}

		public void Column<T>(int x, int y, T sink) where T : ISink
		{
			int high = (lz > 0) ? 1 : 0; // a cell also reaches into the next source cell along z
			int z = int.MaxValue;
			for (int s = 0; s < 4; s++)
			{
				at[s] = end[s] = 0;
				if (((s & 2) != 0 && lx == 0) || ((s & 1) != 0 && ly == 0))
				{
					continue;
				}
				if (columns.TryGetValue(Key(x + qx + (s >> 1), y + qy + (s & 1)), out Column c))
				{
					at[s] = c.From;
					end[s] = c.To;
					z = Math.Min(z, cells[c.From].Z - high);
				}
			}
			// z counts source cells here: the cell being made starts inside source cell z, at lz.
			while (true)
			{
				int step = int.MaxValue;
				int full = -1; // colour when the cell is full of it; -2 = it is not
				bool any = false;
				for (int s = 0; s < 4; s++)
				{
					if (((s & 2) != 0 && lx == 0) || ((s & 1) != 0 && ly == 0))
					{
						continue;
					}
					while (at[s] < end[s] && cells[at[s]].Z + cells[at[s]].Run <= z)
					{
						at[s]++;
					}
					if (at[s] == end[s])
					{
						full = -2;
						continue;
					}
					SourceVoxels.Cell c = cells[at[s]];
					int same; // for how many cells from here on this source column looks the same
					if (c.Z > z)
					{
						full = -2;
						same = c.Z - z - high;
						any |= same <= 0;
					}
					else
					{
						any = true;
						same = SourceVoxels.IsUniformFull(c) ? (c.Z + c.Run - z - high) : 0;
						if (same <= 0 || (full != -1 && full != c.Col[0]))
						{
							full = -2;
						}
						else if (full == -1)
						{
							full = c.Col[0];
						}
					}
					step = Math.Min(step, Math.Max(1, same));
				}
				if (step == int.MaxValue)
				{
					return; // past the end of every column
				}
				if (!any)
				{
					z += step;
					continue;
				}
				if (full >= 0)
				{
					sink.Full(x, y, z - qz, step, (byte)full);
					z += step;
					continue;
				}
				Assemble(x, y, z, sink);
				z++;
			}
		}

		private void Assemble<T>(int x, int y, int z, T sink) where T : ISink
		{
			Array.Clear(bits);
			colour = -1;
			for (int s = 0; s < 4; s++)
			{
				for (int i = at[s]; i < end[s] && cells[i].Z <= z + 1; i++)
				{
					SourceVoxels.Cell c = cells[i];
					if (c.Z <= z)
					{
						Add(c, s, 0);
					}
					if (lz > 0 && c.Z + c.Run > z + 1)
					{
						Add(c, s, 1);
					}
				}
			}
			int n = 0;
			foreach (ulong w in bits)
			{
				n += BitOperations.PopCount(w);
			}
			if (n == 0)
			{
				return;
			}
			if (colour == -2)
			{
				// The cells it was cut from have several colours, this piece may still have only one.
				int one = -1;
				for (int w = 0; w < 64 && one != -2; w++)
				{
					ulong word = bits[w];
					while (word != 0)
					{
						byte v = col[(w << 6) | BitOperations.TrailingZeroCount(word)];
						word &= word - 1;
						if (one == -1)
						{
							one = v;
						}
						else if (one != v)
						{
							one = -2;
							break;
						}
					}
				}
				colour = one;
			}
			if (colour == -2)
			{
				sink.Part(x, y, z - qz, bits, n, col, 0);
			}
			else if (n == 4096)
			{
				sink.Full(x, y, z - qz, 1, (byte)colour);
			}
			else
			{
				sink.Part(x, y, z - qz, bits, n, null, (byte)colour);
			}
		}

		/// <summary>Adds the part of source cell <paramref name="c"/> that lies in the cell being made (slot: see <see cref="at"/>, high: the next cell along z).</summary>
		private void Add(SourceVoxels.Cell c, int slot, int high)
		{
			ulong[] from = c.Bits.Array;
			byte[] colours = c.Col.Array;
			if (colours == null) c.Col.CopyTo(colours = readColours);
			int one;
			if (c.Bits.Empty)
			{
				Array.Clear(listBits);
				one = c.Col[0];
				ushort[] indices = c.Idx.Array;
				if (indices == null) c.Idx.CopyTo(indices = listIndices);
				for (int k = 0; k < c.Count; k++)
				{
					int li = indices[k];
					listBits[li >> 6] |= 1UL << (li & 63);
					listCol[li] = colours[k];
					if (colours[k] != one)
					{
						one = -2;
					}
				}
				from = listBits;
				colours = listCol;
			}
			else
			{
				if (from == null) c.Bits.CopyTo(from = listBits);
				one = SourceVoxels.HasSharedColour(c) ? c.Col[0] : -2;
			}
			if (colour == -1)
			{
				colour = one;
			}
			else if (colour != one && colour != -2)
			{
				// From one colour to several: the voxels so far get theirs written down.
				Array.Fill(col, (byte)colour);
				colour = -2;
			}
			int x0 = ((slot & 2) != 0) ? 0 : lx, x1 = ((slot & 2) != 0) ? lx : 16;
			int y0 = ((slot & 1) != 0) ? 0 : ly, y1 = ((slot & 1) != 0) ? ly : 16;
			int dx = ((slot & 2) != 0) ? (16 - lx) : -lx;
			int dy = ((slot & 1) != 0) ? (16 - ly) : -ly;
			for (int x = x0; x < x1; x++)
			{
				for (int y = y0; y < y1; y++)
				{
					int a = (x << 8) | (y << 4);
					uint row = (uint)(from[a >> 6] >> (a & 63)) & 0xFFFF;
					row = (high == 0) ? (row >> lz) : ((row << (16 - lz)) & 0xFFFF);
					if (row == 0)
					{
						continue;
					}
					int b = ((x + dx) << 8) | ((y + dy) << 4);
					bits[b >> 6] |= (ulong)row << (b & 63);
					if (colour == -2)
					{
						if (high == 0)
						{
							colours.AsSpan(a + lz, 16 - lz).CopyTo(col.AsSpan(b));
						}
						else
						{
							colours.AsSpan(a, lz).CopyTo(col.AsSpan(b + 16 - lz));
						}
					}
				}
			}
		}
	}
}
