using Cairo;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// A picture of a window that is drawn again while the window is open. The game's own custom drawing element never
/// frees its picture, so every window that had one left it on the graphics card for good.
/// </summary>
public sealed class RedrawnPicture : GuiElement
{
	private readonly DrawDelegateWithBounds draw;

	private int texture;

	public RedrawnPicture(ICoreClientAPI capi, ElementBounds bounds, DrawDelegateWithBounds draw)
		: base(capi, bounds)
	{
		this.draw = draw;
	}

	public override void ComposeElements(Context ctxStatic, ImageSurface surfaceStatic)
	{
		Bounds.CalcWorldBounds();
		Redraw();
	}

	/// <summary>The picture has a surface of its own: coordinates start at 0.</summary>
	public void Redraw()
	{
		using ImageSurface surface = new ImageSurface(Format.Argb32, Bounds.OuterWidthInt, Bounds.OuterHeightInt);
		using (Context ctx = new Context(surface))
		{
			draw(ctx, surface, Bounds);
			generateTexture(surface, ref texture);
		}
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		api.Render.Render2DTexture(texture, Bounds);
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
	}

	public override void Dispose()
	{
		base.Dispose();
		if (texture != 0)
		{
			api.Render.GLDeleteTexture(texture);
			texture = 0;
		}
	}
}
