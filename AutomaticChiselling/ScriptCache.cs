using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace AutomaticChiselling;

/// <summary>What compiling the player's scripts gave, step by step.</summary>
internal sealed class CompiledScripts
{
	/// <summary>An assembly, or a line that went to the log.</summary>
	public sealed class Part
	{
		public byte[] Dll;

		/// <summary>Full name of a generator's class → name of its script.</summary>
		public Dictionary<string, string> Files;

		public string Warning;
	}

	public readonly List<Part> Parts = new List<Part>();

	/// <summary>A script did not compile and is missing.</summary>
	public bool Skipped;

	/// <summary>Libraries of .NET and the game that were loaded when all was done.</summary>
	public string[] Libraries = Array.Empty<string>();
}

/// <summary>
/// Keeps the player's compiled scripts between two starts of the game: a hundred of them take many seconds to compile.
/// A file is used only for the very scripts, mod, game, .NET and mods it was made with, and only when it is whole.
/// Scripts from the catalog are never kept: <see cref="ScriptLoader"/> compiles and checks them every time.
/// </summary>
internal static class ScriptCache
{
	/// <summary>Everything the result depends on, as hashes.</summary>
	/// <param name="Scripts">Names and texts of the scripts, the mod, the game, .NET. Files with another one are out of date.</param>
	/// <param name="Libraries">Every library the scripts could use.</param>
	/// <param name="Loaded">The same and which of them are loaded at this moment.</param>
	public sealed record Key(string Scripts, string Libraries, string Loaded)
	{
		public string Name(bool skipped) => Scripts.Substring(0, 16) + "-" + (skipped ? Loaded : Libraries).Substring(0, 16);
	}

	/// <summary>Files kept for the same scripts: on another server there may be other mods.</summary>
	private const int MaxFiles = 4;

	private const int SumBytes = 32;

	private static string Folder => Path.Combine(ModPaths.Root, "cache", "scripts");

	private static string PathOf(string name) => Path.Combine(Folder, name + ".bin");

	/// <summary>
	/// The key of these scripts, or null when it can't be told. A library of .NET or the game counts whether it is loaded
	/// or not: they are loaded one by one when something needs them first, so that differs from start to start. Scripts that
	/// compiled don't care. One that did not could have missed such a library: see <see cref="Key.Loaded"/>.
	/// </summary>
	public static Key KeyOf(ICoreClientAPI capi, List<(string path, byte[] text)> scripts, List<Assembly> loaded)
	{
		try
		{
			string what = Hash(w =>
			{
				Assembly mod = typeof(ScriptCache).Assembly;
				w.Write(mod.FullName);
				w.Write(mod.ManifestModule.ModuleVersionId.ToByteArray());
				w.Write(GameVersion.LongGameVersion);
				w.Write(Environment.Version.ToString());
				foreach ((string path, byte[] text) in scripts)
				{
					w.Write(path);
					w.Write(SHA256.HashData(text));
				}
			});
			HashSet<string> system = SystemFolders();
			string libraries = Hash(w =>
			{
				foreach (DirectoryInfo folder in system.Order(StringComparer.OrdinalIgnoreCase).Select(f => new DirectoryInfo(f)).Where(f => f.Exists))
				{
					foreach (FileInfo dll in folder.GetFiles("*.dll").OrderBy(f => f.Name, StringComparer.Ordinal))
					{
						w.Write(dll.Name);
						w.Write(dll.Length);
						w.Write(dll.LastWriteTimeUtc.Ticks);
					}
				}
				// Those of the mods: only the loaded ones, a mod may be there and switched off.
				foreach (Assembly a in loaded.Where(a => !IsIn(system, a)).OrderBy(a => a.FullName, StringComparer.Ordinal).ThenBy(a => a.Location, StringComparer.Ordinal))
				{
					FileInfo dll = new FileInfo(a.Location);
					w.Write(a.FullName);
					w.Write(a.ManifestModule.ModuleVersionId.ToByteArray());
					w.Write(dll.Exists ? dll.Length : -1);
				}
			});
			return new Key(what, libraries, Hash(w =>
			{
				w.Write(libraries);
				foreach (string file in loaded.Select(a => a.Location).Order(StringComparer.Ordinal))
				{
					w.Write(file);
				}
			}));
		}
		catch (Exception ex)
		{
			capi.Logger.Warning("[AutoChisel] The cache of the generator scripts is not used: " + ex.Message);
			return null;
		}
	}

	/// <summary>Where the libraries of .NET and the game are.</summary>
	private static HashSet<string> SystemFolders()
	{
		string game = Path.GetDirectoryName(typeof(ICoreClientAPI).Assembly.Location);
		string net = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "";
		return new HashSet<string>(net.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(Path.GetDirectoryName)
			.Concat(new[] { game, Path.Combine(game, "Lib"), Path.Combine(game, "Mods") }), StringComparer.OrdinalIgnoreCase);
	}

	private static bool IsIn(HashSet<string> folders, Assembly a) => folders.Contains(Path.GetDirectoryName(a.Location));

	private static string Hash(Action<BinaryWriter> write)
	{
		using MemoryStream ms = new MemoryStream();
		using BinaryWriter w = new BinaryWriter(ms);
		write(w);
		w.Flush();
		return Convert.ToHexString(SHA256.HashData(ms.ToArray()));
	}

	/// <summary>Over the key too: the name of the file holds only a part of it.</summary>
	private static byte[] Sum(Key key, bool skipped, ReadOnlySpan<byte> content)
	{
		using IncrementalHash h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		h.AppendData(Encoding.ASCII.GetBytes(key.Scripts + (skipped ? key.Loaded : key.Libraries)));
		h.AppendData(content);
		return h.GetHashAndReset();
	}

	/// <summary>What was kept for the key, or null. A file that is damaged or can't be read is as good as none.</summary>
	public static CompiledScripts Read(ICoreClientAPI capi, Key key)
	{
		foreach (bool skipped in new[] { false, true })
		{
			string path = PathOf(key.Name(skipped));
			try
			{
				if (!File.Exists(path))
				{
					continue;
				}
				byte[] file = File.ReadAllBytes(path);
				if (file.Length <= SumBytes || !Sum(key, skipped, file.AsSpan(SumBytes)).AsSpan().SequenceEqual(file.AsSpan(0, SumBytes)))
				{
					throw new InvalidDataException("the file is damaged");
				}
				CompiledScripts found = Unpack(file);
				found.Skipped = skipped;
				Touch(path);
				return found;
			}
			catch (Exception ex)
			{
				capi.Logger.Warning("[AutoChisel] The cache of the generator scripts is not used: " + ex.Message);
			}
		}
		return null;
	}

	/// <summary>The files used last are the ones to keep.</summary>
	private static void Touch(string path)
	{
		try
		{
			File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	/// <summary>Keeps the result for the next starts and removes files that are out of date.</summary>
	public static void Write(ICoreClientAPI capi, Key key, CompiledScripts scripts, List<Assembly> loaded)
	{
		string path = PathOf(key.Name(scripts.Skipped));
		try
		{
			HashSet<string> system = SystemFolders();
			scripts.Libraries = loaded.Where(a => IsIn(system, a)).Select(a => a.GetName().Name).ToArray();
			byte[] file = Pack(scripts);
			Sum(key, scripts.Skipped, file.AsSpan(SumBytes)).CopyTo(file, 0);
			Directory.CreateDirectory(Folder);
			string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
			File.WriteAllBytes(tmp, file);
			File.Move(tmp, path, overwrite: true);
		}
		catch (Exception ex)
		{
			capi.Logger.Warning("[AutoChisel] The compiled generator scripts are not kept for the next start: " + ex.Message);
		}
		RemoveOld(key, Path.GetFileName(path));
	}

	private static void RemoveOld(Key key, string current)
	{
		FileInfo[] files;
		try
		{
			files = new DirectoryInfo(Folder).GetFiles();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return;
		}
		string mine = key.Scripts.Substring(0, 16) + "-";
		int kept = 0;
		foreach (FileInfo f in files.OrderByDescending(f => f.Name == current).ThenByDescending(f => f.LastWriteTimeUtc))
		{
			if (f.Name.StartsWith(mine, StringComparison.Ordinal) && f.Extension == ".bin" && kept < MaxFiles)
			{
				kept++;
				continue;
			}
			try
			{
				f.Delete();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Another game may be reading it: next time.
			}
		}
	}

	/// <summary>The file with room for the checksum at its start.</summary>
	private static byte[] Pack(CompiledScripts scripts)
	{
		using MemoryStream ms = new MemoryStream();
		using BinaryWriter w = new BinaryWriter(ms);
		w.Write(new byte[SumBytes]);
		w.Write(scripts.Libraries.Length);
		foreach (string name in scripts.Libraries)
		{
			w.Write(name);
		}
		w.Write(scripts.Parts.Count);
		foreach (CompiledScripts.Part p in scripts.Parts)
		{
			w.Write(p.Dll != null);
			if (p.Dll == null)
			{
				w.Write(p.Warning);
				continue;
			}
			w.Write(p.Files.Count);
			foreach (KeyValuePair<string, string> f in p.Files)
			{
				w.Write(f.Key);
				w.Write(f.Value);
			}
			w.Write(p.Dll.Length);
			w.Write(p.Dll);
		}
		w.Flush();
		return ms.ToArray();
	}

	private static CompiledScripts Unpack(byte[] file)
	{
		using BinaryReader r = new BinaryReader(new MemoryStream(file, SumBytes, file.Length - SumBytes));
		CompiledScripts scripts = new CompiledScripts { Libraries = new string[r.ReadInt32()] };
		for (int i = 0; i < scripts.Libraries.Length; i++)
		{
			scripts.Libraries[i] = r.ReadString();
		}
		for (int left = r.ReadInt32(); left > 0; left--)
		{
			CompiledScripts.Part p = new CompiledScripts.Part();
			if (r.ReadBoolean())
			{
				p.Files = new Dictionary<string, string>();
				for (int n = r.ReadInt32(); n > 0; n--)
				{
					p.Files.Add(r.ReadString(), r.ReadString());
				}
				p.Dll = r.ReadBytes(r.ReadInt32());
			}
			else
			{
				p.Warning = r.ReadString();
			}
			scripts.Parts.Add(p);
		}
		return scripts;
	}
}
