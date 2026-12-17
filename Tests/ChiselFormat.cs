using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using AutomaticChiselling;
using Newtonsoft.Json;

namespace AutoChiselTests;

/// <summary>
/// The .chisel file with the model's materials inside: the materials themselves, the voxels and file time
/// they must not touch, older .acm files, damaged tails; and the move of an older version's .acm files and
/// json materials into .chisel models.
/// </summary>
internal static class ChiselFormat
{
	private static bool ok;

	private static TextWriter log;

	private static void Check(bool cond, string what)
	{
		log.WriteLine($"  {(cond ? "ok   " : "FAIL ")} {what}");
		ok &= cond;
	}

	internal static bool Run(TextWriter output)
	{
		ok = true;
		log = output;
		string dir = Path.Combine(Program.WorkDir, "case");
		// Written by the last shape case with this build: a .chisel inside, whatever its name.
		string src = Path.Combine(dir, "new.acm");
		try
		{
			FileCases(dir, src);
			Store(dir, src);
		}
		catch (Exception ex)
		{
			Check(false, "threw: " + ex);
		}
		return ok;
	}

	private static ulong VoxelHash(string path)
	{
		return CompactModelFile.Read(path, out _).VoxelHash(0, 0, 0);
	}

	private static bool Same(ModelExtras a, ModelExtras b)
	{
		return a != null && b != null && CompactModelFile.EncodeExtras(a).AsSpan().SequenceEqual(CompactModelFile.EncodeExtras(b));
	}

	private static ModelExtras Sample()
	{
		ModelExtras x = new ModelExtras
		{
			Current = new MaterialMapping { CaptureFacing = 1 },
			Original = new MaterialMapping(),
			Rules = new MaterialRuleSet()
		};
		x.Current.Assignments[1] = "game:rock-granite";
		x.Current.Assignments[200] = "game:planks-oak-ud";
		x.Current.Assignments[7] = "somemod:кирпич-красный";
		x.Original.Assignments[1] = "game:rock-andesite";
		x.Rules.GetOrAdd("game:rock-granite").Disabled = true;
		x.Rules.GetOrAdd("game:planks-oak-ud").ReplaceWith = "game:planks-birch-ud";
		x.Rules.GetOrAdd("game:unused");
		return x;
	}

	/// <summary>An older version's .acm of the same model: signature "ACM1", no tail.</summary>
	private static void WriteLegacy(string chisel, string acm)
	{
		CompactModelFile.ReadExtras(chisel, out long dataLength);
		byte[] b = System.IO.File.ReadAllBytes(chisel).AsSpan(0, (int)dataLength).ToArray();
		Encoding.ASCII.GetBytes("ACM1").CopyTo(b, 0);
		System.IO.File.WriteAllBytes(acm, b);
	}

	private static void FileCases(string dir, string src)
	{
		log.WriteLine("Materials inside a .chisel file:");
		string m = Path.Combine(dir, "extras.chisel");
		System.IO.File.Copy(src, m, true);
		long size = new FileInfo(m).Length;
		ulong hash = VoxelHash(m);
		ModelExtras none = CompactModelFile.ReadExtras(m, out long dataLength);
		Check(none != null && none.IsEmpty && dataLength == size - 16, "a new file has an empty 16-byte tail after the voxels");

		ModelExtras x = Sample();
		DateTime t0 = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
		System.IO.File.SetLastWriteTimeUtc(m, t0);
		CompactModelFile.WriteExtras(m, x);
		ModelExtras back = CompactModelFile.ReadExtras(m, out long dataLength2);
		Check(Same(back, x), "materials, original materials and rules read back as written");
		Check(back != null && back.Current.CaptureFacing == 1 && back.Current.Assignments[7] == "somemod:кирпич-красный"
			&& back.Original.Assignments[1] == "game:rock-andesite" && back.Rules.IsDisabled("game:rock-granite")
			&& back.Rules.Resolve("game:planks-oak-ud") == "game:planks-birch-ud" && back.Rules.Get("game:unused") == null,
			"facing, non-latin codes, a switched-off and a replaced material; a rule that does nothing is not stored");
		Check(dataLength2 == dataLength, "the voxels end where they did (the model's size does not change with its materials)");
		Check(System.IO.File.GetLastWriteTimeUtc(m) == t0, "the file keeps its time");
		Check(VoxelHash(m) == hash, "the voxels are unchanged");

		x.Current.Assignments.Remove(200);
		x.Rules = null;
		CompactModelFile.WriteExtras(m, x);
		Check(Same(CompactModelFile.ReadExtras(m), x) && new FileInfo(m).Length == dataLength + CompactModelFile.EncodeExtras(x).Length + 16,
			"fewer materials: the file gets shorter, nothing old is left at its end");
		CompactModelFile.WriteExtras(m, new ModelExtras());
		Check(new FileInfo(m).Length == size && CompactModelFile.ReadExtras(m)?.IsEmpty == true, "no materials: the file is its first size again");

		// Damage in the tail costs the materials, never the model.
		CompactModelFile.WriteExtras(m, Sample());
		byte[] good = System.IO.File.ReadAllBytes(m);
		string bad = Path.Combine(dir, "bad-tail.chisel");
		(string what, Func<byte[], byte[]> change)[] cases =
		{
			("a byte of a material changed", b => { byte[] c = (byte[])b.Clone(); c[dataLength + 20] ^= 0x41; return c; }),
			("the last 5 bytes cut off", b => b.AsSpan(0, b.Length - 5).ToArray()),
			("the tail's signature changed", b => { byte[] c = (byte[])b.Clone(); c[^1] ^= 0x01; return c; }),
			("the tail points into the voxels", b => { byte[] c = (byte[])b.Clone(); BitConverter.GetBytes(100L).CopyTo(c, c.Length - 16); return c; })
		};
		foreach ((string what, Func<byte[], byte[]> change) in cases)
		{
			System.IO.File.WriteAllBytes(bad, change(good));
			bool noMaterials = CompactModelFile.ReadExtras(bad) == null;
			bool loads = false;
			try
			{
				loads = VoxelHash(bad) == hash;
			}
			catch
			{
			}
			Check(noMaterials && loads, what + ": read as no materials, the voxels still load");
		}

		// A section a newer version may add is skipped.
		byte[] known = CompactModelFile.EncodeExtras(Sample());
		byte[] body = new byte[8 + 3 + known.Length];
		Encoding.ASCII.GetBytes("ZZZZ").CopyTo(body, 0);
		BitConverter.GetBytes(3).CopyTo(body, 4);
		known.CopyTo(body, 11);
		byte[] withUnknown = new byte[dataLength + body.Length + 16];
		good.AsSpan(0, (int)dataLength).CopyTo(withUnknown);
		body.CopyTo(withUnknown, dataLength);
		BitConverter.GetBytes(dataLength).CopyTo(withUnknown, dataLength + body.Length);
		BitConverter.GetBytes(CompactModelFile.TailChecksum(body, dataLength)).CopyTo(withUnknown, dataLength + body.Length + 8);
		Encoding.ASCII.GetBytes("CHSX").CopyTo(withUnknown, dataLength + body.Length + 12);
		System.IO.File.WriteAllBytes(bad, withUnknown);
		Check(Same(CompactModelFile.ReadExtras(bad), Sample()), "a section this version does not know is skipped");
		System.IO.File.Delete(bad);

		// An older version's .acm: loads, has no materials, takes them.
		string acm = Path.Combine(dir, "legacy.acm");
		WriteLegacy(m, acm);
		Check(CompactModelFile.IsCompact(acm) && CompactModelFile.ReadExtras(acm) == null && VoxelHash(acm) == hash, "an .acm loads and has no materials");
		CompactModelFile.WriteExtras(acm, Sample());
		Check(Same(CompactModelFile.ReadExtras(acm), Sample()) && VoxelHash(acm) == hash, "an .acm takes materials without its voxels changing");
		System.IO.File.Delete(acm);
		System.IO.File.Delete(m);
	}

	/// <summary>Everything an older version left (.acm, .vox, json materials) in a models folder of its own.</summary>
	private static void Store(string dir, string src)
	{
		log.WriteLine("An older version's models and json materials moved into .chisel files:");
		FieldInfo rootField = typeof(ModPaths).GetField("_root", BindingFlags.NonPublic | BindingFlags.Static);
		object oldRoot = rootField.GetValue(null);
		string root = Path.Combine(Program.WorkDir, "store");
		if (Directory.Exists(root))
		{
			Directory.Delete(root, true);
		}
		Directory.CreateDirectory(Path.Combine(root, "models", "sub"));
		rootField.SetValue(null, root);
		try
		{
			string models = Path.Combine(root, "models");
			string chisel = Path.Combine(dir, "store-src.chisel");
			System.IO.File.Copy(src, chisel, true);
			ulong hash = VoxelHash(chisel);
			string a = Path.Combine(models, "a.acm");
			string b = Path.Combine(models, "sub", "b.acm");
			WriteLegacy(chisel, a);
			WriteLegacy(chisel, b);
			System.IO.File.Copy(Path.Combine(dir, "old.vox"), Path.Combine(models, "c.vox"));
			DateTime t0 = new DateTime(2021, 5, 6, 7, 8, 9, DateTimeKind.Utc);
			System.IO.File.SetLastWriteTimeUtc(a, t0);

			MaterialMapping Map(string code)
			{
				MaterialMapping mm = new MaterialMapping();
				mm.Assignments[1] = code;
				return mm;
			}
			string sub = Path.Combine("sub", "b");
			var current = new Dictionary<string, MaterialMapping> { ["a"] = Map("game:a"), [sub] = Map("game:b"), ["c"] = Map("game:c"), ["gone"] = Map("game:gone") };
			var original = new Dictionary<string, MaterialMapping> { ["A"] = Map("game:a-orig") };
			MaterialRuleSet rules = new MaterialRuleSet();
			rules.GetOrAdd("game:b").Disabled = true;
			var ruleSets = new Dictionary<string, MaterialRuleSet> { [sub] = rules };
			System.IO.File.WriteAllText(ModPaths.MappingsFile, JsonConvert.SerializeObject(current));
			System.IO.File.WriteAllText(Path.Combine(root, "original_materials.json"), JsonConvert.SerializeObject(original));
			System.IO.File.WriteAllText(ModPaths.MaterialRulesFile, JsonConvert.SerializeObject(ruleSets));

			List<string> problems = new List<string>();
			ModelMaterials.Migrate(problems.Add);
			string ac = Path.Combine(models, "a.chisel");
			string bc = Path.Combine(models, "sub", "b.chisel");
			Check(problems.Count == 0, "no problems reported" + (problems.Count > 0 ? ": " + string.Join("; ", problems) : ""));
			Check(System.IO.File.Exists(ac) && System.IO.File.Exists(bc) && !System.IO.File.Exists(a) && !System.IO.File.Exists(b), ".acm files (a subfolder too) became .chisel");
			ModelExtras ax = CompactModelFile.ReadExtras(ac);
			ModelExtras bx = CompactModelFile.ReadExtras(bc);
			Check(ax?.Current?.Assignments[1] == "game:a" && ax.Original?.Assignments[1] == "game:a-orig", "a model's materials and original materials are in its file (names compared without case)");
			Check(bx?.Current?.Assignments[1] == "game:b" && bx.Rules?.IsDisabled("game:b") == true, "a model in a subfolder got its materials and rules");
			Check(VoxelHash(ac) == hash && System.IO.File.GetLastWriteTimeUtc(ac) == t0, "voxels and file time unchanged");
			Dictionary<string, MaterialMapping> left = JsonConvert.DeserializeObject<Dictionary<string, MaterialMapping>>(System.IO.File.ReadAllText(ModPaths.MappingsFile));
			Check(left.Count == 1 && left.ContainsKey("c"), "material_mappings.json keeps only the .vox model (the one of a model that is gone is dropped)");
			Check(!System.IO.File.Exists(Path.Combine(root, "original_materials.json")) && !System.IO.File.Exists(ModPaths.MaterialRulesFile), "emptied json files are removed");
			Check(System.IO.File.Exists(ModPaths.MappingsFile + ".bak") && System.IO.File.Exists(ModPaths.MaterialRulesFile + ".bak"), ".bak copies of the json files are kept");
			Check(ModelMaterials.GetCurrent("c")?.Assignments[1] == "game:c" && ModelMaterials.VoxWithMaterials().Contains("c"), "the .vox keeps its materials and is listed for conversion");

			// A change goes into the file.
			ModelMaterials.SetCurrent("a", Map("game:a-new"));
			Check(ModelMaterials.FlushAll() == 0 && CompactModelFile.ReadExtras(ac)?.Current?.Assignments[1] == "game:a-new", "a changed mapping is written into the file");
			MaterialRulesStore.For("a").GetOrAdd("game:a-new").ReplaceWith = "game:a-other";
			MaterialRulesStore.Save();
			Check(CompactModelFile.ReadExtras(ac)?.Rules?.Resolve("game:a-new") == "game:a-other", "a rule changed through MaterialRulesStore is written into the file");

			// Renamed into a folder: the materials go with the file.
			string moved = Path.Combine(models, "sub", "a2.chisel");
			System.IO.File.Move(ac, moved);
			string a2 = Path.Combine("sub", "a2");
			ModelMaterials.Rename("a", a2);
			OriginalMaterials.Rename("a", a2);
			Check(ModelMaterials.GetCurrent(a2)?.Assignments[1] == "game:a-new" && ModelMaterials.GetCurrent("a") == null && ModelMaterials.FlushAll() == 0
				&& CompactModelFile.ReadExtras(moved)?.Original?.Assignments[1] == "game:a-orig", "a renamed model keeps its materials, the old name has none");

			// The .vox converted: its materials go into the new file and the json file goes away.
			string cv = Path.Combine(models, "c.vox");
			ModelConvert.VoxToCompact(cv, Path.Combine(models, "c.chisel"));
			System.IO.File.Delete(cv);
			ModelMaterials.Refresh();
			Check(ModelMaterials.FlushAll() == 0 && CompactModelFile.ReadExtras(Path.Combine(models, "c.chisel"))?.Current?.Assignments[1] == "game:c"
				&& !System.IO.File.Exists(ModPaths.MappingsFile) && ModelMaterials.VoxWithMaterials().Count == 0, "a converted .vox gets its materials in the file; no json file is left");

			// Deleted: a new model of the same name starts without materials.
			System.IO.File.Delete(bc);
			ModelMaterials.Forget(sub);
			System.IO.File.Copy(chisel, bc);
			ModelMaterials.Refresh();
			Check(ModelMaterials.GetCurrent(sub) == null && MaterialRulesStore.Peek(sub) == null, "a deleted model's materials are not given to a new one of the same name");

			// Model size seen by the browser does not change with the materials.
			long before = ModelFiles.DataLength(moved, new FileInfo(moved).Length);
			ModelMaterials.SetCurrent(a2, Map("game:" + new string('x', 500)));
			ModelMaterials.FlushAll();
			Check(ModelFiles.DataLength(moved, new FileInfo(moved).Length) == before, "the model's size for the caches stays the same when its materials grow");
			System.IO.File.Delete(chisel);
		}
		finally
		{
			rootField.SetValue(null, oldRoot);
		}
	}
}
