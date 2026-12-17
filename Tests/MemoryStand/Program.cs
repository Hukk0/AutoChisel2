using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace MemoryStand;

/// <summary>
/// hologram   load, place, turn, tilt, shift; the next model replaces it (three rounds)
/// colour     the Colours window's preview: block colours, turning, full detail, slicing, closing (three rounds)
/// projection the builder's projection in chisel form: shown, hidden (three rounds)
/// release    what the mod's own MemoryRelease gives back (no forced collections)
/// keys       arrow keys pressed faster than the hologram is built
/// soak       twelve rounds of hologram and preview, to see a slow leak
/// shot       shot &lt;model&gt; &lt;out folder&gt;: hologram pictures, to compare two builds
/// compare    compare &lt;folder&gt; &lt;folder&gt;: how the pictures of two builds differ
/// mesh       the hologram's faces at every level of detail against the voxels one by one
/// blocks     hashes of the placed block data, to compare two builds
/// time       placement and hologram faces timed apart, sixteen turns of each model
/// </summary>
public static class Program
{
	private const string GameDir = @"D:\Vintage Story\Vintagestory Official";

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr LoadLibraryW(string name);

	public static int Main(string[] args)
	{
		Console.OutputEncoding = System.Text.Encoding.UTF8;
		string lib = Path.Combine(GameDir, "Lib");
		Environment.SetEnvironmentVariable("PATH", lib + ";" + GameDir + ";" + Environment.GetEnvironmentVariable("PATH"));
		// Laptops with two cards: with NVIDIA's library loaded first OpenGL runs on that card, as in the game.
		LoadLibraryW("nvapi64.dll");
		AssemblyLoadContext.Default.Resolving += (ctx, name) =>
		{
			foreach (string dir in new[] { GameDir, lib, Path.Combine(GameDir, "Mods") })
			{
				string p = Path.Combine(dir, name.Name + ".dll");
				if (File.Exists(p))
				{
					return ctx.LoadFromAssemblyPath(p);
				}
			}
			return null;
		};
		AssemblyLoadContext.Default.ResolvingUnmanagedDll += (asm, name) =>
		{
			string p = Path.Combine(lib, name.EndsWith(".dll") ? name : name + ".dll");
			return File.Exists(p) ? NativeLibrary.Load(p) : IntPtr.Zero;
		};
		return Scenarios.Run(args);
	}
}
