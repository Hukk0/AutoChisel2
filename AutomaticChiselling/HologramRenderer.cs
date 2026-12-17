using System;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

public class HologramRenderer : IRenderer, IDisposable
{
	private ICoreClientAPI capi;

	private Matrixf modelMat = new Matrixf();

	private bool visible = false;

	private double originX;

	private double originY;

	private double originZ;

	private float modelHeightBlocks = 1f;

	private IShaderProgram hologramShader;

	private float elapsedSec = 0f;

	// After OIT, behind the game's own AfterOIT renderers (terrain 0.37, entities 0.7): the hologram
	// writes depth, so anything drawn later behind it would be hidden.
	public double RenderOrder => 0.9;

	public int RenderRange => 200;

	public HologramRenderer(ICoreClientAPI capi)
	{
		this.capi = capi;
		capi.Event.RegisterRenderer(this, EnumRenderStage.AfterOIT);
	}

	public void SetShader(IShaderProgram program)
	{
		hologramShader = program;
	}

	/// <summary>Draw every face, far planes first, instead of only the faces nearest to the camera.</summary>
	public bool SeeThrough { get; set; }

	public void SetVisible(bool v)
	{
		visible = v;
	}

	// ------------------------------------------------------------------ building (one build at a time)

	private readonly JobToken buildToken = new JobToken();

	private VoxelsStorage lastStorage;

	/// <summary>A build is running on a worker thread (perhaps one that is no longer wanted and is about to stop).</summary>
	private bool running;

	/// <summary>The latest SetModel call while an older build is still running.</summary>
	private VoxelsStorage waiting;

	/// <summary>True while a mesh for the latest SetModel call is still being built.</summary>
	public bool IsBuilding { get; private set; }

	/// <summary>
	/// Rebuilds the hologram for the storage's current placement. The mesh is built on a worker
	/// thread; the previous hologram stays visible until the new one is ready.
	/// A build still running for an older placement is stopped, and the new one starts after it: with a build per
	/// key press side by side, ten quick arrow presses on a big model took gigabytes of memory.
	/// </summary>
	public void SetModel(VoxelsStorage storage)
	{
		buildToken.Next();
		waiting = null;
		Progress = new WorkProgress();
		if (storage == null)
		{
			// Lets the old model go: the hologram kept it (and its face planes) until the next model was placed.
			ClearMesh();
			lastStorage = null;
			IsBuilding = false;
			return;
		}
		if (storage != lastStorage)
		{
			ClearMesh();
			lastStorage = storage;
		}
		IsBuilding = true;
		if (running)
		{
			waiting = storage;
		}
		else
		{
			StartBuild(storage);
		}
	}

	private void StartBuild(VoxelsStorage storage)
	{
		int v = buildToken.Next();
		WorkProgress progress = Progress;
		long maxFaces = MaxFaces();
		running = true;
		BackgroundWork.RunModel(capi, () => HologramMesh.Build(storage, progress, maxFaces, () => !buildToken.IsCurrent(v)), delegate (HologramMesh built)
		{
			if (Finished(v))
			{
				ClearMesh();
				if (built != null)
				{
					Upload(built);
				}
			}
		}, delegate
		{
			Finished(v);
		});
	}

	/// <summary>The running build ended: starts the one that waits for it. True when the ended one is still wanted.</summary>
	private bool Finished(int v)
	{
		running = false;
		if (buildToken.IsCurrent(v))
		{
			IsBuilding = false;
			return true;
		}
		VoxelsStorage next = waiting;
		waiting = null;
		if (next != null)
		{
			StartBuild(next);
		}
		return false;
	}

	/// <summary>Progress of the latest build: placing the model (when it changed), then the mesh.</summary>
	public WorkProgress Progress { get; private set; } = new WorkProgress();

	// ------------------------------------------------------------------ on the graphics card

	private static long maxFaces;

	private int vao;

	private int quadBuffer;

	/// <summary>Buffer texture over <see cref="quadBuffer"/>: the vertex shader reads the face of each vertex from it.</summary>
	private int quadTexture;

	private int vertexCount;

	private float cellBlocks = 1f / 16f;

	/// <summary>The most faces a buffer texture may hold (65 536 is all OpenGL promises; desktop cards take 100 million and more).</summary>
	private static long MaxFaces()
	{
		if (maxFaces == 0)
		{
			GL.GetInteger(GetPName.MaxTextureBufferSize, out int texels);
			maxFaces = Math.Max(65536, texels);
		}
		return maxFaces;
	}

	private void Upload(HologramMesh built)
	{
		originX = built.OriginX;
		originY = built.OriginY;
		originZ = built.OriginZ;
		modelHeightBlocks = built.HeightBlocks;
		cellBlocks = built.CellSize / 16f;
		planes = built.Planes;
		sortedFor = null;
		vertexCount = built.Quads.Length * 6;
		// Nothing is read from the vertex array, but OpenGL wants one bound to draw.
		vao = GL.GenVertexArray();
		quadBuffer = GL.GenBuffer();
		quadTexture = GL.GenTexture();
		GL.BindBuffer(BufferTarget.TextureBuffer, quadBuffer);
		GL.BufferData(BufferTarget.TextureBuffer, built.Quads.Length * sizeof(ulong), built.Quads, BufferUsageHint.StaticDraw);
		GL.ActiveTexture(TextureUnit.Texture0);
		GL.BindTexture(TextureTarget.TextureBuffer, quadTexture);
		GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.Rg32ui, quadBuffer);
		GL.BindTexture(TextureTarget.TextureBuffer, 0);
		GL.BindBuffer(BufferTarget.TextureBuffer, 0);
	}

	private void ClearMesh()
	{
		if (vao != 0)
		{
			GL.DeleteVertexArray(vao);
			GL.DeleteTexture(quadTexture);
			GL.DeleteBuffer(quadBuffer);
		}
		vao = quadTexture = quadBuffer = vertexCount = 0;
		planes = null;
		sortedFor = null;
		sortedStarts = null;
		sortedSizes = null;
		sortKeys = null;
		sortOrder = null;
	}

	public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
	{
		if (!visible || vao == 0 || hologramShader == null)
		{
			return;
		}
		elapsedSec += deltaTime;
		IRenderAPI render = capi.Render;
		Vec3d cameraPos = capi.World.Player.Entity.CameraPos;
		render.GlToggleBlend(blend: true);
		render.GLEnableDepthTest();
		render.GLDepthMask(on: false);
		render.GlDisableCullFace();
		float[] values = modelMat.Identity().Translate((float)(originX - cameraPos.X), (float)(originY - cameraPos.Y), (float)(originZ - cameraPos.Z)).Values;
		hologramShader.Use();
		hologramShader.UniformMatrix("projectionMatrix", render.CurrentProjectionMatrix);
		hologramShader.UniformMatrix("viewMatrix", render.CameraMatrixOriginf);
		hologramShader.UniformMatrix("modelMatrix", values);
		hologramShader.Uniform("uChunkWorldPos", new Vec3f((float)originX, (float)originY, (float)originZ));
		hologramShader.Uniform("uMinY", (float)originY);
		hologramShader.Uniform("uHeight", modelHeightBlocks);
		hologramShader.Uniform("uTime", elapsedSec);
		hologramShader.Uniform("uColorA", new Vec3f(0.3f, 0.85f, 1f));
		hologramShader.Uniform("uColorB", new Vec3f(0.75f, 0.3f, 1f));
		// 2 blocks/s, but fast enough for a full colour cycle within 6 s on tall models.
		hologramShader.Uniform("uSpeedBlocksPerSec", Math.Max(2f, modelHeightBlocks / 6f));
		hologramShader.Uniform("uAlphaScale", SeeThrough ? SeeThroughAlphaScale : NearestAlphaScale);
		hologramShader.Uniform("uCell", cellBlocks);
		// The only sampler of the shader: unit 0, where it is without being set.
		GL.ActiveTexture(TextureUnit.Texture0);
		GL.BindTexture(TextureTarget.TextureBuffer, quadTexture);
		GL.BindVertexArray(vao);
		if (SeeThrough && planes != null && planes.Count > 0)
		{
			DrawFarToNear(cameraPos);
		}
		else
		{
			DrawNearestFaces(render);
		}
		GL.BindVertexArray(0);
		GL.BindTexture(TextureTarget.TextureBuffer, 0);
		hologramShader.Stop();
		render.GLDepthMask(on: true);
		render.GlEnableCullFace();
	}

	// Face alpha is 120/255 times these. One nearest face at ~0.66 looks about as bright as the
	// usual 3-4 overlapping faces at ~0.28 each in see-through mode.
	private const float NearestAlphaScale = 1.4f;

	private const float SeeThroughAlphaScale = 0.6f;

	private HologramMesh.FacePlanes planes;

	// Draw order of the planes for the camera voxel it was sorted for.
	private HologramMesh.FacePlanes sortedFor;

	private long sortedCamera;

	private int[] sortedStarts;

	private int[] sortedSizes;

	private float[] sortKeys;

	private int[] sortOrder;

	/// <summary>
	/// Every face, one plane at a time from the farthest plane to the nearest, so nearer faces are
	/// blended over farther ones. Planes of different directions are ordered by their distance only,
	/// which is close enough for voxel faces.
	/// </summary>
	private void DrawFarToNear(Vec3d cameraPos)
	{
		HologramMesh.FacePlanes p = planes;
		double cx = (cameraPos.X - originX) * 16.0, cy = (cameraPos.Y - originY) * 16.0, cz = (cameraPos.Z - originZ) * 16.0;
		long camera = VoxelsStorage.Pack((int)Math.Floor(cx), (int)Math.Floor(cy), (int)Math.Floor(cz));
		if (sortedFor != p || sortedCamera != camera)
		{
			if (sortKeys == null || sortKeys.Length < p.Count)
			{
				sortKeys = new float[p.Count];
				sortOrder = new int[p.Count];
				sortedStarts = new int[p.Count];
				sortedSizes = new int[p.Count];
			}
			for (int i = 0; i < p.Count; i++)
			{
				double c = p.Axis[i] switch
				{
					0 => cx,
					1 => cy,
					_ => cz
				};
				sortKeys[i] = -(float)Math.Abs(p.Plane[i] - c);
				sortOrder[i] = i;
			}
			Array.Sort(sortKeys, sortOrder, 0, p.Count);
			for (int i = 0; i < p.Count; i++)
			{
				int g = sortOrder[i];
				sortedStarts[i] = p.FirstVertex[g];
				sortedSizes[i] = p.VertexCount[g];
			}
			sortedFor = p;
			sortedCamera = camera;
		}
		GL.MultiDrawArrays(PrimitiveType.Triangles, sortedStarts, sortedSizes, p.Count);
	}

	/// <summary>
	/// Translucent faces blended in mesh order let a far face cover a near one, so the mesh is drawn
	/// twice: depth only, then colour where the depth matches. Only the face nearest to the camera
	/// is coloured in each pixel.
	/// </summary>
	private void DrawNearestFaces(IRenderAPI render)
	{
		GL.ColorMask(false, false, false, false);
		render.GLDepthMask(on: true);
		GL.DrawArrays(PrimitiveType.Triangles, 0, vertexCount);
		GL.ColorMask(true, true, true, true);
		render.GLDepthMask(on: false);
		GL.DepthFunc(DepthFunction.Lequal);
		GL.DrawArrays(PrimitiveType.Triangles, 0, vertexCount);
		GL.DepthFunc(DepthFunction.Less);
	}

	public void Dispose()
	{
		buildToken.Next();
		waiting = null;
		IsBuilding = false;
		ClearMesh();
		capi.Event.UnregisterRenderer(this, EnumRenderStage.AfterOIT);
	}
}
