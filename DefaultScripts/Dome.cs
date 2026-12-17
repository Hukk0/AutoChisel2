using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Half sphere standing on its flat side. Each (x, y) row is one or two stretches along Z; only the
// cells on the surface take memory.
public class DomeGenerator : IShapeGenerator
{
    public string Name => "Dome";
    public string DisplayName => Lang.L("Dome", "Купол");
    public string Description => Lang.L(
        "Half sphere (dome). Sizes are in voxels (16 = one block).",
        "Полусфера (купол). Размеры в вокселях (16 = один блок).");

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "radius", Label = Lang.L("Radius", "Радиус"), Default = 16, Min = 2, Max = 8192 },
        new ShapeParameter { Id = "hollow", Label = Lang.L("Hollow", "Полый"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "shell",  Label = Lang.L("Shell thickness", "Толщина оболочки"), Default = 2, Min = 1, Max = 8192 },
        new ShapeParameter { Id = "floor",  Label = Lang.L("Closed floor (hollow)", "Закрытый пол (полый)"), Default = false, Type = ParameterType.Checkbox }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int r = GeneratorTools.Clamp(p.GetInt("radius", 16), 2, 8192);
        bool hollow = p.GetBool("hollow", true);
        int shell = GeneratorTools.Clamp(p.GetInt("shell", 2), 1, 8192);
        bool floor = hollow && p.GetBool("floor", false);

        int size = r * 2;
        double cr = r - 0.5;
        double rr = (double)r * r;
        double inner = Math.Max(0, r - shell);
        double ii = hollow ? inner * inner : -1;

        GeneratedShape.RowFiller row = (x, y, runs) =>
        {
            double dx = x - cr;
            double a = dx * dx + (double)y * y;
            double rem = rr - a;
            if (rem < 0) return;
            double half = Math.Sqrt(rem);
            int z0 = Math.Max(0, (int)Math.Ceiling(cr - half));
            int z1 = Math.Min(size - 1, (int)Math.Floor(cr + half));
            double cav = ii - a;
            if (cav > 0 && !(floor && y < shell))
            {
                double ch = Math.Sqrt(cav);
                int e0 = (int)Math.Floor(cr - ch) + 1;
                int e1 = (int)Math.Ceiling(cr + ch) - 1;
                if (e0 <= e1)
                {
                    runs.Add(z0, Math.Min(z1 + 1, e0));
                    runs.Add(Math.Max(z0, e1 + 1), z1 + 1);
                    return;
                }
            }
            runs.Add(z0, z1 + 1);
        };
        GeneratorTools.CheckVoxelBudget(GeneratorTools.CountRows(0, 0, size, r, row));
        GeneratedShape shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 180, 180, 180, 255 };
        shape.FillRows(0, 0, size, r, row);
        return shape;
    }
}
