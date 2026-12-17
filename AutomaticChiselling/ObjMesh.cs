using System;
using System.Collections.Generic;

namespace AutomaticChiselling;

public class ObjMesh
{
	public List<ObjVec3> Positions = new List<ObjVec3>();

	public List<ObjVec2> UVs = new List<ObjVec2>();

	public List<ObjTriangle> Triangles = new List<ObjTriangle>();

	public List<ObjMaterial> Materials = new List<ObjMaterial>();

	public List<ObjVec3> VertexColors = new List<ObjVec3>();

	public bool HasVertexColors => VertexColors.Count == Positions.Count && Positions.Count > 0;

	public ObjMaterial GetMaterial(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return null;
		}
		foreach (ObjMaterial material in Materials)
		{
			if (string.Equals(material.Name, name, StringComparison.OrdinalIgnoreCase))
			{
				return material;
			}
		}
		return null;
	}
}
