using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AutomaticChiselling;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace MemoryStand;

internal static class Scenarios
{
	private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

	private static readonly List<(string name, WeakReference r)> watched = new List<(string, WeakReference)>();

	[MethodImpl(MethodImplOptions.NoInlining)]
	public static int Run(string[] a)
	{
		// The mod writes settings, progress and scripts there: never the player's own folder.
		Vintagestory.API.Config.GamePaths.DataPath = Path.Combine(Path.GetTempPath(), "autochisel-stand");
		Directory.CreateDirectory(Vintagestory.API.Config.GamePaths.DataPath);
		Host.Start();
		Console.WriteLine("card: " + GL.GetString(StringName.Renderer) + ", OpenGL " + GL.GetString(StringName.Version));
		string[] models = a.Skip(1).ToArray();
		switch (a[0])
		{
		case "hologram":
			Hologram(models);
			break;
		case "colour":
			Colour(models);
			break;
		case "big":
			Big(models[0], (models.Length > 1) ? int.Parse(models[1]) : 2048, models.Length > 2);
			break;
		case "projection":
			Projection(models);
			break;
		case "release":
			Release(models);
			break;
		case "keys":
			Keys(models);
			break;
		case "soak":
			Soak.Run(models, 12);
			break;
		case "shot":
			Shot(a[1], a[2]);
			break;
		case "time":
			Time(models);
			break;
		case "blocks":
			Blocks(models);
			break;
		case "mesh":
			CheckMesh(models);
			break;
		case "carve":
			Runs.Carve(models);
			break;
		case "import":
			Imports.Run(models);
			break;
		case "convert":
			Imports.Convert_(models);
			break;
		case "browser":
			Browser.Run(models);
			break;
		case "generators":
			Browser.Generators(models);
			break;
		case "worlds":
			Worlds.Run(models);
			break;
		case "meshes":
			Imports.MakeMeshes(a[1], a[2], int.Parse(a[3]));
			break;
		case "compare":
			Compare(a[1], a[2]);
			break;
		}
		lock (Host.Log)
		{
			foreach (IGrouping<string, string> g in Host.Log.Where(s => !s.Contains("Loaded user generator")).GroupBy(s => s).Take(30))
			{
				Console.WriteLine(g.Count() + " x " + g.Key);
			}
		}
		return 0;
	}

	internal static string Short(string path, int round = 0)
	{
		string n = Path.GetFileNameWithoutExtension(path);
		return ((round > 0) ? (round + " ") : "") + n.Substring(0, Math.Min(n.Length, 16));
	}

	private static void Watch(string name, object o)
	{
		watched.Add((name, new WeakReference(o ?? throw new ArgumentNullException(name))));
	}

	/// <summary>Models and surfaces of every step so far that something still holds on to.</summary>
	private static void Alive(string when)
	{
		Mem.Live();
		List<string> alive = watched.Where(w => w.r.IsAlive).Select(w => w.name).ToList();
		Console.WriteLine($"    {when}: still held {alive.Count} of {watched.Count}" + ((alive.Count > 0) ? (" (" + string.Join(", ", alive) + ")") : ""));
	}

	private static VoxelsStorage Load(string path)
	{
		VoxelsStorage st = VoxelsStorage.FromPath(path);
		st.MaterialMapping = new MaterialMapping();
		foreach (byte i in st.UsedPaletteIndices)
		{
			st.MaterialMapping.Assignments[i] = "game:mat-" + Math.Max(1, (int)i);
		}
		return st;
	}

	private static readonly Vec3i At = new Vec3i(512000, 120, 512000);

	internal static HologramRenderer NewHologram()
	{
		HologramRenderer h = new HologramRenderer(Host.Capi);
		h.SetShader(Host.MakeShader(HologramShader.VertexCode, HologramShader.FragmentCode));
		h.SetVisible(true);
		return h;
	}

	// ------------------------------------------------------------------ hologram

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Hologram(string[] models)
	{
		HologramRenderer h = NewHologram();
		Mem.Head();
		Mem.Row("empty", 0, Mem.Private);
		for (int round = 1; round <= 3; round++)
		{
			foreach (string path in models)
			{
				HologramModel(h, path, round);
			}
			h.SetModel(null);
			Mem.Row("round " + round + ": hologram removed", 0, Mem.Private);
			Alive("round " + round);
		}
		h.Dispose();
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void HologramModel(HologramRenderer h, string path, int round)
	{
		string n = Short(path, round);
		Stopwatch sw = Stopwatch.StartNew();
		Mem.StartPeak();
		VoxelsStorage st = Load(path);
		Watch(n, st);
		// As ApplyLoadedModel: the hologram lets the previous model go.
		h.SetModel(null);
		Mem.Row(n + ": file loaded", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		Vec3i vox = new Vec3i(0, 0, 0);
		void Step(string what)
		{
			Mem.StartPeak();
			st.SetBlockVoxelsOffsetAndAllign(At, vox, ModelAllign.Center);
			h.SetModel(st);
			double s = Host.PumpUntil(() => !h.IsBuilding);
			Draw(h, st);
			Mem.Row(n + ": " + what, s, Mem.StopPeak());
		}
		Step("hologram placed");
		for (int i = 0; i < ((round == 1) ? 4 : 1); i++)
		{
			st.RotateY_CW();
			Step("turned");
		}
		if (round == 1)
		{
			st.RotateX_CW();
			Step("tilted");
			for (int i = 1; i <= 3; i++)
			{
				vox = new Vec3i(i * 5 % 16, i * 3 % 16, 0);
				Step("shifted by voxels");
			}
			h.SeeThrough = true;
			Step("see-through");
			h.SeeThrough = false;
		}
	}

	/// <summary>A frame of the hologram seen from outside.</summary>
	private static byte[] Draw(HologramRenderer h, VoxelsStorage st, double yaw = 0.7, double dist = 1.1, bool read = true)
	{
		GL.Viewport(0, 0, 1280, 800);
		GL.ClearColor(0.1f, 0.1f, 0.1f, 1f);
		GL.DepthMask(true);
		GL.DepthFunc(DepthFunction.Less);
		GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
		List<BlockPos> box = st.GetDimensionsHighlightList();
		Vec3d mid = new Vec3d((box[0].X + box[1].X) / 2.0, (box[0].Y + box[1].Y) / 2.0, (box[0].Z + box[1].Z) / 2.0);
		double r = Math.Max(box[1].X - box[0].X, Math.Max(box[1].Y - box[0].Y, box[1].Z - box[0].Z)) * dist + 2;
		Vec3d eye = new Vec3d(mid.X + Math.Sin(yaw) * r, mid.Y + r * 0.45, mid.Z + Math.Cos(yaw) * r);
		Host.SetCamera(eye);
		Mat4f.Perspective(Host.Projection, 1.1f, 1280f / 800f, 0.3f, 3000f);
		Mat4f.LookAt(Host.View, new float[3], new float[3] { (float)(mid.X - eye.X), (float)(mid.Y - eye.Y), (float)(mid.Z - eye.Z) }, new float[3] { 0f, 1f, 0f });
		h.OnRenderFrame(0.25f, EnumRenderStage.AfterOIT);
		if (!read)
		{
			return null;
		}
		byte[] px = new byte[1280 * 800 * 4];
		GL.ReadPixels(0, 0, 1280, 800, PixelFormat.Bgra, PixelType.UnsignedByte, px);
		return px;
	}

	private static void SavePng(byte[] px, int w, int h, string png)
	{
		using Cairo.ImageSurface img = new Cairo.ImageSurface(Cairo.Format.Argb32, w, h);
		img.Flush();
		for (int i = 3; i < px.Length; i += 4)
		{
			px[i] = 255;
		}
		for (int y = 0; y < h; y++)
		{
			Marshal.Copy(px, (h - 1 - y) * w * 4, img.DataPtr + y * img.Stride, w * 4);
		}
		img.MarkDirty();
		img.WriteToPng(png);
	}

	/// <summary>Pictures from four sides, near and far, in both drawing modes, and the time of a frame.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Shot(string path, string dir)
	{
		Directory.CreateDirectory(dir);
		HologramRenderer h = NewHologram();
		VoxelsStorage st = Load(path);
		st.SetBlockVoxelsOffsetAndAllign(At, new Vec3i(3, 0, 0), ModelAllign.Center);
		h.SetModel(st);
		Console.WriteLine($"built in {Host.PumpUntil(() => !h.IsBuilding):0.00} s");
		foreach (bool see in new[] { false, true })
		{
			h.SeeThrough = see;
			int i = 0;
			foreach ((double yaw, double dist) in new[] { (0.7, 1.1), (2.4, 0.8), (3.9, 0.5), (5.3, 0.25) })
			{
				SavePng(Draw(h, st, yaw, dist), 1280, 800, Path.Combine(dir, Short(path) + (see ? "-through-" : "-near-") + i++ + ".png"));
			}
			// The card's own time. The first frames only wake it up from its idle clock.
			double[] ms = new double[600];
			int q = GL.GenQuery();
			for (int k = 0; k < ms.Length; k++)
			{
				GL.BeginQuery(QueryTarget.TimeElapsed, q);
				Draw(h, st, k * 0.1, 0.9, read: false);
				GL.EndQuery(QueryTarget.TimeElapsed);
				GL.GetQueryObject(q, GetQueryObjectParam.QueryResult, out long ns);
				ms[k] = ns / 1e6;
			}
			GL.DeleteQuery(q);
			Array.Sort(ms, 300, 300);
			Console.WriteLine($"{(see ? "see-through" : "nearest")}: {ms[450]:0.000} ms a frame on the card");
		}
		h.Dispose();
	}

	/// <summary>
	/// The hologram's faces at every level of detail against the model's voxels one by one: every open cell side is
	/// covered once, nothing else is, and the planes hold the faces they say they do.
	/// </summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void CheckMesh(string[] models)
	{
		foreach (string path in models)
		{
			VoxelsStorage st = Load(path);
			st.SetBlockVoxelsOffsetAndAllign(At, new Vec3i(3, 5, 7), ModelAllign.Center);
			st.EnsureModel();
			long limit = long.MaxValue;
			int last = 0;
			while (last < 16)
			{
				HologramMesh m = HologramMesh.Build(st, new WorkProgress(), limit, () => false);
				if (m == null)
				{
					Console.WriteLine(Short(path) + ": coarser than that is not possible");
					break;
				}
				int f = last = m.CellSize;
				limit = m.Quads.Length - 1;
				HashSet<(int, int, int)> solid = new HashSet<(int, int, int)>();
				foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in st.GetVoxelBlocksReadOnly())
				{
					int bx = (kv.Key.X - m.OriginX) * 16, by = (kv.Key.Y - m.OriginY) * 16, bz = (kv.Key.Z - m.OriginZ) * 16;
					for (int x = 0; x < 16; x++)
					{
						for (int y = 0; y < 16; y++)
						{
							uint row = kv.Value.Row(x, y);
							for (int z = 0; z < 16; z++)
							{
								if ((row >> z & 1) != 0)
								{
									solid.Add(((bx + x) / f, (by + y) / f, (bz + z) / f));
								}
							}
						}
					}
				}
				(int x, int y, int z)[] step = { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) };
				HashSet<(int, int, int, int)> open = new HashSet<(int, int, int, int)>();
				foreach ((int x, int y, int z) in solid)
				{
					for (int d = 0; d < 6; d++)
					{
						if (!solid.Contains((x + step[d].x, y + step[d].y, z + step[d].z)))
						{
							open.Add((x, y, z, d));
						}
					}
				}
				int sides = open.Count, wrong = 0, misplaced = 0;
				for (int p = 0, next = 0; p < m.Planes.Count; p++)
				{
					misplaced += (m.Planes.FirstVertex[p] != next) ? 1 : 0;
					next += m.Planes.VertexCount[p];
					for (int i = m.Planes.FirstVertex[p] / 6; i < next / 6; i++)
					{
						ulong q = m.Quads[i];
						int x = (int)(q & 0xFFFF), y = (int)(q >> 16 & 0xFFFF), z = (int)(q >> 32 & 0xFFFF);
						int w = (int)(q >> 48 & 15) + 1, h = (int)(q >> 52 & 15) + 1, d = (int)(q >> 56), axis = d / 2;
						int at = ((axis == 0) ? x : (axis == 1) ? y : z) + 1 - d % 2;
						misplaced += (m.Planes.Axis[p] != axis || m.Planes.Plane[p] != at * f) ? 1 : 0;
						for (int a = 0; a < w; a++)
						{
							for (int b = 0; b < h; b++)
							{
								(int, int, int, int) side = (axis == 0) ? (x, y + a, z + b, d) : (axis == 1) ? (x + a, y, z + b, d) : (x + a, y + b, z, d);
								wrong += open.Remove(side) ? 0 : 1;
							}
						}
					}
				}
				Console.WriteLine($"{Short(path)}, cell {f}: {m.Quads.Length} faces, {sides} open sides, missed {open.Count}, wrong {wrong}, misplaced {misplaced}");
			}
		}
	}

	/// <summary>A hash of the placed block data (voxels, colours, order of the blocks) in several placements: the same for two builds when nothing changed.</summary>
	private static void Blocks(string[] models)
	{
		foreach (string path in models)
		{
			VoxelsStorage st = Load(path);
			for (int i = 0; i < 6; i++)
			{
				if (i == 4)
				{
					st.RotateX_CW();
				}
				else
				{
					st.RotateY_CW();
				}
				st.SetBlockVoxelsOffsetAndAllign(At, new Vec3i(i * 5 % 16, i * 3 % 16, i * 7 % 16), ModelAllign.Center);
				using IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
				bool[] voxels = new bool[4096];
				byte[] colours = new byte[4096];
				foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in st.GetVoxelBlocksReadOnly())
				{
					kv.Value.CopyTo(voxels, colours);
					sha.AppendData(MemoryMarshal.AsBytes(new int[3] { kv.Key.X, kv.Key.Y, kv.Key.Z }.AsSpan()));
					sha.AppendData(MemoryMarshal.AsBytes(voxels.AsSpan()));
					sha.AppendData(colours);
				}
				Console.WriteLine($"{Short(path)} {i}: {st.GetVoxelBlocksReadOnly().Count} blocks, {Convert.ToHexString(sha.GetHashAndReset())}");
			}
		}
	}

	/// <summary>Turning a model, placement (block data) and hologram faces timed apart; no forced collections in between.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Time(string[] models)
	{
		HologramRenderer h = NewHologram();
		foreach (string path in models)
		{
			VoxelsStorage st = Load(path);
			h.SetModel(null);
			List<double> place = new List<double>(), faces = new List<double>();
			TimeSpan pause = TimeSpan.Zero;
			int gcs = 0;
			for (int i = 0; i < 24; i++)
			{
				if (i == 8)
				{
					pause = GC.GetTotalPauseDuration();
					gcs = GC.CollectionCount(0);
				}
				st.RotateY_CW();
				st.SetBlockVoxelsOffsetAndAllign(At, new Vec3i(0, 0, 0), ModelAllign.Center);
				Stopwatch sw = Stopwatch.StartNew();
				System.Threading.Tasks.Task.Run(() => st.EnsureModel()).Wait();
				double a = sw.Elapsed.TotalMilliseconds;
				sw.Restart();
				h.SetModel(st);
				Host.PumpUntil(() => !h.IsBuilding);
				if (i >= 8)
				{
					place.Add(a);
					faces.Add(sw.Elapsed.TotalMilliseconds);
				}
			}
			place.Sort();
			faces.Sort();
			Console.WriteLine($"{Short(path),-18} placement {place[8],6:0} ms (best {place[0]:0}), faces {faces[8],6:0} ms (best {faces[0]:0}), {GC.CollectionCount(0) - gcs} collections, {(GC.GetTotalPauseDuration() - pause).TotalMilliseconds / 16:0} ms of pauses a turn");
		}
		h.Dispose();
	}

	/// <summary>Pixels that differ between the pictures of two builds.</summary>
	private static void Compare(string before, string after)
	{
		foreach (string file in Directory.GetFiles(before, "*.png").Order())
		{
			using Cairo.ImageSurface x = new Cairo.ImageSurface(file);
			using Cairo.ImageSurface y = new Cairo.ImageSurface(Path.Combine(after, Path.GetFileName(file)));
			byte[] p = x.Data, r = y.Data;
			int drawn = 0, differ = 0, most = 0;
			for (int i = 0; i < p.Length; i += 4)
			{
				int d = Math.Max(Math.Abs(p[i] - r[i]), Math.Max(Math.Abs(p[i + 1] - r[i + 1]), Math.Abs(p[i + 2] - r[i + 2])));
				drawn += (p[i] != p[0] || p[i + 1] != p[1] || p[i + 2] != p[2]) ? 1 : 0;
				differ += (d > 1) ? 1 : 0;
				most = Math.Max(most, d);
			}
			Console.WriteLine($"{Path.GetFileName(file),-30} {drawn,8} px drawn, {differ,7} differ, most by {most}");
		}
	}

	// ------------------------------------------------------------------ colours window

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Colour(string[] models)
	{
		Mem.Head();
		Mem.Row("empty", 0, Mem.Private);
		for (int round = 1; round <= 3; round++)
		{
			foreach (string path in models)
			{
				ColourModel(path, round);
				Mem.Row("   window closed", 0, Mem.Private);
			}
			Alive("round " + round);
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void ColourModel(string path, int round)
	{
		string n = Short(path, round);
		Stopwatch sw = Stopwatch.StartNew();
		Mem.StartPeak();
		VoxelsStorage st = Load(path);
		Watch(n, st);
		Mem.Row(n + ": file loaded", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		ElementBounds box = ElementBounds.Fixed(0, 0, 400, 400);
		box.ParentBounds = ElementBounds.Empty;
		box.CalcWorldBounds();
		GpuModelView v = new GpuModelView(Host.Capi);
		FieldInfo dirty = typeof(GpuModelView).GetField("dirty", Hidden);
		Mem.StartPeak();
		v.SetModel(st);
		double s = Host.PumpUntil(() => v.HasModel, () => v.Render(box));
		Watch(n + " surface", ModelPreview.GetSurface(st));
		Mem.Row(n + ": preview", s, Mem.StopPeak());
		Mem.StartPeak();
		for (int k = 0; k < 20; k++)
		{
			byte[][] colours = new byte[256][];
			for (int i = 0; i < 256; i++)
			{
				colours[i] = new byte[4] { (byte)(i * 7 + k), (byte)(i * 13), (byte)(i * 29), 255 };
			}
			v.SetPalette(colours);
			v.Render(box);
		}
		sw.Restart();
		for (int k = 0; k < 120; k++)
		{
			v.Yaw += 0.05;
			dirty.SetValue(v, true);
			v.Render(box);
			Host.Pump();
		}
		GL.Finish();
		Mem.Row(n + ": materials changed, 120 frames", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		int[] vaos = (int[])typeof(GpuModelView).GetField("vao", Hidden).GetValue(v);
		bool[] tooBig = (bool[])typeof(GpuModelView).GetField("tooBig", Hidden).GetValue(v);
		Mem.StartPeak();
		sw.Restart();
		for (double z = 1; z < 40; z *= 1.2)
		{
			v.Zoom = z;
			v.PanX = 0.1 * z;
			dirty.SetValue(v, true);
			v.Render(box);
			Host.PumpFor(30);
		}
		Host.PumpUntil(() => vaos[0] != 0 || tooBig[0], () => v.Render(box));
		Mem.Row(n + ": zoomed to full detail, moved", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		v.ResetView();
		typeof(GpuModelView).GetField("cutOn", Hidden).SetValue(v, true);
		double[] hi = (double[])typeof(GpuModelView).GetField("cutHi", Hidden).GetValue(v);
		Mem.StartPeak();
		sw.Restart();
		for (int k = 0; k < 40; k++)
		{
			hi[1] = 1.0 - k / 50.0;
			v.Render(box);
			Host.PumpFor(10);
		}
		Host.PumpFor(300);
		Mem.Row(n + ": slice dragged", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		v.Dispose();
	}

	// ------------------------------------------------------------------ a ball too big for full detail

	/// <summary>big &lt;folder&gt; [radius] [full]: the preview window with a striped ball, whole, close up and cut; "full" = as if it were not too big.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Big(string dir, int r, bool full)
	{
		Directory.CreateDirectory(dir);
		if (full)
		{
			ModelPreview.MaxFullSurface = long.MaxValue;
		}
		Mem.Head();
		GeneratedShape shape = new GeneratedShape { Palette = new byte[256][] };
		shape.Palette[1] = new byte[4] { 200, 120, 60, 255 };
		shape.Palette[2] = new byte[4] { 70, 110, 200, 255 };
		shape.FillRows(-r, -r, r, r, (x, y, row) =>
		{
			double d = (double)r * r - (x + 0.5) * (x + 0.5) - (y + 0.5) * (y + 0.5);
			if (d > 0)
			{
				int h = (int)Math.Sqrt(d);
				row.Add(-h, h, (byte)(((y + r) / (r / 8) & 1) + 1));
			}
		});
		VoxelsStorage st = VoxelArrayConverter.FromShape(shape, "ball");
		ElementBounds box = ElementBounds.Fixed(0, 0, 700, 700);
		box.ParentBounds = ElementBounds.Empty;
		box.CalcWorldBounds();
		GpuModelView v = new GpuModelView(Host.Capi);
		FieldInfo dirty = typeof(GpuModelView).GetField("dirty", Hidden);
		Mem.StartPeak();
		v.SetModel(st);
		double s = Host.PumpUntil(() => v.HasModel, () => v.Render(box));
		Mem.Row("preview", s, Mem.StopPeak());
		ModelPreview.SurfaceModel m = ModelPreview.GetSurface(st);
		Console.WriteLine($"own cells of {m.CellSize}, {m.Count:N0} points");
		void Picture(string name)
		{
			for (int k = 0; k < 60; k++)
			{
				dirty.SetValue(v, true);
				v.Render(box);
				Host.PumpFor(30);
			}
			int w = (int)typeof(GpuModelView).GetField("fboW", Hidden).GetValue(v), h = (int)typeof(GpuModelView).GetField("fboH", Hidden).GetValue(v);
			byte[] px = new byte[w * h * 4];
			GL.BindTexture(TextureTarget.Texture2D, (int)typeof(GpuModelView).GetField("colorTex", Hidden).GetValue(v));
			GL.GetTexImage(TextureTarget.Texture2D, 0, PixelFormat.Bgra, PixelType.UnsignedByte, px);
			SavePng(px, w, h, Path.Combine(dir, name + ".png"));
			Console.WriteLine(name + ": level drawn " + typeof(GpuModelView).GetField("drawnLevel", Hidden).GetValue(v));
		}
		Picture("whole");
		v.Zoom = 12;
		Picture("near");
		v.ResetView();
		typeof(GpuModelView).GetField("cutOn", Hidden).SetValue(v, true);
		double[] hi = (double[])typeof(GpuModelView).GetField("cutHi", Hidden).GetValue(v);
		hi[1] = 0.6;
		hi[0] = 0.8;
		Picture("cut");
		v.Dispose();
	}

	// ------------------------------------------------------------------ projection

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Projection(string[] models)
	{
		try
		{
			BlockEntityMicroBlockCheck();
		}
		catch (Exception ex)
		{
			Console.WriteLine("shape mesh: " + ex);
		}
		BlockProjectionRenderer r = new BlockProjectionRenderer(Host.Capi);
		Mem.Head();
		Mem.Row("empty", 0, Mem.Private);
		for (int round = 1; round <= 3; round++)
		{
			foreach (string path in models)
			{
				ProjectionModel(r, path, round);
				r.Clear();
				r.Visible = false;
				Mem.Row("   projection hidden", 0, Mem.Private);
			}
			Alive("round " + round);
		}
		r.Dispose();
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void ProjectionModel(BlockProjectionRenderer r, string path, int round)
	{
		string n = Short(path, round);
		VoxelsStorage st = Load(path);
		Watch(n, st);
		st.SetBlockVoxelsOffsetAndAllign(At, new Vec3i(0, 0, 0), ModelAllign.Center);
		Stopwatch sw = Stopwatch.StartNew();
		Mem.StartPeak();
		BuildPlan plan = new BuildPlan();
		foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in st.GetVoxelBlocksReadOnly())
		{
			byte c = 0;
			for (int i = 0; i < 4096 && c == 0; i++)
			{
				c = kv.Value.MaterialIndex[i >> 8, (i >> 4) & 15, i & 15];
			}
			if (c != 0)
			{
				plan.Entries.Add(new BuildEntry { Pos = kv.Key, Block = Host.Blocks[c] });
			}
		}
		List<ProjectionItem> items = null;
		ProjectionPlanner.ComputeAsync(Host.Capi, st, st.MaterialMapping, plan, true, l => items = l);
		Host.PumpUntil(() => items != null);
		Mem.Row(n + ": " + items.Count + " positions, shapes", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		Mem.StartPeak();
		sw.Restart();
		r.SetItems(items);
		items = null;
		r.Visible = true;
		FieldInfo jobs = typeof(BlockProjectionRenderer).GetField("jobs", Hidden);
		Queue<Vec3i> dirty = (Queue<Vec3i>)typeof(BlockProjectionRenderer).GetField("dirty", Hidden).GetValue(r);
		Host.PumpUntil(() => dirty.Count == 0 && (int)jobs.GetValue(r) == 0, () => r.OnRenderFrame(0f, EnumRenderStage.Opaque));
		Mem.Row(n + ": projection shown", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		GC.KeepAlive(st);
	}

	/// <summary>The mod swallows errors of the game's shape mesher (it then draws the whole block): show them here.</summary>
	private static void BlockEntityMicroBlockCheck()
	{
		List<uint> one = new List<uint> { Vintagestory.GameContent.BlockEntityMicroBlock.ToUint(0, 0, 0, 8, 8, 8, 0) };
		MeshData m = Vintagestory.GameContent.BlockEntityMicroBlock.CreateMesh(Host.Capi, one, new int[1] { 1 }, null, null, one.ToArray());
		Console.WriteLine("shape mesh: " + m.VerticesCount + " vertices, " + m.TextureIds.Length + " textures");
	}

	// ------------------------------------------------------------------ the mod's own release

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Release(string[] models)
	{
		void Show(string what)
		{
			GCMemoryInfo i = GC.GetGCMemoryInfo(GCKind.Any);
			Console.WriteLine($"{what,-40} heap {Mem.MB(GC.GetTotalMemory(false)),6} MB   committed {Mem.MB(i.TotalCommittedBytes),6} MB   process {Mem.MB(Mem.Private),6} MB   gen2 {GC.CollectionCount(2)}");
		}
		HologramRenderer h = NewHologram();
		Show("empty");
		foreach (string path in models)
		{
			ReleaseModel(h, path);
			Show(Short(path) + " shown, turned");
		}
		h.SetModel(null);
		Show("hologram removed");
		MemoryRelease.Request(Host.Capi);
		for (int s = 2; s <= 30; s += 2)
		{
			Host.PumpFor(2000);
			Show("after " + s + " s");
		}
		h.Dispose();
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void ReleaseModel(HologramRenderer h, string path)
	{
		VoxelsStorage st = Load(path);
		h.SetModel(null);
		for (int i = 0; i < 4; i++)
		{
			st.RotateY_CW();
			st.SetBlockVoxelsOffsetAndAllign(At, new Vec3i(0, 0, 0), ModelAllign.Center);
			h.SetModel(st);
			Host.PumpUntil(() => !h.IsBuilding);
		}
	}

	// ------------------------------------------------------------------ keys faster than the build

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Keys(string[] models)
	{
		HologramRenderer h = NewHologram();
		Mem.Head();
		Mem.Row("empty", 0, Mem.Private);
		foreach (string path in models)
		{
			foreach (bool turn in new[] { true, false })
			{
				KeysModel(h, path, turn);
			}
		}
		h.Dispose();
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void KeysModel(HologramRenderer h, string path, bool turn)
	{
		VoxelsStorage st = Load(path);
		st.SetBlockVoxelsOffsetAndAllign(At, new Vec3i(0, 0, 0), ModelAllign.Center);
		h.SetModel(null);
		h.SetModel(st);
		double one = Host.PumpUntil(() => !h.IsBuilding);
		Mem.Row(Short(path) + ": placed", one, Mem.Private);
		Mem.StartPeak();
		Stopwatch sw = Stopwatch.StartNew();
		for (int i = 1; i <= 10; i++)
		{
			if (turn)
			{
				st.RotateY_CW();
			}
			st.SetBlockVoxelsOffsetAndAllign(At, new Vec3i(turn ? 0 : i, 0, 0), ModelAllign.Center);
			h.SetModel(st);
			Host.PumpFor(60);
		}
		Host.PumpUntil(() => !h.IsBuilding);
		double shown = sw.Elapsed.TotalSeconds;
		Mem.Row("   ten quick " + (turn ? "turns" : "shifts"), shown, Mem.StopPeak());
	}
}
