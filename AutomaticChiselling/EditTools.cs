using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace AutomaticChiselling;

/// <summary>
/// The editor's brush: every shape is drawn as boxes and rows, and each of them also on the other side of the mirror
/// planes, through the whole model along the chosen axes, and never outside the visible slice.
/// </summary>
internal sealed class EditBrush
{
	public EditVoxels Voxels;

	public EditVoxels.Mode Mode;

	public byte Colour = 1;

	/// <summary>Mirror planes in half voxels: x goes to Mirror2 - x.</summary>
	public readonly bool[] Mirror = new bool[3];

	public readonly int[] Mirror2 = new int[3];

	/// <summary>The brush goes through the whole model along these axes.</summary>
	public readonly bool[] Through = new bool[3];

	/// <summary>What may be changed (the visible slice; without one everything).</summary>
	public EditBounds Clip = NoClip;

	public static EditBounds NoClip => new EditBounds
	{
		MinX = -EditVoxels.Limit, MinY = -EditVoxels.Limit, MinZ = -EditVoxels.Limit,
		MaxX = EditVoxels.Limit, MaxY = EditVoxels.Limit, MaxZ = EditVoxels.Limit
	};

	public void Box(int x0, int y0, int z0, int x1, int y1, int z1)
	{
		EditBounds b = Voxels.Bounds;
		if (!b.IsEmpty)
		{
			if (Through[0])
			{
				(x0, x1) = (Math.Min(x0, b.MinX), Math.Max(x1, b.MaxX));
			}
			if (Through[1])
			{
				(y0, y1) = (Math.Min(y0, b.MinY), Math.Max(y1, b.MaxY));
			}
			if (Through[2])
			{
				(z0, z1) = (Math.Min(z0, b.MinZ), Math.Max(z1, b.MaxZ));
			}
		}
		for (int m = 0; m < 8; m++)
		{
			if (((m & 1) != 0 && !Mirror[0]) || ((m & 2) != 0 && !Mirror[1]) || ((m & 4) != 0 && !Mirror[2]))
			{
				continue;
			}
			int ax = x0, bx = x1, ay = y0, by = y1, az = z0, bz = z1;
			if ((m & 1) != 0)
			{
				(ax, bx) = (Mirror2[0] - x1, Mirror2[0] - x0);
			}
			if ((m & 2) != 0)
			{
				(ay, by) = (Mirror2[1] - y1, Mirror2[1] - y0);
			}
			if ((m & 4) != 0)
			{
				(az, bz) = (Mirror2[2] - z1, Mirror2[2] - z0);
			}
			Voxels.Box(Math.Max(ax, Clip.MinX), Math.Max(ay, Clip.MinY), Math.Max(az, Clip.MinZ),
				Math.Min(bx, Clip.MaxX), Math.Min(by, Clip.MaxY), Math.Min(bz, Clip.MaxZ), Mode, Colour);
		}
	}

	/// <summary>A round brush of the given size with its lowest corner at x, y, z; <paramref name="flat"/>: a disc across that axis (-1 = a ball).</summary>
	public void Ball(int x, int y, int z, int size, int flat)
	{
		if (size <= 2)
		{
			Box(x, y, z, x + (flat == 0 ? 0 : size - 1), y + (flat == 1 ? 0 : size - 1), z + (flat == 2 ? 0 : size - 1));
			return;
		}
		Ellipsoid(x, y, z, x + (flat == 0 ? 0 : size - 1), y + (flat == 1 ? 0 : size - 1), z + (flat == 2 ? 0 : size - 1), flat, false);
	}

	/// <summary>
	/// The ellipsoid that fills a box, or an elliptic cylinder along <paramref name="along"/> (0..2; -1 = ellipsoid).
	/// <paramref name="hollow"/>: only its one voxel thick wall.
	/// </summary>
	public void Ellipsoid(int x0, int y0, int z0, int x1, int y1, int z1, int along, bool hollow)
	{
		double rx = (x1 - x0 + 1) / 2.0, ry = (y1 - y0 + 1) / 2.0, rz = (z1 - z0 + 1) / 2.0;
		double mx = x0 + rx, my = y0 + ry, mz = z0 + rz;
		// How far along z the shape reaches in the row x, y: half its length, or below 0 for not at all.
		double Half(int x, int y)
		{
			double dx = along == 0 ? 0.0 : (x + 0.5 - mx) / rx, dy = along == 1 ? 0.0 : (y + 0.5 - my) / ry;
			double r = 1.0 - dx * dx - dy * dy;
			return r <= 0.0 ? -1.0 : along == 2 ? rz : rz * Math.Sqrt(r);
		}
		bool Row(int x, int y, out int a, out int b)
		{
			a = b = 0;
			if (x < x0 || x > x1 || y < y0 || y > y1)
			{
				return false;
			}
			double h = Half(x, y);
			if (h < 0.0)
			{
				return false;
			}
			a = (int)Math.Ceiling(mz - h - 0.5 - 1e-9);
			b = (int)Math.Floor(mz + h - 0.5 + 1e-9);
			return a <= b;
		}
		for (int x = x0; x <= x1; x++)
		{
			for (int y = y0; y <= y1; y++)
			{
				if (!Row(x, y, out int a, out int b))
				{
					continue;
				}
				if (!hollow)
				{
					Box(x, y, a, x, y, b);
					continue;
				}
				// The inside is what all four neighbour rows have too, less its own ends.
				int ia = along == 2 ? a : a + 1, ib = along == 2 ? b : b - 1;
				bool inside = true;
				foreach ((int nx, int ny) in stackalloc[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
				{
					if ((along == 0 && ny == y) || (along == 1 && nx == x))
					{
						continue;
					}
					if (!Row(nx, ny, out int na, out int nb))
					{
						inside = false;
						break;
					}
					ia = Math.Max(ia, na);
					ib = Math.Min(ib, nb);
				}
				if (!inside || ia > ib)
				{
					Box(x, y, a, x, y, b);
					continue;
				}
				if (a < ia)
				{
					Box(x, y, a, x, y, ia - 1);
				}
				if (ib < b)
				{
					Box(x, y, ib + 1, x, y, b);
				}
			}
		}
	}

	/// <summary>A box, or only its walls.</summary>
	public void Block(int x0, int y0, int z0, int x1, int y1, int z1, bool hollow)
	{
		if (!hollow || x1 - x0 < 2 || z1 - z0 < 2 || y1 - y0 < 2)
		{
			// A flat one: its frame.
			if (hollow)
			{
				Frame(x0, y0, z0, x1, y1, z1);
				return;
			}
			Box(x0, y0, z0, x1, y1, z1);
			return;
		}
		Box(x0, y0, z0, x1, y0, z1);
		Box(x0, y1, z0, x1, y1, z1);
		Box(x0, y0 + 1, z0, x0, y1 - 1, z1);
		Box(x1, y0 + 1, z0, x1, y1 - 1, z1);
		Box(x0 + 1, y0 + 1, z0, x1 - 1, y1 - 1, z0);
		Box(x0 + 1, y0 + 1, z1, x1 - 1, y1 - 1, z1);
	}

	private void Frame(int x0, int y0, int z0, int x1, int y1, int z1)
	{
		int sx = x1 - x0, sy = y1 - y0, sz = z1 - z0;
		int thin = sx <= sy && sx <= sz ? 0 : sy <= sz ? 1 : 2;
		if (thin != 0)
		{
			Box(x0, y0, z0, x0, y1, z1);
			Box(x1, y0, z0, x1, y1, z1);
		}
		if (thin != 1)
		{
			Box(x0, y0, z0, x1, y0, z1);
			Box(x0, y1, z0, x1, y1, z1);
		}
		if (thin != 2)
		{
			Box(x0, y0, z0, x1, y1, z0);
			Box(x0, y0, z1, x1, y1, z1);
		}
	}

	/// <summary>A pyramid on the lower side of the box.</summary>
	public void Pyramid(int x0, int y0, int z0, int x1, int y1, int z1, bool round)
	{
		int h = y1 - y0 + 1;
		double w = (x1 - x0 + 1) / 2.0, d = (z1 - z0 + 1) / 2.0;
		for (int i = 0; i < h; i++)
		{
			double k = (double)i / h;
			int ix = (int)Math.Floor(w * k), iz = (int)Math.Floor(d * k);
			int ax = x0 + ix, bx = x1 - ix, az = z0 + iz, bz = z1 - iz;
			if (ax > bx || az > bz)
			{
				break;
			}
			if (round)
			{
				Ellipsoid(ax, y0 + i, az, bx, y0 + i, bz, 1, false);
			}
			else
			{
				Box(ax, y0 + i, az, bx, y0 + i, bz);
			}
		}
	}

	/// <summary>A line of brush stamps from a to b.</summary>
	public void Line(int ax, int ay, int az, int bx, int by, int bz, Action<int, int, int> stamp)
	{
		int n = Math.Max(Math.Abs(bx - ax), Math.Max(Math.Abs(by - ay), Math.Abs(bz - az)));
		for (int i = 0; i <= n; i++)
		{
			double k = n == 0 ? 0.0 : (double)i / n;
			stamp((int)Math.Round(ax + (bx - ax) * k), (int)Math.Round(ay + (by - ay) * k), (int)Math.Round(az + (bz - az) * k));
		}
	}
}

/// <summary>A connected part of a flat side of the model: rows along the second axis of the plane.</summary>
internal sealed class EditFace
{
	/// <summary>0..2, and which way the side looks (1 or -1).</summary>
	public int Axis, Sign;

	/// <summary>The layer of voxels the side belongs to.</summary>
	public int Layer;

	/// <summary>Rows: u, first v, last v. Plane axes: (y, z), (x, z) or (x, y).</summary>
	public readonly List<(int u, int v0, int v1)> Rows = new List<(int, int, int)>();

	public long Count;

	/// <summary>The side was larger than can be taken at once.</summary>
	public bool Cut;

	public static (int x, int y, int z) At(int axis, int layer, int u, int v)
	{
		return axis == 0 ? (layer, u, v) : axis == 1 ? (u, layer, v) : (u, v, layer);
	}

	/// <summary>Layers from .. to (counted outwards from the side's own layer 0) of the part, as boxes.</summary>
	public void Draw(EditBrush brush, int from, int to)
	{
		int a = Layer + Sign * from, b = Layer + Sign * to;
		if (a > b)
		{
			(a, b) = (b, a);
		}
		// Equal rows beside each other go together: a large rectangle is one box.
		for (int i = 0; i < Rows.Count;)
		{
			var r = Rows[i];
			int u1 = r.u;
			int j = i + 1;
			while (j < Rows.Count && Rows[j].u == u1 + 1 && Rows[j].v0 == r.v0 && Rows[j].v1 == r.v1)
			{
				u1++;
				j++;
			}
			var (x0, y0, z0) = At(Axis, a, r.u, r.v0);
			var (x1, y1, z1) = At(Axis, b, u1, r.v1);
			brush.Box(x0, y0, z0, x1, y1, z1);
			i = j;
		}
	}
}

/// <summary>Everything the editor does to a model at once. Works on any thread; no game or graphics calls.</summary>
internal static class EditTools
{
	private static readonly int[] DX = { 1, -1, 0, 0, 0, 0 }, DY = { 0, 0, 1, -1, 0, 0 }, DZ = { 0, 0, 0, 0, 1, -1 };

	/// <summary>Largest flat part a face brush takes, in voxels.</summary>
	private const int MaxFace = 4_000_000;

	// ------------------------------------------------------------------ finding connected voxels

	/// <summary>
	/// The open voxels of one side connected with the hit one: of the same colour, or of any
	/// (<paramref name="anyColour"/>); <paramref name="corners"/>: also those that touch only at a corner.
	/// </summary>
	public static EditFace Face(EditVoxels m, in EditVoxels.Hit hit, bool anyColour, bool corners, in EditBounds clip)
	{
		int axis = hit.Axis;
		EditFace face = new EditFace
		{
			Axis = axis,
			Sign = hit.NX + hit.NY + hit.NZ,
			Layer = axis == 0 ? hit.X : axis == 1 ? hit.Y : hit.Z
		};
		EditBounds c = clip;
		byte want = m.Get(hit.X, hit.Y, hit.Z);
		int ua = axis == 0 ? 1 : 0, va = axis == 2 ? 1 : 2;
		int u0 = c.Min(ua), u1 = c.Max(ua), v0 = c.Min(va), v1 = c.Max(va);
		int front = face.Layer + face.Sign;
		bool covered = front >= c.Min(axis) && front <= c.Max(axis);
		bool Open(int u, int v)
		{
			if (u < u0 || u > u1 || v < v0 || v > v1)
			{
				return false;
			}
			var (x, y, z) = EditFace.At(axis, face.Layer, u, v);
			byte have = m.Get(x, y, z);
			if (have == 0 || (!anyColour && have != want))
			{
				return false;
			}
			if (!covered)
			{
				return true;
			}
			(x, y, z) = EditFace.At(axis, front, u, v);
			return m.Get(x, y, z) == 0;
		}
		Dictionary<long, ulong[]> seen = new Dictionary<long, ulong[]>();
		bool Mark(int u, int v)
		{
			long key = ((long)(u >> 6) << 32) ^ (uint)(v >> 6);
			if (!seen.TryGetValue(key, out ulong[] p))
			{
				seen[key] = p = new ulong[64];
			}
			ulong bit = 1UL << (v & 63);
			if ((p[u & 63] & bit) != 0)
			{
				return false;
			}
			p[u & 63] |= bit;
			return true;
		}
		var (hu, hv) = axis == 0 ? (hit.Y, hit.Z) : axis == 1 ? (hit.X, hit.Z) : (hit.X, hit.Y);
		Queue<(int, int)> queue = new Queue<(int, int)>();
		Mark(hu, hv);
		queue.Enqueue((hu, hv));
		face.Count = 1;
		while (queue.Count > 0)
		{
			var (u, v) = queue.Dequeue();
			for (int du = -1; du <= 1; du++)
			{
				for (int dv = -1; dv <= 1; dv++)
				{
					if ((du == 0 && dv == 0) || (!corners && du != 0 && dv != 0) || !Open(u + du, v + dv))
					{
						continue;
					}
					if (face.Count >= MaxFace)
					{
						face.Cut = true;
						continue;
					}
					if (Mark(u + du, v + dv))
					{
						face.Count++;
						queue.Enqueue((u + du, v + dv));
					}
				}
			}
		}
		// The marks as rows, sorted by u, then v.
		foreach (KeyValuePair<long, ulong[]> kv in seen)
		{
			int pu = (int)(kv.Key >> 32), pv = (int)(uint)kv.Key;
			// The low half was mixed in as unsigned: a negative one does not change the high half.
			for (int i = 0; i < 64; i++)
			{
				ulong w = kv.Value[i];
				while (w != 0)
				{
					int a = BitOperations.TrailingZeroCount(w);
					int n = BitOperations.TrailingZeroCount(~(w >> a));
					face.Rows.Add(((pu << 6) + i, (pv << 6) + a, (pv << 6) + a + n - 1));
					w = a + n >= 64 ? 0 : w & (ulong.MaxValue << (a + n));
				}
			}
		}
		face.Rows.Sort();
		int k = 0;
		for (int i = 1; i < face.Rows.Count; i++)
		{
			var (a, b) = (face.Rows[k], face.Rows[i]);
			if (a.u == b.u && a.v1 + 1 == b.v0)
			{
				face.Rows[k] = (a.u, a.v0, b.v1);
			}
			else
			{
				face.Rows[++k] = b;
			}
		}
		face.Rows.RemoveRange(k + 1, face.Rows.Count - k - 1);
		face.Rows.Sort(static (a, b) => a.v0 != b.v0 ? a.v0.CompareTo(b.v0) : a.v1 != b.v1 ? a.v1.CompareTo(b.v1) : a.u.CompareTo(b.u));
		return face;
	}

	/// <summary>All voxels connected with one: through sides, and through corners too when <paramref name="corners"/>.</summary>
	public static EditSelection Connected(EditVoxels m, int x, int y, int z, bool anyColour, bool corners, in EditBounds clip)
	{
		byte want = m.Get(x, y, z);
		if (want == 0)
		{
			return null;
		}
		EditBounds c = clip;
		Dictionary<long, ulong[]> marks = new Dictionary<long, ulong[]>();
		Dictionary<long, byte[]> read = new Dictionary<long, byte[]>();
		byte[] Cell(long key, int cx, int cy, int cz)
		{
			if (!read.TryGetValue(key, out byte[] cell))
			{
				read[key] = cell = m.Read(cx, cy, cz);
			}
			return cell;
		}
		// Whole cells of one colour are taken at once: the inside of a solid model is nothing but those.
		bool Whole(byte[] cell, int cx, int cy, int cz)
		{
			return EditVoxels.IsUniform(cell) && (anyColour || cell[0] == want) && cx << 4 >= c.MinX && (cx << 4) + 15 <= c.MaxX
				&& cy << 4 >= c.MinY && (cy << 4) + 15 <= c.MaxY && cz << 4 >= c.MinZ && (cz << 4) + 15 <= c.MaxZ;
		}
		Stack<(int, int, int)> cells = new Stack<(int, int, int)>();
		Stack<(int, int, int)> todo = new Stack<(int, int, int)>();
		long lastKey = long.MinValue;
		byte[] last = null;
		ulong[] lastMarks = null;
		void Reach(int vx, int vy, int vz)
		{
			if (vx < c.MinX || vx > c.MaxX || vy < c.MinY || vy > c.MaxY || vz < c.MinZ || vz > c.MaxZ)
			{
				return;
			}
			int cx = vx >> 4, cy = vy >> 4, cz = vz >> 4;
			long key = EditVoxels.Key(cx, cy, cz);
			if (key != lastKey)
			{
				lastKey = key;
				last = Cell(key, cx, cy, cz);
				marks.TryGetValue(key, out lastMarks);
			}
			if (lastMarks == EditSelection.All)
			{
				return;
			}
			int li = EditVoxels.Local(vx, vy, vz);
			byte have = last[li];
			if (have == 0 || (!anyColour && have != want))
			{
				return;
			}
			if (lastMarks == null)
			{
				if (Whole(last, cx, cy, cz))
				{
					marks[key] = lastMarks = EditSelection.All;
					cells.Push((cx, cy, cz));
					return;
				}
				marks[key] = lastMarks = new ulong[64];
			}
			ulong bit = 1UL << (li & 63);
			if ((lastMarks[li >> 6] & bit) == 0)
			{
				lastMarks[li >> 6] |= bit;
				todo.Push((vx, vy, vz));
			}
		}
		Reach(x, y, z);
		int steps = 0;
		while (cells.Count > 0 || todo.Count > 0)
		{
			if ((++steps & 0xFFFF) == 0)
			{
				ModelMemoryWatch.Check();
			}
			if (cells.Count > 0)
			{
				var (cx, cy, cz) = cells.Pop();
				int bx = cx << 4, by = cy << 4, bz = cz << 4;
				for (int d = 0; d < 6; d++)
				{
					int nx = cx + DX[d], ny = cy + DY[d], nz = cz + DZ[d];
					long key = EditVoxels.Key(nx, ny, nz);
					if (marks.TryGetValue(key, out ulong[] done) && done == EditSelection.All)
					{
						continue;
					}
					if (Whole(Cell(key, nx, ny, nz), nx, ny, nz))
					{
						Reach(nx << 4, ny << 4, nz << 4);
						continue;
					}
					for (int i = 0; i < 16; i++)
					{
						for (int j = 0; j < 16; j++)
						{
							switch (d >> 1)
							{
							case 0:
								Reach(d == 0 ? bx + 16 : bx - 1, by + i, bz + j);
								break;
							case 1:
								Reach(bx + i, d == 2 ? by + 16 : by - 1, bz + j);
								break;
							default:
								Reach(bx + i, by + j, d == 4 ? bz + 16 : bz - 1);
								break;
							}
						}
					}
				}
				continue;
			}
			var (px, py, pz) = todo.Pop();
			if (!corners)
			{
				for (int d = 0; d < 6; d++)
				{
					Reach(px + DX[d], py + DY[d], pz + DZ[d]);
				}
				continue;
			}
			for (int i = 0; i < 27; i++)
			{
				if (i != 13)
				{
					Reach(px + i / 9 - 1, py + i / 3 % 3 - 1, pz + i % 3 - 1);
				}
			}
		}
		return EditSelection.Of(marks);
	}

	// ------------------------------------------------------------------ selecting

	/// <summary>Marks the voxels a test accepts, cell by cell on all cores. The test gets the cell and the bits to fill; it returns false for none.</summary>
	private static EditSelection Mark(EditVoxels m, Func<long, byte[], ulong[], bool> test)
	{
		List<long> keys = m.CellKeys();
		ulong[][] bits = new ulong[keys.Count][];
		ParallelGrid.ForRanges(keys.Count, 64, (from, to) =>
		{
			for (int i = from; i < to; i++)
			{
				if ((i & 255) == 0)
				{
					ModelMemoryWatch.Check();
				}
				EditVoxels.Unkey(keys[i], out int cx, out int cy, out int cz);
				ulong[] b = new ulong[64];
				if (test(keys[i], m.Read(cx, cy, cz), b))
				{
					bits[i] = b.AsSpan().IndexOfAnyExcept(ulong.MaxValue) < 0 ? EditSelection.All : b.AsSpan().IndexOfAnyExcept(0UL) < 0 ? null : b;
				}
			}
		});
		Dictionary<long, ulong[]> cells = new Dictionary<long, ulong[]>();
		for (int i = 0; i < bits.Length; i++)
		{
			if (bits[i] != null)
			{
				cells[keys[i]] = bits[i];
			}
		}
		return EditSelection.Of(cells);
	}

	/// <summary>Leaves only the voxels inside the box.</summary>
	private static void Trim(long key, ulong[] bits, in EditBounds clip)
	{
		EditVoxels.Unkey(key, out int cx, out int cy, out int cz);
		int bx = cx << 4, by = cy << 4, bz = cz << 4;
		if (bx >= clip.MinX && by >= clip.MinY && bz >= clip.MinZ && bx + 15 <= clip.MaxX && by + 15 <= clip.MaxY && bz + 15 <= clip.MaxZ)
		{
			return;
		}
		for (int li = 0; li < 4096; li++)
		{
			int x = bx + (li >> 8), y = by + (li >> 4 & 15), z = bz + (li & 15);
			if (x < clip.MinX || x > clip.MaxX || y < clip.MinY || y > clip.MaxY || z < clip.MinZ || z > clip.MaxZ)
			{
				bits[li >> 6] &= ~(1UL << (li & 63));
			}
		}
	}

	public static EditSelection Everything(EditVoxels m, EditBounds clip)
	{
		return Mark(m, (key, cell, bits) =>
		{
			SourceVoxels.BitsOf(cell, bits);
			Trim(key, bits, clip);
			return true;
		});
	}

	public static EditSelection Inverse(EditVoxels m, EditSelection s, EditBounds clip)
	{
		return Mark(m, (key, cell, bits) =>
		{
			SourceVoxels.BitsOf(cell, bits);
			if (s != null && s.Cells.TryGetValue(key, out ulong[] have))
			{
				for (int i = 0; i < 64; i++)
				{
					bits[i] &= ~have[i];
				}
			}
			Trim(key, bits, clip);
			return true;
		});
	}

	public static EditSelection OfColour(EditVoxels m, byte colour, EditBounds clip)
	{
		return Mark(m, (key, cell, bits) =>
		{
			if (EditVoxels.IsUniform(cell))
			{
				if (cell[0] != colour)
				{
					return false;
				}
				Array.Fill(bits, ulong.MaxValue);
			}
			else
			{
				if (cell.AsSpan().IndexOf(colour) < 0)
				{
					return false;
				}
				for (int i = 0; i < 4096; i++)
				{
					if (cell[i] == colour)
					{
						bits[i >> 6] |= 1UL << (i & 63);
					}
				}
			}
			Trim(key, bits, clip);
			return true;
		});
	}

	/// <summary>The voxels whose middle a test on a point accepts (a frame drawn on the screen). It must hold a convex shape: a cell with all corners in is in.</summary>
	public static EditSelection Inside(EditVoxels m, Func<double, double, double, int> outside, EditBounds clip)
	{
		return Mark(m, (key, cell, bits) =>
		{
			EditVoxels.Unkey(key, out int cx, out int cy, out int cz);
			double bx = cx * 16.0, by = cy * 16.0, bz = cz * 16.0;
			int all = -1, any = 0;
			for (int i = 0; i < 8; i++)
			{
				int o = outside(bx + (i & 1) * 16.0, by + (i >> 1 & 1) * 16.0, bz + (i >> 2) * 16.0);
				all &= o;
				any |= o;
			}
			if (all != 0)
			{
				return false;
			}
			SourceVoxels.BitsOf(cell, bits);
			if (any != 0)
			{
				for (int w = 0; w < 64; w++)
				{
					ulong word = bits[w];
					while (word != 0)
					{
						int b = BitOperations.TrailingZeroCount(word);
						word &= word - 1;
						int li = w << 6 | b;
						if (outside(bx + (li >> 8) + 0.5, by + (li >> 4 & 15) + 0.5, bz + (li & 15) + 0.5) != 0)
						{
							bits[w] &= ~(1UL << b);
						}
					}
				}
			}
			Trim(key, bits, clip);
			return true;
		});
	}

	// ------------------------------------------------------------------ parts of the model

	/// <summary>A copy of the marked voxels; without a selection of all of them.</summary>
	public static EditPiece Extract(EditVoxels m, EditSelection s)
	{
		EditPiece p = new EditPiece();
		if (s == null)
		{
			foreach (long key in m.CellKeys())
			{
				EditVoxels.Unkey(key, out int cx, out int cy, out int cz);
				p.Cells[key] = m.Read(cx, cy, cz);
			}
			return p.Measure();
		}
		foreach (KeyValuePair<long, ulong[]> kv in s.Cells)
		{
			EditVoxels.Unkey(kv.Key, out int cx, out int cy, out int cz);
			byte[] cell = m.Read(cx, cy, cz);
			if (cell == EditVoxels.Empty)
			{
				continue;
			}
			if (kv.Value != EditSelection.All)
			{
				byte[] part = new byte[4096];
				for (int i = 0; i < 4096; i++)
				{
					if (EditSelection.Has(kv.Value, i))
					{
						part[i] = cell[i];
					}
				}
				cell = part;
			}
			p.Cells[kv.Key] = cell;
		}
		return p.Measure();
	}

	/// <summary>Removes the marked voxels.</summary>
	public static void Remove(EditVoxels m, EditSelection s)
	{
		Map(m, s, static _ => 0);
	}

	/// <summary>Gives the marked voxels (without a selection all of them) another colour; 0 removes them.</summary>
	public static void Map(EditVoxels m, EditSelection s, Func<byte, byte> to)
	{
		byte[] map = new byte[256];
		for (int i = 1; i < 256; i++)
		{
			map[i] = to((byte)i);
		}
		List<long> keys = s != null ? new List<long>(s.Cells.Keys) : m.CellKeys();
		byte[][] made = new byte[keys.Count][];
		ParallelGrid.ForRanges(keys.Count, 64, (from, end) =>
		{
			for (int i = from; i < end; i++)
			{
				if ((i & 255) == 0)
				{
					ModelMemoryWatch.Check();
				}
				EditVoxels.Unkey(keys[i], out int cx, out int cy, out int cz);
				byte[] cell = m.Read(cx, cy, cz);
				ulong[] bits = s?.Cells[keys[i]] ?? EditSelection.All;
				if (cell == EditVoxels.Empty)
				{
					continue;
				}
				if (bits == EditSelection.All && EditVoxels.IsUniform(cell))
				{
					byte c = map[cell[0]];
					made[i] = c == cell[0] ? null : c == 0 ? EditVoxels.Empty : SourceVoxels.Uniform(c);
					continue;
				}
				byte[] own = new byte[4096];
				bool any = false;
				for (int k = 0; k < 4096; k++)
				{
					byte c = cell[k];
					own[k] = c != 0 && EditSelection.Has(bits, k) ? map[c] : c;
					any |= own[k] != c;
				}
				made[i] = any ? own : null;
			}
		});
		for (int i = 0; i < made.Length; i++)
		{
			if (made[i] != null)
			{
				EditVoxels.Unkey(keys[i], out int cx, out int cy, out int cz);
				m.SetCell(cx, cy, cz, made[i]);
			}
		}
	}

	/// <summary>The marks of a piece's voxels.</summary>
	public static EditSelection Marks(EditPiece p)
	{
		Dictionary<long, ulong[]> cells = new Dictionary<long, ulong[]>(p.Cells.Count);
		foreach (KeyValuePair<long, byte[]> kv in p.Cells)
		{
			if (EditVoxels.IsUniform(kv.Value))
			{
				cells[kv.Key] = EditSelection.All;
				continue;
			}
			ulong[] bits = new ulong[64];
			if (SourceVoxels.BitsOf(kv.Value, bits) > 0)
			{
				cells[kv.Key] = bits;
			}
		}
		return EditSelection.Of(cells);
	}

	/// <summary>The piece moved, cut into the model's cells again. Equal cells stay shared, so a solid part of any size costs little.</summary>
	public static EditPiece Shift(EditPiece p, int dx, int dy, int dz)
	{
		EditPiece r = new EditPiece();
		if (((dx | dy | dz) & 15) == 0)
		{
			foreach (KeyValuePair<long, byte[]> kv in p.Cells)
			{
				EditVoxels.Unkey(kv.Key, out int cx, out int cy, out int cz);
				r.Cells[EditVoxels.Key(cx + (dx >> 4), cy + (dy >> 4), cz + (dz >> 4))] = kv.Value;
			}
			return Moved(p, r, dx, dy, dz);
		}
		int sx = dx >> 4, sy = dy >> 4, sz = dz >> 4, ox = dx & 15, oy = dy & 15, oz = dz & 15;
		HashSet<long> targets = new HashSet<long>();
		foreach (long key in p.Cells.Keys)
		{
			EditVoxels.Unkey(key, out int cx, out int cy, out int cz);
			for (int i = 0; i < 8; i++)
			{
				if (((i & 1) == 0 || ox != 0) && ((i & 2) == 0 || oy != 0) && ((i & 4) == 0 || oz != 0))
				{
					targets.Add(EditVoxels.Key(cx + sx + (i & 1), cy + sy + (i >> 1 & 1), cz + sz + (i >> 2)));
				}
			}
		}
		long[] keys = new long[targets.Count];
		targets.CopyTo(keys);
		byte[][] made = new byte[keys.Length][];
		ParallelGrid.ForRanges(keys.Length, 32, (from, to) =>
		{
			byte[][] src = new byte[8][];
			for (int k = from; k < to; k++)
			{
				if ((k & 255) == 0)
				{
					ModelMemoryWatch.Check();
				}
				EditVoxels.Unkey(keys[k], out int cx, out int cy, out int cz);
				byte[] first = null;
				bool same = true;
				for (int i = 0; i < 8; i++)
				{
					// i: 1 = the source cell itself, 0 = the one before it, on each axis.
					src[i] = p.Cells.GetValueOrDefault(EditVoxels.Key(cx - sx - (i & 1), cy - sy - (i >> 1 & 1), cz - sz - (i >> 2)));
					bool used = ((i & 1) == 0 || ox != 0) && ((i & 2) == 0 || oy != 0) && ((i & 4) == 0 || oz != 0);
					if (!used)
					{
						continue;
					}
					if (i == 0)
					{
						first = src[0];
					}
					same &= src[i] == first;
				}
				if (same && (first == null || EditVoxels.IsUniform(first)))
				{
					made[k] = first;
					continue;
				}
				byte[] cell = new byte[4096];
				bool any = false;
				for (int x = 0; x < 16; x++)
				{
					int ix = x < ox ? 1 : 0, fx = (x - ox) & 15;
					for (int y = 0; y < 16; y++)
					{
						int iy = y < oy ? 2 : 0, fy = (y - oy) & 15;
						int row = x << 8 | y << 4, old = fx << 8 | fy << 4;
						byte[] a = src[ix | iy], b = oz > 0 ? src[ix | iy | 4] : null;
						if (a != null)
						{
							a.AsSpan(old, 16 - oz).CopyTo(cell.AsSpan(row + oz));
							any = true;
						}
						if (b != null)
						{
							b.AsSpan(old + 16 - oz, oz).CopyTo(cell.AsSpan(row));
							any = true;
						}
					}
				}
				made[k] = any ? cell : null;
			}
		});
		for (int k = 0; k < keys.Length; k++)
		{
			if (made[k] != null)
			{
				r.Cells[keys[k]] = made[k];
			}
		}
		return Moved(p, r, dx, dy, dz);
	}

	private static EditPiece Moved(EditPiece from, EditPiece to, int dx, int dy, int dz)
	{
		to.Count = from.Count;
		(to.MinX, to.MinY, to.MinZ) = (from.MinX + dx, from.MinY + dy, from.MinZ + dz);
		(to.MaxX, to.MaxY, to.MaxZ) = (from.MaxX + dx, from.MaxY + dy, from.MaxZ + dz);
		return to;
	}

	/// <summary>
	/// The piece with its axes swapped and turned over: new axis i is old axis <paramref name="axis"/>[i], reversed
	/// where <paramref name="flip"/>[i]. A reversed coordinate c becomes -1 - c, which keeps cells whole.
	/// </summary>
	public static EditPiece Turn(EditPiece p, int[] axis, bool[] flip)
	{
		int[] weight = { 256, 16, 1 };
		// Where the voxel with new local coordinates (x, y, z) comes from.
		int[][] part = new int[3][];
		for (int i = 0; i < 3; i++)
		{
			part[i] = new int[16];
			for (int k = 0; k < 16; k++)
			{
				part[i][k] = (flip[i] ? 15 - k : k) * weight[axis[i]];
			}
		}
		long[] keys = new long[p.Cells.Count];
		p.Cells.Keys.CopyTo(keys, 0);
		byte[][] made = new byte[keys.Length][];
		ParallelGrid.ForRanges(keys.Length, 32, (from, to) =>
		{
			for (int k = from; k < to; k++)
			{
				byte[] src = p.Cells[keys[k]];
				if (EditVoxels.IsUniform(src))
				{
					made[k] = src;
					continue;
				}
				byte[] cell = new byte[4096];
				for (int x = 0, li = 0; x < 16; x++)
				{
					for (int y = 0; y < 16; y++)
					{
						int xy = part[0][x] + part[1][y];
						for (int z = 0; z < 16; z++)
						{
							cell[li++] = src[xy + part[2][z]];
						}
					}
				}
				made[k] = cell;
			}
		});
		EditPiece r = new EditPiece();
		int[] c = new int[3];
		for (int k = 0; k < keys.Length; k++)
		{
			EditVoxels.Unkey(keys[k], out c[0], out c[1], out c[2]);
			int X(int i) => flip[i] ? -1 - c[axis[i]] : c[axis[i]];
			r.Cells[EditVoxels.Key(X(0), X(1), X(2))] = made[k];
		}
		return r.Measure();
	}

	/// <summary>A quarter turn about an axis, counter-clockwise seen from its positive end.</summary>
	public static EditPiece Quarter(EditPiece p, int about)
	{
		return about switch
		{
			0 => Turn(p, new[] { 0, 2, 1 }, new[] { false, true, false }),
			1 => Turn(p, new[] { 2, 1, 0 }, new[] { false, false, true }),
			_ => Turn(p, new[] { 1, 0, 2 }, new[] { true, false, false })
		};
	}

	public static EditPiece Flip(EditPiece p, int axis)
	{
		return Turn(p, new[] { 0, 1, 2 }, new[] { axis == 0, axis == 1, axis == 2 });
	}

	/// <summary>Every voxel becomes 2³.</summary>
	public static EditPiece Double(EditPiece p)
	{
		EditPiece r = new EditPiece();
		foreach (KeyValuePair<long, byte[]> kv in p.Cells)
		{
			ModelMemoryWatch.Check();
			EditVoxels.Unkey(kv.Key, out int cx, out int cy, out int cz);
			for (int i = 0; i < 8; i++)
			{
				int hx = i & 1, hy = i >> 1 & 1, hz = i >> 2;
				byte[] cell;
				if (EditVoxels.IsUniform(kv.Value))
				{
					cell = kv.Value;
				}
				else
				{
					cell = new byte[4096];
					bool any = false;
					for (int li = 0; li < 4096; li++)
					{
						byte c = kv.Value[(hx * 8 + (li >> 9)) << 8 | (hy * 8 + (li >> 5 & 7)) << 4 | (hz * 8 + (li >> 1 & 7))];
						cell[li] = c;
						any |= c != 0;
					}
					if (!any)
					{
						continue;
					}
				}
				r.Cells[EditVoxels.Key(cx * 2 + hx, cy * 2 + hy, cz * 2 + hz)] = cell;
			}
		}
		return r.Measure();
	}

	/// <summary>Every 2³ voxels become one: solid when at least half of them are, in the colour most of them have.</summary>
	public static EditPiece Half(EditPiece p)
	{
		EditPiece r = new EditPiece();
		Span<byte> eight = stackalloc byte[8];
		foreach (KeyValuePair<long, byte[]> kv in p.Cells)
		{
			ModelMemoryWatch.Check();
			EditVoxels.Unkey(kv.Key, out int cx, out int cy, out int cz);
			long key = EditVoxels.Key(cx >> 1, cy >> 1, cz >> 1);
			if (!r.Cells.TryGetValue(key, out byte[] cell))
			{
				r.Cells[key] = cell = new byte[4096];
			}
			int ox = (cx & 1) * 8, oy = (cy & 1) * 8, oz = (cz & 1) * 8;
			for (int i = 0; i < 512; i++)
			{
				int x = i >> 6, y = i >> 3 & 7, z = i & 7, n = 0;
				for (int k = 0; k < 8; k++)
				{
					byte c = kv.Value[(x * 2 + (k & 1)) << 8 | (y * 2 + (k >> 1 & 1)) << 4 | (z * 2 + (k >> 2))];
					if (c != 0)
					{
						eight[n++] = c;
					}
				}
				if (n < 4)
				{
					continue;
				}
				byte best = 0;
				int most = 0;
				for (int k = 0; k < n; k++)
				{
					int same = 0;
					for (int j = 0; j < n; j++)
					{
						same += eight[j] == eight[k] ? 1 : 0;
					}
					if (same > most)
					{
						most = same;
						best = eight[k];
					}
				}
				cell[(ox + x) << 8 | (oy + y) << 4 | (oz + z)] = best;
			}
		}
		return r.Measure();
	}

	// ------------------------------------------------------------------ the whole model or the marked part

	/// <summary>
	/// Replaces the marked part by what <paramref name="change"/> makes of it, its middle kept where it was
	/// (<paramref name="onFloor"/>: its lower side instead). The whole model only moves by whole blocks, so a
	/// model bound to the block grid stays on it.
	/// </summary>
	public static void Transform(EditVoxels m, Func<EditPiece, EditPiece> change, bool onFloor = false)
	{
		EditSelection s = m.Selection;
		EditPiece old = Extract(m, s);
		if (old.IsEmpty)
		{
			return;
		}
		EditPiece now = change(old);
		int Middle(int a0, int a1, int b0, int b1) => (int)Math.Floor((a0 + (long)a1 - b0 - b1) / 2.0);
		int dx = Middle(old.MinX, old.MaxX, now.MinX, now.MaxX);
		int dy = onFloor ? old.MinY - now.MinY : Middle(old.MinY, old.MaxY, now.MinY, now.MaxY);
		int dz = Middle(old.MinZ, old.MaxZ, now.MinZ, now.MaxZ);
		if (s == null)
		{
			static int Whole(int d) => (int)Math.Round(d / 16.0) * 16;
			now = Shift(now, Whole(dx), Whole(dy), Whole(dz));
			CheckFits(now);
			m.ReplaceAll(ToSource(now));
			return;
		}
		now = Shift(now, dx, dy, dz);
		CheckFits(now);
		Remove(m, s);
		m.Place(now, EditVoxels.Mode.Replace);
		m.Select(Marks(now));
	}

	/// <summary>Moves the marked part (<paramref name="piece"/>: its voxels); what it lands on is replaced.</summary>
	public static void Move(EditVoxels m, EditSelection s, EditPiece piece, int dx, int dy, int dz)
	{
		EditPiece now = Shift(piece, dx, dy, dz);
		CheckFits(now);
		Remove(m, s);
		m.Place(now, EditVoxels.Mode.Replace);
		m.Select(Marks(now));
	}

	/// <summary>A copy of the marked part (or the model) right beside it; the copy is then the marked part.</summary>
	public static void Repeat(EditVoxels m, int axis, bool mirrored)
	{
		EditPiece p = Extract(m, m.Selection);
		if (p.IsEmpty)
		{
			return;
		}
		EditPiece q = mirrored ? Flip(p, axis) : p;
		int dx = p.MinX - q.MinX, dy = p.MinY - q.MinY, dz = p.MinZ - q.MinZ;
		dx += axis == 0 ? p.SizeX : 0;
		dy += axis == 1 ? p.SizeY : 0;
		dz += axis == 2 ? p.SizeZ : 0;
		q = Shift(q, dx, dy, dz);
		CheckFits(q);
		m.Place(q, EditVoxels.Mode.Replace);
		m.Select(Marks(q));
	}

	public static void CheckFits(EditPiece p)
	{
		if (!p.IsEmpty && (p.MinX < -EditVoxels.Limit || p.MinY < -EditVoxels.Limit || p.MinZ < -EditVoxels.Limit
			|| p.MaxX > EditVoxels.Limit || p.MaxY > EditVoxels.Limit || p.MaxZ > EditVoxels.Limit))
		{
			throw new InvalidOperationException(Lang.L("That would be too large.", "Так модель станет слишком большой."));
		}
	}

	private static SourceVoxels ToSource(EditPiece p)
	{
		List<(int, int, int, byte[])> cells = new List<(int, int, int, byte[])>(p.Cells.Count);
		foreach (KeyValuePair<long, byte[]> kv in p.Cells)
		{
			EditVoxels.Unkey(kv.Key, out int cx, out int cy, out int cz);
			cells.Add((cx, cy, cz, kv.Value));
		}
		return SourceVoxels.FromCells(cells);
	}

	public enum Reshape
	{
		/// <summary>Voxels nobody sees go: those with a neighbour on every side.</summary>
		Hull,

		/// <summary>One more layer all around, in the colour of the voxel it grows on.</summary>
		Grow,

		/// <summary>The outer layer goes.</summary>
		Shrink
	}

	/// <summary>Works out every cell from itself and its neighbours; with a selection only its voxels change (or grow).</summary>
	public static void Change(EditVoxels m, Reshape how)
	{
		EditSelection s = m.Selection;
		HashSet<long> targets = new HashSet<long>(s != null ? s.Cells.Keys : m.CellKeys());
		if (how == Reshape.Grow)
		{
			foreach (long key in new List<long>(targets))
			{
				EditVoxels.Unkey(key, out int cx, out int cy, out int cz);
				for (int d = 0; d < 6; d++)
				{
					targets.Add(EditVoxels.Key(cx + DX[d], cy + DY[d], cz + DZ[d]));
				}
			}
		}
		long[] keys = new long[targets.Count];
		targets.CopyTo(keys);
		byte[][] made = new byte[keys.Length][];
		ParallelGrid.ForRanges(keys.Length, 32, (from, to) =>
		{
			byte[][] side = new byte[6][];
			ulong[][] marks = new ulong[6][];
			for (int k = from; k < to; k++)
			{
				if ((k & 255) == 0)
				{
					ModelMemoryWatch.Check();
				}
				EditVoxels.Unkey(keys[k], out int cx, out int cy, out int cz);
				byte[] cell = m.Read(cx, cy, cz);
				bool full = EditVoxels.IsUniform(cell);
				if (full ? how == Reshape.Grow : cell == EditVoxels.Empty && how != Reshape.Grow)
				{
					continue;
				}
				bool closed = full;
				for (int d = 0; d < 6; d++)
				{
					side[d] = m.Read(cx + DX[d], cy + DY[d], cz + DZ[d]);
					closed &= EditVoxels.IsUniform(side[d]);
					marks[d] = s == null ? EditSelection.All : s.Cells.GetValueOrDefault(EditVoxels.Key(cx + DX[d], cy + DY[d], cz + DZ[d]));
				}
				ulong[] own = s == null ? EditSelection.All : s.Cells.GetValueOrDefault(keys[k]);
				if (closed)
				{
					// Deep inside: nothing to take off, everything to hollow out.
					if (how == Reshape.Hull && own == EditSelection.All)
					{
						made[k] = EditVoxels.Empty;
						continue;
					}
					if (how == Reshape.Shrink)
					{
						continue;
					}
				}
				byte[] r = null;
				for (int li = 0; li < 4096; li++)
				{
					byte c = cell[li];
					if (how == Reshape.Grow ? c != 0 : c == 0 || own == null || !EditSelection.Has(own, li))
					{
						continue;
					}
					int x = li >> 8, y = li >> 4 & 15, z = li & 15, solid = 0;
					byte near = 0;
					for (int d = 0; d < 6; d++)
					{
						int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
						bool here = ((nx | ny | nz) & ~15) == 0;
						int ni = (nx & 15) << 8 | (ny & 15) << 4 | (nz & 15);
						byte n = (here ? cell : side[d])[ni];
						if (n != 0)
						{
							solid++;
							ulong[] mark = here ? own : marks[d];
							if (near == 0 && mark != null && EditSelection.Has(mark, ni))
							{
								near = n;
							}
						}
					}
					byte v = how switch
					{
						Reshape.Hull => solid == 6 ? (byte)0 : c,
						Reshape.Shrink => solid < 6 ? (byte)0 : c,
						_ => near
					};
					if (v != c)
					{
						r ??= (byte[])cell.Clone();
						r[li] = v;
					}
				}
				made[k] = r;
			}
		});
		for (int k = 0; k < keys.Length; k++)
		{
			if (made[k] != null)
			{
				EditVoxels.Unkey(keys[k], out int cx, out int cy, out int cz);
				m.SetCell(cx, cy, cz, made[k]);
			}
		}
	}

	/// <summary>Fills every space that air from outside cannot reach. Returns how many voxels that took.</summary>
	public static long FillInside(EditVoxels m, byte colour)
	{
		SourceVoxels src = m.ToSource();
		if (src.Count == 0)
		{
			return 0;
		}
		SourceVoxels.Cell[] cells = src.SingleCells();
		EditBounds b = EditBounds.None;
		foreach (SourceVoxels.Cell c in cells)
		{
			b.Add(c.X, c.Y, c.Z, c.X, c.Y, c.Z);
		}
		SourceVoxels.Cell[] near = new SourceVoxels.Cell[cells.Length];
		for (int i = 0; i < cells.Length; i++)
		{
			near[i] = Moved(cells[i], -b.MinX, -b.MinY, -b.MinZ);
		}
		SourceVoxels.Cell[] full = CellFlood.Fill(near, b.SizeX, b.SizeY, b.SizeZ, colour, out long filled);
		if (filled == 0)
		{
			return 0;
		}
		long count = 0;
		for (int i = 0; i < full.Length; i++)
		{
			full[i] = Moved(full[i], b.MinX, b.MinY, b.MinZ);
			count += (long)full[i].Count * full[i].Run;
		}
		m.ReplaceAll(new SourceVoxels { Cells = full, Count = count });
		return filled;
	}

	private static SourceVoxels.Cell Moved(SourceVoxels.Cell c, int dx, int dy, int dz)
	{
		return new SourceVoxels.Cell { X = c.X + dx, Y = c.Y + dy, Z = c.Z + dz, Count = c.Count, Run = c.Run, Bits = c.Bits, Col = c.Col, Idx = c.Idx };
	}
}
