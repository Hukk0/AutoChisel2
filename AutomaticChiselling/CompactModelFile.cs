using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace AutomaticChiselling;

/// <summary>
/// The mod's own model file (.chisel; older ones are .acm): the same voxels, palette indices and colours as a
/// .vox, stored the way the model is kept in memory — 16³ cells — and compressed, plus the model's materials.
///
/// A .vox spends 4 bytes on every voxel, so a model of hundreds of millions of voxels is gigabytes on disk,
/// has to be read several times to load and needs as much memory again to be written. Here a full cell of one
/// colour is a few bytes, a partly filled cell is its occupancy bits plus colours, and groups of cells are
/// compressed on their own, so a file is read and written in parallel, group by group, without ever holding
/// more than a few groups in memory. Nothing about the model changes: positions, palette indices, palette and
/// the block-grid flag are all kept exactly.
///
/// Layout (little endian):
///   header   "CHSL" (an .acm: "ACM1"), version, compression, flags, voxel count, cell count, group count, bounds
///   palette  256 x RGBA
///   note     length + UTF-8 text (where the model came from; free form)
///   table    one entry per group: offset, compressed size, raw size, first cell, cell count, hash of the raw bytes
///   groups   compressed runs of cells
///   extras   sections: tag, length, payload ("MATS" materials, "ORIG" original materials, "RULE" material
///            rules, "CTLG" id in the online catalog; a tag this version does not know is skipped)
///   tail     where the extras start (8 bytes), their checksum (4), "CHSX" (4)
/// The extras come after the voxels so that changing the materials rewrites only the end of the file. A file
/// without a valid tail (an .acm, or one whose tail was cut) is a model without materials.
/// A cell: x, y, z (cell coordinates), a tag, then its shape and colours:
///   tag bits 0-1  0 = all 4096 voxels, 1 = 512 bytes of occupancy bits, 2 = count + local indices (16 bit)
///   tag bit 2     0 = one colour for the whole cell (1 byte), 1 = a colour per voxel, in local index order
/// Local index: x &lt;&lt; 8 | y &lt;&lt; 4 | z.
/// </summary>
public static class CompactModelFile
{
	public const string Extension = ".chisel";

	/// <summary>Extension of the files older versions wrote (same voxels, no materials inside).</summary>
	public const string LegacyExtension = ".acm";

	private const uint Magic = 0x4C534843; // "CHSL"

	private const uint LegacyMagic = 0x314D4341; // "ACM1"

	private const uint TailMagic = 0x58534843; // "CHSX"

	private const int TailBytes = 16;

	private const uint SectionMaterials = 0x5354414D; // "MATS"

	private const uint SectionOriginal = 0x4749524F; // "ORIG"

	private const uint SectionRules = 0x454C5552; // "RULE"

	private const uint SectionCatalog = 0x474C5443; // "CTLG"

	/// <summary>Extras larger than this are taken for damage.</summary>
	private const int MaxExtrasBytes = 16 << 20;

	private const ushort Version = 1;

	private const byte CompressionNone = 0;

	private const byte CompressionDeflate = 1;

	private const byte CompressionBrotli = 2;

	private const int FixedHeader = 48;

	private const int PaletteBytes = 1024;

	private const int TableEntry = 32;

	/// <summary>A group is closed at this many raw bytes or cells, whichever comes first.</summary>
	private const int GroupBytes = 1 << 20;

	private const int GroupCells = 8192;

	/// <summary>Largest encoded cell: coordinates, tag, bits, colours.</summary>
	private const int MaxCellBytes = 13 + 512 + 4096;

	private const int ShapeFull = 0;

	private const int ShapeBits = 1;

	private const int ShapeList = 2;

	private const int PerVoxelColour = 4;

	/// <summary>Compression used for new files. Brotli at a middle quality: small files, fast to read back.</summary>
	internal static byte DefaultCompression = CompressionBrotli;

	internal static int BrotliQuality = 5;

	/// <summary>What a file holds, without its voxels.</summary>
	public sealed class Info
	{
		public bool BlockAligned;

		public long VoxelCount;

		public int CellCount;

		/// <summary>Bounding box of the voxels, in the file's own coordinates.</summary>
		public int MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

		/// <summary>256 colours, { R, G, B, A } each; a voxel's colour is Palette[its index].</summary>
		public byte[][] Palette;

		public string Note;

		public long FileSize;

		/// <summary>Where the voxels end: the extras (materials) and the tail follow.</summary>
		public long DataLength;

		internal byte Compression;

		internal Group[] Groups;
	}

	internal struct Group
	{
		public long Offset;

		public int CompressedSize;

		public int RawSize;

		public int FirstCell;

		public int CellCount;

		public ulong Hash;

		/// <summary>Writing only: where the group starts in the source (a cell that stands for a run can be cut by groups).</summary>
		internal int SourceCell, SourceOffset;
	}

	/// <summary>True when the file starts with this format's signature.</summary>
	public static bool IsCompact(string path)
	{
		try
		{
			using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, ReadShare, 16);
			Span<byte> b = stackalloc byte[4];
			if (fs.Read(b) != 4)
			{
				return false;
			}
			uint magic = BinaryPrimitives.ReadUInt32LittleEndian(b);
			return magic == Magic || magic == LegacyMagic;
		}
		catch
		{
			return false;
		}
	}

	// ---------------------------------------------------------------- writing

	/// <summary>
	/// Saves a generated shape. The palette is stored the way a .vox would bring it back (missing entries
	/// are empty, index 0 is not a colour), so a model looks the same whichever format it went through.
	/// </summary>
	public static void Write(string path, GeneratedShape shape, bool blockAligned = false, ModelExtras extras = null)
	{
		if (shape == null || shape.IsEmpty)
		{
			throw new ArgumentException("Shape is null or empty");
		}
		SourceVoxels src = shape.ToSource(keep: true);
		if (src.Count == 0 || !src.GetBounds(out int minX, out int minY, out int minZ, out _, out _, out _))
		{
			throw new ArgumentException("Shape has no solid voxels");
		}
		// A free model is placed from its corner. Unless the shape's cells already start there, cut them
		// again from the corner: the file then holds exactly what a .vox of this shape loaded into.
		if (!blockAligned && ((minX | minY | minZ) & 15) != 0)
		{
			src = src.Recut(minX, minY, minZ);
		}
		Write(path, src, ShapePalette(shape.Palette), blockAligned, "shape", null, extras);
	}

	/// <summary>The palette a shape gets after a trip through a .vox file.</summary>
	internal static byte[][] ShapePalette(byte[][] palette)
	{
		byte[][] result = new byte[256][];
		result[0] = new byte[4];
		for (int i = 1; i < 256; i++)
		{
			byte[] p = (palette != null && i < palette.Length) ? palette[i] : null;
			result[i] = (p == null || p.Length < 3) ? new byte[4] : new byte[4] { p[0], p[1], p[2], (p.Length >= 4) ? p[3] : byte.MaxValue };
		}
		return result;
	}

	/// <summary>
	/// Saves source voxels as they are (cell coordinates included). The file appears under its name only
	/// when it is complete, with <paramref name="extras"/> (materials) after the voxels.
	/// </summary>
	internal static void Write(string path, SourceVoxels src, byte[][] palette, bool blockAligned, string note = null, Action<float> progress = null, ModelExtras extras = null)
	{
		// Empty cells are not stored.
		SourceVoxels.Cell[] cells = src.Cells;
		if (Array.Exists(cells, (SourceVoxels.Cell c) => c.Count == 0))
		{
			cells = Array.FindAll(cells, (SourceVoxels.Cell c) => c.Count > 0);
		}
		if (cells.Length == 0)
		{
			throw new ArgumentException("No voxels to save");
		}
		src.GetBounds(out int minX, out int minY, out int minZ, out int maxX, out int maxY, out int maxZ);
		// Groups by an upper bound of their raw size, so their number is known before anything is encoded.
		List<Group> plan = new List<Group>();
		Group open = default(Group);
		int bytes = 0;
		long voxels = 0;
		int cellCount = 0;
		for (int i = 0; i < cells.Length; i++)
		{
			if ((i & 4095) == 0) ModelMemoryWatch.Check();
			SourceVoxels.Cell c = cells[i];
			voxels += (long)c.Count * c.Run;
			int size = SourceVoxels.IsUniformFull(c) ? 14 : (13 + Math.Min(512, 2 + 2 * c.Count) + c.Count);
			for (int at = 0; at < c.Run;)
			{
				// As many cells of the run as still go into the group: the last one is the one that fills it.
				int n = Math.Min(c.Run - at, Math.Min(GroupCells - open.CellCount, (GroupBytes - bytes + size - 1) / size));
				if (open.CellCount == 0)
				{
					open = new Group { FirstCell = cellCount, SourceCell = i, SourceOffset = at };
				}
				open.CellCount += n;
				cellCount = checked(cellCount + n);
				bytes += n * size;
				at += n;
				if (bytes >= GroupBytes || open.CellCount >= GroupCells)
				{
					plan.Add(open);
					open = default(Group);
					bytes = 0;
				}
			}
		}
		if (open.CellCount > 0)
		{
			plan.Add(open);
		}
		Group[] groups = plan.ToArray();
		byte compression = DefaultCompression;
		byte[] noteBytes = Encoding.UTF8.GetBytes(note ?? "");
		long tableOffset = FixedHeader + PaletteBytes + 4 + noteBytes.Length;
		long dataOffset = tableOffset + (long)groups.Length * TableEntry;
		string tmp = path + ".tmp";
		try
		{
			using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
			{
				fs.SetLength(dataOffset);
				fs.Position = dataOffset;
				// Encode and compress a window of groups on all cores, write them in order, repeat: memory in
				// use is one window, however big the model is.
				int window = Math.Max(4, Environment.ProcessorCount * 2);
				byte[][] packed = new byte[window][];
				long position = dataOffset;
				for (int g0 = 0; g0 < groups.Length; g0 += window)
				{
					ModelMemoryWatch.Check();
					int n = Math.Min(window, groups.Length - g0);
					int from = g0;
					Parallel.For(0, n, delegate (int j)
					{
						packed[j] = EncodeGroup(cells, ref groups[from + j], compression);
					});
					for (int j = 0; j < n; j++)
					{
						ref Group g = ref groups[g0 + j];
						g.Offset = position;
						fs.Write(packed[j], 0, g.CompressedSize);
						position += g.CompressedSize;
						ArrayPool<byte>.Shared.Return(packed[j]);
						packed[j] = null;
					}
					progress?.Invoke((float)(g0 + n) / groups.Length);
				}
				byte[] tail = EncodeTail(extras, position);
				fs.Write(tail, 0, tail.Length);
				// Header, palette, note and table go in last, once the offsets are known.
				byte[] head = new byte[dataOffset];
				Span<byte> h = head;
				BinaryPrimitives.WriteUInt32LittleEndian(h, Magic);
				BinaryPrimitives.WriteUInt16LittleEndian(h.Slice(4), Version);
				h[6] = compression;
				h[7] = (byte)(blockAligned ? 1 : 0);
				BinaryPrimitives.WriteInt64LittleEndian(h.Slice(8), voxels);
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(16), cellCount);
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(20), groups.Length);
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(24), minX);
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(28), minY);
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(32), minZ);
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(36), maxX);
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(40), maxY);
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(44), maxZ);
				for (int i = 0; i < 256; i++)
				{
					byte[] p = (palette != null && i < palette.Length) ? palette[i] : null;
					if (p != null)
					{
						p.AsSpan(0, Math.Min(4, p.Length)).CopyTo(h.Slice(FixedHeader + i * 4));
					}
				}
				BinaryPrimitives.WriteInt32LittleEndian(h.Slice(FixedHeader + PaletteBytes), noteBytes.Length);
				noteBytes.CopyTo(h.Slice(FixedHeader + PaletteBytes + 4));
				Span<byte> t = h.Slice((int)tableOffset);
				for (int i = 0; i < groups.Length; i++)
				{
					Span<byte> e = t.Slice(i * TableEntry, TableEntry);
					BinaryPrimitives.WriteInt64LittleEndian(e, groups[i].Offset);
					BinaryPrimitives.WriteInt32LittleEndian(e.Slice(8), groups[i].CompressedSize);
					BinaryPrimitives.WriteInt32LittleEndian(e.Slice(12), groups[i].RawSize);
					BinaryPrimitives.WriteInt32LittleEndian(e.Slice(16), groups[i].FirstCell);
					BinaryPrimitives.WriteInt32LittleEndian(e.Slice(20), groups[i].CellCount);
					BinaryPrimitives.WriteUInt64LittleEndian(e.Slice(24), groups[i].Hash);
				}
				fs.Position = 0;
				fs.Write(head, 0, head.Length);
			}
			ModelMemoryWatch.Check();
			File.Move(tmp, path, overwrite: true);
			ModelMemoryWatch.Saved();
		}
		catch
		{
			try
			{
				File.Delete(tmp);
			}
			catch
			{
			}
			throw;
		}
	}

	/// <summary>Encodes and compresses one group into a rented array; fills the group's sizes and hash.</summary>
	private static byte[] EncodeGroup(SourceVoxels.Cell[] cells, ref Group g, byte compression)
	{
		byte[] raw = ArrayPool<byte>.Shared.Rent(GroupBytes + 2 * MaxCellBytes);
		try
		{
			int len = 0;
			Span<ushort> idx = stackalloc ushort[4096];
			Span<byte> col = stackalloc byte[4096];
			int at = g.SourceCell, offset = g.SourceOffset;
			for (int i = 0; i < g.CellCount; i++)
			{
				if (len + MaxCellBytes > raw.Length)
				{
					byte[] bigger = ArrayPool<byte>.Shared.Rent(raw.Length * 2);
					raw.AsSpan(0, len).CopyTo(bigger);
					ArrayPool<byte>.Shared.Return(raw);
					raw = bigger;
				}
				len += EncodeCell(cells[at], offset, raw.AsSpan(len), idx, col);
				if (++offset == cells[at].Run)
				{
					offset = 0;
					at++;
				}
			}
			g.RawSize = len;
			g.Hash = Hash(raw.AsSpan(0, len));
			byte[] packed = ArrayPool<byte>.Shared.Rent(MaxCompressedLength(len, compression));
			g.CompressedSize = Compress(raw.AsSpan(0, len), packed, compression);
			return packed;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(raw);
		}
	}

	private static int EncodeCell(SourceVoxels.Cell c, int offset, Span<byte> o, Span<ushort> idx, Span<byte> col)
	{
		BinaryPrimitives.WriteInt32LittleEndian(o, c.X);
		BinaryPrimitives.WriteInt32LittleEndian(o.Slice(4), c.Y);
		BinaryPrimitives.WriteInt32LittleEndian(o.Slice(8), c.Z + offset);
		if (SourceVoxels.IsUniformFull(c))
		{
			o[12] = ShapeFull;
			o[13] = c.Col[0];
			return 14;
		}
		int n = SourceVoxels.Expand(c, idx, col);
		ReadOnlySpan<byte> colours = col.Slice(0, n);
		bool single = colours.IndexOfAnyExcept(colours[0]) < 0;
		int tag = single ? 0 : PerVoxelColour;
		int p = 13;
		if (n == 4096)
		{
			tag |= ShapeFull;
		}
		else if (2 + 2 * n < 512)
		{
			tag |= ShapeList;
			BinaryPrimitives.WriteUInt16LittleEndian(o.Slice(p), (ushort)n);
			p += 2;
			for (int k = 0; k < n; k++)
			{
				BinaryPrimitives.WriteUInt16LittleEndian(o.Slice(p), idx[k]);
				p += 2;
			}
		}
		else
		{
			tag |= ShapeBits;
			Span<byte> bits = o.Slice(p, 512);
			bits.Clear();
			for (int k = 0; k < n; k++)
			{
				int li = idx[k];
				bits[li >> 3] |= (byte)(1 << (li & 7));
			}
			p += 512;
		}
		o[12] = (byte)tag;
		if (single)
		{
			o[p++] = colours[0];
		}
		else
		{
			colours.CopyTo(o.Slice(p));
			p += n;
		}
		return p;
	}

	// ---------------------------------------------------------------- reading

	/// <summary>Reads the header: size, palette, block-grid flag. Throws when the file is not a valid model.</summary>
	public static Info ReadInfo(string path)
	{
		using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, ReadShare);
		return ReadInfo(handle);
	}

	private static Info ReadInfo(SafeFileHandle handle)
	{
		long fileSize = RandomAccess.GetLength(handle);
		byte[] head = new byte[FixedHeader + PaletteBytes + 4];
		if (fileSize < head.Length || ReadAt(handle, head, 0) != head.Length)
		{
			throw new InvalidDataException("Not a valid model file (too short)");
		}
		ReadOnlySpan<byte> h = head;
		uint magic = BinaryPrimitives.ReadUInt32LittleEndian(h);
		if (magic != Magic && magic != LegacyMagic)
		{
			throw new InvalidDataException("Not a compact model file");
		}
		ushort version = BinaryPrimitives.ReadUInt16LittleEndian(h.Slice(4));
		if (version != Version)
		{
			throw new InvalidDataException("Model file version " + version + " is newer than this mod understands");
		}
		Info info = new Info
		{
			Compression = h[6],
			BlockAligned = (h[7] & 1) != 0,
			VoxelCount = BinaryPrimitives.ReadInt64LittleEndian(h.Slice(8)),
			CellCount = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(16)),
			MinX = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(24)),
			MinY = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(28)),
			MinZ = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(32)),
			MaxX = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(36)),
			MaxY = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(40)),
			MaxZ = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(44)),
			FileSize = fileSize,
			Palette = new byte[256][]
		};
		int groupCount = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(20));
		for (int i = 0; i < 256; i++)
		{
			info.Palette[i] = h.Slice(FixedHeader + i * 4, 4).ToArray();
		}
		int noteLength = BinaryPrimitives.ReadInt32LittleEndian(h.Slice(FixedHeader + PaletteBytes));
		long tableOffset = head.Length + (long)noteLength;
		long dataOffset = tableOffset + (long)groupCount * TableEntry;
		if (info.CellCount < 0 || groupCount < 0 || noteLength < 0 || noteLength > (1 << 20) || dataOffset > fileSize || info.VoxelCount < 0)
		{
			throw new InvalidDataException("Model file header is damaged");
		}
		byte[] rest = new byte[noteLength + groupCount * TableEntry];
		if (ReadAt(handle, rest, head.Length) != rest.Length)
		{
			throw new InvalidDataException("Model file is cut short");
		}
		info.Note = Encoding.UTF8.GetString(rest, 0, noteLength);
		info.Groups = new Group[groupCount];
		info.DataLength = dataOffset;
		int nextCell = 0;
		for (int i = 0; i < groupCount; i++)
		{
			ReadOnlySpan<byte> e = rest.AsSpan(noteLength + i * TableEntry, TableEntry);
			Group g = new Group
			{
				Offset = BinaryPrimitives.ReadInt64LittleEndian(e),
				CompressedSize = BinaryPrimitives.ReadInt32LittleEndian(e.Slice(8)),
				RawSize = BinaryPrimitives.ReadInt32LittleEndian(e.Slice(12)),
				FirstCell = BinaryPrimitives.ReadInt32LittleEndian(e.Slice(16)),
				CellCount = BinaryPrimitives.ReadInt32LittleEndian(e.Slice(20)),
				Hash = BinaryPrimitives.ReadUInt64LittleEndian(e.Slice(24))
			};
			if (g.Offset < dataOffset || g.CompressedSize < 0 || g.RawSize < 0 || g.Offset + g.CompressedSize > fileSize || g.FirstCell != nextCell || g.CellCount < 0 || (long)g.CellCount * 14 > g.RawSize)
			{
				throw new InvalidDataException("Model file is damaged or cut short");
			}
			nextCell += g.CellCount;
			info.Groups[i] = g;
			info.DataLength = Math.Max(info.DataLength, g.Offset + g.CompressedSize);
		}
		if (nextCell != info.CellCount)
		{
			throw new InvalidDataException("Model file is damaged (cell count)");
		}
		return info;
	}

	/// <summary>Reads the voxels, group by group on all cores, straight into cells.</summary>
	internal static SourceVoxels Read(string path, out Info info, Action<float> progress = null)
	{
		using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, ReadShare, FileOptions.RandomAccess);
		Info head = ReadInfo(handle);
		info = head;
		List<SourceVoxels.Cell>[] groups = new List<SourceVoxels.Cell>[head.Groups.Length];
		long total = 0;
		int done = 0;
		Parallel.For(0, head.Groups.Length, () => new CellPages(), delegate (int gi, ParallelLoopState _, CellPages masks)
		{
			long local = 0;
			Group g = head.Groups[gi];
			byte[] raw = ReadGroup(handle, g, head.Compression);
			try
			{
				ReadOnlySpan<byte> r = raw.AsSpan(0, g.RawSize);
				int p = 0;
				Span<ushort> idx = stackalloc ushort[4096];
				List<SourceVoxels.Cell> cells = new List<SourceVoxels.Cell>();
				for (int i = 0; i < g.CellCount;)
				{
					int run = FullRun(r, p, g.CellCount - i);
					if (run > 1)
					{
						cells.Add(SourceVoxels.NewUniform(BinaryPrimitives.ReadInt32LittleEndian(r.Slice(p)), BinaryPrimitives.ReadInt32LittleEndian(r.Slice(p + 4)), BinaryPrimitives.ReadInt32LittleEndian(r.Slice(p + 8)), r[p + 13], run));
						local += 4096L * run;
						p += 14 * run;
						i += run;
						continue;
					}
					SourceVoxels.Cell cell = DecodeCell(r, ref p, idx, masks);
					cells.Add(cell);
					local += cell.Count;
					i++;
				}
				groups[gi] = cells;
				if (p != g.RawSize)
				{
					throw new InvalidDataException("Model file is damaged (group size)");
				}
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(raw);
			}
			progress?.Invoke((float)Interlocked.Increment(ref done) / head.Groups.Length);
			Interlocked.Add(ref total, local);
			return masks;
		}, _ => { });
		if (total != head.VoxelCount)
		{
			throw new InvalidDataException("Model file is damaged (voxel count)");
		}
		int n = 0;
		foreach (List<SourceVoxels.Cell> list in groups)
		{
			n += list.Count;
		}
		SourceVoxels.Cell[] all = new SourceVoxels.Cell[n];
		n = 0;
		for (int i = 0; i < groups.Length; i++)
		{
			groups[i].CopyTo(all, n);
			n += groups[i].Count;
			groups[i] = null;
		}
		SourceVoxels.SortCells(all);
		return new SourceVoxels
		{
			Cells = SourceVoxels.MergeRuns(all),
			Count = total
		};
	}

	/// <summary>How many full cells of one colour follow each other along z from byte <paramref name="p"/> on (at most <paramref name="max"/>).</summary>
	private static int FullRun(ReadOnlySpan<byte> r, int p, int max)
	{
		if (p + 14 > r.Length || r[p + 12] != ShapeFull)
		{
			return 0;
		}
		ReadOnlySpan<byte> first = r.Slice(p, 14);
		int z = BinaryPrimitives.ReadInt32LittleEndian(first.Slice(8));
		int n = 1;
		while (n < max && p + 14 * (n + 1) <= r.Length)
		{
			ReadOnlySpan<byte> next = r.Slice(p + 14 * n, 14);
			if (!next.Slice(0, 8).SequenceEqual(first.Slice(0, 8)) || BinaryPrimitives.ReadInt32LittleEndian(next.Slice(8)) != z + n || next[12] != ShapeFull || next[13] != first[13])
			{
				break;
			}
			n++;
		}
		return n;
	}

	/// <summary>
	/// Calls <paramref name="visitor"/> for every voxel with its position (the file's coordinates, see
	/// <see cref="Info"/> for their box) and palette index. One group is in memory at a time. For scripts
	/// that want the voxels of a saved model.
	/// </summary>
	public static void Visit(string path, GeneratedShape.VoxelVisitor visitor)
	{
		using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, ReadShare, FileOptions.SequentialScan);
		Info head = ReadInfo(handle);
		ushort[] idx = new ushort[4096];
		byte[] col = new byte[4096];
		foreach (Group g in head.Groups)
		{
			byte[] raw = ReadGroup(handle, g, head.Compression);
			try
			{
				int p = 0;
				for (int i = 0; i < g.CellCount; i++)
				{
					SourceVoxels.Cell cell = DecodeCell(raw.AsSpan(0, g.RawSize), ref p, idx);
					int bx = cell.X << 4;
					int by = cell.Y << 4;
					int bz = cell.Z << 4;
					int n = SourceVoxels.Expand(cell, idx, col);
					for (int k = 0; k < n; k++)
					{
						int li = idx[k];
						visitor(bx + (li >> 8), by + ((li >> 4) & 15), bz + (li & 15), col[k]);
					}
				}
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(raw);
			}
		}
	}

	/// <summary>The raw bytes of a group in a rented array (checked against the stored hash).</summary>
	private static byte[] ReadGroup(SafeFileHandle handle, Group g, byte compression)
	{
		byte[] packed = ArrayPool<byte>.Shared.Rent(Math.Max(1, g.CompressedSize));
		byte[] raw = ArrayPool<byte>.Shared.Rent(Math.Max(1, g.RawSize));
		bool ok = false;
		try
		{
			if (ReadAt(handle, packed.AsSpan(0, g.CompressedSize), g.Offset) != g.CompressedSize)
			{
				throw new InvalidDataException("Model file is cut short");
			}
			if (Decompress(packed.AsSpan(0, g.CompressedSize), raw.AsSpan(0, g.RawSize), compression) != g.RawSize || Hash(raw.AsSpan(0, g.RawSize)) != g.Hash)
			{
				throw new InvalidDataException("Model file is damaged (a group does not match its checksum)");
			}
			ok = true;
			return raw;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(packed);
			if (!ok)
			{
				ArrayPool<byte>.Shared.Return(raw);
			}
		}
	}

	private static SourceVoxels.Cell DecodeCell(ReadOnlySpan<byte> r, ref int p, Span<ushort> idx, CellPages masks = null)
	{
		if (p + 14 > r.Length)
		{
			throw new InvalidDataException("Model file is damaged (cell)");
		}
		int x = BinaryPrimitives.ReadInt32LittleEndian(r.Slice(p));
		int y = BinaryPrimitives.ReadInt32LittleEndian(r.Slice(p + 4));
		int z = BinaryPrimitives.ReadInt32LittleEndian(r.Slice(p + 8));
		int tag = r[p + 12];
		p += 13;
		bool perVoxel = (tag & PerVoxelColour) != 0;
		int shape = tag & 3;
		if (shape == ShapeFull)
		{
			if (!perVoxel)
			{
				return SourceVoxels.NewUniform(x, y, z, r[p++]);
			}
			if (p + 4096 > r.Length)
			{
				throw new InvalidDataException("Model file is damaged (cell)");
			}
			SourceVoxels.Cell full = SourceVoxels.NewFull(x, y, z, r.Slice(p, 4096), masks);
			p += 4096;
			return full;
		}
		int n;
		if (shape == ShapeList)
		{
			n = BinaryPrimitives.ReadUInt16LittleEndian(r.Slice(p));
			p += 2;
			if (n == 0 || n > 4096 || p + 2 * n > r.Length)
			{
				throw new InvalidDataException("Model file is damaged (cell)");
			}
			int prev = -1;
			for (int k = 0; k < n; k++)
			{
				int li = BinaryPrimitives.ReadUInt16LittleEndian(r.Slice(p));
				p += 2;
				if (li <= prev || li > 4095)
				{
					throw new InvalidDataException("Model file is damaged (cell)");
				}
				prev = li;
				idx[k] = (ushort)li;
			}
		}
		else if (shape == ShapeBits)
		{
			if (p + 512 > r.Length)
			{
				throw new InvalidDataException("Model file is damaged (cell)");
			}
			ReadOnlySpan<ulong> words = MemoryMarshal.Cast<byte, ulong>(r.Slice(p, 512));
			p += 512;
			n = 0;
			for (int w = 0; w < 64; w++)
			{
				ulong word = BitConverter.IsLittleEndian ? words[w] : BinaryPrimitives.ReverseEndianness(words[w]);
				while (word != 0)
				{
					idx[n++] = (ushort)((w << 6) | BitOperations.TrailingZeroCount(word));
					word &= word - 1;
				}
			}
			if (n == 0)
			{
				throw new InvalidDataException("Model file is damaged (cell)");
			}
		}
		else
		{
			throw new InvalidDataException("Model file is damaged (cell)");
		}
		if (p + (perVoxel ? n : 1) > r.Length)
		{
			throw new InvalidDataException("Model file is damaged (cell)");
		}
		SourceVoxels.Cell cell;
		if (perVoxel)
		{
			cell = SourceVoxels.NewCell(x, y, z, idx.Slice(0, n), r.Slice(p, n), 0, masks);
			p += n;
		}
		else
		{
			cell = SourceVoxels.NewCell(x, y, z, idx.Slice(0, n), default, r[p++], masks);
		}
		return cell;
	}

	// ---------------------------------------------------------------- materials (extras)

	/// <summary>
	/// How model files are opened for reading: others may read them and rewrite their extras meanwhile — the
	/// voxels a reader reads are never changed in place.
	/// </summary>
	private const FileShare ReadShare = FileShare.ReadWrite | FileShare.Delete;

	/// <summary>The model's materials; null when the file has none (an .acm, or a damaged tail).</summary>
	public static ModelExtras ReadExtras(string path)
	{
		return ReadExtras(path, out _);
	}

	/// <summary>
	/// The model's materials, or null. <paramref name="dataLength"/> is where the voxels end: the size of the
	/// model itself, which does not change with its materials (the file length when there is no valid tail).
	/// </summary>
	public static ModelExtras ReadExtras(string path, out long dataLength)
	{
		using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, ReadShare);
		return ReadExtras(handle, out dataLength);
	}

	private static ModelExtras ReadExtras(SafeFileHandle handle, out long dataLength)
	{
		long length = RandomAccess.GetLength(handle);
		dataLength = length;
		const long minStart = FixedHeader + PaletteBytes + 4;
		if (length < minStart + TailBytes)
		{
			return null;
		}
		Span<byte> head = stackalloc byte[4];
		if (ReadAt(handle, head, 0) != 4)
		{
			return null;
		}
		uint magic = BinaryPrimitives.ReadUInt32LittleEndian(head);
		if (magic != Magic && magic != LegacyMagic)
		{
			return null;
		}
		Span<byte> t = stackalloc byte[TailBytes];
		if (ReadAt(handle, t, length - TailBytes) != TailBytes || BinaryPrimitives.ReadUInt32LittleEndian(t.Slice(12)) != TailMagic)
		{
			return null;
		}
		long start = BinaryPrimitives.ReadInt64LittleEndian(t);
		long size = length - TailBytes - start;
		if (start < minStart || size < 0 || size > MaxExtrasBytes)
		{
			return null;
		}
		byte[] body = new byte[size];
		if (ReadAt(handle, body, start) != size || TailChecksum(body, start) != BinaryPrimitives.ReadUInt32LittleEndian(t.Slice(8)))
		{
			return null;
		}
		ModelExtras extras;
		try
		{
			extras = DecodeExtras(body);
		}
		catch
		{
			return null;
		}
		dataLength = start;
		return extras;
	}

	/// <summary>
	/// Replaces the model's materials. Only the end of the file is rewritten — the voxels stay where they are,
	/// so this is instant for a model of any size — and the file keeps its modification time: the model
	/// itself did not change, and whatever was worked out from its voxels stays valid.
	/// </summary>
	public static void WriteExtras(string path, ModelExtras extras)
	{
		DateTime mtime = File.GetLastWriteTimeUtc(path);
		using (SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, ReadShare))
		{
			Info info = ReadInfo(handle);
			byte[] tail = EncodeTail(extras, info.DataLength);
			RandomAccess.Write(handle, tail, info.DataLength);
			RandomAccess.SetLength(handle, info.DataLength + tail.Length);
			RandomAccess.FlushToDisk(handle);
		}
		try
		{
			File.SetLastWriteTimeUtc(path, mtime);
		}
		catch
		{
		}
	}

	/// <summary>Extras and tail as they go after the voxels, which end at <paramref name="start"/>.</summary>
	private static byte[] EncodeTail(ModelExtras extras, long start)
	{
		byte[] body = EncodeExtras(extras);
		byte[] tail = new byte[body.Length + TailBytes];
		body.CopyTo(tail, 0);
		Span<byte> t = tail.AsSpan(body.Length);
		BinaryPrimitives.WriteInt64LittleEndian(t, start);
		BinaryPrimitives.WriteUInt32LittleEndian(t.Slice(8), TailChecksum(body, start));
		BinaryPrimitives.WriteUInt32LittleEndian(t.Slice(12), TailMagic);
		return tail;
	}

	internal static uint TailChecksum(byte[] body, long start)
	{
		ulong h = Hash(body) ^ ((ulong)start * 0x9E3779B97F4A7C15UL);
		return (uint)(h ^ (h >> 32));
	}

	/// <summary>
	/// The extras' bytes. The same materials always give the same bytes (entries are sorted), so comparing
	/// them tells whether anything changed.
	/// </summary>
	internal static byte[] EncodeExtras(ModelExtras extras)
	{
		using MemoryStream ms = new MemoryStream();
		if (extras != null)
		{
			if (extras.Current != null && !extras.Current.IsEmpty)
			{
				Section(ms, SectionMaterials, w => PutMapping(w, extras.Current));
			}
			if (extras.Original != null && !extras.Original.IsEmpty)
			{
				Section(ms, SectionOriginal, w => PutMapping(w, extras.Original));
			}
			if (extras.Rules != null && !extras.Rules.IsEmpty)
			{
				Section(ms, SectionRules, w => PutRules(w, extras.Rules));
			}
			if (!string.IsNullOrEmpty(extras.CatalogId))
			{
				Section(ms, SectionCatalog, w => w.Write(extras.CatalogId));
			}
		}
		return ms.ToArray();
	}

	private static void Section(MemoryStream ms, uint tag, Action<BinaryWriter> write)
	{
		using MemoryStream part = new MemoryStream();
		using (BinaryWriter w = new BinaryWriter(part, Encoding.UTF8, leaveOpen: true))
		{
			write(w);
		}
		Span<byte> h = stackalloc byte[8];
		BinaryPrimitives.WriteUInt32LittleEndian(h, tag);
		BinaryPrimitives.WriteInt32LittleEndian(h.Slice(4), (int)part.Length);
		ms.Write(h);
		part.WriteTo(ms);
	}

	/// <summary>Capture facing, then colour index → block code, by index.</summary>
	private static void PutMapping(BinaryWriter w, MaterialMapping m)
	{
		List<byte> keys = new List<byte>(m.Assignments.Keys);
		keys.Sort();
		w.Write(m.CaptureFacing);
		w.Write((ushort)keys.Count);
		foreach (byte k in keys)
		{
			w.Write(k);
			w.Write(m.Assignments[k] ?? "");
		}
	}

	private static MaterialMapping GetMapping(BinaryReader r)
	{
		MaterialMapping m = new MaterialMapping { CaptureFacing = r.ReadInt32() };
		int n = r.ReadUInt16();
		for (int i = 0; i < n; i++)
		{
			byte k = r.ReadByte();
			string code = r.ReadString();
			if (code.Length > 0)
			{
				m.Assignments[k] = code;
			}
		}
		return m;
	}

	/// <summary>Block code, flags (1 = switched off, 2 = replaced), the replacement.</summary>
	private static void PutRules(BinaryWriter w, MaterialRuleSet rules)
	{
		List<string> codes = new List<string>();
		foreach (KeyValuePair<string, MaterialRule> kv in rules.ByCode)
		{
			if (kv.Value != null && !kv.Value.IsDefault)
			{
				codes.Add(kv.Key);
			}
		}
		codes.Sort(StringComparer.OrdinalIgnoreCase);
		w.Write((ushort)codes.Count);
		foreach (string code in codes)
		{
			MaterialRule rule = rules.ByCode[code];
			bool replaced = !string.IsNullOrEmpty(rule.ReplaceWith);
			w.Write(code);
			w.Write((byte)((rule.Disabled ? 1 : 0) | (replaced ? 2 : 0)));
			if (replaced)
			{
				w.Write(rule.ReplaceWith);
			}
		}
	}

	private static MaterialRuleSet GetRules(BinaryReader r)
	{
		MaterialRuleSet set = new MaterialRuleSet();
		int n = r.ReadUInt16();
		for (int i = 0; i < n; i++)
		{
			string code = r.ReadString();
			byte flags = r.ReadByte();
			string replace = ((flags & 2) != 0) ? r.ReadString() : null;
			set.ByCode[code] = new MaterialRule { Disabled = (flags & 1) != 0, ReplaceWith = replace };
		}
		return set;
	}

	private static ModelExtras DecodeExtras(byte[] body)
	{
		ModelExtras extras = new ModelExtras();
		int p = 0;
		while (p + 8 <= body.Length)
		{
			uint tag = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(p));
			int len = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(p + 4));
			if (len < 0 || len > body.Length - p - 8)
			{
				throw new InvalidDataException("Model file extras are damaged");
			}
			using (BinaryReader r = new BinaryReader(new MemoryStream(body, p + 8, len, writable: false), Encoding.UTF8))
			{
				switch (tag)
				{
				case SectionMaterials:
					extras.Current = GetMapping(r);
					break;
				case SectionOriginal:
					extras.Original = GetMapping(r);
					break;
				case SectionRules:
					extras.Rules = GetRules(r);
					break;
				case SectionCatalog:
					extras.CatalogId = r.ReadString();
					break;
				}
			}
			p += 8 + len;
		}
		if (p != body.Length)
		{
			throw new InvalidDataException("Model file extras are damaged");
		}
		return extras;
	}

	// ---------------------------------------------------------------- helpers

	private static int ReadAt(SafeFileHandle handle, Span<byte> buffer, long offset)
	{
		int got = 0;
		while (got < buffer.Length)
		{
			int r = RandomAccess.Read(handle, buffer.Slice(got), offset + got);
			if (r <= 0)
			{
				break;
			}
			got += r;
		}
		return got;
	}

	private static int MaxCompressedLength(int rawLength, byte compression)
	{
		return compression switch
		{
			CompressionBrotli => BrotliEncoder.GetMaxCompressedLength(rawLength),
			CompressionDeflate => rawLength + rawLength / 1000 + 256,
			_ => rawLength,
		};
	}

	private static int Compress(ReadOnlySpan<byte> raw, byte[] dest, byte compression)
	{
		switch (compression)
		{
		case CompressionBrotli:
			if (!BrotliEncoder.TryCompress(raw, dest, out int written, BrotliQuality, 22))
			{
				throw new IOException("Compression failed");
			}
			return written;
		case CompressionDeflate:
		{
			using MemoryStream ms = new MemoryStream(dest, 0, dest.Length, writable: true);
			using (DeflateStream ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
			{
				ds.Write(raw);
			}
			return (int)ms.Position;
		}
		default:
			raw.CopyTo(dest);
			return raw.Length;
		}
	}

	private static int Decompress(ReadOnlySpan<byte> packed, Span<byte> raw, byte compression)
	{
		switch (compression)
		{
		case CompressionBrotli:
			return BrotliDecoder.TryDecompress(packed, raw, out int written) ? written : -1;
		case CompressionDeflate:
		{
			unsafe
			{
				fixed (byte* p = packed)
				{
					using UnmanagedMemoryStream ms = new UnmanagedMemoryStream(p, packed.Length);
					using DeflateStream ds = new DeflateStream(ms, CompressionMode.Decompress);
					int got = 0;
					while (got < raw.Length)
					{
						int r = ds.Read(raw.Slice(got));
						if (r <= 0)
						{
							break;
						}
						got += r;
					}
					// Anything left over means the sizes do not match.
					return (got == raw.Length && ds.ReadByte() < 0) ? got : -1;
				}
			}
		}
		case CompressionNone:
			if (packed.Length != raw.Length)
			{
				return -1;
			}
			packed.CopyTo(raw);
			return raw.Length;
		default:
			throw new InvalidDataException("Model file uses a compression this mod does not know");
		}
	}

	/// <summary>Checksum of a group's raw bytes (multiply-xor over 8-byte words).</summary>
	private static ulong Hash(ReadOnlySpan<byte> data)
	{
		ulong h = 0xCBF29CE484222325UL ^ (ulong)data.Length;
		ReadOnlySpan<ulong> words = MemoryMarshal.Cast<byte, ulong>(data.Slice(0, data.Length & ~7));
		for (int i = 0; i < words.Length; i++)
		{
			ulong w = BitConverter.IsLittleEndian ? words[i] : BinaryPrimitives.ReverseEndianness(words[i]);
			h = BitOperations.RotateLeft((h ^ w) * 0x9E3779B97F4A7C15UL, 29);
		}
		for (int i = data.Length & ~7; i < data.Length; i++)
		{
			h = (h ^ data[i]) * 0x100000001B3UL;
		}
		h ^= h >> 32;
		return h * 0xD6E8FEB86659FD93UL;
	}
}
