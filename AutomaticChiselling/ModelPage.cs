using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace AutomaticChiselling;

// A model can be held by a save, the renderer and the placement tool at once.
// Never free a shared page on dialog close. The last reader owns its lifetime.
// No pointer or span into this memory escapes a method.
internal sealed unsafe class ModelPage<T> where T : unmanaged
{
	private readonly T* data;
	private readonly int length;
	private readonly long bytes;
	private static long allocated;
	internal static long Allocated => Interlocked.Read(ref allocated);

	internal ModelPage(int length)
	{
		this.length = length;
		long size = checked((long)length * sizeof(T));
		data = (T*)NativeMemory.Alloc(checked((nuint)size));
		bytes = size;
		Interlocked.Add(ref allocated, size);
		GC.AddMemoryPressure(size);
	}

	~ModelPage()
	{
		NativeMemory.Free(data);
		if (bytes > 0)
		{
			GC.RemoveMemoryPressure(bytes);
			Interlocked.Add(ref allocated, -bytes);
		}
	}

	internal T this[int i]
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get
		{
			if ((uint)i >= (uint)length) throw new IndexOutOfRangeException();
			T value = data[i];
			GC.KeepAlive(this);
			return value;
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		set
		{
			if ((uint)i >= (uint)length) throw new IndexOutOfRangeException();
			data[i] = value;
			GC.KeepAlive(this);
		}
	}

	internal void Write(int start, ReadOnlySpan<T> source)
	{
		source.CopyTo(new Span<T>(data, length).Slice(start));
		GC.KeepAlive(this);
	}

	internal void Read(int start, Span<T> destination)
	{
		new ReadOnlySpan<T>(data, length).Slice(start, destination.Length).CopyTo(destination);
		GC.KeepAlive(this);
	}
}

// The cell stores either a 64-word bitmap or a variable-length list of indices.
// Slices remain valid when a model shares cells after a recut or palette change.
internal readonly struct ModelSlice<T> where T : unmanaged, IEquatable<T>
{
	internal readonly T[] Array;
	private readonly ModelPage<T> page;
	private readonly int offset;

	internal readonly int Length;
	private ModelSlice(T[] array) => (Array, Length) = (array, array.Length);
	internal ModelSlice(ModelPage<T> page, int offset, int length) =>
		(this.page, this.offset, Length) = (page, offset, length);
	public static implicit operator ModelSlice<T>(T[] array) => new(array);
	internal bool Empty => Array == null && page == null;
	internal T this[int i]
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get
		{
			if (Array != null) return Array[i];
			if ((uint)i >= (uint)Length) throw new IndexOutOfRangeException();
			return page[offset + i];
		}
	}

	internal void CopyTo(Span<T> target)
	{
		if (Array != null) Array.AsSpan().CopyTo(target);
		else page.Read(offset, target[..Length]);
	}

	internal bool Matches(ReadOnlySpan<T> bits)
	{
		if (Array != null) return bits.SequenceEqual(Array);
		if (page == null || Length != bits.Length || Length > 64) return false;
		Span<T> saved = stackalloc T[Length];
		page.Read(offset, saved);
		return bits.SequenceEqual(saved);
	}
}

// Single writer per tile worker or file group. Avoid a large page for a small model.
internal sealed class CellPages
{
	internal readonly Writer<ulong> Masks = new();
	internal readonly Writer<ushort> Indices = new();
	internal readonly Writer<byte> Colours = new(131072);

	internal sealed class Writer<T>(int capacity = 16384) where T : unmanaged, IEquatable<T>
	{
		private ModelPage<T> page;
		private int next;
		private int small = 32;

		internal ModelSlice<T> Append(ReadOnlySpan<T> data)
		{
			if (small > 0)
			{
				small--;
				return data.ToArray();
			}
			if (page == null || next + data.Length > capacity)
			{
				page = new ModelPage<T>(capacity);
				next = 0;
			}
			page.Write(next, data);
			int start = next;
			next += data.Length;
			return new ModelSlice<T>(page, start, data.Length);
		}
	}
}
