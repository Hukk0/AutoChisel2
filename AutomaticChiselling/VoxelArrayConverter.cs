using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace AutomaticChiselling;

public static class VoxelArrayConverter
{
	public static VoxelsStorage FromArray(bool[,,] voxels, string name = "generated", string generatorName = null, Dictionary<string, object> generatorParams = null)
	{
		if (voxels == null)
		{
			return null;
		}
		return FromShape(GeneratedShape.Mono(voxels, 180, 180, 180), name, generatorName, generatorParams);
	}

	public static VoxelsStorage FromShape(GeneratedShape shape, string name = "generated", string generatorName = null, Dictionary<string, object> generatorParams = null)
	{
		if (shape == null || shape.IsEmpty)
		{
			return null;
		}
		// The first cached card must match a reload, including unspecified palette entries.
		byte[][] array = CompactModelFile.ShapePalette(shape.Palette);
		if (!shape.HasDenseOnly)
		{
			// Cells go straight into the storage: no list of every voxel (9 bytes each), which ran out of
			// memory on high-resolution imports.
			SourceVoxels source = shape.ToSource(keep: true);
			return (source.Count > 0) ? VoxelsStorage.FromSource(source, name, generatorName, generatorParams, array, shape.BlockAligned) : null;
		}
		// Dense canvas: read in place, plane by plane. A list of its voxels would take nine times its size.
		byte[,,] voxels = shape.Voxels;
		if (voxels.Length == 0)
		{
			return null;
		}
		CanvasBatch batch = new CanvasBatch(voxels);
		return (batch.Count > 0) ? VoxelsStorage.FromBatch(batch, name, generatorName, generatorParams, array, shape.BlockAligned) : null;
	}

	/// <summary>The voxels of a dense canvas in x, y, z order.</summary>
	private sealed class CanvasBatch : SourceVoxels.Batch
	{
		private readonly byte[,,] voxels;

		private readonly int sy;

		private readonly int sz;

		/// <summary>start[r] = voxels before row r (x * sy + y); one extra entry holds the total.</summary>
		private readonly int[] start;

		public CanvasBatch(byte[,,] voxels)
		{
			this.voxels = voxels;
			int sx = voxels.GetLength(0);
			sy = voxels.GetLength(1);
			sz = voxels.GetLength(2);
			start = new int[sx * sy + 1];
			Parallel.For(0, sx, delegate (int x)
			{
				for (int r = x * sy; r < (x + 1) * sy; r++)
				{
					start[r + 1] = sz - Row(r).Count((byte)0);
				}
			});
			for (int r = 1; r < start.Length; r++)
			{
				start[r] += start[r - 1];
			}
		}

		public override int Count => start[start.Length - 1];

		private ReadOnlySpan<byte> Row(int r)
		{
			return MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(voxels), (nint)((long)r * sz)), sz);
		}

		public override void Fill(int from, Span<long> pos, Span<byte> col)
		{
			int r = Array.BinarySearch(start, from);
			if (r < 0)
			{
				r = ~r - 1;
			}
			// Equal starts are empty rows: move to the last one, which is the row that holds the voxel.
			while (start[r + 1] == from)
			{
				r++;
			}
			int skip = from - start[r];
			for (int k = 0; k < pos.Length; r++)
			{
				if (start[r + 1] == start[r])
				{
					continue;
				}
				ReadOnlySpan<byte> row = Row(r);
				long at = VoxelsStorage.Pack(r / sy, r % sy, 0);
				for (int z = 0; z < row.Length && k < pos.Length; z++)
				{
					byte c = row[z];
					if (c != 0 && --skip < 0)
					{
						pos[k] = at + z;
						col[k++] = c;
					}
				}
			}
		}
	}
}
