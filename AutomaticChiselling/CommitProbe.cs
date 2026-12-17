using System;
using System.Runtime.InteropServices;

namespace AutomaticChiselling;

/// <summary>Bounded Windows commit request. Never touch the pages or change page file settings.</summary>
internal static class CommitProbe
{
	private const int MiB = 1 << 20;
	private const long Reserve = 1024L * MiB;
	private static readonly object gate = new();
	private static volatile bool probing;
	internal static bool Probing => probing;
	private static bool disabled;
	private static long nextGrowth;

	// Give all model jobs one shared opportunity to grow before they hit the pause threshold.
	internal static bool Replenish(MemoryBudget.State state, Func<MemoryBudget.State> read,
		Func<long, int> allocate, Action<string> log, out MemoryBudget.State after)
	{
		after = state;
		if (allocate == null || !CanGrow(state) || !System.Threading.Monitor.TryEnter(gate)) return false;
		try
		{
			if (Environment.TickCount64 < nextGrowth || disabled) return false;
			after = read();
			if (!CanGrow(after)) return false;
			nextGrowth = Environment.TickCount64 + 1500;
			// Aim for 4 GiB of headroom, including the reserve. Even a partial increase is useful.
			double need = Math.Min(3 * Reserve, after.All);
			Prepare(need, read, allocate, log, out after, refill: true);
			return true;
		}
		finally { System.Threading.Monitor.Exit(gate); }
	}

	private static bool CanGrow(MemoryBudget.State s) => s.SystemManaged &&
		s.CurrentCommitFree is double free && free >= 256L * MiB && free < 2 * Reserve &&
		s.Promise >= free + 512L * MiB && s.All > 0;

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern IntPtr VirtualAlloc(IntPtr address, nuint size, uint type, uint protect);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool VirtualFree(IntPtr address, nuint size, uint type);

	// The request must cover the whole operation, not just the shortfall.
	// Probe once per model and serialize competing imports. The OS remains in control.
	internal static bool Prepare(double need, Func<MemoryBudget.State> read, Func<long, int> allocate,
		Action<string> log, out MemoryBudget.State after, bool refill = false)
	{
		lock (gate)
		{
			var before = after = read();
			if (!before.SystemManaged || before.CurrentCommitFree is not double free ||
				!double.IsFinite(need) || need <= 0 || need > before.All || need > long.MaxValue / 2)
				return false;
			long bytes = (long)Math.Ceiling(need) + Reserve;
			if (free >= bytes) return true;
			if (disabled || free < (refill ? 256L * MiB : Reserve) || allocate == null) return false;
			int error;
			probing = true;
			try { error = allocate(bytes); }
			finally { probing = false; }
			after = read();
			log?.Invoke($"[AutoChisel] Commit {(refill ? "refill" : "preflight")} {bytes / MiB} MiB, error {error}, limit {before.CommitLimit / MiB:F0} -> {after.CommitLimit / MiB:F0} MiB, available after release {after.CurrentCommitFree / MiB:F0} MiB");
			return error == 0 && after.CurrentCommitFree >= bytes;
		}
	}

	internal static int AllocateAndRelease(long bytes)
	{
		if (bytes <= 0) throw new ArgumentOutOfRangeException(nameof(bytes));
		// MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE. Release before logging or sampling again.
		IntPtr p = VirtualAlloc(IntPtr.Zero, checked((nuint)bytes), 0x3000, 4);
		if (p == IntPtr.Zero) return Marshal.GetLastPInvokeError();
		if (VirtualFree(p, 0, 0x8000)) return 0;
		disabled = true;
		return Marshal.GetLastPInvokeError();
	}
}
