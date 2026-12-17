using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Step ladder with three styles.
//
// Coordinate system: X = width, Y = up, Z = depth (front <-> back).
//
// Styles:
//   "A-frame"            symmetric "A" in the Z-Y side profile, treads on the front
//                        rails only, one spreader rung on the bare back
//   "A-frame both sides" same, but treads on both rail pairs, no spreader
//   "Leaning"            straight ladder leaning against a wall: the top rests at z=0,
//                        the feet stand at z=spread
//
// Every dimension is its own slider, so any combination stays coherent.
public class StepLadderGenerator : IShapeGenerator
{
    public string Name => "Step Ladder";
    public string DisplayName => Lang.L("Step Ladder", "Стремянка");
    public string Description => Lang.L(
        "Step ladder: A-frame (steps on one or both sides) or a straight leaning ladder. All dimensions are independent sliders.",
        "Стремянка: А-образная (ступени с одной или двух сторон) или приставная лестница. Все размеры настраиваются отдельно.");

    private static readonly string[] Styles = { "A-frame", "A-frame both sides", "Leaning" };
    private static readonly string[] StylesRu = { "А-образная", "А-образная, 2 стороны", "Приставная" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "width",     Label = Lang.L("Width (X)", "Ширина (X)"),          Default = 16, Min = 8,  Max = 16384 },
        new ShapeParameter { Id = "height",    Label = Lang.L("Height (Y)", "Высота (Y)"),         Default = 64, Min = 12, Max = 16384 },
        new ShapeParameter { Id = "spread",    Label = Lang.L("Stance spread (Z)", "Разнос опор (Z)"), Default = 32, Min = 8, Max = 16384 },
        new ShapeParameter { Id = "steps",     Label = Lang.L("Steps", "Ступени"),                 Default = 8,  Min = 1,  Max = 512 },
        new ShapeParameter { Id = "stepDepth", Label = Lang.L("Step depth (Z)", "Глубина ступени (Z)"), Default = 2, Min = 1, Max = 256 },
        new ShapeParameter { Id = "thickness", Label = Lang.L("Beam thickness", "Толщина брусьев"),   Default = 2,  Min = 1,  Max = 128 },
        new ShapeParameter { Id = "style",     Label = Lang.L("Type", "Тип"), Default = "A-frame",
                             Type = ParameterType.Dropdown, DropdownValues = Styles, DropdownLabels = Lang.L(Styles, StylesRu) },
    };

    // Grid bounds; every box is clipped to them like the original fixed-size array.
    private int W, H, D;
    private GeneratedShape shape;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        W = GeneratorTools.Clamp(p.GetInt("width", 16), 8, 16384);
        H = GeneratorTools.Clamp(p.GetInt("height", 64), 12, 16384);
        int spread    = GeneratorTools.Clamp(p.GetInt("spread", 32), 4, 16384);
        int steps     = GeneratorTools.Clamp(p.GetInt("steps", 8), 1, 512);
        int stepDepth = GeneratorTools.Clamp(p.GetInt("stepDepth", 2), 1, 256);
        int T         = GeneratorTools.Clamp(p.GetInt("thickness", 2), 1, 128);
        string style  = p.GetString("style", "A-frame");
        bool leaning   = style == "Leaning";
        bool bothSides = style == "A-frame both sides";

        if (T > W / 2) T = Math.Max(1, W / 2);   // legs can't be wider than half the ladder
        long estimate = (long)steps * W * Math.Max(2, T) * stepDepth * (bothSides ? 2 : 1) + 4L * H * T * T + (long)W * T * Math.Max(2, T) * 2;
        GeneratorTools.CheckVoxelBudget(estimate);

        int topY = H - 1;
        float zFrontFoot = T / 2f;
        float zBackFoot  = spread - T / 2f;
        float zApex      = (zFrontFoot + zBackFoot) / 2f;
        D = Math.Max(spread, T);

        shape = GeneratedShape.Sparse();
        shape.Palette[1] = new byte[] { 150, 104, 56, 255 };   // warm wood

        int xL = 0, xR = W - T;
        int treadThk = Math.Max(2, T);

        if (leaning)
        {
            float zFoot = spread - T / 2f;
            float zTop  = T / 2f;
            Beam(xL, xL + T, 0, topY, zFoot, zTop, T);
            Beam(xR, xR + T, 0, topY, zFoot, zTop, T);

            int rx0 = T, rx1 = W - T;
            if (rx1 - rx0 < 1) { rx0 = 0; rx1 = W; }
            for (int i = 1; i <= steps; i++)
            {
                int yt = (int)Math.Round(topY * (double)i / (steps + 1));
                float t = topY == 0 ? 0f : (float)yt / topY;
                float zc = zFoot + (zTop - zFoot) * t;
                int z0 = (int)Math.Round(zc - stepDepth / 2f);
                Fill(rx0, rx1, yt, yt + treadThk, z0, z0 + stepDepth);
            }
            return shape;
        }

        // A-frame: front and back rail pairs leaning symmetrically to the peak.
        Beam(xL, xL + T, 0, topY, zFrontFoot, zApex, T);
        Beam(xR, xR + T, 0, topY, zFrontFoot, zApex, T);
        Beam(xL, xL + T, 0, topY, zBackFoot,  zApex, T);
        Beam(xR, xR + T, 0, topY, zBackFoot,  zApex, T);

        for (int i = 1; i <= steps; i++)
        {
            int yt = (int)Math.Round(topY * (double)i / (steps + 1));
            float t = topY == 0 ? 0f : (float)yt / topY;

            float zcF = zFrontFoot + (zApex - zFrontFoot) * t;
            int fz0 = (int)Math.Round(zcF - T / 2f);
            Fill(0, W, yt, yt + treadThk, fz0, fz0 + stepDepth);

            if (bothSides)
            {
                float zcB = zBackFoot + (zApex - zBackFoot) * t;
                int bz1 = (int)Math.Round(zcB + T / 2f);
                Fill(0, W, yt, yt + treadThk, bz1 - stepDepth, bz1);
            }
        }

        // Top rung ties the left and right frames together at the peak.
        int rungThk = Math.Max(2, T);
        int apexZ0  = (int)Math.Round(zApex - T / 2f);
        Fill(0, W, topY - rungThk + 1, H, apexZ0, apexZ0 + T);

        // Back spreader (only when the back has no treads).
        if (!bothSides)
        {
            int yb = (int)Math.Round(topY * 0.45);
            float t = topY == 0 ? 0f : (float)yb / topY;
            float zcB = zBackFoot + (zApex - zBackFoot) * t;
            int z0 = (int)Math.Round(zcB - T / 2f);
            Fill(0, W, yb, yb + Math.Max(2, T), z0, z0 + T);
        }
        return shape;
    }

    // Axis-aligned box, ranges [lo, hi), clipped to the grid.
    private void Fill(int x0, int x1, int y0, int y1, int z0, int z1)
    {
        shape.FillBox(Math.Max(0, x0), Math.Max(0, y0), Math.Max(0, z0), Math.Min(W, x1), Math.Min(H, y1), Math.Min(D, z1), 1);
    }

    // Beam across X-range [xa,xb) running from (y0,zStart) to (y1,zEnd) in the Z-Y plane,
    // tz voxels thick in Z.
    private void Beam(int xa, int xb, int y0, int y1, float zStart, float zEnd, int tz)
    {
        if (y1 < y0) { int ti = y0; y0 = y1; y1 = ti; float tf = zStart; zStart = zEnd; zEnd = tf; }
        int span = Math.Max(1, y1 - y0);
        for (int y = y0; y <= y1; y++)
        {
            float t = (float)(y - y0) / span;
            float zc = zStart + (zEnd - zStart) * t;
            int z0 = (int)Math.Round(zc - tz / 2f);
            Fill(xa, xb, y, y + 1, z0, z0 + tz);
        }
    }
}
