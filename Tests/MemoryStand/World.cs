using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace MemoryStand;

/// <summary>
/// A box of blocks that answers the mod's packets the way the server does: breaks and places blocks, turns them into
/// chisel blocks, cuts and fills voxels, adds materials. Chisel blocks are kept as plain arrays and handed out as
/// the game's block entities only when asked for, so <see cref="Bytes"/> is all the memory this world takes.
/// </summary>
internal sealed class FakeWorld
{
	private sealed class Cell
	{
		public int[] Ids;

		public uint[] Cuboids;

		public ushort[] Avail;
	}

	private readonly int x0, y0, z0, sx, sy, sz;

	private readonly Cell[] cells;

	/// <summary>Block id of every place that is not a chisel block.</summary>
	private readonly ushort[] plain;

	public Block Chisel;

	// The block being cut, voxel by voxel: 0 = empty, otherwise material slot + 1.
	private readonly byte[] vox = new byte[4096];

	private int hot = -1;

	private bool hotDirty;

	public long Cuts, Adds, Refused, Breaks, Places, Materials, Late;

	public FakeWorld(BlockPos min, BlockPos max, int fill)
	{
		x0 = min.X;
		y0 = min.Y;
		z0 = min.Z;
		sx = max.X - min.X + 1;
		sy = max.Y - min.Y + 1;
		sz = max.Z - min.Z + 1;
		cells = new Cell[sx * sy * sz];
		plain = new ushort[cells.Length];
		Array.Fill(plain, (ushort)fill);
	}

	public long Bytes
	{
		get
		{
			Flush();
			long n = 24L + 8L * cells.Length + 24L + 2L * plain.Length;
			foreach (Cell c in cells)
			{
				if (c != null)
				{
					n += 40 + Arr(4 * c.Ids.Length) + Arr(4 * c.Cuboids.Length) + Arr(2 * c.Avail.Length);
				}
			}
			return n;
		}
	}

	private static long Arr(long data) => 24 + (data + 7) / 8 * 8;

	public int ChiselBlocks => cells.Count(c => c != null);

	private int Index(int x, int y, int z)
	{
		x -= x0;
		y -= y0;
		z -= z0;
		return ((uint)x < (uint)sx && (uint)y < (uint)sy && (uint)z < (uint)sz) ? ((x * sy + y) * sz + z) : -1;
	}

	public Block BlockAt(BlockPos p)
	{
		int i = Index(p.X, p.Y, p.Z);
		return (i < 0) ? Host.Blocks[0] : (cells[i] != null) ? Chisel : Host.Blocks[plain[i]];
	}

	public BlockEntity EntityAt(BlockPos p)
	{
		int i = Index(p.X, p.Y, p.Z);
		if (i < 0 || cells[i] == null)
		{
			return null;
		}
		if (i == hot)
		{
			Flush();
		}
		Cell c = cells[i];
		return new BlockEntityChisel
		{
			Pos = p.Copy(),
			BlockIds = (int[])c.Ids.Clone(),
			VoxelCuboids = new List<uint>(c.Cuboids),
			AvailMaterialQuantities = (ushort[])c.Avail.Clone()
		};
	}

	// ------------------------------------------------------------------ the server's side of the mod's packets

	public void Break(int x, int y, int z)
	{
		int i = Index(x, y, z);
		if (i >= 0)
		{
			if (i == hot)
			{
				hot = -1;
			}
			Breaks++;
			cells[i] = null;
			plain[i] = 0;
		}
	}

	public void Place(int x, int y, int z, int id)
	{
		int i = Index(x, y, z);
		if (i >= 0 && cells[i] == null && plain[i] == 0)
		{
			Places++;
			plain[i] = (ushort)id;
		}
	}

	/// <summary>The right click that makes a chisel block; the stand has no packet for it, the next one brings it.</summary>
	public bool Touch(int x, int y, int z)
	{
		int i = Index(x, y, z);
		if (i < 0 || (cells[i] == null && plain[i] == 0))
		{
			return false;
		}
		if (cells[i] == null)
		{
			cells[i] = new Cell
			{
				Ids = new int[1] { plain[i] },
				Cuboids = new uint[1] { BlockEntityMicroBlock.ToUint(0, 0, 0, 16, 16, 16, 0) },
				Avail = new ushort[1] { 4096 }
			};
		}
		if (hot != i)
		{
			Flush();
			hot = i;
			hotDirty = false;
			Array.Clear(vox);
			CuboidWithMaterial c = new CuboidWithMaterial();
			foreach (uint u in cells[i].Cuboids)
			{
				BlockEntityMicroBlock.FromUint(u, c);
				Fill(c.X1, c.Y1, c.Z1, c.X2, c.Y2, c.Z2, (byte)(c.Material + 1));
			}
		}
		return true;
	}

	public void AddMaterial(int x, int y, int z, int id)
	{
		if (!Touch(x, y, z))
		{
			return;
		}
		Materials++;
		Cell c = cells[hot];
		int at = Array.IndexOf(c.Ids, id);
		if (at >= 0)
		{
			c.Avail[at] = (ushort)Math.Min(65535, c.Avail[at] + 4096);
			return;
		}
		c.Ids = c.Ids.Append(id).ToArray();
		c.Avail = c.Avail.Append((ushort)4096).ToArray();
	}

	/// <summary>Packet 1010, as BlockEntityChisel.OnReceivedClientPacket with the plain brush modes.</summary>
	public void Cut(BlockPos p, byte[] data, int brush)
	{
		int x = BitConverter.ToInt32(data, 0), y = BitConverter.ToInt32(data, 4), z = BitConverter.ToInt32(data, 8);
		bool remove = data[12] != 0;
		int facing = BitConverter.ToInt16(data, 13);
		byte slot = data[15];
		if (!Touch(p.X, p.Y, p.Z))
		{
			Refused++;
			return;
		}
		if (!remove)
		{
			Vec3i n = BlockFacing.ALLFACES[facing].Normali;
			x += n.X * brush;
			y += n.Y * brush;
			z += n.Z * brush;
		}
		if (x < 0 || y < 0 || z < 0 || x >= 16 || y >= 16 || z >= 16)
		{
			Refused++;
			return;
		}
		slot = (byte)Math.Clamp((int)slot, 0, cells[hot].Ids.Length - 1);
		if (remove)
		{
			Cuts++;
		}
		else
		{
			Adds++;
		}
		Fill(x, y, z, Math.Min(16, x + brush), Math.Min(16, y + brush), Math.Min(16, z + brush), remove ? (byte)0 : (byte)(slot + 1));
		hotDirty = true;
	}

	private void Fill(int x1, int y1, int z1, int x2, int y2, int z2, byte v)
	{
		for (int x = x1; x < x2; x++)
		{
			for (int y = y1; y < y2; y++)
			{
				vox.AsSpan((x * 16 + y) * 16 + z1, z2 - z1).Fill(v);
			}
		}
	}

	/// <summary>The block in work becomes cuboids again, merged like the game does.</summary>
	private void Flush()
	{
		if (hot < 0 || !hotDirty)
		{
			return;
		}
		hotDirty = false;
		byte[] left = (byte[])vox.Clone();
		List<uint> res = new List<uint>();
		for (int x = 0; x < 16; x++)
		{
			for (int y = 0; y < 16; y++)
			{
				for (int z = 0; z < 16; z++)
				{
					byte v = left[(x * 16 + y) * 16 + z];
					if (v == 0)
					{
						continue;
					}
					int z2 = z + 1, y2 = y + 1, x2 = x + 1;
					while (z2 < 16 && left[(x * 16 + y) * 16 + z2] == v)
					{
						z2++;
					}
					bool Row(int a, int b)
					{
						for (int c = z; c < z2; c++)
						{
							if (left[(a * 16 + b) * 16 + c] != v)
							{
								return false;
							}
						}
						return true;
					}
					while (y2 < 16 && Row(x, y2))
					{
						y2++;
					}
					bool Slab(int a)
					{
						for (int b = y; b < y2; b++)
						{
							if (!Row(a, b))
							{
								return false;
							}
						}
						return true;
					}
					while (x2 < 16 && Slab(x2))
					{
						x2++;
					}
					for (int a = x; a < x2; a++)
					{
						for (int b = y; b < y2; b++)
						{
							Array.Clear(left, (a * 16 + b) * 16 + z, z2 - z);
						}
					}
					res.Add(BlockEntityMicroBlock.ToUint(x, y, z, x2, y2, z2, v - 1));
				}
			}
		}
		if (res.Count == 0)
		{
			cells[hot] = null;
			plain[hot] = 0;
			hot = -1;
			return;
		}
		cells[hot].Cuboids = res.ToArray();
	}

	/// <summary>Voxels of the block as block ids (0 = air): what the finished build is checked against.</summary>
	public bool Voxels(BlockPos p, int[] ids)
	{
		int i = Index(p.X, p.Y, p.Z);
		Flush();
		if (i < 0)
		{
			Array.Clear(ids);
			return false;
		}
		Cell c = cells[i];
		if (c == null)
		{
			Array.Fill(ids, (int)plain[i]);
			return plain[i] != 0;
		}
		Array.Clear(ids);
		CuboidWithMaterial w = new CuboidWithMaterial();
		foreach (uint u in c.Cuboids)
		{
			BlockEntityMicroBlock.FromUint(u, w);
			for (int x = w.X1; x < w.X2; x++)
			{
				for (int y = w.Y1; y < w.Y2; y++)
				{
					ids.AsSpan((x * 16 + y) * 16 + w.Z1, w.Z2 - w.Z1).Fill(c.Ids[w.Material]);
				}
			}
		}
		return true;
	}
}
