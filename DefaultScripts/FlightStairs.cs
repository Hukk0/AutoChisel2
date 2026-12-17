using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Stairs made of straight flights joined by landings or winder steps.
//
// Coordinate system: X = width, Y = up, Z = depth. The first flight climbs along +Z.
//
// Layouts:
//   "Straight"    flights in one line with flat landings between them
//   "L-turn"      every flight turns 90 degrees; 2 flights = L, 3 = U around a corner,
//                 4 and more wrap around a square well (square spiral stairwell)
//   "Switchback"  every flight turns back 180 degrees; flights stack in a zigzag
//                 (classic stairwell between floors)
//   "Imperial"    one wide flight up to a landing, then two flights back on both sides
//
// Styles:
//   "Solid"          filled down to the ground (over other flights it becomes a slab,
//                    so looped layouts keep their headroom)
//   "Slab"           monolithic slab, underside parallel to the pitch
//   "Stringers"      treads on two side beams, landings on posts
//   "Mono stringer"  one central beam, landings on one central post
//   "Floating"       treads only (as if fixed into a wall)
//
// Every part has its own palette color, so Material Mapping can give each its own block:
//   1 treads, 2 structure (body, slab, stringers), 3 landings, 4 posts, 5 handrail, 6 balusters
public class FlightStairsGenerator : IShapeGenerator
{
    public string Name => "Flight Stairs";
    public string DisplayName => Lang.L("Flight Stairs", "Маршевая лестница");
    public string Description => Lang.L(
        "Straight, L-shaped, switchback (U) or imperial stairs. Any number of flights: L-turns wrap into a square spiral, switchbacks stack into a stairwell. Each part has its own color.",
        "Прямая, Г-образная, П-образная или имперская лестница. Любое число маршей: Г-образная закручивается в квадратную спираль, П-образная складывается в лестничную клетку. Каждый элемент своим цветом.");

    private static readonly string[] Layouts   = { "Straight", "L-turn", "Switchback", "Imperial" };
    private static readonly string[] LayoutsRu = { "Прямая", "Г-образная / спираль", "П-образная / зигзаг", "Имперская (раздвоенная)" };
    private static readonly string[] Corners   = { "Landing", "Winders" };
    private static readonly string[] CornersRu = { "Площадка", "Забежные ступени" };
    private static readonly string[] Styles    = { "Solid", "Slab", "Stringers", "Mono stringer", "Floating" };
    private static readonly string[] StylesRu  = { "Сплошная", "Монолитная плита", "На двух косоурах", "На центральном косоуре", "Парящие ступени" };
    private static readonly string[] Turns     = { "Left", "Right" };
    private static readonly string[] TurnsRu   = { "Налево", "Направо" };
    private static readonly string[] Rails     = { "None", "Outer", "Both" };
    private static readonly string[] RailsRu   = { "Нет", "Снаружи", "С двух сторон" };

    public ShapeParameter[] Parameters => new[]
    {
        new ShapeParameter { Id = "layout", Label = Lang.L("Layout", "Форма"), Default = "L-turn",
                             Type = ParameterType.Dropdown, DropdownValues = Layouts, DropdownLabels = Lang.L(Layouts, LayoutsRu) },
        new ShapeParameter { Id = "flights",     Label = Lang.L("Flights", "Маршей"),                 Default = 2,  Min = 1, Max = 256 },
        new ShapeParameter { Id = "flightSteps", Label = Lang.L("Steps per flight", "Ступеней в марше"), Default = 4,  Min = 1, Max = 512 },
        new ShapeParameter { Id = "width",       Label = Lang.L("Flight width", "Ширина марша"),       Default = 16, Min = 4, Max = 16384 },
        new ShapeParameter { Id = "rise",        Label = Lang.L("Step height", "Высота ступени"),      Default = 8,  Min = 1, Max = 256 },
        new ShapeParameter { Id = "tread",       Label = Lang.L("Step depth", "Глубина ступени"),      Default = 8,  Min = 1, Max = 256 },
        new ShapeParameter { Id = "corner", Label = Lang.L("Turn piece", "На повороте"), Default = "Landing",
                             Type = ParameterType.Dropdown, DropdownValues = Corners, DropdownLabels = Lang.L(Corners, CornersRu) },
        new ShapeParameter { Id = "turn",   Label = Lang.L("Turn", "Поворот"), Default = "Left",
                             Type = ParameterType.Dropdown, DropdownValues = Turns, DropdownLabels = Lang.L(Turns, TurnsRu) },
        new ShapeParameter { Id = "gap",         Label = Lang.L("Gap between flights (U)", "Проём между маршами (П)"), Default = 0, Min = 0, Max = 16384 },
        new ShapeParameter { Id = "style",  Label = Lang.L("Type", "Тип"), Default = "Solid",
                             Type = ParameterType.Dropdown, DropdownValues = Styles, DropdownLabels = Lang.L(Styles, StylesRu) },
        new ShapeParameter { Id = "railing", Label = Lang.L("Railing", "Перила"), Default = "None",
                             Type = ParameterType.Dropdown, DropdownValues = Rails, DropdownLabels = Lang.L(Rails, RailsRu) },
        new ShapeParameter { Id = "railHeight",  Label = Lang.L("Railing height", "Высота перил"),     Default = 14, Min = 4, Max = 256 },
        new ShapeParameter { Id = "thickness",   Label = Lang.L("Beam thickness", "Толщина брусьев"),  Default = 2,  Min = 1, Max = 128 },
    };

    private const byte TREAD = 1, STRUCT = 2, LANDING = 3, POST = 4, RAIL = 5, BALUSTER = 6;
    private const int SOLID = 0, SLAB = 1, STRINGERS = 2, MONO = 3, FLOATING = 4;

    // Local frame of one stair piece: u runs along f (climbing direction), v along r
    // (across the flight, v = 0 is the outer side, turns go toward +v). p is a lattice corner.
    private struct Frame
    {
        public int px, pz, fx, fz, rx, rz;
        public Frame(int px, int pz, int fx, int fz, int rx, int rz)
        { this.px = px; this.pz = pz; this.fx = fx; this.fz = fz; this.rx = rx; this.rz = rz; }
        public Frame Move(int du, int dv) => new Frame(px + du * fx + dv * rx, pz + du * fz + dv * rz, fx, fz, rx, rz);
    }

    private int W, R, d, n, T, tt, depth, gap, railH, railT, bw, style, K90, K180;
    private bool ro, ri, mirror;
    private GeneratedShape shape;
    private Dictionary<long, int> floors;   // top of whatever was already built in each column

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        int layout   = Math.Max(0, Array.IndexOf(Layouts, p.GetString("layout", "L-turn")));
        int flights  = GeneratorTools.Clamp(p.GetInt("flights", 2), 1, 256);
        n            = GeneratorTools.Clamp(p.GetInt("flightSteps", 4), 1, 512);
        W            = GeneratorTools.Clamp(p.GetInt("width", 16), 4, 16384);
        R            = GeneratorTools.Clamp(p.GetInt("rise", 8), 1, 256);
        d            = GeneratorTools.Clamp(p.GetInt("tread", 8), 1, 256);
        gap          = GeneratorTools.Clamp(p.GetInt("gap", 0), 0, 16384);
        T            = GeneratorTools.Clamp(p.GetInt("thickness", 2), 1, 128);
        railH        = GeneratorTools.Clamp(p.GetInt("railHeight", 14), 4, 256);
        style        = Math.Max(0, Array.IndexOf(Styles, p.GetString("style", "Solid")));
        int railMode = Math.Max(0, Array.IndexOf(Rails, p.GetString("railing", "None")));
        bool winders = p.GetString("corner", "Landing") == "Winders";
        mirror       = p.GetString("turn", "Left") == "Right";

        if (T > W / 4) T = Math.Max(1, W / 4);
        tt    = Math.Max(1, Math.Min(Math.Max(2, T), R));   // tread slab thickness
        depth = Math.Max(2 * T, R / 2 + T);                   // slab / stringer depth under the pitch line
        railT = Math.Max(2, T);
        bw    = Math.Max(1, T / 2);                           // baluster width
        ro    = railMode >= 1;
        ri    = railMode == 2;
        K90   = winders ? 3 : 1;
        K180  = winders ? 6 : 1;

        int totalSteps = layout == 3 ? 2 * n + 1
                       : flights * n + (flights - 1) * (layout == 0 ? 1 : layout == 1 ? K90 : K180);
        // Solid steps reach the ground only on the first loop; above other flights they are slabs.
        int groundSteps = style != SOLID ? 0
                        : layout == 1 ? Math.Min(totalSteps, 4 * (n + K90))
                        : layout == 2 ? Math.Min(totalSteps, 2 * n + K180)
                        : totalSteps;
        long slabBody = depth + tt + R;
        long estimate = railMode > 0 ? (long)totalSteps * d * (railH + railT) * T * 2 : 0;
        int st = 0;
        Action<long, int> add = (footprint, count) =>
        {
            for (int i = 0; i < count; i++, st++)
                estimate += footprint * (st < groundSteps ? (long)(st + 1) * R : slabBody);
        };
        if (layout == 3) { add(2L * W * d, n); add(4L * W * W, 1); add(2L * W * d, n); }
        else
            for (int i = 0; i < flights; i++)
            {
                add((long)W * d, n);
                if (i == flights - 1) break;
                if (layout == 0)      add((long)W * W, 1);
                else if (layout == 1) add((long)W * W / K90, K90);
                else                  add((long)W * (2 * W + gap) / K180, K180);
            }
        GeneratorTools.CheckVoxelBudget(estimate);

        shape = GeneratedShape.Sparse();
        shape.Palette[TREAD]    = new byte[] { 184, 134,  80, 255 };   // treads
        shape.Palette[STRUCT]   = new byte[] { 116,  78,  44, 255 };   // body / stringers
        shape.Palette[LANDING]  = new byte[] { 205, 165, 110, 255 };   // landings
        shape.Palette[POST]     = new byte[] {  86,  56,  32, 255 };   // posts
        shape.Palette[RAIL]     = new byte[] { 220, 180, 125, 255 };   // handrail
        shape.Palette[BALUSTER] = new byte[] {  70,  70,  78, 255 };   // balusters
        floors = new Dictionary<long, int>();

        var F = new Frame(0, 0, 0, 1, 1, 0);   // climb along +Z, turns toward +X
        int len = n * d;

        if (layout == 3) { Imperial(F, len); return shape; }

        int s = 0;
        for (int i = 0; i < flights; i++)
        {
            Flight(F, n, W, s, ro, ri);
            s += n;
            if (i == flights - 1) break;
            if (layout == 0)      { F = StraightLanding(F, len, s); s += 1; }
            else if (layout == 1) { F = Corner90(F, len, s);        s += K90; }
            else                  { F = Corner180(F, len, s);       s += K180; }
        }
        return shape;
    }

    // ---------- pieces ----------

    // Straight flight of `count` steps, `width` wide, starting above step index s0.
    private void Flight(Frame F, int count, int width, int s0, bool railOuter, bool railInner)
    {
        int run = count * d;
        double yA = s0 * R, yB = (s0 + count) * R;

        for (int u = 0; u < run; u++)
        {
            int top = (s0 + u / d + 1) * R;
            int tb  = top - tt;
            double lin = yA + (u + 0.5) / run * (yB - yA);
            int under = (int)Math.Round(lin - depth);
            switch (style)
            {
                case SOLID:
                {
                    int fl = FloorAt(F, u, u + 1, 0, width);
                    Box(F, u, u + 1, 0, width, fl == 0 ? 0 : Math.Max(fl, under), tb, STRUCT);
                    break;
                }
                case SLAB:
                    Box(F, u, u + 1, 0, width, under, tb, STRUCT);
                    break;
                case STRINGERS:
                    Box(F, u, u + 1, 0, T, under, tb, STRUCT);
                    Box(F, u, u + 1, width - T, width, under, tb, STRUCT);
                    break;
                case MONO:
                {
                    int c = width / 2;
                    Box(F, u, u + 1, c - T, c + T, under - R / 2, tb, STRUCT);
                    break;
                }
            }
        }

        for (int k = 0; k < count; k++)
        {
            int top = (s0 + k + 1) * R;
            Box(F, k * d, (k + 1) * d, 0, width, top - tt, top, TREAD);
        }
        for (int k = 0; k < count; k++)
            Mark(F, k * d, (k + 1) * d, 0, width, (s0 + k + 1) * R);

        if (railOuter) FlightRail(F, count, s0, 0, Math.Min(T, width));
        if (railInner) FlightRail(F, count, s0, Math.Max(0, width - T), width);
    }

    // Handrail parallel to the pitch, a post at each end and a baluster on every step.
    private void FlightRail(Frame F, int count, int s0, int v0, int v1)
    {
        int run = count * d;
        Func<double, double> ry = u => (s0 + 1) * R + (u - d / 2.0) * R / d + railH;
        for (int u = 0; u < run; u++)
        {
            double a = ry(u), b = ry(u + 1);
            Box(F, u, u + 1, v0, v1, (int)Math.Round(Math.Min(a, b)) - railT, (int)Math.Round(Math.Max(a, b)), RAIL);
        }
        for (int k = 0; k < count; k++)
        {
            int top = (s0 + k + 1) * R;
            int yr  = (int)Math.Round(ry(k * d + d / 2.0));
            bool end = k == 0 || k == count - 1;
            int wu = Math.Min(end ? T : bw, d);
            int wv = Math.Min(end ? v1 - v0 : bw, v1 - v0);
            int uc = k * d + (d - wu) / 2;
            int vc = v0 + (v1 - v0 - wv) / 2;
            Box(F, uc, uc + wu, vc, vc + wv, top, end ? yr : yr - railT, end ? POST : BALUSTER);
        }
    }

    private Frame StraightLanding(Frame F, int len, int s0)
    {
        var top = Platform(F, len, W, W, 0, 1, 1, s0);
        double y = (s0 + 1) * R + railH;
        if (ro) RailPath(F, new[] { new[] { 0, T, len, len + W, 1 } }, y, y, top);
        if (ri) RailPath(F, new[] { new[] { W - T, W, len, len + W, 1 } }, y, y, top);
        return F.Move(len + W, 0);
    }

    private Frame Corner90(Frame F, int len, int s0)
    {
        int K = K90;
        var top = Platform(F, len, W, W, W, Math.PI / 2, K, s0);
        double yA = (K <= 1 ? s0 + 1 : s0 + 0.5) * R + railH;
        double yB = (K <= 1 ? s0 + 1 : s0 + K + 0.5) * R + railH;
        if (ro) RailPath(F, new[] { new[] { 0, T, len, len + W, 1 }, new[] { len + W - T, len + W, 0, W, 0 } }, yA, yB, top);
        if (ri) Newel(F, len, W - T, top, Math.Max(yA, yB));
        // next flight leaves through the +v side of the square
        return new Frame(F.px + (len + W) * F.fx + W * F.rx, F.pz + (len + W) * F.fz + W * F.rz, F.rx, F.rz, -F.fx, -F.fz);
    }

    private Frame Corner180(Frame F, int len, int s0)
    {
        int K = K180;
        int span = 2 * W + gap;
        var top = Platform(F, len, W, span, W + gap / 2.0, Math.PI, K, s0);
        double yA = (K <= 1 ? s0 + 1 : s0 + 0.5) * R + railH;
        double yB = (K <= 1 ? s0 + 1 : s0 + K + 0.5) * R + railH;
        if (ro)
        {
            RailPath(F, new[] {
                new[] { 0, T, len, len + W, 1 },
                new[] { len + W - T, len + W, 0, span, 0 },
                new[] { span - T, span, len + W, len, 1 } }, yA, yB, top);
            if (gap > 0)   // edge of the well between the flights
                RailPath(F, new[] { new[] { len, len + T, W, W + gap, 0 } }, (yA + yB) / 2, (yA + yB) / 2, top);
        }
        if (ri)
        {
            Newel(F, len, W - T, top, yA);
            Newel(F, len, W + gap, top, yB);
        }
        // next flight runs back, beside this one
        return new Frame(F.px + len * F.fx + span * F.rx, F.pz + len * F.fz + span * F.rz, -F.fx, -F.fz, -F.rx, -F.rz);
    }

    // Wide central flight, a full-width landing, two flights back on both sides.
    private void Imperial(Frame F, int len)
    {
        int Wc = 2 * W;
        Flight(F, n, Wc, 0, ri, ri);
        int s = n;
        Frame L = F.Move(0, -W);
        int span = Wc + 2 * W;
        var top = Platform(L, len, W, span, 0, 1, 1, s);
        double y = (s + 1) * R + railH;
        if (ro) RailPath(L, new[] {
            new[] { 0, T, len, len + W, 1 },
            new[] { len + W - T, len + W, 0, span, 0 },
            new[] { span - T, span, len + W, len, 1 } }, y, y, top);
        s += 1;
        Frame lb = L.Move(len, 0), rb = L.Move(len, span);
        Flight(new Frame(lb.px, lb.pz, -L.fx, -L.fz,  L.rx,  L.rz), n, W, s, ro, ro);
        Flight(new Frame(rb.px, rb.pz, -L.fx, -L.fz, -L.rx, -L.rz), n, W, s, ro, ro);
    }

    // Landing or winders in u = [u0, u0+lenU), v = [0, spanV). With K > 1 the area is split
    // into K steps by angle around the pivot (u0, pivotV), sweeping `sweep` radians.
    // Returns the top height of any local cell.
    private Func<int, int, int> Platform(Frame F, int u0, int lenU, int spanV, double pivotV, double sweep, int K, int s0)
    {
        Func<int, int, int> topAt = (u, v) =>
        {
            if (K <= 1) return (s0 + 1) * R;
            double du = u + 0.5 - u0, dv = pivotV - (v + 0.5);
            int k = (int)(Math.Atan2(du, dv) / sweep * K);
            return (s0 + 1 + Math.Min(K - 1, Math.Max(0, k))) * R;
        };
        byte cap = K <= 1 ? LANDING : TREAD;

        // Posts first, so they stand on what was built before this piece.
        if (style == STRINGERS || style == MONO)
        {
            var posts = new List<int[]>();
            if (style == MONO)
            {
                int pw = Math.Min(2 * T, Math.Min(lenU, spanV));
                posts.Add(new[] { u0 + (lenU - pw) / 2, (spanV - pw) / 2, pw });
            }
            else
            {
                int cu = Math.Max(1, (int)Math.Ceiling((lenU - T) / (double)W));
                int cv = Math.Max(1, (int)Math.Ceiling((spanV - T) / (double)W));
                for (int i = 0; i <= cu; i++)
                    for (int j = 0; j <= cv; j++)
                        if (i == 0 || i == cu || j == 0 || j == cv)
                            posts.Add(new[] { u0 + i * (lenU - T) / cu, j * (spanV - T) / cv, T });
            }
            foreach (var q in posts)
            {
                int fl = FloorAt(F, q[0], q[0] + q[2], q[1], q[1] + q[2]);
                Box(F, q[0], q[0] + q[2], q[1], q[1] + q[2], fl, topAt(q[0], q[1]) - tt, POST);
            }
        }

        var marks = new List<int[]>();
        for (int u = u0; u < u0 + lenU; u++)
        {
            int vs = 0, top = topAt(u, 0);
            for (int v = 1; v <= spanV; v++)
            {
                int next = v < spanV ? topAt(u, v) : -1;
                if (next == top) continue;
                int tb = top - tt;
                if (style == SOLID || style == SLAB)
                {
                    int fl = FloorAt(F, u, u + 1, vs, v);
                    int bot = style == SOLID && fl == 0 ? 0 : Math.Max(fl, tb - depth);
                    Box(F, u, u + 1, vs, v, bot, tb, STRUCT);
                }
                Box(F, u, u + 1, vs, v, tb, top, cap);
                marks.Add(new[] { u, vs, v, top });
                vs = v; top = next;
            }
        }
        foreach (var m in marks) Mark(F, m[0], m[0] + 1, m[1], m[2], m[3]);
        return topAt;
    }

    // Handrail along a chain of edge bands. Each segment is { lo, hi, from, to, alongU }:
    // a band [lo, hi) across, walked from `from` to `to` (either direction). Height goes
    // linearly from yA to yB over the whole chain. Posts at segment starts and the chain end.
    private void RailPath(Frame F, int[][] segs, double yA, double yB, Func<int, int, int> topAt)
    {
        int total = 0;
        foreach (var g in segs) total += Math.Abs(g[3] - g[2]);
        if (total == 0) return;
        int s = 0;
        for (int gi = 0; gi < segs.Length; gi++)
        {
            var g = segs[gi];
            int lo = g[0], hi = g[1], from = g[2], to = g[3];
            bool alongU = g[4] == 1;
            int len = Math.Abs(to - from), dir = to > from ? 1 : -1;
            for (int i = 0; i < len; i++, s++)
            {
                int c = dir > 0 ? from + i : from - 1 - i;
                double a = yA + (yB - yA) * s / total, b = yA + (yB - yA) * (s + 1) / total;
                int yh = (int)Math.Round(Math.Max(a, b));
                int yl = (int)Math.Round(Math.Min(a, b)) - railT;
                int u0 = alongU ? c : lo, u1 = alongU ? c + 1 : hi;
                int v0 = alongU ? lo : c, v1 = alongU ? hi : c + 1;
                int floorTop = topAt(u0, v0);
                Box(F, u0, u1, v0, v1, yl, yh, RAIL);

                bool post = i < T || (gi == segs.Length - 1 && i >= len - T);
                if (post) Box(F, u0, u1, v0, v1, floorTop, yh, POST);
                else if (s % d == d / 2)
                {
                    int w = Math.Min(bw, hi - lo), bl = lo + (hi - lo - w) / 2;
                    if (alongU) Box(F, c, c + 1, bl, bl + w, floorTop, yl, BALUSTER);
                    else        Box(F, bl, bl + w, c, c + 1, floorTop, yl, BALUSTER);
                }
            }
        }
    }

    private void Newel(Frame F, int u, int v, Func<int, int, int> topAt, double yTop)
    {
        Box(F, u, u + T, v, v + T, topAt(u, v), (int)Math.Round(yTop), POST);
    }

    // ---------- low level ----------

    private void Rect(Frame F, int u0, int u1, int v0, int v1, out int x0, out int x1, out int z0, out int z1)
    {
        int ax = F.px + u0 * F.fx + v0 * F.rx, az = F.pz + u0 * F.fz + v0 * F.rz;
        int bx = F.px + u1 * F.fx + v1 * F.rx, bz = F.pz + u1 * F.fz + v1 * F.rz;
        x0 = Math.Min(ax, bx); x1 = Math.Max(ax, bx);
        z0 = Math.Min(az, bz); z1 = Math.Max(az, bz);
    }

    private void Box(Frame F, int u0, int u1, int v0, int v1, int y0, int y1, byte c)
    {
        if (u1 <= u0 || v1 <= v0) return;
        Rect(F, u0, u1, v0, v1, out int x0, out int x1, out int z0, out int z1);
        Put(x0, x1, y0, y1, z0, z1, c);
    }

    private void Put(int x0, int x1, int y0, int y1, int z0, int z1, byte c)
    {
        if (mirror) { int t = x0; x0 = -x1; x1 = -t; }
        y0 = Math.Max(0, y0);
        if (x1 <= x0 || y1 <= y0 || z1 <= z0) return;
        shape.FillBox(x0, y0, z0, x1, y1, z1, c);
    }

    private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

    private int FloorAt(Frame F, int u0, int u1, int v0, int v1)
    {
        Rect(F, u0, u1, v0, v1, out int x0, out int x1, out int z0, out int z1);
        int best = 0;
        for (int x = x0; x < x1; x++)
            for (int z = z0; z < z1; z++)
                if (floors.TryGetValue(Key(x, z), out int f) && f > best) best = f;
        return best;
    }

    private void Mark(Frame F, int u0, int u1, int v0, int v1, int top)
    {
        Rect(F, u0, u1, v0, v1, out int x0, out int x1, out int z0, out int z1);
        for (int x = x0; x < x1; x++)
            for (int z = z0; z < z1; z++)
            {
                long k = Key(x, z);
                if (!floors.TryGetValue(k, out int f) || f < top) floors[k] = top;
            }
    }
}
