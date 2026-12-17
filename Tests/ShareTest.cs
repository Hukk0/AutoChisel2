using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AutomaticChiselling;
using Vintagestory.API.MathTools;

namespace AutoChiselTests;

/// <summary>Sharing a build between players: the parts cover every position once and are as equal as promised.</summary>
internal static class ShareTest
{
	internal static bool Run(TextWriter log, string[] models = null)
	{
		bool ok = true;
		Random rnd = new Random(20261212);
		log.WriteLine("Shared build, splitting a model into parts:");
		List<BlockPos> pyramid = new List<BlockPos>();
		for (int y = 0; y < 20; y++)
		{
			for (int x = y - 30; x <= 30 - y; x++)
			{
				for (int z = y - 30; z <= 30 - y; z++)
				{
					pyramid.Add(new BlockPos(x, 60 + y, z, 0));
				}
			}
		}
		ok &= Case("pyramid, wide at the bottom", pyramid, rnd, log);
		ok &= Case("one flat layer", pyramid.Where(p => p.Y == 60).ToList(), rnd, log);
		ok &= Case("three blocks", pyramid.Take(3).ToList(), rnd, log);
		ok &= Case("one column", Enumerable.Range(-5, 37).Select(y => new BlockPos(-3, y, 8, 0)).ToList(), rnd, log);
		ok &= Case("random, with empty layers", Enumerable.Range(0, 3000).Select(_ => new BlockPos(rnd.Next(-40, 40), rnd.Next(12) * 7 - 20, rnd.Next(-40, 40), 0)).Distinct().ToList(), rnd, log);
		ok &= OrderCase(log);
		foreach (string path in models ?? Array.Empty<string>())
		{
			VoxelsStorage storage = VoxelsStorage.FromPath(path);
			storage.EnsureModel();
			ok &= Case(Path.GetFileName(path), storage.GetVoxelBlocksReadOnly().Keys.ToList(), rnd, log);
			Stopwatch sw = Stopwatch.StartNew();
			ModelPart[] parts = BuildShare.PartsOf(storage, 4, true);
			log.WriteLine($"    4 parts by blocks in {sw.ElapsedMilliseconds} ms: " + string.Join("; ", parts.Select(p => $"Y {p.MinY}…{p.MaxY} {p.Blocks}")));
		}
		return ok;
	}

	/// <summary>Build order: layers in the chosen direction; what needs support last and bottom up.</summary>
	private static bool OrderCase(TextWriter log)
	{
		bool ok = true;
		foreach (bool topDown in new[] { false, true })
		{
			BuildPlan plan = new BuildPlan { TopDown = topDown };
			for (int i = 0; i < 600; i++)
			{
				int n = i * 7919 % 600;
				plan.Entries.Add(new BuildEntry { Pos = new BlockPos(n % 5, 100 + n / 50, n / 5 % 10, 0), Falling = n % 11 == 0, NonChisel = n % 7 == 0 });
			}
			plan.SortEntries();
			List<BuildEntry> first = plan.Entries.TakeWhile(e => !plan.NeedsSupport(e)).ToList();
			List<BuildEntry> last = plan.Entries.Skip(first.Count).ToList();
			bool good = last.All(plan.NeedsSupport) && last.Zip(last.Skip(1)).All(p => p.First.Pos.Y <= p.Second.Pos.Y)
				&& first.Zip(first.Skip(1)).All(p => topDown ? p.First.Pos.Y >= p.Second.Pos.Y : p.First.Pos.Y <= p.Second.Pos.Y)
				&& last.Count == plan.Entries.Count(e => e.Falling || (topDown && e.NonChisel));
			log.WriteLine($"  {(good ? "ok    " : "FAILED")} build order {(topDown ? "top down" : "bottom up")}");
			ok &= good;
		}
		return ok;
	}

	private static bool Case(string name, List<BlockPos> blocks, Random rnd, TextWriter log)
	{
		string error = null;
		int minY = blocks.Min(p => p.Y);
		int maxY = blocks.Max(p => p.Y);
		// The box around the model too: extra blocks to break belong to exactly one player as well.
		List<BlockPos> around = Enumerable.Range(0, 4000).Select(_ => new BlockPos(rnd.Next(-45, 45), rnd.Next(minY - 3, maxY + 4), rnd.Next(-45, 45), 0)).ToList();
		List<BlockPos> shuffled = blocks.OrderBy(_ => rnd.Next()).ToList();
		foreach (bool byBlocks in new[] { false, true })
		{
			for (int parts = 2; parts <= 16 && error == null; parts++)
			{
				ModelPart[] cut = BuildShare.Split(blocks, parts, byBlocks);
				ModelPart[] other = BuildShare.Split(shuffled, parts, byBlocks);
				string at = $"{parts} parts {(byBlocks ? "by blocks" : "by height")}";
				if (!cut.Select(p => p.Region).SequenceEqual(other.Select(p => p.Region)))
				{
					error = at + ": another player, whose model lists its blocks in another order, gets another cut";
				}
				if (blocks.Concat(around).Any(p => cut.Count(c => c.Region.Contains(p)) != 1))
				{
					error = at + ": a position is in no part or in two";
				}
				for (int k = 0; k < parts; k++)
				{
					List<BlockPos> mine = blocks.Where(p => cut[k].Region.Contains(p)).ToList();
					if (mine.Count != cut[k].Blocks || (mine.Count > 0 && (mine.Min(p => p.Y) != cut[k].MinY || mine.Max(p => p.Y) != cut[k].MaxY)))
					{
						error = $"{at}: part {k + 1} says {cut[k].Blocks} blocks Y {cut[k].MinY}…{cut[k].MaxY}, has {mine.Count}";
					}
					if (byBlocks && Math.Abs(mine.Count - blocks.Count / (double)parts) >= 1.0)
					{
						error = $"{at}: part {k + 1} has {mine.Count} of {blocks.Count} blocks";
					}
				}
			}
		}
		log.WriteLine($"  {(error == null ? "ok    " : "FAILED")} {name} ({blocks.Count} blocks){(error == null ? "" : ": " + error)}");
		return error == null;
	}
}
