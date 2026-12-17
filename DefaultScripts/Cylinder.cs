using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Vertical cylinder / tube. The circle is worked out once, as one stretch along Z for every X; only the
// cells on the surface take memory.
public class CylinderGenerator : IShapeGenerator
{
    public string Name => "Cylinder";
    public string DisplayName => Lang.L("Cylinder", "Цилиндр");
    public string Description => Lang.L(
        "Vertical cylinder or tube. Sizes are in voxels (16 = one block).",
        "Вертикальный цилиндр или труба. Размеры в вокселях (16 = один блок).");

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "radius", Label = Lang.L("Radius", "Радиус"), Default = 12, Min = 2, Max = 8192 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height", "Высота"), Default = 32, Min = 1, Max = 16384 },
        new ShapeParameter { Id = "hollow", Label = Lang.L("Hollow", "Полый"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "shell",  Label = Lang.L("Wall thickness", "Толщина стенок"), Default = 2, Min = 1, Max = 8192 },
        new ShapeParameter { Id = "caps",   Label = Lang.L("Closed ends", "Закрытые торцы"), Default = false, Type = ParameterType.Checkbox }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int r = GeneratorTools.Clamp(p.GetInt("radius", 12), 2, 8192);
        int h = GeneratorTools.Clamp(p.GetInt("height", 32), 1, 16384);
        bool hollow = p.GetBool("hollow", false);
        int shell = GeneratorTools.Clamp(p.GetInt("shell", 2), 1, 8192);
        bool caps = p.GetBool("caps", false);

        int diam = r * 2;
        float cr = r - 0.5f;
        float rr = (float)r * r;
        float inner = Math.Max(0, r - shell);
        float ii = inner * inner;
        int capH = Math.Min(shell, (h + 1) / 2);

        // For every x: where the circle starts along z, and where the hole does (r = nowhere). The other half
        // is the mirror image.
        int[] outer = new int[diam], hole = new int[diam];
        for (int x = 0; x < diam; x++)
        {
            float dx = x - cr;
            int z = 0;
            while (z < r && dx * dx + (z - cr) * (z - cr) > rr) z++;
            outer[x] = z;
            while (z < r && !(hollow && dx * dx + (z - cr) * (z - cr) < ii)) z++;
            hole[x] = z;
        }
        GeneratedShape.RowFiller row = (x, y, runs) =>
        {
            int a = outer[x], b = hole[x];
            if (a == r) return;
            if (b == r || (caps && (y < capH || y >= h - capH)))
            {
                runs.Add(a, diam - a);
                return;
            }
            runs.Add(a, b);
            runs.Add(diam - b, diam - a);
        };
        GeneratorTools.CheckVoxelBudget(GeneratorTools.CountRows(0, 0, diam, h, row));

        var shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 180, 180, 180, 255 };
        shape.FillRows(0, 0, diam, h, row);
        return shape;
    }
}
