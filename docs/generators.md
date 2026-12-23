# Writing generators

A generator is a C# file that builds a model from a few settings: a house from its number of floors, a fence from its length, text from a line you type. The **Generators** tab lists every generator, shows its settings as sliders, switches and lists, draws a live 3D preview and saves the result as a `.chisel` model you can chisel.

The mod ships with about thirty generators (houses, furniture, stairs, lamps, a fountain, a bonsai, text, QR codes and simple shapes). You can change them or add your own. You don't have to write code yourself: see [Let an AI write it](#let-an-ai-write-it).

![Generators tab](images/en/gen-japanese-house.png)

## Where the files are

`%APPDATA%\VintagestoryData\autochisel\scripts\` (on Linux and macOS: `VintagestoryData/autochisel/scripts/` in the game's data folder). The 📁 button in the browser opens it.

- Every `.cs` file in this folder is compiled when the browser opens (Shift+Z). No game restart is needed: close the browser and open it again.
- All files are compiled together into one assembly, so a library can be split over several files. If that fails, the mod compiles each file alone, so one broken file doesn't hide the rest.
- A file that does not compile is missing from the list. The errors are in `client-main.log`, lines with `[AutoChisel]`.
- The bundled generators are installed into this folder and updated with new mod versions, unless you edited the file. To keep your own variant, save it under another file name and class name. A bundled generator you delete is not reinstalled.
- A `README.txt` in the folder repeats this page in short form; it is meant to be attached to an AI chat.

## Let an AI write it

1. In the Generators tab pick **Your own generator** (the first entry).
2. Click **Open scripts folder** and attach `README.txt` to a chat with Claude, ChatGPT or Gemini.
3. Click **Copy AI prompt**, paste it into the chat and describe the shape you want.
4. Save the `.cs` file the AI returns into the scripts folder and open the browser again.

For a house or another building the prompt asks the AI to request one of the bundled building generators first (`StalinkaGenerator.cs`, `KhrushchevkaPanelGenerator.cs`, `JapaneseHouse.cs`) and use it as a model of structure and detail.

## The interface

```csharp
using System.Collections.Generic;
using AutomaticChiselling;

public interface IShapeGenerator
{
    string Name { get; }                  // required: stable id in English, saved with chisel progress
    string Description { get; }           // required
    ShapeParameter[] Parameters { get; }  // required
    GeneratedShape Generate(Dictionary<string, object> parameters);  // required

    string DisplayName => Name;           // optional: the title shown, may be translated
    string AssetFolderName => null;       // optional: a folder of the player's files, see below
    void PrepareOnMainThread(ICoreClientAPI capi, Dictionary<string, object> parameters) { }  // optional
}
```

- `Generate()` runs on a background thread: never touch the game from it. `PrepareOnMainThread` runs on the game's thread just before and is the only place that may read the game (for example to resolve an item picked with `ItemPicker`); it needs `using Vintagestory.API.Client;`.
- A script can use the mod's types (`AutomaticChiselling`) and the .NET libraries. Use only members described here or seen in a bundled script.
- Put every helper class and enum **inside** your generator class: all scripts are compiled together, and two files with a type of the same name do not compile.

## Coordinates and scale

- **X** east–west (width), **Y** up (height), **Z** north–south (depth). Voxels are indexed `Voxels[x, y, z]`.
- 1 block = 16 voxels. A player is a bit under 2 blocks tall: make doorways at least 1 block wide and 2 high, rooms 2.5 blocks or more in height.
- Rooms are kept exactly as you draw them: draw walls, floors and the roof, leave the inside empty.

## Parameters

```csharp
new ShapeParameter { Id = "floors", Label = "Floors", Default = 2, Min = 1, Max = 9 }
```

| Type | Shown as | Fields |
|---|---|---|
| `Slider` (default) | `[- value +]` | `Default` (int), `Min`, `Max` (without `Max`: up to 16384 = 1024 blocks) |
| `Checkbox` | `ON` / `OFF` | `Default` (bool) |
| `TextInput` | a text box | `Default` (string), `MaxLength`, `Placeholder` |
| `Dropdown` | a list | `Default`, `DropdownValues`, optional `DropdownLabels` |
| `ItemPicker` | a search box with item icons | value `"block:domain:path"` or `"item:domain:path"` |

A **fractional number** is a `TextInput` with `Step` above 0: the box gets `-` and `+` buttons. Further fields: `NumMin`, `NumMax`, `StepGrows` (bigger steps for bigger values). The value is still a string and may be typed as `1,5` or `1.5`:

```csharp
new ShapeParameter { Id = "scale", Label = "Scale", Default = "1",
    Type = ParameterType.TextInput, MaxLength = 6, Step = 0.5, NumMin = 0.5, NumMax = 20 }

double k;
if (!double.TryParse(p.GetString("scale", "1").Replace(',', '.'),
        System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out k)) k = 1;
k = System.Math.Max(0.5, System.Math.Min(20, k));
```

An `ItemPicker` value may end with `|{attributes json}` for creative stacks with attributes, or be the typed text when nothing matched. In `PrepareOnMainThread` use `CollectiblePickerPopup.ResolveStack(capi.World, value)` for the `ItemStack`, or `CollectiblePickerPopup.Resolve(...)` for just the block or item.

Read the values in `Generate()` with the helpers:

```csharp
int    i = p.GetInt("id", fallback);
bool   b = p.GetBool("id", fallback);
string s = p.GetString("id", fallback);
```

## The result: GeneratedShape

- `Voxels[x, y, z]`: `0` is empty, `1`–`255` is a palette index.
- `Palette[i]`: `byte[4]` = `{ R, G, B, A }`.

Shortcuts:

```csharp
GeneratedShape.Mono(bool[,,])           // one colour, light grey
GeneratedShape.Mono(bool[,,], r, g, b)  // one colour of your choice
GeneratedShape.Empty(sx, sy, sz)        // a blank canvas to paint
```

A model painted with several palette indices is multi-coloured: the browser shows its palette and the player assigns a block to every colour in the Colours window.

Optional fields:

- `Materials`, `Dictionary<byte, string>`: a block for a palette index, so the player doesn't have to assign it. Set it only when the blocks are known; use the full code:
  ```csharp
  shape.Materials = new Dictionary<byte, string> { { 1, "game:rock-granite" } };
  ```
- `BlockAligned = true` keeps the model on the 16-voxel grid you drew it on. Otherwise empty margins are cut off. Use it when parts must line up with whole blocks of the world.

## Big models

The `.chisel` format has no size limit (see [chisel-format.md](chisel-format.md)); the player's voxel setting and the memory do. You don't need one giant array:

```csharp
var shape = GeneratedShape.Sparse();              // no fixed canvas
shape.Palette[1] = new byte[] { 200, 200, 200, 255 };
shape.Set(x, y, z, 1);                            // any coordinate, negative too
shape.FillBox(0, 0, 0, 600, 4, 600, 1);           // min inclusive, max exclusive
shape.AddPart(new byte[256, 256, 256], 512, 0, 0);  // a dense piece at an offset
```

For really big solid shapes say which stretches of every row are solid. This runs on all cores, and the inside of the model takes no memory:

```csharp
shape.FillRows(x0, y0, x1, y1, (x, y, row) =>     // max exclusive
{
    row.Add(0, 5000, 1);                          // z from 0 to 4999, colour 1
    row.Add(100, 200, 0);                         // colour 0 cuts a hole
});
```

The function is called from several threads at once and in any order: it may only read shared data, never change it.

These combine with the `Voxels` canvas. Later layers win: `Voxels`, then parts in the order added, then `Set()` / `FillBox()`.

## Size limits

The player's **Max voxels** setting (300,000 solid voxels unless changed) limits every generated model. The mod checks the result, but only after the shape is built. Check earlier, before the heavy work:

| Call | What it does |
|---|---|
| `GeneratorTools.CheckVoxelBudget(count)` | stops with a readable message when `count` (solid voxels, an estimate is fine) is over the limit |
| `GeneratorTools.CountRows(x0, y0, x1, y1, rows)` | counts the voxels `FillRows` would fill with the same arguments, without building them |
| `GeneratorTools.CheckMemory(cells)` | stops when a model of about this many non-empty 16³ cells does not fit into free memory; call it when sizes of hundreds of blocks are possible |

Choose defaults that stay under 300,000 voxels when the shape allows it.

## Player files

A generator that reads the player's own files (pictures, configs) names a folder under `autochisel/` with `AssetFolderName`. The folder is created when the generator loads.

```csharp
string folder = GeneratorAssets.FolderPath("images");          // absolute path
string[] pngs = GeneratorAssets.ListFiles("images", "*.png");  // the files in it
```

## Sharing in the catalog

A generator of your own has a share icon (an arrow pointing up) at the end of the row with the floppy disk. It sends the script to the mod's online catalog together with the model shown in the preview, which becomes the picture. The generator appears there once it is approved. Everyone can then download it and read its code.

The catalog takes a script that:

- is one `.cs` file, at most 256 KB, saved as UTF-8, and compiles without your other scripts;
- only calculates: numbers, collections, LINQ, text, `Parallel` and the members described on this page.

Files (`System.IO`, player files), the network, the game's API (`PrepareOnMainThread`), reflection and `unsafe` code are not allowed. The mod checks the compiled script before it is sent, and again on every computer that loads it.

Downloaded generators are kept in `scripts/Catalog/`. The bin icon in the same row deletes one (press it twice).

## English and Russian

`Lang.L(english, russian)` returns the text for the language chosen in the mod settings. Use it for `DisplayName`, `Description`, `Label` and `Placeholder`. Keep `Name` and parameter `Id`s in English: they identify the generator in saved progress.

```csharp
public string Name => "Tower";                            // stable id
public string DisplayName => Lang.L("Tower", "Башня");    // shown in the UI
Label = Lang.L("Height", "Высота")
```

Keep `DropdownValues` in English (`Generate()` compares them) and put the shown text in `DropdownLabels`:

```csharp
DropdownValues = new[] { "Round", "Square" },
DropdownLabels = Lang.L(new[] { "Round", "Square" }, new[] { "Круглая", "Квадратная" })
```

## Errors

If `Generate()` throws, the exception's text is shown in the generator window in place of the preview. For settings that can't work together, throw with a message that says what to change:

```csharp
throw new System.InvalidOperationException(Lang.L("Make the roof lower", "Сделайте крышу ниже"));
```

## Examples

### A cube

```csharp
using System.Collections.Generic;
using AutomaticChiselling;

public class MyCube : IShapeGenerator
{
    public string Name => "My Cube";
    public string Description => "A solid cube";
    public ShapeParameter[] Parameters => new[] {
        new ShapeParameter { Id = "size", Label = "Size", Default = 16, Min = 4, Max = 128 }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int s = p.GetInt("size", 16);
        var v = new bool[s, s, s];
        for (int x = 0; x < s; x++)
            for (int y = 0; y < s; y++)
                for (int z = 0; z < s; z++)
                    v[x, y, z] = true;
        return GeneratedShape.Mono(v);
    }
}
```

### A hollow box with a style

```csharp
using System.Collections.Generic;
using AutomaticChiselling;

public class MyBox : IShapeGenerator
{
    public string Name => "My Box";
    public string Description => "Box with optional hollow and style";
    public ShapeParameter[] Parameters => new[] {
        new ShapeParameter { Id = "size",   Label = "Size",   Default = 24, Min = 4, Max = 96 },
        new ShapeParameter { Id = "hollow", Label = "Hollow", Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "style",  Label = "Style",  Default = "rounded", Type = ParameterType.Dropdown,
                             DropdownValues = new[] { "sharp", "rounded" } }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int s = p.GetInt("size", 24);
        bool hollow = p.GetBool("hollow", true);
        string style = p.GetString("style", "rounded");
        var v = new bool[s, s, s];
        for (int x = 0; x < s; x++)
            for (int y = 0; y < s; y++)
                for (int z = 0; z < s; z++)
                {
                    bool solid = true;
                    if (hollow && x > 0 && x < s - 1 && y > 0 && y < s - 1 && z > 0 && z < s - 1) solid = false;
                    if (style == "rounded" && (x + y + z == 0 || (x == s - 1 && y == s - 1 && z == s - 1))) solid = false;
                    v[x, y, z] = solid;
                }
        return GeneratedShape.Mono(v);
    }
}
```

### Several colours

```csharp
using System.Collections.Generic;
using AutomaticChiselling;

public class Flag : IShapeGenerator
{
    public string Name => "Flag";
    public string DisplayName => Lang.L("Flag", "Флаг");
    public string Description => Lang.L("Three-colour stripes", "Три цветные полосы");
    public ShapeParameter[] Parameters => new[] {
        new ShapeParameter { Id = "w", Label = Lang.L("Width", "Ширина"),  Default = 30, Min = 3, Max = 150 },
        new ShapeParameter { Id = "h", Label = Lang.L("Height", "Высота"), Default = 20, Min = 3, Max = 100 }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int w = p.GetInt("w", 30), h = p.GetInt("h", 20), d = 2;
        var shape = GeneratedShape.Empty(w, h, d);
        shape.Palette[1] = new byte[] { 255,  50,  50, 255 }; // red
        shape.Palette[2] = new byte[] { 255, 255, 255, 255 }; // white
        shape.Palette[3] = new byte[] {  50,  80, 255, 255 }; // blue
        int stripe = h / 3;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                for (int z = 0; z < d; z++)
                    shape.Voxels[x, y, z] = (y < stripe) ? (byte)1 : (y < 2 * stripe) ? (byte)2 : (byte)3;
        return shape;
    }
}
```

More complete examples are the bundled generators in [`DefaultScripts/`](../DefaultScripts).

The code examples on this page may be used freely in your own generators. Your own generator scripts are yours.
