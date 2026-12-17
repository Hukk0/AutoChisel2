using System;
using System.Globalization;
using System.IO;

namespace AutomaticChiselling;

public static class ObjParser
{
	public static ObjMesh Parse(string objPath, out string error, Action<string> log = null)
	{
		error = null;
		if (!File.Exists(objPath))
		{
			error = "File not found: " + objPath;
			return null;
		}
		ObjMesh objMesh = new ObjMesh();
		int materialIdx = -1;
		string objDir = Path.GetDirectoryName(objPath) ?? ".";
		try
		{
			using StreamReader streamReader = new StreamReader(objPath);
			MeshText lines = new MeshText(streamReader);
			while (lines.Next(out ReadOnlySpan<char> rest))
			{
				ReadOnlySpan<char> kind = MeshText.Word(ref rest);
				if (kind.IsEmpty || kind[0] == '#')
				{
					continue;
				}
				switch (kind)
				{
				case "v":
					if (MeshText.Three(rest, out ObjVec3 v))
					{
						objMesh.Positions.Add(v);
					}
					break;
				case "vt":
				{
					ReadOnlySpan<char> tu = MeshText.Word(ref rest);
					ReadOnlySpan<char> tv = MeshText.Word(ref rest);
					if (!tv.IsEmpty)
					{
						objMesh.UVs.Add(new ObjVec2(MeshText.Number(tu), MeshText.Number(tv)));
					}
					break;
				}
				case "f":
				{
					// A fan around the first corner.
					ReadOnlySpan<char> c0 = MeshText.Word(ref rest);
					ReadOnlySpan<char> c1 = MeshText.Word(ref rest);
					ReadOnlySpan<char> c2 = MeshText.Word(ref rest);
					if (c2.IsEmpty)
					{
						break;
					}
					ObjTriangle tri = new ObjTriangle { MaterialIdx = materialIdx };
					ParseFaceVertex(c0, objMesh, out tri.P0, out tri.UV0);
					ParseFaceVertex(c1, objMesh, out tri.P1, out tri.UV1);
					while (!c2.IsEmpty)
					{
						ParseFaceVertex(c2, objMesh, out tri.P2, out tri.UV2);
						objMesh.Triangles.Add(tri);
						tri.P1 = tri.P2;
						tri.UV1 = tri.UV2;
						c2 = MeshText.Word(ref rest);
					}
					break;
				}
				case "mtllib":
				{
					string text2 = string.Join(" ", rest.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
					if (text2.Length > 0)
					{
						string text3 = ResolveMtlPath(text2, objDir, log);
						if (text3 != null)
						{
							LoadMtl(text3, objMesh);
						}
						else
						{
							log?.Invoke("[obj-import] mtllib '" + text2 + "' not found and no .mtl alternatives in folder.");
						}
					}
					break;
				}
				case "usemtl":
				{
					ReadOnlySpan<char> b = MeshText.Word(ref rest);
					if (b.IsEmpty)
					{
						break;
					}
					materialIdx = -1;
					for (int i = 0; i < objMesh.Materials.Count; i++)
					{
						if (b.Equals(objMesh.Materials[i].Name, StringComparison.OrdinalIgnoreCase))
						{
							materialIdx = i;
							break;
						}
					}
					break;
				}
				}
			}
		}
		catch (Exception ex)
		{
			error = "Parse error: " + ex.Message;
			return null;
		}
		return objMesh;
	}

	/// <summary>"position", "position/texture", "position/texture/normal" or "position//normal".</summary>
	private static void ParseFaceVertex(ReadOnlySpan<char> token, ObjMesh mesh, out int posIdx, out int uvIdx)
	{
		posIdx = 0;
		uvIdx = -1;
		int slash = token.IndexOf('/');
		ReadOnlySpan<char> pos = (slash < 0) ? token : token.Slice(0, slash);
		if (pos.Length > 0)
		{
			posIdx = NormalizeIndex(int.Parse(pos, NumberStyles.Integer, CultureInfo.InvariantCulture), mesh.Positions.Count);
		}
		if (slash < 0)
		{
			return;
		}
		ReadOnlySpan<char> uv = token.Slice(slash + 1);
		int second = uv.IndexOf('/');
		if (second >= 0)
		{
			uv = uv.Slice(0, second);
		}
		if (uv.Length > 0)
		{
			uvIdx = NormalizeIndex(int.Parse(uv, NumberStyles.Integer, CultureInfo.InvariantCulture), mesh.UVs.Count);
		}
	}

	private static int NormalizeIndex(int raw, int count)
	{
		if (raw > 0)
		{
			return raw - 1;
		}
		if (raw < 0)
		{
			return count + raw;
		}
		return 0;
	}

	private static float ParseFloat(string s)
	{
		return float.Parse(s, CultureInfo.InvariantCulture);
	}

	private static void LoadMtl(string mtlPath, ObjMesh mesh)
	{
		string mtlDir = Path.GetDirectoryName(mtlPath) ?? ".";
		ObjMaterial objMaterial = null;
		using StreamReader streamReader = new StreamReader(mtlPath);
		string text;
		while ((text = streamReader.ReadLine()) != null)
		{
			text = text.Trim();
			if (text.Length == 0 || text[0] == '#')
			{
				continue;
			}
			string[] array = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
			if (array.Length == 0)
			{
				continue;
			}
			switch (array[0])
			{
			case "newmtl":
				objMaterial = new ObjMaterial
				{
					Name = ((array.Length >= 2) ? array[1] : "")
				};
				mesh.Materials.Add(objMaterial);
				break;
			case "Kd":
				if (objMaterial != null && array.Length >= 4)
				{
					objMaterial.KdR = ParseFloat(array[1]);
					objMaterial.KdG = ParseFloat(array[2]);
					objMaterial.KdB = ParseFloat(array[3]);
				}
				break;
			case "map_Kd":
				if (objMaterial != null && array.Length >= 2)
				{
					string raw = array[^1];
					objMaterial.MapKdPath = ResolveTexturePath(raw, mtlDir, objMaterial.Name);
				}
				break;
			case "d":
				if (objMaterial != null && array.Length >= 2)
				{
					objMaterial.Dissolve = Math.Clamp(ParseFloat(array[1]), 0f, 1f);
				}
				break;
			case "Tr":
				if (objMaterial != null && array.Length >= 2)
				{
					objMaterial.Dissolve = Math.Clamp(1f - ParseFloat(array[1]), 0f, 1f);
				}
				break;
			}
		}
	}

	private static string ResolveMtlPath(string raw, string objDir, Action<string> log)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return null;
		}
		string text = raw.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
		if (Path.IsPathRooted(text) && File.Exists(text))
		{
			return text;
		}
		string text2 = Path.Combine(objDir, text);
		if (File.Exists(text2))
		{
			return text2;
		}
		string fileName = Path.GetFileName(text);
		string text3 = Path.Combine(objDir, fileName);
		if (File.Exists(text3))
		{
			return text3;
		}
		string[] files;
		try
		{
			files = Directory.GetFiles(objDir, "*.mtl");
		}
		catch
		{
			return null;
		}
		if (files.Length == 1)
		{
			log?.Invoke($"[obj-import] mtllib '{raw}' missing — using only .mtl in folder: '{Path.GetFileName(files[0])}'.");
			return files[0];
		}
		string text4 = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
		if (text4.Length >= 3)
		{
			string[] array = files;
			string[] array2 = array;
			string[] array3 = array2;
			foreach (string text5 in array3)
			{
				if (Path.GetFileName(text5).ToLowerInvariant().Contains(text4))
				{
					log?.Invoke($"[obj-import] mtllib '{raw}' missing — fuzzy match: '{Path.GetFileName(text5)}'.");
					return text5;
				}
			}
		}
		return null;
	}

	private static string ResolveTexturePath(string raw, string mtlDir, string materialName)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return raw;
		}
		string text = raw.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
		if (Path.IsPathRooted(text) && File.Exists(text))
		{
			return text;
		}
		string text2 = Path.Combine(mtlDir, text);
		if (File.Exists(text2))
		{
			return text2;
		}
		string fileName = Path.GetFileName(text);
		string text3 = Path.Combine(mtlDir, fileName);
		if (File.Exists(text3))
		{
			return text3;
		}
		string[] array = new string[5] { "textures", "tex", "maps", "Textures", "Maps" };
		string[] array2 = array;
		string[] array3 = array2;
		foreach (string path in array3)
		{
			string text4 = Path.Combine(mtlDir, path, fileName);
			if (File.Exists(text4))
			{
				return text4;
			}
		}
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);
		if (!string.IsNullOrEmpty(fileNameWithoutExtension))
		{
			string[] array4 = new string[9] { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tga", ".tif", ".tiff", ".gif" };
			string[] array5 = array4;
			string[] array6 = array5;
			foreach (string text5 in array6)
			{
				string text6 = Path.Combine(mtlDir, fileNameWithoutExtension + text5);
				if (File.Exists(text6))
				{
					return text6;
				}
				string[] array7 = new string[3] { "textures", "tex", "maps" };
				string[] array8 = array7;
				string[] array9 = array8;
				foreach (string path2 in array9)
				{
					string text7 = Path.Combine(mtlDir, path2, fileNameWithoutExtension + text5);
					if (File.Exists(text7))
					{
						return text7;
					}
				}
			}
		}
		try
		{
			string[] files = Directory.GetFiles(mtlDir);
			string[] array10 = new string[7]
			{
				materialName?.ToLowerInvariant(),
				"basecolor",
				"base_color",
				"diffuse",
				"albedo",
				"color",
				"_col"
			};
			string[] array11 = files;
			string[] array12 = array11;
			string[] array13 = array12;
			foreach (string text8 in array13)
			{
				string text9 = Path.GetExtension(text8).ToLowerInvariant();
				if (text9 != ".png" && text9 != ".jpg" && text9 != ".jpeg" && text9 != ".bmp" && text9 != ".webp" && text9 != ".gif" && text9 != ".tga" && text9 != ".tif" && text9 != ".tiff")
				{
					continue;
				}
				string text10 = Path.GetFileName(text8).ToLowerInvariant();
				string[] array14 = array10;
				string[] array15 = array14;
				string[] array16 = array15;
				foreach (string text11 in array16)
				{
					if (!string.IsNullOrEmpty(text11) && text11.Length >= 3 && text10.Contains(text11))
					{
						return text8;
					}
				}
			}
		}
		catch
		{
		}
		return raw;
	}
}
