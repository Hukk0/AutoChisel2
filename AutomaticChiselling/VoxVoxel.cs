using System.Runtime.InteropServices;

namespace AutomaticChiselling;

/// <summary>Laid out exactly like a voxel in a .vox XYZI chunk (VoxFile.Read copies the bytes directly).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct VoxVoxel(byte x, byte y, byte z, byte colorIndex)
{
	public byte X = x;

	public byte Y = y;

	public byte Z = z;

	public byte ColorIndex = colorIndex;
}
