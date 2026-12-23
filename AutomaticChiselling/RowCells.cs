using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace AutomaticChiselling;

/// <summary>
/// Turns rows of solid stretches (see <see cref="GeneratedShape.FillRows"/>) into 16³ cells, sixteen by sixteen
/// rows at a time, on all cores. What all 256 rows of such a tile cover from end to end becomes one entry for the
/// whole stretch of cells; only the cells that are partly filled are drawn.
/// </summary>
internal static class RowCells
{
	public static SourceVoxels Make(int x0, int y0, int x1, int y1, GeneratedShape.RowFiller rows)
	{
		int tx0 = x0 >> 4, ty0 = y0 >> 4;
		int tw = (x1 - 1 >> 4) - tx0 + 1, th = (y1 - 1 >> 4) - ty0 + 1;
		long tiles = (long)tw * th;
		// Many more parts than cores: the middle of a ball is more work than its edge.
		int parts = (int)Math.Clamp(tiles / 4, 1, Environment.ProcessorCount * 16);
		List<SourceVoxels.Cell>[] made = new List<SourceVoxels.Cell>[parts];
		long[] counts = new long[parts];
		int next = -1, done = 0;
		long bytes = 0;
		// Part after part in order, whoever is free takes the next (and not a fixed share for everyone).
		void Work(int _)
		{
			Tile tile = new Tile();
			int p;
			while ((p = Interlocked.Increment(ref next)) < parts)
			{
				List<SourceVoxels.Cell> list = new List<SourceVoxels.Cell>();
				long to = tiles * (p + 1) / parts;
				for (long t = tiles * p / parts; t < to; t++)
				{
					if ((t & 63) == 0) ModelMemoryWatch.Check();
					int tx = tx0 + (int)(t / th), ty = ty0 + (int)(t % th);
					counts[p] += tile.Make(tx, ty, Math.Max(x0, tx << 4), Math.Max(y0, ty << 4), Math.Min(x1, tx + 1 << 4), Math.Min(y1, ty + 1 << 4), rows, list);
				}
				made[p] = list;
				long size = 0;
				foreach (SourceVoxels.Cell c in list)
				{
					size += 96 + c.Idx.Length * 3 + ((c.Bits.Empty || SourceVoxels.IsUniformFull(c)) ? 0 : (SourceVoxels.HasSharedColour(c) ? 540 : 4700));
				}
				size = Interlocked.Add(ref bytes, size);
				// Looked at again and again while the model grows: the cells still to come, and the blocks, the
				// preview and the file made of them all (about 2.5 times the cells themselves).
				if (Interlocked.Increment(ref done) % 32 == 0)
				{
					double all = (double)size * parts / done;
					double need = all * 3.5 - size;
					GeneratorTools.CheckBytes(need, Math.Min(1.2e9, need * 1.8)); // (the preview: measured on balls)
				}
			}
		}
		try
		{
			Parallel.For(0, Math.Min(parts, ModWorkers.Count), delegate (int i)
			{
				try
				{
					Work(i);
				}
				catch
				{
					Interlocked.Exchange(ref next, parts); // the others need not finish either
					throw;
				}
			});
		}
		catch (AggregateException e)
		{
			// One readable message, not "one or more errors" and the same one from every thread.
			ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();
		}
		int n = 0;
		long count = 0;
		for (int p = 0; p < parts; p++)
		{
			n += made[p].Count;
			count += counts[p];
		}
		SourceVoxels.Cell[] cells = new SourceVoxels.Cell[n];
		n = 0;
		for (int p = 0; p < parts; p++)
		{
			made[p].CopyTo(cells, n);
			n += made[p].Count;
			made[p] = null;
		}
		return new SourceVoxels { Cells = cells, Count = count };
	}

	/// <summary>The rows over one 16 x 16 square, and what is needed to make cells of them. One per thread.</summary>
	private sealed class Tile
	{
		private readonly RowRuns[] rows = new RowRuns[256];

		// Per cell along z, first as differences: rows that touch it, rows that cover it from end to end, and the
		// sum and the sum of squares of the colours of those. All covered and sum² = 256 * squares: one colour.
		private int[] touch = new int[64], cover = new int[64], sum = new int[64], squares = new int[64];

		/// <summary>Per cell: the first partly filled cell from it on, as its number.</summary>
		private int[] nextPart = new int[64];

		private int[] partZ = new int[16];

		private ulong[] bits = new ulong[16 * 64];

		/// <summary>Colour of a partly filled cell: -1 none yet, -2 several (then they are in <see cref="colours"/>).</summary>
		private int[] colour = new int[16];

		private byte[][] colours = new byte[16][];

		private readonly BitsCache cache = new BitsCache();

		public Tile()
		{
			for (int i = 0; i < 256; i++)
			{
				rows[i] = new RowRuns();
			}
		}

		public long Make(int tx, int ty, int x0, int y0, int x1, int y1, GeneratedShape.RowFiller fill, List<SourceVoxels.Cell> into)
		{
			int low = int.MaxValue, high = int.MinValue;
			for (int i = 0; i < 256; i++)
			{
				rows[i].Count = 0;
			}
			for (int x = x0; x < x1; x++)
			{
				for (int y = y0; y < y1; y++)
				{
					RowRuns r = rows[(x & 15) << 4 | (y & 15)];
					fill(x, y, r);
					if (r.Count > 0)
					{
						low = Math.Min(low, r.From[0]);
						high = Math.Max(high, r.To[r.Count - 1]);
					}
				}
			}
			if (low >= high)
			{
				return 0;
			}
			int cz0 = low >> 4;
			int nz = (high - 1 >> 4) - cz0 + 1;
			if (touch.Length <= nz)
			{
				int size = nz + nz / 2 + 1;
				touch = new int[size];
				cover = new int[size];
				sum = new int[size];
				squares = new int[size];
				nextPart = new int[size];
			}
			Array.Clear(touch, 0, nz + 1);
			Array.Clear(cover, 0, nz + 1);
			Array.Clear(sum, 0, nz + 1);
			Array.Clear(squares, 0, nz + 1);
			foreach (RowRuns r in rows)
			{
				for (int i = 0; i < r.Count; i++)
				{
					int a = r.From[i], b = r.To[i];
					touch[(a >> 4) - cz0]++;
					touch[(b - 1 >> 4) - cz0 + 1]--;
					int first = (a + 15 >> 4) - cz0, end = (b >> 4) - cz0;
					if (first < end)
					{
						int c = r.Colour[i];
						cover[first]++;
						cover[end]--;
						sum[first] += c;
						sum[end] -= c;
						squares[first] += c * c;
						squares[end] -= c * c;
					}
				}
			}
			int parts = 0;
			for (int z = 0, t = 0, n = 0, s = 0, q = 0; z < nz; z++)
			{
				t += touch[z];
				n += cover[z];
				s += sum[z];
				q += squares[z];
				touch[z] = t;
				if (n == 256 && (long)s * s == 256L * q)
				{
					cover[z] = s >> 8; // full, of this colour
					continue;
				}
				cover[z] = 0;
				if (t > 0)
				{
					if (parts == partZ.Length)
					{
						Array.Resize(ref partZ, parts * 2);
						Array.Resize(ref bits, parts * 2 * 64);
						Array.Resize(ref colour, parts * 2);
						Array.Resize(ref colours, parts * 2);
					}
					partZ[parts] = z;
					colour[parts] = -1;
					parts++;
				}
			}
			for (int z = nz - 1, p = parts; z >= 0; z--)
			{
				if (p > 0 && partZ[p - 1] == z)
				{
					p--;
				}
				nextPart[z] = p;
			}
			if (parts > 0)
			{
				Array.Clear(bits, 0, parts * 64);
				Draw(cz0, parts);
			}
			long count = 0;
			for (int z = 0, p = 0; z < nz; z++)
			{
				if (cover[z] != 0)
				{
					int run = 1;
					while (z + run < nz && cover[z + run] == cover[z])
					{
						run++;
					}
					into.Add(SourceVoxels.NewUniform(tx, ty, cz0 + z, (byte)cover[z], run));
					count += 4096L * run;
					z += run - 1;
					continue;
				}
				if (p == parts || partZ[p] != z)
				{
					continue;
				}
				ReadOnlySpan<ulong> cell = bits.AsSpan(p * 64, 64);
				int n = 0;
				foreach (ulong w in cell)
				{
					n += System.Numerics.BitOperations.PopCount(w);
				}
				count += n;
				into.Add((colour[p] >= 0) ? SourceVoxels.NewOneColour(tx, ty, cz0 + z, cell, n, (byte)colour[p], cache)
					: SourceVoxels.NewManyColours(tx, ty, cz0 + z, cell, n, colours[p], cache));
				p++;
			}
			return count;
		}

		/// <summary>Draws the rows into the partly filled cells, passing over the full ones.</summary>
		private void Draw(int cz0, int parts)
		{
			for (int row = 0; row < 256; row++)
			{
				RowRuns r = rows[row];
				int word = row >> 2, at = (row & 3) << 4;
				for (int i = 0; i < r.Count; i++)
				{
					int a = r.From[i], b = r.To[i];
					byte c = r.Colour[i];
					for (int p = nextPart[(a >> 4) - cz0]; p < parts; p++)
					{
						int z = partZ[p] + cz0 << 4;
						if (z >= b)
						{
							break;
						}
						int from = Math.Max(a - z, 0), to = Math.Min(b - z, 16);
						bits[p * 64 + word] |= (((1UL << (to - from)) - 1) << from) << at;
						if (colour[p] == c)
						{
							continue;
						}
						if (colour[p] == -1)
						{
							colour[p] = c;
							continue;
						}
						if (colour[p] != -2)
						{
							colours[p] ??= new byte[4096];
							Array.Fill(colours[p], (byte)colour[p]);
							colour[p] = -2;
						}
						colours[p].AsSpan(row << 4 | from, to - from).Fill(c);
					}
				}
			}
		}
	}
}
