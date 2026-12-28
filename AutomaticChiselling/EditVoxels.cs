using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace AutomaticChiselling;

/// <summary>Marked voxels, 64 words of bits per 16³ cell. Never changed once made: an operation makes a new one.</summary>
internal sealed class EditSelection
{
	/// <summary>All 4096 voxels of a cell; shared, never written.</summary>
	public static readonly ulong[] All = MakeAll();

	public readonly Dictionary<long, ulong[]> Cells;

	public readonly long Count;

	private static ulong[] MakeAll()
	{
		ulong[] a = new ulong[64];
		Array.Fill(a, ulong.MaxValue);
		return a;
	}

	public EditSelection(Dictionary<long, ulong[]> cells)
	{
		Cells = cells;
		foreach (ulong[] bits in cells.Values)
		{
			Count += CountOf(bits);
		}
	}

	public static int CountOf(ulong[] bits)
	{
		if (bits == All)
		{
			return 4096;
		}
		int n = 0;
		foreach (ulong w in bits)
		{
			n += BitOperations.PopCount(w);
		}
		return n;
	}

	public bool Has(int x, int y, int z)
	{
		return Cells.TryGetValue(EditVoxels.Key(x >> 4, y >> 4, z >> 4), out ulong[] bits) && Has(bits, EditVoxels.Local(x, y, z));
	}

	public static bool Has(ulong[] bits, int li)
	{
		return (bits[li >> 6] >> (li & 63) & 1) != 0;
	}

	/// <summary>Null and an empty selection are the same thing: nothing is marked.</summary>
	public static EditSelection Of(Dictionary<long, ulong[]> cells)
	{
		EditSelection s = new EditSelection(cells);
		return s.Count == 0 ? null : s;
	}

	/// <summary>This one with <paramref name="other"/> added or taken away.</summary>
	public static EditSelection Join(EditSelection a, EditSelection b, bool remove)
	{
		if (a == null || b == null)
		{
			return (remove || b == null) ? a : b;
		}
		Dictionary<long, ulong[]> cells = new Dictionary<long, ulong[]>(a.Cells);
		foreach (KeyValuePair<long, ulong[]> kv in b.Cells)
		{
			if (!cells.TryGetValue(kv.Key, out ulong[] have))
			{
				if (!remove)
				{
					cells[kv.Key] = kv.Value;
				}
				continue;
			}
			ulong[] bits = new ulong[64];
			ulong any = 0;
			for (int i = 0; i < 64; i++)
			{
				bits[i] = remove ? (have[i] & ~kv.Value[i]) : (have[i] | kv.Value[i]);
				any |= bits[i];
			}
			if (any == 0)
			{
				cells.Remove(kv.Key);
			}
			else
			{
				cells[kv.Key] = bits;
			}
		}
		return Of(cells);
	}
}

/// <summary>Voxels taken out of a model (clipboard, a moved or turned part): full 16³ cells, 0 = empty.</summary>
internal sealed class EditPiece
{
	public readonly Dictionary<long, byte[]> Cells = new Dictionary<long, byte[]>();

	/// <summary>Bounds of the voxels, both ends included. Valid after <see cref="Measure"/>.</summary>
	public int MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

	public long Count;

	public bool IsEmpty => Count == 0;

	public int SizeX => MaxX - MinX + 1;

	public int SizeY => MaxY - MinY + 1;

	public int SizeZ => MaxZ - MinZ + 1;

	/// <summary>Works out bounds and voxel count.</summary>
	public EditPiece Measure()
	{
		EditBounds b = EditBounds.None;
		Count = 0;
		Span<ulong> bits = stackalloc ulong[64];
		foreach (KeyValuePair<long, byte[]> kv in Cells)
		{
			EditVoxels.Unkey(kv.Key, out int cx, out int cy, out int cz);
			Count += b.Add(cx, cy, cz, kv.Value, bits);
		}
		(MinX, MinY, MinZ, MaxX, MaxY, MaxZ) = (b.MinX, b.MinY, b.MinZ, b.MaxX, b.MaxY, b.MaxZ);
		return this;
	}

	public byte Get(int x, int y, int z)
	{
		return Cells.TryGetValue(EditVoxels.Key(x >> 4, y >> 4, z >> 4), out byte[] c) ? c[EditVoxels.Local(x, y, z)] : (byte)0;
	}

	public void Set(int x, int y, int z, byte colour)
	{
		long key = EditVoxels.Key(x >> 4, y >> 4, z >> 4);
		if (!Cells.TryGetValue(key, out byte[] c))
		{
			Cells[key] = c = new byte[4096];
		}
		c[EditVoxels.Local(x, y, z)] = colour;
	}
}

/// <summary>A box of voxels, both ends included; empty while Min is above Max.</summary>
internal struct EditBounds
{
	public int MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

	public static EditBounds None => new EditBounds
	{
		MinX = int.MaxValue, MinY = int.MaxValue, MinZ = int.MaxValue,
		MaxX = int.MinValue, MaxY = int.MinValue, MaxZ = int.MinValue
	};

	public readonly bool IsEmpty => MinX > MaxX;

	public readonly int SizeX => IsEmpty ? 0 : MaxX - MinX + 1;

	public readonly int SizeY => IsEmpty ? 0 : MaxY - MinY + 1;

	public readonly int SizeZ => IsEmpty ? 0 : MaxZ - MinZ + 1;

	public readonly int Min(int axis) => axis == 0 ? MinX : axis == 1 ? MinY : MinZ;

	public readonly int Max(int axis) => axis == 0 ? MaxX : axis == 1 ? MaxY : MaxZ;

	public void Add(int x0, int y0, int z0, int x1, int y1, int z1)
	{
		MinX = Math.Min(MinX, x0);
		MinY = Math.Min(MinY, y0);
		MinZ = Math.Min(MinZ, z0);
		MaxX = Math.Max(MaxX, x1);
		MaxY = Math.Max(MaxY, y1);
		MaxZ = Math.Max(MaxZ, z1);
	}

	public void Add(in EditBounds b)
	{
		if (!b.IsEmpty)
		{
			Add(b.MinX, b.MinY, b.MinZ, b.MaxX, b.MaxY, b.MaxZ);
		}
	}

	/// <summary>Adds the voxels of a cell; returns how many it has. <paramref name="bits"/>: 64 words to work in.</summary>
	public int Add(int cx, int cy, int cz, byte[] cell, Span<ulong> bits)
	{
		if (cell == EditVoxels.Empty)
		{
			return 0;
		}
		int bx = cx << 4, by = cy << 4, bz = cz << 4;
		if (EditVoxels.IsUniform(cell))
		{
			Add(bx, by, bz, bx + 15, by + 15, bz + 15);
			return 4096;
		}
		int n = SourceVoxels.BitsOf(cell, bits);
		if (n == 0)
		{
			return 0;
		}
		int xm = 0, ym = 0, zm = 0;
		for (int w = 0; w < 64; w++)
		{
			ulong word = bits[w];
			if (word == 0)
			{
				continue;
			}
			xm |= 1 << (w >> 2);
			for (int r = 0; r < 4; r++)
			{
				int row = (int)(word >> (r * 16)) & 0xFFFF;
				if (row != 0)
				{
					ym |= 1 << ((w & 3) * 4 + r);
					zm |= row;
				}
			}
		}
		Add(bx + BitOperations.TrailingZeroCount(xm), by + BitOperations.TrailingZeroCount(ym), bz + BitOperations.TrailingZeroCount(zm),
			bx + BitOperations.Log2((uint)xm), by + BitOperations.Log2((uint)ym), bz + BitOperations.Log2((uint)zm));
		return n;
	}
}

/// <summary>
/// The model being edited. The model as it was opened is never written: changed 16³ cells lie over it, so opening
/// costs next to nothing and a change costs only the cells it touches, however big the model is. There is no box
/// the model has to stay in, only <see cref="Limit"/>.
/// Changes are made on one thread at a time; other threads may read meanwhile (they are told to read again).
/// </summary>
internal sealed class EditVoxels
{
	/// <summary>Voxel coordinates stay within ± this.</summary>
	public const int Limit = 30000;

	/// <summary>A cell without voxels; shared, never written.</summary>
	public static readonly byte[] Empty = new byte[4096];

	private const int Bias = 1 << 20;

	/// <summary>One change that can be taken back. Holds the other state of everything it touched, so undoing swaps.</summary>
	private sealed class Step
	{
		public readonly Dictionary<long, byte[]> Cells = new Dictionary<long, byte[]>();

		// A change of the whole model swaps the model itself.
		public bool Whole;

		public SourceVoxels Source;

		public GeneratedShape.SolidIndex Index;

		public ConcurrentDictionary<long, byte[][]> Pages;

		public EditSelection Selection;

		public byte[][] Palette;

		public EditBounds Bounds;

		public long Count;

		public long Bytes;

		/// <summary>Voxels or colours changed, not only the selection.</summary>
		public bool Content;
	}

	private SourceVoxels source;

	private GeneratedShape.SolidIndex index;

	/// <summary>Changed cells, 8³ of them per page; null in a page = as in <see cref="source"/>.</summary>
	private ConcurrentDictionary<long, byte[][]> pages = new ConcurrentDictionary<long, byte[][]>();

	private Step step;

	private readonly List<Step> undo = new List<Step>();

	private readonly List<Step> redo = new List<Step>();

	/// <summary>Memory the steps may hold; the oldest ones are forgotten beyond it.</summary>
	internal static long UndoBytes = 768L << 20;

	/// <summary>Cells changed since the picture last asked.</summary>
	private HashSet<long> changed = new HashSet<long>();

	private bool allChanged = true;

	public EditSelection Selection { get; private set; }

	/// <summary>{ R, G, B, A } per colour index. Replaced as a whole when a colour changes.</summary>
	public byte[][] Palette { get; private set; }

	/// <summary>Bounds of the voxels as of the last finished change.</summary>
	public EditBounds Bounds;

	public long Count { get; private set; }

	/// <summary>Goes up with every change (also undone ones).</summary>
	public int Version { get; private set; }

	public bool CanUndo => undo.Count > 0;

	public bool CanRedo => redo.Count > 0;

	public bool InStep => step != null;

	private object start = new object();

	/// <summary>Stands for the voxels and colours as they are: the same object again after undoing back to them.</summary>
	public object State
	{
		get
		{
			for (int i = undo.Count - 1; i >= 0; i--)
			{
				if (undo[i].Content)
				{
					return undo[i];
				}
			}
			return start;
		}
	}

	public EditVoxels(SourceVoxels source, byte[][] palette)
	{
		this.source = source;
		index = new GeneratedShape.SolidIndex(source.Cells);
		Palette = palette;
		Count = source.Count;
		Bounds = EditBounds.None;
		if (Count > 0 && source.GetBounds(out int x0, out int y0, out int z0, out int x1, out int y1, out int z1))
		{
			Bounds.Add(x0, y0, z0, x1, y1, z1);
		}
	}

	// ------------------------------------------------------------------ cells

	public static long Key(int cx, int cy, int cz)
	{
		return ((long)(cx + Bias) << 42) | ((long)(cy + Bias) << 21) | (uint)(cz + Bias);
	}

	public static void Unkey(long key, out int cx, out int cy, out int cz)
	{
		cx = (int)(key >> 42) - Bias;
		cy = (int)(key >> 21 & 0x1FFFFF) - Bias;
		cz = (int)(key & 0x1FFFFF) - Bias;
	}

	public static int Local(int x, int y, int z)
	{
		return (x & 15) << 8 | (y & 15) << 4 | (z & 15);
	}

	/// <summary>The shared array of a full one-colour cell.</summary>
	public static bool IsUniform(byte[] cell)
	{
		return cell[0] != 0 && cell == SourceVoxels.Uniform(cell[0]);
	}

	private static bool IsShared(byte[] cell)
	{
		return cell == Empty || IsUniform(cell);
	}

	/// <summary>What lies over the opened model here; null = nothing does.</summary>
	private byte[] Over(int cx, int cy, int cz)
	{
		return pages.TryGetValue(Key(cx >> 3, cy >> 3, cz >> 3), out byte[][] page) ? Volatile.Read(ref page[(cx & 7) << 6 | (cy & 7) << 3 | (cz & 7)]) : null;
	}

	/// <summary>
	/// A cell without unpacking it: its bytes (<see cref="Empty"/> when it has none), or null and
	/// <paramref name="packed"/> for a cell of the opened model.
	/// </summary>
	public byte[] Peek(int cx, int cy, int cz, out SourceVoxels.Cell packed)
	{
		packed = null;
		byte[] over = Over(cx, cy, cz);
		if (over != null)
		{
			return over;
		}
		SourceVoxels.Cell c = index.Find(cx, cy, cz);
		if (c == null || c.Count == 0)
		{
			return Empty;
		}
		if (SourceVoxels.IsUniformFull(c))
		{
			return SourceVoxels.Uniform(c.Col[0]);
		}
		packed = c;
		return null;
	}

	/// <summary>The bytes of a cell, not to be written.</summary>
	public byte[] Read(int cx, int cy, int cz)
	{
		byte[] cell = Peek(cx, cy, cz, out SourceVoxels.Cell packed);
		if (cell == null)
		{
			cell = new byte[4096];
			SourceVoxels.CopyTo(packed, cell);
		}
		return cell;
	}

	public byte Get(int x, int y, int z)
	{
		byte[] cell = Peek(x >> 4, y >> 4, z >> 4, out SourceVoxels.Cell packed);
		return cell != null ? cell[Local(x, y, z)] : SourceVoxels.ColourAt(packed, Local(x, y, z));
	}

	/// <summary>Every cell with voxels in it, in no particular order.</summary>
	public List<long> CellKeys()
	{
		List<long> keys = new List<long>(source.Cells.Length);
		foreach (SourceVoxels.Cell c in source.Cells)
		{
			if (c.Count == 0)
			{
				continue;
			}
			for (int k = 0; k < c.Run; k++)
			{
				if (pages.IsEmpty || Over(c.X, c.Y, c.Z + k) == null)
				{
					keys.Add(Key(c.X, c.Y, c.Z + k));
				}
			}
		}
		foreach (KeyValuePair<long, byte[][]> kv in pages)
		{
			Unkey(kv.Key, out int px, out int py, out int pz);
			for (int i = 0; i < 512; i++)
			{
				byte[] cell = kv.Value[i];
				if (cell != null && cell != Empty)
				{
					keys.Add(Key(px << 3 | i >> 6, py << 3 | (i >> 3 & 7), pz << 3 | (i & 7)));
				}
			}
		}
		return keys;
	}

	// ------------------------------------------------------------------ changing

	/// <summary>Starts a change; everything until <see cref="End"/> is undone together.</summary>
	public void Begin()
	{
		if (step != null)
		{
			throw new InvalidOperationException("A change is already going on");
		}
		step = new Step { Selection = Selection, Palette = Palette, Bounds = Bounds, Count = Count };
	}

	private void Put(long key, int cx, int cy, int cz, byte[] value)
	{
		byte[][] page = pages.GetOrAdd(Key(cx >> 3, cy >> 3, cz >> 3), static _ => new byte[512][]);
		Volatile.Write(ref page[(cx & 7) << 6 | (cy & 7) << 3 | (cz & 7)], value);
		changed.Add(key);
	}

	/// <summary>Gives a cell new bytes, which then belong to the model.</summary>
	public void SetCell(int cx, int cy, int cz, byte[] value)
	{
		long key = Key(cx, cy, cz);
		step.Cells.TryAdd(key, Over(cx, cy, cz));
		Put(key, cx, cy, cz, value);
	}

	/// <summary>The bytes of a cell for writing.</summary>
	private byte[] Writable(int cx, int cy, int cz)
	{
		long key = Key(cx, cy, cz);
		byte[] cell = Peek(cx, cy, cz, out SourceVoxels.Cell packed);
		if (cell != null && !IsShared(cell) && step.Cells.ContainsKey(key))
		{
			// Made by this very change.
			changed.Add(key);
			return cell;
		}
		byte[] own = new byte[4096];
		if (cell == null)
		{
			SourceVoxels.CopyTo(packed, own);
		}
		else
		{
			cell.CopyTo(own, 0);
		}
		SetCell(cx, cy, cz, own);
		return own;
	}

	/// <summary>What a brush does to the voxels it covers.</summary>
	public enum Mode
	{
		/// <summary>Empty places get the colour.</summary>
		Attach,

		Erase,

		/// <summary>Voxels get the colour.</summary>
		Paint,

		/// <summary>Everything gets the colour.</summary>
		Replace
	}

	/// <summary>Applies the mode to a box, both ends included; whole cells cost nothing.</summary>
	public void Box(int x0, int y0, int z0, int x1, int y1, int z1, Mode mode, byte colour)
	{
		x0 = Math.Max(x0, -Limit);
		y0 = Math.Max(y0, -Limit);
		z0 = Math.Max(z0, -Limit);
		x1 = Math.Min(x1, Limit);
		y1 = Math.Min(y1, Limit);
		z1 = Math.Min(z1, Limit);
		if (x0 > x1 || y0 > y1 || z0 > z1)
		{
			return;
		}
		for (int cx = x0 >> 4; cx <= x1 >> 4; cx++)
		{
			int ax = Math.Max(x0 - (cx << 4), 0), bx = Math.Min(x1 - (cx << 4), 15);
			for (int cy = y0 >> 4; cy <= y1 >> 4; cy++)
			{
				int ay = Math.Max(y0 - (cy << 4), 0), by = Math.Min(y1 - (cy << 4), 15);
				for (int cz = z0 >> 4; cz <= z1 >> 4; cz++)
				{
					int az = Math.Max(z0 - (cz << 4), 0), bz = Math.Min(z1 - (cz << 4), 15);
					bool whole = (bx - ax + 1) * (by - ay + 1) * (bz - az + 1) == 4096;
					BoxInCell(cx, cy, cz, ax, ay, az, bx, by, bz, whole, mode, colour);
				}
			}
		}
	}

	private void BoxInCell(int cx, int cy, int cz, int ax, int ay, int az, int bx, int by, int bz, bool whole, Mode mode, byte colour)
	{
		byte[] now = Peek(cx, cy, cz, out _);
		if (now == Empty)
		{
			if (mode is Mode.Erase or Mode.Paint)
			{
				return;
			}
			if (whole)
			{
				SetCell(cx, cy, cz, SourceVoxels.Uniform(colour));
				return;
			}
		}
		else if (now != null && IsUniform(now))
		{
			if (mode == Mode.Attach || (mode != Mode.Erase && now[0] == colour))
			{
				return;
			}
			if (whole)
			{
				SetCell(cx, cy, cz, mode == Mode.Erase ? Empty : SourceVoxels.Uniform(colour));
				return;
			}
		}
		else if (whole && mode is Mode.Erase or Mode.Replace)
		{
			SetCell(cx, cy, cz, mode == Mode.Erase ? Empty : SourceVoxels.Uniform(colour));
			return;
		}
		byte[] cell = Writable(cx, cy, cz);
		int n = bz - az + 1;
		for (int x = ax; x <= bx; x++)
		{
			for (int y = ay; y <= by; y++)
			{
				Span<byte> row = cell.AsSpan(x << 8 | y << 4 | az, n);
				switch (mode)
				{
				case Mode.Erase:
					row.Clear();
					break;
				case Mode.Replace:
					row.Fill(colour);
					break;
				case Mode.Attach:
					for (int i = 0; i < n; i++)
					{
						if (row[i] == 0)
						{
							row[i] = colour;
						}
					}
					break;
				default:
					for (int i = 0; i < n; i++)
					{
						if (row[i] != 0)
						{
							row[i] = colour;
						}
					}
					break;
				}
			}
		}
	}

	/// <summary>
	/// Puts a piece that lies on the cell grid of the model over it. <paramref name="colour"/>: this colour instead of
	/// the piece's own ones (0 = its own).
	/// </summary>
	public void Place(EditPiece piece, Mode mode, byte colour = 0)
	{
		foreach (KeyValuePair<long, byte[]> kv in piece.Cells)
		{
			Unkey(kv.Key, out int cx, out int cy, out int cz);
			if (Math.Max(Math.Abs(cx), Math.Max(Math.Abs(cy), Math.Abs(cz))) >= Limit >> 4)
			{
				continue;
			}
			byte[] from = kv.Value;
			byte[] now = Peek(cx, cy, cz, out _);
			if (now == Empty && mode is Mode.Erase or Mode.Paint)
			{
				continue;
			}
			if (IsUniform(from) && mode is Mode.Replace or Mode.Erase)
			{
				SetCell(cx, cy, cz, mode == Mode.Erase ? Empty : colour != 0 ? SourceVoxels.Uniform(colour) : from);
				continue;
			}
			byte[] cell = Writable(cx, cy, cz);
			for (int i = 0; i < 4096; i++)
			{
				byte c = from[i];
				if (c == 0)
				{
					continue;
				}
				switch (mode)
				{
				case Mode.Erase:
					cell[i] = 0;
					break;
				case Mode.Replace:
					cell[i] = colour != 0 ? colour : c;
					break;
				case Mode.Attach:
					if (cell[i] == 0)
					{
						cell[i] = colour != 0 ? colour : c;
					}
					break;
				default:
					if (cell[i] != 0)
					{
						cell[i] = colour != 0 ? colour : c;
					}
					break;
				}
			}
		}
	}

	/// <summary>Puts everything back as it was when the change began; the change goes on. For live previews of a drag.</summary>
	public void Revert()
	{
		foreach (KeyValuePair<long, byte[]> kv in step.Cells)
		{
			Unkey(kv.Key, out int cx, out int cy, out int cz);
			Put(kv.Key, cx, cy, cz, kv.Value);
		}
		step.Cells.Clear();
		Selection = step.Selection;
		Palette = step.Palette;
		Version++;
	}

	public void Select(EditSelection selection)
	{
		MarkSelection(Selection);
		Selection = selection;
		MarkSelection(selection);
		Version++;
	}

	private void MarkSelection(EditSelection s)
	{
		if (s != null)
		{
			changed.UnionWith(s.Cells.Keys);
		}
	}

	public void SetColour(int i, byte r, byte g, byte b)
	{
		byte[][] p = (byte[][])Palette.Clone();
		p[i] = new byte[4] { r, g, b, 255 };
		Palette = p;
		Version++;
	}

	/// <summary>Another model altogether (filled inside, turned as a whole).</summary>
	public void ReplaceAll(SourceVoxels with)
	{
		if (!step.Whole)
		{
			step.Whole = true;
			step.Source = source;
			step.Index = index;
			step.Pages = pages;
		}
		source = with;
		index = new GeneratedShape.SolidIndex(with.Cells);
		pages = new ConcurrentDictionary<long, byte[][]>();
		allChanged = true;
	}

	/// <summary>Finishes the change. False when nothing changed: there is then nothing to undo.</summary>
	public bool End()
	{
		Step s = step;
		if (s.Whole)
		{
			s.Bytes = 64;
			Bounds = EditBounds.None;
			Count = source.Count;
			if (Count > 0 && source.GetBounds(out int x0, out int y0, out int z0, out int x1, out int y1, out int z1))
			{
				Bounds.Add(x0, y0, z0, x1, y1, z1);
			}
		}
		else if (s.Cells.Count > 0)
		{
			FinishCells(s);
		}
		step = null;
		Version++;
		if (!s.Whole && s.Cells.Count == 0 && s.Selection == Selection && s.Palette == Palette)
		{
			return false;
		}
		s.Content = s.Whole || s.Cells.Count > 0 || s.Palette != Palette;
		undo.Add(s);
		redo.Clear();
		long held = 0;
		for (int i = undo.Count - 1; i >= 0; i--)
		{
			held += undo[i].Bytes;
			if (held > UndoBytes && i < undo.Count - 1)
			{
				undo.RemoveRange(0, i + 1);
				start = new object();
				break;
			}
		}
		return true;
	}

	/// <summary>Drops cells that came out as they were, shares what can be shared, brings count and bounds up to date.</summary>
	private void FinishCells(Step s)
	{
		KeyValuePair<long, byte[]>[] list = new KeyValuePair<long, byte[]>[s.Cells.Count];
		((ICollection<KeyValuePair<long, byte[]>>)s.Cells).CopyTo(list, 0);
		bool[] same = new bool[list.Length];
		object gate = new object();
		EditBounds grown = EditBounds.None;
		long delta = 0, bytes = 0;
		bool edge = false;
		EditBounds was = s.Bounds;
		ParallelGrid.ForRanges(list.Length, 64, (from, to) =>
		{
			EditBounds b = EditBounds.None;
			EditBounds ignored = EditBounds.None;
			long d = 0, m = 0;
			bool e = false;
			Span<ulong> bits = stackalloc ulong[64];
			byte[] tmp = null;
			for (int i = from; i < to; i++)
			{
				Unkey(list[i].Key, out int cx, out int cy, out int cz);
				byte[] now = Over(cx, cy, cz);
				byte[] old = list[i].Value ?? Before(cx, cy, cz, ref tmp);
				if (now == old || now.AsSpan().SequenceEqual(old))
				{
					same[i] = true;
					continue;
				}
				if (!IsShared(now))
				{
					byte[] shared = now[0] == 0 ? Empty : SourceVoxels.Uniform(now[0]);
					if (now.AsSpan().IndexOfAnyExcept(now[0]) < 0)
					{
						byte[][] page = pages[Key(cx >> 3, cy >> 3, cz >> 3)];
						Volatile.Write(ref page[(cx & 7) << 6 | (cy & 7) << 3 | (cz & 7)], shared);
						now = shared;
					}
				}
				m += IsShared(now) ? 80 : 4200;
				d += b.Add(cx, cy, cz, now, bits) - ignored.Add(cx, cy, cz, old, bits);
				// Only a cell on the edge can make the model smaller.
				e |= cx == was.MinX >> 4 || cx == was.MaxX >> 4 || cy == was.MinY >> 4 || cy == was.MaxY >> 4 || cz == was.MinZ >> 4 || cz == was.MaxZ >> 4;
			}
			lock (gate)
			{
				grown.Add(b);
				delta += d;
				bytes += m;
				edge |= e;
			}
		});
		for (int i = 0; i < list.Length; i++)
		{
			if (same[i])
			{
				Unkey(list[i].Key, out int cx, out int cy, out int cz);
				Put(list[i].Key, cx, cy, cz, list[i].Value);
				s.Cells.Remove(list[i].Key);
			}
		}
		s.Bytes = bytes;
		Count += delta;
		if (edge)
		{
			Bounds = MeasureBounds();
		}
		else
		{
			Bounds.Add(grown);
		}
	}

	private byte[] Before(int cx, int cy, int cz, ref byte[] tmp)
	{
		SourceVoxels.Cell c = index.Find(cx, cy, cz);
		if (c == null || c.Count == 0)
		{
			return Empty;
		}
		tmp ??= new byte[4096];
		Array.Clear(tmp);
		SourceVoxels.CopyTo(c, tmp);
		return tmp;
	}

	/// <summary>Bounds of all voxels: the outermost cells are found first, then only their voxels are looked at.</summary>
	private EditBounds MeasureBounds()
	{
		EditBounds cells = EditBounds.None;
		List<long> keys = CellKeys();
		EditBounds b = EditBounds.None;
		Span<ulong> bits = stackalloc ulong[64];
		// Changed cells may hold nothing: only those with voxels count.
		List<long> real = new List<long>(keys.Count);
		foreach (long key in keys)
		{
			Unkey(key, out int cx, out int cy, out int cz);
			byte[] c = Over(cx, cy, cz);
			if (c != null && c.AsSpan().IndexOfAnyExcept((byte)0) < 0)
			{
				continue;
			}
			cells.Add(cx, cy, cz, cx, cy, cz);
			real.Add(key);
		}
		foreach (long key in real)
		{
			Unkey(key, out int cx, out int cy, out int cz);
			if (cx == cells.MinX || cx == cells.MaxX || cy == cells.MinY || cy == cells.MaxY || cz == cells.MinZ || cz == cells.MaxZ)
			{
				b.Add(cx, cy, cz, Read(cx, cy, cz), bits);
			}
		}
		return b;
	}

	/// <summary>Takes the change under way back altogether.</summary>
	public void Cancel()
	{
		if (step.Whole)
		{
			(source, index, pages) = (step.Source, step.Index, step.Pages);
			allChanged = true;
		}
		else
		{
			Revert();
		}
		Selection = step.Selection;
		Palette = step.Palette;
		step = null;
		Version++;
	}

	public void Undo()
	{
		Swap(undo, redo);
	}

	public void Redo()
	{
		Swap(redo, undo);
	}

	private void Swap(List<Step> from, List<Step> to)
	{
		if (from.Count == 0 || step != null)
		{
			return;
		}
		Step s = from[^1];
		from.RemoveAt(from.Count - 1);
		if (s.Whole)
		{
			(source, s.Source) = (s.Source, source);
			(index, s.Index) = (s.Index, index);
			(pages, s.Pages) = (s.Pages, pages);
			allChanged = true;
		}
		foreach (long key in new List<long>(s.Cells.Keys))
		{
			Unkey(key, out int cx, out int cy, out int cz);
			byte[] other = s.Cells[key];
			s.Cells[key] = Over(cx, cy, cz);
			Put(key, cx, cy, cz, other);
		}
		if (Selection != s.Selection)
		{
			MarkSelection(Selection);
			MarkSelection(s.Selection);
		}
		(Selection, s.Selection) = (s.Selection, Selection);
		(Palette, s.Palette) = (s.Palette, Palette);
		(Bounds, s.Bounds) = (s.Bounds, Bounds);
		(Count, s.Count) = (s.Count, Count);
		to.Add(s);
		Version++;
	}

	/// <summary>The cells changed since the last call; null = any of them may have.</summary>
	public HashSet<long> TakeChanged()
	{
		HashSet<long> c = allChanged ? null : changed;
		if (c == null || c.Count > 0)
		{
			changed = new HashSet<long>();
		}
		allChanged = false;
		return c;
	}

	// ------------------------------------------------------------------ out of the editor

	/// <summary>The model as the rest of the mod keeps it.</summary>
	public SourceVoxels ToSource(bool[] rename = null)
	{
		List<SourceVoxels.Cell> cells = new List<SourceVoxels.Cell>(source.Cells.Length + 64);
		bool untouched = pages.IsEmpty;
		foreach (SourceVoxels.Cell c in source.Cells)
		{
			if (c.Count == 0)
			{
				continue;
			}
			if (untouched)
			{
				cells.Add(c);
				continue;
			}
			if (c.Run == 1)
			{
				if (Over(c.X, c.Y, c.Z) == null)
				{
					cells.Add(c);
				}
				continue;
			}
			int start = -1;
			for (int k = 0; k <= c.Run; k++)
			{
				bool keep = k < c.Run && Over(c.X, c.Y, c.Z + k) == null;
				if (keep && start < 0)
				{
					start = k;
				}
				else if (!keep && start >= 0)
				{
					cells.Add(SourceVoxels.NewUniform(c.X, c.Y, c.Z + start, c.Col[0], k - start));
					start = -1;
				}
			}
		}
		foreach (KeyValuePair<long, byte[][]> kv in pages)
		{
			Unkey(kv.Key, out int px, out int py, out int pz);
			for (int i = 0; i < 512; i++)
			{
				byte[] cell = kv.Value[i];
				if (cell == null || cell == Empty)
				{
					continue;
				}
				SourceVoxels.Cell made = SourceVoxels.FromBytes(px << 3 | i >> 6, py << 3 | (i >> 3 & 7), pz << 3 | (i & 7), cell);
				if (made != null)
				{
					cells.Add(made);
				}
			}
		}
		SourceVoxels.Cell[] all = cells.ToArray();
		SourceVoxels.SortCells(all);
		long count = 0;
		foreach (SourceVoxels.Cell c in all)
		{
			count += (long)c.Count * c.Run;
		}
		return new SourceVoxels { Cells = SourceVoxels.MergeRuns(all), Count = count };
	}

	// ------------------------------------------------------------------ the voxel under the mouse

	public struct Hit
	{
		public bool Found;

		/// <summary>The voxel, and which way its hit side faces.</summary>
		public int X, Y, Z, NX, NY, NZ;

		public double T;

		public readonly int Axis => NX != 0 ? 0 : NY != 0 ? 1 : 2;
	}

	/// <summary>
	/// The first voxel on a ray inside <paramref name="clip"/>. <paramref name="before"/>: of the model as it was when the
	/// change under way began, so a brush does not climb on what it has just built.
	/// </summary>
	public Hit Cast(double ox, double oy, double oz, double dx, double dy, double dz, in EditBounds clip, bool before)
	{
		Hit hit = default;
		if (clip.IsEmpty)
		{
			return hit;
		}
		Span<double> o = stackalloc double[3] { ox, oy, oz };
		Span<double> d = stackalloc double[3] { dx, dy, dz };
		double t0 = 0.0, t1 = double.MaxValue;
		int side = -1;
		for (int a = 0; a < 3; a++)
		{
			double lo = clip.Min(a), hi = clip.Max(a) + 1.0;
			if (Math.Abs(d[a]) < 1e-12)
			{
				if (o[a] < lo || o[a] >= hi)
				{
					return hit;
				}
				continue;
			}
			double p = (lo - o[a]) / d[a], q = (hi - o[a]) / d[a];
			if (p > q)
			{
				(p, q) = (q, p);
			}
			if (p > t0)
			{
				t0 = p;
				side = a;
			}
			t1 = Math.Min(t1, q);
		}
		if (t0 > t1)
		{
			return hit;
		}
		Span<int> v = stackalloc int[3];
		Span<int> s = stackalloc int[3];
		Span<double> next = stackalloc double[3];
		Span<double> each = stackalloc double[3];
		Span<int> lim = stackalloc int[6] { clip.MinX, clip.MinY, clip.MinZ, clip.MaxX, clip.MaxY, clip.MaxZ };
		double t = t0;
		for (int a = 0; a < 3; a++)
		{
			s[a] = d[a] > 0 ? 1 : -1;
			v[a] = Math.Clamp((int)Math.Floor(o[a] + d[a] * t), lim[a], lim[a + 3]);
			each[a] = Math.Abs(d[a]) < 1e-12 ? double.MaxValue : Math.Abs(1.0 / d[a]);
		}
		void Restart(Span<double> next, Span<int> v, Span<double> o, Span<double> d, Span<int> s)
		{
			for (int a = 0; a < 3; a++)
			{
				next[a] = Math.Abs(d[a]) < 1e-12 ? double.MaxValue : (v[a] + (s[a] > 0 ? 1 : 0) - o[a]) / d[a];
			}
		}
		Restart(next, v, o, d, s);
		long cellKey = long.MinValue;
		byte[] cell = null;
		SourceVoxels.Cell packed = null;
		while (true)
		{
			int cx = v[0] >> 4, cy = v[1] >> 4, cz = v[2] >> 4;
			long key = Key(cx, cy, cz);
			if (key != cellKey)
			{
				cellKey = key;
				if (before && step != null && step.Cells.TryGetValue(key, out byte[] old))
				{
					packed = null;
					cell = old;
					if (old == null && (packed = index.Find(cx, cy, cz)) == null)
					{
						cell = Empty;
					}
				}
				else
				{
					cell = Peek(cx, cy, cz, out packed);
				}
			}
			if (cell == Empty)
			{
				// Out of the empty cell in one go.
				double leave = double.MaxValue;
				int axis = 0;
				for (int a = 0; a < 3; a++)
				{
					if (each[a] == double.MaxValue)
					{
						continue;
					}
					int edge = (v[a] >> 4) + (s[a] > 0 ? 1 : 0) << 4;
					double at = (edge - o[a]) / d[a];
					if (at < leave)
					{
						leave = at;
						axis = a;
					}
				}
				if (leave > t1)
				{
					return hit;
				}
				for (int a = 0; a < 3; a++)
				{
					int lo = v[a] >> 4 << 4;
					v[a] = a == axis ? (s[a] > 0 ? lo + 16 : lo - 1) : Math.Clamp((int)Math.Floor(o[a] + d[a] * leave), lo, lo + 15);
				}
				t = leave;
				side = axis;
				if (v[side] < lim[side] || v[side] > lim[side + 3])
				{
					return hit;
				}
				Restart(next, v, o, d, s);
				continue;
			}
			int li = Local(v[0], v[1], v[2]);
			if ((cell != null ? cell[li] : SourceVoxels.ColourAt(packed, li)) != 0)
			{
				if (side < 0)
				{
					// The eye is inside a voxel: the side it looks through most.
					side = Math.Abs(dx) > Math.Abs(dy) && Math.Abs(dx) > Math.Abs(dz) ? 0 : Math.Abs(dy) > Math.Abs(dz) ? 1 : 2;
				}
				hit.Found = true;
				hit.X = v[0];
				hit.Y = v[1];
				hit.Z = v[2];
				hit.T = t;
				hit.NX = side == 0 ? -s[0] : 0;
				hit.NY = side == 1 ? -s[1] : 0;
				hit.NZ = side == 2 ? -s[2] : 0;
				return hit;
			}
			side = next[0] < next[1] ? (next[0] < next[2] ? 0 : 2) : (next[1] < next[2] ? 1 : 2);
			t = next[side];
			next[side] += each[side];
			v[side] += s[side];
			if (t > t1 || v[side] < lim[side] || v[side] > lim[side + 3])
			{
				return hit;
			}
		}
	}
}
