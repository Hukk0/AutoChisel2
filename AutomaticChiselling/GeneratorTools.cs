using System;

namespace AutomaticChiselling;

/// <summary>Small helpers for generator scripts.</summary>
public static class GeneratorTools
{
	/// <summary>Voxel limit used when the settings can't be read.</summary>
	public const long DefaultVoxelBudget = 24000000L;

	/// <summary>
	/// Current limit of solid voxels in one generated model: the "Max voxels" value from the Mesh import
	/// tab (one setting for imports, generators and pixel art).
	/// </summary>
	public static long VoxelBudget
	{
		get
		{
			try
			{
				return Math.Max(1000L, ModSettings.Instance.MaxImportVoxels);
			}
			catch
			{
				return DefaultVoxelBudget;
			}
		}
	}

	/// <summary>
	/// Throws a readable (translated) error when a shape would be too heavy. The message is shown
	/// in the generator panel instead of the preview. budget &lt;= 0 uses <see cref="VoxelBudget"/>.
	/// </summary>
	public static void CheckVoxelBudget(long solidVoxels, long budget = 0L)
	{
		if (budget <= 0)
		{
			budget = VoxelBudget;
		}
		if (solidVoxels > budget)
		{
			if (budget == VoxelBudget) MemoryBudget.NoteVoxels(solidVoxels);
			throw new InvalidOperationException(string.Format(Lang.L("Too many voxels: {0:N0} (limit {1:N0}). Make it hollow or smaller, or raise \"Max voxels\" in the Settings tab.", "Слишком много вокселей: {0:N0} (лимит {1:N0}). Сделайте полым или меньше, либо поднимите «Макс. вокселей» во вкладке «Настройки»."), solidVoxels, budget));
		}
	}

	/// <summary>
	/// Number of voxels <see cref="GeneratedShape.FillRows"/> would fill with the same arguments (on all cores),
	/// for <see cref="CheckVoxelBudget"/>.
	/// </summary>
	public static long CountRows(int x0, int y0, int x1, int y1, GeneratedShape.RowFiller rows)
	{
		long total = 0;
		if (x1 > x0 && y1 > y0)
		{
			ParallelGrid.ForRanges(x1 - x0, (int)Math.Max(1, 4096L / (y1 - y0)), delegate (int from, int to)
			{
				long count = 0;
				RowRuns row = new RowRuns();
				for (int x = x0 + from; x < x0 + to; x++)
				{
					ModelMemoryWatch.Check();
					for (int y = y0; y < y1; y++)
					{
						row.Count = 0;
						rows(x, y, row);
						for (int i = 0; i < row.Count; i++)
						{
							count += row.To[i] - row.From[i];
						}
					}
				}
				System.Threading.Interlocked.Add(ref total, count);
			});
		}
		return total;
	}

	/// <summary>
	/// Throws a readable (translated) error when a shape of about this many 16³ cells would not fit into the free
	/// memory. Call it before drawing a model whose size the player can set to hundreds of blocks.
	/// </summary>
	public static void CheckMemory(double cells)
	{
		// the shape itself, its packed copy and the block data made from it
		CheckBytes(cells * 6000);
	}

	/// <summary>
	/// Throws a readable (translated) error when this many more bytes fit neither into the free memory nor into the
	/// page file behind it. Without it the computer hangs for a long time, and the game with it, before anything fails.
	/// </summary>
	/// <param name="preview">What the preview takes on top: only told to the player, a model is not refused for it.</param>
	internal static void CheckBytes(double need, double preview = 0)
	{
		if (preview > 0) MemoryBudget.NoteNeed(need + preview);
		if (need < MemoryBudget.WorthTelling)
		{
			return;
		}
		MemoryBudget.State state = MemoryBudget.Now();
		if (need <= state.Fast)
		{
			MemoryBudget.NoteNeed(need, state);
			return;
		}
		if (MemoryBudget.Swapping && FitsEstimateOrMonitored(need, state))
		{
			return; // (looked into already; a collection goes through all the memory, the part in the page file too)
		}
		GC.Collect(); // the last big model may still take its place
		state = MemoryBudget.Now();
		MemoryBudget.NoteNeed(need, state);
		if (need <= state.Fast)
		{
			return;
		}
		if (FitsEstimateOrMonitored(need, state))
		{
			MemoryBudget.NoteSwapping();
			return;
		}
		throw new InvalidOperationException(string.Format(state.PageFile
			? Lang.L("Not enough free memory for a model of this size: about {0:0.#} GB is needed, {1:0.#} GB is free together with the page file. Make it smaller.", "Для модели такого размера не хватит свободной памяти: нужно около {0:0.#} ГБ, свободно {1:0.#} ГБ вместе с файлом подкачки. Сделайте её меньше.")
			: Lang.L("Not enough free memory for a model of this size: about {0:0.#} GB is needed, {1:0.#} GB is free. Make it smaller.", "Для модели такого размера не хватит свободной памяти: нужно около {0:0.#} ГБ, свободно {1:0.#} ГБ. Сделайте её меньше."), need / (1 << 30), state.All / (1 << 30)));
	}

	internal static bool FitsEstimateOrMonitored(double need, MemoryBudget.State state)
	{
		if (!double.IsFinite(need) || need > long.MaxValue) return false;
		if (state.SystemManaged && ModelMemoryWatch.Current is { } watch)
		{
			watch.Checkpoint();
			if (state.CurrentCommitFree < need + (1L << 30)) watch.Prepare(need);
			return true;
		}
		return need <= state.All;
	}

	/// <summary>
	/// For a script that paints voxel by voxel nobody knows beforehand how much it will take. Called now and then
	/// while the shape grows: stops it when the computer is about to run out of memory.
	/// </summary>
	internal static void CheckGrowing()
	{
		MemoryBudget.State state = MemoryBudget.Now();
		double little = state.Ram * 0.05;
		if (state.SystemManaged && ModelMemoryWatch.Current != null)
		{
			ModelMemoryWatch.Check();
			if (state.RamFree < little) MemoryBudget.NoteSwapping();
			return;
		}
		if (state.RamFree >= little && state.All >= little)
		{
			return;
		}
		if (MemoryBudget.Swapping && state.All >= little)
		{
			return;
		}
		GC.Collect();
		state = MemoryBudget.Now();
		if (state.RamFree >= little && state.All >= little)
		{
			return;
		}
		if (state.All < little)
		{
			throw new InvalidOperationException(Lang.L("The memory of the computer is almost full: the model is too big for it. Make it smaller.", "Память компьютера почти заполнена: модель для него слишком большая. Сделайте её меньше."));
		}
		MemoryBudget.NoteSwapping();
	}

	/// <summary>The text is a voxel-limit message (the UI then offers a link to the setting).</summary>
	public static bool MentionsVoxelLimit(string text)
	{
		return !string.IsNullOrEmpty(text) && text.Contains(Lang.T("Max voxels"));
	}

	/// <summary>
	/// For big models kept as 16³ cells (null = empty cell; cell (x * ny + y) * nz + z, voxel (x * 16 + y) * 16 + z):
	/// fills every empty voxel the outside air can't reach. Cells that were empty get the shared <see cref="FullCell"/>.
	/// Returns the number of voxels filled.
	/// </summary>
	public static long FillInterior(byte[][] cells, int nx, int ny, int nz, byte colorIndex)
	{
		return CellFlood.Fill(cells, nx, ny, nz, colorIndex);
	}

	/// <summary>A ready 16³ cell of one colour. It is shared by every such cell of every model: never write into it.</summary>
	public static byte[] FullCell(byte colorIndex)
	{
		return CellFlood.Full(colorIndex);
	}

	public static int Clamp(int v, int lo, int hi)
	{
		return (v < lo) ? lo : ((v > hi) ? hi : v);
	}
}
