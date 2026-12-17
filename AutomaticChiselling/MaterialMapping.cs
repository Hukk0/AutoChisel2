using System.Collections.Generic;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

public class MaterialMapping
{
	public Dictionary<byte, string> Assignments { get; set; } = new Dictionary<byte, string>();

	public int CaptureFacing { get; set; } = 3;

	public bool IsEmpty => Assignments.Count == 0;

	public int AssignedCount => Assignments.Count;

	public bool IsComplete(IReadOnlyList<byte> usedIndices)
	{
		if (usedIndices == null)
		{
			return false;
		}
		foreach (byte usedIndex in usedIndices)
		{
			if (!Assignments.ContainsKey(usedIndex))
			{
				return false;
			}
		}
		return true;
	}

	public bool TryGet(byte paletteIndex, out AssetLocation loc)
	{
		if (Assignments.TryGetValue(paletteIndex, out var value))
		{
			loc = new AssetLocation(value);
			return true;
		}
		loc = null;
		return false;
	}

	public void Assign(byte paletteIndex, AssetLocation loc)
	{
		Assignments[paletteIndex] = loc.ToString();
	}

	public void Unassign(byte paletteIndex)
	{
		Assignments.Remove(paletteIndex);
	}

	public MaterialMapping Clone()
	{
		return new MaterialMapping
		{
			Assignments = new Dictionary<byte, string>(Assignments),
			CaptureFacing = CaptureFacing
		};
	}
}
