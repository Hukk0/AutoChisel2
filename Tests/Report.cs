using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AutoChiselTests;

/// <summary>Runs everything and writes Tests/results/report-&lt;time&gt;.md.</summary>
internal static class Report
{
	internal static int Run(string[] voxFiles)
	{
		StringWriter text = new StringWriter();
		Tee log = new Tee(Console.Out, text);
		bool ok = true;
		log.WriteLine("# AutoChisel model format: integrity, memory and load");
		log.WriteLine();
		log.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm}, {Environment.ProcessorCount} logical processors, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0:0.#} GB RAM, .NET {Environment.Version}");
		log.WriteLine();
		log.WriteLine("## 1. Integrity: made-up models");
		log.WriteLine();
		log.WriteLine("```");
		ok &= Integrity.SelfTest(log);
		log.WriteLine("```");
		log.WriteLine();
		log.WriteLine("## 2. Integrity: real models (before = .vox, after = .acm)");
		log.WriteLine();
		log.WriteLine("```");
		foreach (string f in voxFiles)
		{
			ok &= Integrity.RealFile(f, log);
			GC.Collect();
		}
		log.WriteLine("```");
		log.WriteLine();
		log.WriteLine("## 3. Memory, processor and disk");
		log.WriteLine();
		foreach (string f in voxFiles)
		{
			Bench.Run(f, log);
			log.WriteLine();
		}
		log.WriteLine(ok ? "**All integrity checks passed.**" : "**SOME INTEGRITY CHECKS FAILED.**");
		string dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "results"));
		Directory.CreateDirectory(dir);
		string path = Path.Combine(dir, $"report-{DateTime.Now:yyyyMMdd-HHmm}.md");
		File.WriteAllText(path, text.ToString());
		Console.WriteLine();
		Console.WriteLine("Report: " + path);
		return ok ? 0 : 1;
	}

	/// <summary>Writes to the console and into the report at once.</summary>
	private sealed class Tee : TextWriter
	{
		private readonly TextWriter a, b;

		public Tee(TextWriter a, TextWriter b)
		{
			this.a = a;
			this.b = b;
		}

		public override System.Text.Encoding Encoding => a.Encoding;

		public override void Write(char value)
		{
			a.Write(value);
			b.Write(value);
		}

		public override void Write(string value)
		{
			a.Write(value);
			b.Write(value);
		}

		public override void WriteLine(string value)
		{
			a.WriteLine(value);
			b.WriteLine(value);
		}

		public override void WriteLine()
		{
			a.WriteLine();
			b.WriteLine();
		}
	}
}
