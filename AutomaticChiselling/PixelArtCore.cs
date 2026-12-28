using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace AutomaticChiselling;

/// <summary>
/// Image maths of the pixel art generator, free of game types (so it can be tested outside the game).
/// </summary>
public static class PixelArtCore
{
	public struct Rgb
	{
		public int R;

		public int G;

		public int B;

		public Rgb(int r, int g, int b)
		{
			R = r;
			G = g;
			B = b;
		}
	}

	/// <summary>Decodes the image as straight (not premultiplied) RGBA bytes.</summary>
	public static bool TryLoadRgba(string path, out byte[] data, out int w, out int h)
	{
		data = null;
		w = h = 0;
		try
		{
			using SKBitmap bmp = SKBitmap.Decode(path);
			return TryReadRgba(bmp, out data, out w, out h);
		}
		catch
		{
			return false;
		}
	}

	public static bool TryReadRgba(SKBitmap bmp, out byte[] data, out int w, out int h)
	{
		data = null;
		w = h = 0;
		if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0)
		{
			return false;
		}
		w = bmp.Width;
		h = bmp.Height;
		SKImageInfo info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul);
		data = new byte[w * h * 4];
		GCHandle handle = GCHandle.Alloc(data, GCHandleType.Pinned);
		try
		{
			using SKPixmap pixmap = bmp.PeekPixels();
			return pixmap != null && pixmap.ReadPixels(info, handle.AddrOfPinnedObject(), w * 4, 0, 0);
		}
		finally
		{
			handle.Free();
		}
	}

	/// <summary>ChiselWiz GuiImportImageDialog.CalcResize: longest side = maxLength, float maths as there.</summary>
	public static void WizzSize(int width, int height, int maxLength, out int w, out int h)
	{
		if (width > height)
		{
			w = maxLength;
			h = (int)Math.Round((float)height * ((float)maxLength / (float)width));
		}
		else
		{
			h = maxLength;
			w = (int)Math.Round((float)width * ((float)maxLength / (float)height));
		}
		if (w <= 0)
		{
			w = 1;
		}
		if (h <= 0)
		{
			h = 1;
		}
	}

	/// <summary>
	/// ChiselWiz ImageDesignLoader.CreateDesign (low pixel density) + BasicImageDesign sampling, on a canvas
	/// padded to whole blocks (16 voxels) with the picture centred as Chisel Wizard places it.
	/// Returns the padded size and, per padded voxel (row 0 = top), whether it is solid and its colour.
	/// </summary>
	public static void WizzShrink(SKBitmap bitmap, int w, int h, out int padW, out int padH, out bool[] solid, out Rgb[] colour)
	{
		ModelMemoryWatch.Check();
		using SKBitmap small = (bitmap.Width == w && bitmap.Height == h) ? bitmap.Copy() : bitmap.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
		// QuantizeBitmapTransparency: alpha < 128 → transparent, else opaque (colour kept).
		ModelMemoryWatch.Check();
		bool[] opaque = new bool[w * h];
		Rgb[] col = new Rgb[w * h];
		for (int y = 0; y < h; y++)
		{
			ModelMemoryWatch.Check();
			for (int x = 0; x < w; x++)
			{
				SKColor p = small.GetPixel(x, y);
				opaque[y * w + x] = p.Alpha >= 128;
				col[y * w + x] = new Rgb(p.Red, p.Green, p.Blue);
			}
		}
		// The 2× nearest copy is padded to multiples of 32 px (AddBitmapMargins) and sampled at (2i, 2j).
		int pxW = 2 * w, pxH = 2 * h;
		int fullW = (int)(Math.Ceiling(pxW / 32.0) * 32.0), fullH = (int)(Math.Ceiling(pxH / 32.0) * 32.0);
		int offX = (fullW - pxW) / 2, offY = (fullH - pxH) / 2;
		padW = fullW / 2;
		padH = fullH / 2;
		solid = new bool[padW * padH];
		colour = new Rgb[padW * padH];
		for (int j = 0; j < padH; j++)
		{
			ModelMemoryWatch.Check();
			int py = 2 * j - offY;
			if (py < 0 || py >= pxH)
			{
				continue;
			}
			for (int i = 0; i < padW; i++)
			{
				int px = 2 * i - offX;
				if (px < 0 || px >= pxW)
				{
					continue;
				}
				int s = (py / 2) * w + px / 2;
				solid[j * padW + i] = opaque[s];
				colour[j * padW + i] = col[s];
			}
		}
	}

	/// <summary>ChiselWiz Palette.FindBestFitEntryIndex: first entry with the smallest distance.</summary>
	public static int WizzBestFit(IList<Rgb> entries, Rgb c)
	{
		int result = -1;
		double num = double.MaxValue;
		for (int i = 0; i < entries.Count; i++)
		{
			double num2 = Distance(entries[i], c.R, c.G, c.B);
			if (num2 < num)
			{
				num = num2;
				result = i;
			}
		}
		return result;
	}

	/// <summary>Size of the picture with its longest side set to maxSize (aspect kept).</summary>
	public static void FitSize(int srcW, int srcH, int maxSize, out int w, out int h)
	{
		if (srcW >= srcH)
		{
			w = maxSize;
			h = Math.Max(1, (int)Math.Round((double)srcH * maxSize / srcW));
		}
		else
		{
			h = maxSize;
			w = Math.Max(1, (int)Math.Round((double)srcW * maxSize / srcH));
		}
	}

	/// <summary>
	/// Area-average shrink: each target pixel is the alpha-weighted mean of the source pixels it covers
	/// (enlarging falls back to the nearest source pixel).
	/// </summary>
	public static void Downscale(byte[] src, int sw, int sh, int w, int h, out float[] rgb, out byte[] alpha)
	{
		rgb = new float[w * h * 3];
		alpha = new byte[w * h];
		for (int y = 0; y < h; y++)
		{
			int y0 = (int)((long)y * sh / h);
			int y1 = Math.Min(sh, Math.Max(y0 + 1, (int)((long)(y + 1) * sh / h)));
			for (int x = 0; x < w; x++)
			{
				int x0 = (int)((long)x * sw / w);
				int x1 = Math.Min(sw, Math.Max(x0 + 1, (int)((long)(x + 1) * sw / w)));
				double r = 0, g = 0, b = 0, a = 0;
				int n = 0;
				for (int sy = y0; sy < y1; sy++)
				{
					int row = sy * sw;
					for (int sx = x0; sx < x1; sx++)
					{
						int o = (row + sx) * 4;
						double pa = src[o + 3];
						r += src[o] * pa;
						g += src[o + 1] * pa;
						b += src[o + 2] * pa;
						a += pa;
						n++;
					}
				}
				int i = y * w + x;
				if (a > 0)
				{
					rgb[i * 3] = (float)(r / a);
					rgb[i * 3 + 1] = (float)(g / a);
					rgb[i * 3 + 2] = (float)(b / a);
				}
				alpha[i] = (byte)Math.Round(a / Math.Max(1, n));
			}
		}
	}

	/// <summary>
	/// A picture of dots (Floyd–Steinberg error diffusion): every voxel takes the closest of a few colours and hands its
	/// error on to the neighbours, so from a distance the dots mix into the picture's own colours.
	/// targets[0] is the darkest and targets[1] the lightest: the picture's black…white is fitted between them, otherwise
	/// everything lighter than the white block would become one flat spot. Empty voxels get -1.
	/// A colour the blocks can't mix (bright yellow) is first replaced by the closest one they can: otherwise its error
	/// never evens out and runs over the rest of the picture.
	/// </summary>
	/// <param name="grey">Only the brightness counts (black and white dots).</param>
	public static void Dither(bool[] solid, Rgb[] colour, int w, int h, IList<Rgb> targets, bool grey, int[] pick)
	{
		int n = targets.Count;
		float[] tr = new float[n], tg = new float[n], tb = new float[n];
		for (int t = 0; t < n; t++)
		{
			tr[t] = grey ? Brightness(targets[t]) : targets[t].R;
			tg[t] = grey ? tr[t] : targets[t].G;
			tb[t] = grey ? tr[t] : targets[t].B;
		}
		float kr = (tr[1] - tr[0]) / 255f, kg = (tg[1] - tg[0]) / 255f, kb = (tb[1] - tb[0]) / 255f;
		Dictionary<int, Vector3> mixable = new Dictionary<int, Vector3>();
		// Errors for this row and the next one; a voxel's place is x + 1, so the edges need no checks.
		float[] now = new float[(w + 2) * 3];
		float[] next = new float[(w + 2) * 3];
		for (int y = 0; y < h; y++)
		{
			ModelMemoryWatch.Check();
			for (int x = 0; x < w; x++)
			{
				int i = y * w + x;
				if (!solid[i])
				{
					pick[i] = -1;
					continue;
				}
				Rgb c = colour[i];
				if (!mixable.TryGetValue(ColourKey(c), out Vector3 m))
				{
					float v = grey ? Brightness(c) : 0f;
					m = new Vector3(tr[0] + (grey ? v : c.R) * kr, tg[0] + (grey ? v : c.G) * kg, tb[0] + (grey ? v : c.B) * kb);
					if (!grey)
					{
						m = ClosestMix(targets, m);
					}
					mixable[ColourKey(c)] = m;
				}
				int o = (x + 1) * 3;
				float r = m.X + now[o];
				float g = m.Y + now[o + 1];
				float b = m.Z + now[o + 2];
				int best = 0;
				float bestD = float.MaxValue;
				for (int t = 0; t < n; t++)
				{
					// (the weights of Distance)
					float dr = tr[t] - r, dg = tg[t] - g, db = tb[t] - b;
					float d = dr * dr * 4f + dg * dg * 6f + db * db * 3f;
					if (d < bestD)
					{
						bestD = d;
						best = t;
					}
				}
				pick[i] = best;
				Spread(now, next, o, r - tr[best]);
				Spread(now, next, o + 1, g - tg[best]);
				Spread(now, next, o + 2, b - tb[best]);
			}
			(now, next) = (next, now);
			Array.Clear(next);
		}
	}

	/// <summary>
	/// The colour closest to c (measured as <see cref="Distance"/> does) among all the mixtures of the targets: shares are
	/// moved between two targets at a time, each time the best amount, until nothing changes.
	/// </summary>
	private static Vector3 ClosestMix(IList<Rgb> targets, Vector3 c)
	{
		Vector3 weight = new Vector3(4f, 6f, 3f);
		Span<Vector3> p = stackalloc Vector3[targets.Count];
		Span<float> share = stackalloc float[targets.Count];
		for (int t = 0; t < p.Length; t++)
		{
			p[t] = new Vector3(targets[t].R, targets[t].G, targets[t].B);
			share[t] = 1f / p.Length;
		}
		Vector3 mix = default;
		for (int t = 0; t < p.Length; t++)
		{
			mix += p[t] * share[t];
		}
		for (int round = 0; round < 200; round++)
		{
			float moved = 0f;
			for (int i = 0; i < p.Length; i++)
			{
				for (int j = i + 1; j < p.Length; j++)
				{
					Vector3 way = p[i] - p[j];
					float length = Vector3.Dot(way * weight, way);
					if (length <= 0f)
					{
						continue;
					}
					float k = Math.Clamp(Vector3.Dot(way * weight, c - mix) / length, -share[i], share[j]);
					share[i] += k;
					share[j] -= k;
					mix += way * k;
					moved = Math.Max(moved, Math.Abs(k));
				}
			}
			if (moved < 0.0005f)
			{
				break;
			}
		}
		return mix;
	}

	private static void Spread(float[] now, float[] next, int o, float error)
	{
		now[o + 3] += error * (7f / 16f);
		next[o - 3] += error * (3f / 16f);
		next[o] += error * (5f / 16f);
		next[o + 3] += error * (1f / 16f);
	}

	private static float Brightness(Rgb c)
	{
		return c.R * 0.299f + c.G * 0.587f + c.B * 0.114f;
	}

	/// <summary>Chisel Wizard's colour distance: RGB weighted 4 / 6 / 3 (green matters most to the eye).</summary>
	public static double Distance(Rgb t, double r, double g, double b)
	{
		double dr = t.R - r;
		double dg = t.G - g;
		double db = t.B - b;
		return dr * dr * 4.0 + dg * dg * 6.0 + db * db * 3.0;
	}

	public static int Nearest(IList<Rgb> targets, bool[] allowed, double r, double g, double b)
	{
		int best = 0;
		double bestD = double.MaxValue;
		for (int t = 0; t < targets.Count; t++)
		{
			if (allowed != null && !allowed[t])
			{
				continue;
			}
			double d = Distance(targets[t], r, g, b);
			if (d < bestD)
			{
				bestD = d;
				best = t;
			}
		}
		return best;
	}

	public static int ClampByte(float v)
	{
		return (v <= 0f) ? 0 : ((v >= 255f) ? 255 : (int)(v + 0.5f));
	}

	/// <summary>
	/// Every colour of the picture once (as RRGGBB) and how many solid voxels have it. A picture has far
	/// fewer colours than voxels: a few hundred thousand among 268 million at the largest size.
	/// </summary>
	public static void CountColours(bool[] solid, Rgb[] colour, out int[] colours, out int[] counts)
	{
		if (solid.Length < 1 << 20)
		{
			// Small pictures are made again at every change of a setting: no tables of 16 million entries for them.
			Dictionary<int, int> few = new Dictionary<int, int>();
			for (int i = 0; i < solid.Length; i++)
			{
				if ((i & 4095) == 0) ModelMemoryWatch.Check();
				if (solid[i])
				{
					int c = ColourKey(colour[i]);
					few.TryGetValue(c, out int n);
					few[c] = n + 1;
				}
			}
			colours = new int[few.Count];
			counts = new int[few.Count];
			few.Keys.CopyTo(colours, 0);
			few.Values.CopyTo(counts, 0);
			return;
		}
		int[] table = new int[1 << 24];
		int distinct = 0;
		for (int i = 0; i < solid.Length; i++)
		{
			if ((i & 65535) == 0) ModelMemoryWatch.Check();
			if (solid[i] && table[ColourKey(colour[i])]++ == 0)
			{
				distinct++;
			}
		}
		colours = new int[distinct];
		counts = new int[distinct];
		int d = 0;
		for (int c = 0; c < table.Length; c++)
		{
			if (table[c] != 0)
			{
				colours[d] = c;
				counts[d++] = table[c];
			}
		}
	}

	/// <summary>The colour as one number, RRGGBB.</summary>
	public static int ColourKey(Rgb c)
	{
		return (c.R << 16) | (c.G << 8) | c.B;
	}

	/// <summary>
	/// Median cut: up to maxColors (254 at most) average colours of the picture, from <see cref="CountColours"/>.
	/// The same cut mesh import makes.
	/// </summary>
	public static List<Rgb> MedianCut(int[] colours, int[] counts, int maxColors)
	{
		byte[][] palette = Voxelizer.MedianCutPalette(colours, counts, maxColors, 0);
		List<Rgb> result = new List<Rgb>();
		// (slot 0 is empty and 255 the base block; without any colour the slots hold a grey)
		for (int i = 1; i <= maxColors && i < 255 && colours.Length > 0 && palette[i] != null; i++)
		{
			result.Add(new Rgb(palette[i][0], palette[i][1], palette[i][2]));
		}
		return result;
	}
}
