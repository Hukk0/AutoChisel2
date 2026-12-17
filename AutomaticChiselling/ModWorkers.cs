using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AutomaticChiselling;

/// <summary>
/// The mod's own worker threads. All heavy work (loading, saving, building block data, generators) runs
/// here and not on the .NET thread pool, which the game shares with everything else.
///
/// Why: when every pool thread is busy with a long loop, the game's own pool tasks wait. Some of them are
/// not written for that — the sound engine queues its reverb scan every 500 ms and only marks it as running
/// once it starts, so a few of them pile up, then run at the same time on shared state and crash the game
/// (IndexOutOfRangeException in AABBIntersectionTest, from scanReverbnessOffthread).
///
/// The workers also run below normal priority and leave two logical processors free, so the game's main
/// and render threads keep their share while a big model is being worked on. Idle workers end after half
/// a minute.
/// </summary>
internal sealed class ModWorkers : TaskScheduler
{
	public static readonly ModWorkers Instance = new ModWorkers();

	/// <summary>How many bodies of a parallel loop run at once (the calling thread included).</summary>
	public static readonly int Count = (Environment.ProcessorCount <= 4) ? Math.Max(1, Environment.ProcessorCount - 1) : (Environment.ProcessorCount - 2);

	private const int IdleExitMs = 30000;

	private readonly BlockingCollection<Task> queue = new BlockingCollection<Task>();

	private readonly object gate = new object();

	private int threads;

	private int idle;

	private ModWorkers()
	{
	}

	public override int MaximumConcurrencyLevel => Count;

	protected override void QueueTask(Task task)
	{
		queue.Add(task);
		lock (gate)
		{
			// One more thread when there is more waiting work than threads waiting for work.
			if (threads < Count && queue.Count > Volatile.Read(ref idle))
			{
				threads++;
				Thread thread = new Thread(Work)
				{
					IsBackground = true,
					Priority = ThreadPriority.BelowNormal,
					Name = "AutoChisel worker"
				};
				thread.Start();
			}
		}
	}

	private void Work()
	{
		while (true)
		{
			Interlocked.Increment(ref idle);
			bool got = queue.TryTake(out Task task, IdleExitMs);
			Interlocked.Decrement(ref idle);
			if (got)
			{
				TryExecuteTask(task);
				continue;
			}
			lock (gate)
			{
				// Work queued while this thread was giving up is still picked up (QueueTask adds before it locks).
				if (queue.Count == 0)
				{
					threads--;
					return;
				}
			}
		}
	}

	/// <summary>
	/// A thread waiting for a task may run it itself (a task that is still queued is then skipped by the
	/// worker that takes it later). This is what keeps nested loops from waiting on each other forever.
	/// </summary>
	protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued)
	{
		return TryExecuteTask(task);
	}

	protected override IEnumerable<Task> GetScheduledTasks()
	{
		return queue.ToArray();
	}
}

/// <summary>
/// Stands in for System.Threading.Tasks.Parallel everywhere in the mod (a type of the mod's own namespace
/// wins over one brought in by a using): the same loops, run on <see cref="ModWorkers"/>.
/// </summary>
internal static class Parallel
{
	private static readonly ParallelOptions Default = new ParallelOptions
	{
		TaskScheduler = ModWorkers.Instance,
		MaxDegreeOfParallelism = ModWorkers.Count
	};

	private static ParallelOptions On(ParallelOptions options)
	{
		if (options == null && !ModelMemoryWatch.Token.CanBeCanceled)
		{
			return Default;
		}
		options ??= Default;
		int max = options.MaxDegreeOfParallelism;
		return new ParallelOptions
		{
			TaskScheduler = ModWorkers.Instance,
			MaxDegreeOfParallelism = (max <= 0) ? ModWorkers.Count : Math.Min(max, ModWorkers.Count),
			CancellationToken = options.CancellationToken.CanBeCanceled ? options.CancellationToken : ModelMemoryWatch.Token
		};
	}

	// Capture once per loop so the hot path avoids AsyncLocal lookups.
	private static Action<T> Guard<T>(Action<T> body)
	{
		var watch = ModelMemoryWatch.Current;
		if (watch == null) return body;
		return i => { watch.Checkpoint(); body(i); };
	}

	private static Action<int, ParallelLoopState> Guard(Action<int, ParallelLoopState> body)
	{
		var watch = ModelMemoryWatch.Current;
		if (watch == null) return body;
		return (i, state) => { watch.Checkpoint(); body(i, state); };
	}

	private static Func<int, ParallelLoopState, T, T> Guard<T>(Func<int, ParallelLoopState, T, T> body)
	{
		var watch = ModelMemoryWatch.Current;
		if (watch == null) return body;
		return (i, state, local) => { watch.Checkpoint(); return body(i, state, local); };
	}

	public static ParallelLoopResult For(int fromInclusive, int toExclusive, Action<int> body)
	{
		return System.Threading.Tasks.Parallel.For(fromInclusive, toExclusive, On(null), Guard(body));
	}

	public static ParallelLoopResult For(int fromInclusive, int toExclusive, Action<int, ParallelLoopState> body)
	{
		return System.Threading.Tasks.Parallel.For(fromInclusive, toExclusive, On(null), Guard(body));
	}

	public static ParallelLoopResult For(int fromInclusive, int toExclusive, ParallelOptions options, Action<int> body)
	{
		return System.Threading.Tasks.Parallel.For(fromInclusive, toExclusive, On(options), Guard(body));
	}

	public static ParallelLoopResult For<TLocal>(int fromInclusive, int toExclusive, Func<TLocal> localInit, Func<int, ParallelLoopState, TLocal, TLocal> body, Action<TLocal> localFinally)
	{
		return System.Threading.Tasks.Parallel.For(fromInclusive, toExclusive, On(null), localInit, Guard(body), localFinally);
	}

	public static ParallelLoopResult For<TLocal>(int fromInclusive, int toExclusive, ParallelOptions options, Func<TLocal> localInit, Func<int, ParallelLoopState, TLocal, TLocal> body, Action<TLocal> localFinally)
	{
		return System.Threading.Tasks.Parallel.For(fromInclusive, toExclusive, On(options), localInit, Guard(body), localFinally);
	}

	public static ParallelLoopResult ForEach<TSource>(Partitioner<TSource> source, Action<TSource> body)
	{
		return System.Threading.Tasks.Parallel.ForEach(source, On(null), Guard(body));
	}

	public static ParallelLoopResult ForEach<TSource>(IEnumerable<TSource> source, Action<TSource> body)
	{
		return System.Threading.Tasks.Parallel.ForEach(source, On(null), Guard(body));
	}
}
