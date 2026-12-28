using System;
using System.Collections.Generic;

namespace AutomaticChiselling;

/// <summary>
/// One row of voxels along z while a shape is filled with <see cref="GeneratedShape.FillRows"/>: the stretches
/// of it that are solid.
/// </summary>
public sealed class RowRuns
{
	internal int[] From = new int[4];

	internal int[] To = new int[4];

	internal byte[] Colour = new byte[4];

	internal int Count;

	/// <summary>
	/// Voxels z0 .. z1 - 1 of this row get palette index <paramref name="colorIndex"/> (0 empties them again).
	/// Where stretches overlap the later one wins.
	/// </summary>
	public void Add(int z0, int z1, byte colorIndex = 1)
	{
		if (z1 <= z0)
		{
			return;
		}
		if (Count > 0 && z0 < To[Count - 1])
		{
			Cut(z0, z1);
		}
		if (colorIndex == 0)
		{
			return;
		}
		int at = Count;
		while (at > 0 && From[at - 1] >= z1)
		{
			at--;
		}
		Insert(at, z0, z1, colorIndex);
	}

	/// <summary>Takes [z0, z1) out of the stretches there are.</summary>
	private void Cut(int z0, int z1)
	{
		for (int i = Count - 1; i >= 0; i--)
		{
			if (To[i] <= z0 || From[i] >= z1)
			{
				continue;
			}
			int from = From[i], to = To[i];
			byte colour = Colour[i];
			Array.Copy(From, i + 1, From, i, Count - i - 1);
			Array.Copy(To, i + 1, To, i, Count - i - 1);
			Array.Copy(Colour, i + 1, Colour, i, Count - i - 1);
			Count--;
			if (to > z1)
			{
				Insert(i, z1, to, colour);
			}
			if (from < z0)
			{
				Insert(i, from, z0, colour);
			}
		}
	}

	private void Insert(int at, int z0, int z1, byte colour)
	{
		if (Count == From.Length)
		{
			Array.Resize(ref From, Count * 2);
			Array.Resize(ref To, Count * 2);
			Array.Resize(ref Colour, Count * 2);
		}
		if (at < Count)
		{
			Array.Copy(From, at, From, at + 1, Count - at);
			Array.Copy(To, at, To, at + 1, Count - at);
			Array.Copy(Colour, at, Colour, at + 1, Count - at);
		}
		From[at] = z0;
		To[at] = z1;
		Colour[at] = colour;
		Count++;
	}
}

/// <summary>
/// Result of a generator. Three ways to describe voxels, which can be combined:
///  1. <see cref="Voxels"/> — one dense canvas (classic, fine up to a few hundred voxels per side).
///  2. <see cref="AddPart"/> — extra dense pieces ("nodes") placed at any offset, so a model can be
///     assembled from several neighbouring volumes without one giant array.
///  3. <see cref="Set"/> — sparse painting at any coordinate; memory is only used where voxels exist.
///     <see cref="FillRows"/> and <see cref="FillBox"/> do the same for many voxels at once. FillRows is the one
///     for big models: it runs on all cores, and the solid inside of the model takes no memory.
/// Later sources overwrite earlier ones: canvas, then parts in the order added, then Set() calls.
/// Index 0 is empty, 1..255 are palette indices.
/// </summary>
public class GeneratedShape
{
	public class ShapePart
	{
		public byte[,,] Voxels;

		public int X;

		public int Y;

		public int Z;
	}

	public delegate void VoxelVisitor(int x, int y, int z, byte colorIndex);

	private const int CellBits = 4;

	private const int CellSize = 16;

	private const int CellMask = 15;

	public byte[,,] Voxels;

	public byte[][] Palette;

	/// <summary>Optional block code per palette index; saved with the model as its materials.</summary>
	public Dictionary<byte, string> Materials;

	/// <summary>Save on the block grid: empty margins down to the 16-voxel grid around the voxels are kept.</summary>
	public bool BlockAligned;

	/// <summary>Optional flat preview (0xAARRGGBB, row 0 = top) shown instead of the 3D view.</summary>
	public uint[] PreviewImage;

	public int PreviewW;

	public int PreviewH;

	public List<ShapePart> Parts;

	private Dictionary<long, byte[]> sparseCells;

	/// <summary>
	/// The big solid part of a shape, or the whole of it once it was turned into a model: cells the way a model
	/// keeps them (a row of full cells is one entry). Never changed in place. A cell that is also in
	/// <see cref="sparseCells"/> was painted over since: the one there counts, all of it.
	/// </summary>
	private SourceVoxels solid;

	private SolidIndex solidIndex;

	/// <summary>A box of at least this many cells, painted first, goes into <see cref="solid"/>.</summary>
	internal static long SolidBoxCells = 4096;

	private bool NothingPainted => solid == null && (sparseCells == null || sparseCells.Count == 0);

	private bool OnlyPainted => (Voxels == null || Voxels.Length == 0) && (Parts == null || Parts.Count == 0);

	public bool HasDenseOnly => (Parts == null || Parts.Count == 0) && NothingPainted;

	public bool IsEmpty
	{
		get
		{
			if (Voxels != null && Voxels.Length > 0)
			{
				return false;
			}
			if (Parts != null)
			{
				foreach (ShapePart part in Parts)
				{
					if (part?.Voxels != null && part.Voxels.Length > 0)
					{
						return false;
					}
				}
			}
			return NothingPainted;
		}
	}

	public static GeneratedShape Mono(bool[,,] voxels, byte r = 180, byte g = 180, byte b = 180)
	{
		if (voxels == null)
		{
			return null;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		GeneratedShape generatedShape = new GeneratedShape();
		generatedShape.Voxels = new byte[length, length2, length3];
		generatedShape.Palette = new byte[256][];
		generatedShape.Palette[1] = new byte[4] { r, g, b, 255 };
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					if (voxels[i, j, k])
					{
						generatedShape.Voxels[i, j, k] = 1;
					}
				}
			}
		}
		return generatedShape;
	}

	public static GeneratedShape Empty(int sx, int sy, int sz)
	{
		GeneratedShape generatedShape = new GeneratedShape();
		generatedShape.Voxels = new byte[sx, sy, sz];
		generatedShape.Palette = new byte[256][];
		return generatedShape;
	}

	/// <summary>A shape without a fixed canvas: paint it with Set() or AddPart(), any size.</summary>
	public static GeneratedShape Sparse()
	{
		return new GeneratedShape
		{
			Palette = new byte[256][]
		};
	}

	/// <summary>Adds a dense piece whose voxel [0,0,0] lands at (x, y, z) of the model.</summary>
	public ShapePart AddPart(byte[,,] voxels, int x, int y, int z)
	{
		if (voxels == null)
		{
			return null;
		}
		if (Parts == null)
		{
			Parts = new List<ShapePart>();
		}
		ShapePart shapePart = new ShapePart
		{
			Voxels = voxels,
			X = x,
			Y = y,
			Z = z
		};
		Parts.Add(shapePart);
		return shapePart;
	}

	/// <summary>Finds a cell of <see cref="solid"/>.</summary>
	internal sealed class SolidIndex
	{
		private readonly SourceVoxels.Cell[] cells;

		private readonly Dictionary<long, int> firstOfColumn = new Dictionary<long, int>();

		public SolidIndex(SourceVoxels.Cell[] cells)
		{
			this.cells = cells;
			for (int i = 0; i < cells.Length; i++)
			{
				if (i == 0 || cells[i].Y != cells[i - 1].Y || cells[i].X != cells[i - 1].X)
				{
					firstOfColumn.Add(CellKey(cells[i].X, cells[i].Y, 0), i);
				}
			}
		}

		public SourceVoxels.Cell Find(int cx, int cy, int cz)
		{
			if (!firstOfColumn.TryGetValue(CellKey(cx, cy, 0), out int lo))
			{
				return null;
			}
			// The last cell of the column that starts at or before cz.
			int step = 1;
			while (Before(lo + step, cx, cy, cz))
			{
				lo += step;
				step *= 2;
			}
			for (; step > 0; step /= 2)
			{
				if (Before(lo + step, cx, cy, cz))
				{
					lo += step;
				}
			}
			SourceVoxels.Cell c = cells[lo];
			return (c.Z <= cz && cz < c.Z + c.Run) ? c : null;
		}

		private bool Before(int i, int cx, int cy, int cz)
		{
			return i < cells.Length && cells[i].X == cx && cells[i].Y == cy && cells[i].Z <= cz;
		}
	}

	private SourceVoxels.Cell FindSolid(int cx, int cy, int cz)
	{
		if (solid == null)
		{
			return null;
		}
		return (solidIndex ??= new SolidIndex(solid.Cells)).Find(cx, cy, cz);
	}

	/// <summary>Stands for a cell that was emptied; shared, never written.</summary>
	private static readonly byte[] EmptyCell = new byte[4096];

	private int newCells;

	/// <summary>The bytes of a painted cell, ready to be changed; null when there is none (and create is false).</summary>
	private byte[] CellForWriting(int cx, int cy, int cz, bool create)
	{
		sparseCells ??= new Dictionary<long, byte[]>();
		long key = CellKey(cx, cy, cz);
		if (sparseCells.TryGetValue(key, out byte[] value))
		{
			if (ReferenceEquals(value, EmptyCell) || CellFlood.IsShared(value))
			{
				value = (byte[])value.Clone();
				sparseCells[key] = value;
			}
			return value;
		}
		SourceVoxels.Cell c = FindSolid(cx, cy, cz);
		if (c == null && !create)
		{
			return null;
		}
		if ((newCells & 255) == 0) ModelMemoryWatch.Check();
		value = new byte[4096];
		if ((++newCells & 0x7FFF) == 0 && newCells >= 1 << 17)
		{
			GeneratorTools.CheckGrowing(); // (from half a gigabyte on, every 130 MB)
		}
		if (c != null)
		{
			SourceVoxels.CopyTo(c, value);
		}
		sparseCells[key] = value;
		return value;
	}

	/// <summary>Paints one voxel at any coordinate (negative allowed). 0 erases a sparse voxel.</summary>
	public void Set(int x, int y, int z, byte colorIndex)
	{
		byte[] value = CellForWriting(x >> CellBits, y >> CellBits, z >> CellBits, colorIndex != 0);
		if (value != null)
		{
			value[((x & CellMask) * CellSize + (y & CellMask)) * CellSize + (z & CellMask)] = colorIndex;
		}
	}

	/// <summary>
	/// Puts a whole 16³ cell at once (cell coordinates, voxel index (x * 16 + y) * 16 + z).
	/// The array is used as-is, not copied. Much faster than 4096 Set() calls.
	/// </summary>
	public void SetCell(int cx, int cy, int cz, byte[] cell)
	{
		if (cell == null || cell.Length != 4096)
		{
			throw new ArgumentException("cell must be byte[4096]");
		}
		if (sparseCells == null)
		{
			sparseCells = new Dictionary<long, byte[]>();
		}
		if ((sparseCells.Count & 255) == 0) ModelMemoryWatch.Check();
		sparseCells[CellKey(cx, cy, cz)] = cell;
	}

	/// <summary>Fills an axis-aligned box (inclusive min, exclusive max) with one palette index.</summary>
	public void FillBox(int x0, int y0, int z0, int x1, int y1, int z1, byte colorIndex)
	{
		if (x1 <= x0 || y1 <= y0 || z1 <= z0)
		{
			return;
		}
		if (colorIndex != 0 && NothingPainted && (double)(x1 - x0) * (y1 - y0) * (z1 - z0) >= 4096.0 * SolidBoxCells)
		{
			FillRows(x0, y0, x1, y1, delegate (int _, int _, RowRuns row)
			{
				row.Add(z0, z1, colorIndex);
			});
			return;
		}
		sparseCells ??= new Dictionary<long, byte[]>();
		// Walk cell by cell so each 16³ cell is looked up once, not once per voxel.
		for (int cx = x0 >> CellBits; cx <= x1 - 1 >> CellBits; cx++)
		{
			if ((cx & 63) == 0 && x1 - x0 >= 1024) ModelMemoryWatch.Check();
			int ax = Math.Max(x0, cx << CellBits);
			int bx = Math.Min(x1, cx + 1 << CellBits);
			for (int cy = y0 >> CellBits; cy <= y1 - 1 >> CellBits; cy++)
			{
				int ay = Math.Max(y0, cy << CellBits);
				int by = Math.Min(y1, cy + 1 << CellBits);
				for (int cz = z0 >> CellBits; cz <= z1 - 1 >> CellBits; cz++)
				{
					int az = Math.Max(z0, cz << CellBits);
					int bz = Math.Min(z1, cz + 1 << CellBits);
					if (bx - ax == CellSize && by - ay == CellSize && bz - az == CellSize)
					{
						// The whole cell: all such cells of a model share one array.
						long key = CellKey(cx, cy, cz);
						if (colorIndex != 0)
						{
							sparseCells[key] = CellFlood.Full(colorIndex);
						}
						else if (sparseCells.ContainsKey(key) || FindSolid(cx, cy, cz) != null)
						{
							sparseCells[key] = EmptyCell;
						}
						continue;
					}
					byte[] value = CellForWriting(cx, cy, cz, colorIndex != 0);
					if (value == null)
					{
						continue;
					}
					for (int x = ax; x < bx; x++)
					{
						int at = ((x & CellMask) * CellSize + (ay & CellMask)) * CellSize + (az & CellMask);
						for (int y = ay; y < by; y++, at += CellSize)
						{
							value.AsSpan(at, bz - az).Fill(colorIndex);
						}
					}
					// Filled up piece by piece (usually in rows or columns, so the last corner comes last).
					if (colorIndex != 0 && value[4095] == colorIndex && value[0] == colorIndex && (bx & by & bz & CellMask) == 0
						&& (bx - 1 & by - 1 & bz - 1 & CellMask) == CellMask && value.AsSpan().IndexOfAnyExcept(colorIndex) < 0)
					{
						sparseCells[CellKey(cx, cy, cz)] = CellFlood.Full(colorIndex);
					}
				}
			}
		}
	}

	/// <summary>Adds the solid stretches of the voxel row (x, y, all z) to <paramref name="row"/>.</summary>
	public delegate void RowFiller(int x, int y, RowRuns row);

	/// <summary>
	/// Fills the model row by row: <paramref name="rows"/> is called once for every x in [x0, x1) and y in
	/// [y0, y1) and says which stretches of that row along z are solid. It is called from many threads at once
	/// and in no particular order, so it must only read what it shares with other rows.
	/// This is the way to make big models: the result never exists voxel by voxel, only the cells on the
	/// surface of the model take memory.
	/// </summary>
	public void FillRows(int x0, int y0, int x1, int y1, RowFiller rows)
	{
		if (x1 <= x0 || y1 <= y0)
		{
			return;
		}
		SourceVoxels made = RowCells.Make(x0, y0, x1, y1, rows);
		if (made.Count == 0)
		{
			return;
		}
		if (NothingPainted)
		{
			solid = made;
			solidIndex = null;
			return;
		}
		// Something is painted already: over it, cell by cell.
		Span<ushort> idx = stackalloc ushort[4096];
		Span<byte> col = stackalloc byte[4096];
		foreach (SourceVoxels.Cell c in made.Cells)
		{
			if (SourceVoxels.IsUniformFull(c))
			{
				sparseCells ??= new Dictionary<long, byte[]>();
				for (int i = 0; i < c.Run; i++)
				{
					sparseCells[CellKey(c.X, c.Y, c.Z + i)] = CellFlood.Full(c.Col[0]);
				}
				continue;
			}
			byte[] value = CellForWriting(c.X, c.Y, c.Z, create: true);
			int n = SourceVoxels.Expand(c, idx, col);
			for (int k = 0; k < n; k++)
			{
				value[idx[k]] = col[k];
			}
		}
	}

	/// <summary>Number of solid voxels after all layers are merged.</summary>
	public long CountSolid()
	{
		long count = 0L;
		if (HasDenseOnly)
		{
			if (Voxels != null)
			{
				foreach (byte voxel in Voxels)
				{
					if (voxel != 0)
					{
						count++;
					}
				}
			}
			return count;
		}
		if (OnlyPainted && solid != null)
		{
			return ToSource(keep: false).Count;
		}
		foreach (byte[] value in BuildMergedCells().Values)
		{
			// (a big model is mostly the shared cells of its inside)
			bool full = value[0] != 0 && ReferenceEquals(value, CellFlood.Full(value[0]));
			count += full ? 4096 : 4096 - value.AsSpan().Count((byte)0);
		}
		return count;
	}

	/// <summary>Reads the voxel that wins at (x, y, z) after all layers are applied.</summary>
	public byte Get(int x, int y, int z)
	{
		int li = ((x & CellMask) * CellSize + (y & CellMask)) * CellSize + (z & CellMask);
		if (sparseCells != null && sparseCells.TryGetValue(CellKey(x >> CellBits, y >> CellBits, z >> CellBits), out var value))
		{
			byte b = value[li];
			if (b != 0)
			{
				return b;
			}
		}
		else if (solid != null)
		{
			SourceVoxels.Cell c = FindSolid(x >> CellBits, y >> CellBits, z >> CellBits);
			byte b = (c == null) ? (byte)0 : SourceVoxels.ColourAt(c, li);
			if (b != 0)
			{
				return b;
			}
		}
		if (Parts != null)
		{
			for (int num = Parts.Count - 1; num >= 0; num--)
			{
				ShapePart shapePart = Parts[num];
				byte[,,] voxels = shapePart?.Voxels;
				if (voxels != null)
				{
					int num2 = x - shapePart.X;
					int num3 = y - shapePart.Y;
					int num4 = z - shapePart.Z;
					if (num2 >= 0 && num3 >= 0 && num4 >= 0 && num2 < voxels.GetLength(0) && num3 < voxels.GetLength(1) && num4 < voxels.GetLength(2))
					{
						byte b2 = voxels[num2, num3, num4];
						if (b2 != 0)
						{
							return b2;
						}
					}
				}
			}
		}
		if (Voxels != null && x >= 0 && y >= 0 && z >= 0 && x < Voxels.GetLength(0) && y < Voxels.GetLength(1) && z < Voxels.GetLength(2))
		{
			return Voxels[x, y, z];
		}
		return 0;
	}

	/// <summary>
	/// Visits every solid voxel exactly once with its final colour.
	/// Dense-only shapes are streamed straight from the array; layered shapes are merged first.
	/// </summary>
	public void Visit(VoxelVisitor visitor)
	{
		if (HasDenseOnly)
		{
			VisitDense(Voxels, 0, 0, 0, visitor);
			return;
		}
		ushort[] idx = new ushort[4096];
		byte[] col = new byte[4096];
		foreach (SourceVoxels.Cell c in ToSource(keep: false).Cells)
		{
			int n = SourceVoxels.Expand(c, idx, col);
			for (int run = 0; run < c.Run; run++)
			{
				int bx = c.X << CellBits, by = c.Y << CellBits, bz = c.Z + run << CellBits;
				for (int k = 0; k < n; k++)
				{
					int li = idx[k];
					visitor(bx + (li >> 8), by + ((li >> 4) & CellMask), bz + (li & CellMask), col[k]);
				}
			}
		}
	}

	/// <summary>Bounding box of the solid voxels. Returns false when the shape is empty.</summary>
	public bool TryGetBounds(out int minX, out int minY, out int minZ, out int maxX, out int maxY, out int maxZ)
	{
		if (!HasDenseOnly)
		{
			return ToSource(keep: false).GetBounds(out minX, out minY, out minZ, out maxX, out maxY, out maxZ);
		}
		int a = int.MaxValue;
		int b = int.MaxValue;
		int c = int.MaxValue;
		int d = int.MinValue;
		int e = int.MinValue;
		int f = int.MinValue;
		Visit(delegate (int x, int y, int z, byte _)
		{
			if (x < a)
			{
				a = x;
			}
			if (y < b)
			{
				b = y;
			}
			if (z < c)
			{
				c = z;
			}
			if (x > d)
			{
				d = x;
			}
			if (y > e)
			{
				e = y;
			}
			if (z > f)
			{
				f = z;
			}
		});
		minX = a;
		minY = b;
		minZ = c;
		maxX = d;
		maxY = e;
		maxZ = f;
		return d != int.MinValue;
	}

	private static void VisitDense(byte[,,] voxels, int ox, int oy, int oz, VoxelVisitor visitor)
	{
		if (voxels == null)
		{
			return;
		}
		int length = voxels.GetLength(0);
		int length2 = voxels.GetLength(1);
		int length3 = voxels.GetLength(2);
		for (int i = 0; i < length; i++)
		{
			for (int j = 0; j < length2; j++)
			{
				for (int k = 0; k < length3; k++)
				{
					byte b = voxels[i, j, k];
					if (b != 0)
					{
						visitor(ox + i, oy + j, oz + k, b);
					}
				}
			}
		}
	}

	/// <summary>Makes these cells the whole shape (nothing may be painted on it yet).</summary>
	internal void SetSource(SourceVoxels source)
	{
		Voxels = null;
		sparseCells = null;
		solid = source;
		solidIndex = null;
	}

	/// <summary>
	/// The voxels of the shape, all layers merged, as a model keeps them. With <paramref name="keep"/> the shape
	/// itself holds on to this form from then on instead of the cells as they were painted: the same voxels, but a
	/// fraction of the memory, and the next call costs nothing. For a shape that is finished.
	/// </summary>
	internal SourceVoxels ToSource(bool keep, Action<float> progress = null)
	{
		lock (Lock)
		{
			if (!OnlyPainted)
			{
				List<(int, int, int, byte[])> all = new List<(int, int, int, byte[])>();
				foreach (KeyValuePair<long, byte[]> item in BuildMergedCells())
				{
					DecodeCellKey(item.Key, out var cx, out var cy, out var cz);
					all.Add((cx, cy, cz, item.Value));
				}
				return SourceVoxels.FromCells(all, progress);
			}
			SourceVoxels result;
			if (sparseCells == null || sparseCells.Count == 0)
			{
				result = solid ?? new SourceVoxels();
			}
			else
			{
				result = MergePainted(progress);
				if (keep)
				{
					solid = result;
					solidIndex = null;
					sparseCells = null;
				}
			}
			// (an object of its own: a model may put other colours into its source)
			return new SourceVoxels { Cells = result.Cells, Count = result.Count };
		}
	}

	private readonly object Lock = new object();

	/// <summary><see cref="solid"/> with the painted cells in place of its own.</summary>
	private SourceVoxels MergePainted(Action<float> progress)
	{
		long[] keys = new long[sparseCells.Count];
		byte[][] data = new byte[keys.Length][];
		sparseCells.Keys.CopyTo(keys, 0);
		sparseCells.Values.CopyTo(data, 0);
		Array.Sort(keys, data);
		SourceVoxels.Cell[] painted = new SourceVoxels.Cell[keys.Length];
		int done = 0;
		ParallelGrid.ForRanges(keys.Length, 256, delegate (int from, int to)
		{
			for (int i = from; i < to; i++)
			{
				DecodeCellKey(keys[i], out var cx, out var cy, out var cz);
				painted[i] = SourceVoxels.FromBytes(cx, cy, cz, data[i]);
			}
			progress?.Invoke((float)System.Threading.Interlocked.Add(ref done, to - from) / keys.Length);
		});
		List<SourceVoxels.Cell> list = new List<SourceVoxels.Cell>(painted.Length + (solid?.Cells.Length ?? 0));
		long count = 0;
		void Add(SourceVoxels.Cell c)
		{
			if (c != null)
			{
				list.Add(c);
				count += (long)c.Count * c.Run;
			}
		}
		int p = 0;
		if (solid != null)
		{
			foreach (SourceVoxels.Cell c in solid.Cells)
			{
				long first = CellKey(c.X, c.Y, c.Z);
				for (; p < keys.Length && keys[p] < first; p++)
				{
					Add(painted[p]);
				}
				int z = 0; // cells of the run that are done
				for (; p < keys.Length && keys[p] < first + c.Run; p++)
				{
					int at = (int)(keys[p] - first);
					if (at > z)
					{
						Add(SourceVoxels.NewUniform(c.X, c.Y, c.Z + z, c.Col[0], at - z));
					}
					Add(painted[p]);
					z = at + 1;
				}
				if (z == 0)
				{
					Add(c);
				}
				else if (z < c.Run)
				{
					Add(SourceVoxels.NewUniform(c.X, c.Y, c.Z + z, c.Col[0], c.Run - z));
				}
			}
		}
		for (; p < keys.Length; p++)
		{
			Add(painted[p]);
		}
		return new SourceVoxels { Cells = SourceVoxels.MergeRuns(list.ToArray()), Count = count };
	}

	private Dictionary<long, byte[]> BuildMergedCells()
	{
		if (OnlyPainted && solid == null && sparseCells != null)
		{
			// Sparse-only shape: the painted cells already are the final result.
			return sparseCells;
		}
		Dictionary<long, byte[]> cells = new Dictionary<long, byte[]>();
		long lastKey = long.MinValue;
		byte[] lastCell = null;
		VoxelVisitor visitor = delegate (int x, int y, int z, byte color)
		{
			long num = CellKey(x >> CellBits, y >> CellBits, z >> CellBits);
			if (num != lastKey)
			{
				if (!cells.TryGetValue(num, out lastCell))
				{
					lastCell = new byte[4096];
					cells[num] = lastCell;
				}
				lastKey = num;
			}
			lastCell[((x & CellMask) * CellSize + (y & CellMask)) * CellSize + (z & CellMask)] = color;
		};
		VisitDense(Voxels, 0, 0, 0, visitor);
		if (Parts != null)
		{
			foreach (ShapePart part in Parts)
			{
				if (part != null)
				{
					VisitDense(part.Voxels, part.X, part.Y, part.Z, visitor);
				}
			}
		}
		if (solid != null)
		{
			Span<ushort> idx = stackalloc ushort[4096];
			Span<byte> col = stackalloc byte[4096];
			foreach (SourceVoxels.Cell c in solid.Cells)
			{
				int n = SourceVoxels.Expand(c, idx, col);
				for (int run = 0; run < c.Run; run++)
				{
					long key = CellKey(c.X, c.Y, c.Z + run);
					if (sparseCells != null && sparseCells.ContainsKey(key))
					{
						continue;
					}
					if (n == 4096 && SourceVoxels.IsUniformFull(c))
					{
						cells[key] = CellFlood.Full(c.Col[0]);
						continue;
					}
					if (!cells.TryGetValue(key, out byte[] into))
					{
						cells[key] = into = new byte[4096];
					}
					for (int k = 0; k < n; k++)
					{
						into[idx[k]] = col[k];
					}
				}
			}
		}
		if (sparseCells != null)
		{
			foreach (KeyValuePair<long, byte[]> sparseCell in sparseCells)
			{
				if (!cells.TryGetValue(sparseCell.Key, out var value))
				{
					cells[sparseCell.Key] = sparseCell.Value;
					continue;
				}
				byte[] value2 = sparseCell.Value;
				for (int i = 0; i < value2.Length; i++)
				{
					if (value2[i] != 0)
					{
						value[i] = value2[i];
					}
				}
			}
		}
		return cells;
	}

	private const int KeyBias = 1 << 20;

	private static long CellKey(int cx, int cy, int cz)
	{
		return ((long)(cx + KeyBias) << 42) | ((long)(cy + KeyBias) << 21) | (uint)(cz + KeyBias);
	}

	private static void DecodeCellKey(long key, out int cx, out int cy, out int cz)
	{
		cx = (int)((key >> 42) & 0x1FFFFF) - KeyBias;
		cy = (int)((key >> 21) & 0x1FFFFF) - KeyBias;
		cz = (int)(key & 0x1FFFFF) - KeyBias;
	}
}
