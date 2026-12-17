using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AutomaticChiselling;

public class VoxFile
{
	public List<VoxModel> Models = new List<VoxModel>();

	public VoxColor[] Palette = new VoxColor[256];

	public bool IsBlockAligned = false;

	internal Dictionary<int, VoxTransformNode> TransformNodes = new Dictionary<int, VoxTransformNode>();

	internal Dictionary<int, VoxGroupNode> GroupNodes = new Dictionary<int, VoxGroupNode>();

	internal Dictionary<int, VoxShapeNode> ShapeNodes = new Dictionary<int, VoxShapeNode>();

	private static readonly uint[] DefaultPalette = new uint[256]
	{
		0u, 4294967295u, 4291624959u, 4288282623u, 4284940287u, 4281597951u, 4278255615u, 4294954239u, 4291611903u, 4288269567u,
		4284927231u, 4281584895u, 4278242559u, 4294941183u, 4291598847u, 4288256511u, 4284914175u, 4281571839u, 4278229503u, 4294928127u,
		4291585791u, 4288243455u, 4284901119u, 4281558783u, 4278216447u, 4294915071u, 4291572735u, 4288230399u, 4284888063u, 4281545727u,
		4278203391u, 4294902015u, 4291559679u, 4288217343u, 4284875007u, 4281532671u, 4278190335u, 4294967244u, 4291624908u, 4288282572u,
		4284940236u, 4281597900u, 4278255564u, 4294954188u, 4291611852u, 4288269516u, 4284927180u, 4281584844u, 4278242508u, 4294941132u,
		4291598796u, 4288256460u, 4284914124u, 4281571788u, 4278229452u, 4294928076u, 4291585740u, 4288243404u, 4284901068u, 4281558732u,
		4278216396u, 4294915020u, 4291572684u, 4288230348u, 4284888012u, 4281545676u, 4278203340u, 4294901964u, 4291559628u, 4288217292u,
		4284874956u, 4281532620u, 4278190284u, 4294967193u, 4291624857u, 4288282521u, 4284940185u, 4281597849u, 4278255513u, 4294954137u,
		4291611801u, 4288269465u, 4284927129u, 4281584793u, 4278242457u, 4294941081u, 4291598745u, 4288256409u, 4284914073u, 4281571737u,
		4278229401u, 4294928025u, 4291585689u, 4288243353u, 4284901017u, 4281558681u, 4278216345u, 4294914969u, 4291572633u, 4288230297u,
		4284887961u, 4281545625u, 4278203289u, 4294901913u, 4291559577u, 4288217241u, 4284874905u, 4281532569u, 4278190233u, 4294967142u,
		4291624806u, 4288282470u, 4284940134u, 4281597798u, 4278255462u, 4294954086u, 4291611750u, 4288269414u, 4284927078u, 4281584742u,
		4278242406u, 4294941030u, 4291598694u, 4288256358u, 4284914022u, 4281571686u, 4278229350u, 4294927974u, 4291585638u, 4288243302u,
		4284900966u, 4281558630u, 4278216294u, 4294914918u, 4291572582u, 4288230246u, 4284887910u, 4281545574u, 4278203238u, 4294901862u,
		4291559526u, 4288217190u, 4284874854u, 4281532518u, 4278190182u, 4294967091u, 4291624755u, 4288282419u, 4284940083u, 4281597747u,
		4278255411u, 4294954035u, 4291611699u, 4288269363u, 4284927027u, 4281584691u, 4278242355u, 4294940979u, 4291598643u, 4288256307u,
		4284913971u, 4281571635u, 4278229299u, 4294927923u, 4291585587u, 4288243251u, 4284900915u, 4281558579u, 4278216243u, 4294914867u,
		4291572531u, 4288230195u, 4284887859u, 4281545523u, 4278203187u, 4294901811u, 4291559475u, 4288217139u, 4284874803u, 4281532467u,
		4278190131u, 4294967040u, 4291624704u, 4288282368u, 4284940032u, 4281597696u, 4278255360u, 4294953984u, 4291611648u, 4288269312u,
		4284926976u, 4281584640u, 4278242304u, 4294940928u, 4291598592u, 4288256256u, 4284913920u, 4281571584u, 4278229248u, 4294927872u,
		4291585536u, 4288243200u, 4284900864u, 4281558528u, 4278216192u, 4294914816u, 4291572480u, 4288230144u, 4284887808u, 4281545472u,
		4278203136u, 4294901760u, 4291559424u, 4288217088u, 4284874752u, 4281532416u, 4278190080u, 4293787648u, 4292673536u, 4290445312u,
		4289331200u, 4287102976u, 4285988864u, 4283760640u, 4282646528u, 4280418304u, 4279304192u, 4278251008u, 4278246656u, 4278237952u,
		4278233600u, 4278224896u, 4278220544u, 4278211840u, 4278207488u, 4278198784u, 4278194432u, 4278190318u, 4278190301u, 4278190267u,
		4278190250u, 4278190216u, 4278190199u, 4278190165u, 4278190148u, 4278190114u, 4278190097u, 4293848814u, 4292730333u, 4290493371u,
		4289374890u, 4287137928u, 4286019447u, 4283782485u, 4282664004u, 4280427042u
	};

	public static VoxFile Read(string path)
	{
		return Read(path, null);
	}

	/// <summary>Reads a .vox file; <paramref name="progress"/> gets the fraction of the file read so far.</summary>
	public static VoxFile Read(string path, Action<float> progress)
	{
		using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
		using BinaryReader reader = new BinaryReader(fs);
		return Read(reader, loadVoxels: true, progress);
	}

	/// <summary>
	/// Reads everything except the voxels: each model gets <see cref="VoxModel.DataOffset"/> and
	/// <see cref="VoxModel.VoxelCount"/> so the voxels can be streamed from the file later.
	/// </summary>
	public static VoxFile ReadLayout(string path)
	{
		using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
		using BinaryReader reader = new BinaryReader(fs);
		return Read(reader, loadVoxels: false, null);
	}

	public static VoxFile Read(BinaryReader reader)
	{
		return Read(reader, loadVoxels: true, null);
	}

	private static VoxFile Read(BinaryReader reader, bool loadVoxels, Action<float> progress)
	{
		long streamLength = reader.BaseStream.Length;
		VoxFile voxFile = new VoxFile();
		for (int i = 0; i < 256; i++)
		{
			uint num = ((i < DefaultPalette.Length) ? DefaultPalette[i] : uint.MaxValue);
			voxFile.Palette[i] = new VoxColor((byte)(num & 0xFF), (byte)((num >> 8) & 0xFF), (byte)((num >> 16) & 0xFF), (byte)((num >> 24) & 0xFF));
		}
		string text = Encoding.ASCII.GetString(reader.ReadBytes(4));
		if (text != "VOX ")
		{
			throw new InvalidDataException("Not a valid .vox file");
		}
		int num2 = reader.ReadInt32();
		string text2 = Encoding.ASCII.GetString(reader.ReadBytes(4));
		if (text2 != "MAIN")
		{
			throw new InvalidDataException("Expected MAIN chunk");
		}
		int num3 = reader.ReadInt32();
		uint num4 = reader.ReadUInt32();
		if (num3 > 0)
		{
			reader.ReadBytes(num3);
		}
		VoxModel voxModel = null;
		long num5 = reader.BaseStream.Position + num4;
		// Files over 2-4 GB (huge imports) may not fit the 32-bit size: read to the end of the file.
		if (num4 == 0 || num5 > streamLength || num4 == uint.MaxValue)
		{
			num5 = streamLength;
		}
		while (reader.BaseStream.Position < num5 && reader.BaseStream.Position + 12 <= reader.BaseStream.Length)
		{
			string text3 = Encoding.ASCII.GetString(reader.ReadBytes(4));
			int num6 = reader.ReadInt32();
			int num7 = reader.ReadInt32();
			long position = reader.BaseStream.Position;
			switch (text3)
			{
			case "SIZE":
				voxModel = new VoxModel();
				voxModel.SizeX = reader.ReadInt32();
				voxModel.SizeY = reader.ReadInt32();
				voxModel.SizeZ = reader.ReadInt32();
				break;
			case "XYZI":
			{
				if (voxModel == null)
				{
					voxModel = new VoxModel();
				}
				int num8 = reader.ReadInt32();
				if (num8 < 0 || (long)num8 * 4L > num6 - 4)
				{
					num8 = System.Math.Max(0, (num6 - 4) / 4);
				}
				// A truncated file keeps the voxels that are there.
				long dataStart = reader.BaseStream.Position;
				int num10 = (int)Math.Min(num8, (streamLength - dataStart) / 4);
				if (loadVoxels)
				{
					// VoxVoxel is the same 4 bytes (x, y, z, colour) as the file: read straight into the list.
					CollectionsMarshal.SetCount(voxModel.Voxels, num10);
					reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(voxModel.Voxels)));
					progress?.Invoke((float)reader.BaseStream.Position / streamLength);
				}
				else
				{
					voxModel.DataOffset = dataStart;
					voxModel.VoxelCount = num10;
				}
				voxFile.Models.Add(voxModel);
				voxModel = null;
				break;
			}
			case "RGBA":
			{
				for (int k = 0; k < 256; k++)
				{
					byte r = reader.ReadByte();
					byte g = reader.ReadByte();
					byte b = reader.ReadByte();
					byte a = reader.ReadByte();
					int num9 = (k + 1) % 256;
					voxFile.Palette[num9] = new VoxColor(r, g, b, a);
				}
				break;
			}
			case "ACBA":
				voxFile.IsBlockAligned = true;
				if (num6 > 0)
				{
					reader.ReadBytes(num6);
				}
				break;
			case "nTRN":
				ReadTransformNode(reader, voxFile);
				break;
			case "nGRP":
				ReadGroupNode(reader, voxFile);
				break;
			case "nSHP":
				ReadShapeNode(reader, voxFile);
				break;
			}
			reader.BaseStream.Position = position + num6 + num7;
		}
		ResolveSceneGraph(voxFile);
		return voxFile;
	}

	private static void ReadTransformNode(BinaryReader r, VoxFile f)
	{
		int num = r.ReadInt32();
		SkipDict(r);
		int childNodeId = r.ReadInt32();
		r.ReadInt32();
		r.ReadInt32();
		int num2 = r.ReadInt32();
		int result = 0;
		int result2 = 0;
		int result3 = 0;
		for (int i = 0; i < num2; i++)
		{
			Dictionary<string, string> dictionary = ReadDict(r);
			if (i == 0 && dictionary.TryGetValue("_t", out var value))
			{
				string[] array = value.Split(' ');
				if (array.Length >= 3)
				{
					int.TryParse(array[0], out result);
					int.TryParse(array[1], out result2);
					int.TryParse(array[2], out result3);
				}
			}
		}
		f.TransformNodes[num] = new VoxTransformNode
		{
			Id = num,
			ChildNodeId = childNodeId,
			TX = result,
			TY = result2,
			TZ = result3
		};
	}

	private static void ReadGroupNode(BinaryReader r, VoxFile f)
	{
		int num = r.ReadInt32();
		SkipDict(r);
		int num2 = r.ReadInt32();
		int[] array = new int[num2];
		for (int i = 0; i < num2; i++)
		{
			array[i] = r.ReadInt32();
		}
		f.GroupNodes[num] = new VoxGroupNode
		{
			Id = num,
			ChildNodeIds = array
		};
	}

	private static void ReadShapeNode(BinaryReader r, VoxFile f)
	{
		int num = r.ReadInt32();
		SkipDict(r);
		int num2 = r.ReadInt32();
		int[] array = new int[num2];
		for (int i = 0; i < num2; i++)
		{
			array[i] = r.ReadInt32();
			SkipDict(r);
		}
		f.ShapeNodes[num] = new VoxShapeNode
		{
			Id = num,
			ModelIds = array
		};
	}

	private static void ResolveSceneGraph(VoxFile f)
	{
		if (f.TransformNodes.Count == 0 && f.GroupNodes.Count == 0 && f.ShapeNodes.Count == 0)
		{
			return;
		}
		HashSet<int> hashSet = new HashSet<int>();
		foreach (VoxTransformNode value in f.TransformNodes.Values)
		{
			hashSet.Add(value.ChildNodeId);
		}
		foreach (VoxGroupNode value2 in f.GroupNodes.Values)
		{
			int[] childNodeIds = value2.ChildNodeIds;
			int[] array = childNodeIds;
			int[] array2 = array;
			foreach (int item in array2)
			{
				hashSet.Add(item);
			}
		}
		int num = -1;
		foreach (int key in f.TransformNodes.Keys)
		{
			if (!hashSet.Contains(key))
			{
				num = key;
				break;
			}
		}
		if (num >= 0)
		{
			Traverse(f, num, 0, 0, 0, new HashSet<int>());
		}
	}

	private static void Traverse(VoxFile f, int nodeId, int tx, int ty, int tz, HashSet<int> visited)
	{
		if (!visited.Add(nodeId))
		{
			return;
		}
		VoxGroupNode value2;
		if (f.TransformNodes.TryGetValue(nodeId, out var value))
		{
			Traverse(f, value.ChildNodeId, tx + value.TX, ty + value.TY, tz + value.TZ, visited);
		}
		else if (f.GroupNodes.TryGetValue(nodeId, out value2))
		{
			int[] childNodeIds = value2.ChildNodeIds;
			int[] array = childNodeIds;
			int[] array2 = array;
			foreach (int nodeId2 in array2)
			{
				Traverse(f, nodeId2, tx, ty, tz, visited);
			}
		}
		else
		{
			if (!f.ShapeNodes.TryGetValue(nodeId, out var value3))
			{
				return;
			}
			int[] modelIds = value3.ModelIds;
			int[] array3 = modelIds;
			int[] array4 = array3;
			foreach (int num in array4)
			{
				if (num >= 0 && num < f.Models.Count)
				{
					f.Models[num].WorldX = tx;
					f.Models[num].WorldY = ty;
					f.Models[num].WorldZ = tz;
				}
			}
		}
	}

	private static Dictionary<string, string> ReadDict(BinaryReader r)
	{
		int num = r.ReadInt32();
		Dictionary<string, string> dictionary = new Dictionary<string, string>(num);
		for (int i = 0; i < num; i++)
		{
			string key = ReadDictString(r);
			string value = ReadDictString(r);
			dictionary[key] = value;
		}
		return dictionary;
	}

	private static void SkipDict(BinaryReader r)
	{
		int num = r.ReadInt32();
		for (int i = 0; i < num; i++)
		{
			SkipDictString(r);
			SkipDictString(r);
		}
	}

	private static string ReadDictString(BinaryReader r)
	{
		int num = r.ReadInt32();
		if (num <= 0)
		{
			return "";
		}
		return Encoding.UTF8.GetString(r.ReadBytes(num));
	}

	private static void SkipDictString(BinaryReader r)
	{
		int num = r.ReadInt32();
		if (num > 0)
		{
			r.BaseStream.Position += num;
		}
	}
}
