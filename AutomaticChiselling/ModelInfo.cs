using System.Collections.Generic;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

public class ModelInfo
{
	public string FileName;

	/// <summary>Extension of the model's file with the dot: ".chisel" (compact) or ".vox".</summary>
	public string Extension = ModelFiles.VoxExt;

	/// <summary>Newest thumbnail redraw for this model; older results are dropped.</summary>
	public readonly JobToken ThumbToken = new JobToken();

	public long FileSize;

	public long MtimeTicks;

	public bool StatsLoaded;

	/// <summary>The stats key the numbers were taken under (file and materials).</summary>
	public string StatsFor;

	/// <summary>The thumbnail key <see cref="PreviewTexture"/> was drawn under.</summary>
	public string ThumbFor;

	public bool LoadFailed;

	public long TotalVoxels;

	public int BlockCount;

	public int ChiselOps;

	public float ChiselsNeeded;

	public int SizeX;

	public int SizeY;

	public int SizeZ;

	public string TimeEstimateSP;

	public LoadedTexture PreviewTexture;

	public bool PreviewTried;

	public bool IsColored;

	public List<byte> UsedPaletteIndices = new List<byte>();

	public byte[][] Palette;

	public MaterialMapping MaterialMapping = new MaterialMapping();
}
