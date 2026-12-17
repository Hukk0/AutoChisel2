using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// The cut faces of a sliced preview. The preview only knows the model's surface, so a wall cut open would
/// look hollow: these are the voxels lying right at the cut, read from the block data (which is never changed).
/// </summary>
internal static class PreviewCut
{
	/// <summary>
	/// One cut face. Voxels from <see cref="From"/> (the visible layer at the cut) to <see cref="To"/> (inwards)
	/// count as solid: one layer at full detail, the rest of the coarse cell on coarser levels, where the surface
	/// itself is drawn in whole cells.
	/// </summary>
	public readonly record struct Key(bool Active, int From, int To, int PlaneLevel);

	/// <summary>Finest in-plane level whose cut face stays below this many cells.</summary>
	private const long MaxCells = 4_000_000;

	/// <summary>
	/// The key of cut face <paramref name="plane"/> (face-bit order: +X, -X, +Y, -Y, +Z, -Z) of a model showing
	/// the voxels lo..hi-1 on every axis, counted from the model's minimum.
	/// </summary>
	public static Key KeyFor(ModelPreview.SurfaceModel m, int plane, ReadOnlySpan<int> lo, ReadOnlySpan<int> hi, int level)
	{
		int axis = plane >> 1;
		bool upper = (plane & 1) == 0;
		Span<int> min = stackalloc int[3] { m.MinX, m.MinY, m.MinZ };
		Span<int> dim = stackalloc int[3] { m.MaxX - m.MinX + 1, m.MaxY - m.MinY + 1, m.MaxZ - m.MinZ + 1 };
		if (upper ? (hi[axis] >= dim[axis]) : (lo[axis] <= 0))
		{
			return default;
		}
		int first = min[axis] + lo[axis], last = min[axis] + hi[axis] - 1;
		int from = upper ? last : first;
		int cellStart = (from >> level) << level;
		int to = upper ? Math.Max(cellStart, first) : Math.Min(cellStart + (1 << level) - 1, last);
		int u = dim[(axis == 0) ? 1 : 0], v = dim[(axis == 2) ? 1 : 2];
		int pl = level;
		while (pl < 4 && ((long)u >> pl) * ((long)v >> pl) > MaxCells)
		{
			pl++;
		}
		return new Key(true, from, to, pl);
	}

	/// <summary>
	/// Instances of one cut face: x, y, z from the origin, then material | face bit &lt;&lt; 8, as the preview's
	/// other points. The coordinate along the cut axis is 0 (the shader puts the face on the cut plane).
	/// </summary>
	public static ushort[] Build(IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks, int plane, Key key, int bx, int by, int bz)
	{
		int axis = plane >> 1;
		int layerBlock = key.From >> 4;
		List<KeyValuePair<BlockPos, VoxelBlockData>> hit = new List<KeyValuePair<BlockPos, VoxelBlockData>>();
		if (blocks is RunBlockMap map)
		{
			hit = map.Layer(axis, layerBlock);
			blocks = new Dictionary<BlockPos, VoxelBlockData>();
		}
		int scanned = 0;
		foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in blocks)
		{
			if ((scanned++ & 4095) == 0) ModelMemoryWatch.Check();
			int c = (axis == 0) ? kv.Key.X : ((axis == 1) ? kv.Key.Y : kv.Key.Z);
			if (c == layerBlock && kv.Value.VoxelCount > 0)
			{
				hit.Add(kv);
			}
		}
		if (hit.Count == 0)
		{
			return Array.Empty<ushort>();
		}
		int s = key.PlaneLevel;
		int cells = 16 >> s;
		int from = key.From & 15, to = key.To & 15;
		int step = (to >= from) ? 1 : -1;
		int count = Math.Abs(to - from) + 1;
		int faceBit = (1 << plane) << 8;
		int parts = Math.Max(1, Math.Min(hit.Count, Environment.ProcessorCount * 2));
		List<ushort>[] results = new List<ushort>[parts];
		Parallel.For(0, parts, delegate (int p)
		{
			List<ushort> o = new List<ushort>();
			int b1 = (int)((long)hit.Count * (p + 1) / parts);
			for (int b = (int)((long)hit.Count * p / parts); b < b1; b++)
			{
				if ((b & 255) == 0) ModelMemoryWatch.Check();
				BlockPos pos = hit[b].Key;
				VoxelBlockData d = hit[b].Value;
				int ox = pos.X * 16 - bx, oy = pos.Y * 16 - by, oz = pos.Z * 16 - bz;
				for (int cu = 0; cu < cells; cu++)
				{
					for (int cv = 0; cv < cells; cv++)
					{
						int at = Find(d, axis, cu << s, cv << s, 1 << s, from, step, count);
						if (at < 0)
						{
							continue;
						}
						int u = cu << s, v = cv << s;
						o.Add((ushort)((axis == 0) ? 0 : ox + u));
						o.Add((ushort)((axis == 1) ? 0 : oy + ((axis == 0) ? u : v)));
						o.Add((ushort)((axis == 2) ? 0 : oz + v));
						o.Add((ushort)(d.ColourOfSet(at) | faceBit));
					}
				}
			}
			results[p] = o;
		});
		int total = 0;
		foreach (List<ushort> r in results)
		{
			total += r.Count;
		}
		ushort[] data = new ushort[total];
		int k = 0;
		foreach (List<ushort> r in results)
		{
			r.CopyTo(data, k);
			k += r.Count;
		}
		return data;
	}

	/// <summary>The voxel of the cell nearest to the cut, or -1. In-plane axes: (y, z), (x, z) or (x, y).</summary>
	private static int Find(VoxelBlockData d, int axis, int u0, int v0, int size, int from, int step, int count)
	{
		for (int n = 0; n < count; n++)
		{
			int w = from + n * step;
			for (int u = u0; u < u0 + size; u++)
			{
				for (int v = v0; v < v0 + size; v++)
				{
					int i = (axis == 0) ? VoxelBlockData.IndexOf(w, u, v) : ((axis == 1) ? VoxelBlockData.IndexOf(u, w, v) : VoxelBlockData.IndexOf(u, v, w));
					if (d.Has(i))
					{
						return i;
					}
				}
			}
		}
		return -1;
	}
}
