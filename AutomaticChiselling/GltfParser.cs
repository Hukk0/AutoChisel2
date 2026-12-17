using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AutomaticChiselling;

public static class GltfParser
{
	private struct Mat4(float[] m)
	{
		public float[] M = m;

		public static Mat4 Identity => new Mat4(new float[16]
		{
			1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f,
			1f, 0f, 0f, 0f, 0f, 1f
		});

		public static Mat4 Translate(float x, float y, float z)
		{
			float[] array = new float[16]
			{
				1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f,
				1f, 0f, 0f, 0f, 0f, 1f
			};
			array[12] = x;
			array[13] = y;
			array[14] = z;
			return new Mat4(array);
		}

		public static Mat4 Scale(float x, float y, float z)
		{
			return new Mat4(new float[16]
			{
				x, 0f, 0f, 0f, 0f, y, 0f, 0f, 0f, 0f,
				z, 0f, 0f, 0f, 0f, 1f
			});
		}

		public static Mat4 FromQuaternion(float x, float y, float z, float w)
		{
			float num = (float)Math.Sqrt(x * x + y * y + z * z + w * w);
			if (num > 1E-08f)
			{
				x /= num;
				y /= num;
				z /= num;
				w /= num;
			}
			float num2 = x * x;
			float num3 = y * y;
			float num4 = z * z;
			float num5 = x * y;
			float num6 = x * z;
			float num7 = y * z;
			float num8 = w * x;
			float num9 = w * y;
			float num10 = w * z;
			return new Mat4(new float[16]
			{
				1f - 2f * (num3 + num4),
				2f * (num5 + num10),
				2f * (num6 - num9),
				0f,
				2f * (num5 - num10),
				1f - 2f * (num2 + num4),
				2f * (num7 + num8),
				0f,
				2f * (num6 + num9),
				2f * (num7 - num8),
				1f - 2f * (num2 + num3),
				0f,
				0f,
				0f,
				0f,
				1f
			});
		}

		public static Mat4 Multiply(Mat4 a, Mat4 b)
		{
			float[] array = new float[16];
			for (int i = 0; i < 4; i++)
			{
				for (int j = 0; j < 4; j++)
				{
					float num = 0f;
					for (int k = 0; k < 4; k++)
					{
						num += a.M[k * 4 + j] * b.M[i * 4 + k];
					}
					array[i * 4 + j] = num;
				}
			}
			return new Mat4(array);
		}

		public static void TransformPoint(Mat4 m, ref float x, ref float y, ref float z)
		{
			float num = m.M[0] * x + m.M[4] * y + m.M[8] * z + m.M[12];
			float num2 = m.M[1] * x + m.M[5] * y + m.M[9] * z + m.M[13];
			float num3 = m.M[2] * x + m.M[6] * y + m.M[10] * z + m.M[14];
			x = num;
			y = num2;
			z = num3;
		}
	}

	private const int CT_BYTE = 5120;

	private const int CT_UBYTE = 5121;

	private const int CT_SHORT = 5122;

	private const int CT_USHORT = 5123;

	private const int CT_UINT = 5125;

	private const int CT_FLOAT = 5126;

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
			byte[] array = File.ReadAllBytes(path);
			bool flag = array.Length >= 4 && array[0] == 103 && array[1] == 108 && array[2] == 84 && array[3] == 70;
			byte[] bin = null;
			string json;
			if (flag)
			{
				if (!ReadGlb(array, out json, out bin, out error))
				{
					return null;
				}
			}
			else
			{
				json = Encoding.UTF8.GetString(array);
			}
			JObject jObject = JObject.Parse(json);
			string baseDir = Path.GetDirectoryName(path) ?? ".";
			byte[][] array2 = LoadBuffers(jObject, baseDir, bin, out error);
			if (array2 == null)
			{
				return null;
			}
			JArray bufferViews = ((JArray)jObject["bufferViews"]) ?? new JArray();
			JArray accessors = ((JArray)jObject["accessors"]) ?? new JArray();
			ObjMesh objMesh = new ObjMesh();
			BuildMaterials(jObject, baseDir, array2, bufferViews, objMesh, path, log);
			JArray nodes = ((JArray)jObject["nodes"]) ?? new JArray();
			JArray meshesJson = ((JArray)jObject["meshes"]) ?? new JArray();
			List<int> sceneRootNodes = GetSceneRootNodes(jObject, nodes);
			bool anyVertexColor = false;
			List<ObjVec3> list = new List<ObjVec3>();
			foreach (int item in sceneRootNodes)
			{
				WalkNode(item, Mat4.Identity, nodes, meshesJson, accessors, bufferViews, array2, objMesh, list, ref anyVertexColor, log);
			}
			if (objMesh.Triangles.Count == 0)
			{
				error = "glTF has no triangle geometry (only points/lines or empty scene).";
				return null;
			}
			while (anyVertexColor && list.Count < objMesh.Positions.Count)
			{
				list.Add(new ObjVec3(1f, 1f, 1f));
			}
			if (anyVertexColor && list.Count == objMesh.Positions.Count)
			{
				objMesh.VertexColors.AddRange(list);
			}
			log?.Invoke($"[gltf-import] '{Path.GetFileName(path)}': {(flag ? "GLB" : "glTF")}, {objMesh.Positions.Count:N0} verts, {objMesh.Triangles.Count:N0} tris, {objMesh.Materials.Count} material(s), vertex colours: {(objMesh.HasVertexColors ? "yes" : "no")}.");
			return objMesh;
		}
		catch (Exception ex)
		{
			error = "glTF parse error: " + ex.Message;
			return null;
		}
	}

	private static bool ReadGlb(byte[] b, out string json, out byte[] bin, out string error)
	{
		json = null;
		bin = null;
		error = null;
		if (b.Length < 12)
		{
			error = "GLB too small (no header).";
			return false;
		}
		uint num = BitConverter.ToUInt32(b, 4);
		if (num != 2)
		{
			error = "Unsupported GLB version " + num + " (only glTF 2.0 is supported).";
			return false;
		}
		int num2 = 12;
		while (num2 + 8 <= b.Length)
		{
			uint num3 = BitConverter.ToUInt32(b, num2);
			uint num4 = BitConverter.ToUInt32(b, num2 + 4);
			num2 += 8;
			if (num2 + num3 > b.Length)
			{
				break;
			}
			switch (num4)
			{
			case 1313821514u:
				json = Encoding.UTF8.GetString(b, num2, (int)num3);
				break;
			case 5130562u:
				bin = new byte[num3];
				Array.Copy(b, num2, bin, 0, (int)num3);
				break;
			}
			num2 += (int)num3;
		}
		if (json == null)
		{
			error = "GLB has no JSON chunk.";
			return false;
		}
		return true;
	}

	private static byte[][] LoadBuffers(JObject root, string baseDir, byte[] glbBin, out string error)
	{
		error = null;
		JArray jArray = ((JArray)root["buffers"]) ?? new JArray();
		byte[][] array = new byte[jArray.Count][];
		for (int i = 0; i < jArray.Count; i++)
		{
			string text = (string?)jArray[i]["uri"];
			if (string.IsNullOrEmpty(text))
			{
				if (glbBin == null)
				{
					error = $"Buffer {i} has no uri and there is no GLB binary chunk.";
					return null;
				}
				array[i] = glbBin;
			}
			else if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
			{
				array[i] = DecodeDataUri(text);
				if (array[i] == null)
				{
					error = $"Buffer {i} has an unreadable data URI.";
					return null;
				}
			}
			else
			{
				string path = Path.Combine(baseDir, Uri.UnescapeDataString(text));
				if (!File.Exists(path))
				{
					error = "External buffer not found: " + text;
					return null;
				}
				array[i] = File.ReadAllBytes(path);
			}
		}
		return array;
	}

	private static byte[] DecodeDataUri(string uri)
	{
		int num = uri.IndexOf(',');
		if (num < 0)
		{
			return null;
		}
		string text = uri.Substring(5, num - 5);
		string text2 = uri.Substring(num + 1);
		if (text.EndsWith("base64", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				return Convert.FromBase64String(text2);
			}
			catch
			{
				return null;
			}
		}
		return Encoding.UTF8.GetBytes(Uri.UnescapeDataString(text2));
	}

	private static float[] ReadAccessorFloats(int accessorIdx, JArray accessors, JArray bufferViews, byte[][] buffers, out int components, out int count)
	{
		components = 0;
		count = 0;
		if (accessorIdx < 0 || accessorIdx >= accessors.Count)
		{
			return null;
		}
		JToken jToken = accessors[accessorIdx];
		int compType = (int)jToken["componentType"];
		count = (int)jToken["count"];
		string type = (string?)jToken["type"];
		bool normalized = jToken["normalized"] != null && (bool)jToken["normalized"];
		components = ComponentCount(type);
		int num = ((jToken["byteOffset"] != null) ? ((int)jToken["byteOffset"]) : 0);
		if (jToken["bufferView"] == null)
		{
			return new float[count * components];
		}
		int index = (int)jToken["bufferView"];
		JToken jToken2 = bufferViews[index];
		int num2 = (int)jToken2["buffer"];
		int num3 = ((jToken2["byteOffset"] != null) ? ((int)jToken2["byteOffset"]) : 0);
		int num4 = ((jToken2["byteStride"] != null) ? ((int)jToken2["byteStride"]) : 0);
		byte[] data = buffers[num2];
		int num5 = ComponentSize(compType);
		int num6 = num5 * components;
		if (num4 == 0)
		{
			num4 = num6;
		}
		float[] array = new float[count * components];
		int num7 = num3 + num;
		for (int i = 0; i < count; i++)
		{
			if ((i & 4095) == 0) ModelMemoryWatch.Check();
			int num8 = num7 + i * num4;
			for (int j = 0; j < components; j++)
			{
				int o = num8 + j * num5;
				array[i * components + j] = ReadComponentFloat(data, o, compType, normalized);
			}
		}
		return array;
	}

	private static int[] ReadIndices(int accessorIdx, JArray accessors, JArray bufferViews, byte[][] buffers)
	{
		if (accessorIdx < 0 || accessorIdx >= accessors.Count)
		{
			return null;
		}
		JToken jToken = accessors[accessorIdx];
		int num = (int)jToken["componentType"];
		int num2 = (int)jToken["count"];
		int num3 = ((jToken["byteOffset"] != null) ? ((int)jToken["byteOffset"]) : 0);
		int index = (int)jToken["bufferView"];
		JToken jToken2 = bufferViews[index];
		int num4 = (int)jToken2["buffer"];
		int num5 = ((jToken2["byteOffset"] != null) ? ((int)jToken2["byteOffset"]) : 0);
		byte[] array = buffers[num4];
		int num6 = ComponentSize(num);
		int num7 = num5 + num3;
		int[] array2 = new int[num2];
		for (int i = 0; i < num2; i++)
		{
			if ((i & 4095) == 0) ModelMemoryWatch.Check();
			int num8 = num7 + i * num6;
			switch (num)
			{
			case 5121:
				array2[i] = array[num8];
				break;
			case 5123:
				array2[i] = BitConverter.ToUInt16(array, num8);
				break;
			case 5125:
				array2[i] = (int)BitConverter.ToUInt32(array, num8);
				break;
			default:
				array2[i] = array[num8];
				break;
			}
		}
		return array2;
	}

	private static float ReadComponentFloat(byte[] data, int o, int compType, bool normalized)
	{
		switch (compType)
		{
		case 5126:
			return BitConverter.ToSingle(data, o);
		case 5121:
			return normalized ? ((float)(int)data[o] / 255f) : ((float)(int)data[o]);
		case 5120:
		{
			sbyte b = (sbyte)data[o];
			return normalized ? Math.Max((float)b / 127f, -1f) : ((float)b);
		}
		case 5123:
		{
			ushort num2 = BitConverter.ToUInt16(data, o);
			return normalized ? ((float)(int)num2 / 65535f) : ((float)(int)num2);
		}
		case 5122:
		{
			short num = BitConverter.ToInt16(data, o);
			return normalized ? Math.Max((float)num / 32767f, -1f) : ((float)num);
		}
		case 5125:
			return BitConverter.ToUInt32(data, o);
		default:
			return 0f;
		}
	}

	private static int ComponentCount(string type)
	{
		bool flag = false;
		if (1 == 0)
		{
		}
		int num = type switch
		{
			"SCALAR" => 1, 
			"VEC2" => 2, 
			"VEC3" => 3, 
			"VEC4" => 4, 
			"MAT2" => 4, 
			"MAT3" => 9, 
			"MAT4" => 16, 
			_ => 1, 
		};
		if (1 == 0)
		{
		}
		int result = num;
		bool flag2 = false;
		return result;
	}

	private static int ComponentSize(int compType)
	{
		switch (compType)
		{
		case 5120:
		case 5121:
			return 1;
		case 5122:
		case 5123:
			return 2;
		case 5125:
		case 5126:
			return 4;
		default:
			return 1;
		}
	}

	private static void BuildMaterials(JObject root, string baseDir, byte[][] buffers, JArray bufferViews, ObjMesh mesh, string gltfPath, Action<string> log)
	{
		JArray jArray = (JArray)root["materials"];
		if (jArray == null)
		{
			return;
		}
		JArray images = ((JArray)root["images"]) ?? new JArray();
		JArray jArray2 = ((JArray)root["textures"]) ?? new JArray();
		foreach (JToken item in jArray)
		{
			ObjMaterial objMaterial = new ObjMaterial
			{
				Name = (((string?)item["name"]) ?? "material")
			};
			JToken jToken = item["pbrMetallicRoughness"];
			if (jToken != null)
			{
				JArray jArray3 = (JArray)jToken["baseColorFactor"];
				if (jArray3 != null && jArray3.Count >= 3)
				{
					objMaterial.KdR = (float)jArray3[0];
					objMaterial.KdG = (float)jArray3[1];
					objMaterial.KdB = (float)jArray3[2];
					if (jArray3.Count >= 4)
					{
						objMaterial.Dissolve = Math.Clamp((float)jArray3[3], 0f, 1f);
					}
				}
				JToken jToken2 = jToken["baseColorTexture"];
				if (jToken2 != null && jToken2["index"] != null)
				{
					int num = (int)jToken2["index"];
					if (num >= 0 && num < jArray2.Count && jArray2[num]["source"] != null)
					{
						int imgIdx = (int)jArray2[num]["source"];
						objMaterial.MapKdPath = ResolveImage(imgIdx, images, baseDir, buffers, bufferViews, gltfPath, log);
					}
				}
			}
			string text = (string?)item["alphaMode"];
			if (!(text == "BLEND") || objMaterial.Dissolve < 0.1f)
			{
			}
			mesh.Materials.Add(objMaterial);
		}
	}

	private static string ResolveImage(int imgIdx, JArray images, string baseDir, byte[][] buffers, JArray bufferViews, string gltfPath, Action<string> log)
	{
		if (imgIdx < 0 || imgIdx >= images.Count)
		{
			return null;
		}
		JToken jToken = images[imgIdx];
		string text = (string?)jToken["uri"];
		if (!string.IsNullOrEmpty(text))
		{
			if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
			{
				byte[] bytes = DecodeDataUri(text);
				string ext = (text.Contains("image/jpeg") ? ".jpg" : ".png");
				return WriteTempTexture(bytes, gltfPath, imgIdx, ext, log);
			}
			string text2 = Path.Combine(baseDir, Uri.UnescapeDataString(text));
			if (File.Exists(text2))
			{
				return text2;
			}
			log?.Invoke($"[gltf-import] image {imgIdx} '{text}' not found on disk.");
			return null;
		}
		if (jToken["bufferView"] != null)
		{
			int index = (int)jToken["bufferView"];
			JToken jToken2 = bufferViews[index];
			int num = (int)jToken2["buffer"];
			int sourceIndex = ((jToken2["byteOffset"] != null) ? ((int)jToken2["byteOffset"]) : 0);
			int num2 = (int)jToken2["byteLength"];
			byte[] array = new byte[num2];
			Array.Copy(buffers[num], sourceIndex, array, 0, num2);
			string text3 = ((string?)jToken["mimeType"]) ?? "";
			string ext2 = (text3.Contains("jpeg") ? ".jpg" : ".png");
			return WriteTempTexture(array, gltfPath, imgIdx, ext2, log);
		}
		return null;
	}

	private static string WriteTempTexture(byte[] bytes, string gltfPath, int imgIdx, string ext, Action<string> log)
	{
		if (bytes == null || bytes.Length == 0)
		{
			return null;
		}
		try
		{
			string text = Path.Combine(Path.GetTempPath(), "autochisel_gltf_tex");
			Directory.CreateDirectory(text);
			string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(gltfPath);
			string text2 = Path.Combine(text, $"{fileNameWithoutExtension}_img{imgIdx}{ext}");
			File.WriteAllBytes(text2, bytes);
			return text2;
		}
		catch (Exception ex)
		{
			log?.Invoke($"[gltf-import] failed to write embedded texture {imgIdx}: {ex.Message}");
			return null;
		}
	}

	private static List<int> GetSceneRootNodes(JObject root, JArray nodes)
	{
		JArray jArray = (JArray)root["scenes"];
		int num = ((root["scene"] != null) ? ((int)root["scene"]) : 0);
		List<int> list = new List<int>();
		if (jArray != null && num >= 0 && num < jArray.Count)
		{
			JArray jArray2 = (JArray)jArray[num]["nodes"];
			if (jArray2 != null)
			{
				foreach (JToken item in jArray2)
				{
					list.Add((int)item);
				}
			}
		}
		if (list.Count == 0)
		{
			for (int i = 0; i < nodes.Count; i++)
			{
				list.Add(i);
			}
		}
		return list;
	}

	private static void WalkNode(int nodeIdx, Mat4 parent, JArray nodes, JArray meshesJson, JArray accessors, JArray bufferViews, byte[][] buffers, ObjMesh mesh, List<ObjVec3> vcols, ref bool anyVertexColor, Action<string> log)
	{
		if (nodeIdx < 0 || nodeIdx >= nodes.Count)
		{
			return;
		}
		JToken jToken = nodes[nodeIdx];
		Mat4 b = NodeLocalMatrix(jToken);
		Mat4 mat = Mat4.Multiply(parent, b);
		if (jToken["mesh"] != null)
		{
			int num = (int)jToken["mesh"];
			if (num >= 0 && num < meshesJson.Count)
			{
				AppendMesh(meshesJson[num], mat, accessors, bufferViews, buffers, mesh, vcols, ref anyVertexColor);
			}
		}
		JArray jArray = (JArray)jToken["children"];
		if (jArray == null)
		{
			return;
		}
		foreach (JToken item in jArray)
		{
			WalkNode((int)item, mat, nodes, meshesJson, accessors, bufferViews, buffers, mesh, vcols, ref anyVertexColor, log);
		}
	}

	private static void AppendMesh(JToken meshJson, Mat4 world, JArray accessors, JArray bufferViews, byte[][] buffers, ObjMesh mesh, List<ObjVec3> vcols, ref bool anyVertexColor)
	{
		JArray jArray = (JArray)meshJson["primitives"];
		if (jArray == null)
		{
			return;
		}
		// Primitives of one mesh often share one set of points and differ only in their indices and material:
		// such a set is added once.
		Dictionary<(int, int, int), (int pos, int uv, int count)> added = new Dictionary<(int, int, int), (int, int, int)>();
		foreach (JToken item in jArray)
		{
			int num = ((item["mode"] != null) ? ((int)item["mode"]) : 4);
			if (num != 4)
			{
				continue;
			}
			JToken jToken = item["attributes"];
			if (jToken == null || jToken["POSITION"] == null)
			{
				continue;
			}
			int accessorIdx = (int)jToken["POSITION"];
			int uvAccessor = (jToken["TEXCOORD_0"] != null) ? ((int)jToken["TEXCOORD_0"]) : (-1);
			int colourAccessor = (jToken["COLOR_0"] != null) ? ((int)jToken["COLOR_0"]) : (-1);
			int materialIdx = ((item["material"] != null) ? ((int)item["material"]) : (-1));
			if (!added.TryGetValue((accessorIdx, uvAccessor, colourAccessor), out (int pos, int uv, int count) points))
			{
				float[] array = ReadAccessorFloats(accessorIdx, accessors, bufferViews, buffers, out int components, out int total);
				if (array == null || components < 3)
				{
					continue;
				}
				float[] array2 = (uvAccessor >= 0) ? ReadAccessorFloats(uvAccessor, accessors, bufferViews, buffers, out _, out _) : null;
				int components3 = 0;
				float[] array3 = (colourAccessor >= 0) ? ReadAccessorFloats(colourAccessor, accessors, bufferViews, buffers, out components3, out _) : null;
				points = (mesh.Positions.Count, (array2 != null) ? mesh.UVs.Count : (-1), total);
				mesh.Positions.EnsureCapacity(points.pos + total);
				for (int i = 0; i < total; i++)
				{
					if ((i & 4095) == 0) ModelMemoryWatch.Check();
					float x = array[i * components];
					float y = array[i * components + 1];
					float z = array[i * components + 2];
					Mat4.TransformPoint(world, ref x, ref y, ref z);
					mesh.Positions.Add(new ObjVec3(x, y, z));
					if (array2 != null)
					{
						mesh.UVs.Add(new ObjVec2(array2[i * 2], 1f - array2[i * 2 + 1]));
					}
				}
				if (array3 != null && components3 >= 3)
				{
					// Points without a colour are white; the list is only made when some point has one.
					while (vcols.Count < points.pos)
					{
						vcols.Add(new ObjVec3(1f, 1f, 1f));
					}
					for (int i = 0; i < total; i++)
					{
						if ((i & 4095) == 0) ModelMemoryWatch.Check();
						vcols.Add(new ObjVec3(array3[i * components3], array3[i * components3 + 1], array3[i * components3 + 2]));
					}
					anyVertexColor |= total > 0;
				}
				added[(accessorIdx, uvAccessor, colourAccessor)] = points;
			}
			int count3 = points.pos;
			int count4 = points.uv;
			int count = points.count;
			int[] array4;
			if (item["indices"] != null)
			{
				array4 = ReadIndices((int)item["indices"], accessors, bufferViews, buffers);
			}
			else
			{
				array4 = new int[count];
				for (int j = 0; j < count; j++)
				{
					if ((j & 4095) == 0) ModelMemoryWatch.Check();
					array4[j] = j;
				}
			}
			bool flag = count4 >= 0;
			mesh.Triangles.EnsureCapacity(mesh.Triangles.Count + array4.Length / 3);
			for (int k = 0; k + 2 < array4.Length; k += 3)
			{
				if ((k & 4095) == 0) ModelMemoryWatch.Check();
				int num2 = array4[k];
				int num3 = array4[k + 1];
				int num4 = array4[k + 2];
				mesh.Triangles.Add(new ObjTriangle
				{
					P0 = count3 + num2,
					P1 = count3 + num3,
					P2 = count3 + num4,
					UV0 = (flag ? (count4 + num2) : (-1)),
					UV1 = (flag ? (count4 + num3) : (-1)),
					UV2 = (flag ? (count4 + num4) : (-1)),
					MaterialIdx = materialIdx
				});
			}
		}
	}

	private static Mat4 NodeLocalMatrix(JToken node)
	{
		JArray jArray = (JArray)node["matrix"];
		if (jArray != null && jArray.Count == 16)
		{
			float[] array = new float[16];
			for (int i = 0; i < 16; i++)
			{
				array[i] = (float)jArray[i];
			}
			return new Mat4(array);
		}
		Mat4 mat = Mat4.Identity;
		JArray jArray2 = (JArray)node["translation"];
		JArray jArray3 = (JArray)node["rotation"];
		JArray jArray4 = (JArray)node["scale"];
		if (jArray4 != null && jArray4.Count == 3)
		{
			mat = Mat4.Multiply(mat, Mat4.Scale((float)jArray4[0], (float)jArray4[1], (float)jArray4[2]));
		}
		if (jArray3 != null && jArray3.Count == 4)
		{
			mat = Mat4.Multiply(Mat4.FromQuaternion((float)jArray3[0], (float)jArray3[1], (float)jArray3[2], (float)jArray3[3]), mat);
		}
		if (jArray2 != null && jArray2.Count == 3)
		{
			mat = Mat4.Multiply(Mat4.Translate((float)jArray2[0], (float)jArray2[1], (float)jArray2[2]), mat);
		}
		return mat;
	}
}
