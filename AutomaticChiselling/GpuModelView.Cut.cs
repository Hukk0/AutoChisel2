using System;
using System.Collections.Generic;
using Cairo;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// Slicing the preview, like the section tool of 3D editors: on every axis only a range of the model is drawn,
/// and the opened walls get a filled face. Only the picture changes — neither the model nor what is built.
/// </summary>
public sealed partial class GpuModelView
{
	// ------------------------------------------------------------------ what is shown

	/// <summary>Slice mode: the bar is open and the ranges below apply (switching it off keeps them).</summary>
	private bool cutOn;

	/// <summary>Shown range of each axis as fractions of the model, so it survives a model re-made in another size.</summary>
	private readonly double[] cutLo = new double[3];

	private readonly double[] cutHi = new double[3] { 1.0, 1.0, 1.0 };

	/// <summary>The axis the slider moves. Height first: taking the roof off is the usual wish.</summary>
	private int cutAxis = 1;

	/// <summary>Shows the whole model again (another model came; the mode itself stays as it is).</summary>
	public void ResetCut()
	{
		for (int a = 0; a < 3; a++)
		{
			ResetCutAxis(a);
		}
	}

	private void ResetCutAxis(int a)
	{
		cutLo[a] = 0.0;
		cutHi[a] = 1.0;
	}

	private static int Dim(ModelPreview.SurfaceModel m, int axis)
	{
		return (axis == 0) ? (m.MaxX - m.MinX + 1) : ((axis == 1) ? (m.MaxY - m.MinY + 1) : (m.MaxZ - m.MinZ + 1));
	}

	/// <summary>Visible voxel layers lo..hi-1 of an axis, at least one.</summary>
	private void CutRange(ModelPreview.SurfaceModel m, int axis, out int lo, out int hi)
	{
		int dim = Dim(m, axis);
		lo = Math.Clamp((int)Math.Round(cutLo[axis] * dim), 0, dim - 1);
		hi = Math.Clamp((int)Math.Round(cutHi[axis] * dim), lo + 1, dim);
	}

	// ------------------------------------------------------------------ cut faces on the card

	private readonly int[] capVao = new int[6];

	private readonly int[] capVbo = new int[6];

	private readonly int[] capCount = new int[6];

	/// <summary>The cut face each buffer holds.</summary>
	private readonly PreviewCut.Key[] capKey = new PreviewCut.Key[6];

	// The slice being drawn. It follows the sliders as soon as its cut faces are ready, so a wall never
	// looks hollow while the slider moves.
	private bool drawnCut;

	private readonly int[] drawnLo = new int[3];

	private readonly int[] drawnHi = new int[3];

	/// <summary>The drawn slice (or none) is the one of the current model.</summary>
	private bool cutValid;

	private bool cutBusy;

	/// <summary>Another model: its cut faces have to be made anew.</summary>
	private void ForgetCut()
	{
		FreeCaps();
		drawnCut = false;
		cutValid = false;
	}

	/// <summary>Brings the drawn slice up to date. False while a changed model still waits for its first one.</summary>
	private bool UpdateCut(ModelPreview.SurfaceModel m, int level)
	{
		Span<int> lo = stackalloc int[3];
		Span<int> hi = stackalloc int[3];
		bool active = false;
		for (int a = 0; a < 3; a++)
		{
			CutRange(m, a, out lo[a], out hi[a]);
			active |= lo[a] > 0 || hi[a] < Dim(m, a);
		}
		if (!cutOn || !active)
		{
			if (drawnCut)
			{
				drawnCut = false;
				FreeCaps();
				dirty = true;
			}
			cutValid = true;
			return true;
		}
		PreviewCut.Key[] keys = new PreviewCut.Key[6];
		bool same = cutValid && drawnCut;
		for (int p = 0; p < 6; p++)
		{
			keys[p] = PreviewCut.KeyFor(m, p, lo, hi, level);
			same &= keys[p] == capKey[p];
		}
		for (int a = 0; a < 3; a++)
		{
			same &= lo[a] == drawnLo[a] && hi[a] == drawnHi[a];
		}
		if (!same && !cutBusy)
		{
			StartCut(m, keys, lo.ToArray(), hi.ToArray());
		}
		return cutValid;
	}

	private void StartCut(ModelPreview.SurfaceModel m, PreviewCut.Key[] keys, int[] lo, int[] hi)
	{
		bool[] make = new bool[6];
		bool any = false;
		for (int p = 0; p < 6; p++)
		{
			make[p] = keys[p].Active && keys[p] != capKey[p];
			any |= make[p];
		}
		if (!any)
		{
			ShowCut(keys, make, null, lo, hi);
			return;
		}
		// Null when the model was rebuilt meanwhile: the slice is then shown without its filled faces.
		IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks = m.Blocks;
		int gen = modelGen;
		int bx = baseX, by = baseY, bz = baseZ;
		cutBusy = true;
		BackgroundWork.RunModel(capi, delegate
		{
			ushort[][] data = new ushort[6][];
			for (int p = 0; p < 6 && blocks != null; p++)
			{
				if (make[p])
				{
					data[p] = PreviewCut.Build(blocks, p, keys[p], bx, by, bz);
				}
			}
			return data;
		}, delegate (ushort[][] data)
		{
			cutBusy = false;
			if (!disposed && gen == modelGen)
			{
				ShowCut(keys, make, data, lo, hi);
			}
		}, delegate
		{
			cutBusy = false;
			if (!disposed && gen == modelGen)
			{
				ShowCut(keys, make, null, lo, hi);
			}
		}, superseded: previewWork.Token);
	}

	private void ShowCut(PreviewCut.Key[] keys, bool[] made, ushort[][] data, int[] lo, int[] hi)
	{
		for (int p = 0; p < 6; p++)
		{
			if (made[p])
			{
				UploadCap(p, data?[p]);
				capKey[p] = keys[p];
			}
			else if (!keys[p].Active)
			{
				FreeCap(p);
			}
		}
		Array.Copy(lo, drawnLo, 3);
		Array.Copy(hi, drawnHi, 3);
		drawnCut = true;
		cutValid = true;
		dirty = true;
	}

	private void UploadCap(int p, ushort[] data)
	{
		if (data == null || data.Length == 0)
		{
			FreeCap(p);
			return;
		}
		GL.GetInteger(GetPName.VertexArrayBinding, out int prevVao);
		GL.GetInteger(GetPName.ArrayBufferBinding, out int prevBuf);
		if (capVao[p] == 0)
		{
			capVao[p] = GL.GenVertexArray();
			capVbo[p] = GL.GenBuffer();
		}
		GL.BindVertexArray(capVao[p]);
		GL.BindBuffer(BufferTarget.ArrayBuffer, capVbo[p]);
		GL.BufferData(BufferTarget.ArrayBuffer, data.Length * sizeof(ushort), data, BufferUsageHint.DynamicDraw);
		GL.EnableVertexAttribArray(0);
		GL.VertexAttribIPointer(0, 4, VertexAttribIntegerType.UnsignedShort, 4 * sizeof(ushort), IntPtr.Zero);
		GL.VertexAttribDivisor(0, 1);
		GL.BindVertexArray(prevVao);
		GL.BindBuffer(BufferTarget.ArrayBuffer, prevBuf);
		capCount[p] = data.Length / 4;
	}

	private void FreeCap(int p)
	{
		if (capVao[p] != 0)
		{
			GL.DeleteVertexArray(capVao[p]);
			GL.DeleteBuffer(capVbo[p]);
		}
		capVao[p] = capVbo[p] = capCount[p] = 0;
		capKey[p] = default;
	}

	private void FreeCaps()
	{
		for (int p = 0; p < 6; p++)
		{
			FreeCap(p);
		}
	}

	private void FreeCut()
	{
		FreeCaps();
		barTex?.Dispose();
		barTex = null;
	}

	/// <summary>The planes of the slice for the model's own faces (far away on every side without one).</summary>
	private void SetCutUniforms(ModelPreview.SurfaceModel m)
	{
		float ox = m.MinX - baseX, oy = m.MinY - baseY, oz = m.MinZ - baseZ;
		for (int i = 0; i < 6; i++)
		{
			SetCap(EnableCap.ClipDistance0 + i, drawnCut);
		}
		if (drawnCut)
		{
			GL.Uniform3(shader.CutLo, OpenSide(drawnLo[0] > 0, ox + drawnLo[0], -1f), OpenSide(drawnLo[1] > 0, oy + drawnLo[1], -1f), OpenSide(drawnLo[2] > 0, oz + drawnLo[2], -1f));
			GL.Uniform3(shader.CutHi, OpenSide(drawnHi[0] < Dim(m, 0), ox + drawnHi[0], 1f), OpenSide(drawnHi[1] < Dim(m, 1), oy + drawnHi[1], 1f), OpenSide(drawnHi[2] < Dim(m, 2), oz + drawnHi[2], 1f));
		}
		GL.Uniform4(shader.Cap, 0f, 0f, 0f, -1e9f);
	}

	/// <summary>Where nothing is cut off the plane is far away: coarse cells reach past the model's edge.</summary>
	private static float OpenSide(bool cut, float at, float side)
	{
		return cut ? at : (side * 1e6f);
	}

	private void DrawCutFaces()
	{
		if (!drawnCut)
		{
			return;
		}
		GL.Uniform1(shader.PerFace, 0);
		for (int p = 0; p < 6; p++)
		{
			if (capCount[p] == 0)
			{
				continue;
			}
			int axis = p >> 1;
			int origin = (axis == 0) ? baseX : ((axis == 1) ? baseY : baseZ);
			// Upper side: the far edge of its layer; lower side: the near edge.
			float plane = capKey[p].From - origin + (((p & 1) == 0) ? 1 : 0);
			GL.Uniform4(shader.Cap, (axis == 0) ? 1f : 0f, (axis == 1) ? 1f : 0f, (axis == 2) ? 1f : 0f, plane);
			GL.Uniform1(shader.Cell, (float)(1 << capKey[p].PlaneLevel));
			GL.BindVertexArray(capVao[p]);
			GL.DrawArraysInstanced(PrimitiveType.Triangles, 0, 18, capCount[p]);
		}
	}

	// ------------------------------------------------------------------ the bar at the bottom of the preview

	private enum BarPart { None, Toggle, AxisX, AxisY, AxisZ, Slider, Reset, Gap }

	private LoadedTexture barTex;

	private string barSig;

	/// <summary>The bar's rectangle on screen (its top line is the hint), set when it is drawn.</summary>
	private double barX, barY, barW;

	// Sizes in GUI units.
	private const double BarRow = 22.0, BarHint = 18.0, BarAxisW = 20.0, BarKnob = 5.0;

	private double TrackX0 => barX + GuiElement.scaled(BarRow + 6.0 + 3.0 * (BarAxisW + 2.0) + 4.0 + BarKnob);

	private double TrackX1 => barX + barW - GuiElement.scaled(BarRow + 4.0 + BarKnob);

	private enum Grab { Lo, Hi, Both }

	private Grab grab;

	private double grabX, grabLo, grabHi;

	private BarPart PartAt(double mx, double my)
	{
		if (barW <= 0.0 || model == null)
		{
			return BarPart.None;
		}
		double s = GuiElement.scaled(1.0);
		double top = barY + BarHint * s;
		if (my < top || my >= top + BarRow * s || mx < barX || mx >= barX + barW)
		{
			return BarPart.None;
		}
		double ux = (mx - barX) / s;
		if (ux < BarRow)
		{
			return BarPart.Toggle;
		}
		if (!cutOn)
		{
			return BarPart.None;
		}
		ux -= BarRow + 6.0;
		for (int a = 0; a < 3; a++)
		{
			if (ux >= a * (BarAxisW + 2.0) && ux < a * (BarAxisW + 2.0) + BarAxisW)
			{
				return BarPart.AxisX + a;
			}
		}
		if (mx >= TrackX0 - BarKnob * s && mx <= TrackX1 + BarKnob * s)
		{
			return BarPart.Slider;
		}
		return (mx >= barX + barW - BarRow * s) ? BarPart.Reset : BarPart.Gap;
	}

	/// <summary>A press on the bar. True when it was the bar's.</summary>
	private bool CutMouseDown(MouseEvent args)
	{
		BarPart part = PartAt(args.X, args.Y);
		if (part == BarPart.None)
		{
			return false;
		}
		bool left = args.Button == EnumMouseButton.Left;
		switch (part)
		{
		case BarPart.Toggle:
			if (left)
			{
				cutOn = !cutOn;
			}
			break;
		case BarPart.AxisX:
		case BarPart.AxisY:
		case BarPart.AxisZ:
			if (left)
			{
				cutAxis = part - BarPart.AxisX;
			}
			else
			{
				ResetCutAxis(part - BarPart.AxisX);
			}
			break;
		case BarPart.Reset:
			if (left)
			{
				ResetCut();
			}
			break;
		case BarPart.Slider:
			if (!left)
			{
				ResetCutAxis(cutAxis);
				break;
			}
			double f = TrackValue(args.X);
			double grip = (BarKnob + 3.0) * GuiElement.scaled(1.0) / Math.Max(1.0, TrackX1 - TrackX0);
			double lo = cutLo[cutAxis], hi = cutHi[cutAxis];
			if (f > lo + grip && f < hi - grip && (lo > 0.0 || hi < 1.0))
			{
				// Between the ends: the whole slice moves.
				grab = Grab.Both;
			}
			else
			{
				grab = (Math.Abs(f - lo) < Math.Abs(f - hi) || (lo == hi && f < lo)) ? Grab.Lo : Grab.Hi;
			}
			grabX = args.X;
			grabLo = lo;
			grabHi = hi;
			drag = Drag.Cut;
			if (Math.Abs(f - ((grab == Grab.Lo) ? lo : hi)) > grip)
			{
				// Pressed beside the ends: the nearer one jumps there.
				grabX = TrackX0 + ((grab == Grab.Lo) ? lo : hi) * (TrackX1 - TrackX0);
				if (grab == Grab.Both)
				{
					grabX = args.X;
				}
				CutMouseMove(args.X);
			}
			break;
		}
		return true;
	}

	private double TrackValue(double mx)
	{
		return Math.Clamp((mx - TrackX0) / Math.Max(1.0, TrackX1 - TrackX0), 0.0, 1.0);
	}

	private void CutMouseMove(double mx)
	{
		if (model == null)
		{
			return;
		}
		double by = (mx - grabX) / Math.Max(1.0, TrackX1 - TrackX0);
		double one = 1.0 / Dim(model, cutAxis);
		switch (grab)
		{
		case Grab.Lo:
			cutLo[cutAxis] = Math.Clamp(grabLo + by, 0.0, Math.Max(0.0, cutHi[cutAxis] - one));
			break;
		case Grab.Hi:
			cutHi[cutAxis] = Math.Clamp(grabHi + by, Math.Min(1.0, cutLo[cutAxis] + one), 1.0);
			break;
		default:
			by = Math.Clamp(by, -grabLo, 1.0 - grabHi);
			cutLo[cutAxis] = grabLo + by;
			cutHi[cutAxis] = grabHi + by;
			break;
		}
	}

	/// <summary>The wheel over the slider: the end nearer to the mouse moves by a voxel (Shift: by a block).</summary>
	private bool CutMouseWheel(double mx, double my, float delta)
	{
		BarPart part = PartAt(mx, my);
		if (part == BarPart.None || part == BarPart.Toggle)
		{
			return false;
		}
		if (part == BarPart.Slider && model != null && delta != 0f && drag == Drag.None)
		{
			bool[] keys = capi.Input.KeyboardKeyStateRaw;
			bool shift = keys != null && (keys[(int)GlKeys.ShiftLeft] || keys[(int)GlKeys.ShiftRight]);
			int step = Math.Sign(delta) * (shift ? 16 : 1);
			CutRange(model, cutAxis, out int lo, out int hi);
			int dim = Dim(model, cutAxis);
			double f = TrackValue(mx);
			if (Math.Abs(f - cutLo[cutAxis]) < Math.Abs(f - cutHi[cutAxis]))
			{
				cutLo[cutAxis] = (double)Math.Clamp(lo + step, 0, hi - 1) / dim;
			}
			else
			{
				cutHi[cutAxis] = (double)Math.Clamp(hi + step, lo + 1, dim) / dim;
			}
		}
		return true;
	}

	private string BarHintText(BarPart hover, int lo, int hi, int dim)
	{
		if (drag == Drag.Cut)
		{
			return Lang.L($"{"XYZ"[cutAxis]}: {lo + 1}–{hi} of {dim}", $"{"XYZ"[cutAxis]}: {lo + 1}–{hi} из {dim}");
		}
		return hover switch
		{
			BarPart.Toggle => Lang.L("Slice: look inside (preview only)", "Срез: заглянуть внутрь (только превью)"),
			BarPart.AxisX => Lang.L("X, width · RMB: reset", "X, ширина · ПКМ: сброс"),
			BarPart.AxisY => Lang.L("Y, height · RMB: reset", "Y, высота · ПКМ: сброс"),
			BarPart.AxisZ => Lang.L("Z, depth · RMB: reset", "Z, глубина · ПКМ: сброс"),
			BarPart.Reset => Lang.L("Show the whole model", "Показать модель целиком"),
			BarPart.Slider => Lang.L($"{"XYZ"[cutAxis]}: {lo + 1}–{hi} of {dim} · wheel ±1, Shift ±16", $"{"XYZ"[cutAxis]}: {lo + 1}–{hi} из {dim} · колесо ±1, Shift ±16"),
			_ => "",
		};
	}

	/// <summary>Draws the bar over the bottom of the picture (x, y, w, h in screen pixels).</summary>
	private void RenderCutBar(double x, double y, double w, double h)
	{
		ModelPreview.SurfaceModel m = model;
		double s = GuiElement.scaled(1.0);
		barX = x + 2.0 * s;
		barW = w - 4.0 * s;
		barY = y + h - (BarRow + BarHint + 2.0) * s;
		BarPart hover = (drag == Drag.None) ? PartAt(capi.Input.MouseX, capi.Input.MouseY) : BarPart.None;
		CutRange(m, cutAxis, out int lo, out int hi);
		string hint = BarHintText(hover, lo, hi, Dim(m, cutAxis));
		int tw = Math.Max(1, (int)Math.Round(barW)), th = Math.Max(1, (int)Math.Round((BarRow + BarHint) * s));
		string sig = $"{tw}|{th}|{cutOn}|{cutAxis}|{(int)hover}|{drag == Drag.Cut}|{hint}|{cutLo[0]:R}|{cutHi[0]:R}|{cutLo[1]:R}|{cutHi[1]:R}|{cutLo[2]:R}|{cutHi[2]:R}";
		if (barTex == null || barTex.Disposed || sig != barSig)
		{
			barSig = sig;
			using ImageSurface surface = new ImageSurface(Format.Argb32, tw, th);
			using (Context ctx = new Context(surface))
			{
				DrawCutBar(ctx, s, hover, hint);
			}
			barTex ??= new LoadedTexture(capi);
			capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: false, ref barTex);
		}
		capi.Render.Render2DTexturePremultipliedAlpha(barTex.TextureId, (float)Math.Round(barX), (float)Math.Round(barY), tw, th, 55f);
	}

	private static readonly double[][] AxisColour =
	{
		new double[3] { 0.90, 0.42, 0.38 },
		new double[3] { 0.52, 0.80, 0.42 },
		new double[3] { 0.45, 0.64, 0.95 }
	};

	private void DrawCutBar(Context ctx, double s, BarPart hover, string hint)
	{
		double top = BarHint * s, row = BarRow * s;
		void Box(double bx, double bw, double alpha)
		{
			ctx.SetSourceRGBA(0.05, 0.05, 0.07, alpha);
			GuiElement.RoundRectangle(ctx, bx, top, bw, row, 3.0 * s);
			ctx.Fill();
		}
		if (cutOn)
		{
			Box(0.0, barW, 0.72);
		}
		else
		{
			Box(0.0, row, 0.55);
		}
		double[] normal = GuiStyle.DialogDefaultTextColor;
		void Ink(bool lit)
		{
			if (lit)
			{
				ctx.SetSourceRGBA(0.98, 0.8, 0.4, 1.0);
			}
			else
			{
				ctx.SetSourceRGBA(normal[0], normal[1], normal[2], 0.9);
			}
		}
		Ink(cutOn || hover == BarPart.Toggle);
		DrawSliceIcon(ctx, 4.0 * s, top + 4.0 * s, 14.0 * s);
		CairoFont font = CairoFont.WhiteDetailText();
		font.SetupContext(ctx);
		FontExtents fe = ctx.FontExtents;
		if (hint.Length > 0)
		{
			TextExtents te = ctx.TextExtents(hint);
			ctx.SetSourceRGBA(0.05, 0.05, 0.07, 0.8);
			GuiElement.RoundRectangle(ctx, 0.0, 0.0, Math.Min(barW, te.Width + 10.0 * s), top - 2.0 * s, 3.0 * s);
			ctx.Fill();
			ctx.SetSourceRGBA(0.9, 0.9, 0.9, 1.0);
			ctx.MoveTo(5.0 * s, (top - 2.0 * s - fe.Height) / 2.0 + fe.Ascent);
			ctx.ShowText(hint);
		}
		if (!cutOn)
		{
			return;
		}
		// Axis buttons: the chosen one is filled, a dot marks an axis that is cut.
		for (int a = 0; a < 3; a++)
		{
			double bx = (BarRow + 6.0 + a * (BarAxisW + 2.0)) * s;
			double[] c = AxisColour[a];
			bool lit = hover == BarPart.AxisX + a;
			if (a == cutAxis || lit)
			{
				ctx.SetSourceRGBA(c[0], c[1], c[2], (a == cutAxis) ? 0.45 : 0.2);
				GuiElement.RoundRectangle(ctx, bx, top + 2.0 * s, BarAxisW * s, row - 4.0 * s, 2.0 * s);
				ctx.Fill();
			}
			string letter = "XYZ".Substring(a, 1);
			TextExtents te = ctx.TextExtents(letter);
			ctx.SetSourceRGBA((a == cutAxis) ? 1.0 : c[0], (a == cutAxis) ? 1.0 : c[1], (a == cutAxis) ? 1.0 : c[2], 1.0);
			ctx.MoveTo(bx + (BarAxisW * s - te.Width) / 2.0 - te.XBearing, top + (row - fe.Height) / 2.0 + fe.Ascent);
			ctx.ShowText(letter);
			if (cutLo[a] > 0.0 || cutHi[a] < 1.0)
			{
				ctx.SetSourceRGBA(0.98, 0.8, 0.4, 1.0);
				ctx.Arc(bx + (BarAxisW - 3.5) * s, top + 5.0 * s, 2.0 * s, 0.0, Math.PI * 2.0);
				ctx.Fill();
			}
		}
		// The slider: the shown part is coloured, its two ends are knobs.
		double x0 = TrackX0 - barX, x1 = TrackX1 - barX, mid = top + row / 2.0;
		double kl = x0 + cutLo[cutAxis] * (x1 - x0), kh = x0 + cutHi[cutAxis] * (x1 - x0);
		double[] ac = AxisColour[cutAxis];
		ctx.SetSourceRGBA(0.35, 0.35, 0.38, 1.0);
		GuiElement.RoundRectangle(ctx, x0, mid - 2.0 * s, x1 - x0, 4.0 * s, 2.0 * s);
		ctx.Fill();
		ctx.SetSourceRGBA(ac[0], ac[1], ac[2], 0.9);
		ctx.Rectangle(kl, mid - 2.0 * s, Math.Max(1.0, kh - kl), 4.0 * s);
		ctx.Fill();
		bool grabbed = drag == Drag.Cut || hover == BarPart.Slider;
		for (int k = 0; k < 2; k++)
		{
			Ink(grabbed);
			GuiElement.RoundRectangle(ctx, ((k == 0) ? kl : kh) - 3.0 * s, mid - 7.0 * s, 6.0 * s, 14.0 * s, 2.0 * s);
			ctx.FillPreserve();
			ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.6);
			ctx.LineWidth = 1.0;
			ctx.Stroke();
		}
		Ink(hover == BarPart.Reset);
		ModelBrowserDialog.DrawResetIcon(ctx, barW - row + 4.0 * s, top + 4.0 * s, 14.0 * s);
	}

	/// <summary>A solid square cut in two by a slanting slit.</summary>
	private static void DrawSliceIcon(Context ctx, double x, double y, double size)
	{
		// The slit runs from the lower left to the upper right; its ends are at these heights.
		double left = y + size * 0.7;
		double right = y + size * 0.2;
		double gap = Math.Max(1.5, size * 0.16);
		ctx.NewPath();
		ctx.MoveTo(x, y);
		ctx.LineTo(x + size, y);
		ctx.LineTo(x + size, right);
		ctx.LineTo(x, left);
		ctx.ClosePath();
		ctx.MoveTo(x, left + gap);
		ctx.LineTo(x + size, right + gap);
		ctx.LineTo(x + size, y + size);
		ctx.LineTo(x, y + size);
		ctx.ClosePath();
		ctx.Fill();
	}
}
