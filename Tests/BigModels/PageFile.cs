using System;
using System.IO;
using System.Runtime.InteropServices;
using AutomaticChiselling;

namespace BigModels;

/// <summary>
/// memory                     what the mod takes for free memory on this computer, and the rules about page files
/// memory &lt;GB&gt; &lt;seconds&gt;   leaves only so much free RAM for a while: to see how a model in the page file does
/// </summary>
internal static class PageFile
{
	private const double GB = 1073741824.0;

	// Explicit opt-in only. This can grow the live Windows page file. No pages are touched.
	public static int Preflight()
	{
		var state = MemoryBudget.Now();
		if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess || !state.SystemManaged ||
			state.CurrentCommitFree is not double free || free < 8 * GB || state.RamFree < 8 * GB ||
			state.All < free + 2 * GB) return 2;
		using var watch = new ModelMemoryWatch(log: Console.WriteLine);
		try { watch.Prepare(free + GB); }
		catch (InvalidOperationException e) { Console.WriteLine(e.Message); return 1; }
		for (int i = 1; i <= 15; i++)
		{
			System.Threading.Thread.Sleep(1000);
			Console.WriteLine($"{i} s, limit {MemoryBudget.Now().CommitLimit / 1048576:F0} MiB");
		}
		return 0;
	}

	[DllImport("kernel32.dll")]
	private static extern IntPtr VirtualAlloc(IntPtr at, nuint size, uint type, uint protect);

	[DllImport("kernel32.dll")]
	private static extern bool VirtualLock(IntPtr at, nuint size);

	[DllImport("kernel32.dll")]
	private static extern bool SetProcessWorkingSetSize(IntPtr process, nuint min, nuint max);

	/// <summary>Takes RAM away from everyone (locked, so it can't be paged out) until only so much is free.</summary>
	private static unsafe void Hold(double leave, int seconds)
	{
		double take = MemoryBudget.Now().RamFree - leave * GB;
		const int Piece = 64 << 20;
		int n = (int)Math.Max(0, take / Piece);
		SetProcessWorkingSetSize(-1, (nuint)n * Piece + (200u << 20), (nuint)n * Piece + (400u << 20));
		int held = 0;
		for (int i = 0; i < n; i++)
		{
			IntPtr p = VirtualAlloc(0, Piece, 0x3000, 4);
			if (p == 0) break;
			new Span<byte>((void*)p, Piece).Fill(1);
			if (VirtualLock(p, Piece)) held++;
		}
		Console.WriteLine($"holding {held * (double)Piece / GB:0.0} GB, free RAM {MemoryBudget.Now().RamFree / GB:0.0} GB");
		System.Threading.Thread.Sleep(seconds * 1000);
	}

	public static int Run(string[] args)
	{
		if (args.Length > 2)
		{
			Hold(double.Parse(args[1]), int.Parse(args[2]));
			return 0;
		}
		MemoryBudget.State s = MemoryBudget.Now();
		Console.WriteLine($"RAM {s.Ram / GB:0.0}, free {s.RamFree / GB:0.0}, with the page file {s.Promise / GB:0.0}; for a model: {s.Fast / GB:0.0} fast, {s.All / GB:0.0} altogether (GB)");
		int bad = 0;
		void Is(string what, double got, double want)
		{
			bool ok = Math.Abs(got - want) < 0.01;
			bad += ok ? 0 : 1;
			Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {got:0.00}");
		}
		(double, double) Drive(char c) => c == 'C' ? (1000 * GB, 600 * GB) : c == 'D' ? (200 * GB, 30 * GB) : (100 * GB, 5 * GB);
		double Grow(double ram, double now, params string[] lines) => MemoryBudget.Growth(lines, new[] { @"\??\D:\pagefile.sys" }, ram * GB, now * GB, Drive) / GB;
		Is("system-managed, drive by the system (D: an eighth of 200, 30 free)", Grow(32, 9, @"?:\pagefile.sys"), 16);
		Is("system-managed on C", Grow(32, 9, @"C:\pagefile.sys 0 0"), 87);
		Is("system-managed on C, little RAM", Grow(1, 1, @"C:\pagefile.sys"), 3);
		Is("fixed limit 8 GB", Grow(32, 2, @"c:\pagefile.sys 1024 8192"), 6);
		Is("fixed limit reached", Grow(32, 8, @"c:\pagefile.sys 8192 8192"), 0);
		Is("two files", Grow(32, 2, @"C:\pagefile.sys 1024 8192", @"D:\pagefile.sys 1024 4096"), 10);
		Is("drive nearly full", Grow(32, 2, @"E:\pagefile.sys 1024 99999"), 0);
		Is("no page file", Grow(32, 0), 0);
		Is("automatic drive", MemoryBudget.IsManaged(new[] { @"?:\pagefile.sys" }) ? 1 : 0, 1);
		Is("automatic size", MemoryBudget.IsManaged(new[] { @"C:\pagefile.sys 0 0" }) ? 1 : 0, 1);
		Is("manual maximum", MemoryBudget.IsManaged(new[] { @"C:\pagefile.sys 1024 8192" }) ? 1 : 0, 0);
		Is("disabled", MemoryBudget.IsManaged(Array.Empty<string>()) ? 1 : 0, 0);
		MemoryBudget.State l = default;
		MemoryBudget.Linux(new[] { "MemTotal:       32000000 kB", "MemFree:  1 kB", "MemAvailable:   16000000 kB", "SwapFree:        8000000 kB", "HugePages_Total:       0" }, ref l);
		Is("linux, GB for all", l.Promise / GB, 24000000.0 / 1048576);
		MemoryBudget.State a = new MemoryBudget.State { Ram = 32 * GB, RamFree = 10 * GB, Promise = 100 * GB };
		Is("model, much page file", a.All / GB, 40.5);
		a.PagedOut = 20 * GB;
		Is("model, 20 GB paged out", a.All / GB, 20.5);
		a.Promise = 12 * GB;
		Is("model, page file nearly used up", a.All / GB, 9.8);
		a.Promise = 2 * GB;
		Is("commit limit below available RAM", a.Fast / GB, 0.8);
		var first = new MemoryBudget.Job();
		MemoryBudget.Begin(first);
		System.Threading.Tasks.Task.Run(MemoryBudget.NoteSwapping).Wait();
		MemoryBudget.Begin(new MemoryBudget.Job());
		Is("independent warnings", first.MayPage && !MemoryBudget.Swapping ? 1 : 0, 1);
		if (s.All > s.Fast + 4 * GB)
		{
			// Only ask for an estimate, without reserving or touching this memory.
			GeneratorTools.CheckBytes((s.Fast + s.All) / 2);
			Is("estimate beyond RAM warns", MemoryBudget.Swapping ? 1 : 0, 1);
		}
		bool refused = false;
		try { GeneratorTools.CheckBytes(double.MaxValue); }
		catch (InvalidOperationException) { refused = true; }
		Is("impossible estimate refused", refused ? 1 : 0, 1);
		var low = new MemoryBudget.State { Ram = 32 * GB, RamFree = 0.3 * GB, Promise = 0.3 * GB };
		var high = low;
		high.Promise = 8 * GB;
		Is("low RAM with swap left", ModelMemoryWatch.Critical(high) ? 1 : 0, 0);
		high.CurrentCommitFree = 0.2 * GB;
		Is("page file growth delayed", ModelMemoryWatch.Critical(high) ? 1 : 0, 1);
		Is("low RAM without swap", ModelMemoryWatch.Critical(low) ? 1 : 0, 1);
		var auto = high;
		auto.SystemManaged = true;
		auto.Promise = 100 * GB;
		auto.CurrentCommitFree = 678L << 20;
		Is("automatic budget exceeds one extra RAM", auto.All / GB, 99);
		Is("last import at 678 MiB continues", ModelMemoryWatch.Critical(auto, true) ? 1 : 0, 0);
		Is("no prediction bypass without monitor", GeneratorTools.FitsEstimateOrMonitored(110 * GB, auto) ? 1 : 0, 0);
		var simulated = auto;
		simulated.CurrentCommitFree = 22 * GB;
		simulated.CommitLimit = 41 * GB;
		int attempts = 0;
		long requested = 0;
		int GrowFile(long bytes)
		{
			attempts++;
			requested = bytes;
			simulated.CommitLimit += 32 * GB;
			simulated.CurrentCommitFree += 32 * GB;
			return 0;
		}
		using (var watch = new ModelMemoryWatch(() => simulated, allocate: GrowFile))
		{
			Is("manual estimate binding", GeneratorTools.FitsEstimateOrMonitored(110 * GB, high) ? 1 : 0, 0);
			Is("small estimate", GeneratorTools.FitsEstimateOrMonitored(20 * GB, simulated) ? 1 : 0, 1);
			Is("no probe for enough existing headroom", attempts, 0);
			var before = simulated;
			AutomaticChiselling.Parallel.For(0, 16, _ => GeneratorTools.FitsEstimateOrMonitored(50 * GB, before));
			Is("single concurrent preflight", attempts, 1);
			Is("full estimate plus reserve, 64-bit", requested / GB, 51);
		}
		simulated.CurrentCommitFree = 22 * GB;
		bool Test(long needGB, int error) => CommitProbe.Prepare(needGB * GB, () => simulated, _ => error, null, out _);
		Is("Windows refused", Test(50, 1455) ? 1 : 0, 0);
		Is("no increase after release", Test(50, 0) ? 1 : 0, 0);
		Is("impossible estimate", Test(150, 0) ? 1 : 0, 0);
		simulated.CurrentCommitFree = 0.5 * GB;
		Is("skip near exhaustion", CommitProbe.Prepare(50 * GB, () => simulated, GrowFile, null, out _) ? 1 : 0, 0);
		simulated.SystemManaged = false;
		simulated.CurrentCommitFree = 22 * GB;
		Is("fixed or absent page file", CommitProbe.Prepare(50 * GB, () => simulated, GrowFile, null, out _) ? 1 : 0, 0);
		Is("no extra requests", attempts, 1);
		var refill = auto;
		refill.CurrentCommitFree = 1.5 * GB;
		int refills = 0;
		int Refill(long size)
		{
			if (size != 4 * GB) throw new InvalidOperationException("unexpected refill");
			refill.CurrentCommitFree = size;
			refills++;
			return 0;
		}
		Is("refill before pause", CommitProbe.Replenish(refill, () => refill, Refill, null, out var after) ? 1 : 0, 1);
		Is("renewed headroom", after.CurrentCommitFree.Value / GB, 4);
		refill.CurrentCommitFree = 0.4 * GB;
		Is("no duplicate refill", CommitProbe.Replenish(refill, () => refill, Refill, null, out _) ? 1 : 0, 0);
		using (var watch = new ModelMemoryWatch(() => refill, allocate: Refill))
		{
			if (!System.Threading.SpinWait.SpinUntil(() => watch.Paused, 1200)) throw new TimeoutException();
			ModelMemoryWatch.Check();
			Is("second drop recovered during pause", refills, 2);
		}
		refill.SystemManaged = false;
		refill.CurrentCommitFree = 0.4 * GB;
		Is("no refill on fixed file", CommitProbe.Replenish(refill, () => refill, Refill, null, out _) ? 1 : 0, 0);
		auto.CurrentCommitFree = 550L << 20;
		Is("small fluctuations keep pause", ModelMemoryWatch.Critical(auto, true) ? 1 : 0, 1);
		Is("small fluctuations keep running", ModelMemoryWatch.Critical(auto) ? 1 : 0, 0);
		auto.CurrentCommitFree = 480L << 20;
		Is("low actual headroom pauses auto", ModelMemoryWatch.Critical(auto) ? 1 : 0, 1);
		if (OperatingSystem.IsWindows() && s.CurrentCommitFree > 8 * GB)
			Is("real Windows 64-bit commit and release", CommitProbe.AllocateAndRelease(5L << 30), 0);
		int samples = 0;
		using (var watch = new ModelMemoryWatch(() =>
		{
			var state = auto;
			if (System.Threading.Interlocked.Increment(ref samples) >= 4) state.CurrentCommitFree = 6 * GB;
			return state;
		}))
		{
			if (!System.Threading.SpinWait.SpinUntil(() => watch.Paused, 2000)) throw new TimeoutException();
			int completed = 0, early = 0;
			AutomaticChiselling.Parallel.For(0, 32, i =>
			{
				if (watch.Paused) System.Threading.Interlocked.Increment(ref early);
				System.Threading.Interlocked.Increment(ref completed);
			});
			Is("no work during pause", early, 0);
			Is("all workers resume after growth", completed, 32);
		}
		void Interrupt(string label, Action work)
		{
			using var watch = new ModelMemoryWatch(() => low);
			bool cancelled = false;
			try { watch.Run(() => { work(); return true; }, _ => { }); }
			catch (InvalidOperationException e) when (ModelMemoryWatch.Stopped && e.Message == ModelMemoryWatch.Message)
			{
				cancelled = true;
			}
			Is(label, cancelled ? 1 : 0, 1);
		}
		void WaitForStop()
		{
			if (!ModelMemoryWatch.Token.WaitHandle.WaitOne(8000)) throw new TimeoutException();
		}
		Interrupt("parallel cancellation", () => AutomaticChiselling.Parallel.For(0, 8, i =>
		{
			WaitForStop();
			ModelMemoryWatch.Check();
		}));
		string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".acm");
		try
		{
			File.WriteAllText(path, "original");
			var src = new SourceVoxels { Cells = new[] { SourceVoxels.NewUniform(0, 0, 0, 1) }, Count = 4096 };
			Interrupt("save cancellation", () => CompactModelFile.Write(path, src, new byte[256][], false, progress: _ => WaitForStop()));
			Is("original preserved", File.ReadAllText(path) == "original" ? 1 : 0, 1);
			Is("temporary file removed", File.Exists(path + ".tmp") ? 1 : 0, 0);
		}
		finally { File.Delete(path); }
		Is("cancellation cleared", ModelMemoryWatch.Token.CanBeCanceled ? 1 : 0, 0);
		using (var replacement = new System.Threading.CancellationTokenSource())
		using (var watch = new ModelMemoryWatch(() => low, superseded: replacement.Token))
		{
			var job = new MemoryBudget.Job { MayPage = true };
			MemoryBudget.Begin(job);
			Is("paging forecast", job.Status, 1);
			if (!System.Threading.SpinWait.SpinUntil(() => job.Paused, 2000)) throw new TimeoutException();
			Is("paused status", job.Status, 3);
			bool superseded = false;
			try
			{
				replacement.CancelAfter(25);
				watch.Run(() => true, _ => { });
			}
			catch (OperationCanceledException) when (replacement.IsCancellationRequested) { superseded = true; }
			Is("new size interrupts wait without memory warning", superseded ? 1 : 0, 1);
		}
		return bad;
	}
}
