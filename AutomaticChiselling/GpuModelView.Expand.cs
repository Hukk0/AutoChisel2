using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

/// <summary>The button in the preview's upper right corner: opens the model in the editor over the whole screen.</summary>
public sealed partial class GpuModelView
{
	/// <summary>What the button does; without it there is no button.</summary>
	public Action Expand;

	private LoadedTexture expandTex;

	private string expandSig;

	private double expandX, expandY;

	private bool expandShown;

	private bool OverExpandButton(double mx, double my)
	{
		double row = BarRow * GuiElement.scaled(1.0);
		return expandShown && mx >= expandX && mx < expandX + row && my >= expandY && my < expandY + row;
	}

	private bool ExpandMouseDown(MouseEvent args)
	{
		if (Expand == null || !OverExpandButton(args.X, args.Y))
		{
			return false;
		}
		if (args.Button == EnumMouseButton.Left)
		{
			Expand();
		}
		return true;
	}

	private void RenderExpandButton(double x, double y, double w)
	{
		expandShown = Expand != null && HasModel;
		if (!expandShown)
		{
			return;
		}
		double s = GuiElement.scaled(1.0);
		expandX = x + w - (BarRow + 2.0) * s;
		expandY = y + 2.0 * s;
		bool hover = drag == Drag.None && OverExpandButton(capi.Input.MouseX, capi.Input.MouseY);
		string hint = hover ? Lang.L("Edit the model", "Редактировать модель") : "";
		CairoFont font = CairoFont.WhiteDetailText();
		double row = BarRow * s, text = hover ? font.GetTextExtents(hint).Width + 10.0 * s : 0.0;
		// The hint stands to the left of the button.
		double wide = hover ? row + 4.0 * s + text : row;
		int tw = Math.Max(1, (int)Math.Round(wide)), th = Math.Max(1, (int)Math.Round(row));
		string sig = $"{tw}|{th}|{hint}";
		if (expandTex == null || expandTex.Disposed || sig != expandSig)
		{
			expandSig = sig;
			using ImageSurface surface = new ImageSurface(Format.Argb32, tw, th);
			using (Context ctx = new Context(surface))
			{
				double left = tw - row;
				ctx.SetSourceRGBA(0.05, 0.05, 0.07, 0.55);
				GuiElement.RoundRectangle(ctx, left, 0.0, row, row, 3.0 * s);
				ctx.Fill();
				double[] ink = GuiStyle.DialogDefaultTextColor;
				if (hover)
				{
					ctx.SetSourceRGBA(0.98, 0.8, 0.4, 1.0);
				}
				else
				{
					ctx.SetSourceRGBA(ink[0], ink[1], ink[2], 0.9);
				}
				ModelEditorDialog.DrawExpandIcon(ctx, left + 4.0 * s, 4.0 * s, 14.0 * s);
				if (hover)
				{
					font.SetupContext(ctx);
					FontExtents fe = ctx.FontExtents;
					ctx.SetSourceRGBA(0.05, 0.05, 0.07, 0.8);
					GuiElement.RoundRectangle(ctx, 0.0, 2.0 * s, text, row - 4.0 * s, 3.0 * s);
					ctx.Fill();
					ctx.SetSourceRGBA(0.9, 0.9, 0.9, 1.0);
					ctx.MoveTo(5.0 * s, (row - fe.Height) / 2.0 + fe.Ascent);
					ctx.ShowText(hint);
				}
			}
			expandTex ??= new LoadedTexture(capi);
			capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: false, ref expandTex);
		}
		capi.Render.Render2DTexturePremultipliedAlpha(expandTex.TextureId, (float)Math.Round(expandX + row - wide), (float)Math.Round(expandY), tw, th, 55f);
	}
}
