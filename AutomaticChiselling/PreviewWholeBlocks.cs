using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// Blocks the chisel can't take (window panes, chests, lanterns…). Where the model fills a whole block with one, the
/// builder places the block itself, so the preview shows its real shape there and not a cube of its first texture.
/// </summary>
internal static class PreviewWholeBlocks
{
	/// <summary>More is not drawn block by block (a huge model made of panes): it keeps the plain cubes.</summary>
	private const long MaxIndices = 40_000_000;

	/// <summary>Where the blocks stand, and the voxels of such materials in blocks the model fills only partly.</summary>
	public sealed class Places
	{
		/// <summary>Material → x, y, z of its blocks, in blocks from the origin.</summary>
		public readonly Dictionary<byte, List<int>> Blocks = new Dictionary<byte, List<int>>();

		/// <summary>Points as the preview's others: x, y, z from the origin, then material | face bits &lt;&lt; 8.</summary>
		public ushort[] Rest = Array.Empty<ushort>();
	}

	/// <summary>The block's own mesh, or null when it is drawn as a material (chisellable, or a cube anyway).</summary>
	public static MeshData MeshOf(ICoreClientAPI capi, Block block)
	{
		if (block.DrawType == EnumDrawType.Cube || block.Shape?.Base?.Path == "block/basic/cube" || !BuildPlanner.OnlyWhole(capi, block))
		{
			return null;
		}
		MeshData mesh = capi.TesselatorManager.GetDefaultBlockMesh(block);
		return (mesh?.xyz == null || mesh.Uv == null || mesh.Indices == null || mesh.TextureIds == null || mesh.TextureIndices == null || mesh.IndicesCount == 0) ? null : mesh;
	}

	/// <summary>Null when there are too many. <paramref name="indices"/>: size of each material's mesh, 0 = not such a block.</summary>
	public static Places Find(IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks, int[] indices, int bx, int by, int bz)
	{
		Places found = new Places();
		List<KeyValuePair<BlockPos, VoxelBlockData>> partly = new List<KeyValuePair<BlockPos, VoxelBlockData>>();
		ulong[] set = new ulong[4];
		for (int c = 1; c < 256; c++)
		{
			if (indices[c] > 0)
			{
				set[c >> 6] |= 1UL << (c & 63);
			}
		}
		bool Whole(VoxelBlockData d, out byte c)
		{
			c = 0;
			return d.VoxelCount == 4096 && d.IsOneColour(out c) && indices[c] > 0;
		}
		Span<ulong> has = stackalloc ulong[4];
		long total = 0;
		int scanned = 0;
		foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in blocks)
		{
			if ((scanned++ & 4095) == 0) ModelMemoryWatch.Check();
			if (Whole(kv.Value, out byte c))
			{
				total += indices[c];
				if (total > MaxIndices)
				{
					return null;
				}
				if (!found.Blocks.TryGetValue(c, out List<int> at))
				{
					found.Blocks[c] = at = new List<int>();
				}
				at.Add(kv.Key.X - (bx >> 4));
				at.Add(kv.Key.Y - (by >> 4));
				at.Add(kv.Key.Z - (bz >> 4));
				continue;
			}
			has.Clear();
			kv.Value.MarkColours(has);
			if (((has[0] & set[0]) | (has[1] & set[1]) | (has[2] & set[2]) | (has[3] & set[3])) != 0)
			{
				partly.Add(kv);
			}
		}
		int parts = Math.Max(1, Math.Min(partly.Count, Environment.ProcessorCount * 2));
		List<ushort>[] results = new List<ushort>[parts];
		Parallel.For(0, parts, delegate (int part)
		{
			List<ushort> o = results[part] = new List<ushort>();
			for (int b = (int)((long)partly.Count * part / parts); b < (int)((long)partly.Count * (part + 1) / parts); b++)
			{
				BlockPos p = partly[b].Key;
				VoxelBlockData data = partly[b].Value;
				VoxelBlockData[] side = new VoxelBlockData[6];
				for (int d = 0; d < 6; d++)
				{
					blocks.TryGetValue(p.AddCopy(PreviewBehindGlass.DX[d], PreviewBehindGlass.DY[d], PreviewBehindGlass.DZ[d]), out side[d]);
				}
				for (int i = 0; i < 4096; i++)
				{
					if (!data.Has(i) || indices[data.ColourOfSet(i)] == 0)
					{
						continue;
					}
					int x = i >> 8, y = (i >> 4) & 15, z = i & 15, faces = 0;
					for (int d = 0; d < 6; d++)
					{
						int nx = x + PreviewBehindGlass.DX[d], ny = y + PreviewBehindGlass.DY[d], nz = z + PreviewBehindGlass.DZ[d];
						VoxelBlockData n = ((nx | ny | nz) & ~15) == 0 ? data : side[d];
						if (n == null || !n.Has(VoxelBlockData.IndexOf(nx & 15, ny & 15, nz & 15)) || Whole(n, out _))
						{
							faces |= 1 << d;
						}
					}
					if (faces != 0)
					{
						o.Add((ushort)(p.X * 16 + x - bx));
						o.Add((ushort)(p.Y * 16 + y - by));
						o.Add((ushort)(p.Z * 16 + z - bz));
						o.Add((ushort)(data.ColourOfSet(i) | (faces << 8)));
					}
				}
			}
		});
		List<ushort> all = new List<ushort>();
		foreach (List<ushort> r in results)
		{
			all.AddRange(r);
		}
		found.Rest = all.ToArray();
		return found;
	}
}
