using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AutomaticChiselling;

namespace MemoryStand;

/// <summary>Mesh files of every format into voxels, and models into .acm, .vox and WorldEdit schematics and back.</summary>
internal static class Imports
{
	private static void Head()
	{
		Console.WriteLine($"{"MB",-46}{"sec",8}{"live",8}{"process",9}{"peak",8}{"made",9}");
	}

	private static Stopwatch sw;

	private static long made;

	private static long baseLive;

	private static void Begin()
	{
		Mem.Live();
		Mem.StartPeak();
		made = GC.GetTotalAllocatedBytes(true);
		sw = Stopwatch.StartNew();
	}

	/// <summary>"made" = everything allocated by the step, "peak" = the process above what it had before the stand started.</summary>
	private static void End(string step)
	{
		double s = sw.Elapsed.TotalSeconds;
		long m = GC.GetTotalAllocatedBytes(true) - made;
		long peak = Mem.StopPeak();
		Console.WriteLine($"{step,-46}{s,8:0.00}{Mem.MB(Mem.Live() - baseLive),8}{Mem.MB(Mem.Private),9}{Mem.MB(peak),8}{Mem.MB(m),9}");
	}

	// ------------------------------------------------------------------ meshes

	/// <summary>One mesh in every format (and split into smaller triangles "times" times), written to the folder.</summary>
	public static void MakeMeshes(string obj, string dir, int times)
	{
		Directory.CreateDirectory(dir);
		ObjMesh m = ObjParser.Parse(obj, out string error);
		List<float[]> v = m.Positions.Select(p => new[] { p.X, p.Y, p.Z }).ToList();
		List<float[]> uv = m.UVs.Select(p => new[] { p.X, p.Y }).ToList();
		List<int[]> t = new List<int[]>();
		foreach (ObjTriangle q in m.Triangles)
		{
			t.Add(new[] { q.P0, q.P1, q.P2, q.UV0, q.UV1, q.UV2, q.MaterialIdx });
		}
		for (int k = 0; k < times; k++)
		{
			Dictionary<(int, int), int> mid = new Dictionary<(int, int), int>(), midUv = new Dictionary<(int, int), int>();
			static int Mid(Dictionary<(int, int), int> d, List<float[]> l, int a, int b)
			{
				if (a < 0 || b < 0)
				{
					return -1;
				}
				(int, int) key = (Math.Min(a, b), Math.Max(a, b));
				if (!d.TryGetValue(key, out int i))
				{
					d[key] = i = l.Count;
					l.Add(l[a].Zip(l[b], (x, y) => (x + y) / 2f).ToArray());
				}
				return i;
			}
			List<int[]> n = new List<int[]>(t.Count * 4);
			foreach (int[] q in t)
			{
				int ab = Mid(mid, v, q[0], q[1]), bc = Mid(mid, v, q[1], q[2]), ca = Mid(mid, v, q[2], q[0]);
				int uab = Mid(midUv, uv, q[3], q[4]), ubc = Mid(midUv, uv, q[4], q[5]), uca = Mid(midUv, uv, q[5], q[3]);
				n.Add(new[] { q[0], ab, ca, q[3], uab, uca, q[6] });
				n.Add(new[] { ab, q[1], bc, uab, q[4], ubc, q[6] });
				n.Add(new[] { ca, bc, q[2], uca, ubc, q[5], q[6] });
				n.Add(new[] { ab, bc, ca, uab, ubc, uca, q[6] });
			}
			t = n;
		}
		string b = Path.Combine(dir, "mesh");
		CultureInfo inv = CultureInfo.InvariantCulture;
		string F(float f) => f.ToString("0.######", inv);
		using (StreamWriter w = new StreamWriter(b + ".obj"))
		{
			w.WriteLine("mtllib " + "mesh.mtl");
			foreach (float[] p in v)
			{
				w.WriteLine("v " + F(p[0]) + " " + F(p[1]) + " " + F(p[2]));
			}
			foreach (float[] p in uv)
			{
				w.WriteLine("vt " + F(p[0]) + " " + F(p[1]));
			}
			int mat = -2;
			foreach (int[] q in t)
			{
				if (q[6] != mat && q[6] >= 0)
				{
					mat = q[6];
					w.WriteLine("usemtl " + m.Materials[mat].Name);
				}
				w.WriteLine("f " + string.Join(" ", Enumerable.Range(0, 3).Select(i => (q[i] + 1) + "/" + ((q[i + 3] >= 0) ? (q[i + 3] + 1).ToString() : "") + "/1")));
			}
		}
		using (StreamWriter w = new StreamWriter(b + ".mtl"))
		{
			foreach (ObjMaterial a in m.Materials)
			{
				w.WriteLine("newmtl " + a.Name);
				w.WriteLine("Kd " + F(a.KdR) + " " + F(a.KdG) + " " + F(a.KdB));
				if (a.MapKdPath != null)
				{
					File.Copy(a.MapKdPath, Path.Combine(dir, Path.GetFileName(a.MapKdPath)), true);
					w.WriteLine("map_Kd " + Path.GetFileName(a.MapKdPath));
				}
			}
		}
		using (BinaryWriter w = new BinaryWriter(File.Create(b + "-binary.stl")))
		{
			w.Write(new byte[80]);
			w.Write(t.Count);
			foreach (int[] q in t)
			{
				w.Write(0f);
				w.Write(0f);
				w.Write(0f);
				for (int i = 0; i < 3; i++)
				{
					foreach (float f in v[q[i]])
					{
						w.Write(f);
					}
				}
				w.Write((short)0);
			}
		}
		using (StreamWriter w = new StreamWriter(b + "-text.stl"))
		{
			w.WriteLine("solid mesh");
			foreach (int[] q in t)
			{
				w.WriteLine("facet normal 0 0 0\n outer loop");
				for (int i = 0; i < 3; i++)
				{
					w.WriteLine("  vertex " + string.Join(" ", v[q[i]].Select(F)));
				}
				w.WriteLine(" endloop\nendfacet");
			}
			w.WriteLine("endsolid mesh");
		}
		int Colour(int i, int c) => Math.Clamp((int)(127 + 120 * Math.Sin(v[i][c] * 9 + c)), 0, 255);
		foreach (bool text in new[] { false, true })
		{
			using FileStream fs = File.Create(b + (text ? "-text.ply" : "-binary.ply"));
			string head = "ply\nformat " + (text ? "ascii" : "binary_little_endian") + " 1.0\nelement vertex " + v.Count + "\nproperty float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nelement face " + t.Count + "\nproperty list uchar int vertex_indices\nend_header\n";
			fs.Write(Encoding.ASCII.GetBytes(head));
			using BinaryWriter w = new BinaryWriter(fs);
			for (int i = 0; i < v.Count; i++)
			{
				if (text)
				{
					w.Write(Encoding.ASCII.GetBytes(string.Join(" ", v[i].Select(F)) + " " + Colour(i, 0) + " " + Colour(i, 1) + " " + Colour(i, 2) + "\n"));
				}
				else
				{
					w.Write(v[i][0]);
					w.Write(v[i][1]);
					w.Write(v[i][2]);
					for (int c = 0; c < 3; c++)
					{
						w.Write((byte)Colour(i, c));
					}
				}
			}
			foreach (int[] q in t)
			{
				if (text)
				{
					w.Write(Encoding.ASCII.GetBytes("3 " + q[0] + " " + q[1] + " " + q[2] + "\n"));
				}
				else
				{
					w.Write((byte)3);
					w.Write(q[0]);
					w.Write(q[1]);
					w.Write(q[2]);
				}
			}
		}
		// glTF has one index for a corner's place and texture point: a vertex per pair.
		Dictionary<(int, int), int> pair = new Dictionary<(int, int), int>();
		List<(int, int)> corners = new List<(int, int)>();
		List<(int mat, int first, int count)> prims = new List<(int, int, int)>();
		List<int> index = new List<int>();
		foreach (IGrouping<int, int[]> g in t.GroupBy(q => q[6]))
		{
			int first = index.Count;
			foreach (int[] q in g)
			{
				for (int i = 0; i < 3; i++)
				{
					if (!pair.TryGetValue((q[i], q[i + 3]), out int id))
					{
						pair[(q[i], q[i + 3])] = id = corners.Count;
						corners.Add((q[i], q[i + 3]));
					}
					index.Add(id);
				}
			}
			prims.Add((g.Key, first, index.Count - first));
		}
		MemoryStream bin = new MemoryStream();
		BinaryWriter bw = new BinaryWriter(bin);
		foreach ((int p, _) in corners)
		{
			bw.Write(v[p][0]);
			bw.Write(v[p][1]);
			bw.Write(v[p][2]);
		}
		long uvAt = bin.Length;
		foreach ((_, int p) in corners)
		{
			bw.Write((p >= 0) ? uv[p][0] : 0f);
			bw.Write((p >= 0) ? (1f - uv[p][1]) : 0f);
		}
		long ixAt = bin.Length;
		foreach (int i in index)
		{
			bw.Write(i);
		}
		List<(long at, int len, string name)> img = new List<(long, int, string)>();
		foreach (ObjMaterial a in m.Materials.Where(a => a.MapKdPath != null))
		{
			byte[] px = File.ReadAllBytes(a.MapKdPath);
			img.Add((bin.Length, px.Length, a.Name));
			bw.Write(px);
			while (bin.Length % 4 != 0)
			{
				bw.Write((byte)0);
			}
		}
		string views = "{\"buffer\":0,\"byteOffset\":0,\"byteLength\":" + uvAt + "},{\"buffer\":0,\"byteOffset\":" + uvAt + ",\"byteLength\":" + (ixAt - uvAt) + "},{\"buffer\":0,\"byteOffset\":" + ixAt + ",\"byteLength\":" + 4L * index.Count + "}"
			+ string.Concat(img.Select(i => ",{\"buffer\":0,\"byteOffset\":" + i.at + ",\"byteLength\":" + i.len + "}"));
		string acc = "{\"bufferView\":0,\"componentType\":5126,\"count\":" + corners.Count + ",\"type\":\"VEC3\"},{\"bufferView\":1,\"componentType\":5126,\"count\":" + corners.Count + ",\"type\":\"VEC2\"}"
			+ string.Concat(prims.Select(p => ",{\"bufferView\":2,\"byteOffset\":" + 4L * p.first + ",\"componentType\":5125,\"count\":" + p.count + ",\"type\":\"SCALAR\"}"));
		string json = "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":["
			+ string.Join(",", prims.Select((p, i) => "{\"attributes\":{\"POSITION\":0,\"TEXCOORD_0\":1},\"indices\":" + (2 + i) + ((p.mat >= 0) ? (",\"material\":" + p.mat) : "") + "}"))
			+ "]}],\"accessors\":[" + acc + "],\"bufferViews\":[" + views + "],\"images\":[" + string.Join(",", img.Select((i, k) => "{\"bufferView\":" + (3 + k) + ",\"mimeType\":\"image/png\"}"))
			+ "],\"textures\":[" + string.Join(",", img.Select((i, k) => "{\"source\":" + k + "}")) + "],\"materials\":["
			+ string.Join(",", m.Materials.Select(a => "{\"name\":\"" + a.Name + "\",\"pbrMetallicRoughness\":{\"baseColorFactor\":[" + F(a.KdR) + "," + F(a.KdG) + "," + F(a.KdB) + ",1]"
				+ ((a.MapKdPath != null) ? (",\"baseColorTexture\":{\"index\":" + img.FindIndex(i => i.name == a.Name) + "}") : "") + "}}"))
			+ "],\"buffers\":[{\"byteLength\":" + bin.Length + "}]}";
		byte[] js = Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) / 4 * 4));
		using (BinaryWriter w = new BinaryWriter(File.Create(b + ".glb")))
		{
			w.Write(0x46546C67);
			w.Write(2);
			w.Write((int)(12 + 8 + js.Length + 8 + bin.Length));
			w.Write(js.Length);
			w.Write(0x4E4F534A);
			w.Write(js);
			w.Write((int)bin.Length);
			w.Write(0x004E4942);
			bin.Position = 0;
			bin.CopyTo(w.BaseStream);
		}
		Console.WriteLine($"{t.Count:N0} triangles, {v.Count:N0} points; parts of the GLB: {prims.Count}");
	}

	private static string Print(GeneratedShape s)
	{
		VoxelsStorage st = VoxelArrayConverter.FromShape(s, "x");
		return st.Source.Count.ToString("N0") + " voxels " + (st.Source.VoxelHash(0, 0, 0) ^ Colours(s.Palette)).ToString("x16");
	}

	private static ulong Colours(byte[][] p)
	{
		return BitConverter.ToUInt64(SHA256.HashData(p.SelectMany(c => c ?? new byte[1]).ToArray()));
	}

	private static string Print(ObjMesh m)
	{
		using IncrementalHash h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		byte[] buf = new byte[28];
		foreach (ObjVec3 p in m.Positions.Concat(m.VertexColors))
		{
			BitConverter.TryWriteBytes(buf, p.X);
			BitConverter.TryWriteBytes(buf.AsSpan(4), p.Y);
			BitConverter.TryWriteBytes(buf.AsSpan(8), p.Z);
			h.AppendData(buf, 0, 12);
		}
		foreach (ObjVec2 p in m.UVs)
		{
			BitConverter.TryWriteBytes(buf, p.X);
			BitConverter.TryWriteBytes(buf.AsSpan(4), p.Y);
			h.AppendData(buf, 0, 8);
		}
		foreach (ObjTriangle t in m.Triangles)
		{
			int k = 0;
			foreach (int i in new[] { t.P0, t.P1, t.P2, t.UV0, t.UV1, t.UV2, t.MaterialIdx })
			{
				BitConverter.TryWriteBytes(buf.AsSpan(4 * k++), i);
			}
			h.AppendData(buf, 0, 28);
		}
		return BitConverter.ToUInt64(h.GetHashAndReset()).ToString("x16");
	}

	/// <param name="a">"res=256,1024" "rounds=1" and mesh files.</param>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void Run(string[] a)
	{
		Dictionary<string, string> opt = a.Where(s => s.Contains('=')).ToDictionary(s => s.Split('=')[0], s => s.Split('=')[1]);
		int[] res = opt.GetValueOrDefault("res", "256,900").Split(',').Select(int.Parse).ToArray();
		ModSettings.Instance.MaxImportVoxels = 1L << 42;
		baseLive = Mem.Live();
		Head();
		for (int round = 1; round <= int.Parse(opt.GetValueOrDefault("rounds", "1")); round++)
		{
			foreach (string f in a.Where(s => !s.Contains('=')))
			{
				Mesh(f, res, round);
			}
			Runs.Alive("round " + round);
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Mesh(string f, int[] res, int round)
	{
		string n = round + " " + Path.GetFileName(f);
		Begin();
		ObjMesh m = MeshImporter.Parse(f, out string error);
		End(n + ": read");
		if (m == null)
		{
			Console.WriteLine("    " + error);
			return;
		}
		Console.WriteLine($"    {m.Triangles.Count:N0} triangles, {m.Positions.Count:N0} points, {m.Materials.Count} materials, {Print(m)}");
		Runs.Watch(n, m);
		foreach (int r in res)
		{
			Begin();
			GeneratedShape s = Voxelizer.Voxelize(m, new VoxelizeSettings { Resolution = r }, out Func<string> status);
			End(n + ": voxels " + r);
			Begin();
			VoxelsStorage st = VoxelArrayConverter.FromShape(s, "x");
			End(n + ": model");
			Runs.Watch(n + " shape", s);
			Runs.Watch(n + " model", st);
			Console.WriteLine("    " + st.Source.Count.ToString("N0") + " voxels " + (st.Source.VoxelHash(0, 0, 0) ^ Colours(s.Palette)).ToString("x16"));
			st = null;
			Begin();
			string file = Path.Combine(Path.GetTempPath(), "autochisel-stand", "import.acm");
			CompactModelFile.Write(file, s);
			End(n + ": saved .acm");
			Console.WriteLine("    file " + Sha(file));
		}
	}

	private static string Sha(string file)
	{
		using FileStream fs = File.OpenRead(file);
		return fs.Length.ToString("N0") + " bytes " + Convert.ToHexString(SHA256.HashData(fs)).Substring(0, 16).ToLowerInvariant();
	}

	// ------------------------------------------------------------------ models

	/// <summary>.acm -> .vox -> .acm, schematic out and back in.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void Convert_(string[] a)
	{
		baseLive = Mem.Live();
		Head();
		Dictionary<string, string> opt = a.Where(s => s.Contains('=')).ToDictionary(s => s.Split('=')[0], s => s.Split('=')[1]);
		for (int round = 1; round <= int.Parse(opt.GetValueOrDefault("rounds", "1")); round++)
		{
			foreach (string f in a.Where(s => !s.Contains('=')))
			{
				if (f.EndsWith(".json"))
				{
					Schematic(Scenarios.Short(f, round), f);
				}
				else
				{
					Model(f, round);
				}
			}
			Runs.Alive("round " + round);
		}
		Host.PumpFor(35000);
		Begin();
		End("35 s later");
		Runs.Alive("end");
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Model(string f, int round)
	{
		string n = Scenarios.Short(f, round);
		string dir = Path.Combine(Path.GetTempPath(), "autochisel-stand", "convert");
		if (Directory.Exists(dir))
		{
			Directory.Delete(dir, true);
		}
		Directory.CreateDirectory(dir);
		string vox = Path.Combine(dir, "a.vox"), acm = Path.Combine(dir, "b.acm");
		Begin();
		ModelConvert.ToVox(f, vox);
		End(n + ": to .vox");
		Console.WriteLine("    file " + Sha(vox));
		Begin();
		ModelConvert.VoxToCompact(vox, acm);
		End(n + ": .vox to .acm");
		Console.WriteLine("    file " + Sha(acm));
		Begin();
		VoxelsStorage st = VoxelsStorage.FromPath(vox);
		End(n + ": .vox opened");
		Runs.Watch(n + " vox", st);
		st = null;
		Begin();
		st = VoxelsStorage.FromPath(f);
		st.EnsureModel();
		End(n + ": .acm opened, blocks");
		Runs.Watch(n, st);
		Begin();
		SchematicConverter.ExportResult r = SchematicConverter.ExportForTest(st, dir, true);
		End(n + ": WorldEdit written");
		Console.WriteLine("    " + (r.Error ?? "") + string.Join("", Directory.GetFiles(dir, "*.json").Select(j => "file " + Sha(j))));
		st = null;
		string json = Directory.GetFiles(dir, "*.json").FirstOrDefault();
		if (json != null)
		{
			Schematic(n, json);
		}
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void Schematic(string n, string json)
	{
		Begin();
		SchematicConverter.ImportResult got = null;
		SchematicConverter.ImportAsync(Host.Capi, json, "stand-import", true, r => got = r);
		Host.PumpUntil(() => got != null);
		End(n + ": WorldEdit read");
		Console.WriteLine($"    {got.Error}{got.Blocks:N0} blocks, {got.Materials} materials, {got.Storage?.Source.Count:N0} voxels {got.Storage?.Source.VoxelHash(0, 0, 0):x16}");
		Runs.Watch(n + " import", got.Storage);
	}
}
