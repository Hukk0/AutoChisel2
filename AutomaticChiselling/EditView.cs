using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// The editor's picture of the model. The model is drawn in 32³ chunks, each on its own in video memory, so a change
/// sends only the chunks it touches; chunks far away are drawn coarser. The camera (free, with or without perspective)
/// is here too. Main thread only; the chunks are worked out on the mod's workers.
/// </summary>
internal sealed class EditView : IDisposable
{
	// ------------------------------------------------------------------ programs

	private const string Head = "#version 330 core\n";

	private const string Camera = @"
uniform mat3 uRot;      // rows: right, down, away
uniform vec3 uTarget;
uniform float uDist;
uniform vec4 uProj;     // x scale, y scale, depth a, depth b
uniform int uPersp;
vec4 project(vec3 p)
{
    vec3 v = uRot * (p - uTarget);
    float z = v.z + uDist;
    return uPersp != 0 ? vec4(v.xy * uProj.xy, uProj.z * z + uProj.w, z) : vec4(v.xy * uProj.xy / uDist, uProj.z * z + uProj.w, 1.0);
}
";

	private const string ModelVertex = Camera + @"
uniform usamplerBuffer uQuads;
uniform isamplerBuffer uPages;
uniform sampler2D uPalette;
uniform vec3 uEye;
flat out vec3 vColour;
flat out vec4 vShadow;
flat out vec2 vSize;
flat out int vAxis;
flat out int vMarked;
flat out float vCell;
out vec2 vUv;
out vec3 vPos;
void main()
{
    int id = gl_VertexID >> 2, corner = gl_VertexID & 3;
    uvec2 q = texelFetch(uQuads, id).xy;
    ivec4 page = texelFetch(uPages, id >> PAGE_BITS);
    int side = int(q.x >> 25) & 7, axis = side >> 1;
    bool pos = (side & 1) == 0;
    vec3 p = vec3(ivec3(q.x, q.x >> 5, q.x >> 10) & 31);
    vec2 size = vec2(ivec2(q.x >> 15, q.x >> 20) & 31) + 1.0;
    vec2 at = vec2(corner == 1 || corner == 2 ? size.x : 0.0, corner >= 2 ? size.y : 0.0);
    vec3 o = axis == 0 ? vec3(pos ? 1.0 : 0.0, at) : axis == 1 ? vec3(at.x, pos ? 1.0 : 0.0, at.y) : vec3(at, pos ? 1.0 : 0.0);
    float cell = float(page.w);
    vec3 w = vec3(page.xyz) + (p + o) * cell;
    vPos = w;
    vUv = at;
    vSize = size;
    vAxis = axis;
    vCell = cell;
    vMarked = int(q.x >> 28) & 1;
    vShadow = vec4(uvec4(q.y >> 8, q.y >> 10, q.y >> 12, q.y >> 14) & 3u);
    float light = axis == 1 ? (pos ? 1.12 : 0.58) : axis == 0 ? (pos ? 0.92 : 0.80) : (pos ? 0.86 : 0.72);
    vColour = texelFetch(uPalette, ivec2(int(q.y & 255u), 0), 0).rgb * light;
    // A side that looks away from the eye.
    float facing = uPersp != 0 ? uEye[axis] - w[axis] : -uRot[axis].z;
    gl_Position = (pos ? facing > 0.0 : facing < 0.0) ? project(w) : vec4(0.0, 0.0, -2.0, 1.0);
}
";

	private const string ModelFragment = @"
flat in vec3 vColour;
flat in vec4 vShadow;
flat in vec2 vSize;
flat in int vAxis;
flat in int vMarked;
flat in float vCell;
in vec2 vUv;
in vec3 vPos;
uniform int uEdges;
uniform int uBlocks;
uniform int uShadows;
uniform vec3 uGrid;
out vec4 colour;
float lines(vec2 p, vec2 w, float wide)
{
    vec2 d = 0.5 - abs(fract(p) - 0.5);
    vec2 l = 1.0 - smoothstep(vec2(0.0), w * wide, d);
    // Lines closer than a few pixels would only make the model dark.
    l *= clamp((1.0 / w - 3.0) / 7.0, 0.0, 1.0);
    return max(l.x, l.y);
}
void main()
{
    vec3 c = vColour;
    vec2 f = vUv / vSize;
    if (uShadows != 0)
        c *= 0.52 + 0.16 * mix(mix(vShadow.x, vShadow.y, f.x), mix(vShadow.w, vShadow.z, f.x), f.y);
    if (vMarked != 0)
    {
        float stripe = step(0.5, fract((gl_FragCoord.x + gl_FragCoord.y) / 16.0));
        c = mix(c, vec3(0.30, 0.62, 1.0), 0.42 + 0.16 * stripe);
    }
    vec2 w = max(fwidth(vUv), vec2(1e-5));
    if (uEdges != 0 && vCell < 1.5)
        c *= 1.0 - 0.32 * lines(vUv, w, 1.1);
    if (uBlocks != 0)
    {
        vec3 g = (vPos - uGrid) / 16.0;
        vec2 p = vAxis == 0 ? g.yz : vAxis == 1 ? g.xz : g.xy;
        vec2 bw = max(fwidth(p), vec2(1e-6));
        float l = lines(p, bw, 1.8);
        c = mix(c, dot(c, vec3(0.33)) > 0.5 ? vec3(0.0) : vec3(1.0), 0.45 * l);
    }
    colour = vec4(min(c, vec3(1.0)), 1.0);
}
";

	private const string LineVertex = Camera + @"
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec4 aColour;
uniform float uPull;
out vec4 vColour;
void main()
{
    gl_Position = project(aPos);
    gl_Position.z -= uPull * gl_Position.w;
    vColour = aColour;
}
";

	private const string LineFragment = @"
in vec4 vColour;
uniform float uAlpha;
out vec4 colour;
void main()
{
    colour = vec4(vColour.rgb, vColour.a * uAlpha);
}
";

	private const string FloorVertex = Camera + @"
uniform vec4 uArea;
uniform float uFloor;
out vec2 vAt;
void main()
{
    vAt = vec2((gl_VertexID & 1) == 0 ? uArea.x : uArea.z, (gl_VertexID & 2) == 0 ? uArea.y : uArea.w);
    gl_Position = project(vec3(vAt.x, uFloor, vAt.y));
}
";

	private const string FloorFragment = @"
in vec2 vAt;
uniform vec4 uArea;
uniform vec3 uGrid;
out vec4 colour;
float lines(vec2 p, vec2 w)
{
    vec2 d = 0.5 - abs(fract(p) - 0.5);
    vec2 l = (1.0 - smoothstep(vec2(0.0), w * 1.2, d)) * clamp((1.0 / w - 4.0) / 8.0, 0.0, 1.0);
    return max(l.x, l.y);
}
void main()
{
    vec2 w = max(fwidth(vAt), vec2(1e-5));
    float a = 0.10 * lines(vAt, w) + 0.30 * lines((vAt - uGrid.xz) / 16.0, w / 16.0) + 0.05;
    // It fades out towards its edge.
    vec2 m = abs((vAt - (uArea.xy + uArea.zw) * 0.5) / ((uArea.zw - uArea.xy) * 0.5));
    colour = vec4(0.80, 0.78, 0.72, a * (1.0 - smoothstep(0.55, 1.0, max(m.x, m.y))));
}
";

	private sealed class Glsl
	{
		public readonly int Id;

		private readonly Dictionary<string, int> at = new Dictionary<string, int>();

		public Glsl(int id)
		{
			Id = id;
		}

		public int this[string name]
		{
			get
			{
				if (!at.TryGetValue(name, out int l))
				{
					at[name] = l = GL.GetUniformLocation(Id, name);
				}
				return l;
			}
		}
	}

	private Glsl modelProgram, lineProgram, floorProgram;

	private static Glsl Link(string vertex, string fragment)
	{
		int p = GL.CreateProgram();
		foreach ((ShaderType type, string code) in new[] { (ShaderType.VertexShader, vertex), (ShaderType.FragmentShader, fragment) })
		{
			int s = GL.CreateShader(type);
			GL.ShaderSource(s, Head + code);
			GL.CompileShader(s);
			GL.GetShader(s, ShaderParameter.CompileStatus, out int ok);
			if (ok == 0)
			{
				throw new InvalidOperationException(GL.GetShaderInfoLog(s));
			}
			GL.AttachShader(p, s);
			GL.DeleteShader(s);
		}
		GL.LinkProgram(p);
		GL.GetProgram(p, GetProgramParameterName.LinkStatus, out int linked);
		if (linked == 0)
		{
			throw new InvalidOperationException(GL.GetProgramInfoLog(p));
		}
		return new Glsl(p);
	}

	// ------------------------------------------------------------------ video memory

	/// <summary>Rectangles per page; a chunk has whole pages, and a page knows where its chunk is.</summary>
	private const int PageBits = 6;

	/// <summary>A chunk of single voxels in a checkerboard: the most rectangles one can have.</summary>
	private const int MostQuads = 32 * 32 * 32 * 3;

	private int quadBuf, quadTex, pageBuf, pageTex, indexBuf, emptyVao;

	/// <summary>Pages there is room for, and those in use from the start (freed ones among them are in <see cref="free"/>).</summary>
	private int pageRoom, pageTop;

	private int pageLimit;

	/// <summary>Freed runs of pages, sorted: first page → length.</summary>
	private readonly SortedList<int, int> free = new SortedList<int, int>();

	private sealed class Chunk
	{
		public int X, Y, Z;

		/// <summary>Where its rectangles are: first page, pages, rectangles.</summary>
		public int Page, Pages, Quads;

		/// <summary>What is drawn, and what is being worked out: level of detail and cut.</summary>
		public int Level, WantLevel;

		public long Clip = -2;

		/// <summary>Goes up when the chunk has to be worked out anew; results for an older number are dropped.</summary>
		public int Version;

		public bool Queued;

		public float Near;

		/// <summary>Rectangles it had when it was last worked out voxel by voxel.</summary>
		public int Fine;
	}

	private readonly Dictionary<long, Chunk> chunks = new Dictionary<long, Chunk>();

	private readonly List<Chunk> visible = new List<Chunk>();

	private readonly struct Done
	{
		public readonly Chunk Chunk;

		public readonly int Version, Level;

		public readonly long Clip;

		public readonly uint[] Quads;

		public Done(Chunk c, int version, int level, long clip, uint[] quads)
		{
			(Chunk, Version, Level, Clip, Quads) = (c, version, level, clip, quads);
		}
	}

	private sealed record Work(Chunk Chunk, int Version, int Level, long ClipKey);

	private readonly ConcurrentQueue<Work> queue = new ConcurrentQueue<Work>();

	private readonly ConcurrentQueue<Done> done = new ConcurrentQueue<Done>();

	private int workers, waiting;

	private static readonly ThreadLocal<EditMesher> mesher = new ThreadLocal<EditMesher>(() => new EditMesher());

	private readonly ICoreClientAPI capi;

	private readonly EditVoxels voxels;

	private volatile EditSelection drawnSelection;

	private readonly object clipGate = new object();

	private EditBounds clip = EditBrush.NoClip;

	private bool disposed;

	private bool dirty = true;

	private long totalQuads;

	/// <summary>Rectangles of the whole model at full detail: whether coarse levels are needed must not depend on them being used.</summary>
	private long fineQuads;

	/// <summary>Chunks still being worked out.</summary>
	public int Waiting => Volatile.Read(ref waiting);

	public long Quads => totalQuads;

	public int ChunkCount => chunks.Count;

	// ------------------------------------------------------------------ what is shown

	public bool Edges = true, Blocks, Shadows = true, Floor = true, Perspective = true;

	/// <summary>Other colours for the palette (the blocks' ones), null = the model's own.</summary>
	public byte[][] PaletteOverride;

	private byte[][] shownPalette, shownOverride;

	/// <summary>Where the block grid starts.</summary>
	public int GridX, GridY, GridZ;

	/// <summary>The floor: a plane under the model that things can be built on.</summary>
	public int FloorY;

	/// <summary>The visible part of the model; <see cref="EditBrush.NoClip"/> for all of it.</summary>
	public EditBounds Clip
	{
		get => clip;
		set
		{
			if (!value.Equals(clip))
			{
				lock (clipGate)
				{
					clip = value;
				}
				clipMoved = true;
				dirty = true;
			}
		}
	}

	private bool clipMoved;

	public void Touch()
	{
		dirty = true;
	}

	/// <summary>A worker is changing the model: the picture stays as it is.</summary>
	public bool Hold;

	public EditView(ICoreClientAPI capi, EditVoxels voxels)
	{
		this.capi = capi;
		this.voxels = voxels;
	}

	// ------------------------------------------------------------------ camera

	// The same angles as in GpuModelView: the editor opens with the picture the preview showed.
	public double Yaw = GpuModelView.DefaultYaw, Pitch = GpuModelView.DefaultPitch;

	public double TargetX, TargetY, TargetZ;

	/// <summary>From the eye to the point the camera turns around.</summary>
	public double Distance = 100.0;

	private const double Fov = 45.0;

	private static readonly double Focal = 1.0 / Math.Tan(Fov * Math.PI / 360.0);

	private int width = 1, height = 1;

	private readonly double[] rot = new double[9];

	private void SetRot()
	{
		double cosY = Math.Cos(Yaw), sinY = Math.Sin(Yaw), cosP = Math.Cos(Pitch), sinP = Math.Sin(Pitch);
		rot[0] = -cosY;
		rot[1] = 0.0;
		rot[2] = sinY;
		rot[3] = sinY * sinP;
		rot[4] = -cosP;
		rot[5] = cosY * sinP;
		rot[6] = sinY * cosP;
		rot[7] = sinP;
		rot[8] = cosY * cosP;
	}

	/// <summary>Looks at the whole model (or the given part of it) without turning.</summary>
	public void Frame(in EditBounds b)
	{
		if (b.IsEmpty)
		{
			(TargetX, TargetY, TargetZ, Distance) = (GridX + 8, FloorY + 8, GridZ + 8, 80.0);
			dirty = true;
			return;
		}
		TargetX = (b.MinX + b.MaxX + 1) / 2.0;
		TargetY = (b.MinY + b.MaxY + 1) / 2.0;
		TargetZ = (b.MinZ + b.MaxZ + 1) / 2.0;
		SetRot();
		double hx = b.SizeX / 2.0, hy = b.SizeY / 2.0, hz = b.SizeZ / 2.0;
		double far = 1.0;
		double aspect = (double)width / Math.Max(1, height);
		// Every corner has to be in the picture.
		for (int i = 0; i < 8; i++)
		{
			double x = (i & 1) == 0 ? -hx : hx, y = (i & 2) == 0 ? -hy : hy, z = (i & 4) == 0 ? -hz : hz;
			double sx = Math.Abs(rot[0] * x + rot[1] * y + rot[2] * z), sy = Math.Abs(rot[3] * x + rot[4] * y + rot[5] * z);
			double sz = rot[6] * x + rot[7] * y + rot[8] * z;
			double need = Math.Max(sx * Focal / aspect, sy * Focal);
			far = Math.Max(far, Perspective ? need - sz : need);
		}
		Distance = Math.Max(8.0, far * 1.12);
		dirty = true;
	}

	public void Rotate(double yaw, double pitch)
	{
		Yaw = yaw;
		Pitch = Math.Clamp(pitch, -Math.PI / 2.0, Math.PI / 2.0);
		dirty = true;
	}

	/// <summary>Moves the camera by pixels on the screen; the target's depth follows the mouse exactly.</summary>
	public void Pan(double px, double py)
	{
		SetRot();
		double k = 2.0 * Distance / (Focal * height);
		Shift(-px * k, -py * k, 0.0);
	}

	/// <summary>Moves the camera to the right, down and away from the eye, in voxels.</summary>
	public void Shift(double right, double down, double away)
	{
		SetRot();
		TargetX += rot[0] * right + rot[3] * down + rot[6] * away;
		TargetY += rot[1] * right + rot[4] * down + rot[7] * away;
		TargetZ += rot[2] * right + rot[5] * down + rot[8] * away;
		double lim = EditVoxels.Limit * 1.2;
		TargetX = Math.Clamp(TargetX, -lim, lim);
		TargetY = Math.Clamp(TargetY, -lim, lim);
		TargetZ = Math.Clamp(TargetZ, -lim, lim);
		dirty = true;
	}

	/// <summary>Zooms by a factor towards a point of the picture, which stays under the mouse.</summary>
	public void Zoom(double factor, double mx, double my)
	{
		double d = Math.Clamp(Distance * factor, 2.0, EditVoxels.Limit * 6.0);
		factor = d / Distance;
		Ray(mx, my, out double ox, out double oy, out double oz, out double dx, out double dy, out double dz);
		EditVoxels.Hit hit = voxels.Cast(ox, oy, oz, dx, dy, dz, VisibleBounds, before: false);
		double t;
		if (hit.Found)
		{
			t = hit.T;
		}
		else
		{
			// Nothing there: the plane through the target.
			double away = dx * rot[6] + dy * rot[7] + dz * rot[8];
			t = ((TargetX - ox) * rot[6] + (TargetY - oy) * rot[7] + (TargetZ - oz) * rot[8]) / Math.Max(1e-6, away);
		}
		double hx = ox + dx * t, hy = oy + dy * t, hz = oz + dz * t;
		TargetX = hx + (TargetX - hx) * factor;
		TargetY = hy + (TargetY - hy) * factor;
		TargetZ = hz + (TargetZ - hz) * factor;
		Distance = d;
		dirty = true;
	}

	/// <summary>The part of the model that is there and not hidden by the slice.</summary>
	public EditBounds VisibleBounds
	{
		get
		{
			EditBounds b = voxels.Bounds;
			if (b.IsEmpty)
			{
				return b;
			}
			return new EditBounds
			{
				MinX = Math.Max(b.MinX, clip.MinX), MinY = Math.Max(b.MinY, clip.MinY), MinZ = Math.Max(b.MinZ, clip.MinZ),
				MaxX = Math.Min(b.MaxX, clip.MaxX), MaxY = Math.Min(b.MaxY, clip.MaxY), MaxZ = Math.Min(b.MaxZ, clip.MaxZ)
			};
		}
	}

	/// <summary>The line of sight through a point of the picture (pixels from its upper left corner).</summary>
	public void Ray(double mx, double my, out double ox, out double oy, out double oz, out double dx, out double dy, out double dz)
	{
		SetRot();
		double aspect = (double)width / height;
		double nx = (mx / width * 2.0 - 1.0) * aspect / Focal, ny = (my / height * 2.0 - 1.0) / Focal;
		double ex = TargetX - rot[6] * Distance, ey = TargetY - rot[7] * Distance, ez = TargetZ - rot[8] * Distance;
		if (Perspective)
		{
			(ox, oy, oz) = (ex, ey, ez);
			dx = rot[6] + rot[0] * nx + rot[3] * ny;
			dy = rot[7] + rot[1] * nx + rot[4] * ny;
			dz = rot[8] + rot[2] * nx + rot[5] * ny;
			double l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
			dx /= l;
			dy /= l;
			dz /= l;
			return;
		}
		// Parallel lines start far enough back to have the whole model in front of them.
		double back = Reach + Distance;
		nx *= Distance;
		ny *= Distance;
		ox = TargetX - rot[6] * back + rot[0] * nx + rot[3] * ny;
		oy = TargetY - rot[7] * back + rot[1] * nx + rot[4] * ny;
		oz = TargetZ - rot[8] * back + rot[2] * nx + rot[5] * ny;
		(dx, dy, dz) = (rot[6], rot[7], rot[8]);
	}

	/// <summary>Where a point is in the picture (pixels), and how far in front of the eye.</summary>
	public (double x, double y, double depth) Project(double x, double y, double z)
	{
		x -= TargetX;
		y -= TargetY;
		z -= TargetZ;
		double vx = rot[0] * x + rot[1] * y + rot[2] * z, vy = rot[3] * x + rot[4] * y + rot[5] * z, vz = rot[6] * x + rot[7] * y + rot[8] * z + Distance;
		double w = Perspective ? Math.Max(vz, 1e-6) : Distance;
		double aspect = (double)width / height;
		return ((vx * Focal / aspect / w + 1.0) * 0.5 * width, (vy * Focal / w + 1.0) * 0.5 * height, vz);
	}

	/// <summary>
	/// A test for points against a frame on the screen, with the camera as it is now: 0 = inside, else a bit for each
	/// side of the frame the point is beyond (and one for behind the eye). For any thread.
	/// </summary>
	public Func<double, double, double, int> Outside(double x0, double y0, double x1, double y1)
	{
		SetRot();
		double[] r = (double[])rot.Clone();
		double tx = TargetX, ty = TargetY, tz = TargetZ, dist = Distance;
		bool persp = Perspective;
		double aspect = (double)width / height;
		double l = (x0 / width * 2.0 - 1.0) * aspect / Focal, rr = (x1 / width * 2.0 - 1.0) * aspect / Focal;
		double t = (y0 / height * 2.0 - 1.0) / Focal, b = (y1 / height * 2.0 - 1.0) / Focal;
		return (x, y, z) =>
		{
			x -= tx;
			y -= ty;
			z -= tz;
			double vx = r[0] * x + r[1] * y + r[2] * z, vy = r[3] * x + r[4] * y + r[5] * z, vz = r[6] * x + r[7] * y + r[8] * z + dist;
			double w = persp ? vz : dist;
			return (vx < l * w ? 1 : 0) | (vx > rr * w ? 2 : 0) | (vy < t * w ? 4 : 0) | (vy > b * w ? 8 : 0) | (persp && vz <= 0.0 ? 16 : 0);
		};
	}

	/// <summary>How many pixels a voxel at the point the camera turns around is wide.</summary>
	public double PixelsPerVoxel => Focal * height / (2.0 * Distance);

	/// <summary>From the target to the farthest corner of the model and the floor.</summary>
	private double Reach
	{
		get
		{
			EditBounds b = voxels.Bounds;
			b.Add(GridX, FloorY, GridZ, GridX + 16, FloorY, GridZ + 16);
			double x = Math.Max(Math.Abs(b.MinX - TargetX), Math.Abs(b.MaxX + 1 - TargetX));
			double y = Math.Max(Math.Abs(b.MinY - TargetY), Math.Abs(b.MaxY + 1 - TargetY));
			double z = Math.Max(Math.Abs(b.MinZ - TargetZ), Math.Abs(b.MaxZ + 1 - TargetZ));
			return Math.Sqrt(x * x + y * y + z * z) + FloorMargin * 1.5;
		}
	}

	// ------------------------------------------------------------------ chunks

	private const int FloorMargin = 96;

	/// <summary>Coarser chunks are only used for models with more rectangles than this.</summary>
	internal static long DetailFrom = 2_500_000;

	private static long ChunkKey(int x, int y, int z) => EditVoxels.Key(x, y, z);

	private Chunk ChunkAt(int x, int y, int z, bool make)
	{
		long key = ChunkKey(x, y, z);
		if (!chunks.TryGetValue(key, out Chunk c) && make)
		{
			chunks[key] = c = new Chunk { X = x, Y = y, Z = z };
		}
		return c;
	}

	/// <summary>Takes up what changed in the model since the last picture.</summary>
	private void TakeChanges()
	{
		if (drawnSelection != voxels.Selection)
		{
			drawnSelection = voxels.Selection;
			dirty = true;
		}
		HashSet<long> cells = voxels.TakeChanged();
		if (cells == null)
		{
			HashSet<long> have = new HashSet<long>();
			foreach (long key in voxels.CellKeys())
			{
				EditVoxels.Unkey(key, out int cx, out int cy, out int cz);
				have.Add(ChunkKey(cx >> 1, cy >> 1, cz >> 1));
			}
			foreach (long key in have)
			{
				EditVoxels.Unkey(key, out int x, out int y, out int z);
				ChunkAt(x, y, z, true);
			}
			List<Chunk> all = new List<Chunk>(chunks.Values);
			foreach (Chunk c in all)
			{
				c.Version++;
			}
			SortByDistance(all);
			foreach (Chunk c in all)
			{
				Ask(c);
			}
			dirty = true;
			return;
		}
		if (cells.Count == 0)
		{
			if (clipMoved)
			{
				MoveClip();
			}
			return;
		}
		HashSet<Chunk> hit = new HashSet<Chunk>();
		foreach (long key in cells)
		{
			EditVoxels.Unkey(key, out int cx, out int cy, out int cz);
			int x = cx >> 1, y = cy >> 1, z = cz >> 1;
			hit.Add(ChunkAt(x, y, z, true));
			// The cell lies in one corner of its chunk; the chunks around that corner see it too.
			int sx = (cx & 1) * 2 - 1, sy = (cy & 1) * 2 - 1, sz = (cz & 1) * 2 - 1;
			for (int i = 1; i < 8; i++)
			{
				Chunk n = ChunkAt(x + (i & 1) * sx, y + (i >> 1 & 1) * sy, z + (i >> 2) * sz, false);
				if (n != null)
				{
					hit.Add(n);
				}
			}
		}
		foreach (Chunk c in hit)
		{
			c.Version++;
		}
		// A brush is seen at once; a change of half the model comes in as it gets ready.
		if (hit.Count <= 96)
		{
			Chunk[] now = new Chunk[hit.Count];
			hit.CopyTo(now);
			Done[] made = new Done[now.Length];
			EditSelection s = drawnSelection;
			EditBounds b = clip;
			void One(int i)
			{
				made[i] = Make(now[i], now[i].Version, now[i].WantLevel, s, b);
			}
			if (now.Length <= 2)
			{
				for (int i = 0; i < now.Length; i++)
				{
					One(i);
				}
			}
			else
			{
				Parallel.For(0, now.Length, One);
			}
			foreach (Done d in made)
			{
				Take(d);
			}
		}
		else
		{
			List<Chunk> list = new List<Chunk>(hit);
			SortByDistance(list);
			foreach (Chunk c in list)
			{
				Ask(c);
			}
		}
		if (clipMoved)
		{
			MoveClip();
		}
		dirty = true;
	}

	private void MoveClip()
	{
		clipMoved = false;
		List<Chunk> list = new List<Chunk>();
		foreach (Chunk c in chunks.Values)
		{
			long key = EditMesher.ClipKey(c.X, c.Y, c.Z, clip);
			if (key != c.Clip)
			{
				if (key == -1)
				{
					// Hidden altogether: gone at once.
					c.Version++;
					Take(new Done(c, c.Version, c.Level, -1, Array.Empty<uint>()));
					continue;
				}
				c.Version++;
				list.Add(c);
			}
		}
		SortByDistance(list);
		foreach (Chunk c in list)
		{
			Ask(c);
		}
	}

	private void SortByDistance(List<Chunk> list)
	{
		SetRot();
		double ex = TargetX - rot[6] * Distance, ey = TargetY - rot[7] * Distance, ez = TargetZ - rot[8] * Distance;
		foreach (Chunk c in list)
		{
			double dx = c.X * 32.0 + 16.0 - ex, dy = c.Y * 32.0 + 16.0 - ey, dz = c.Z * 32.0 + 16.0 - ez;
			c.Near = (float)(dx * dx + dy * dy + dz * dz);
		}
		list.Sort(static (a, b) => a.Near.CompareTo(b.Near));
	}

	/// <summary>Has a chunk worked out by the workers. It stays as it is in the picture until then.</summary>
	private void Ask(Chunk c)
	{
		if (c.Queued)
		{
			// The result of the job under way will be refused, and asked for again.
			return;
		}
		c.Queued = true;
		Interlocked.Increment(ref waiting);
		queue.Enqueue(new Work(c, c.Version, c.WantLevel, 0));
		int most = Math.Max(1, ModWorkers.Count - 1);
		while (true)
		{
			int n = Volatile.Read(ref workers);
			if (n >= most || n >= queue.Count)
			{
				return;
			}
			if (Interlocked.CompareExchange(ref workers, n + 1, n) == n)
			{
				Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.DenyChildAttach, ModWorkers.Instance);
			}
		}
	}

	private void Run()
	{
		try
		{
			while (!disposed && queue.TryDequeue(out Work w))
			{
				EditBounds b;
				lock (clipGate)
				{
					b = clip;
				}
				try
				{
					done.Enqueue(Make(w.Chunk, w.Version, w.Level, drawnSelection, b));
				}
				catch (Exception e)
				{
					capi.Logger.Warning("[AutoChisel] Editor: a part of the model could not be drawn: " + e);
					done.Enqueue(new Done(w.Chunk, w.Version, w.Level, 0, Array.Empty<uint>()));
				}
			}
		}
		finally
		{
			Interlocked.Decrement(ref workers);
		}
	}

	private Done Make(Chunk c, int version, int level, EditSelection s, in EditBounds b)
	{
		EditMesher m = mesher.Value;
		m.Build(voxels, s, c.X, c.Y, c.Z, b, level);
		return new Done(c, version, level, EditMesher.ClipKey(c.X, c.Y, c.Z, b), m.Quads.ToArray());
	}

	/// <summary>Puts a finished chunk into video memory.</summary>
	private void Take(Done d)
	{
		Chunk c = d.Chunk;
		int n = d.Quads.Length / 2;
		totalQuads += (long)n - c.Quads;
		if (d.Level == 0)
		{
			fineQuads += (long)n - c.Fine;
			c.Fine = n;
		}
		int pages = (n + (1 << PageBits) - 1) >> PageBits;
		if (pages != c.Pages)
		{
			Release(c);
			if (pages > 0 && !Reserve(c, pages))
			{
				// No room for it at this level.
				totalQuads -= n;
				c.Quads = 0;
				if (d.Level < EditMesher.MaxLevel)
				{
					coarsest = Math.Max(coarsest, d.Level + 1);
					c.WantLevel = d.Level + 1;
					c.Version++;
					Ask(c);
				}
				return;
			}
		}
		c.Quads = n;
		c.Level = d.Level;
		c.Clip = d.Clip;
		if (n > 0)
		{
			GL.BindBuffer(BufferTarget.TextureBuffer, quadBuf);
			GL.BufferSubData(BufferTarget.TextureBuffer, (IntPtr)((long)c.Page << (PageBits + 3)), d.Quads.Length * 4, d.Quads);
			int[] about = new int[pages * 4];
			for (int i = 0; i < pages; i++)
			{
				about[i * 4] = c.X * 32;
				about[i * 4 + 1] = c.Y * 32;
				about[i * 4 + 2] = c.Z * 32;
				about[i * 4 + 3] = 1 << d.Level;
			}
			GL.BindBuffer(BufferTarget.TextureBuffer, pageBuf);
			GL.BufferSubData(BufferTarget.TextureBuffer, (IntPtr)((long)c.Page * 16), about.Length * 4, about);
			GL.BindBuffer(BufferTarget.TextureBuffer, 0);
		}
		dirty = true;
	}

	/// <summary>The finest level there is room for.</summary>
	private int coarsest;

	private void Release(Chunk c)
	{
		if (c.Pages == 0)
		{
			return;
		}
		int at = c.Page, n = c.Pages;
		c.Pages = 0;
		free.Add(at, n);
		int i = free.IndexOfKey(at);
		if (i + 1 < free.Count && at + n == free.GetKeyAtIndex(i + 1))
		{
			n += free.GetValueAtIndex(i + 1);
			free.RemoveAt(i + 1);
			free.SetValueAtIndex(i, n);
		}
		if (i > 0 && free.GetKeyAtIndex(i - 1) + free.GetValueAtIndex(i - 1) == at)
		{
			at = free.GetKeyAtIndex(i - 1);
			n += free.GetValueAtIndex(i - 1);
			free.RemoveAt(i);
			free.SetValueAtIndex(--i, n);
		}
		if (at + n == pageTop)
		{
			free.RemoveAt(i);
			pageTop = at;
		}
	}

	private bool Reserve(Chunk c, int pages)
	{
		for (int i = 0; i < free.Count; i++)
		{
			int n = free.GetValueAtIndex(i);
			if (n < pages)
			{
				continue;
			}
			c.Page = free.GetKeyAtIndex(i);
			c.Pages = pages;
			free.RemoveAt(i);
			if (n > pages)
			{
				free.Add(c.Page + pages, n - pages);
			}
			return true;
		}
		if (pageTop + pages > pageRoom && !Grow(pageTop + pages))
		{
			return false;
		}
		c.Page = pageTop;
		c.Pages = pages;
		pageTop += pages;
		return true;
	}

	private bool Grow(int need)
	{
		if (need > pageLimit)
		{
			return false;
		}
		int room = (int)Math.Min(pageLimit, Math.Max(need, Math.Max(4096L, pageRoom * 2L)));
		int Bigger(int old, int bytes)
		{
			int b = GL.GenBuffer();
			GL.BindBuffer(BufferTarget.CopyWriteBuffer, b);
			GL.BufferData(BufferTarget.CopyWriteBuffer, (IntPtr)((long)room * bytes), IntPtr.Zero, BufferUsageHint.DynamicDraw);
			if (old != 0)
			{
				GL.BindBuffer(BufferTarget.CopyReadBuffer, old);
				GL.CopyBufferSubData(BufferTarget.CopyReadBuffer, BufferTarget.CopyWriteBuffer, IntPtr.Zero, IntPtr.Zero, (IntPtr)((long)pageTop * bytes));
				GL.BindBuffer(BufferTarget.CopyReadBuffer, 0);
				GL.DeleteBuffer(old);
			}
			GL.BindBuffer(BufferTarget.CopyWriteBuffer, 0);
			return b;
		}
		quadBuf = Bigger(quadBuf, 8 << PageBits);
		pageBuf = Bigger(pageBuf, 16);
		GL.GetInteger(GetPName.ActiveTexture, out int unit);
		GL.ActiveTexture(TextureUnit.Texture0);
		if (quadTex == 0)
		{
			quadTex = GL.GenTexture();
			pageTex = GL.GenTexture();
		}
		GL.BindTexture(TextureTarget.TextureBuffer, quadTex);
		GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.Rg32ui, quadBuf);
		GL.BindTexture(TextureTarget.TextureBuffer, pageTex);
		GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.Rgba32i, pageBuf);
		GL.BindTexture(TextureTarget.TextureBuffer, 0);
		GL.ActiveTexture((TextureUnit)unit);
		pageRoom = room;
		return true;
	}

	private void TakeDone()
	{
		long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 160;
		while (done.TryDequeue(out Done d))
		{
			Chunk c = d.Chunk;
			c.Queued = false;
			Interlocked.Decrement(ref waiting);
			if (d.Version != c.Version || d.Level != c.WantLevel)
			{
				// Changed meanwhile. The old result is still better than an older picture, unless the slice hid the chunk.
				if (EditMesher.ClipKey(c.X, c.Y, c.Z, clip) != -1)
				{
					Ask(c);
				}
				continue;
			}
			Take(d);
			if (Stopwatch.GetTimestamp() > until)
			{
				break;
			}
		}
	}

	// ------------------------------------------------------------------ lines and planes over the model

	private float[] overlay = new float[7 * 1024];

	private int lineFloats, fillFloats;

	private float[] fills = new float[7 * 1024];

	/// <summary>Another set of lines and planes: call before the first of them.</summary>
	public void ClearOverlay()
	{
		lineFloats = fillFloats = 0;
		dirty = true;
	}

	private static void Add(ref float[] list, ref int n, double x, double y, double z, uint rgba)
	{
		if (n + 7 > list.Length)
		{
			Array.Resize(ref list, list.Length * 2);
		}
		list[n++] = (float)x;
		list[n++] = (float)y;
		list[n++] = (float)z;
		list[n++] = (rgba >> 24) / 255f;
		list[n++] = (rgba >> 16 & 255) / 255f;
		list[n++] = (rgba >> 8 & 255) / 255f;
		list[n++] = (rgba & 255) / 255f;
	}

	/// <summary>A line; colours are 0xRRGGBBAA.</summary>
	public void Line(double x0, double y0, double z0, double x1, double y1, double z1, uint rgba)
	{
		Add(ref overlay, ref lineFloats, x0, y0, z0, rgba);
		Add(ref overlay, ref lineFloats, x1, y1, z1, rgba);
	}

	/// <summary>The edges of a box between two corners.</summary>
	public void WireBox(double x0, double y0, double z0, double x1, double y1, double z1, uint rgba)
	{
		for (int i = 0; i < 4; i++)
		{
			double a = (i & 1) == 0 ? 0.0 : 1.0, b = (i & 2) == 0 ? 0.0 : 1.0;
			Line(x0, y0 + (y1 - y0) * a, z0 + (z1 - z0) * b, x1, y0 + (y1 - y0) * a, z0 + (z1 - z0) * b, rgba);
			Line(x0 + (x1 - x0) * a, y0, z0 + (z1 - z0) * b, x0 + (x1 - x0) * a, y1, z0 + (z1 - z0) * b, rgba);
			Line(x0 + (x1 - x0) * a, y0 + (y1 - y0) * b, z0, x0 + (x1 - x0) * a, y0 + (y1 - y0) * b, z1, rgba);
		}
	}

	/// <summary>A see-through parallelogram: a corner and its two sides.</summary>
	public void Plane(double x, double y, double z, double ux, double uy, double uz, double vx, double vy, double vz, uint rgba)
	{
		Add(ref fills, ref fillFloats, x, y, z, rgba);
		Add(ref fills, ref fillFloats, x + ux, y + uy, z + uz, rgba);
		Add(ref fills, ref fillFloats, x + ux + vx, y + uy + vy, z + uz + vz, rgba);
		Add(ref fills, ref fillFloats, x, y, z, rgba);
		Add(ref fills, ref fillFloats, x + ux + vx, y + uy + vy, z + uz + vz, rgba);
		Add(ref fills, ref fillFloats, x + vx, y + vy, z + vz, rgba);
	}

	/// <summary>All six sides of a box, see-through.</summary>
	public void SolidBox(double x0, double y0, double z0, double x1, double y1, double z1, uint rgba)
	{
		double sx = x1 - x0, sy = y1 - y0, sz = z1 - z0;
		Plane(x0, y0, z0, sx, 0, 0, 0, 0, sz, rgba);
		Plane(x0, y1, z0, sx, 0, 0, 0, 0, sz, rgba);
		Plane(x0, y0, z0, 0, sy, 0, 0, 0, sz, rgba);
		Plane(x1, y0, z0, 0, sy, 0, 0, 0, sz, rgba);
		Plane(x0, y0, z0, sx, 0, 0, 0, sy, 0, rgba);
		Plane(x0, y0, z1, sx, 0, 0, 0, sy, 0, rgba);
	}

	// ------------------------------------------------------------------ drawing

	private int fbo, colourTex, msFbo, msColour, msDepth, texW, texH, paletteTex, lineVao, lineBuf;

	private bool made;

	private void Make()
	{
		if (made)
		{
			return;
		}
		made = true;
		modelProgram = Link(ModelVertex.Replace("PAGE_BITS", PageBits.ToString()), ModelFragment);
		lineProgram = Link(LineVertex, LineFragment);
		floorProgram = Link(FloorVertex, FloorFragment);
		GL.GetInteger(GetPName.MaxTextureBufferSize, out int texels);
		// At most 1 GB for the rectangles.
		pageLimit = (int)(Math.Min(texels, 128L << 20) >> PageBits);
		emptyVao = GL.GenVertexArray();
		indexBuf = GL.GenBuffer();
		int[] index = new int[MostQuads * 6];
		for (int q = 0; q < MostQuads; q++)
		{
			int i = q * 6, v = q * 4;
			index[i] = v;
			index[i + 1] = v + 1;
			index[i + 2] = v + 2;
			index[i + 3] = v;
			index[i + 4] = v + 2;
			index[i + 5] = v + 3;
		}
		GL.BindVertexArray(emptyVao);
		GL.BindBuffer(BufferTarget.ElementArrayBuffer, indexBuf);
		GL.BufferData(BufferTarget.ElementArrayBuffer, index.Length * 4, index, BufferUsageHint.StaticDraw);
		lineVao = GL.GenVertexArray();
		lineBuf = GL.GenBuffer();
		GL.BindVertexArray(lineVao);
		GL.BindBuffer(BufferTarget.ArrayBuffer, lineBuf);
		GL.EnableVertexAttribArray(0);
		GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 28, 0);
		GL.EnableVertexAttribArray(1);
		GL.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 28, 12);
		GL.BindVertexArray(0);
		GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
	}

	private void Resize(int w, int h)
	{
		if (fbo != 0 && texW == w && texH == h)
		{
			return;
		}
		FreeTarget();
		texW = w;
		texH = h;
		GL.GetInteger(GetPName.MaxSamples, out int most);
		int samples = Math.Min(4, most);
		msColour = GL.GenRenderbuffer();
		GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, msColour);
		GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, samples, RenderbufferStorage.Rgba8, w, h);
		msDepth = GL.GenRenderbuffer();
		GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, msDepth);
		GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, samples, RenderbufferStorage.DepthComponent24, w, h);
		GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
		msFbo = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, msFbo);
		GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, msColour);
		GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, msDepth);
		FramebufferErrorCode a = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		colourTex = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, colourTex);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
		fbo = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, colourTex, 0);
		FramebufferErrorCode b = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		if (a != FramebufferErrorCode.FramebufferComplete || b != FramebufferErrorCode.FramebufferComplete)
		{
			throw new InvalidOperationException("framebuffer incomplete: " + a + ", " + b);
		}
	}

	private void FreeTarget()
	{
		GL.DeleteFramebuffer(fbo);
		GL.DeleteFramebuffer(msFbo);
		GL.DeleteTexture(colourTex);
		GL.DeleteRenderbuffer(msColour);
		GL.DeleteRenderbuffer(msDepth);
		fbo = msFbo = colourTex = msColour = msDepth = 0;
	}

	/// <summary>Size of the picture in pixels; needed before the first look through the camera.</summary>
	public void SetSize(int w, int h)
	{
		w = Math.Max(1, w);
		h = Math.Max(1, h);
		if (w != width || h != height)
		{
			width = w;
			height = h;
			dirty = true;
		}
	}

	private readonly float[] rotF = new float[9];

	private double near, far;

	/// <summary>Brings the picture up to date (only when something changed) and returns its texture.</summary>
	public int Render()
	{
		// Save the state the game expects back.
		GL.GetInteger(GetPName.FramebufferBinding, out int prevFbo);
		int[] prevViewport = new int[4];
		GL.GetInteger(GetPName.Viewport, prevViewport);
		GL.GetInteger(GetPName.CurrentProgram, out int prevProgram);
		GL.GetInteger(GetPName.VertexArrayBinding, out int prevVao);
		GL.GetInteger(GetPName.ArrayBufferBinding, out int prevBuf);
		GL.GetInteger(GetPName.ActiveTexture, out int prevUnit);
		GL.ActiveTexture(TextureUnit.Texture0);
		GL.GetInteger(GetPName.TextureBinding2D, out int prevTex);
		bool depthTest = GL.IsEnabled(EnableCap.DepthTest), blend = GL.IsEnabled(EnableCap.Blend), cull = GL.IsEnabled(EnableCap.CullFace), scissor = GL.IsEnabled(EnableCap.ScissorTest);
		GL.GetBoolean(GetPName.DepthWritemask, out bool depthMask);
		GL.GetInteger(GetPName.DepthFunc, out int depthFunc);
		GL.GetInteger(GetPName.BlendSrcRgb, out int srcRgb);
		GL.GetInteger(GetPName.BlendDstRgb, out int dstRgb);
		GL.GetInteger(GetPName.BlendSrcAlpha, out int srcA);
		GL.GetInteger(GetPName.BlendDstAlpha, out int dstA);
		bool[] mask = new bool[4];
		GL.GetBoolean(GetPName.ColorWritemask, mask);
		try
		{
			Make();
			if (!Hold)
			{
				TakeChanges();
				TakeDone();
			}
			if (voxels.Palette != shownPalette || PaletteOverride != shownOverride)
			{
				UploadPalette();
			}
			if (!dirty && texW == width && texH == height)
			{
				return colourTex;
			}
			dirty = false;
			Resize(width, height);
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, msFbo);
			GL.Viewport(0, 0, width, height);
			GL.Disable(EnableCap.ScissorTest);
			GL.Disable(EnableCap.Blend);
			GL.Disable(EnableCap.CullFace);
			GL.Enable(EnableCap.DepthTest);
			GL.DepthMask(true);
			GL.DepthFunc(DepthFunction.Less);
			GL.ColorMask(true, true, true, true);
			GL.ClearColor(0.165f, 0.163f, 0.160f, 1f);
			GL.ClearDepth(1.0);
			GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
			SetPlanes();
			DrawModel();
			GL.Enable(EnableCap.Blend);
			GL.BlendFuncSeparate(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha, BlendingFactorSrc.Zero, BlendingFactorDest.One);
			GL.DepthMask(false);
			if (Floor)
			{
				DrawFloor();
			}
			DrawOverlay();
			GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, msFbo);
			GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, fbo);
			GL.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
			return colourTex;
		}
		finally
		{
			GL.ActiveTexture(TextureUnit.Texture1);
			GL.BindTexture(TextureTarget.TextureBuffer, 0);
			GL.ActiveTexture(TextureUnit.Texture2);
			GL.BindTexture(TextureTarget.TextureBuffer, 0);
			GL.ActiveTexture(TextureUnit.Texture0);
			GL.BindVertexArray(prevVao);
			GL.BindBuffer(BufferTarget.ArrayBuffer, prevBuf);
			GL.UseProgram(prevProgram);
			GL.BindTexture(TextureTarget.Texture2D, prevTex);
			GL.ActiveTexture((TextureUnit)prevUnit);
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, prevFbo);
			GL.Viewport(prevViewport[0], prevViewport[1], prevViewport[2], prevViewport[3]);
			GL.BlendFuncSeparate((BlendingFactorSrc)srcRgb, (BlendingFactorDest)dstRgb, (BlendingFactorSrc)srcA, (BlendingFactorDest)dstA);
			Set(EnableCap.DepthTest, depthTest);
			Set(EnableCap.Blend, blend);
			Set(EnableCap.CullFace, cull);
			Set(EnableCap.ScissorTest, scissor);
			GL.DepthMask(depthMask);
			GL.DepthFunc((DepthFunction)depthFunc);
			GL.ColorMask(mask[0], mask[1], mask[2], mask[3]);
		}
	}

	private static void Set(EnableCap cap, bool on)
	{
		if (on)
		{
			GL.Enable(cap);
		}
		else
		{
			GL.Disable(cap);
		}
	}

	private void UploadPalette()
	{
		shownPalette = voxels.Palette;
		shownOverride = PaletteOverride;
		byte[] px = new byte[1024];
		for (int i = 0; i < 256; i++)
		{
			byte[] c = shownOverride?[i] ?? shownPalette?[i];
			for (int k = 0; k < 3; k++)
			{
				px[i * 4 + k] = c != null && k < c.Length ? c[k] : (byte)153;
			}
			px[i * 4 + 3] = 255;
		}
		if (paletteTex == 0)
		{
			paletteTex = GL.GenTexture();
			GL.BindTexture(TextureTarget.Texture2D, paletteTex);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
		}
		GL.BindTexture(TextureTarget.Texture2D, paletteTex);
		GL.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, 256, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, px);
		dirty = true;
	}

	/// <summary>Near and far: as close around the model as the eye allows, for the best depth.</summary>
	private void SetPlanes()
	{
		SetRot();
		EditBounds b = voxels.Bounds;
		b.Add(GridX - FloorMargin, FloorY, GridZ - FloorMargin, GridX + FloorMargin, FloorY, GridZ + FloorMargin);
		// A stroke may be growing the model right now.
		int extra = FloorMargin + (voxels.InStep ? 256 : 32);
		near = double.MaxValue;
		far = double.MinValue;
		for (int i = 0; i < 8; i++)
		{
			double x = ((i & 1) == 0 ? b.MinX - extra : b.MaxX + 1 + extra) - TargetX;
			double y = ((i & 2) == 0 ? b.MinY - extra : b.MaxY + 1 + extra) - TargetY;
			double z = ((i & 4) == 0 ? b.MinZ - extra : b.MaxZ + 1 + extra) - TargetZ;
			double d = rot[6] * x + rot[7] * y + rot[8] * z + Distance;
			near = Math.Min(near, d);
			far = Math.Max(far, d);
		}
		if (Perspective)
		{
			near = Math.Max(near, Math.Max(0.25, far / 100000.0));
		}
		far = Math.Max(far, near + 1.0);
	}

	private void SetCamera(Glsl p)
	{
		GL.UseProgram(p.Id);
		for (int i = 0; i < 9; i++)
		{
			rotF[i] = (float)rot[i];
		}
		GL.UniformMatrix3(p["uRot"], 1, true, rotF);
		GL.Uniform3(p["uTarget"], (float)TargetX, (float)TargetY, (float)TargetZ);
		GL.Uniform1(p["uDist"], (float)Distance);
		double a = Perspective ? (far + near) / (far - near) : 2.0 / (far - near);
		double c = Perspective ? -2.0 * far * near / (far - near) : -(far + near) / (far - near);
		GL.Uniform4(p["uProj"], (float)(Focal * height / width), (float)Focal, (float)a, (float)c);
		GL.Uniform1(p["uPersp"], Perspective ? 1 : 0);
	}

	private int[] counts = new int[256], bases = new int[256];

	private IntPtr[] offsets = new IntPtr[256];

	private readonly List<Chunk> again = new List<Chunk>();

	/// <summary>Chunks drawn in the last picture.</summary>
	public int Drawn { get; private set; }

	private void DrawModel()
	{
		double ex = TargetX - rot[6] * Distance, ey = TargetY - rot[7] * Distance, ez = TargetZ - rot[8] * Distance;
		double tanX = (double)width / height / Focal, tanY = 1.0 / Focal;
		double lenX = Math.Sqrt(1.0 + tanX * tanX), lenY = Math.Sqrt(1.0 + tanY * tanY);
		const double radius = 27.8;
		bool levels = fineQuads > DetailFrom || coarsest > 0;
		int n = 0;
		visible.Clear();
		again.Clear();
		foreach (Chunk c in chunks.Values)
		{
			if (c.Quads == 0 && c.WantLevel == 0)
			{
				continue;
			}
			double x = c.X * 32.0 + 16.0 - TargetX, y = c.Y * 32.0 + 16.0 - TargetY, z = c.Z * 32.0 + 16.0 - TargetZ;
			double vz = rot[6] * x + rot[7] * y + rot[8] * z + Distance;
			if (Perspective && vz < -radius)
			{
				continue;
			}
			double vx = Math.Abs(rot[0] * x + rot[1] * y + rot[2] * z), vy = Math.Abs(rot[3] * x + rot[4] * y + rot[5] * z);
			if (Perspective ? vx - vz * tanX > radius * lenX || vy - vz * tanY > radius * lenY
				: vx > Distance * tanX + radius || vy > Distance * tanY + radius)
			{
				continue;
			}
			// How large a voxel of this chunk is on the screen decides how fine it has to be.
			int want = coarsest;
			if (levels)
			{
				double px = Focal * height / (2.0 * (Perspective ? Math.Max(1.0, vz - radius) : Distance));
				// It gets coarse a little later than it gets fine again, or it would flicker between both.
				while (want < EditMesher.MaxLevel && px * (2 << want) < (c.WantLevel > want ? 1.5 : 1.15))
				{
					want++;
				}
			}
			if (want != c.WantLevel)
			{
				c.WantLevel = want;
				again.Add(c);
			}
			if (c.Quads == 0)
			{
				continue;
			}
			if (n == counts.Length)
			{
				Array.Resize(ref counts, n * 2);
				Array.Resize(ref bases, n * 2);
				Array.Resize(ref offsets, n * 2);
			}
			counts[n] = c.Quads * 6;
			bases[n++] = c.Page << (PageBits + 2);
		}
		foreach (Chunk c in again)
		{
			Ask(c);
		}
		Drawn = n;
		if (n == 0)
		{
			return;
		}
		SetCamera(modelProgram);
		GL.Uniform3(modelProgram["uEye"], (float)ex, (float)ey, (float)ez);
		GL.Uniform1(modelProgram["uPalette"], 0);
		GL.Uniform1(modelProgram["uQuads"], 1);
		GL.Uniform1(modelProgram["uPages"], 2);
		GL.Uniform1(modelProgram["uEdges"], Edges ? 1 : 0);
		GL.Uniform1(modelProgram["uBlocks"], Blocks ? 1 : 0);
		GL.Uniform1(modelProgram["uShadows"], Shadows ? 1 : 0);
		GL.Uniform3(modelProgram["uGrid"], (float)GridX, (float)GridY, (float)GridZ);
		GL.ActiveTexture(TextureUnit.Texture1);
		GL.BindTexture(TextureTarget.TextureBuffer, quadTex);
		GL.ActiveTexture(TextureUnit.Texture2);
		GL.BindTexture(TextureTarget.TextureBuffer, pageTex);
		GL.ActiveTexture(TextureUnit.Texture0);
		GL.BindTexture(TextureTarget.Texture2D, paletteTex);
		GL.BindVertexArray(emptyVao);
		unsafe
		{
			fixed (int* c = counts)
			fixed (int* b = bases)
			fixed (IntPtr* o = offsets)
			{
				GL.MultiDrawElementsBaseVertex(PrimitiveType.Triangles, c, DrawElementsType.UnsignedInt, (IntPtr)o, n, b);
			}
		}
	}

	private void DrawFloor()
	{
		EditBounds b = voxels.Bounds;
		if (b.IsEmpty)
		{
			b.Add(GridX, FloorY, GridZ, GridX + 15, FloorY, GridZ + 15);
		}
		// At least as wide as the model again on each side, so there is room to build on.
		int more = Math.Max(FloorMargin, Math.Min(1024, Math.Max(b.SizeX, b.SizeZ) / 4));
		SetCamera(floorProgram);
		GL.Uniform4(floorProgram["uArea"], (float)(b.MinX - more), (float)(b.MinZ - more), (float)(b.MaxX + 1 + more), (float)(b.MaxZ + 1 + more));
		GL.Uniform1(floorProgram["uFloor"], FloorY - 0.02f);
		GL.Uniform3(floorProgram["uGrid"], (float)GridX, (float)GridY, (float)GridZ);
		GL.BindVertexArray(emptyVao);
		GL.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
	}

	private void DrawOverlay()
	{
		if (lineFloats + fillFloats == 0)
		{
			return;
		}
		SetCamera(lineProgram);
		GL.BindVertexArray(lineVao);
		GL.BindBuffer(BufferTarget.ArrayBuffer, lineBuf);
		void Draw(float[] list, int n, PrimitiveType type, float behind)
		{
			if (n == 0)
			{
				return;
			}
			GL.BufferData(BufferTarget.ArrayBuffer, n * 4, list, BufferUsageHint.StreamDraw);
			// A touch nearer than the side it lies on.
			GL.Uniform1(lineProgram["uPull"], 0.00006f);
			GL.Uniform1(lineProgram["uAlpha"], 1f);
			GL.DrawArrays(type, 0, n / 7);
			if (behind > 0f)
			{
				// What the model hides shows through faintly.
				GL.DepthFunc(DepthFunction.Greater);
				GL.Uniform1(lineProgram["uAlpha"], behind);
				GL.DrawArrays(type, 0, n / 7);
				GL.DepthFunc(DepthFunction.Less);
			}
		}
		Draw(fills, fillFloats, PrimitiveType.Triangles, 0f);
		Draw(overlay, lineFloats, PrimitiveType.Lines, 0.22f);
	}

	public void Dispose()
	{
		if (disposed)
		{
			return;
		}
		disposed = true;
		queue.Clear();
		done.Clear();
		chunks.Clear();
		if (!made)
		{
			return;
		}
		FreeTarget();
		foreach (Glsl p in new[] { modelProgram, lineProgram, floorProgram })
		{
			if (p != null)
			{
				GL.DeleteProgram(p.Id);
			}
		}
		GL.DeleteTexture(quadTex);
		GL.DeleteTexture(pageTex);
		GL.DeleteTexture(paletteTex);
		GL.DeleteBuffer(quadBuf);
		GL.DeleteBuffer(pageBuf);
		GL.DeleteBuffer(indexBuf);
		GL.DeleteBuffer(lineBuf);
		GL.DeleteVertexArray(emptyVao);
		GL.DeleteVertexArray(lineVao);
	}
}
