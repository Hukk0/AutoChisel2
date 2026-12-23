using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace AutomaticChiselling;

/// <summary>
/// How much memory is left for a big model: the free RAM and, behind it, the page file (swap). The page file counts
/// with the size the system may let it grow to, not only with the one it has now. It is far slower than RAM, so
/// the player is told when a model may use it (<see cref="Swapping"/>). With Windows managing the file,
/// monitored jobs use live commit headroom instead of a cap based on installed RAM.
/// </summary>
internal static class MemoryBudget
{
	private const double GB = 1073741824.0;

	/// <summary>Disk space a growing page file must leave free.</summary>
	private const double DiskReserve = 10 * GB;

	internal sealed class Job
	{
		public volatile bool MayPage;
		public volatile bool LowRam;
		public volatile bool Paused;
		public int Status => Paused ? 3 : LowRam ? 2 : MayPage ? 1 : 0;

		/// <summary>What the model was reckoned to take (null while nobody knows).</summary>
		public volatile Estimate Need;

		/// <summary>What the process has taken since the start of the job, looked at now and then.</summary>
		public volatile Estimate Used;

		/// <summary>The limit of voxels that would have let this model through (0 = it was not stopped by the limit).</summary>
		public long VoxelsWanted;

		internal double PrivateAtStart;

		/// <summary>Changes when the text of <see cref="Note"/> is worth drawing again.</summary>
		public int NoteKey => HashCode.Combine(Status, Need, (int)((Used?.Bytes ?? 0) / (0.5 * GB)));

		/// <summary>What to tell the player about the memory while the model is made (empty: nothing).</summary>
		public string Note()
		{
			Estimate need = Need, used = Used;
			string note = need != null ? " " + need.Describe()
				: used?.Bytes >= 0.5 * GB ? " " + string.Format(Lang.L("{0:0.0} GB of memory taken so far, {1:0.0} GB of RAM is free.", "Уже занято {0:0.0} ГБ памяти, свободно {1:0.0} ГБ ОЗУ."), used.Bytes / GB, used.Free / GB)
				: "";
			return note + Status switch
			{
				3 => Lang.L(" Paused while waiting for memory.", " Пауза. Ждём освобождения памяти."),
				2 => Lang.L(" Low free RAM. Processing may slow down.", " Мало свободной ОЗУ. Расчёт может замедлиться."),
				1 when need == null => used?.PageFile == true
					? Lang.L(" RAM is almost full, a part of the model goes to the page file.", " ОЗУ почти заполнена, часть модели уйдёт в файл подкачки.")
					: Lang.L(" RAM is almost full.", " ОЗУ почти заполнена."),
				_ => ""
			};
		}
	}

	/// <summary>
	/// An amount of memory, next to what there was at that moment: RAM a model may take, and the same with the page file
	/// (never spoken of on a computer without one).
	/// </summary>
	internal sealed record Estimate(double Bytes, double Free, double All, bool PageFile)
	{
		public string Describe()
		{
			return string.Format(Bytes <= Free
				? Lang.L("Needs about {0:0.0} GB of memory, {1:0.0} GB of RAM is available.", "Нужно около {0:0.0} ГБ памяти, доступно {1:0.0} ГБ ОЗУ.")
				: !PageFile
				? Lang.L("Needs about {0:0.0} GB of memory, but only {1:0.0} GB of RAM is available. The model may not fit.", "Нужно около {0:0.0} ГБ памяти, а доступно только {1:0.0} ГБ ОЗУ. Модель может не поместиться.")
				: Bytes <= All
				? Lang.L("Needs about {0:0.0} GB of memory, but only {1:0.0} GB of RAM is available. The rest goes to the page file, which is much slower.", "Нужно около {0:0.0} ГБ памяти, а доступно только {1:0.0} ГБ ОЗУ. Остальное уйдёт в файл подкачки, это заметно медленнее.")
				: Lang.L("Needs about {0:0.0} GB of memory, more than the {2:0.0} GB available together with the page file.", "Нужно около {0:0.0} ГБ памяти. Это больше, чем доступно вместе с файлом подкачки: {2:0.0} ГБ."),
				Bytes / GB, Free / GB, All / GB);
		}
	}

	/// <summary>Smaller models are not worth a word about memory.</summary>
	internal const double WorthTelling = 500e6;

	/// <summary>The model being made is reckoned to take this much more memory; the player sees it while waiting.</summary>
	internal static void NoteNeed(double bytes, State? state = null)
	{
		// (an estimate made again and again while the model grows: only a clearly larger one replaces the first)
		if (bytes < WorthTelling || current.Value is not { } job || bytes <= (job.Need?.Bytes ?? 0) * 1.1)
		{
			return;
		}
		State s = state ?? Now();
		job.Need = s.EstimateFor(bytes);
	}

	/// <summary>The model was refused by the "Max voxels" limit and needs this one.</summary>
	internal static void NoteVoxels(long wanted)
	{
		if (current.Value is { } job)
		{
			Volatile.Write(ref job.VoxelsWanted, wanted);
		}
	}

	private static readonly System.Threading.AsyncLocal<Job> current = new();

	/// <summary>The model being made now does not fit into the RAM: a part of it goes to the page file.</summary>
	public static bool Swapping => current.Value?.MayPage == true;

	/// <summary>A new model is begun.</summary>
	public static void Begin(Job job)
	{
		job.PrivateAtStart = PrivateBytes();
		current.Value = job;
		ModelMemoryWatch.Bind(job);
	}

	public static void NoteSwapping()
	{
		(current.Value ??= new Job()).MayPage = true;
	}

	/// <summary>State of the memory at one moment, in bytes.</summary>
	internal struct State
	{
		/// <summary>The whole RAM.</summary>
		public double Ram;

		public double RamFree;

		/// <summary>What programs may still ask for altogether: free RAM and page file, with its growth.</summary>
		public double Promise;
		// Windows may need time to grow a page file. Track what is available right now too.
		public double? CurrentCommitFree;
		public double CommitLimit;
		public bool SystemManaged;

		/// <summary>There is a page file (swap), or the system may make one.</summary>
		public bool PageFile;

		/// <summary>What this process has taken, in the RAM or out of it.</summary>
		public double Private;

		/// <summary>How much of this process is out of the RAM already.</summary>
		public double PagedOut;

		/// <summary>Free for a model without the page file.</summary>
		public readonly double Fast => Math.Min(0.85 * RamFree, All);

		/// <summary>Free for a model with the page file.</summary>
		public readonly double All => Math.Max(0, SystemManaged ? Promise - GB :
			Math.Min(0.9 * Promise - GB, 0.85 * RamFree + Math.Max(0, MaxPaged(Ram) - PagedOut)));

		public readonly Estimate EstimateFor(double bytes) => new Estimate(bytes, Fast, All, PageFile);
	}

	/// <summary>As much again as there is RAM.</summary>
	private static double MaxPaged(double ram) => ram;

	public static State Now()
	{
		GCMemoryInfo gc = GC.GetGCMemoryInfo();
		double all = gc.TotalAvailableMemoryBytes;
		try
		{
			State s = default;
			bool known = OperatingSystem.IsWindows() ? Windows(ref s) : (OperatingSystem.IsLinux() && Linux(File.ReadLines("/proc/meminfo"), ref s));
			// (less than the RAM: the runtime was given a limit of its own, and the page file does not raise that)
			if (known)
			{
				if (all <= s.Ram * 0.95)
				{
					s.SystemManaged = false;
					s.PageFile = false;
					s.Promise = Math.Min(s.Promise, Math.Max(0, all - GC.GetTotalMemory(false)));
				}
				s.Private = PrivateBytes();
				s.PagedOut = Math.Max(0, s.Private - Environment.WorkingSet);
				return s;
			}
		}
		catch
		{
			// Only the RAM then.
		}
		if (gc.MemoryLoadBytes == 0)
		{
			GC.Collect(); // (known only after a collection)
			gc = GC.GetGCMemoryInfo();
		}
		double free = Math.Max(0, all - Math.Max(gc.MemoryLoadBytes, GC.GetTotalMemory(false)));
		return new State { Ram = all, RamFree = free, Promise = free, PagedOut = all };
	}

	private static double PrivateBytes()
	{
		using System.Diagnostics.Process p = System.Diagnostics.Process.GetCurrentProcess();
		return p.PrivateMemorySize64;
	}

	/// <summary>/proc/meminfo: lines like "MemAvailable:   12345 kB".</summary>
	internal static bool Linux(IEnumerable<string> lines, ref State s)
	{
		Dictionary<string, double> v = new Dictionary<string, double>();
		foreach (string line in lines)
		{
			string[] p = line.Split(new[] { ':', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
			if (p.Length >= 2 && double.TryParse(p[1], out double kb))
			{
				v[p[0]] = kb * 1024;
			}
		}
		if (!v.TryGetValue("MemTotal", out s.Ram) || !v.TryGetValue("MemAvailable", out s.RamFree))
		{
			return false;
		}
		v.TryGetValue("SwapFree", out double swap);
		s.Promise = s.RamFree + swap;
		s.PageFile = swap > 0;
		return true;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct MemoryStatus
	{
		public uint Length, Load;

		public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
	}

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

	private static bool Windows(ref State s)
	{
		MemoryStatus m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
		if (!GlobalMemoryStatusEx(ref m))
		{
			return false;
		}
		s.Ram = m.TotalPhys;
		s.RamFree = m.AvailPhys;
		// "PageFile" here is RAM and page files together.
		s.CurrentCommitFree = m.AvailPageFile;
		s.CommitLimit = m.TotalPageFile;
		double now = Math.Max(0, (double)m.TotalPageFile - m.TotalPhys);
		double growth = PageFileGrowth(m.TotalPhys, now, out s.SystemManaged);
		s.Promise = m.AvailPageFile + growth;
		s.PageFile = now + growth > 0;
		return true;
	}

	/// <summary>How much larger than now the page files may become.</summary>
	internal static bool IsManaged(string[] settings)
	{
		foreach (string line in settings ?? Array.Empty<string>())
		{
			int end = line.IndexOf(".sys", StringComparison.OrdinalIgnoreCase);
			if (end < 0) continue;
			string sizes = line.Substring(end + 4).Trim();
			if (sizes.Length == 0 || sizes.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(x => x == "0")) return true;
		}
		return false;
	}

	private static double PageFileGrowth(double ram, double now, out bool managed)
	{
		managed = false;
		if (!OperatingSystem.IsWindows())
		{
			return 0;
		}
		try
		{
			using RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
			string[] settings = key?.GetValue("PagingFiles") as string[];
			managed = IsManaged(settings);
			return Growth(settings, key?.GetValue("ExistingPageFiles") as string[], ram, now, delegate (char drive)
			{
				DriveInfo d = new DriveInfo(drive.ToString());
				return (d.TotalSize, d.AvailableFreeSpace);
			});
		}
		catch
		{
			return 0;
		}
	}

	/// <summary>
	/// <paramref name="settings"/>: "C:\pagefile.sys 1024 8192" = from 1 to 8 GB; "C:\pagefile.sys 0 0" and
	/// "?:\pagefile.sys" = the system decides (the second: about the drive too), up to three times the RAM, but not
	/// over an eighth of the drive.
	/// </summary>
	internal static double Growth(string[] settings, string[] existing, double ram, double now, Func<char, (double Size, double Free)> drive)
	{
		double max = 0;
		Dictionary<char, double> free = new Dictionary<char, double>();
		foreach (string line in settings ?? Array.Empty<string>())
		{
			int end = line.IndexOf(".sys", StringComparison.OrdinalIgnoreCase);
			if (end < 0)
			{
				continue;
			}
			char letter = char.ToUpperInvariant(line.TrimStart()[0]);
			if (letter == '?')
			{
				// "\??\C:\pagefile.sys"
				string file = existing?.FirstOrDefault((string f) => f.Contains(":\\"));
				if (file == null) continue;
				letter = char.ToUpperInvariant(file[file.IndexOf(":\\", StringComparison.Ordinal) - 1]);
			}
			(double size, double left) = drive(letter);
			string[] sizes = line.Substring(end + 4).Split(' ', StringSplitOptions.RemoveEmptyEntries);
			double limit = (sizes.Length > 1 && double.TryParse(sizes[1], out double mb)) ? mb * 1048576 : 0;
			max += (limit > 0) ? limit : Math.Min(Math.Max(3 * ram, 4 * GB), size / 8);
			free[letter] = Math.Max(0, left - DiskReserve);
		}
		return Math.Max(0, Math.Min(max - now, free.Values.Sum()));
	}
}
