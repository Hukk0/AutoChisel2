using System;
using System.Threading;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

/// <summary>
/// Rotatable 3D model preview drawn on the graphics card. Every surface voxel is one instance
/// (8 bytes in video memory); the vertex shader turns it into the up to three cube faces that
/// point at the viewer. The picture is drawn into an offscreen texture at twice the box size
/// (smoother edges) and only when the view, model or colours change.
/// Controls: left drag rotates, wheel zooms to the cursor, right drag pans, middle click resets.
/// The slice button in the corner cuts the picture open (GpuModelView.Cut.cs); the model itself is never touched.
/// The button in the upper left corner shows the blocks' real textures (GpuModelView.Textures.cs), the one in the
/// upper right corner opens the editor over the whole screen (GpuModelView.Expand.cs).
/// Main thread only, except the instance data, which is packed on a worker thread.
/// </summary>
public sealed partial class GpuModelView : IDisposable
{
	// ------------------------------------------------------------------ shared GL program

	/// <summary>A linked program and where its uniforms are (-1 = it has no such one).</summary>
	private sealed class Shader(int program)
	{
		public readonly int Program = program;

		public readonly int Rot = At(program, "uRot"), Center = At(program, "uCenter"), Scale = At(program, "uScale"), Pan = At(program, "uPan"),
			Depth = At(program, "uDepth"), Sign = At(program, "uSign"), Cell = At(program, "uCell"), Palette = At(program, "uPalette"),
			PerFace = At(program, "uPerFace"), CutLo = At(program, "uCutLo"), CutHi = At(program, "uCutHi"), Cap = At(program, "uCap");

		// Block textures only.
		public readonly int Table = At(program, "uTable"), List = At(program, "uList"), Layers = At(program, "uLayers"),
			BlockBase = At(program, "uBlockBase"), Pass = At(program, "uPass"), Whole = At(program, "uWhole");

		// Glass over the picture only.
		public readonly int Sum = At(program, "uSum"), Weight = At(program, "uWeight");

		private static int At(int program, string name) => GL.GetUniformLocation(program, name);
	}

	/// <summary>Flat colours; and the same drawing with the blocks' textures, made when it is first wanted.</summary>
	private static Shader flat, textured;

	private static bool programFailed, texturedFailed;

	/// <summary>The program of the picture being drawn.</summary>
	private Shader shader;

	private const string Version = "#version 330 core\n";

	private const string VertexCode = @"
layout(location = 0) in uvec4 aInst;
layout(location = 1) in uvec4 aFace;
uniform int uPerFace;
uniform mat3 uRot;
uniform vec3 uCenter;
uniform vec2 uScale;
uniform vec2 uPan;
uniform vec2 uDepth;
uniform ivec3 uSign;
uniform float uCell;
uniform sampler2D uPalette;
uniform vec3 uCutLo;
uniform vec3 uCutHi;
uniform vec4 uCap;
out vec3 vColor;
out float gl_ClipDistance[6];
#ifdef TEXTURED
uniform usampler2D uTable;
uniform usampler2D uList;
uniform ivec3 uBlockBase;
uniform int uPass;
uniform int uWhole;
out vec2 vUv;
flat out int vLayer;
flat out int vOver;
flat out vec3 vOverTint;
flat out float vShine;

int wrap(int a, int n)
{
    return a >= 0 ? a % n : n - 1 - (-a - 1) % n;
}

uint rotl(uint x, int r)
{
    return (x << r) | (x >> (32 - r));
}

uint mixIn(uint h, int v)
{
    return rotl(h ^ (rotl(uint(v) * 0xCC9E2D51u, 15) * 0x1B873593u), 13) * 5u + 0xE6546B64u;
}

// GameMath.MurmurHash3Mod: which of n variants the block at p shows.
int variant(ivec3 p, int n)
{
    uint h = mixIn(mixIn(mixIn(0x90u, p.x), p.y), p.z) ^ 3u;
    h = (h ^ (h >> 16)) * 2246822507u;
    h = (h ^ (h >> 13)) * 3266489909u;
    h = h ^ (h >> 16);
    // The game takes the hash as a signed number: below zero it is 2^32 less.
    uint m = uint(n), r = h % m;
    if (h >= 0x80000000u) r = (r + m - (0xFFFFFFFFu % m + 1u) % m) % m;
    return int(r);
}

// BakedCompositeTexture.GetTiledTexturesSelector
int tile(ivec3 p, int face, int turn, int w, int n)
{
    int h = max(1, n / w);
    ivec3 q = face == 0 ? ivec3(p.x, p.z, p.y) : face == 1 ? ivec3(p.z, -p.x, p.y) : face == 2 ? ivec3(-p.x, p.z, p.y)
        : face == 3 ? ivec3(-p.z, -p.x, p.y) : face == 4 ? ivec3(p.x, p.y, p.z) : ivec3(p.x, p.y, -p.z);
    if (turn == 0) return wrap(-q.x + q.y, w) + w * wrap(-q.z, h);
    if (turn == 1) return wrap(q.z + q.y, w) + w * wrap(q.x, h);
    if (turn == 2) return wrap(q.x + q.y, w) + w * wrap(q.z, h);
    return wrap(-q.z + q.y, w) + w * wrap(-q.x, h);
}
#endif
void main()
{
    int slot = gl_VertexID / 4;
    int c = gl_VertexID - slot * 4;
    int faces = int(aInst.w >> 8u);
    int mat = int(aInst.w & 255u);
    bool pos = uSign[slot] > 0;
    int bit = pos ? (1 << (slot * 2)) : (2 << (slot * 2));
    for (int i = 0; i < 6; i++) gl_ClipDistance[i] = 1.0;
    // Most sides are covered by other voxels: out before anything is looked up.
    if ((faces & bit) == 0)
    {
        gl_Position = vec4(0.0, 0.0, -2.0, 1.0);
        vColor = vec3(0.0);
#ifdef TEXTURED
        vUv = vec2(0.0);
        vLayer = vOver = -1;
        vOverTint = vec3(1.0);
        vShine = 0.0;
#endif
        return;
    }
    if (uPerFace != 0)
    {
        // Coarse points: one material per face direction (+X, -X, +Y, -Y, +Z, -Z), two per component.
        int d = slot * 2 + (pos ? 0 : 1);
        uint w = aFace[d >> 1];
        mat = int((d & 1) == 0 ? (w & 255u) : (w >> 8));
    }
    vec4 pc = texelFetch(uPalette, ivec2(mat, 0), 0);
#ifdef TEXTURED
    vUv = vec2(0.0);
    vLayer = vOver = -1;
    vOverTint = vec3(1.0);
    uvec4 about = texelFetch(uTable, ivec2(mat, 12), 0);
    vShine = 0.0;
    if (int(about.y & 1u) != uPass) pc.a = 0.0;
    // Drawn as whole blocks instead (GpuModelView.Whole.cs).
    if (uWhole != 0 && (about.y & 4u) != 0u) pc.a = 0.0;
#endif
    if (pc.a < 0.5)
    {
        gl_Position = vec4(0.0, 0.0, -2.0, 1.0);
        vColor = vec3(0.0);
        return;
    }
    vec2 q = vec2((c == 1 || c == 2) ? 1.0 : 0.0, (c >= 2) ? 1.0 : 0.0);
    float plane = pos ? 1.0 : 0.0;
    vec3 p = slot == 0 ? vec3(plane, q.x, q.y) : (slot == 1 ? vec3(q.x, plane, q.y) : vec3(q.x, q.y, plane));
    vec3 w = vec3(aInst.xyz) + p * uCell;
    // Cut faces lie exactly on the cut (uCap: 1 on the cut axis, and where the cut is).
    bool cap = uCap.w > -1.0e8;
    if (cap) w = mix(w, vec3(uCap.w), uCap.xyz);
    // Cut off = outside lo..hi. Measured just inside the voxel, so a face on the cut belongs to its own voxel.
    vec3 inner = w;
    inner[slot] += pos ? -0.01 : 0.01;
    vec3 dLo = inner - uCutLo;
    vec3 dHi = uCutHi - inner;
    for (int i = 0; i < 3; i++) { gl_ClipDistance[i * 2] = dLo[i]; gl_ClipDistance[i * 2 + 1] = dHi[i]; }
    vec3 v = uRot * (w - uCenter);
    float shade = slot == 1 ? (pos ? 1.12 : 0.58) : (slot == 0 ? (pos ? 0.92 : 0.80) : (pos ? 0.86 : 0.72));
    float dz = clamp((v.z - uDepth.x) * uDepth.y, 0.0, 1.0);
    // Cut open material is one step darker than any lit side, like in a section drawing.
    if (cap) { shade = 0.66; dz = max(dz - 2.0e-5, 0.0); }
    shade *= 1.0 - dz * 0.25;
#ifdef TEXTURED
    // The block the voxel belongs to, and the corner's place in it (0..1).
    vec3 mid = vec3(aInst.xyz) + 0.5;
    if (cap) mid = mix(mid, vec3(uCap.w + (pos ? -0.5 : 0.5)), uCap.xyz);
    ivec3 block = ivec3(floor(mid / 16.0));
    vec3 at = w / 16.0 - vec3(block);
    int face = slot == 0 ? (pos ? 1 : 3) : (slot == 1 ? (pos ? 4 : 5) : (pos ? 2 : 0));
    bool inside = abs(at[slot] - plane) > 0.01;
    uvec4 t = texelFetch(uTable, ivec2(mat, face * 2 + (inside ? 1 : 0)), 0);
    if (t.y > 0u)
    {
        int n = int(t.y), k = 0;
        ivec3 p = block + uBlockBase;
        if (n > 1) k = t.z >= 2u ? tile(p, face, int(t.z) - 2, int(t.w), n) : variant(t.z == 1u ? ivec3(p.x, 0, p.z) : p, n);
        k += int(t.x);
        vLayer = int(texelFetch(uList, ivec2(k % 1024, k / 1024), 0).r);
        // As BlockEntityMicroBlock.GenFaceInfo.GetRelativeUV.
        vUv = face == 0 ? vec2(1.0 - at.x, 1.0 - at.y) : face == 1 ? vec2(1.0 - at.z, 1.0 - at.y) : face == 2 ? vec2(at.x, 1.0 - at.y)
            : face == 3 ? vec2(at.z, 1.0 - at.y) : face == 4 ? vec2(1.0 - at.x, 1.0 - at.z) : vec2(1.0 - at.x, at.z);
        vec3 tint = vec3(uvec3(about.x, about.x >> 8, about.x >> 16) & 255u) / 255.0;
        // Grassy soil: only the grass takes the climate's colour.
        if (about.z > 0u)
        {
            vOver = face == 5 ? -1 : int(face == 4 ? about.w : about.z) - 1;
            vOverTint = tint;
            tint = vec3(1.0);
        }
        vColor = tint * shade;
        // applyReflectiveEffect of the game, without its flicker, the light from above.
        if ((about.y & 2u) != 0u)
        {
            vShine = slot == 1 && pos ? 0.4 : (pos ? 0.2 : 0.1);
            vColor *= 1.0 + vShine * 0.5;
        }
    }
    else
#endif
    vColor = min(pc.rgb * shade, vec3(1.0));
    gl_Position = vec4(v.x * uScale.x + uPan.x, v.y * uScale.y + uPan.y, dz * 2.0 - 1.0, 1.0);
}
";

	private const string FragmentCode = @"
in vec3 vColor;
layout(location = 0) out vec4 fragColor;
#ifdef TEXTURED
layout(location = 1) out vec4 fragWeight;
flat in float vShine;
uniform sampler2DArray uLayers;
uniform int uPass;
in vec2 vUv;
flat in int vLayer;
flat in int vOver;
flat in vec3 vOverTint;
#endif
void main()
{
#ifdef TEXTURED
    // Read before any branch: the level of detail needs all four pixels of a group.
    vec4 t = texture(uLayers, vec3(vUv, float(max(vLayer, 0))));
    vec4 o = texture(uLayers, vec3(vUv, float(max(vOver, 0))));
    if (vLayer >= 0)
    {
        if (vOver >= 0) t = vec4(mix(t.rgb, o.rgb * vOverTint, o.a), 1.0);
        if (t.a < (uPass == 0 ? 0.25 : 0.005)) discard;
        vec3 c = min(t.rgb * vColor, vec3(1.0));
        float a = uPass == 0 ? 1.0 : min(t.a + vShine, 1.0);
        fragWeight = vec4(a);
        fragColor = vec4(uPass == 0 ? c : c * a, a);
        return;
    }
#endif
    fragColor = vec4(vColor, 1.0);
}
";

	private static bool EnsureProgram(ICoreClientAPI capi)
	{
		if (flat == null && !programFailed)
		{
			flat = Link(capi, "");
			programFailed = flat == null;
		}
		return flat != null;
	}

	/// <summary>Without the textured program the preview goes on in flat colours.</summary>
	private static bool EnsureTextured(ICoreClientAPI capi)
	{
		if (textured == null && !texturedFailed)
		{
			textured = Link(capi, "#define TEXTURED\n");
			texturedFailed = textured == null;
		}
		return textured != null;
	}

	private static Shader Link(ICoreClientAPI capi, string defines) => Link(capi, defines + VertexCode, defines + FragmentCode);

	private static Shader Link(ICoreClientAPI capi, string vertex, string fragment)
	{
		try
		{
			int vs = Compile(capi, ShaderType.VertexShader, Version + vertex);
			int fs = Compile(capi, ShaderType.FragmentShader, Version + fragment);
			if (vs == 0 || fs == 0)
			{
				return null;
			}
			int p = GL.CreateProgram();
			GL.AttachShader(p, vs);
			GL.AttachShader(p, fs);
			GL.LinkProgram(p);
			GL.DeleteShader(vs);
			GL.DeleteShader(fs);
			GL.GetProgram(p, GetProgramParameterName.LinkStatus, out int ok);
			if (ok == 0)
			{
				capi.Logger.Warning("[AutoChisel] GPU preview shader link failed: " + GL.GetProgramInfoLog(p));
				GL.DeleteProgram(p);
				return null;
			}
			return new Shader(p);
		}
		catch (Exception e)
		{
			capi.Logger.Warning("[AutoChisel] GPU preview unavailable: " + e.Message);
			return null;
		}
	}

	private static int Compile(ICoreClientAPI capi, ShaderType type, string code)
	{
		int s = GL.CreateShader(type);
		GL.ShaderSource(s, code);
		GL.CompileShader(s);
		GL.GetShader(s, ShaderParameter.CompileStatus, out int ok);
		if (ok == 0)
		{
			capi.Logger.Warning("[AutoChisel] GPU preview shader compile failed: " + GL.GetShaderInfoLog(s));
			GL.DeleteShader(s);
			return 0;
		}
		return s;
	}

	// ------------------------------------------------------------------ the voxel's three sides

	/// <summary>Two triangles for each of the three sides that can face the viewer, out of four corners each.</summary>
	private static readonly byte[] CubeCorners = { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7, 8, 9, 10, 8, 10, 11 };

	private static int cubeCorners;

	/// <summary>Gives the bound vertex array the corners: shared by all of them and kept, like the programs.</summary>
	private static void BindCubeCorners()
	{
		bool made = cubeCorners != 0;
		if (!made)
		{
			cubeCorners = GL.GenBuffer();
		}
		GL.BindBuffer(BufferTarget.ElementArrayBuffer, cubeCorners);
		if (!made)
		{
			GL.BufferData(BufferTarget.ElementArrayBuffer, CubeCorners.Length, CubeCorners, BufferUsageHint.StaticDraw);
		}
	}

	/// <summary>Draws the points of the bound vertex array as voxels.</summary>
	private static void DrawCubes(int count)
	{
		GL.DrawElementsInstanced(PrimitiveType.Triangles, CubeCorners.Length, DrawElementsType.UnsignedByte, IntPtr.Zero, count);
	}

	// ------------------------------------------------------------------ per view

	private const int Levels = 5;

	/// <summary>
	/// Most instances drawn in one frame (8 bytes each in video memory); bigger models use a coarser
	/// level. Coarse cells are solid when any voxel is, so 1-voxel gaps (window lattices) only show at
	/// full detail: the limit is high enough for models like himeji (~10 million surface voxels).
	/// Full detail is only requested when zoomed in, so the buffer exists only then.
	/// </summary>
	private const int MaxInstances = 24_000_000;

	private const double MaxPitch = 1.5207963267948965;

	private readonly ICoreClientAPI capi;

	private readonly int[] vao = new int[Levels];

	private readonly int[] vbo = new int[Levels];

	private readonly int[] instances = new int[Levels];

	/// <summary>The level's buffer also holds a material per face direction (coarse levels).</summary>
	private readonly bool[] perFace = new bool[Levels];

	private readonly bool[] requested = new bool[Levels];

	/// <summary>Levels that turned out too big for <see cref="MaxInstances"/>.</summary>
	private readonly bool[] tooBig = new bool[Levels];

	private ModelPreview.SurfaceModel model;

	private int modelGen;

	private int baseX, baseY, baseZ;

	private byte[][] paletteOverride;

	private bool[] hidden;

	private bool paletteDirty = true;

	private int paletteTex;

	private int fbo, colorTex, depthRb, fboW, fboH;

	private bool dirty = true;

	private bool disposed;

	private readonly JobToken surfaceToken = new JobToken();

	// Shared default preview camera: looks at the model's front (+Z, south), slightly from the side and above.
	// Used by every preview (imports, generators, material dialog) so they all start the same way.
	public const double DefaultYaw = Math.PI + Math.PI / 6.0;

	// Negative pitch puts the camera above the model (the viewer sits at y = -sin(pitch)).
	public const double DefaultPitch = -Math.PI / 9.0;

	// Flat pictures (pixel art) are shown straight from the front, without turn or tilt.
	public const double FrontYaw = Math.PI;

	public const double FrontPitch = 0.0;

	/// <summary>
	/// A model thin along one axis compared with the other two is a picture: it gets a head-on camera.
	/// Thin Z: from +Z, like pixel art. Thin X: from +X (a wall copied from the world reads the right way
	/// from there, as the list thumbnail shows it). Thin Y (lying flat): from above.
	/// </summary>
	public static bool FlatPictureView(int sizeX, int sizeY, int sizeZ, out double yaw, out double pitch)
	{
		yaw = DefaultYaw;
		pitch = DefaultPitch;
		if (sizeX <= 0 || sizeY <= 0 || sizeZ <= 0)
		{
			return false;
		}
		if (sizeZ * 8 <= Math.Min(sizeX, sizeY))
		{
			yaw = FrontYaw;
			pitch = FrontPitch;
			return true;
		}
		if (sizeX * 8 <= Math.Min(sizeY, sizeZ))
		{
			yaw = -Math.PI / 2.0;
			pitch = 0.0;
			return true;
		}
		if (sizeY * 8 <= Math.Min(sizeX, sizeZ))
		{
			yaw = FrontYaw;
			pitch = -MaxPitch;
			return true;
		}
		return false;
	}

	public double Yaw = DefaultYaw;

	public double Pitch = DefaultPitch;

	public double Zoom = 1.0;

	/// <summary>Pan as a fraction of the box size (x right, y down).</summary>
	public double PanX, PanY;

	private enum Drag { None, Rotate, Pan, Cut }

	private Drag drag;

	private double dragX, dragY, dragYaw, dragPitch, dragPanX, dragPanY;

	public GpuModelView(ICoreClientAPI capi)
	{
		this.capi = capi;
	}

	/// <summary>False when the graphics card path failed; callers then draw the software picture.</summary>
	public bool Supported => !programFailed;

	/// <summary>True once something can be drawn (the model is uploaded at some level).</summary>
	public bool HasModel
	{
		get
		{
			if (model == null || programFailed)
			{
				return false;
			}
			for (int i = 0; i < Levels; i++)
			{
				if (vao[i] != 0)
				{
					return true;
				}
			}
			return false;
		}
	}

	private CancellationTokenSource previewWork = new();

	/// <summary>Shows the storage's current model. The surface is looked up in the background; the old one stays until then.</summary>
	public void SetModel(VoxelsStorage storage)
	{
		int v = surfaceToken.Next();
		loadFailed = false;
		if (storage == null)
		{
			previewWork.Cancel();
			previewWork.Dispose();
			previewWork = new CancellationTokenSource();
			shownStorage = null;
			SetSurface(null);
			return;
		}
		BackgroundWork.RunModel(capi, () => ModelPreview.GetSurface(storage), delegate (ModelPreview.SurfaceModel m)
		{
			if (surfaceToken.IsCurrent(v) && !disposed)
			{
				loadFailed = m == null;
				shownStorage = storage;
				SetSurface(m);
				if (pendingFor != null && pendingFor == storage)
				{
					// The colours made for this model arrive together with it.
					SetPalette(pendingColours, pendingHide, pendingBlocks);
				}
			}
		}, delegate
		{
			if (surfaceToken.IsCurrent(v))
			{
				loadFailed = true;
			}
		}, superseded: previewWork.Token);
	}

	private bool loadFailed;

	/// <summary>
	/// True while the model passed to <see cref="Track"/> is still on its way to the graphics card.
	/// Callers then draw nothing instead of their software picture, so it never flashes up for a few frames.
	/// </summary>
	public bool Loading
	{
		get
		{
			if (!Supported || tracked == null || loadFailed || HasModel)
			{
				return false;
			}
			for (int i = 0; i < Levels; i++)
			{
				if (!tooBig[i])
				{
					return true;
				}
			}
			return false;
		}
	}

	private VoxelsStorage tracked;

	/// <summary>Calls <see cref="SetModel"/> when the storage differs from the last one passed here. Cheap to call every frame.</summary>
	public void Track(VoxelsStorage storage)
	{
		if (storage != tracked)
		{
			tracked = storage;
			SetModel(storage);
		}
	}

	/// <summary>Shows a surface that is already at hand (cancels a pending <see cref="SetModel"/>).</summary>
	public void ShowSurface(ModelPreview.SurfaceModel m)
	{
		surfaceToken.Next();
		shownStorage = null;
		SetSurface(m);
	}

	private void SetSurface(ModelPreview.SurfaceModel m)
	{
		if (m == model)
		{
			return;
		}
		FreeBuffers();
		if (m == null)
		{
			hasPicture = false;
		}
		model = m;
		ForgetCut();
		ForgetBehindGlass();
		ForgetGlassPoints();
		ForgetWhole();
		modelGen++;
		paletteDirty = true;
		dirty = true;
		if (m != null)
		{
			// A very big model has no finer levels than its own.
			for (int i = 0; i < Levels; i++)
			{
				tooBig[i] = requested[i] = 1 << i < m.CellSize;
			}
			baseX = FloorDiv(m.MinX, 16) * 16;
			baseY = FloorDiv(m.MinY, 16) * 16;
			baseZ = FloorDiv(m.MinZ, 16) * 16;
		}
	}

	/// <summary>The storage whose surface is on the card now (null when unknown or none).</summary>
	private VoxelsStorage shownStorage;

	private VoxelsStorage pendingFor;

	private byte[][] pendingColours;

	private bool[] pendingHide;

	private Block[] pendingBlocks;

	/// <summary>
	/// Colours meant for <paramref name="forStorage"/>'s model. Palette indices belong to one model, so while
	/// another model is still on screen they are kept back and applied the moment that model is shown,
	/// instead of repainting the old one with foreign colours. Null storage = apply now.
	/// </summary>
	public void SetPaletteFor(VoxelsStorage forStorage, byte[][] colours, bool[] hide = null, Block[] blocks = null)
	{
		if (forStorage == null || forStorage == shownStorage)
		{
			SetPalette(colours, hide, blocks);
			return;
		}
		pendingFor = forStorage;
		pendingColours = colours;
		pendingHide = hide;
		pendingBlocks = blocks;
	}

	/// <summary>
	/// Block colours per palette index (null = model colours), indices left out of the drawing, and the blocks
	/// themselves: with them the player can switch to their textures.
	/// </summary>
	public void SetPalette(byte[][] colours, bool[] hide = null, Block[] blocks = null)
	{
		pendingFor = null;
		pendingColours = null;
		pendingHide = null;
		pendingBlocks = null;
		SetBlocks(blocks);
		paletteOverride = colours;
		hidden = hide;
		paletteDirty = true;
		dirty = true;
	}

	public void ResetView()
	{
		Zoom = 1.0;
		PanX = PanY = 0.0;
		dirty = true;
	}

	// ------------------------------------------------------------------ input

	public bool OnMouseDown(MouseEvent args, ElementBounds box)
	{
		if (!Supported || box == null || !Inside(box, args.X, args.Y))
		{
			return false;
		}
		if (ExpandMouseDown(args) || TexturesMouseDown(args) || CutMouseDown(args))
		{
			args.Handled = true;
			return true;
		}
		dragX = args.X;
		dragY = args.Y;
		if (args.Button == EnumMouseButton.Left)
		{
			drag = Drag.Rotate;
			dragYaw = Yaw;
			dragPitch = Pitch;
		}
		else if (args.Button == EnumMouseButton.Right)
		{
			drag = Drag.Pan;
			dragPanX = PanX;
			dragPanY = PanY;
		}
		else if (args.Button == EnumMouseButton.Middle)
		{
			ResetView();
		}
		args.Handled = true;
		return true;
	}

	public bool OnMouseMove(MouseEvent args, ElementBounds box)
	{
		if (drag == Drag.None)
		{
			return false;
		}
		if (drag == Drag.Cut)
		{
			CutMouseMove(args.X);
			args.Handled = true;
			return true;
		}
		double dx = args.X - dragX, dy = args.Y - dragY;
		if (drag == Drag.Rotate)
		{
			Yaw = dragYaw - dx * (Math.PI / 300.0);
			Pitch = Math.Clamp(dragPitch - dy * (Math.PI / 300.0), -MaxPitch, MaxPitch);
		}
		else if (box != null && Zoom > 1.0001)
		{
			PanX = dragPanX + dx / Math.Max(1.0, box.OuterWidth);
			PanY = dragPanY + dy / Math.Max(1.0, box.OuterHeight);
			ClampPan();
		}
		dirty = true;
		args.Handled = true;
		return true;
	}

	public bool OnMouseUp(MouseEvent args)
	{
		if (drag == Drag.None)
		{
			return false;
		}
		drag = Drag.None;
		args.Handled = true;
		return true;
	}

	/// <summary>True while a drag started in the preview is going on.</summary>
	public bool Dragging => drag != Drag.None;

	/// <summary>Zooms towards the point under the cursor.</summary>
	public bool OnMouseWheel(MouseWheelEventArgs args, ElementBounds box)
	{
		if (!Supported || box == null || !HasModel)
		{
			return false;
		}
		double mx = capi.Input.MouseX, my = capi.Input.MouseY;
		if (!Inside(box, mx, my))
		{
			return false;
		}
		float delta = (args.deltaPrecise != 0f) ? args.deltaPrecise : args.delta;
		if (CutMouseWheel(mx, my, delta))
		{
			args.SetHandled();
			return true;
		}
		double z = Math.Clamp(Zoom * Math.Pow(1.2, delta), 1.0, 96.0);
		double ux = (mx - (box.absX + box.OuterWidth / 2.0)) / Math.Max(1.0, box.OuterWidth);
		double uy = (my - (box.absY + box.OuterHeight / 2.0)) / Math.Max(1.0, box.OuterHeight);
		PanX = ux - (ux - PanX) * z / Zoom;
		PanY = uy - (uy - PanY) * z / Zoom;
		Zoom = z;
		ClampPan();
		dirty = true;
		args.SetHandled();
		return true;
	}

	/// <summary>The model may move off screen at most up to its edge.</summary>
	private void ClampPan()
	{
		if (Zoom <= 1.0001)
		{
			PanX = PanY = 0.0;
			return;
		}
		double lim = Zoom * 0.5;
		PanX = Math.Clamp(PanX, -lim, lim);
		PanY = Math.Clamp(PanY, -lim, lim);
	}

	// ------------------------------------------------------------------ drawing

	/// <summary>
	/// Draws the model into the box (inset by 5 GUI units, like the software previews). Returns
	/// false when nothing was drawn: the caller then draws its software picture.
	/// </summary>
	public bool Render(ElementBounds box)
	{
		if (disposed || box == null || model == null || !EnsureProgram(capi))
		{
			return false;
		}
		double inset = GuiElement.scaled(5.0);
		double x = box.absX + inset, y = box.absY + inset;
		double w = box.OuterWidth - inset * 2.0, h = box.OuterHeight - inset * 2.0;
		if (w < 4.0 || h < 4.0)
		{
			return false;
		}
		int tw = Math.Min(4096, (int)Math.Ceiling(w * 2.0));
		int th = Math.Min(4096, (int)Math.Ceiling(h * 2.0));
		try
		{
			if (!DrawToTexture(tw, th))
			{
				return false;
			}
		}
		catch (Exception e)
		{
			capi.Logger.Warning("[AutoChisel] GPU preview failed, using the software preview: " + e.Message);
			programFailed = true;
			return false;
		}
		capi.Render.Render2DTexturePremultipliedAlpha(colorTex, (float)x, (float)y, (float)w, (float)h);
		RenderCutBar(x, y, w, h);
		RenderTexturesButton(x, y, w);
		RenderExpandButton(x, y, w);
		return true;
	}

	private bool DrawToTexture(int tw, int th)
	{
		ModelPreview.SurfaceModel m = model;
		double cosY = Math.Cos(Yaw), sinY = Math.Sin(Yaw), cosP = Math.Cos(Pitch), sinP = Math.Sin(Pitch);
		// Rows: screen x, screen down, depth (smaller is nearer), as in ModelPreview.Render3D.
		float[] rot = new float[9]
		{
			(float)(-cosY), 0f, (float)sinY,   // right-handed world: not mirrored
			(float)(sinY * sinP), (float)(-cosP), (float)(cosY * sinP),
			(float)(sinY * cosP), (float)sinP, (float)(cosY * cosP)
		};
		double cx = (m.MinX + m.MaxX + 1) * 0.5 - baseX, cy = (m.MinY + m.MaxY + 1) * 0.5 - baseY, cz = (m.MinZ + m.MaxZ + 1) * 0.5 - baseZ;
		double hx = (m.MaxX - m.MinX + 1) * 0.5, hy = (m.MaxY - m.MinY + 1) * 0.5, hz = (m.MaxZ - m.MinZ + 1) * 0.5;
		// Projected half extents of the bounding box: fit it with a 12 % margin.
		double ex = Math.Abs(rot[0]) * hx + Math.Abs(rot[1]) * hy + Math.Abs(rot[2]) * hz;
		double ey = Math.Abs(rot[3]) * hx + Math.Abs(rot[4]) * hy + Math.Abs(rot[5]) * hz;
		double ez = Math.Abs(rot[6]) * hx + Math.Abs(rot[7]) * hy + Math.Abs(rot[8]) * hz;
		double fit = Math.Min(tw / Math.Max(1.0, ex * 2.0), th / Math.Max(1.0, ey * 2.0)) * 0.88;
		double pxPerVoxel = fit * Zoom;

		// Level of detail: a cell should cover about one screen pixel (the texture is drawn at half size).
		int want = 0;
		while (want < Levels - 1 && pxPerVoxel * 0.5 * (1 << (want + 1)) <= 1.0)
		{
			want++;
		}
		if (want == 0 && m.Count > MaxInstances)
		{
			want = 1;
		}
		while (want < Levels - 1 && tooBig[want])
		{
			want++;
		}
		RequestLevel(want);
		int level = PickUploaded(want);
		if (level < 0)
		{
			// A new model is still being uploaded: keep showing the last picture instead of
			// letting the caller flash its software picture (different framing and shading).
			return hasPicture && colorTex != 0;
		}
		if (!UpdateCut(m, level) && hasPicture && colorTex != 0)
		{
			// A changed model in a slice: the old picture stays until its cut faces are ready.
			return true;
		}
		if (paletteDirty)
		{
			UploadPalette();
		}
		EnsureFbo(tw, th);
		bool withTextures = PrepareTextures();
		if (withTextures != drawnTextured)
		{
			drawnTextured = withTextures;
			dirty = true;
		}
		if (!dirty && drawnLevel == level)
		{
			return true;
		}
		dirty = false;
		drawnLevel = level;

		// Save the state the game expects back.
		GL.GetInteger(GetPName.FramebufferBinding, out int prevFbo);
		int[] prevViewport = new int[4];
		GL.GetInteger(GetPName.Viewport, prevViewport);
		GL.GetInteger(GetPName.CurrentProgram, out int prevProgram);
		GL.GetInteger(GetPName.VertexArrayBinding, out int prevVao);
		GL.GetInteger(GetPName.ActiveTexture, out int prevActiveTex);
		GL.ActiveTexture(TextureUnit.Texture0);
		GL.GetInteger(GetPName.TextureBinding2D, out int prevTex);
		bool depthTest = GL.IsEnabled(EnableCap.DepthTest);
		bool blend = GL.IsEnabled(EnableCap.Blend);
		bool cull = GL.IsEnabled(EnableCap.CullFace);
		bool scissor = GL.IsEnabled(EnableCap.ScissorTest);
		GL.GetBoolean(GetPName.DepthWritemask, out bool depthMask);
		GL.GetInteger(GetPName.DepthFunc, out int depthFunc);
		bool[] clip = new bool[6];
		for (int i = 0; i < 6; i++)
		{
			clip[i] = GL.IsEnabled(EnableCap.ClipDistance0 + i);
		}
		bool[] colorMask = new bool[4];
		GL.GetBoolean(GetPName.ColorWritemask, colorMask);
		UnitState units = withTextures ? new UnitState() : null;
		shader = withTextures ? textured : flat;
		try
		{
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
			GL.Viewport(0, 0, tw, th);
			GL.Disable(EnableCap.ScissorTest);
			GL.Disable(EnableCap.Blend);
			GL.Disable(EnableCap.CullFace);
			GL.Enable(EnableCap.DepthTest);
			GL.DepthMask(true);
			GL.DepthFunc(DepthFunction.Less);
			GL.ColorMask(true, true, true, true);
			GL.ClearColor(0f, 0f, 0f, 0f);
			GL.ClearDepth(1.0);
			GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

			bool withWhole = withTextures && PrepareWhole(m);
			float sx = (float)(2.0 * pxPerVoxel / tw), sy = (float)(2.0 * pxPerVoxel / th);
			double cell = 1 << level;
			double dmin = -ez - cell, dmax = ez + cell;
			foreach (Shader s in withWhole ? new[] { whole, shader } : new[] { shader })
			{
				GL.UseProgram(s.Program);
				GL.UniformMatrix3(s.Rot, 1, true, rot);
				GL.Uniform3(s.Center, (float)cx, (float)cy, (float)cz);
				GL.Uniform2(s.Scale, sx, sy);
				GL.Uniform2(s.Pan, (float)(2.0 * PanX), (float)(2.0 * PanY));
				GL.Uniform2(s.Depth, (float)dmin, (float)(1.0 / (dmax - dmin)));
			}
			for (int i = 0; i < 3; i++)
			{
				viewSign[i] = (-rot[6 + i] > 0f) ? 1 : -1;
			}
			GL.Uniform3(shader.Sign, viewSign[0], viewSign[1], viewSign[2]);
			GL.Uniform1(shader.Palette, 0);
			GL.BindTexture(TextureTarget.Texture2D, paletteTex);
			if (withTextures)
			{
				BindTextures();
				GL.Uniform1(shader.Whole, withWhole ? 1 : 0);
			}
			DrawFaces(m, level);
			bool withGlass = withTextures && HasGlass(m);
			if (withGlass || withWhole)
			{
				RequestBehindGlass(m);
				DrawBehindGlass(m);
			}
			if (withWhole)
			{
				DrawRest(m);
				DrawWhole(m, 0);
			}
			if (withGlass || (withWhole && wholeClear))
			{
				DrawTranslucent(m, level, tw, th, withWhole);
			}
			hasPicture = true;
		}
		finally
		{
			units?.Restore();
			GL.BindVertexArray(prevVao);
			GL.UseProgram(prevProgram);
			GL.BindTexture(TextureTarget.Texture2D, prevTex);
			GL.ActiveTexture((TextureUnit)prevActiveTex);
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, prevFbo);
			GL.Viewport(prevViewport[0], prevViewport[1], prevViewport[2], prevViewport[3]);
			SetCap(EnableCap.DepthTest, depthTest);
			SetCap(EnableCap.Blend, blend);
			SetCap(EnableCap.CullFace, cull);
			SetCap(EnableCap.ScissorTest, scissor);
			for (int i = 0; i < 6; i++)
			{
				SetCap(EnableCap.ClipDistance0 + i, clip[i]);
			}
			GL.DepthMask(depthMask);
			GL.DepthFunc((DepthFunction)depthFunc);
			GL.ColorMask(colorMask[0], colorMask[1], colorMask[2], colorMask[3]);
		}
		return true;
	}

	/// <summary>The model's faces of one level and those of the slice, with the program in use.</summary>
	private void DrawFaces(ModelPreview.SurfaceModel m, int level)
	{
		DrawFaces(m, level, vao[level], instances[level]);
	}

	/// <summary>The same with only some of the level's points.</summary>
	private void DrawFaces(ModelPreview.SurfaceModel m, int level, int points, int count)
	{
		GL.Uniform1(shader.Cell, (float)(1 << level));
		GL.Uniform1(shader.PerFace, perFace[level] ? 1 : 0);
		SetCutUniforms(m);
		if (count > 0)
		{
			GL.BindVertexArray(points);
			DrawCubes(count);
		}
		DrawCutFaces();
	}

	private int drawnLevel = -1;

	/// <summary>Which side of the voxels faces the viewer on each axis (1 = +, -1 = -).</summary>
	private readonly int[] viewSign = new int[3];

	/// <summary>The offscreen texture holds a finished picture (possibly of the previous model).</summary>
	private bool hasPicture;

	private static void SetCap(EnableCap cap, bool on)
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

	/// <summary>The wanted level when uploaded, else the nearest uploaded one (finer first).</summary>
	private int PickUploaded(int want)
	{
		if (vao[want] != 0)
		{
			return want;
		}
		for (int d = 1; d < Levels; d++)
		{
			if (want - d >= 0 && vao[want - d] != 0 && !tooBig[want - d])
			{
				return want - d;
			}
			if (want + d < Levels && vao[want + d] != 0)
			{
				return want + d;
			}
		}
		return -1;
	}

	private void RequestLevel(int level)
	{
		if (requested[level] || model == null)
		{
			return;
		}
		requested[level] = true;
		ModelPreview.SurfaceModel m = model;
		int gen = modelGen;
		int bx = baseX, by = baseY, bz = baseZ;
		BackgroundWork.RunModel(capi, () => Pack(ModelPreview.GetLod(m, level), bx, by, bz), delegate (Packed data)
		{
			using var release = data;
			if (disposed || gen != modelGen)
			{
				return;
			}
			if (data == null)
			{
				// Too big (or out of range): use the next coarser level instead.
				tooBig[level] = true;
				dirty = true;
				return;
			}
			Upload(level, data);
			dirty = true;
		}, delegate (Exception e)
		{
			if (e is OperationCanceledException || disposed || gen != modelGen) return;
			tooBig[level] = true;
			capi.Logger.Warning("[AutoChisel] GPU preview: level " + level + " failed: " + e.Message);
		}, superseded: previewWork.Token);
	}

	/// <summary>Packed points of one level; Stride is 4 or 8 ushorts (8 with face materials).</summary>
	internal sealed class Packed : IDisposable
	{
		private readonly ScratchBuffers memory = new(65536);
		private ScratchSlice<ushort> data;
		public Span<ushort> Data => data.Span;

		public Packed(int length, int stride)
		{
			Stride = stride;
			data = memory.Allocate<ushort>(length);
		}

		public void Dispose()
		{
			data = default;
			memory.Dispose();
		}

		public readonly int Stride;
	}

	/// <summary>
	/// Per point: x, y, z from the common origin, then material | faces &lt;&lt; 8. Coarse levels add
	/// four more: the six face materials two per ushort (+X|-X, +Y|-Y, +Z|-Z) and padding.
	/// </summary>
	internal static Packed Pack(ModelPreview.SurfaceModel d, int bx, int by, int bz)
	{
		if (d == null || d.Count == 0 || d.Count > MaxInstances)
		{
			return null;
		}
		if ((long)d.MaxX - bx + 16 >= 65536 || (long)d.MaxY - by + 16 >= 65536 || (long)d.MaxZ - bz + 16 >= 65536)
		{
			return null;
		}
		int n = d.Count;
		byte[] fm = d.FaceMat;
		int stride = (fm != null) ? 8 : 4;
		var packed = new Packed(n * stride, stride);
		try
		{
			FillPacked(d, bx, by, bz, packed);
			return packed;
		}
		catch
		{
			packed.Dispose();
			throw;
		}
	}

	/// <summary>
	/// Only the points of a level with one of the materials on any side, in the same order; null when there are none.
	/// For levels that went through <see cref="Pack"/>.
	/// </summary>
	internal static Packed PackOnly(ModelPreview.SurfaceModel d, bool[] materials, int bx, int by, int bz)
	{
		int n = 0;
		for (int i = 0; i < d.Count; i++)
		{
			if ((i & 16383) == 0) ModelMemoryWatch.Check();
			n += HasAny(d, i, materials) ? 1 : 0;
		}
		if (n == 0)
		{
			return null;
		}
		int stride = (d.FaceMat != null) ? 8 : 4;
		var packed = new Packed(n * stride, stride);
		try
		{
			FillPacked(d, bx, by, bz, packed, materials);
			return packed;
		}
		catch
		{
			packed.Dispose();
			throw;
		}
	}

	private static bool HasAny(ModelPreview.SurfaceModel d, int i, bool[] materials)
	{
		byte[] fm = d.FaceMat;
		if (fm == null)
		{
			return materials[d.Mat[i]];
		}
		int f = i * 6;
		return materials[fm[f]] || materials[fm[f + 1]] || materials[fm[f + 2]] || materials[fm[f + 3]] || materials[fm[f + 4]] || materials[fm[f + 5]];
	}

	private static void FillPacked(ModelPreview.SurfaceModel d, int bx, int by, int bz, Packed packed, bool[] only = null)
	{
		var data = packed.Data;
		int stride = packed.Stride, n = d.Count;
		var fm = d.FaceMat;
		for (int i = 0, o = -stride; i < n; i++)
		{
			if ((i & 16383) == 0) ModelMemoryWatch.Check();
			if (only != null && !HasAny(d, i, only))
			{
				continue;
			}
			o += stride;
			data[o] = (ushort)(d.GetX(i) - bx);
			data[o + 1] = (ushort)(d.GetY(i) - by);
			data[o + 2] = (ushort)(d.GetZ(i) - bz);
			data[o + 3] = (ushort)(d.Mat[i] | ((d.Faces[i] & 63) << 8));
			if (fm != null)
			{
				int f = i * 6;
				data[o + 4] = (ushort)(fm[f] | (fm[f + 1] << 8));
				data[o + 5] = (ushort)(fm[f + 2] | (fm[f + 3] << 8));
				data[o + 6] = (ushort)(fm[f + 4] | (fm[f + 5] << 8));
				data[o + 7] = 0;
			}
		}
	}

	private void Upload(int level, Packed packed)
	{
		if (programFailed || packed.Data.IsEmpty)
		{
			return;
		}
		(vao[level], vbo[level]) = UploadPacked(packed);
		instances[level] = packed.Data.Length / packed.Stride;
		perFace[level] = packed.Stride == 8;
	}

	private static unsafe (int vao, int vbo) UploadPacked(Packed packed)
	{
		var data = packed.Data;
		int strideBytes = packed.Stride * sizeof(ushort);
		int b = GL.GenBuffer();
		int a = GL.GenVertexArray();
		GL.GetInteger(GetPName.VertexArrayBinding, out int prevVao);
		GL.GetInteger(GetPName.ArrayBufferBinding, out int prevBuf);
		GL.BindVertexArray(a);
		GL.BindBuffer(BufferTarget.ArrayBuffer, b);
		fixed (ushort* ptr = data)
			GL.BufferData(BufferTarget.ArrayBuffer, data.Length * sizeof(ushort), (IntPtr)ptr, BufferUsageHint.StaticDraw);
		GL.EnableVertexAttribArray(0);
		GL.VertexAttribIPointer(0, 4, VertexAttribIntegerType.UnsignedShort, strideBytes, IntPtr.Zero);
		GL.VertexAttribDivisor(0, 1);
		if (packed.Stride == 8)
		{
			GL.EnableVertexAttribArray(1);
			GL.VertexAttribIPointer(1, 4, VertexAttribIntegerType.UnsignedShort, strideBytes, (IntPtr)8);
			GL.VertexAttribDivisor(1, 1);
		}
		BindCubeCorners();
		GL.BindVertexArray(prevVao);
		GL.BindBuffer(BufferTarget.ArrayBuffer, prevBuf);
		return (a, b);
	}

	private void UploadPalette()
	{
		paletteDirty = false;
		byte[] px = new byte[256 * 4];
		byte[][] palette = model?.Palette;
		for (int i = 0; i < 256; i++)
		{
			byte[] c = (paletteOverride != null && i < paletteOverride.Length) ? paletteOverride[i] : null;
			if (c == null && palette != null && i < palette.Length)
			{
				c = palette[i];
			}
			px[i * 4] = c != null ? c[0] : (byte)153;
			px[i * 4 + 1] = c != null ? c[1] : (byte)153;
			px[i * 4 + 2] = c != null ? c[2] : (byte)153;
			px[i * 4 + 3] = (hidden != null && i < hidden.Length && hidden[i]) ? (byte)0 : (byte)255;
		}
		GL.GetInteger(GetPName.TextureBinding2D, out int prev);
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
		GL.BindTexture(TextureTarget.Texture2D, prev);
	}

	private void EnsureFbo(int w, int h)
	{
		if (fbo != 0 && fboW == w && fboH == h)
		{
			return;
		}
		FreeFbo();
		GL.GetInteger(GetPName.TextureBinding2D, out int prevTex);
		GL.GetInteger(GetPName.FramebufferBinding, out int prevFbo);
		GL.GetInteger(GetPName.RenderbufferBinding, out int prevRb);
		colorTex = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, colorTex);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
		depthRb = GL.GenRenderbuffer();
		GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depthRb);
		GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, w, h);
		fbo = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, colorTex, 0);
		GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depthRb);
		GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
		FramebufferErrorCode status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, prevFbo);
		GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, prevRb);
		GL.BindTexture(TextureTarget.Texture2D, prevTex);
		if (status != FramebufferErrorCode.FramebufferComplete)
		{
			FreeFbo();
			throw new InvalidOperationException("framebuffer incomplete: " + status);
		}
		fboW = w;
		fboH = h;
		dirty = true;
	}

	private void FreeFbo()
	{
		FreeGlassFbo();
		if (fbo != 0)
		{
			GL.DeleteFramebuffer(fbo);
		}
		if (colorTex != 0)
		{
			GL.DeleteTexture(colorTex);
		}
		if (depthRb != 0)
		{
			GL.DeleteRenderbuffer(depthRb);
		}
		fbo = colorTex = depthRb = 0;
		fboW = fboH = 0;
	}

	/// <summary>
	/// Hands over the last drawn picture of the tracked model, for showing it on after the model is unloaded: the software
	/// picture has other shading, framing and no textures. Null when that model was not drawn yet. The caller disposes it.
	/// </summary>
	public LoadedTexture TakePicture()
	{
		if (disposed || !HasModel || !hasPicture || drawnLevel < 0 || colorTex == 0 || tracked == null || shownStorage != tracked)
		{
			return null;
		}
		var picture = new LoadedTexture(capi, colorTex, fboW, fboH);
		colorTex = 0;
		hasPicture = false;
		FreeFbo();
		dirty = true;
		return picture;
	}

	private void FreeBuffers()
	{
		for (int i = 0; i < Levels; i++)
		{
			if (vao[i] != 0)
			{
				GL.DeleteVertexArray(vao[i]);
			}
			if (vbo[i] != 0)
			{
				GL.DeleteBuffer(vbo[i]);
			}
			vao[i] = vbo[i] = instances[i] = 0;
			requested[i] = false;
			tooBig[i] = false;
		}
		drawnLevel = -1;
	}

	public void Dispose()
	{
		if (disposed)
		{
			return;
		}
		disposed = true;
		previewWork.Cancel();
		previewWork.Dispose();
		tracked = shownStorage = pendingFor = null;
		pendingColours = paletteOverride = null;
		pendingHide = hidden = null;
		pendingBlocks = blocks = null;
		surfaceToken.Next();
		try
		{
			FreeBuffers();
			FreeCut();
			FreeTextures();
			buttonTex?.Dispose();
			buttonTex = null;
			expandTex?.Dispose();
			expandTex = null;
			Expand = null;
			FreeFbo();
			if (paletteTex != 0)
			{
				GL.DeleteTexture(paletteTex);
				paletteTex = 0;
			}
		}
		catch
		{
		}
		model = null;
	}

	private static bool Inside(ElementBounds b, double x, double y)
	{
		return x >= b.absX && x < b.absX + b.OuterWidth && y >= b.absY && y < b.absY + b.OuterHeight;
	}

	private static int FloorDiv(int a, int b)
	{
		return (a >= 0) ? (a / b) : (-((-a + b - 1) / b));
	}
}
