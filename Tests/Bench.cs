using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using AutomaticChiselling;

namespace AutoChiselTests;

/// <summary>
/// Memory, processor and disk use. Every step runs in a process of its own (so the peak memory is that
/// step's and nothing else's) and prints its numbers; <see cref="Run"/> starts them and collects the table.
/// </summary>
internal static class Bench
{
	[StructLayout(LayoutKind.Sequential)]
	private struct IoCounters
	{
		public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
	}

	[DllImport("kernel32.dll")]
	private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

	/// <summary>Numbers of one phase of a step.</summary>
	internal sealed class Phase
	{
		public double Seconds;

		public double CpuSeconds;

		/// <summary>Highest working set of the process so far (RAM really in use).</summary>
		public long PeakRam;

		/// <summary>Highest committed memory of the process so far.</summary>
		public long PeakCommit;

		/// <summary>Managed memory still held when the phase is done (after a full collection).</summary>
		public long HeldAfter;

		public long DiskRead;

		public long DiskWritten;

		public long Extra;

		public double Cores => (Seconds > 0) ? CpuSeconds / Seconds : 0;
	}

	private sealed class Meter
	{
		private readonly Process me = Process.GetCurrentProcess();

		private Stopwatch sw;

		private TimeSpan cpu;

		private IoCounters io;

		public void Start()
		{
			me.Refresh();
			cpu = me.TotalProcessorTime;
			GetProcessIoCounters(me.Handle, out io);
			sw = Stopwatch.StartNew();
		}

		public void Stop(string phase, long extra = 0)
		{
			double seconds = sw.Elapsed.TotalSeconds;
			me.Refresh();
			double cpuSeconds = (me.TotalProcessorTime - cpu).TotalSeconds;
			GetProcessIoCounters(me.Handle, out IoCounters now);
			long peakRam = me.PeakWorkingSet64;
			long peakCommit = me.PeakPagedMemorySize64;
			long held = GC.GetTotalMemory(forceFullCollection: true);
			Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "METRIC {0} {1:0.000} {2:0.000} {3} {4} {5} {6} {7} {8}", phase, seconds, cpuSeconds, peakRam, peakCommit, held, now.ReadBytes - io.ReadBytes, now.WriteBytes - io.WriteBytes, extra));
		}
	}

	/// <summary>One step, in this process. Prints METRIC lines.</summary>
	internal static int Measure(string[] a)
	{
		Meter m = new Meter();
		switch (a[0])
		{
		case "load":
		{
			m.Start();
			VoxelsStorage st = VoxelsStorage.FromPath(a[1]);
			if (st == null)
			{
				Console.WriteLine("load failed");
				return 1;
			}
			m.Stop("load", st.Source.Count);
			// "Before" is the whole old pipeline: a .vox file and blocks built voxel by voxel.
			VoxelsStorage.CubeFastPath = !a[1].EndsWith(".vox", StringComparison.OrdinalIgnoreCase);
			m.Start();
			if (a.Length > 2)
			{
				// One of the test placements (turned, mirrored, colours switched off...) instead of "as loaded".
				Integrity.Place(st, int.Parse(a[2]));
			}
			else
			{
				st.EnsureModel();
			}
			m.Stop("model", st.GetBlockCount());
			GC.KeepAlive(st);
			return 0;
		}
		case "stats":
		{
			// What the model browser does the first time it sees a model: load, block data, chisel
			// operation count, voxel count, surface and thumbnail. Seconds of each step.
			Stopwatch sw = Stopwatch.StartNew();
			double last = 0;
			void Step(string name)
			{
				double now = sw.Elapsed.TotalSeconds;
				Process p = Process.GetCurrentProcess();
				Console.WriteLine($"{name,-26} {now - last,7:0.00} s   working set {p.WorkingSet64 / 1048576,6} MB   peak {p.PeakWorkingSet64 / 1048576,6} MB");
				last = now;
			}
			VoxelsStorage st = VoxelsStorage.FromPath(a[1]);
			Step("load file");
			int blocks = st.GetBlockCount();
			Step("build block data");
			int fallbacks0 = ChiselConveyor.LayeredFallbacks;
			TimeSpan cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
			long alloc0 = GC.GetTotalAllocatedBytes();
			int gc0 = GC.CollectionCount(0);
			int ops = ChiselConveyor.CountChiselOperations(st);
			Step("count chisel operations");
			Console.WriteLine($"    (processor {(Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds:0.0} s, allocated {(GC.GetTotalAllocatedBytes() - alloc0) / 1048576} MB, {GC.CollectionCount(0) - gc0} collections, {ChiselConveyor.LayeredFallbacks - fallbacks0:N0} blocks planned the old way)");
			long voxels = st.GetTotalVoxelCount();
			Step("count voxels");
			var surface = ModelPreview.GetSurface(st);
			Step("surface for the thumbnail");
			st.GetPaletteUsage();
			Step("colours per block");
			try
			{
				using var img = ModelPreview.RenderFlat(surface, 100, null);
				Step("render thumbnail");
			}
			catch (Exception ex)
			{
				Console.WriteLine("render thumbnail: not available here (" + ex.GetType().Name + ")");
			}
			Console.WriteLine($"total {sw.Elapsed.TotalSeconds:0.00} s; {blocks:N0} blocks, {ops:N0} operations, {voxels:N0} voxels, surface points {surface?.Count:N0}");
			var dims = st.GetModelDimensions();
			Console.WriteLine($"dimensions {dims.X} x {dims.Y} x {dims.Z} (x, y, z); surface box {surface?.MaxX - surface?.MinX + 1} x {surface?.MaxY - surface?.MinY + 1} x {surface?.MaxZ - surface?.MinZ + 1}");
			return 0;
		}
		case "preview":
		{
			// preview <model> <yaw degrees> <pitch degrees> <out.png>: the 3D preview picture, as the dialogs draw it.
			VoxelsStorage st = VoxelsStorage.FromPath(a[1]);
			if (a[2] == "flat")
			{
				// preview <model> flat <out.png>: the model list thumbnail.
				using var thumb = ModelPreview.RenderFlat(ModelPreview.GetSurface(st), 300, null);
				thumb.WriteToPng(a[3]);
				return 0;
			}
			double yaw = double.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture) * Math.PI / 180.0;
			double pitch = double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture) * Math.PI / 180.0;
			using var img = ModelPreview.Render3D(ModelPreview.GetSurface(st), 300, yaw, pitch, null);
			img.WriteToPng(a[4]);
			return 0;
		}
		case "build-info":
		{
			// Whether the mod's dll lets the runtime optimize its code (a Debug build does not).
			System.Reflection.Assembly mod = typeof(VoxelsStorage).Assembly;
			DebuggableAttribute dbg = (DebuggableAttribute)Attribute.GetCustomAttribute(mod, typeof(DebuggableAttribute));
			Console.WriteLine($"{mod.Location}: {(dbg == null ? "no Debuggable attribute" : dbg.DebuggingFlags.ToString())}; optimizer {(dbg != null && dbg.IsJITOptimizerDisabled ? "DISABLED" : "enabled")}");
			return 0;
		}
		case "scan":
		{
			// Reading every voxel and its colour the way the chisel, the builder and the exports do
			// (Voxels[x, y, z], then MaterialIndex[x, y, z]), on one thread: nanoseconds per voxel place.
			VoxelsStorage st = VoxelsStorage.FromPath(a[1]);
			st.EnsureModel();
			List<VoxelBlockData> own = new List<VoxelBlockData>(new HashSet<VoxelBlockData>(st.GetVoxelBlocksReadOnly().Values, ReferenceEqualityComparer.Instance));
			if (own.Count > 60000)
			{
				own.RemoveRange(60000, own.Count - 60000);
			}
			double best = double.MaxValue;
			long sum = 0;
			for (int pass = 0; pass < 5; pass++)
			{
				Stopwatch sw = Stopwatch.StartNew();
				sum = ScanBlocks(own);
				best = Math.Min(best, sw.Elapsed.TotalSeconds);
			}
			Console.WriteLine($"scan: {own.Count:N0} blocks, {best:0.000} s, {best * 1e9 / (own.Count * 4096.0):0.00} ns per voxel place (checksum {sum})");
#if !OLD_BLOCKS
			best = double.MaxValue;
			for (int pass = 0; pass < 5; pass++)
			{
				Stopwatch sw = Stopwatch.StartNew();
				sum = ScanBlocksWhole(own);
				best = Math.Min(best, sw.Elapsed.TotalSeconds);
			}
			Console.WriteLine($"scan, whole block at a time: {best:0.000} s, {best * 1e9 / (own.Count * 4096.0):0.00} ns per voxel place (checksum {sum})");
#endif
			return 0;
		}
		case "digest":
		{
			// A fingerprint of everything computed from the block data, for every placement: run with the
			// build before a change and the build after it, the two outputs must be the same text.
			VoxelsStorage st = VoxelsStorage.FromPath(a[1]);
			int placements = (a.Length > 2) ? int.Parse(a[2]) : 5;
			for (int v = 0; v < placements; v++)
			{
				Integrity.Place(st, v);
				Console.WriteLine($"placement {v}: {Digest(st)}");
			}
			return 0;
		}
		case "trace":
		{
			// Where the memory goes while the block data is built: samples of the process every 20 ms.
			VoxelsStorage st = VoxelsStorage.FromPath(a[1]);
			GC.Collect();
			Process me = Process.GetCurrentProcess();
			long allocated0 = GC.GetTotalAllocatedBytes();
			long heapMax = 0, wsMax = 0;
			bool run = true;
			System.Threading.Thread sampler = new System.Threading.Thread(delegate ()
			{
				while (run)
				{
					me.Refresh();
					heapMax = Math.Max(heapMax, GC.GetTotalMemory(false));
					wsMax = Math.Max(wsMax, me.WorkingSet64);
					System.Threading.Thread.Sleep(20);
				}
			});
			sampler.Start();
			Stopwatch sw = Stopwatch.StartNew();
			st.EnsureModel();
			double s = sw.Elapsed.TotalSeconds;
			run = false;
			sampler.Join();
			GCMemoryInfo gi = GC.GetGCMemoryInfo();
			Console.WriteLine($"build {s:0.00}s  allocated {(GC.GetTotalAllocatedBytes() - allocated0) / 1048576} MB  managed heap max {heapMax / 1048576} MB  working set max {wsMax / 1048576} MB");
			Console.WriteLine($"gen0 {GC.CollectionCount(0)} gen1 {GC.CollectionCount(1)} gen2 {GC.CollectionCount(2)}  heap now {gi.HeapSizeBytes / 1048576} MB committed {gi.TotalCommittedBytes / 1048576} MB  held after {GC.GetTotalMemory(true) / 1048576} MB");
			Vintagestory.API.MathTools.Vec3i d = st.GetModelDimensions();
			Console.WriteLine($"size {d.X}x{d.Y}x{d.Z} voxels, blocks {st.GetBlockCount():N0}, box {st.GetBoundingBoxBlockCount():N0} blocks");
			return 0;
		}
		case "elev":
		{
			// Elevations from the four sides: brightness falls with depth behind the locally nearest surface.
			VoxelsStorage st = VoxelsStorage.FromPath(a[1]);
			st.EnsureModel();
			var surf = ModelPreview.GetSurface(st);
			int w0 = surf.MaxX - surf.MinX + 1, h = surf.MaxY - surf.MinY + 1, d0 = surf.MaxZ - surf.MinZ + 1;
			for (int view = 0; view < 4; view++)
			{
				bool alongZ = view < 2;
				bool neg = (view & 1) == 0;
				int w = alongZ ? w0 : d0;
				int[] depth = new int[w * h];
				Array.Fill(depth, int.MaxValue);
				for (int i = 0; i < surf.Count; i++)
				{
					int u = alongZ ? surf.GetX(i) - surf.MinX : surf.GetZ(i) - surf.MinZ;
					int v = surf.GetY(i) - surf.MinY;
					int dz = alongZ ? surf.GetZ(i) - surf.MinZ : surf.GetX(i) - surf.MinX;
					if (!neg) dz = (alongZ ? d0 : w0) - 1 - dz;
					int idx = v * w + u;
					if (dz < depth[idx]) depth[idx] = dz;
				}
				if (a.Length > 3)
				{
					if (view != int.Parse(a[3])) continue;
					int u0 = int.Parse(a[4]), u1 = int.Parse(a[5]), r0 = int.Parse(a[6]), r1 = int.Parse(a[7]);
					for (int row = r0; row <= r1; row++)
					{
						int v = h - 1 - row;
						System.Text.StringBuilder sb = new System.Text.StringBuilder($"{row,4}: ");
						for (int u = u0; u <= u1; u++)
						{
							int dd = depth[v * w + u];
							sb.Append(dd == int.MaxValue ? " --" : $"{dd,3}");
						}
						Console.WriteLine(sb.ToString());
					}
					continue;
				}
				int r = 6;
				byte[] img = new byte[w * h];
				for (int v = 0; v < h; v++)
				{
					for (int u = 0; u < w; u++)
					{
						int dd = depth[v * w + u];
						if (dd == int.MaxValue) { img[v * w + u] = 0; continue; }
						int lm = dd;
						for (int b = Math.Max(0, v - r); b <= Math.Min(h - 1, v + r); b++)
							for (int c = Math.Max(0, u - r); c <= Math.Min(w - 1, u + r); c++)
								lm = Math.Min(lm, depth[b * w + c]);
						img[v * w + u] = (byte)(40 + 215 * Math.Exp(-(dd - lm) / 4.0));
					}
				}
				string path = Path.Combine(a[2], $"elev{view}.pgm");
				using (FileStream fs = File.Create(path))
				{
					byte[] head = System.Text.Encoding.ASCII.GetBytes($"P5\n{w} {h}\n255\n");
					fs.Write(head);
					for (int v = h - 1; v >= 0; v--) fs.Write(img, v * w, w);
				}
				Console.WriteLine($"{path} {w}x{h}");
			}
			return 0;
		}
		case "convert":
			File.Delete(a[2]);
			m.Start();
			ModelConvert.VoxToCompact(a[1], a[2]);
			m.Stop("convert", new FileInfo(a[2]).Length);
			return 0;
		case "same":
		{
			// Two model files (any format): the same voxels, colours, palette and block-grid flag?
			Stopwatch sw = Stopwatch.StartNew();
			VoxelsStorage x = VoxelsStorage.FromPath(a[1]);
			VoxelsStorage y = VoxelsStorage.FromPath(a[2]);
			string diff = Integrity.CompareSources(x, y);
			Console.WriteLine((diff == null) ? $"same: {x.Source.Count:N0} voxels in both ({sw.Elapsed.TotalSeconds:0.0} s)" : ("DIFFERENT: " + diff));
			return (diff == null) ? 0 : 1;
		}
		case "tojson":
		{
			// Model -> WorldEdit .json as the Converter tab does it, with made-up blocks for the colours.
			Directory.CreateDirectory(a[2]);
			foreach (string old in Directory.GetFiles(a[2], "test*.json"))
			{
				File.Delete(old);
			}
			VoxelsStorage st = VoxelsStorage.FromPath(a[1]);
			st.EnsureModel();
			Stopwatch sw = Stopwatch.StartNew();
			double last = 0;
			int shown = -1;
			m.Start();
			SchematicConverter.ExportResult r = SchematicConverter.ExportForTest(st, a[2], a.Length > 3 && a[3] == "plain", delegate (float f)
			{
				int pct = (int)(f * 100);
				if (pct / 10 != shown / 10 || shown < 0)
				{
					shown = pct;
					Console.WriteLine($"    {pct,3}% at {sw.Elapsed.TotalSeconds:0.0} s");
				}
				last = sw.Elapsed.TotalSeconds;
			});
			if (r.Error != null)
			{
				Console.WriteLine("export failed: " + r.Error);
				return 1;
			}
			m.Stop("tojson", new FileInfo(r.FilePath).Length);
			using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
			using (FileStream fs = File.OpenRead(r.FilePath))
			{
				Console.WriteLine($"tojson: {sw.Elapsed.TotalSeconds:0.0} s, {r.Blocks:N0} blocks, {r.ChiselBlocks:N0} chisel blocks, file {Program.Mb(fs.Length)}, sha256 {Convert.ToHexString(sha.ComputeHash(fs))}");
			}
			return 0;
		}
		case "tovox":
			File.Delete(a[2]);
			m.Start();
			ModelConvert.ToVox(a[1], a[2]);
			m.Stop("tovox", new FileInfo(a[2]).Length);
			return 0;
		case "save-old":
		case "save-new":
		{
			// What the mod has in memory when it saves a new model: a shape (16³ cells).
			SourceVoxels raw = CompactModelFile.Read(a[1], out CompactModelFile.Info info);
			GeneratedShape shape = Integrity.ShapeOf(raw, info.Palette);
			raw = null;
			GC.Collect();
			m.Start();
			m.Stop("shape");
			File.Delete(a[2]);
			m.Start();
			if (a[0] == "save-old")
			{
				VoxFileWriter.WriteAuto(a[2], shape, info.BlockAligned);
			}
			else
			{
				CompactModelFile.Write(a[2], shape, info.BlockAligned);
			}
			m.Stop("save", new FileInfo(a[2]).Length);
			GC.KeepAlive(shape);
			return 0;
		}
		}
		Console.WriteLine("unknown step " + a[0]);
		return 2;
	}

	private static long ScanBlocks(List<VoxelBlockData> blocks)
	{
		long sum = 0;
		foreach (VoxelBlockData d in blocks)
		{
			for (int x = 0; x < 16; x++)
			{
				for (int y = 0; y < 16; y++)
				{
					for (int z = 0; z < 16; z++)
					{
						if (d.Voxels[x, y, z])
						{
							sum += d.MaterialIndex[x, y, z];
						}
					}
				}
			}
		}
		return sum;
	}

#if !OLD_BLOCKS
	private static long ScanBlocksWhole(List<VoxelBlockData> blocks)
	{
		long sum = 0;
		bool[] voxels = new bool[4096];
		byte[] colours = new byte[4096];
		foreach (VoxelBlockData d in blocks)
		{
			d.CopyTo(voxels, colours);
			for (int i = 0; i < 4096; i++)
			{
				if (voxels[i])
				{
					sum += colours[i];
				}
			}
		}
		return sum;
	}
#endif

	/// <summary>
	/// Block data (every voxel and colour of every block, in the order the blocks are listed), chisel
	/// operations, surface and colour sets of the model as it is placed now, as one line of numbers.
	/// Reads blocks only through <c>Voxels[x, y, z]</c> and <c>MaterialIndex[x, y, z]</c>.
	/// </summary>
	internal static string Digest(VoxelsStorage st)
	{
		KeyValuePair<Vintagestory.API.MathTools.BlockPos, VoxelBlockData>[] list = System.Linq.Enumerable.ToArray(st.GetVoxelBlocksReadOnly());
		ulong[] hashes = new ulong[list.Length];
		int[] colours = new int[list.Length];
		System.Threading.Tasks.Parallel.For(0, list.Length, delegate (int i)
		{
			Vintagestory.API.MathTools.BlockPos pos = list[i].Key;
			VoxelBlockData d = list[i].Value;
			ulong h = 1469598103934665603UL;
			h = (h ^ (uint)pos.X) * 1099511628211UL;
			h = (h ^ (uint)pos.Y) * 1099511628211UL;
			h = (h ^ (uint)pos.Z) * 1099511628211UL;
			h = (h ^ (uint)d.VoxelCount) * 1099511628211UL;
			h = (h ^ (st.HasExcludedVoxelsAt(pos) ? 1u : 0u)) * 1099511628211UL;
			Span<bool> seen = stackalloc bool[256];
			int distinct = 0;
			for (int x = 0; x < 16; x++)
			{
				for (int y = 0; y < 16; y++)
				{
					for (int z = 0; z < 16; z++)
					{
						bool on = d.Voxels[x, y, z];
						byte m = d.MaterialIndex[x, y, z];
						h = (h ^ (uint)((on ? 256 : 0) | m)) * 1099511628211UL;
						if (on && !seen[m])
						{
							seen[m] = true;
							distinct++;
						}
					}
				}
			}
			hashes[i] = h;
			colours[i] = distinct;
		});
		ulong all = 0;
		foreach (ulong h in hashes)
		{
			all = all * 1000003UL + h;
		}
		// How many colours the blocks that are not shared have: what a compact block has to hold.
		HashSet<VoxelBlockData> own = new HashSet<VoxelBlockData>(ReferenceEqualityComparer.Instance);
		int[] byColours = new int[5];
		for (int i = 0; i < list.Length; i++)
		{
			if (own.Add(list[i].Value))
			{
				int c = colours[i];
				byColours[c <= 1 ? 0 : c == 2 ? 1 : c <= 4 ? 2 : c <= 16 ? 3 : 4]++;
			}
		}
		ulong surface = 0;
		long points = 0;
		using var surfaceMemory = new ScratchBuffers();
		foreach (VoxelSurface.BlockFaces f in VoxelSurface.Compute(st.GetVoxelBlocksReadOnly(), surfaceMemory))
		{
			ulong h = (ulong)(uint)f.Pos.X * 73856093UL ^ (ulong)(uint)f.Pos.Y * 19349663UL ^ (ulong)(uint)f.Pos.Z * 83492791UL;
			for (int k = 0; k < f.SurfaceCount; k++)
			{
				h = (h ^ (uint)(f.Index.Span[k] << 8 | f.Faces.Span[k])) * 1099511628211UL;
			}
			surface = surface * 1000003UL + h;
			points += f.SurfaceCount;
		}
		List<string> sets = new List<string>();
		foreach (KeyValuePair<PaletteUsage.IndexSet, int> kv in st.GetPaletteUsage().Sets)
		{
			sets.Add($"{kv.Key.A:x}.{kv.Key.B:x}.{kv.Key.C:x}.{kv.Key.D:x}={kv.Value}");
		}
		sets.Sort(StringComparer.Ordinal);
		ulong usage = 1469598103934665603UL;
		foreach (string s in sets)
		{
			foreach (char ch in s)
			{
				usage = (usage ^ ch) * 1099511628211UL;
			}
		}
		return $"blocks {list.Length} voxels {st.GetTotalVoxelCount()} data {all:x16} "
			+ $"ops {ChiselConveyor.CountChiselOperations(st)} surface {points} {surface:x16} colour-sets {sets.Count} {usage:x16} "
			+ $"own-blocks {own.Count} by-colours 1:{byColours[0]} 2:{byColours[1]} 3-4:{byColours[2]} 5-16:{byColours[3]} 17+:{byColours[4]}";
	}

	private static Dictionary<string, Phase> Child(params string[] args)
	{
		ProcessStartInfo psi = new ProcessStartInfo(Environment.ProcessPath)
		{
			RedirectStandardOutput = true,
			UseShellExecute = false
		};
		psi.ArgumentList.Add("measure");
		foreach (string s in args)
		{
			psi.ArgumentList.Add(s);
		}
		Dictionary<string, Phase> phases = new Dictionary<string, Phase>();
		using Process p = Process.Start(psi);
		string output = p.StandardOutput.ReadToEnd();
		p.WaitForExit();
		foreach (string line in output.Split('\n'))
		{
			string[] f = line.Trim().Split(' ');
			if (f.Length == 10 && f[0] == "METRIC")
			{
				phases[f[1]] = new Phase
				{
					Seconds = double.Parse(f[2], CultureInfo.InvariantCulture),
					CpuSeconds = double.Parse(f[3], CultureInfo.InvariantCulture),
					PeakRam = long.Parse(f[4]),
					PeakCommit = long.Parse(f[5]),
					HeldAfter = long.Parse(f[6]),
					DiskRead = long.Parse(f[7]),
					DiskWritten = long.Parse(f[8]),
					Extra = long.Parse(f[9])
				};
			}
		}
		if (p.ExitCode != 0)
		{
			throw new InvalidOperationException("step " + string.Join(" ", args) + " failed: " + output);
		}
		return phases;
	}

	internal sealed class Result
	{
		public string Name;

		public long Voxels;

		public long Blocks;

		public long VoxSize;

		public long AcmSize;

		public Phase LoadVox, ModelVox, LoadAcm, ModelAcm, Convert, ToVox, ShapeOld, SaveOld, ShapeNew, SaveNew;
	}

	internal static Result Run(string voxPath, TextWriter log)
	{
		string dir = Path.Combine(Program.WorkDir, "bench");
		Directory.CreateDirectory(dir);
		string name = Path.GetFileNameWithoutExtension(voxPath);
		string acm = Path.Combine(dir, name + ".acm");
		string voxOut = Path.Combine(dir, name + ".out.vox");
		string acmOut = Path.Combine(dir, name + ".out.acm");
		Result r = new Result { Name = Path.GetFileName(voxPath), VoxSize = new FileInfo(voxPath).Length };
		log.WriteLine($"{r.Name}: measuring (each step in its own process)…");

		Dictionary<string, Phase> p = Child("convert", voxPath, acm);
		r.Convert = p["convert"];
		r.AcmSize = new FileInfo(acm).Length;

		// The .vox was just read by the conversion, so both loads below start with their file in the disk cache.
		p = Child("load", voxPath);
		r.LoadVox = p["load"];
		r.ModelVox = p["model"];
		r.Voxels = r.LoadVox.Extra;
		r.Blocks = r.ModelVox.Extra;
		p = Child("load", acm);
		r.LoadAcm = p["load"];
		r.ModelAcm = p["model"];

		p = Child("save-new", acm, acmOut);
		r.ShapeNew = p["shape"];
		r.SaveNew = p["save"];
		File.Delete(acmOut);
		if (!Program.SkipOldSave)
		{
			p = Child("save-old", acm, voxOut);
			r.ShapeOld = p["shape"];
			r.SaveOld = p["save"];
			File.Delete(voxOut);
		}
		p = Child("tovox", acm, voxOut);
		r.ToVox = p["tovox"];
		File.Delete(voxOut);
		File.Delete(acm);
		Print(r, log);
		return r;
	}

	private static string Sec(double s) => s.ToString(s < 10 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + " s";

	internal static void Print(Result r, TextWriter log)
	{
		foreach (string line in Table(r))
		{
			log.WriteLine(line);
		}
	}

	/// <summary>The comparison as Markdown table rows.</summary>
	internal static List<string> Table(Result r)
	{
		List<string> t = new List<string>();
		t.Add($"**{r.Name}** — {r.Voxels:N0} voxels, {r.Blocks:N0} blocks");
		t.Add("");
		t.Add("| | before (.vox) | after (.acm) | change |");
		t.Add("|---|---:|---:|---:|");
		t.Add($"| File on disk | {Program.Mb(r.VoxSize)} | {Program.Mb(r.AcmSize)} | {Ratio(r.VoxSize, r.AcmSize)} |");
		t.Add($"| Load: time | {Sec(r.LoadVox.Seconds)} | {Sec(r.LoadAcm.Seconds)} | {Ratio(r.LoadVox.Seconds, r.LoadAcm.Seconds)} |");
		t.Add($"| Load: processor time (all cores) | {Sec(r.LoadVox.CpuSeconds)} | {Sec(r.LoadAcm.CpuSeconds)} | {Ratio(r.LoadVox.CpuSeconds, r.LoadAcm.CpuSeconds)} |");
		t.Add($"| Load: read from disk | {Program.Mb(r.LoadVox.DiskRead)} | {Program.Mb(r.LoadAcm.DiskRead)} | {Ratio(r.LoadVox.DiskRead, r.LoadAcm.DiskRead)} |");
		t.Add($"| Load: peak RAM of the process | {Program.Mb(r.LoadVox.PeakRam)} | {Program.Mb(r.LoadAcm.PeakRam)} | {Ratio(r.LoadVox.PeakRam, r.LoadAcm.PeakRam)} |");
		t.Add($"| Loaded model held in memory (source voxels) | {Program.Mb(r.LoadVox.HeldAfter)} | {Program.Mb(r.LoadAcm.HeldAfter)} | {Ratio(r.LoadVox.HeldAfter, r.LoadAcm.HeldAfter)} |");
		t.Add($"| Build block data (placing the model): time | {Sec(r.ModelVox.Seconds)} | {Sec(r.ModelAcm.Seconds)} | {Ratio(r.ModelVox.Seconds, r.ModelAcm.Seconds)} |");
		t.Add($"| Build block data: processor time | {Sec(r.ModelVox.CpuSeconds)} | {Sec(r.ModelAcm.CpuSeconds)} | {Ratio(r.ModelVox.CpuSeconds, r.ModelAcm.CpuSeconds)} |");
		t.Add($"| Load + block data: peak RAM | {Program.Mb(r.ModelVox.PeakRam)} | {Program.Mb(r.ModelAcm.PeakRam)} | {Ratio(r.ModelVox.PeakRam, r.ModelAcm.PeakRam)} |");
		t.Add($"| Model placed: memory held (source + block data) | {Program.Mb(r.ModelVox.HeldAfter)} | {Program.Mb(r.ModelAcm.HeldAfter)} | {Ratio(r.ModelVox.HeldAfter, r.ModelAcm.HeldAfter)} |");
		if (r.SaveOld != null)
		{
			t.Add($"| Save a new model: time | {Sec(r.SaveOld.Seconds)} | {Sec(r.SaveNew.Seconds)} | {Ratio(r.SaveOld.Seconds, r.SaveNew.Seconds)} |");
			t.Add($"| Save: processor time | {Sec(r.SaveOld.CpuSeconds)} | {Sec(r.SaveNew.CpuSeconds)} | {Ratio(r.SaveOld.CpuSeconds, r.SaveNew.CpuSeconds)} |");
			t.Add($"| Save: written to disk | {Program.Mb(r.SaveOld.DiskWritten)} | {Program.Mb(r.SaveNew.DiskWritten)} | {Ratio(r.SaveOld.DiskWritten, r.SaveNew.DiskWritten)} |");
			t.Add($"| Save: RAM taken on top of the model being saved | {Program.Mb(Math.Max(0, r.SaveOld.PeakCommit - r.ShapeOld.PeakCommit))} | {Program.Mb(Math.Max(0, r.SaveNew.PeakCommit - r.ShapeNew.PeakCommit))} | {Ratio(Math.Max(1, r.SaveOld.PeakCommit - r.ShapeOld.PeakCommit), Math.Max(1, r.SaveNew.PeakCommit - r.ShapeNew.PeakCommit))} |");
			t.Add($"| Save: peak RAM of the process | {Program.Mb(r.SaveOld.PeakRam)} | {Program.Mb(r.SaveNew.PeakRam)} | {Ratio(r.SaveOld.PeakRam, r.SaveNew.PeakRam)} |");
		}
		else
		{
			t.Add($"| Save a new model (.acm only measured) | — | {Sec(r.SaveNew.Seconds)}, peak RAM {Program.Mb(r.SaveNew.PeakRam)} | |");
		}
		t.Add("");
		t.Add($"One-off conversions: .vox → .acm with the voxel-for-voxel check {Sec(r.Convert.Seconds)} (peak RAM {Program.Mb(r.Convert.PeakRam)}); .acm → plain .vox {Sec(r.ToVox.Seconds)} (peak RAM {Program.Mb(r.ToVox.PeakRam)}, {Program.Mb(r.ToVox.Extra)} written).");
		return t;
	}

	private static string Ratio(double before, double after)
	{
		if (after <= 0 || before <= 0)
		{
			return "";
		}
		double k = before / after;
		if (k >= 1.05)
		{
			return k.ToString(k >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + "× less";
		}
		if (k <= 0.95)
		{
			return (1 / k).ToString((1 / k) >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + "× more";
		}
		return "same";
	}
}
