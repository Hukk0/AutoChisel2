using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AutomaticChiselling;
using Vintagestory.API.Client;
using GamePaths = Vintagestory.API.Config.GamePaths;

namespace MemoryStand;

using Mod = AutomaticChiselling.AutomaticChiselling;

/// <summary>The browser window: thumbnails, folders, every tab, generators, pixel art, the colours window, popups.</summary>
internal static class Browser
{
	private static string Home => Path.Combine(GamePaths.DataPath, "autochisel");

	/// <summary>The player's models, scripts, picture and colours are copied: the mod works on the copies.</summary>
	internal static void Prepare(string from)
	{
		foreach (string d in new[] { "models", "scripts", "images", "mesh_imports", "fonts", "statue-looks" })
		{
			string dst = Path.Combine(Home, d);
			if (Directory.Exists(dst))
			{
				Directory.Delete(dst, true);
			}
			foreach (string f in Directory.Exists(Path.Combine(from, d)) ? Directory.GetFiles(Path.Combine(from, d), "*", SearchOption.AllDirectories) : Array.Empty<string>())
			{
				string to = Path.Combine(dst, Path.GetRelativePath(Path.Combine(from, d), f));
				Directory.CreateDirectory(Path.GetDirectoryName(to));
				File.Copy(f, to);
			}
		}
		foreach (string f in new[] { "material_mappings.json", "original_materials.json", "palettes.json", "material_rules.json", ".defaults_installed" })
		{
			if (File.Exists(Path.Combine(from, f)))
			{
				File.Copy(Path.Combine(from, f), Path.Combine(Home, f), true);
			}
		}
		if (Directory.Exists(Path.Combine(Home, "cache")))
		{
			Directory.Delete(Path.Combine(Home, "cache"), true);
		}
	}

	private static void Row(string step, Stopwatch sw)
	{
		double s = sw.Elapsed.TotalSeconds;
		long peak = Mem.StopPeak();
		Runs.Row(step, s, peak);
		Mem.StartPeak();
		sw.Restart();
	}

	private static bool Idle(ModelBrowserDialog b)
	{
		return Runs.Get<long>(b, "bgTickId") == 0 && !Runs.Get<bool>(b, "statsJobRunning") && Runs.Get<int>(b, "thumbJobsRunning") == 0
			&& !Runs.Get<bool>(b, "folderThumbJobRunning") && ((System.Collections.IList)Runs.Get<object>(b, "folderThumbQueue")).Count == 0 && !Runs.Get<bool>(b, "generatorsLoading");
	}

	internal static void Settle(ModelBrowserDialog b)
	{
		int calm = 0;
		Host.FramesUntil(() => (calm = Idle(b) ? (calm + 1) : 0) > 20);
	}

	/// <summary>Every generator with its default settings: time and fingerprint of the shape (best of three).</summary>
	public static void Generators(string[] a)
	{
		Prepare(a[0]);
		List<IShapeGenerator> list = ScriptLoader.LoadUserGenerators(Host.Capi);
		double all = 0;
		foreach (IShapeGenerator g in list.OrderBy(g => g.Name, StringComparer.Ordinal))
		{
			Dictionary<string, object> p = g.Parameters.ToDictionary(x => x.Id, x => x.Default);
			double best = double.MaxValue;
			string got = "";
			for (int k = 0; k < 3; k++)
			{
				Stopwatch sw = Stopwatch.StartNew();
				try
				{
					g.PrepareOnMainThread(Host.Capi, p);
					GeneratedShape s = g.Generate(p);
					best = Math.Min(best, sw.Elapsed.TotalSeconds);
					string path = Path.Combine(GamePaths.DataPath, "gen.acm");
					CompactModelFile.Write(path, s, s.BlockAligned);
					got = s.CountSolid().ToString("N0") + " voxels " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).Substring(0, 12);
				}
				catch (Exception ex)
				{
					got = ex.Message;
					best = 0;
					break;
				}
			}
			all += best;
			Console.WriteLine($"{g.Name,-34}{best,8:0.000}  {got}");
		}
		Console.WriteLine($"{"all",-34}{all,8:0.000}");
		// A script is edited: compiled again each time.
		string edited = Directory.GetFiles(ModPaths.Scripts, "*.cs").First();
		list = null;
		long before = Mem.Live();
		for (int k = 0; k < 6; k++)
		{
			File.AppendAllText(edited, "\n// " + k);
			Stopwatch sw = Stopwatch.StartNew();
			ScriptLoader.LoadUserGenerators(Host.Capi);
			Console.WriteLine($"compiled again in {sw.Elapsed.TotalSeconds:0.00} s: {(Mem.Live() - before) / 1048576.0:0.0} MB more in use, process {Mem.MB(Mem.Private)}");
		}
	}

	/// <param name="a">Folder with the player's data and options: rounds=2 gens=all|name,name fresh=1.</param>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void Run(string[] a)
	{
		Dictionary<string, string> opt = a.Skip(1).Where(s => s.Contains('=')).ToDictionary(s => s.Split('=')[0], s => s.Split('=')[1]);
		Prepare(a[0]);
		Runs.Head();
		Runs.Baseline();
		Stopwatch sw = Stopwatch.StartNew();
		Mem.StartPeak();
		Host.WhoMakes = opt.GetValueOrDefault("who", "0") == "1";
		Mod mod = Runs.NewMod();
		ModSettings.Instance.AutoLoadPreviews = true;
		ModSettings.Instance.MaxImportVoxels = 1L << 42;
		Row("mod started (generators compiled)", sw);
		for (int round = 1; round <= int.Parse(opt.GetValueOrDefault("rounds", "2")); round++)
		{
			Round(mod, round, opt.GetValueOrDefault("gens", "all"), sw);
			Console.WriteLine($"    windows the game still keeps: {Host.Dialogs.Count} ({string.Join(", ", Host.Dialogs.GroupBy(d => d.GetType().Name).Select(g => g.Key + " " + g.Count()))}), window contents {Host.Composers}, tick listeners {Host.Listeners}, handlers {Host.EventHandlers}");
			Runs.Alive("round " + round);
		}
		Host.PumpFor(35000);
		Row("35 s later", sw);
		Runs.Alive("end");
		if (opt.GetValueOrDefault("who", "0") == "1")
		{
			Host.TexturesLeft();
			Heap.Report(25, mod, Host.Capi);
		}
		Mem.StopPeak();
		GC.KeepAlive(mod);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Round(Mod mod, int round, string gens, Stopwatch sw)
	{
		ModelBrowserDialog b = Runs.Get<ModelBrowserDialog>(mod, "browserDialog");
		string n = round + " ";
		b.TryOpen();
		Settle(b);
		Row(n + "models tab, thumbnails", sw);
		string[] folders = Directory.GetDirectories(Path.Combine(Home, "models")).Select(Path.GetFileName).ToArray();
		foreach (string f in folders)
		{
			Runs.Call(b, "EnterFolder", f);
			Settle(b);
		}
		Runs.Call(b, "EnterFolder", "");
		Settle(b);
		Row(n + "folders there and back", sw);
		for (int i = 0; i < 20; i++)
		{
			b.TryClose();
			Host.Frames(2);
			b.TryOpen();
			Host.Frames(2);
		}
		Settle(b);
		Row(n + "closed and opened 20 times", sw);
		// Colours window of every model.
		int models = ((System.Collections.IList)Runs.Get<object>(b, "models")).Count;
		for (int i = 0; i < models; i++)
		{
			Colours(b, i, round);
		}
		Row(n + "colours window of " + models + " models", sw);
		for (int i = 0; i < 20; i++)
		{
			Runs.Call(b, "OpenTextPopup", "Name", "text", (Action<string>)(s => { }));
			Host.Frames(2);
			Runs.Get<GuiDialog>(b, "modalPopup")?.TryClose();
			Host.Frames(2);
		}
		Row(n + "20 name popups", sw);
		foreach (int tab in new[] { 3, 4, 6, 7 })
		{
			Runs.Call(b, "SwitchTab", tab);
			Host.Frames(10);
		}
		Row(n + "settings, copy, builder, convert tabs", sw);
		Runs.Call(b, "SwitchTab", 2);
		Host.FramesUntil(() => !Runs.Get<bool>(b, "importBusy") && !Runs.Get<bool>(b, "importTexBusy"));
		Host.Frames(20);
		Watch(b, "cachedImportStorage", n + "import");
		Runs.Call(b, "OnImportGenerate");
		b.TryClose();
		Host.FramesUntil(() => !Runs.Get<bool>(b, "importSaving"));
		Host.Frames(5);
		Console.WriteLine("    closed while saving: import " + ((Runs.Get<object>(b, "cachedImportStorage") == null) ? "let go" : "KEPT"));
		foreach (string f in Directory.GetFiles(Path.Combine(Home, "models"), "*Untitled*"))
		{
			File.Delete(f);
		}
		b.TryOpen();
		Host.Frames(5);
		Row(n + "import tab, saved", sw);
		Runs.Call(b, "SwitchTab", 5);
		Generated(b);
		Watch(b, "cachedGeneratorStorage", n + "pixel art");
		Row(n + "pixel art tab", sw);
		Runs.Call(b, "SwitchTab", 1);
		List<IShapeGenerator> list = Runs.Get<List<IShapeGenerator>>(b, "generators");
		for (int i = 0; i < list.Count; i++)
		{
			string name = list[i].Name;
			if (gens != "all" && !gens.Split(',').Any(g => name.Contains(g, StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}
			typeof(ModelBrowserDialog).GetField("selectedGenerator", Runs.Any).SetValue(b, i);
			Runs.Call(b, "ResetGeneratorParams");
			Runs.Call(b, "SetupDialog");
			Generated(b);
			foreach (object box in ((System.Collections.IEnumerable)Runs.Get<object>(b, "choiceBoxes")).Cast<object>().ToArray())
			{
				Runs.Call(b, "OpenChoiceList", box);
				Host.Frames(2);
				Runs.Call(b, "CloseChoiceList");
			}
			Watch(b, "cachedGeneratorStorage", n + name);
			if (round == 1 && Runs.Get<string>(b, "genStatusText") is string err)
			{
				Console.WriteLine("    " + name + ": " + err);
			}
			if (gens != "all")
			{
				Row(n + name, sw);
			}
		}
		Row(n + "generators", sw);
		b.TryClose();
		Host.Frames(5);
		Host.PumpFor(4000);
		Row(n + "closed", sw);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Watch(ModelBrowserDialog b, string field, string name)
	{
		object o = Runs.Get<object>(b, field);
		if (o == null)
		{
			Console.WriteLine("    " + name + ": nothing was made");
			return;
		}
		Runs.Watch(name, o);
	}

	internal static void Generated(ModelBrowserDialog b)
	{
		Host.Frames(2);
		Host.FramesUntil(() => !Runs.Get<bool>(b, "genTexBusy") && (Runs.Get<object>(b, "cachedGeneratorStorage") != null && Runs.Get<string>(b, "cachedGenShapeSig") == Runs.Get<string>(b, "genPreviewSig") || Runs.Get<string>(b, "genStatusText") is string s && s != Lang.T("Computing preview…")));
		Host.Frames(5);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static void Colours(ModelBrowserDialog b, int i, int round)
	{
		object before = Runs.Get<object>(b, "openMaterialDialog");
		Runs.Call(b, "OpenMaterialAssignment", i);
		Host.FramesUntil(() => Runs.Get<object>(b, "openMaterialDialog") != before);
		MaterialAssignmentDialog d = Runs.Get<MaterialAssignmentDialog>(b, "openMaterialDialog");
		Host.Frames(60);
		Runs.Watch(round + " colours window " + i, Runs.Get<object>(d, "storage"));
		Runs.Call(d, "OpenPaletteList");
		Host.Frames(3);
		Runs.Call(d, "ClosePaletteList");
		for (int k = 0; k < 3; k++)
		{
			Runs.Call(d, "OpenColourPicker", Runs.Get<List<byte>>(d, "rowsShown")[0]);
			Host.Frames(5);
			Runs.Call(d, "OnAssignmentChanged", Runs.Get<List<byte>>(d, "rowsShown")[0], "game:mat-" + (10 + k));
			Host.Frames(5);
		}
		CollectiblePickerPopup pick = new CollectiblePickerPopup(Host.Capi, "Block", "", s => { });
		pick.TryOpen();
		Host.Frames(3);
		pick.TryClose();
		d.TryClose();
		Host.Frames(5);
	}
}
