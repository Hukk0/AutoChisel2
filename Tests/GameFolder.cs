using System;
using System.IO;

/// <summary>The game install the stands take libraries and assets from: the VINTAGE_STORY environment variable.</summary>
public static class GameFolder
{
	public static readonly string Path = Environment.GetEnvironmentVariable("VINTAGE_STORY") is string dir && Directory.Exists(dir)
		? dir
		: throw new InvalidOperationException("Set the VINTAGE_STORY environment variable to the game's folder.");

	public static string In(params string[] parts) => System.IO.Path.Combine(Path, System.IO.Path.Combine(parts));
}
