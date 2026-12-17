using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Cone / hollow cone. Every (x, y) row is one or two stretches along Z whose ends are searched for;
// only the cells on the surface take memory.
public class ConeGenerator : IShapeGenerator
{
    public string Name => "Cone";
    public string DisplayName => Lang.L("Cone", "Конус");
    public string Description => Lang.L(
        "Cone or hollow cone. Sizes are in voxels (16 = one block).",
        "Конус или полый конус. Размеры в вокселях (16 = один блок).");

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "radius", Label = Lang.L("Base radius", "Радиус основания"), Default = 12, Min = 2, Max = 8192 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height", "Высота"), Default = 24, Min = 2, Max = 16384 },
        new ShapeParameter { Id = "hollow", Label = Lang.L("Hollow", "Полый"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "shell",  Label = Lang.L("Wall thickness", "Толщина стенок"), Default = 2, Min = 1, Max = 8192 },
        new ShapeParameter { Id = "floor",  Label = Lang.L("Closed base (hollow)", "Закрытое дно (полый)"), Default = false, Type = ParameterType.Checkbox }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int r = GeneratorTools.Clamp(p.GetInt("radius", 12), 2, 8192);
        int h = GeneratorTools.Clamp(p.GetInt("height", 24), 2, 16384);
        bool hollow = p.GetBool("hollow", false);
        int shell = GeneratorTools.Clamp(p.GetInt("shell", 2), 1, 8192);
        bool floor = p.GetBool("floor", false);

        int diam = r * 2;
        float cr = r - 0.5f;
        float Dist(int x, int z)
        {
            float dx = x - cr, dz = z - cr;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
        // The column at this distance from the axis is filled from Bottom up to Top (Top not included):
        // layer radius at height y is r * (1 - y / h), voxel is inside while dist <= it,
        // inside the shell while dist >= it - shell.
        int Top(float dist) => Math.Min(h, (int)Math.Floor(h * (r - dist) / r) + 1);
        int Bottom(float dist) => hollow ? Math.Max(0, (int)Math.Ceiling(h * (r - dist - shell) / r)) : 0;
        // With a very thin wall on a flat cone some columns have no wall at all, and then no floor either.
        bool gaps = (double)h * shell / r < 1.01;

        GeneratedShape.RowFiller row = (x, y, runs) =>
        {
            // Both only get smaller away from the axis, so along z the row starts where Top first passes y,
            // and the cavity where Bottom does; the other half is the mirror image.
            int z0 = First(r, z => Top(Dist(x, z)) > y);
            if (z0 == r) return;
            int c0 = hollow ? First(r, z => Bottom(Dist(x, z)) > y) : r;
            if (c0 == r || (floor && y < shell && !gaps))
            {
                runs.Add(z0, diam - z0);
                return;
            }
            runs.Add(z0, Math.Max(z0, c0));
            if (floor && y < shell)
                for (int z = c0; z < diam - c0; z++)
                {
                    float d = Dist(x, z);
                    if (Top(d) > Bottom(d)) runs.Add(z, z + 1);
                }
            runs.Add(Math.Min(diam - z0, diam - c0), diam - z0);
        };
        GeneratorTools.CheckVoxelBudget(GeneratorTools.CountRows(0, 0, diam, h, row));
        var shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 180, 180, 180, 255 };
        shape.FillRows(0, 0, diam, h, row);
        return shape;
    }

    /// <summary>The first z in [0, n) for which the test holds (it then holds for all after it); n when there is none.</summary>
    private static int First(int n, Func<int, bool> test)
    {
        int lo = 0, hi = n;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (test(mid)) hi = mid; else lo = mid + 1;
        }
        return lo;
    }
}
