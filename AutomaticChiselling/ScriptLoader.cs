using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// Compiles the player's generator scripts. Those in scripts/ are the player's own: compiled together, they may do
/// anything. Those in scripts/Catalog/ came from other players: each is compiled on its own and loaded only when
/// <see cref="ScriptGuard"/> finds nothing forbidden in it, every time anew.
/// </summary>
public static class ScriptLoader
{
	private static readonly object cacheLock = new object();

	private static List<IShapeGenerator> cachedGenerators;

	private static string cachedSignature;

	/// <summary>The file every loaded generator class came from.</summary>
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Type, string> sources = new System.Runtime.CompilerServices.ConditionalWeakTable<Type, string>();

	/// <summary>The script the generator came from, or null.</summary>
	internal static string SourceOf(IShapeGenerator gen) => gen != null && sources.TryGetValue(gen.GetType(), out string file) ? file : null;

	private static string[] FilesIn(string folder)
	{
		return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.cs") : Array.Empty<string>();
	}

	/// <summary>Name + size + timestamp of every script; changes whenever a script is added, removed or edited.</summary>
	private static string ScriptsSignature()
	{
		try
		{
			string[] files = FilesIn(ModPaths.Scripts).Concat(FilesIn(ModPaths.CatalogScripts)).ToArray();
			Array.Sort(files, StringComparer.OrdinalIgnoreCase);
			return string.Join("|", files.Select(delegate (string f)
			{
				FileInfo fileInfo = new FileInfo(f);
				return fileInfo.FullName + ":" + fileInfo.Length + ":" + fileInfo.LastWriteTimeUtc.Ticks;
			}));
		}
		catch
		{
			return null;
		}
	}

	/// <summary>True when <see cref="LoadUserGenerators"/> would return instantly from cache.</summary>
	public static bool IsUpToDate()
	{
		string text = ScriptsSignature();
		lock (cacheLock)
		{
			return cachedGenerators != null && text != null && text == cachedSignature;
		}
	}

	/// <summary>
	/// Compiled generators, recompiled only when the scripts folder changed (compiling is slow and every
	/// compiled assembly stays in memory). Thread-safe; the returned list must not be modified.
	/// </summary>
	public static List<IShapeGenerator> LoadUserGenerators(ICoreClientAPI capi)
	{
		lock (cacheLock)
		{
			string text = ScriptsSignature();
			if (cachedGenerators != null && text != null && text == cachedSignature)
			{
				return new List<IShapeGenerator>(cachedGenerators);
			}
			List<IShapeGenerator> list = CompileUserGenerators(capi);
			AddCatalogGenerators(capi, list);
			cachedGenerators = list;
			cachedSignature = text;
			return new List<IShapeGenerator>(list);
		}
	}

	private static List<IShapeGenerator> CompileUserGenerators(ICoreClientAPI capi)
	{
		List<IShapeGenerator> list = new List<IShapeGenerator>();
		string[] files = FilesIn(ModPaths.Scripts);
		if (files.Length == 0)
		{
			return list;
		}
		List<MetadataReference> list2 = References();
		List<SyntaxTree> list3 = new List<SyntaxTree>();
		List<string> list4 = new List<string>();
		string[] array3 = files;
		string[] array4 = array3;
		string[] array5 = array4;
		foreach (string path in array5)
		{
			try
			{
				string text = File.ReadAllText(path);
				list3.Add(CSharpSyntaxTree.ParseText(text, null, path));
				list4.Add(Path.GetFileName(path));
			}
			catch (Exception ex)
			{
				capi.Logger.Warning("[AutoChisel] Failed to read script '" + Path.GetFileName(path) + "': " + ex.Message);
			}
		}
		if (list3.Count == 0)
		{
			return list;
		}
		if (TryCompileAndLoad(capi, list3, list2, list, out var _))
		{
			return list;
		}
		capi.Logger.Warning("[AutoChisel] Bulk compile failed — falling back to per-file mode.");
		for (int k = 0; k < list3.Count; k++)
		{
			List<SyntaxTree> trees = new List<SyntaxTree> { list3[k] };
			if (!TryCompileAndLoad(capi, trees, list2, list, out var error2))
			{
				capi.Logger.Warning("[AutoChisel] Skipping '" + list4[k] + "': " + error2);
			}
		}
		return list;
	}

	private static List<MetadataReference> References()
	{
		// Scripts may use Parallel: its assembly has to be loaded to be in the list below.
		System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(System.Threading.Tasks.Parallel).TypeHandle);
		List<MetadataReference> list = new List<MetadataReference>();
		foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			try
			{
				if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
				{
					list.Add(MetadataReference.CreateFromFile(assembly.Location));
				}
			}
			catch
			{
			}
		}
		return list;
	}

	// ---------------------------------------------------------------- scripts of other players

	/// <summary>Compiled and checked before, by the hash of the text: an assembly once loaded stays in memory anyway.</summary>
	private static readonly Dictionary<string, Type[]> checkedScripts = new Dictionary<string, Type[]>();

	private static void AddCatalogGenerators(ICoreClientAPI capi, List<IShapeGenerator> generators)
	{
		foreach (string file in FilesIn(ModPaths.CatalogScripts))
		{
			try
			{
				byte[] text = File.ReadAllBytes(file);
				string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(text));
				if (!checkedScripts.TryGetValue(key, out Type[] types))
				{
					byte[] dll = CompileAlone(text, out string error);
					if (dll != null)
					{
						types = GeneratorTypes(Assembly.Load(dll)).ToArray();
						checkedScripts[key] = types;
					}
					else
					{
						capi.Logger.Warning("[AutoChisel] Generator from the catalog '" + Path.GetFileName(file) + "' is not loaded: " + error);
						continue;
					}
				}
				foreach (Type type in types)
				{
					IShapeGenerator gen = (IShapeGenerator)Activator.CreateInstance(type);
					// The first call of the script's code: one that fails here would fail in the window.
					if (string.IsNullOrWhiteSpace(gen.Name) || gen.Parameters == null)
					{
						continue;
					}
					sources.AddOrUpdate(type, file);
					generators.Add(gen);
				}
			}
			catch (Exception ex)
			{
				capi.Logger.Warning("[AutoChisel] Generator from the catalog '" + Path.GetFileName(file) + "' is not loaded: " + ex.Message);
			}
		}
	}

	private static IEnumerable<Type> GeneratorTypes(Assembly assembly)
	{
		return assembly.GetTypes().Where(t => typeof(IShapeGenerator).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
	}

	/// <summary>
	/// Why the script can't be shared or taken from the catalog, or null when it can: it has to compile without
	/// other scripts, use nothing forbidden and hold a generator. Nothing of it runs here.
	/// </summary>
	internal static Func<string> SharingProblem(byte[] script)
	{
		byte[] dll = CompileAlone(script, out string error, out List<string> forbidden);
		if (forbidden?.Count > 0)
		{
			string what = string.Join(", ", forbidden.Take(4)) + (forbidden.Count > 4 ? "…" : "");
			return Lang.Live("The catalog takes only generators that calculate. This one uses: {0}.", "Каталог принимает только генераторы, которые лишь вычисляют. Этот использует: {0}.", what);
		}
		if (dll == null)
		{
			return Lang.Live("The script does not work on its own, without other scripts: {0}", "Скрипт не работает сам по себе, без других скриптов: {0}", error);
		}
		using System.Reflection.PortableExecutable.PEReader pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(dll));
		System.Reflection.Metadata.MetadataReader r = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
		bool any = r.TypeReferences.Any(h => r.GetString(r.GetTypeReference(h).Name) == nameof(IShapeGenerator));
		return any ? null : Lang.Live("There is no generator in the script.", "В скрипте нет генератора.");
	}

	private static byte[] CompileAlone(byte[] script, out string error)
	{
		byte[] dll = CompileAlone(script, out error, out List<string> forbidden);
		if (forbidden?.Count > 0)
		{
			error = "it uses " + string.Join(", ", forbidden);
		}
		return dll;
	}

	/// <summary>The compiled script, or null when it does not compile or uses what it may not.</summary>
	private static byte[] CompileAlone(byte[] script, out string error, out List<string> forbidden)
	{
		error = null;
		forbidden = null;
		string text;
		using (StreamReader reader = new StreamReader(new MemoryStream(script), System.Text.Encoding.UTF8))
		{
			text = reader.ReadToEnd();
		}
		CSharpCompilation c = CSharpCompilation.Create("CatalogGen_" + Guid.NewGuid().ToString("N"), new[] { CSharpSyntaxTree.ParseText(text) }, References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: false));
		using MemoryStream ms = new MemoryStream();
		EmitResult made = c.Emit(ms);
		if (!made.Success)
		{
			Diagnostic d = made.Diagnostics.First(x => x.Severity == DiagnosticSeverity.Error);
			error = "(" + (d.Location.GetLineSpan().StartLinePosition.Line + 1) + ") " + d.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
			return null;
		}
		byte[] dll = ms.ToArray();
		forbidden = ScriptGuard.Forbidden(dll);
		return (forbidden.Count == 0) ? dll : null;
	}

	private static bool TryCompileAndLoad(ICoreClientAPI capi, List<SyntaxTree> trees, List<MetadataReference> references, List<IShapeGenerator> generators, out string error)
	{
		error = null;
		string assemblyName = "UserGen_" + Guid.NewGuid().ToString("N");
		// Optimized: the default is a debug build, whose loops over voxels run several times slower.
		CSharpCompilation cSharpCompilation = CSharpCompilation.Create(assemblyName, trees, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
		using (MemoryStream memoryStream = new MemoryStream())
		{
			EmitResult emitResult = cSharpCompilation.Emit(memoryStream);
			if (!emitResult.Success)
			{
				List<string> list = (from d in emitResult.Diagnostics.Where((Diagnostic d) => d.Severity == DiagnosticSeverity.Error).Take(5)
					select d.ToString()).ToList();
				error = string.Join(" | ", list);
				if (trees.Count > 1)
				{
					capi.Logger.Warning($"[AutoChisel] Bulk compile errors ({list.Count}):");
					foreach (string item in list)
					{
						capi.Logger.Warning("  " + item);
					}
				}
				return false;
			}
			memoryStream.Seek(0L, SeekOrigin.Begin);
			Assembly assembly = Assembly.Load(memoryStream.ToArray());
			foreach (Type type in GeneratorTypes(assembly))
			{
				try
				{
					string source = cSharpCompilation.GetTypeByMetadataName(type.FullName)?.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.FilePath;
					if (!string.IsNullOrEmpty(source))
					{
						sources.AddOrUpdate(type, source);
					}
					IShapeGenerator shapeGenerator = (IShapeGenerator)Activator.CreateInstance(type);
					string assetFolderName = shapeGenerator.AssetFolderName;
					if (!string.IsNullOrEmpty(assetFolderName))
					{
						try
						{
							GeneratorAssets.FolderPath(assetFolderName);
						}
						catch (Exception ex)
						{
							capi.Logger.Warning($"[AutoChisel] Could not create asset folder '{assetFolderName}' for {shapeGenerator.Name}: {ex.Message}");
						}
					}
					generators.Add(shapeGenerator);
					capi.Logger.Notification("[AutoChisel] Loaded user generator: " + shapeGenerator.Name);
				}
				catch (Exception ex2)
				{
					capi.Logger.Warning("[AutoChisel] Cannot instantiate " + type.Name + ": " + ex2.Message);
				}
			}
		}
		return true;
	}
}
