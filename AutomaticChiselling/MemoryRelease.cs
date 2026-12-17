using System;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>Coalesce model replacement requests and collect once after preview teardown.</summary>
internal static class MemoryRelease
{
	private const int DelayMs = 3000;
	private const long MiB = 1L << 20;
	private const int ReportDelayMs = 10000;

	private static long callbackId;

	/// <summary>Another world: callback numbers start again there, so the old one would be someone else's.</summary>
	public static void Forget()
	{
		callbackId = 0;
	}

	public static void Request(ICoreClientAPI capi)
	{
		if (capi?.World == null) return;
		if (callbackId != 0) capi.World.UnregisterCallback(callbackId);
		callbackId = capi.World.RegisterCallback(delegate
		{
			callbackId = 0;
			Collect(capi);
		}, DelayMs);
	}

	internal static void CollectAfterPreview(ICoreClientAPI capi, BrowserPreviewLifetime lifetime)
	{
		if (capi?.World == null) return;
		if (callbackId != 0) capi.World.UnregisterCallback(callbackId);
		callbackId = 0;
		Collect(capi, lifetime);
	}

	internal static void RequestBackgroundCollection(Action<Action> deferIfBusy = null)
	{
		int started = GC.CollectionCount(GC.MaxGeneration);
		GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false, compacting: false);
		// A background collection already in progress can ignore the request.
		// That collection may have marked the model while the preview was still open.
		if (deferIfBusy != null && GC.CollectionCount(GC.MaxGeneration) == started)
			deferIfBusy(() =>
			{
				if (GC.CollectionCount(GC.MaxGeneration) == started) RequestBackgroundCollection();
			});
	}

	private static void Collect(ICoreClientAPI capi, BrowserPreviewLifetime lifetime = null)
	{
		try
		{
			long before = GC.GetGCMemoryInfo().TotalCommittedBytes;
			int collections = GC.CollectionCount(GC.MaxGeneration);
			RequestBackgroundCollection(lifetime == null ? null : lifetime.DeferWhileClosed);
			capi.World.RegisterCallback(delegate
			{
				var info = GC.GetGCMemoryInfo();
				long pages = ModelPage<byte>.Allocated + ModelPage<ushort>.Allocated + ModelPage<ulong>.Allocated;
				capi.Logger.Notification($"[AutoChisel] Managed heap: {before / MiB} -> {info.TotalCommittedBytes / MiB} MiB committed, {GC.GetTotalMemory(false) / MiB} MiB in use, Gen2 collections: {GC.CollectionCount(GC.MaxGeneration) - collections}, fragmented {info.FragmentedBytes / MiB} MiB, AutoChisel model pages {pages / MiB} MiB.");
			}, ReportDelayMs);
		}
		catch (Exception ex)
		{
			capi.Logger.Warning("[AutoChisel] Memory release failed: " + ex.Message);
		}
	}
}
