using System;
using Cairo;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// The game's title bar with the title at a given distance from the window edge. The game always starts it at 20,
/// which stands out in a window whose contents start elsewhere.
/// </summary>
public sealed class EdgeTitleBar : GuiElementDialogTitleBar
{
	private readonly string title;

	private readonly double left;

	public EdgeTitleBar(ICoreClientAPI capi, string title, double left, GuiComposer composer, Action onClose)
		: base(capi, "", composer, onClose)
	{
		this.title = title;
		this.left = left;
	}

	public override void ComposeTextElements(Context ctx, ImageSurface surface)
	{
		// Bar, icons and the move menu are the game's own; only the text is drawn here, at the game's height.
		base.ComposeTextElements(ctx, surface);
		Font.SetupContext(ctx);
		// Letters have a small empty margin on the left: without it the first letter itself stands on the edge.
		double x = scaled(left) - ctx.TextExtents(title).XBearing;
		DrawTextLineAt(ctx, title, x, (Bounds.InnerHeight - Font.GetFontExtents().Height) / 2.0 + scaled(1.0));
	}
}
