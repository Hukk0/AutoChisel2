using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace AutomaticChiselling;

/// <summary>
/// Which palette indices each block of a model uses, grouped: blocks with the same set of indices
/// share one entry. Models usually have only a handful of distinct sets, so per-colour and
/// per-material block counts come from these sets without touching the voxels again.
/// </summary>
public sealed class PaletteUsage
{
	/// <summary>A set of palette indices as 256 bits.</summary>
	public readonly struct IndexSet : IEquatable<IndexSet>
	{
		public readonly ulong A, B, C, D;

		public IndexSet(ulong a, ulong b, ulong c, ulong d)
		{
			A = a;
			B = b;
			C = c;
			D = d;
		}

		public bool Contains(byte i)
		{
			ulong word = (i >> 6) switch
			{
				0 => A,
				1 => B,
				2 => C,
				_ => D,
			};
			return (word >> (i & 63) & 1) != 0;
		}

		public bool Equals(IndexSet o) => A == o.A && B == o.B && C == o.C && D == o.D;

		public override bool Equals(object obj) => obj is IndexSet o && Equals(o);

		public override int GetHashCode() => HashCode.Combine(A, B, C, D);
	}

	/// <summary>Distinct index sets and how many blocks have each.</summary>
	public readonly List<KeyValuePair<IndexSet, int>> Sets;

	private PaletteUsage(List<KeyValuePair<IndexSet, int>> sets)
	{
		Sets = sets;
	}

	public static PaletteUsage Compute(IReadOnlyDictionary<Vintagestory.API.MathTools.BlockPos, VoxelBlockData> blocks, Action<float> progress = null)
	{
		VoxelBlockData[] arr;
		int[] times = null; // how many blocks arr[i] stands for (null = one each)
		if (blocks is RunBlockMap map)
		{
			arr = map.EntryData;
			times = map.EntryLength;
		}
		else
		{
			arr = new VoxelBlockData[blocks.Count];
			int at = 0;
			foreach (VoxelBlockData d in blocks.Values)
			{
				arr[at++] = d;
			}
		}
		int chunk = 512;
		int chunks = (arr.Length + chunk - 1) / chunk;
		int done = 0;
		Dictionary<IndexSet, int> total = new Dictionary<IndexSet, int>();
		object gate = new object();
		Parallel.For(0, chunks, () => new Dictionary<IndexSet, int>(), delegate (int c, ParallelLoopState _, Dictionary<IndexSet, int> local)
		{
			int end = Math.Min(arr.Length, (c + 1) * chunk);
			for (int b = c * chunk; b < end; b++)
			{
				VoxelBlockData d = arr[b];
				if (d == null || d.VoxelCount == 0)
				{
					continue;
				}
				IndexSet set = SetOf(d);
				local[set] = (local.TryGetValue(set, out int n) ? n : 0) + ((times == null) ? 1 : times[b]);
			}
			int now = Interlocked.Increment(ref done);
			progress?.Invoke((float)now / chunks);
			return local;
		}, delegate (Dictionary<IndexSet, int> local)
		{
			lock (gate)
			{
				foreach (KeyValuePair<IndexSet, int> kv in local)
				{
					total[kv.Key] = total.TryGetValue(kv.Key, out int n) ? n + kv.Value : kv.Value;
				}
			}
		});
		return new PaletteUsage(new List<KeyValuePair<IndexSet, int>>(total));
	}

	private static IndexSet SetOf(VoxelBlockData d)
	{
		// Blocks of one colour are common (copied regular blocks, filled interiors) and stored as such.
		if (d.IsOneColour(out byte one))
		{
			return Single(one);
		}
		Span<ulong> set = stackalloc ulong[4];
		set.Clear();
		d.MarkColours(set);
		return new IndexSet(set[0], set[1], set[2], set[3]);
	}

	private static IndexSet Single(byte m)
	{
		ulong bit = 1UL << (m & 63);
		return (m >> 6) switch
		{
			0 => new IndexSet(bit, 0, 0, 0),
			1 => new IndexSet(0, bit, 0, 0),
			2 => new IndexSet(0, 0, bit, 0),
			_ => new IndexSet(0, 0, 0, bit),
		};
	}

	/// <summary>Number of blocks that contain each palette index.</summary>
	public Dictionary<byte, int> BlocksPerIndex()
	{
		Dictionary<byte, int> result = new Dictionary<byte, int>();
		foreach (KeyValuePair<IndexSet, int> kv in Sets)
		{
			for (int i = 0; i < 256; i++)
			{
				if (kv.Key.Contains((byte)i))
				{
					result[(byte)i] = result.TryGetValue((byte)i, out int n) ? n + kv.Value : kv.Value;
				}
			}
		}
		return result;
	}

	/// <summary>Number of blocks that contain each assigned material (by block code).</summary>
	public Dictionary<string, int> BlocksPerMaterial(MaterialMapping mapping)
	{
		Dictionary<string, int> result = new Dictionary<string, int>();
		if (mapping == null)
		{
			return result;
		}
		string[] codes = new string[256];
		for (int i = 0; i < 256; i++)
		{
			if (mapping.TryGet((byte)i, out var loc))
			{
				codes[i] = loc.ToString();
			}
		}
		HashSet<string> seen = new HashSet<string>();
		foreach (KeyValuePair<IndexSet, int> kv in Sets)
		{
			seen.Clear();
			for (int i = 0; i < 256; i++)
			{
				if (codes[i] != null && kv.Key.Contains((byte)i))
				{
					seen.Add(codes[i]);
				}
			}
			foreach (string code in seen)
			{
				result[code] = result.TryGetValue(code, out int n) ? n + kv.Value : kv.Value;
			}
		}
		return result;
	}
}
