using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// Holds a voxel model and turns it into per-block chisel data for the current placement
/// (rotation, mirror, alignment, offsets).
///
/// Source voxels are kept in compact arrays. The placement pipeline is computed lazily: setters only
/// record parameters, and the block data is rebuilt once when something asks for it. Every pipeline
/// step is a per-voxel integer transform that depends only on the bounding box, so the whole
/// transform is planned from boxes and applied in a single (parallel) pass over the voxels.
///
/// Thread safety: all members may be called from any thread. Results returned by
/// <see cref="GetVoxelBlocksReadOnly"/> are immutable snapshots.
/// </summary>
public class VoxelsStorage
{
	private sealed class ModelResult
	{
		public int Version;

		public IReadOnlyDictionary<BlockPos, VoxelBlockData> Blocks;

		public Vec3i MinPos;

		public Vec3i MaxPos;

		public int OriginalBlockCount;

		/// <summary>Which palette indices each block uses; built on first request.</summary>
		public PaletteUsage Usage;

		/// <summary>Blocks holding voxels of switched-off materials (null = none). They are left as they are.</summary>
		public HashSet<BlockPos> ExcludedBlocks;

		/// <summary>The same for a very large model (its Blocks are a <see cref="RunBlockMap"/>).</summary>
		public RunBlockMap ExcludedMap;
	}

	/// <summary>
	/// Palette indices used per block for the current block data (computed once, in parallel).
	/// Safe to call from a worker thread; the first call on a big model takes a moment.
	/// </summary>
	public PaletteUsage GetPaletteUsage(Action<float> progress = null)
	{
		ModelResult result = GetResult();
		lock (result)
		{
			return result.Usage ??= PaletteUsage.Compute(result.Blocks, progress);
		}
	}

	private struct PlacementParams
	{
		public int RotX;

		public int RotY;

		public int RotZ;

		public int MirrorH;

		public bool MirrorV;

		public int NearFace;

		public int FrontCardinal;

		public bool Center;

		public int VoxOffX;

		public int VoxOffY;

		public int VoxOffZ;

		public int BlkOffX;

		public int BlkOffY;

		public int BlkOffZ;

		public ModelAllign Allign;

		public bool[] Excluded;
	}

	private struct Box
	{
		public int MinX;

		public int MinY;

		public int MinZ;

		public int MaxX;

		public int MaxY;

		public int MaxZ;
	}

	/// <summary>Per-voxel transform planned from bounding boxes.</summary>
	private sealed class Plan
	{
		/// <summary>Palette indices left out of the model (switched-off materials); null = none.</summary>
		public bool[] Excluded;

		public bool Rotate;

		public int C5;

		public int C6;

		public int C7;

		public int[] Axis = new int[3] { 0, 1, 2 };

		public int[] Sign = new int[3] { 1, 1, 1 };

		public bool MirrorX;

		public bool MirrorY;

		public bool MirrorZ;

		public int M4;

		public int M5;

		public int M6;

		public int TX;

		public int TY;

		public int TZ;

		public int KeyX;

		public int KeyY;

		public int KeyZ;
	}

	public const int MaxMaterialsPerBlock = 255;

	private const byte BASE_BLOCK_PALETTE_IDX = byte.MaxValue;

	private const int KeyBias = 1 << 20;

	private readonly object paramLock = new object();

	private readonly object computeLock = new object();

	private int paramVersion = 1;

	private volatile ModelResult result;

	private int modelVersion;

	/// <summary>Source voxels by 16-cell; voxel = cell voxel minus the shift (the shift normalizes the box to 0).</summary>
	private SourceVoxels src = new SourceVoxels();

	private int shiftX;

	private int shiftY;

	private int shiftZ;

	private int srcCount;

	private Box srcBox;

	private bool blockAligned;

	private Vec3i VoxelsOffset = new Vec3i(0, 0, 0);

	private Vec3i BlocksOffset = new Vec3i(0, 0, 0);

	private ModelAllign Allign = ModelAllign.Center;

	private bool CenterInBlockEnvelope = false;

	private int rotationY = 0;

	private int rotationX = 0;

	private int rotationZ = 0;

	private int mirrorHAxis = 0;

	private bool mirrorVert = false;

	private int placementNearFace = 0;

	private int frontCardinal = 3;

	private string voxFileName = "";

	private byte[] paletteCanon;

	private List<byte> usedPaletteIndices = new List<byte>();

	public byte[][] Palette { get; private set; } = new byte[256][];

	public List<byte> UsedPaletteIndices => usedPaletteIndices;

	public bool IsColored => usedPaletteIndices.Count > 1;

	public MaterialMapping MaterialMapping { get; set; }

	public int OriginalBlockCount => GetResult().OriginalBlockCount;

	public string GeneratorName { get; private set; }

	public Dictionary<string, object> GeneratorParams { get; private set; }

	/// <summary>Increments every time the block data is rebuilt; handy as a cache key.</summary>
	public int ModelVersion => Volatile.Read(ref modelVersion);

	/// <summary>Number of source voxels.</summary>
	public int SourceVoxelCount => srcCount;

	public VoxelsStorage(string filename)
		: this(filename, null)
	{
	}

	/// <summary>Loads a model; reading the file reports 0..0.8 and preparing the voxels the rest.</summary>
	public VoxelsStorage(string filename, WorkProgress progress)
	{
		Progress = progress;
		if (LoadFromFile(filename))
		{
			voxFileName = filename;
		}
		progress?.Report(1f);
	}

	/// <summary>Receives progress of loading and of the next block-data computation (optional).</summary>
	public WorkProgress Progress { get; set; }

	private VoxelsStorage()
	{
	}

	public static VoxelsStorage FromRawVoxels(List<RawVoxel> voxels, string name, string generatorName = null, Dictionary<string, object> generatorParams = null, byte[][] palette = null)
	{
		int num = voxels?.Count ?? 0;
		long[] array = new long[num];
		byte[] array2 = new byte[num];
		for (int i = 0; i < num; i++)
		{
			Vec3i position = voxels[i].Position;
			array[i] = Pack(position.X, position.Y, position.Z);
			array2[i] = voxels[i].ColorIndex;
		}
		// Script lists may repeat a position: build in list order so the first one wins.
		return FromPacked(array, array2, num, name, generatorName, generatorParams, palette, unique: false);
	}

	/// <summary>Fast path: positions packed with <see cref="Pack"/>, colours in a parallel array.
	/// <paramref name="unique"/>: no position repeats, so the voxels can be grouped on all cores.</summary>
	internal static VoxelsStorage FromPacked(long[] positions, byte[] colors, int count, string name, string generatorName = null, Dictionary<string, object> generatorParams = null, byte[][] palette = null, bool unique = true)
	{
		VoxelsStorage voxelsStorage = NewNamed(name, generatorName, generatorParams, palette);
		voxelsStorage.SetSource(BuildSource(new SourceVoxels.Batch[1]
		{
			new SourceVoxels.ArrayBatch(positions, colors, count)
		}, normalize: true, null, sequential: !unique), normalize: true);
		return voxelsStorage;
	}

	/// <summary>Voxels read piece by piece from where they are; no position repeats.</summary>
	internal static VoxelsStorage FromBatch(SourceVoxels.Batch batch, string name, string generatorName, Dictionary<string, object> generatorParams, byte[][] palette, bool aligned = false)
	{
		VoxelsStorage voxelsStorage = NewNamed(name, generatorName, generatorParams, palette);
		voxelsStorage.blockAligned = aligned;
		voxelsStorage.SetSource(BuildSource(new SourceVoxels.Batch[1] { batch }, normalize: !aligned, null), normalize: !aligned);
		return voxelsStorage;
	}

	/// <summary>From voxels that are grouped into cells already; the source belongs to the storage from here on.</summary>
	internal static VoxelsStorage FromSource(SourceVoxels source, string name, string generatorName = null, Dictionary<string, object> generatorParams = null, byte[][] palette = null, bool aligned = false)
	{
		VoxelsStorage voxelsStorage = NewNamed(name, generatorName, generatorParams, palette);
		voxelsStorage.blockAligned = aligned;
		voxelsStorage.SetSource(source, normalize: !aligned);
		return voxelsStorage;
	}

	private static VoxelsStorage NewNamed(string name, string generatorName, Dictionary<string, object> generatorParams, byte[][] palette)
	{
		VoxelsStorage voxelsStorage = new VoxelsStorage();
		voxelsStorage.SetGeneratorIdentity(name, generatorName, generatorParams);
		voxelsStorage.Palette = new byte[256][];
		for (int i = 0; i < 256; i++)
		{
			if (palette != null && i < palette.Length && palette[i] != null)
			{
				voxelsStorage.Palette[i] = palette[i];
			}
			else
			{
				voxelsStorage.Palette[i] = new byte[4] { 180, 180, 180, 255 };
			}
		}
		return voxelsStorage;
	}

	internal void SetGeneratorIdentity(string name, string generatorName, Dictionary<string, object> generatorParams)
	{
		voxFileName = name;
		GeneratorName = generatorName;
		GeneratorParams = generatorParams != null ? new Dictionary<string, object>(generatorParams) : null;
	}

	/// <summary>
	/// Builds the cells. When the model gets normalized, its corner is found first and the cells are cut from
	/// there, so a model made of whole blocks gets cells that match its blocks (and mostly full ones).
	/// </summary>
	private static SourceVoxels BuildSource(IReadOnlyList<SourceVoxels.Batch> batches, bool normalize, Action<float> progress, bool sequential = false)
	{
		if (!normalize)
		{
			return SourceVoxels.Build(batches, progress, sequential: sequential);
		}
		SourceVoxels.MinCorner(batches, out int x, out int y, out int z, (progress != null) ? (Action<float>)delegate (float f)
		{
			progress(f * 0.25f);
		} : null);
		return SourceVoxels.Build(batches, (progress != null) ? (Action<float>)delegate (float f)
		{
			progress(0.25f + f * 0.75f);
		} : null, x, y, z, sequential);
	}

	internal static long Pack(int x, int y, int z)
	{
		return ((long)(x + KeyBias) << 42) | ((long)(y + KeyBias) << 21) | (uint)(z + KeyBias);
	}

	internal static int UnpackX(long p)
	{
		return (int)((p >> 42) & 0x1FFFFF) - KeyBias;
	}

	internal static int UnpackY(long p)
	{
		return (int)((p >> 21) & 0x1FFFFF) - KeyBias;
	}

	internal static int UnpackZ(long p)
	{
		return (int)(p & 0x1FFFFF) - KeyBias;
	}

	/// <summary>One model of a .vox file, read from disk on demand (the file is never held in memory whole).</summary>
	private sealed class FileModelBatch : SourceVoxels.Batch
	{
		private readonly Microsoft.Win32.SafeHandles.SafeFileHandle file;

		private readonly VoxModel model;

		private readonly bool aligned;

		public FileModelBatch(Microsoft.Win32.SafeHandles.SafeFileHandle file, VoxModel model, bool aligned)
		{
			this.file = file;
			this.model = model;
			this.aligned = aligned;
		}

		public override int Count => model.VoxelCount;

		public override void Fill(int from, Span<long> pos, Span<byte> col)
		{
			int n = pos.Length;
			byte[] buf = System.Buffers.ArrayPool<byte>.Shared.Rent(n * 4);
			try
			{
				Span<byte> bytes = buf.AsSpan(0, n * 4);
				long offset = model.DataOffset + (long)from * 4;
				int got = 0;
				while (got < bytes.Length)
				{
					int r = RandomAccess.Read(file, bytes.Slice(got), offset + got);
					if (r <= 0)
					{
						throw new EndOfStreamException();
					}
					got += r;
				}
				ReadOnlySpan<VoxVoxel> voxels = MemoryMarshal.Cast<byte, VoxVoxel>(bytes);
				VoxModel m = model;
				if (aligned)
				{
					for (int i = 0; i < n; i++)
					{
						VoxVoxel v = voxels[i];
						pos[i] = Pack(v.X + m.WorldX, v.Z + m.WorldZ, -(v.Y + m.WorldY));
						col[i] = v.ColorIndex;
					}
					return;
				}
				int hx = m.SizeX / 2;
				int hy = m.SizeY / 2;
				int hz = m.SizeZ / 2;
				for (int i = 0; i < n; i++)
				{
					VoxVoxel v = voxels[i];
					pos[i] = Pack(v.X - hx + m.WorldX, v.Z - hz + m.WorldZ, -(v.Y - hy + m.WorldY));
					col[i] = v.ColorIndex;
				}
			}
			finally
			{
				System.Buffers.ArrayPool<byte>.Shared.Return(buf);
			}
		}
	}

	/// <summary>
	/// Loads a model file (.vox or compact) by its full path, wherever it is. Returns null when it can't be read.
	/// </summary>
	public static VoxelsStorage FromPath(string fullPath, WorkProgress progress = null)
	{
		VoxelsStorage storage = new VoxelsStorage();
		storage.Progress = progress;
		if (!storage.LoadFromPath(fullPath))
		{
			return null;
		}
		storage.voxFileName = Path.GetFileNameWithoutExtension(fullPath);
		progress?.Report(1f);
		return storage;
	}

	private bool LoadFromFile(string filename)
	{
		return LoadFromPath(ModelFiles.Find(filename));
	}

	/// <summary>The voxels as loaded (palette indices already merged by colour) and what was subtracted from them.</summary>
	internal SourceVoxels Source => src;

	internal bool IsBlockAligned => blockAligned;

	private bool LoadFromPath(string path)
	{
		if (path == null || !File.Exists(path))
		{
			return false;
		}
		if (CompactModelFile.IsCompact(path))
		{
			return LoadCompact(path);
		}
		VoxFile voxFile;
		WorkProgress progress = Progress;
		try
		{
			voxFile = VoxFile.ReadLayout(path);
		}
		catch (Exception) when (!ModelMemoryWatch.Stopped)
		{
			return false;
		}
		blockAligned = voxFile.IsBlockAligned;
		Palette = new byte[256][];
		if (voxFile.Palette != null)
		{
			for (int i = 0; i < 256; i++)
			{
				VoxColor voxColor = voxFile.Palette[i];
				Palette[i] = new byte[4] { voxColor.R, voxColor.G, voxColor.B, voxColor.A };
			}
		}
		else
		{
			for (int j = 0; j < 256; j++)
			{
				Palette[j] = new byte[4] { 255, 255, 255, 255 };
			}
		}
		// The voxels are streamed from the file twice (count, then fill) straight into the cells.
		SourceVoxels source;
		try
		{
			using Microsoft.Win32.SafeHandles.SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
			List<SourceVoxels.Batch> batches = new List<SourceVoxels.Batch>(voxFile.Models.Count);
			foreach (VoxModel model in voxFile.Models)
			{
				batches.Add(new FileModelBatch(handle, model, blockAligned));
			}
			source = BuildSource(batches, !blockAligned, (progress != null) ? (Action<float>)delegate (float f)
			{
				progress.Report(f * 0.95f);
			} : null);
		}
		catch (Exception) when (!ModelMemoryWatch.Stopped)
		{
			return false;
		}
		SetSource(source, !blockAligned);
		return true;
	}

	/// <summary>
	/// A compact file holds the cells themselves: they are decoded on all cores straight into the source,
	/// one pass over a file that is a small fraction of a .vox.
	/// </summary>
	private bool LoadCompact(string path)
	{
		WorkProgress progress = Progress;
		SourceVoxels source;
		CompactModelFile.Info info;
		try
		{
			source = CompactModelFile.Read(path, out info, (progress != null) ? (Action<float>)delegate (float f)
			{
				progress.Report(f * 0.95f);
			} : null);
		}
		catch (Exception) when (!ModelMemoryWatch.Stopped)
		{
			return false;
		}
		blockAligned = info.BlockAligned;
		Palette = info.Palette;
		SetSource(source, !blockAligned);
		return true;
	}

	/// <summary>
	/// The voxels of a .vox file exactly as the loader places them (before palette indices of one colour are
	/// merged), with its palette and block-grid flag. Used to convert a .vox into a compact file.
	/// </summary>
	internal static SourceVoxels ReadVoxSource(string path, out byte[][] palette, out bool aligned, Action<float> progress = null)
	{
		VoxFile voxFile = VoxFile.ReadLayout(path);
		aligned = voxFile.IsBlockAligned;
		palette = new byte[256][];
		for (int i = 0; i < 256; i++)
		{
			VoxColor c = voxFile.Palette[i];
			palette[i] = new byte[4] { c.R, c.G, c.B, c.A };
		}
		using Microsoft.Win32.SafeHandles.SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
		List<SourceVoxels.Batch> batches = new List<SourceVoxels.Batch>(voxFile.Models.Count);
		foreach (VoxModel model in voxFile.Models)
		{
			batches.Add(new FileModelBatch(handle, model, aligned));
		}
		return BuildSource(batches, !aligned, progress);
	}

	private void SetSource(SourceVoxels source, bool normalize)
	{
		src = source;
		srcCount = (int)Math.Min(int.MaxValue, source.Count);
		shiftX = (shiftY = (shiftZ = 0));
		srcBox = default(Box);
		if (srcCount > 0 && source.GetBounds(out int x0, out int y0, out int z0, out int x1, out int y1, out int z1))
		{
			if (normalize)
			{
				shiftX = x0;
				shiftY = y0;
				shiftZ = z0;
			}
			srcBox = new Box
			{
				MinX = x0 - shiftX,
				MinY = y0 - shiftY,
				MinZ = z0 - shiftZ,
				MaxX = x1 - shiftX,
				MaxY = y1 - shiftY,
				MaxZ = z1 - shiftZ
			};
		}
		BuildPaletteCanon();
		lock (paramLock)
		{
			paramVersion++;
		}
	}

	/// <summary>
	/// Palette entries that share an RGB colour collapse onto the lowest index. This only depends on the
	/// palette and the set of colours in the source, so it is resolved once and baked into the source.
	/// </summary>
	private void BuildPaletteCanon()
	{
		bool[] array = src.UsedColours();
		paletteCanon = new byte[256];
		for (int j = 0; j < 256; j++)
		{
			paletteCanon[j] = (byte)j;
		}
		Dictionary<int, byte> dictionary = new Dictionary<int, byte>();
		HashSet<byte> hashSet = new HashSet<byte>();
		bool flag = false;
		for (int k = 0; k < 256; k++)
		{
			if (!array[k] || k == 255)
			{
				continue;
			}
			byte b = (byte)k;
			if (Palette == null || b >= Palette.Length || Palette[b] == null)
			{
				hashSet.Add(b);
				continue;
			}
			byte[] array2 = Palette[b];
			int key = (array2[0] << 16) | (array2[1] << 8) | array2[2];
			if (!dictionary.TryGetValue(key, out var value))
			{
				dictionary[key] = b;
				hashSet.Add(b);
			}
			else
			{
				paletteCanon[b] = value;
				hashSet.Add(value);
				flag = true;
			}
		}
		if (flag)
		{
			src.Remap(paletteCanon);
		}
		// A model made only of the base index (no colours) still has one material the Colours window can set.
		if (hashSet.Count == 0 && array[255])
		{
			hashSet.Add(byte.MaxValue);
		}
		List<byte> list = new List<byte>(hashSet);
		list.Sort();
		usedPaletteIndices = list;
	}

	// ---------------------------------------------------------------- placement parameters

	private void Touch()
	{
		paramVersion++;
	}

	public void SetBlockVoxelsOffsetAndAllign(Vec3i offsetBlocks, Vec3i offsetVoxels, ModelAllign allign)
	{
		lock (paramLock)
		{
			BlocksOffset = ((offsetBlocks != null) ? new Vec3i(offsetBlocks.X, offsetBlocks.Y, offsetBlocks.Z) : new Vec3i(0, 0, 0));
			VoxelsOffset = ((offsetVoxels != null) ? new Vec3i(offsetVoxels.X, offsetVoxels.Y, offsetVoxels.Z) : new Vec3i(0, 0, 0));
			Allign = allign;
			Touch();
		}
	}

	public void SetCenterInBlockEnvelope(bool on)
	{
		lock (paramLock)
		{
			CenterInBlockEnvelope = on;
			Touch();
		}
	}

	public bool GetCenterInBlockEnvelope()
	{
		return CenterInBlockEnvelope;
	}

	private bool[] excludedIndices;

	/// <summary>
	/// Leaves the voxels of these palette indices out of the model (materials switched off in the builder
	/// tab): they are not shown, not placed and not chiselled. Null or empty = keep everything.
	/// </summary>
	public void SetExcludedIndices(ICollection<byte> indices)
	{
		bool[] next = null;
		if (indices != null && indices.Count > 0)
		{
			next = new bool[256];
			foreach (byte i in indices)
			{
				next[i] = true;
			}
		}
		lock (paramLock)
		{
			bool same = (next == null && excludedIndices == null) || (next != null && excludedIndices != null && next.AsSpan().SequenceEqual(excludedIndices));
			if (!same)
			{
				excludedIndices = next;
				Touch();
			}
		}
	}

	public List<byte> GetExcludedIndices()
	{
		List<byte> list = new List<byte>();
		bool[] ex = excludedIndices;
		if (ex != null)
		{
			for (int i = 0; i < 256; i++)
			{
				if (ex[i])
				{
					list.Add((byte)i);
				}
			}
		}
		return list;
	}

	// Rotation / mirror / facing setters only record the value (as before): the model is refreshed on
	// the next SetBlockVoxelsOffsetAndAllign / SetCenterInBlockEnvelope call.
	public void RotateY_CW()
	{
		lock (paramLock)
		{
			rotationY = (rotationY + 90) % 360;
		}
	}

	public void RotateY_CCW()
	{
		lock (paramLock)
		{
			rotationY = (rotationY + 270) % 360;
		}
	}

	public void RotateX_CW()
	{
		lock (paramLock)
		{
			rotationX = (rotationX + 90) % 360;
		}
	}

	public void RotateX_CCW()
	{
		lock (paramLock)
		{
			rotationX = (rotationX + 270) % 360;
		}
	}

	public void RotateZ_CW()
	{
		lock (paramLock)
		{
			rotationZ = (rotationZ + 90) % 360;
		}
	}

	public void RotateZ_CCW()
	{
		lock (paramLock)
		{
			rotationZ = (rotationZ + 270) % 360;
		}
	}

	public int GetRotationY()
	{
		return rotationY;
	}

	/// <summary>
	/// The whole turn about Y the model is placed with: the set rotation plus the turn that faces it away from the
	/// player (right click / near face), worked out as BuildPlan does. Axis blocks (planks, logs) turn with this.
	/// </summary>
	public int GetEffectiveRotationY()
	{
		PlacementParams p;
		lock (paramLock)
		{
			p = SnapshotParams();
		}
		int turn = 0;
		if (p.NearFace != 0 && IsAutoFaceEligible(srcBox))
		{
			turn = 90 * (((CardIndex(p.FrontCardinal) - CardIndex(p.NearFace)) % 4 + 4) % 4);
		}
		return (p.RotY + turn) % 360;
	}

	public int GetRotationX()
	{
		return rotationX;
	}

	public int GetRotationZ()
	{
		return rotationZ;
	}

	public void SetRotations(int x, int y, int z)
	{
		lock (paramLock)
		{
			rotationX = (x % 360 + 360) % 360;
			rotationY = (y % 360 + 360) % 360;
			rotationZ = (z % 360 + 360) % 360;
		}
	}

	public void ToggleMirrorH(int worldAxisCode)
	{
		lock (paramLock)
		{
			if (worldAxisCode == 1 || worldAxisCode == 3)
			{
				mirrorHAxis = ((mirrorHAxis != worldAxisCode) ? worldAxisCode : 0);
			}
		}
	}

	public void ToggleMirrorVert()
	{
		lock (paramLock)
		{
			mirrorVert = !mirrorVert;
		}
	}

	public void SetMirrorHAxis(int c)
	{
		lock (paramLock)
		{
			mirrorHAxis = ((c == 1 || c == 3) ? c : 0);
		}
	}

	public void SetMirrorVert(bool on)
	{
		lock (paramLock)
		{
			mirrorVert = on;
		}
	}

	public int GetMirrorHAxis()
	{
		return mirrorHAxis;
	}

	public bool GetMirrorVert()
	{
		return mirrorVert;
	}

	public void SetAutoFacing(int nearFaceCode)
	{
		lock (paramLock)
		{
			placementNearFace = nearFaceCode;
		}
	}

	public int GetPlacementNearFace()
	{
		return placementNearFace;
	}

	public void SetFrontCardinal(int c)
	{
		lock (paramLock)
		{
			frontCardinal = ((c >= 1 && c <= 4) ? c : 3);
		}
	}

	public int GetFrontCardinal()
	{
		return frontCardinal;
	}

	private static int CardIndex(int code)
	{
		return code switch
		{
			1 => 0,
			2 => 1,
			4 => 3,
			_ => 2,
		};
	}

	private bool IsAutoFaceEligible(Box b)
	{
		return IsThinHorizontal(b) || blockAligned;
	}

	private static bool IsThinHorizontal(Box b)
	{
		int num = Math.Min(b.MaxX - b.MinX + 1, b.MaxZ - b.MinZ + 1);
		int num2 = Math.Max(b.MaxX - b.MinX + 1, b.MaxZ - b.MinZ + 1);
		return num <= 4 && num2 >= num * 2;
	}

	private static int FloorDiv2(int a)
	{
		return (a >= 0) ? (a / 2) : ((a - 1) / 2);
	}

	// ---------------------------------------------------------------- computation

	/// <summary>Builds the block data now if it is out of date. Safe to call from a worker thread.</summary>
	public void EnsureModel()
	{
		GetResult();
	}

	/// <summary>True when the block data matches the current placement and getters will not block.</summary>
	public bool IsModelReady
	{
		get
		{
			ModelResult modelResult = result;
			return modelResult != null && modelResult.Version == Volatile.Read(ref paramVersion);
		}
	}

	private ModelResult GetResult()
	{
		ModelResult modelResult = result;
		if (modelResult != null && modelResult.Version == Volatile.Read(ref paramVersion))
		{
			return modelResult;
		}
		lock (computeLock)
		{
			while (true)
			{
				modelResult = result;
				int num;
				PlacementParams p;
				lock (paramLock)
				{
					num = paramVersion;
					p = SnapshotParams();
				}
				if (modelResult != null && modelResult.Version == num)
				{
					return modelResult;
				}
				ModelResult modelResult2 = Compute(p);
				modelResult2.Version = num;
				RemapMaterialMapping();
				result = modelResult2;
				Interlocked.Increment(ref modelVersion);
			}
		}
	}

	private PlacementParams SnapshotParams()
	{
		PlacementParams result = default(PlacementParams);
		result.RotX = rotationX;
		result.RotY = rotationY;
		result.RotZ = rotationZ;
		result.MirrorH = mirrorHAxis;
		result.MirrorV = mirrorVert;
		result.NearFace = placementNearFace;
		result.FrontCardinal = frontCardinal;
		result.Center = CenterInBlockEnvelope;
		result.VoxOffX = VoxelsOffset.X;
		result.VoxOffY = VoxelsOffset.Y;
		result.VoxOffZ = VoxelsOffset.Z;
		result.BlkOffX = BlocksOffset.X;
		result.BlkOffY = BlocksOffset.Y;
		result.BlkOffZ = BlocksOffset.Z;
		result.Allign = Allign;
		result.Excluded = excludedIndices;
		return result;
	}

	private void RemapMaterialMapping()
	{
		MaterialMapping materialMapping = MaterialMapping;
		if (materialMapping == null || materialMapping.Assignments == null || materialMapping.Assignments.Count <= 0 || usedPaletteIndices.Count <= 0)
		{
			return;
		}
		Dictionary<byte, string> assignments = materialMapping.Assignments;
		List<byte> list = new List<byte>(assignments.Keys);
		list.Sort();
		Dictionary<byte, string> dictionary = new Dictionary<byte, string>();
		foreach (byte item in list)
		{
			byte key = paletteCanon[item];
			if (!dictionary.ContainsKey(key))
			{
				dictionary[key] = assignments[item];
			}
		}
		materialMapping.Assignments = dictionary;
	}

	private ModelResult Compute(PlacementParams p)
	{
		ModelResult modelResult = new ModelResult();
		if (srcCount == 0)
		{
			modelResult.Blocks = new Dictionary<BlockPos, VoxelBlockData>();
			modelResult.MinPos = new Vec3i(0, 0, 0);
			modelResult.MaxPos = new Vec3i(0, 0, 0);
			return modelResult;
		}
		Plan plan = BuildPlan(p);
		VoxelBlockData[] full = new VoxelBlockData[256];
		if (src.CellCount >= RunBlocksFrom)
		{
			ComputeRuns(modelResult, plan, full);
			return modelResult;
		}
		Dictionary<long, VoxelBlockData> dictionary = BuildBlocks(plan, full, out HashSet<long> excludedKeys);
		if (excludedKeys.Count > 0)
		{
			modelResult.ExcludedBlocks = new HashSet<BlockPos>(excludedKeys.Count);
			foreach (long k in excludedKeys)
			{
				modelResult.ExcludedBlocks.Add(new BlockPos(UnpackX(k), UnpackY(k), UnpackZ(k), 0));
			}
		}
		Dictionary<BlockPos, VoxelBlockData> dictionary2 = new Dictionary<BlockPos, VoxelBlockData>(dictionary.Count);
		int num = int.MaxValue;
		int num2 = int.MaxValue;
		int num3 = int.MaxValue;
		int num4 = int.MinValue;
		int num5 = int.MinValue;
		int num6 = int.MinValue;
		foreach (KeyValuePair<long, VoxelBlockData> item in dictionary)
		{
			int num7 = UnpackX(item.Key);
			int num8 = UnpackY(item.Key);
			int num9 = UnpackZ(item.Key);
			dictionary2[new BlockPos(num7, num8, num9, 0)] = item.Value;
			if (num7 < num)
			{
				num = num7;
			}
			if (num8 < num2)
			{
				num2 = num8;
			}
			if (num9 < num3)
			{
				num3 = num9;
			}
			if (num7 > num4)
			{
				num4 = num7;
			}
			if (num8 > num5)
			{
				num5 = num8;
			}
			if (num9 > num6)
			{
				num6 = num9;
			}
		}
		if (dictionary2.Count == 0)
		{
			num = (num2 = (num3 = (num4 = (num5 = (num6 = 0)))));
		}
		modelResult.Blocks = dictionary2;
		modelResult.MinPos = new Vec3i(num, num2, num3);
		modelResult.MaxPos = new Vec3i(num4, num5, num6);
		modelResult.OriginalBlockCount = dictionary2.Count;
		Progress?.Report(0.8f);
		Progress?.Report(1f);
		return modelResult;
	}

	/// <summary>
	/// A model of at least this many cells gets its blocks as a <see cref="RunBlockMap"/>. A dictionary with an
	/// entry and a position object per block takes over 100 bytes for each, 60 GB for the largest ball.
	/// (Smaller models keep the dictionary, whose order the builder goes by.)
	/// </summary>
	internal static long RunBlocksFrom = 1 << 21;

	private void ComputeRuns(ModelResult modelResult, Plan plan, VoxelBlockData[] full)
	{
		RunBlockMap.Placement place = PlacementOf(plan);
		WorkProgress progress = Progress;
		bool off = AnyExcluded(plan);
		SourceVoxels kept = off ? src.Only(plan.Excluded, want: false) : src;
		RunBlockMap map = RunBlockMap.Build(kept, place, full, (progress != null) ? (Action<float>)delegate (float f)
		{
			progress.Report(f * 0.9f);
		} : null);
		if (off)
		{
			modelResult.ExcludedMap = RunBlockMap.Build(src.Only(plan.Excluded, want: true), place, full);
		}
		modelResult.Blocks = map;
		modelResult.MinPos = map.MinPos;
		modelResult.MaxPos = map.MaxPos;
		modelResult.OriginalBlockCount = map.Count;
		progress?.Report(1f);
	}

	/// <summary>The plan as a move of whole cells: every turn and mirror maps the voxel axes onto each other.</summary>
	private RunBlockMap.Placement PlacementOf(Plan plan)
	{
		RunBlockMap.Placement place = new RunBlockMap.Placement();
		int[] shift = new int[3] { shiftX, shiftY, shiftZ };
		int[] key = new int[3] { plan.KeyX, plan.KeyY, plan.KeyZ };
		int[] zero = new int[3];
		Move(plan, ref zero[0], ref zero[1], ref zero[2]);
		for (int j = 0; j < 3; j++)
		{
			int[] unit = new int[3];
			unit[j] = 1;
			Move(plan, ref unit[0], ref unit[1], ref unit[2]);
			int axis = (unit[0] != zero[0]) ? 0 : ((unit[1] != zero[1]) ? 1 : 2);
			int sign = unit[axis] - zero[axis];
			// world = sign * voxel + t; the grid is cut so that a cell covers exactly one block
			int t = zero[axis] - sign * shift[j];
			place.Axis[j] = axis;
			place.Sign[j] = sign;
			place.Offset[j] = key[axis];
			place.Origin[j] = (sign > 0) ? -t : (t - 15);
		}
		return place;
	}

	/// <summary>Where the plan puts a voxel (counted from the model's corner), in voxels: turn, mirror, shift.</summary>
	private static void Move(Plan plan, ref int x, ref int y, ref int z)
	{
		if (plan.Rotate)
		{
			Rotate(plan, x, y, z, out x, out y, out z);
		}
		if (plan.MirrorX)
		{
			x = plan.M4 - x;
		}
		else if (plan.MirrorZ)
		{
			z = plan.M6 - z;
		}
		if (plan.MirrorY)
		{
			y = plan.M5 - y;
		}
		x += plan.TX;
		y += plan.TY;
		z += plan.TZ;
	}

	private Plan BuildPlan(PlacementParams p)
	{
		Plan plan = new Plan();
		plan.Excluded = p.Excluded;
		Box b = srcBox;
		// Block-aligned models (schematics, copies) turn and mirror around their whole blocks, not around
		// their voxels: with partly filled edge blocks the voxel centre is off the grid and every voxel
		// would land a few voxels off its block.
		Box env = b;
		if (blockAligned)
		{
			env.MinX = (int)Math.Floor(b.MinX / 16.0) * 16;
			env.MinY = (int)Math.Floor(b.MinY / 16.0) * 16;
			env.MinZ = (int)Math.Floor(b.MinZ / 16.0) * 16;
			env.MaxX = (int)Math.Floor(b.MaxX / 16.0) * 16 + 15;
			env.MaxY = (int)Math.Floor(b.MaxY / 16.0) * 16 + 15;
			env.MaxZ = (int)Math.Floor(b.MaxZ / 16.0) * 16 + 15;
		}
		int num = 0;
		if (p.NearFace != 0 && IsAutoFaceEligible(b))
		{
			num = 90 * (((CardIndex(p.FrontCardinal) - CardIndex(p.NearFace)) % 4 + 4) % 4);
		}
		if (p.RotY != 0 || p.RotX != 0 || p.RotZ != 0 || num != 0)
		{
			plan.Rotate = true;
			plan.C5 = env.MinX + env.MaxX;
			plan.C6 = env.MinY + env.MaxY;
			plan.C7 = env.MinZ + env.MaxZ;
			int[] array = new int[3] { 0, 1, 2 };
			int[] array2 = new int[3] { 1, 1, 1 };
			int num2 = (p.RotY + num) % 360 / 90;
			int num3 = p.RotX / 90;
			int num4 = p.RotZ / 90;
			for (int i = 0; i < num2; i++)
			{
				int num5 = array[0];
				int num6 = array2[0];
				array[0] = array[2];
				array2[0] = array2[2];
				array[2] = num5;
				array2[2] = -num6;
			}
			for (int j = 0; j < num3; j++)
			{
				int num7 = array[1];
				int num8 = array2[1];
				array[1] = array[2];
				array2[1] = array2[2];
				array[2] = num7;
				array2[2] = -num8;
			}
			for (int k = 0; k < num4; k++)
			{
				int num9 = array[0];
				int num10 = array2[0];
				array[0] = array[1];
				array2[0] = array2[1];
				array[1] = num9;
				array2[1] = -num10;
			}
			plan.Axis = array;
			plan.Sign = array2;
			b = MapBox(b, (int x, int y, int z, out int ox, out int oy, out int oz) => Rotate(plan, x, y, z, out ox, out oy, out oz));
			env = MapBox(env, (int x, int y, int z, out int ox, out int oy, out int oz) => Rotate(plan, x, y, z, out ox, out oy, out oz));
		}
		if (p.MirrorH != 0 || p.MirrorV)
		{
			plan.MirrorX = p.MirrorH == 1;
			plan.MirrorZ = p.MirrorH == 3;
			plan.MirrorY = p.MirrorV;
			// Aligned: mirror inside the block envelope, so its blocks stay blocks.
			Box mb = blockAligned ? env : b;
			plan.M4 = mb.MinX + mb.MaxX;
			plan.M5 = mb.MinY + mb.MaxY;
			plan.M6 = mb.MinZ + mb.MaxZ;
			if (blockAligned)
			{
				b = MapBox(b, (int x, int y, int z, out int ox, out int oy, out int oz) =>
				{
					ox = plan.MirrorX ? plan.M4 - x : x;
					oy = plan.MirrorY ? plan.M5 - y : y;
					oz = plan.MirrorZ ? plan.M6 - z : z;
				});
			}
		}
		int num11 = b.MinX;
		int num12 = b.MinY;
		int num13 = b.MinZ;
		int num14 = b.MaxX;
		int num15 = b.MaxY;
		int num16 = b.MaxZ;
		int num17;
		int num18;
		int num19;
		if (blockAligned)
		{
			// The envelope corner, not the rounded voxel corner: after a turn the envelope is where the
			// original blocks are, so this keeps every voxel in its own block.
			num17 = env.MinY;
			if (p.Center)
			{
				num18 = num11;
				num19 = num13;
			}
			else
			{
				num18 = env.MinX;
				num19 = env.MinZ;
			}
		}
		else
		{
			num18 = num11;
			num17 = num12;
			num19 = num13;
		}
		int num20 = -num18;
		int num21 = -num17;
		int num22 = -num19;
		num14 -= num18;
		num11 -= num18;
		num15 -= num17;
		num12 -= num17;
		num16 -= num19;
		num13 -= num19;
		int num23 = (int)Math.Ceiling((float)(num14 + 1) / 16f);
		int num24 = (int)Math.Ceiling((float)(num16 + 1) / 16f);
		if (p.Center)
		{
			int num25 = num23 * 16;
			int num26 = num24 * 16;
			int num27 = num14 - num11 + 1;
			int num28 = num16 - num13 + 1;
			int num29 = (num25 - num27) / 2;
			int num30 = (num26 - num28) / 2;
			int num31 = num29 - num11;
			int num32 = num30 - num13;
			num20 += num31;
			num22 += num32;
			num11 += num31;
			num14 += num31;
			num13 += num32;
			num16 += num32;
		}
		Box b2 = new Box
		{
			MinX = num11,
			MinY = num12,
			MinZ = num13,
			MaxX = num14,
			MaxY = num15,
			MaxZ = num16
		};
		// Only free thin models are pushed against the near side; aligned ones keep their block grid.
		bool nearFaceApplied = p.NearFace != 0 && !p.Center && !blockAligned && IsAutoFaceEligible(b2);
		if (nearFaceApplied)
		{
			if (p.NearFace == 3)
			{
				int num33 = num24 * 16 - (num16 - num13 + 1) - num13;
				num22 += num33;
			}
			else if (p.NearFace == 2)
			{
				int num34 = num23 * 16 - (num14 - num11 + 1) - num11;
				num20 += num34;
			}
			else if (p.NearFace == 1)
			{
				num22 += -num13;
			}
			else if (p.NearFace == 4)
			{
				num20 += -num11;
			}
		}
		int num35;
		int num36;
		switch (p.Allign)
		{
		case ModelAllign.Southeast:
			num35 = 0;
			num36 = 0;
			break;
		case ModelAllign.Northeast:
			num35 = num23;
			num36 = 0;
			break;
		case ModelAllign.Southwest:
			num35 = 0;
			num36 = num24;
			break;
		case ModelAllign.Northwest:
			num35 = num23;
			num36 = num24;
			break;
		default:
			if (!blockAligned && !p.Center && !nearFaceApplied)
			{
				// Free-size model: put its voxel centre on the clicked block's centre. Rounding the model up
				// to whole blocks and taking half of that shifted it by up to a block to the west/north.
				int rx = 8 - (num14 - num11 + 1) / 2;
				int rz = 8 - (num16 - num13 + 1) / 2;
				int bx = (int)Math.Floor(rx / 16.0);
				int bz = (int)Math.Floor(rz / 16.0);
				num20 += rx - bx * 16 - num11;
				num22 += rz - bz * 16 - num13;
				num35 = -bx;
				num36 = -bz;
			}
			else
			{
				num35 = num23 / 2;
				num36 = num24 / 2;
			}
			break;
		}
		plan.TX = num20 + p.VoxOffX;
		plan.TY = num21 + p.VoxOffY;
		plan.TZ = num22 + p.VoxOffZ;
		plan.KeyX = p.BlkOffX - num35;
		plan.KeyY = p.BlkOffY;
		plan.KeyZ = p.BlkOffZ - num36;
		return plan;
	}

	private delegate void PointMap(int x, int y, int z, out int ox, out int oy, out int oz);

	private static Box MapBox(Box b, PointMap map)
	{
		Box result = new Box
		{
			MinX = int.MaxValue,
			MinY = int.MaxValue,
			MinZ = int.MaxValue,
			MaxX = int.MinValue,
			MaxY = int.MinValue,
			MaxZ = int.MinValue
		};
		for (int i = 0; i < 8; i++)
		{
			int x = (((i & 1) == 0) ? b.MinX : b.MaxX);
			int y = (((i & 2) == 0) ? b.MinY : b.MaxY);
			int z = (((i & 4) == 0) ? b.MinZ : b.MaxZ);
			map(x, y, z, out var ox, out var oy, out var oz);
			result.MinX = Math.Min(result.MinX, ox);
			result.MinY = Math.Min(result.MinY, oy);
			result.MinZ = Math.Min(result.MinZ, oz);
			result.MaxX = Math.Max(result.MaxX, ox);
			result.MaxY = Math.Max(result.MaxY, oy);
			result.MaxZ = Math.Max(result.MaxZ, oz);
		}
		return result;
	}

	private static void Rotate(Plan plan, int x, int y, int z, out int ox, out int oy, out int oz)
	{
		int num = 2 * x - plan.C5;
		int num2 = 2 * y - plan.C6;
		int num3 = 2 * z - plan.C7;
		int num4 = plan.Axis[0];
		int num5 = plan.Axis[1];
		int num6 = plan.Axis[2];
		int num7 = plan.Sign[0] * ((num4 == 0) ? num : ((num4 == 1) ? num2 : num3));
		int num8 = plan.Sign[1] * ((num5 == 0) ? num : ((num5 == 1) ? num2 : num3));
		int num9 = plan.Sign[2] * ((num6 == 0) ? num : ((num6 == 1) ? num2 : num3));
		ox = FloorDiv2(num7 + plan.C5);
		oy = FloorDiv2(num8 + plan.C6);
		oz = FloorDiv2(num9 + plan.C7);
	}

	/// <summary>
	/// Full blocks of one colour are shared: one read-only instance per colour.
	/// Most blocks of a big solid model are like that, and each copy is 8 KB.
	/// </summary>
	internal static VoxelBlockData SharedFull(VoxelBlockData[] full, byte colour)
	{
		VoxelBlockData d = Volatile.Read(ref full[colour]);
		if (d != null)
		{
			return d;
		}
		d = new VoxelBlockData();
		d.Fill(colour);
		return Interlocked.CompareExchange(ref full[colour], d, null) ?? d;
	}

	/// <summary>The shared instance for <paramref name="d"/> when it is full and of one colour, else null.</summary>
	private static VoxelBlockData ShareIfFull(VoxelBlockData[] full, VoxelBlockData d)
	{
		// Voxels are only ever added while the blocks are built, so a block that holds more than one
		// colour number really has voxels of more than one colour.
		if (d.VoxelCount < 4096 || !d.IsOneColour(out byte c) || full[c] == d)
		{
			return null;
		}
		return SharedFull(full, c);
	}

	private Dictionary<long, VoxelBlockData> BuildBlocks(Plan plan, VoxelBlockData[] full, out HashSet<long> excludedKeys)
	{
		SourceVoxels.Cell[] cells = src.Cells;
		// The full count: models can have more than int.MaxValue voxels.
		long num = src.Count;
		int num2 = (int)Math.Max(1L, Math.Min(Environment.ProcessorCount, num / 262144));
		// The work of a cell, so the slabs take about the same time: a full one-colour cell goes in as a
		// cube whatever its 4096 voxels, the others row by row (or voxel by voxel without the fast paths).
		bool rows = CubeFastPath;
		long work = 0;
		foreach (SourceVoxels.Cell cell in cells)
		{
			work += (long)CellWork(cell, rows) * cell.Run;
		}
		if (num2 == 1 || cells.Length < 2)
		{
			Dictionary<long, VoxelBlockData> all = BuildBlocksRange(plan, full, 0, cells.Length, out excludedKeys, out Dictionary<long, PendingBlock> boxes);
			WriteOutPending(all, boxes);
			return all;
		}
		// Cells are in X order, so each range is a slab and only the slab borders overlap.
		int[] bounds = new int[num2 + 1];
		long acc = 0;
		int t2 = 1;
		for (int c = 0; c < cells.Length && t2 < num2; c++)
		{
			acc += (long)CellWork(cells[c], rows) * cells[c].Run;
			if (acc * num2 >= work * t2)
			{
				bounds[t2++] = c + 1;
			}
		}
		for (; t2 <= num2; t2++)
		{
			bounds[t2] = cells.Length;
		}
		Dictionary<long, VoxelBlockData>[] parts = new Dictionary<long, VoxelBlockData>[num2];
		Dictionary<long, PendingBlock>[] boxParts = new Dictionary<long, PendingBlock>[num2];
		HashSet<long>[] exParts = new HashSet<long>[num2];
		WorkProgress progress = Progress;
		int partsDone = 0;
		Parallel.For(0, num2, delegate (int t)
		{
			parts[t] = BuildBlocksRange(plan, full, bounds[t], bounds[t + 1], out exParts[t], out boxParts[t]);
			progress?.Report(0.6f * Interlocked.Increment(ref partsDone) / num2);
		});
		int blockCount = 0;
		foreach (Dictionary<long, VoxelBlockData> part in parts)
		{
			blockCount += part.Count;
		}
		parts[0].EnsureCapacity(blockCount);
		excludedKeys = exParts[0];
		for (int i = 1; i < num2; i++)
		{
			excludedKeys.UnionWith(exParts[i]);
		}
		Dictionary<long, VoxelBlockData> dictionary = parts[0];
		Dictionary<long, PendingBlock> pending = boxParts[0];
		for (int i = 1; i < num2; i++)
		{
			MergePart(dictionary, pending, parts[i], boxParts[i], full);
			parts[i] = null;
			boxParts[i] = null;
		}
		WriteOutPending(dictionary, pending);
		return dictionary;
	}

	private static bool AnyExcluded(Plan plan)
	{
		return plan.Excluded != null && Array.IndexOf(plan.Excluded, true) >= 0;
	}

	private static long CellWork(SourceVoxels.Cell cell, bool rows)
	{
		if (!rows)
		{
			return 64 + cell.Count;
		}
		return SourceVoxels.IsUniformFull(cell) ? 48 : 512 + cell.Count / 2;
	}

	/// <summary>
	/// Adds the blocks of the next slab. A block on the border between two slabs is in both; the cells never
	/// repeat a voxel, so merging only adds voxels. Blocks that both slabs still hold as boxes of one colour
	/// (the solid inside of the model, cut by the border) stay boxes: when the two halves make a full block
	/// it becomes the shared block of its colour and its voxels are never written — before, both halves
	/// were written out (8 KB each) only to be thrown away, a whole cross-section of the model per border.
	/// </summary>
	private static void MergePart(Dictionary<long, VoxelBlockData> into, Dictionary<long, PendingBlock> intoPending, Dictionary<long, VoxelBlockData> from, Dictionary<long, PendingBlock> fromPending, VoxelBlockData[] full)
	{
		foreach (KeyValuePair<long, VoxelBlockData> item in from)
		{
			long key = item.Key;
			VoxelBlockData add = item.Value;
			PendingBlock addBoxes = (add == null) ? fromPending[key] : null;
			// Nothing else touches "into" until the next block, so the slot stays where it is.
			ref VoxelBlockData slot = ref CollectionsMarshal.GetValueRefOrAddDefault(into, key, out bool known);
			if (!known)
			{
				slot = add;
				if (addBoxes != null)
				{
					intoPending[key] = addBoxes;
				}
				continue;
			}
			VoxelBlockData value = slot;
			if (value == null)
			{
				PendingBlock have = intoPending[key];
				if (addBoxes != null && have.Colour == addBoxes.Colour && have.N + addBoxes.N <= have.Boxes.Length)
				{
					Array.Copy(addBoxes.Boxes, 0, have.Boxes, have.N, addBoxes.N);
					have.N += addBoxes.N;
					have.Count += addBoxes.Count;
					if (have.Count == 4096)
					{
						intoPending.Remove(key);
						slot = SharedFull(full, have.Colour);
					}
					continue;
				}
				intoPending.Remove(key);
				if (add != null)
				{
					// The other slab has this block's voxels written out: the boxes go into that block.
					value = add;
					add = null;
					if (value.VoxelCount < 4096)
					{
						FillBoxes(value, have);
					}
				}
				else
				{
					value = new VoxelBlockData();
					FillBoxes(value, have);
				}
				slot = value;
			}
			if (value.VoxelCount < 4096)
			{
				if (addBoxes != null)
				{
					FillBoxes(value, addBoxes);
				}
				else if (add != null)
				{
					value.AddFrom(add);
				}
			}
			// Also a block that came full from the other slab, or was just filled up by the boxes above.
			VoxelBlockData shared = ShareIfFull(full, value);
			if (shared != null)
			{
				slot = shared;
			}
		}
	}

	/// <summary>Blocks still kept as boxes are not full (the model's surface): they get their voxels now.</summary>
	private static void WriteOutPending(Dictionary<long, VoxelBlockData> blocks, Dictionary<long, PendingBlock> pending)
	{
		foreach (KeyValuePair<long, PendingBlock> item in pending)
		{
			VoxelBlockData d = new VoxelBlockData();
			FillBoxes(d, item.Value);
			blocks[item.Key] = d;
		}
		pending.Clear();
	}

	/// <summary>
	/// A block that so far only got pieces of full one-colour cells: the pieces (boxes inside the block)
	/// instead of 8 KB of voxels. Most such blocks end up full and become the shared block of their
	/// colour without their voxels ever being written.
	/// </summary>
	private sealed class PendingBlock
	{
		public byte Colour;

		public int Count;

		public int N;

		/// <summary>x0 | x1 &lt;&lt; 4 | y0 &lt;&lt; 8 | y1 &lt;&lt; 12 | z0 &lt;&lt; 16 | z1 &lt;&lt; 20, inclusive.</summary>
		public readonly int[] Boxes = new int[8];
	}

	private static void FillBoxes(VoxelBlockData d, PendingBlock p)
	{
		for (int i = 0; i < p.N; i++)
		{
			FillBox(d, p.Boxes[i], p.Colour);
		}
	}

	/// <summary>Sets the voxels of a box that are still empty.</summary>
	private static void FillBox(VoxelBlockData d, int box, byte colour)
	{
		d.AddBox(box & 15, (box >> 4) & 15, (box >> 8) & 15, (box >> 12) & 15, (box >> 16) & 15, (box >> 20) & 15, colour);
	}

	private Dictionary<long, VoxelBlockData> BuildBlocksRange(Plan plan, VoxelBlockData[] full, int cellFrom, int cellTo, out HashSet<long> excludedKeys, out Dictionary<long, PendingBlock> pending)
	{
		BlockWriter w = new BlockWriter(plan, full);
		SourceVoxels.Cell[] cells = src.Cells;
		for (int c = cellFrom; c < cellTo; c++)
		{
			SourceVoxels.Cell cell = cells[c];
			int bx = (cell.X << 4) - shiftX;
			int by = (cell.Y << 4) - shiftY;
			int bz = (cell.Z << 4) - shiftZ;
			var col = cell.Col;
			if (CubeFastPath && SourceVoxels.IsUniformFull(cell))
			{
				// A full cell of one colour (the inside of a solid model) goes in as a cube.
				for (int k = 0; k < cell.Run; k++)
				{
					w.PutCube(bx, by, bz + 16 * k, col[0]);
				}
			}
			else if (CubeFastPath)
			{
				w.PutCell(bx, by, bz, cell);
			}
			else if (!cell.Bits.Empty)
			{
				var bits = cell.Bits;
				for (int k = 0; k < 64 * cell.Run; k++)
				{
					ulong word = bits[k & 63];
					while (word != 0)
					{
						int li = ((k & 63) << 6) | System.Numerics.BitOperations.TrailingZeroCount(word);
						word &= word - 1;
						w.Put(bx + (li >> 8), by + ((li >> 4) & 0xF), bz + (k >> 6 << 4) + (li & 0xF), col[li]);
					}
				}
			}
			else
			{
				var idx = cell.Idx;
				for (int k = 0; k < cell.Count; k++)
				{
					int li = idx[k];
					w.Put(bx + (li >> 8), by + ((li >> 4) & 0xF), bz + (li & 0xF), col[k]);
				}
			}
		}
		excludedKeys = w.ExcludedKeys;
		pending = w.Pending;
		return w.Blocks;
	}

	/// <summary>
	/// Full one-colour cells are placed as cubes (see <see cref="BlockWriter.PutCube"/>) and the other cells
	/// row by row (<see cref="BlockWriter.PutCell"/>). Off = every voxel on its own, the way it was before;
	/// kept so the tests can check that both give the same blocks.
	/// </summary>
	internal static bool CubeFastPath = true;

	/// <summary>Places source voxels into block data under a plan.</summary>
	private struct BlockWriter
	{
		public readonly Dictionary<long, VoxelBlockData> Blocks;

		/// <summary>
		/// Blocks kept as boxes; their entry in <see cref="Blocks"/> is null (it keeps their place in the order).
		/// </summary>
		public readonly Dictionary<long, PendingBlock> Pending;

		private readonly Plan plan;

		private readonly VoxelBlockData[] full;

		private readonly bool rotate;

		private readonly bool mirror;

		/// <summary>Blocks replaced by a shared one, cleared for reuse (keeps the garbage down while building).</summary>
		private readonly Stack<VoxelBlockData> spare;

		private long lastKey;

		private VoxelBlockData cur;

		/// <summary>Blocks holding voxels of switched-off materials.</summary>
		public readonly HashSet<long> ExcludedKeys;

		private long lastExcludedKey;

		/// <summary>Colours that are switched off, null when none is.</summary>
		private readonly bool[] off;

		/// <summary>The blocks the cell being placed lands on (two along each axis at most), by x * 4 + y * 2 + z.</summary>
		private readonly VoxelBlockData[] local;

		/// <summary>The cell being placed, turned the way it lands: voxel bits and colours.</summary>
		private readonly byte[] colourScratch = new byte[4096];
		private readonly ulong[] maskScratch = new ulong[64];
		private readonly ulong[] turnedBits;

		private readonly byte[] turnedCol;

		/// <summary>No turn and no mirror: a cell lands as it is.</summary>
		private readonly bool straight;

		/// <summary>How far the landed voxel number moves for one step along the cell's x, y and z.</summary>
		private readonly int stepX, stepY, stepZ;

		/// <summary>From where the cell's first voxel lands to the low corner of the landed cell.</summary>
		private readonly int lowX, lowY, lowZ;

		/// <summary>Block of the low corner of the landed cell.</summary>
		private int baseX, baseY, baseZ;

		public BlockWriter(Plan plan, VoxelBlockData[] full)
		{
			Blocks = new Dictionary<long, VoxelBlockData>();
			Pending = new Dictionary<long, PendingBlock>();
			ExcludedKeys = new HashSet<long>();
			lastExcludedKey = long.MinValue;
			this.plan = plan;
			this.full = full;
			rotate = plan.Rotate;
			mirror = plan.MirrorX || plan.MirrorY || plan.MirrorZ;
			spare = new Stack<VoxelBlockData>();
			lastKey = long.MinValue;
			cur = null;
			off = AnyExcluded(plan) ? plan.Excluded : null;
			local = new VoxelBlockData[8];
			turnedBits = new ulong[64];
			turnedCol = new byte[4096];
			straight = !rotate && !mirror;
			baseX = baseY = baseZ = 0;
			// A turn or a mirror moves the voxels of a cell along the axes: where the three unit steps go.
			int ax = 0, ay = 0, az = 0, ux = 1, uy = 0, uz = 0, vx = 0, vy = 1, vz = 0, wx = 0, wy = 0, wz = 1;
			stepX = stepY = stepZ = lowX = lowY = lowZ = 0;
			Map(ref ax, ref ay, ref az);
			Map(ref ux, ref uy, ref uz);
			Map(ref vx, ref vy, ref vz);
			Map(ref wx, ref wy, ref wz);
			ux -= ax; uy -= ay; uz -= az;
			vx -= ax; vy -= ay; vz -= az;
			wx -= ax; wy -= ay; wz -= az;
			stepX = ux * 256 + uy * 16 + uz;
			stepY = vx * 256 + vy * 16 + vz;
			stepZ = wx * 256 + wy * 16 + wz;
			lowX = 15 * (Math.Min(ux, 0) + Math.Min(vx, 0) + Math.Min(wx, 0));
			lowY = 15 * (Math.Min(uy, 0) + Math.Min(vy, 0) + Math.Min(wy, 0));
			lowZ = 15 * (Math.Min(uz, 0) + Math.Min(vz, 0) + Math.Min(wz, 0));
		}

		/// <summary>
		/// Places a cell that is not a full cube of one colour. The result is what <see cref="Put"/> gives
		/// voxel by voxel, and the blocks are first touched in the same order, but the voxels go into the
		/// blocks sixteen at a time (a row along z), not one at a time with a block lookup each.
		/// A turned or mirrored cell, one kept as a list, and any cell while colours are switched off, is
		/// first laid out the way it lands (without the voxels of those colours).
		/// </summary>
		public void PutCell(int ox, int oy, int oz, SourceVoxels.Cell cell)
		{
			int ax = ox, ay = oy, az = oz;
			Map(ref ax, ref ay, ref az);
			int mx = ax + lowX, my = ay + lowY, mz = az + lowZ;
			baseX = mx >> 4;
			baseY = my >> 4;
			baseZ = mz >> 4;
			int lx = mx & 15, ly = my & 15, lz = mz & 15;
			Array.Clear(local);
			ulong[] bits = cell.Bits.Array;
			if (bits == null && !cell.Bits.Empty) cell.Bits.CopyTo(bits = maskScratch);
			byte[] col = cell.Col.Array;
			if (col == null) cell.Col.CopyTo(col = colourScratch);
			if (!straight || bits == null || off != null)
			{
				// Voxel by voxel in the cell's own order, so each block is first touched when Put would touch it.
				int first = ((ax - mx) << 8) | ((ay - my) << 4) | (az - mz);
				int seen = 0;
				Array.Clear(turnedBits);
				if (bits != null)
				{
					for (int k = 0; k < 64; k++)
					{
						ulong word = bits[k];
						while (word != 0)
						{
							int li = (k << 6) | System.Numerics.BitOperations.TrailingZeroCount(word);
							word &= word - 1;
							Land(li, col[li], first, lx, ly, lz, ref seen);
						}
					}
				}
				else
				{
					var idx = cell.Idx;
					for (int k = 0; k < cell.Count; k++)
					{
						Land(idx[k], col[k], first, lx, ly, lz, ref seen);
					}
				}
				bits = turnedBits;
				col = turnedCol;
			}
			for (int x = 0; x < 16; x++)
			{
				int tx = lx + x;
				int cx = (tx >> 4) << 2;
				int rx = (tx & 15) << 8;
				for (int y = 0; y < 16; y++)
				{
					int at = (x << 8) | (y << 4);
					uint row = (uint)(bits[at >> 6] >> (at & 63)) & 0xFFFF;
					if (row == 0)
					{
						continue;
					}
					int ty = ly + y;
					int c = cx | ((ty >> 4) << 1);
					int rowIndex = rx | ((ty & 15) << 4);
					// The row is cut where it crosses into the next block along z.
					uint low = (row << lz) & 0xFFFF;
					if (low != 0)
					{
						AddRow(c, rowIndex, low, col, at - lz);
					}
					uint high = row >> (16 - lz);
					if (high != 0)
					{
						AddRow(c | 1, rowIndex, high, col, at + 16 - lz);
					}
				}
			}
			// Blocks may have been swapped under the last voxel's block: look it up again next time.
			lastKey = long.MinValue;
			cur = null;
		}

		/// <summary>
		/// Voxel <paramref name="li"/> of the cell being placed goes to its place in the landed cell and its
		/// block is touched; a voxel of a switched-off colour only marks its block (bits 8..15 of
		/// <paramref name="seen"/>: blocks already marked).
		/// </summary>
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
		private void Land(int li, byte colour, int first, int lx, int ly, int lz, ref int seen)
		{
			int ti = first + (li >> 8) * stepX + ((li >> 4) & 15) * stepY + (li & 15) * stepZ;
			int c = (((lx + (ti >> 8)) >> 4) << 2) | (((ly + ((ti >> 4) & 15)) >> 4) << 1) | ((lz + (ti & 15)) >> 4);
			if (off != null && off[colour])
			{
				// Switched-off voxels are not built, but their blocks are not "air" either: never break them.
				if ((seen & (256 << c)) == 0)
				{
					seen |= 256 << c;
					ExcludedKeys.Add(LocalKey(c));
				}
				return;
			}
			turnedBits[ti >> 6] |= 1UL << (ti & 63);
			turnedCol[ti] = colour;
			if ((seen & (1 << c)) == 0)
			{
				seen |= 1 << c;
				Touch(c);
			}
		}

		private long LocalKey(int c)
		{
			return Pack(baseX + (c >> 2) + plan.KeyX, baseY + ((c >> 1) & 1) + plan.KeyY, baseZ + (c & 1) + plan.KeyZ);
		}

		/// <summary>The block number <paramref name="c"/> of the cell being placed, made when it is not there yet.</summary>
		private VoxelBlockData Touch(int c)
		{
			long key = LocalKey(c);
			if (!Blocks.TryGetValue(key, out VoxelBlockData d))
			{
				d = (spare.Count > 0) ? spare.Pop() : new VoxelBlockData();
				Blocks[key] = d;
			}
			else if (d == null)
			{
				d = Materialize(key);
			}
			local[c] = d;
			return d;
		}

		private void AddRow(int c, int rowIndex, uint row, byte[] col, int from)
		{
			VoxelBlockData d = local[c] ?? Touch(c);
			if (d.VoxelCount == 4096)
			{
				return;
			}
			d.AddRow(rowIndex, row, col, from);
			if (d.VoxelCount == 4096)
			{
				VoxelBlockData shared = ShareIfFull(full, d);
				if (shared != null)
				{
					d.Clear();
					spare.Push(d);
					Blocks[LocalKey(c)] = shared;
					local[c] = shared;
				}
			}
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
		public void Put(int ox, int oy, int oz, byte colour)
		{
			bool excluded = plan.Excluded != null && plan.Excluded[colour];
			if (rotate)
			{
				Rotate(plan, ox, oy, oz, out ox, out oy, out oz);
			}
			if (mirror)
			{
				if (plan.MirrorX)
				{
					ox = plan.M4 - ox;
				}
				else if (plan.MirrorZ)
				{
					oz = plan.M6 - oz;
				}
				if (plan.MirrorY)
				{
					oy = plan.M5 - oy;
				}
			}
			ox += plan.TX;
			oy += plan.TY;
			oz += plan.TZ;
			long key = Pack((ox >> 4) + plan.KeyX, (oy >> 4) + plan.KeyY, (oz >> 4) + plan.KeyZ);
			if (excluded)
			{
				// Switched-off voxels are not built, but their blocks are not "air" either: never break them.
				if (key != lastExcludedKey)
				{
					ExcludedKeys.Add(key);
					lastExcludedKey = key;
				}
				return;
			}
			if (key != lastKey || cur == null)
			{
				if (!Blocks.TryGetValue(key, out cur))
				{
					cur = (spare.Count > 0) ? spare.Pop() : new VoxelBlockData();
					Blocks[key] = cur;
				}
				else if (cur == null)
				{
					cur = Materialize(key);
				}
				lastKey = key;
			}
			if (cur.Add(((ox & 0xF) << 8) | ((oy & 0xF) << 4) | (oz & 0xF), colour) && cur.VoxelCount == 4096)
			{
				VoxelBlockData shared = ShareIfFull(full, cur);
				if (shared != null)
				{
					cur.Clear();
					spare.Push(cur);
					Blocks[key] = shared;
					cur = shared;
				}
			}
		}

		/// <summary>The same move <see cref="Put"/> makes with a voxel: turn, mirror, shift.</summary>
		private void Map(ref int x, ref int y, ref int z)
		{
			Move(plan, ref x, ref y, ref z);
		}

		/// <summary>
		/// Places a full 16³ cell of one colour whose first voxel is (ox, oy, oz). A turn or a mirror moves a
		/// cube onto a cube, so the cell lands on at most eight blocks as one box each. The result is the
		/// same as 4096 <see cref="Put"/> calls, blocks are first touched in the same order, but a block that
		/// only ever gets such boxes never has its voxels written.
		/// </summary>
		public void PutCube(int ox, int oy, int oz, byte colour)
		{
			bool excluded = plan.Excluded != null && plan.Excluded[colour];
			int ax = ox, ay = oy, az = oz;
			int bx = ox + 15, by = oy + 15, bz = oz + 15;
			Map(ref ax, ref ay, ref az);
			Map(ref bx, ref by, ref bz);
			int minX = Math.Min(ax, bx), minY = Math.Min(ay, by), minZ = Math.Min(az, bz);
			// The eight corners in the order the voxels would come (x, then y, then z of the cell): the block
			// of each corner, when it is a new one, is the next block a voxel-by-voxel pass would touch.
			Span<long> seen = stackalloc long[8];
			int seenCount = 0;
			for (int corner = 0; corner < 8; corner++)
			{
				int cx = ox + (((corner & 4) != 0) ? 15 : 0);
				int cy = oy + (((corner & 2) != 0) ? 15 : 0);
				int cz = oz + (((corner & 1) != 0) ? 15 : 0);
				Map(ref cx, ref cy, ref cz);
				int kx = cx >> 4, ky = cy >> 4, kz = cz >> 4;
				long key = Pack(kx + plan.KeyX, ky + plan.KeyY, kz + plan.KeyZ);
				bool known = false;
				for (int i = 0; i < seenCount; i++)
				{
					known |= seen[i] == key;
				}
				if (known)
				{
					continue;
				}
				seen[seenCount++] = key;
				if (excluded)
				{
					ExcludedKeys.Add(key);
					continue;
				}
				// The part of the cube inside this block, in the block's own coordinates.
				int x0 = Math.Max(minX, kx << 4) - (kx << 4), x1 = Math.Min(minX + 15, (kx << 4) + 15) - (kx << 4);
				int y0 = Math.Max(minY, ky << 4) - (ky << 4), y1 = Math.Min(minY + 15, (ky << 4) + 15) - (ky << 4);
				int z0 = Math.Max(minZ, kz << 4) - (kz << 4), z1 = Math.Min(minZ + 15, (kz << 4) + 15) - (kz << 4);
				AddBox(key, x0 | (x1 << 4) | (y0 << 8) | (y1 << 12) | (z0 << 16) | (z1 << 20), (x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1), colour);
			}
			// Blocks may have been swapped under the last voxel's block: look it up again next time.
			lastKey = long.MinValue;
			cur = null;
		}

		private void AddBox(long key, int box, int volume, byte colour)
		{
			if (!Blocks.TryGetValue(key, out VoxelBlockData d))
			{
				if (volume == 4096)
				{
					Blocks[key] = SharedFull(full, colour);
					return;
				}
				Blocks[key] = null;
				PendingBlock first = new PendingBlock { Colour = colour, Count = volume, N = 1 };
				first.Boxes[0] = box;
				Pending[key] = first;
				return;
			}
			if (d == null)
			{
				PendingBlock p = Pending[key];
				if (p.Colour == colour && p.N < p.Boxes.Length)
				{
					p.Boxes[p.N++] = box;
					p.Count += volume;
					if (p.Count == 4096)
					{
						Pending.Remove(key);
						Blocks[key] = SharedFull(full, colour);
					}
					return;
				}
				d = Materialize(key);
			}
			if (d.VoxelCount >= 4096)
			{
				return;
			}
			FillBox(d, box, colour);
			if (d.VoxelCount == 4096)
			{
				VoxelBlockData shared = ShareIfFull(full, d);
				if (shared != null)
				{
					d.Clear();
					spare.Push(d);
					Blocks[key] = shared;
				}
			}
		}

		/// <summary>Writes out the voxels of a block that was kept as boxes, because it now needs them.</summary>
		private VoxelBlockData Materialize(long key)
		{
			Pending.Remove(key, out PendingBlock p);
			VoxelBlockData d = (spare.Count > 0) ? spare.Pop() : new VoxelBlockData();
			FillBoxes(d, p);
			Blocks[key] = d;
			return d;
		}
	}

	// ---------------------------------------------------------------- queries

	/// <summary>Deep copy of the block data; use when the caller wants to modify it.</summary>
	public Dictionary<BlockPos, VoxelBlockData> GetVoxelBlocks()
	{
		IReadOnlyDictionary<BlockPos, VoxelBlockData> blocks = GetResult().Blocks;
		Dictionary<BlockPos, VoxelBlockData> dictionary = new Dictionary<BlockPos, VoxelBlockData>(blocks.Count);
		foreach (KeyValuePair<BlockPos, VoxelBlockData> item in blocks)
		{
			dictionary[item.Key] = item.Value.Clone();
		}
		return dictionary;
	}

	/// <summary>Shared, immutable block data. Do not modify the dictionary or the blocks.</summary>
	public IReadOnlyDictionary<BlockPos, VoxelBlockData> GetVoxelBlocksReadOnly()
	{
		return GetResult().Blocks;
	}

	/// <summary>
	/// True when this block holds voxels of a switched-off material: the model does not care what stands
	/// there, so the world block must not be broken.
	/// </summary>
	public bool HasExcludedVoxelsAt(BlockPos pos)
	{
		ModelResult r = GetResult();
		return (r.ExcludedMap != null) ? r.ExcludedMap.ContainsKey(pos) : (r.ExcludedBlocks != null && r.ExcludedBlocks.Contains(pos));
	}

	public List<BlockPos> GetDimensionsBlocksList()
	{
		ModelResult modelResult = GetResult();
		if (modelResult.Blocks.Count == 0)
		{
			return new List<BlockPos>();
		}
		Vec3i minPos = modelResult.MinPos;
		Vec3i maxPos = modelResult.MaxPos;
		List<BlockPos> list = new List<BlockPos>();
		for (int i = minPos.X; i <= maxPos.X; i++)
		{
			for (int j = minPos.Y; j <= maxPos.Y; j++)
			{
				for (int k = minPos.Z; k <= maxPos.Z; k++)
				{
					list.Add(new BlockPos(i, j, k, 0));
				}
			}
		}
		return list;
	}

	public List<BlockPos> GetModelHighlightList()
	{
		List<BlockPos> list = new List<BlockPos>();
		if (GetResult().Blocks is RunBlockMap map)
		{
			// The blocks at the surface: hundreds of millions of hidden ones would only fill the memory.
			foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in map.Exposed())
			{
				list.Add(kv.Key);
			}
			return list;
		}
		list.AddRange(GetResult().Blocks.Keys);
		return list;
	}

	public List<BlockPos> GetDimensionsHighlightList()
	{
		ModelResult modelResult = GetResult();
		List<BlockPos> list = new List<BlockPos>();
		list.Add(new BlockPos(modelResult.MinPos, 0));
		list.Add(new BlockPos(modelResult.MaxPos.Clone().Add(1, 1, 1), 0));
		return list;
	}

	public string GetFileName()
	{
		return voxFileName;
	}

	public void SetFileName(string name)
	{
		if (!string.IsNullOrEmpty(name))
		{
			voxFileName = name;
		}
	}

	public Vec3i GetBlocksOffset()
	{
		return BlocksOffset;
	}

	public Vec3i GetVoxelsOffset()
	{
		return VoxelsOffset;
	}

	public ModelAllign GetAlignment()
	{
		return Allign;
	}

	public long GetTotalVoxelCount()
	{
		long num = 0;
		if (GetResult().Blocks is RunBlockMap map)
		{
			for (int i = 0; i < map.EntryData.Length; i++)
			{
				num += (long)map.EntryData[i].VoxelCount * map.EntryLength[i];
			}
			return num;
		}
		foreach (VoxelBlockData value in GetResult().Blocks.Values)
		{
			num += value.VoxelCount;
		}
		return num;
	}

	public int GetBlockCount()
	{
		return GetResult().Blocks.Count;
	}

	public Vec3i GetModelDimensions()
	{
		if (srcCount == 0)
		{
			return new Vec3i(0, 0, 0);
		}
		return new Vec3i(srcBox.MaxX - srcBox.MinX + 1, srcBox.MaxY - srcBox.MinY + 1, srcBox.MaxZ - srcBox.MinZ + 1);
	}

	public int GetBoundingBoxBlockCount()
	{
		ModelResult modelResult = GetResult();
		if (modelResult.Blocks.Count == 0)
		{
			return 0;
		}
		int num = modelResult.MaxPos.X - modelResult.MinPos.X + 1;
		int num2 = modelResult.MaxPos.Y - modelResult.MinPos.Y + 1;
		int num3 = modelResult.MaxPos.Z - modelResult.MinPos.Z + 1;
		return num * num2 * num3;
	}
}
