using System;
using System.Collections.Generic;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

public partial class ModelBrowserDialog
{
    private readonly GeneratorPreview generatorState = new();
    private readonly GeneratorPreview pixelState = new();
    private GeneratorPreview ActivePreview => currentTab == TAB_PIXELART ? pixelState : generatorState;
    private readonly BrowserPreviewLifetime previewLifetime;

    // A worker must finish into the tab that requested it, even after the player switches tabs.
    internal sealed class GeneratorPreview
    {
        public readonly Dictionary<string, object> Parameters = new();
        public string ParametersFor;
        public readonly LatestModelJob Generation = new();
        public readonly LatestModelJob Render = new();
        public readonly JobToken Token = new();
        public MemoryBudget.Job Job;
        public bool Computing, Rendering, RenderAgain, Released;
        public string Signature, ShapeSignature, MappingSignature, Status, ViewKind, CutKey;
        public GeneratedShape Shape;
        public VoxelsStorage Storage;
        public MaterialMapping Mapping;
        public GenStats Stats;
        public LoadedTexture Texture;
        public GpuModelView Gpu;
        public bool HasPreview => Shape != null || Storage != null || Generation.Running || Render.Running;
        public double Yaw = GpuModelView.DefaultYaw, Pitch = GpuModelView.DefaultPitch;

        public void CancelRender()
        {
            Render.Cancel();
            Rendering = RenderAgain = false;
        }

        public void CancelWork()
        {
            Token.Next();
            Generation.Cancel();
            CancelRender();
            Computing = false;
            Job = null;
        }

        public void Release()
        {
            CancelWork();
            // A saved model is already unloaded. Keep its "click to show" state.
            if (!Released)
            {
                Signature = Status = null;
                Stats = null;
            }
            if (Storage != null) ModelPreview.Forget(Storage);
            Storage = null;
            Shape = null;
            ShapeSignature = null;
            Texture?.Dispose();
            Texture = null;
            Gpu?.Dispose();
            Gpu = null;
        }
    }

    private double AddPreviewLifetimeNote(GuiElementContainer area, double y)
    {
        string note = Lang.L(
            "Switching tabs keeps previews. After 5 seconds with the browser closed, previews stop and unload. RAM usage may drop later. Returning rebuilds the preview with the same settings.",
            "При смене вкладки превью сохраняется. Через 5 секунд после закрытия браузера расчёт остановится, а превью выгрузится. Расход ОЗУ может снизиться позже. При возврате превью пересчитается с теми же параметрами.");
        return AddWrapped(area, note, TabLeft, y, TabColRight - TabLeft,
            CairoFont.WhiteDetailText().WithColor(new double[] { 0.85, 0.8, 0.65, 0.95 }));
    }
}

/// <summary>One deadline for the whole browser. All callbacks run on the UI thread.</summary>
internal sealed class BrowserPreviewLifetime(
    Func<Action<float>, int, long> schedule, Action<long> unregister, Action release) : IDisposable
{
    internal const int DelayMs = 5000;
    private long? callback;
    private long deadline;
    private int revision;
    private bool disposed;
    internal bool Closed { get; private set; }
    internal bool Expired => Closed && !callback.HasValue && !disposed;

    internal void DeferWhileClosed(Action action)
    {
        int ticket = revision;
        schedule(_ =>
        {
            if (ticket == revision && Expired) action();
        }, 1500);
    }

    internal void AfterRelease(Action collect, params LatestModelJob[] jobs)
    {
        if (!Expired) return;
        int ticket = revision;
        int remaining = jobs.Length;
        void Stopped()
        {
            if (--remaining != 0 || ticket != revision || !Expired) return;
            // Leave the last completion callback's stack before requesting the GC.
            schedule(_ =>
            {
                if (ticket == revision && Expired) collect();
            }, 1);
        }
        foreach (var job in jobs) job.WhenStopped(Stopped);
    }

    internal void Close(long now)
    {
        if (disposed || Closed) return;
        Closed = true;
        deadline = now + DelayMs;
        int ticket = ++revision;
        callback = schedule(_ =>
        {
            if (ticket != revision || !callback.HasValue) return;
            callback = null;
            release();
        }, DelayMs);
    }

    internal void Open(long now)
    {
        if (disposed) return;
        // A paused or busy game may deliver the scheduled tick after the window reopens.
        bool overdue = callback.HasValue && now >= deadline;
        CancelCallback();
        Closed = false;
        if (overdue) release();
    }

    private void CancelCallback()
    {
        revision++;
        if (callback is long id) unregister(id);
        callback = null;
    }

    public void Dispose()
    {
        disposed = Closed = true;
        CancelCallback();
    }
}
