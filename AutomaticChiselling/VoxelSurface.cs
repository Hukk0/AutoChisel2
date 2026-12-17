using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// Finds exposed voxel faces of a block model. Works block by block (in parallel) with a padded
/// 18³ occupancy grid, so no per-voxel hash lookups are needed.
/// Face bits: 1 = +X, 2 = -X, 4 = +Y, 8 = -Y, 16 = +Z, 32 = -Z.
/// </summary>
internal static class VoxelSurface
{
	public const int P = 18;

	public sealed class BlockFaces
	{
		public BlockPos Pos;

		public VoxelBlockData Data;

		/// <summary>Surface voxels in ascending local index (x * 16 + y) * 16 + z.</summary>
		public ScratchSlice<ushort> Index;

		/// <summary>Face mask of each surface voxel (same order as <see cref="Index"/>).</summary>
		public ScratchSlice<byte> Faces;

		public int SurfaceCount;
	}

	/// <summary>Per-thread scratch: occupancy grid and the surface voxels of the current block.</summary>
	internal sealed class Scratch
	{
		public readonly byte[] Grid = new byte[P * P * P];

		public readonly ushort[] Index = new ushort[4096];

		public readonly byte[] Faces = new byte[4096];

		private ScratchSlice<ushort> indices;
		private ScratchSlice<byte> masks;
		private int used = 16384;

		// One allocation per group of blocks. Workers write disjoint slices.
		public BlockFaces Store(ScratchBuffers memory, BlockPos pos, VoxelBlockData data, int n)
		{
			if (used + n > 16384)
			{
				indices = memory.Allocate<ushort>(16384);
				masks = memory.Allocate<byte>(16384);
				used = 0;
			}
			var result = new BlockFaces { Pos = pos, Data = data, SurfaceCount = n,
				Index = indices.Slice(used, n), Faces = masks.Slice(used, n) };
			Index.AsSpan(0, n).CopyTo(result.Index.Span);
			Faces.AsSpan(0, n).CopyTo(result.Faces.Span);
			used += n;
			return result;
		}
	}

	private static readonly int[] DX = new int[6] { 1, -1, 0, 0, 0, 0 };

	private static readonly int[] DY = new int[6] { 0, 0, 1, -1, 0, 0 };

	private static readonly int[] DZ = new int[6] { 0, 0, 0, 0, 1, -1 };

	public static List<BlockFaces> Compute(IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks, ScratchBuffers memory)
	{
		KeyValuePair<BlockPos, VoxelBlockData>[] list = BlockLookup.Surface(blocks, out BlockLookup lookup);
		return Compute(list, lookup, memory);
	}

	public static List<BlockFaces> Compute(KeyValuePair<BlockPos, VoxelBlockData>[] list, BlockLookup lookup, ScratchBuffers memory)
	{
		BlockFaces[] result = new BlockFaces[list.Length];
		Parallel.For(0, list.Length, () => new Scratch(), delegate (int i, ParallelLoopState _, Scratch scratch)
		{
			// A full block between six full blocks shows no face: most of a solid model, skipped outright.
			if (!lookup.Enclosed(list[i].Key, list[i].Value))
			{
				int n = Find(list[i].Key, list[i].Value, lookup, scratch);
				if (n > 0)
				{
					result[i] = scratch.Store(memory, list[i].Key, list[i].Value, n);
				}
			}
			return scratch;
		}, delegate
		{
		});
		List<BlockFaces> list2 = new List<BlockFaces>(result.Length);
		foreach (BlockFaces blockFaces in result)
		{
			if (blockFaces != null)
			{
				list2.Add(blockFaces);
			}
		}
		return list2;
	}

	/// <summary>About how many surface voxels the model has: all of them counted for small models, a sample of the blocks for big ones.</summary>
	public static double Estimate(KeyValuePair<BlockPos, VoxelBlockData>[] list, BlockLookup lookup)
	{
		int step = Math.Max(1, list.Length / 20000);
		int samples = (list.Length + step - 1) / step;
		long sum = 0;
		Parallel.For(0, samples, () => new Scratch(), delegate (int i, ParallelLoopState _, Scratch scratch)
		{
			KeyValuePair<BlockPos, VoxelBlockData> b = list[i * step];
			if (!lookup.Enclosed(b.Key, b.Value))
			{
				System.Threading.Interlocked.Add(ref sum, Find(b.Key, b.Value, lookup, scratch));
			}
			return scratch;
		}, delegate
		{
		});
		return (double)sum * list.Length / Math.Max(1, samples);
	}

	/// <summary>Puts the surface voxels of one block and their face masks into the scratch; returns how many.</summary>
	internal static int Find(BlockPos pos, VoxelBlockData data, BlockLookup lookup, Scratch scratch)
	{
		byte[] grid = scratch.Grid;
		System.Array.Clear(grid, 0, grid.Length);
		for (int i = 0; i < 16; i++)
		{
			for (int j = 0; j < 16; j++)
			{
				uint row = data.Row(i, j);
				int num = ((i + 1) * P + (j + 1)) * P + 1;
				while (row != 0)
				{
					grid[num + System.Numerics.BitOperations.TrailingZeroCount(row)] = 1;
					row &= row - 1;
				}
			}
		}
		for (int l = 0; l < 6; l++)
		{
			VoxelBlockData value = lookup.At(pos.X + DX[l], pos.Y + DY[l], pos.Z + DZ[l]);
			if (value == null)
			{
				continue;
			}
			VoxelBlockData.VoxelsView voxels2 = value.Voxels;
			for (int m = 0; m < 16; m++)
			{
				for (int n = 0; n < 16; n++)
				{
					int num2;
					int num3;
					int num4;
					int num5;
					int num6;
					int num7;
					switch (l)
					{
					case 0:
						num2 = 0;
						num3 = m;
						num4 = n;
						num5 = 17;
						num6 = m + 1;
						num7 = n + 1;
						break;
					case 1:
						num2 = 15;
						num3 = m;
						num4 = n;
						num5 = 0;
						num6 = m + 1;
						num7 = n + 1;
						break;
					case 2:
						num2 = m;
						num3 = 0;
						num4 = n;
						num5 = m + 1;
						num6 = 17;
						num7 = n + 1;
						break;
					case 3:
						num2 = m;
						num3 = 15;
						num4 = n;
						num5 = m + 1;
						num6 = 0;
						num7 = n + 1;
						break;
					case 4:
						num2 = m;
						num3 = n;
						num4 = 0;
						num5 = m + 1;
						num6 = n + 1;
						num7 = 17;
						break;
					default:
						num2 = m;
						num3 = n;
						num4 = 15;
						num5 = m + 1;
						num6 = n + 1;
						num7 = 0;
						break;
					}
					if (voxels2[num2, num3, num4])
					{
						grid[(num5 * P + num6) * P + num7] = 1;
					}
				}
			}
		}
		ushort[] index = scratch.Index;
		byte[] masks = scratch.Faces;
		int num8 = 0;
		for (int num9 = 0; num9 < 16; num9++)
		{
			for (int num10 = 0; num10 < 16; num10++)
			{
				for (int num11 = 0; num11 < 16; num11++)
				{
					int num12 = ((num9 + 1) * P + (num10 + 1)) * P + (num11 + 1);
					if (grid[num12] == 0)
					{
						continue;
					}
					int num13 = 0;
					if (grid[num12 + P * P] == 0)
					{
						num13 |= 1;
					}
					if (grid[num12 - P * P] == 0)
					{
						num13 |= 2;
					}
					if (grid[num12 + P] == 0)
					{
						num13 |= 4;
					}
					if (grid[num12 - P] == 0)
					{
						num13 |= 8;
					}
					if (grid[num12 + 1] == 0)
					{
						num13 |= 0x10;
					}
					if (grid[num12 - 1] == 0)
					{
						num13 |= 0x20;
					}
					if (num13 != 0)
					{
						index[num8] = (ushort)((num9 * 16 + num10) * 16 + num11);
						masks[num8++] = (byte)num13;
					}
				}
			}
		}
		return num8;
	}
}
