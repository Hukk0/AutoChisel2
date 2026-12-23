using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

public class CopyModeManager
{
	private readonly ICoreClientAPI capi;

	private static int hCopySelectionID = 510;

	private const int ChunkVoxelSize = 200;

	private const int ChunkHalfSize = 100;

	/// <summary>Largest selection side in blocks (/we import refuses 1024); a corner placed farther than this drops the other one.</summary>
	private const int MaxSelectionSide = 1023;

	private const int WorldMinX = -1000;

	private const int WorldMinY = -1000;

	private const int WorldMinZ = -1000;

	public CopyModeState State { get; private set; } = CopyModeState.Inactive;

	public BlockPos CornerA { get; private set; }

	public BlockPos CornerB { get; private set; }

	public string PendingFilename { get; set; } = "copy";

	public int SelectionBlockCount
	{
		get
		{
			var bounds = GetSelectionBounds();
			if (bounds == null)
			{
				return 0;
			}
			(BlockPos min, BlockPos max) = bounds.Value;
			return (max.X - min.X + 1) * (max.Y - min.Y + 1) * (max.Z - min.Z + 1);
		}
	}

	public event Action OnStateChanged;

	public CopyModeManager(ICoreClientAPI capi)
	{
		this.capi = capi;
	}

	public (BlockPos min, BlockPos max)? GetSelectionBounds()
	{
		BlockPos a = CornerA ?? CornerB;
		BlockPos b = CornerB ?? CornerA;
		if (a == null)
		{
			return null;
		}
		int x = Math.Min(a.X, b.X);
		int x2 = Math.Max(a.X, b.X);
		int y = Math.Min(a.Y, b.Y);
		int y2 = Math.Max(a.Y, b.Y);
		int z = Math.Min(a.Z, b.Z);
		int z2 = Math.Max(a.Z, b.Z);
		return (new BlockPos(x, y, z, 0), new BlockPos(x2, y2, z2, 0));
	}

	public void Arm()
	{
		State = CopyModeState.WaitingFirst;
		CornerA = null;
		CornerB = null;
		lastRmbSetFirst = false;
		ClearHighlight();
		this.OnStateChanged?.Invoke();
	}

	public void Cancel()
	{
		if (saveTickId != 0)
		{
			FinishScan();
			IsSaving = false;
		}
		State = CopyModeState.Inactive;
		CornerA = null;
		CornerB = null;
		ClearHighlight();
		this.OnStateChanged?.Invoke();
	}

	/// <summary>LMB: sets (or moves) corner 1. The other corner is kept, so the selection just rebuilds.</summary>
	public void OnLeftClick(BlockPos pos)
	{
		SetCorner(pos, first: true);
	}

	/// <summary>Which corner the last RMB set; with both corners in place RMB moves them in turn.</summary>
	private bool lastRmbSetFirst;

	/// <summary>RMB: corner 1, then corner 2, then corner 1 again and so on.</summary>
	public void OnRightClick(BlockPos pos)
	{
		if (pos == null || IsSaving || State == CopyModeState.Inactive)
		{
			return;
		}
		bool first;
		if (CornerA == null)
		{
			first = true;
		}
		else if (CornerB == null)
		{
			first = false;
		}
		else
		{
			first = !lastRmbSetFirst;
		}
		lastRmbSetFirst = first;
		SetCorner(pos, first);
	}

	private void SetCorner(BlockPos pos, bool first)
	{
		if (pos == null || IsSaving || State == CopyModeState.Inactive)
		{
			return;
		}
		if (first)
		{
			CornerA = pos.Copy();
		}
		else
		{
			CornerB = pos.Copy();
		}
		// The other corner is too far away (over 1024 blocks on some side): forget it.
		if (CornerA != null && CornerB != null
			&& (Math.Abs(CornerA.X - CornerB.X) + 1 > MaxSelectionSide
				|| Math.Abs(CornerA.Y - CornerB.Y) + 1 > MaxSelectionSide
				|| Math.Abs(CornerA.Z - CornerB.Z) + 1 > MaxSelectionSide))
		{
			if (first)
			{
				CornerB = null;
			}
			else
			{
				CornerA = null;
			}
		}
		if (CornerA != null && CornerB != null)
		{
			State = CopyModeState.Selected;
		}
		else
		{
			State = (CornerA == null) ? CopyModeState.WaitingFirst : CopyModeState.WaitingSecond;
		}
		UpdateHighlight();
		this.OnStateChanged?.Invoke();
	}

	/// <summary>Result of an asynchronous save.</summary>
	public sealed class SaveResult
	{
		public string FileName;

		public MaterialMapping Mapping;

		public string Error;

		/// <summary>Builds the browser card from the captured cells without activating placement.</summary>
		internal Func<VoxelsStorage> CardSource;

		/// <summary>Set when the selection was saved as a WorldEdit schematic: the full path of the .json.</summary>
		public string JsonPath;

		/// <summary>WorldEdit save: blocks written.</summary>
		public int Blocks;
	}

	/// <summary>Snapshot of one chisel block taken on the main thread.</summary>
	private sealed class CapturedBlock
	{
		public int DX;

		public int DY;

		public int DZ;

		public uint[] Cuboids;

		public int[] BlockIds;

		/// <summary>A regular block copied as a chisel block of BlockIds[0] (Cuboids is null).</summary>
		public bool Full;

		/// <summary>
		/// Voxels a slab or stair fills (chiselShapeFromCollisionBox: the game keeps only these when it is chiselled),
		/// (x * 16 + y) * 16 + z; null for a whole cube.
		/// </summary>
		public bool[] Mask;
	}

	private sealed class BlockInfo
	{
		public byte[] Color;

		public AssetLocation Code;
	}

	/// <summary>True while a save is reading the world or writing the file.</summary>
	public bool IsSaving { get; private set; }

	private long saveTickId;

	/// <summary>
	/// Saves the selection without freezing the game: the world is read in small slices per frame,
	/// then decoding and writing the model file happen on a worker thread.
	/// </summary>
	public void SaveSelectionAsync(Action<SaveResult> onDone, Action<int> onProgress = null)
	{
		if (IsSaving)
		{
			return;
		}
		if (State != CopyModeState.Selected || CornerA == null || CornerB == null)
		{
			onDone?.Invoke(new SaveResult
			{
				Error = Lang.L("no selection.", "ничего не выделено.")
			});
			return;
		}
		(BlockPos, BlockPos) value = GetSelectionBounds().Value;
		BlockPos min = value.Item1;
		BlockPos item = value.Item2;
		int sx = item.X - min.X + 1;
		int sy = item.Y - min.Y + 1;
		int sz = item.Z - min.Z + 1;
		long total = (long)sx * (long)sy * sz;
		string baseName = CopyBaseName();
		int captureFacing = NearFaceCode(capi.World.Player.Entity.Pos.Yaw);
		bool includeRegular = ModSettings.Instance.CopyRegularBlocks;
		string emptyError = includeRegular ? Lang.T("No chisel or full blocks in selection.") : Lang.T("No chisel blocks in selection.");
		List<CapturedBlock> captured = new List<CapturedBlock>();
		Dictionary<int, BlockInfo> blockInfo = new Dictionary<int, BlockInfo>();
		Dictionary<int, bool> fullCubeCache = new Dictionary<int, bool>();
		int fullCount = 0;
		long index = 0L;
		int lastPercent = -1;
		IsSaving = true;
		BlockPos tmp = new BlockPos(0, 0, 0, 0);
		System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
		saveTickId = capi.Event.RegisterGameTickListener(delegate
		{
			sw.Restart();
			try
			{
				while (index < total && sw.ElapsedMilliseconds < 6)
				{
					for (int i = 0; i < 256 && index < total; i++)
					{
						long num = index++;
						int num2 = (int)(num / ((long)sy * (long)sz));
						long num3 = num - (long)num2 * (long)sy * sz;
						int num4 = (int)(num3 / sz);
						int num5 = (int)(num3 - (long)num4 * (long)sz);
						tmp.Set(min.X + num2, min.Y + num4, min.Z + num5);
						if (!(capi.World.BlockAccessor.GetBlockEntity(tmp) is BlockEntityMicroBlock blockEntityMicroBlock) || blockEntityMicroBlock.BlockIds == null || blockEntityMicroBlock.VoxelCuboids == null)
						{
							if (includeRegular)
							{
								CaptureRegularBlock(tmp, num2, num4, num5, captured, blockInfo, fullCubeCache, ref fullCount);
							}
							continue;
						}
						int[] array = (int[])blockEntityMicroBlock.BlockIds.Clone();
						captured.Add(new CapturedBlock
						{
							DX = num2,
							DY = num4,
							DZ = num5,
							Cuboids = blockEntityMicroBlock.VoxelCuboids.ToArray(),
							BlockIds = array
						});
						foreach (int num6 in array)
						{
							if (num6 != 0 && !blockInfo.ContainsKey(num6))
							{
								Block block = capi.World.GetBlock(num6);
								blockInfo[num6] = ((block == null) ? null : new BlockInfo
								{
									Color = SampleBlockColor(block, tmp),
									Code = block.Code?.Clone()
								});
							}
						}
					}
				}
			}
			catch (Exception ex)
			{
				FinishScan();
				IsSaving = false;
				onDone?.Invoke(new SaveResult
				{
					Error = ex.Message
				});
				return;
			}
			int num7 = (int)(index * 100 / Math.Max(1L, total));
			if (num7 != lastPercent)
			{
				lastPercent = num7;
				onProgress?.Invoke(num7);
			}
			if (index >= total)
			{
				FinishScan();
				if (captured.Count == 0)
				{
					IsSaving = false;
					onDone?.Invoke(new SaveResult
					{
						Error = emptyError
					});
					return;
				}
				BackgroundWork.RunModel(capi, () => BuildAndWrite(captured, blockInfo, baseName, captureFacing, emptyError), delegate (SaveResult res)
				{
					IsSaving = false;
					if (res.Error == null)
					{
						Cancel();
					}
					onDone?.Invoke(res);
				}, delegate (Exception e)
				{
					IsSaving = false;
					onDone?.Invoke(new SaveResult
					{
						Error = e.Message
					});
				});
			}
		}, 1);
	}

	private void FinishScan()
	{
		if (saveTickId != 0)
		{
			capi.Event.UnregisterGameTickListener(saveTickId);
			saveTickId = 0L;
		}
	}

	/// <summary>
	/// Saves the selection the way WorldEdit's wand copy and /we export do: every block (solid and fluid layer),
	/// its block entity data and decors go into a vanilla BlockSchematic written to VintagestoryData/WorldEdit.
	/// The world is read in small slices per frame; packing and writing run on a worker thread.
	/// Entities are left out (the client only has its own copies of them).
	/// </summary>
	public void SaveWorldEditAsync(Action<SaveResult> onDone, Action<int> onProgress = null)
	{
		if (IsSaving)
		{
			return;
		}
		if (State != CopyModeState.Selected || CornerA == null || CornerB == null)
		{
			onDone?.Invoke(new SaveResult
			{
				Error = Lang.L("no selection.", "ничего не выделено.")
			});
			return;
		}
		(BlockPos min, BlockPos max) = GetSelectionBounds().Value;
		int sx = max.X - min.X + 1;
		int sy = max.Y - min.Y + 1;
		int sz = max.Z - min.Z + 1;
		// The game packs up to 1024 per side, but /we import refuses a schematic whose size reaches 1024.
		if (sx >= 1024 || sy >= 1024 || sz >= 1024)
		{
			onDone?.Invoke(new SaveResult
			{
				Error = string.Format(Lang.L("Selection is {0}×{1}×{2}: a WorldEdit schematic can be at most 1023 blocks per side (/we import refuses 1024).", "Выделение {0}×{1}×{2}: схема WorldEdit может быть не больше 1023 блоков по стороне (/we import не принимает 1024)."), sx, sy, sz)
			});
			return;
		}
		long total = (long)sx * sy * sz;
		string baseName = CopyBaseName();
		BlockSchematic sch = new BlockSchematic
		{
			GameVersion = Vintagestory.API.Config.GameVersion.ShortGameVersion,
			OriginalPos = min.Copy()
		};
		IBlockAccessor ba = capi.World.BlockAccessor;
		long index = 0L;
		int lastPercent = -1;
		IsSaving = true;
		BlockPos tmp = new BlockPos(0, 0, 0, min.dimension);
		System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
		saveTickId = capi.Event.RegisterGameTickListener(delegate
		{
			sw.Restart();
			try
			{
				while (index < total && sw.ElapsedMilliseconds < 6)
				{
					for (int i = 0; i < 256 && index < total; i++)
					{
						long n = index++;
						int dx = (int)(n / ((long)sy * sz));
						long rest = n - (long)dx * sy * sz;
						int dy = (int)(rest / sz);
						int dz = (int)(rest - (long)dy * sz);
						tmp.Set(min.X + dx, min.Y + dy, min.Z + dz);
						// Same as BlockSchematic.AddArea.
						int solid = ba.GetBlock(tmp, BlockLayersAccess.Solid)?.BlockId ?? 0;
						int fluid = ba.GetBlock(tmp, BlockLayersAccess.Fluid)?.BlockId ?? 0;
						if (fluid == solid)
						{
							solid = 0;
						}
						if (solid == 0 && fluid == 0)
						{
							continue;
						}
						BlockPos key = new BlockPos(tmp.X, tmp.Y, tmp.Z, tmp.dimension);
						sch.BlocksUnpacked[key] = solid;
						sch.FluidsLayerUnpacked[key] = fluid;
						BlockEntity be = ba.GetBlockEntity(tmp);
						if (be != null)
						{
							if (be.Api == null)
							{
								be.Initialize(capi);
							}
							sch.BlockEntitiesUnpacked[key] = sch.EncodeBlockEntityData(be);
							be.OnStoreCollectibleMappings(sch.BlockCodes, sch.ItemCodes);
						}
						Dictionary<int, Block> decors = ba.GetSubDecors(tmp);
						if (decors != null)
						{
							sch.DecorsUnpacked[key] = new Dictionary<int, Block>(decors);
						}
					}
				}
			}
			catch (Exception ex)
			{
				FinishScan();
				IsSaving = false;
				onDone?.Invoke(new SaveResult
				{
					Error = ex.Message
				});
				return;
			}
			int percent = (int)(index * 100 / Math.Max(1L, total));
			if (percent != lastPercent)
			{
				lastPercent = percent;
				onProgress?.Invoke(percent);
			}
			if (index < total)
			{
				return;
			}
			FinishScan();
			int blocks = sch.BlocksUnpacked.Count;
			if (blocks == 0)
			{
				IsSaving = false;
				onDone?.Invoke(new SaveResult
				{
					Error = Lang.L("No blocks in selection.", "В выделении нет блоков.")
				});
				return;
			}
			IWorldAccessor world = capi.World;
			BackgroundWork.Run(capi, () =>
			{
				if (!sch.Pack(world, min))
				{
					return new SaveResult
					{
						Error = Lang.L("The schematic format holds at most 1024 blocks per side.", "Формат схемы вмещает не больше 1024 блоков по стороне.")
					};
				}
				string dir = ModPaths.WorldEdit;
				Directory.CreateDirectory(dir);
				string file = SchematicConverter.UniqueName(dir, baseName + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), ".json");
				string path = Path.Combine(dir, file + ".json");
				string err = sch.Save(path);
				return new SaveResult
				{
					Error = err,
					FileName = file + ".json",
					JsonPath = (err == null) ? path : null,
					Blocks = blocks
				};
			}, delegate (SaveResult res)
			{
				IsSaving = false;
				if (res.Error == null)
				{
					Cancel();
				}
				onDone?.Invoke(res);
			}, delegate (Exception e)
			{
				IsSaving = false;
				onDone?.Invoke(new SaveResult
				{
					Error = e.Message
				});
			});
		}, 1);
	}

	/// <summary>
	/// Copy mode with regular blocks on: a block the chisel accepts is captured as a full chisel block
	/// of its own material, with that material pre-mapped. Anything else becomes empty space.
	/// </summary>
	private void CaptureRegularBlock(BlockPos pos, int dx, int dy, int dz, List<CapturedBlock> captured, Dictionary<int, BlockInfo> blockInfo, Dictionary<int, bool> fullCubeCache, ref int fullCount)
	{
		Block block = capi.World.BlockAccessor.GetBlock(pos);
		if (block == null || block.BlockId == 0)
		{
			return;
		}
		if (!fullCubeCache.TryGetValue(block.BlockId, out bool isFull))
		{
			isFull = IsChiselableFullBlock(capi, block);
			fullCubeCache[block.BlockId] = isFull;
		}
		if (!isFull)
		{
			return;
		}
		fullCount++;
		captured.Add(new CapturedBlock
		{
			DX = dx,
			DY = dy,
			DZ = dz,
			BlockIds = new int[1] { block.BlockId },
			Full = true,
			Mask = ShapeOf(block)
		});
		if (!blockInfo.ContainsKey(block.BlockId))
		{
			blockInfo[block.BlockId] = new BlockInfo
			{
				Color = SampleBlockColor(block, pos),
				Code = block.Code.Clone()
			};
		}
	}

	private readonly Dictionary<int, bool[]> shapeCache = new Dictionary<int, bool[]>();

	/// <summary>Slabs and stairs: the voxels of their collision boxes, as the importer and the game take them; null for a cube.</summary>
	private bool[] ShapeOf(Block block)
	{
		lock (shapeCache)
		{
			if (!shapeCache.TryGetValue(block.BlockId, out bool[] mask))
			{
				bool fromBoxes = false;
				try
				{
					fromBoxes = block.Attributes?["chiselShapeFromCollisionBox"].AsBool(false) == true;
				}
				catch
				{
				}
				mask = fromBoxes ? SchematicConverter.ShapeFromBoxes(block.CollisionBoxes, out int _) : null;
				shapeCache[block.BlockId] = mask;
			}
			return mask;
		}
	}

	/// <summary>
	/// Only blocks the chisel can actually turn into a chisel block: a full cube that is not a liquid,
	/// a decor or a container, not too tough (the chisel refuses resistance above 100), and a material
	/// the game and the server settings allow (the same test the material lists use).
	/// </summary>
	/// <summary>Light-emitting blocks that are still copied: the creative light cubes.</summary>
	private static readonly string[] CopyAllowedLightPrefixes = new string[2] { "creativeglow-", "creativelight-" };

	/// <summary>Cube-shaped lamps that the light check misses (an "off" paper lantern does not glow).</summary>
	private static readonly string[] CopyExcludedPrefixes = new string[1] { "paperlantern-" };

	internal static bool IsChiselableFullBlock(ICoreClientAPI capi, Block block)
	{
		if (block == null || block.BlockId == 0 || block.Code == null || block is BlockMicroBlock)
		{
			return false;
		}
		try
		{
			if (block.IsLiquid() || block.BlockMaterial == EnumBlockMaterial.Water || block.BlockMaterial == EnumBlockMaterial.Lava)
			{
				return false;
			}
			if (block.Resistance > 100f)
			{
				return false;
			}
			string path = block.Code.Path;
			foreach (string prefix in CopyExcludedPrefixes)
			{
				if (path.StartsWith(prefix, StringComparison.Ordinal))
				{
					return false;
				}
			}
			JsonObject canChisel = block.Attributes?["canChisel"];
			bool explicitlyChiselable = canChisel != null && canChisel.Exists && canChisel.AsBool();
			if (!explicitlyChiselable && !IsPlainCube(block))
			{
				return false;
			}
			// Glowing blocks are lamps unless they are the creative light cubes.
			bool emitsLight = block.LightHsv[2] > 0;
			bool allowedLight = false;
			if (emitsLight)
			{
				foreach (string prefix in CopyAllowedLightPrefixes)
				{
					if (path.StartsWith(prefix, StringComparison.Ordinal))
					{
						allowedLight = true;
						break;
					}
				}
				if (!allowedLight)
				{
					return false;
				}
			}
			return BlockColorPicker.IsBlockChisellable(capi, block, allowedLight);
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// A plain full cube. Blocks with a block entity (crates, coal piles, chests…) are excluded: they
	/// often keep the default cube shape in their definition and draw their real shape in code.
	/// </summary>
	private static bool IsPlainCube(Block block)
	{
		// canChisel: false is an explicit "no".
		if (block.Attributes?["canChisel"]?.Exists == true)
		{
			return false;
		}
		if (!string.IsNullOrEmpty(block.EntityClass))
		{
			return false;
		}
		// Cube-drawn blocks (rock, planks, logs), or JSON/top-soil blocks with the plain cube shape
		// (soil, sand, gravel, clay). Other draw types with a cube shape (ember layers…) are not materials.
		bool cubeShape = block.Shape?.Base?.Path == "block/basic/cube";
		bool cube = block.DrawType == EnumDrawType.Cube
			|| (cubeShape && (block.DrawType == EnumDrawType.JSON || block.DrawType == EnumDrawType.TopSoil));
		if (!cube)
		{
			return false;
		}
		// BlockBehaviorDecor lives in an assembly this mod does not reference; match it by name.
		if (block.BlockBehaviors != null)
		{
			foreach (BlockBehavior behavior in block.BlockBehaviors)
			{
				if (behavior?.GetType().Name == "BlockBehaviorDecor")
				{
					return false;
				}
			}
		}
		return true;
	}

	private static SaveResult BuildAndWrite(List<CapturedBlock> captured, Dictionary<int, BlockInfo> blockInfo, string baseName, int captureFacing, string emptyError)
	{
		Dictionary<int, byte> dictionary = new Dictionary<int, byte>();
		Dictionary<byte, AssetLocation> dictionary2 = new Dictionary<byte, AssetLocation>();
		byte[][] array = new byte[256][];
		for (int i = 0; i < 256; i++)
		{
			array[i] = new byte[4] { 180, 180, 180, 255 };
		}
		byte b = 1;
		GeneratedShape generatedShape = GeneratedShape.Sparse();
		generatedShape.Palette = array;
		byte[] array2 = new byte[4096];
		byte[] array3 = new byte[256];
		// Full blocks of one palette index share one read-only cell: SetCell keeps the array as-is.
		Dictionary<byte, byte[]> fullCells = new Dictionary<byte, byte[]>();
		// Palette index for a block id (0 = unknown block). Every block gets its own index, so two blocks that
		// look the same (creativeblock-79 and creativeglow-79) keep their own materials. The model loader merges
		// slots of equal colour, so a look-alike gets a colour one step apart. Only past 255 blocks do blocks of
		// the same colour share an index.
		Dictionary<int, byte> byBlock = new Dictionary<int, byte>();
		HashSet<int> usedColours = new HashSet<int>();
		byte ResolveIndex(int blockId)
		{
			if (blockId == 0 || !blockInfo.TryGetValue(blockId, out var value) || value == null)
			{
				return 0;
			}
			if (byBlock.TryGetValue(blockId, out byte idx))
			{
				return idx;
			}
			byte[] color = value.Color;
			int key = (color[0] << 16) | (color[1] << 8) | color[2];
			if (b >= byte.MaxValue)
			{
				idx = dictionary.TryGetValue(key, out byte same) ? same : (byte)(b - 1);
			}
			else
			{
				idx = b++;
				array[idx] = SchematicConverter.UniqueColour(color, usedColours);
				dictionary.TryAdd(key, idx);
			}
			byBlock[blockId] = idx;
			if (value.Code != null && !dictionary2.ContainsKey(idx))
			{
				dictionary2[idx] = value.Code;
			}
			return idx;
		}
		foreach (CapturedBlock item in captured)
		{
			if (item.Full)
			{
				byte idx = ResolveIndex(item.BlockIds[0]);
				if (idx == 0)
				{
					continue;
				}
				byte[] cell;
				if (item.Mask != null)
				{
					cell = new byte[4096];
					for (int i = 0; i < 4096; i++)
					{
						if (item.Mask[i])
						{
							cell[i] = idx;
						}
					}
				}
				else if (!fullCells.TryGetValue(idx, out cell))
				{
					cell = new byte[4096];
					Array.Fill(cell, idx);
					fullCells[idx] = cell;
				}
				generatedShape.SetCell(item.DX, item.DY, item.DZ, cell);
				continue;
			}
			Array.Clear(array2, 0, array2.Length);
			foreach (uint val in item.Cuboids)
			{
				BlockEntityMicroBlock.FromUint(val, out var x, out var y, out var z, out var x2, out var y2, out var z2, out var material);
				byte b2 = (byte)(material + 1);
				for (int j = Math.Max(0, x); j < Math.Min(16, x2); j++)
				{
					for (int k = Math.Max(0, y); k < Math.Min(16, y2); k++)
					{
						int num = (j * 16 + k) * 16;
						for (int l = Math.Max(0, z); l < Math.Min(16, z2); l++)
						{
							array2[num + l] = b2;
						}
					}
				}
			}
			Array.Clear(array3, 0, array3.Length);
			byte[] array4 = null;
			int[] blockIds = item.BlockIds;
			for (int m = 0; m < 4096; m++)
			{
				int num2 = array2[m];
				if (num2 == 0)
				{
					continue;
				}
				int num3 = num2 - 1;
				if (num3 >= blockIds.Length)
				{
					continue;
				}
				byte b3 = array3[num3];
				if (b3 == 0)
				{
					b3 = ResolveIndex(blockIds[num3]);
					if (b3 == 0)
					{
						continue;
					}
					array3[num3] = b3;
				}
				if (array4 == null)
				{
					array4 = new byte[4096];
				}
				array4[m] = b3;
			}
			if (array4 != null)
			{
				generatedShape.SetCell(item.DX, item.DY, item.DZ, array4);
			}
		}
		if (generatedShape.IsEmpty)
		{
			return new SaveResult
			{
				Error = emptyError
			};
		}
		string text = DateTime.Now.ToString("yyyyMMdd-HHmmss");
		string text2 = baseName + "-" + text + ModelFiles.CompactExt;
		string models = ModPaths.Models;
		if (!Directory.Exists(models))
		{
			Directory.CreateDirectory(models);
		}
		// Copied blocks keep their block grid (like a schematic import), so partly filled edge blocks and
		// the placement on right-click match the original exactly.
		MaterialMapping materialMapping = new MaterialMapping();
		foreach (KeyValuePair<byte, AssetLocation> item2 in dictionary2)
		{
			materialMapping.Assign(item2.Key, item2.Value);
		}
		materialMapping.CaptureFacing = captureFacing;
		string filename = ModelFiles.NameOf(text2);
		CompactModelFile.Write(Path.Combine(models, text2), generatedShape, blockAligned: true);
		return new SaveResult
		{
			FileName = text2,
			Mapping = materialMapping,
			CardSource = () => VoxelsStorage.FromSource(generatedShape.ToSource(true), filename,
				palette: CompactModelFile.ShapePalette(generatedShape.Palette), aligned: true)
		};
	}

	private static int NearFaceCode(float yaw)
	{
		BlockFacing opposite = BlockFacing.HorizontalFromYaw(yaw).Opposite;
		if (opposite == BlockFacing.NORTH)
		{
			return 1;
		}
		if (opposite == BlockFacing.EAST)
		{
			return 2;
		}
		if (opposite == BlockFacing.SOUTH)
		{
			return 3;
		}
		return 4;
	}

	/// <summary>The colour the block's chiselled face shows (its texture), like every other preview.</summary>
	private byte[] SampleBlockColor(Block block, BlockPos pos)
	{
		try
		{
			byte[] tex = MaterialColors.Get(capi, block);
			if (tex != null)
			{
				return new byte[4] { tex[0], tex[1], tex[2], 255 };
			}
		}
		catch
		{
		}
		try
		{
			if (block != null)
			{
				int colorWithoutTint = block.GetColorWithoutTint(capi, pos);
				byte b = (byte)(colorWithoutTint & 0xFF);
				byte b2 = (byte)((colorWithoutTint >> 8) & 0xFF);
				byte b3 = (byte)((colorWithoutTint >> 16) & 0xFF);
				byte b4 = (byte)((colorWithoutTint >> 24) & 0xFF);
				if (b4 == 0)
				{
					b4 = byte.MaxValue;
				}
				return new byte[4] { b, b2, b3, b4 };
			}
		}
		catch
		{
		}
		return new byte[4] { 180, 180, 180, 255 };
	}

	public void UpdateHighlight()
	{
		var bounds = GetSelectionBounds();
		if (bounds == null)
		{
			ClearHighlight();
			return;
		}
		(BlockPos min, BlockPos max) = bounds.Value;
		List<BlockPos> blocks = new List<BlockPos>
		{
			min,
			new BlockPos(max.X + 1, max.Y + 1, max.Z + 1, 0)
		};
		List<int> colors = ((State == CopyModeState.Selected) ? new List<int> { ColorUtil.ToRgba(120, 120, 220, 60) } : new List<int> { ColorUtil.ToRgba(120, 60, 220, 220) });
		capi.World.HighlightBlocks(capi.World.Player, hCopySelectionID, blocks, colors, EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Cube);
	}

	public void ClearHighlight()
	{
		capi.World.HighlightBlocks(capi.World.Player, hCopySelectionID, new List<BlockPos>(), EnumHighlightBlocksMode.Absolute, EnumHighlightShape.Cube);
	}

	private static readonly string[] NameAdjectives =
	{
		"amber", "ashen", "azure", "bold", "brave", "bright", "calm", "copper", "crimson", "dusty",
		"elder", "fern", "frosty", "gentle", "gilded", "golden", "granite", "hidden", "hollow", "iron",
		"jade", "lone", "lucky", "misty", "mossy", "noble", "old", "pale", "quiet", "rapid",
		"rusty", "sandy", "silent", "silver", "sly", "snowy", "stony", "sunny", "swift", "tall",
		"tidy", "twin", "velvet", "wild", "windy", "wise", "young", "zesty"
	};

	private static readonly string[] NameNouns =
	{
		"badger", "bear", "birch", "boar", "brook", "cairn", "castle", "cave", "cedar", "crow",
		"deer", "dune", "eagle", "elk", "falcon", "fern", "forge", "fox", "gate", "glade",
		"hare", "hawk", "hill", "keep", "lake", "lantern", "lynx", "mill", "moose", "oak",
		"otter", "owl", "peak", "pine", "raven", "ridge", "river", "rock", "stag", "stone",
		"tower", "vale", "well", "willow", "wolf", "wren"
	};

	/// <summary>A random readable name such as amber-fox (the save adds the date).</summary>
	public static string RandomName()
	{
		Random rnd = new Random();
		return NameAdjectives[rnd.Next(NameAdjectives.Length)] + "-" + NameNouns[rnd.Next(NameNouns.Length)];
	}

	/// <summary>Base name of the saved copy: the name shown in the Copy tab (the date is added later).</summary>
	private string CopyBaseName()
	{
		return SanitizeFilename(string.IsNullOrWhiteSpace(PendingFilename) ? "copy" : PendingFilename);
	}

	private static string SanitizeFilename(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return "copy";
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (char c in name)
		{
			if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
			{
				stringBuilder.Append(c);
			}
			else
			{
				stringBuilder.Append('_');
			}
		}
		string text = stringBuilder.ToString().Trim('_');
		return string.IsNullOrEmpty(text) ? "copy" : text;
	}

    public void ExpandFace(BlockFacing facing, int delta)
    {
        if (IsSaving || State != CopyModeState.Selected || CornerA == null || CornerB == null || facing == null || delta == 0)
        {
            return;
        }
        int axis;
        int sign;
        if (facing == BlockFacing.EAST) { axis = 0; sign = 1; }
        else if (facing == BlockFacing.WEST) { axis = 0; sign = -1; }
        else if (facing == BlockFacing.UP) { axis = 1; sign = 1; }
        else if (facing == BlockFacing.DOWN) { axis = 1; sign = -1; }
        else if (facing == BlockFacing.SOUTH) { axis = 2; sign = 1; }
        else if (facing == BlockFacing.NORTH) { axis = 2; sign = -1; }
        else { return; }

        BlockPos far = FarCornerAlongAxis(axis, sign);
        BlockPos near = (far == CornerA) ? CornerB : CornerA;

        int curVal = GetAxis(far, axis);
        int nearVal = GetAxis(near, axis);
        int newVal = curVal + sign * delta;

        // Не даём грани "провалиться" за противоположную — минимум 1 блок толщиной
        newVal = (sign > 0) ? Math.Max(newVal, nearVal) : Math.Min(newVal, nearVal);

        // Наибольшая сторона выделения — как при выборе углов
        newVal = Math.Clamp(newVal, nearVal - (MaxSelectionSide - 1), nearVal + (MaxSelectionSide - 1));

        newVal = ClampAxis(axis, newVal);

        SetAxis(far, axis, newVal);
        UpdateHighlight();
        OnStateChanged?.Invoke();
    }

    private BlockPos FarCornerAlongAxis(int axis, int sign)
    {
        int a = GetAxis(CornerA, axis);
        int b = GetAxis(CornerB, axis);
        if (sign > 0)
        {
            return (a >= b) ? CornerA : CornerB;
        }
        return (a <= b) ? CornerA : CornerB;
    }

    private static int GetAxis(BlockPos pos, int axis)
    {
        return axis switch
        {
            0 => pos.X,
            1 => pos.Y,
            _ => pos.Z,
        };
    }

    private static void SetAxis(BlockPos pos, int axis, int value)
    {
        switch (axis)
        {
            case 0: pos.X = value; break;
            case 1: pos.Y = value; break;
            default: pos.Z = value; break;
        }
    }

    private int ClampAxis(int axis, int value)
    {
        int min = axis switch
        {
            0 => WorldMinX,
            1 => WorldMinY,
            _ => WorldMinZ,
        };
        value = Math.Max(value, min);
        try
        {
            int max = axis switch
            {
                0 => capi.World.BlockAccessor.MapSizeX - 1,
                1 => capi.World.BlockAccessor.MapSizeY - 1,
                _ => capi.World.BlockAccessor.MapSizeZ - 1,
            };
            value = Math.Min(value, max);
        }
        catch
        {
        }
        return value;
    }
}
