using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Tunnel with straight walls and a semicircular vault. The cross-section is extruded along Z, so long
// tunnels cost almost nothing extra.
public class TunnelGenerator : IShapeGenerator
{
    public string Name => "Tunnel";
    public string DisplayName => Lang.L("Tunnel", "Тоннель");
    public string Description => Lang.L(
        "Tunnel with an arched ceiling, extruded along the length (Z).",
        "Тоннель со сводчатым потолком, вытянутый по длине (Z).");

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "width",  Label = Lang.L("Width (X)", "Ширина (X)"),  Default = 12, Min = 4, Max = 16384 },
        new ShapeParameter { Id = "height", Label = Lang.L("Height (Y)", "Высота (Y)"), Default = 12, Min = 4, Max = 16384 },
        new ShapeParameter { Id = "depth",  Label = Lang.L("Length (Z)", "Длина (Z)"),  Default = 32, Min = 1, Max = 16384 },
        new ShapeParameter { Id = "shell",  Label = Lang.L("Wall thickness", "Толщина стенок"), Default = 2, Min = 1, Max = 8192 },
        new ShapeParameter { Id = "floor",  Label = Lang.L("Floor", "Пол"), Default = true, Type = ParameterType.Checkbox }
    };

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int w = GeneratorTools.Clamp(p.GetInt("width", 12), 4, 16384);
        int h = GeneratorTools.Clamp(p.GetInt("height", 12), 4, 16384);
        int d = GeneratorTools.Clamp(p.GetInt("depth", 32), 1, 16384);
        int shell = GeneratorTools.Clamp(p.GetInt("shell", 2), 1, 8192);
        bool floor = p.GetBool("floor", true);

        float halfW = w / 2f;
        // tall: a half circle on straight walls up to the full height; wide and low: a half ellipse that still closes the top
        bool low = h < w;
        int archStartY = low ? h / 2 : h - (w + 1) / 2;
        double rise = h - archStartY, inW = halfW - shell, inH = rise - shell;
        GeneratedShape.RowFiller row = (x, y, runs) =>
        {
            bool wall = x < shell || x >= w - shell;
            if (y >= archStartY)
            {
                float dx = x - (halfW - 0.5f);
                float dy = y - archStartY;
                if (low)
                {
                    double ex = dx / halfW, ey = dy / rise, ix = dx / Math.Max(0.01, inW), iy = dy / Math.Max(0.01, inH);
                    wall = ex * ex + ey * ey <= 1 && (inW <= 0 || inH <= 0 || ix * ix + iy * iy >= 1);
                }
                else
                {
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (dist <= halfW && dist >= halfW - shell) wall = true;
                    if (dist > halfW) wall = false;
                }
            }
            if (floor && y < shell) wall = true;
            if (wall) runs.Add(0, d);
        };
        GeneratorTools.CheckVoxelBudget(GeneratorTools.CountRows(0, 0, w, h, row));

        var shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 180, 180, 180, 255 };
        shape.FillRows(0, 0, w, h, row);
        return shape;
    }
}
