using System;
using System.IO;

namespace AutomaticChiselling;

public static class MeshImporter
{
	public static readonly string[] SupportedExtensions = new string[5] { ".obj", ".stl", ".ply", ".gltf", ".glb" };

	public static bool IsSupported(string path)
	{
		string extension = Path.GetExtension(path);
		if (string.IsNullOrEmpty(extension))
		{
			return false;
		}
		extension = extension.ToLowerInvariant();
		string[] supportedExtensions = SupportedExtensions;
		string[] array = supportedExtensions;
		string[] array2 = array;
		foreach (string text in array2)
		{
			if (extension == text)
			{
				return true;
			}
		}
		return false;
	}

	public static ObjMesh Parse(string path, out string error, Action<string> log = null)
	{
		error = null;
		string text = Path.GetExtension(path)?.ToLowerInvariant() ?? "";
		switch (text)
		{
		case ".obj":
			return ObjParser.Parse(path, out error, log);
		case ".stl":
			return StlParser.Parse(path, out error, log);
		case ".ply":
			return PlyParser.Parse(path, out error, log);
		case ".gltf":
		case ".glb":
			return GltfParser.Parse(path, out error, log);
		default:
			error = "Unsupported mesh format: " + text;
			return null;
		}
	}
}
