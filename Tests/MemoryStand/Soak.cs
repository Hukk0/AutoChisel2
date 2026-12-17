using System;
using System.Runtime.CompilerServices;
using AutomaticChiselling;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace MemoryStand;

/// <summary>Many rounds of everything, to tell a slow leak from memory that is simply kept for reuse.</summary>
internal static class Soak
{
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void Run(string[] models, int rounds)
	{
		HologramRenderer h = Scenarios.NewHologram();
		Mem.Head();
		Mem.Row("empty", 0, Mem.Private);
		for (int r = 1; r <= rounds; r++)
		{
			Mem.StartPeak();
			long t = Environment.TickCount64;
			foreach (string path in models)
			{
				One(h, path);
			}
			h.SetModel(null);
			Mem.Row("round " + r, (Environment.TickCount64 - t) / 1000.0, Mem.StopPeak());
		}
		// The mod's worker threads (and their scratch arrays) end after half a minute without work.
		Host.PumpFor(35000);
		Mem.Row("35 s later", 35, Mem.Private);
		h.Dispose();
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void One(HologramRenderer h, string path)
	{
		VoxelsStorage st = VoxelsStorage.FromPath(path);
		h.SetModel(null);
		for (int i = 0; i < 3; i++)
		{
			st.RotateY_CW();
			st.SetBlockVoxelsOffsetAndAllign(new Vec3i(1000, 100, 1000), new Vec3i(i, 0, 0), ModelAllign.Center);
			h.SetModel(st);
			Host.PumpUntil(() => !h.IsBuilding);
		}
		ElementBounds box = ElementBounds.Fixed(0, 0, 400, 400);
		box.ParentBounds = ElementBounds.Empty;
		box.CalcWorldBounds();
		GpuModelView v = new GpuModelView(Host.Capi);
		v.SetModel(st);
		Host.PumpUntil(() => v.HasModel, () => v.Render(box));
		v.Zoom = 12;
		for (int i = 0; i < 30; i++)
		{
			v.Yaw += 0.1;
			v.Render(box);
			Host.PumpFor(15);
		}
		v.Dispose();
	}
}
