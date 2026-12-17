using System.IO;
using System.Text;

namespace AutomaticChiselling;

public static class GeneratorAssets
{
	public static string FolderPath(string name)
	{
		string text = SanitizeFolderName(name);
		if (string.IsNullOrEmpty(text))
		{
			return ModPaths.Root;
		}
		string text2 = Path.Combine(ModPaths.Root, text);
		Directory.CreateDirectory(text2);
		return text2;
	}

	public static string[] ListFiles(string name, string searchPattern = "*")
	{
		string path = FolderPath(name);
		if (!Directory.Exists(path))
		{
			return new string[0];
		}
		return Directory.GetFiles(path, searchPattern);
	}

	private static string SanitizeFolderName(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return null;
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (char c in name)
		{
			if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
			{
				stringBuilder.Append(c);
			}
			else
			{
				stringBuilder.Append('_');
			}
		}
		return stringBuilder.ToString().Trim('_');
	}
}
