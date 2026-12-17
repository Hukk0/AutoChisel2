using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AutomaticChiselling;

public static class PlyParser
{
	private enum PlyType
	{
		Int8,
		UInt8,
		Int16,
		UInt16,
		Int32,
		UInt32,
		Float32,
		Float64
	}

	private class PlyProp
	{
		public string Name;

		public bool IsList;

		public PlyType CountType;

		public PlyType ValueType;
	}

	private class PlyElement
	{
		public string Name;

		public int Count;

		public List<PlyProp> Props = new List<PlyProp>();
	}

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
			byte[] bytes = File.ReadAllBytes(path);
			int pos = 0;
			if (ReadHeaderLine().Trim() != "ply")
			{
				error = "Not a PLY file (missing 'ply' magic).";
				return null;
			}
			string text = "ascii";
			List<PlyElement> list = new List<PlyElement>();
			PlyElement plyElement = null;
			bool flag = false;
			while (pos < bytes.Length)
			{
				string text2 = ReadHeaderLine().Trim();
				if (text2.Length == 0)
				{
					continue;
				}
				string[] array = text2.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
				switch (array[0])
				{
				case "format":
					if (array.Length >= 2)
					{
						text = array[1];
					}
					break;
				case "element":
					if (array.Length >= 3)
					{
						plyElement = new PlyElement
						{
							Name = array[1],
							Count = ParseIntSafe(array[2])
						};
						list.Add(plyElement);
					}
					break;
				case "property":
					if (plyElement != null)
					{
						if (array[1] == "list" && array.Length >= 5)
						{
							plyElement.Props.Add(new PlyProp
							{
								Name = array[4],
								IsList = true,
								CountType = MapType(array[2]),
								ValueType = MapType(array[3])
							});
						}
						else if (array.Length >= 3)
						{
							plyElement.Props.Add(new PlyProp
							{
								Name = array[2],
								IsList = false,
								ValueType = MapType(array[1])
							});
						}
					}
					break;
				case "end_header":
					flag = true;
					break;
				}
				if (!flag)
				{
					continue;
				}
				break;
			}
			if (!flag)
			{
				error = "PLY header not terminated (no end_header).";
				return null;
			}
			bool ascii = text.StartsWith("ascii", StringComparison.OrdinalIgnoreCase);
			bool big = text.StartsWith("binary_big", StringComparison.OrdinalIgnoreCase);
			int bp = pos;
			ObjMesh objMesh = new ObjMesh();
			foreach (PlyElement item in list)
			{
				if (item.Count < 0)
				{
					continue;
				}
				// Room for as many as the file can hold (two bytes for the smallest one).
				int expected = Math.Min(item.Count, bytes.Length / 2);
				if (item.Name == "vertex")
				{
					objMesh.Positions.EnsureCapacity(expected);
					int num = PropIndex(item, "x");
					int num2 = PropIndex(item, "y");
					int num3 = PropIndex(item, "z");
					int num4 = PropIndex(item, "red");
					int num5 = PropIndex(item, "green");
					int num6 = PropIndex(item, "blue");
					bool flag2 = num4 >= 0 && num5 >= 0 && num6 >= 0;
					if (flag2)
					{
						objMesh.VertexColors.EnsureCapacity(expected);
					}
					double[] array2 = new double[item.Props.Count];
					for (int i = 0; i < item.Count; i++)
					{
						if ((i & 4095) == 0) ModelMemoryWatch.Check();
						for (int j = 0; j < item.Props.Count; j++)
						{
							PlyProp plyProp = item.Props[j];
							if (plyProp.IsList)
							{
								int num7 = (int)Read(plyProp.CountType);
								for (int k = 0; k < num7; k++)
								{
									Read(plyProp.ValueType);
								}
								array2[j] = 0.0;
							}
							else
							{
								array2[j] = Read(plyProp.ValueType);
							}
						}
						objMesh.Positions.Add(new ObjVec3((num >= 0) ? ((float)array2[num]) : 0f, (num2 >= 0) ? ((float)array2[num2]) : 0f, (num3 >= 0) ? ((float)array2[num3]) : 0f));
						if (flag2)
						{
							objMesh.VertexColors.Add(new ObjVec3(NormColor(array2[num4], item.Props[num4].ValueType), NormColor(array2[num5], item.Props[num5].ValueType), NormColor(array2[num6], item.Props[num6].ValueType)));
						}
					}
					continue;
				}
				if (item.Name == "face")
				{
					objMesh.Triangles.EnsureCapacity(expected);
					int[] corners = new int[4];
					for (int l = 0; l < item.Count; l++)
					{
						if ((l & 4095) == 0) ModelMemoryWatch.Check();
						int cornerCount = -1;
						foreach (PlyProp prop in item.Props)
						{
							if (prop.IsList)
							{
								int num8 = (int)Read(prop.CountType);
								// The first list of the element holds the corners.
								bool first = cornerCount < 0;
								if (first)
								{
									cornerCount = num8;
								}
								for (int m = 0; m < num8; m++)
								{
									int corner = (int)Read(prop.ValueType);
									if (first)
									{
										if (m == corners.Length)
										{
											Array.Resize(ref corners, m * 2);
										}
										corners[m] = corner;
									}
								}
							}
							else
							{
								Read(prop.ValueType);
							}
						}
						if (cornerCount >= 3)
						{
							for (int n = 1; n + 1 < cornerCount; n++)
							{
								objMesh.Triangles.Add(new ObjTriangle
								{
									P0 = corners[0],
									P1 = corners[n],
									P2 = corners[n + 1],
									UV0 = -1,
									UV1 = -1,
									UV2 = -1,
									MaterialIdx = -1
								});
							}
						}
					}
					continue;
				}
				for (int num9 = 0; num9 < item.Count; num9++)
				{
					if ((num9 & 4095) == 0) ModelMemoryWatch.Check();
					foreach (PlyProp prop2 in item.Props)
					{
						if (prop2.IsList)
						{
							int num10 = (int)Read(prop2.CountType);
							for (int num11 = 0; num11 < num10; num11++)
							{
								Read(prop2.ValueType);
							}
						}
						else
						{
							Read(prop2.ValueType);
						}
					}
				}
			}
			if (objMesh.Triangles.Count == 0)
			{
				error = "PLY has no faces (point clouds aren't supported — need a surface mesh).";
				return null;
			}
			log?.Invoke($"[ply-import] '{Path.GetFileName(path)}': {text}, {objMesh.Positions.Count:N0} verts, {objMesh.Triangles.Count:N0} tris, vertex colours: {(objMesh.HasVertexColors ? "yes" : "no")}.");
			return objMesh;
			double Read(PlyType ty)
			{
				if (ascii)
				{
					while (bp < bytes.Length && IsSpace(bytes[bp]))
					{
						bp++;
					}
					int at = bp;
					while (bp < bytes.Length && !IsSpace(bytes[bp]))
					{
						bp++;
					}
					if (bp == at)
					{
						throw new EndOfStreamException("the file ends too early");
					}
					return double.Parse(bytes.AsSpan(at, bp - at), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
				}
				return ReadBinary(bytes, ref bp, ty, big);
			}
			string ReadHeaderLine()
			{
				int num12 = pos;
				for (; pos < bytes.Length && bytes[pos] != 10; pos++)
				{
				}
				int num13 = pos - num12;
				if (pos < bytes.Length)
				{
					pos++;
				}
				if (num13 > 0 && bytes[num12 + num13 - 1] == 13)
				{
					num13--;
				}
				return Encoding.ASCII.GetString(bytes, num12, num13);
			}
		}
		catch (Exception ex)
		{
			error = "PLY parse error: " + ex.Message;
			return null;
		}
	}

	private static bool IsSpace(byte b)
	{
		return b == 32 || (b >= 9 && b <= 13);
	}

	private static float NormColor(double v, PlyType ty)
	{
		if (ty == PlyType.Float32 || ty == PlyType.Float64)
		{
			return (float)Math.Clamp(v, 0.0, 1.0);
		}
		return (float)Math.Clamp(v / 255.0, 0.0, 1.0);
	}

	private static int PropIndex(PlyElement el, string name)
	{
		for (int i = 0; i < el.Props.Count; i++)
		{
			if (el.Props[i].Name == name)
			{
				return i;
			}
		}
		return -1;
	}

	private static int ParseIntSafe(string s)
	{
		int result;
		return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ? result : 0;
	}

	private static PlyType MapType(string s)
	{
		switch (s)
		{
		case "char":
		case "int8":
			return PlyType.Int8;
		case "uchar":
		case "uint8":
			return PlyType.UInt8;
		case "short":
		case "int16":
			return PlyType.Int16;
		case "ushort":
		case "uint16":
			return PlyType.UInt16;
		case "int":
		case "int32":
			return PlyType.Int32;
		case "uint":
		case "uint32":
			return PlyType.UInt32;
		case "float":
		case "float32":
			return PlyType.Float32;
		case "double":
		case "float64":
			return PlyType.Float64;
		default:
			return PlyType.Float32;
		}
	}

	private static double ReadBinary(byte[] b, ref int p, PlyType ty, bool big)
	{
		switch (ty)
		{
		case PlyType.Int8:
		{
			sbyte b3 = (sbyte)b[p];
			p++;
			return b3;
		}
		case PlyType.UInt8:
		{
			byte b2 = b[p];
			p++;
			return (int)b2;
		}
		case PlyType.Int16:
		{
			byte[] value6 = Slice(b, p, 2, big);
			p += 2;
			return BitConverter.ToInt16(value6, 0);
		}
		case PlyType.UInt16:
		{
			byte[] value5 = Slice(b, p, 2, big);
			p += 2;
			return (int)BitConverter.ToUInt16(value5, 0);
		}
		case PlyType.Int32:
		{
			byte[] value4 = Slice(b, p, 4, big);
			p += 4;
			return BitConverter.ToInt32(value4, 0);
		}
		case PlyType.UInt32:
		{
			byte[] value3 = Slice(b, p, 4, big);
			p += 4;
			return BitConverter.ToUInt32(value3, 0);
		}
		case PlyType.Float32:
		{
			byte[] value2 = Slice(b, p, 4, big);
			p += 4;
			return BitConverter.ToSingle(value2, 0);
		}
		case PlyType.Float64:
		{
			byte[] value = Slice(b, p, 8, big);
			p += 8;
			return BitConverter.ToDouble(value, 0);
		}
		default:
			throw new InvalidDataException("Unknown PLY property type.");
		}
	}

	private static byte[] Slice(byte[] b, int p, int n, bool big)
	{
		byte[] array = new byte[n];
		Array.Copy(b, p, array, 0, n);
		if (big)
		{
			Array.Reverse(array);
		}
		return array;
	}
}
