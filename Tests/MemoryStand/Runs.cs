using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AutomaticChiselling;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Mod = AutomaticChiselling.AutomaticChiselling;

namespace MemoryStand;

/// <summary>Whole runs of the mod's main class on the fake world: model, hologram, building, chiselling, checking, done.</summary>
internal static class Runs
{
	internal const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

	internal static readonly List<(string name, WeakReference r)> Watched = new List<(string, WeakReference)>();

	private static long baseLive;

	internal static object Call(object o, string name, params object[] a)
	{
		MethodInfo m = o.GetType().GetMethods(Any).First(x => x.Name == name && x.GetParameters().Length == a.Length);
		return m.Invoke(o, a);
	}

	internal static T Get<T>(object o, string field) => (T)o.GetType().GetField(field, Any).GetValue(o);

	internal static void Watch(string name, object o)
	{
		// A watch on nothing would always say "let go".
		Watched.Add((name, new WeakReference(o ?? throw new ArgumentNullException(name))));
	}

	internal static void Alive(string when)
	{
		Mem.Live();
		List<string> alive = Watched.Where(w => w.r.IsAlive).Select(w => w.name).ToList();
		Console.WriteLine($"    {when}: still held {alive.Count} of {Watched.Count}" + ((alive.Count > 0) ? (" (" + string.Join(", ", alive) + ")") : ""));
	}

	internal static void Baseline()
	{
		baseLive = Mem.Live();
	}

	internal static void Head()
	{
		Console.WriteLine($"{"MB",-46}{"sec",8}{"mod",8}{"world",8}{"process",9}{"peak",8}{"GL obj",8}");
	}

	/// <summary>"mod" = managed memory in use, without the stand's world and without what there was at the start.</summary>
	internal static void Row(string step, double sec, long peak)
	{
		long live = Mem.Live();
		long world = Host.World?.Bytes ?? 0;
		Console.WriteLine($"{step,-46}{sec,8:0.00}{Mem.MB(live - world - baseLive),8}{Mem.MB(world),8}{Mem.MB(Mem.Private),9}{Mem.MB(peak),8}{Mem.Card().objects,8}");
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static Mod NewMod()
	{
		Mod mod = new Mod();
		mod.StartClientSide(Host.Capi);
		Get<HologramRenderer>(mod, "hologram").SetShader(Host.MakeShader(HologramShader.VertexCode, HologramShader.FragmentCode));
		Host.Fire("LevelFinalize");
		// The generators are compiled in the background.
		object browser = Get<object>(mod, "browserDialog");
		Host.PumpUntil(() => !Get<bool>(browser, "generatorsLoading"));
		Host.PumpFor(50);
		return mod;
	}

	private static (BlockPos min, BlockPos max) box;

	/// <param name="a">Options "name=value" and model files.</param>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void Carve(string[] a)
	{
		Dictionary<string, string> opt = a.Where(s => s.Contains('=') && !s.Contains('\\') && !s.Contains('/')).ToDictionary(s => s.Split('=')[0], s => s.Split('=')[1]);
		string[] models = a.Where(s => !opt.Keys.Any(k => s.StartsWith(k + "="))).ToArray();
		int colours = int.Parse(opt.GetValueOrDefault("colours", "12"));
		int rounds = int.Parse(opt.GetValueOrDefault("rounds", "1"));
		ModSettings s = ModSettings.Instance;
		s.ChiselOpsPerSecondSP = ModSettings.MaxChiselOpsSP;
		s.BreakPerSecondSP = ModSettings.MaxBreakSP;
		s.PlacePerSecondSP = ModSettings.MaxPlaceSP;
		s.BreakExtraBlocks = opt.GetValueOrDefault("break", "0") == "1";
		s.BuilderEnabled = opt.GetValueOrDefault("build", "0") == "1";
		s.RepairChisel = opt.GetValueOrDefault("repair", "0") == "1";
		Mod mod = NewMod();
		baseLive = Mem.Live();
		Console.WriteLine($"colours={colours} break={s.BreakExtraBlocks} build={s.BuilderEnabled} repair={s.RepairChisel}");
		Head();
		Row("mod started", 0, Mem.Private);
		for (int r = 1; r <= rounds; r++)
		{
			foreach (string path in models)
			{
				Host.OwnClock(false);
				One(mod, path, r, colours, s.BuilderEnabled ? 0 : 200, opt);
			}
		}
		Host.OwnClock(false);
		Host.PumpFor(35000);
		Row("35 s later", 35, Mem.Private);
		Alive("end");
		if (opt.GetValueOrDefault("who", "0") == "1")
		{
			Heap.Report(25, mod, Host.Capi);
		}
		Console.WriteLine($"    left in the game: {Host.Listeners} tick listeners, {Host.Callbacks} callbacks, {Host.EventHandlers} event handlers; unanswered drawing calls: {string.Join(", ", Host.Unanswered)}");
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static void Show(Mod mod, string path, int colours, string name)
	{
		VoxelsStorage st = VoxelsStorage.FromPath(path);
		Watch(name, st);
		MaterialMapping map = new MaterialMapping();
		if (colours > 0)
		{
			int i = 0;
			foreach (byte b in st.UsedPaletteIndices)
			{
				map.Assignments[b] = "game:mat-" + (1 + i++ % colours);
			}
		}
		Call(mod, "ApplyLoadedModel", st, map);
		Call(mod, "ShowHologramAt", new BlockPos(512000, 120, 512000, 0), false);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	internal static FakeWorld WorldAround(Mod mod, int fill)
	{
		List<BlockPos> box = Get<VoxelsStorage>(mod, "storage").GetDimensionsHighlightList();
		Runs.box = (box[0].Copy(), box[1].Copy());
		FakeWorld w = new FakeWorld(box[0].Copy(), box[1].Copy(), fill) { Chisel = Host.Blocks[256] };
		Console.WriteLine($"    box {box[1].X - box[0].X + 1} x {box[1].Y - box[0].Y + 1} x {box[1].Z - box[0].Z + 1} blocks");
		return w;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void One(Mod mod, string path, int round, int colours, int fill, Dictionary<string, string> opt)
	{
		int stopAt = int.Parse(opt.GetValueOrDefault("stop", "0"));
		string mode = opt.GetValueOrDefault("mode", "");
		typeof(Mod).GetField("carveMode", Any).SetValue(mod, mode != "");
		typeof(Mod).GetField("additiveOverlay", Any).SetValue(mod, mode == "overlay");
		string n = round + " " + Scenarios.Short(path);
		Stopwatch sw = Stopwatch.StartNew();
		Mem.StartPeak();
		Host.World = null;
		Show(mod, path, colours, n);
		Host.PumpUntil(() => !Get<HologramRenderer>(mod, "hologram").IsBuilding);
		Row(n + ": hologram shown", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		sw.Restart();
		Mem.StartPeak();
		Call(mod, "ConfirmPlacement");
		Host.PumpFor(300);
		Row(n + ": place confirmed", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		Host.World = WorldAround(mod, fill);
		Host.Sent = 14695981039346656037UL;
		Host.Packets = 0;
		sw.Restart();
		Mem.StartPeak();
		Host.OwnClock(true);
		long t0 = Host.Now;
		Call(mod, "OnHudStart");
		ChiselConveyor c = null;
		bool building = false;
		string stage = "start";
		double nextRow = 0;
		TimeSpan limit = TimeSpan.FromMinutes(20);
		long steps = 0;
		while (Get<VoxelsStorage>(mod, "storage") != null)
		{
			Host.Step();
			if (++steps % 64 == 0 || c == null)
			{
				Thread.Sleep(0);
			}
			BlockBuilder b = Get<BlockBuilder>(mod, "builder");
			if (b.IsActive && !building)
			{
				building = true;
				Watch(n + " plan", Get<BuildPlan>(mod, "currentPlan"));
				Row(n + $": building started ({b.Total:N0})", sw.Elapsed.TotalSeconds, Mem.StopPeak());
				sw.Restart();
				Mem.StartPeak();
			}
			ChiselConveyor now = Get<ChiselConveyor>(mod, "conveyor");
			if (now != c)
			{
				c = now;
				if (c != null)
				{
					Watch(n + " conveyor", c);
					List<BlockPos> br = Get<List<BlockPos>>(c, "blocksToBreak");
					int ops = (Get<System.Collections.IList>(c, "operationQueue")?.Count).GetValueOrDefault();
					Row(n + $": {(c.BreakOnly ? "breaking" : "run")} started ({ops:N0} ops, {br.Count:N0} breaks)", sw.Elapsed.TotalSeconds, Mem.StopPeak());
					nextRow = 25;
					stage = "cut";
					sw.Restart();
					Mem.StartPeak();
				}
			}
			if (c != null && stage == "cut")
			{
				int total = (Get<System.Collections.IList>(c, "operationQueue")?.Count).GetValueOrDefault();
				double pct = (total > 0) ? (100.0 * Get<int>(c, "currentIndex") / total) : 0;
				if (stopAt > 0 && pct >= stopAt)
				{
					// A pause for a moment, then going on, then Stop.
					Call(mod, "OnHudPause");
					for (int k = 0; k < 40; k++)
					{
						Host.Step();
					}
					Call(mod, "OnHudStart");
					for (int k = 0; k < 40; k++)
					{
						Host.Step();
					}
					c = null;
					Call(mod, "OnHudStop");
					Row(n + $": stopped at {pct:0}%", sw.Elapsed.TotalSeconds, Mem.StopPeak());
					stage = "stopped";
					Mem.StartPeak();
					break;
				}
				if (Get<bool>(c, "verifying"))
				{
					Row(n + ": all sent", sw.Elapsed.TotalSeconds, Mem.StopPeak());
					stage = "check";
					sw.Restart();
					Mem.StartPeak();
				}
				else if (pct >= nextRow && pct < 99)
				{
					Row(n + $": cut {pct:0}%", sw.Elapsed.TotalSeconds, Mem.StopPeak());
					nextRow += 25;
					sw.Restart();
					Mem.StartPeak();
				}
			}
			if (stage == "check")
			{
				Thread.Sleep(0);
			}
			if (sw.Elapsed > limit)
			{
				Console.WriteLine("    STUCK");
				break;
			}
		}
		c = null;
		Row(n + ": checked, done", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		FakeWorld w = Host.World;
		Console.WriteLine($"    game time {(Host.Now - t0) / 60000.0:0.0} min, {Host.Packets:N0} packets ({Host.Sent:x16}): cuts {w.Cuts:N0}, adds {w.Adds:N0}, materials {w.Materials:N0}, breaks {w.Breaks:N0}, placed {w.Places:N0}, refused {w.Refused:N0}; chisel blocks {w.ChiselBlocks:N0}");
		Host.OwnClock(false);
		Host.PumpFor(200);
		Alive(n);
		if (opt.GetValueOrDefault("copy", "0") == "1")
		{
			Copy(mod, n);
		}
	}

	/// <summary>The finished build is copied from the world: as a model (which is then loaded) and as a WorldEdit schematic.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Copy(Mod mod, string n)
	{
		foreach (bool worldEdit in new[] { false, true })
		{
			ModSettings.Instance.CopyAsWorldEdit = worldEdit;
			ModSettings.Instance.CopyRegularBlocks = true;
			Stopwatch sw = Stopwatch.StartNew();
			Mem.StartPeak();
			Host.OwnClock(true);
			Call(mod, "OnStartCopyModeRequested", "stand-copy");
			Host.PumpFor(0);
			CopyModeManager copy = Get<CopyModeManager>(mod, "copyMode");
			copy.OnLeftClick(box.min.Copy());
			copy.OnRightClick(box.max.Copy());
			Call(mod, "OnCopyHudSave");
			while (copy.IsSaving)
			{
				Host.Step();
				Thread.Sleep(0);
			}
			Host.OwnClock(false);
			Host.PumpFor(1500);
			Row(n + (worldEdit ? ": copied for WorldEdit" : ": copied as a model"), sw.Elapsed.TotalSeconds - 1.5, Mem.StopPeak());
			VoxelsStorage st = Get<VoxelsStorage>(mod, "storage");
			if (st != null)
			{
				Watch(n + " copy", st);
				Console.WriteLine($"    loaded: {st.GetFileName()}, {st.GetBlockCount():N0} blocks");
				st = null;
			}
			sw.Restart();
			Mem.StartPeak();
			Call(mod, "OnHudStop");
			Host.PumpFor(300);
			Row(n + ": copy let go", sw.Elapsed.TotalSeconds, Mem.StopPeak());
		}
		Alive(n + " copy");
	}
}
