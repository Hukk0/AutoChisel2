using System;
using System.Collections.Generic;

namespace AutomaticChiselling;

/// <summary>
/// Turns a 32³ chunk of the edited model into rectangles: equal voxel sides beside each other become one, which is
/// what lets models of any size turn smoothly. One per thread; reads the model only.
/// A rectangle is two words: x, y, z (5 bits each), length along both plane axes less one (5 + 5), side (3), marked (1);
/// then the colour (8) and how dark each corner is (4 x 2).
/// </summary>
internal sealed class EditMesher
{
	public const int N = 32;

	private const int P = N + 2;

	/// <summary>Coarsest level: cells of 8 voxels.</summary>
	public const int MaxLevel = 3;

	private readonly byte[] grid = new byte[P * P * P];

	private readonly bool[] marked = new bool[P * P * P];

	private bool anyMarked;

	private readonly byte[] cell = new byte[4096];

	private readonly int[] mask = new int[N * N];

	private uint[] quads = new uint[4096];

	private int count;

	public ReadOnlySpan<uint> Quads => quads.AsSpan(0, count * 2);

	private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

	/// <summary>How the slice cuts this chunk; equal numbers = the same picture. -1: nothing of it is visible.</summary>
	public static long ClipKey(int x, int y, int z, in EditBounds clip)
	{
		int bx = x * N, by = y * N, bz = z * N;
		if (clip.MaxX < bx || clip.MinX >= bx + N || clip.MaxY < by || clip.MinY >= by + N || clip.MaxZ < bz || clip.MinZ >= bz + N)
		{
			return -1;
		}
		// Where the ends lie, from one voxel before the chunk (its neighbours matter) to one behind it.
		static long Part(int lo, int hi, int b) => (long)Clamp(lo - b + 1, 0, N + 1) << 6 | (long)Clamp(hi - b + 1, 0, N + 1);
		return Part(clip.MinX, clip.MaxX, bx) << 24 | Part(clip.MinY, clip.MaxY, by) << 12 | Part(clip.MinZ, clip.MaxZ, bz);
	}

	/// <summary>Works out one chunk at a level of detail (0 = every voxel). Returns the number of rectangles, see <see cref="Quads"/>.</summary>
	public int Build(EditVoxels m, EditSelection selection, int x, int y, int z, in EditBounds clip, int level)
	{
		count = 0;
		if (ClipKey(x, y, z, clip) < 0 || !Load(m, selection, x, y, z, clip, level))
		{
			return 0;
		}
		int n = N >> level;
		for (int d = 0; d < 6; d++)
		{
			Side(d, n, level == 0);
		}
		return count;
	}

	/// <summary>Fills the grid with the chunk and what touches it. False when no side of the chunk can be seen.</summary>
	private bool Load(EditVoxels m, EditSelection selection, int x, int y, int z, in EditBounds clip, int level)
	{
		int cx = x * 2, cy = y * 2, cz = z * 2;
		// All empty, or solid between solid neighbours: most of a big model.
		bool empty = true, solid = true;
		for (int i = 0; i < 8; i++)
		{
			byte[] c = m.Peek(cx + (i & 1), cy + (i >> 1 & 1), cz + (i >> 2), out _);
			empty &= c == EditVoxels.Empty;
			solid &= c != null && EditVoxels.IsUniform(c);
		}
		if (empty)
		{
			return false;
		}
		int bx = x * N, by = y * N, bz = z * N;
		bool cut = clip.MinX >= bx || clip.MaxX < bx + N || clip.MinY >= by || clip.MaxY < by + N || clip.MinZ >= bz || clip.MaxZ < bz + N;
		if (solid && !cut)
		{
			for (int i = 0; i < 4 && solid; i++)
			{
				int u = i & 1, v = i >> 1;
				solid = Full(m, cx - 1, cy + u, cz + v) && Full(m, cx + 2, cy + u, cz + v) && Full(m, cx + u, cy - 1, cz + v)
					&& Full(m, cx + u, cy + 2, cz + v) && Full(m, cx + u, cy + v, cz - 1) && Full(m, cx + u, cy + v, cz + 2);
			}
			if (solid)
			{
				return false;
			}
		}
		Array.Clear(grid);
		if (anyMarked)
		{
			Array.Clear(marked);
			anyMarked = false;
		}
		int n = N >> level, step = 1 << level;
		for (int i = -1; i <= 2; i++)
		{
			for (int j = -1; j <= 2; j++)
			{
				for (int k = -1; k <= 2; k++)
				{
					int outer = (i is -1 or 2 ? 1 : 0) + (j is -1 or 2 ? 1 : 0) + (k is -1 or 2 ? 1 : 0);
					// Corners and edges only matter for the shadows, which coarse levels do without.
					if (outer > 1 && level > 0)
					{
						continue;
					}
					byte[] src = m.Peek(cx + i, cy + j, cz + k, out SourceVoxels.Cell packed);
					if (src == EditVoxels.Empty)
					{
						continue;
					}
					if (src == null)
					{
						Array.Clear(cell);
						SourceVoxels.CopyTo(packed, cell);
						src = cell;
					}
					Range(i, step, out int x0, out int x1);
					Range(j, step, out int y0, out int y1);
					Range(k, step, out int z0, out int z1);
					// What the slice hides is not there.
					int ox = (cx + i) << 4, oy = (cy + j) << 4, oz = (cz + k) << 4;
					x0 = Math.Max(x0, clip.MinX - ox);
					y0 = Math.Max(y0, clip.MinY - oy);
					z0 = Math.Max(z0, clip.MinZ - oz);
					x1 = Math.Min(x1, clip.MaxX - ox);
					y1 = Math.Min(y1, clip.MaxY - oy);
					z1 = Math.Min(z1, clip.MaxZ - oz);
					if (z0 > z1)
					{
						continue;
					}
					ulong[] marks = null;
					if (outer == 0 && selection != null)
					{
						selection.Cells.TryGetValue(EditVoxels.Key(cx + i, cy + j, cz + k), out marks);
						anyMarked |= marks != null;
					}
					for (int a = x0; a <= x1; a++)
					{
						int gx = At(i, a, level, n) * P * P;
						for (int b = y0; b <= y1; b++)
						{
							int row = gx + At(j, b, level, n) * P, from = a << 8 | b << 4;
							if (level == 0)
							{
								src.AsSpan(from + z0, z1 - z0 + 1).CopyTo(grid.AsSpan(row + At(k, z0, 0, n)));
								if (marks != null)
								{
									for (int c = z0; c <= z1; c++)
									{
										marked[row + At(k, c, 0, n)] = EditSelection.Has(marks, from | c);
									}
								}
								continue;
							}
							for (int c = z0; c <= z1; c++)
							{
								byte colour = src[from | c];
								if (colour != 0)
								{
									int g = row + At(k, c, level, n);
									grid[g] = colour;
									if (marks != null && EditSelection.Has(marks, from | c))
									{
										marked[g] = true;
									}
								}
							}
						}
					}
				}
			}
		}
		return true;
	}

	private static bool Full(EditVoxels m, int cx, int cy, int cz)
	{
		byte[] c = m.Peek(cx, cy, cz, out _);
		return c != null && EditVoxels.IsUniform(c);
	}

	/// <summary>Which local coordinates of cell i (-1..2) the grid has room for.</summary>
	private static void Range(int i, int step, out int from, out int to)
	{
		from = i == -1 ? 16 - step : 0;
		to = i == 2 ? step - 1 : 15;
	}

	private static int At(int i, int local, int level, int n)
	{
		return i == -1 ? 0 : i == 2 ? n + 1 : 1 + ((i << 4 | local) >> level);
	}

	// Strides of the grid per axis, and the two plane axes of each side.
	private static readonly int[] Stride = { P * P, P, 1 };

	private static readonly int[] UAxis = { 1, 0, 0 }, VAxis = { 2, 2, 1 };

	private const int Bright = 0xFF << 9;

	private void Side(int d, int n, bool shadows)
	{
		int axis = d >> 1, front = (d & 1) == 0 ? Stride[axis] : -Stride[axis];
		int su = Stride[UAxis[axis]], sv = Stride[VAxis[axis]], sw = Stride[axis];
		byte[] g = grid;
		int[] mask = this.mask;
		for (int w = 0; w < n; w++)
		{
			bool any = false;
			int layer = (w + 1) * sw + su + sv;
			for (int u = 0; u < n; u++)
			{
				int at = layer + u * su;
				for (int v = 0; v < n; v++, at += sv)
				{
					int key = 0;
					if (g[at] != 0 && g[at + front] == 0)
					{
						key = g[at] | 1 << 17 | (anyMarked && marked[at] ? 1 << 8 : 0) | (shadows ? Shadow(g, at + front, su, sv) : Bright);
						any = true;
					}
					mask[u * N + v] = key;
				}
			}
			if (any)
			{
				Merge(d, axis, w, n);
			}
		}
	}

	/// <summary>How open each corner of a side is (3 = fully): (u0,v0), (u1,v0), (u1,v1), (u0,v1), two bits each from bit 9.</summary>
	private static int Shadow(byte[] g, int at, int su, int sv)
	{
		int a = g[at - su] != 0 ? 1 : 0, b = g[at + su] != 0 ? 1 : 0, c = g[at - sv] != 0 ? 1 : 0, d = g[at + sv] != 0 ? 1 : 0;
		int ac = g[at - su - sv] != 0 ? 1 : 0, bc = g[at + su - sv] != 0 ? 1 : 0, bd = g[at + su + sv] != 0 ? 1 : 0, ad = g[at - su + sv] != 0 ? 1 : 0;
		if ((a | b | c | d | ac | bc | bd | ad) == 0)
		{
			return Bright;
		}
		static int Corner(int p, int q, int r) => (p & q) != 0 ? 0 : 3 - p - q - r;
		return (Corner(a, c, ac) | Corner(b, c, bc) << 2 | Corner(b, d, bd) << 4 | Corner(a, d, ad) << 6) << 9;
	}

	private void Merge(int d, int axis, int w, int n)
	{
		int[] mask = this.mask;
		for (int u = 0; u < n; u++)
		{
			for (int v = 0; v < n;)
			{
				int key = mask[u * N + v];
				if (key == 0)
				{
					v++;
					continue;
				}
				int s0 = key >> 9 & 3, s1 = key >> 11 & 3, s2 = key >> 13 & 3, s3 = key >> 15 & 3;
				int dv = 1, du = 1;
				// Sides grow together only in the direction their shadow does not change in.
				if (s0 == s3 && s1 == s2)
				{
					while (v + dv < n && mask[u * N + v + dv] == key)
					{
						dv++;
					}
				}
				if (s0 == s1 && s3 == s2)
				{
					while (u + du < n && mask.AsSpan((u + du) * N + v, dv).IndexOfAnyExcept(key) < 0)
					{
						du++;
					}
				}
				for (int i = 0; i < du; i++)
				{
					mask.AsSpan((u + i) * N + v, dv).Clear();
				}
				if (count * 2 + 2 > quads.Length)
				{
					Array.Resize(ref quads, quads.Length * 2);
				}
				int x = axis == 0 ? w : u, y = axis == 0 ? u : axis == 1 ? w : v, z = axis == 2 ? w : v;
				quads[count * 2] = (uint)(x | y << 5 | z << 10 | (du - 1) << 15 | (dv - 1) << 20 | d << 25 | (key >> 8 & 1) << 28);
				quads[count * 2 + 1] = (uint)((key & 255) | (key >> 9 & 255) << 8);
				count++;
				v += dv;
			}
		}
	}
}
