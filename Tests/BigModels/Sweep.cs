using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using AutomaticChiselling;

namespace BigModels;

/// <summary>
/// sweep [variants]: every generator with its defaults and with random settings (the same ones each time): one
/// line of fingerprints each, to compare two builds of the mod. Times go to the error output.
/// </summary>
internal static class Sweep
{
	public static int Run(int variants)
	{
		string file = Path.Combine(Path.GetTempPath(), "sweep-" + Environment.ProcessId + ".acm");
		foreach (IShapeGenerator gen in typeof(Program).Assembly.GetTypes().Where(x => typeof(IShapeGenerator).IsAssignableFrom(x) && !x.IsAbstract)
			.Select(x => (IShapeGenerator)Activator.CreateInstance(x)).OrderBy(g => g.Name, StringComparer.Ordinal))
		{
			double time = 0;
			Random r = new Random(11);
			for (int v = 0; v <= variants; v++)
			{
				Dictionary<string, object> p = gen.Parameters.ToDictionary(x => x.Id, x => x.Default);
				if (v > 0)
				{
					foreach (ShapeParameter q in gen.Parameters)
					{
						if (q.Type == ParameterType.Checkbox) p[q.Id] = r.Next(2) == 0;
						else if (q.Type == ParameterType.Dropdown && q.DropdownValues?.Length > 0) p[q.Id] = q.DropdownValues[r.Next(q.DropdownValues.Length)];
						else if (q.Type == ParameterType.Slider && q.Default is int d)
							p[q.Id] = r.Next(4) switch { 0 => d, 1 => r.Next(q.Min, Math.Min(q.Max, q.Min + 6) + 1), _ => r.Next(q.Min, Math.Min(q.Max, Math.Max(q.Min, d * 6)) + 1) };
					}
				}
				string line = gen.Name + " #" + v + " ";
				try
				{
					Stopwatch sw = Stopwatch.StartNew();
					GeneratedShape shape = gen.Generate(p);
					long n = shape.CountSolid();
					VoxelsStorage st = VoxelArrayConverter.FromShape(shape, "t");
					ModelPreview.SurfaceModel s = ModelPreview.GetSurface(st);
					CompactModelFile.Write(file, shape, shape.BlockAligned);
					time += sw.Elapsed.TotalSeconds;
					line += n + " blocks " + Program.Blocks(st.GetVoxelBlocksReadOnly()) + " surface " + Program.Surface(s) + " ops " + ChiselConveyor.CountChiselOperations(st)
						+ " levels " + string.Join(" ", Enumerable.Range(1, 4).Select(l => (s.CellSize == 1) ? Program.Level(ModelPreview.GetLod(s, l)) : "-")) + " colours " + string.Join(",", st.UsedPaletteIndices) + " file " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))[..16]
						+ " loaded " + Program.Blocks(VoxelsStorage.FromPath(file).GetVoxelBlocksReadOnly());
				}
				catch (Exception e)
				{
					line += e.GetType().Name + " " + e.Message;
				}
				Console.WriteLine(line + " | " + string.Join(" ", p.Select(k => k.Key + "=" + k.Value)));
			}
			Console.Error.WriteLine($"{gen.Name,-24}{time,8:0.00} s");
		}
		File.Delete(file);
		return 0;
	}
}
