using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

public class ProgressHud : HudElement
{
	private struct WarnEntry
	{
		public string Text;

		public int Priority;
	}

	private float progress = 0f;

	private int remainingSeconds = -1;

	// Bar text for the running phase ("Breaking 1 200 / 35 000"); null shows just the percent.
	private string progressLabel = null;

	private long lastUpdateMs = 0L;

	private ChiselHudState state = ChiselHudState.Hidden;

	private readonly Dictionary<string, WarnEntry> warnings = new Dictionary<string, WarnEntry>();

	private string warningText = null;

	public Action OnStartClicked;

	public Action OnPauseClicked;

	public Action OnStopClicked;

	public Action OnCenterToggleClicked;

	public Action OnVoxelShiftToggleClicked;

	public Action OnCarveToggleClicked;

	public Action OnMirrorHToggleClicked;

	public Action OnMirrorVToggleClicked;

	public Action OnSeeThroughToggleClicked;

	/// <summary>"Coordinates": place the model at typed coordinates instead of a right click.</summary>
	public Action OnCoordsClicked;

	/// <summary>Is the switch on? Its button is in bold then. Asked every time the row is drawn.</summary>
	public Func<bool> IsVoxelShiftOn, IsMirrorHOn, IsMirrorVOn, IsSeeThroughOn;

	private bool centerEnabled = false;

	private int carveState = 0;

	private bool mouseHeld = false;

	private bool deferredRecompose = false;

	public override string ToggleKeyCombinationCode => null;

	public override bool Focusable => false;

	public void SetWarning(string source, string text, int priority = 0)
	{
		if (string.IsNullOrEmpty(source))
		{
			return;
		}
		bool flag;
		if (string.IsNullOrEmpty(text))
		{
			flag = warnings.Remove(source);
		}
		else
		{
			flag = !warnings.TryGetValue(source, out var value) || value.Text != text || value.Priority != priority;
			warnings[source] = new WarnEntry
			{
				Text = text,
				Priority = priority
			};
		}
		if (!flag)
		{
			return;
		}
		string text2 = null;
		int num = int.MinValue;
		foreach (WarnEntry value2 in warnings.Values)
		{
			if (value2.Priority > num)
			{
				num = value2.Priority;
				text2 = value2.Text;
			}
		}
		if (text2 == warningText)
		{
			return;
		}
		warningText = text2;
		if (state != ChiselHudState.Hidden)
		{
			if (mouseHeld)
			{
				deferredRecompose = true;
			}
			else
			{
				ComposeHud();
			}
		}
	}

	public void SetTransientMessage(string source, string text, int priority, int durationMs = 4000)
	{
		SetWarning(source, text, priority);
		if (string.IsNullOrEmpty(text))
		{
			return;
		}
		string capturedSource = source;
		string capturedText = text;
		capi.World.RegisterCallback(delegate
		{
			if (warnings.TryGetValue(capturedSource, out var value) && value.Text == capturedText)
			{
				SetWarning(capturedSource, null);
			}
		}, durationMs);
	}

	public void ClearAllWarnings()
	{
		if (warnings.Count == 0 && warningText == null)
		{
			return;
		}
		warnings.Clear();
		warningText = null;
		if (state != ChiselHudState.Hidden)
		{
			if (mouseHeld)
			{
				deferredRecompose = true;
			}
			else
			{
				ComposeHud();
			}
		}
	}

	public ProgressHud(ICoreClientAPI capi)
		: base(capi)
	{
	}

	/// <summary>The copy bar is shown at the same place: this HUD waits closed until copying ends.</summary>
	private bool covered;

	public void SetCovered(bool on)
	{
		if (covered == on)
		{
			return;
		}
		covered = on;
		if (on)
		{
			TryClose();
		}
		else if (state != ChiselHudState.Hidden)
		{
			ComposeHud();
			Open();
		}
	}

	private void Open()
	{
		if (!covered && !IsOpened())
		{
			TryOpen();
		}
	}

	private bool startStopVisible = true;

	/// <summary>Start and Stop are hidden until the model has a place in the world (right click).</summary>
	public void SetStartStopVisible(bool on)
	{
		if (startStopVisible == on)
		{
			return;
		}
		startStopVisible = on;
		if (state != ChiselHudState.Hidden)
		{
			if (mouseHeld)
			{
				deferredRecompose = true;
			}
			else
			{
				ComposeHud();
			}
		}
	}

	public void ShowModelLoaded()
	{
		progress = 0f;
		remainingSeconds = -1;
		state = ChiselHudState.ModelLoaded;
		ComposeHud();
		Open();
	}

	public void SetCenterEnabled(bool on)
	{
		if (centerEnabled == on)
		{
			return;
		}
		centerEnabled = on;
		if (state != ChiselHudState.Hidden)
		{
			if (mouseHeld)
			{
				deferredRecompose = true;
			}
			else
			{
				ComposeHud();
			}
		}
	}

	public void SetCarveState(int st)
	{
		if (carveState == st)
		{
			return;
		}
		carveState = st;
		if (state != ChiselHudState.Hidden)
		{
			if (mouseHeld)
			{
				deferredRecompose = true;
			}
			else
			{
				ComposeHud();
			}
		}
	}

	public void ShowChiseling()
	{
		if (state != ChiselHudState.Chiseling && state != ChiselHudState.Paused)
		{
			progress = 0f;
		}
		state = ChiselHudState.Chiseling;
		ComposeHud();
		lastUpdateMs = capi.ElapsedMilliseconds;
		Open();
	}

	public void ShowPaused()
	{
		state = ChiselHudState.Paused;
		ComposeHud();
		lastUpdateMs = capi.ElapsedMilliseconds;
	}

	public void Hide()
	{
		state = ChiselHudState.Hidden;
		progress = 0f;
		remainingSeconds = -1;
		progressLabel = null;
		lastUpdateMs = 0L;
		TryClose();
	}

	public override void OnMouseDown(MouseEvent args)
	{
		mouseHeld = true;
		base.OnMouseDown(args);
	}

	public override void OnMouseUp(MouseEvent args)
	{
		base.OnMouseUp(args);
		mouseHeld = false;
		if (deferredRecompose)
		{
			deferredRecompose = false;
			ComposeHud();
		}
	}

	public void UpdateProgress(float percent, int remainingSec = -1, string label = null)
	{
		progress = Math.Clamp(percent, 0f, 100f);
		remainingSeconds = remainingSec;
		progressLabel = label;
		long elapsedMilliseconds = capi.ElapsedMilliseconds;
		if (elapsedMilliseconds - lastUpdateMs >= 250 || !(progress < 100f))
		{
			lastUpdateMs = elapsedMilliseconds;
			if (mouseHeld)
			{
				deferredRecompose = true;
			}
			else
			{
				ComposeHud();
			}
		}
	}

	private static string FormatTime(int seconds)
	{
		if (seconds < 0)
		{
			return null;
		}
		if (seconds < 60)
		{
			return $"{seconds}{Lang.L("s", " с")}";
		}
		if (seconds < 3600)
		{
			return $"{seconds / 60}{Lang.L("m", " мин")} {seconds % 60:D2}{Lang.L("s", " с")}";
		}
		int value = seconds / 3600;
		int num = seconds % 3600 / 60;
		string h = value + Lang.L("h", " ч");
		return (num > 0) ? $"{h} {num:D2}{Lang.L("m", " мин")}" : h;
	}

	private string BuildEtaText()
	{
		ChiselHudState chiselHudState = state;
		bool flag = false;
		if (1 == 0)
		{
		}
		string text = chiselHudState switch
		{
			ChiselHudState.Paused => Lang.T("PAUSED"), 
			ChiselHudState.Chiseling => FormatTime(remainingSeconds) ?? "...", 
			_ => "", 
		};
		if (1 == 0)
		{
		}
		string result = text;
		bool flag2 = false;
		return result;
	}

	// The bar is in the middle of the HUD, and the HUD is in the middle of the screen: both sides of the bar
	// always take the same width, so the bar and the message above it stay in the middle in every state.
	internal const double RowH = 28.0;

	internal const double BarW = 250.0;

	/// <summary>Height of the message line above the row.</summary>
	internal const double MessageH = 22.0;

	/// <summary>Between the bar and what stands beside it.</summary>
	internal const double BarGap = 10.0;

	private const double BtnGap = 6.0;

	/// <summary>Model loaded: four buttons on each side (the two lists below must add up to this with their gaps).</summary>
	private const double SetupSideW = 378.0;

	/// <summary>A run: time left on the left, Pause and Stop on the right.</summary>
	private const double RunSideW = 124.0;

	private static readonly double[] SetupLeftW = { 96.0, 96.0, 72.0, 96.0 };

	private static readonly double[] SetupRightW = { 84.0, 108.0, 84.0, 84.0 };

	private void ComposeHud()
	{
		if (state == ChiselHudState.Hidden)
		{
			return;
		}
		try
		{
			bool setup = state == ChiselHudState.ModelLoaded;
			bool warn = !string.IsNullOrEmpty(warningText);
			double sideW = setup ? SetupSideW : RunSideW;
			// The message line keeps its room when it is empty: messages come and go (server delay, reach), the row stays.
			double y = MessageH + 4.0;
			double rowW = sideW * 2.0 + BarGap * 2.0 + BarW;
			// A message longer than the row makes the HUD wider; the row stays in its middle.
			double totalW = warn ? Math.Max(rowW, MessageWidth(capi, warningText)) : rowW;
			double leftX = (totalW - rowW) / 2.0;
			double barX = leftX + sideW + BarGap;
			double rightX = barX + BarW + BarGap;
			ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterTop).WithFixedOffset(0.0, 60.0);
			ElementBounds warnBounds = ElementBounds.Fixed(0.0, 0.0, totalW, MessageH);
			ElementBounds etaBounds = ElementBounds.Fixed(leftX, y, RunSideW, RowH);
			ElementBounds barBounds = ElementBounds.Fixed(barX, y, BarW, RowH);
			ElementBounds background = ElementBounds.Fill.WithFixedPadding(12.0);
			background.BothSizing = ElementSizing.FitToChildren;

			var buttons = new List<(string text, ActionConsumable onClick, ElementBounds bounds, string key, bool on)>();
			double x = leftX;
			void Add(string text, ActionConsumable onClick, double w, string key, bool on = false)
			{
				buttons.Add((text, onClick, ElementBounds.Fixed(x, y, w, RowH), key, on));
				x += w + BtnGap;
			}
			string startPause = (state == ChiselHudState.Chiseling) ? Lang.T("Pause") : Lang.T("Start");
			if (setup)
			{
				Add(Lang.L("Mirror H", "Зеркало Г"), OnMirrorHBtn, SetupLeftW[0], "btnMirrorH", IsMirrorHOn?.Invoke() == true);
				Add(Lang.L("Mirror V", "Зеркало В"), OnMirrorVBtn, SetupLeftW[1], "btnMirrorV", IsMirrorVOn?.Invoke() == true);
				Add(Lang.L("Shift", "Сдвиг"), OnShiftBtn, SetupLeftW[2], "btnShift", IsVoxelShiftOn?.Invoke() == true);
				Add((carveState == 2) ? Lang.T("Overlay") : Lang.L("Carve", "В блок"), OnCarveBtn, SetupLeftW[3], "btnCarve", carveState != 0);
				x = rightX;
				Add(Lang.L("X-ray", "Просвет"), OnSeeThroughBtn, SetupRightW[0], "btnSeeThrough", IsSeeThroughOn?.Invoke() == true);
				Add(Lang.L("Coordinates", "Координаты"), OnCoordsBtn, SetupRightW[1], "btnCoords");
				if (startStopVisible)
				{
					Add(startPause, OnStartPauseBtn, SetupRightW[2], "btnStartPause");
					Add(Lang.T("Stop"), OnStopBtn, SetupRightW[3], "btnStop");
				}
				else
				{
					// Before the model is placed (right click) there is nothing to start. Stop stays, so the model can
					// be unloaded, and takes the place of both: the other buttons do not move when Start appears.
					Add(Lang.T("Stop"), OnStopBtn, SetupRightW[2] + BtnGap + SetupRightW[3], "btnStop");
				}
			}
			else
			{
				x = rightX;
				Add(startPause, OnStartPauseBtn, 64.0, "btnStartPause");
				Add(Lang.T("Stop"), OnStopBtn, 54.0, "btnStop");
			}

			List<ElementBounds> children = new List<ElementBounds> { barBounds, warnBounds };
			if (!setup)
			{
				children.Add(etaBounds);
			}
			foreach (var b in buttons)
			{
				children.Add(b.bounds);
			}
			background.WithChildren(children.ToArray());

			GuiComposer composer = capi.Gui.CreateCompo("autochisel_hud", dialogBounds).BeginChildElements(background);
			if (warn)
			{
				composer.AddStaticCustomDraw(warnBounds, (ctx, surface, b) => DrawMessage(ctx, b, warningText));
			}
			if (!setup)
			{
				composer.AddStaticCustomDraw(etaBounds, DrawEtaText);
			}
			composer.AddStaticCustomDraw(barBounds, DrawProgressBar);
			foreach (var b in buttons)
			{
				// A switch that is on is in bold: the only thing that tells "Carve" on from off.
				CairoFont font = CairoFont.SmallButtonText(EnumButtonStyle.Small);
				composer.AddButton(b.text, b.onClick, b.bounds, b.on ? font.WithWeight(FontWeight.Bold) : font, EnumButtonStyle.Small, b.key);
			}
			Composers["autochisel_hud"] = composer.EndChildElements().Compose();
		}
		catch (Exception ex)
		{
			capi.Logger?.Warning("[AutoChisel] HUD compose failed: " + ex);
		}
	}

	private void DrawEtaText(Context ctx, ImageSurface surface, ElementBounds bounds)
	{
		string text = BuildEtaText();
		if (!string.IsNullOrEmpty(text))
		{
			ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Bold);
			ctx.SetFontSize(GuiElement.scaled(14.0));
			TextExtents textExtents = ctx.TextExtents(text);
			double num = bounds.drawX + bounds.InnerWidth - textExtents.Width - textExtents.XBearing - 4.0;
			double num2 = bounds.drawY + (bounds.InnerHeight + ctx.TextExtents("H").Height) / 2.0;
			ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.55);
			ctx.MoveTo(num + 1.0, num2 + 1.0);
			ctx.ShowText(text);
			ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.92);
			ctx.MoveTo(num, num2);
			ctx.ShowText(text);
		}
	}

	private const double MessageFont = 13.0;

	private const double MessagePad = 14.0;

	/// <summary>Width (GUI units) of the message line for <paramref name="text"/>, at most the screen's.</summary>
	internal static double MessageWidth(ICoreClientAPI capi, string text)
	{
		double scale = GuiElement.scaled(1.0);
		double w = new CairoFont(MessageFont, "Sans").WithWeight(FontWeight.Bold).GetTextExtents(text).Width / scale + MessagePad * 2.0 + 2.0;
		return Math.Min(w, capi.Render.FrameWidth / scale - 40.0);
	}

	/// <summary>The orange message line: in the middle of <paramref name="bounds"/>; a text wider than the bounds is made smaller.</summary>
	internal static void DrawMessage(Context ctx, ElementBounds bounds, string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return;
		}
		ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Bold);
		ctx.SetFontSize(GuiElement.scaled(MessageFont));
		TextExtents te = ctx.TextExtents(text);
		double pad = GuiElement.scaled(MessagePad);
		double room = bounds.InnerWidth - pad * 2.0;
		if (te.Width > room)
		{
			ctx.SetFontSize(GuiElement.scaled(MessageFont) * room / te.Width);
			te = ctx.TextExtents(text);
		}
		double h = bounds.InnerHeight;
		double w = Math.Min(bounds.InnerWidth, te.Width + pad * 2.0);
		double x = bounds.drawX + (bounds.InnerWidth - w) / 2.0;
		double y = bounds.drawY;
		double r = Math.Min(4.0, h / 2.0);
		ctx.SetSourceRGBA(0.55, 0.32, 0.1, 0.92);
		RoundRect(ctx, x, y, w, h, r);
		ctx.Fill();
		double tx = x + (w - te.Width) / 2.0 - te.XBearing;
		double ty = y + (h + ctx.TextExtents("H").Height) / 2.0;
		ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.55);
		ctx.MoveTo(tx + 1.0, ty + 1.0);
		ctx.ShowText(text);
		ctx.SetSourceRGBA(1.0, 0.96, 0.85, 0.97);
		ctx.MoveTo(tx, ty);
		ctx.ShowText(text);
	}

	private void DrawProgressBar(Context ctx, ImageSurface surface, ElementBounds bounds)
	{
		double drawX = bounds.drawX;
		double drawY = bounds.drawY;
		double innerWidth = bounds.InnerWidth;
		double innerHeight = bounds.InnerHeight;
		double num = Math.Clamp((double)progress / 100.0, 0.0, 1.0);
		double num2 = Math.Min(4.0, innerHeight / 2.0);
		ctx.SetSourceRGBA(0.07, 0.07, 0.09, 0.9);
		RoundRect(ctx, drawX, drawY, innerWidth, innerHeight, num2);
		ctx.Fill();
		if (num > 0.001)
		{
			double w = Math.Max(2.0 * num2 + 1.0, innerWidth * num);
			if (state == ChiselHudState.Paused)
			{
				ctx.SetSourceRGBA(0.86, 0.62, 0.2, 0.95);
			}
			else
			{
				ctx.SetSourceRGBA(0.4, 0.78, 0.42, 0.95);
			}
			RoundRect(ctx, drawX, drawY, w, innerHeight, num2);
			ctx.Fill();
		}
		ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Bold);
		ctx.SetFontSize(GuiElement.scaled(13.0));
		string text = (state != ChiselHudState.ModelLoaded && !string.IsNullOrEmpty(progressLabel)) ? progressLabel : $"{(int)progress}%";
		TextExtents textExtents = ctx.TextExtents(text);
		if (textExtents.Width > innerWidth - 8.0)
		{
			ctx.SetFontSize(GuiElement.scaled(13.0) * (innerWidth - 8.0) / textExtents.Width);
			textExtents = ctx.TextExtents(text);
		}
		double num3 = drawX + (innerWidth - textExtents.Width) / 2.0 - textExtents.XBearing;
		double num4 = drawY + (innerHeight + ctx.TextExtents("H").Height) / 2.0;
		ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.55);
		ctx.MoveTo(num3 + 1.0, num4 + 1.0);
		ctx.ShowText(text);
		ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.95);
		ctx.MoveTo(num3, num4);
		ctx.ShowText(text);
	}

	internal static void RoundRect(Context ctx, double x, double y, double w, double h, double r)
	{
		if (w < 2.0 * r)
		{
			r = w / 2.0;
		}
		if (h < 2.0 * r)
		{
			r = h / 2.0;
		}
		ctx.NewPath();
		ctx.Arc(x + w - r, y + r, r, -Math.PI / 2.0, 0.0);
		ctx.Arc(x + w - r, y + h - r, r, 0.0, Math.PI / 2.0);
		ctx.Arc(x + r, y + h - r, r, Math.PI / 2.0, Math.PI);
		ctx.Arc(x + r, y + r, r, Math.PI, 4.71238898038469);
		ctx.ClosePath();
	}

	private bool OnStartPauseBtn()
	{
		if (state == ChiselHudState.Chiseling)
		{
			OnPauseClicked?.Invoke();
		}
		else
		{
			OnStartClicked?.Invoke();
		}
		return true;
	}

	private bool OnStopBtn()
	{
		OnStopClicked?.Invoke();
		return true;
	}

	/// <summary>A switch was clicked: its button may have to change its weight, once the mouse button is up.</summary>
	private void Redraw()
	{
		if (mouseHeld)
		{
			deferredRecompose = true;
		}
		else
		{
			ComposeHud();
		}
	}

	private bool OnShiftBtn()
	{
		OnVoxelShiftToggleClicked?.Invoke();
		Redraw();
		return true;
	}

	private bool OnCarveBtn()
	{
		OnCarveToggleClicked?.Invoke();
		return true;
	}

	private bool OnMirrorHBtn()
	{
		OnMirrorHToggleClicked?.Invoke();
		Redraw();
		return true;
	}

	private bool OnMirrorVBtn()
	{
		OnMirrorVToggleClicked?.Invoke();
		Redraw();
		return true;
	}

	private bool OnSeeThroughBtn()
	{
		OnSeeThroughToggleClicked?.Invoke();
		Redraw();
		return true;
	}

	private bool OnCoordsBtn()
	{
		OnCoordsClicked?.Invoke();
		return true;
	}

	public override void OnRenderGUI(float deltaTime)
	{
		if (state != ChiselHudState.Hidden)
		{
			base.OnRenderGUI(deltaTime);
		}
	}

	public override bool ShouldReceiveMouseEvents()
	{
		return state != ChiselHudState.Hidden && !covered;
	}

	public override bool ShouldReceiveKeyboardEvents()
	{
		return false;
	}
}
