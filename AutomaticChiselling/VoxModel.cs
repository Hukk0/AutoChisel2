using System.Collections.Generic;

namespace AutomaticChiselling;

public class VoxModel
{
	public int SizeX;

	public int SizeY;

	public int SizeZ;

	public List<VoxVoxel> Voxels = new List<VoxVoxel>();

	/// <summary>Layout-only read (<see cref="VoxFile.ReadLayout"/>): file offset of the voxel data and voxel count; Voxels stays empty.</summary>
	public long DataOffset = -1;

	public int VoxelCount;

	public int WorldX;

	public int WorldY;

	public int WorldZ;
}
