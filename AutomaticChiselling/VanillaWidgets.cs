using System;
using System.Linq;
using System.Reflection;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

/// <summary>Draws the look of the game's own widgets for boxes this mod handles itself.</summary>
public static class VanillaWidgets
{
    /// <summary>Gives access to the game's embossed edge, which is a protected helper of GuiElement.</summary>
    private sealed class Shaper : GuiElement
    {
        public Shaper(ICoreClientAPI capi)
            : base(capi, ElementBounds.Empty)
        {
        }

        public void Emboss(Context ctx, double x, double y, double w, double h, bool inverse, int depth, int radius)
        {
            EmbossRoundRectangleElement(ctx, x, y, w, h, inverse, depth, radius);
        }
    }

    private static Shaper shaper;

    /// <summary>Drops the helper element: it holds the api of the world it was made in.</summary>
    public static void Forget()
    {
        shaper = null;
    }

    /// <summary>
    /// Left edge and width (screen pixels) of the open list under a box at <paramref name="boxX"/>: from the outer edge
    /// of the "&lt;" button to the outer edge of the "&gt;" one, i.e. <paramref name="side"/> GUI units (gap + button)
    /// past the box on each side; kept on screen.
    /// </summary>
    public static (double x, double w) ListSpan(ICoreClientAPI capi, double boxX, double boxW, double side)
    {
        double s = GuiElement.scaled(1.0);
        double w = boxW + 2.0 * side * s;
        double x = boxX - side * s;
        x = Math.Max(0.0, Math.Min(x, capi.Render.FrameWidth - w));
        return (x, w);
    }

    /// <summary>
    /// A "&lt;" / "&gt;" button beside a dropdown box, exactly as high as the box (<paramref name="box"/> gives its
    /// top and height); <paramref name="x"/> and <paramref name="w"/> place it.
    /// </summary>
    public static GuiElementTextButton BoxArrowButton(ICoreClientAPI capi, string text, ActionConsumable onClick, double x, double w, ElementBounds box, CairoFont font = null)
    {
        font ??= CairoFont.ButtonText();
        CairoFont hover = font.Clone().WithColor(GuiStyle.ActiveButtonTextColor);
        return new FixedSizeTextButton(capi, text, font, hover, onClick, ElementBounds.Fixed(x, box.fixedY, w, box.fixedHeight), EnumButtonStyle.Small);
    }

    /// <summary>
    /// The game's dropdown hover bar (GuiElementListMenu): the dialog highlight colour at half alpha, filled. It is
    /// drawn over the line's text, which tints the text as in the game.
    /// </summary>
    public static void BuildListHoverTexture(ICoreClientAPI capi, int w, int h, ref LoadedTexture tex)
    {
        w = System.Math.Max(1, w);
        h = System.Math.Max(1, h);
        if (tex != null && tex.TextureId != 0 && tex.Width == w && tex.Height == h)
        {
            return;
        }
        using ImageSurface surface = new ImageSurface(Format.Argb32, w, h);
        using Context ctx = new Context(surface);
        double[] col = (double[])GuiStyle.DialogHighlightColor.Clone();
        col[3] = 0.5;
        ctx.SetSourceRGBA(col);
        GuiElement.RoundRectangle(ctx, 0.0, 0.0, w, h, 0.0);
        ctx.Fill();
        tex ??= new LoadedTexture(capi);
        capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: false, ref tex);
    }

    /// <summary>
    /// How far below the top of a line of <paramref name="font"/> the middle of its capital letters is, in screen
    /// pixels. Names are centred by this: the line's own box also holds the room under the letters, so centring that
    /// puts the name visibly too high.
    /// </summary>
    public static double CapMiddle(CairoFont font)
    {
        // The game draws a line at its top plus the whole pixels of the ascent.
        return Math.Floor(font.GetFontExtents().Ascent) - font.GetTextExtents("H").Height / 2.0;
    }

    /// <summary>
    /// A closed dropdown: the game's dark sunken box (as GuiElementDropDown draws it) with a small arrow on its
    /// right. Coordinates are screen pixels on the drawing surface.
    /// </summary>
    public static void DrawDropDownBox(ICoreClientAPI capi, Context ctx, double x, double y, double w, double h)
    {
        shaper ??= new Shaper(capi);
        ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.2);
        GuiElement.RoundRectangle(ctx, x, y, w, h, 3.0);
        ctx.Fill();
        shaper.Emboss(ctx, x, y, w, h, true, 1, 1);
        // Our own small arrow instead of the game's arrow button.
        double s = GuiElement.scaled(1.0);
        double ax = x + w - 14.0 * s;
        double ay = y + (h - 6.0 * s) / 2.0;
        ctx.NewPath();
        ctx.MoveTo(ax - 5.0 * s, ay);
        ctx.LineTo(ax + 5.0 * s, ay);
        ctx.LineTo(ax, ay + 6.0 * s);
        ctx.ClosePath();
        ctx.SetSourceRGBA(0.7, 0.75, 0.8, 0.9);
        ctx.Fill();
    }

    /// <summary>
    /// How far a name wider than its place is moved left now: still at first, then it moves to its end, waits,
    /// and starts over. <paramref name="startMs"/> is when the mouse came onto it; it is reset at the end of a round.
    /// </summary>
    public static double MarqueeShift(ICoreClientAPI capi, double over, ref long startMs)
    {
        if (over <= 0.0)
        {
            return 0.0;
        }
        const double pause = 600.0;
        const double hold = 1500.0;
        double speed = GuiElement.scaled(60.0) / 1000.0;
        double travel = over / speed;
        double t = capi.ElapsedMilliseconds - startMs;
        if (t >= pause + travel + hold)
        {
            startMs = capi.ElapsedMilliseconds;
            return 0.0;
        }
        return (t < pause) ? 0.0 : Math.Min(over, (t - pause) * speed);
    }
}

/// <summary>
/// The game's text button keeping the size it was given, with its caption in the middle. The game's one grows to its
/// text's box, so beside a dropdown box or a row label it was taller and its caption lower than the rest of the row.
/// </summary>
public sealed class FixedSizeTextButton : GuiElementTextButton
{
    /// <summary>Words are as large as the row labels: a larger one loses the tails of "у", "р", "g" at the button's edge.</summary>
    public const double WordSize = 20.0;

    // The game keeps both captions private; without them the button only loses the exact centring.
    private static readonly FieldInfo NormalText = typeof(GuiElementTextButton).GetField("normalText", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo PressedText = typeof(GuiElementTextButton).GetField("pressedText", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly double w, h;

    public FixedSizeTextButton(ICoreClientAPI capi, string text, CairoFont font, CairoFont hoverFont, ActionConsumable onClick, ElementBounds bounds, EnumButtonStyle style)
        : base(capi, text, Fit(text, font), Fit(text, hoverFont), onClick, bounds, style)
    {
        w = bounds.fixedWidth;
        h = bounds.fixedHeight;
    }

    /// <summary>Numbers and signs keep the font's size, words get <see cref="WordSize"/>.</summary>
    private static CairoFont Fit(string text, CairoFont font)
    {
        if (font.UnscaledFontsize <= WordSize || string.IsNullOrEmpty(text) || !text.Any(char.IsLetter))
        {
            return font;
        }
        CairoFont f = font.Clone();
        f.UnscaledFontsize = WordSize;
        return f;
    }

    public override void BeforeCalcBounds()
    {
        base.BeforeCalcBounds();
        Bounds.fixedWidth = w;
        Bounds.fixedHeight = h;
        Centre(NormalText?.GetValue(this) as GuiElementStaticText);
        Centre(PressedText?.GetValue(this) as GuiElementStaticText);
    }

    /// <summary>
    /// The game centres the caption in the grown height: give it the button's own. It also centres the part from the
    /// caption's highest letter down to the baseline, so ".acm" stood higher than ".json": every word is put on the
    /// baseline of a capital letter instead, and a lone sign ("-", "&lt;") is moved to the middle.
    /// </summary>
    private void Centre(GuiElementStaticText caption)
    {
        if (caption == null)
        {
            return;
        }
        string s = caption.GetText() ?? "";
        double shift = 0.0;
        if (s.Trim().Length > 0)
        {
            TextExtents te = caption.Font.GetTextExtents(s);
            bool sign = s.Length == 1 && !char.IsLetterOrDigit(s[0]);
            shift = sign ? -(te.YBearing + te.Height) / 2.0 : (caption.Font.GetTextExtents("H").Height + te.YBearing) / 2.0;
        }
        caption.Bounds.fixedHeight = h;
        caption.Bounds.fixedY = shift / GuiElement.scaled(1.0);
    }
}

/// <summary>
/// The game's own vertical scrollbar (the same element as on the pages), placed by hand over a list this mod draws
/// itself. Positions and heights are screen pixels; the value is how far the list is scrolled, in pixels.
/// </summary>
public sealed class ListScrollbar : IDisposable
{
    /// <summary>Width in GUI units (the pages use 20; a list is narrower).</summary>
    public const double Width = 16.0;

    private readonly ICoreClientAPI capi;

    private readonly GuiElementScrollbar bar;

    private LoadedTexture track;

    private double lastH = -1.0, lastScale = -1.0;

    private float lastVisible = -1f, lastTotal = -1f;

    /// <summary>While the bar itself is being laid out, its "changed" calls are not passed on.</summary>
    private bool quiet;

    private readonly Action<float> onValue;

    public ListScrollbar(ICoreClientAPI capi, Action<float> onValue)
    {
        this.capi = capi;
        this.onValue = onValue;
        bar = new GuiElementScrollbar(capi, delegate (float v)
        {
            if (!quiet)
            {
                this.onValue?.Invoke(v);
            }
        }, ElementBounds.Fixed(0.0, 0.0, Width, 10.0).WithEmptyParent());
    }

    /// <summary>The handle is held by the mouse.</summary>
    public bool Dragging => bar.mouseDownOnScrollbarHandle;

    /// <summary>
    /// Puts the bar at screen (x, y), <paramref name="h"/> high, for a list of <paramref name="total"/> pixels of which
    /// <paramref name="visible"/> show, scrolled by <paramref name="value"/> (ignored while the handle is dragged).
    /// </summary>
    public void Layout(double x, double y, double h, float visible, float total, float value)
    {
        double s = GuiElement.scaled(1.0);
        quiet = true;
        if (track == null || track.TextureId == 0 || Math.Abs(h - lastH) > 0.5 || s != lastScale || visible != lastVisible || total != lastTotal)
        {
            // Composed at 0,0 on its own surface, as the game's dropdown does with its scrollbar.
            bar.Bounds.fixedX = 0.0;
            bar.Bounds.fixedY = 0.0;
            bar.Bounds.fixedWidth = Width;
            bar.Bounds.fixedHeight = h / s;
            bar.Bounds.CalcWorldBounds();
            int w = Math.Max(1, (int)Math.Ceiling(bar.Bounds.OuterWidth));
            int hh = Math.Max(1, (int)Math.Ceiling(bar.Bounds.OuterHeight));
            using (ImageSurface surface = new ImageSurface(Format.Argb32, w, hh))
            using (Context ctx = new Context(surface))
            {
                bar.ComposeElements(ctx, surface);
                bar.SetHeights(visible, total);
                track ??= new LoadedTexture(capi);
                capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: false, ref track);
            }
            lastH = h;
            lastScale = s;
            lastVisible = visible;
            lastTotal = total;
        }
        bar.Bounds.fixedX = x / s;
        bar.Bounds.fixedY = y / s;
        bar.Bounds.CalcWorldBounds();
        if (!Dragging)
        {
            bar.CurrentYPosition = value;
        }
        quiet = false;
    }

    public void Render(float z)
    {
        if (track == null || track.TextureId == 0)
        {
            return;
        }
        capi.Render.Render2DTexturePremultipliedAlpha(track.TextureId, (float)bar.Bounds.renderX, (float)bar.Bounds.renderY, track.Width, track.Height, z);
        bar.zOffset = z + 1f - 200f;
        bar.RenderInteractiveElements(0f);
    }

    public bool Contains(double x, double y) => bar.Bounds.PointInside(x, y);

    /// <summary>A press on the bar grabs the handle (or moves it there); true when the press was on the bar.</summary>
    public bool MouseDown(MouseEvent args)
    {
        if (!Contains(args.X, args.Y))
        {
            return false;
        }
        bar.OnMouseDownOnElement(capi, args);
        args.Handled = true;
        return true;
    }

    public bool MouseMove(MouseEvent args)
    {
        if (!Dragging)
        {
            return false;
        }
        bar.OnMouseMove(capi, args);
        args.Handled = true;
        return true;
    }

    public bool MouseUp(MouseEvent args)
    {
        if (!Dragging)
        {
            return false;
        }
        bar.OnMouseUp(capi, args);
        args.Handled = true;
        return true;
    }

    public void Dispose()
    {
        track?.Dispose();
        track = null;
        bar.Dispose();
    }
}
