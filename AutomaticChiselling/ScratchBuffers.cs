using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AutomaticChiselling;

// Scratch slices borrow the owner's memory. Dispose after the last worker joins
// or, for a GPU staging buffer, after the synchronous upload or cancellation.
internal sealed unsafe class ScratchBuffers(nuint pageSize = 4u << 20) : IDisposable
{
	private readonly List<nint> pages = new();
	private byte* next;
	private nuint remaining;

	// Uninitialized. Each consumer must fill its slice before reading it.
	public ScratchSlice<T> Allocate<T>(int count) where T : unmanaged
	{
		if (count == 0) return default;
		nuint bytes = checked(((nuint)count * (nuint)sizeof(T) + 7) & ~(nuint)7);
		lock (pages)
		{
			bool dedicated = bytes >= pageSize / 4;
			if (dedicated || bytes > remaining)
			{
				// Register space for the pointer before allocating, even on OOM.
				pages.EnsureCapacity(pages.Count + 1);
				nuint size = dedicated ? bytes : pageSize;
				byte* page = (byte*)NativeMemory.Alloc(size);
				pages.Add((nint)page);
				if (dedicated) return new ScratchSlice<T>(page, count);
				next = page;
				remaining = size;
			}
			var result = new ScratchSlice<T>(next, count);
			next += bytes;
			remaining -= bytes;
			return result;
		}
	}

	public void Dispose()
	{
		foreach (nint page in pages) NativeMemory.Free((void*)page);
		pages.Clear();
		next = null;
		remaining = 0;
	}
}

internal readonly unsafe struct ScratchSlice<T>(void* address, int length) where T : unmanaged
{
	public Span<T> Span => new(address, length);
	public ScratchSlice<T> Slice(int start, int count)
	{
		_ = Span.Slice(start, count);
		return new ScratchSlice<T>((T*)address + start, count);
	}
}
