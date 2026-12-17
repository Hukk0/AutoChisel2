using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Arch: two pillars plus a lintel (rectangular), a semicircular ring (round) or a
// gothic pointed ring. The front profile is extruded along Z.
public class ArchGenerator : IShapeGenerator
{
    public string Name => "Arch";
    public string DisplayName => Lang.L("Arch", "Арка");
    public string Description => Lang.L(
        "Arch: rectangular, round or pointed (gothic). Thickness is the width of the pillars and the ring.",
        "Арка: прямоугольная, круглая или стрельчатая (готическая). Толщина — ширина столбов и свода.");

    private static readonly string[] Shapes = { "Rectangular", "Round", "Pointed" };
    private static readonly string[] ShapesRu = { "Прямоугольная", "Круглая", "Стрельчатая" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "width",  Label = Lang.L("Width (X)", "Ширина (X)"),  Default = 16, Min = 3, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (Y)", "Высота (Y)"), Default = 24, Min = 3, Max = 16384 },
        new ShapeParameter { Id = "depth",  Label = Lang.L("Depth (Z)", "Глубина (Z)"), Default = 4,  Min = 1, Max = 16384 },
        new ShapeParameter { Id = "thickness", Label = Lang.L("Thickness", "Толщина"),  Default = 4,  Min = 1, Max = 8192 },
        new ShapeParameter { Id = "shape",  Label = Lang.L("Arch shape", "Форма арки"), Default = "Round",
                             Type = ParameterType.Dropdown, DropdownValues = Shapes, DropdownLabels = Lang.L(Shapes, ShapesRu) }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int w = GeneratorTools.Clamp(p.GetInt("width", 16), 3, 16384);
        int h = GeneratorTools.Clamp(p.GetInt("height", 24), 3, 16384);
        int d = GeneratorTools.Clamp(p.GetInt("depth", 4), 1, 16384);
        // Older saves had no "thickness" (the depth was used) and an "archType" number.
        int t = GeneratorTools.Clamp(p.ContainsKey("thickness") ? p.GetInt("thickness", 4) : d, 1, 8192);
        string shapeName = p.ContainsKey("shape") ? p.GetString("shape", "Round")
                         : (p.GetInt("archType", 1) == 0 ? "Rectangular" : "Round");
        t = Math.Min(t, Math.Max(1, w / 2));

        // Is the point of the front profile solid?
        Func<int, int, bool> solid;
        float halfW = w / 2f;
        float cx = halfW - 0.5f;

        if (shapeName == "Rectangular")
        {
            solid = (x, y) => x < t || x >= w - t || y >= h - t;
        }
        else if (shapeName == "Pointed")
        {
            // Equilateral gothic arch: each side is an arc of radius = span, centred on the
            // opposite springing point.
            float R = w;
            int rise = (int)Math.Ceiling(R * 0.8660254f);
            int ys = Math.Max(0, h - rise);
            float leftC = -0.5f, rightC = w - 0.5f;
            solid = (x, y) =>
            {
                if (y < ys) return x < t || x >= w - t;
                float dy = y - ys;
                float dl = (float)Math.Sqrt((x - leftC) * (x - leftC) + dy * dy);
                float dr = (float)Math.Sqrt((x - rightC) * (x - rightC) + dy * dy);
                bool outer = dl <= R && dr <= R;
                bool innerHole = dl <= R - t && dr <= R - t;
                return outer && !innerHole;
            };
        }
        else // Round
        {
            int ys = Math.Max(0, h - (int)halfW);
            solid = (x, y) =>
            {
                if (y < ys) return x < t || x >= w - t;
                float dx = x - cx, dy = y - ys;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                return dist <= halfW && dist >= halfW - t;
            };
        }

        GeneratedShape.RowFiller row = (x, y, runs) =>
        {
            if (solid(x, y)) runs.Add(0, d);
        };
        GeneratorTools.CheckVoxelBudget(GeneratorTools.CountRows(0, 0, w, h, row));

        var shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 180, 180, 180, 255 };
        shape.FillRows(0, 0, w, h, row);
        return shape;
    }
}
