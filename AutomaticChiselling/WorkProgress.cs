using System;
using System.Threading;

namespace AutomaticChiselling;

/// <summary>
/// Progress of background work, written by worker threads and read by the main thread.
/// A stage reports 0..1 of its own work; From/To place that stage inside the whole job.
/// </summary>
public sealed class WorkProgress
{
	private int permille;

	public float From;

	public float To = 1f;

	/// <summary>
	/// What the job is, for the progress line on screen and in the chat ("Export of X to .json"); null for
	/// loading a model, which has its own text.
	/// </summary>
	public string Label;

	public float Value => Volatile.Read(ref permille) / 1000f;

	public int Percent => Volatile.Read(ref permille) / 10;

	public void Report(float fraction)
	{
		int v = (int)((From + (To - From) * Math.Clamp(fraction, 0f, 1f)) * 1000f);
		// Parallel parts may report out of order: never go backwards.
		int cur;
		while (v > (cur = Volatile.Read(ref permille)) && Interlocked.CompareExchange(ref permille, v, cur) != cur)
		{
		}
	}

	/// <summary>Starts a new stage covering [from, to] of the whole job.</summary>
	public void Stage(float from, float to)
	{
		From = from;
		To = to;
		Report(0f);
	}
}
