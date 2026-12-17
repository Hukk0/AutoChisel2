using System;
using Cairo;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// A preview texture rendered on a worker thread. While one render runs, newer requests only
/// replace the pending one, so dragging never queues up stale frames or blocks the game.
/// Request and read <see cref="Texture"/> on the main thread.
/// </summary>
public sealed class AsyncPreviewTexture : IDisposable
{
	private readonly ICoreClientAPI capi;

	private Func<ImageSurface> pending;

	private bool busy;

	private bool disposed;

	public LoadedTexture Texture { get; private set; }

	public AsyncPreviewTexture(ICoreClientAPI capi)
	{
		this.capi = capi;
	}

	/// <summary>Renders <paramref name="render"/> in the background; the last request wins.</summary>
	public void Request(Func<ImageSurface> render)
	{
		if (disposed)
		{
			return;
		}
		pending = render;
		if (!busy)
		{
			StartNext();
		}
	}

	/// <summary>Drops the current texture and any pending render.</summary>
	public void Clear()
	{
		pending = null;
		generation++;
		Texture?.Dispose();
		Texture = null;
	}

	private int generation;

	private void StartNext()
	{
		Func<ImageSurface> render = pending;
		pending = null;
		if (render == null || disposed)
		{
			busy = false;
			return;
		}
		busy = true;
		int gen = generation;
		BackgroundWork.Run(capi, render, delegate (ImageSurface img)
		{
			if (disposed || gen != generation)
			{
				img?.Dispose();
				StartNext();
				return;
			}
			Texture?.Dispose();
			Texture = ModelPreview.Upload(capi, img);
			StartNext();
		}, delegate
		{
			StartNext();
		});
	}

	public void Dispose()
	{
		disposed = true;
		pending = null;
		Texture?.Dispose();
		Texture = null;
	}
}
