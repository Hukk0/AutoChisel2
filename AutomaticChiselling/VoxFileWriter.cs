using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AutomaticChiselling;

public static class VoxFileWriter
{
	public struct VoxModelChunk
	{
		public byte[,,] Voxels;

		public int TX;

		public int TY;

		public int TZ;
	}

	private const int VERSION = 150;

	public const int AutoChunkSize = 200;

	public static void Write(string filePath, GeneratedShape shape, bool blockAligned = false)
	{
		if (shape == null || shape.Voxels == null)
		{
			throw new ArgumentException("Shape is null or empty");
		}
		int sizeX = shape.Voxels.GetLength(0);
		int sizeY = shape.Voxels.GetLength(1);
		int sizeZ = shape.Voxels.GetLength(2);
		List<byte[]> entries = new List<byte[]>();
		for (int i = 0; i < sizeX; i++)
		{
			for (int j = 0; j < sizeY; j++)
			{
				for (int k = 0; k < sizeZ; k++)
				{
					byte b = shape.Voxels[i, j, k];
					if (b != 0)
					{
						int num = i;
						int num2 = sizeZ - 1 - k;
						int num3 = j;
						entries.Add(new byte[4]
						{
							(byte)num,
							(byte)num2,
							(byte)num3,
							b
						});
					}
				}
			}
		}
		using FileStream output = new FileStream(filePath, FileMode.Create, FileAccess.Write);
		using BinaryWriter binaryWriter = new BinaryWriter(output, Encoding.ASCII);
		binaryWriter.Write(Encoding.ASCII.GetBytes("VOX "));
		binaryWriter.Write(150);
		using MemoryStream memoryStream = new MemoryStream();
		using BinaryWriter binaryWriter2 = new BinaryWriter(memoryStream);
		WriteChunk(binaryWriter2, "SIZE", delegate(BinaryWriter sw)
		{
			sw.Write(sizeX);
			sw.Write(sizeZ);
			sw.Write(sizeY);
		});
		WriteChunk(binaryWriter2, "XYZI", delegate(BinaryWriter sw)
		{
			sw.Write(entries.Count);
			foreach (byte[] item in entries)
			{
				sw.Write(item);
			}
		});
		WriteChunk(binaryWriter2, "RGBA", delegate(BinaryWriter sw)
		{
			for (int l = 0; l < 256; l++)
			{
				byte[] array2 = null;
				if (shape.Palette != null && l + 1 < shape.Palette.Length)
				{
					array2 = shape.Palette[l + 1];
				}
				if (array2 == null)
				{
					array2 = new byte[4];
				}
				sw.Write(array2[0]);
				sw.Write(array2[1]);
				sw.Write(array2[2]);
				sw.Write((array2.Length >= 4) ? array2[3] : byte.MaxValue);
			}
		});
		if (blockAligned)
		{
			WriteChunk(binaryWriter2, "ACBA", delegate(BinaryWriter sw)
			{
				sw.Write(1);
			});
		}
		binaryWriter2.Flush();
		byte[] array = memoryStream.ToArray();
		binaryWriter.Write(Encoding.ASCII.GetBytes("MAIN"));
		binaryWriter.Write(0);
		binaryWriter.Write(array.Length);
		binaryWriter.Write(array);
	}

	public static void WriteMulti(string filePath, List<VoxModelChunk> chunks, byte[][] palette, bool blockAligned = false)
	{
		if (chunks == null || chunks.Count == 0)
		{
			throw new ArgumentException("No model chunks to write");
		}
		using FileStream output = new FileStream(filePath, FileMode.Create, FileAccess.Write);
		using BinaryWriter binaryWriter = new BinaryWriter(output, Encoding.ASCII);
		binaryWriter.Write(Encoding.ASCII.GetBytes("VOX "));
		binaryWriter.Write(150);
		using MemoryStream memoryStream = new MemoryStream();
		using BinaryWriter binaryWriter2 = new BinaryWriter(memoryStream);
		foreach (VoxModelChunk chunk in chunks)
		{
			byte[,,] voxels = chunk.Voxels;
			int sizeX = voxels.GetLength(0);
			int sizeY = voxels.GetLength(1);
			int sizeZ = voxels.GetLength(2);
			List<byte[]> entries = new List<byte[]>();
			for (int i = 0; i < sizeX; i++)
			{
				for (int j = 0; j < sizeY; j++)
				{
					for (int k = 0; k < sizeZ; k++)
					{
						byte b = voxels[i, j, k];
						if (b != 0)
						{
							int num = i;
							int num2 = sizeZ - 1 - k;
							int num3 = j;
							entries.Add(new byte[4]
							{
								(byte)num,
								(byte)num2,
								(byte)num3,
								b
							});
						}
					}
				}
			}
			WriteChunk(binaryWriter2, "SIZE", delegate(BinaryWriter sw)
			{
				sw.Write(sizeX);
				sw.Write(sizeZ);
				sw.Write(sizeY);
			});
			WriteChunk(binaryWriter2, "XYZI", delegate(BinaryWriter sw)
			{
				sw.Write(entries.Count);
				foreach (byte[] item2 in entries)
				{
					sw.Write(item2);
				}
			});
		}
		WriteChunk(binaryWriter2, "RGBA", delegate(BinaryWriter sw)
		{
			for (int l = 0; l < 256; l++)
			{
				byte[] array2 = null;
				if (palette != null && l + 1 < palette.Length)
				{
					array2 = palette[l + 1];
				}
				if (array2 == null)
				{
					array2 = new byte[4];
				}
				sw.Write(array2[0]);
				sw.Write(array2[1]);
				sw.Write(array2[2]);
				sw.Write((array2.Length >= 4) ? array2[3] : byte.MaxValue);
			}
		});
		if (blockAligned)
		{
			WriteChunk(binaryWriter2, "ACBA", delegate(BinaryWriter sw)
			{
				sw.Write(1);
			});
		}
		List<int> groupChildren = new List<int>();
		int num4 = 2;
		List<(int, int, int, int, int, int)> list = new List<(int, int, int, int, int, int)>();
		for (int num5 = 0; num5 < chunks.Count; num5++)
		{
			int num6 = num4++;
			int item = num4++;
			groupChildren.Add(num6);
			list.Add((num6, item, num5, chunks[num5].TX, chunks[num5].TY, chunks[num5].TZ));
		}
		WriteChunk(binaryWriter2, "nTRN", delegate(BinaryWriter sw)
		{
			sw.Write(0);
			WriteDict(sw, null);
			sw.Write(1);
			sw.Write(-1);
			sw.Write(-1);
			sw.Write(1);
			WriteDict(sw, new Dictionary<string, string> { { "_t", "0 0 0" } });
		});
		WriteChunk(binaryWriter2, "nGRP", delegate(BinaryWriter sw)
		{
			sw.Write(1);
			WriteDict(sw, null);
			sw.Write(groupChildren.Count);
			foreach (int item3 in groupChildren)
			{
				sw.Write(item3);
			}
		});
		foreach (var n in list)
		{
			WriteChunk(binaryWriter2, "nTRN", delegate(BinaryWriter sw)
			{
				sw.Write(n.Item1);
				WriteDict(sw, null);
				sw.Write(n.Item2);
				sw.Write(-1);
				sw.Write(-1);
				sw.Write(1);
				WriteDict(sw, new Dictionary<string, string> { 
				{
					"_t",
					$"{n.Item4} {n.Item5} {n.Item6}"
				} });
			});
			WriteChunk(binaryWriter2, "nSHP", delegate(BinaryWriter sw)
			{
				sw.Write(n.Item2);
				WriteDict(sw, null);
				sw.Write(1);
				sw.Write(n.Item3);
				WriteDict(sw, null);
			});
		}
		binaryWriter2.Flush();
		byte[] array = memoryStream.ToArray();
		binaryWriter.Write(Encoding.ASCII.GetBytes("MAIN"));
		binaryWriter.Write(0);
		binaryWriter.Write(array.Length);
		binaryWriter.Write(array);
	}

	/// <summary>
	/// A model chunk already encoded as packed XYZI entries (x | y&lt;&lt;8 | z&lt;&lt;16 | color&lt;&lt;24, MagicaVoxel axes).
	/// </summary>
	private sealed class PackedChunk
	{
		public int CX;

		public int CY;

		public int CZ;

		public int Count;

		public uint[] Entries = new uint[1024];

		public void Add(uint e)
		{
			if (Count == Entries.Length)
			{
				Array.Resize(ref Entries, Entries.Length * 2);
			}
			Entries[Count++] = e;
		}
	}

	/// <summary>
	/// Writes any shape (dense canvas, parts or sparse voxels) of any size. Shapes that fit in one
	/// MagicaVoxel model are written as a single model, larger ones are split into neighbouring nodes.
	/// </summary>
	/// <param name="blockAligned">
	/// Keep the voxels on the block grid of the shape's coordinates (16 voxels = 1 block): the file gets
	/// an origin that is a multiple of 16 and the ACBA marker, so the loader puts every voxel back into
	/// the same block. Needed when blocks at the model's edge are only partly filled (schematic import).
	/// </param>
	public static void WriteAuto(string filePath, GeneratedShape shape, bool blockAligned = false)
	{
		if (shape == null || shape.IsEmpty)
		{
			throw new ArgumentException("Shape is null or empty");
		}
		if (shape.HasDenseOnly && !blockAligned)
		{
			int length = shape.Voxels.GetLength(0);
			int length2 = shape.Voxels.GetLength(1);
			int length3 = shape.Voxels.GetLength(2);
			if (length <= 200 && length2 <= 200 && length3 <= 200)
			{
				Write(filePath, shape);
				return;
			}
		}
		if (!shape.TryGetBounds(out var minX, out var minY, out var minZ, out var _, out var _, out var maxZ))
		{
			throw new ArgumentException("Shape has no solid voxels");
		}
		const int C = 200;
		if (blockAligned)
		{
			AlignOrigin(ref minX, ref minY, ref minZ, maxZ);
		}
		int maxCz = (maxZ - minZ) / C;
		Dictionary<long, PackedChunk> chunks = new Dictionary<long, PackedChunk>();
		PackedChunk last = null;
		long lastKey = long.MinValue;
		shape.Visit(delegate (int x, int y, int z, byte color)
		{
			int num = x - minX;
			int num2 = y - minY;
			int num3 = z - minZ;
			int num4 = num / C;
			int num5 = num2 / C;
			int num6 = num3 / C;
			long num7 = ((long)num4 << 42) | ((long)num5 << 21) | (uint)num6;
			if (num7 != lastKey || last == null)
			{
				if (!chunks.TryGetValue(num7, out last))
				{
					last = new PackedChunk
					{
						CX = num4,
						CY = num5,
						CZ = num6
					};
					chunks[num7] = last;
				}
				lastKey = num7;
			}
			int num8 = num - num4 * C;
			int num9 = num2 - num5 * C;
			int num10 = num3 - num6 * C;
			last.Add((uint)(num8 | (C - 1 - num10 << 8) | (num9 << 16) | (color << 24)));
		});
		if (chunks.Count == 0)
		{
			throw new ArgumentException("Shape has no solid voxels");
		}
		List<PackedChunk> list = new List<PackedChunk>(chunks.Values);
		list.Sort((PackedChunk a, PackedChunk b) => (a.CX != b.CX) ? a.CX.CompareTo(b.CX) : ((a.CY != b.CY) ? a.CY.CompareTo(b.CY) : a.CZ.CompareTo(b.CZ)));
		WritePacked(filePath, list, C, maxCz, shape.Palette, blockAligned);
	}

	private static int Mod16(int v)
	{
		return ((v % 16) + 16) % 16;
	}

	/// <summary>
	/// The aligned loader reads voxel = local + node translation. With the packed layout that is
	/// x - minX - 900, y - minY - 900 and z - minZ + 701 - 200 * maxCz: picks minimums (at or below the
	/// real ones) that make all three multiples of 16.
	/// </summary>
	private static void AlignOrigin(ref int minX, ref int minY, ref int minZ, int maxZ)
	{
		const int C = AutoChunkSize;
		minX -= Mod16(minX + 900);
		minY -= Mod16(minY + 900);
		int z0 = minZ;
		for (int d = 0; d < 64; d++)
		{
			int mz = z0 - d;
			int cz = (maxZ - mz) / C;
			if (Mod16(-mz + 701 - C * cz) == 0)
			{
				minZ = mz;
				break;
			}
		}
	}

	/// <summary>
	/// Writes source voxels as a .vox (the same layout as <see cref="WriteAuto"/>: 200³ nodes side by side)
	/// without ever holding the voxels as a list: one pass counts the voxels of every node, which fixes where
	/// each node lies in the file, and a second pass fills the nodes on all cores and writes them one after
	/// another. Memory in use is a few nodes' worth of buffers, whatever the size of the model.
	/// <paramref name="palette"/> is the model's palette (colour of index i at [i]).
	/// </summary>
	internal static void WriteSource(string filePath, SourceVoxels src, byte[][] palette, bool blockAligned, Action<float> progress = null)
	{
		if (src == null || !src.GetBounds(out int minX, out int minY, out int minZ, out int _, out int _, out int maxZ))
		{
			throw new ArgumentException("No voxels to write");
		}
		const int C = AutoChunkSize;
		if (blockAligned)
		{
			AlignOrigin(ref minX, ref minY, ref minZ, maxZ);
		}
		int maxCz = (maxZ - minZ) / C;
		CheckDiskSpace(filePath, 4L * src.Count);
		SourceVoxels.Cell[] cells = src.SingleCells();
		int ox = minX, oy = minY, oz = minZ;
		int steps = 0;
		// The first pass is a twentieth of the work; the rest is reported by the voxels written.
		float stepCount = Math.Max(1, cells.Length / 1024) * 20f;
		// ---- pass 1: voxels per node
		Dictionary<long, long> counts = new Dictionary<long, long>();
		Parallel.For(0, cells.Length, () => new Dictionary<long, long>(), delegate (int i, System.Threading.Tasks.ParallelLoopState _, Dictionary<long, long> local)
		{
			SourceVoxels.Cell cell = cells[i];
			if (cell.Count == 0)
			{
				return local;
			}
			int bx = (cell.X << 4) - ox;
			int by = (cell.Y << 4) - oy;
			int bz = (cell.Z << 4) - oz;
			if (InOneNode(bx, by, bz, C))
			{
				AddCount(local, NodeKey(bx / C, by / C, bz / C), cell.Count);
			}
			else
			{
				Span<ushort> idx = stackalloc ushort[4096];
				Span<byte> col = stackalloc byte[4096];
				int n = SourceVoxels.Expand(cell, idx, col);
				for (int k = 0; k < n; k++)
				{
					int li = idx[k];
					AddCount(local, NodeKey((bx + (li >> 8)) / C, (by + ((li >> 4) & 15)) / C, (bz + (li & 15)) / C), 1);
				}
			}
			if (progress != null && (i & 1023) == 0)
			{
				progress(System.Threading.Interlocked.Increment(ref steps) / stepCount);
			}
			return local;
		}, delegate (Dictionary<long, long> local)
		{
			lock (counts)
			{
				foreach (KeyValuePair<long, long> kv in local)
				{
					AddCount(counts, kv.Key, kv.Value);
				}
			}
		});
		if (counts.Count == 0)
		{
			throw new ArgumentException("No voxels to write");
		}
		// ---- layout: nodes in (x, y, z) order, like WriteAuto
		long[] keys = new long[counts.Count];
		counts.Keys.CopyTo(keys, 0);
		Array.Sort(keys);
		Dictionary<long, int> nodeIndex = new Dictionary<long, int>(keys.Length);
		long[] dataOffset = new long[keys.Length];
		List<int> groupChildren = new List<int>();
		List<(int, int, int, int, int, int)> nodes = new List<(int, int, int, int, int, int)>();
		long position = 20; // "VOX ", version, "MAIN", content size, children size
		int nodeId = 2;
		for (int k = 0; k < keys.Length; k++)
		{
			long key = keys[k];
			long n = counts[key];
			if (n > int.MaxValue / 4 - 1)
			{
				throw new InvalidOperationException("A node holds more voxels than a .vox chunk can");
			}
			nodeIndex[key] = k;
			dataOffset[k] = position + 24 + 16; // SIZE chunk, XYZI header and its count
			position = dataOffset[k] + 4 * n;
			int cx = (int)(key >> 42), cy = (int)((key >> 21) & 0x1FFFFF), cz = (int)(key & 0x1FFFFF);
			int trn = nodeId++;
			int shp = nodeId++;
			groupChildren.Add(trn);
			nodes.Add((trn, shp, k, -900 + cx * C, -900 + (maxCz - cz) * C, -900 + cy * C));
		}
		byte[] tail;
		using (MemoryStream memoryStream = new MemoryStream())
		{
			using BinaryWriter tw = new BinaryWriter(memoryStream);
			WriteChunk(tw, "RGBA", delegate (BinaryWriter sw)
			{
				// File entry j is the colour of index j + 1; the last entry is index 0.
				for (int j = 0; j < 256; j++)
				{
					byte[] c = (palette != null && palette.Length == 256) ? palette[(j + 1) & 255] : null;
					sw.Write((c != null && c.Length > 0) ? c[0] : (byte)0);
					sw.Write((c != null && c.Length > 1) ? c[1] : (byte)0);
					sw.Write((c != null && c.Length > 2) ? c[2] : (byte)0);
					sw.Write((c != null && c.Length > 3) ? c[3] : ((c != null && c.Length == 3) ? byte.MaxValue : (byte)0));
				}
			});
			if (blockAligned)
			{
				WriteChunk(tw, "ACBA", delegate (BinaryWriter sw)
				{
					sw.Write(1);
				});
			}
			WriteSceneGraph(tw, groupChildren, nodes);
			tw.Flush();
			tail = memoryStream.ToArray();
		}
		long total = position + tail.Length;
		string tmp = filePath + ".tmp";
		try
		{
			using (Microsoft.Win32.SafeHandles.SafeFileHandle handle = File.OpenHandle(tmp, FileMode.Create, FileAccess.Write, FileShare.None, FileOptions.None, total))
			{
				byte[] head = new byte[40];
				Encoding.ASCII.GetBytes("VOX ").CopyTo(head, 0);
				BitConverter.TryWriteBytes(head.AsSpan(4), VERSION);
				Encoding.ASCII.GetBytes("MAIN").CopyTo(head, 8);
				BitConverter.TryWriteBytes(head.AsSpan(12), 0);
				// Stored as unsigned 32-bit; the reader falls back to "until end of file" when it doesn't fit.
				BitConverter.TryWriteBytes(head.AsSpan(16), (uint)Math.Min(total - 20, uint.MaxValue));
				RandomAccess.Write(handle, head.AsSpan(0, 20), 0);
				long at = 20;
				// ---- pass 2: node after node in the order they lie in the file, each written in one piece.
				// (Before, every cell wrote its few kilobytes to its node's place, all over a file that was not
				// written yet: the system had to fill the gaps with zeros first, so the disk wrote the file twice.)
				// The cells of every node:
				int nodeCount = keys.Length;
				int[] firstCell = new int[nodeCount + 1];
				Span<int> found = stackalloc int[8];
				for (int i = 0; i < cells.Length; i++)
				{
					int m = CellNodes(cells[i], ox, oy, oz, C, nodeIndex, found);
					for (int j = 0; j < m; j++)
					{
						firstCell[found[j] + 1]++;
					}
				}
				for (int k = 0; k < nodeCount; k++)
				{
					firstCell[k + 1] += firstCell[k];
				}
				int[] cellOf = new int[firstCell[nodeCount]];
				int[] next = new int[nodeCount];
				Array.Copy(firstCell, next, nodeCount);
				for (int i = 0; i < cells.Length; i++)
				{
					int m = CellNodes(cells[i], ox, oy, oz, C, nodeIndex, found);
					for (int j = 0; j < m; j++)
					{
						cellOf[next[found[j]]++] = i;
					}
				}
				next = null;
				long totalVoxels = Math.Max(1, src.Count);
				long writtenVoxels = 0;
				int k0 = 0;
				// The nodes' buffers go round between the batches and end with the job. The shared array pool kept up
				// to 200 MB of them for minutes after the file was written.
				System.Collections.Concurrent.ConcurrentBag<uint[]> free = new System.Collections.Concurrent.ConcurrentBag<uint[]>();
				int largest = 1;
				foreach (long n in counts.Values)
				{
					largest = (int)Math.Max(largest, n);
				}
				while (k0 < nodeCount)
				{
					// As many nodes as fit about 200 MB are filled together, on all cores, then written in order.
					int k1 = k0;
					long batchVoxels = 0;
					do
					{
						batchVoxels += counts[keys[k1]];
						k1++;
					}
					while (k1 < nodeCount && k1 - k0 < 256 && batchVoxels + counts[keys[k1]] <= 50_000_000);
					uint[][] batch = new uint[k1 - k0][];
					int from = k0;
					Parallel.For(k0, k1, delegate (int k)
					{
						int n = (int)counts[keys[k]];
						if (!free.TryTake(out uint[] buf) || buf.Length < n)
						{
							buf = GC.AllocateUninitializedArray<uint>(n + Math.Min(n / 4, largest - n));
						}
						int kx = (int)(keys[k] >> 42), ky = (int)((keys[k] >> 21) & 0x1FFFFF), kz = (int)(keys[k] & 0x1FFFFF);
						int filled = 0;
						Span<ushort> idx = stackalloc ushort[4096];
						Span<byte> col = stackalloc byte[4096];
						for (int c = firstCell[k]; c < firstCell[k + 1]; c++)
						{
							SourceVoxels.Cell cell = cells[cellOf[c]];
							// The cell's corner inside this node; a cell on the node's border has voxels outside it.
							int lx = (cell.X << 4) - ox - kx * C;
							int ly = (cell.Y << 4) - oy - ky * C;
							int lz = (cell.Z << 4) - oz - kz * C;
							int m = SourceVoxels.Expand(cell, idx, col);
							if (lx >= 0 && ly >= 0 && lz >= 0 && lx + 15 < C && ly + 15 < C && lz + 15 < C)
							{
								if (filled + m > n)
								{
									throw new IOException("Voxel count changed while writing");
								}
								for (int j = 0; j < m; j++)
								{
									int li = idx[j];
									buf[filled++] = (uint)((lx + (li >> 8)) | ((C - 1 - (lz + (li & 15))) << 8) | ((ly + ((li >> 4) & 15)) << 16) | (col[j] << 24));
								}
							}
							else
							{
								for (int j = 0; j < m; j++)
								{
									int li = idx[j];
									int x = lx + (li >> 8), y = ly + ((li >> 4) & 15), z = lz + (li & 15);
									if ((uint)x < C && (uint)y < C && (uint)z < C)
									{
										if (filled >= n)
										{
											throw new IOException("Voxel count changed while writing");
										}
										buf[filled++] = (uint)(x | ((C - 1 - z) << 8) | (y << 16) | (col[j] << 24));
									}
								}
							}
						}
						if (filled != n)
						{
							throw new IOException("Voxel count changed while writing");
						}
						batch[k - from] = buf;
					});
					for (int k = k0; k < k1; k++)
					{
						int n = (int)counts[keys[k]];
						Encoding.ASCII.GetBytes("SIZE").CopyTo(head, 0);
						BitConverter.TryWriteBytes(head.AsSpan(4), 12);
						BitConverter.TryWriteBytes(head.AsSpan(8), 0);
						BitConverter.TryWriteBytes(head.AsSpan(12), C);
						BitConverter.TryWriteBytes(head.AsSpan(16), C);
						BitConverter.TryWriteBytes(head.AsSpan(20), C);
						Encoding.ASCII.GetBytes("XYZI").CopyTo(head, 24);
						BitConverter.TryWriteBytes(head.AsSpan(28), 4 + 4 * n);
						BitConverter.TryWriteBytes(head.AsSpan(32), 0);
						BitConverter.TryWriteBytes(head.AsSpan(36), n);
						if (at != dataOffset[k] - 40)
						{
							throw new IOException("Node layout changed while writing");
						}
						RandomAccess.Write(handle, head, at);
						RandomAccess.Write(handle, System.Runtime.InteropServices.MemoryMarshal.AsBytes(batch[k - k0].AsSpan(0, n)), at + 40);
						at += 40 + 4L * n;
						free.Add(batch[k - k0]);
						batch[k - k0] = null;
					}
					writtenVoxels += batchVoxels;
					progress?.Invoke(0.05f + 0.95f * writtenVoxels / totalVoxels);
					k0 = k1;
				}
				if (at != position)
				{
					throw new IOException("Node layout changed while writing");
				}
				RandomAccess.Write(handle, tail, position);
			}
			File.Move(tmp, filePath, overwrite: true);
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

	/// <summary>
	/// A .vox takes four bytes for every voxel: a big solid model, a few megabytes as a model file, can be
	/// terabytes. Better said at once than after filling the disk.
	/// </summary>
	private static void CheckDiskSpace(string filePath, long need)
	{
		long free;
		try
		{
			free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(filePath))).AvailableFreeSpace;
		}
		catch
		{
			return; // a network folder and the like: the write itself will tell
		}
		if (need > free)
		{
			throw new IOException(string.Format(Lang.L("Not enough disk space: a .vox of this model takes {0:0.#} GB, {1:0.#} GB is free.", "Не хватает места на диске: .vox этой модели займёт {0:0.#} ГБ, свободно {1:0.#} ГБ."), need / 1e9, free / 1e9));
		}
	}

	/// <summary>The nodes a cell's 16-cube reaches into (their numbers in the file), at most eight.</summary>
	private static int CellNodes(SourceVoxels.Cell cell, int ox, int oy, int oz, int c, Dictionary<long, int> nodeIndex, Span<int> found)
	{
		if (cell.Count == 0)
		{
			return 0;
		}
		int bx = (cell.X << 4) - ox, by = (cell.Y << 4) - oy, bz = (cell.Z << 4) - oz;
		int x0 = Math.Max(bx, 0) / c, x1 = Math.Max(bx + 15, 0) / c;
		int y0 = Math.Max(by, 0) / c, y1 = Math.Max(by + 15, 0) / c;
		int z0 = Math.Max(bz, 0) / c, z1 = Math.Max(bz + 15, 0) / c;
		int n = 0;
		for (int x = x0; x <= x1; x++)
		{
			for (int y = y0; y <= y1; y++)
			{
				for (int z = z0; z <= z1; z++)
				{
					if (nodeIndex.TryGetValue(NodeKey(x, y, z), out int k))
					{
						found[n++] = k;
					}
				}
			}
		}
		return n;
	}

	private static bool InOneNode(int bx, int by, int bz, int c)
	{
		return bx >= 0 && by >= 0 && bz >= 0 && bx / c == (bx + 15) / c && by / c == (by + 15) / c && bz / c == (bz + 15) / c;
	}

	private static long NodeKey(int cx, int cy, int cz)
	{
		return ((long)cx << 42) | ((long)cy << 21) | (uint)cz;
	}

	private static void AddCount(Dictionary<long, long> d, long key, long n)
	{
		System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(d, key, out _) += n;
	}

	private static void WritePacked(string filePath, List<PackedChunk> chunks, int chunkSize, int maxCz, byte[][] palette, bool blockAligned = false)
	{
		// Everything except the voxel data is small: build it in memory. The voxel chunks are streamed
		// straight to the file, so huge imports (over 2 GB of voxels) never sit in one MemoryStream.
		using MemoryStream memoryStream = new MemoryStream();
		using BinaryWriter binaryWriter2 = new BinaryWriter(memoryStream);
		WriteChunk(binaryWriter2, "RGBA", delegate (BinaryWriter sw)
		{
			for (int j = 0; j < 256; j++)
			{
				byte[] array2 = null;
				if (palette != null && j + 1 < palette.Length)
				{
					array2 = palette[j + 1];
				}
				if (array2 == null)
				{
					array2 = new byte[4];
				}
				sw.Write(array2[0]);
				sw.Write(array2[1]);
				sw.Write(array2[2]);
				sw.Write((array2.Length >= 4) ? array2[3] : byte.MaxValue);
			}
		});
		if (blockAligned)
		{
			WriteChunk(binaryWriter2, "ACBA", delegate (BinaryWriter sw)
			{
				sw.Write(1);
			});
		}
		List<int> groupChildren = new List<int>();
		int num = 2;
		List<(int, int, int, int, int, int)> list = new List<(int, int, int, int, int, int)>();
		for (int k = 0; k < chunks.Count; k++)
		{
			int num2 = num++;
			int item = num++;
			groupChildren.Add(num2);
			PackedChunk packedChunk = chunks[k];
			list.Add((num2, item, k, -900 + packedChunk.CX * chunkSize, -900 + (maxCz - packedChunk.CZ) * chunkSize, -900 + packedChunk.CY * chunkSize));
		}
		WriteSceneGraph(binaryWriter2, groupChildren, list);
		binaryWriter2.Flush();
		long childrenSize = memoryStream.Length;
		foreach (PackedChunk chunk in chunks)
		{
			childrenSize += 12 + 12; // SIZE
			childrenSize += 12 + 4 + 4L * chunk.Count; // XYZI
		}
		using FileStream output = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
		using BinaryWriter binaryWriter = new BinaryWriter(output, Encoding.ASCII);
		binaryWriter.Write(Encoding.ASCII.GetBytes("VOX "));
		binaryWriter.Write(150);
		binaryWriter.Write(Encoding.ASCII.GetBytes("MAIN"));
		binaryWriter.Write(0);
		// Stored as unsigned 32-bit; the reader falls back to "until end of file" when it doesn't fit.
		binaryWriter.Write((uint)Math.Min(childrenSize, uint.MaxValue));
		foreach (PackedChunk chunk in chunks)
		{
			binaryWriter.Write(Encoding.ASCII.GetBytes("SIZE"));
			binaryWriter.Write(12);
			binaryWriter.Write(0);
			binaryWriter.Write(chunkSize);
			binaryWriter.Write(chunkSize);
			binaryWriter.Write(chunkSize);
			binaryWriter.Write(Encoding.ASCII.GetBytes("XYZI"));
			binaryWriter.Write(4 + 4 * chunk.Count);
			binaryWriter.Write(0);
			binaryWriter.Write(chunk.Count);
			binaryWriter.Flush();
			output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(chunk.Entries.AsSpan(0, chunk.Count)));
		}
		binaryWriter.Flush();
		memoryStream.Position = 0L;
		memoryStream.CopyTo(output);
	}

	private static void WriteSceneGraph(BinaryWriter binaryWriter2, List<int> groupChildren, List<(int, int, int, int, int, int)> list)
	{
		WriteChunk(binaryWriter2, "nTRN", delegate (BinaryWriter sw)
		{
			sw.Write(0);
			WriteDict(sw, null);
			sw.Write(1);
			sw.Write(-1);
			sw.Write(-1);
			sw.Write(1);
			WriteDict(sw, new Dictionary<string, string> { { "_t", "0 0 0" } });
		});
		WriteChunk(binaryWriter2, "nGRP", delegate (BinaryWriter sw)
		{
			sw.Write(1);
			WriteDict(sw, null);
			sw.Write(groupChildren.Count);
			foreach (int groupChild in groupChildren)
			{
				sw.Write(groupChild);
			}
		});
		foreach (var n in list)
		{
			WriteChunk(binaryWriter2, "nTRN", delegate (BinaryWriter sw)
			{
				sw.Write(n.Item1);
				WriteDict(sw, null);
				sw.Write(n.Item2);
				sw.Write(-1);
				sw.Write(-1);
				sw.Write(1);
				WriteDict(sw, new Dictionary<string, string> {
				{
					"_t",
					$"{n.Item4} {n.Item5} {n.Item6}"
				} });
			});
			WriteChunk(binaryWriter2, "nSHP", delegate (BinaryWriter sw)
			{
				sw.Write(n.Item2);
				WriteDict(sw, null);
				sw.Write(1);
				sw.Write(n.Item3);
				WriteDict(sw, null);
			});
		}
	}

	private static void WriteChunk(BinaryWriter bw, string id, Action<BinaryWriter> writeContent)
	{
		if (id.Length != 4)
		{
			throw new ArgumentException("Chunk ID must be 4 chars");
		}
		using MemoryStream memoryStream = new MemoryStream();
		using BinaryWriter binaryWriter = new BinaryWriter(memoryStream);
		writeContent(binaryWriter);
		binaryWriter.Flush();
		byte[] array = memoryStream.ToArray();
		bw.Write(Encoding.ASCII.GetBytes(id));
		bw.Write(array.Length);
		bw.Write(0);
		bw.Write(array);
	}

	private static void WriteDict(BinaryWriter w, Dictionary<string, string> dict)
	{
		if (dict == null || dict.Count == 0)
		{
			w.Write(0);
			return;
		}
		w.Write(dict.Count);
		foreach (KeyValuePair<string, string> item in dict)
		{
			WriteDictString(w, item.Key);
			WriteDictString(w, item.Value);
		}
	}

	private static void WriteDictString(BinaryWriter w, string s)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(s ?? "");
		w.Write(bytes.Length);
		if (bytes.Length != 0)
		{
			w.Write(bytes);
		}
	}
}
