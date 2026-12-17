using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AutomaticChiselling;
using Parallel = System.Threading.Tasks.Parallel;
using Vintagestory.API.MathTools;

namespace AutoChiselTests;

/// <summary>
/// "Before and after": the same model through the old path (.vox) and the new one (compact file) must give
/// the same source voxels and, for every way of placing it, the same block data bit for bit.
/// </summary>
internal static class Integrity
{
	/// <summary>Ways of placing a model that together exercise every branch of the placement plan.</summary>
	private static readonly string[] PlacementNames =
	{
		"as loaded, centre",
		"turned 90° around Y, south-east corner",
		"turned X90 Y180 Z270, mirrored both ways, shifted, north-west corner",
		"centred in its blocks, auto-facing east",
		"first colours switched off, mirrored along Z"
	};

	internal static void Place(VoxelsStorage s, int variant)
	{
		s.SetRotations(0, 0, 0);
		s.SetMirrorHAxis(0);
		s.SetMirrorVert(false);
		s.SetAutoFacing(0);
		s.SetFrontCardinal(3);
		s.SetCenterInBlockEnvelope(false);
		s.SetExcludedIndices(null);
		Vec3i blocks = new Vec3i(0, 0, 0);
		Vec3i voxels = new Vec3i(0, 0, 0);
		ModelAllign align = ModelAllign.Center;
		switch (variant)
		{
		case 1:
			s.SetRotations(0, 90, 0);
			align = ModelAllign.Southeast;
			break;
		case 2:
			s.SetRotations(90, 180, 270);
			s.SetMirrorHAxis(1);
			s.SetMirrorVert(true);
			blocks = new Vec3i(1, -2, 4);
			voxels = new Vec3i(3, 5, 7);
			align = ModelAllign.Northwest;
			break;
		case 3:
			s.SetCenterInBlockEnvelope(true);
			s.SetAutoFacing(2);
			align = ModelAllign.Northeast;
			break;
		case 4:
		{
			List<byte> used = s.UsedPaletteIndices;
			List<byte> off = new List<byte>();
			for (int i = 0; i < used.Count && off.Count < Math.Max(1, used.Count / 3); i += 2)
			{
				off.Add(used[i]);
			}
			// Never switch everything off: an empty model compares equal to anything empty.
			if (off.Count < used.Count)
			{
				s.SetExcludedIndices(off);
			}
			s.SetMirrorHAxis(3);
			align = ModelAllign.Southwest;
			break;
		}
		}
		s.SetBlockVoxelsOffsetAndAllign(blocks, voxels, align);
		s.EnsureModel();
	}

	/// <summary>Null when the two models are the same; otherwise what differs first.</summary>
	internal static string CompareSources(VoxelsStorage a, VoxelsStorage b)
	{
		if (a == null || b == null)
		{
			return "a model failed to load";
		}
		if (a.Source.Count != b.Source.Count)
		{
			return $"voxel count {a.Source.Count} vs {b.Source.Count}";
		}
		if (a.IsBlockAligned != b.IsBlockAligned)
		{
			return "block-grid flag differs";
		}
		for (int i = 0; i < 256; i++)
		{
			if (!a.Palette[i].AsSpan().SequenceEqual(b.Palette[i]))
			{
				return $"palette entry {i} differs";
			}
		}
		if (!a.UsedPaletteIndices.SequenceEqual(b.UsedPaletteIndices))
		{
			return "used palette indices differ";
		}
		Vec3i da = a.GetModelDimensions(), db = b.GetModelDimensions();
		if (da.X != db.X || da.Y != db.Y || da.Z != db.Z)
		{
			return $"size {da.X}x{da.Y}x{da.Z} vs {db.X}x{db.Y}x{db.Z}";
		}
		// Every voxel with its colour, relative to the model's own corner: independent of the cell grid.
		a.Source.GetBounds(out int ax, out int ay, out int az, out _, out _, out _);
		b.Source.GetBounds(out int bx, out int by, out int bz, out _, out _, out _);
		if (a.Source.VoxelHash(ax, ay, az) != b.Source.VoxelHash(bx, by, bz))
		{
			return "voxel positions or colours differ";
		}
		return null;
	}

	/// <summary>Compares the block data of two models as they are placed now.</summary>
	internal static string CompareBlocks(VoxelsStorage a, VoxelsStorage b, out bool sameOrder)
	{
		sameOrder = true;
		IReadOnlyDictionary<BlockPos, VoxelBlockData> x = a.GetVoxelBlocksReadOnly();
		IReadOnlyDictionary<BlockPos, VoxelBlockData> y = b.GetVoxelBlocksReadOnly();
		if (x.Count != y.Count)
		{
			return $"block count {x.Count} vs {y.Count}";
		}
		if (a.OriginalBlockCount != b.OriginalBlockCount)
		{
			return "model block count differs";
		}
		KeyValuePair<BlockPos, VoxelBlockData>[] list = x.ToArray();
		string[] problems = new string[1];
		Parallel.For(0, list.Length, delegate (int i, ParallelLoopState state)
		{
			BlockPos pos = list[i].Key;
			VoxelBlockData da = list[i].Value;
			if (!y.TryGetValue(pos, out VoxelBlockData db))
			{
				problems[0] = $"block {pos} is missing";
				state.Stop();
				return;
			}
			if (ReferenceEquals(da, db))
			{
				return;
			}
#if OLD_BLOCKS
			// For building these tests against a mod build from before the compact blocks (-p:ModDll=...
			// -p:DefineConstants=OLD_BLOCKS), to measure that build with the same steps.
			bool same = da.VoxelCount == db.VoxelCount
				&& MemoryMarshal.CreateSpan(ref da.Voxels[0, 0, 0], 4096).SequenceEqual(MemoryMarshal.CreateSpan(ref db.Voxels[0, 0, 0], 4096))
				&& MemoryMarshal.CreateSpan(ref da.MaterialIndex[0, 0, 0], 4096).SequenceEqual(MemoryMarshal.CreateSpan(ref db.MaterialIndex[0, 0, 0], 4096))
				&& a.HasExcludedVoxelsAt(pos) == b.HasExcludedVoxelsAt(pos);
#else
			bool same = da.SameAs(db) && a.HasExcludedVoxelsAt(pos) == b.HasExcludedVoxelsAt(pos);
#endif
			if (!same)
			{
				problems[0] = $"block {pos} differs";
				state.Stop();
			}
		});
		if (problems[0] != null)
		{
			return problems[0];
		}
		// The order the blocks are listed in: code that walks them without sorting sees it.
		using IEnumerator<BlockPos> ka = x.Keys.GetEnumerator();
		using IEnumerator<BlockPos> kb = y.Keys.GetEnumerator();
		while (ka.MoveNext() && kb.MoveNext())
		{
			if (!ka.Current.Equals(kb.Current))
			{
				sameOrder = false;
				break;
			}
		}
		return null;
	}

	/// <summary>Sources, then block data for every placement. Writes one line per check; false on any difference.</summary>
	internal static bool CompareAll(string title, VoxelsStorage a, VoxelsStorage b, TextWriter log, bool allPlacements = true)
	{
		string diff = CompareSources(a, b);
		if (diff != null)
		{
			log.WriteLine($"  FAIL  {title}: {diff}");
			return false;
		}
		int n = allPlacements ? PlacementNames.Length : 1;
		bool order = true;
		for (int v = 0; v < n; v++)
		{
			// "Before" also builds its blocks the old way, voxel by voxel; "after" the new way, cubes for
			// full one-colour cells. So this compares the whole old pipeline with the whole new one.
			VoxelsStorage.CubeFastPath = false;
			Place(a, v);
			VoxelsStorage.CubeFastPath = true;
			Place(b, v);
			diff = CompareBlocks(a, b, out bool sameOrder);
			order &= sameOrder;
			if (diff != null)
			{
				log.WriteLine($"  FAIL  {title}, {PlacementNames[v]}: {diff}");
				return false;
			}
		}
		if (!order)
		{
			log.WriteLine($"  FAIL  {title}: same blocks, but listed in another order");
			return false;
		}
		log.WriteLine($"  ok    {title}: {a.Source.Count:N0} voxels, {n} placement(s), {a.GetBlockCount():N0} blocks in the last one, same order");
		return true;
	}

	// ---------------------------------------------------------------- shapes

	/// <summary>A shape with the cells of a source (palette index 0 can't be painted in a shape and is left out).</summary>
	internal static GeneratedShape ShapeOf(SourceVoxels src, byte[][] palette)
	{
		SourceVoxels.Cell[] cells = System.Linq.Enumerable.ToArray(src.SingleCells());
		byte[][] data = new byte[cells.Length][];
		Parallel.For(0, cells.Length, delegate (int i)
		{
			SourceVoxels.Cell c = cells[i];
			if (SourceVoxels.IsUniformFull(c) && c.Col[0] != 0)
			{
				data[i] = CellFlood.Full(c.Col[0]);
				return;
			}
			Span<ushort> idx = stackalloc ushort[4096];
			Span<byte> col = stackalloc byte[4096];
			int n = SourceVoxels.Expand(c, idx, col);
			byte[] cell = new byte[4096];
			for (int k = 0; k < n; k++)
			{
				cell[idx[k]] = col[k];
			}
			data[i] = cell;
		});
		GeneratedShape shape = GeneratedShape.Sparse();
		for (int i = 1; i < 256; i++)
		{
			shape.Palette[i] = palette[i];
		}
		for (int i = 0; i < cells.Length; i++)
		{
			shape.SetCell(cells[i].X, cells[i].Y, cells[i].Z, data[i]);
		}
		return shape;
	}

	/// <summary>
	/// One shape saved the old way (.vox) and the new way (compact), both loaded and compared; then the
	/// compact file turned into a .vox and the .vox into a compact file, compared again.
	/// </summary>
	private static int caseNumber;

	private static bool ShapeCase(string title, GeneratedShape shape, bool aligned, TextWriter log)
	{
		string dir = Path.Combine(Program.WorkDir, "case");
		Directory.CreateDirectory(dir);
		string vox = Path.Combine(dir, "old.vox");
		string acm = Path.Combine(dir, "new.acm");
		string vox2 = Path.Combine(dir, "back.vox");
		string acm2 = Path.Combine(dir, "converted.acm");
		foreach (string f in new[] { vox, acm, vox2, acm2 })
		{
			File.Delete(f);
		}
		VoxFileWriter.WriteAuto(vox, shape, aligned);
		CompactModelFile.Write(acm, shape, aligned);
		VoxelsStorage a = VoxelsStorage.FromPath(vox);
		VoxelsStorage b = VoxelsStorage.FromPath(acm);
		bool ok = CompareAll(title + " — saved as .vox / saved as .acm", a, b, log);
		ModelConvert.ToVox(acm, vox2);
		ok &= CompareAll(title + " — .acm exported to .vox", a, VoxelsStorage.FromPath(vox2), log, allPlacements: false);
		ModelConvert.VoxToCompact(vox, acm2);
		ok &= CompareAll(title + " — .vox converted to .acm", a, VoxelsStorage.FromPath(acm2), log, allPlacements: false);
		// The voxel-by-voxel reader used by scripts sees the same voxels.
		long visited = 0;
		CompactModelFile.Visit(acm, delegate
		{
			visited++;
		});
		if (visited != b.Source.Count)
		{
			log.WriteLine($"  FAIL  {title}: Visit saw {visited} voxels of {b.Source.Count}");
			ok = false;
		}
		log.WriteLine($"        files: .vox {Program.Mb(new FileInfo(vox).Length)}, .acm {Program.Mb(new FileInfo(acm).Length)}");
		// Kept for "measure digest": the same made-up models through an older build of the mod and this one.
		string keep = Path.Combine(Program.WorkDir, "models");
		Directory.CreateDirectory(keep);
		File.Copy(acm, Path.Combine(keep, $"case{++caseNumber:00}.acm"), overwrite: true);
		return ok;
	}

	/// <summary>
	/// Random voxels, boxes, rows, merges and single changes on a compact block and on two plain arrays
	/// (what a block used to be); after every step both must read the same, voxel for voxel.
	/// </summary>
	private static bool CompactBlocks(TextWriter log)
	{
		Random rnd = new Random(20261113);
		int[] palettes = { 1, 2, 3, 4, 5, 16, 17, 60, 256 };
		int rounds = 0, steps = 0;
		bool[] flags = new bool[4096];
		byte[] cols = new byte[4096];
		for (int round = 0; round < 900; round++)
		{
			int colours = palettes[round % palettes.Length];
			VoxelBlockData d = new VoxelBlockData();
			bool[] v = new bool[4096];
			byte[] c = new byte[4096];
			int n = 1 + rnd.Next(40);
			for (int s = 0; s < n; s++)
			{
				byte col = (byte)rnd.Next(colours);
				int x = rnd.Next(16), y = rnd.Next(16), z = rnd.Next(16);
				int i = VoxelBlockData.IndexOf(x, y, z);
				string what;
				switch (rnd.Next(8))
				{
				case 0:
					what = "one voxel";
					d.Add(i, col);
					if (!v[i])
					{
						v[i] = true;
						c[i] = col;
					}
					break;
				case 1:
				{
					what = "a box";
					int x1 = x + rnd.Next(16 - x), y1 = y + rnd.Next(16 - y), z1 = z + rnd.Next(16 - z);
					d.AddBox(x, x1, y, y1, z, z1, col);
					for (int a = x; a <= x1; a++)
					{
						for (int b = y; b <= y1; b++)
						{
							for (int e = z; e <= z1; e++)
							{
								int j = VoxelBlockData.IndexOf(a, b, e);
								if (!v[j])
								{
									v[j] = true;
									c[j] = col;
								}
							}
						}
					}
					break;
				}
				case 2:
				case 3:
				{
					what = "a row";
					byte[] rowCols = new byte[64];
					for (int k = 0; k < 64; k++)
					{
						// Runs of one colour, as in real models, and single odd voxels.
						rowCols[k] = (k > 0 && rnd.Next(3) != 0) ? rowCols[k - 1] : (byte)rnd.Next(colours);
					}
					int from = rnd.Next(48);
					uint row = (uint)rnd.Next(1 << 16) | (rnd.Next(4) == 0 ? 0xFFFFu : 0u);
					int rowIndex = VoxelBlockData.IndexOf(x, y, 0);
					d.AddRow(rowIndex, row, rowCols, from);
					for (int t = 0; t < 16; t++)
					{
						if ((row >> t & 1) != 0 && !v[rowIndex + t])
						{
							v[rowIndex + t] = true;
							c[rowIndex + t] = rowCols[from + t];
						}
					}
					break;
				}
				case 4:
				{
					what = "another block merged in";
					VoxelBlockData other = new VoxelBlockData();
					int boxes = 1 + rnd.Next(4);
					for (int k = 0; k < boxes; k++)
					{
						int a0 = rnd.Next(16), b0 = rnd.Next(16), e0 = rnd.Next(16);
						other.AddBox(a0, a0 + rnd.Next(16 - a0), b0, b0 + rnd.Next(16 - b0), e0, e0 + rnd.Next(16 - e0), (byte)rnd.Next(colours));
					}
					d.AddFrom(other);
					for (int j = 0; j < 4096; j++)
					{
						if (other.Has(j) && !v[j])
						{
							v[j] = true;
							c[j] = other.ColourAt(j);
						}
					}
					break;
				}
				case 5:
					what = "AddVoxel with index 0";
					d.AddVoxel(x, y, z, 0);
					if (!v[i])
					{
						v[i] = true;
						c[i] = 0;
					}
					break;
				case 6:
					what = "SetMaterialIndex";
					d.SetMaterialIndex(x, y, z, col);
					if (v[i])
					{
						c[i] = col;
					}
					break;
				default:
					what = "RemoveVoxel";
					d.RemoveVoxel(x, y, z);
					v[i] = false;
					c[i] = 0;
					break;
				}
				steps++;
				int count = 0;
				ulong[] want = new ulong[4], got = new ulong[4];
				string bad = null;
				for (int j = 0; j < 4096 && bad == null; j++)
				{
					int jx = j >> 8, jy = (j >> 4) & 15, jz = j & 15;
					if (d.Voxels[jx, jy, jz] != v[j] || d.MaterialIndex[jx, jy, jz] != c[j])
					{
						bad = $"voxel ({jx}, {jy}, {jz}) reads {d.Voxels[jx, jy, jz]}/{d.MaterialIndex[jx, jy, jz]}, must be {v[j]}/{c[j]}";
					}
					if (v[j])
					{
						count++;
						want[c[j] >> 6] |= 1UL << (c[j] & 63);
					}
				}
				d.CopyTo(flags, cols);
				d.MarkColours(got);
				VoxelBlockData copy = d.Clone();
				if (bad == null && d.VoxelCount != count)
				{
					bad = $"VoxelCount {d.VoxelCount}, must be {count}";
				}
				if (bad == null && (!flags.AsSpan().SequenceEqual(v) || !cols.AsSpan().SequenceEqual(c)))
				{
					bad = "CopyTo gives other voxels or colours";
				}
				if (bad == null && !got.AsSpan().SequenceEqual(want))
				{
					bad = "MarkColours gives another set of colours";
				}
				if (bad == null && (!copy.SameAs(d) || !d.SameAs(copy) || copy.VoxelCount != count))
				{
					bad = "the clone differs";
				}
				if (bad == null && count > 0 && d.IsOneColour(out byte one) && BitOperations.PopCount(want[0]) + BitOperations.PopCount(want[1]) + BitOperations.PopCount(want[2]) + BitOperations.PopCount(want[3]) != 1)
				{
					bad = $"reported as one colour ({one}) with several";
				}
				if (bad != null)
				{
					log.WriteLine($"  FAIL  round {round} ({colours} colours), step {s} ({what}): {bad}");
					return false;
				}
			}
			rounds++;
		}
		log.WriteLine($"  ok    {rounds:N0} blocks of 1 to 256 colours, {steps:N0} steps (voxels, boxes, rows, merges, single changes): same voxels and colours after every step");
		return true;
	}

	private static byte[][] RandomPalette(Random rnd, bool duplicates)
	{
		byte[][] p = new byte[256][];
		for (int i = 1; i < 256; i++)
		{
			p[i] = new byte[4] { (byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256), 255 };
		}
		if (duplicates)
		{
			// Indices of one colour are merged by the loader: both formats must merge them alike.
			for (int i = 10; i < 60; i += 3)
			{
				p[i] = (byte[])p[i - 5].Clone();
			}
		}
		return p;
	}

	internal static bool SelfTest(TextWriter log)
	{
		bool ok = true;
		Random rnd = new Random(20261112);
		log.WriteLine("Made-up models, old path against new path:");

		GeneratedShape one = GeneratedShape.Sparse();
		one.Palette = RandomPalette(rnd, false);
		one.Set(-7, 3, 100, 255);
		ok &= ShapeCase("a single voxel at a negative coordinate, index 255", one, false, log);

		foreach (bool aligned in new[] { false, true })
		{
			string kind = aligned ? "block grid" : "free";
			GeneratedShape noise = GeneratedShape.Sparse();
			noise.Palette = RandomPalette(rnd, true);
			for (int x = -37; x < 30; x++)
			{
				for (int y = 5; y < 61; y++)
				{
					for (int z = -90; z < -35; z++)
					{
						if (rnd.Next(100) < 30)
						{
							noise.Set(x, y, z, (byte)(1 + rnd.Next(255)));
						}
					}
				}
			}
			ok &= ShapeCase($"random noise, 255 colours with repeated colours ({kind})", noise, aligned, log);

			// Bigger than one .vox node in every direction: solid inside, hollow rooms, a thin wall, partly filled edges.
			GeneratedShape big = GeneratedShape.Sparse();
			big.Palette = RandomPalette(rnd, false);
			big.FillBox(3, 0, 5, 420, 230, 250, 7);
			big.FillBox(40, 30, 40, 180, 120, 200, 0);
			big.FillBox(200, 16, 16, 216, 200, 232, 9);
			big.FillBox(420, 0, 5, 423, 230, 250, 12);
			for (int i = 0; i < 40000; i++)
			{
				big.Set(3 + rnd.Next(417), rnd.Next(230), 5 + rnd.Next(245), (byte)(1 + rnd.Next(40)));
			}
			ok &= ShapeCase($"420x230x245 building with rooms and speckles ({kind})", big, aligned, log);
		}

		GeneratedShape dense = GeneratedShape.Empty(70, 33, 18);
		dense.Palette = RandomPalette(rnd, false);
		for (int x = 0; x < 70; x++)
		{
			for (int y = 0; y < 33; y++)
			{
				for (int z = 0; z < 18; z++)
				{
					if ((x * 7 + y * 3 + z) % 5 != 0)
					{
						dense.Voxels[x, y, z] = (byte)(1 + (x + y + z) % 6);
					}
				}
			}
		}
		dense.AddPart(new byte[5, 5, 5], 80, 0, 0).Voxels[2, 2, 2] = 3;
		ok &= ShapeCase("classic canvas plus a part (layers merged)", dense, false, log);

		GeneratedShape canvas = GeneratedShape.Empty(40, 40, 40);
		canvas.Palette = RandomPalette(rnd, false);
		for (int x = 0; x < 40; x++)
		{
			for (int y = 0; y < 40; y++)
			{
				for (int z = 0; z < 40; z++)
				{
					if ((x - 20) * (x - 20) + (y - 20) * (y - 20) + (z - 20) * (z - 20) < 380)
					{
						canvas.Voxels[x, y, z] = (byte)(1 + y / 8);
					}
				}
			}
		}
		ok &= ShapeCase("classic canvas only (a sphere, the old single-node .vox)", canvas, false, log);

		log.WriteLine("Damaged files must be refused, not half-loaded:");
		ok &= Damage(log);
		ok &= ChiselFormat.Run(log);
		log.WriteLine("Compact block data against plain 16x16x16 arrays:");
		ok &= CompactBlocks(log);
		log.WriteLine("Stroke planner (allocation-free) against the planner as it was:");
		ok &= Planner(log);
		log.WriteLine(ok ? "SELFTEST PASSED" : "SELFTEST FAILED");
		return ok;
	}

	private static bool Damage(TextWriter log)
	{
		string dir = Path.Combine(Program.WorkDir, "case");
		string good = Path.Combine(dir, "new.acm");
		string bad = Path.Combine(dir, "bad.acm");
		byte[] bytes = File.ReadAllBytes(good);
		bool ok = true;
		// A flipped byte in the voxel data, a flipped byte in the header, and a file cut short.
		(string what, Func<byte[], byte[]> change)[] cases =
		{
			("one byte changed in the voxel data", b => { byte[] c = (byte[])b.Clone(); c[c.Length - 40] ^= 0x5A; return c; }),
			("one byte changed in the cell count", b => { byte[] c = (byte[])b.Clone(); c[16] ^= 0x01; return c; }),
			("file cut in the middle", b => b.AsSpan(0, b.Length / 2).ToArray()),
			("file cut to 100 bytes", b => b.AsSpan(0, 100).ToArray()),
			("wrong signature", b => { byte[] c = (byte[])b.Clone(); c[1] = (byte)'X'; return c; })
		};
		foreach ((string what, Func<byte[], byte[]> change) in cases)
		{
			File.WriteAllBytes(bad, change(bytes));
			VoxelsStorage s = VoxelsStorage.FromPath(bad);
			bool refused = s == null || s.SourceVoxelCount == 0;
			log.WriteLine($"  {(refused ? "ok   " : "FAIL ")} {what}: {(refused ? "refused" : "LOADED")}");
			ok &= refused;
		}
		File.Delete(bad);
		return ok;
	}

	// ---------------------------------------------------------------- stroke planner

	/// <summary>
	/// Random and shaped 16³ blocks through the old planner and the new one: the same strokes in the same
	/// order (or no plan from both), and the count-only call agrees.
	/// </summary>
	private static bool Planner(TextWriter log)
	{
		Random rnd = new Random(77);
		int cases = 0, planned = 0;
		for (int t = 0; t < 6000; t++)
		{
			int[] init = new int[4096];
			int[] target = new int[4096];
			bool[] keep = null;
			int kind = t % 8;
			int classes = (kind < 3) ? 1 : (kind < 6 ? 2 + rnd.Next(6) : 20 + rnd.Next(240));
			int cx = rnd.Next(16), cy = rnd.Next(16), cz = rnd.Next(16), radius = 2 + rnd.Next(12);
			int density = 5 + rnd.Next(90);
			for (int i = 0; i < 4096; i++)
			{
				int x = i >> 8, y = (i >> 4) & 15, z = i & 15;
				bool solid = kind switch
				{
					0 => rnd.Next(100) < density,
					1 => (x - cx) * (x - cx) + (y - cy) * (y - cy) + (z - cz) * (z - cz) < radius * radius,
					2 => x < cx || (y < cy && z >= cz),
					3 => true,
					4 => rnd.Next(100) < 95,
					_ => rnd.Next(100) < density || y < 2
				};
				// Class 256 is the block's own material (what the mod calls the base class).
				int cls = (classes == 1) ? 256 : ((kind == 7) ? rnd.Next(classes) : ((x / 3 + y / 5 + z / 2 + rnd.Next(2)) % classes == 0 ? 256 : (x / 3 + y / 5) % classes));
				target[i] = solid ? cls : LayeredPlanner.Empty;
				// Usually a whole block; sometimes a slab or a block that was already cut.
				init[i] = (t % 5 == 3) ? (y < 8 ? 256 : LayeredPlanner.Empty) : ((t % 11 == 7 && rnd.Next(4) == 0) ? LayeredPlanner.Empty : 256);
			}
			if (t % 7 == 5)
			{
				keep = new bool[4096];
				for (int i = 0; i < 4096; i++)
				{
					keep[i] = init[i] == target[i] && init[i] != LayeredPlanner.Empty && rnd.Next(3) == 0;
				}
			}
			int banned = (t % 13 == 4) ? rnd.Next(classes) : -7;
			int quota = (t % 9 == 2) ? 2048 + rnd.Next(2048) : 4096;
			Func<int, bool> canPaint = c => c != banned;
			Func<int, int> avail = c => quota;
			var want = LayeredPlannerReference.Plan(init, target, keep, canPaint, avail);
			var got = LayeredPlanner.Plan(init, target, keep, canPaint, avail);
			int count = LayeredPlanner.Count(init, target, keep, canPaint, avail);
			cases++;
			bool same = (want == null) == (got == null) && count == (want?.Count ?? -1);
			if (same && want != null)
			{
				planned++;
				for (int i = 0; i < want.Count && same; i++)
				{
					same = want[i].X == got[i].X && want[i].Y == got[i].Y && want[i].Z == got[i].Z && want[i].Size == got[i].Size && want[i].Class == got[i].Class;
				}
			}
			if (!same)
			{
				log.WriteLine($"  FAIL  block {t} (kind {kind}, {classes} classes): the planners disagree");
				return false;
			}
		}
		log.WriteLine($"  ok    {cases:N0} blocks, {planned:N0} with a plan, {cases - planned:N0} without: same strokes in the same order, same counts");
		return true;
	}

	/// <summary>The fast operation count against the slow one, without materials and with them.</summary>
	private static bool OperationCount(VoxelsStorage st, TextWriter log)
	{
		Place(st, 0);
		MaterialMapping mapping = new MaterialMapping();
		List<byte> used = st.UsedPaletteIndices;
		// Every colour gets a block; pairs of neighbours share one, like stone and its polished variant.
		for (int i = 0; i < used.Count; i++)
		{
			mapping.Assignments[used[i]] = "game:test-material-" + (i / 2 % 40);
		}
		bool ok = true;
		foreach (MaterialMapping m in new[] { null, mapping })
		{
			int slow = ChiselConveyor.CountChiselOperationsReference(st, m);
			int fast = ChiselConveyor.CountChiselOperations(st, m);
			string what = (m == null) ? "no materials" : $"{used.Count} colours with materials";
			if (slow != fast)
			{
				log.WriteLine($"  FAIL  chisel operation count, {what}: {slow:N0} the old way, {fast:N0} now");
				ok = false;
			}
			else
			{
				log.WriteLine($"  ok    chisel operation count, {what}: {fast:N0} both ways");
			}
		}
		return ok;
	}

	// ---------------------------------------------------------------- a real file

	internal static bool RealFile(string voxPath, TextWriter log)
	{
		string name = Path.GetFileNameWithoutExtension(voxPath);
		string dir = Path.Combine(Program.WorkDir, "real");
		Directory.CreateDirectory(dir);
		string acm = Path.Combine(dir, name + ".acm");
		string voxBack = Path.Combine(dir, name + ".back.vox");
		string acmShape = Path.Combine(dir, name + ".shape.acm");
		log.WriteLine($"{Path.GetFileName(voxPath)} ({Program.Mb(new FileInfo(voxPath).Length)}):");
		bool ok = true;

		VoxelsStorage a = VoxelsStorage.FromPath(voxPath);
		if (a == null)
		{
			log.WriteLine("  FAIL  can't load the .vox");
			return false;
		}
		ModelConvert.Result r = ModelConvert.VoxToCompact(voxPath, acm);
		log.WriteLine($"        .vox {Program.Mb(r.SizeBefore)} -> .acm {Program.Mb(r.SizeAfter)} ({(double)r.SizeBefore / r.SizeAfter:0.#} times smaller)");
		VoxelsStorage b = VoxelsStorage.FromPath(acm);
		ok &= CompareAll("the .vox / its .acm", a, b, log);
		ok &= OperationCount(b, log);

		// The way the mod saves a new model: from a shape (schematic import, copy, generator, mesh import).
		SourceVoxels raw = CompactModelFile.Read(acm, out CompactModelFile.Info info);
		GeneratedShape shape = ShapeOf(raw, info.Palette);
		raw = null;
		CompactModelFile.Write(acmShape, shape, info.BlockAligned);
		shape = null;
		ok &= CompareAll("the .vox / saved from a shape as .acm", a, VoxelsStorage.FromPath(acmShape), log, allPlacements: false);
		File.Delete(acmShape);
		b = null;
		GC.Collect();

		// And back: a plain .vox out of the compact file.
		ModelConvert.ToVox(acm, voxBack);
		ok &= CompareAll("the .vox / .vox written back from the .acm", a, VoxelsStorage.FromPath(voxBack), log, allPlacements: false);
		log.WriteLine($"        .vox written back: {Program.Mb(new FileInfo(voxBack).Length)}");
		File.Delete(voxBack);
		log.WriteLine(ok ? "  INTEGRITY PASSED" : "  INTEGRITY FAILED");
		return ok;
	}
}
