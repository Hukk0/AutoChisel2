using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// Compiles the player's generator scripts. Those in scripts/ are the player's own: compiled together, they may do
/// anything; the result is kept on the disk (<see cref="ScriptCache"/>). Those in scripts/Catalog/ came from other players:
/// each is compiled on its own and loaded only when <see cref="ScriptGuard"/> finds nothing forbidden in it, every time
/// anew, never from the disk.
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

	/// <summary>
	/// The generators when they are loaded and no script has changed since. Otherwise null: <see cref="LoadUserGenerators"/>
	/// has work to do, or is at it right now. Never waits, so the main thread may ask.
	/// </summary>
	public static List<IShapeGenerator> LoadedGenerators()
	{
		string text = ScriptsSignature();
		if (text == null || !Monitor.TryEnter(cacheLock))
		{
			return null;
		}
		try
		{
			return cachedGenerators != null && text == cachedSignature ? new List<IShapeGenerator>(cachedGenerators) : null;
		}
		finally
		{
			Monitor.Exit(cacheLock);
		}
	}

	/// <summary>
	/// Compiled generators, recompiled only when the scripts folder changed (compiling is slow and every
	/// compiled assembly stays in memory). Takes seconds then: never on the main thread. Thread-safe; the returned
	/// list must not be modified.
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
			List<IShapeGenerator> list = LoadOwnGenerators(capi);
			AddCatalogGenerators(capi, list);
			cachedGenerators = list;
			cachedSignature = text;
			return new List<IShapeGenerator>(list);
		}
	}

	/// <summary>The player's own scripts: compiled, or taken from the disk when an earlier start compiled the same ones.</summary>
	private static List<IShapeGenerator> LoadOwnGenerators(ICoreClientAPI capi)
	{
		Stopwatch time = Stopwatch.StartNew();
		List<IShapeGenerator> list = new List<IShapeGenerator>();
		List<(string path, byte[] text)> scripts = new List<(string, byte[])>();
		bool unread = false;
		foreach (string path in FilesIn(ModPaths.Scripts))
		{
			try
			{
				scripts.Add((path, File.ReadAllBytes(path)));
			}
			catch (Exception ex)
			{
				unread = true;
				capi.Logger.Warning("[AutoChisel] Failed to read script '" + Path.GetFileName(path) + "': " + ex.Message);
			}
		}
		if (scripts.Count == 0)
		{
			return list;
		}
		List<Assembly> libraries = Libraries();
		ScriptCache.Key key = unread ? null : ScriptCache.KeyOf(capi, scripts, libraries);
		CompiledScripts compiled = key == null ? null : LoadKept(capi, key, list);
		bool kept = compiled != null;
		if (!kept)
		{
			compiled = Compile(capi, scripts, libraries, list);
			if (key != null)
			{
				ScriptCache.Write(capi, key, compiled, Libraries());
			}
		}
		capi.Logger.Notification(FormattableString.Invariant($"[AutoChisel] Generator scripts {(kept ? "taken from the cache" : "compiled")} in {time.Elapsed.TotalSeconds:0.00} s ({key?.Name(compiled.Skipped) ?? "not kept"})."));
		return list;
	}

	/// <summary>Loads what an earlier start compiled; null when there is nothing for the key or it does not load.</summary>
	private static CompiledScripts LoadKept(ICoreClientAPI capi, ScriptCache.Key key, List<IShapeGenerator> generators)
	{
		CompiledScripts kept = ScriptCache.Read(capi, key);
		if (kept == null)
		{
			return null;
		}
		List<Type[]> types = new List<Type[]>();
		try
		{
			foreach (CompiledScripts.Part part in kept.Parts)
			{
				if (part.Dll == null)
				{
					types.Add(null);
					continue;
				}
				Assembly assembly = Assembly.Load(part.Dll);
				// The libraries it uses need not be loaded by now, but they have to be there.
				AssemblyLoadContext context = AssemblyLoadContext.GetLoadContext(assembly);
				foreach (AssemblyName name in assembly.GetReferencedAssemblies())
				{
					context.LoadFromAssemblyName(name);
				}
				types.Add(GeneratorTypes(assembly).ToArray());
			}
		}
		catch (Exception ex)
		{
			capi.Logger.Warning("[AutoChisel] The cached generator scripts don't load and are compiled again: " + ex.Message);
			return null;
		}
		keptLibraries = kept.Libraries;
		for (int i = 0; i < types.Count; i++)
		{
			if (types[i] == null)
			{
				capi.Logger.Warning(kept.Parts[i].Warning);
			}
			else
			{
				AddGenerators(capi, types[i], kept.Parts[i].Files, generators);
			}
		}
		return kept;
	}

	/// <summary>Compiles the scripts together, or one by one when that fails, and adds their generators.</summary>
	private static CompiledScripts Compile(ICoreClientAPI capi, List<(string path, byte[] text)> scripts, List<Assembly> libraries, List<IShapeGenerator> generators)
	{
		CompiledScripts result = new CompiledScripts();
		List<MetadataReference> references = References(libraries);
		List<SyntaxTree> trees = new List<SyntaxTree>();
		foreach ((string path, byte[] text) in scripts)
		{
			// As File.ReadAllText.
			using StreamReader reader = new StreamReader(new MemoryStream(text), System.Text.Encoding.UTF8);
			trees.Add(CSharpSyntaxTree.ParseText(reader.ReadToEnd(), null, path));
		}
		if (TryCompileAndLoad(capi, trees, references, result, generators, out var _))
		{
			return result;
		}
		Warn(capi, result, "[AutoChisel] Bulk compile failed — falling back to per-file mode.");
		foreach (SyntaxTree tree in trees)
		{
			if (!TryCompileAndLoad(capi, new List<SyntaxTree> { tree }, references, result, generators, out var error))
			{
				result.Skipped = true;
				Warn(capi, result, "[AutoChisel] Skipping '" + Path.GetFileName(tree.FilePath) + "': " + error);
			}
		}
		return result;
	}

	/// <summary>A line that belongs to the result: it is logged again when the result comes from the cache.</summary>
	private static void Warn(ICoreClientAPI capi, CompiledScripts result, string line)
	{
		capi.Logger.Warning(line);
		result.Parts.Add(new CompiledScripts.Part { Warning = line });
	}

	/// <summary>
	/// What was loaded when the scripts taken from the cache had been compiled. The compiler itself brings in libraries that
	/// scripts may use as well; at this start it did not run, so whatever is compiled later would miss them.
	/// </summary>
	private static string[] keptLibraries = Array.Empty<string>();

	/// <summary>What scripts may use: the loaded assemblies that are files.</summary>
	private static List<Assembly> Libraries()
	{
		// Scripts may use Parallel: its assembly has to be loaded to be in the list below.
		System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(System.Threading.Tasks.Parallel).TypeHandle);
		foreach (string name in keptLibraries)
		{
			try
			{
				Assembly.Load(new AssemblyName(name));
			}
			catch
			{
			}
		}
		List<Assembly> list = new List<Assembly>();
		foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			try
			{
				if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
				{
					list.Add(assembly);
				}
			}
			catch
			{
			}
		}
		return list;
	}

	private static List<MetadataReference> References() => References(Libraries());

	private static List<MetadataReference> References(List<Assembly> libraries)
	{
		List<MetadataReference> list = new List<MetadataReference>();
		foreach (Assembly assembly in libraries)
		{
			try
			{
				list.Add(MetadataReference.CreateFromFile(assembly.Location));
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

	private static bool TryCompileAndLoad(ICoreClientAPI capi, List<SyntaxTree> trees, List<MetadataReference> references, CompiledScripts result, List<IShapeGenerator> generators, out string error)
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
					Warn(capi, result, $"[AutoChisel] Bulk compile errors ({list.Count}):");
					foreach (string item in list)
					{
						Warn(capi, result, "  " + item);
					}
				}
				return false;
			}
			byte[] dll = memoryStream.ToArray();
			Type[] types = GeneratorTypes(Assembly.Load(dll)).ToArray();
			Dictionary<string, string> files = new Dictionary<string, string>();
			foreach (Type type in types)
			{
				string source = cSharpCompilation.GetTypeByMetadataName(type.FullName)?.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.FilePath;
				if (!string.IsNullOrEmpty(source))
				{
					files[type.FullName] = Path.GetFileName(source);
				}
			}
			result.Parts.Add(new CompiledScripts.Part { Dll = dll, Files = files });
			AddGenerators(capi, types, files, generators);
		}
		return true;
	}

	/// <param name="files">Full name of a generator's class → name of its script.</param>
	private static void AddGenerators(ICoreClientAPI capi, Type[] types, Dictionary<string, string> files, List<IShapeGenerator> generators)
	{
		foreach (Type type in types)
		{
			try
			{
				if (files.TryGetValue(type.FullName, out string file))
				{
					sources.AddOrUpdate(type, Path.Combine(ModPaths.Scripts, file));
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
}
