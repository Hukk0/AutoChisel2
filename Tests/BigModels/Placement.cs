using System;
using System.Collections.Generic;
using System.Linq;
using AutomaticChiselling;
using Vintagestory.API.MathTools;

namespace BigModels;

/// <summary>
/// place: the blocks of very large models are kept another way (RunBlockMap) than those of all others. A model
/// with every kind of cell is put through both, for every turn, mirror, shift and switched-off material, and
/// everything that reads the blocks has to come out the same.
/// </summary>
internal static class Placement
{
	private static GeneratedShape Model()
	{
		GeneratedShape s = new GeneratedShape();
		Random r = new Random(5);
		s.FillBox(3, 5, 7, 90, 70, 110, 1);      // long solid runs, off the grid
		s.FillBox(32, 16, 48, 64, 48, 96, 2);    // whole cells of another colour inside
		s.FillBox(20, 70, 20, 40, 90, 100, 3);   // a block on top, one colour, partial
		s.FillBox(45, 10, 0, 50, 60, 130, 0);    // a slot right through
		for (int i = 0; i < 4000; i++) s.Set(r.Next(0, 100), r.Next(0, 100), r.Next(0, 130), (byte)r.Next(1, 6));
		for (int i = 0; i < 60; i++) s.Set(r.Next(120, 200), r.Next(0, 100), r.Next(0, 130), (byte)r.Next(1, 6));
		return s;
	}

	public static int Run()
	{
		int bad = 0, n = 0;
		GeneratedShape shape = Model();
		foreach ((int x, int y, int z) turn in from x in new[] { 0, 90, 180, 270 } from y in new[] { 0, 90, 180, 270 } from z in new[] { 0, 90, 180, 270 } select (x, y, z))
		foreach (int mirror in new[] { 0, 1, 3 })
		foreach (bool vert in new[] { false, true })
		{
			n++;
			string a = One(shape, long.MaxValue, turn, mirror, vert, n), b = One(shape, 1, turn, mirror, vert, n);
			if (a != b)
			{
				if (bad++ < 5) Console.WriteLine($"DIFFERENT {turn} mirror {mirror} {vert} #{n}\n  {a}\n  {b}");
			}
		}
		Console.WriteLine($"placements: {n}, different: {bad}");
		bad += Coarse(shape);
		bad += Fills();
		return (bad == 0) ? 0 : 1;
	}

	/// <summary>The interior fill against a plain flood, voxel by voxel, on random mazes of walls and holes.</summary>
	private static int Fills()
	{
		int bad = 0;
		long some = 0;
		for (int seed = 0; seed < 400; seed++)
		{
			Random r = new Random(seed);
			int nx = r.Next(1, 6), ny = r.Next(1, 6), nz = r.Next(1, 8), sx = nx * 16, sy = ny * 16, sz = nz * 16;
			bool[,,] solid = new bool[sx, sy, sz];
			for (int b = r.Next(1, 12); b > 0; b--)
			{
				int x0 = r.Next(sx), y0 = r.Next(sy), z0 = r.Next(sz), x1 = r.Next(x0, sx), y1 = r.Next(y0, sy), z1 = r.Next(z0, sz);
				for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
					if (x == x0 || x == x1 || y == y0 || y == y1 || z == z0 || z == z1) solid[x, y, z] = true;
			}
			for (int h = r.Next(0, 6); h > 0; h--) solid[r.Next(sx), r.Next(sy), r.Next(sz)] = false;
			if (seed % 3 == 0) for (int h = sx * sy * sz / 40; h > 0; h--) solid[r.Next(sx), r.Next(sy), r.Next(sz)] = true;
			bool[,,] air = new bool[sx + 2, sy + 2, sz + 2];
			Stack<(int, int, int)> st = new Stack<(int, int, int)>();
			void Go(int x, int y, int z)
			{
				if (x < 0 || y < 0 || z < 0 || x > sx + 1 || y > sy + 1 || z > sz + 1 || air[x, y, z]) return;
				if (x > 0 && y > 0 && z > 0 && x <= sx && y <= sy && z <= sz && solid[x - 1, y - 1, z - 1]) return;
				air[x, y, z] = true;
				st.Push((x, y, z));
			}
			Go(0, 0, 0);
			while (st.Count > 0)
			{
				(int x, int y, int z) = st.Pop();
				Go(x - 1, y, z); Go(x + 1, y, z); Go(x, y - 1, z); Go(x, y + 1, z); Go(x, y, z - 1); Go(x, y, z + 1);
			}
			byte[][] cells = new byte[nx * ny * nz][];
			byte wall = (byte)((seed % 5 == 0) ? 9 : 3);
			for (int x = 0; x < sx; x++) for (int y = 0; y < sy; y++) for (int z = 0; z < sz; z++)
				if (solid[x, y, z]) (cells[((x >> 4) * ny + (y >> 4)) * nz + (z >> 4)] ??= new byte[4096])[((x & 15) * 16 + (y & 15)) * 16 + (z & 15)] = wall;
			List<SourceVoxels.Cell> list = new List<SourceVoxels.Cell>();
			for (int i = 0; i < cells.Length; i++) if (cells[i] != null) list.Add(SourceVoxels.FromBytes(i / (ny * nz), i / nz % ny, i % nz, cells[i]));
			SourceVoxels.Cell[] made = CellFlood.Fill(list.ToArray(), nx, ny, nz, 9, out long b2);
			long a2 = CellFlood.Fill(cells, nx, ny, nz, 9);
			byte[][] other = new byte[cells.Length][];
			foreach (SourceVoxels.Cell c in new SourceVoxels { Cells = made }.SingleCells())
				SourceVoxels.CopyTo(c, other[(c.X * ny + c.Y) * nz + c.Z] = new byte[4096]);
			long want = 0;
			bool same = true;
			for (int x = 0; x < sx; x++) for (int y = 0; y < sy; y++) for (int z = 0; z < sz; z++)
			{
				bool inside = !solid[x, y, z] && !air[x + 1, y + 1, z + 1];
				if (inside) want++;
				int v = solid[x, y, z] ? wall : inside ? 9 : 0, ci = ((x >> 4) * ny + (y >> 4)) * nz + (z >> 4), li = ((x & 15) * 16 + (y & 15)) * 16 + (z & 15);
				same &= (cells[ci]?[li] ?? 0) == v && (other[ci]?[li] ?? 0) == v;
			}
			some += want;
			if (!same || a2 != want || b2 != want)
			{
				bad++;
				Console.WriteLine($"DIFFERENT fill {seed}: {want} {a2} {b2}");
			}
		}
		Console.WriteLine($"fills different: {bad} of 400 ({some:N0} voxels inside)");
		return bad;
	}

	/// <summary>A surface made straight at a coarser level must be the one made from the full surface.</summary>
	private static int Coarse(GeneratedShape shape)
	{
		long limit = ModelPreview.MaxFullSurface;
		int bad = 0;
		foreach (long runs in new[] { long.MaxValue, 1L })
		{
			VoxelsStorage.RunBlocksFrom = runs;
			ModelPreview.MaxFullSurface = limit;
			ModelPreview.SurfaceModel full = ModelPreview.GetSurface(VoxelArrayConverter.FromShape(shape, "t"));
			foreach (int part in new[] { 3, 10, 50, 100000 })
			{
				ModelPreview.MaxFullSurface = full.Count / part;
				ModelPreview.SurfaceModel coarse = ModelPreview.GetSurface(VoxelArrayConverter.FromShape(shape, "t"));
				int own = System.Numerics.BitOperations.TrailingZeroCount(coarse.CellSize);
				for (int level = 0; level < 5; level++)
				{
					string a = Program.Level(ModelPreview.GetLod(full, Math.Max(level, own))), b = Program.Level(ModelPreview.GetLod(coarse, level));
					if (a != b || own == 0)
					{
						bad++;
						Console.WriteLine($"DIFFERENT level {level} (from {own})\n  {a}\n  {b}");
					}
				}
			}
		}
		ModelPreview.MaxFullSurface = limit;
		Console.WriteLine("coarse surfaces different: " + bad);
		return bad;
	}

	private static string One(GeneratedShape shape, long runsFrom, (int x, int y, int z) turn, int mirror, bool vert, int n)
	{
		VoxelsStorage.RunBlocksFrom = runsFrom;
		VoxelsStorage st = VoxelArrayConverter.FromShape(shape, "t");
		st.SetRotations(turn.x, turn.y, turn.z);
		st.SetMirrorHAxis(mirror);
		st.SetMirrorVert(vert);
		st.SetCenterInBlockEnvelope(n % 2 == 0);
		st.SetFrontCardinal(1 + n % 4);
		st.SetBlockVoxelsOffsetAndAllign(new Vec3i(n % 7 - 3, n % 5, -n % 3), new Vec3i(n % 16, n * 3 % 16, n * 7 % 16), (ModelAllign)(n % Enum.GetValues<ModelAllign>().Length));
		if (n % 3 == 0) st.SetExcludedIndices(new byte[] { 2, 5 });
		IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks = st.GetVoxelBlocksReadOnly();
		List<string> r = new List<string>();
		r.Add((blocks is RunBlockMap) == (runsFrom == 1) ? "ok" : "wrong kind");
		r.Add(Program.Blocks(blocks));
		ModelPreview.SurfaceModel s = ModelPreview.GetSurface(st);
		r.Add(Program.Surface(s));
		r.Add(ChiselConveyor.CountChiselOperations(st).ToString());
		r.Add(st.GetTotalVoxelCount() + " " + st.GetBlockCount() + " " + st.GetModelDimensions() + " " + st.OriginalBlockCount + " " + st.GetBoundingBoxBlockCount());
		r.Add(string.Join(",", st.GetPaletteUsage().Sets.Select(k => k.Key.GetHashCode() * 0L + k.Value + ":" + string.Join(".", Enumerable.Range(0, 8).Where(i => k.Key.Contains((byte)i)))).OrderBy(k => k, StringComparer.Ordinal)));
		// Look-ups, inside and around the model.
		ulong at = 17, ex = 17;
		for (int x = s.MinX / 16 - 2; x <= s.MaxX / 16 + 2; x++)
		for (int y = s.MinY / 16 - 2; y <= s.MaxY / 16 + 2; y++)
		for (int z = s.MinZ / 16 - 2; z <= s.MaxZ / 16 + 2; z++)
		{
			BlockPos p = new BlockPos(x, y, z, 0);
			at = Program.Mix(at ^ (blocks.TryGetValue(p, out VoxelBlockData d) ? (ulong)d.VoxelCount : 9999) ^ (blocks.ContainsKey(p) ? 1UL << 40 : 0));
			ex = Program.Mix(ex ^ (st.HasExcludedVoxelsAt(p) ? 1UL : 0));
		}
		r.Add(at.ToString("x") + " " + ex.ToString("x"));
		// Cut faces, and the hologram.
		int[] lo = { 10, 12, 14 }, hi = { s.MaxX - s.MinX - 20, s.MaxY - s.MinY - 22, s.MaxZ - s.MinZ - 24 };
		for (int plane = 0; plane < 6; plane++)
		{
			ushort[] cut = PreviewCut.Build(blocks, plane, PreviewCut.KeyFor(s, plane, lo, hi, n % 3), s.MinX - 16, s.MinY - 16, s.MinZ - 16);
			ulong sum = 0;
			for (int i = 0; cut != null && i + 3 < cut.Length; i += 4) sum += Program.Mix(cut[i] | (ulong)cut[i + 1] << 16 | (ulong)cut[i + 2] << 32 | (ulong)cut[i + 3] << 48);
			r.Add((cut?.Length ?? -1) + "/" + sum.ToString("x"));
		}
		HologramMesh h = HologramMesh.Build(st, new WorkProgress(), 50_000_000, () => false);
		ulong q = 0;
		foreach (ulong v in h.Quads) q += Program.Mix(v);
		r.Add(h.OriginX + "," + h.OriginY + "," + h.OriginZ + " " + h.CellSize + " " + h.Quads.Length + " " + q.ToString("x"));
		return string.Join(" | ", r);
	}
}
