using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Box / hollow box. Built as a sparse shape, so large hollow boxes cost only their walls.
public class CubeGenerator : IShapeGenerator
{
    public string Name => "Cube";
    public string DisplayName => Lang.L("Cube", "Куб");
    public string Description => Lang.L(
        "Box or hollow box. Sizes are in voxels (16 = one block).",
        "Параллелепипед или полая коробка. Размеры в вокселях (16 = один блок).");

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "width",  Label = Lang.L("Width (X)", "Ширина (X)"),  Default = 32, Min = 1, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (Y)", "Высота (Y)"), Default = 32, Min = 1, Max = 16384 },
        new ShapeParameter { Id = "depth",  Label = Lang.L("Depth (Z)", "Глубина (Z)"), Default = 32, Min = 1, Max = 16384 },
        new ShapeParameter { Id = "hollow", Label = Lang.L("Hollow", "Полый"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "shell",  Label = Lang.L("Wall thickness", "Толщина стенок"), Default = 2, Min = 1, Max = 8192 }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int w = GeneratorTools.Clamp(p.GetInt("width", 32), 1, 16384);
        int h = GeneratorTools.Clamp(p.GetInt("height", 32), 1, 16384);
        int d = GeneratorTools.Clamp(p.GetInt("depth", 32), 1, 16384);
        bool hollow = p.GetBool("hollow", false);
        int s = GeneratorTools.Clamp(p.GetInt("shell", 2), 1, 8192);

        long inner = hollow ? (long)Math.Max(0, w - 2 * s) * Math.Max(0, h - 2 * s) * Math.Max(0, d - 2 * s) : 0;
        GeneratorTools.CheckVoxelBudget((long)w * h * d - inner);

        var shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 180, 180, 180, 255 };
        if (inner == 0)
        {
            shape.FillBox(0, 0, 0, w, h, d, 1);
            return shape;
        }
        shape.FillBox(0, 0, 0, w, s, d, 1);         // floor
        shape.FillBox(0, h - s, 0, w, h, d, 1);     // ceiling
        shape.FillBox(0, 0, 0, s, h, d, 1);         // -X wall
        shape.FillBox(w - s, 0, 0, w, h, d, 1);     // +X wall
        shape.FillBox(0, 0, 0, w, h, s, 1);         // -Z wall
        shape.FillBox(0, 0, d - s, w, h, d, 1);     // +Z wall
        return shape;
    }
}
