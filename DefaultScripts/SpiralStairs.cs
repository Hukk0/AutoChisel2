using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Spiral (around a central pole) or helical (around an open well) stairs, any number of turns.
// A large inner radius with fewer steps than one turn gives a curved stair.
//
// Coordinate system: X / Z = plan, Y = up. The axis is the vertical line through the centre.
//
// Styles:
//   "Cantilever"  wedge treads only, held by the pole
//   "Stringers"   helical beam under the outer edge (and the inner edge for an open well)
//   "Slab"        monolithic helical slab, smooth underside (stone tower stairs)
//
// Palette: 1 treads, 2 structure, 3 top landing, 4 pole / posts, 5 handrail, 6 balusters, 7 tower wall
public class SpiralStairsGenerator : IShapeGenerator
{
    public string Name => "Spiral Stairs";
    public string DisplayName => Lang.L("Spiral Stairs", "Винтовая лестница");
    public string Description => Lang.L(
        "Spiral stairs around a pole or helical stairs around an open well, any number of turns. Big inner radius and few steps make a curved stair. Each part has its own color.",
        "Винтовая лестница вокруг столба или с открытым проёмом, любое число витков. Большой внутренний радиус и мало ступеней дают дугообразную лестницу. Каждый элемент своим цветом.");

    private static readonly string[] Centers   = { "Pole", "Open well" };
    private static readonly string[] CentersRu = { "Столб", "Открытый проём" };
    private static readonly string[] Styles    = { "Cantilever", "Stringers", "Slab" };
    private static readonly string[] StylesRu  = { "Консольные ступени", "На косоурах", "Монолитная плита" };
    private static readonly string[] Dirs      = { "Counter-clockwise", "Clockwise" };
    private static readonly string[] DirsRu    = { "Против часовой", "По часовой" };
    private static readonly string[] Rails     = { "None", "Outer", "Inner", "Both" };
    private static readonly string[] RailsRu   = { "Нет", "Снаружи", "Внутри", "С двух сторон" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "radius",  Label = Lang.L("Outer radius", "Внешний радиус"),           Default = 24, Min = 4, Max = 16384 },
        new ShapeParameter { Id = "inner",   Label = Lang.L("Inner radius (pole / well)", "Внутр. радиус (столб / проём)"), Default = 3, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "center",  Label = Lang.L("Centre", "Центр"), Default = "Pole",
                             Type = ParameterType.Dropdown, DropdownValues = Centers, DropdownLabels = Lang.L(Centers, CentersRu) },
        new ShapeParameter { Id = "rise",    Label = Lang.L("Step height", "Высота ступени"),            Default = 4,  Min = 1, Max = 256 },
        new ShapeParameter { Id = "perTurn", Label = Lang.L("Steps per turn", "Ступеней на виток"),      Default = 12, Min = 3, Max = 512 },
        new ShapeParameter { Id = "steps",   Label = Lang.L("Steps total", "Ступеней всего"),            Default = 24, Min = 1, Max = 16384 },
        new ShapeParameter { Id = "style",   Label = Lang.L("Type", "Тип"), Default = "Cantilever",
                             Type = ParameterType.Dropdown, DropdownValues = Styles, DropdownLabels = Lang.L(Styles, StylesRu) },
        new ShapeParameter { Id = "direction", Label = Lang.L("Direction", "Направление"), Default = "Counter-clockwise",
                             Type = ParameterType.Dropdown, DropdownValues = Dirs, DropdownLabels = Lang.L(Dirs, DirsRu) },
        new ShapeParameter { Id = "landing", Label = Lang.L("Top landing", "Площадка наверху"), Default = true, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "railing", Label = Lang.L("Railing", "Перила"), Default = "Outer",
                             Type = ParameterType.Dropdown, DropdownValues = Rails, DropdownLabels = Lang.L(Rails, RailsRu) },
        new ShapeParameter { Id = "railHeight", Label = Lang.L("Railing height", "Высота перил"),        Default = 14, Min = 4, Max = 256 },
        new ShapeParameter { Id = "wall",    Label = Lang.L("Tower wall", "Стена башни"), Default = false, Type = ParameterType.Checkbox },
        new ShapeParameter { Id = "thickness", Label = Lang.L("Beam thickness", "Толщина брусьев"),      Default = 2,  Min = 1, Max = 128 },
    };

    private const byte TREAD = 1, STRUCT = 2, LANDING = 3, POST = 4, RAIL = 5, BALUSTER = 6, WALL = 7;
    private const int CANTILEVER = 0, STRINGERS = 1, SLAB = 2;

    private bool mirror;
    private GeneratedShape shape;

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int Ro     = GeneratorTools.Clamp(p.GetInt("radius", 24), 4, 16384);
        int ri     = GeneratorTools.Clamp(p.GetInt("inner", 3), 0, Ro - 2);
        bool pole  = p.GetString("center", "Pole") != "Open well";
        int R      = GeneratorTools.Clamp(p.GetInt("rise", 4), 1, 256);
        int spt    = GeneratorTools.Clamp(p.GetInt("perTurn", 12), 3, 512);
        int N      = GeneratorTools.Clamp(p.GetInt("steps", 24), 1, 16384);
        int style  = Math.Max(0, Array.IndexOf(Styles, p.GetString("style", "Cantilever")));
        mirror     = p.GetString("direction", "Counter-clockwise") == "Clockwise";
        bool landing = p.GetBool("landing", true);
        int railMode = Math.Max(0, Array.IndexOf(Rails, p.GetString("railing", "Outer")));
        int railH  = GeneratorTools.Clamp(p.GetInt("railHeight", 14), 4, 256);
        bool wall  = p.GetBool("wall", false);
        int T      = GeneratorTools.Clamp(p.GetInt("thickness", 2), 1, 128);

        if (T > (Ro - ri) / 3) T = Math.Max(1, (Ro - ri) / 3);
        int tt     = Math.Max(1, Math.Min(Math.Max(2, T), R));
        int depth  = Math.Max(2 * T, R / 2 + T);
        int railT  = Math.Max(2, T);
        int bw     = Math.Max(1, T / 2);
        int wallT  = Math.Max(2, 2 * T);
        int Ls     = landing ? Math.Max(1, spt / 4) : 0;   // top landing: a quarter turn
        int topY   = N * R;
        int poleTop = topY + railH;
        int wallTop = topY + 32 + tt;                       // two blocks of headroom above the top
        int Rw     = Ro + (wall ? wallT : 0);
        double dA  = 2 * Math.PI / spt;
        bool railOuter = railMode == 1 || railMode == 3;
        bool railInner = railMode == 2 || railMode == 3;

        double ring  = Math.PI * ((double)Ro * Ro - (double)ri * ri);
        double turns = (N + Ls) / (double)spt;
        double layer = tt + (style == SLAB ? depth + R : style == STRINGERS ? 0.3 * (depth + R) : 0) + (railMode > 0 ? 0.3 * railH : 0);
        double est = ring * turns * layer
                   + (pole ? Math.PI * ri * ri * poleTop : 0)
                   + (wall ? 2 * Math.PI * Rw * wallT * wallTop : 0);
        GeneratorTools.CheckVoxelBudget((long)est);

        shape = GeneratedShape.Sparse();
        shape.Palette[TREAD]    = new byte[] { 184, 134,  80, 255 };
        shape.Palette[STRUCT]   = new byte[] { 116,  78,  44, 255 };
        shape.Palette[LANDING]  = new byte[] { 205, 165, 110, 255 };
        shape.Palette[POST]     = new byte[] {  86,  56,  32, 255 };
        shape.Palette[RAIL]     = new byte[] { 220, 180, 125, 255 };
        shape.Palette[BALUSTER] = new byte[] {  70,  70,  78, 255 };
        shape.Palette[WALL]     = new byte[] { 140, 138, 132, 255 };

        int end = N + Ls;   // steps including the landing sectors
        for (int x = -Rw; x < Rw; x++)
        for (int z = -Rw; z < Rw; z++)
        {
            double cx = x + 0.5, cz = z + 0.5;
            double r = Math.Sqrt(cx * cx + cz * cz);
            if (r >= Rw) continue;
            if (r >= Ro)
            {
                // Doorways 1 block wide, 2 blocks tall: at the foot, just before the first step,
                // and at the top, just past the end of the stairs.
                double a = Math.Atan2(cz, cx);
                double half = 8.0 / Ro;
                bool doorLow  = AngleDist(a, -half) < half;
                bool doorHigh = AngleDist(a, end * dA + half) < half;
                if (doorLow)       Put(x, 32, wallTop, z, WALL);
                else if (doorHigh) { Put(x, 0, topY, z, WALL); Put(x, topY + 32, wallTop, z, WALL); }
                else               Put(x, 0, wallTop, z, WALL);
                continue;
            }
            if (r < ri)  { if (pole) Put(x, 0, poleTop, z, POST); continue; }

            double phi = Math.Atan2(cz, cx);
            if (phi < 0) phi += 2 * Math.PI;
            bool outerBand = r >= Ro - T;
            bool innerBand = r < ri + T;
            bool rail = (railOuter && outerBand) || (railInner && innerBand);
            double arcStep = r * dA;                               // arc length of one step at this radius
            int slopeExtra = (int)Math.Ceiling(R / Math.Max(0.5, arcStep));
            int balEvery = Math.Max(1, (int)Math.Ceiling(4 / arcStep));   // keep balusters >= 4 voxels apart

            for (int t = 0; ; t++)
            {
                double sf = (phi + t * 2 * Math.PI) / dA;          // position in steps along the helix
                int s = (int)sf;
                if (s >= end) break;

                int top = (Math.Min(s, N - 1) + 1) * R;
                int tb  = top - tt;
                int under = (int)Math.Round(Math.Min(sf, N) * R - depth);

                if (style == SLAB || (style == STRINGERS && (outerBand || (!pole && innerBand))))
                    Put(x, under, tb, z, STRUCT);
                Put(x, tb, top, z, s >= N ? LANDING : TREAD);

                if (!rail) continue;
                int yh = (int)Math.Round(Math.Min(sf + 0.5, N) * R + railH);
                int yl = yh - railT - slopeExtra;
                Put(x, yl, yh, z, RAIL);

                double along = sf * arcStep;
                double frac = sf - s;
                if (along < T || (end - sf) * arcStep < T)
                    Put(x, top, yh, z, POST);                       // end posts
                else if (s % balEvery == 0 && Math.Abs(frac - 0.5) * arcStep < Math.Max(0.5, bw / 2.0))
                    Put(x, top, yl, z, BALUSTER);
            }
        }
        return shape;
    }

    private static double AngleDist(double a, double b)
    {
        double diff = Math.IEEERemainder(a - b, 2 * Math.PI);
        return Math.Abs(diff);
    }

    // One voxel column [y0, y1) at (x, z). Mirrors X for clockwise stairs.
    private void Put(int x, int y0, int y1, int z, byte c)
    {
        if (mirror) x = -x - 1;
        y0 = Math.Max(0, y0);
        if (y1 <= y0) return;
        shape.FillBox(x, y0, z, x + 1, y1, z + 1, c);
    }
}
