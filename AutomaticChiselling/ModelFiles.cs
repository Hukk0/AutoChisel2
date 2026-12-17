using System;
using System.Collections.Generic;
using System.IO;

namespace AutomaticChiselling;

/// <summary>
/// Model files in autochisel/models. A model is known by its name (file name without extension) and is
/// either a compact file (.chisel, what the mod writes, with the model's materials inside) or a MagicaVoxel
/// .vox (dropped in by the player, or written by older versions). An .acm (older versions' compact file) is
/// the same as a .chisel and is renamed to one by <see cref="ModelMaterials.Migrate"/>; until then it is read
/// as it is. When several exist under one name the compact one is the model.
/// </summary>
public static class ModelFiles
{
	public const string CompactExt = CompactModelFile.Extension;

	public const string LegacyCompactExt = CompactModelFile.LegacyExtension;

	public const string VoxExt = ".vox";

	/// <summary>Model extensions, the one that wins first.</summary>
	private static readonly string[] Extensions = new string[3] { CompactExt, LegacyCompactExt, VoxExt };

	/// <summary>Where "→ .vox" puts its files: outside the models folder, so they are not listed as models.</summary>
	public static string Exports => Path.Combine(ModPaths.Root, "exports");

	/// <summary>Full path of the model's file, or null when there is none.</summary>
	public static string Find(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return null;
		}
		string basePath = Path.Combine(ModPaths.Models, name);
		foreach (string ext in Extensions)
		{
			if (File.Exists(basePath + ext))
			{
				return basePath + ext;
			}
		}
		return null;
	}

	public static bool Exists(string name)
	{
		return Find(name) != null;
	}

	/// <summary>Path a new compact model of this name is written to.</summary>
	public static string CompactPath(string name)
	{
		return Path.Combine(ModPaths.Models, name) + CompactExt;
	}

	/// <summary>A compact model file: .chisel, or an older version's .acm.</summary>
	public static bool IsCompactName(string fileNameOrPath)
	{
		return fileNameOrPath != null && (fileNameOrPath.EndsWith(CompactExt, StringComparison.OrdinalIgnoreCase) || fileNameOrPath.EndsWith(LegacyCompactExt, StringComparison.OrdinalIgnoreCase));
	}

	public static bool IsModelFile(string fileNameOrPath)
	{
		return fileNameOrPath != null && (IsCompactName(fileNameOrPath) || fileNameOrPath.EndsWith(VoxExt, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>Model name of a file name or path: the model extension is dropped, anything else is kept.</summary>
	public static string NameOf(string fileNameOrPath)
	{
		if (string.IsNullOrEmpty(fileNameOrPath))
		{
			return fileNameOrPath;
		}
		string file = Path.GetFileName(fileNameOrPath);
		return IsModelFile(file) ? file.Substring(0, file.Length - Path.GetExtension(file).Length) : file;
	}

	/// <summary>Extension (with the dot) of the model's file; the compact one when there is no file.</summary>
	public static string ExtensionOf(string name)
	{
		string path = Find(name);
		return (path == null) ? CompactExt : Path.GetExtension(path).ToLowerInvariant();
	}

	/// <summary>
	/// Size of the model itself: a compact file without the materials at its end (they change without the
	/// model changing), a .vox as it is.
	/// </summary>
	public static long DataLength(string path, long fileLength)
	{
		if (!IsCompactName(path))
		{
			return fileLength;
		}
		try
		{
			CompactModelFile.ReadExtras(path, out long dataLength);
			return dataLength;
		}
		catch
		{
			return fileLength;
		}
	}

	/// <summary>One file per model name (the compact one wins), sorted by path like before.</summary>
	public static string[] GetAll()
	{
		List<string> list = new List<string>();
		string models = ModPaths.Models;
		if (!Directory.Exists(models))
		{
			return list.ToArray();
		}
		HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string ext in Extensions)
		{
			foreach (string file in Directory.GetFiles(models, "*" + ext))
			{
				// "*.acm" also matches longer extensions that start the same.
				if (file.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && names.Add(Path.GetFileNameWithoutExtension(file)))
				{
					list.Add(file);
				}
			}
		}
		list.Sort(StringComparer.Ordinal);
		return list.ToArray();
	}

	/// <summary>
	/// Every model file under the models folder, subfolders included (one per model name, the compact one
	/// wins), sorted by path. A model in a subfolder is named by its path from the models folder:
	/// "Фонтаны\fountain" — <see cref="Find"/>, <see cref="Delete"/> etc. take such names as they are.
	/// </summary>
	public static List<string> GetAllRecursive()
	{
		List<string> list = new List<string>();
		string models = ModPaths.Models;
		if (!Directory.Exists(models))
		{
			return list;
		}
		HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string[] files;
		try
		{
			files = Directory.GetFiles(models, "*", SearchOption.AllDirectories);
		}
		catch
		{
			return list;
		}
		// In the order of Extensions, so a .chisel wins over an .acm and both over a .vox of the same name.
		foreach (string ext in Extensions)
		{
			foreach (string file in files)
			{
				if (file.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && names.Add(NameFromPath(file)))
				{
					list.Add(file);
				}
			}
		}
		list.Sort(StringComparer.Ordinal);
		return list;
	}

	/// <summary>Model name of a file inside the models folder: its path from that folder without the extension.</summary>
	public static string NameFromPath(string fullPath)
	{
		string rel = Path.GetRelativePath(ModPaths.Models, fullPath);
		return rel.Substring(0, rel.Length - Path.GetExtension(rel).Length);
	}

	/// <summary>Subfolder part of a model name ("" for a model right in the models folder).</summary>
	public static string FolderOf(string name)
	{
		return string.IsNullOrEmpty(name) ? "" : (Path.GetDirectoryName(name) ?? "");
	}

	/// <summary>Model name without its subfolders, as shown in the list.</summary>
	public static string LeafOf(string name)
	{
		return string.IsNullOrEmpty(name) ? name : Path.GetFileName(name);
	}

	/// <summary>A model name based on <paramref name="baseName"/> that no model file uses yet.</summary>
	public static string UniqueName(string baseName)
	{
		string name = baseName;
		int n = 2;
		while (Exists(name))
		{
			name = baseName + "-" + n++;
		}
		return name;
	}

	/// <summary>Every file of the model that exists (all formats).</summary>
	public static List<string> FilesOf(string name)
	{
		List<string> list = new List<string>();
		if (string.IsNullOrEmpty(name))
		{
			return list;
		}
		foreach (string ext in Extensions)
		{
			string path = Path.Combine(ModPaths.Models, name) + ext;
			if (File.Exists(path))
			{
				list.Add(path);
			}
		}
		return list;
	}

	/// <summary>Deletes every file of the model (all formats). Returns false when there was nothing to delete.</summary>
	public static bool Delete(string name, Action<string> deleteFile = null)
	{
		bool any = false;
		foreach (string path in FilesOf(name))
		{
			any = true;
			if (deleteFile != null)
			{
				deleteFile(path);
			}
			else
			{
				File.Delete(path);
			}
		}
		return any;
	}
}
