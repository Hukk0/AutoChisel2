using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AutomaticChiselling;
using OpenTK.Graphics.OpenGL;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;
using Vintagestory.GameContent;

namespace MemoryStand;

public class Proxy : DispatchProxy
{
	public System.Func<MethodInfo, object[], object> H;

	protected override object Invoke(MethodInfo m, object[] a)
	{
		object r = H(m, a);
		return (r == null && m.ReturnType != typeof(void) && m.ReturnType.IsValueType) ? Activator.CreateInstance(m.ReturnType) : r;
	}
}

/// <summary>The window's own bounds, as the game gives them.</summary>
public class WindowBounds : ElementBounds
{
	public WindowBounds()
	{
		IsWindowBounds = true;
		Initialized = true;
	}

	public override double relX => 0;

	public override double relY => 0;

	public override double absX => 0;

	public override double absY => 0;

	public override double renderX => 0;

	public override double renderY => 0;

	public override double drawX => 0;

	public override double drawY => 0;

	public override double OuterWidth => 1920;

	public override double OuterHeight => 1080;

	public override double InnerWidth => 1920;

	public override double InnerHeight => 1080;

	public override int OuterWidthInt => 1920;

	public override int OuterHeightInt => 1080;

	public override bool RequiresRecalculation => false;

	public override void CalcWorldBounds()
	{
		IsWindowBounds = true;
	}
}

/// <summary>The part of the game the previews talk to: hidden window, the game's mesh upload, main-thread queue, callbacks.</summary>
internal static class Host
{
	public static ICoreClientAPI Capi;

	public static ClientPlatformWindows Platform;

	public static NativeWindow Window;

	public static readonly List<string> Log = new List<string>();

	private static Queue<Action> queue = new Queue<Action>();

	private static Dictionary<long, (long due, Action<float> run)> callbacks = new Dictionary<long, (long, Action<float>)>();

	private sealed class Listener
	{
		public Action<float> Run;

		public int Every;

		public long Last;
	}

	/// <summary>Game tick listeners (they run only with the stand's own clock, see <see cref="Step"/>).</summary>
	private static Dictionary<long, Listener> listeners = new Dictionary<long, Listener>();

	/// <summary>Delegates the mod hung on the game's events, dropped with the world.</summary>
	private static Dictionary<string, List<Delegate>> events = new Dictionary<string, List<Delegate>>();

	/// <summary>Windows the game was told about; it keeps every one of them until the world is left.</summary>
	public static List<GuiDialog> Dialogs;

	public static List<GuiDialog> Opened;

	private static GuiComposerManager composerManager;

	/// <summary>Window contents the game's list holds.</summary>
	public static int Composers => composerManager?.Composers.Count ?? 0;

	public static List<IRenderer> Renderers = new List<IRenderer>();

	/// <summary>The last highlight of every slot: the game keeps the list while it is shown.</summary>
	private static Dictionary<int, List<BlockPos>> highlights = new Dictionary<int, List<BlockPos>>();

	/// <summary>Blocks and packets of a run; null = nothing but air.</summary>
	public static FakeWorld World;

	/// <summary>The stand's own clock, for runs that take hours in the game; -1 = the real one.</summary>
	private static long clock = -1;

	public static long Now => (clock >= 0) ? clock : Environment.TickCount64;

	/// <summary>Fingerprint of everything the mod sent, to compare two builds.</summary>
	public static ulong Sent;

	public static long Packets;

	public static int Listeners => listeners.Count;

	public static int Callbacks => callbacks.Count;

	public static int EventHandlers => events.Values.Sum(l => l.Count);

	private static long nextCallback = 1;

	private static EntityPlayer player;

	private static IStandardShaderProgram standardShader;

	public static Block[] Blocks = new Block[257];

	private static Dictionary<AssetLocation, Block> byCode;

	public static readonly float[] Projection = new float[16];

	public static readonly float[] View = new float[16];

	public static T Make<T>(System.Func<MethodInfo, object[], object> h) where T : class
	{
		object p = DispatchProxy.Create<T, Proxy>();
		((Proxy)p).H = h;
		return (T)p;
	}

	private static ILogger logger;

	private static ClientPlayerInventoryManager inventory;

	public static void Start()
	{
		Window = new NativeWindow(new NativeWindowSettings
		{
			StartVisible = false,
			StartFocused = false,
			ClientSize = new OpenTK.Mathematics.Vector2i(1280, 800),
			API = ContextAPI.OpenGL,
			APIVersion = new Version(3, 3),
			Profile = ContextProfile.Core,
			DepthBits = 24
		});
		Window.MakeCurrent();
		RuntimeEnv.GUIScale = 1f;
		logger = Make<ILogger>((m, a) =>
		{
			if (a != null && a.Length > 0 && m.Name is "Error" or "Warning" or "Fatal" or "Debug" or "Notification")
			{
				string s = a[0]?.ToString();
				if (a.Length > 1 && a[1] is object[] args)
				{
					try
					{
						s = string.Format(s, args);
					}
					catch
					{
					}
				}
				lock (Log)
				{
					Log.Add("[" + m.Name + "] " + s);
				}
			}
			return null;
		});
		Platform = (ClientPlatformWindows)RuntimeHelpers.GetUninitializedObject(typeof(ClientPlatformWindows));
		Platform.GlErrorChecking = true;
		foreach (FieldInfo f in AllFields(typeof(ClientPlatformWindows)).Where(f => typeof(ILogger).IsAssignableFrom(f.FieldType) && f.FieldType.IsInstanceOfType(logger)))
		{
			f.SetValue(Platform, logger);
		}
		ScreenManager.Platform = Platform;
		Vintagestory.API.Config.TranslationService words = new Vintagestory.API.Config.TranslationService("ru", logger);
		foreach (FieldInfo f in AllFields(typeof(Vintagestory.API.Config.TranslationService)))
		{
			if (f.Name == "loaded")
			{
				f.SetValue(words, true);
			}
			else if (f.FieldType.IsGenericType && f.GetValue(words) == null && f.FieldType.GetConstructor(Type.EmptyTypes) != null)
			{
				f.SetValue(words, Activator.CreateInstance(f.FieldType));
			}
		}
		Vintagestory.API.Config.Lang.AvailableLanguages["ru"] = Vintagestory.API.Config.Lang.AvailableLanguages["en"] = words;
		typeof(Vintagestory.API.Config.Lang).GetProperty("CurrentLocale").SetValue(null, "ru");
		// One pixel "atlas", id 1.
		int tex = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, tex);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, 1, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, new byte[4] { 255, 255, 255, 255 });
		NewWorld();
	}

	/// <summary>
	/// Everything of the game that belongs to one world: blocks, player, inventories, the api itself. The previous world
	/// is let go, as when the player leaves to the main menu, so whatever still holds it is a leak.
	/// </summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	public static void NewWorld()
	{
		queue = new Queue<Action>();
		callbacks = new Dictionary<long, (long, Action<float>)>();
		listeners = new Dictionary<long, Listener>();
		events = new Dictionary<string, List<Delegate>>();
		Renderers = new List<IRenderer>();
		highlights = new Dictionary<int, List<BlockPos>>();
		World = null;
		Dictionary<string, List<Delegate>> ev = events;
		Block[] blocks = Blocks = new Block[257];
		byCode = new Dictionary<AssetLocation, Block>();
		Dictionary<AssetLocation, Block> codes = byCode;
		for (int i = 0; i < Blocks.Length; i++)
		{
			Blocks[i] = new Block
			{
				BlockId = i,
				Code = new AssetLocation("game", i == 0 ? "air" : "mat-" + i),
				RenderPass = EnumChunkRenderPass.Opaque,
				VertexFlags = new VertexFlags(),
				Textures = new Dictionary<string, CompositeTexture>(),
				DrawType = EnumDrawType.Cube,
				Attributes = new JsonObject(Newtonsoft.Json.Linq.JToken.Parse("{\"canChisel\":true}"))
			};
			if (i == 256)
			{
				Blocks[i] = new BlockChisel { BlockId = 256, Code = new AssetLocation("game", "chiseledblock"), Textures = new Dictionary<string, CompositeTexture>(), VertexFlags = new VertexFlags() };
			}
			codes[Blocks[i].Code] = Blocks[i];
		}
		// IClientPlayer can't be proxied: the game's own class with only the camera position filled in.
		player = (EntityPlayer)RuntimeHelpers.GetUninitializedObject(typeof(EntityPlayer));
		player.CameraPos = new Vec3d(0, 0, 0);
		typeof(Entity).GetProperty("Pos").SetValue(player, new EntityPos(512000, 120, 512000));
		player.LocalEyePos = new Vec3d(0, 1.7, 0);
		ClientPlayer cp = (ClientPlayer)RuntimeHelpers.GetUninitializedObject(typeof(ClientPlayer));
		FieldInfo wd = typeof(ClientPlayer).GetField("worlddata", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
		object data = RuntimeHelpers.GetUninitializedObject(wd.FieldType);
		wd.FieldType.GetField("entityplayer", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(data, player);
		wd.FieldType.GetField("gameMode", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(data, EnumGameMode.Creative);
		wd.FieldType.GetField("PlayerUID").SetValue(data, "stand");
		wd.SetValue(cp, data);
		ClientPlayerInventoryManager inv = inventory = new ClientPlayerInventoryManager(new Vintagestory.API.Datastructures.OrderedDictionary<string, InventoryBase>(), cp, (ClientMain)RuntimeHelpers.GetUninitializedObject(typeof(ClientMain)));
		typeof(ClientPlayer).GetField("inventoryMgr", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(cp, inv);

		IClientEventAPI eventApi = Make<IClientEventAPI>((m, a) =>
		{
			if (Hook(ev, m, a))
			{
				return null;
			}
			switch (m.Name)
			{
			case "EnqueueMainThreadTask":
				lock (queue)
				{
					queue.Enqueue((Action)a[0]);
				}
				return null;
			case "RegisterRenderer":
				Renderers.Add((IRenderer)a[0]);
				return null;
			case "UnregisterRenderer":
				Renderers.Remove((IRenderer)a[0]);
				return null;
			}
			return Timers(m, a);
		});
		standardShader = Make<IStandardShaderProgram>((m, a) => null);
		object scissorStack = null;
		IRenderAPI render = Make<IRenderAPI>((m, a) => m.Name switch
		{
			"get_ScissorStack" => scissorStack ??= Activator.CreateInstance(m.ReturnType),
			"get_FrameWidth" => 1280,
			"get_FrameHeight" => 800,
			_ => Render(m, a)
		});
		TextureAtlasPosition tpos = new TextureAtlasPosition { atlasTextureId = 1, x1 = 0.1f, y1 = 0.1f, x2 = 0.2f, y2 = 0.2f };
		ITexPositionSource texSource = Make<ITexPositionSource>((m, a) => m.Name == "get_Item" ? tpos : null);
		ITesselatorAPI tesselator = Make<ITesselatorAPI>((m, a) => m.Name == "GetTextureSource" ? texSource : null);
		List<LoadedTexture> atlasTextures = null;
		IBlockTextureAtlasAPI atlas = Make<IBlockTextureAtlasAPI>((m, a) => m.Name switch
		{
			"get_AtlasTextures" => atlasTextures ??= new List<LoadedTexture> { new LoadedTexture(null) { TextureId = 1, IgnoreUndisposed = true } },
			"get_UnknownTexturePosition" => tpos,
			_ => null
		});
		MeshData cube = CubeMeshUtil.GetCube();
		cube.TextureIds = new int[1] { 1 };
		cube.TextureIndices = new byte[6];
		cube.TextureIndicesCount = 6;
		ITesselatorManager tman = Make<ITesselatorManager>((m, a) => m.Name == "GetDefaultBlockMesh" ? cube : null);
		IWorldChunk chunk = Make<IWorldChunk>((m, a) => null);
		IBlockAccessor ba = Make<IBlockAccessor>((m, a) => m.Name switch
		{
			"GetBlock" => (a[0] is BlockPos p && World != null) ? World.BlockAt(p) : (a[0] is int id) ? blocks[id] : blocks[0],
			"GetBlockEntity" => World?.EntityAt((BlockPos)a[0]),
			"GetChunkAtBlockPos" => chunk,
			"get_MapSizeX" or "get_MapSizeZ" => 1024000,
			"get_MapSizeY" => 2048,
			_ => null
		});
		TreeAttribute config = new TreeAttribute();
		EntityPos spawn = new EntityPos(512000, 120, 512000);
		List<Block> blockList = blocks.ToList();
		IClientWorldAccessor world = Make<IClientWorldAccessor>((m, a) =>
		{
			switch (m.Name)
			{
			case "get_Player":
				return cp;
			case "get_BlockAccessor":
				return ba;
			case "get_Blocks":
				return blockList;
			case "get_Config":
				return config;
			case "get_DefaultSpawnPosition":
				return spawn;
			case "get_SavegameIdentifier":
				return "stand";
			case "HighlightBlocks":
				highlights[(int)a[1]] = (List<BlockPos>)a[2];
				return null;
			case "get_Items":
				return new List<Item>();
			case "SearchBlocks":
				return Array.Empty<Block>();
			case "get_EntityTypes":
				return new List<EntityProperties>();
			case "GetBlock":
				return (a[0] is int id) ? blocks[id] : codes.GetValueOrDefault((AssetLocation)a[0]);
			}
			return Timers(m, a);
		});
		IClientNetworkAPI network = Make<IClientNetworkAPI>((m, a) =>
		{
			if (m.Name == "SendBlockEntityPacket")
			{
				Received((BlockPos)a[0], (byte[])a[2]);
			}
			else if (m.Name == "SendPacketClient")
			{
				Received((Packet_Client)a[0]);
			}
			return null;
		});
		List<GuiDialog> opened = new List<GuiDialog>(), loaded = new List<GuiDialog>();
		WindowBounds window = new WindowBounds();
		TextTextureUtil textTexture = null;
		TextDrawUtil textDraw = new TextDrawUtil();
		IconUtil icons = null;
		// The game's own: a window composed again under the same name disposes of the previous one.
		GuiComposerManager composers = null;
		Dialogs = loaded;
		Opened = opened;
		composerManager = null;
		ICoreClientAPI me = null;
		IGuiAPI gui = Make<IGuiAPI>((m, a) =>
		{
			switch (m.Name)
			{
			case "LoadOrUpdateCairoTexture":
				Cairo.ImageSurface img = (Cairo.ImageSurface)a[0];
				LoadedTexture t = (LoadedTexture)a[2] ?? new LoadedTexture(me);
				t.TextureId = Upload(img, t.TextureId);
				t.Width = img.Width;
				t.Height = img.Height;
				a[2] = t;
				return null;
			case "DeleteTexture":
				GL.DeleteTexture((int)a[0]);
				return null;
			case "get_TextTexture":
				return textTexture ??= new TextTextureUtil(me);
			case "get_Text":
				return textDraw;
			case "LoadCairoTexture":
				return Upload((Cairo.ImageSurface)a[0], 0);
			case "get_WindowBounds":
				return window;
			case "get_Icons":
				return icons ??= new IconUtil(me);
			case "get_LoadedGuis":
				return loaded;
			case "get_OpenedGuis":
				return opened;
			case "RegisterDialog":
				loaded.AddRange((GuiDialog[])a[0]);
				return null;
			case "TriggerDialogOpened":
				opened.Add((GuiDialog)a[0]);
				return null;
			case "TriggerDialogClosed":
				opened.Remove((GuiDialog)a[0]);
				if (((GuiDialog)a[0]).UnregisterOnClose)
				{
					loaded.Remove((GuiDialog)a[0]);
				}
				return null;
			case "CreateCompo":
				((ElementBounds)a[1]).ParentBounds ??= window;
				return (composers ??= composerManager = new GuiComposerManager(me)).Create((string)a[0], (ElementBounds)a[1]);
			}
			return null;
		});
		IInventoryNetworkUtil netUtil = Make<IInventoryNetworkUtil>((m, a) => null);
		IClassRegistryAPI classes = Make<IClassRegistryAPI>((m, a) => m.Name == "CreateInvNetworkUtil" ? netUtil : null);
		bool[] keys = new bool[512];
		IInputAPI input = Make<IInputAPI>((m, a) => Hook(ev, m, a) ? null : m.Name switch
		{
			"get_MouseX" or "get_MouseY" => -1000,
			"get_KeyboardKeyState" or "get_KeyboardKeyStateRaw" => keys,
			"SetHotKeyHandler" => Hang(ev, "hotkey", (Delegate)a[1]),
			_ => null
		});
		IAssetManager assets = Make<IAssetManager>((m, a) => (m.Name is "Get" or "TryGet" && a[0] is AssetLocation loc) ? Asset(loc) : null);
		IShaderAPI shaders = Make<IShaderAPI>((m, a) => null);
		Dictionary<string, object> objectCache = new Dictionary<string, object>();
		Capi = me = Make<ICoreClientAPI>((m, a) => m.Name switch
		{
			"get_Event" => eventApi,
			"get_Network" => network,
			"get_Assets" => assets,
			"get_Shader" => shaders,
			"get_ClassRegistry" => classes,
			"get_ObjectCache" => objectCache,
			"get_IsSinglePlayer" => true,
			"ShowChatMessage" => Say((string)a[0]),
			"get_Render" => render,
			"get_World" => world,
			"get_Gui" => gui,
			"get_Input" => input,
			"get_Logger" => logger,
			"get_Tesselator" => tesselator,
			"get_TesselatorManager" => tman,
			"get_BlockTextureAtlas" => atlas,
			"get_ElapsedMilliseconds" => Now,
			"get_Side" => EnumAppSide.Client,
			_ => null
		});
		// Hands: the chisel first, as a player would hold it.
		foreach ((string name, int slots) in new[] { ("hotbar", 12), ("mouse", 1), ("creative", 1), ("backpack", 16) })
		{
			inv.Inventories[name + "-stand"] = new InventoryGeneric(slots, name, "stand", me);
		}
		ItemChisel chisel = new ItemChisel
		{
			Code = new AssetLocation("game", "chisel-iron"),
			ItemId = 1,
			ToolModes = new SkillItem[7]
		};
		inv.Inventories["hotbar-stand"][0].Itemstack = new ItemStack(chisel);
	}

	/// <summary>Adds or removes an event handler ("add_X", "remove_X").</summary>
	private static bool Hook(Dictionary<string, List<Delegate>> ev, MethodInfo m, object[] a)
	{
		if (m.Name.StartsWith("add_"))
		{
			Hang(ev, m.Name.Substring(4), (Delegate)a[0]);
			return true;
		}
		if (m.Name.StartsWith("remove_"))
		{
			if (ev.TryGetValue(m.Name.Substring(7), out List<Delegate> l))
			{
				l.Remove((Delegate)a[0]);
			}
			return true;
		}
		return false;
	}

	private static object Hang(Dictionary<string, List<Delegate>> ev, string name, Delegate d)
	{
		if (!ev.TryGetValue(name, out List<Delegate> l))
		{
			ev[name] = l = new List<Delegate>();
		}
		l.Add(d);
		return null;
	}

	public static void Fire(string name, params object[] args)
	{
		if (events.TryGetValue(name, out List<Delegate> l))
		{
			foreach (Delegate d in l.ToArray())
			{
				d.DynamicInvoke(args);
			}
		}
	}

	private static object Timers(MethodInfo m, object[] a)
	{
		switch (m.Name)
		{
		case "RegisterCallback":
			callbacks[nextCallback] = (Now + (int)a[1], (Action<float>)a[0]);
			return nextCallback++;
		case "UnregisterCallback":
			callbacks.Remove((long)a[0]);
			return null;
		case "RegisterGameTickListener":
			listeners[nextCallback] = new Listener { Run = (Action<float>)a[0], Every = (int)a.Last(x => x is int && !Equals(x, 0)), Last = Now };
			return nextCallback++;
		case "UnregisterGameTickListener":
			listeners.Remove((long)a[0]);
			return null;
		}
		return null;
	}

	private static object Say(string s)
	{
		lock (Log)
		{
			Log.Add("[chat] " + s);
		}
		return null;
	}

	private static int Upload(Cairo.ImageSurface img, int id)
	{
		if (id == 0)
		{
			id = GL.GenTexture();
			if (WhoMakes)
			{
				Makers[id] = string.Join(" < ", new StackTrace().GetFrames().Select(f => f.GetMethod()).Where(m => m?.DeclaringType != null && m.DeclaringType.Namespace is string ns && ns != "MemoryStand" && !ns.StartsWith("System") && !m.DeclaringType.Name.StartsWith("Proxy") && !m.DeclaringType.Name.StartsWith("generated")).Select(m => m.DeclaringType.Name + "." + m.Name).Take(7));
			}
		}
		img.Flush();
		GL.BindTexture(TextureTarget.Texture2D, id);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, img.Width, img.Height, 0, PixelFormat.Bgra, PixelType.UnsignedByte, img.DataPtr);
		return id;
	}

	/// <summary>Remember who made every texture, to tell whose are left.</summary>
	public static bool WhoMakes;

	public static readonly Dictionary<int, string> Makers = new Dictionary<int, string>();

	public static void TexturesLeft()
	{
		foreach (IGrouping<string, int> g in Makers.Where(m => GL.IsTexture(m.Key)).GroupBy(m => m.Value, m => m.Key).OrderByDescending(g => g.Count()).Take(14))
		{
			Console.WriteLine($"    {g.Count(),5} textures: {g.Key}");
		}
	}

	private static IAsset Asset(AssetLocation loc)
	{
		string p = new[] { "game", "survival", "creative" }.Select(d => Path.Combine(@"D:\Vintage Story\Vintagestory Official\assets", d, loc.Path.Replace('/', '\\'))).FirstOrDefault(File.Exists);
		if (p == null)
		{
			return null;
		}
		byte[] data = File.ReadAllBytes(p);
		return Make<IAsset>((m, a) => m.Name switch
		{
			"get_Data" => data,
			"get_Location" => loc,
			"get_Name" => Path.GetFileName(p),
			"ToText" => System.Text.Encoding.UTF8.GetString(data),
			"IsLoaded" => true,
			_ => null
		});
	}

	// ------------------------------------------------------------------ what the server gets

	private static int serverMouse;

	private static Dictionary<int, int> serverHotbar = new Dictionary<int, int>();

	private static int serverBrush = 1;

	private static void Mix(long v)
	{
		Sent = (Sent ^ (ulong)v) * 1099511628211UL;
	}

	private static void Received(BlockPos pos, byte[] data)
	{
		Packets++;
		Mix(pos.X);
		Mix(pos.Y);
		Mix(pos.Z);
		Mix(BitConverter.ToInt64(data, 0));
		Mix(BitConverter.ToInt64(data, 8));
		World?.Cut(pos, data, serverBrush);
	}

	private static void Received(Packet_Client p)
	{
		Packets++;
		Mix(p.Id);
		switch (p.Id)
		{
		case 10:
			int id = (p.CreateItemstack.Itemstack.StackSize > 0) ? p.CreateItemstack.Itemstack.ItemId : 0;
			Mix(id);
			if (p.CreateItemstack.TargetInventoryId.StartsWith("mouse"))
			{
				serverMouse = id;
			}
			else
			{
				serverHotbar[p.CreateItemstack.TargetSlot] = id;
			}
			break;
		case 27:
			Mix(p.ToolMode.Mode);
			if (serverMouse != 0)
			{
				World?.AddMaterial(p.ToolMode.X, p.ToolMode.Y, p.ToolMode.Z, serverMouse);
			}
			else
			{
				World?.Touch(p.ToolMode.X, p.ToolMode.Y, p.ToolMode.Z);
				serverBrush = 1 << Math.Clamp(p.ToolMode.Mode, 0, 3);
			}
			break;
		case 8:
			serverMouse = 0;
			break;
		case Packet_ClientIdEnum.BlockPlaceOrBreak:
			Packet_ClientBlockPlaceOrBreak b = p.BlockPlaceOrBreak;
			Mix(b.X);
			Mix(b.Y);
			Mix(b.Z);
			Mix(b.BlockType);
			if (b.Mode == 0)
			{
				World?.Break(b.X, b.Y, b.Z);
			}
			else
			{
				World?.Place(b.X, b.Y, b.Z, serverHotbar.GetValueOrDefault(inventory.ActiveHotbarSlotNumber));
			}
			break;
		}
	}

	private static IEnumerable<FieldInfo> AllFields(Type t)
	{
		for (; t != null && t != typeof(object); t = t.BaseType)
		{
			foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
			{
				yield return f;
			}
		}
	}

	/// <summary>Drawing calls the stand has no answer for.</summary>
	public static readonly HashSet<string> Unanswered = new HashSet<string>();

	private static object Render(MethodInfo m, object[] a)
	{
		switch (m.Name)
		{
		case "UploadMesh":
			return Platform.UploadMesh((MeshData)a[0]);
		case "UploadMultiTextureMesh":
			// As RenderAPIBase.UploadMultiTextureMesh.
			MeshData data = (MeshData)a[0];
			return new MultiTextureMeshRef(data.SplitByTextureId().Select(d => Platform.UploadMesh(d)).ToArray(), data.TextureIds);
		case "RenderMesh":
			Platform.RenderMesh((MeshRef)a[0]);
			return null;
		case "RenderMultiTextureMesh":
			foreach (MeshRef r in ((MultiTextureMeshRef)a[0]).meshrefs)
			{
				Platform.RenderMesh(r);
			}
			return null;
		case "GlToggleBlend":
			if ((bool)a[0])
			{
				GL.Enable(EnableCap.Blend);
				GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
			}
			else
			{
				GL.Disable(EnableCap.Blend);
			}
			return null;
		case "GLEnableDepthTest":
			GL.Enable(EnableCap.DepthTest);
			return null;
		case "GLDepthMask":
			GL.DepthMask((bool)a[0]);
			return null;
		case "GlDisableCullFace":
			GL.Disable(EnableCap.CullFace);
			return null;
		case "GlEnableCullFace":
			GL.Enable(EnableCap.CullFace);
			return null;
		case "GLDeleteTexture":
			GL.DeleteTexture((int)a[0]);
			return null;
		case "DeleteMesh":
			((MeshRef)a[0])?.Dispose();
			return null;
		case "BitmapCreateFromPng":
			byte[] png = (byte[])a[0];
			return new BitmapExternal(png, png.Length, logger);
		case "BindTexture2d":
			GL.BindTexture(TextureTarget.Texture2D, (int)a[0]);
			return null;
		case "PreparedStandardShader":
			return standardShader;
		case "get_CurrentProjectionMatrix":
			return Projection;
		case "get_CameraMatrixOriginf":
			return View;
		}
		Unanswered.Add(m.Name);
		return null;
	}

	public static void SetCamera(Vec3d at)
	{
		player.CameraPos = at;
	}

	/// <summary>One turn of the game's main loop: queued tasks and due callbacks.</summary>
	public static void Pump()
	{
		while (true)
		{
			Action a;
			lock (queue)
			{
				if (queue.Count == 0)
				{
					break;
				}
				a = queue.Dequeue();
			}
			a();
		}
		foreach (long id in callbacks.Where(c => c.Value.due <= Now).Select(c => c.Key).ToList())
		{
			Action<float> run = callbacks[id].run;
			callbacks.Remove(id);
			run(0f);
		}
	}

	/// <summary>A frame on the real clock: queued tasks, callbacks, tick listeners, open windows drawn.</summary>
	public static void Frame()
	{
		Pump();
		foreach (KeyValuePair<long, Listener> kv in listeners.ToList())
		{
			Listener l = kv.Value;
			if (Now - l.Last >= l.Every && listeners.ContainsKey(kv.Key))
			{
				float dt = (Now - l.Last) / 1000f;
				l.Last = Now;
				l.Run(dt);
			}
		}
		foreach (GuiDialog d in Opened.ToList())
		{
			if (d.ShouldReceiveRenderEvents())
			{
				d.OnRenderGUI(0.016f);
			}
		}
	}

	public static void Frames(int n)
	{
		for (int i = 0; i < n; i++)
		{
			Frame();
			Thread.Sleep(5);
		}
	}

	public static void FramesUntil(Func<bool> done)
	{
		long t0 = Stopwatch.GetTimestamp();
		while (!done())
		{
			Frame();
			Thread.Sleep(2);
			if (Stopwatch.GetElapsedTime(t0).TotalSeconds > 200)
			{
				throw new TimeoutException();
			}
		}
	}

	/// <summary>Switches between the real clock and the stand's own, which moves only with <see cref="Step"/>.</summary>
	public static void OwnClock(bool on)
	{
		clock = on ? Environment.TickCount64 : -1;
	}

	/// <summary>A game tick of 25 ms on the stand's own clock: queued tasks, callbacks, tick listeners.</summary>
	public static void Step()
	{
		clock += 25;
		Pump();
		foreach (KeyValuePair<long, Listener> kv in listeners.ToList())
		{
			Listener l = kv.Value;
			if (clock - l.Last >= l.Every && listeners.ContainsKey(kv.Key))
			{
				float dt = (clock - l.Last) / 1000f;
				l.Last = clock;
				l.Run(dt);
			}
		}
	}

	/// <summary>Runs the main loop until <paramref name="done"/>; seconds it took.</summary>
	public static double PumpUntil(Func<bool> done, Action eachFrame = null)
	{
		long t0 = Stopwatch.GetTimestamp();
		while (!done())
		{
			Pump();
			eachFrame?.Invoke();
			Thread.Sleep(1);
			if (Stopwatch.GetElapsedTime(t0).TotalSeconds > 300)
			{
				throw new TimeoutException();
			}
		}
		return Stopwatch.GetElapsedTime(t0).TotalSeconds;
	}

	public static void PumpFor(int ms)
	{
		long end = Environment.TickCount64 + ms;
		while (Environment.TickCount64 < end)
		{
			Pump();
			Thread.Sleep(5);
		}
	}

	/// <summary>A shader program of the game's API on a real GL program.</summary>
	public static IShaderProgram MakeShader(string vertex, string fragment)
	{
		int p = GL.CreateProgram();
		foreach ((ShaderType t, string code) in new[] { (ShaderType.VertexShader, vertex), (ShaderType.FragmentShader, fragment) })
		{
			int s = GL.CreateShader(t);
			GL.ShaderSource(s, code.TrimStart('\n', '\r'));
			GL.CompileShader(s);
			GL.GetShader(s, ShaderParameter.CompileStatus, out int ok);
			if (ok == 0)
			{
				throw new Exception(GL.GetShaderInfoLog(s));
			}
			GL.AttachShader(p, s);
			GL.DeleteShader(s);
		}
		GL.LinkProgram(p);
		GL.GetProgram(p, GetProgramParameterName.LinkStatus, out int linked);
		if (linked == 0)
		{
			throw new Exception(GL.GetProgramInfoLog(p));
		}
		return Make<IShaderProgram>((m, a) =>
		{
			switch (m.Name)
			{
			case "get_ProgramId":
				return p;
			case "Use":
				GL.UseProgram(p);
				break;
			case "Stop":
				GL.UseProgram(0);
				break;
			case "HasUniform":
				return GL.GetUniformLocation(p, (string)a[0]) >= 0;
			case "UniformMatrix":
				GL.UniformMatrix4(GL.GetUniformLocation(p, (string)a[0]), 1, false, (float[])a[1]);
				break;
			case "Uniform":
				int loc = GL.GetUniformLocation(p, (string)a[0]);
				if (a[1] is float f && a.Length == 2)
				{
					GL.Uniform1(loc, f);
				}
				else if (a[1] is int i && a.Length == 2)
				{
					GL.Uniform1(loc, i);
				}
				else if (a[1] is Vec3f v)
				{
					GL.Uniform3(loc, v.X, v.Y, v.Z);
				}
				else
				{
					throw new NotImplementedException("Uniform " + a[0]);
				}
				break;
			}
			return null;
		});
	}
}
