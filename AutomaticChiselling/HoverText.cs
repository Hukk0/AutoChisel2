using System;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// One line of text kept inside its bounds and centred in their height. A text that does not fit ends with "…";
/// while the mouse is on it the whole text scrolls to its end, waits, and starts over.
/// </summary>
public sealed class HoverText : GuiElement
{
    private readonly CairoFont font;

    private readonly Func<bool> hovered;

    private readonly double middle;

    private string text = "";

    private Func<CairoFont, double, string> shorten;

    /// <summary>Made when first drawn: a long list has many lines out of view.</summary>
    private LoadedTexture whole, cut;

    /// <summary>When the mouse came onto the text, -1 while it is elsewhere.</summary>
    private long hoverStart = -1;

    /// <param name="hovered">The mouse is on the text (or the box it is in) and nothing lies over it.</param>
    public HoverText(ICoreClientAPI capi, CairoFont font, ElementBounds bounds, Func<bool> hovered)
        : base(capi, bounds)
    {
        this.font = font;
        this.hovered = hovered;
        middle = VanillaWidgets.CapMiddle(font);
    }

    /// <summary><paramref name="shortened"/> makes the line for a given width (unscaled) when <paramref name="value"/>
    /// does not fit; without it the end of the text is cut.</summary>
    public void SetText(string value, Func<CairoFont, double, string> shortened = null)
    {
        value ??= "";
        shorten = shortened;
        if (value == text)
        {
            return;
        }
        text = value;
        hoverStart = -1;
        DropTextures();
    }

    public override void RenderInteractiveElements(float deltaTime)
    {
        if (text.Length == 0 || OutOfView())
        {
            return;
        }
        whole ??= api.Gui.TextTexture.GenTextTexture(text, font);
        LoadedTexture tex = whole;
        double over = whole.Width - Bounds.InnerWidth;
        double shift = 0.0;
        if (over > 0.0)
        {
            if (hovered())
            {
                if (hoverStart < 0)
                {
                    hoverStart = api.ElapsedMilliseconds;
                }
                shift = VanillaWidgets.MarqueeShift(api, over, ref hoverStart);
            }
            else
            {
                hoverStart = -1;
                double room = Bounds.InnerWidth / scaled(1.0);
                cut ??= api.Gui.TextTexture.GenTextTexture(shorten?.Invoke(font, room) ?? ModelBrowserDialog.Ellipsize(font, text, room), font);
                tex = cut;
            }
        }
        api.Render.PushScissor(Bounds, stacking: true);
        api.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, (float)(Bounds.renderX - shift), (float)Math.Round(Bounds.renderY + Bounds.InnerHeight / 2.0 - middle), tex.Width, tex.Height);
        api.Render.PopScissor();
    }

    private bool OutOfView()
    {
        ElementBounds clip = InsideClipBounds;
        return clip != null && (Bounds.renderY + Bounds.InnerHeight <= clip.renderY || Bounds.renderY >= clip.renderY + clip.InnerHeight);
    }

    private void DropTextures()
    {
        whole?.Dispose();
        whole = null;
        cut?.Dispose();
        cut = null;
    }

    public override void Dispose()
    {
        DropTextures();
        base.Dispose();
    }
}
