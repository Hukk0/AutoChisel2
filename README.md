# Auto Chisel 2

Client-side mod for [Vintage Story](https://www.vintagestory.at/): pick a model, put its hologram where you want it, and the mod chisels it out of real blocks for you. Models come from the built-in generators, from `.vox` files, from 3D meshes, from pictures or from blocks copied in the world.

Mod page and downloads: https://mods.vintagestory.at/autochisel2

![Models](docs/images/en/list.png)

| | |
|---|---|
| ![Generators](docs/images/en/gen-japanese-house.png) | ![Colours](docs/images/en/colours.png) |
| ![Import mesh](docs/images/en/import-max.png) | ![Pixel art](docs/images/en/pixel.png) |
| ![Slice by height](docs/images/slice-y.png) | ![Slice by depth](docs/images/slice-z.png) |

## Model editor

The arrows in the upper right corner of a preview open the model in an editor over the whole screen, in the manner of MagicaVoxel: brushes, pulling sides out, shapes, lines, a stamp, selection, mirror and undo. It works on the whole model at once, whatever its size, and a slice lets you work inside buildings.

![Model editor](docs/images/en/editor.png)

## Online catalog

The globe button opens a catalog of models and generators shared by other players. Download them in the game, or share your own with the arrow icon; no account is needed. Models are published after an automatic check, generators after a review. The catalog lives in its own repository: [AutoChisel2-Catalog](https://github.com/Hukk0/AutoChisel2-Catalog).

## Documentation

- [The .chisel model format](docs/chisel-format.md): the file layout, byte by byte, with a reference reader. The format is public: use it in your own tools.
- [Writing generators](docs/generators.md): C# scripts that build models from settings, with examples.

## Building

Requires the .NET 10 SDK and the game's DLLs. Either:

- set the `VINTAGE_STORY` environment variable to your game folder (the one with `VintagestoryAPI.dll`), or
- put all needed DLLs into a flat folder `..\Lib` next to this folder (or pass `-p:LibDir=<folder>`).

```
dotnet build -c Release
```

The build copies the mod into `%APPDATA%\VintagestoryData\Mods\Auto_Chisel_2` and packs `Auto_Chisel_2-<version>.zip` there. The version comes from [modinfo.json](modinfo.json).

## Contributing

Pull requests are welcome. Please keep changes focused, and say which game versions you tested on. New generators are welcome too: see [Writing generators](docs/generators.md).

## Credits

- Continues [AutoChisel](https://mods.vintagestory.at/chisel) by Metalismatic ([source](https://github.com/Metalismaticus/Automatic-chiselling-REBORN)).
- Which is based on [Automatic Chiselling](https://mods.vintagestory.at/autochisel) by Skif_97 ([source](https://github.com/Skif97/AutomaticChiselling), MIT).

## License

You may use, modify and share this mod and modified versions of it (with friends, on your server, in your own repository), as long as the license is kept and modified versions say they are modified. Uploading it or a modified version to the Vintage Story Mod DB needs my permission first. Parts taken from Automatic Chiselling stay under MIT. The `.chisel` format is free for anyone to implement. Full text: [LICENSE](LICENSE).
