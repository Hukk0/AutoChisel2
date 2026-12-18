using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Cairo;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// Runs heavy CPU work on the mod's own worker threads (see <see cref="ModWorkers"/>: not the thread pool
/// the game uses) and hands the result back to the game's main thread.
/// Anything that touches the world, GUI or GL must stay in the main-thread callbacks.
/// </summary>
public static class BackgroundWork
{
	/// <summary>Results that wait for the main thread. Those of a left world are never taken from there.</summary>
	private static readonly HashSet<object> waiting = new HashSet<object>(ReferenceEqualityComparer.Instance);

	/// <summary>Counts the worlds, so that work started in a left one is told apart.</summary>
	private static int world;
	private static long nextMemoryNotice;

	/// <summary>
	/// The world is left: pictures worked out for it will not be shown by anyone. Their memory is not the garbage
	/// collector's, so without this they stayed until the game was closed.
	/// </summary>
	public static void Forget()
	{
		lock (waiting)
		{
			world++;
			foreach (object r in waiting)
			{
				Drop(r);
			}
			waiting.Clear();
		}
	}

	private static void Drop(object result)
	{
		switch (result)
		{
		case IDisposable d:
			d.Dispose();
			break;
		case ITuple t:
			for (int i = 0; i < t.Length; i++)
			{
				Drop(t[i]);
			}
			break;
		case IEnumerable<ImageSurface> pictures:
			foreach (ImageSurface p in pictures)
			{
				p?.Dispose();
			}
			break;
		}
	}

	internal static void RunModel<T>(ICoreClientAPI capi, Func<T> work, Action<T> onDone, Action<Exception> onError = null, bool modelListJob = false, CancellationToken superseded = default)
	{
		Run(capi, () =>
		{
			using var watch = new ModelMemoryWatch(log: msg => capi.Logger.Notification(msg), superseded: superseded);
			try
			{
				return watch.Run(work, Drop);
			}
			catch (Exception) when (superseded.IsCancellationRequested)
			{
				// Deliver completion to the queue without logging an expected cancellation as a failure.
				return default(T);
			}
			catch (Exception) when (ModelMemoryWatch.Stopped)
			{
				Post(capi, () =>
				{
					MemoryRelease.Request(capi);
					if (superseded.IsCancellationRequested) return;
					long now = Environment.TickCount64;
					if (now < nextMemoryNotice) return;
					nextMemoryNotice = now + 5000;
					capi.ShowChatMessage("[Auto Chisel 2] " + (modelListJob ? Lang.L(
						"Not enough memory to update the model list. The files are unchanged.",
						"Не хватило памяти для обновления списка моделей. Файлы остались на месте.") : ModelMemoryWatch.Message));
				});
				throw;
			}
		}, result =>
		{
			if (superseded.IsCancellationRequested)
			{
				Drop(result);
				onError?.Invoke(new OperationCanceledException(superseded));
				return;
			}
			onDone?.Invoke(result);
		}, onError);
	}

	public static void Run<T>(ICoreClientAPI capi, Func<T> work, Action<T> onDone, Action<Exception> onError = null)
	{
		int startedIn = Volatile.Read(ref world);
		Task.Factory.StartNew(delegate
		{
			T result;
			try
			{
				result = work();
			}
			catch (Exception ex)
			{
				Exception captured = ex;
				capi.Logger.Warning("[AutoChisel] Background task failed: " + captured);
				Post(capi, delegate
				{
					onError?.Invoke(captured);
				});
				return;
			}
			object held = result;
			lock (waiting)
			{
				if (startedIn != world)
				{
					Drop(held);
					return;
				}
				if (held is IDisposable or ITuple or IEnumerable<ImageSurface>)
				{
					waiting.Add(held);
				}
			}
			Post(capi, delegate
			{
				lock (waiting)
				{
					waiting.Remove(held);
				}
				onDone?.Invoke(result);
			});
		}, CancellationToken.None, TaskCreationOptions.DenyChildAttach, ModWorkers.Instance);
	}

	public static void Post(ICoreClientAPI capi, Action action)
	{
		capi.Event.EnqueueMainThreadTask(delegate
		{
			try
			{
				action();
			}
			catch (Exception ex)
			{
				capi.Logger.Error("[AutoChisel] Main-thread callback failed: " + ex);
			}
		}, "autochisel");
	}
}

/// <summary>Main-thread queue. Wait for the cancelled worker to unwind, then run only the newest request.</summary>
internal sealed class LatestModelJob
{
	private CancellationTokenSource active;
	private Action<CancellationToken, Action> pending;
	private Action afterStop;
	internal bool Running => active != null;

	// Called on the UI thread after cancellation. The completion callback itself
	// may still hold the result, so callers should collect on the next tick.
	internal void WhenStopped(Action callback)
	{
		if (active == null) callback();
		else afterStop += callback;
	}

	internal void Cancel()
	{
		pending = null;
		active?.Cancel();
	}

	internal void Replace(Action<CancellationToken, Action> start)
	{
		Cancel();
		pending = start;
		Pump();
	}

	private void Pump()
	{
		if (active != null || pending == null) return;
		var start = pending;
		pending = null;
		var source = active = new CancellationTokenSource();
		start(source.Token, () =>
		{
			if (active != source) return;
			active = null;
			source.Dispose();
			var stopped = afterStop;
			afterStop = null;
			Pump();
			stopped?.Invoke();
		});
	}

	internal void Run<T>(ICoreClientAPI capi, Func<T> work, Action<T> success, Action<Exception> failure)
	{
		Replace((token, finish) => BackgroundWork.RunModel(capi, work, result =>
		{
			finish();
			if (!token.IsCancellationRequested) success(result);
		}, error =>
		{
			finish();
			if (!token.IsCancellationRequested) failure(error);
		}, superseded: token));
	}
}

/// <summary>
/// Monotonic token used to drop results of jobs that were superseded by a newer request.
/// </summary>
public sealed class JobToken
{
	private int version;

	public int Next()
	{
		return Interlocked.Increment(ref version);
	}

	public bool IsCurrent(int v)
	{
		return Volatile.Read(ref version) == v;
	}
}
