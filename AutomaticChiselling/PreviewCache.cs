using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Cairo;
using Newtonsoft.Json;
using Path = System.IO.Path;

namespace AutomaticChiselling;

/// <summary>
/// Disk cache for the model browser: thumbnails and model stats, so reopening the browser or
/// restarting the game does not load every model again. Entries are keyed by file name, write
/// time and size, so an edited or replaced model is measured again.
/// Thumbnails are stored as compressed raw pixels (cairo's own PNG functions cannot open paths
/// with non-ASCII characters on Windows). All members are thread-safe.
/// </summary>
internal static class PreviewCache
{
	public sealed class Stats
	{
		public long TotalVoxels;

		public int BlockCount;

		public int ChiselOps;

		public int SizeX;

		public int SizeY;

		public int SizeZ;

		public bool IsColored;

		public List<byte> UsedPaletteIndices;

		public byte[][] Palette;
	}

	private sealed class StatsFile
	{
		/// <summary>Build of the mod that measured the entries: op counts depend on the planner code.</summary>
		public string Build;

		public Dictionary<string, Stats> Entries = new Dictionary<string, Stats>();
	}

	private const int ThumbMagic = 0x31484341; // "ACH1"

	private static readonly object gate = new object();

	private static StatsFile stats;

	private static string Dir => Path.Combine(ModPaths.Root, "cache");

	private static string ThumbDir => Path.Combine(Dir, "thumbs");

	private static string StatsPath => Path.Combine(Dir, "stats.json");

	/// <summary>
	/// Version of the stats format and of the op counting. Raise it by hand when ChiselConveyor's counting
	/// changes: every model is measured again once. (The assembly id changed with every build and threw the
	/// whole cache away after each rebuild of the mod.)
	/// </summary>
	private const string Build = "stats-3";

	public static string ModelKey(ModelInfo m)
	{
		return m.FileName + "|" + m.MtimeTicks + "|" + m.FileSize;
	}

	/// <summary>FNV-1a over UTF-8: the same in every run (string.GetHashCode is not).</summary>
	public static ulong StableHash(string s)
	{
		ulong h = 14695981039346656037UL;
		foreach (byte b in Encoding.UTF8.GetBytes(s ?? ""))
		{
			h = (h ^ b) * 1099511628211UL;
		}
		return h;
	}

	// ------------------------------------------------------------------ thumbnails

	private static string ThumbPath(string modelKey)
	{
		return Path.Combine(ThumbDir, StableHash(modelKey).ToString("x16") + ".thumb");
	}

	/// <summary>True when a thumbnail is cached under this key (the file is not read). Any thread.</summary>
	public static bool HasThumb(string modelKey)
	{
		try
		{
			return File.Exists(ThumbPath(modelKey));
		}
		catch
		{
			return false;
		}
	}

	/// <summary>The cached thumbnail, or null. Any thread.</summary>
	public static ImageSurface LoadThumb(string modelKey)
	{
		try
		{
			string path = ThumbPath(modelKey);
			if (!File.Exists(path))
			{
				return null;
			}
			using FileStream fs = File.OpenRead(path);
			using DeflateStream ds = new DeflateStream(fs, CompressionMode.Decompress);
			using BinaryReader r = new BinaryReader(ds);
			if (r.ReadInt32() != ThumbMagic)
			{
				return null;
			}
			int w = r.ReadInt32();
			int h = r.ReadInt32();
			if (w <= 0 || h <= 0 || w > 4096 || h > 4096)
			{
				return null;
			}
			byte[] pixels = r.ReadBytes(w * h * 4);
			if (pixels.Length != w * h * 4)
			{
				return null;
			}
			ImageSurface img = new ImageSurface(Format.Argb32, w, h);
			img.Flush();
			for (int y = 0; y < h; y++)
			{
				Marshal.Copy(pixels, y * w * 4, img.DataPtr + y * img.Stride, w * 4);
			}
			img.MarkDirty();
			return img;
		}
		catch
		{
			return null;
		}
	}

	/// <summary>Stores a rendered thumbnail. Call before the surface is uploaded (that disposes it). Any thread.</summary>
	public static void SaveThumb(string modelKey, ImageSurface img)
	{
		if (img == null)
		{
			return;
		}
		try
		{
			img.Flush();
			int w = img.Width;
			int h = img.Height;
			byte[] pixels = new byte[w * h * 4];
			for (int y = 0; y < h; y++)
			{
				Marshal.Copy(img.DataPtr + y * img.Stride, pixels, y * w * 4, w * 4);
			}
			Directory.CreateDirectory(ThumbDir);
			string path = ThumbPath(modelKey);
			string tmp = path + "." + Environment.CurrentManagedThreadId + ".tmp";
			using (FileStream fs = File.Create(tmp))
			using (DeflateStream ds = new DeflateStream(fs, CompressionLevel.Fastest))
			using (BinaryWriter wr = new BinaryWriter(ds))
			{
				wr.Write(ThumbMagic);
				wr.Write(w);
				wr.Write(h);
				wr.Write(pixels);
			}
			File.Move(tmp, path, overwrite: true);
		}
		catch
		{
		}
	}

	// ------------------------------------------------------------------ stats

	private static StatsFile LoadStats()
	{
		if (stats != null)
		{
			return stats;
		}
		try
		{
			if (File.Exists(StatsPath))
			{
				StatsFile f = JsonConvert.DeserializeObject<StatsFile>(File.ReadAllText(StatsPath));
				if (f != null && f.Build == Build && f.Entries != null)
				{
					return stats = f;
				}
			}
		}
		catch
		{
		}
		return stats = new StatsFile
		{
			Build = Build
		};
	}

	public static bool TryGetStats(string statsKey, out Stats s)
	{
		lock (gate)
		{
			return LoadStats().Entries.TryGetValue(statsKey, out s) && s != null;
		}
	}

	public static void PutStats(string statsKey, Stats s)
	{
		lock (gate)
		{
			LoadStats().Entries[statsKey] = s;
			SaveStats();
		}
	}

	private static void SaveStats()
	{
		try
		{
			Directory.CreateDirectory(Dir);
			string tmp = StatsPath + ".tmp";
			File.WriteAllText(tmp, JsonConvert.SerializeObject(stats));
			File.Move(tmp, StatsPath, overwrite: true);
		}
		catch
		{
		}
	}

	/// <summary>
	/// A model file was moved or renamed (same content, same write time): its stats and its thumbnail go with it,
	/// so it is not measured and drawn again. <paramref name="oldThumbKey"/> starts with <paramref name="oldModelKey"/>.
	/// </summary>
	public static void MoveModel(string oldModelKey, string newModelKey, string oldThumbKey)
	{
		lock (gate)
		{
			StatsFile f = LoadStats();
			List<KeyValuePair<string, Stats>> moved = new List<KeyValuePair<string, Stats>>();
			foreach (KeyValuePair<string, Stats> kv in f.Entries)
			{
				if (kv.Key.StartsWith(oldModelKey + "|", StringComparison.Ordinal))
				{
					moved.Add(kv);
				}
			}
			foreach (KeyValuePair<string, Stats> kv in moved)
			{
				f.Entries.Remove(kv.Key);
				f.Entries[newModelKey + kv.Key.Substring(oldModelKey.Length)] = kv.Value;
			}
			if (moved.Count > 0)
			{
				SaveStats();
			}
		}
		try
		{
			if (oldThumbKey != null && oldThumbKey.StartsWith(oldModelKey, StringComparison.Ordinal))
			{
				string from = ThumbPath(oldThumbKey);
				if (File.Exists(from))
				{
					File.Move(from, ThumbPath(newModelKey + oldThumbKey.Substring(oldModelKey.Length)), overwrite: true);
				}
			}
		}
		catch
		{
		}
	}

	/// <summary>
	/// Drops entries of models that no longer exist in this form (edited, renamed, deleted) and thumbnails of
	/// materials the model no longer has. <paramref name="thumbKey"/> gives a model's current thumbnail key.
	/// </summary>
	public static void Prune(IEnumerable<ModelInfo> current, Func<ModelInfo, string> thumbKey)
	{
		HashSet<string> keys = new HashSet<string>();
		HashSet<string> thumbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (ModelInfo m in current)
		{
			string k = ModelKey(m);
			keys.Add(k);
			thumbs.Add(Path.GetFileName(ThumbPath(thumbKey(m))));
		}
		lock (gate)
		{
			StatsFile f = LoadStats();
			List<string> drop = new List<string>();
			foreach (string k in f.Entries.Keys)
			{
				// Stats keys are the model key plus "|<mapping signature>".
				int cut = k.LastIndexOf('|');
				if (cut < 0 || !keys.Contains(k.Substring(0, cut)))
				{
					drop.Add(k);
				}
			}
			if (drop.Count > 0)
			{
				foreach (string k in drop)
				{
					f.Entries.Remove(k);
				}
				SaveStats();
			}
		}
		try
		{
			if (Directory.Exists(ThumbDir))
			{
				foreach (string file in Directory.GetFiles(ThumbDir))
				{
					if (!thumbs.Contains(Path.GetFileName(file)))
					{
						File.Delete(file);
					}
				}
			}
		}
		catch
		{
		}
	}
}
