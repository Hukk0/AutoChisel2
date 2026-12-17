using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

public struct RawVoxel(Vec3i pos, byte colorIndex)
{
	public Vec3i Position = pos;

	public byte ColorIndex = colorIndex;
}
