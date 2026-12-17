using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AutomaticChiselling;

namespace AutoChiselTests;

/// <summary>
/// Headless tests of the model files. Commands:
///   selftest                    made-up models through both formats, damaged files
///   integrity &lt;file.vox&gt;        a real .vox against its compact copy and the .vox written back from it
///   bench &lt;file.vox&gt;            memory, processor and disk use of every step, old format against new
///   report &lt;file.vox&gt; [...]     all of the above, written to Tests/results as a Markdown report
///   measure &lt;step&gt; ...          one step in this process (what bench starts for every row)
/// Options: --work &lt;dir&gt; (temporary files, default %TEMP%\autochisel-tests), --no-old-save (skip the
/// old .vox save, which needs several GB of memory on models of hundreds of millions of voxels).
/// </summary>
internal static class Program
{
	internal static string WorkDir = Path.Combine(Path.GetTempPath(), "autochisel-tests");

	internal static bool SkipOldSave;

	private static int Main(string[] args)
	{
		CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
		CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		Console.OutputEncoding = Encoding.UTF8;
		List<string> a = new List<string>(args);
		for (int i = 0; i < a.Count; i++)
		{
			if (a[i] == "--work" && i + 1 < a.Count)
			{
				WorkDir = a[i + 1];
				a.RemoveRange(i--, 2);
			}
			else if (a[i] == "--no-old-save")
			{
				SkipOldSave = true;
				a.RemoveAt(i--);
			}
		}
		Directory.CreateDirectory(WorkDir);
		if (a.Count == 0)
		{
			Console.WriteLine("usage: selftest | integrity <file.vox> | bench <file.vox> | report <file.vox>... | measure <step> ...");
			return 2;
		}
		try
		{
			switch (a[0])
			{
			case "selftest":
				return (ShareTest.Run(Console.Out) & Integrity.SelfTest(Console.Out)) ? 0 : 1;
			case "share":
				return ShareTest.Run(Console.Out, a.Skip(1).ToArray()) ? 0 : 1;
			case "integrity":
				return Integrity.RealFile(a[1], Console.Out) ? 0 : 1;
			case "bench":
				Bench.Run(a[1], Console.Out);
				return 0;
			case "measure":
				return Bench.Measure(a.Skip(1).ToArray());
			case "report":
				return Report.Run(a.Skip(1).ToArray());
			}
		}
		catch (Exception ex)
		{
			Console.WriteLine("FAILED: " + ex);
			return 1;
		}
		Console.WriteLine("unknown command " + a[0]);
		return 2;
	}

	internal static string Mb(long bytes)
	{
		return (bytes / 1048576.0).ToString(bytes >= 10 * 1048576 ? "0" : "0.00", CultureInfo.InvariantCulture) + " MB";
	}
}
