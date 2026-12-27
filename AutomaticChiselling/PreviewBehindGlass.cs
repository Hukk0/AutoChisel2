using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// What shows through glass: the faces of solid voxels that touch a see-through one. The model's surface doesn't have
/// them, as it only knows voxel or air. As in the game, the glass itself has no face there, nor towards other glass.
/// </summary>
internal static class PreviewBehindGlass
{
	/// <summary>More is not drawn (a huge model filled with glass).</summary>
	private const int MaxFaces = 6_000_000;

	// In the order of the face bits: +X, -X, +Y, -Y, +Z, -Z.
	internal static readonly int[] DX = { 1, -1, 0, 0, 0, 0 }, DY = { 0, 0, 1, -1, 0, 0 }, DZ = { 0, 0, 0, 0, 1, -1 };

	/// <summary>
	/// Points as the preview's others: x, y, z from the origin, then material | face bits &lt;&lt; 8.
	/// <paramref name="clear"/>: see-through materials.
	/// </summary>
	public static ushort[] Build(IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks, bool[] clear, int bx, int by, int bz)
	{
		ulong[] clearSet = new ulong[4];
		for (int c = 1; c < 256; c++)
		{
			if (clear[c])
			{
				clearSet[c >> 6] |= 1UL << (c & 63);
			}
		}
		// Only blocks with glass and their neighbours can have such faces.
		HashSet<(int x, int y, int z)> near = new HashSet<(int, int, int)>();
		Span<ulong> has = stackalloc ulong[4];
		int scanned = 0;
		foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in blocks)
		{
			if ((scanned++ & 4095) == 0) ModelMemoryWatch.Check();
			has.Clear();
			kv.Value.MarkColours(has);
			if (((has[0] & clearSet[0]) | (has[1] & clearSet[1]) | (has[2] & clearSet[2]) | (has[3] & clearSet[3])) == 0)
			{
				continue;
			}
			BlockPos p = kv.Key;
			near.Add((p.X, p.Y, p.Z));
			for (int d = 0; d < 6; d++)
			{
				near.Add((p.X + DX[d], p.Y + DY[d], p.Z + DZ[d]));
			}
		}
		if (near.Count == 0)
		{
			return Array.Empty<ushort>();
		}
		(int x, int y, int z)[] list = new (int, int, int)[near.Count];
		near.CopyTo(list);
		int parts = Math.Max(1, Math.Min(list.Length, Environment.ProcessorCount * 2));
		List<ushort>[] results = new List<ushort>[parts];
		Parallel.For(0, parts, delegate (int part)
		{
			List<ushort> o = new List<ushort>();
			VoxelBlockData[] side = new VoxelBlockData[6];
			BlockPos at = new BlockPos(0, 0, 0, 0);
			VoxelBlockData Get(int x, int y, int z)
			{
				at.Set(x, y, z);
				return blocks.TryGetValue(at, out VoxelBlockData v) ? v : null;
			}
			int end = (int)((long)list.Length * (part + 1) / parts);
			for (int b = (int)((long)list.Length * part / parts); b < end && o.Count < MaxFaces / parts * 4; b++)
			{
				if ((b & 255) == 0) ModelMemoryWatch.Check();
				var (px, py, pz) = list[b];
				VoxelBlockData data = Get(px, py, pz);
				if (data == null || data.VoxelCount == 0 || (data.IsOneColour(out byte one) && clear[one]))
				{
					continue;
				}
				for (int d = 0; d < 6; d++)
				{
					side[d] = Get(px + DX[d], py + DY[d], pz + DZ[d]);
				}
				for (int i = 0; i < 4096; i++)
				{
					if (!data.Has(i))
					{
						continue;
					}
					byte colour = data.ColourOfSet(i);
					if (clear[colour])
					{
						continue;
					}
					int x = i >> 8, y = (i >> 4) & 15, z = i & 15, faces = 0;
					for (int d = 0; d < 6; d++)
					{
						int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
						VoxelBlockData n = ((nx | ny | nz) & ~15) == 0 ? data : side[d];
						if (n == null)
						{
							continue;
						}
						int k = VoxelBlockData.IndexOf(nx & 15, ny & 15, nz & 15);
						if (n.Has(k) && clear[n.ColourOfSet(k)])
						{
							faces |= 1 << d;
						}
					}
					if (faces != 0)
					{
						o.Add((ushort)(px * 16 + x - bx));
						o.Add((ushort)(py * 16 + y - by));
						o.Add((ushort)(pz * 16 + z - bz));
						o.Add((ushort)(colour | (faces << 8)));
					}
				}
			}
			results[part] = o;
		});
		int total = 0;
		foreach (List<ushort> r in results)
		{
			total += r.Count;
		}
		ushort[] points = new ushort[total];
		int to = 0;
		foreach (List<ushort> r in results)
		{
			r.CopyTo(points, to);
			to += r.Count;
		}
		return points;
	}
}
