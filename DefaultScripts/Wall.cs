using System.Collections.Generic;
using AutomaticChiselling;

// Flat wall / slab.
public class WallGenerator : IShapeGenerator
{
    public string Name => "Wall";
    public string DisplayName => Lang.L("Wall", "Стена");
    public string Description => Lang.L(
        "Flat wall. Sizes are in voxels (16 = one block).",
        "Плоская стена. Размеры в вокселях (16 = один блок).");

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "width",  Label = Lang.L("Width (X)", "Ширина (X)"),       Default = 32, Min = 1, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (Y)", "Высота (Y)"),      Default = 16, Min = 1, Max = 16384 },
        new ShapeParameter { Id = "depth",  Label = Lang.L("Thickness (Z)", "Толщина (Z)"),  Default = 1,  Min = 1, Max = 16384 }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int w = GeneratorTools.Clamp(p.GetInt("width", 32), 1, 16384);
        int h = GeneratorTools.Clamp(p.GetInt("height", 16), 1, 16384);
        int d = GeneratorTools.Clamp(p.GetInt("depth", 1), 1, 16384);
        GeneratorTools.CheckVoxelBudget((long)w * h * d);

        var shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 180, 180, 180, 255 };
        shape.FillBox(0, 0, 0, w, h, d, 1);
        return shape;
    }
}
