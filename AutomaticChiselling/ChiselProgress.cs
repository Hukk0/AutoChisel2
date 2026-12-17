using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

public class ChiselProgress
{
	public string ModelFileName;

	/// <summary>World the run was in; null in files saved before this was kept.</summary>
	public string World;

	/// <summary>What the run was doing, one of the Stage* names; null (older files) = chiselling.</summary>
	public string Stage;

	public const string StageBreak = "break";

	public const string StageBuild = "build";

	/// <summary>Built, and Start was not pressed yet to chisel it (build only).</summary>
	public const string StageBuilt = "built";

	public const string StageChisel = "chisel";

	/// <summary>The bar when it was saved, in percent of the stage; below zero in older files.</summary>
	public float Percent = -1f;

	/// <summary>The builder has finished here: going on chisels, it does not build again.</summary>
	public bool Built;

	/// <summary>The part of a shared build the run was for (see <see cref="ShareKeyNow"/>).</summary>
	public string Share;

	/// <summary>Ready chisel blocks the builder placed: the chisel leaves them as they are.</summary>
	public List<string> ReadyPlaced;

	public int StartX;

	public int StartY;

	public int StartZ;

	public int OffsetVoxX;

	public int OffsetVoxY;

	public int OffsetVoxZ;

	public string Alignment;

	public int PlacementNearFace;

	public int RotationX;

	public int RotationY;

	public int RotationZ;

	public int FrontCardinal;

	public int MirrorHAxis;

	public int MirrorVert;

	public int CenterInEnvelope;

	public int Carve;

	public int AdditiveOverlay;

	public int CurrentIndex;

	public int TotalOperations;

	public string GeneratorName;

	public Dictionary<string, object> GeneratorParams;

	public Dictionary<byte, string> MaterialAssignments;

	public List<string> OverlayCarvedBlocks;

	/// <summary>Palette indices of switched-off materials (left out of the model).</summary>
	public List<byte> ExcludedIndices;

	/// <summary>
	/// The world being played, set when it is entered: a run is also saved while the world is being left, when the
	/// game may not tell any more.
	/// </summary>
	public static string CurrentWorld;

	/// <summary>The model, its place and its materials; the caller adds what the run was doing.</summary>
	public static ChiselProgress Of(VoxelsStorage s, bool carve, bool overlay)
	{
		return new ChiselProgress
		{
			ModelFileName = s.GetFileName(),
			World = CurrentWorld,
			StartX = s.GetBlocksOffset().X,
			StartY = s.GetBlocksOffset().Y,
			StartZ = s.GetBlocksOffset().Z,
			OffsetVoxX = s.GetVoxelsOffset().X,
			OffsetVoxY = s.GetVoxelsOffset().Y,
			OffsetVoxZ = s.GetVoxelsOffset().Z,
			Alignment = s.GetAlignment().ToString(),
			PlacementNearFace = s.GetPlacementNearFace(),
			RotationX = s.GetRotationX(),
			RotationY = s.GetRotationY(),
			RotationZ = s.GetRotationZ(),
			FrontCardinal = s.GetFrontCardinal(),
			MirrorHAxis = s.GetMirrorHAxis(),
			MirrorVert = s.GetMirrorVert() ? 1 : 0,
			CenterInEnvelope = s.GetCenterInBlockEnvelope() ? 1 : 0,
			Carve = carve ? 1 : 0,
			AdditiveOverlay = overlay ? 1 : 0,
			GeneratorName = s.GeneratorName,
			GeneratorParams = s.GeneratorParams,
			// The model's own materials: the rules and the turn of planks and logs are applied again at Start.
			MaterialAssignments = (s.MaterialMapping != null && !s.MaterialMapping.IsEmpty) ? new Dictionary<byte, string>(s.MaterialMapping.Assignments) : null,
			ExcludedIndices = s.GetExcludedIndices() is { Count: > 0 } excluded ? excluded : null,
			Share = ShareKeyNow()
		};
	}

	/// <summary>The place and the form of the model: two equal ones mean the same blocks at the same positions.</summary>
	public static string PlacementKey(VoxelsStorage s)
	{
		return string.Join("|", s.GetBlocksOffset(), s.GetVoxelsOffset(), s.GetAlignment(), s.GetPlacementNearFace(), s.GetRotationX(), s.GetRotationY(), s.GetRotationZ(),
			s.GetFrontCardinal(), s.GetMirrorHAxis(), s.GetMirrorVert(), s.GetCenterInBlockEnvelope(), string.Join(",", s.GetExcludedIndices()));
	}

	/// <summary>The part of a shared build chosen in the settings; empty = the whole model.</summary>
	public static string ShareKeyNow()
	{
		ModSettings s = ModSettings.Instance;
		return (s.ShareParts <= 1) ? "" : $"{s.SharePart}/{s.ShareParts}{(s.ShareByBlocks ? " blocks" : "")}";
	}

	public static List<string> PackPositions(ICollection<BlockPos> positions)
	{
		if (positions == null || positions.Count == 0)
		{
			return null;
		}
		return positions.Select(p => string.Format(CultureInfo.InvariantCulture, "{0},{1},{2}", p.X, p.Y, p.Z)).ToList();
	}

	public static HashSet<BlockPos> UnpackPositions(List<string> packed)
	{
		HashSet<BlockPos> set = new HashSet<BlockPos>();
		foreach (string s in packed ?? new List<string>())
		{
			string[] a = s.Split(',');
			if (a.Length == 3 && int.TryParse(a[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) && int.TryParse(a[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) && int.TryParse(a[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int z))
			{
				set.Add(new BlockPos(x, y, z, 0));
			}
		}
		return set;
	}

	/// <summary>Writes the model's progress file. The old one stays whole until the new one is complete.</summary>
	public void Save(ICoreClientAPI capi)
	{
		try
		{
			string path = ChiselConveyor.ProgressPathFor(ModelFileName);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			string tmp = path + ".tmp";
			File.WriteAllText(tmp, JsonConvert.SerializeObject(this, Formatting.Indented));
			File.Move(tmp, path, overwrite: true);
		}
		catch (Exception ex)
		{
			capi?.Logger.Warning("[AutoChisel] SaveProgress FAILED: " + ex.Message);
		}
	}
}
