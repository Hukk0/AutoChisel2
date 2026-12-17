using System;
using System.IO;
using System.Text;

namespace AutomaticChiselling;

public static class StlParser
{
	public static ObjMesh Parse(string path, out string error, Action<string> log = null)
	{
		error = null;
		if (!File.Exists(path))
		{
			error = "File not found: " + path;
			return null;
		}
		try
		{
			long size = new FileInfo(path).Length;
			if (size < 15)
			{
				error = "STL file too small to be valid.";
				return null;
			}
			using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
			bool flag = IsBinary(file, size);
			file.Position = 0;
			log?.Invoke($"[stl-import] '{Path.GetFileName(path)}' detected as {(flag ? "binary" : "ASCII")} STL.");
			ObjMesh objMesh = (flag ? ParseBinary(file, size) : ParseAscii(file));
			if (objMesh == null || objMesh.Triangles.Count == 0)
			{
				error = "No triangles found in STL.";
				return null;
			}
			return objMesh;
		}
		catch (Exception ex)
		{
			error = "STL parse error: " + ex.Message;
			return null;
		}
	}

	private static bool IsBinary(Stream file, long size)
	{
		if (size < 84)
		{
			return false;
		}
		byte[] head = new byte[84];
		file.ReadExactly(head);
		if (84 + 50L * BitConverter.ToUInt32(head, 80) == size)
		{
			return true;
		}
		string text = Encoding.ASCII.GetString(head, 0, 5);
		return !text.Equals("solid", StringComparison.OrdinalIgnoreCase);
	}

	private static ObjMesh ParseBinary(Stream file, long size)
	{
		byte[] buffer = new byte[50 * 1024];
		file.ReadExactly(buffer, 0, 84);
		// A count larger than the file can hold is a damaged file: what is there is read.
		int count = (int)Math.Min(Math.Min(BitConverter.ToUInt32(buffer, 80), (size - 84) / 50), Array.MaxLength / 3);
		ObjMesh mesh = new ObjMesh();
		mesh.Positions.EnsureCapacity(count * 3);
		mesh.Triangles.EnsureCapacity(count);
		for (int done = 0; done < count;)
		{
			ModelMemoryWatch.Check();
			int n = Math.Min(1024, count - done);
			file.ReadExactly(buffer, 0, n * 50);
			for (int t = 0; t < n; t++)
			{
				int at = t * 50 + 12;
				for (int i = 0; i < 3; i++, at += 12)
				{
					mesh.Positions.Add(new ObjVec3(BitConverter.ToSingle(buffer, at), BitConverter.ToSingle(buffer, at + 4), BitConverter.ToSingle(buffer, at + 8)));
				}
				AddTriangle(mesh);
			}
			done += n;
		}
		return mesh;
	}

	private static ObjMesh ParseAscii(Stream file)
	{
		ObjMesh mesh = new ObjMesh();
		using StreamReader reader = new StreamReader(file, Encoding.UTF8);
		MeshText lines = new MeshText(reader);
		ObjVec3 a = default, b = default;
		int corner = 0;
		while (lines.Next(out ReadOnlySpan<char> rest))
		{
			if (!MeshText.Word(ref rest).StartsWith("vertex", StringComparison.OrdinalIgnoreCase) || !MeshText.Three(rest, out ObjVec3 v))
			{
				continue;
			}
			switch (corner++)
			{
			case 0:
				a = v;
				break;
			case 1:
				b = v;
				break;
			default:
				mesh.Positions.Add(a);
				mesh.Positions.Add(b);
				mesh.Positions.Add(v);
				AddTriangle(mesh);
				corner = 0;
				break;
			}
		}
		return mesh;
	}

	/// <summary>The three points added last (STL has no shared points).</summary>
	private static void AddTriangle(ObjMesh mesh)
	{
		int n = mesh.Positions.Count;
		mesh.Triangles.Add(new ObjTriangle
		{
			P0 = n - 3,
			P1 = n - 2,
			P2 = n - 1,
			UV0 = -1,
			UV1 = -1,
			UV2 = -1,
			MaterialIdx = -1
		});
	}
}
