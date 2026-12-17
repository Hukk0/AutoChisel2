using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Full or hollow sphere. Each (x, y) row is one or two stretches along Z, and only the cells on the
// surface take memory, so very large spheres are cheap whether they are hollow or not.
public class SphereGenerator : IShapeGenerator
{
    public string Name => "Sphere";
    public string DisplayName => Lang.L("Sphere", "Сфера");
    public string Description => Lang.L(
        "Full or hollow sphere. Sizes are in voxels (16 = one block).",
        "Сплошная или полая сфера. Размеры в вокселях (16 = один блок).");

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "radius", Label = Lang.L("Radius", "Радиус"), Default = 16, Min = 2, Max = 8192 },
        new ShapeParameter { Id = "hollow", Label = Lang.L("Hollow", "Полая"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "shell",  Label = Lang.L("Shell thickness", "Толщина оболочки"), Default = 2, Min = 1, Max = 8192 }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int r = GeneratorTools.Clamp(p.GetInt("radius", 16), 2, 8192);
        bool hollow = p.GetBool("hollow", false);
        int shell = GeneratorTools.Clamp(p.GetInt("shell", 2), 1, 8192);
        return Ball(r, r * 2, hollow, shell, centeredY: true);
    }

    /// <summary>
    /// Ball of radius r centred at (r-0.5, cy, r-0.5) on a (2r × sizeY × 2r) grid.
    /// centeredY: cy = r-0.5 (sphere); otherwise cy = 0 (upper half, dome).
    /// </summary>
    internal static GeneratedShape Ball(int r, int sizeY, bool hollow, int shell, bool centeredY)
    {
        int size = r * 2;
        double cr = r - 0.5;
        double rr = (double)r * r;
        double inner = Math.Max(0, r - shell);
        double ii = hollow ? inner * inner : -1;

        GeneratedShape.RowFiller row = (x, y, runs) =>
        {
            double dx = x - cr, dy = centeredY ? y - cr : y;
            double a = dx * dx + dy * dy;
            double rem = rr - a;
            if (rem < 0) return;
            double half = Math.Sqrt(rem);
            int z0 = Math.Max(0, (int)Math.Ceiling(cr - half));
            int z1 = Math.Min(size - 1, (int)Math.Floor(cr + half));
            // voxels with dz² < ii - a are inside the cavity
            double cav = ii - a;
            if (cav > 0)
            {
                double ch = Math.Sqrt(cav);
                int e0 = (int)Math.Floor(cr - ch) + 1;     // first cavity voxel
                int e1 = (int)Math.Ceiling(cr + ch) - 1;   // last cavity voxel
                if (e0 <= e1)
                {
                    runs.Add(z0, Math.Min(z1 + 1, e0));
                    runs.Add(Math.Max(z0, e1 + 1), z1 + 1);
                    return;
                }
            }
            runs.Add(z0, z1 + 1);
        };
        // Count first so the size check happens before any memory is used.
        GeneratorTools.CheckVoxelBudget(GeneratorTools.CountRows(0, 0, size, sizeY, row));
        GeneratedShape shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 180, 180, 180, 255 };
        shape.FillRows(0, 0, size, sizeY, row);
        return shape;
    }
}
