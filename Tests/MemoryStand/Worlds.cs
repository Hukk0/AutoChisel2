using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using AutomaticChiselling;
using Vintagestory.API.Client;

namespace MemoryStand;

using Mod = AutomaticChiselling.AutomaticChiselling;

/// <summary>Leaving a world and entering another one without closing the game: nothing of the left world may stay.</summary>
internal static class Worlds
{
	private static readonly string[] How = new[] { "all closed", "model shown, windows open", "in the middle of chiselling", "background work running", "copy mode on" };

	/// <param name="a">Folder with the player's data, options cycles=10 who=1, a model file.</param>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void Run(string[] a)
	{
		Dictionary<string, string> opt = a.Skip(2).ToDictionary(s => s.Split('=')[0], s => s.Split('=')[1]);
		Browser.Prepare(a[0]);
		Host.WhoMakes = opt.GetValueOrDefault("who", "0") == "1";
		Runs.Head();
		Runs.Baseline();
		int cycles = int.Parse(opt.GetValueOrDefault("cycles", "10"));
		for (int i = 0; i < cycles; i++)
		{
			Stopwatch sw = Stopwatch.StartNew();
			Mem.StartPeak();
			One(i, a[1]);
			Host.NewWorld();
			// What was still being counted for the left world ends by itself.
			System.Threading.Thread.Sleep(3000);
			Runs.Row((i + 1) + " " + How[i % How.Length], sw.Elapsed.TotalSeconds, Mem.StopPeak());
			Runs.Alive("left world " + (i + 1));
			Host.TexturesLeft();
			Host.Makers.Clear();
			if (opt.GetValueOrDefault("who", "0") == "1")
			{
				Heap.Report(12, Array.Empty<object>());
			}
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void One(int i, string path)
	{
		string n = (i + 1) + " ";
		Mod mod = Runs.NewMod();
		ModSettings s = ModSettings.Instance;
		s.AutoLoadPreviews = true;
		s.MaxImportVoxels = 1L << 42;
		s.ChiselOpsPerSecondSP = ModSettings.MaxChiselOpsSP;
		ModelBrowserDialog b = Runs.Get<ModelBrowserDialog>(mod, "browserDialog");
		Runs.Watch(n + "api", Host.Capi);
		Runs.Watch(n + "mod", mod);
		Runs.Watch(n + "browser", b);
		Runs.Watch(n + "block", Host.Blocks[1]);
		Runs.Watch(n + "player", Host.Capi.World.Player);
		// The same in every world: thumbnails, colours, a popup, generators, pixel art, import, copy tab.
		b.TryOpen();
		Browser.Settle(b);
		Browser.Colours(b, 0, i + 1);
		Runs.Call(b, "OpenTextPopup", "Name", "text", (Action<string>)(t => { }));
		Host.Frames(2);
		Runs.Get<GuiDialog>(b, "modalPopup").TryClose();
		foreach (int tab in new[] { 3, 4, 6, 7 })
		{
			Runs.Call(b, "SwitchTab", tab);
			Host.Frames(3);
		}
		Runs.Call(b, "SwitchTab", 2);
		if (i % 5 != 3)
		{
			Host.FramesUntil(() => !Runs.Get<bool>(b, "importBusy") && !Runs.Get<bool>(b, "importTexBusy"));
		}
		Runs.Call(b, "SwitchTab", 5);
		Browser.Generated(b);
		Runs.Call(b, "SwitchTab", 1);
		List<IShapeGenerator> list = Runs.Get<List<IShapeGenerator>>(b, "generators");
		for (int g = 0; g < list.Count; g += 4)
		{
			typeof(ModelBrowserDialog).GetField("selectedGenerator", Runs.Any).SetValue(b, g);
			Runs.Call(b, "ResetGeneratorParams");
			Runs.Call(b, "SetupDialog");
			if (i % 5 != 3)
			{
				Browser.Generated(b);
			}
		}
		Runs.Show(mod, path, 12, n + "model");
		if (i % 5 != 3)
		{
			Host.PumpUntil(() => !Runs.Get<HologramRenderer>(mod, "hologram").IsBuilding);
			Host.Frames(5);
		}
		switch (i % 5)
		{
		case 0:
			b.TryClose();
			Runs.Call(mod, "OnHudStop");
			Host.Frames(5);
			break;
		case 1:
			Runs.Call(b, "SwitchTab", 0);
			Browser.Settle(b);
			Runs.Call(b, "OpenMaterialAssignment", 0);
			Host.Frames(100);
			break;
		case 2:
			b.TryClose();
			Runs.Call(mod, "ConfirmPlacement");
			Host.PumpFor(300);
			Host.World = Runs.WorldAround(mod, 1);
			Host.OwnClock(true);
			Runs.Call(mod, "OnHudStart");
			ChiselConveyor c = null;
			for (int k = 0; k < 2000000 && c == null; k++)
			{
				Host.Step();
				System.Threading.Thread.Sleep(0);
				c = Runs.Get<ChiselConveyor>(mod, "conveyor");
			}
			Runs.Watch(n + "conveyor", c);
			for (int k = 0; k < 20000 && Runs.Get<int>(c, "currentIndex") < 50000; k++)
			{
				Host.Step();
			}
			Console.WriteLine($"    left at {Runs.Get<int>(c, "currentIndex"):N0} operations");
			Host.OwnClock(false);
			break;
		case 3:
			// The player leaves at once: model, hologram, generator and import are still being worked out.
			Runs.Call(b, "SwitchTab", 0);
			Runs.Call(b, "OpenMaterialAssignment", 0);
			break;
		case 4:
			b.TryClose();
			Runs.Call(mod, "OnHudStop");
			Runs.Call(mod, "OnStartCopyModeRequested", "copy");
			Host.Frames(10);
			break;
		}
		mod.Dispose();
		foreach (GuiDialog d in Host.Dialogs.ToArray())
		{
			d.Dispose();
		}
	}
}
