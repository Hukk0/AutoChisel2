using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>One position of the projection: a whole block, or a chisel shape (cuboids + materials).</summary>
public sealed class ProjectionItem
{
    public BlockPos Pos;

    /// <summary>The block the builder places here (drawn as is when there is no shape).</summary>
    public Block Block;

    /// <summary>Chisel shape like a chiselled block stores it; null = draw <see cref="Block"/>.</summary>
    public uint[] Cuboids;

    /// <summary>Block id of every material slot of <see cref="Cuboids"/>.</summary>
    public int[] BlockIds;

    public bool IsShape => Cuboids != null && BlockIds != null && Cuboids.Length > 0 && BlockIds.Length > 0;
}

/// <summary>
/// The builder's projection: real block models drawn see-through where blocks are still to be placed,
/// like WorldEdit / Schematica show a schematic — either as whole blocks or as the chisel shapes the model
/// will have (Schematica's "chisel form"). It shows the materials after replacement, so a material swap can be
/// checked before anything is built. Chunked (8³ blocks); changed chunks are meshed in the background.
/// </summary>
public class BlockProjectionRenderer : IRenderer, IDisposable
{
    private const int ChunkSize = 8;

    /// <summary>Chunks meshed at the same time at most.</summary>
    private const int MaxJobs = 4;

    private sealed class Chunk
    {
        public readonly Dictionary<BlockPos, ProjectionItem> Items = new Dictionary<BlockPos, ProjectionItem>();

        public MultiTextureMeshRef Mesh;

        public bool Dirty = true;

        public bool Building;

        /// <summary>Bumped on every change, so a mesh made from older contents is thrown away.</summary>
        public int Version;
    }

    private struct Part
    {
        public int X;

        public int Y;

        public int Z;

        public MeshData BlockMesh;

        public ProjectionItem Item;
    }

    private readonly ICoreClientAPI capi;

    private readonly Dictionary<Vec3i, Chunk> chunks = new Dictionary<Vec3i, Chunk>();

    private readonly Queue<Vec3i> dirty = new Queue<Vec3i>();

    private readonly Dictionary<int, MeshData> meshCache = new Dictionary<int, MeshData>();

    private bool visible;

    private bool disposed;

    private int jobs;

    public double RenderOrder => 0.5;

    public int RenderRange => 999;

    public int Count { get; private set; }

    public bool Visible
    {
        get => visible;
        set => visible = value;
    }

    public BlockProjectionRenderer(ICoreClientAPI capi)
    {
        this.capi = capi;
        capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "autochisel_blockprojection");
    }

    /// <summary>Replaces the whole projection with whole blocks.</summary>
    public void SetBlocks(IEnumerable<KeyValuePair<BlockPos, Block>> blocks)
    {
        List<ProjectionItem> items = new List<ProjectionItem>();
        if (blocks != null)
        {
            foreach (KeyValuePair<BlockPos, Block> kv in blocks)
            {
                items.Add(new ProjectionItem { Pos = kv.Key, Block = kv.Value });
            }
        }
        SetItems(items);
    }

    /// <summary>Replaces the whole projection.</summary>
    public void SetItems(IEnumerable<ProjectionItem> items)
    {
        Clear();
        if (items == null)
        {
            return;
        }
        foreach (ProjectionItem it in items)
        {
            if (it?.Pos == null || ((it.Block == null || it.Block.Id == 0) && !it.IsShape))
            {
                continue;
            }
            Vec3i key = KeyOf(it.Pos);
            if (!chunks.TryGetValue(key, out Chunk c))
            {
                c = new Chunk();
                chunks[key] = c;
                dirty.Enqueue(key);
            }
            it.Pos = it.Pos.Copy();
            if (!c.Items.ContainsKey(it.Pos))
            {
                Count++;
            }
            c.Items[it.Pos] = it;
        }
    }

    /// <summary>A block was placed (or should no longer be shown).</summary>
    public void Remove(BlockPos pos)
    {
        if (pos == null)
        {
            return;
        }
        Vec3i key = KeyOf(pos);
        if (chunks.TryGetValue(key, out Chunk c) && c.Items.Remove(pos))
        {
            Count--;
            c.Version++;
            if (!c.Dirty)
            {
                c.Dirty = true;
                dirty.Enqueue(key);
            }
        }
    }

    public void Clear()
    {
        foreach (Chunk c in chunks.Values)
        {
            c.Mesh?.Dispose();
            c.Mesh = null;
            c.Version++;
        }
        chunks.Clear();
        dirty.Clear();
        Count = 0;
    }

    private static Vec3i KeyOf(BlockPos p)
    {
        return new Vec3i(FloorDiv(p.X, ChunkSize), FloorDiv(p.Y, ChunkSize), FloorDiv(p.Z, ChunkSize));
    }

    private static int FloorDiv(int a, int b)
    {
        return (a >= 0) ? (a / b) : ((a - b + 1) / b);
    }

    /// <summary>Starts meshing dirty chunks in the background; results are uploaded on the main thread.</summary>
    private void RebuildSome()
    {
        int skipped = 0;
        while (jobs < MaxJobs && dirty.Count > 0 && skipped <= dirty.Count)
        {
            Vec3i key = dirty.Dequeue();
            if (!chunks.TryGetValue(key, out Chunk c))
            {
                continue;
            }
            if (c.Building)
            {
                // Still meshing the older contents: try again when that is done.
                dirty.Enqueue(key);
                skipped++;
                continue;
            }
            c.Dirty = false;
            if (c.Items.Count == 0)
            {
                c.Mesh?.Dispose();
                c.Mesh = null;
                chunks.Remove(key);
                continue;
            }
            // Block meshes come from the game's cache on this thread; chisel shapes are meshed in the background.
            int ox = key.X * ChunkSize;
            int oy = key.Y * ChunkSize;
            int oz = key.Z * ChunkSize;
            List<Part> parts = new List<Part>(c.Items.Count);
            foreach (ProjectionItem it in c.Items.Values)
            {
                Part p = new Part
                {
                    X = it.Pos.X - ox,
                    Y = it.Pos.Y - oy,
                    Z = it.Pos.Z - oz
                };
                if (it.IsShape)
                {
                    p.Item = it;
                    p.BlockMesh = (it.Block != null) ? BlockMesh(it.Block) : null;
                }
                else
                {
                    p.BlockMesh = BlockMesh(it.Block);
                    if (p.BlockMesh == null)
                    {
                        continue;
                    }
                }
                parts.Add(p);
            }
            int version = c.Version;
            c.Building = true;
            jobs++;
            BackgroundWork.Run(capi, () => MeshChunk(parts), delegate (MeshData mesh)
            {
                FinishJob(key, c, version, mesh);
            }, delegate
            {
                FinishJob(key, c, version, null);
            });
        }
    }

    private void FinishJob(Vec3i key, Chunk c, int version, MeshData mesh)
    {
        jobs--;
        c.Building = false;
        if (disposed || !chunks.TryGetValue(key, out Chunk now) || now != c || c.Version != version)
        {
            return;
        }
        c.Mesh?.Dispose();
        c.Mesh = null;
        if (mesh != null && mesh.VerticesCount > 0)
        {
            c.Mesh = capi.Render.UploadMultiTextureMesh(mesh);
        }
    }

    /// <summary>Background thread: one mesh for a chunk.</summary>
    private MeshData MeshChunk(List<Part> parts)
    {
        MeshData mesh = new MeshData(24 * parts.Count, 36 * parts.Count, withNormals: false, withUv: true, withRgba: true, withFlags: false);
        foreach (Part p in parts)
        {
            MeshData m = null;
            if (p.Item != null)
            {
                m = ShapeMesh(p.Item);
            }
            if (m == null && p.BlockMesh != null)
            {
                m = p.BlockMesh.Clone();
            }
            if (m == null || m.VerticesCount == 0)
            {
                continue;
            }
            if (m.Rgba != null)
            {
                for (int i = 0; i < m.VerticesCount; i++)
                {
                    // Slightly blue-tinted, half transparent: clearly a projection, material still readable.
                    m.Rgba[i * 4] = 200;
                    m.Rgba[i * 4 + 1] = 225;
                    m.Rgba[i * 4 + 2] = 255;
                    m.Rgba[i * 4 + 3] = 140;
                }
            }
            mesh.AddMeshData(m, p.X, p.Y, p.Z);
        }
        return mesh;
    }

    /// <summary>The chisel shape the way the game draws a chiselled block (null when it can't be made).</summary>
    private MeshData ShapeMesh(ProjectionItem it)
    {
        try
        {
            MeshData m = BlockEntityMicroBlock.CreateMesh(capi, new List<uint>(it.Cuboids), it.BlockIds, null, null, it.Cuboids);
            return (m != null && m.VerticesCount > 0) ? m : null;
        }
        catch
        {
            return null;
        }
    }

    private MeshData BlockMesh(Block block)
    {
        if (block == null || block.Id == 0)
        {
            return null;
        }
        if (meshCache.TryGetValue(block.Id, out MeshData m))
        {
            return m;
        }
        try
        {
            m = capi.TesselatorManager.GetDefaultBlockMesh(block);
        }
        catch
        {
            m = null;
        }
        meshCache[block.Id] = m;
        return m;
    }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (!visible || chunks.Count == 0)
        {
            return;
        }
        RebuildSome();
        IStandardShaderProgram prog = capi.Render.PreparedStandardShader(0, 0, 0);
        prog.Use();
        capi.Render.GlToggleBlend(blend: true);
        Vec3d cam = capi.World.Player.Entity.CameraPos;
        prog.ViewMatrix = capi.Render.CameraMatrixOriginf;
        prog.ProjectionMatrix = capi.Render.CurrentProjectionMatrix;
        prog.ExtraGlow = 25;
        foreach (KeyValuePair<Vec3i, Chunk> kv in chunks)
        {
            if (kv.Value.Mesh == null)
            {
                continue;
            }
            prog.ModelMatrix = new Matrixf().Identity().Translate((float)(kv.Key.X * ChunkSize - cam.X), (float)(kv.Key.Y * ChunkSize - cam.Y), (float)(kv.Key.Z * ChunkSize - cam.Z)).Values;
            capi.Render.RenderMultiTextureMesh(kv.Value.Mesh, "tex");
        }
        prog.Stop();
        capi.Render.GlToggleBlend(blend: false);
    }

    public void Dispose()
    {
        disposed = true;
        Clear();
        capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
    }
}
