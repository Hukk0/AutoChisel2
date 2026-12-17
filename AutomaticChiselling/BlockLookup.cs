using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>The blocks of a model by position, for code that looks at the neighbours of every block.</summary>
internal abstract class BlockLookup
{
	/// <summary>The block at (x, y, z), null when the model has none there.</summary>
	public abstract VoxelBlockData At(int x, int y, int z);

	private sealed class ByKey : BlockLookup
	{
		private readonly Dictionary<long, VoxelBlockData> index;

		public ByKey(KeyValuePair<BlockPos, VoxelBlockData>[] list)
		{
			index = new Dictionary<long, VoxelBlockData>(list.Length);
			foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in list)
			{
				index[VoxelsStorage.Pack(kv.Key.X, kv.Key.Y, kv.Key.Z)] = kv.Value;
			}
		}

		public override VoxelBlockData At(int x, int y, int z)
		{
			return index.TryGetValue(VoxelsStorage.Pack(x, y, z), out VoxelBlockData d) ? d : null;
		}
	}

	/// <summary>
	/// The blocks that can show a face, and a way to look at their neighbours. For a model kept as a
	/// <see cref="RunBlockMap"/> these are only the blocks at its surface, else all of them.
	/// </summary>
	public static KeyValuePair<BlockPos, VoxelBlockData>[] Surface(IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks, out BlockLookup lookup)
	{
		if (blocks is RunBlockMap map)
		{
			lookup = map.Lookup;
			return map.Exposed();
		}
		KeyValuePair<BlockPos, VoxelBlockData>[] list = new KeyValuePair<BlockPos, VoxelBlockData>[blocks.Count];
		int n = 0;
		foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in blocks)
		{
			list[n++] = kv;
		}
		lookup = new ByKey(list);
		return list;
	}

	/// <summary>A full block between six full blocks shows no face: most of a solid model.</summary>
	public bool Enclosed(BlockPos pos, VoxelBlockData data)
	{
		return data.VoxelCount == 4096
			&& IsFull(At(pos.X + 1, pos.Y, pos.Z)) && IsFull(At(pos.X - 1, pos.Y, pos.Z))
			&& IsFull(At(pos.X, pos.Y + 1, pos.Z)) && IsFull(At(pos.X, pos.Y - 1, pos.Z))
			&& IsFull(At(pos.X, pos.Y, pos.Z + 1)) && IsFull(At(pos.X, pos.Y, pos.Z - 1));
	}

	private static bool IsFull(VoxelBlockData d)
	{
		return d != null && d.VoxelCount == 4096;
	}
}
