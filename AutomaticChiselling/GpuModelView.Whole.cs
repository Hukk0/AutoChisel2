using System;
using System.Collections.Generic;
using System.Linq;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

/// <summary>
/// In the preview with textures: blocks the chisel can't take, drawn with the game's own mesh of the block where the
/// builder places them whole (<see cref="PreviewWholeBlocks"/>).
/// </summary>
public sealed partial class GpuModelView
{
	private static Shader whole;

	private static bool wholeFailed;

	private const string WholeVertex = @"
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec2 aUv;
layout(location = 2) in vec3 aColor;
layout(location = 3) in vec4 aNormal;
layout(location = 4) in ivec3 aBlock;
uniform mat3 uRot;
uniform vec3 uCenter;
uniform vec2 uScale;
uniform vec2 uPan;
uniform vec2 uDepth;
uniform vec3 uCutLo;
uniform vec3 uCutHi;
out vec3 vColor;
out vec2 vUv;
out float gl_ClipDistance[6];
void main()
{
    vec3 w = (vec3(aBlock) + aPos) * 16.0;
    vec3 dLo = w - uCutLo;
    vec3 dHi = uCutHi - w;
    for (int i = 0; i < 3; i++) { gl_ClipDistance[i * 2] = dLo[i]; gl_ClipDistance[i * 2 + 1] = dHi[i]; }
    vec3 v = uRot * (w - uCenter);
    float dz = clamp((v.z - uDepth.x) * uDepth.y, 0.0, 1.0);
    vColor = aColor * (1.0 - dz * 0.25);
    vUv = aUv;
    // w = 1: a side seen only from its front.
    bool away = aNormal.w > 0.5 && (uRot * aNormal.xyz).z >= 0.0;
    gl_Position = away ? vec4(0.0, 0.0, -2.0, 1.0) : vec4(v.x * uScale.x + uPan.x, v.y * uScale.y + uPan.y, dz * 2.0 - 1.0, 1.0);
}
";

	private const string WholeFragment = @"
in vec3 vColor;
in vec2 vUv;
uniform sampler2D uLayers;
uniform int uPass;
layout(location = 0) out vec4 fragColor;
layout(location = 1) out vec4 fragWeight;
void main()
{
    vec4 t = texture(uLayers, vUv);
    if (t.a < (uPass == 0 ? 0.25 : 0.005)) discard;
    vec3 c = min(t.rgb * vColor, vec3(1.0));
    float a = uPass == 0 ? 1.0 : t.a;
    fragWeight = vec4(a);
    fragColor = vec4(c * a, a);
}
";

	private static bool EnsureWhole(ICoreClientAPI capi)
	{
		if (whole == null && !wholeFailed)
		{
			whole = Link(capi, WholeVertex, WholeFragment);
			wholeFailed = whole == null;
		}
		return whole != null;
	}

	/// <summary>Triangles of one mesh with the same atlas, solid or see-through.</summary>
	private readonly record struct WholePart(int Atlas, bool Clear, int First, int Count);

	private sealed class WholeMesh
	{
		public int Vao, Vertices, Triangles, Places, Count;

		public WholePart[] Parts;
	}

	private readonly Dictionary<byte, WholeMesh> wholeMeshes = new Dictionary<byte, WholeMesh>();

	/// <summary>The textures the blocks were looked up for; they are drawn once <see cref="wholeReady"/>.</summary>
	private BlockTextureSet wholeFor;

	private bool wholeReady, wholeClear;

	/// <summary>Voxels of such materials that don't fill a block: drawn as before.</summary>
	private int restVao, restVbo, restCount;

	private void ForgetWhole()
	{
		foreach (WholeMesh w in wholeMeshes.Values)
		{
			GL.DeleteVertexArray(w.Vao);
			GL.DeleteBuffer(w.Vertices);
			GL.DeleteBuffer(w.Triangles);
			GL.DeleteBuffer(w.Places);
		}
		wholeMeshes.Clear();
		if (restVao != 0)
		{
			GL.DeleteVertexArray(restVao);
			GL.DeleteBuffer(restVbo);
		}
		restVao = restVbo = restCount = 0;
		wholeFor = null;
		wholeReady = wholeClear = false;
	}

	/// <summary>True when the model has such blocks and they can be drawn; looks them up in the background the first time.</summary>
	private bool PrepareWhole(ModelPreview.SurfaceModel m)
	{
		if (textures.Whole == null || !EnsureWhole(capi))
		{
			return false;
		}
		if (wholeFor == textures)
		{
			return wholeReady;
		}
		var voxels = m.Blocks;
		if (voxels == null)
		{
			return false;
		}
		ForgetWhole();
		BlockTextureSet set = wholeFor = textures;
		int bx = baseX, by = baseY, bz = baseZ, gen = modelGen;
		int[] sizes = set.Whole.Select(d => d?.IndicesCount ?? 0).ToArray();
		BackgroundWork.RunModel(capi, () => PreviewWholeBlocks.Find(voxels, sizes, bx, by, bz), delegate (PreviewWholeBlocks.Places found)
		{
			// Another model or other blocks came meanwhile.
			if (disposed || gen != modelGen || wholeFor != set || found == null || found.Blocks.Count == 0)
			{
				return;
			}
			GL.GetInteger(GetPName.VertexArrayBinding, out int prevVao);
			GL.GetInteger(GetPName.ArrayBufferBinding, out int prevBuf);
			try
			{
				foreach (KeyValuePair<byte, List<int>> kv in found.Blocks)
				{
					WholeMesh w = UploadWhole(blocks[kv.Key], set.Whole[kv.Key], kv.Value);
					wholeMeshes[kv.Key] = w;
					wholeClear |= w.Parts.Any(p => p.Clear);
				}
				if (found.Rest.Length > 0)
				{
					(restVao, restVbo) = UploadPoints(found.Rest);
					restCount = found.Rest.Length / 4;
				}
				wholeReady = !wholeClear || EnsureGlass(capi);
				dirty = true;
			}
			finally
			{
				GL.BindVertexArray(prevVao);
				GL.BindBuffer(BufferTarget.ArrayBuffer, prevBuf);
			}
		}, delegate (Exception e)
		{
			if (e is not OperationCanceledException)
			{
				capi.Logger.Warning("[AutoChisel] Preview without the shapes of whole blocks: " + e);
			}
		}, superseded: previewWork.Token);
		return false;
	}

	/// <summary>Single voxels: x, y, z, material | faces &lt;&lt; 8. Leaves its buffers bound.</summary>
	private static (int vao, int vbo) UploadPoints(ushort[] data)
	{
		int vao = GL.GenVertexArray(), vbo = GL.GenBuffer();
		GL.BindVertexArray(vao);
		GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
		GL.BufferData(BufferTarget.ArrayBuffer, data.Length * sizeof(ushort), data, BufferUsageHint.StaticDraw);
		GL.EnableVertexAttribArray(0);
		GL.VertexAttribIPointer(0, 4, VertexAttribIntegerType.UnsignedShort, 4 * sizeof(ushort), IntPtr.Zero);
		GL.VertexAttribDivisor(0, 1);
		BindCubeCorners();
		return (vao, vbo);
	}

	private WholeMesh UploadWhole(Block block, MeshData d, List<int> places)
	{
		const int Floats = 12;
		uint tint = BlockTextureSet.Tint(capi, block);
		float[] v = new float[d.VerticesCount * Floats];
		Dictionary<(int atlas, bool clear), List<int>> groups = new Dictionary<(int, bool), List<int>>();
		for (int i = 0; i + 2 < d.IndicesCount; i += 3)
		{
			int face = d.Indices[i] / d.VerticesPerFace;
			int pass = (face < d.RenderPassCount) ? d.RenderPassesAndExtraBits[face] : -1;
			EnumChunkRenderPass kind = (pass < 0) ? block.RenderPass : (EnumChunkRenderPass)(pass & 0x3FF);
			if (kind == EnumChunkRenderPass.Meta || face >= d.TextureIndicesCount)
			{
				continue;
			}
			bool clear = BlockTextureSet.SeeThrough(kind);
			bool tinted = d.ClimateColorMapIds != null && face < d.ColorMapIdsCount && (d.ClimateColorMapIds[face] > 0 || d.SeasonColorMapIds?[face] > 0);
			float[] n = Normal(d.xyz, d.Indices[i] * 3, d.Indices[i + 1] * 3, d.Indices[i + 2] * 3);
			// The light of the voxels' sides, for slanting ones in between.
			float light = n[0] * n[0] * (n[0] > 0f ? 0.92f : 0.80f) + n[1] * n[1] * (n[1] > 0f ? 1.12f : 0.58f) + n[2] * n[2] * (n[2] > 0f ? 0.86f : 0.72f);
			for (int k = 0; k < 3; k++)
			{
				int a = d.Indices[i + k], o = a * Floats;
				Array.Copy(d.xyz, a * 3, v, o, 3);
				Array.Copy(d.Uv, a * 2, v, o + 3, 2);
				for (int c = 0; c < 3; c++)
				{
					float own = (d.Rgba != null) ? (d.Rgba[a * 4 + c] / 255f) : 1f;
					v[o + 5 + c] = light * own * (tinted ? ((tint >> (c * 8) & 255) / 255f) : 1f);
					v[o + 8 + c] = n[c];
				}
				v[o + 11] = (clear || kind == EnumChunkRenderPass.OpaqueNoCull) ? 0f : 1f;
			}
			var key = (d.TextureIds[d.TextureIndices[face]], clear);
			if (!groups.TryGetValue(key, out List<int> to))
			{
				groups[key] = to = new List<int>();
			}
			to.AddRange(new[] { d.Indices[i], d.Indices[i + 1], d.Indices[i + 2] });
		}
		List<int> order = new List<int>();
		List<WholePart> parts = new List<WholePart>();
		foreach (var g in groups)
		{
			parts.Add(new WholePart(g.Key.atlas, g.Key.clear, order.Count, g.Value.Count));
			order.AddRange(g.Value);
		}
		WholeMesh w = new WholeMesh { Vao = GL.GenVertexArray(), Vertices = GL.GenBuffer(), Triangles = GL.GenBuffer(), Places = GL.GenBuffer(), Count = places.Count / 3, Parts = parts.ToArray() };
		GL.BindVertexArray(w.Vao);
		GL.BindBuffer(BufferTarget.ArrayBuffer, w.Vertices);
		GL.BufferData(BufferTarget.ArrayBuffer, v.Length * sizeof(float), v, BufferUsageHint.StaticDraw);
		int at = 0;
		foreach ((int slot, int size) in new[] { (0, 3), (1, 2), (2, 3), (3, 4) })
		{
			GL.EnableVertexAttribArray(slot);
			GL.VertexAttribPointer(slot, size, VertexAttribPointerType.Float, normalized: false, Floats * sizeof(float), at * sizeof(float));
			at += size;
		}
		GL.BindBuffer(BufferTarget.ElementArrayBuffer, w.Triangles);
		GL.BufferData(BufferTarget.ElementArrayBuffer, order.Count * sizeof(int), order.ToArray(), BufferUsageHint.StaticDraw);
		GL.BindBuffer(BufferTarget.ArrayBuffer, w.Places);
		GL.BufferData(BufferTarget.ArrayBuffer, places.Count * sizeof(int), places.ToArray(), BufferUsageHint.StaticDraw);
		GL.EnableVertexAttribArray(4);
		GL.VertexAttribIPointer(4, 3, VertexAttribIntegerType.Int, 3 * sizeof(int), IntPtr.Zero);
		GL.VertexAttribDivisor(4, 1);
		return w;
	}

	/// <summary>Outward direction of a triangle, length 1 (up for one without area).</summary>
	private static float[] Normal(float[] p, int a, int b, int c)
	{
		float ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2];
		float vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
		float x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
		float l = MathF.Sqrt(x * x + y * y + z * z);
		return (l < 1e-9f) ? new float[3] { 0f, 1f, 0f } : new float[3] { x / l, y / l, z / l };
	}

	/// <summary>The blocks: their solid parts (0) or the see-through ones (1). The textured program is in use again afterwards.</summary>
	private void DrawWhole(ModelPreview.SurfaceModel m, int pass)
	{
		Shader before = shader;
		shader = whole;
		GL.UseProgram(whole.Program);
		GL.Uniform1(whole.Pass, pass);
		GL.Uniform1(whole.Layers, 0);
		SetCutUniforms(m);
		foreach (KeyValuePair<byte, WholeMesh> kv in wholeMeshes)
		{
			if (hidden != null && kv.Key < hidden.Length && hidden[kv.Key])
			{
				continue;
			}
			GL.BindVertexArray(kv.Value.Vao);
			foreach (WholePart p in kv.Value.Parts)
			{
				if (p.Clear == (pass == 1))
				{
					GL.BindTexture(TextureTarget.Texture2D, p.Atlas);
					GL.DrawElementsInstanced(PrimitiveType.Triangles, p.Count, DrawElementsType.UnsignedInt, p.First * sizeof(int), kv.Value.Count);
				}
			}
		}
		shader = before;
		GL.UseProgram(shader.Program);
		GL.BindTexture(TextureTarget.Texture2D, paletteTex);
	}

	/// <summary>Voxels of such materials in blocks the model fills only partly.</summary>
	private void DrawRest(ModelPreview.SurfaceModel m)
	{
		if (restCount == 0)
		{
			return;
		}
		GL.Uniform1(shader.Whole, 0);
		DrawPoints(m, restVao, restCount);
		GL.Uniform1(shader.Whole, 1);
	}
}
