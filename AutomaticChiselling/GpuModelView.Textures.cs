using System;
using System.Buffers;
using System.Linq;
using Cairo;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

/// <summary>
/// The preview with the real textures of the chosen blocks, laid out as the game lays them on chiselled blocks, and the
/// button in the upper left corner that switches between them and the blocks' flat colours. The button is only
/// there when the colours have blocks: a model shown in its own colours has no textures.
/// </summary>
public sealed partial class GpuModelView
{
	/// <summary>Block per palette index (null entries keep their flat colour); null when no colour has a block.</summary>
	private Block[] blocks;

	private BlockTextureSet textures;

	/// <summary>The textures could not be made for <see cref="blocks"/>: flat colours until other blocks come.</summary>
	private bool texturesFailed;

	private bool drawnTextured;

	private bool TexturesOffered => blocks != null && !texturesFailed && !texturedFailed;

	private void SetBlocks(Block[] value)
	{
		if (value != null && value.All(b => b == null))
		{
			value = null;
		}
		if (value == blocks || (value != null && blocks != null && value.AsSpan().SequenceEqual(blocks)))
		{
			return;
		}
		blocks = value;
		FreeTextures();
	}

	private void FreeTextures()
	{
		ForgetBehindGlass();
		ForgetGlassPoints();
		ForgetWhole();
		hasGlassFor = default;
		textures?.Dispose();
		textures = null;
		texturesFailed = false;
	}

	/// <summary>True when this frame is drawn with textures; makes them on first use.</summary>
	private bool PrepareTextures()
	{
		if (!TexturesOffered || !ModSettings.Instance.PreviewBlockTextures || !EnsureTextured(capi))
		{
			return false;
		}
		if (textures == null)
		{
			try
			{
				textures = BlockTextureSet.Create(capi, blocks);
			}
			catch (Exception e)
			{
				capi.Logger.Warning("[AutoChisel] Preview without block textures: " + e.Message);
			}
			texturesFailed = textures == null || textures.Layers == 0 || (textures.Translucent != null && !EnsureGlass(capi));
			dirty = true;
		}
		return !texturesFailed;
	}

	// ------------------------------------------------------------------ drawing

	private const int TextureUnits = 4;

	/// <summary>What the textured drawing changes besides the state <see cref="DrawToTexture"/> puts back itself.</summary>
	private sealed class UnitState
	{
		private readonly int[] flat = new int[TextureUnits], array = new int[TextureUnits], sampler = new int[TextureUnits];

		private readonly int srcRgb, dstRgb, srcAlpha, dstAlpha;

		public UnitState()
		{
			for (int i = 0; i < TextureUnits; i++)
			{
				GL.ActiveTexture(TextureUnit.Texture0 + i);
				GL.GetInteger(GetPName.TextureBinding2D, out flat[i]);
				GL.GetInteger(GetPName.TextureBinding2DArray, out array[i]);
				GL.GetInteger(GetPName.SamplerBinding, out sampler[i]);
				// A sampler the game left on the unit would replace the texture's own filtering.
				GL.BindSampler(i, 0);
			}
			GL.ActiveTexture(TextureUnit.Texture0);
			GL.GetInteger(GetPName.BlendSrcRgb, out srcRgb);
			GL.GetInteger(GetPName.BlendDstRgb, out dstRgb);
			GL.GetInteger(GetPName.BlendSrcAlpha, out srcAlpha);
			GL.GetInteger(GetPName.BlendDstAlpha, out dstAlpha);
		}

		public void Restore()
		{
			for (int i = 0; i < TextureUnits; i++)
			{
				GL.ActiveTexture(TextureUnit.Texture0 + i);
				GL.BindTexture(TextureTarget.Texture2D, flat[i]);
				GL.BindTexture(TextureTarget.Texture2DArray, array[i]);
				GL.BindSampler(i, sampler[i]);
			}
			GL.ActiveTexture(TextureUnit.Texture0);
			GL.BlendFuncSeparate((BlendingFactorSrc)srcRgb, (BlendingFactorDest)dstRgb, (BlendingFactorSrc)srcAlpha, (BlendingFactorDest)dstAlpha);
		}
	}

	/// <summary>Binds the textures for <see cref="textured"/>, which is in use.</summary>
	private void BindTextures()
	{
		GL.ActiveTexture(TextureUnit.Texture1);
		GL.BindTexture(TextureTarget.Texture2D, textures.Table);
		GL.ActiveTexture(TextureUnit.Texture2);
		GL.BindTexture(TextureTarget.Texture2D, textures.List);
		GL.ActiveTexture(TextureUnit.Texture3);
		GL.BindTexture(TextureTarget.Texture2DArray, textures.Layers);
		GL.ActiveTexture(TextureUnit.Texture0);
		GL.Uniform1(textured.Table, 1);
		GL.Uniform1(textured.List, 2);
		GL.Uniform1(textured.Layers, 3);
		GL.Uniform3(textured.BlockBase, baseX >> 4, baseY >> 4, baseZ >> 4);
		GL.Uniform1(textured.Pass, 0);
	}

	/// <summary>
	/// Glass and ice over the finished picture, put together as the game does it (oit.fsh, transparentcompose.fsh, seen
	/// from near): both sides of every layer count, their colours are averaged by opacity, and together they hide
	/// what a stack of them would. So the order they are drawn in doesn't matter.
	/// </summary>
	private void DrawTranslucent(ModelPreview.SurfaceModel m, int level, int w, int h, bool withWhole)
	{
		EnsureGlassFbo(w, h);
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, glassFbo);
		GL.ClearColor(0f, 0f, 0f, 1f);
		GL.Clear(ClearBufferMask.ColorBufferBit);
		// Colours and opacities are summed, the share still showing through (alpha, 1 at first) is multiplied.
		GL.DepthMask(false);
		GL.Enable(EnableCap.Blend);
		GL.BlendFuncSeparate(BlendingFactorSrc.One, BlendingFactorDest.One, BlendingFactorSrc.Zero, BlendingFactorDest.OneMinusSrcAlpha);
		GL.Uniform1(textured.Pass, 1);
		RequestGlassPoints(m, level);
		bool own = glassPointsReady;
		int points = own ? glassPointsVao : vao[level], count = own ? glassPointsCount : instances[level];
		DrawFaces(m, level, points, count);
		// The far sides of the glass.
		GL.Uniform3(textured.Sign, -viewSign[0], -viewSign[1], -viewSign[2]);
		DrawFaces(m, level, points, count);
		if (withWhole)
		{
			DrawWhole(m, 1);
		}

		GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
		GL.Disable(EnableCap.DepthTest);
		for (int i = 0; i < 6; i++)
		{
			GL.Disable(EnableCap.ClipDistance0 + i);
		}
		GL.UseProgram(glass.Program);
		GL.Uniform1(glass.Sum, 0);
		GL.Uniform1(glass.Weight, 1);
		GL.ActiveTexture(TextureUnit.Texture1);
		GL.BindTexture(TextureTarget.Texture2D, glassWeight);
		GL.ActiveTexture(TextureUnit.Texture0);
		GL.BindTexture(TextureTarget.Texture2D, glassSum);
		// The picture has premultiplied alpha.
		GL.BlendFuncSeparate(BlendingFactorSrc.One, BlendingFactorDest.OneMinusSrcAlpha, BlendingFactorSrc.One, BlendingFactorDest.OneMinusSrcAlpha);
		GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
	}

	// ------------------------------------------------------------------ glass over the picture

	private static Shader glass;

	private static bool glassFailed;

	private const string GlassVertex = @"
void main()
{
    gl_Position = vec4(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0, 0.0, 1.0);
}
";

	private const string GlassFragment = @"
uniform sampler2D uSum;
uniform sampler2D uWeight;
out vec4 fragColor;
void main()
{
    vec4 sum = texelFetch(uSum, ivec2(gl_FragCoord.xy), 0);
    float weight = texelFetch(uWeight, ivec2(gl_FragCoord.xy), 0).r;
    if (weight < 0.0001) discard;
    float cover = 1.0 - sum.a;
    fragColor = vec4(sum.rgb / weight * cover, cover);
}
";

	private static bool EnsureGlass(ICoreClientAPI capi)
	{
		if (glass == null && !glassFailed)
		{
			glass = Link(capi, GlassVertex, GlassFragment);
			glassFailed = glass == null;
		}
		return glass != null;
	}

	private int glassFbo, glassSum, glassWeight;

	private void EnsureGlassFbo(int w, int h)
	{
		if (glassFbo != 0)
		{
			return;
		}
		glassSum = GlassTarget(PixelInternalFormat.Rgba16f, w, h);
		glassWeight = GlassTarget(PixelInternalFormat.R16f, w, h);
		glassFbo = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, glassFbo);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, glassSum, 0);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment1, TextureTarget.Texture2D, glassWeight, 0);
		// The depth of the solid blocks: what is behind them stays hidden.
		GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depthRb);
		GL.DrawBuffers(2, new DrawBuffersEnum[2] { DrawBuffersEnum.ColorAttachment0, DrawBuffersEnum.ColorAttachment1 });
		FramebufferErrorCode status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		if (status != FramebufferErrorCode.FramebufferComplete)
		{
			throw new InvalidOperationException("glass framebuffer incomplete: " + status);
		}
	}

	private static int GlassTarget(PixelInternalFormat format, int w, int h)
	{
		GL.GetInteger(GetPName.TextureBinding2D, out int prev);
		int t = NewTexture();
		GL.TexImage2D(TextureTarget.Texture2D, 0, format, w, h, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
		GL.BindTexture(TextureTarget.Texture2D, prev);
		return t;
	}

	private static int NewTexture()
	{
		int t = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, t);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
		return t;
	}

	private void FreeGlassFbo()
	{
		if (glassFbo != 0)
		{
			GL.DeleteFramebuffer(glassFbo);
		}
		if (glassSum != 0)
		{
			GL.DeleteTexture(glassSum);
		}
		if (glassWeight != 0)
		{
			GL.DeleteTexture(glassWeight);
		}
		glassFbo = glassSum = glassWeight = 0;
	}

	// ------------------------------------------------------------------ solid faces that only show through glass

	private bool hasGlass;

	private (int model, BlockTextureSet set) hasGlassFor;

	/// <summary>The model shows a see-through block (the palette alone may name ones it never uses).</summary>
	private bool HasGlass(ModelPreview.SurfaceModel m)
	{
		if (textures.Translucent == null)
		{
			return false;
		}
		if (hasGlassFor != (modelGen, textures))
		{
			hasGlassFor = (modelGen, textures);
			byte[] clear = Enumerable.Range(0, 256).Where(i => textures.Translucent[i]).Select(i => (byte)i).ToArray();
			hasGlass = m.Mat.AsSpan(0, m.Count).ContainsAny(SearchValues.Create(clear));
		}
		return hasGlass;
	}

	// ------------------------------------------------------------------ the see-through points by themselves

	// The two passes for glass would otherwise send the whole model through the card twice more, for a few windows.
	private int glassPointsVao, glassPointsVbo, glassPointsCount;

	/// <summary>The textures and the level the points were made or asked for. Until they are ready all points are drawn.</summary>
	private (BlockTextureSet set, int level) glassPointsFor;

	private bool glassPointsReady;

	private void ForgetGlassPoints()
	{
		if (glassPointsVao != 0)
		{
			GL.DeleteVertexArray(glassPointsVao);
			GL.DeleteBuffer(glassPointsVbo);
		}
		glassPointsVao = glassPointsVbo = glassPointsCount = 0;
		glassPointsFor = default;
		glassPointsReady = false;
	}

	private void RequestGlassPoints(ModelPreview.SurfaceModel m, int level)
	{
		if (glassPointsFor == (textures, level))
		{
			return;
		}
		ForgetGlassPoints();
		var asked = glassPointsFor = (textures, level);
		bool[] clear = textures.Translucent ?? new bool[256];
		int bx = baseX, by = baseY, bz = baseZ, gen = modelGen;
		BackgroundWork.RunModel(capi, () => PackOnly(ModelPreview.GetLod(m, level), clear, bx, by, bz), delegate (Packed data)
		{
			using var release = data;
			// Another model, other blocks or another level came meanwhile.
			if (disposed || gen != modelGen || glassPointsFor != asked)
			{
				return;
			}
			if (data != null)
			{
				(glassPointsVao, glassPointsVbo) = UploadPacked(data);
				glassPointsCount = data.Data.Length / data.Stride;
			}
			glassPointsReady = true;
		}, delegate (Exception e)
		{
			if (e is not OperationCanceledException)
			{
				capi.Logger.Warning("[AutoChisel] Preview draws glass the slow way: " + e.Message);
			}
		}, superseded: previewWork.Token);
	}

	private int behindVao, behindVbo, behindCount;

	/// <summary>The textures (with their see-through materials) the faces were made or asked for.</summary>
	private BlockTextureSet behindFor;

	private void ForgetBehindGlass()
	{
		if (behindVao != 0)
		{
			GL.DeleteVertexArray(behindVao);
			GL.DeleteBuffer(behindVbo);
		}
		behindVao = behindVbo = behindCount = 0;
		behindFor = null;
	}

	private void RequestBehindGlass(ModelPreview.SurfaceModel m)
	{
		if (behindFor == textures)
		{
			return;
		}
		ForgetBehindGlass();
		BlockTextureSet set = behindFor = textures;
		var voxels = m.Blocks;
		if (voxels == null)
		{
			return;
		}
		int bx = baseX, by = baseY, bz = baseZ, gen = modelGen;
		bool[] clear = Enumerable.Range(0, 256).Select(i => set.Translucent?[i] == true || set.Whole?[i] != null).ToArray();
		BackgroundWork.RunModel(capi, () => PreviewBehindGlass.Build(voxels, clear, bx, by, bz), delegate (ushort[] data)
		{
			// Another model or other blocks came meanwhile.
			if (disposed || gen != modelGen || behindFor != set || data.Length == 0)
			{
				return;
			}
			GL.GetInteger(GetPName.VertexArrayBinding, out int prevVao);
			GL.GetInteger(GetPName.ArrayBufferBinding, out int prevBuf);
			(behindVao, behindVbo) = UploadPoints(data);
			GL.BindVertexArray(prevVao);
			GL.BindBuffer(BufferTarget.ArrayBuffer, prevBuf);
			behindCount = data.Length / 4;
			dirty = true;
		}, delegate
		{
		}, superseded: previewWork.Token);
	}

	private void DrawBehindGlass(ModelPreview.SurfaceModel m)
	{
		if (behindCount > 0)
		{
			DrawPoints(m, behindVao, behindCount);
		}
	}

	/// <summary>Single voxels from <see cref="UploadPoints"/>.</summary>
	private void DrawPoints(ModelPreview.SurfaceModel m, int points, int count)
	{
		GL.Uniform1(shader.Cell, 1f);
		GL.Uniform1(shader.PerFace, 0);
		GL.BindVertexArray(points);
		SetCutUniforms(m);
		DrawCubes(count);
	}

	// ------------------------------------------------------------------ the button

	private LoadedTexture buttonTex;

	private string buttonSig;

	/// <summary>Upper left corner of the button on screen, set when it is drawn; the size is that of the slice button.</summary>
	private double buttonX, buttonY;

	private bool buttonShown;

	private bool OverTexturesButton(double mx, double my)
	{
		double size = GuiElement.scaled(BarRow);
		return buttonShown && mx >= buttonX && mx < buttonX + size && my >= buttonY && my < buttonY + size;
	}

	private bool TexturesMouseDown(MouseEvent args)
	{
		if (!OverTexturesButton(args.X, args.Y))
		{
			return false;
		}
		if (args.Button == EnumMouseButton.Left)
		{
			ModSettings s = ModSettings.Instance;
			s.PreviewBlockTextures = !s.PreviewBlockTextures;
			s.Save(capi);
		}
		return true;
	}

	/// <summary>Draws the button over the picture (x, y, w = the picture's place in screen pixels).</summary>
	private void RenderTexturesButton(double x, double y, double w)
	{
		buttonShown = TexturesOffered;
		if (!buttonShown)
		{
			return;
		}
		double s = GuiElement.scaled(1.0);
		buttonX = x + 2.0 * s;
		buttonY = y + 2.0 * s;
		bool on = ModSettings.Instance.PreviewBlockTextures;
		bool hover = drag == Drag.None && OverTexturesButton(capi.Input.MouseX, capi.Input.MouseY);
		string hint = !hover ? "" : on
			? Lang.L("Show block colours", "Показать цвета блоков")
			: Lang.L("Show block textures, as in the world", "Показать текстуры блоков, как в мире");
		int tw = Math.Max(1, (int)Math.Round(hover ? (w - 4.0 * s) : (BarRow * s))), th = Math.Max(1, (int)Math.Round(BarRow * s));
		string sig = $"{tw}|{th}|{on}|{hint}";
		if (buttonTex == null || buttonTex.Disposed || sig != buttonSig)
		{
			buttonSig = sig;
			using ImageSurface surface = new ImageSurface(Format.Argb32, tw, th);
			using (Context ctx = new Context(surface))
			{
				DrawTexturesButton(ctx, s, tw, on || hover, hint);
			}
			buttonTex ??= new LoadedTexture(capi);
			capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: false, ref buttonTex);
		}
		capi.Render.Render2DTexturePremultipliedAlpha(buttonTex.TextureId, (float)Math.Round(buttonX), (float)Math.Round(buttonY), tw, th, 55f);
	}

	private static void DrawTexturesButton(Context ctx, double s, double width, bool lit, string hint)
	{
		double row = BarRow * s;
		ctx.SetSourceRGBA(0.05, 0.05, 0.07, 0.55);
		GuiElement.RoundRectangle(ctx, 0.0, 0.0, row, row, 3.0 * s);
		ctx.Fill();
		double[] normal = GuiStyle.DialogDefaultTextColor;
		if (lit)
		{
			ctx.SetSourceRGBA(0.98, 0.8, 0.4, 1.0);
		}
		else
		{
			ctx.SetSourceRGBA(normal[0], normal[1], normal[2], 0.9);
		}
		DrawBricksIcon(ctx, 4.0 * s, 4.0 * s, 14.0 * s);
		if (hint.Length == 0)
		{
			return;
		}
		CairoFont.WhiteDetailText().SetupContext(ctx);
		FontExtents fe = ctx.FontExtents;
		double left = row + 4.0 * s;
		ctx.SetSourceRGBA(0.05, 0.05, 0.07, 0.8);
		GuiElement.RoundRectangle(ctx, left, 2.0 * s, Math.Min(width - left, ctx.TextExtents(hint).Width + 10.0 * s), row - 4.0 * s, 3.0 * s);
		ctx.Fill();
		ctx.SetSourceRGBA(0.9, 0.9, 0.9, 1.0);
		ctx.MoveTo(left + 5.0 * s, (row - fe.Height) / 2.0 + fe.Ascent);
		ctx.ShowText(hint);
	}

	/// <summary>A solid square of two courses of bricks: long and short, short and long.</summary>
	private static void DrawBricksIcon(Context ctx, double x, double y, double size)
	{
		double gap = Math.Max(1.5, size * 0.16);
		double h = (size - gap) / 2.0, big = (size - gap) * 0.64, small = size - gap - big;
		ctx.NewPath();
		ctx.Rectangle(x, y, big, h);
		ctx.Rectangle(x + big + gap, y, small, h);
		ctx.Rectangle(x, y + h + gap, small, h);
		ctx.Rectangle(x + small + gap, y + h + gap, big, h);
		ctx.Fill();
	}
}
