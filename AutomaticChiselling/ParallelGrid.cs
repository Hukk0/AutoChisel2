using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace AutomaticChiselling;

/// <summary>Multi-core helpers for big voxel grids.</summary>
internal static class ParallelGrid
{
	/// <summary>Grid occupancy for <see cref="FindOutside"/>.</summary>
	public interface ISolid
	{
		bool Get(int x, int y, int z);

		/// <summary>True when cells z0..z0+15 of row (x, y) are all empty (z0 is a multiple of 16, z0 + 16 &lt;= sz). False when unsure.</summary>
		bool Empty16(int x, int y, int z0);
	}

	/// <summary>Solid = non-zero cell of a byte[x, y, z] array.</summary>
	public readonly struct ByteGridSolid : ISolid
	{
		private readonly byte[,,] grid;

		private readonly int sy;

		private readonly int sz;

		public ByteGridSolid(byte[,,] grid)
		{
			this.grid = grid;
			sy = grid.GetLength(1);
			sz = grid.GetLength(2);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Get(int x, int y, int z)
		{
			return Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(grid), (nint)(((long)x * sy + y) * sz + z)) != 0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Empty16(int x, int y, int z0)
		{
			ref byte p = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(grid), (nint)(((long)x * sy + y) * sz + z0));
			return (Unsafe.ReadUnaligned<ulong>(ref p) | Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref p, 8))) == 0;
		}
	}

	/// <summary>16 bits starting at bit <paramref name="idx"/> (may cross a word).</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static int GetBits16(ulong[] bits, long idx)
	{
		long w = idx >> 6;
		int s = (int)(idx & 63);
		ulong v = bits[w] >> s;
		if (s > 48)
		{
			v |= bits[w + 1] << (64 - s);
		}
		return (int)(v & 0xFFFF);
	}

	/// <summary>Sets bits from..to (inclusive) word by word.</summary>
	private static void SetRange(ulong[] bits, long from, long to)
	{
		long w0 = from >> 6;
		long w1 = to >> 6;
		ulong lo = ulong.MaxValue << (int)(from & 63);
		ulong hi = ulong.MaxValue >> (63 - (int)(to & 63));
		if (w0 == w1)
		{
			bits[w0] |= lo & hi;
			return;
		}
		bits[w0] |= lo;
		for (long w = w0 + 1; w < w1; w++)
		{
			bits[w] = ulong.MaxValue;
		}
		bits[w1] |= hi;
	}

	/// <summary>
	/// Cells that are empty and 6-connected to the grid boundary, as bits at x * plane + y * sz + z.
	/// Each x plane starts on a 64-bit word, so threads that own different planes never share a word.
	/// The grid is split into slabs along X; each slab is flooded on its own core, and slabs re-read
	/// their neighbours' border planes until nothing changes anywhere.
	/// </summary>
	public static ulong[] FindOutside<T>(T solid, int sx, int sy, int sz, out long plane) where T : struct, ISolid
	{
		long pl = ((long)sy * sz + 63) & ~63L;
		plane = pl;
		ulong[] outside = new ulong[sx * pl >> 6];
		int slabs = Math.Clamp(sx / 4, 1, Environment.ProcessorCount * 2);
		int[] x0 = new int[slabs + 1];
		for (int s = 0; s <= slabs; s++)
		{
			x0[s] = (int)((long)sx * s / slabs);
		}
		bool[] changed = new bool[slabs];
		bool[] changedBefore = new bool[slabs];
		bool first = true;
		while (true)
		{
			bool any = false;
			bool firstRound = first;
			Parallel.For(0, slabs, () => new Stack<long>(), delegate (int s, ParallelLoopState _, Stack<long> stack)
			{
				Flood<T> f = new Flood<T>(solid, outside, pl, sy, sz, x0[s], x0[s + 1], stack);
				if (firstRound)
				{
					f.SeedBoundary(sx);
				}
				// Border planes of the neighbours: read only when they changed since we last looked.
				if (s > 0 && (firstRound || changedBefore[s - 1]))
				{
					f.SeedFromPlane(x0[s] - 1, x0[s]);
				}
				if (s + 1 < slabs && (firstRound || changedBefore[s + 1]))
				{
					f.SeedFromPlane(x0[s + 1], x0[s + 1] - 1);
				}
				changed[s] = f.Marked > 0;
				if (f.Marked > 0)
				{
					Volatile.Write(ref any, true);
				}
				return stack;
			}, delegate
			{
			});
			first = false;
			if (!any)
			{
				break;
			}
			bool[] t = changedBefore;
			changedBefore = changed;
			changed = t;
		}
		return outside;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static bool GetBit(ulong[] bits, long idx)
	{
		return ((bits[idx >> 6] >> (int)(idx & 63)) & 1) != 0;
	}

	private struct Flood<T> where T : struct, ISolid
	{
		private readonly T solid;

		private readonly ulong[] outside;

		private readonly long plane;

		private readonly int sy;

		private readonly int sz;

		private readonly int xa;

		private readonly int xb;

		private readonly Stack<long> stack;

		public long Marked;

		public Flood(T solid, ulong[] outside, long plane, int sy, int sz, int xa, int xb, Stack<long> stack)
		{
			this.solid = solid;
			this.outside = outside;
			this.plane = plane;
			this.sy = sy;
			this.sz = sz;
			this.xa = xa;
			this.xb = xb;
			this.stack = stack;
			Marked = 0L;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool Free(int x, int y, int z)
		{
			return !GetBit(outside, x * plane + (long)y * sz + z) && !solid.Get(x, y, z);
		}

		public void SeedBoundary(int sx)
		{
			for (int x = xa; x < xb; x++)
			{
				bool wholePlane = x == 0 || x == sx - 1;
				for (int y = 0; y < sy; y++)
				{
					if (wholePlane || y == 0 || y == sy - 1)
					{
						for (int z = 0; z < sz; z++)
						{
							Start(x, y, z);
						}
					}
					else
					{
						Start(x, y, 0);
						Start(x, y, sz - 1);
					}
				}
			}
		}

		/// <summary>Floods from cells of plane <paramref name="own"/> whose neighbour in <paramref name="other"/> is outside.</summary>
		public void SeedFromPlane(int other, int own)
		{
			for (int y = 0; y < sy; y++)
			{
				long ob = other * plane + (long)y * sz;
				for (int z = 0; z < sz; z++)
				{
					if (GetBit(outside, ob + z))
					{
						Start(own, y, z);
					}
				}
			}
		}

		private void Start(int x, int y, int z)
		{
			if (!Free(x, y, z))
			{
				return;
			}
			stack.Push(Pack(x, y, z));
			while (stack.Count > 0)
			{
				long p = stack.Pop();
				int cx = (int)(p >> 42);
				int cy = (int)((p >> 21) & 0x1FFFFF);
				int cz = (int)(p & 0x1FFFFF);
				if (!Free(cx, cy, cz))
				{
					continue;
				}
				long rb = cx * plane + (long)cy * sz;
				// Extend the run; whole empty 16-cell pieces are taken in one step.
				int lo = cz;
				while (lo > 0)
				{
					if ((lo & 15) == 0 && lo >= 16 && solid.Empty16(cx, cy, lo - 16) && GetBits16(outside, rb + lo - 16) == 0)
					{
						lo -= 16;
					}
					else if (Free(cx, cy, lo - 1))
					{
						lo--;
					}
					else
					{
						break;
					}
				}
				int hi = cz;
				while (hi + 1 < sz)
				{
					if (((hi + 1) & 15) == 0 && hi + 17 <= sz && solid.Empty16(cx, cy, hi + 1) && GetBits16(outside, rb + hi + 1) == 0)
					{
						hi += 16;
					}
					else if (Free(cx, cy, hi + 1))
					{
						hi++;
					}
					else
					{
						break;
					}
				}
				SetRange(outside, rb + lo, rb + hi);
				Marked += hi - lo + 1;
				if (cx > xa)
				{
					PushRuns(cx - 1, cy, lo, hi);
				}
				if (cx + 1 < xb)
				{
					PushRuns(cx + 1, cy, lo, hi);
				}
				if (cy > 0)
				{
					PushRuns(cx, cy - 1, lo, hi);
				}
				if (cy + 1 < sy)
				{
					PushRuns(cx, cy + 1, lo, hi);
				}
			}
		}

		private void PushRuns(int x, int y, int lo, int hi)
		{
			bool inRun = false;
			long rb = x * plane + (long)y * sz;
			for (int z = lo; z <= hi; z++)
			{
				if ((z & 15) == 0 && z + 15 <= hi)
				{
					int bits = GetBits16(outside, rb + z);
					if (bits == 0xFFFF)
					{
						// Already outside: nothing to start here.
						inRun = false;
						z += 15;
						continue;
					}
					if (bits == 0 && solid.Empty16(x, y, z))
					{
						if (!inRun)
						{
							stack.Push(Pack(x, y, z));
							inRun = true;
						}
						z += 15;
						continue;
					}
				}
				if (Free(x, y, z))
				{
					if (!inRun)
					{
						stack.Push(Pack(x, y, z));
						inRun = true;
					}
				}
				else
				{
					inRun = false;
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static long Pack(int x, int y, int z)
		{
			return ((long)x << 42) | ((long)y << 21) | (uint)z;
		}
	}

	/// <summary>
	/// Runs body(i) for i in [0, count), heaviest items first and one item per grab, so a few heavy
	/// items do not end up queued behind each other on one thread while the other cores idle.
	/// </summary>
	public static void ForHeavyFirst(int count, Func<int, long> weight, Action<int> body)
	{
		int[] order = new int[count];
		long[] w = new long[count];
		for (int i = 0; i < count; i++)
		{
			order[i] = i;
			w[i] = -weight(i);
		}
		Array.Sort(w, order);
		Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(order, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), body);
	}

	/// <summary>Splits [0, count) into about one range per core (fewer for small counts) and runs them in parallel.</summary>
	public static void ForRanges(int count, int minPerRange, Action<int, int> body)
	{
		if (count <= 0)
		{
			return;
		}
		int parts = Math.Clamp(count / Math.Max(1, minPerRange), 1, Environment.ProcessorCount * 2);
		if (parts == 1)
		{
			body(0, count);
			return;
		}
		Parallel.For(0, parts, delegate (int p)
		{
			body((int)((long)count * p / parts), (int)((long)count * (p + 1) / parts));
		});
	}
}
