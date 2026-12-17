using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>One stroke of the chisel. Kept small (16 bytes): the queue of a big model holds millions of them for hours.</summary>
public struct ChiselOperation(BlockPos block, int x, int y, int z, int brushSize, bool isRemove = true, byte paletteIdx = 0)
{
	public BlockPos Block = block;

	public byte X = (byte)x;

	public byte Y = (byte)y;

	public byte Z = (byte)z;

	public byte BrushSize = (byte)brushSize;

	public bool IsRemove = isRemove;

	public byte PaletteIdx = paletteIdx;

	public int ToolMode => BrushSize switch
	{
		8 => 3,
		4 => 2,
		2 => 1,
		_ => 0
	};
}
