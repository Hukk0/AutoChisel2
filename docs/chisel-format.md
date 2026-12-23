# The .chisel model format

`.chisel` is the model file of Auto Chisel 2. It stores the same thing a MagicaVoxel `.vox` stores (voxel positions, a palette index per voxel and a 256-colour palette) plus the blocks the player assigned to the colours, so a model sent to someone arrives with its materials.

It is made for big models. A `.vox` spends 4 bytes on every voxel and has a size limit of 256 per side; a `.chisel` stores the model in 16×16×16 cells, a full cell of one colour takes 14 bytes, and groups of cells are compressed separately, so files are read and written in parallel and a model of billions of voxels fits into a few megabytes.

**The format is public.** Anyone may read and write `.chisel` files in their own programs, mods and tools, free of charge and without asking. This document may be copied and translated.

Older versions of the mod wrote `.acm` files: the same layout with the magic `ACM1` and no materials. They are read the same way.

## Overview

All numbers are little endian. Offsets are from the start of the file.

| Part | Size | Contents |
|---|---|---|
| Header | 48 | magic, version, compression, flags, counts, bounds |
| Palette | 1024 | 256 × RGBA |
| Note | 4 + n | length (int32) + UTF-8 text |
| Group table | 32 × groups | where each group of cells is |
| Groups | | compressed runs of encoded cells |
| Extras | | sections with materials (optional) |
| Tail | 16 | where the extras start, their checksum, `CHSX` (optional) |

Coordinates are the game's: **X** east, **Y** up, **Z** south. Voxel coordinates may be negative.

## Header (48 bytes)

| Offset | Type | Field |
|---|---|---|
| 0 | uint32 | magic `0x4C534843` = ASCII `CHSL` (`ACM1` in an old `.acm`) |
| 4 | uint16 | version, currently `1` |
| 6 | uint8 | compression of the groups: `0` none, `1` Deflate (raw, RFC 1951), `2` Brotli |
| 7 | uint8 | flags: bit 0 = block aligned (keep the model on the 16-voxel grid it was drawn on; otherwise empty margins may be cut off when placing) |
| 8 | int64 | number of voxels |
| 16 | int32 | number of cells |
| 20 | int32 | number of groups |
| 24 | int32 × 3 | minimum voxel X, Y, Z (inclusive) |
| 36 | int32 × 3 | maximum voxel X, Y, Z (inclusive) |

A reader should refuse a version it does not know.

## Palette (1024 bytes)

256 entries of 4 bytes: R, G, B, A. A voxel's colour is `palette[index]`. Index 0 is not a colour: voxels use 1–255.

## Note

An int32 length (at most 1 MiB) and that many bytes of UTF-8 text: where the model came from (`shape`, an import, a copy). Free form; may be empty.

## Group table

One 32-byte entry per group, right after the note:

| Offset | Type | Field |
|---|---|---|
| 0 | int64 | offset of the compressed group in the file |
| 8 | int32 | compressed size |
| 12 | int32 | raw (decompressed) size |
| 16 | int32 | index of the group's first cell (cells are numbered across the whole file) |
| 20 | int32 | number of cells in the group |
| 24 | uint64 | hash of the raw bytes, see [Hash](#hash) |

The first group starts at `first cell = 0`, every next one where the previous ended, and the cell counts add up to the header's cell count. Groups are independent: they can be decompressed and decoded in any order, on any number of threads. The writer closes a group at 1 MiB of raw data or 8192 cells.

## Cells

A decompressed group is its cells one after another. A cell covers 16×16×16 voxels.

| Offset | Type | Field |
|---|---|---|
| 0 | int32 | cell X (voxel X >> 4) |
| 4 | int32 | cell Y |
| 8 | int32 | cell Z |
| 12 | uint8 | tag |
| 13 | | shape, then colours |

Tag bits:

- bits 0–1, **shape**:
  - `0` full: all 4096 voxels are filled, nothing follows for the shape;
  - `1` bits: 512 bytes, one bit per voxel, bit `i` is `bytes[i >> 3] >> (i & 7) & 1`;
  - `2` list: uint16 count `n`, then `n` uint16 local indices, strictly ascending.
- bit 2, **colours**: `0` one colour for the whole cell (1 byte), `1` one byte per filled voxel, in ascending local index order.

The **local index** of a voxel in its cell is `x << 8 | y << 4 | z`, with `x`, `y`, `z` from 0 to 15. The voxel's coordinates are `cellX * 16 + x`, `cellY * 16 + y`, `cellZ * 16 + z`.

So a solid cell of one colour is 14 bytes: coordinates, tag `0`, colour. Empty cells are not stored. The writer uses the list shape when `2 + 2n < 512`, else bits.

## Extras and tail

The voxels end where the last group ends. Then come the extras and a 16-byte tail:

| Offset (from the end) | Type | Field |
|---|---|---|
| −16 | int64 | offset where the extras start |
| −8 | uint32 | checksum of the extras, see [Hash](#hash) |
| −4 | uint32 | magic `0x58534843` = ASCII `CHSX` |

A file without a valid tail (wrong magic, bad offset or checksum, an `.acm`) is a model without materials. The extras are at most 16 MiB.

Because the extras come last, changing a model's materials rewrites only the end of the file. The mod keeps the file's modification time when it does that, since the voxels did not change.

The extras are sections, one after another:

| Type | Field |
|---|---|
| uint32 | tag |
| int32 | length of the payload |
| bytes | payload |

A reader skips tags it does not know. Strings below are .NET `BinaryWriter` strings: a length in bytes as a 7-bit encoded integer (LEB128, unsigned), then UTF-8.

### `MATS` (`0x5354414D`): materials

The blocks the player chose for the colours.

| Type | Field |
|---|---|
| int32 | front side: the side of the model that faced the player when it was copied from the world, `1` north, `2` east, `3` south (the default), `4` west |
| uint16 | count |
| per entry: uint8 | palette index |
| per entry: string | block code, for example `game:rock-granite` |

Entries are sorted by palette index.

### `ORIG` (`0x4749524F`): original materials

Same layout as `MATS`: the blocks a model had when it was made (copied from the world, generated with materials). The player can go back to them.

### `RULE` (`0x454C5552`): material rules

Per block code: switched off, or replaced by another block.

| Type | Field |
|---|---|
| uint16 | count |
| per entry: string | block code |
| per entry: uint8 | flags: bit 0 switched off, bit 1 replaced |
| per entry: string | replacement block code, only when bit 1 is set |

Entries are sorted by code, case-insensitive.

### `CTLG` (`0x474C5443`): online catalog

The id of a model downloaded from the mod's online catalog, one string. Models made in any other way do not have this section.

## Hash

The group hash (and the base of the tail checksum), over a byte array `data` of length `len`:

```
h = 0xCBF29CE484222325 XOR len
for each whole 8-byte word w (little endian):
    h = rotl64((h XOR w) * 0x9E3779B97F4A7C15, 29)
for each remaining byte b:
    h = (h XOR b) * 0x100000001B3
h = h XOR (h >> 32)
hash = h * 0xD6E8FEB86659FD93
```

All arithmetic is unsigned 64-bit, wrapping.

The tail checksum, for the extras bytes `body` that start at offset `start`:

```
h = hash(body) XOR (start * 0x9E3779B97F4A7C15)
checksum = uint32(h XOR (h >> 32))
```

## Reading a file, step by step

1. Read 1076 bytes: header, palette and the note length. Check the magic and version.
2. Read the note and the group table.
3. For every group: read `compressed size` bytes at its offset, decompress them to `raw size` bytes, check the hash.
4. Decode the cells of the group one after another.
5. For materials: read the last 16 bytes; if they end with `CHSX`, read the extras from their offset up to the tail, check the checksum and read the sections.

## Reference reader (C#)

A minimal reader with no dependencies beyond .NET. It calls `voxel(x, y, z, paletteIndex)` for every voxel.

```csharp
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

public static class ChiselReader
{
    public static byte[][] Read(string path, Action<int, int, int, byte> voxel)
    {
        byte[] f = File.ReadAllBytes(path);
        ReadOnlySpan<byte> s = f;
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(s);
        if (magic != 0x4C534843 && magic != 0x314D4341) throw new InvalidDataException("not a .chisel file");
        if (BinaryPrimitives.ReadUInt16LittleEndian(s[4..]) != 1) throw new InvalidDataException("unknown version");
        byte compression = f[6];
        int groups = BinaryPrimitives.ReadInt32LittleEndian(s[20..]);
        var palette = new byte[256][];
        for (int i = 0; i < 256; i++) palette[i] = s.Slice(48 + i * 4, 4).ToArray();
        int noteLength = BinaryPrimitives.ReadInt32LittleEndian(s[1072..]);
        int table = 1076 + noteLength;
        for (int g = 0; g < groups; g++)
        {
            ReadOnlySpan<byte> e = s.Slice(table + g * 32, 32);
            long offset = BinaryPrimitives.ReadInt64LittleEndian(e);
            int packed = BinaryPrimitives.ReadInt32LittleEndian(e[8..]);
            int rawSize = BinaryPrimitives.ReadInt32LittleEndian(e[12..]);
            int cells = BinaryPrimitives.ReadInt32LittleEndian(e[20..]);
            byte[] raw = Decompress(f.AsSpan((int)offset, packed), rawSize, compression);
            int p = 0;
            for (int c = 0; c < cells; c++) p = Cell(raw, p, voxel);
        }
        return palette;
    }

    static int Cell(byte[] r, int p, Action<int, int, int, byte> voxel)
    {
        ReadOnlySpan<byte> s = r;
        int cx = BinaryPrimitives.ReadInt32LittleEndian(s[p..]) * 16;
        int cy = BinaryPrimitives.ReadInt32LittleEndian(s[(p + 4)..]) * 16;
        int cz = BinaryPrimitives.ReadInt32LittleEndian(s[(p + 8)..]) * 16;
        int tag = r[p + 12];
        p += 13;
        int[] idx;
        switch (tag & 3)
        {
            case 0:
                idx = new int[4096];
                for (int i = 0; i < 4096; i++) idx[i] = i;
                break;
            case 1:
            {
                var list = new System.Collections.Generic.List<int>();
                for (int i = 0; i < 4096; i++) if ((r[p + (i >> 3)] >> (i & 7) & 1) != 0) list.Add(i);
                idx = list.ToArray();
                p += 512;
                break;
            }
            default:
            {
                int n = BinaryPrimitives.ReadUInt16LittleEndian(s[p..]);
                p += 2;
                idx = new int[n];
                for (int i = 0; i < n; i++, p += 2) idx[i] = BinaryPrimitives.ReadUInt16LittleEndian(s[p..]);
                break;
            }
        }
        bool perVoxel = (tag & 4) != 0;
        byte one = perVoxel ? (byte)0 : r[p++];
        for (int i = 0; i < idx.Length; i++)
        {
            int li = idx[i];
            voxel(cx + (li >> 8), cy + (li >> 4 & 15), cz + (li & 15), perVoxel ? r[p + i] : one);
        }
        return perVoxel ? p + idx.Length : p;
    }

    static byte[] Decompress(ReadOnlySpan<byte> packed, int rawSize, byte compression)
    {
        var raw = new byte[rawSize];
        switch (compression)
        {
            case 0: packed.CopyTo(raw); break;
            case 1:
                using (var ds = new DeflateStream(new MemoryStream(packed.ToArray()), CompressionMode.Decompress))
                    ds.ReadExactly(raw);
                break;
            case 2:
                if (!BrotliDecoder.TryDecompress(packed, raw, out int n) || n != rawSize) throw new InvalidDataException("bad group");
                break;
            default: throw new InvalidDataException("unknown compression");
        }
        return raw;
    }
}
```

This reader skips the hashes and the extras for brevity. The mod's own reader and writer are in [`AutomaticChiselling/CompactModelFile.cs`](../AutomaticChiselling/CompactModelFile.cs).

## Converting

The mod's **Converter** tab turns a `.chisel` into a `.vox` (for MagicaVoxel and other editors) or a WorldEdit `.json` schematic, and back. A `.vox` dropped into the models folder is converted to `.chisel` when materials are assigned to it.
