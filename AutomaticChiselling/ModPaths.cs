using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Vintagestory.API.Config;

namespace AutomaticChiselling;

public static class ModPaths
{
	private static string _root;

	private const string DefaultsMarker = ".defaults_installed";

	public static string Root
	{
		get
		{
			if (_root == null)
			{
				_root = Path.Combine(GamePaths.DataPath, "autochisel");
				EnsureDirectories();
			}
			return _root;
		}
	}

	public static string Models => Path.Combine(Root, "models");

	public static string Scripts => Path.Combine(Root, "scripts");

	/// <summary>Generators downloaded from the catalog: kept apart, see <see cref="ScriptLoader"/>.</summary>
	public static string CatalogScripts => Path.Combine(Scripts, "Catalog");

	public static string Progress => Path.Combine(Root, "progress");

	public static string MeshImports => Path.Combine(Root, "mesh_imports");

	private static string LegacyObjImports => Path.Combine(Root, "obj_imports");

	public static string MappingsFile => Path.Combine(Root, "material_mappings.json");

	public static string LegacyWorldEdit => Path.Combine(GamePaths.DataPath, "worldedit");

	/// <summary>Where the game's WorldEdit exports and imports schematics (.json).</summary>
	public static string WorldEdit => Path.Combine(GamePaths.DataPath, "WorldEdit");

	/// <summary>Schematica's folder (same .json format).</summary>
	public static string Schematics => Path.Combine(GamePaths.DataPath, "Schematics");

	/// <summary>Material palettes (Chisel Wizard format), editable by the player.</summary>
	public static string PalettesFile => Path.Combine(Root, "palettes.json");

	/// <summary>Per-model material rules: disabled materials and material replacements.</summary>
	public static string MaterialRulesFile => Path.Combine(Root, "material_rules.json");

	/// <summary>All .json schematics from the WorldEdit and Schematics folders, newest first.</summary>
	public static string[] GetAllSchematicFiles()
	{
		List<string> list = new List<string>();
		foreach (string dir in new string[2] { WorldEdit, Schematics })
		{
			try
			{
				if (Directory.Exists(dir))
				{
					list.AddRange(Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories));
				}
			}
			catch
			{
			}
		}
		list.Sort((string a, string b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
		return list.ToArray();
	}

	private static void EnsureDirectories()
	{
		Directory.CreateDirectory(Models);
		Directory.CreateDirectory(Scripts);
		Directory.CreateDirectory(Progress);
		try
		{
			if (Directory.Exists(LegacyObjImports) && !Directory.Exists(MeshImports))
			{
				Directory.Move(LegacyObjImports, MeshImports);
			}
		}
		catch
		{
		}
		Directory.CreateDirectory(MeshImports);
		string path = Path.Combine(Scripts, "README.txt");
		try
		{
			File.WriteAllText(path, "AutoChisel Script Generators\n=============================\n\nDrop a .cs file into this folder and the mod will pick it up automatically\nthe next time you open the Model Browser (press Shift+Z in-game). No game restart\nis needed — just re-open the browser to reload user scripts.\n\nAll .cs files in THIS folder are compiled together into ONE assembly, so you\ncan split a library across multiple files and reference types between them.\n\nIf a script has syntax errors the mod falls back to per-file compilation so\nthat one broken file doesn't hide the rest. See client-main.log for compile\nerrors.\n\n\nINSTRUCTIONS FOR AN AI THAT WRITES A GENERATOR\n----------------------------------------------\nUse only what is described here or seen in a bundled script, do not guess\nother members. The interface to implement:\n\n  string Name { get; }                   // required, stable id in English\n  string Description { get; }            // required\n  ShapeParameter[] Parameters { get; }   // required\n  GeneratedShape Generate(Dictionary<string, object> parameters);   // required\n  string DisplayName => Name;            // optional, translated title\n  string AssetFolderName => null;        // optional, see ASSET FOLDERS\n  void PrepareOnMainThread(ICoreClientAPI capi,\n      Dictionary<string, object> parameters)   // optional: the only place that\n                                         // may read the game (ItemPicker);\n                                         // needs using Vintagestory.API.Client\n\nMatch the detail to the request. For simple shapes this README is enough.\n\nIf the player asks for a HOUSE or another BUILDING, do not start writing at\nonce. First ask the player to send one of the ready generators from this same\nfolder as a reference, and say which file you need:\n\n  StalinkaGenerator.cs            brick house: facade decor, flats, stairs\n  KhrushchevkaPanelGenerator.cs   panel house: balconies, flats, stairs\n  JapaneseHouse.cs                Japanese house (a long file)\n\nUse it as a guide to structure, level of detail and proportions: how floors,\nrooms, windows, stairs and the roof are put together, and how the size limits\nare checked. Write your own class with your own file, class and Name. If the\nplayer can't send a file, go on with this README alone.\n\nIn the same way ask for a ready script when the player wants something close to\nit: FlightStairs.cs, SpiralStairs.cs, Fence.cs, WoodFurniture.cs, Sofa.cs,\nTable.cs, Lamp.cs, Chandelier.cs, StreetLamp.cs, Fountain.cs, Bonsai.cs.\n\nScale: 1 block = 16 voxels. A player is a bit under 2 blocks tall, so make\ndoorways at least 1 block wide and 2 blocks high, and rooms 2.5 blocks or more\nin height. Rooms are kept exactly as you draw them: draw walls, floors and the\nroof, and leave the inside empty.\n\nPut every helper class and enum INSIDE your generator class: all scripts are\ncompiled together, and two files with a type of the same name do not compile.\n\n\nCOORDINATE SYSTEM\n-----------------\n  X → east/west (width)\n  Y → UP (height)\n  Z → north/south (depth)\n\nIndex voxels as Voxels[x, y, z]. In-game, the model rises along Y.\n\n\nPARAMETER TYPES\n---------------\n  Slider     integer, shown with [- value +] buttons.\n             Fields: Default (int), Min, Max.\n\n  Checkbox   boolean on/off, shown as [ON]/[OFF].\n             Fields: Default (true/false).\n\n  TextInput  free-text string, shown as an editable box.\n             Fields: Default (string), MaxLength, Placeholder.\n             For a FRACTIONAL NUMBER also set Step (above 0): the box gets\n             - and + buttons. Further fields: NumMin, NumMax and\n             StepGrows (bool, bigger steps for bigger values). The value is\n             still a string and may be typed as \"1,5\" or \"1.5\":\n\n  new ShapeParameter { Id = \"scale\", Label = \"Scale\", Default = \"1\",\n      Type = ParameterType.TextInput, MaxLength = 6,\n      Step = 0.5, NumMin = 0.5, NumMax = 20 }\n\n  double k;\n  if (!double.TryParse(p.GetString(\"scale\", \"1\").Replace(',', '.'),\n          System.Globalization.NumberStyles.Float,\n          System.Globalization.CultureInfo.InvariantCulture, out k)) k = 1;\n  k = System.Math.Max(0.5, System.Math.Min(20, k));\n\n  Dropdown   choose one of DropdownValues[].\n             Fields: Default (string matching one of DropdownValues),\n                     DropdownValues (string[]), DropdownLabels (optional shown\n                     texts, see TRANSLATION).\n\n  ItemPicker a block or item chosen by typing its name (search list with icons).\n             Value: \"block:domain:path\" or \"item:domain:path\", plus \"|{attributes json}\"\n             for creative stacks with attributes (clutter type...), or the text typed when\n             nothing matched. In PrepareOnMainThread use\n             CollectiblePickerPopup.ResolveStack(capi.World, value) to get the ItemStack\n             (or .Resolve(...) for just the Block/Item).\n\nInside Generate(), read parameters with the helpers:\n  int    i = p.GetInt(\"id\",    fallback);\n  bool   b = p.GetBool(\"id\",   fallback);\n  string s = p.GetString(\"id\", fallback);\n\n\nRETURN VALUE\n------------\nGenerate() returns a GeneratedShape with:\n  Voxels[x,y,z]  — 0 means EMPTY, 1..255 is a palette index\n  Palette[i]     — byte[4] = { R, G, B, A } for palette entry i\n\nShortcuts:\n  GeneratedShape.Mono(bool[,,])       single color, defaults to light gray\n  GeneratedShape.Mono(bool[,,], r,g,b) single color with your RGB\n  GeneratedShape.Empty(sx, sy, sz)     blank canvas to fill manually\n\nIf you paint voxels with different palette indices and supply Palette entries\nfor them, the generated model is treated as multi-color end-to-end: the Model\nBrowser will show the palette, and Material Mapping lets the player assign a\ndifferent block to each color.\n\nOptional fields of GeneratedShape:\n  Materials      Dictionary<byte, string>: a block code for a palette index, so\n                 the player does not have to assign it. Set it only when the\n                 player named the blocks; use the full code:\n                   shape.Materials = new Dictionary<byte, string>\n                       { { 1, \"game:rock-granite\" } };\n  BlockAligned   true keeps the model on the 16-voxel block grid you drew it on.\n                 Otherwise empty margins around the model are cut off. Use it\n                 when parts must line up with whole blocks of the world.\n\n\nASSET FOLDERS\n-------------\nGenerators that need to read user-supplied files (images, configs, etc.)\ncan declare a custom subfolder under autochisel/ via the optional\nAssetFolderName property. The folder is auto-created when the generator\nloads, so the player sees an empty folder ready for drops.\n\nInside Generate(), use GeneratorAssets to find files:\n\n  string folder = GeneratorAssets.FolderPath(\"images\");        // absolute path\n  string[] pngs = GeneratorAssets.ListFiles(\"images\", \"*.png\"); // list contents\n\nExample (image → voxel converter):\n\n  using System.Collections.Generic;\n  using System.IO;\n  using AutomaticChiselling;\n\n  public class ImageVoxelizer : IShapeGenerator\n  {\n      public string Name => \"Image\";\n      public string Description => \"Drop a PNG/JPG into autochisel/images/, then pick it here\";\n      public string AssetFolderName => \"images\";\n\n      public ShapeParameter[] Parameters\n      {\n          get\n          {\n              var files = GeneratorAssets.ListFiles(\"images\", \"*.png\");\n              var names = new string[System.Math.Max(1, files.Length)];\n              if (files.Length == 0) names[0] = \"(no files)\";\n              else for (int i = 0; i < files.Length; i++) names[i] = Path.GetFileName(files[i]);\n              return new[] {\n                  new ShapeParameter { Id = \"file\", Label = \"Image\",\n                      Default = names[0], Type = ParameterType.Dropdown,\n                      DropdownValues = names },\n                  new ShapeParameter { Id = \"depth\", Label = \"Depth\",\n                      Default = 1, Min = 1, Max = 32 }\n              };\n          }\n      }\n\n      public GeneratedShape Generate(Dictionary<string, object> p)\n      {\n          // Read p.GetString(\"file\", ...) → load image → voxelize → return shape\n          return GeneratedShape.Empty(1, 1, 1);\n      }\n  }\n\n\nTRANSLATION (ENGLISH / RUSSIAN)\n------------------------------\nLang.L(english, russian) returns the text for the language chosen in the\nmod settings. Use it for DisplayName, Description, Label and Placeholder.\nKeep Name and parameter Ids in English: they identify the generator in\nsaved chisel progress.\n\n  public string Name => \"Tower\";                       // stable id\n  public string DisplayName => Lang.L(\"Tower\", \"Башня\");  // shown in the UI\n  Label = Lang.L(\"Height\", \"Высота\")\n\nFor dropdowns keep DropdownValues in English (Generate() compares them)\nand put the shown text in DropdownLabels:\n\n  DropdownValues = new[] { \"Round\", \"Square\" },\n  DropdownLabels = Lang.L(new[] { \"Round\", \"Square\" }, new[] { \"Круглая\", \"Квадратная\" })\n\n\nSIZE LIMITS\n-----------\nThe player's \"Max voxels\" setting (300,000 solid voxels unless changed) limits\nevery generated model. The mod checks the result itself, but only after the\nshape is built. Check earlier, before the heavy work:\n\n  GeneratorTools.CheckVoxelBudget(count)   stops with a readable message when\n                 count (long, solid voxels, an estimate is fine) is over it.\n  GeneratorTools.CountRows(x0, y0, x1, y1, rows)   counts the voxels FillRows\n                 would fill with the same arguments, without building them.\n  GeneratorTools.CheckMemory(cells)   stops when a model of about this many\n                 non-empty 16x16x16 cells does not fit into the free memory.\n                 Call it when the player can choose sizes of hundreds of blocks.\n\nChoose defaults that stay under 300,000 voxels, if the shape allows it.\n\n\nBUNDLED GENERATORS\n------------------\nThe mod installs its own generators here and updates them with new mod\nversions, unless you edited the file. To keep your own variant, save it\nunder another file name and class name. A bundled generator you delete is\nnot reinstalled.\n\n\nSHARING IN THE CATALOG\n----------------------\nA generator of your own has a share icon (an arrow pointing up) in the row of the\nfloppy disk, above its settings. The catalog takes one .cs file that works\nwithout other scripts and uses only calculations, collections, text and the API\ndescribed here: no files (System.IO, asset folders), no network, no game API\n(PrepareOnMainThread).\n\n\nBIG MODELS (MORE THAN 256 VOXELS PER SIDE)\n------------------------------------------\nThe format has no size limit (the voxel setting and the memory do, see SIZE\nLIMITS). Models are saved in the mod's compact .chisel format\n(the Converter tab writes a plain .vox from it). For very large shapes you do not\nneed one giant array: build the model from pieces, or paint it sparsely.\n\n  var shape = GeneratedShape.Sparse();             // no fixed canvas\n  shape.Palette[1] = new byte[] { 200, 200, 200, 255 };\n  shape.Set(x, y, z, 1);                            // any coordinate, negative too\n  shape.FillBox(0, 0, 0, 600, 4, 600, 1);           // min inclusive, max exclusive\n  shape.AddPart(new byte[256, 256, 256], 512, 0, 0);  // dense piece at an offset\n\nFor really big solid shapes say which stretches of every row are solid; this runs\non all cores and the inside of the model takes no memory:\n\n  shape.FillRows(x0, y0, x1, y1, (x, y, row) =>     // max exclusive\n  {\n      row.Add(0, 5000, 1);                          // z from 0 to 4999, colour 1\n      row.Add(100, 200, 0);                         // colour 0 cuts a hole\n  });\n\nThe function is called from several threads at once and in any order: it may only\nread shared data, never change it.\n\nThese combine with the classic Voxels canvas. Later layers win: Voxels,\nthen parts in the order added, then Set()/FillBox(). Memory is only used\nwhere voxels exist.\n\nSlider parameters without an explicit Max allow values up to 16384\n(1024 blocks).\nGenerate() runs on a background thread: do not touch the game API from it.\n\n\nEXAMPLES\n========\n\n--- 1. Simple mono-color cube ---\n\nusing System.Collections.Generic;\nusing AutomaticChiselling;\n\npublic class MyCube : IShapeGenerator\n{\n    public string Name => \"My Cube\";\n    public string Description => \"A solid cube\";\n    public ShapeParameter[] Parameters => new[] {\n        new ShapeParameter { Id = \"size\", Label = \"Size\", Default = 16, Min = 4, Max = 128 }\n    };\n\n    public GeneratedShape Generate(Dictionary<string, object> p)\n    {\n        int s = p.GetInt(\"size\", 16);\n        var v = new bool[s, s, s];\n        for (int x = 0; x < s; x++)\n            for (int y = 0; y < s; y++)\n                for (int z = 0; z < s; z++)\n                    v[x, y, z] = true;\n        return GeneratedShape.Mono(v);\n    }\n}\n\n\n--- 2. Hollow option (Checkbox) + Dropdown ---\n\nusing System.Collections.Generic;\nusing AutomaticChiselling;\n\npublic class MyBox : IShapeGenerator\n{\n    public string Name => \"My Box\";\n    public string Description => \"Box with optional hollow and style\";\n    public ShapeParameter[] Parameters => new[] {\n        new ShapeParameter { Id = \"size\",   Label = \"Size\",   Default = 24, Min = 4, Max = 96 },\n        new ShapeParameter { Id = \"hollow\", Label = \"Hollow\", Default = true,\n                             Type = ParameterType.Checkbox },\n        new ShapeParameter { Id = \"style\",  Label = \"Style\",  Default = \"rounded\",\n                             Type = ParameterType.Dropdown,\n                             DropdownValues = new[] { \"sharp\", \"rounded\" } }\n    };\n\n    public GeneratedShape Generate(Dictionary<string, object> p)\n    {\n        int s = p.GetInt(\"size\", 24);\n        bool hollow = p.GetBool(\"hollow\", true);\n        string style = p.GetString(\"style\", \"rounded\");\n\n        var v = new bool[s, s, s];\n        for (int x = 0; x < s; x++)\n            for (int y = 0; y < s; y++)\n                for (int z = 0; z < s; z++)\n                {\n                    bool solid = true;\n                    if (hollow && x > 0 && x < s-1 && y > 0 && y < s-1 && z > 0 && z < s-1)\n                        solid = false;\n                    if (style == \"rounded\" && (x + y + z == 0 || (x == s-1 && y == s-1 && z == s-1)))\n                        solid = false;\n                    if (solid) v[x, y, z] = true;\n                }\n        return GeneratedShape.Mono(v);\n    }\n}\n\n\n--- 3. Multi-color shape (custom palette) ---\n\nusing System.Collections.Generic;\nusing AutomaticChiselling;\n\npublic class Flag : IShapeGenerator\n{\n    public string Name => \"Flag\";\n    public string Description => \"Three-color stripes\";\n    public ShapeParameter[] Parameters => new[] {\n        new ShapeParameter { Id = \"w\", Label = \"Width\",  Default = 30, Min = 3, Max = 150 },\n        new ShapeParameter { Id = \"h\", Label = \"Height\", Default = 20, Min = 3, Max = 100 }\n    };\n\n    public GeneratedShape Generate(Dictionary<string, object> p)\n    {\n        int w = p.GetInt(\"w\", 30);\n        int h = p.GetInt(\"h\", 20);\n        int d = 2;\n\n        var shape = GeneratedShape.Empty(w, h, d);\n        shape.Palette[1] = new byte[] { 255,  50,  50, 255 }; // red\n        shape.Palette[2] = new byte[] { 255, 255, 255, 255 }; // white\n        shape.Palette[3] = new byte[] {  50,  80, 255, 255 }; // blue\n\n        int stripe = h / 3;\n        for (int x = 0; x < w; x++)\n            for (int y = 0; y < h; y++)\n                for (int z = 0; z < d; z++)\n                {\n                    byte idx = (y < stripe) ? (byte)1 : (y < 2*stripe) ? (byte)2 : (byte)3;\n                    shape.Voxels[x, y, z] = idx;\n                }\n        return shape;\n    }\n}\n\n\n--- 4. Text-driven shape (TextInput) ---\n\nusing System.Collections.Generic;\nusing AutomaticChiselling;\n\npublic class NameTower : IShapeGenerator\n{\n    public string Name => \"Name Tower\";\n    public string Description => \"Tower whose height scales with the inscription length\";\n    public ShapeParameter[] Parameters => new[] {\n        new ShapeParameter { Id = \"width\", Label = \"Width\", Default = 4, Min = 2, Max = 16 },\n        new ShapeParameter { Id = \"inscription\", Label = \"Inscription\",\n                             Default = \"hello\", Type = ParameterType.TextInput,\n                             MaxLength = 32, Placeholder = \"any text\" }\n    };\n\n    public GeneratedShape Generate(Dictionary<string, object> p)\n    {\n        int w = p.GetInt(\"width\", 4);\n        string text = p.GetString(\"inscription\", \"hello\");\n\n        // 2 voxels of height per character, clamp to avoid zero / huge results\n        int h = System.Math.Max(2, System.Math.Min(text.Length * 2, 128));\n\n        var v = new bool[w, h, w];\n        for (int x = 0; x < w; x++)\n            for (int y = 0; y < h; y++)\n                for (int z = 0; z < w; z++)\n                    v[x, y, z] = true;\n        return GeneratedShape.Mono(v);\n    }\n}\n\n\nTIPS\n----\n- If Generate() throws, the text of the exception is shown in the generator\n  window in place of the preview. For settings that can't work together throw\n  new System.InvalidOperationException(Lang.L(\"what to change\", \"что изменить\")).\n- A script that does not compile is missing from the list: the errors are in\n  client-main.log, lines with [AutoChisel]. Send them to the AI to fix.\n- Generation, preview and saving run in the background, so big shapes no\n  longer freeze the game. Very large models still take long to chisel.\n- The folder is scanned once per browser open. If you're iterating on a\n  script, close the browser (Shift+Z) and reopen it to reload.\n");
		}
		catch
		{
		}
		InstallDefaultAssets();
	}

	private const string ScriptResourcePrefix = "AutoChisel.DefaultScripts.";

	private const string ScriptManifestName = ".defaults_manifest";

	/// <summary>Scripts that the first installer (single marker file) shipped.</summary>
	private static readonly HashSet<string> LegacyDefaultScriptNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Column.cs", "QRGenerator.cs", "TextGenerator.cs" };

	/// <summary>
	/// SHA-256 of earlier, unmodified versions of the bundled generators. A file in the scripts
	/// folder with one of these hashes was never edited by the player and may be updated.
	/// </summary>
	private static readonly HashSet<string> KnownOldDefaultHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"EDC910B92613F5A919AA56AC76B6C45A513EE70FEE5E1E9345B42A1335001328", // Column.cs (original)
		"6E2D6C119F6B2E2BFD34242141848409B37C9D50DAE2EC76C6D729806274EC55", // Column.cs (height 1024)
		"44CA935978ABD632E6CB077734D5005B08AE32B00D5A1AC291EB3B5DC260D1CF", // QRGenerator.cs
		"334C53E0CB51881301E8C4FAC25E330DBAE5448B9648C9505B6E428F98F7DD77", // TextGenerator.cs
		"709353F228CEE4BCF4681F7B930D5EF31C369CF508BF2A394E16247C80AEA284", // StepLadder.cs
		"9C84BD718B848E89B266E1709B9863E5734E34994E1A79C96C98598D0408F23D", // Sticker.cs
		"42FAD78C007519660C94847EAE84DD8CE8FE0BED2B91B6D49E02AE4C8529AEDA", // PyramidGenerator.cs
		"E5E4F6587395B57012E02E851E180FAF1498366A49E26FF708EB530AE40FBFEA", // Arch.cs
		"6E82AA0A8D8F6ECD61A284CE4032D4C8204CE56974C94BF70C5DF08A26E2D21E", // Cone.cs
		"817B7DF6B758CBD59D361B86531E54E14E3EDF6F007ECE78E8461BC4498E007E", // Cube.cs
		"71B92E617C48575AC7112BF3C492B2EA4547AEEED9A92D1FA2471EA2F42EDA09", // Cylinder.cs
		"9892B576D5F0C3E660F986115CE381381127D46EE561108FA97B10149000AF79", // Dome.cs
		"31AA1482FDEEEA36F8F8AD6BCB7928FB898743D5D0768E285D7F6DB74AE650C8", // Roof.cs
		"26C328BB61ECC783962BC30DB546E6023D6AD680ED9DBB47951B7981B4C6416F", // Sphere.cs
		"A9FCE3D76977B23BE10927521A819F4C810016C8C936C7328F7C79F0AA33E43E", // Tunnel.cs
		"52B30C7A919DA04DC3BE0C4F35BAF3CDE804BF93059D2336D832DB9AECDE1254", // Wall.cs
		// Sizes capped at 4096 voxels.
		"BF4F0129E29F79BD8556190C9055C9E5563B7E977CE2617422D3BCCCBA9555BE", // Arch.cs
		"C28CB3CF2D3AF7C89D3442F4FCF2091B75142675A78B8EDEA1F72EC17A0FC9C0", // Column.cs
		"8238DC9AB5F16C76B87CA2BB0B02C8368E77809E0ED76FE31701043D8EDCC4D2", // Cone.cs
		"0BA48917C253EAD9902E80867364CD68D146C011BC5C46CA56DF01A849CEB18A", // Cube.cs
		"2D8C5E8898C37540CE2E93790075DCDD49B778816BEC4BB56E4CEF8B824B1E10", // Cylinder.cs
		"986F25426A6C3D0522B3EC70919012D17A535272A82CD4A69C37CBD7CBCFC4CD", // PyramidGenerator.cs
		"83F38F0F5B40B32983DFB40997A0169DD936ACDA71A0596D75A1F4EEFF7CF46D", // Roof.cs
		"781EAA08DF2ED07C00297A2DB18FB619BAB64230DDCEFD19DAF275341DFD9B08", // StepLadder.cs
		"74A7C803BFBECDB596580BC48659EF9A80CC6F63615A8872CBD1CBD006F3AA40", // Sticker.cs
		"686A56D728E49E30E3C6183928AC4D8B88B357BDFD6924B280FD8A91393248E3", // Tunnel.cs
		"178FC639537542CA0CEC201B5E969498E7E1630C84981F6DE2AF0113205BAC8E", // StatuePose.cs
		"84158D033C509CBDB85433EBC1B235788175DD7FA7276155A292A5754D0F6FC6", // Wall.cs
		"5457E02C14A44D67C0CC2035AAD093558B631CAE5F29B43B617E81661EED732B", // KhrushchevkaPanelGenerator.cs (before it was bundled)
		"0051813FA4DD5EC6608F799F0D7E0C55CFBD5087064DC15C3DF7D12713ED9872"  // StalinkaGenerator.cs (before it was bundled)
	};

	private static HashSet<string> installedScripts;

	/// <summary>The script came with the mod (now or in an earlier version), edited or not.</summary>
	public static bool IsBundledScript(string file)
	{
		if (installedScripts == null)
		{
			HashSet<string> names = new HashSet<string>(LegacyDefaultScriptNames, StringComparer.OrdinalIgnoreCase);
			foreach (string r in typeof(ModPaths).Assembly.GetManifestResourceNames())
			{
				if (r.StartsWith(ScriptResourcePrefix, StringComparison.Ordinal))
				{
					names.Add(r.Substring(ScriptResourcePrefix.Length));
				}
			}
			try
			{
				string manifest = Path.Combine(Scripts, ScriptManifestName);
				if (File.Exists(manifest))
				{
					names.UnionWith(File.ReadAllLines(manifest).Select(l => l.Split('|')[0]));
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
			}
			installedScripts = names;
		}
		return installedScripts.Contains(Path.GetFileName(file));
	}

	private static string Sha256(byte[] data)
	{
		using SHA256 sHA = SHA256.Create();
		return BitConverter.ToString(sHA.ComputeHash(data)).Replace("-", "");
	}

	/// <summary>
	/// Installs and updates the bundled generator scripts in autochisel/scripts/:
	///  - new defaults are installed;
	///  - a default the player never edited (hash matches what we installed or an older
	///    shipped version) is updated to the bundled one;
	///  - a default the player edited is left alone;
	///  - a default the player deleted is not brought back.
	/// Unedited old copies under another file name (e.g. "Cube (1).cs") would clash with the
	/// bundled class, so they are renamed to *.old instead of being compiled.
	/// </summary>
	private static void InstallDefaultScripts()
	{
		installedScripts = null;
		Assembly assembly = typeof(ModPaths).Assembly;
		string manifestPath = Path.Combine(Scripts, ScriptManifestName);
		Dictionary<string, string> manifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			if (File.Exists(manifestPath))
			{
				foreach (string line in File.ReadAllLines(manifestPath))
				{
					int num = line.IndexOf('|');
					if (num > 0)
					{
						manifest[line.Substring(0, num)] = line.Substring(num + 1).Trim();
					}
				}
			}
		}
		catch
		{
		}
		bool legacyInstalled = File.Exists(Path.Combine(Root, ".defaults_installed"));
		HashSet<string> bundledHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> bundledNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string resourceName in assembly.GetManifestResourceNames())
		{
			if (!resourceName.StartsWith(ScriptResourcePrefix, StringComparison.Ordinal) || !resourceName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			string fileName = resourceName.Substring(ScriptResourcePrefix.Length);
			try
			{
				byte[] bundled;
				using (Stream stream = assembly.GetManifestResourceStream(resourceName))
				{
					if (stream == null)
					{
						continue;
					}
					using MemoryStream memoryStream = new MemoryStream();
					stream.CopyTo(memoryStream);
					bundled = memoryStream.ToArray();
				}
				string bundledHash = Sha256(bundled);
				bundledHashes.Add(bundledHash);
				bundledNames.Add(fileName);
				string path = Path.Combine(Scripts, fileName);
				if (File.Exists(path))
				{
					string text = Sha256(File.ReadAllBytes(path));
					if (string.Equals(text, bundledHash, StringComparison.OrdinalIgnoreCase))
					{
						manifest[fileName] = bundledHash;
					}
					else if ((manifest.TryGetValue(fileName, out var value) && string.Equals(value, text, StringComparison.OrdinalIgnoreCase)) || KnownOldDefaultHashes.Contains(text))
					{
						File.WriteAllBytes(path, bundled);
						manifest[fileName] = bundledHash;
					}
				}
				else if (!manifest.ContainsKey(fileName) && !(legacyInstalled && LegacyDefaultScriptNames.Contains(fileName)))
				{
					File.WriteAllBytes(path, bundled);
					manifest[fileName] = bundledHash;
				}
			}
			catch
			{
			}
		}
		try
		{
			foreach (string file in Directory.GetFiles(Scripts, "*.cs"))
			{
				string fileName2 = Path.GetFileName(file);
				if (bundledNames.Contains(fileName2))
				{
					continue;
				}
				string text2 = Sha256(File.ReadAllBytes(file));
				// Scripts that are no longer bundled (e.g. ImagePixelArt.cs) are left for the player to delete.
				if (KnownOldDefaultHashes.Contains(text2) || bundledHashes.Contains(text2))
				{
					string text3 = file + ".old";
					if (File.Exists(text3))
					{
						File.Delete(text3);
					}
					File.Move(file, text3);
				}
			}
		}
		catch
		{
		}
		try
		{
			List<string> list = new List<string>();
			foreach (KeyValuePair<string, string> item in manifest)
			{
				list.Add(item.Key + "|" + item.Value);
			}
			list.Sort(StringComparer.OrdinalIgnoreCase);
			File.WriteAllLines(manifestPath, list);
		}
		catch
		{
		}
	}

	private static void InstallDefaultAssets()
	{
		try
		{
			InstallDefaultScripts();
		}
		catch
		{
		}
		try
		{
			string path = Path.Combine(Root, ".defaults_installed");
			if (File.Exists(path))
			{
				return;
			}
			string text = Path.Combine(Root, "images");
			Directory.CreateDirectory(text);
			(string, string)[] array = new(string, string)[2]
			{
				("AutoChisel.DefaultAssets.AutoChisel.vox", Path.Combine(Models, "AutoChisel.vox")),
				("AutoChisel.DefaultAssets.AutoChisel.png", Path.Combine(text, "AutoChisel.png"))
			};
			Assembly assembly = typeof(ModPaths).Assembly;
			(string, string)[] array2 = array;
			for (int i = 0; i < array2.Length; i++)
			{
				var (name, path2) = array2[i];
				if (File.Exists(path2))
				{
					continue;
				}
				using Stream stream = assembly.GetManifestResourceStream(name);
				if (stream != null)
				{
					using FileStream destination = File.Create(path2);
					stream.CopyTo(destination);
				}
			}
			File.WriteAllText(path, "AutoChisel extracted its bundled default scripts / model / image here once.\r\nDelete this file to have any missing defaults re-installed on next launch.\r\n");
		}
		catch
		{
		}
	}

	/// <summary>All model files (compact .chisel, older .acm and .vox), one per model name. See <see cref="ModelFiles"/>.</summary>
	public static string[] GetAllVoxFiles()
	{
		return ModelFiles.GetAll();
	}
}
