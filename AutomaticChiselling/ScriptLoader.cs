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

public static class ScriptLoader
{
	private static readonly object cacheLock = new object();

	private static List<IShapeGenerator> cachedGenerators;

	private static string cachedSignature;

	/// <summary>Name + size + timestamp of every script; changes whenever a script is added, removed or edited.</summary>
	private static string ScriptsSignature()
	{
		try
		{
			if (!Directory.Exists(ModPaths.Scripts))
			{
				return "";
			}
			string[] files = Directory.GetFiles(ModPaths.Scripts, "*.cs");
			Array.Sort(files, StringComparer.OrdinalIgnoreCase);
			return string.Join("|", files.Select(delegate (string f)
			{
				FileInfo fileInfo = new FileInfo(f);
				return fileInfo.Name + ":" + fileInfo.Length + ":" + fileInfo.LastWriteTimeUtc.Ticks;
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
			cachedGenerators = list;
			cachedSignature = text;
			return new List<IShapeGenerator>(list);
		}
	}

	private static List<IShapeGenerator> CompileUserGenerators(ICoreClientAPI capi)
	{
		List<IShapeGenerator> list = new List<IShapeGenerator>();
		if (!Directory.Exists(ModPaths.Scripts))
		{
			return list;
		}
		string[] files = Directory.GetFiles(ModPaths.Scripts, "*.cs");
		if (files.Length == 0)
		{
			return list;
		}
		// Scripts may use Parallel: its assembly has to be loaded to be in the list below.
		System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(System.Threading.Tasks.Parallel).TypeHandle);
		List<MetadataReference> list2 = new List<MetadataReference>();
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		Assembly[] array = assemblies;
		Assembly[] array2 = array;
		foreach (Assembly assembly in array2)
		{
			try
			{
				if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
				{
					list2.Add(MetadataReference.CreateFromFile(assembly.Location));
				}
			}
			catch
			{
			}
		}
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
			Type[] types = assembly.GetTypes();
			Type[] array = types;
			Type[] array2 = array;
			foreach (Type type in array2)
			{
				if (!typeof(IShapeGenerator).IsAssignableFrom(type) || type.IsAbstract || type.IsInterface)
				{
					continue;
				}
				try
				{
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
