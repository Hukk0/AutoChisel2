using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AutomaticChiselling;

/// <summary>
/// The voxels of one block (16 x 16 x 16) and the palette index of each.
///
/// Kept compact: one bit per voxel, and the colours only as far as the block needs them — nothing for a
/// block of one colour (most blocks), 1, 2 or 4 bits per voxel with a small palette for up to 2, 4 or 16
/// colours, a byte per voxel beyond that. A block used to be two 16³ arrays, 8 KB whatever was in it; now
/// it is about 0.6 KB for one colour and 1.1–4.7 KB for more.
///
/// <see cref="Voxels"/> and <see cref="MaterialIndex"/> read like the arrays they replace
/// (<c>data.Voxels[x, y, z]</c>, <c>data.MaterialIndex[x, y, z]</c>). An empty voxel has index 0.
	/// To change a block: <see cref="AddVoxel"/>, <see cref="SetMaterialIndex"/>, <see cref="RemoveVoxel"/>.
/// </summary>
public class VoxelBlockData
{
	/// <summary>Voxel number of (x, y, z): (x * 16 + y) * 16 + z, the order of the old arrays.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static int IndexOf(int x, int y, int z)
	{
		return (x << 8) | (y << 4) | z;
	}

	// Small palettes stay in the block, 8-bit entries are already colour indices.
	[InlineArray(16)]
	private struct Palette16 { private byte first; }

	/// <summary>One bit per voxel.</summary>
	private ModelSlice<ulong> bits;

	public VoxelBlockData() => bits = new ulong[64];

	private VoxelBlockData(ModelSlice<ulong> mask) => bits = mask;

	// Model snapshots use shared pages. A block handed to an editor gets its
	// own writable array only if it is changed.
	private ulong[] WritableBits
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get => bits.Array ?? CopyBits();
	}

	private ulong[] CopyBits()
	{
		var copy = new ulong[64];
		bits.CopyTo(copy);
		bits = copy;
		return copy;
	}

	private bool SameBits(VoxelBlockData other)
	{
		if (bits.Array != null) return other.bits.Matches(bits.Array);
		Span<ulong> mask = stackalloc ulong[64];
		bits.CopyTo(mask);
		return other.bits.Matches(mask);
	}

	/// <summary>Colour numbers of the voxels, 1 &lt;&lt; <see cref="shift"/> bits each; null while all voxels have <see cref="single"/>.</summary>
	private ModelSlice<ulong> packed;

	private ulong[] WritableColours
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get => packed.Array ?? CopyColours();
	}

	private ulong[] CopyColours()
	{
		var copy = new ulong[packed.Length];
		packed.CopyTo(copy);
		packed = copy;
		return copy;
	}

	/// <summary>The colours the numbers in <see cref="packed"/> stand for.</summary>
	private Palette16 pal;

	private int count;

	/// <summary>log2 of the bits per voxel in <see cref="packed"/>: 0, 1, 2 or 3.</summary>
	private byte shift;

	private byte palCount;

	private byte single;

	/// <summary>The bits of one colour number in <see cref="packed"/>: 1, 3, 15 or 255.</summary>
	private byte mask;

	/// <summary>Number of voxels in the block.</summary>
	public int VoxelCount => count;

	/// <summary>The voxels: <c>Voxels[x, y, z]</c>.</summary>
	public VoxelsView Voxels => new VoxelsView(this);

	/// <summary>The palette index of each voxel: <c>MaterialIndex[x, y, z]</c>; 0 where there is no voxel.</summary>
	public ColoursView MaterialIndex => new ColoursView(this);

	public readonly struct VoxelsView
	{
		private readonly VoxelBlockData d;

		internal VoxelsView(VoxelBlockData d)
		{
			this.d = d;
		}

		public bool this[int x, int y, int z]
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => d.Has((x << 8) | (y << 4) | z);
		}

		public int Length => 4096;

		public int GetLength(int dimension) => 16;
	}

	public readonly struct ColoursView
	{
		private readonly VoxelBlockData d;

		internal ColoursView(VoxelBlockData d)
		{
			this.d = d;
		}

		public byte this[int x, int y, int z]
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => d.ColourAt((x << 8) | (y << 4) | z);
		}

		public int Length => 4096;

		public int GetLength(int dimension) => 16;
	}

	// ---------------------------------------------------------------- reading

	/// <summary>The 64 words of voxel bits, bit <see cref="IndexOf"/>. Read only.</summary>
	internal ModelSlice<ulong> Bits => bits;

	// The readers below skip the array bounds checks: the word of a voxel is always one of the 64 (the
	// index is masked), a colour number always fits its packed array and its palette (2, 4, 16 or 256
	// entries for 1, 2, 4 or 8 bits). They are what the chisel and the exports call for every voxel.

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal bool Has(int i)
	{
		return (bits[(i >> 6) & 63] >> i & 1) != 0;
	}

	/// <summary>The sixteen voxels (x, y, 0..15) as bits 0..15.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal uint Row(int x, int y)
	{
		int at = (x << 8) | (y << 4);
		return (uint)(bits[at >> 6] >> (at & 63)) & 0xFFFF;
	}

	/// <summary>Palette index of voxel <paramref name="i"/>, 0 when there is no voxel.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal byte ColourAt(int i)
	{
		if ((bits[(i >> 6) & 63] >> i & 1) == 0)
		{
			return 0;
		}
		return (packed.Empty) ? single : Stored(i);
	}

	/// <summary>Palette index of a voxel that is known to be there.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal byte ColourOfSet(int i)
	{
		return (packed.Empty) ? single : Stored(i);
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private byte Stored(int i)
	{
		int s = (i & 4095) << shift;
		int value = (int)(packed[s >> 6] >> s) & mask;
		return shift == 3 ? (byte)value : pal[value];
	}

	/// <summary>True when every voxel of the block has the same colour (the block is stored without colours).</summary>
	internal bool IsOneColour(out byte colour)
	{
		colour = single;
		return packed.Empty;
	}

	/// <summary>The voxels as 4096 flags and their colours as 4096 bytes (0 where empty), in <see cref="IndexOf"/> order.</summary>
	public void CopyTo(Span<bool> voxels, Span<byte> colours)
	{
		voxels = voxels.Slice(0, 4096);
		colours = colours.Slice(0, 4096);
		if (count == 4096 && packed.Empty)
		{
			voxels.Fill(true);
			colours.Fill(single);
			return;
		}
		if (count == 0)
		{
			voxels.Clear();
			colours.Clear();
			return;
		}
		Span<ulong> flags = MemoryMarshal.Cast<bool, ulong>(voxels);
		Span<ulong> cols = MemoryMarshal.Cast<byte, ulong>(colours);
		var p = packed;
		// Eight voxels at a time: their bits become eight bytes of 0 or 1.
		for (int g = 0; g < 512; g++)
		{
			ulong b = bits[g >> 3] >> ((g & 7) << 3) & 0xFF;
			if (b == 0)
			{
				flags[g] = 0;
				cols[g] = 0;
				continue;
			}
			ulong eight = (((b * 0x0101010101010101UL) & 0x8040201008040201UL) + 0x7F7F7F7F7F7F7F7FUL) >> 7 & 0x0101010101010101UL;
			flags[g] = eight;
			if (p.Empty)
			{
				cols[g] = eight * single;
			}
			else if (shift == 3)
			{
				// A byte per voxel already; places without a voxel may hold leftovers.
				cols[g] = p[g] & (eight * 0xFF);
			}
			else
			{
				int i = g << 3;
				cols[g] = 0;
				do
				{
					int t = BitOperations.TrailingZeroCount(b);
					b &= b - 1;
					colours[i + t] = Stored(i + t);
				}
				while (b != 0);
			}
		}
	}

	/// <summary>Sets bit c of <paramref name="set"/> (four words, 256 bits) for every colour c the block has a voxel of.</summary>
	internal void MarkColours(Span<ulong> set)
	{
		if (count == 0)
		{
			return;
		}
		if (packed.Empty)
		{
			set[single >> 6] |= 1UL << (single & 63);
			return;
		}
		for (int k = 0; k < 64; k++)
		{
			ulong w = bits[k];
			while (w != 0)
			{
				int i = (k << 6) | BitOperations.TrailingZeroCount(w);
				w &= w - 1;
				byte c = Stored(i);
				set[c >> 6] |= 1UL << (c & 63);
			}
		}
	}

	/// <summary>Same voxels with the same colours (however each block happens to be stored).</summary>
	internal bool SameAs(VoxelBlockData other)
	{
		if (ReferenceEquals(this, other))
		{
			return true;
		}
		if (count != other.count || !SameBits(other))
		{
			return false;
		}
		if (count == 0)
		{
			return true;
		}
		if (packed.Empty && other.packed.Empty)
		{
			return single == other.single;
		}
		for (int k = 0; k < 64; k++)
		{
			ulong w = bits[k];
			while (w != 0)
			{
				int i = (k << 6) | BitOperations.TrailingZeroCount(w);
				w &= w - 1;
				if (ColourOfSet(i) != other.ColourOfSet(i))
				{
					return false;
				}
			}
		}
		return true;
	}

	public VoxelBlockData Clone()
	{
		VoxelBlockData c = new VoxelBlockData();
		bits.CopyTo(c.WritableBits);
		c.count = count;
		c.single = single;
		c.shift = shift;
		c.mask = mask;
		c.palCount = palCount;
		if (!packed.Empty)
		{
			c.packed = new ulong[packed.Length];
			packed.CopyTo(c.packed.Array);
			c.pal = pal;
		}
		return c;
	}

	// ---------------------------------------------------------------- making whole blocks

	/// <summary>A block of one colour from its voxel bits (copied).</summary>
	internal static VoxelBlockData FromBits(ReadOnlySpan<ulong> voxels, int count, byte colour, CellPages.Writer<ulong> pages)
	{
		VoxelBlockData d = new VoxelBlockData(pages.Append(voxels));
		d.count = count;
		d.single = colour;
		return d;
	}

	// Pick the final bit width before allocating. A textured cell would otherwise
	// allocate 512, 1024, 2048 and 4096 bytes in succession as its palette grew.
	internal static VoxelBlockData FromCell(ReadOnlySpan<ulong> voxels, int count, byte[] colours,
		CellPages.Writer<ulong> masks, CellPages.Writer<ulong> contents)
	{
		var d = new VoxelBlockData(masks.Append(voxels)) { count = count };
		Span<byte> numbers = stackalloc byte[256];
		numbers.Clear();
		for (int w = 0; w < 64; w++)
		{
			ulong word = voxels[w];
			while (word != 0)
			{
				byte colour = colours[(w << 6) | BitOperations.TrailingZeroCount(word)];
				word &= word - 1;
				if (numbers[colour] != 0) continue;
				if (d.palCount == 16)
				{
					d.shift = 3;
					d.mask = 255;
					d.palCount = 0;
					d.single = d.pal[0];
					d.packed = contents.Append(MemoryMarshal.Cast<byte, ulong>(colours.AsSpan(0, 4096)));
					return d;
				}
				d.pal[d.palCount] = colour;
				numbers[colour] = ++d.palCount;
			}
		}
		d.single = d.pal[0];
		if (d.palCount <= 1) return d;
		d.shift = (byte)(d.palCount <= 2 ? 0 : d.palCount <= 4 ? 1 : 2);
		d.mask = (byte)((1 << (1 << d.shift)) - 1);
		Span<ulong> words = stackalloc ulong[64 << d.shift];
		words.Clear();
		for (int w = 0; w < 64; w++)
		{
			ulong word = voxels[w];
			while (word != 0)
			{
				int i = (w << 6) | BitOperations.TrailingZeroCount(word);
				word &= word - 1;
				int s = i << d.shift;
				words[s >> 6] |= (ulong)(numbers[colours[i]] - 1) << s;
			}
		}
		d.packed = contents.Append(words);
		return d;
	}

	// ---------------------------------------------------------------- writing

	/// <summary>Puts a voxel at (x, y, z) when there is none. False when there is one already: it keeps its index.</summary>
	public bool AddVoxel(int x, int y, int z, byte materialIndex)
	{
		return Add(((x & 15) << 8) | ((y & 15) << 4) | (z & 15), materialIndex);
	}

	/// <summary>Changes the palette index of the voxel at (x, y, z); nothing happens where there is none.</summary>
	public void SetMaterialIndex(int x, int y, int z, byte materialIndex)
	{
		SetColour(((x & 15) << 8) | ((y & 15) << 4) | (z & 15), materialIndex);
	}

	public void RemoveVoxel(int x, int y, int z)
	{
		Remove(((x & 15) << 8) | ((y & 15) << 4) | (z & 15));
	}

	/// <summary>Puts a voxel where there is none. False when there is one already: it keeps its colour.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal bool Add(int i, byte colour)
	{
		ref ulong w = ref WritableBits[i >> 6];
		ulong bit = 1UL << (i & 63);
		if ((w & bit) != 0)
		{
			return false;
		}
		w |= bit;
		if (!packed.Empty)
		{
			Store(i, colour);
		}
		else if (count == 0)
		{
			single = colour;
		}
		else if (colour != single)
		{
			Spread();
			Store(i, colour);
		}
		count++;
		return true;
	}

	/// <summary>Changes the colour of a voxel that is there; nothing happens where there is none.</summary>
	internal void SetColour(int i, byte colour)
	{
		if (!Has(i))
		{
			return;
		}
		if (!packed.Empty)
		{
			Store(i, colour);
		}
		else if (colour != single)
		{
			if (count == 1)
			{
				single = colour;
			}
			else
			{
				Spread();
				Store(i, colour);
			}
		}
	}

	internal void Remove(int i)
	{
		ref ulong w = ref WritableBits[i >> 6];
		ulong bit = 1UL << (i & 63);
		if ((w & bit) == 0)
		{
			return;
		}
		w &= ~bit;
		if (--count == 0)
		{
			packed = default;
			pal = default;
			shift = 0;
			palCount = 0;
		}
	}

	/// <summary>
	/// Puts voxels of one colour into the empty places of a box (all coordinates inclusive, 0..15).
	/// Whole rows at a time when the block stays of one colour.
	/// </summary>
	internal void AddBox(int x0, int x1, int y0, int y1, int z0, int z1, byte colour)
	{
		ulong row = ((1UL << (z1 - z0 + 1)) - 1) << z0;
		for (int x = x0; x <= x1; x++)
		{
			for (int y = y0; y <= y1; y++)
			{
				int at = (x << 8) | (y << 4);
				ref ulong w = ref WritableBits[at >> 6];
				ulong add = (row << (at & 63)) & ~w;
				if (add == 0)
				{
					continue;
				}
				if (packed.Empty && (count == 0 || colour == single))
				{
					single = colour;
					w |= add;
					count += BitOperations.PopCount(add);
					continue;
				}
				while (add != 0)
				{
					Add((at & ~63) | BitOperations.TrailingZeroCount(add), colour);
					add &= add - 1;
				}
			}
		}
	}

	/// <summary>
	/// Puts the voxels of one row into its empty places: bit t of <paramref name="row"/> is voxel number
	/// <paramref name="rowIndex"/> + t (rowIndex = <see cref="IndexOf"/>(x, y, 0)), and its colour is
	/// <c>colours[from + t]</c>. Voxels next to each other of one colour go in together.
	/// </summary>
	internal void AddRow(int rowIndex, uint row, byte[] colours, int from)
	{
		int at = rowIndex & 63;
		ref ulong w = ref WritableBits[rowIndex >> 6];
		uint add = row & ~(uint)(w >> at) & 0xFFFF;
		if (add == 0)
		{
			return;
		}
		w |= (ulong)add << at;
		int added = BitOperations.PopCount(add);
		do
		{
			int t = BitOperations.TrailingZeroCount(add);
			byte colour = colours[from + t];
			int n = 1;
			while ((add >> (t + n) & 1) != 0 && colours[from + t + n] == colour)
			{
				n++;
			}
			add &= ~(((1u << n) - 1) << t);
			ColourRun(rowIndex + t, n, colour, ref added);
		}
		while (add != 0);
		count += added;
	}

	/// <summary>
	/// The colour of <paramref name="n"/> voxels in a row from number <paramref name="i"/> whose bits were
	/// just set; <paramref name="added"/> is how many new voxels are still to be counted.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void ColourRun(int i, int n, byte colour, ref int added)
	{
		if (!packed.Empty)
		{
			StoreRun(i, n, colour);
		}
		else if (count == 0)
		{
			single = colour;
			// These count as there from now on, so a second colour after them spreads properly.
			count = n;
			added -= n;
		}
		else if (colour != single)
		{
			Spread();
			StoreRun(i, n, colour);
		}
	}

	/// <summary>Gives <paramref name="n"/> voxels in a row, from number <paramref name="i"/>, one colour (the block has <see cref="packed"/>).</summary>
	private void StoreRun(int i, int n, byte colour)
	{
		int number;
		if (shift == 3)
		{
			number = colour;
		}
		else
		{
			number = pal[..palCount].IndexOf(colour);
			if (number < 0)
			{
				if (palCount == this.mask + 1)
				{
					Widen();
				}
				if (shift == 3)
				{
					number = colour;
				}
				else
				{
					number = palCount;
					pal[palCount++] = colour;
				}
			}
		}
		// The number repeated in every field of a word.
		ulong pattern = shift switch
		{
			0 => 0xFFFFFFFFFFFFFFFFUL,
			1 => 0x5555555555555555UL,
			2 => 0x1111111111111111UL,
			_ => 0x0101010101010101UL,
		} * (ulong)number;
		int s = i << shift;
		int left = n << shift;
		while (left > 0)
		{
			int at = s & 63;
			int take = Math.Min(64 - at, left);
			ulong mask = ((take == 64) ? ulong.MaxValue : ((1UL << take) - 1)) << at;
			ref ulong w = ref WritableColours[s >> 6];
			w = (w & ~mask) | (pattern & mask);
			s += take;
			left -= take;
		}
	}

	/// <summary>Puts the voxels of <paramref name="other"/> into the empty places of this block.</summary>
	internal void AddFrom(VoxelBlockData other)
	{
		ulong[] bits = WritableBits;
		for (int k = 0; k < 64; k++)
		{
			ulong add = other.bits[k] & ~bits[k];
			if (add == 0)
			{
				continue;
			}
			if (packed.Empty && other.packed.Empty && (count == 0 || other.single == single))
			{
				single = other.single;
				bits[k] |= add;
				count += BitOperations.PopCount(add);
				continue;
			}
			// Voxels next to each other of one colour go in together.
			bits[k] |= add;
			int added = BitOperations.PopCount(add);
			do
			{
				int t = BitOperations.TrailingZeroCount(add);
				int i = (k << 6) | t;
				byte colour = other.ColourOfSet(i);
				int n;
				if (other.packed.Empty)
				{
					n = BitOperations.TrailingZeroCount(~(add >> t));
				}
				else
				{
					n = 1;
					while (t + n < 64 && (add >> (t + n) & 1) != 0 && other.Stored(i + n) == colour)
					{
						n++;
					}
				}
				add &= ~(((n == 64) ? ulong.MaxValue : ((1UL << n) - 1)) << t);
				ColourRun(i, n, colour, ref added);
			}
			while (add != 0);
			count += added;
		}
	}

	/// <summary>Makes the block full of one colour.</summary>
	internal void Fill(byte colour)
	{
		WritableBits.AsSpan().Fill(ulong.MaxValue);
		packed = default;
		pal = default;
		shift = 0;
		palCount = 0;
		single = colour;
		count = 4096;
	}

	/// <summary>Empties the block, so it can be used for another one.</summary>
	internal void Clear()
	{
		Array.Clear(WritableBits);
		packed = default;
		pal = default;
		shift = 0;
		palCount = 0;
		single = 0;
		count = 0;
	}

	/// <summary>From "all voxels have <see cref="single"/>" to one bit per voxel: every voxel gets number 0.</summary>
	private void Spread()
	{
		packed = new ulong[64];
		pal = default;
		pal[0] = single;
		palCount = 1;
		shift = 0;
		mask = 1;
	}

	private void Store(int i, byte colour)
	{
		int number;
		if (shift == 3)
		{
			number = colour;
		}
		else
		{
			number = pal[..palCount].IndexOf(colour);
			if (number < 0)
			{
				if (palCount == this.mask + 1)
				{
					Widen();
				}
				if (shift == 3)
				{
					number = colour;
				}
				else
				{
					number = palCount;
					pal[palCount++] = colour;
				}
			}
		}
		int s = i << shift;
		int at = s & 63;
		ulong mask = ((1UL << (1 << shift)) - 1) << at;
		ref ulong w = ref WritableColours[s >> 6];
		w = (w & ~mask) | ((ulong)number << at);
	}

	/// <summary>Twice the bits per voxel: the palette is full.</summary>
	private void Widen()
	{
		int wide = shift + 1;
		ulong[] to = new ulong[64 << wide];
		for (int i = 0; i < 4096; i++)
		{
			int s = i << shift;
			int number = (int)(packed[s >> 6] >> (s & 63)) & ((1 << (1 << shift)) - 1);
			if (wide == 3)
			{
				number = pal[number];
			}
			int t = i << wide;
			to[t >> 6] |= (ulong)number << (t & 63);
		}
		packed = to;
		shift = (byte)wide;
		mask = (byte)((1 << (1 << wide)) - 1);
		if (wide == 3) palCount = 0;
	}
}
