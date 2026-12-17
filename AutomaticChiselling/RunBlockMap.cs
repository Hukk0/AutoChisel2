using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// The blocks of a very large model. Reads like a dictionary from position to block, but equal blocks that
/// follow each other are one entry, so a solid inside of hundreds of millions of blocks costs next to nothing.
///
/// The entries lie in columns along the z axis the source voxels have. A turned or mirrored placement only
/// changes how a place in the columns translates to a block position (and the insides of the blocks); so the
/// long stretches of a solid model stay long whichever way it is turned.
/// </summary>
internal sealed class RunBlockMap : IReadOnlyDictionary<BlockPos, VoxelBlockData>
{
	/// <summary>
	/// Where a cell of the source's (shifted) grid lands: source axis j becomes world axis <see cref="Axis"/>[j],
	/// block coordinate = cell coordinate * <see cref="Sign"/>[j] + <see cref="Offset"/>[j], and inside the block
	/// the voxels run the other way where the sign is -1.
	/// </summary>
	public sealed class Placement
	{
		public readonly int[] Axis = new int[3];

		public readonly int[] Sign = new int[3];

		public readonly int[] Offset = new int[3];

		/// <summary>The source voxel that is voxel 0 of cell 0 on the shifted grid.</summary>
		public readonly int[] Origin = new int[3];

		public bool Straight => Axis[0] == 0 && Axis[1] == 1 && Sign[0] > 0 && Sign[1] > 0 && Sign[2] > 0;
	}

	// Column c: entries first[c] .. first[c + 1] - 1, ascending along the column.
	private readonly long[] columns;

	private readonly Dictionary<long, int> columnAt;

	private readonly int[] first;

	private readonly int[] start;

	private readonly int[] length;

	private readonly VoxelBlockData[] data;

	private readonly Placement place;

	private readonly long total;

	public Vec3i MinPos { get; }

	public Vec3i MaxPos { get; }

	/// <summary>Every entry's block and how many blocks it stands for.</summary>
	public VoxelBlockData[] EntryData => data;

	public int[] EntryLength => length;

	private RunBlockMap(Placement place, Sink[] parts)
	{
		this.place = place;
		int n = 0, cols = 0;
		foreach (Sink p in parts)
		{
			n += p.Data.Count;
			cols += p.Columns.Count;
		}
		columns = new long[cols];
		first = new int[cols + 1];
		start = new int[n];
		length = new int[n];
		data = new VoxelBlockData[n];
		columnAt = new Dictionary<long, int>(cols, CellCutter.KeyHash.Instance);
		n = cols = 0;
		for (int i = 0; i < parts.Length; i++)
		{
			Sink p = parts[i];
			for (int c = 0; c < p.Columns.Count; c++)
			{
				columns[cols] = p.Columns[c];
				first[cols] = n + p.First[c];
				columnAt.Add(p.Columns[c], cols++);
			}
			p.Start.CopyTo(start, n);
			p.Length.CopyTo(length, n);
			p.Data.CopyTo(data, n);
			n += p.Data.Count;
			parts[i] = null;
		}
		first[cols] = n;
		Span<int> lo = stackalloc int[3] { int.MaxValue, int.MaxValue, int.MaxValue };
		Span<int> hi = stackalloc int[3] { int.MinValue, int.MinValue, int.MinValue };
		for (int c = 0; c < cols; c++)
		{
			int x = CellCutter.KeyX(columns[c]), y = CellCutter.KeyY(columns[c]);
			lo[0] = Math.Min(lo[0], x);
			hi[0] = Math.Max(hi[0], x);
			lo[1] = Math.Min(lo[1], y);
			hi[1] = Math.Max(hi[1], y);
			lo[2] = Math.Min(lo[2], start[first[c]]);
			hi[2] = Math.Max(hi[2], start[first[c + 1] - 1] + length[first[c + 1] - 1] - 1);
		}
		foreach (int l in length)
		{
			total += l;
		}
		if (cols == 0)
		{
			MinPos = new Vec3i(0, 0, 0);
			MaxPos = new Vec3i(0, 0, 0);
			return;
		}
		BlockPos a = PosOf(lo[0], lo[1], lo[2]), b = PosOf(hi[0], hi[1], hi[2]);
		MinPos = new Vec3i(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
		MaxPos = new Vec3i(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
		Lookup = new MapLookup(this);
	}

	public static RunBlockMap Build(SourceVoxels source, Placement place, VoxelBlockData[] full, Action<float> progress = null)
	{
		ushort[] turn = place.Straight ? null : TurnTable(place);
		return new RunBlockMap(place, CellCutter.Run(source, place.Origin[0], place.Origin[1], place.Origin[2], () => new Sink(full, turn), progress));
	}

	/// <summary>Local index in the world's block for every local index in a cell of the source.</summary>
	private static ushort[] TurnTable(Placement p)
	{
		ushort[] t = new ushort[4096];
		Span<int> from = stackalloc int[3], to = stackalloc int[3];
		for (int li = 0; li < 4096; li++)
		{
			from[0] = li >> 8;
			from[1] = (li >> 4) & 15;
			from[2] = li & 15;
			for (int j = 0; j < 3; j++)
			{
				to[p.Axis[j]] = (p.Sign[j] > 0) ? from[j] : (15 - from[j]);
			}
			t[li] = (ushort)VoxelBlockData.IndexOf(to[0], to[1], to[2]);
		}
		return t;
	}

	/// <summary>Turns the cells of a range of columns into entries.</summary>
	private sealed class Sink : CellCutter.ISink
	{
		public readonly List<long> Columns = new List<long>();

		public readonly List<int> First = new List<int>();

		public readonly List<int> Start = new List<int>();

		public readonly List<int> Length = new List<int>();

		public readonly List<VoxelBlockData> Data = new List<VoxelBlockData>();

		private readonly VoxelBlockData[] full;

		private readonly ushort[] turn;

		private readonly ulong[] turnedBits;

		private readonly byte[] turnedCol;

		/// <summary>Blocks made lately, by a hash of their voxels: flat sides repeat the same block over and over.</summary>
		private readonly CellPages.Writer<ulong> masks = new();
		private readonly CellPages.Writer<ulong> contents = new();
		private readonly VoxelBlockData[] recent = new VoxelBlockData[64];

		public Sink(VoxelBlockData[] full, ushort[] turn)
		{
			this.full = full;
			this.turn = turn;
			if (turn != null)
			{
				turnedBits = new ulong[64];
				turnedCol = new byte[4096];
			}
		}

		public void Full(int x, int y, int z, int run, byte colour)
		{
			Add(x, y, z, run, VoxelsStorage.SharedFull(full, colour));
		}

		public void Part(int x, int y, int z, ulong[] bits, int count, byte[] col, byte colour)
		{
			if (turn != null)
			{
				Array.Clear(turnedBits);
				for (int w = 0; w < 64; w++)
				{
					ulong word = bits[w];
					while (word != 0)
					{
						int li = (w << 6) | BitOperations.TrailingZeroCount(word);
						word &= word - 1;
						int to = turn[li];
						turnedBits[to >> 6] |= 1UL << (to & 63);
						if (col != null)
						{
							turnedCol[to] = col[li];
						}
					}
				}
				bits = turnedBits;
				if (col != null)
				{
					col = turnedCol;
				}
			}
			if (col != null)
			{
				Add(x, y, z, 1, VoxelBlockData.FromCell(bits, count, col, masks, contents));
				return;
			}
			ref VoxelBlockData known = ref recent[BitsCache.Slot(bits, colour)];
			if (known == null || !known.IsOneColour(out byte c) || c != colour || !known.Bits.Matches(bits))
			{
				known = VoxelBlockData.FromBits(bits, count, colour, masks);
			}
			Add(x, y, z, 1, known);
		}

		private void Add(int x, int y, int z, int run, VoxelBlockData d)
		{
			long key = CellCutter.Key(x, y);
			int last = Data.Count - 1;
			if (Columns.Count == 0 || Columns[Columns.Count - 1] != key)
			{
				Columns.Add(key);
				First.Add(Data.Count);
			}
			else if (Data[last] == d && Start[last] + Length[last] == z)
			{
				Length[last] += run;
				return;
			}
			Start.Add(z);
			Length.Add(run);
			Data.Add(d);
		}
	}

	private BlockPos PosOf(int x, int y, int z)
	{
		BlockPos p = new BlockPos(0, 0, 0, 0);
		Put(p, 0, x);
		Put(p, 1, y);
		Put(p, 2, z);
		return p;
	}

	private void Put(BlockPos p, int j, int cell)
	{
		int v = cell * place.Sign[j] + place.Offset[j];
		switch (place.Axis[j])
		{
		case 0:
			p.X = v;
			break;
		case 1:
			p.Y = v;
			break;
		default:
			p.Z = v;
			break;
		}
	}

	/// <summary>The entry that holds cell z of column c, or -1.</summary>
	private int EntryAt(int c, int z)
	{
		int i = Array.BinarySearch(start, first[c], first[c + 1] - first[c], z);
		if (i < 0)
		{
			i = ~i - 1;
		}
		return (i >= first[c] && z < start[i] + length[i]) ? i : -1;
	}

	private VoxelBlockData At(int x, int y, int z)
	{
		int X = (Along(0, x, y, z) - place.Offset[0]) * place.Sign[0];
		int Y = (Along(1, x, y, z) - place.Offset[1]) * place.Sign[1];
		int Z = (Along(2, x, y, z) - place.Offset[2]) * place.Sign[2];
		if (!columnAt.TryGetValue(CellCutter.Key(X, Y), out int c))
		{
			return null;
		}
		int i = EntryAt(c, Z);
		return (i >= 0) ? data[i] : null;
	}

	private int Along(int j, int x, int y, int z)
	{
		return place.Axis[j] switch
		{
			0 => x,
			1 => y,
			_ => z,
		};
	}

	private sealed class MapLookup : BlockLookup
	{
		private readonly RunBlockMap map;

		public MapLookup(RunBlockMap map)
		{
			this.map = map;
		}

		public override VoxelBlockData At(int x, int y, int z)
		{
			return map.At(x, y, z);
		}
	}

	public BlockLookup Lookup { get; }

	/// <summary>
	/// The blocks that can show a face: all but the full ones with a full block on each of their six sides.
	/// Goes along the columns by whole entries, so the inside of the model costs nothing.
	/// </summary>
	public KeyValuePair<BlockPos, VoxelBlockData>[] Exposed()
	{
		int parts = Math.Clamp(columns.Length / 64, 1, Environment.ProcessorCount * 8);
		List<KeyValuePair<BlockPos, VoxelBlockData>>[] found = new List<KeyValuePair<BlockPos, VoxelBlockData>>[parts];
		Parallel.For(0, parts, delegate (int p)
		{
			List<KeyValuePair<BlockPos, VoxelBlockData>> list = new List<KeyValuePair<BlockPos, VoxelBlockData>>();
			Span<int> side = stackalloc int[4], at = stackalloc int[4];
			int to = (int)((long)columns.Length * (p + 1) / parts);
			for (int c = (int)((long)columns.Length * p / parts); c < to; c++)
			{
				int x = CellCutter.KeyX(columns[c]), y = CellCutter.KeyY(columns[c]);
				bool walled = true; // all four neighbour columns are there
				for (int s = 0; s < 4; s++)
				{
					side[s] = columnAt.TryGetValue(CellCutter.Key(x + ((s == 0) ? 1 : (s == 1) ? -1 : 0), y + ((s == 2) ? 1 : (s == 3) ? -1 : 0)), out int n) ? n : -1;
					walled &= side[s] >= 0;
					at[s] = (side[s] >= 0) ? first[side[s]] : 0;
				}
				for (int i = first[c]; i < first[c + 1]; i++)
				{
					int z = start[i], end = z + length[i];
					VoxelBlockData d = data[i];
					if (d.VoxelCount == 4096 && walled)
					{
						// The ends need a full block before and after them, what is between has its own.
						bool below = i > first[c] && start[i - 1] + length[i - 1] == z && data[i - 1].VoxelCount == 4096;
						bool above = i + 1 < first[c + 1] && start[i + 1] == end && data[i + 1].VoxelCount == 4096;
						while (z < end)
						{
							// How far from z on every neighbour column is full.
							int upTo = end;
							for (int s = 0; s < 4; s++)
							{
								upTo = Math.Min(upTo, FullUpTo(side[s], ref at[s], z));
							}
							if (z == start[i] && !below)
							{
								upTo = Math.Min(upTo, z);
							}
							if (upTo == end && !above)
							{
								upTo--;
							}
							if (upTo > z)
							{
								z = upTo;
								continue;
							}
							list.Add(new KeyValuePair<BlockPos, VoxelBlockData>(PosOf(x, y, z), d));
							z++;
						}
						continue;
					}
					for (; z < end; z++)
					{
						list.Add(new KeyValuePair<BlockPos, VoxelBlockData>(PosOf(x, y, z), d));
					}
				}
			}
			found[p] = list;
		});
		int total = 0;
		foreach (List<KeyValuePair<BlockPos, VoxelBlockData>> l in found)
		{
			total += l.Count;
		}
		KeyValuePair<BlockPos, VoxelBlockData>[] all = new KeyValuePair<BlockPos, VoxelBlockData>[total];
		total = 0;
		for (int p = 0; p < parts; p++)
		{
			found[p].CopyTo(all, total);
			total += found[p].Count;
			found[p] = null;
		}
		return all;
	}

	/// <summary>The first cell from z on where column c is not full (z itself when it is not full there). Entry i only moves forward.</summary>
	private int FullUpTo(int c, ref int i, int z)
	{
		int last = first[c + 1];
		while (i < last && start[i] + length[i] <= z)
		{
			i++;
		}
		int at = z;
		for (int k = i; k < last && start[k] <= at && data[k].VoxelCount == 4096; k++)
		{
			at = start[k] + length[k];
		}
		return at;
	}

	/// <summary>The blocks whose coordinate along a world axis (0 = X, 1 = Y, 2 = Z) is <paramref name="value"/>.</summary>
	public List<KeyValuePair<BlockPos, VoxelBlockData>> Layer(int axis, int value)
	{
		List<KeyValuePair<BlockPos, VoxelBlockData>> list = new List<KeyValuePair<BlockPos, VoxelBlockData>>();
		int j = Array.IndexOf(place.Axis, axis);
		int cell = (value - place.Offset[j]) * place.Sign[j];
		for (int c = 0; c < columns.Length; c++)
		{
			int x = CellCutter.KeyX(columns[c]), y = CellCutter.KeyY(columns[c]);
			if (j == 2)
			{
				int i = EntryAt(c, cell);
				if (i >= 0)
				{
					list.Add(new KeyValuePair<BlockPos, VoxelBlockData>(PosOf(x, y, cell), data[i]));
				}
				continue;
			}
			if (((j == 0) ? x : y) != cell)
			{
				continue;
			}
			for (int i = first[c]; i < first[c + 1]; i++)
			{
				for (int z = start[i]; z < start[i] + length[i]; z++)
				{
					list.Add(new KeyValuePair<BlockPos, VoxelBlockData>(PosOf(x, y, z), data[i]));
				}
			}
		}
		return list;
	}

	// ---------------------------------------------------------------- dictionary

	public int Count => (int)Math.Min(total, int.MaxValue);

	public IEnumerable<BlockPos> Keys
	{
		get
		{
			foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in this)
			{
				yield return kv.Key;
			}
		}
	}

	public IEnumerable<VoxelBlockData> Values
	{
		get
		{
			for (int i = 0; i < data.Length; i++)
			{
				for (int k = 0; k < length[i]; k++)
				{
					yield return data[i];
				}
			}
		}
	}

	public VoxelBlockData this[BlockPos key] => At(key.X, key.Y, key.Z) ?? throw new KeyNotFoundException();

	public bool ContainsKey(BlockPos key)
	{
		return key.dimension == 0 && At(key.X, key.Y, key.Z) != null;
	}

	public bool TryGetValue(BlockPos key, out VoxelBlockData value)
	{
		value = (key.dimension == 0) ? At(key.X, key.Y, key.Z) : null;
		return value != null;
	}

	public IEnumerator<KeyValuePair<BlockPos, VoxelBlockData>> GetEnumerator()
	{
		for (int c = 0; c < columns.Length; c++)
		{
			int x = CellCutter.KeyX(columns[c]), y = CellCutter.KeyY(columns[c]);
			for (int i = first[c]; i < first[c + 1]; i++)
			{
				for (int k = 0; k < length[i]; k++)
				{
					yield return new KeyValuePair<BlockPos, VoxelBlockData>(PosOf(x, y, start[i] + k), data[i]);
				}
			}
		}
	}

	IEnumerator IEnumerable.GetEnumerator()
	{
		return GetEnumerator();
	}
}

/// <summary>
/// Finds an array of voxel bits made a moment ago that is equal to a new one, so that the thousands of equal
/// cells along the flat sides of a model share it. One per thread.
/// </summary>
internal sealed class BitsCache
{
	private readonly ModelSlice<ulong>[] recent = new ModelSlice<ulong>[64];
	internal readonly CellPages Pages = new();

	public static int Slot(ReadOnlySpan<ulong> bits, int seed)
	{
		ulong h = (ulong)(seed + 1);
		for (int w = 0; w < 64; w++)
		{
			h = (h ^ bits[w]) * 0x9E3779B97F4A7C15UL;
			h ^= h >> 29;
		}
		return (int)(h >> 58);
	}

	public ModelSlice<ulong> Keep(ReadOnlySpan<ulong> bits)
	{
		ref ModelSlice<ulong> known = ref recent[Slot(bits, 0)];
		if (!known.Matches(bits))
		{
			known = Pages.Masks.Append(bits);
		}
		return known;
	}
}
