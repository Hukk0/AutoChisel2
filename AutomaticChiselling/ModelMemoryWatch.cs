using System;
using System.Threading;

namespace AutomaticChiselling;

/// <summary>One monitor per model operation. The execution context carries its token to parallel workers.</summary>
internal sealed class ModelMemoryWatch : IDisposable
{
	private static readonly AsyncLocal<ModelMemoryWatch> active = new();
	private readonly CancellationTokenSource stop = new();
	private readonly CancellationToken superseded;
	private readonly CancellationTokenRegistration registration;
	private readonly Func<MemoryBudget.State> read;
	private readonly Timer timer;
	private readonly ManualResetEventSlim ready = new(true);
	private readonly Action<string> log;
	private readonly Func<long, int> allocate;
	private readonly object preparation = new();
	private bool prepared;
	private long deadline;
	internal bool Paused => !ready.IsSet;
	private readonly ModelMemoryWatch previous;
	private int sampling;
	private volatile bool disposed;
	private volatile bool committed;
	private volatile MemoryBudget.Job job;

	internal static void Bind(MemoryBudget.Job job)
	{
		if (active.Value is { } watch) watch.job = job;
	}

	internal static string Message => Lang.L(
		"Calculation stopped because available memory ran low. Free up memory or reduce the model size.",
		"Расчёт остановлен из-за нехватки памяти. Освободите память или уменьшите модель.");

	internal static CancellationToken Token => active.Value?.stop.Token ?? CancellationToken.None;
	internal static ModelMemoryWatch Current => active.Value;
	internal static bool Stopped => active.Value?.stop.IsCancellationRequested == true;
	internal static void Check() => active.Value?.Checkpoint();

	internal void Checkpoint()
	{
		if (Paused && !ready.Wait(5500, stop.Token)) stop.Cancel();
		stop.Token.ThrowIfCancellationRequested();
	}

	// A successful file replacement must still be reported if memory drops after it.
	internal static void Saved()
	{
		if (active.Value is { } watch) watch.committed = true;
	}

	internal ModelMemoryWatch(Func<MemoryBudget.State> probe = null, Action<string> log = null,
		Func<long, int> allocate = null, CancellationToken superseded = default)
	{
		this.superseded = superseded;
		registration = superseded.Register(static source => ((CancellationTokenSource)source).Cancel(), stop);
		this.allocate = allocate ?? (probe == null && OperatingSystem.IsWindows() && Environment.Is64BitProcess ? CommitProbe.AllocateAndRelease : null);
		this.log = log;
		previous = active.Value;
		read = probe ?? MemoryBudget.Now;
		active.Value = this;
		timer = new Timer(Sample, null, 250, 250);
	}

	internal void Prepare(double need)
	{
		lock (preparation)
		{
			if (prepared) return;
			Checkpoint();
			if (!CommitProbe.Prepare(need, read, allocate, log, out var after))
			{
				// An estimate is not a hard limit. If the OS grew only part way, use the
				// same live guard as an unbounded script and replenish as the model grows.
				if (!after.SystemManaged || !double.IsFinite(need) || need > long.MaxValue) throw new InvalidOperationException(Message);
				Report("preflight incomplete", after);
				if (Critical(after))
				{
					Sample(null);
					Checkpoint();
				}
			}
			prepared = true;
		}
	}

	internal static bool Critical(MemoryBudget.State s, bool paused = false)
	{
		// Do not stop on a prediction of how far Windows will grow a managed file.
		// Require a larger recovery before restarting all parallel workers.
		if (s.SystemManaged && s.CurrentCommitFree is double free)
			return free < (paused ? 640L << 20 : 512L << 20);
		// All already excludes the commit reserve. Leave some extra room for workers to unwind.
		double reserve = Math.Clamp(s.Ram * 0.02, 128L << 20, 768L << 20);
		return s.Ram > 0 && (s.All < reserve || s.CurrentCommitFree < 2 * reserve);
	}

	private void Report(string action, MemoryBudget.State s)
	{
		log?.Invoke($"[AutoChisel] Memory {action}: free RAM {s.RamFree / 1048576:F0} MiB, current commit headroom {s.CurrentCommitFree / 1048576:F0} MiB, limit {s.CommitLimit / 1048576:F0} MiB, managed {s.SystemManaged}, estimated budget {s.All / 1048576:F0} MiB");
	}

	private void Sample(object _)
	{
		if (disposed || stop.IsCancellationRequested || Interlocked.Exchange(ref sampling, 1) != 0) return;
		try
		{
			if (CommitProbe.Probing) return;
			MemoryBudget.State state = read();
			if (disposed || stop.IsCancellationRequested) return;
			if (CommitProbe.Probing) return;
			if (job is { } current)
			{
				current.LowRam = state.Ram > 0 && state.RamFree < state.Ram * 0.05;
				if (state.Private > 0) current.Used = new MemoryBudget.Estimate(Math.Max(0, state.Private - current.PrivateAtStart), state.RamFree, state.All, state.PageFile);
			}
			if (Critical(state) && !Paused && state.CurrentCommitFree >= (128L << 20))
			{
				deadline = Environment.TickCount64 + 5000;
				ready.Reset();
				if (job is { } waiting) waiting.Paused = true;
				Report("paused", state);
			}
			if (CommitProbe.Replenish(state, read, allocate, log, out var refreshed)) state = refreshed;
			if (disposed || stop.IsCancellationRequested) return;
			if (Critical(state, Paused))
			{
				long now = Environment.TickCount64;
				// Avoid holding buffers during actual exhaustion. Otherwise allow OS growth
				// or another process releasing memory, with one deadline for all workers.
				if (state.CurrentCommitFree < (128L << 20) || state.Promise < (128L << 20)
					|| (Paused && now >= deadline))
				{
					stop.Cancel();
					ready.Set();
					Report("cancelled", state);
				}
				else if (!Paused)
				{
					deadline = now + 5000;
					ready.Reset();
					if (job is { } waiting) waiting.Paused = true;
					Report("paused", state);
				}
				return;
			}
			if (Paused && state.Ram > 0)
			{
				ready.Set();
				if (job is { } resumed) resumed.Paused = false;
				Report("resumed", state);
			}
			if (state.RamFree < state.Ram * 0.05 && job is { } target) target.MayPage = true;
		}
		catch (Exception)
		{
			// A failed OS query must not bring down the game from a timer callback.
		}
		finally
		{
			Volatile.Write(ref sampling, 0);
		}
	}

	internal T Run<T>(Func<T> work, Action<object> drop)
	{
		try
		{
			Checkpoint();
			T result = work();
			if (!committed)
			{
				try { Checkpoint(); }
				catch (OperationCanceledException)
				{
					drop(result);
					throw;
				}
			}
			return result;
		}
		catch (Exception e) when (!superseded.IsCancellationRequested && stop.IsCancellationRequested && (e is OperationCanceledException or AggregateException))
		{
			throw new InvalidOperationException(Message, e);
		}
	}

	public void Dispose()
	{
		if (disposed) return;
		disposed = true;
		registration.Dispose();
		timer.Dispose();
		ready.Set();
		active.Value = previous;
		// A timer callback can still be finishing. Let the source go with the last worker.
	}
}
