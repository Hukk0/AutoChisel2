using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using AutomaticChiselling;
using Vintagestory.API.MathTools;

namespace BigModels;

/// <summary>
/// gen &lt;generator&gt; k=v ...   everything the browser does with a generated model, stage by stage: time, peak memory,
///                          and fingerprints (the same text for two builds = the same model, blocks, picture, file)
/// mesh &lt;file&gt; &lt;resolution&gt;  the same for a mesh import
/// Build against another dll: dotnet build -c Release -p:ModDll=... -p:ScriptsDir=... -o ...
/// Option hash=0: no fingerprints (they cost time and memory of their own, outside the measured stages).
/// </summary>
internal static class Program
{
	[StructLayout(LayoutKind.Sequential)]
	private struct Counters
	{
		public uint cb, PageFaultCount;

		public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage;
	}

	[DllImport("kernel32.dll")]
	private static extern bool K32GetProcessMemoryInfo(IntPtr process, out Counters c, int size);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern bool SetDllDirectoryW(string dir);

	private static long Private
	{
		get
		{
			K32GetProcessMemoryInfo(-1, out Counters c, Marshal.SizeOf<Counters>());
			return (long)c.PrivateUsage;
		}
	}

	private static long peak, peakAll;

	/// <summary>plain=1: no collections between the stages (with a model in the page file each takes many seconds).</summary>
	private static bool plain;

	private static double total;

	private static T Step<T>(string name, Func<T> f)
	{
		Interlocked.Exchange(ref peak, Private);
		TimeSpan paused = GC.GetTotalPauseDuration();
		Stopwatch sw = Stopwatch.StartNew();
		T r = f();
		double s = sw.Elapsed.TotalSeconds;
		double gc = (GC.GetTotalPauseDuration() - paused).TotalSeconds;
		total += s;
		long p = Math.Max(peak, Private);
		peakAll = Math.Max(peakAll, p);
		if (plain)
		{
			Console.WriteLine($"{name,-12}{s,9:0.00} s   peak {p / 1048576.0,9:N0} MB   (gc {gc:0.00} s)");
			return r;
		}
		GC.Collect();
		Console.WriteLine($"{name,-12}{s,9:0.00} s   peak {p / 1048576.0,9:N0} MB   held {GC.GetTotalMemory(true) / 1048576.0,9:N0} MB   (gc {gc:0.00} s)");
		return r;
	}

	private static int Main(string[] args)
	{
		CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		Console.OutputEncoding = System.Text.Encoding.UTF8;
		SetDllDirectoryW(@"D:\Vintage Story\Vintagestory Official\Lib");
		ModSettings.Instance.MaxImportVoxels = 4398046511104L;
		Thread t = new Thread(() =>
		{
			while (true)
			{
				peak = Math.Max(peak, Private);
				Thread.Sleep(2);
			}
		}) { IsBackground = true, Priority = ThreadPriority.Highest };
		t.Start();
		bool hash = !args.Contains("hash=0");
		plain = args.Contains("plain=1");
#if !OLD
		if (args[0] == "place") return Placement.Run();
#endif
#if !OLD
		MemoryBudget.Begin(new MemoryBudget.Job());
		if (args[0] == "memory") return PageFile.Run(args);
		if (args[0] == "preflight") return PageFile.Preflight();
		if (args[0] == "cards") return TestCards(args[1]);
		if (args[0] == "cancel-import") return TestImportCancellation(args[1]);
		if (args[0] == "mesh-memory") return MeshMemory(args[1], int.Parse(args[2]), int.Parse(args[3]));
		if (args[0] == "browser-close") return TestBrowserClose();
		if (args[0] == "trim-preview") return TestTrimPreview(args[1], int.Parse(args[2]));
		if (args[0] == "trim-sphere") return TestTrimPreview(null, int.Parse(args[1]));
		if (args[0] == "pages") return TestPages();
#endif
		if (args[0] == "sweep") return Sweep.Run((args.Length > 1) ? int.Parse(args[1]) : 12);
		try
		{
#if !OLD
			using var watch = new ModelMemoryWatch(log: Console.WriteLine);
#endif
			Run(args, hash);
		}
		catch (Exception e)
		{
			Console.WriteLine("STOPPED: " + e.GetType().Name + ": " + e.Message);
			if (args.Contains("trace=1")) Console.WriteLine(e);
		}
#if !OLD
		if (MemoryBudget.Swapping) Console.WriteLine("(did not fit into the RAM, page file used)");
#endif
		Console.WriteLine($"all: {total:0.0} s, peak {Math.Max(peakAll, peak) / 1048576.0:N0} MB");
		return 0;
	}

	private static void Run(string[] args, bool hash)
	{
		// runs=1: every model takes the way of the very large ones (not in old builds of the mod).
		if (args.Contains("runs=1"))
			typeof(VoxelsStorage).GetField("RunBlocksFrom", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).SetValue(null, 1L);
		GeneratedShape shape;
		if (args[0] == "mesh")
		{
			ObjMesh mesh = Step("parse", () => MeshImporter.Parse(args[1], out _, null));
			VoxelizeSettings set = new VoxelizeSettings { Resolution = int.Parse(args[2]), FillInterior = !args.Contains("fill=0") };
			Func<string> status = null;
			shape = Step("voxelize", () => Voxelizer.Voxelize(mesh, set, out status, Console.WriteLine));
			Console.WriteLine(status?.Invoke());
			mesh = null;
			if (shape == null) return;
		}
		else
		{
			IShapeGenerator gen = typeof(Program).Assembly.GetTypes().Where(x => typeof(IShapeGenerator).IsAssignableFrom(x) && !x.IsAbstract)
				.Select(x => (IShapeGenerator)Activator.CreateInstance(x)).First(g => g.Name.Replace(" ", "").Equals(args[1], StringComparison.OrdinalIgnoreCase));
			Dictionary<string, object> p = gen.Parameters.ToDictionary(x => x.Id, x => x.Default);
			foreach (string a in args.Skip(2).Where(a => !a.StartsWith("hash=") && !a.StartsWith("trace=") && !a.StartsWith("runs=") && !a.StartsWith("holo=") && !a.StartsWith("plain=")))
			{
				string[] kv = a.Split('=');
				p[kv[0]] = bool.TryParse(kv[1], out bool b) ? b : int.TryParse(kv[1], out int n) ? n : kv[1];
			}
			shape = Step("generate", () => gen.Generate(p));
		}
		long solid = Step("count", () => shape.CountSolid());
		Console.WriteLine($"             {solid:N0} voxels");
		VoxelsStorage st = Step("storage", () => VoxelArrayConverter.FromShape(shape, "t"));
		Step("blocks", () => st.GetBlockCount());
		int ops = Step("operations", () => ChiselConveyor.CountChiselOperations(st));
		ModelPreview.SurfaceModel s = Step("surface", () => ModelPreview.GetSurface(st));
		if (args.Contains("holo=1"))
		{
			HologramMesh h = Step("hologram", () => HologramMesh.Build(st, new WorkProgress(), 134_217_728, () => false));
			Console.WriteLine($"             {h?.Quads.Length:N0} faces, cells of {h?.CellSize}");
		}
		Step("picture", () => { using var img = ModelPreview.Render3D(s, 280, ModelDefaults.Yaw, ModelDefaults.Pitch, null); return 0; });
		Console.WriteLine($"             {st.GetBlockCount():N0} blocks, {ops:N0} operations, {s.Count:N0} surface voxels");
		string file = Path.Combine(Path.GetTempPath(), "bigmodel-" + Environment.ProcessId + ".acm");
		try
		{
			Step("save", () => { CompactModelFile.Write(file, shape, shape.BlockAligned); return 0; });
			string previewStats = hash ? ListFingerprint(st) : null;
			Console.WriteLine($"             file {new FileInfo(file).Length:N0} bytes");
			if (hash)
			{
				Console.WriteLine("HASH file    " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))[..16]);
				Console.WriteLine("HASH voxels  " + st.Source.VoxelHash(0, 0, 0).ToString("x16"));
				Console.WriteLine("HASH blocks  " + Blocks(st.GetVoxelBlocksReadOnly()));
				Console.WriteLine("HASH surface " + Surface(s));
				Console.WriteLine("HASH numbers " + solid + " " + ops + " " + st.GetBlockCount() + " " + st.GetModelDimensions() + " " + st.GetTotalVoxelCount() + " " + string.Join(",", st.UsedPaletteIndices));
			}
			shape = null;
			st = null;
			s = null;
			if (!plain) GC.Collect();
			VoxelsStorage again = Step("load", () => VoxelsStorage.FromPath(file));
			Step("blocks", () => again.GetBlockCount());
			if (hash) Console.WriteLine("HASH loaded  " + Blocks(again.GetVoxelBlocksReadOnly()));
			if (hash && previewStats != ListFingerprint(again))
				throw new InvalidDataException("Saved model statistics or thumbnail differ from the preview");
		}
		finally
		{
			File.Delete(file);
		}
	}

#if !OLD
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static WeakReference[] MakePreview(string file, int resolution)
	{
		GeneratedShape shape;
		ObjMesh mesh = null;
		if (file == null) shape = new SphereGenerator().Generate(new() { ["radius"] = resolution });
		else
		{
			mesh = MeshImporter.Parse(file, out var error);
			if (mesh == null) throw new InvalidDataException(error);
			shape = Voxelizer.Voxelize(mesh, new VoxelizeSettings { Resolution = resolution }, out var status);
			if (shape == null) throw new InvalidDataException(status?.Invoke());
		}
		var storage = VoxelArrayConverter.FromShape(shape);
		Console.WriteLine($"Source {storage.Source.Cells.Length} cells, blocks {storage.GetVoxelBlocksReadOnly().GetType().Name}");
		var surface = ModelPreview.GetSurface(storage);
		using var image = ModelPreview.Render3D(surface, 300, ModelDefaults.Yaw, ModelDefaults.Pitch, null);
		Console.WriteLine($"Preview {resolution}, {surface.Count:N0} surface voxels");
		PrintMemory("preview");
		// Test only: finish any collection that started while the model was live.
		if (Environment.GetEnvironmentVariable("AC_SETTLE") == "1") GC.Collect();
		var preview = new ModelBrowserDialog.GeneratorPreview { Shape = shape, Storage = storage };
		var refs = new[] { new WeakReference(shape), new WeakReference(storage), new WeakReference(surface),
			new WeakReference(mesh), new WeakReference(storage.Source), new WeakReference(storage.Source.Cells),
			new WeakReference(storage.GetVoxelBlocksReadOnly()) };
		preview.Release();
		if (preview.Shape != null || preview.Storage != null) throw new Exception("Preview references retained");
		// A save can still be reading the source and a renderer can still own this level.
		if (file == null)
		{
			string before = Level(surface);
			ulong voxels = SampleCells(storage.Source);
			GC.Collect();
			GC.WaitForPendingFinalizers();
			if (before != Level(surface) || voxels != SampleCells(storage.Source))
				throw new Exception("Live model changed after preview release");
		}
		return refs;
	}

	private static ulong SampleCells(SourceVoxels source)
	{
		Span<ushort> idx = stackalloc ushort[4096];
		Span<byte> col = stackalloc byte[4096];
		ulong sum = 0;
		for (int i = 0; i < source.Cells.Length; i += Math.Max(1, source.Cells.Length / 1024))
		{
			int n = SourceVoxels.Expand(source.Cells[i], idx, col);
			for (int j = 0; j < n; j++) sum = Mix(sum ^ ((ulong)idx[j] << 8) ^ col[j]);
		}
		return sum;
	}

	private static void PrintMemory(string label)
	{
		using var p = Process.GetCurrentProcess();
		var m = GC.GetGCMemoryInfo();
		Console.WriteLine($"{label}: fragmented {m.FragmentedBytes >> 20} MiB, private {p.PrivateMemorySize64 >> 20} MiB, working set {p.WorkingSet64 >> 20} MiB, committed {m.TotalCommittedBytes >> 20} MiB, managed {GC.GetTotalMemory(false) >> 20} MiB");
	}

	private static int TestTrimPreview(string file, int resolution)
	{
		// Optional stress test. Stop early to preserve desktop headroom. A custom
		// probe keeps the benchmark from requesting a page file expansion.
		using var stop = new CancellationTokenSource();
		MemoryBudget.State Probe()
		{
			var state = MemoryBudget.Now();
			if (state.RamFree < (3L << 30) || state.CurrentCommitFree < (3L << 30)) stop.Cancel();
			return state;
		}
		using var watch = Environment.GetEnvironmentVariable("AC_WATCH") == "1"
			? new ModelMemoryWatch(probe: Probe, log: Console.WriteLine, superseded: stop.Token) : null;
		var sw = Stopwatch.StartNew();
		WeakReference[] refs;
		try { refs = MakePreview(file, resolution); }
		catch (Exception) when (stop.IsCancellationRequested)
		{
			PrintMemory("Stopped for desktop headroom");
			return 2;
		}
		Console.WriteLine($"Preview {sw.Elapsed.TotalSeconds:F2} s, peak private {peak>>20} MiB, managed allocations {GC.GetTotalAllocatedBytes(true)>>20} MiB");
		PrintMemory("released");
		int before = GC.CollectionCount(2);
		MemoryRelease.RequestBackgroundCollection(recheck =>
		{
			Console.WriteLine("Gen2 busy, checking once after 1.5 s");
			Thread.Sleep(1500);
			recheck();
		});
		var names = new[] { "shape", "storage", "surface", "mesh", "source", "cells", "blocks" };
		if (!SpinWait.SpinUntil(() => refs.All(r => !r.IsAlive), 10000))
		{
			PrintMemory($"Still alive, Gen2 delta {GC.CollectionCount(2) - before}");
			throw new Exception("Still alive: " + string.Join(", ", names.Where((_, i) => refs[i].IsAlive)));
		}
		GC.WaitForPendingFinalizers();
		if (!SpinWait.SpinUntil(() => ModelPage<ushort>.Allocated == 0 && ModelPage<ulong>.Allocated == 0 && ModelPage<byte>.Allocated == 0, 10000))
			throw new Exception($"Pages still held: {ModelPage<byte>.Allocated} + {ModelPage<ushort>.Allocated} + {ModelPage<ulong>.Allocated}");
		Thread.Sleep(1000);
		Console.WriteLine($"Peak working set {Process.GetCurrentProcess().PeakWorkingSet64 >> 20} MiB, all native model pages released");
		PrintMemory($"after one background request, Gen2 delta {GC.CollectionCount(2) - before}");
		Console.WriteLine("OK collected: " + string.Join(", ", names.Where(n => file != null || n != "mesh")));
		return 0;
	}

	private static int TestPages()
	{
		var writer = new CellPages.Writer<ulong>();
		var words = new ulong[64];
		words[0] = 1;
		var blocks = Enumerable.Range(0, 600).Select(_ => VoxelBlockData.FromBits(words, 1, 2, writer)).ToArray();
		var block = blocks[100];
		if (block.Bits.Array != null) throw new Exception("Expected a shared page");
		var copy = block.Clone();
		block.RemoveVoxel(0, 0, 0);
		block.AddVoxel(1, 1, 1, 3);
		if (block.VoxelCount != 1 || block.ColourAt(273) != 3 || block.ColourAt(0) != 0 ||
			copy.ColourAt(0) != 2 || blocks[101].ColourAt(0) != 2)
			throw new Exception("Page changed during an edit");

		var contents = new CellPages.Writer<ulong>();
		var cache = new BitsCache();
		byte[] colours = new byte[4096];
		var listed = new List<SourceVoxels.Cell>();
		foreach (int size in new[] { 1, 2, 3, 4, 5, 16, 17, 256 })
		{
			Array.Fill(words, 0x7777777777777777UL);
			for (int i = 0; i < colours.Length; i++) colours[i] = (byte)((i - i / 4) % size);
			for (int k = 0; k < 40; k++)
			{
				var original = VoxelBlockData.FromCell(words, 3072, colours, writer, contents);
				var clone = original.Clone();
				listed.Add(SourceVoxels.NewManyColours(k, size, 0, words, 3072, colours, cache));
				for (int i = 0; i < 4096; i++)
				{
					byte expected = i % 4 == 3 ? (byte)0 : colours[i];
					if (original.ColourAt(i) != expected || clone.ColourAt(i) != expected)
						throw new Exception($"Packed colour mismatch for {size} colours");
				}
				original.SetColour(0, 254);
				original.Add(3, 250);
				if (original.ColourAt(0) != 254 || original.ColourAt(3) != 250 || clone.ColourAt(0) != 0 || clone.Has(3))
					throw new Exception("Packed colour edit affected a clone");
			}
		}
		var remap = new SourceVoxels { Cells = listed.ToArray(), Count = listed.Count * 3072L };
		remap.Remap(Enumerable.Range(0, 256).Select(i => (byte)(255 - i)).ToArray());
		GC.Collect();
		GC.WaitForPendingFinalizers();
		for (int i = 0; i < listed.Count; i++)
			for (int j = 0; j < 4096; j++)
				if (SourceVoxels.ColourAt(remap.Cells[i], j) != (j % 4 == 3 ? 0 : 255 - SourceVoxels.ColourAt(listed[i], j)))
					throw new Exception("Remapping shared colours failed");
		Console.WriteLine("OK colour pages, palette growth, cloning and remapping");

		var shape = new SphereGenerator().Generate(new() { ["radius"] = 260 });
		var storage = VoxelArrayConverter.FromShape(shape);
		var surface = ModelPreview.GetSurface(storage);
		for (int level = 0; level <= 4; level++)
		{
			var m = ModelPreview.GetLod(surface, level);
			int x = m.MinX - 16, y = m.MinY - 16, z = m.MinZ - 16;
			using var packed = GpuModelView.Pack(m, x, y, z);
			GC.Collect();
			GC.WaitForPendingFinalizers();
			var data = packed.Data;
			if (data.Length != m.Count * (level == 0 ? 4 : 8)) throw new Exception("Wrong GPU buffer size");
			for (int i = 0; i < m.Count; i++)
			{
				int p = i * packed.Stride;
				if (data[p] != m.GetX(i) - x || data[p + 1] != m.GetY(i) - y || data[p + 2] != m.GetZ(i) - z ||
					data[p + 3] != (m.Mat[i] | ((m.Faces[i] & 63) << 8))) throw new Exception("Wrong GPU point");
				if (level == 0) continue;
				for (int j = 0; j < 6; j++)
					if ((byte)(data[p + 4 + j / 2] >> ((j & 1) * 8)) != m.FaceMat[i * 6 + j])
						throw new Exception("Wrong GPU face");
				if (data[p + 7] != 0) throw new Exception("Uninitialized padding");
			}
			packed.Dispose();
			if (!packed.Data.IsEmpty) throw new Exception("GPU staging data retained");
		}
		Console.WriteLine("OK page editing and all five GPU buffer levels");
		return 0;
	}

	private static int TestBrowserClose()
	{
		var callbacks = new List<Action<float>>();
		var removed = new List<long>();
		var generator = new ModelBrowserDialog.GeneratorPreview { Signature = "sphere", Computing = true };
		var art = new ModelBrowserDialog.GeneratorPreview { Signature = "image", Shape = GeneratedShape.Empty(8, 8, 8) };
		generator.Parameters["radius"] = 512;
		art.Parameters["file"] = "image.png";
		var preview = generator.Generation;
		CancellationToken token = default;
		Action complete = null;
		int releases = 0;
		using var lifetime = new BrowserPreviewLifetime((callback, ms) =>
		{
			if (ms != 5000) throw new Exception("Wrong grace period");
			callbacks.Add(callback);
			return callbacks.Count;
		}, removed.Add, () =>
		{
			releases++;
			generator.Release();
			art.Release();
		});
		preview.Replace((t, done) => { token = t; complete = done; });
		lifetime.Open(0);
		lifetime.Close(100);
		lifetime.Open(5099);
		if (!generator.Computing || generator.Signature != "sphere" || art.Shape == null)
			throw new Exception("Preview lost during grace period");
		if (releases != 0 || token.IsCancellationRequested || !removed.SequenceEqual(new long[] { 1 }))
			throw new Exception("Early reopen dropped a preview");
		lifetime.Close(6000);
		callbacks[0](5);
		if (releases != 0 || token.IsCancellationRequested) throw new Exception("Stale callback");
		callbacks[1](5);
		lifetime.Close(11001);
		callbacks[1](5);
		if (releases != 1 || !token.IsCancellationRequested || !lifetime.Expired)
			throw new Exception("Preview was not cancelled exactly once");
		if (generator.Computing || generator.Signature != null || art.Shape != null || art.Signature != null ||
			(int)generator.Parameters["radius"] != 512 || (string)art.Parameters["file"] != "image.png")
			throw new Exception("Expected parameters only after expiry");
		using (var watch = new ModelMemoryWatch(superseded: token))
		{
			try
			{
				PixelArtCore.MedianCut(new List<int> { 0, 0xffffff }, 2);
				throw new Exception("Pixel art ignored cancellation");
			}
			catch (OperationCanceledException) { }
			try
			{
				GeneratorTools.CountRows(0, 0, 1, 1, (_, _, _) => { });
				throw new Exception("Generator ignored cancellation");
			}
			catch (OperationCanceledException) { }
		}
		lifetime.Open(12000);
		bool rebuilt = false;
		preview.Replace((t, done) => { rebuilt = !t.IsCancellationRequested; done(); });
		complete();
		if (!rebuilt || lifetime.Closed || releases != 1)
			throw new Exception("Expected rebuild after cancellation");
		lifetime.Close(13000);
		lifetime.Open(18000); // game tick was late
		callbacks[2](5);
		if (releases != 2) throw new Exception("Late tick released the new preview");
		lifetime.Close(20000);
		lifetime.Dispose();
		callbacks[3](5);
		if (releases != 2 || !removed.SequenceEqual(new long[] { 1, 3, 4 }))
			throw new Exception("Leaked callback at world exit");
		var ticks = new Queue<Action<float>>();
		using var cleanup = new BrowserPreviewLifetime((cb, ms) => { ticks.Enqueue(cb); return 1; }, _ => {}, () => {});
		int collections = 0;
		preview.Replace((t, done) => complete = done);
		cleanup.Close(0);
		ticks.Dequeue()(5);
		preview.Cancel();
		cleanup.AfterRelease(() => collections++, preview, art.Render);
		if (ticks.Count != 0) throw new Exception("Cleanup before worker finished");
		complete();
		if (collections != 0 || ticks.Count != 1) throw new Exception("Expected one deferred request");
		ticks.Dequeue()(0);
		cleanup.Open(6000);
		cleanup.Close(7000);
		ticks.Dequeue()(5);
		cleanup.AfterRelease(() => collections++, preview);
		cleanup.DeferWhileClosed(() => collections++);
		cleanup.Open(13000);
		ticks.Dequeue()(0);
		ticks.Dequeue()(0);
		if (collections != 1) throw new Exception("Cleanup after reopen");
		Console.WriteLine("OK browser: 4999 ms reuse, 5000 ms expiry, cancellation, rebuild, stale ticks and disposal");
		return 0;
	}

	// One process per measurement. A zero delay measures a completed voxelization.
	private static int MeshMemory(string file, int resolution, int cancelMs)
	{
		var mesh = MeshImporter.Parse(file, out var error) ?? throw new InvalidDataException(error);
		using var stop = new CancellationTokenSource();
		using var watch = new ModelMemoryWatch(superseded: stop.Token);
		var settings = new VoxelizeSettings { Resolution = resolution, FillInterior = false };
		var allocated = GC.GetTotalAllocatedBytes(true);
		var pause = GC.GetTotalPauseDuration();
		var sw = Stopwatch.StartNew();
		if (cancelMs > 0) stop.CancelAfter(cancelMs);
		try
		{
			var shape = watch.Run(() => Voxelizer.Voxelize(mesh, settings, out _, Console.WriteLine), _ => {});
			if (shape == null || cancelMs > 0) throw new Exception("Unexpected import result");
		}
		catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
		Console.WriteLine($"elapsed {sw.ElapsedMilliseconds} ms, GC {(GC.GetTotalPauseDuration()-pause).TotalMilliseconds:F0} ms, allocated {(GC.GetTotalAllocatedBytes(true)-allocated)>>20} MiB, peak {peak>>20} MiB, private {Private>>20} MiB");
		MemoryRelease.RequestBackgroundCollection();
		Thread.Sleep(1500);
		PrintMemory($"fragmented {GC.GetGCMemoryInfo().FragmentedBytes>>20} MiB");
		return 0;
	}

	private static int TestImportCancellation(string file)
	{
		var queue = new LatestModelJob();
		using var started = new ManualResetEventSlim();
		Action release = null;
		System.Threading.Tasks.Task work = null;
		bool cancelled = false;
		int last = 0;
		queue.Replace((token, finish) =>
		{
			release = finish;
			work = System.Threading.Tasks.Task.Run(() =>
			{
				using var watch = new ModelMemoryWatch(superseded: token);
				try
				{
					watch.Run(() =>
					{
						var mesh = MeshImporter.Parse(file, out var error);
						if (mesh == null) throw new InvalidDataException(error);
						started.Set();
						return Voxelizer.Voxelize(mesh, new VoxelizeSettings { Resolution = 4096, FillInterior = true }, out _);
					}, _ => { });
				}
				catch (OperationCanceledException) when (token.IsCancellationRequested) { cancelled = true; }
			});
		});
		if (!started.Wait(10000)) throw new TimeoutException();
		Thread.Sleep(200);
		var elapsed = Stopwatch.StartNew();
		foreach (int resolution in new[] { 3072, 2048, 512 })
		{
			queue.Replace((token, finish) =>
			{
				if (resolution != 512 || !cancelled || last != 0) throw new InvalidOperationException("Overlapping imports");
				using var watch = new ModelMemoryWatch(superseded: token);
				var mesh = MeshImporter.Parse(file, out _);
				var shape = Voxelizer.Voxelize(mesh, new VoxelizeSettings { Resolution = resolution, FillInterior = true }, out _);
				if (shape == null || shape.IsEmpty) throw new InvalidOperationException("Missing latest import");
				last = resolution;
				finish();
			});
		}
		if (last != 0 || !work.Wait(5000) || !cancelled) throw new InvalidOperationException("Old import still running");
		Console.WriteLine($"4096 cancelled in {elapsed.ElapsedMilliseconds} ms");
		release();
		if (last != 512) throw new InvalidOperationException("Latest import skipped");
		Console.WriteLine("OK only 512 ran after cancellation");
		return 0;
	}

	private static int TestCards(string image)
	{
		var root = Directory.CreateTempSubdirectory("AutoChisel-cards-");
		typeof(ModPaths).GetField("_root", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).SetValue(null, root.FullName);
		File.Copy(image, Path.Combine(GeneratorAssets.FolderPath("images"), Path.GetFileName(image)));
		var pixel = new PixelArtGenerator().Generate(new Dictionary<string, object>
		{
			["file"] = Path.GetFileName(image), ["block_palette"] = "@image", ["max_size"] = 49
		});
		if (pixel.IsEmpty || !pixel.BlockAligned) throw new InvalidOperationException("Missing pixel art");
		string vox = Path.Combine(root.FullName, "picture.vox");
		string converted = Path.Combine(root.FullName, "picture.acm");
		VoxFileWriter.WriteAuto(vox, pixel, pixel.BlockAligned);
		var conversion = ModelConvert.VoxToCompact(vox, converted, null, true);
		if (ListFingerprint(conversion.CardSource()) != ListFingerprint(VoxelsStorage.FromPath(converted)))
			throw new InvalidDataException("Converted card differs");
		Console.WriteLine("OK converted card from source");
		var dense = GeneratedShape.Empty(55, 39, 31);
		dense.BlockAligned = true;
		dense.Voxels[15, 7, 5] = 1;
		dense.Voxels[17, 7, 5] = 1;
		var offset = GeneratedShape.Sparse();
		offset.FillBox(7, 11, 6, 57, 92, 37, 1);
		foreach (var shape in new[] { pixel, dense, offset })
		{
			var weak = TestCard(shape, Path.Combine(root.FullName, Guid.NewGuid() + ".acm"));
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			if (weak.IsAlive) throw new InvalidOperationException("Storage retained");
			Console.WriteLine("OK card + released storage, aligned=" + shape.BlockAligned);
		}
		root.Delete(true);
		return 0;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	private static WeakReference TestCard(GeneratedShape shape, string path)
	{
		var st = VoxelArrayConverter.FromShape(shape);
		CompactModelFile.Write(path, shape, shape.BlockAligned);
		var info = new FileInfo(path);
		var key = PreviewCache.ModelKey(new ModelInfo { FileName = info.Name, MtimeTicks = info.LastWriteTimeUtc.Ticks, FileSize = info.Length });
		using var card = ModelBrowserDialog.MeasureCard(st, null, key + "|0", key + "|0|view2", true, default);
		using var thumb = PreviewCache.LoadThumb(key + "|0|view2");
		var again = VoxelsStorage.FromPath(path);
		if (card.Failed || thumb == null || !PreviewCache.TryGetStats(key + "|0", out var saved) ||
			saved.ChiselOps != ChiselConveyor.CountChiselOperations(again) || saved.BlockCount != again.OriginalBlockCount ||
			saved.TotalVoxels != again.GetTotalVoxelCount() || ListFingerprint(st) != ListFingerprint(again) ||
			Blocks(st.GetVoxelBlocksReadOnly()) != Blocks(again.GetVoxelBlocksReadOnly()))
			throw new InvalidDataException("Card and file differ: " + path);
		ModelPreview.Forget(st);
		return new WeakReference(st);
	}
#endif

	private static string ListFingerprint(VoxelsStorage st)
	{
		using var thumb = ModelPreview.RenderFlat(ModelPreview.GetSurface(st), 100, null);
		thumb.Flush();
		byte[] pixels = new byte[thumb.Height * thumb.Stride];
		Marshal.Copy(thumb.DataPtr, pixels, 0, pixels.Length);
		return $"{st.GetTotalVoxelCount()} {st.OriginalBlockCount} {ChiselConveyor.CountChiselOperations(st, null)} " +
			$"{st.GetModelDimensions()} {st.IsColored} {string.Join(",", st.UsedPaletteIndices)} {Convert.ToHexString(SHA256.HashData(pixels))}";
	}

	private static class ModelDefaults
	{
		public const double Yaw = Math.PI + Math.PI / 6.0, Pitch = -Math.PI / 9.0;
	}

	internal static string Blocks(IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks)
	{
		ulong sum = 0;
		foreach (var kv in blocks)
		{
			ulong h = Mix(((ulong)(uint)kv.Key.X << 42) ^ ((ulong)(uint)kv.Key.Y << 21) ^ (uint)kv.Key.Z);
			for (int k = 0; k < 64; k++) h = Mix(h ^ kv.Value.Bits[k]);
			if (kv.Value.IsOneColour(out byte c)) h = Mix(h ^ c);
			else for (int i = 0; i < 4096; i++) h = Mix(h ^ kv.Value.ColourAt(i));
			sum += h;
		}
		return blocks.Count + " " + sum.ToString("x16");
	}

	internal static string Surface(ModelPreview.SurfaceModel s)
	{
		ulong sum = 0;
		for (int i = 0; i < s.Count; i++)
			sum += Mix(((ulong)(uint)s.GetX(i) << 42) ^ ((ulong)(uint)s.GetY(i) << 21) ^ (uint)s.GetZ(i) ^ ((ulong)s.Mat[i] << 56) ^ ((ulong)s.Faces[i] << 50));
		return s.Count + " " + sum.ToString("x16");
	}

	/// <summary>Everything about the points of a surface level.</summary>
	internal static string Level(ModelPreview.SurfaceModel s)
	{
		ulong sum = 0;
		for (int i = 0; i < s.Count; i++)
		{
			ulong h = Mix(((ulong)(uint)s.GetX(i) << 42) ^ ((ulong)(uint)s.GetY(i) << 21) ^ (uint)s.GetZ(i) ^ ((ulong)s.Mat[i] << 56) ^ ((ulong)s.Faces[i] << 50));
			for (int k = 0; s.CellSize > 1 && k < 8; k++) h = Mix(h ^ s.OctantFaces[i * 8 + k]);
			for (int k = 0; s.CellSize > 1 && k < 6; k++) h = Mix(h ^ s.FaceMat[i * 6 + k]);
			sum += h;
		}
		return $"{s.CellSize} {s.Count} {sum:x} {s.MinX},{s.MinY},{s.MinZ},{s.MaxX},{s.MaxY},{s.MaxZ}";
	}

	internal static ulong Mix(ulong h)
	{
		h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
		h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
		return h ^ (h >> 31);
	}
}
