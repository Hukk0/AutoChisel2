// ============================================================================
// Statue posing — turns the parts of a player statue (built on the "proto statue" frame) into a pose.
// Not a generator by itself: shared by the player statue and the game model below.
//
// The statue is cut into body parts by the proto statue layout (13 x 32 x 7 voxels):
//   legs   x 3-5 (right) and 7-9 (left), y 0-11, z 1-5
//   arms   x 0-2 (right) and 10-12 (left), y 10-23, z 2-4
//   torso  x 3-9, y 12-23, z 1-5 (pelvis below y 17, chest above)
//   head   y 24 and up (neck y 24, head 7 x 7 x 7)
// Coordinates: X = width (the statue's right hand is at low X), Y = up, the face looks to +Z.
// Hair, hats, cloaks and other extras go with the part they touch by these zones.
//
// Poses come from the game's own player animations (seraph shape): the generator reads the
// key frames, works out how far every bone turned from its rest pose and turns the statue's
// parts by the same angles around the proto joints (shoulder, elbow, hip, knee, waist, neck).
// Hand-set angles are added on top. Bends leave wedges at the joints; those are filled with
// in-between turns of the part's end.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AutomaticChiselling;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using OGL = OpenTK.Graphics.OpenGL;
using SP = StatuePoseGenerator;
using V3 = StatuePoseGenerator.V3;
using M3 = StatuePoseGenerator.M3;

public class StatuePoseGenerator
{
    // animation code, English, Russian; the moment shown by default is found by PeakFrame
    static readonly (string code, string en, string ru)[] Poses =
    {
        ("none", "Standing straight", "Стоит прямо"),
        ("wave", "Waves a hand", "Машет рукой"),
        ("cheer", "Cheers", "Ликует"),
        ("shrug", "Shrugs", "Пожимает плечами"),
        ("facepalm", "Facepalm", "Рука-лицо"),
        ("bow", "Bows", "Кланяется"),
        ("laugh", "Laughs", "Смеётся"),
        ("cry", "Cries", "Плачет"),
        ("rage", "Rages", "Злится"),
        ("nod", "Nods", "Кивает"),
        ("headscratch", "Scratches the head", "Чешет затылок"),
        ("stretch", "Stretches", "Потягивается"),
        ("yawn", "Yawns", "Зевает"),
        ("talk", "Talks", "Разговаривает"),
        ("lookaround", "Looks around", "Оглядывается"),
        ("coldidle", "Freezing", "Мёрзнет"),
        ("protecteyes", "Shields the eyes", "Прикрывает глаза"),
        ("sitidle", "Sits on a chair", "Сидит на стуле"),
        ("sitflooridle", "Sits on the floor", "Сидит на полу"),
        ("sneakidle", "Sneaks", "Крадётся"),
        ("walk", "Walks", "Шагает"),
        ("sprint", "Runs", "Бежит"),
        ("lie", "Lies down", "Лежит"),
        ("holdbothhands", "Holds something in both hands", "Держит обеими руками"),
        ("holdunderarm", "Holds under the arm", "Держит под мышкой"),
        ("bowaim", "Aims a bow", "Целится из лука"),
        ("throwaim", "Ready to throw", "Замах для броска"),
        ("raiseshield-left", "Raises a shield", "Поднимает щит"),
        ("swordhit", "Sword strike", "Удар мечом"),
        ("smithing", "Smithing", "Куёт"),
        ("axechop", "Chops with an axe", "Рубит топором"),
        ("pickaxe", "Mines with a pickaxe", "Бьёт киркой"),
        ("hoe", "Hoes", "Работает мотыгой"),
        ("drink", "Drinks", "Пьёт"),
        ("eat", "Eats", "Ест"),
        ("fishingpole-idle", "Fishing", "Рыбачит"),
        ("woundedidle", "Wounded", "Ранен"),
        ("hurtpose", "Hurt", "От боли"),
    };

    /// <summary>Up to this many voxels in the box around a model it is worked out voxel by voxel; above, by cells of 16³
    /// (many times faster and lighter, and at such sizes it looks the same).</summary>
    internal const long MaxDense = 16L * 1024 * 1024;

    /// <summary>At this size a model one block big becomes 1024 blocks.</summary>
    const double MaxScale = 1024;

    /// <summary>The typed size field shared by the statue generators and the game model: 0.1…1024, fractions too.
    /// "-" / "+" step by 0.1 below 1, 0.5 up to 10, 5 above.</summary>
    internal static ShapeParameter ScaleParam(string def) => new ShapeParameter
    {
        Id = "scale", Type = ParameterType.TextInput, Default = def, MaxLength = 6, Placeholder = "0,1 … 1024",
        Label = Lang.L("Size (0.1–1024)", "Масштаб (0,1–1024)"),
        Step = 0.5, StepGrows = true, NumMin = 0.1, NumMax = MaxScale
    };

    /// <summary>The typed size: "1,5" and "1.5" both work; clamped to 0.1…1024, anything unreadable is the default.</summary>
    internal static double ReadScale(Dictionary<string, object> p, double def)
    {
        string s = (p.GetString("scale", "") ?? "").Trim().Replace(',', '.').Replace("×", "").Replace("x", "").Trim();
        if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
            || double.IsNaN(v) || double.IsInfinity(v)) v = def;
        return Math.Round(Math.Max(0.1, Math.Min(MaxScale, v)), 3);
    }

    /// <summary>Pose, moment, mirror, the given scale, joints and the hand-set angles (shared with the player statue).</summary>
    internal static ShapeParameter[] PoseParameters(ShapeParameter scale, string defaultPose)
    {
        {
            var codes = new string[Poses.Length];
            var en = new string[Poses.Length];
            var ru = new string[Poses.Length];
            for (int i = 0; i < Poses.Length; i++) { codes[i] = Poses[i].code; en[i] = Poses[i].en; ru[i] = Poses[i].ru; }
            return new[]
            {
                Drop("pose", Lang.L("Pose / emote", "Поза / эмоция"), defaultPose, codes, Lang.L(en, ru)),
                Num("phase", Lang.L("Moment of the animation, % (0 = best)", "Момент анимации, % (0 = лучший)"), 0, 0, 100),
                Check("mirror", Lang.L("Mirror (other hand)", "Зеркально (другой рукой)"), false),
                scale,
                Check("joints", Lang.L("Fill bent joints", "Заполнять сгибы суставов"), true),
                Num("headTurn", Lang.L("Head: turn, ° (+ to its left)", "Голова: поворот, ° (+ влево от неё)"), 0, -90, 90),
                Num("headNod", Lang.L("Head: nod, ° (+ down)", "Голова: наклон вперёд, ° (+ вниз)"), 0, -60, 60),
                Num("headTilt", Lang.L("Head: tilt to the shoulder, °", "Голова: наклон к плечу, °"), 0, -45, 45),
                Num("bodyLean", Lang.L("Torso: lean forward, °", "Корпус: наклон вперёд, °"), 0, -45, 90),
                Num("bodyTwist", Lang.L("Torso: twist, ° (+ to its left)", "Корпус: поворот, ° (+ влево)"), 0, -90, 90),
                Num("armRFwd", Lang.L("Right arm: raise forward, °", "Правая рука: вперёд-вверх, °"), 0, -90, 180),
                Num("armRSide", Lang.L("Right arm: raise sideways, °", "Правая рука: в сторону, °"), 0, -20, 180),
                Num("elbowR", Lang.L("Right elbow: bend, °", "Правый локоть: сгиб, °"), 0, 0, 150),
                Num("armLFwd", Lang.L("Left arm: raise forward, °", "Левая рука: вперёд-вверх, °"), 0, -90, 180),
                Num("armLSide", Lang.L("Left arm: raise sideways, °", "Левая рука: в сторону, °"), 0, -20, 180),
                Num("elbowL", Lang.L("Left elbow: bend, °", "Левый локоть: сгиб, °"), 0, 0, 150),
                Num("legRFwd", Lang.L("Right leg: forward, °", "Правая нога: вперёд, °"), 0, -60, 120),
                Num("kneeR", Lang.L("Right knee: bend, °", "Правое колено: сгиб, °"), 0, 0, 150),
                Num("legLFwd", Lang.L("Left leg: forward, °", "Левая нога: вперёд, °"), 0, -60, 120),
                Num("kneeL", Lang.L("Left knee: bend, °", "Левое колено: сгиб, °"), 0, 0, 150),
            };
        }
    }

    internal static ShapeParameter Drop(string id, string label, string def, string[] values, string[] labels) =>
        new ShapeParameter { Id = id, Label = label, Type = ParameterType.Dropdown, Default = def, DropdownValues = values, DropdownLabels = labels };
    internal static ShapeParameter Num(string id, string label, int def, int min, int max) =>
        new ShapeParameter { Id = id, Label = label, Default = def, Min = min, Max = max };
    internal static ShapeParameter Check(string id, string label, bool def) =>
        new ShapeParameter { Id = id, Label = label, Type = ParameterType.Checkbox, Default = def };

    // ===================================================================== game animations

    /// <summary>Path of seraph-faceless.json, used when the game's assets can't be asked (headless tests).</summary>
    public static string SeraphFile;

    static readonly object seraphLock = new object();
    static Seraph seraph;

    public void PrepareOnMainThread(ICoreClientAPI capi, Dictionary<string, object> parameters)
    {
        lock (seraphLock)
        {
            if (seraph != null) return;
            try
            {
                IAsset asset = capi.Assets.TryGet(new AssetLocation("game", "shapes/entity/humanoid/seraph-faceless.json"))
                    ?? capi.Assets.TryGet(new AssetLocation("game", "shapes/entity/humanoid/seraph.json"));
                if (asset != null) seraph = Seraph.Parse(asset.ToText());
            }
            catch (Exception e) { capi.Logger.Warning("[AutoChisel] Statue pose: can't read the player shape: " + e.Message); }
        }
    }

    internal static Seraph GetSeraph()
    {
        lock (seraphLock)
        {
            if (seraph == null && !string.IsNullOrEmpty(SeraphFile) && File.Exists(SeraphFile))
                seraph = Seraph.Parse(File.ReadAllText(SeraphFile));
            return seraph;
        }
    }

    internal class SEl
    {
        public string Name;
        public double RX, RY, RZ;
        public SEl Parent;
        public List<SEl> Children = new List<SEl>();
    }

    internal class KeyEl { public double? RX, RY, RZ; }

    internal class SAnim
    {
        public int Frames;
        public List<(int frame, Dictionary<string, KeyEl> els)> Keys = new List<(int, Dictionary<string, KeyEl>)>();
    }

    internal class Seraph
    {
        public Dictionary<string, SEl> Els = new Dictionary<string, SEl>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, SAnim> Anims = new Dictionary<string, SAnim>(StringComparer.OrdinalIgnoreCase);

        public static Seraph Parse(string json)
        {
            var root = JObject.Parse(json, new JsonLoadSettings { CommentHandling = CommentHandling.Ignore });
            var s = new Seraph();
            if (root["elements"] is JArray els) foreach (JToken e in els) s.AddEl(e, null);
            if (root["animations"] is JArray anims)
                foreach (JToken a in anims)
                {
                    string code = (string)a["code"] ?? (string)a["name"];
                    if (code == null) continue;
                    var an = new SAnim { Frames = Math.Max(1, (int?)a["quantityframes"] ?? 1) };
                    if (a["keyframes"] is JArray kfs)
                        foreach (JToken kf in kfs)
                        {
                            var d = new Dictionary<string, KeyEl>(StringComparer.OrdinalIgnoreCase);
                            if (kf["elements"] is JObject eo)
                                foreach (var prop in eo.Properties())
                                {
                                    JToken v = prop.Value;
                                    d[prop.Name] = new KeyEl { RX = (double?)v["rotationX"], RY = (double?)v["rotationY"], RZ = (double?)v["rotationZ"] };
                                }
                            an.Keys.Add(((int?)kf["frame"] ?? 0, d));
                        }
                    if (an.Keys.Count > 0) s.Anims[code] = an;
                }
            return s;
        }

        void AddEl(JToken e, SEl parent)
        {
            var el = new SEl
            {
                Name = (string)e["name"] ?? "",
                RX = (double?)e["rotationX"] ?? 0,
                RY = (double?)e["rotationY"] ?? 0,
                RZ = (double?)e["rotationZ"] ?? 0,
                Parent = parent
            };
            parent?.Children.Add(el);
            if (!Els.ContainsKey(el.Name)) Els[el.Name] = el;
            if (e["children"] is JArray ch) foreach (JToken c in ch) AddEl(c, el);
        }

        /// <summary>Rotation of an element at a frame, interpolated like the game does (Animation.GenerateFrameForElement).</summary>
        public static bool PoseRotation(SAnim an, string el, int frame, out double rx, out double ry, out double rz)
        {
            rx = ry = rz = 0;
            int n = an.Keys.Count, right = -1;
            for (int i = 0; i < n; i++)
            {
                if (!IsSet(an, i, el)) continue;
                if (right == -1) right = i;
                if (an.Keys[i].frame > frame) { right = i; break; }
            }
            if (right == -1) return false;
            int left = -1;
            for (int i = 0; i < n; i++)
            {
                int k = ((right - i - 1) % n + n) % n;
                if (IsSet(an, k, el)) { left = k; break; }
            }
            if (left == -1) left = right;
            KeyEl a = an.Keys[left].els[el], b = an.Keys[right].els[el];
            int fa = an.Keys[left].frame, fb = an.Keys[right].frame;
            double t;
            if (left == right) t = 0;
            else if (fb < fa) t = (double)(((frame - fa) % an.Frames + an.Frames) % an.Frames) / (fb + (an.Frames - fa));
            else t = (double)(frame - fa) / (fb - fa);
            rx = Lerp(a.RX ?? 0, b.RX ?? 0, t);
            ry = Lerp(a.RY ?? 0, b.RY ?? 0, t);
            rz = Lerp(a.RZ ?? 0, b.RZ ?? 0, t);
            return true;
        }

        static bool IsSet(SAnim an, int i, string el) =>
            an.Keys[i].els.TryGetValue(el, out var k) && (k.RX.HasValue || k.RY.HasValue || k.RZ.HasValue);

        static double Lerp(double a, double b, double t) => a + (b - a) * t;

        /// <summary>World rotation of an element: rest angles plus the pose angles, parent first (animation version 0).</summary>
        public M3 World(SEl el, SAnim an, int frame)
        {
            M3 local;
            double px = 0, py = 0, pz = 0;
            if (an != null) PoseRotation(an, el.Name, frame, out px, out py, out pz);
            local = M3.XYZ(el.RX + px, el.RY + py, el.RZ + pz);
            return el.Parent == null ? local : World(el.Parent, an, frame) * local;
        }
    }

    // ===================================================================== rotation math

    internal struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, double k) => new V3(a.X * k, a.Y * k, a.Z * k);
        public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public double this[int k] => k == 0 ? X : k == 1 ? Y : Z;
    }

    internal struct M3
    {
        public double A, B, C, D, E, F, G, H, I; // rows: (A B C) (D E F) (G H I)

        public static M3 Id => new M3 { A = 1, E = 1, I = 1 };

        public static M3 Diag(double x, double y, double z) => new M3 { A = x, E = y, I = z };

        /// <summary>Inverse of any non-degenerate matrix (scaled boxes too); a flat one gets a tiny thickness instead.</summary>
        public M3 Inv()
        {
            double det = A * (E * I - F * H) - B * (D * I - F * G) + C * (D * H - E * G);
            if (Math.Abs(det) < 1e-12) det = det < 0 ? -1e-12 : 1e-12;
            double k = 1 / det;
            return new M3
            {
                A = (E * I - F * H) * k, B = (C * H - B * I) * k, C = (B * F - C * E) * k,
                D = (F * G - D * I) * k, E = (A * I - C * G) * k, F = (C * D - A * F) * k,
                G = (D * H - E * G) * k, H = (B * G - A * H) * k, I = (A * E - B * D) * k
            };
        }

        public static M3 operator *(M3 m, M3 n) => new M3
        {
            A = m.A * n.A + m.B * n.D + m.C * n.G, B = m.A * n.B + m.B * n.E + m.C * n.H, C = m.A * n.C + m.B * n.F + m.C * n.I,
            D = m.D * n.A + m.E * n.D + m.F * n.G, E = m.D * n.B + m.E * n.E + m.F * n.H, F = m.D * n.C + m.E * n.F + m.F * n.I,
            G = m.G * n.A + m.H * n.D + m.I * n.G, H = m.G * n.B + m.H * n.E + m.I * n.H, I = m.G * n.C + m.H * n.F + m.I * n.I
        };

        public static V3 operator *(M3 m, V3 v) => new V3(m.A * v.X + m.B * v.Y + m.C * v.Z, m.D * v.X + m.E * v.Y + m.F * v.Z, m.G * v.X + m.H * v.Y + m.I * v.Z);

        public M3 T => new M3 { A = A, B = D, C = G, D = B, E = E, F = H, G = C, H = F, I = I };

        public static M3 Rx(double deg)
        {
            double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return new M3 { A = 1, E = c, F = -s, H = s, I = c };
        }

        public static M3 Ry(double deg)
        {
            double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return new M3 { A = c, C = s, E = 1, G = -s, I = c };
        }

        public static M3 Rz(double deg)
        {
            double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return new M3 { A = c, B = -s, D = s, E = c, I = 1 };
        }

        /// <summary>Same as the game's Mat4f.RotateByXYZ: Rx · Ry · Rz.</summary>
        public static M3 XYZ(double x, double y, double z) => Rx(x) * Ry(y) * Rz(z);

        /// <summary>Rotation part of the way from identity to m (t = 0..1).</summary>
        public M3 Part(double t)
        {
            double tr = A + E + I;
            double ang = Math.Acos(Math.Max(-1, Math.Min(1, (tr - 1) / 2)));
            if (ang < 1e-6) return Id;
            V3 ax;
            if (Math.PI - ang < 1e-3)
            {
                // 180°: axis from the diagonal
                double x = Math.Sqrt(Math.Max(0, (A + 1) / 2)), y = Math.Sqrt(Math.Max(0, (E + 1) / 2)), z = Math.Sqrt(Math.Max(0, (I + 1) / 2));
                if (B < 0) y = -y;
                if (C < 0) z = -z;
                ax = new V3(x, y, z);
            }
            else ax = new V3(H - F, C - G, D - B);
            double len = Math.Sqrt(ax.X * ax.X + ax.Y * ax.Y + ax.Z * ax.Z);
            if (len < 1e-9) return Id;
            ax = ax * (1 / len);
            return AxisAngle(ax, ang * t);
        }

        public static M3 AxisAngle(V3 a, double r)
        {
            double c = Math.Cos(r), s = Math.Sin(r), k = 1 - c;
            return new M3
            {
                A = c + a.X * a.X * k, B = a.X * a.Y * k - a.Z * s, C = a.X * a.Z * k + a.Y * s,
                D = a.Y * a.X * k + a.Z * s, E = c + a.Y * a.Y * k, F = a.Y * a.Z * k - a.X * s,
                G = a.Z * a.X * k - a.Y * s, H = a.Z * a.Y * k + a.X * s, I = c + a.Z * a.Z * k
            };
        }
    }

    /// <summary>Seraph axes → statue axes: the seraph looks to -X with its right hand at -Z, the statue looks to +Z with its right hand at -X.</summary>
    internal static readonly M3 SerToStatue = new M3 { C = 1, E = 1, G = -1 };

    // ===================================================================== statue bones

    internal const int Pelvis = 0, Chest = 1, Head = 2, UArmR = 3, LArmR = 4, UArmL = 5, LArmL = 6, ThighR = 7, ShinR = 8, ThighL = 9, ShinL = 10, BoneCount = 11;
    internal static readonly int[] ParentOf = { -1, Pelvis, Chest, Chest, UArmR, Chest, UArmL, Pelvis, ThighR, Pelvis, ThighL };
    internal static readonly string[] SeraphBone = { "LowerTorso", "UpperTorso", "Head", "UpperArmR", "LowerArmR", "UpperArmL", "LowerArmL", "UpperFootR", "LowerFootR", "UpperFootL", "LowerFootL" };
    static readonly int[] MirrorOf = { Pelvis, Chest, Head, UArmL, LArmL, UArmR, LArmR, ThighL, ShinL, ThighR, ShinR };

    /// <summary>Parts drawn first win where parts overlap: limbs and head stay whole where they cross the torso.</summary>
    internal static readonly int[] DrawOrder = { Head, LArmR, LArmL, UArmR, UArmL, ShinR, ShinL, ThighR, ThighL, Chest, Pelvis };

    /// <summary>Joint of each part in proto statue units (a voxel covers [v, v+1]).</summary>
    internal static readonly V3[] Pivot =
    {
        new V3(6.5, 12, 3.5),    // pelvis: hips
        new V3(6.5, 17, 3.5),    // chest: waist
        new V3(6.5, 24.5, 3.5),  // head: neck
        new V3(1.5, 22.5, 3.5),  // right shoulder
        new V3(1.5, 17, 3.5),    // right elbow
        new V3(11.5, 22.5, 3.5), // left shoulder
        new V3(11.5, 17, 3.5),   // left elbow
        new V3(4.5, 11, 3.5),    // right hip
        new V3(4.5, 6, 3.5),     // right knee
        new V3(8.5, 11, 3.5),    // left hip
        new V3(8.5, 6, 3.5),     // left knee
    };

    // ===================================================================== statue voxels

    internal class Statue
    {
        public int NX, NY, NZ;
        public byte[] Col;          // x, y, z → palette index
        public byte[][] Palette;
        public double Unit = 1;      // statue voxels per proto voxel
        public double OX, OZ;        // statue position of the proto frame's x = 0, z = 0 (in statue voxels)
        public int Idx(int x, int y, int z) => (x * NY + y) * NZ + z;
    }

    // ===================================================================== posing

    /// <summary>
    /// Turns the statue's parts into the pose from the parameters (animation, mirror, hand-set angles) and builds
    /// the shape. owner: body part + 1 of every statue voxel (0 = none); piv: joints in statue voxels.
    /// </summary>
    internal static GeneratedShape PoseStatue(Statue st, byte[] owner, V3[] piv, Dictionary<string, object> p)
    {
        var c = new PlayerStatueGenerator.Cells { NX = st.NX, NY = st.NY, NZ = st.NZ, CX = (st.NX + 15) >> 4, CY = (st.NY + 15) >> 4, CZ = (st.NZ + 15) >> 4, Palette = st.Palette, Unit = st.Unit };
        c.Own = new byte[c.CX * c.CY * c.CZ][];
        c.Col = new byte[c.Own.Length][];
        Parallel.For(0, c.Own.Length, ci =>
        {
            int x0 = ci / (c.CY * c.CZ) * 16, y0 = ci / c.CZ % c.CY * 16, z0 = ci % c.CZ * 16, n = 0;
            byte[] own = null, col = null;
            for (int x = x0; x < Math.Min(x0 + 16, st.NX); x++)
                for (int y = y0; y < Math.Min(y0 + 16, st.NY); y++)
                    for (int z = z0; z < Math.Min(z0 + 16, st.NZ); z++)
                    {
                        int i = st.Idx(x, y, z);
                        if (owner[i] == 0 || st.Col[i] == 0) continue;
                        if (own == null) { own = new byte[4096]; col = new byte[4096]; }
                        int li = ((x & 15) << 8) | ((y & 15) << 4) | (z & 15);
                        own[li] = owner[i];
                        col[li] = st.Col[i];
                        n++;
                    }
            if (n == 0) return;
            c.Own[ci] = PlayerStatueGenerator.Cells.Shared(own, n);
            c.Col[ci] = PlayerStatueGenerator.Cells.Shared(col, n);
        });
        return PoseCells(c, piv, p, true);
    }

    /// <summary>
    /// Posing for a model in cells of 16³. Every output cell is worked out on its own, so they go in parallel; cells
    /// deep inside a part are taken as a whole (exact = only when their colour is the same all around).
    /// </summary>
    internal static GeneratedShape PoseCells(PlayerStatueGenerator.Cells st, V3[] piv, Dictionary<string, object> p, bool exact)
    {
        bool joints = p.GetBool("joints", true);
        PoseTurns(p, piv, out M3[] rot, out V3[] pivNow);

        // ---- each part's box and the parts in every cell
        var lo = new int[BoneCount, 3];
        var hi = new int[BoneCount, 3];
        for (int b = 0; b < BoneCount; b++) { lo[b, 0] = lo[b, 1] = lo[b, 2] = int.MaxValue; hi[b, 0] = hi[b, 1] = hi[b, 2] = int.MinValue; }
        int CX = st.CX, CY = st.CY, CZ = st.CZ;
        var has = new ushort[st.Own.Length];
        // for cells that are not all one part: the blocks of 4³ with any voxel of part b (b * 2) and full of it (b * 2 + 1)
        var blocks = new ulong[st.Own.Length][];
        Parallel.For(0, has.Length, ci =>
        {
            byte[] c = st.Own[ci];
            if (c == null) return;
            if (PlayerStatueGenerator.Cells.IsFull(c)) { has[ci] = (ushort)(1 << (c[0] - 1)); return; }
            int m = 0;
            var bits = new ulong[BoneCount * 2];
            Span<int> votes = stackalloc int[256];
            for (int b = 0; b < 64; b++)
            {
                int at = ((b >> 4) << 10) | (((b >> 2) & 3) << 6) | ((b & 3) << 2);
                votes.Clear();
                for (int x = 0; x < 4; x++) for (int y = 0; y < 4; y++) for (int z = 0; z < 4; z++) votes[c[at + ((x << 8) | (y << 4) | z)]]++;
                for (int k = 0; k < BoneCount; k++)
                {
                    if (votes[k + 1] == 0) continue;
                    m |= 1 << k;
                    bits[k * 2] |= 1UL << b;
                    if (votes[k + 1] == 64) bits[k * 2 + 1] |= 1UL << b;
                }
            }
            blocks[ci] = bits;
            has[ci] = (ushort)m;
        });
        for (int ci = 0; ci < has.Length; ci++)
        {
            if (has[ci] == 0) continue;
            int x = ci / (CY * CZ) * 16, y = ci / CZ % CY * 16, z = ci % CZ * 16;
            bool look = false;
            for (int b = 0; b < BoneCount && !look; b++)
                look = (has[ci] >> b & 1) != 0 && !(x >= lo[b, 0] && x + 15 <= hi[b, 0] && y >= lo[b, 1] && y + 15 <= hi[b, 1] && z >= lo[b, 2] && z + 15 <= hi[b, 2]);
            if (!look) continue;
            byte[] c = st.Own[ci];
            for (int i = 0; i < 4096; i++)
            {
                if (c[i] == 0) continue;
                int b = c[i] - 1, vx = x + (i >> 8), vy = y + ((i >> 4) & 15), vz = z + (i & 15);
                if (vx < lo[b, 0]) lo[b, 0] = vx; if (vx > hi[b, 0]) hi[b, 0] = vx;
                if (vy < lo[b, 1]) lo[b, 1] = vy; if (vy > hi[b, 1]) hi[b, 1] = vy;
                if (vz < lo[b, 2]) lo[b, 2] = vz; if (vz > hi[b, 2]) hi[b, 2] = vz;
            }
        }
        OutputBox(lo, hi, rot, piv, pivNow, out int[,] tlo, out int[,] thi, out int ox0, out int oy0, out int oz0, out int NX, out int NY, out int NZ);

        // ---- what is drawn, first come first served: the parts, then the joint wedges
        var passes = new List<PosePass>();
        foreach (int b in DrawOrder)
            if (lo[b, 0] != int.MaxValue) passes.Add(new PosePass(b, rot[b], piv[b], pivNow[b], tlo, thi, 0, -1));
        if (joints)
            foreach (int b in DrawOrder)
            {
                int par = ParentOf[b];
                if (par < 0 || lo[b, 0] == int.MaxValue) continue;
                M3 rel = rot[par].T * rot[b];
                for (int k = 1; k <= 5; k++)
                    passes.Add(new PosePass(b, rot[par] * rel.Part(k / 6.0), piv[b], pivNow[b], tlo, thi, (int)Math.Ceiling(4 * st.Unit), piv[b].Y));
            }

        double band = 2 * st.Unit;
        int TX = (NX + 15) >> 4, TY = (NY + 15) >> 4, TZ = (NZ + 15) >> 4;
        var res = new byte[TX * TY * TZ][];
        Parallel.For(0, res.Length, ti =>
        {
            int X0 = ti / (TY * TZ) * 16, Y0 = ti / TZ % TY * 16, Z0 = ti % TZ * 16;
            byte[] r = null;
            int filled = 0;
            foreach (PosePass q in passes)
            {
                if (X0 + ox0 > q.X1 || X0 + 15 + ox0 < q.X0 || Y0 + oy0 > q.Y1 || Y0 + 15 + oy0 < q.Y0 || Z0 + oz0 > q.Z1 || Z0 + 15 + oz0 < q.Z0) continue;
                // where this cell lies in the standing statue
                M3 inv = q.Inv;
                V3 mid = inv * (new V3(X0 + ox0 + 8, Y0 + oy0 + 8, Z0 + oz0 + 8) - q.PivNow) + q.Piv;
                double ex = 8 * (Math.Abs(inv.A) + Math.Abs(inv.B) + Math.Abs(inv.C)) + 0.01, ey = 8 * (Math.Abs(inv.D) + Math.Abs(inv.E) + Math.Abs(inv.F)) + 0.01, ez = 8 * (Math.Abs(inv.G) + Math.Abs(inv.H) + Math.Abs(inv.I)) + 0.01;
                if (q.BandY >= 0 && (mid.Y - ey > q.BandY + band || mid.Y + ey < q.BandY - band)) continue;
                int ax = (int)Math.Floor(mid.X - ex) >> 4, bx = (int)Math.Floor(mid.X + ex) >> 4, ay = (int)Math.Floor(mid.Y - ey) >> 4, by = (int)Math.Floor(mid.Y + ey) >> 4, az = (int)Math.Floor(mid.Z - ez) >> 4, bz = (int)Math.Floor(mid.Z + ez) >> 4;
                bool any = false, full = q.BandY < 0;
                byte[] hue = null;
                for (int x = ax; x <= bx; x++)
                    for (int y = ay; y <= by; y++)
                        for (int z = az; z <= bz; z++)
                        {
                            if (x < 0 || y < 0 || z < 0 || x >= CX || y >= CY || z >= CZ) { full = false; continue; }
                            int ci = (x * CY + y) * CZ + z;
                            if ((has[ci] >> q.Bone & 1) != 0) any = true;
                            if (full && !(has[ci] == 1 << q.Bone && PlayerStatueGenerator.Cells.IsFull(st.Own[ci]))) full = false;
                            if (full && exact)
                            {
                                if (hue == null) hue = st.Col[ci];
                                full = ReferenceEquals(hue, st.Col[ci]) && PlayerStatueGenerator.Cells.IsFull(hue);
                            }
                        }
                if (!any) continue;
                if (full)
                {
                    int mx = (int)Math.Floor(mid.X), my = (int)Math.Floor(mid.Y), mz = (int)Math.Floor(mid.Z);
                    byte one = st.Col[((mx >> 4) * CY + (my >> 4)) * CZ + (mz >> 4)][((mx & 15) << 8) | ((my & 15) << 4) | (mz & 15)];
                    if (r == null) r = GeneratorTools.FullCell(one);
                    else for (int i = 0; i < 4096; i++) if (r[i] == 0) r[i] = one;
                    filled = 4096;
                    break;
                }
                if (r == null) r = new byte[4096];
                filled += DrawCell(st, has, blocks, exact, q, band, r, X0, Y0, Z0, ox0, oy0, oz0, NX, NY, NZ);
                if (filled == 4096) break;
            }
            if (filled > 0) res[ti] = PlayerStatueGenerator.Cells.Shared(r, filled);
        });

        // ---- out: standing on y = 0
        var done = new PlayerStatueGenerator.Cells { NX = NX, NY = NY, NZ = NZ, CX = TX, CY = TY, CZ = TZ, Col = res, Palette = st.Palette, Unit = st.Unit };
        if (!done.Bounds(out _, out int minY, out _, out _, out _, out _)) minY = 0;
        return done.ToShape(0, minY, 0, NX, NY - minY, NZ, 0);
    }

    /// <summary>One part to paint, turned about its joint (moved to PivNow). BandY &gt;= 0: a joint wedge, only the part's
    /// end near the joint (within 2 proto voxels of that height).</summary>
    sealed class PosePass
    {
        public readonly int Bone, X0, Y0, Z0, X1, Y1, Z1;
        public readonly M3 Inv;
        public readonly V3 Piv, PivNow;
        public readonly double BandY;

        public PosePass(int b, M3 r, V3 piv, V3 pivNow, int[,] tlo, int[,] thi, int pad, double bandY)
        {
            Bone = b; Inv = r.T; Piv = piv; PivNow = pivNow; BandY = bandY;
            X0 = tlo[b, 0] - pad; Y0 = tlo[b, 1] - pad; Z0 = tlo[b, 2] - pad;
            X1 = thi[b, 0] + pad; Y1 = thi[b, 1] + pad; Z1 = thi[b, 2] + pad;
        }
    }

    /// <summary>
    /// Paints a part into the empty voxels of one output cell; returns how many it filled. Every output voxel is looked
    /// up back in the statue (no holes when turning) at 3³ points; it is filled when the part covers at least a third of
    /// it (a turned 3-voxel arm stays 3 thick instead of breaking into a chain) and takes the colour seen most often.
    /// Unturned parts land exactly on the grid: all or nothing.
    /// </summary>
    static int DrawCell(PlayerStatueGenerator.Cells st, ushort[] has, ulong[][] blocks, bool exact, PosePass q, double band, byte[] r, int X0, int Y0, int Z0, int ox0, int oy0, int oz0, int NX, int NY, int NZ)
    {
        const int ss = 3, total = ss * ss * ss, need = (total + 2) / 3;
        const double step = 1.0 / ss;
        byte want = (byte)(q.Bone + 1);
        M3 inv = q.Inv;
        var hitCol = new byte[total];
        int n = 0, CY = st.CY, CZ = st.CZ, lastCi = -1;
        byte[] own = null, col = null;
        // how far the samples of a voxel lie from its middle in the standing statue
        double ex = (Math.Abs(inv.A) + Math.Abs(inv.B) + Math.Abs(inv.C)) / 3 + 1e-6, ey = (Math.Abs(inv.D) + Math.Abs(inv.E) + Math.Abs(inv.F)) / 3 + 1e-6, ez = (Math.Abs(inv.G) + Math.Abs(inv.H) + Math.Abs(inv.I)) / 3 + 1e-6;
        for (int li = 0; li < 4096; li++)
        {
            if (r[li] != 0) continue;
            int ix = X0 + (li >> 8), iy = Y0 + ((li >> 4) & 15), iz = Z0 + (li & 15);
            if (ix >= NX || iy >= NY || iz >= NZ) continue;
            int X = ix + ox0, Y = iy + oy0, Z = iz + oz0;
            if (X < q.X0 || X > q.X1 || Y < q.Y0 || Y > q.Y1 || Z < q.Z0 || Z > q.Z1) continue;
            // the blocks of 4³ under the voxel: none with this part — nothing to draw; all full of it — inside
            V3 mid = inv * (new V3(X + 0.5, Y + 0.5, Z + 0.5) - q.PivNow) + q.Piv;
            bool any = false, full = q.BandY < 0 && !exact;
            int ax = (int)Math.Floor(mid.X - ex) >> 2, bx = (int)Math.Floor(mid.X + ex) >> 2, ay = (int)Math.Floor(mid.Y - ey) >> 2, by = (int)Math.Floor(mid.Y + ey) >> 2, az = (int)Math.Floor(mid.Z - ez) >> 2, bz = (int)Math.Floor(mid.Z + ez) >> 2;
            for (int x = ax; x <= bx; x++)
                for (int y = ay; y <= by; y++)
                    for (int z = az; z <= bz; z++)
                    {
                        if (x < 0 || y < 0 || z < 0 || x >> 2 >= st.CX || y >> 2 >= CY || z >> 2 >= CZ) { full = false; continue; }
                        int ci = ((x >> 2) * CY + (y >> 2)) * CZ + (z >> 2);
                        if ((has[ci] >> q.Bone & 1) == 0) { full = false; continue; }
                        ulong[] bits = blocks[ci];
                        if (bits == null) { any = true; continue; } // (a cell of this part alone)
                        int b = ((x & 3) << 4) | ((y & 3) << 2) | (z & 3);
                        if ((bits[q.Bone * 2] >> b & 1) != 0) any = true;
                        if ((bits[q.Bone * 2 + 1] >> b & 1) == 0) full = false;
                    }
            if (!any) continue;
            if (full)
            {
                int mx = (int)Math.Floor(mid.X), my = (int)Math.Floor(mid.Y), mz = (int)Math.Floor(mid.Z);
                r[li] = st.Col[((mx >> 4) * CY + (my >> 4)) * CZ + (mz >> 4)][((mx & 15) << 8) | ((my & 15) << 4) | (mz & 15)];
                n++;
                continue;
            }
            int hits = 0, tried = 0;
            for (int a = 0; a < ss; a++)
                for (int bb = 0; bb < ss; bb++)
                    for (int cc = 0; cc < ss; cc++)
                    {
                        if (hits + (total - tried) < need) { a = bb = cc = ss; break; }
                        tried++;
                        V3 s = inv * (new V3(X + (a + 0.5) * step, Y + (bb + 0.5) * step, Z + (cc + 0.5) * step) - q.PivNow) + q.Piv;
                        int sx = (int)Math.Floor(s.X), sy = (int)Math.Floor(s.Y), sz = (int)Math.Floor(s.Z);
                        if (sx < 0 || sy < 0 || sz < 0 || sx >= st.NX || sy >= st.NY || sz >= st.NZ) continue;
                        int ci = ((sx >> 4) * CY + (sy >> 4)) * CZ + (sz >> 4);
                        if (ci != lastCi) { own = st.Own[ci]; col = st.Col[ci]; lastCi = ci; }
                        if (own == null) continue;
                        int si = ((sx & 15) << 8) | ((sy & 15) << 4) | (sz & 15);
                        if (own[si] != want) continue;
                        if (q.BandY >= 0 && Math.Abs(sy + 0.5 - q.BandY) > band) continue;
                        hitCol[hits++] = col[si];
                    }
            if (hits < need) continue;
            r[li] = Majority(hitCol, hits);
            n++;
        }
        return n;
    }

    /// <summary>The box around all parts after the turn, and the box of each part.</summary>
    static void OutputBox(int[,] lo, int[,] hi, M3[] rot, V3[] piv, V3[] pivNow, out int[,] tlo, out int[,] thi,
        out int ox0, out int oy0, out int oz0, out int NX, out int NY, out int NZ)
    {
        ox0 = oy0 = oz0 = int.MaxValue;
        int ox1 = int.MinValue, oy1 = int.MinValue, oz1 = int.MinValue;
        tlo = new int[BoneCount, 3];
        thi = new int[BoneCount, 3];
        for (int b = 0; b < BoneCount; b++)
        {
            if (lo[b, 0] == int.MaxValue) continue;
            double ax = double.MaxValue, ay = double.MaxValue, az = double.MaxValue, bx = double.MinValue, by = double.MinValue, bz = double.MinValue;
            for (int c = 0; c < 8; c++)
            {
                var corner = new V3((c & 1) == 0 ? lo[b, 0] : hi[b, 0] + 1, (c & 2) == 0 ? lo[b, 1] : hi[b, 1] + 1, (c & 4) == 0 ? lo[b, 2] : hi[b, 2] + 1);
                V3 q = rot[b] * (corner - piv[b]) + pivNow[b];
                ax = Math.Min(ax, q.X); ay = Math.Min(ay, q.Y); az = Math.Min(az, q.Z);
                bx = Math.Max(bx, q.X); by = Math.Max(by, q.Y); bz = Math.Max(bz, q.Z);
            }
            tlo[b, 0] = (int)Math.Floor(ax) - 1; tlo[b, 1] = (int)Math.Floor(ay) - 1; tlo[b, 2] = (int)Math.Floor(az) - 1;
            thi[b, 0] = (int)Math.Ceiling(bx) + 1; thi[b, 1] = (int)Math.Ceiling(by) + 1; thi[b, 2] = (int)Math.Ceiling(bz) + 1;
            ox0 = Math.Min(ox0, tlo[b, 0]); oy0 = Math.Min(oy0, tlo[b, 1]); oz0 = Math.Min(oz0, tlo[b, 2]);
            ox1 = Math.Max(ox1, thi[b, 0]); oy1 = Math.Max(oy1, thi[b, 1]); oz1 = Math.Max(oz1, thi[b, 2]);
        }
        NX = ox1 - ox0 + 1; NY = oy1 - oy0 + 1; NZ = oz1 - oz0 + 1;
    }

    /// <summary>True when the parameters turn nothing: the statue just stands, so its body parts don't matter.</summary>
    internal static bool Stands(Dictionary<string, object> p)
    {
        PoseTurns(p, new V3[BoneCount], out M3[] rot, out _);
        foreach (M3 m in rot)
            if (Math.Abs(m.A - 1) + Math.Abs(m.E - 1) + Math.Abs(m.I - 1) + Math.Abs(m.B) + Math.Abs(m.C) + Math.Abs(m.D) + Math.Abs(m.F) + Math.Abs(m.G) + Math.Abs(m.H) > 1e-9) return false;
        return true;
    }

    /// <summary>The final turn of every part and where its joint ends up (statue voxels), from the pose and the hand-set angles.</summary>
    static void PoseTurns(Dictionary<string, object> p, V3[] piv, out M3[] rot, out V3[] pivNow)
    {
        string pose = p.GetString("pose", "wave");
        int phase = GeneratorTools.Clamp(p.GetInt("phase", 0), 0, 100);
        bool mirror = p.GetBool("mirror", false);

        // ---- animation deltas: how far every bone turned from the rest pose, in statue axes
        var delta = new M3[BoneCount];
        for (int b = 0; b < BoneCount; b++) delta[b] = M3.Id;
        if (pose != "none")
        {
            Seraph s = GetSeraph();
            if (s == null)
                throw new InvalidOperationException(Lang.L("Can't read the player animations from the game.", "Не удалось прочитать анимации игрока из игры."));
            if (!s.Anims.TryGetValue(pose, out SAnim an))
                throw new InvalidOperationException(Lang.L("This game version has no animation \"" + pose + "\".", "В этой версии игры нет анимации «" + pose + "»."));
            int frame = phase == 0 ? PeakFrame(s, an) : (int)Math.Round((an.Frames - 1) * phase / 100.0);
            frame = GeneratorTools.Clamp(frame, 0, an.Frames - 1);
            for (int b = 0; b < BoneCount; b++)
            {
                if (!s.Els.TryGetValue(SeraphBone[b], out SEl el)) continue;
                M3 rest = s.World(el, null, 0), now = s.World(el, an, frame);
                M3 d = now * rest.T;
                delta[b] = SerToStatue * d * SerToStatue.T;
            }
            if (mirror)
            {
                // reflect across the statue's middle (x → -x) and swap the sides
                var mir = new M3 { A = -1, E = 1, I = 1 };
                var m2 = new M3[BoneCount];
                for (int b = 0; b < BoneCount; b++) m2[MirrorOf[b]] = mir * delta[b] * mir;
                delta = m2;
            }
        }

        // ---- hand-set angles, turned in the parent's frame on top of the animation
        var manual = new M3[BoneCount];
        for (int b = 0; b < BoneCount; b++) manual[b] = M3.Id;
        manual[Head] = M3.Ry(p.GetInt("headTurn", 0)) * M3.Rx(p.GetInt("headNod", 0)) * M3.Rz(-p.GetInt("headTilt", 0));
        manual[Chest] = M3.Ry(p.GetInt("bodyTwist", 0)) * M3.Rx(p.GetInt("bodyLean", 0));
        manual[UArmR] = M3.Rz(-p.GetInt("armRSide", 0)) * M3.Rx(-p.GetInt("armRFwd", 0));
        manual[UArmL] = M3.Rz(p.GetInt("armLSide", 0)) * M3.Rx(-p.GetInt("armLFwd", 0));
        manual[LArmR] = M3.Rx(-p.GetInt("elbowR", 0));
        manual[LArmL] = M3.Rx(-p.GetInt("elbowL", 0));
        manual[ThighR] = M3.Rx(-p.GetInt("legRFwd", 0));
        manual[ThighL] = M3.Rx(-p.GetInt("legLFwd", 0));
        manual[ShinR] = M3.Rx(p.GetInt("kneeR", 0));
        manual[ShinL] = M3.Rx(p.GetInt("kneeL", 0));

        // ---- final turn of every part and where its joint ends up (statue voxels)
        rot = new M3[BoneCount];
        pivNow = new V3[BoneCount];  // joint after posing
        for (int b = 0; b < BoneCount; b++)
        {
            int par = ParentOf[b];
            if (par < 0)
            {
                rot[b] = manual[b] * delta[b];
                pivNow[b] = piv[b];
            }
            else
            {
                M3 local = delta[par].T * delta[b];
                rot[b] = rot[par] * manual[b] * local;
                pivNow[b] = rot[par] * (piv[b] - piv[par]) + pivNow[par];
            }
        }
    }

    static byte Majority(byte[] c, int n)
    {
        byte best = c[0];
        int bestN = 0;
        for (int i = 0; i < n; i++)
        {
            if (i > 0 && c[i] == best) continue;
            int k = 0;
            for (int j = i; j < n; j++) if (c[j] == c[i]) k++;
            if (k > bestN) { bestN = k; best = c[i]; }
        }
        return best;
    }

    /// <summary>
    /// The clearest moment of an animation: the frame where the statue's bones are turned furthest from
    /// standing straight (the top of a wave, the deepest bow, the longest stride).
    /// </summary>
    static int PeakFrame(Seraph s, SAnim an)
    {
        lock (peakCache)
        {
            if (peakCache.TryGetValue(an, out int f)) return f;
        }
        int best = 0;
        double bestSum = -1;
        var rest = new M3[BoneCount];
        var els = new SEl[BoneCount];
        for (int b = 0; b < BoneCount; b++)
            if (s.Els.TryGetValue(SeraphBone[b], out els[b])) rest[b] = s.World(els[b], null, 0);
        for (int fr = 0; fr < an.Frames; fr++)
        {
            double sum = 0;
            for (int b = 0; b < BoneCount; b++)
            {
                if (els[b] == null) continue;
                M3 d = s.World(els[b], an, fr) * rest[b].T;
                sum += Math.Acos(Math.Max(-1, Math.Min(1, (d.A + d.E + d.I - 1) / 2)));
            }
            if (sum > bestSum + 1e-6) { bestSum = sum; best = fr; }
        }
        lock (peakCache) peakCache[an] = best;
        return best;
    }

    static readonly Dictionary<SAnim, int> peakCache = new Dictionary<SAnim, int>();
}

// ============================================================================
// Player statue — a statue dressed like a real player: skin, eyes, hair, beard, clothes and armour.
//
// In the game the look is taken from the player you look at (or yourself): the player's shape is put
// together the way the game does it (skin parts and worn items hung on the body), and the textures are
// read from the entity texture atlas, so the colours are exactly what is on screen. Every capture is
// saved to autochisel/statue-looks/<player>.json and can be picked again later.
//
// Voxels: every textured face of every box is sampled; an opaque texel marks the voxel just inside the
// face (clothes 0.02 px over the skin don't grow the statue, a hat brim or a cape does); closed parts are
// filled inside. Each visible voxel then looks outward like the camera does and takes the colour of the
// first opaque texel it sees — clothes over clothes over skin.
// Proportions: the proto statue's boxes (13×32×7, each body part stretched into its proto box), or the
// player's own shape. Posing: StatuePoseGenerator above.
// ============================================================================

/// <summary>A player's look: the shape boxes with their faces and the textures they use.</summary>
public class PlayerLook
{
    public string Player;
    public List<PlayerLookElement> Elements = new List<PlayerLookElement>();
    public Dictionary<string, PlayerLookTexture> Textures = new Dictionary<string, PlayerLookTexture>();
}

public class PlayerLookElement
{
    public string Name;
    public double[] From, To, Origin;
    public double RX, RY, RZ, SX = 1, SY = 1, SZ = 1;
    /// <summary>The worn item this box belongs to: a character slot (head, shoulder, armorbody...) or "bag"; null = the body.</summary>
    public string Slot;
    /// <summary>North, east, south, west, up, down (the game's order); null = not drawn.</summary>
    public PlayerLookFace[] Faces = new PlayerLookFace[6];
    public List<PlayerLookElement> Children;
}

public class PlayerLookFace
{
    public string Tex;
    /// <summary>u1, v1, u2, v2 in texture units; null = worked out from the box size like the game does.</summary>
    public double[] Uv;
    /// <summary>Quarter turns.</summary>
    public int Rot;
}

public class PlayerLookTexture
{
    /// <summary>Size of the texture in the units the face UVs use.</summary>
    public double TW, TH;
    /// <summary>Size in pixels.</summary>
    public int W, H;
    /// <summary>Base64 of W·H·4 bytes RGBA, rows from the top.</summary>
    public string Rgba;
    [JsonIgnore] byte[] pixels;
    public byte[] Pixels() => pixels ?? (pixels = string.IsNullOrEmpty(Rgba) ? new byte[Math.Max(0, W * H * 4)] : Convert.FromBase64String(Rgba));
    public void SetPixels(byte[] p) { pixels = p; Rgba = Convert.ToBase64String(p); }
}

public class PlayerStatueGenerator : IShapeGenerator
{
    public string Name => "PlayerStatue";
    public string DisplayName => Lang.L("Player statue", "Статуя игрока");
    public string Description => Lang.L(
        "A statue of a player as you see them: skin, eyes, hair, beard, clothes and armour, layer over layer, coloured from the game's own textures. Look at a player (or pick yourself) and open the generator; every capture is also saved to autochisel/statue-looks and shows up in the list. Every worn thing (headwear, cape, shirt, belt, armour parts, backpack...) can be left off with its own checkbox. Proto statue proportions or the player's own; any pose from the player animations. Size is typed in, 0.1 to 100: 1 is 2 blocks tall, 2 is 4 blocks, 0.5 is 1 block.",
        "Статуя игрока таким, каким вы его видите: кожа, глаза, волосы, борода, одежда и броня — слой поверх слоя, цвета берутся из текстур самой игры. Посмотрите на игрока (или выберите себя) и откройте генератор; каждый снятый облик сохраняется в autochisel/statue-looks и появляется в списке. Каждую надетую вещь (головной убор, плащ, рубашку, пояс, части брони, рюкзак…) можно убрать своей галочкой. Пропорции протостатуи или самого игрока; любая поза из анимаций игрока. Масштаб вписывается числом от 0,1 до 100: 1 — 2 блока ростом, 2 — 4 блока, 0,5 — 1 блок.");

    const string Front = "front", Self = "self", LookPrefix = "look:";
    public const string LooksFolder = "statue-looks";

    public ShapeParameter[] Parameters
    {
        get
        {
            var values = new List<string> { Front, Self };
            var labels = new List<string> { Lang.L("Player I look at", "Игрок в прицеле"), Lang.L("Myself", "Я сам") };
            foreach (string f in SavedLooks())
            {
                values.Add(LookPrefix + f);
                labels.Add(Lang.L("Saved: ", "Сохранённый: ") + f);
            }
            var list = new List<ShapeParameter>
            {
                SP.Drop("who", Lang.L("Whose look", "Чей облик"), Front, values.ToArray(), labels.ToArray()),
                SP.Drop("proportions", Lang.L("Proportions", "Пропорции"), "proto", new[] { "proto", "seraph" },
                    new[] { Lang.L("Proto statue (13×32×7)", "Протостатуя (13×32×7)"), Lang.L("Like the player", "Как у игрока") }),
            };
            foreach (var w in Wear) list.Add(SP.Check("wear_" + w.slot, Lang.L(w.en, w.ru), true));
            list.AddRange(SP.PoseParameters(SP.ScaleParam("2"), "none"));
            return list.ToArray();
        }
    }

    /// <summary>Worn things that can be left off: the character slots (EnumCharacterDressType order) and bags.</summary>
    static readonly (string slot, string en, string ru)[] Wear =
    {
        ("head", "Show: headwear", "Показывать: головной убор"),
        ("face", "Show: mask, glasses, face things", "Показывать: маску, очки (лицо)"),
        ("neck", "Show: amulet, necklace", "Показывать: амулет, ожерелье"),
        ("emblem", "Show: emblem, brooch", "Показывать: значок, брошь"),
        ("shoulder", "Show: cape, cloak, shoulders", "Показывать: плащ, накидку (плечи)"),
        ("upperbody", "Show: shirt", "Показывать: рубашку"),
        ("upperbodyover", "Show: jacket, coat (over the shirt)", "Показывать: куртку, кафтан (поверх рубашки)"),
        ("arm", "Show: bracelets", "Показывать: браслеты"),
        ("hand", "Show: gloves", "Показывать: перчатки"),
        ("waist", "Show: belt", "Показывать: пояс"),
        ("lowerbody", "Show: trousers, skirt", "Показывать: штаны, юбку"),
        ("foot", "Show: shoes", "Показывать: обувь"),
        ("armorhead", "Show: armour — helmet", "Показывать: броню — шлем"),
        ("armorbody", "Show: armour — body", "Показывать: броню — корпус"),
        ("armorlegs", "Show: armour — legs", "Показывать: броню — ноги"),
        ("bag", "Show: backpack, bags", "Показывать: рюкзак, сумки"),
    };

    /// <summary>Character inventory slot index → Wear slot (EnumCharacterDressType values).</summary>
    static readonly string[] SlotByIndex =
        { "head", "shoulder", "upperbody", "lowerbody", "foot", "hand", "neck", "emblem", "face", "waist", "arm", "upperbodyover", "armorhead", "armorbody", "armorlegs" };

    static List<string> SavedLooks()
    {
        var list = new List<string>();
        try
        {
            foreach (string f in GeneratorAssets.ListFiles(LooksFolder, "*.json")) list.Add(Path.GetFileNameWithoutExtension(f));
        }
        catch { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    // ===================================================================== capture (game)

    static readonly object lookLock = new object();
    static readonly Dictionary<string, (PlayerLook look, long entity, DateTime when)> captured = new Dictionary<string, (PlayerLook, long, DateTime)>();
    static string captureError;

    public void PrepareOnMainThread(ICoreClientAPI capi, Dictionary<string, object> p)
    {
        new StatuePoseGenerator().PrepareOnMainThread(capi, p); // the animations
        string who = p.GetString("who", Front);
        if (who != Front && who != Self) return;
        EntityPlayer target = who == Self ? capi.World.Player?.Entity : FindFront(capi);
        lock (lookLock)
        {
            if (target == null)
            {
                captureError = Lang.L("Look at a player (closer than 12 blocks) and open the generator again, or pick a saved look.",
                    "Посмотрите на игрока (ближе 12 блоков) и откройте генератор снова, или выберите сохранённый облик.");
                return;
            }
            // the preview asks again on every change: keep a fresh capture of the same player
            if (captured.TryGetValue(who, out var c) && c.entity == target.EntityId && (DateTime.UtcNow - c.when).TotalSeconds < 30) return;
        }
        PlayerLook look;
        try { look = Capture(capi, target); }
        catch (Exception e)
        {
            capi.Logger.Warning("[AutoChisel] Player statue: can't take the player's look: " + e);
            lock (lookLock) captureError = Lang.L("Can't take the player's look: ", "Не удалось снять облик игрока: ") + e.Message;
            return;
        }
        lock (lookLock)
        {
            captured[who] = (look, target.EntityId, DateTime.UtcNow);
            captureError = null;
        }
        try
        {
            string file = Path.Combine(GeneratorAssets.FolderPath(LooksFolder), SafeName(look.Player) + ".json");
            File.WriteAllText(file, JsonConvert.SerializeObject(look));
        }
        catch (Exception e) { capi.Logger.Warning("[AutoChisel] Player statue: can't save the look: " + e.Message); }
    }

    static string SafeName(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "player";
        var sb = new System.Text.StringBuilder();
        foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
        return sb.ToString();
    }

    /// <summary>The player under the crosshair, else the nearest one roughly in front (within 12 blocks).</summary>
    static EntityPlayer FindFront(ICoreClientAPI capi)
    {
        IClientPlayer me = capi.World.Player;
        EntityPlayer self = me?.Entity;
        if (self == null) return null;
        if (me.CurrentEntitySelection?.Entity is EntityPlayer sel && sel.EntityId != self.EntityId) return sel;
        Vec3d eye = self.Pos.XYZ.Add(self.LocalEyePos);
        Vec3f view = self.Pos.GetViewVector();
        EntityPlayer best = null;
        double bestScore = double.MaxValue;
        foreach (IPlayer pl in capi.World.AllOnlinePlayers)
        {
            EntityPlayer e = pl?.Entity;
            if (e == null || e.EntityId == self.EntityId) continue;
            double dx = e.Pos.X - eye.X, dy = e.Pos.Y + 1 - eye.Y, dz = e.Pos.Z - eye.Z;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist > 12 || dist < 1e-6) continue;
            double dot = (dx * view.X + dy * view.Y + dz * view.Z) / dist;
            double score = dist * (2.2 - dot); // in front counts twice as close as behind
            if (score < bestScore) { bestScore = score; best = e; }
        }
        return best;
    }

    /// <summary>The player's shape put together like the game does before drawing it, with its textures read from the atlas.</summary>
    internal static PlayerLook Capture(ICoreClientAPI capi, Entity ep)
    {
        Shape shape = ep.Properties.Client.LoadedShapeForEntity;
        if (shape == null) throw new InvalidOperationException(Lang.L("no shape", "нет модели"));
        string path = ep.Properties.Client.Shape?.Base?.ToString() ?? "player";
        bool cloned = false;
        string[] willDelete = null;
        try
        {
            var attrs = ep.Properties.Attributes;
            if (attrs != null && attrs["disableElements"].Exists) willDelete = attrs["disableElements"].AsArray<string>();
        }
        catch { }
        // Skin parts (hair, beard, ears, face) and worn items are hung on the body by the client behaviours.
        // Entity.OnTesselation isn't called itself: for players it also rebuilds the head and animation controllers.
        // The worn items are hung one by one here (same game call, same order) to know which boxes each one added.
        var behaviors = ep.Properties.Client.Behaviors;
        var tags = new Dictionary<ShapeElement, string>();
        if (behaviors != null)
            foreach (EntityBehavior bh in behaviors)
            {
                try
                {
                    if (bh is EntityBehaviorPlayerInventory inv && inv.Inventory != null && ep is EntityPlayer pl) AddGear(inv, pl, ref shape, path, ref cloned, ref willDelete, tags, capi);
                    else bh.OnTesselation(ref shape, path, ref cloned, ref willDelete);
                }
                catch (Exception e) { capi.Logger.Warning("[AutoChisel] Player statue: " + bh.GetType().Name + ": " + e.Message); }
            }
        if (!cloned) shape = shape.Clone();
        if (willDelete != null && willDelete.Length > 0) shape.RemoveElements(willDelete);

        ITexPositionSource src = ep.Properties.Client.Renderer as ITexPositionSource ?? ep.GetTextureSource();
        if (src == null) throw new InvalidOperationException(Lang.L("no texture source", "нет источника текстур"));
        string name = (ep as EntityPlayer)?.Player?.PlayerName ?? ep.GetName() ?? ep.Code?.Path ?? "entity";
        return LookFromShape(capi, shape, src, capi.EntityTextureAtlas.Size, name, tags);
    }

    /// <summary>
    /// Any game shape with the textures its texture source gives (read back from that atlas, so exactly what the
    /// game draws). Texture codes the source doesn't know get a plain grey so the boxes stay.
    /// </summary>
    internal static PlayerLook LookFromShape(ICoreClientAPI capi, Shape shape, ITexPositionSource src, Size2i atlasSize, string name,
        Dictionary<ShapeElement, string> tags = null)
    {
        tags = tags ?? new Dictionary<ShapeElement, string>();
        var look = new PlayerLook { Player = name };
        var codes = new HashSet<string>();
        if (shape.Elements != null)
            foreach (ShapeElement e in shape.Elements) look.Elements.Add(ConvertElement(e, codes, tags));

        var atlases = new Dictionary<int, byte[]>();
        foreach (string code in codes)
        {
            TextureAtlasPosition pos = null;
            try { pos = src[code]; } catch { }
            if (pos == null) { look.Textures[code] = Grey(); continue; }
            int aw = atlasSize.Width, ah = atlasSize.Height;
            int x0 = (int)Math.Round(pos.x1 * aw), y0 = (int)Math.Round(pos.y1 * ah);
            int w = (int)Math.Round((pos.x2 - pos.x1) * aw), h = (int)Math.Round((pos.y2 - pos.y1) * ah);
            if (w <= 0 || h <= 0 || x0 < 0 || y0 < 0 || x0 + w > aw || y0 + h > ah) continue;
            if (!atlases.TryGetValue(pos.atlasTextureId, out byte[] atlas))
                atlases[pos.atlasTextureId] = atlas = ReadTexture(pos.atlasTextureId, aw, ah);
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++) Buffer.BlockCopy(atlas, ((y0 + y) * aw + x0) * 4, px, y * w * 4, w * 4);
            double tw = shape.TextureWidth, th = shape.TextureHeight;
            if (shape.TextureSizes != null && shape.TextureSizes.TryGetValue(code, out int[] sz) && sz != null && sz.Length >= 2) { tw = sz[0]; th = sz[1]; }
            var t = new PlayerLookTexture { TW = tw, TH = th, W = w, H = h };
            t.SetPixels(px);
            look.Textures[code] = t;
        }
        if (look.Textures.Count == 0) throw new InvalidOperationException(Lang.L("no textures", "нет текстур"));
        return look;
    }

    internal static PlayerLookTexture Grey()
    {
        var t = new PlayerLookTexture { TW = 1, TH = 1, W = 1, H = 1 };
        t.SetPixels(new byte[] { 150, 150, 150, 255 });
        return t;
    }

    /// <summary>
    /// What EntityBehaviorPlayerInventory.OnTesselation does (bags first, one per category, then the character
    /// slots), one item at a time, remembering the boxes each item added.
    /// </summary>
    static void AddGear(EntityBehaviorPlayerInventory inv, EntityPlayer ep, ref Shape shape, string path, ref bool cloned, ref string[] willDelete,
        Dictionary<ShapeElement, string> tags, ICoreClientAPI capi)
    {
        if (inv.hideClothing) return;
        if (!cloned) { shape = shape.Clone(); cloned = true; }
        var items = new List<(ItemStack stack, string slot)>();
        IInventory bags = ep.Player?.InventoryManager?.GetOwnInventory("backpack");
        var byCategory = new Dictionary<string, ItemStack>();
        for (int i = 0; bags != null && i < 4 && i < bags.Count; i++)
        {
            ItemSlot s = bags[i];
            if (s == null || s.Empty) continue;
            string cat = s.Itemstack.ItemAttributes?["attachableToEntity"]?["categoryCode"]?.AsString() ?? (s.Itemstack.Class.ToString() + s.Itemstack.Collectible.Id);
            byCategory[cat] = s.Itemstack;
        }
        foreach (var kv in byCategory) items.Add((kv.Value, "bag"));
        int index = 0;
        foreach (ItemSlot s in inv.Inventory)
        {
            if (s != null && !s.Empty) items.Add((s.Itemstack, index < SlotByIndex.Length ? SlotByIndex[index] : "other"));
            index++;
        }
        foreach (var it in items)
        {
            try
            {
                IAttachableToEntity iatta = IAttachableToEntity.FromCollectible(it.stack.Collectible);
                if (iatta == null || !iatta.IsAttachable(ep, it.stack)) continue;
                var before = new HashSet<ShapeElement>();
                Collect(shape.Elements, before);
                shape = inv.addGearToShape(shape, it.stack, iatta, "default", path, ref willDelete);
                var after = new HashSet<ShapeElement>();
                Collect(shape.Elements, after);
                foreach (ShapeElement e in after) if (!before.Contains(e) && !tags.ContainsKey(e)) tags[e] = it.slot;
            }
            catch (Exception e) { capi.Logger.Warning("[AutoChisel] Player statue: " + it.stack.Collectible?.Code + ": " + e.Message); }
        }
    }

    internal static void Collect(ShapeElement[] els, HashSet<ShapeElement> into)
    {
        if (els == null) return;
        foreach (ShapeElement e in els)
        {
            if (e == null || !into.Add(e)) continue;
            Collect(e.Children, into);
        }
    }

    internal static PlayerLookElement ConvertElement(ShapeElement e, HashSet<string> codes, Dictionary<ShapeElement, string> tags)
    {
        var le = new PlayerLookElement
        {
            Name = e.Name,
            Slot = tags.TryGetValue(e, out string slot) ? slot : null,
            From = (double[])e.From?.Clone(),
            To = (double[])e.To?.Clone(),
            Origin = (double[])e.RotationOrigin?.Clone(),
            RX = e.RotationX, RY = e.RotationY, RZ = e.RotationZ,
            SX = e.ScaleX, SY = e.ScaleY, SZ = e.ScaleZ
        };
        if (e.FacesResolved != null)
            for (int i = 0; i < 6 && i < e.FacesResolved.Length; i++)
            {
                ShapeElementFace f = e.FacesResolved[i];
                if (f == null || !f.Enabled || string.IsNullOrEmpty(f.Texture)) continue;
                double[] uv = null;
                if (f.Uv != null && f.Uv.Length == 4) uv = new double[] { f.Uv[0], f.Uv[1], f.Uv[2], f.Uv[3] };
                le.Faces[i] = new PlayerLookFace { Tex = f.Texture, Uv = uv, Rot = (((int)(f.Rotation / 90f)) % 4 + 4) % 4 };
                codes.Add(f.Texture);
            }
        if (e.Children != null && e.Children.Length > 0)
        {
            le.Children = new List<PlayerLookElement>();
            foreach (ShapeElement c in e.Children) le.Children.Add(ConvertElement(c, codes, tags));
        }
        return le;
    }

    /// <summary>Reads a whole GPU texture back (main thread), keeping the bound texture as it was.</summary>
    static byte[] ReadTexture(int textureId, int w, int h)
    {
        var buf = new byte[w * h * 4];
        int prev = OGL.GL.GetInteger(OGL.GetPName.TextureBinding2D);
        try
        {
            OGL.GL.BindTexture(OGL.TextureTarget.Texture2D, textureId);
            OGL.GL.GetTexImage(OGL.TextureTarget.Texture2D, 0, OGL.PixelFormat.Rgba, OGL.PixelType.UnsignedByte, buf);
        }
        finally { OGL.GL.BindTexture(OGL.TextureTarget.Texture2D, prev); }
        return buf;
    }

    // ===================================================================== look files

    static readonly Dictionary<string, (long stamp, PlayerLook look)> fileCache = new Dictionary<string, (long, PlayerLook)>();

    static PlayerLook GetLook(string who)
    {
        if (who == Front || who == Self)
        {
            lock (lookLock)
            {
                if (captured.TryGetValue(who, out var c)) return c.look;
                throw new InvalidOperationException(captureError ?? Lang.L("Look at a player and open the generator again.", "Посмотрите на игрока и откройте генератор снова."));
            }
        }
        string path = who.StartsWith(LookPrefix, StringComparison.Ordinal)
            ? Path.Combine(GeneratorAssets.FolderPath(LooksFolder), who.Substring(LookPrefix.Length) + ".json")
            : who; // a file path (tests)
        if (!File.Exists(path))
            throw new InvalidOperationException(Lang.L("The saved look is not found in autochisel/statue-looks.", "Сохранённый облик не найден в autochisel/statue-looks."));
        long stamp = File.GetLastWriteTimeUtc(path).Ticks;
        lock (lookLock)
        {
            if (fileCache.TryGetValue(path, out var c) && c.stamp == stamp) return c.look;
        }
        PlayerLook look = JsonConvert.DeserializeObject<PlayerLook>(File.ReadAllText(path));
        if (look?.Elements == null || look.Textures == null)
            throw new InvalidOperationException(Lang.L("The saved look can't be read.", "Сохранённый облик не читается."));
        lock (lookLock)
        {
            if (fileCache.Count >= 4) fileCache.Clear();
            fileCache[path] = (stamp, look);
        }
        return look;
    }

    // ===================================================================== generate

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        PlayerLook look = GetLook(p.GetString("who", Front));
        bool seraphShape = p.GetString("proportions", "proto") == "seraph";
        double sc = SP.ReadScale(p, 2);
        var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var w in Wear) if (!p.GetBool("wear_" + w.slot, true)) hidden.Add(w.slot);
        Rest rest = GetRest(look, seraphShape, sc, hidden, SP.Stands(p));
        if (rest.Big != null && rest.Big.Own == null) return rest.Big.Whole(0);
        return rest.Big != null ? SP.PoseCells(rest.Big, rest.Piv, p, false) : SP.PoseStatue(rest.St, rest.Owner, rest.Piv, p);
    }

    /// <summary>The statue standing straight, voxelised at the output size: colours, body part of every voxel, joints.</summary>
    internal class Rest
    {
        public SP.Statue St;
        public byte[] Owner;
        public V3[] Piv;
        /// <summary>A big model, in cells: then St and Owner are null.</summary>
        public Cells Big;
    }

    static readonly object restLock = new object();
    static readonly List<(PlayerLook look, bool seraph, double sc, string hidden, Rest rest)> restCache = new List<(PlayerLook, bool, double, string, Rest)>();

    static Rest GetRest(PlayerLook look, bool seraphShape, double sc, HashSet<string> hidden, bool stands)
    {
        var keys = new List<string>(hidden);
        keys.Sort(StringComparer.Ordinal);
        string hk = string.Join(",", keys);
        lock (restLock)
        {
            foreach (var c in restCache) if (c.look == look && c.seraph == seraphShape && c.sc == sc && c.hidden == hk) return c.rest;
        }
        Rest r = BuildRest(look, seraphShape, sc, hidden, stands: stands);
        if (r.Big != null) return r; // gigabytes: not kept
        lock (restLock)
        {
            // a few recent ones, but not many big ones in memory (owner + colours: 2 bytes a voxel)
            long kept = r.St.Col.LongLength;
            foreach (var c in restCache) kept += c.rest.St.Col.LongLength;
            while (restCache.Count > 0 && (restCache.Count >= 4 || kept > 32L * 1024 * 1024))
            {
                kept -= restCache[0].rest.St.Col.LongLength;
                restCache.RemoveAt(0);
            }
            restCache.Add((look, seraphShape, sc, hk, r));
        }
        return r;
    }

    /// <summary>Affine map: M·v + T.</summary>
    struct Aff
    {
        public M3 M;
        public V3 T;
        public static Aff Id => new Aff { M = M3.Id };
        public static Aff operator *(Aff a, Aff b) => new Aff { M = a.M * b.M, T = a.M * b.T + a.T };
        public V3 Apply(V3 v) => M * v + T;
        public Aff Inv()
        {
            M3 mi = M.Inv();
            return new Aff { M = mi, T = mi * (T * -1) };
        }
    }

    class Node
    {
        public PlayerLookElement El;
        public Node Parent;
        public Aff World, ParentWorld;   // element-local (from the box corner) → player model, standing straight
        public V3 Size;
    }

    class Box
    {
        public int Bone;
        public Aff ToStatue, ToLocal;
        public V3 Size;
        public PlayerLookFace[] Faces;
        public double[] Lo = new double[3], Hi = new double[3]; // statue-space bounds
    }

    /// <summary>
    /// Boxes sorted into a coarse grid, so a short colour ray only checks the boxes near it (a chiseled block
    /// has thousands of boxes). Candidates come back in their original order, so results stay the same.
    /// </summary>
    sealed class BoxGrid
    {
        readonly List<Box> boxes;
        readonly double cell, x0, y0, z0;
        readonly int nx, ny, nz;
        readonly List<int>[] cells;
        readonly int[] seen;
        readonly List<int> idx = new List<int>();
        int stamp;

        public BoxGrid(List<Box> boxes, double cell)
        {
            this.boxes = boxes;
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            foreach (Box b in boxes)
            {
                minX = Math.Min(minX, b.Lo[0]); minY = Math.Min(minY, b.Lo[1]); minZ = Math.Min(minZ, b.Lo[2]);
                maxX = Math.Max(maxX, b.Hi[0]); maxY = Math.Max(maxY, b.Hi[1]); maxZ = Math.Max(maxZ, b.Hi[2]);
            }
            // keep the grid itself small
            while ((maxX - minX) / cell * ((maxY - minY) / cell) * ((maxZ - minZ) / cell) > 1e6) cell *= 2;
            this.cell = cell;
            x0 = minX; y0 = minY; z0 = minZ;
            nx = Math.Max(1, (int)Math.Ceiling((maxX - minX) / cell) + 1);
            ny = Math.Max(1, (int)Math.Ceiling((maxY - minY) / cell) + 1);
            nz = Math.Max(1, (int)Math.Ceiling((maxZ - minZ) / cell) + 1);
            cells = new List<int>[nx * ny * nz];
            for (int i = 0; i < boxes.Count; i++)
            {
                Box b = boxes[i];
                int ax = C(b.Lo[0], x0, nx), bx = C(b.Hi[0], x0, nx), ay = C(b.Lo[1], y0, ny), by = C(b.Hi[1], y0, ny), az = C(b.Lo[2], z0, nz), bz = C(b.Hi[2], z0, nz);
                for (int x = ax; x <= bx; x++)
                    for (int y = ay; y <= by; y++)
                        for (int z = az; z <= bz; z++)
                        {
                            int k = (x * ny + y) * nz + z;
                            (cells[k] ?? (cells[k] = new List<int>())).Add(i);
                        }
            }
            seen = new int[boxes.Count];
        }

        /// <summary>The same grid for another thread (its own marks).</summary>
        public BoxGrid(BoxGrid g)
        {
            boxes = g.boxes; cell = g.cell; x0 = g.x0; y0 = g.y0; z0 = g.z0; nx = g.nx; ny = g.ny; nz = g.nz; cells = g.cells;
            seen = new int[boxes.Count];
        }

        int C(double v, double o, int n) => Math.Max(0, Math.Min(n - 1, (int)Math.Floor((v - o) / cell)));

        /// <summary>The boxes whose cells touch the segment a–b's bounds.</summary>
        public List<Box> Near(V3 a, V3 b, List<Box> into)
        {
            into.Clear();
            idx.Clear();
            stamp++;
            const double m = 1e-6;
            int ax = C(Math.Min(a.X, b.X) - m, x0, nx), bx = C(Math.Max(a.X, b.X) + m, x0, nx);
            int ay = C(Math.Min(a.Y, b.Y) - m, y0, ny), by = C(Math.Max(a.Y, b.Y) + m, y0, ny);
            int az = C(Math.Min(a.Z, b.Z) - m, z0, nz), bz = C(Math.Max(a.Z, b.Z) + m, z0, nz);
            for (int x = ax; x <= bx; x++)
                for (int y = ay; y <= by; y++)
                    for (int z = az; z <= bz; z++)
                    {
                        List<int> c = cells[(x * ny + y) * nz + z];
                        if (c == null) continue;
                        foreach (int i in c) if (seen[i] != stamp) { seen[i] = stamp; idx.Add(i); }
                    }
            idx.Sort();
            foreach (int i in idx) into.Add(boxes[i]);
            return into;
        }
    }

    // proto box of every body part: x0, y0, z0, x1, y1, z1 (proto statue units)
    static readonly double[][] ProtoBox =
    {
        new double[] { 3, 12, 1, 10, 17, 6 },  // pelvis
        new double[] { 3, 17, 1, 10, 24, 6 },  // chest
        new double[] { 3, 25, 0, 10, 32, 7 },  // head
        new double[] { 0, 17, 2, 3, 24, 5 },   // right upper arm
        new double[] { 0, 10, 2, 3, 17, 5 },   // right lower arm
        new double[] { 10, 17, 2, 13, 24, 5 }, // left upper arm
        new double[] { 10, 10, 2, 13, 17, 5 }, // left lower arm
        new double[] { 3, 6, 1, 6, 12, 6 },    // right thigh
        new double[] { 3, 0, 1, 6, 6, 6 },     // right shin
        new double[] { 7, 6, 1, 10, 12, 6 },   // left thigh
        new double[] { 7, 0, 1, 10, 6, 6 },    // left shin
    };

    // face → box axis and side: north z-, east x+, south z+, west x-, up y+, down y-
    static readonly int[] FaceAxis = { 2, 0, 2, 0, 1, 1 };
    static readonly int[] FaceSign = { -1, 1, 1, -1, 1, -1 };
    // the game's cube corners (CubeMeshUtil.CubeVertices), 4 per face
    static readonly int[] CubeVertices =
    {
        -1, -1, -1, -1, 1, -1, 1, 1, -1, 1, -1, -1,
        1, -1, -1, 1, 1, -1, 1, 1, 1, 1, -1, 1,
        1, -1, 1, 1, 1, 1, -1, 1, 1, -1, -1, 1,
        -1, -1, 1, -1, 1, 1, -1, 1, -1, -1, -1, -1,
        -1, 1, -1, -1, 1, 1, 1, 1, 1, 1, 1, -1,
        -1, -1, 1, -1, -1, -1, 1, -1, -1, 1, -1, 1
    };
    // CubeUvCoords is the same for every face: corner j uses ((rot + j) % 4)
    static readonly double[] CornerU = { 1, 1, 0, 0 };
    static readonly double[] CornerV = { 0, 1, 1, 0 };

    static V3 Corner(int f, int j, V3 size) => new V3(
        (CubeVertices[f * 12 + j * 3] + 1) * 0.5 * size.X,
        (CubeVertices[f * 12 + j * 3 + 1] + 1) * 0.5 * size.Y,
        (CubeVertices[f * 12 + j * 3 + 2] + 1) * 0.5 * size.Z);

    static V3 Vec(double[] a) => a == null || a.Length < 3 ? new V3(0, 0, 0) : new V3(a[0], a[1], a[2]);

    /// <summary>
    /// Texel of a face at (a, b) along its first and second edge (0..1), like the game maps it.
    /// Returns false when the face's texture is missing.
    /// </summary>
    static bool Texel(PlayerLook look, PlayerLookFace face, int f, V3 size, double a, double b, out int r, out int g, out int bl, out int al)
    {
        r = g = bl = al = 0;
        return look.Textures.TryGetValue(face.Tex, out PlayerLookTexture t) && Texel(t, face, f, size, a, b, out r, out g, out bl, out al);
    }

    static bool Texel(PlayerLookTexture t, PlayerLookFace face, int f, V3 size, double a, double b, out int r, out int g, out int bl, out int al)
    {
        r = g = bl = al = 0;
        if (t.W <= 0 || t.H <= 0 || t.TW <= 0 || t.TH <= 0) return false;
        int rot = face.Rot;
        double u0c = CornerU[rot % 4], v0c = CornerV[rot % 4];
        double u1c = CornerU[(rot + 1) % 4], v1c = CornerV[(rot + 1) % 4];
        double u3c = CornerU[(rot + 3) % 4], v3c = CornerV[(rot + 3) % 4];
        double cu = u0c + a * (u1c - u0c) + b * (u3c - u0c);
        double cv = v0c + a * (v1c - v0c) + b * (v3c - v0c);
        double U0, V1, U2, V3_;
        if (face.Uv != null && face.Uv.Length == 4) { U0 = face.Uv[0]; V1 = face.Uv[1]; U2 = face.Uv[2]; V3_ = face.Uv[3]; }
        else
        {
            // automatic UV: the box size along the face
            int ax = FaceAxis[f];
            double sa = ax == 1 ? size.X : ax == 0 ? size.Z : size.X;
            double sb = ax == 1 ? size.Z : size.Y;
            U0 = 0; V1 = 0; U2 = sa; V3_ = sb;
        }
        double u = U0 + (U2 - U0) * cu, v = V3_ + (V1 - V3_) * cv;
        double kx = t.W / t.TW, ky = t.H / t.TH;
        double fu = Inside(u * kx, U0 * kx, U2 * kx), fv = Inside(v * ky, V1 * ky, V3_ * ky);
        int px = Math.Max(0, Math.Min(t.W - 1, (int)Math.Floor(fu)));
        int py = Math.Max(0, Math.Min(t.H - 1, (int)Math.Floor(fv)));
        byte[] pix = t.Pixels();
        int i = (py * t.W + px) * 4;
        if (i + 3 >= pix.Length) return false;
        r = pix[i]; g = pix[i + 1]; bl = pix[i + 2]; al = pix[i + 3];
        return true;
    }

    /// <summary>Keeps a pixel coordinate inside the face's texture rectangle (edges belong to the face).</summary>
    static double Inside(double x, double e1, double e2)
    {
        double lo = Math.Min(e1, e2), hi = Math.Max(e1, e2);
        if (hi - lo < 0.02) return (lo + hi) / 2;
        return Math.Max(lo + 0.01, Math.Min(hi - 0.01, x));
    }

    /// <summary>
    /// plain: any game model as it is (shape units, no body parts, no joints) — used by "Game model".
    /// stands: the statue won't be posed, so a big one is built without body parts (Big.Own = null).
    /// </summary>
    internal static Rest BuildRest(PlayerLook look, bool seraphShape, double sc, HashSet<string> hidden, bool plain = false, bool big = false, bool stands = false)
    {
        // ---- the element tree, standing straight (rest angles, no animation); items left off are skipped
        var nodes = new List<Node>();
        void Walk(PlayerLookElement e, Node parent, Aff parentWorld)
        {
            if (e.Slot != null && hidden.Contains(e.Slot)) return;
            V3 from = Vec(e.From), to = Vec(e.To), org = Vec(e.Origin);
            var lo = new V3(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Min(from.Z, to.Z));
            var size = new V3(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y), Math.Abs(to.Z - from.Z));
            M3 rs = M3.XYZ(e.RX, e.RY, e.RZ) * M3.Diag(e.SX == 0 ? 1 : e.SX, e.SY == 0 ? 1 : e.SY, e.SZ == 0 ? 1 : e.SZ);
            // the game: T(origin) · R · S · T(from - origin); children are relative to the parent's From
            var local = new Aff { M = rs, T = org + rs * (lo - org) };
            var n = new Node { El = e, Parent = parent, ParentWorld = parentWorld, World = parentWorld * local, Size = size };
            nodes.Add(n);
            if (e.Children != null) foreach (PlayerLookElement c in e.Children) if (c != null) Walk(c, n, n.World);
        }
        foreach (PlayerLookElement e in look.Elements) if (e != null) Walk(e, null, Aff.Id);

        // ---- body parts: the first element of each name (worn items hang under them)
        var seg = new Node[SP.BoneCount];
        foreach (Node n in nodes)
            for (int b = 0; b < SP.BoneCount; b++)
                if (seg[b] == null && string.Equals(n.El.Name, SP.SeraphBone[b], StringComparison.OrdinalIgnoreCase)) seg[b] = n;
        if (!plain && seg[SP.Pelvis] == null)
            throw new InvalidOperationException(Lang.L("This look has no player body.", "В этом облике нет тела игрока."));

        // body part box → statue (rest): the player's shape turned to face +Z, or the proto box
        var toStatue = new Aff[SP.BoneCount];
        var serAff = new Aff { M = SP.SerToStatue };
        for (int b = 0; b < SP.BoneCount; b++)
        {
            if (seg[b] == null) continue;
            if (seraphShape) toStatue[b] = serAff * seg[b].World;
            else
            {
                double[] pb = ProtoBox[b];
                V3 sz = seg[b].Size;
                double kx = (pb[3] - pb[0]) / Math.Max(0.1, sz.Z), ky = (pb[4] - pb[1]) / Math.Max(0.1, sz.Y), kz = (pb[5] - pb[2]) / Math.Max(0.1, sz.X);
                // part's z (its width) → statue x, y → y, the part's front (x = 0, the seraph looks to -X) → statue +z
                toStatue[b] = new Aff { M = new M3 { C = kx, E = ky, G = -kz }, T = new V3(pb[0], pb[1], pb[2] + kz * sz.X) };
            }
        }

        // ---- boxes: every element with something drawn on it, in statue units
        var boxes = new List<Box>();
        var segInv = new Aff[SP.BoneCount];
        for (int b = 0; b < SP.BoneCount; b++) if (seg[b] != null) segInv[b] = seg[b].World.Inv();
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (Node n in nodes)
        {
            bool any = false;
            for (int f = 0; f < 6; f++)
            {
                PlayerLookFace face = n.El.Faces != null && f < n.El.Faces.Length ? n.El.Faces[f] : null;
                if (face != null && face.Tex != null && look.Textures.ContainsKey(face.Tex)) { any = true; break; }
            }
            if (!any) continue;
            int bone = SP.Pelvis;
            for (Node a = n; a != null && !plain; a = a.Parent)
            {
                int hit = Array.IndexOf(seg, a);
                if (hit >= 0) { bone = hit; break; }
            }
            Aff m = plain ? n.World : toStatue[bone] * segInv[bone] * n.World;
            var box = new Box { Bone = bone, ToStatue = m, ToLocal = m.Inv(), Size = n.Size, Faces = n.El.Faces };
            for (int k = 0; k < 3; k++) { box.Lo[k] = double.MaxValue; box.Hi[k] = double.MinValue; }
            for (int c = 0; c < 8; c++)
            {
                V3 q = m.Apply(new V3((c & 1) == 0 ? 0 : n.Size.X, (c & 2) == 0 ? 0 : n.Size.Y, (c & 4) == 0 ? 0 : n.Size.Z));
                for (int k = 0; k < 3; k++) { box.Lo[k] = Math.Min(box.Lo[k], q[k]); box.Hi[k] = Math.Max(box.Hi[k], q[k]); }
            }
            minX = Math.Min(minX, box.Lo[0]); minY = Math.Min(minY, box.Lo[1]); minZ = Math.Min(minZ, box.Lo[2]);
            maxX = Math.Max(maxX, box.Hi[0]); maxY = Math.Max(maxY, box.Hi[1]); maxZ = Math.Max(maxZ, box.Hi[2]);
            boxes.Add(box);
        }
        if (boxes.Count == 0) throw new InvalidOperationException(Lang.L("This look has nothing drawn.", "В этом облике ничего не нарисовано."));

        // ---- the grid: sc voxels per statue unit, voxel i covers [(G + i) / sc, (G + i + 1) / sc]
        long GridAt(double k) =>
            (long)((Math.Ceiling(maxX * k) - Math.Floor(minX * k) + 4) * (Math.Ceiling(maxY * k) - Math.Floor(minY * k) + 4) * (Math.Ceiling(maxZ * k) - Math.Floor(minZ * k) + 4));
        if (GridAt(sc) > SP.MaxDense) big = true;
        if (big) CheckBig(boxes, sc, plain, stands, maxX - minX, maxY - minY, maxZ - minZ);
        // (a whole cell of air before a big model that isn't posed: cropped, its cells stay as they are)
        int rim = big && (plain || stands) ? 16 : 2;
        int gx = (int)Math.Floor(minX * sc) - rim, gy = (int)Math.Floor(minY * sc) - rim, gz = (int)Math.Floor(minZ * sc) - rim;
        int NX = (int)Math.Ceiling(maxX * sc) - gx + 2, NY = (int)Math.Ceiling(maxY * sc) - gy + 2, NZ = (int)Math.Ceiling(maxZ * sc) - gz + 2;
        // joints in grid voxels
        V3[] Joints()
        {
            var piv = new V3[SP.BoneCount];
            for (int b = 0; b < SP.BoneCount; b++)
            {
                V3 ps;
                if (plain) ps = new V3(0, 0, 0);
                else if (!seraphShape) ps = SP.Pivot[b];
                else
                {
                    Node n = seg[b];
                    int pb = b;
                    while (n == null && SP.ParentOf[pb] >= 0) { pb = SP.ParentOf[pb]; n = seg[pb]; }
                    ps = SP.SerToStatue * n.ParentWorld.Apply(Vec(n.El.Origin));
                }
                piv[b] = new V3(ps.X * sc - gx, ps.Y * sc - gy, ps.Z * sc - gz);
            }
            return piv;
        }
        if (big) return new Rest { Big = BuildBig(look, boxes, sc, plain, stands, gx, gy, gz, NX, NY, NZ), Piv = Joints() };

        int Idx(int x, int y, int z) => (x * NY + y) * NZ + z;
        var owner = new byte[NX * NY * NZ];   // body part + 1 of a solid voxel
        var rank = new int[SP.BoneCount];
        for (int i = 0; i < SP.DrawOrder.Length; i++) rank[SP.DrawOrder[i]] = i;

        // ---- solid: the voxel just inside every opaque texel of every face
        foreach (Box box in boxes)
            for (int f = 0; f < 6; f++)
            {
                PlayerLookFace face = box.Faces != null && f < box.Faces.Length ? box.Faces[f] : null;
                if (face == null || face.Tex == null || !look.Textures.TryGetValue(face.Tex, out PlayerLookTexture tex)) continue;
                FaceGrid(box, f, face, tex, sc, 16384, out V3 p0, out V3 e1, out V3 e3, out V3 inward, out int na, out int nb);
                for (int ia = 0; ia < na; ia++)
                    for (int ib = 0; ib < nb; ib++)
                    {
                        double a = (ia + 0.5) / na, bb = (ib + 0.5) / nb;
                        if (!Texel(look, face, f, box.Size, a, bb, out _, out _, out _, out int al) || al < 128) continue;
                        V3 s = box.ToStatue.Apply(p0 + e1 * a + e3 * bb + inward);
                        int x = (int)Math.Floor(s.X * sc) - gx, y = (int)Math.Floor(s.Y * sc) - gy, z = (int)Math.Floor(s.Z * sc) - gz;
                        if (x < 0 || y < 0 || z < 0 || x >= NX || y >= NY || z >= NZ) continue;
                        int i = Idx(x, y, z);
                        if (owner[i] == 0 || rank[box.Bone] < rank[owner[i] - 1]) owner[i] = (byte)(box.Bone + 1);
                    }
            }

        // ---- outside air: flood from the border; empty voxels it can't reach are inside closed parts
        // (one bit per voxel; the queue only holds the moving front, not the whole box)
        int total = NX * NY * NZ;
        var outside = new ulong[(total + 63) >> 6];
        var fq = new FrontQueue<int>(1 << 16);
        for (int x = 0; x < NX; x++)
            for (int y = 0; y < NY; y++)
                for (int z = 0; z < NZ; z++)
                    if (x == 0 || y == 0 || z == 0 || x == NX - 1 || y == NY - 1 || z == NZ - 1)
                    {
                        int i = Idx(x, y, z);
                        if (owner[i] == 0 && !Bit(outside, i)) { SetBit(outside, i); fq.Push(i); }
                    }
        int sx = NY * NZ, sy = NZ;
        int[] step = { sx, -sx, sy, -sy, 1, -1 };
        while (fq.Count > 0)
        {
            int i = fq.Pop();
            int x = i / sx, y = i / sy % NY, z = i % NZ;
            for (int d = 0; d < 6; d++)
            {
                if ((d == 0 && x == NX - 1) || (d == 1 && x == 0) || (d == 2 && y == NY - 1) || (d == 3 && y == 0) || (d == 4 && z == NZ - 1) || (d == 5 && z == 0)) continue;
                int j = i + step[d];
                if (owner[j] == 0 && !Bit(outside, j)) { SetBit(outside, j); fq.Push(j); }
            }
        }
        // inside voxels take the body part of the nearest solid voxel (a plain model has just one)
        if (plain)
        {
            byte one = (byte)(SP.Pelvis + 1);
            for (int i = 0; i < total; i++) if (owner[i] == 0 && !Bit(outside, i)) owner[i] = one;
        }
        else
        {
            for (int i = 0; i < total; i++) if (owner[i] != 0) fq.Push(i);
            while (fq.Count > 0)
            {
                int i = fq.Pop();
                int x = i / sx, y = i / sy % NY, z = i % NZ;
                for (int d = 0; d < 6; d++)
                {
                    if ((d == 0 && x == NX - 1) || (d == 1 && x == 0) || (d == 2 && y == NY - 1) || (d == 3 && y == 0) || (d == 4 && z == NZ - 1) || (d == 5 && z == 0)) continue;
                    int j = i + step[d];
                    if (owner[j] == 0 && !Bit(outside, j)) { owner[j] = owner[i]; fq.Push(j); }
                }
            }
        }

        // ---- the voxel limit ("Max voxels" in the settings), before the slow part
        long solidL = 0;
        for (int i = 0; i < total; i++) if (owner[i] != 0) solidL++;
        long budget = GeneratorTools.VoxelBudget;
        if (solidL > budget) throw TooManyVoxels(sc, solidL, budget);
        int solid = (int)solidL;

        // ---- colours, kept for solid voxels only: column (x, y) has the solid voxels colStart[c] .. colStart[c + 1] - 1, by z
        int ncol = NX * NY;
        var colStart = new int[ncol + 1];
        var solidZ = new int[solid];
        {
            int r = 0;
            for (int cc = 0; cc < ncol; cc++)
            {
                colStart[cc] = r;
                int b0 = cc * NZ;
                for (int z = 0; z < NZ; z++) if (owner[b0 + z] != 0) solidZ[r++] = z;
            }
            colStart[ncol] = r;
        }
        int RankOf(int gi)
        {
            int cc = gi / NZ, zz = gi - cc * NZ, lo = colStart[cc], hi = colStart[cc + 1] - 1;
            while (lo <= hi)
            {
                int m = (lo + hi) >> 1, v = solidZ[m];
                if (v == zz) return m;
                if (v < zz) lo = m + 1; else hi = m - 1;
            }
            return -1;
        }

        // each visible voxel looks outward and takes the first opaque texel it sees
        var col = new int[solid];
        for (int i = 0; i < solid; i++) col[i] = -1;
        var dirs = new[] { new V3(1, 0, 0), new V3(-1, 0, 0), new V3(0, 1, 0), new V3(0, -1, 0), new V3(0, 0, 1), new V3(0, 0, -1) };
        double reach = 1.6 / sc;
        BoxGrid near = boxes.Count > 64 ? new BoxGrid(boxes, Math.Max(1.0, 3.0 / sc)) : null;
        var nearBoxes = new List<Box>();
        int rk = 0;
        for (int x = 0; x < NX; x++)
            for (int y = 0; y < NY; y++)
                for (int z = 0; z < NZ; z++)
                {
                    int i = Idx(x, y, z);
                    if (owner[i] == 0) continue;
                    double bestT = double.MaxValue;
                    int bestCol = -1;
                    for (int d = 0; d < 6; d++)
                    {
                        int nx = x + (int)dirs[d].X, ny = y + (int)dirs[d].Y, nz = z + (int)dirs[d].Z;
                        if (nx < 0 || ny < 0 || nz < 0 || nx >= NX || ny >= NY || nz >= NZ) continue;
                        if (!Bit(outside, Idx(nx, ny, nz))) continue;
                        var c = new V3((x + gx + 0.5) / sc, (y + gy + 0.5) / sc, (z + gz + 0.5) / sc);
                        V3 o = c + dirs[d] * (1.0 / sc);
                        V3 dir = dirs[d] * -1;
                        List<Box> cand = near == null ? boxes : near.Near(o, o + dir * reach, nearBoxes);
                        if (RayColour(look, cand, o, dir, reach, out double t, out int rgb) && t < bestT) { bestT = t; bestCol = rgb; }
                    }
                    col[rk++] = bestCol;
                }
        outside = null;
        // voxels that saw nothing (inside, or edges of open boxes) take the colour of the nearest coloured one
        rk = 0;
        for (int i = 0; i < total; i++) if (owner[i] != 0 && col[rk++] >= 0) fq.Push(i);
        if (fq.Count == 0) throw new InvalidOperationException(Lang.L("The look's textures are empty.", "Текстуры облика пустые."));
        while (fq.Count > 0)
        {
            int i = fq.Pop();
            int ci = col[RankOf(i)];
            int x = i / sx, y = i / sy % NY, z = i % NZ;
            for (int d = 0; d < 6; d++)
            {
                if ((d == 0 && x == NX - 1) || (d == 1 && x == 0) || (d == 2 && y == NY - 1) || (d == 3 && y == 0) || (d == 4 && z == NZ - 1) || (d == 5 && z == 0)) continue;
                int j = i + step[d];
                if (owner[j] == 0) continue;
                int rj = RankOf(j);
                if (col[rj] < 0) { col[rj] = ci; fq.Push(j); }
            }
        }

        // ---- palette (at most 255 colours) and the statue; a plain model keeps the colours in place of the owners
        byte[][] pal;
        byte[] qcol = Quantize(col, out pal);
        byte[] idx = plain ? owner : new byte[total];
        rk = 0;
        for (int i = 0; i < total; i++) if (owner[i] != 0) idx[i] = qcol[rk++];
        var st = new SP.Statue { NX = NX, NY = NY, NZ = NZ, Col = idx, Palette = pal, Unit = sc };
        // statue grid index (x * NY + y) * NZ + z is the same as Idx

        return new Rest { St = st, Owner = owner, Piv = Joints() };
    }

    /// <summary>How a face is sampled: its corner and edges, the step just inside the box, and the points along each edge.</summary>
    static void FaceGrid(Box box, int f, PlayerLookFace face, PlayerLookTexture tex, double sc, int cap, out V3 p0, out V3 e1, out V3 e3, out V3 inward, out int na, out int nb)
    {
        p0 = Corner(f, 0, box.Size);
        e1 = Corner(f, 1, box.Size) - p0;
        e3 = Corner(f, 3, box.Size) - p0;
        double len1 = (box.ToStatue.M * e1).Length * sc, len3 = (box.ToStatue.M * e3).Length * sc;
        // texels along each edge, so no texel is skipped
        double[] uv = face.Uv;
        double texA = 0, texB = 0;
        if (uv != null && uv.Length == 4)
        {
            double du = Math.Abs(uv[2] - uv[0]) * tex.W / Math.Max(1e-6, tex.TW), dv = Math.Abs(uv[1] - uv[3]) * tex.H / Math.Max(1e-6, tex.TH);
            texA = Math.Max(du, dv); texB = texA;
        }
        else { texA = len1 / sc * 2; texB = len3 / sc * 2; }
        // (the cap only guards against nonsense: the size check already limits big sizes)
        na = (int)Math.Min(cap, Math.Max(1, Math.Ceiling(Math.Max(len1 * 2, texA * 1.5))));
        nb = (int)Math.Min(cap, Math.Max(1, Math.Ceiling(Math.Max(len3 * 2, texB * 1.5))));
        int ax = FaceAxis[f];
        var axis = new V3(ax == 0 ? 1 : 0, ax == 1 ? 1 : 0, ax == 2 ? 1 : 0);
        double axisLen = (box.ToStatue.M * axis).Length;
        double inset = Math.Min(0.45 / (sc * Math.Max(1e-6, axisLen)), box.Size[ax] / 2);
        inward = axis * (-FaceSign[f] * inset);
    }

    // ===================================================================== big models, by blocks of 16³
    // The dense way above keeps a byte for every voxel of the box around the model and goes through all of them, so it
    // is only for small ones. Here the box is cut into cells of 16³: empty cells take nothing, cells deep inside all
    // share one ready array of their colour, and only cells with a part of the surface have their own voxels.
    // The visible voxels come out as in the dense way (the palette may round colours a little differently when there are
    // more than 255); body parts and colours of hidden ones are spread by blocks of 4³ instead of voxel by voxel.

    /// <summary>A model in cells: cell (x * CY + y) * CZ + z, voxel (x * 16 + y) * 16 + z in it; null = empty.</summary>
    internal sealed class Cells
    {
        public int NX, NY, NZ, CX, CY, CZ;
        public byte[][] Own;       // body part + 1 (null for a plain model and a statue that just stands)
        public byte[][] Col;       // palette index
        public byte[][] Palette;
        public double Unit;
        public long Solid;

        public static bool IsFull(byte[] c) => c != null && c[0] != 0 && ReferenceEquals(c, GeneratorTools.FullCell(c[0]));

        /// <summary>The voxels' bounds (inclusive).</summary>
        public bool Bounds(out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)
        {
            int ax = int.MaxValue, ay = int.MaxValue, az = int.MaxValue, bx = -1, by = -1, bz = -1;
            for (int ci = 0; ci < Col.Length; ci++)
            {
                byte[] c = Col[ci];
                if (c == null) continue;
                int x = ci / (CY * CZ) * 16, y = ci / CZ % CY * 16, z = ci % CZ * 16;
                // a cell that can't move the bounds is not looked through
                if (x >= ax && x + 15 <= bx && y >= ay && y + 15 <= by && z >= az && z + 15 <= bz) continue;
                for (int li = 0; li < 4096; li++)
                {
                    if (c[li] == 0) continue;
                    int vx = x + (li >> 8), vy = y + ((li >> 4) & 15), vz = z + (li & 15);
                    if (vx < ax) ax = vx; if (vx > bx) bx = vx;
                    if (vy < ay) ay = vy; if (vy > by) by = vy;
                    if (vz < az) az = vz; if (vz > bz) bz = vz;
                }
            }
            x0 = ax; y0 = ay; z0 = az; x1 = bx; y1 = by; z1 = bz;
            return bx >= 0;
        }

        /// <summary>The whole model cropped to its voxels, turned by quarters; null when it is empty.</summary>
        public GeneratedShape Whole(int quarters) =>
            Bounds(out int x0, out int y0, out int z0, out int x1, out int y1, out int z1) ? ToShape(x0, y0, z0, x1 - x0 + 1, y1 - y0 + 1, z1 - z0 + 1, quarters) : null;

        /// <summary>
        /// The box w × h × d that starts at (x0, y0, z0), moved to 0, 0, 0 and turned by quarters around the vertical
        /// (the same way as the model turn).
        /// </summary>
        public GeneratedShape ToShape(int x0, int y0, int z0, int w, int h, int d, int quarters)
        {
            var shape = GeneratedShape.Sparse();
            for (int i = 1; i < 256; i++) if (Palette[i] != null) shape.Palette[i] = (byte[])Palette[i].Clone();
            quarters &= 3;
            int ow = (quarters & 1) == 0 ? w : d, od = (quarters & 1) == 0 ? d : w;
            int tx = (ow + 15) >> 4, ty = (h + 15) >> 4, tz = (od + 15) >> 4;
            // output (X, Z) → box (x, z): x = ox + X * xx + Z * xz, z = oz + X * zx + Z * zz
            int ox, xx, xz, oz, zx, zz;
            switch (quarters)
            {
                case 0: ox = 0; xx = 1; xz = 0; oz = 0; zx = 0; zz = 1; break;
                case 1: ox = w - 1; xx = 0; xz = -1; oz = 0; zx = 1; zz = 0; break;
                case 2: ox = w - 1; xx = -1; xz = 0; oz = d - 1; zx = 0; zz = -1; break;
                default: ox = 0; xx = 0; xz = 1; oz = d - 1; zx = -1; zz = 0; break;
            }
            var slab = new byte[ty * tz][];
            for (int cx = 0; cx < tx; cx++)
            {
                int cx_ = cx;
                Parallel.For(0, slab.Length, k =>
                {
                    int cy = k / tz, cz = k % tz, X = cx_ * 16, Y = cy * 16, Z = cz * 16;
                    int ya = Y + y0, yb = ya + 15;
                    int pa = ox + X * xx + Z * xz + x0, pb = pa + 15 * (xx + xz), qa = oz + X * zx + Z * zz + z0, qb = qa + 15 * (zx + zz);
                    slab[k] = Cut(Math.Min(pa, pb), ya, Math.Min(qa, qb), pa, qa, xx, xz, zx, zz, x0, y0, z0, w, h, d);
                });
                for (int k = 0; k < slab.Length; k++) if (slab[k] != null) shape.SetCell(cx, k / tz, k % tz, slab[k]);
            }
            return shape;
        }

        byte[] Cut(int mx, int my, int mz, int px, int pz, int xx, int xz, int zx, int zz, int x0, int y0, int z0, int w, int h, int d)
        {
            // the up to 8 source cells under this one
            byte[] same = null;
            bool first = true, uniform = true, any = false;
            for (int a = mx >> 4; a <= (mx + 15) >> 4; a++)
                for (int b = my >> 4; b <= (my + 15) >> 4; b++)
                    for (int c = mz >> 4; c <= (mz + 15) >> 4; c++)
                    {
                        byte[] s = a < 0 || b < 0 || c < 0 || a >= CX || b >= CY || c >= CZ ? null : Col[(a * CY + b) * CZ + c];
                        if (s != null) any = true;
                        if (first) { same = s; first = false; } else if (!ReferenceEquals(s, same)) uniform = false;
                    }
            if (!any) return null;
            bool inside = mx >= x0 && my >= y0 && mz >= z0 && mx + 15 < x0 + w && my + 15 < y0 + h && mz + 15 < z0 + d;
            if (uniform && inside && (IsFull(same) || (xx == 1 && zz == 1))) return same; // (full, or exactly one unturned cell)
            var r = new byte[4096];
            int n = 0;
            for (int i = 0; i < 16; i++)
                for (int k = 0; k < 16; k++)
                {
                    int x = px + i * xx + k * xz, z = pz + i * zx + k * zz;
                    if (x < x0 || z < z0 || x >= x0 + w || z >= z0 + d) continue;
                    int cxz = (x >> 4) * CY, lxz = ((x & 15) << 8) | (z & 15);
                    for (int j = 0; j < 16; j++)
                    {
                        int y = my + j;
                        if (y < y0 || y >= y0 + h) continue;
                        byte[] s = Col[(cxz + (y >> 4)) * CZ + (z >> 4)];
                        if (s == null) continue;
                        byte v = s[lxz | ((y & 15) << 4)];
                        if (v == 0) continue;
                        r[(i << 8) | (j << 4) | k] = v;
                        n++;
                    }
                }
            return n == 0 ? null : Shared(r, n);
        }

        /// <summary>A cell full of one value is swapped for the shared one.</summary>
        public static byte[] Shared(byte[] c, int count)
        {
            if (count < 4096) return c;
            for (int i = 1; i < 4096; i++) if (c[i] != c[0]) return c;
            return GeneratorTools.FullCell(c[0]);
        }
    }

    /// <summary>The longest side a model may have, voxels (1024 blocks), like the size sliders of the other generators.</summary>
    const int MaxSide = 16384;

    /// <summary>Rough memory need of the cells at a size: every cell of the box, plus the ones with a part of the surface.</summary>
    static double BigBytes(List<Box> boxes, double k, bool plain, bool stands, double sx, double sy, double sz)
    {
        double all = Math.Ceiling(sx * k / 16 + 1) * Math.Ceiling(sy * k / 16 + 1) * Math.Ceiling(sz * k / 16 + 1), surface = 0;
        foreach (Box b in boxes)
        {
            double a = (b.ToStatue.M * new V3(b.Size.X, 0, 0)).Length * k / 16, c = (b.ToStatue.M * new V3(0, b.Size.Y, 0)).Length * k / 16, d = (b.ToStatue.M * new V3(0, 0, b.Size.Z)).Length * k / 16;
            surface += 2 * ((a + 1) * (c + 1) + (a + 1) * (d + 1) + (c + 1) * (d + 1));
        }
        surface = Math.Min(surface, all);
        return all * (plain ? 40 : 100) + surface * (plain || stands ? 11000 : 16000);
    }

    /// <summary>Says which size still fits when this one is over 1024 blocks or over the free memory.</summary>
    static void CheckBig(List<Box> boxes, double sc, bool plain, bool stands, double sx, double sy, double sz)
    {
        double Free()
        {
            GCMemoryInfo gi = GC.GetGCMemoryInfo();
            if (gi.MemoryLoadBytes == 0) { GC.Collect(); gi = GC.GetGCMemoryInfo(); } // (known only after a collection)
            double all = gi.TotalAvailableMemoryBytes;
            return 0.85 * Math.Max(all * 0.25, all - gi.MemoryLoadBytes);
        }
        double free = Free();
        double longest = Math.Max(sx, Math.Max(sy, sz));
        bool Fits(double k) => longest * k <= MaxSide + 0.5 && BigBytes(boxes, k, plain, stands, sx, sy, sz) <= free
            && (sx * k / 16 + 2) * (sy * k / 16 + 2) * (sz * k / 16 + 2) < 1.5e9;
        if (Fits(sc)) return;
        if (longest * sc <= MaxSide + 0.5)
        {
            GC.Collect(); // the last big model may still take its place
            free = Free();
            if (Fits(sc)) return;
        }
        double ok = 0, bad = sc;
        for (int it = 0; it < 40; it++) { double mid = (ok + bad) / 2; if (Fits(mid)) ok = mid; else bad = mid; }
        string best = (Math.Floor(ok * 10) / 10).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);
        int bx = (int)Math.Ceiling(sx * sc / 16), by = (int)Math.Ceiling(sy * sc / 16), bz = (int)Math.Ceiling(sz * sc / 16);
        throw new InvalidOperationException(string.Format(longest * sc > MaxSide + 0.5
            ? Lang.L("At this size the model would be {1}×{2}×{3} blocks, and the limit is 1024 a side; for this model the size can be at most {0}.",
                     "При таком масштабе модель заняла бы {1}×{2}×{3} блоков, а предел — 1024 по стороне; для этой модели масштаб не больше {0}.")
            : Lang.L("At this size the model would be {1}×{2}×{3} blocks — there is not enough free memory for it; now the size can be at most {0}.",
                     "При таком масштабе модель заняла бы {1}×{2}×{3} блоков — на неё не хватит свободной памяти; сейчас масштаб не больше {0}."), best, bx, by, bz));
    }

    static InvalidOperationException TooManyVoxels(double sc, long solid, long budget)
    {
        double fit = Math.Floor(sc * Math.Pow((double)budget / solid, 1.0 / 3) * 10) / 10;
        var cu = System.Globalization.CultureInfo.CurrentCulture;
        return new InvalidOperationException(string.Format(Lang.L(
            "At size {0} the model has {1:N0} voxels — more than \"Max voxels\" ({2:N0}). Use a size up to about {3}, or raise \"Max voxels\" in the Settings tab.",
            "При масштабе {0} в модели {1:N0} вокселей — больше, чем «Макс. вокселей» ({2:N0}). Масштаб — примерно до {3}, или поднимите «Макс. вокселей» во вкладке «Настройки»."),
            sc.ToString("0.###", cu), solid, budget, Math.Max(0.1, fit).ToString("0.#", cu)));
    }

    /// <summary>One face of a box, ready for sampling.</summary>
    sealed class FaceJob
    {
        public Box Box;
        public int F, Na, Nb, From, To;
        public PlayerLookFace Face;
        public PlayerLookTexture Tex;
        public V3 P0, E1, E3, Inward;
    }

    static Cells BuildBig(PlayerLook look, List<Box> boxes, double sc, bool plain, bool stands, int gx, int gy, int gz, int NX, int NY, int NZ)
    {
        int CX = (NX + 15) >> 4, CY = (NY + 15) >> 4, CZ = (NZ + 15) >> 4;
        var own = new byte[CX * CY * CZ][];
        var rank = new int[SP.BoneCount];
        for (int i = 0; i < SP.DrawOrder.Length; i++) rank[SP.DrawOrder[i]] = i;

        // ---- solid: the voxel just inside every opaque texel of every face (as in the dense way, in parallel)
        foreach (PlayerLookTexture t in look.Textures.Values) t?.Pixels();
        var jobs = new List<FaceJob>();
        foreach (Box box in boxes)
            for (int f = 0; f < 6; f++)
            {
                PlayerLookFace face = box.Faces != null && f < box.Faces.Length ? box.Faces[f] : null;
                if (face == null || face.Tex == null || !look.Textures.TryGetValue(face.Tex, out PlayerLookTexture tex)) continue;
                FaceGrid(box, f, face, tex, sc, 4 * MaxSide, out V3 p0, out V3 e1, out V3 e3, out V3 inward, out int na, out int nb);
                int rows = Math.Max(1, 65536 / nb);
                for (int a = 0; a < na; a += rows)
                    jobs.Add(new FaceJob { Box = box, F = f, Face = face, Tex = tex, P0 = p0, E1 = e1, E3 = e3, Inward = inward, Na = na, Nb = nb, From = a, To = Math.Min(na, a + rows) });
            }
        Parallel.ForEach(jobs, j =>
        {
            Box box = j.Box;
            int part = stands ? SP.Pelvis : box.Bone; // (a standing statue is one part)
            byte me = (byte)(part + 1);
            int myRank = rank[part], lastCell = -1;
            byte[] cell = null;
            for (int ia = j.From; ia < j.To; ia++)
                for (int ib = 0; ib < j.Nb; ib++)
                {
                    double a = (ia + 0.5) / j.Na, bb = (ib + 0.5) / j.Nb;
                    if (!Texel(j.Tex, j.Face, j.F, box.Size, a, bb, out _, out _, out _, out int al) || al < 128) continue;
                    V3 s = box.ToStatue.Apply(j.P0 + j.E1 * a + j.E3 * bb + j.Inward);
                    int x = (int)Math.Floor(s.X * sc) - gx, y = (int)Math.Floor(s.Y * sc) - gy, z = (int)Math.Floor(s.Z * sc) - gz;
                    if (x < 0 || y < 0 || z < 0 || x >= NX || y >= NY || z >= NZ) continue;
                    int ci = ((x >> 4) * CY + (y >> 4)) * CZ + (z >> 4);
                    if (ci != lastCell)
                    {
                        cell = Volatile.Read(ref own[ci]);
                        if (cell == null)
                        {
                            var fresh = new byte[4096];
                            cell = Interlocked.CompareExchange(ref own[ci], fresh, null) ?? fresh;
                        }
                        lastCell = ci;
                    }
                    ref byte v = ref cell[((x & 15) << 8) | ((y & 15) << 4) | (z & 15)];
                    while (true)
                    {
                        byte cur = Volatile.Read(ref v);
                        if (cur == me || (cur != 0 && myRank >= rank[cur - 1])) break;
                        if (Interlocked.CompareExchange(ref v, me, cur) == cur) break;
                    }
                }
        });
        jobs = null;

        // ---- inside: whatever the outside air can't reach
        const byte Inside = 255;
        GeneratorTools.FillInterior(own, CX, CY, CZ, plain || stands ? (byte)(SP.Pelvis + 1) : Inside);
        long solid = 0;
        Parallel.For(0, CX, () => 0L, (cx, _, n) =>
        {
            for (int ci = cx * CY * CZ; ci < (cx + 1) * CY * CZ; ci++)
            {
                byte[] c = own[ci];
                if (c == null) continue;
                if (Cells.IsFull(c)) { n += 4096; continue; }
                for (int i = 0; i < 4096; i++) if (c[i] != 0) n++;
            }
            return n;
        }, n => Interlocked.Add(ref solid, n));
        long budget = GeneratorTools.VoxelBudget;
        if (solid > budget) throw TooManyVoxels(sc, solid, budget);

        Blocks blocks = null;
        if (!plain)
        {
            // inside voxels take the body part of the nearest solid voxel
            blocks = new Blocks(own, CY, CZ);
            if (!stands) SpreadOwners(own, blocks, Inside);
        }

        // ---- colours: each visible voxel looks outward and takes the first opaque texel it sees
        double reach = 1.6 / sc;
        var seenAt = new ushort[own.Length][];
        var seenCol = new int[own.Length][];
        var counts = new Dictionary<int, long>();
        BoxGrid grid = boxes.Count > 64 ? new BoxGrid(boxes, Math.Max(1.0, 16.0 / sc)) : null;
        var dirs = new[] { new V3(1, 0, 0), new V3(-1, 0, 0), new V3(0, 1, 0), new V3(0, -1, 0), new V3(0, 0, 1), new V3(0, 0, -1) };
        Parallel.For(0, own.Length, () => new Painter(grid), (ci, _, w) =>
        {
            byte[] c = own[ci];
            if (c == null || Cells.IsFull(c)) return w;
            int cx = ci / (CY * CZ), cy = ci / CZ % CY, cz = ci % CZ, bx = cx * 16, by = cy * 16, bz = cz * 16;
            // the boxes near this cell, in their own order
            var lo = new V3((bx + gx - 2) / sc, (by + gy - 2) / sc, (bz + gz - 2) / sc);
            var hi = new V3((bx + gx + 18) / sc, (by + gy + 18) / sc, (bz + gz + 18) / sc);
            List<Box> all = w.Grid == null ? boxes : w.Grid.Near(lo, hi, w.Near);
            w.Boxes.Clear();
            foreach (Box b in all)
                if (b.Hi[0] >= lo.X && b.Lo[0] <= hi.X && b.Hi[1] >= lo.Y && b.Lo[1] <= hi.Y && b.Hi[2] >= lo.Z && b.Lo[2] <= hi.Z) w.Boxes.Add(b);
            int n = 0;
            for (int li = 0; li < 4096; li++)
            {
                if (c[li] == 0) continue;
                int x = li >> 8, y = (li >> 4) & 15, z = li & 15;
                double bestT = double.MaxValue;
                int bestCol = -1;
                for (int d = 0; d < 6; d++)
                {
                    bool air;
                    switch (d)
                    {
                        case 0: air = x < 15 ? c[li + 256] == 0 : Air(own, cx + 1 < CX ? ci + CY * CZ : -1, li - 15 * 256); break;
                        case 1: air = x > 0 ? c[li - 256] == 0 : Air(own, cx > 0 ? ci - CY * CZ : -1, li + 15 * 256); break;
                        case 2: air = y < 15 ? c[li + 16] == 0 : Air(own, cy + 1 < CY ? ci + CZ : -1, li - 15 * 16); break;
                        case 3: air = y > 0 ? c[li - 16] == 0 : Air(own, cy > 0 ? ci - CZ : -1, li + 15 * 16); break;
                        case 4: air = z < 15 ? c[li + 1] == 0 : Air(own, cz + 1 < CZ ? ci + 1 : -1, li - 15); break;
                        default: air = z > 0 ? c[li - 1] == 0 : Air(own, cz > 0 ? ci - 1 : -1, li + 15); break;
                    }
                    if (!air) continue;
                    var p = new V3((bx + x + gx + 0.5) / sc, (by + y + gy + 0.5) / sc, (bz + z + gz + 0.5) / sc);
                    V3 o = p + dirs[d] * (1.0 / sc);
                    if (RayColour(look, w.Boxes, o, dirs[d] * -1, reach, out double t, out int rgb) && t < bestT) { bestT = t; bestCol = rgb; }
                }
                if (bestCol < 0) continue;
                w.At[n] = (ushort)li;
                w.Col[n++] = bestCol;
                w.Counts.TryGetValue(bestCol, out long k);
                w.Counts[bestCol] = k + 1;
            }
            if (n > 0)
            {
                seenAt[ci] = w.At.AsSpan(0, n).ToArray();
                seenCol[ci] = w.Col.AsSpan(0, n).ToArray();
            }
            return w;
        }, w =>
        {
            lock (counts)
                foreach (var kv in w.Counts) { counts.TryGetValue(kv.Key, out long k); counts[kv.Key] = k + kv.Value; }
        });
        if (counts.Count == 0) throw new InvalidOperationException(Lang.L("The look's textures are empty.", "Текстуры облика пустые."));
        // (sorted, so the palette doesn't depend on which thread came first)
        var ordered = new List<KeyValuePair<int, long>>(counts);
        ordered.Sort((a, b) => a.Key.CompareTo(b.Key));
        Dictionary<int, byte> map = MakePalette(ordered, out byte[][] pal);

        // ---- hidden voxels take the colour of the nearest coloured one in their cell; cells with none, of the nearest cell
        byte[][] col = plain ? own : new byte[own.Length][];
        byte[] Seen(int ci)
        {
            ushort[] at = seenAt[ci];
            if (at == null) return null;
            var v = new byte[4096];
            int[] rgb = seenCol[ci];
            for (int i = 0; i < at.Length; i++) v[at[i]] = map[rgb[i]];
            seenAt[ci] = null; seenCol[ci] = null;
            return v;
        }
        if (blocks != null)
        {
            SpreadColours(own, col, blocks, Seen);
            return new Cells { NX = NX, NY = NY, NZ = NZ, CX = CX, CY = CY, CZ = CZ, Own = stands ? null : own, Col = col, Palette = pal, Unit = sc, Solid = solid };
        }
        var waits = new byte[4096];           // stands for "a whole cell without a colour yet" (told by its reference)
        var blank = new byte[own.Length][];   // cells without any colour yet, with their own voxels
        Parallel.For(0, own.Length, ci =>
        {
            byte[] c = own[ci];
            if (c == null) return;
            if (Cells.IsFull(c)) { col[ci] = waits; return; }
            byte[] v = Seen(ci);
            if (v == null) { blank[ci] = c; col[ci] = waits; return; }
            SpreadLocal(v, c);
            col[ci] = v;
        });
        SpreadCells(col, CX, CY, CZ, c => ReferenceEquals(c, waits), 1);
        Parallel.For(0, own.Length, ci =>
        {
            byte[] c = blank[ci];
            if (c == null) return;
            byte one = col[ci][0];
            var v = new byte[4096];
            int n = 0;
            for (int i = 0; i < 4096; i++) if (c[i] != 0) { v[i] = one; n++; }
            col[ci] = Cells.Shared(v, n);
        });
        return new Cells { NX = NX, NY = NY, NZ = NZ, CX = CX, CY = CY, CZ = CZ, Col = col, Palette = pal, Unit = sc, Solid = solid };
    }

    /// <summary>What one thread needs while colouring.</summary>
    sealed class Painter
    {
        public readonly BoxGrid Grid;
        public readonly List<Box> Near = new List<Box>(), Boxes = new List<Box>();
        public readonly ushort[] At = new ushort[4096];
        public readonly int[] Col = new int[4096];
        public readonly Dictionary<int, long> Counts = new Dictionary<int, long>();
        public Painter(BoxGrid g) { Grid = g == null ? null : new BoxGrid(g); }
    }

    static bool Air(byte[][] own, int ci, int li)
    {
        if (ci < 0) return true;
        byte[] c = own[ci];
        return c == null || c[li] == 0;
    }

    /// <summary>Inside one cell: solid voxels without a value (0) take the one of the nearest voxel that has it.</summary>
    static void SpreadLocal(byte[] v, byte[] solid)
    {
        Span<ushort> q = stackalloc ushort[4096];
        int head = 0, tail = 0, left = 0;
        for (int i = 0; i < 4096; i++)
        {
            if (solid[i] != 0 && v[i] == 0) left++;
            else if (v[i] != 0) q[tail++] = (ushort)i;
        }
        if (left == 0 || tail == 0) return;
        byte any = v[q[0]];
        while (head < tail && left > 0)
        {
            int i = q[head++];
            byte b = v[i];
            for (int d = 0; d < 6; d++)
            {
                int j = Next(i, d);
                if (j < 0 || solid[j] == 0 || v[j] != 0) continue;
                v[j] = b;
                left--;
                q[tail++] = (ushort)j;
            }
        }
        if (left == 0) return;
        // pieces that touch no coloured voxel inside this cell: the nearest one through the air
        Span<byte> t = stackalloc byte[4096];
        head = tail = 0;
        for (int i = 0; i < 4096; i++)
            if (v[i] != 0) { t[i] = v[i]; q[tail++] = (ushort)i; }
        while (head < tail)
        {
            int i = q[head++];
            for (int d = 0; d < 6; d++)
            {
                int j = Next(i, d);
                if (j < 0 || t[j] != 0) continue;
                t[j] = t[i];
                q[tail++] = (ushort)j;
            }
        }
        for (int i = 0; i < 4096; i++) if (solid[i] != 0 && v[i] == 0) v[i] = t[i] != 0 ? t[i] : any;
    }

    /// <summary>
    /// Body parts of the inside voxels (marked todo), spread from the solid ones by blocks of 4³. A block is at
    /// n * 64 + (x * 4 + y) * 4 + z, n = the number of its cell among the non-empty ones.
    /// </summary>
    static void SpreadOwners(byte[][] own, Blocks bl, byte todo)
    {
        int count = bl.Count;
        int[] cellOf = bl.CellOf;
        // each block: todo = all inside, 0 = only air, else the part met most often in it
        var lab = new Bytes(count * 64L);
        Parallel.For(0, count, n =>
        {
            byte[] c = own[cellOf[n]];
            if (Cells.IsFull(c)) { for (int b = 0; b < 64; b++) lab[n * 64L + b] = todo; return; }
            Span<int> votes = stackalloc int[256];
            Span<byte> add = stackalloc byte[64];
            for (int b = 0; b < 64; b++)
            {
                int at = ((b >> 4) << 10) | (((b >> 2) & 3) << 6) | ((b & 3) << 2), inside = 0, best = 0;
                votes.Clear();
                for (int k = 0; k < 64; k++)
                {
                    byte v = c[at + (((k >> 4) << 8) | (((k >> 2) & 3) << 4) | (k & 3))];
                    if (v == todo) inside++;
                    else if (v != 0 && (++votes[v] > votes[best] || best == 0)) best = v;
                }
                lab[n * 64L + b] = inside == 64 ? todo : (byte)best;
                // inside voxels next to solid ones: the nearest in the block, layer by layer
                while (best != 0 && inside > 0)
                {
                    int was = inside;
                    add.Clear();
                    for (int k = 0; k < 64; k++)
                    {
                        int i = at + (((k >> 4) << 8) | (((k >> 2) & 3) << 4) | (k & 3));
                        if (c[i] != todo) continue;
                        int x = k >> 4, y = (k >> 2) & 3, z = k & 3;
                        byte v = x > 0 && Part(c[i - 256], todo) ? c[i - 256] : x < 3 && Part(c[i + 256], todo) ? c[i + 256]
                            : y > 0 && Part(c[i - 16], todo) ? c[i - 16] : y < 3 && Part(c[i + 16], todo) ? c[i + 16]
                            : z > 0 && Part(c[i - 1], todo) ? c[i - 1] : z < 3 && Part(c[i + 1], todo) ? c[i + 1] : (byte)0;
                        add[k] = v;
                    }
                    for (int k = 0; k < 64; k++)
                        if (add[k] != 0) { c[at + (((k >> 4) << 8) | (((k >> 2) & 3) << 4) | (k & 3))] = add[k]; inside--; }
                    if (inside == was) break; // (cut off from the solid ones inside this block: the block's part, below)
                }
            }
        });
        var q = new FrontQueue<long>(1 << 16);
        // the first step takes the part from the touching side: a block on the wall between two parts holds both
        // (Fresh: reached in this step, not a block to start from)
        const byte Fresh = 64;
        for (long i = 0; i < lab.Length; i++)
        {
            byte from = lab[i];
            if (from == 0 || from == todo || (from & Fresh) != 0) continue;
            for (int d = 0; d < 6; d++)
            {
                long j = bl.Beside(i, d);
                if (j < 0 || lab[j] != todo) continue;
                lab[j] = (byte)(SidePart(own[cellOf[(int)(i >> 6)]], (int)(i & 63), d, todo, from) | Fresh);
                q.Push(j);
            }
        }
        while (q.Count > 0)
        {
            long i = q.Pop();
            for (int d = 0; d < 6; d++)
            {
                long j = bl.Beside(i, d);
                if (j >= 0 && lab[j] == todo) { lab[j] = lab[i]; q.Push(j); }
            }
        }
        Parallel.For(0, count, n =>
        {
            int ci = cellOf[n];
            byte[] c = own[ci];
            byte At(int b) { byte v = lab[n * 64L + b]; return v == 0 || v == todo ? (byte)(SP.Pelvis + 1) : (byte)(v & ~Fresh); }
            if (Cells.IsFull(c))
            {
                byte one = At(0);
                bool same = true;
                for (int b = 1; b < 64 && same; b++) same = At(b) == one;
                if (same) { own[ci] = GeneratorTools.FullCell(one); return; }
                c = own[ci] = (byte[])c.Clone();
            }
            for (int i = 0; i < 4096; i++)
                if (c[i] == todo) c[i] = At(((i >> 10) << 4) | (((i >> 6) & 3) << 2) | ((i >> 2) & 3));
        });
    }

    static bool Part(byte v, byte todo) => v != 0 && v != todo;

    /// <summary>The body part met most often on one side of a 4³ block.</summary>
    static byte SidePart(byte[] c, int b, int d, byte todo, byte none)
    {
        int at = ((b >> 4) << 10) | (((b >> 2) & 3) << 6) | ((b & 3) << 2), axis = d >> 1, end = (d & 1) == 0 ? 3 : 0;
        Span<int> votes = stackalloc int[16];
        votes.Clear();
        byte best = 0;
        for (int p = 0; p < 4; p++)
            for (int q = 0; q < 4; q++)
            {
                byte v = c[at + (axis == 0 ? (end << 8) | (p << 4) | q : axis == 1 ? (p << 8) | (end << 4) | q : (p << 8) | (q << 4) | end)];
                if (Part(v, todo) && v < 16 && (++votes[v] > votes[best] || best == 0)) best = v;
            }
        return best == 0 ? none : best;
    }

    /// <summary>Bytes by a long index: more than one array can hold.</summary>
    sealed class Bytes
    {
        readonly byte[][] parts;
        public readonly long Length;
        public Bytes(long length)
        {
            Length = length;
            parts = new byte[(int)((length >> 26) + 1)][];
            for (int i = 0; i < parts.Length; i++) parts[i] = new byte[(int)Math.Min(1L << 26, length - ((long)i << 26))];
        }
        public ref byte this[long i] => ref parts[(int)(i >> 26)][(int)(i & ((1 << 26) - 1))];
    }

    /// <summary>The non-empty cells numbered, and the steps between their blocks of 4³: block n * 64 + (x * 4 + y) * 4 + z.</summary>
    sealed class Blocks
    {
        public readonly int Count;
        public readonly int[] CellOf;
        readonly int[] num;
        readonly int CY, CZ;

        public Blocks(byte[][] cells, int CY, int CZ)
        {
            this.CY = CY; this.CZ = CZ;
            int count = 0;
            foreach (byte[] c in cells) if (c != null) count++;
            num = new int[cells.Length];
            CellOf = new int[count];
            for (int ci = 0; ci < cells.Length; ci++)
            {
                num[ci] = -1;
                if (cells[ci] != null) { CellOf[Count] = ci; num[ci] = Count++; }
            }
        }

        /// <summary>The neighbour of a block, -1 when there is none.</summary>
        public long Beside(long i, int d)
        {
            int b = (int)(i & 63), n = (int)(i >> 6), ci;
            switch (d)
            {
                case 0: if (b < 48) return i + 16; ci = CellOf[n] + CY * CZ; return ci < num.Length && num[ci] >= 0 ? num[ci] * 64L + b - 48 : -1;
                case 1: if (b >= 16) return i - 16; ci = CellOf[n] - CY * CZ; return ci >= 0 && num[ci] >= 0 ? num[ci] * 64L + b + 48 : -1;
                case 2: if ((b & 12) != 12) return i + 4; ci = CellOf[n]; return ci / CZ % CY < CY - 1 && num[ci + CZ] >= 0 ? num[ci + CZ] * 64L + b - 12 : -1;
                case 3: if ((b & 12) != 0) return i - 4; ci = CellOf[n]; return ci / CZ % CY > 0 && num[ci - CZ] >= 0 ? num[ci - CZ] * 64L + b + 12 : -1;
                case 4: if ((b & 3) != 3) return i + 1; ci = CellOf[n]; return ci % CZ < CZ - 1 && num[ci + 1] >= 0 ? num[ci + 1] * 64L + b - 3 : -1;
                default: if ((b & 3) != 0) return i - 1; ci = CellOf[n]; return ci % CZ > 0 && num[ci - 1] >= 0 ? num[ci - 1] * 64L + b + 3 : -1;
            }
        }

        /// <summary>Voxel k (x * 16 + y * 4 + z) of a block as a step from its first voxel in the cell.</summary>
        public static int In(int k) => ((k >> 4) << 8) | (((k >> 2) & 3) << 4) | (k & 3);
    }

    /// <summary>
    /// Colours of the hidden voxels of a statue: the nearest coloured one of the same body part (a part that turns away
    /// in a pose shows them), found by blocks of 4³ with up to two parts in each. Cells deep inside one part get one colour.
    /// seen(ci) = the cell's voxels with their colour index where they are visible (null: none).
    /// </summary>
    static void SpreadColours(byte[][] own, byte[][] col, Blocks bl, System.Func<int, byte[]> seen)
    {
        int count = bl.Count;
        var part = new Bytes(count * 128L);   // two parts of each block
        var hue = new Bytes(count * 128L);    // and their colours, 0 = not known yet
        Parallel.For(0, count, n =>
        {
            int ci = bl.CellOf[n];
            byte[] c = own[ci];
            if (Cells.IsFull(c)) { for (int b = 0; b < 64; b++) part[n * 128L + b * 2] = c[0]; return; }
            byte[] v = seen(ci);
            col[ci] = v ?? new byte[4096];
            Span<int> votes = stackalloc int[256];
            Span<byte> add = stackalloc byte[64];
            for (int b = 0; b < 64; b++)
            {
                int at = ((b >> 4) << 10) | (((b >> 2) & 3) << 6) | ((b & 3) << 2), one = 0, two = 0;
                votes.Clear();
                for (int k = 0; k < 64; k++) votes[c[at + Blocks.In(k)]]++;
                votes[0] = 0;
                for (int k = 1; k < 16; k++) if (votes[k] > votes[one]) one = k;
                for (int k = 1; k < 16; k++) if (k != one && votes[k] > votes[two]) two = k;
                part[n * 128L + b * 2] = (byte)one;
                part[n * 128L + b * 2 + 1] = (byte)two;
                if (v == null || one == 0) continue;
                for (int w = 0; w < 2; w++)
                {
                    int p = w == 0 ? one : two, best = 0;
                    if (p == 0) continue;
                    votes.Clear();
                    for (int k = 0; k < 64; k++)
                    {
                        int i = at + Blocks.In(k);
                        if (c[i] == p && v[i] != 0 && (++votes[v[i]] > votes[best] || best == 0)) best = v[i];
                    }
                    hue[n * 128L + b * 2 + w] = (byte)best;
                }
                // hidden voxels near visible ones of their part: the nearest in the block, layer by layer
                for (bool more = true; more;)
                {
                    more = false;
                    add.Clear();
                    for (int k = 0; k < 64; k++)
                    {
                        int i = at + Blocks.In(k), x = k >> 4, y = (k >> 2) & 3, z = k & 3;
                        byte p = c[i];
                        if (p == 0 || v[i] != 0) continue;
                        add[k] = x > 0 && c[i - 256] == p && v[i - 256] != 0 ? v[i - 256] : x < 3 && c[i + 256] == p && v[i + 256] != 0 ? v[i + 256]
                            : y > 0 && c[i - 16] == p && v[i - 16] != 0 ? v[i - 16] : y < 3 && c[i + 16] == p && v[i + 16] != 0 ? v[i + 16]
                            : z > 0 && c[i - 1] == p && v[i - 1] != 0 ? v[i - 1] : z < 3 && c[i + 1] == p && v[i + 1] != 0 ? v[i + 1] : (byte)0;
                    }
                    for (int k = 0; k < 64; k++) if (add[k] != 0) { v[at + Blocks.In(k)] = add[k]; more = true; }
                }
            }
        });
        // first inside the same part, then (parts with nothing visible) from any
        var q = new FrontQueue<long>(1 << 16);
        for (int pass = 0; pass < 2; pass++)
        {
            for (long i = 0; i < hue.Length; i++)
            {
                if (hue[i] == 0) continue;
                bool open = pass == 1 && part[i ^ 1] != 0 && hue[i ^ 1] == 0;
                for (int d = 0; d < 6 && !open; d++)
                {
                    long j = bl.Beside(i >> 1, d) * 2;
                    open = j >= 0 && ((part[j] != 0 && hue[j] == 0 && (pass == 1 || part[j] == part[i])) || (part[j + 1] != 0 && hue[j + 1] == 0 && (pass == 1 || part[j + 1] == part[i])));
                }
                if (open) q.Push(i);
            }
            while (q.Count > 0)
            {
                long i = q.Pop();
                if (pass == 1 && part[i ^ 1] != 0 && hue[i ^ 1] == 0) { hue[i ^ 1] = hue[i]; q.Push(i ^ 1); }
                for (int d = 0; d < 6; d++)
                {
                    long j = bl.Beside(i >> 1, d) * 2;
                    if (j < 0) continue;
                    for (int w = 0; w < 2; w++, j++)
                        if (part[j] != 0 && hue[j] == 0 && (pass == 1 || part[j] == part[i])) { hue[j] = hue[i]; q.Push(j); }
                }
            }
        }
        Parallel.For(0, count, n =>
        {
            int ci = bl.CellOf[n];
            byte[] c = own[ci], v = col[ci];
            if (Cells.IsFull(c)) { col[ci] = GeneratorTools.FullCell(Math.Max((byte)1, hue[n * 128L + 42 * 2])); return; } // (a block in the middle)
            int solid = 0;
            for (int i = 0; i < 4096; i++)
            {
                if (c[i] == 0) continue;
                solid++;
                if (v[i] != 0) continue;
                long k = n * 128L + (((i >> 10) << 4) | (((i >> 6) & 3) << 2) | ((i >> 2) & 3)) * 2;
                v[i] = Math.Max((byte)1, part[k + 1] == c[i] ? hue[k + 1] : hue[k]);
            }
            col[ci] = Cells.Shared(v, solid);
        });
    }

    /// <summary>The neighbour of a voxel in its cell, -1 past the edge.</summary>
    static int Next(int i, int d)
    {
        switch (d)
        {
            case 0: return i < 15 * 256 ? i + 256 : -1;
            case 1: return i >= 256 ? i - 256 : -1;
            case 2: return (i & 0xF0) != 0xF0 ? i + 16 : -1;
            case 3: return (i & 0xF0) != 0 ? i - 16 : -1;
            case 4: return (i & 15) != 15 ? i + 1 : -1;
            default: return (i & 15) != 0 ? i - 1 : -1;
        }
    }

    /// <summary>Cells that wait for a value get the one on the touching face of the nearest cell that has it (as a whole).</summary>
    static void SpreadCells(byte[][] cells, int CX, int CY, int CZ, System.Func<byte[], bool> waits, byte fallback)
    {
        var q = new FrontQueue<int>(1 << 16);
        int sx = CY * CZ, sy = CZ;
        for (int ci = 0; ci < cells.Length; ci++)
        {
            if (cells[ci] == null || waits(cells[ci])) continue;
            int x = ci / sx, y = ci / sy % CY, z = ci % CZ;
            if ((x + 1 < CX && cells[ci + sx] != null && waits(cells[ci + sx])) || (x > 0 && cells[ci - sx] != null && waits(cells[ci - sx]))
                || (y + 1 < CY && cells[ci + sy] != null && waits(cells[ci + sy])) || (y > 0 && cells[ci - sy] != null && waits(cells[ci - sy]))
                || (z + 1 < CZ && cells[ci + 1] != null && waits(cells[ci + 1])) || (z > 0 && cells[ci - 1] != null && waits(cells[ci - 1]))) q.Push(ci);
        }
        while (q.Count > 0)
        {
            int ci = q.Pop();
            int x = ci / sx, y = ci / sy % CY, z = ci % CZ;
            for (int d = 0; d < 6; d++)
            {
                if ((d == 0 && x == CX - 1) || (d == 1 && x == 0) || (d == 2 && y == CY - 1) || (d == 3 && y == 0) || (d == 4 && z == CZ - 1) || (d == 5 && z == 0)) continue;
                int j = ci + (d == 0 ? sx : d == 1 ? -sx : d == 2 ? sy : d == 3 ? -sy : d == 4 ? 1 : -1);
                if (cells[j] == null || !waits(cells[j])) continue;
                cells[j] = GeneratorTools.FullCell(FaceValue(cells[ci], d));
                q.Push(j);
            }
        }
        for (int ci = 0; ci < cells.Length; ci++) if (cells[ci] != null && waits(cells[ci])) cells[ci] = GeneratorTools.FullCell(fallback);
    }

    /// <summary>The value in the middle of a cell's face, or the first one on it, or the first in the cell.</summary>
    static byte FaceValue(byte[] c, int d)
    {
        int at = (d & 1) == 0 ? 15 : 0, axis = d >> 1;
        int P(int a, int b) => axis == 0 ? (at << 8) | (a << 4) | b : axis == 1 ? (a << 8) | (at << 4) | b : (a << 8) | (b << 4) | at;
        byte v = c[P(8, 8)];
        if (v != 0) return v;
        for (int a = 0; a < 16; a++) for (int b = 0; b < 16; b++) if ((v = c[P(a, b)]) != 0) return v;
        for (int i = 0; i < 4096; i++) if (c[i] != 0) return c[i];
        return 1;
    }

    /// <summary>First opaque texel along a ray (statue units) within reach: t and the colour 0xRRGGBB.</summary>
    static bool RayColour(PlayerLook look, List<Box> boxes, V3 o, V3 dir, double reach, out double bestT, out int rgb)
    {
        bestT = double.MaxValue;
        rgb = -1;
        V3 end = o + dir * reach;
        double rx0 = Math.Min(o.X, end.X), rx1 = Math.Max(o.X, end.X), ry0 = Math.Min(o.Y, end.Y), ry1 = Math.Max(o.Y, end.Y), rz0 = Math.Min(o.Z, end.Z), rz1 = Math.Max(o.Z, end.Z);
        foreach (Box box in boxes)
        {
            if (box.Hi[0] < rx0 - 1e-6 || box.Lo[0] > rx1 + 1e-6 || box.Hi[1] < ry0 - 1e-6 || box.Lo[1] > ry1 + 1e-6 || box.Hi[2] < rz0 - 1e-6 || box.Lo[2] > rz1 + 1e-6) continue;
            V3 lo = box.ToLocal.Apply(o);
            V3 ld = box.ToLocal.M * dir;
            double tmin = double.MinValue, tmax = double.MaxValue;
            int face = -1;
            bool miss = false;
            for (int k = 0; k < 3 && !miss; k++)
            {
                double ok = lo[k], dk = ld[k], sk = box.Size[k];
                if (Math.Abs(dk) < 1e-12)
                {
                    if (ok < -1e-6 || ok > sk + 1e-6) miss = true;
                    continue;
                }
                double t1 = (0 - ok) / dk, t2 = (sk - ok) / dk;
                // entering through the low side when moving up the axis
                int fLow = k == 0 ? 3 : k == 1 ? 5 : 0, fHigh = k == 0 ? 1 : k == 1 ? 4 : 2;
                double near = Math.Min(t1, t2), far = Math.Max(t1, t2);
                if (near > tmin) { tmin = near; face = dk > 0 ? fLow : fHigh; }
                if (far < tmax) tmax = far;
            }
            if (miss || face < 0 || tmin > tmax + 1e-9 || tmin < 0 || tmin > reach || tmin >= bestT) continue;
            PlayerLookFace pf = box.Faces != null && face < box.Faces.Length ? box.Faces[face] : null;
            if (pf == null || pf.Tex == null) continue;
            V3 hit = lo + ld * tmin;
            V3 p0 = Corner(face, 0, box.Size), e1 = Corner(face, 1, box.Size) - p0, e3 = Corner(face, 3, box.Size) - p0;
            double l1 = e1.Dot(e1), l3 = e3.Dot(e3);
            double a = l1 > 1e-12 ? (hit - p0).Dot(e1) / l1 : 0.5, b = l3 > 1e-12 ? (hit - p0).Dot(e3) / l3 : 0.5;
            a = Math.Max(0, Math.Min(1, a)); b = Math.Max(0, Math.Min(1, b));
            if (!Texel(look, pf, face, box.Size, a, b, out int r, out int g, out int bl, out int al) || al < 128) continue;
            bestT = tmin;
            rgb = (r << 16) | (g << 8) | bl;
        }
        return rgb >= 0;
    }

    static bool Bit(ulong[] b, int i) => (b[i >> 6] & (1UL << (i & 63))) != 0;
    static void SetBit(ulong[] b, int i) => b[i >> 6] |= 1UL << (i & 63);

    /// <summary>A first-in first-out queue of indices that grows as needed (a flood's front, not the whole box).</summary>
    sealed class FrontQueue<T>
    {
        T[] a;
        int head, count;
        public FrontQueue(int capacity) { a = new T[Math.Max(16, capacity)]; }
        public int Count => count;
        public void Push(T v)
        {
            if (count == a.Length)
            {
                var b = new T[a.Length * 2];
                Array.Copy(a, head, b, 0, a.Length - head);
                Array.Copy(a, 0, b, a.Length - head, head);
                a = b;
                head = 0;
            }
            int t = head + count;
            if (t >= a.Length) t -= a.Length;
            a[t] = v;
            count++;
        }
        public T Pop()
        {
            T v = a[head];
            if (++head == a.Length) head = 0;
            count--;
            return v;
        }
    }

    /// <summary>Colours (one per solid voxel, -1 = none) → palette indices (1..255): exact when few, else the 255 most
    /// used 5-bit bins.</summary>
    static byte[] Quantize(int[] col, out byte[][] pal)
    {
        var counts = new Dictionary<int, long>();
        for (int i = 0; i < col.Length; i++)
            if (col[i] >= 0) counts[col[i]] = counts.TryGetValue(col[i], out long n) ? n + 1 : 1;
        Dictionary<int, byte> map = MakePalette(counts, out pal);
        var idx = new byte[col.Length];
        for (int i = 0; i < col.Length; i++)
            idx[i] = col[i] >= 0 && map.TryGetValue(col[i], out byte m) ? m : (byte)1;
        return idx;
    }

    /// <summary>Colours with their voxel counts → the palette and the index of every colour.</summary>
    static Dictionary<int, byte> MakePalette(ICollection<KeyValuePair<int, long>> counts, out byte[][] pal)
    {
        pal = new byte[256][];
        for (int i = 0; i < 256; i++) pal[i] = new byte[] { 0, 0, 0, 0 };
        var map = new Dictionary<int, byte>();
        if (counts.Count <= 255)
        {
            int k = 1;
            foreach (var kv in counts)
            {
                int c = kv.Key;
                pal[k] = new byte[] { (byte)(c >> 16), (byte)(c >> 8), (byte)c, 255 };
                map[c] = (byte)k++;
            }
        }
        else
        {
            var bins = new Dictionary<int, (long r, long g, long b, long n)>();
            foreach (var kv in counts)
            {
                int c = kv.Key, key = ((c >> 19) & 31) << 10 | ((c >> 11) & 31) << 5 | ((c >> 3) & 31);
                bins.TryGetValue(key, out var s);
                bins[key] = (s.r + ((c >> 16) & 255) * kv.Value, s.g + ((c >> 8) & 255) * kv.Value, s.b + (c & 255) * kv.Value, s.n + kv.Value);
            }
            var order = new List<(int key, long n)>();
            foreach (var kv in bins) order.Add((kv.Key, kv.Value.n));
            order.Sort((x, y) => y.n.CompareTo(x.n));
            int used = Math.Min(255, order.Count);
            var pr = new int[used + 1];
            var pg = new int[used + 1];
            var pb = new int[used + 1];
            for (int k = 1; k <= used; k++)
            {
                var s = bins[order[k - 1].key];
                pr[k] = (int)(s.r / s.n); pg[k] = (int)(s.g / s.n); pb[k] = (int)(s.b / s.n);
                pal[k] = new byte[] { (byte)pr[k], (byte)pg[k], (byte)pb[k], 255 };
            }
            foreach (var kv in counts)
            {
                int c = kv.Key;
                int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255, best = 1, bestD = int.MaxValue;
                for (int k = 1; k <= used; k++)
                {
                    int d = (r - pr[k]) * (r - pr[k]) + (g - pg[k]) * (g - pg[k]) + (b - pb[k]) * (b - pb[k]);
                    if (d < bestD) { bestD = d; best = k; }
                }
                map[c] = (byte)best;
            }
        }
        return map;
    }
}

// ============================================================================
// Game model — any 3D model of the game turned into voxels: the block you look at, the thing in your hand,
// the creature (or player) you look at, or a model by its path / block or item code.
//
// The model is put together and textured the way the game draws it (textures read back from the game's
// atlases), then voxelised like the player statue: opaque texels make voxels, transparent ones don't, closed
// parts are filled, each visible voxel takes the colour of the first opaque texel seen from outside.
// ×1 is the game's own size: 16 voxels per block, one voxel per model pixel.
// ============================================================================

public class GameModelGenerator : IShapeGenerator
{
    public string Name => "GameModel";
    public string DisplayName => Lang.L("Game 3D model", "3D-модель из игры");
    public string Description => Lang.L(
        "Turns any 3D model of the game into voxels with its own textures: the block you look at, the thing in your hand, the creature or player you look at (standing still), yourself, or any block, item or creature (bosses too) found by typing its name. Clothes and jewellery come out as they sit on a body. For players, \"Proportions\" can make a proto statue (13×32×7). Size is typed in, from 0.1 to 1024 (fractions too): 1 is the game's size (16 voxels per block), 2 is twice as big and shows the textures in more detail, 0.5 is half. Flat items (drawn as a picture) become a one-pixel-thick plate.",
        "Превращает любую 3D-модель игры в воксели вместе с её текстурами: блок, на который вы смотрите, предмет в руке, существо или игрока перед вами (в стоячей позе), себя, или любой блок, предмет или существо (и боссов), найденные по названию. Одежда и украшения выходят такими, как сидят на теле. Для игроков «Пропорции» могут сделать протостатую (13×32×7). Масштаб вписывается числом от 0,1 до 1024 (можно дробное): 1 — как в игре (16 вокселей на блок), 2 — вдвое больше и текстуры подробнее, 0,5 — вдвое меньше. Плоские предметы (нарисованные картинкой) становятся пластинкой толщиной в пиксель.");

    // "path" (a model path, a code or a saved look file) is still read, for the test stand and old settings
    static readonly string[] Sources = { "item", "block", "hand", "entity", "self" };
    static readonly string[] SourcesEn = { "By name", "Block I look at", "Item in hand", "Creature I look at", "Myself" };
    static readonly string[] SourcesRu = { "По названию", "Блок в прицеле", "Предмет в руке", "Существо в прицеле", "Я сам" };
    static readonly string[] Props = { "model", "proto" };
    static readonly string[] PropsEn = { "As the model", "Proto statue" };
    static readonly string[] PropsRu = { "Как у модели", "Протостатуя" };
    static readonly string[] Turns = { "0", "90", "180", "270" };
    static double ReadScale(Dictionary<string, object> p) => SP.ReadScale(p, 1);

    public ShapeParameter[] Parameters => new[]
    {
        SP.Drop("source", Lang.L("What to take", "Что взять"), "item", Sources, Lang.L(SourcesEn, SourcesRu)),
        new ShapeParameter
        {
            Id = "item", Type = ParameterType.ItemPicker, Default = "",
            Label = Lang.L("Block, item or creature", "Блок, предмет или существо")
        },
        SP.ScaleParam("1"),
        SP.Drop("turn", Lang.L("Turn around the vertical, °", "Поворот вокруг вертикали, °"), "0", Turns, Turns),
        SP.Drop("proportions", Lang.L("Proportions", "Пропорции"), "model", Props, Lang.L(PropsEn, PropsRu)),
    };

    // ===================================================================== taking the model (game)

    static readonly object lockObj = new object();
    static readonly Dictionary<string, (PlayerLook look, string key, DateTime when)> taken = new Dictionary<string, (PlayerLook, string, DateTime)>();
    static readonly Dictionary<string, string> errors = new Dictionary<string, string>();

    public void PrepareOnMainThread(ICoreClientAPI capi, Dictionary<string, object> p)
    {
        string source = p.GetString("source", "block");
        string path = (p.GetString("path", "") ?? "").Trim();
        if (source == "path" && File.Exists(path)) return; // a saved look file (tests)
        try
        {
            string key;
            Func<PlayerLook> take;
            IClientPlayer me = capi.World.Player;
            switch (source)
            {
                case "hand":
                    {
                        ItemStack stack = me?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
                        if (stack == null) { Fail(source, Lang.L("Take something in your hand.", "Возьмите что-нибудь в руку.")); return; }
                        stack = stack.Clone();
                        key = StackKey(stack);
                        take = () => FromStack(capi, stack);
                        break;
                    }
                case "entity":
                    {
                        Entity e = me?.CurrentEntitySelection?.Entity;
                        if (e == null) { Fail(source, Lang.L("Look at a creature or a player and open the generator again.", "Посмотрите на существо или игрока и откройте генератор снова.")); return; }
                        key = "entity" + e.EntityId;
                        take = () => PlayerStatueGenerator.Capture(capi, e);
                        break;
                    }
                case "self":
                    {
                        EntityPlayer self = me?.Entity;
                        if (self == null) { Fail(source, Lang.L("No player.", "Нет игрока.")); return; }
                        key = "self" + self.EntityId;
                        take = () => PlayerStatueGenerator.Capture(capi, self);
                        break;
                    }
                case "item":
                    {
                        string v = (p.GetString("item", "") ?? "").Trim();
                        if (v.Length == 0) { Fail(source, Lang.L("Choose a block, an item or a creature in the field on the left.", "Выберите блок, предмет или существо в поле слева.")); return; }
                        key = "item:" + v;
                        EntityProperties type = CollectiblePickerPopup.ResolveEntity(capi.World, v);
                        ItemStack stack = type != null ? null : CollectiblePickerPopup.ResolveStack(capi.World, v);
                        take = type != null ? () => FromEntityType(capi, type)
                            : stack != null ? () => FromStack(capi, stack) : () => FromPath(capi, v);
                        break;
                    }
                case "path":
                    {
                        if (path.Length == 0) { Fail(source, Lang.L("Type a model path or a block/item code.", "Введите путь к модели или код блока/предмета.")); return; }
                        key = "path:" + path;
                        take = () => FromPath(capi, path);
                        break;
                    }
                default:
                    {
                        BlockSelection bs = me?.CurrentBlockSelection;
                        Block block = bs == null ? null : capi.World.BlockAccessor.GetBlock(bs.Position);
                        if (block == null || block.Id == 0) { Fail(source, Lang.L("Look at a block and open the generator again.", "Посмотрите на блок и откройте генератор снова.")); return; }
                        // the block as "pick block" gives it: clutter type, chest type... are in its attributes
                        ItemStack stack = null;
                        try { stack = block.OnPickBlock(capi.World, bs.Position); } catch { }
                        // (a chiseled block picks as its not-snow-covered twin, with the voxels in the attributes)
                        if (stack == null || (stack.Collectible != block && !(block is BlockMicroBlock && stack.Collectible is BlockMicroBlock)))
                            stack = new ItemStack(block);
                        key = StackKey(stack);
                        take = () => FromStack(capi, stack);
                        break;
                    }
            }
            lock (lockObj)
            {
                // the preview asks again on every change: keep a fresh one of the same thing
                if (taken.TryGetValue(source, out var t) && t.key == key && (DateTime.UtcNow - t.when).TotalSeconds < 30) return;
            }
            PlayerLook look = take();
            lock (lockObj)
            {
                taken[source] = (look, key, DateTime.UtcNow);
                errors.Remove(source);
            }
        }
        catch (Exception e)
        {
            capi.Logger.Warning("[AutoChisel] Game model: " + e);
            Fail(source, Lang.L("Can't take the model: ", "Не удалось взять модель: ") + e.Message);
        }
    }

    static void Fail(string source, string msg)
    {
        lock (lockObj)
        {
            errors[source] = msg;
            taken.Remove(source);
        }
    }

    static string StackKey(ItemStack s)
    {
        string k = s.Collectible.Code.ToString();
        try { if (s.Attributes != null && s.Attributes.Count > 0) k += "|" + s.Attributes.ToJsonToken(); } catch { }
        return k;
    }

    /// <summary>
    /// The model of a stack. Clutter, bookshelves and typed containers (chests, crates...) are one block whose
    /// model comes from the stack's "type" attribute; everything else is the block's or item's own model.
    /// </summary>
    static PlayerLook FromStack(ICoreClientAPI capi, ItemStack stack)
    {
        CollectibleObject c = stack.Collectible;
        if (c is BlockMicroBlock)
        {
            PlayerLook l = FromChiseled(capi, stack);
            if (l != null) return l;
        }
        if (c is BlockTapestry bt)
        {
            PlayerLook l = FromTapestry(capi, bt, stack);
            if (l != null) return l;
        }
        if (c is BlockShapeFromAttributes bsa)
        {
            PlayerLook l = FromShapeAttributes(capi, bsa, stack);
            if (l != null) return l;
        }
        if (c is BlockGenericTypedContainer tc)
        {
            PlayerLook l = FromTypedContainer(capi, tc, stack);
            if (l != null) return l;
        }
        return FromCollectible(capi, c);
    }

    /// <summary>Clutter and the like: the type's shape with the block's and the type's textures (BlockShapeFromAttributes.GetOrCreateMesh).</summary>
    static readonly string[] FaceCodes = { "north", "east", "south", "west", "up", "down" };

    /// <summary>
    /// A chiseled block: it has no model, the game builds it from voxel boxes ("cuboids", 0..16 per side) of its
    /// materials. Every box becomes an element; each face takes its material's texture for that side (or
    /// "inside-<side>" when it lies inside the block, like log rings), placed by the face's position in the block,
    /// as BlockEntityMicroBlock draws it.
    /// </summary>
    static PlayerLook FromChiseled(ICoreClientAPI capi, ItemStack stack)
    {
        ITreeAttribute tree = stack.Attributes;
        uint[] cuboids = (tree?["cuboids"] as IntArrayAttribute)?.AsUint;
        if (cuboids == null || cuboids.Length == 0) return null;
        int[] mats = BlockEntityMicroBlock.MaterialIdsFromAttributes(tree, capi.World);
        if (mats == null || mats.Length == 0) return null;
        var src = new ChiselTextures(capi, mats);
        var elements = new List<ShapeElement>();
        foreach (uint cu in cuboids)
        {
            BlockEntityMicroBlock.FromUint(cu, out int x1, out int y1, out int z1, out int x2, out int y2, out int z2, out int m);
            if (m < 0 || m >= mats.Length) m = 0;
            if (x2 <= x1 || y2 <= y1 || z2 <= z1) continue;
            // u1 is the left edge as seen from outside the face, v1 the top (like a block model's uv)
            float[][] uv =
            {
                new float[] { 16 - x2, 16 - y2, 16 - x1, 16 - y1 }, // north
                new float[] { 16 - z2, 16 - y2, 16 - z1, 16 - y1 }, // east
                new float[] { x1, 16 - y2, x2, 16 - y1 },           // south
                new float[] { z1, 16 - y2, z2, 16 - y1 },           // west
                new float[] { x1, z1, x2, z2 },                     // up
                new float[] { x1, 16 - z2, x2, 16 - z1 },           // down
            };
            bool[] outer = { z1 == 0, x2 == 16, z2 == 16, x1 == 0, y2 == 16, y1 == 0 };
            var faces = new ShapeElementFace[6];
            for (int f = 0; f < 6; f++)
                faces[f] = new ShapeElementFace { Texture = src.Code(m, f, outer[f]), Uv = uv[f], Enabled = true };
            elements.Add(new ShapeElement { Name = "chisel", From = new double[] { x1, y1, z1 }, To = new double[] { x2, y2, z2 }, FacesResolved = faces });
        }
        if (elements.Count == 0) return null;
        var shape = new Shape { Elements = elements.ToArray(), TextureWidth = 16, TextureHeight = 16, TextureSizes = new Dictionary<string, int[]>() };
        string name = capi.World.GetBlock(mats[0])?.Code?.ToShortString() ?? "chiseled";
        return PlayerStatueGenerator.LookFromShape(capi, shape, src, capi.BlockTextureAtlas.Size, "chiseled " + name);
    }

    /// <summary>Textures of a chiseled block's materials: code "material:side" or "material:inside-side".</summary>
    sealed class ChiselTextures : ITexPositionSource
    {
        readonly ICoreClientAPI capi;
        readonly Block[] blocks;
        readonly ITexPositionSource[] srcs;

        public ChiselTextures(ICoreClientAPI capi, int[] mats)
        {
            this.capi = capi;
            blocks = new Block[mats.Length];
            srcs = new ITexPositionSource[mats.Length];
            for (int i = 0; i < mats.Length; i++)
            {
                blocks[i] = capi.World.GetBlock(mats[i]);
                if (blocks[i] == null || blocks[i].Id == 0) continue;
                try { srcs[i] = capi.Tesselator.GetTextureSource(blocks[i], 0, true); } catch { }
            }
        }

        public Size2i AtlasSize => capi.BlockTextureAtlas.Size;

        TextureAtlasPosition Get(int m, string key)
        {
            if (m < 0 || m >= srcs.Length || srcs[m] == null) return null;
            try { return srcs[m][key]; } catch { return null; }
        }

        public string Code(int m, int face, bool outer)
        {
            string side = FaceCodes[face];
            return !outer && Get(m, "inside-" + side) != null ? m + ":inside-" + side : m + ":" + side;
        }

        public TextureAtlasPosition this[string code]
        {
            get
            {
                int c = code.IndexOf(':');
                if (c <= 0 || !int.TryParse(code.Substring(0, c), out int m)) return null;
                TextureAtlasPosition p = Get(m, code.Substring(c + 1));
                // a block without a texture for this side: its first texture, as the game does
                if (p == null && m < blocks.Length && blocks[m]?.Textures != null)
                    foreach (var kv in blocks[m].Textures) { p = Get(m, kv.Key); break; }
                return p ?? capi.BlockTextureAtlas.UnknownTexturePosition;
            }
        }
    }

    static PlayerLook FromShapeAttributes(ICoreClientAPI capi, BlockShapeFromAttributes bsa, ItemStack stack)
    {
        string type = stack.Attributes?.GetString("type", "") ?? "";
        IShapeTypeProps props = bsa.GetTypeProps(type, stack, null);
        if (props?.ShapeResolved == null) return null;
        string name = (stack.GetName() ?? bsa.Code.ToShortString());
        PlayerLook look = AttrShapeLook(capi, bsa, props.ShapeResolved, props.ShapePath?.ToString() ?? type, props.Textures, name);
        // bookshelves: the front shelf moved half a block forward, the back panel or the second shelf turned round behind it
        if (props is BookShelfTypeProps bp && bsa is BlockClutterBookshelf shelf && (bp.Variant == "full" || bp.group?.DoubleSided == true))
        {
            Shape second = null;
            string secondPath = "";
            if (bp.Variant == "full")
            {
                AssetLocation back = AssetLocation.Create("shapes/" + shelf.basePath + "/" + shelf.Attributes["woodbackPanelShapePath"].AsString() + ".json", shelf.Code.Domain);
                second = capi.Assets.TryGet(back)?.ToObject<Shape>();
                secondPath = back.ToString();
            }
            else
            {
                second = bp.ShapeResolved2;
                secondPath = bp.ShapePath2?.ToString() ?? "";
            }
            look = Shifted(look, 0, 0, 8);
            if (second != null)
            {
                PlayerLook back = AttrShapeLook(capi, bsa, second, secondPath, null, name);
                look = Merged(look, Shifted(Turned(back, 0, 180, 0), 0, 0, -8));
            }
        }
        Vec3f r = props.Rotation;
        if (r != null && (r.X != 0 || r.Y != 0 || r.Z != 0)) look = Turned(look, r.X, r.Y, r.Z);
        return look;
    }

    static PlayerLook AttrShapeLook(ICoreClientAPI capi, BlockShapeFromAttributes bsa, Shape shape, string path, Dictionary<string, CompositeTexture> typeTextures, string name)
    {
        var src = new ShapeTextureSource(capi, shape, path);
        if (bsa.blockTextures != null)
            foreach (var kv in bsa.blockTextures)
            {
                if (kv.Value.Baked == null) kv.Value.Bake(capi.Assets);
                src.textures[kv.Key] = kv.Value;
            }
        if (typeTextures != null)
            foreach (var kv in typeTextures)
            {
                CompositeTexture t = kv.Value.Clone();
                t.Bake(capi.Assets);
                src.textures[kv.Key] = t;
            }
        return PlayerStatueGenerator.LookFromShape(capi, shape, src, capi.BlockTextureAtlas.Size, name);
    }

    /// <summary>Chests, crates, baskets...: the shape and textures of the stack's type (BlockGenericTypedContainer.GenMesh).</summary>
    static PlayerLook FromTypedContainer(ICoreClientAPI capi, BlockGenericTypedContainer tc, ItemStack stack)
    {
        string type = stack.Attributes?.GetString("type") ?? tc.Attributes?["defaultType"]?.AsString("normal-generic") ?? "normal-generic";
        string shapeName = tc.Attributes?["shape"]?[type]?.AsString();
        Shape shape = shapeName == null ? null : tc.GetShape(capi, shapeName);
        if (shape == null) return null;
#pragma warning disable CS0618
        var src = new GenericContainerTextureSource { blockTextureSource = capi.Tesselator.GetTextureSource(tc), curType = type };
#pragma warning restore CS0618
        PlayerLook look = PlayerStatueGenerator.LookFromShape(capi, shape, src, capi.BlockTextureAtlas.Size, stack.GetName() ?? tc.Code.ToShortString());
        CompositeShape cs = tc.Shape;
        if (cs != null && (cs.rotateX != 0 || cs.rotateY != 0 || cs.rotateZ != 0)) look = Turned(look, cs.rotateX, cs.rotateY, cs.rotateZ);
        return look;
    }

    /// <summary>
    /// Tapestries and wall carvings: the canvas shape with the picture of the stack's type (TapestryTextureSource);
    /// "whole" puts every piece of the picture in its place (pieces of a 3x1 tapestry side by side, and so on).
    /// </summary>
    static PlayerLook FromTapestry(ICoreClientAPI capi, BlockTapestry bt, ItemStack stack)
    {
        string type = stack.Attributes?.GetString("type", "") ?? "";
        if (type.Length == 0 || bt.Shape?.Base == null) return null;
        bool rotten = stack.Attributes.GetBool("rotten");
        Shape shape = Shape.TryGet(capi, bt.Shape.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
        if (shape == null) return null;
        string name = stack.GetName() ?? bt.Code.ToShortString();
        Size2i atlas = capi.BlockTextureAtlas.Size;
        if (!stack.Attributes.GetBool("whole"))
            return PlayerStatueGenerator.LookFromShape(capi, shape, new TapestryTextureSource(capi, rotten, type, 1), atlas, name);
        string size = bt.Attributes?["sizes"]?[type]?.AsString();
        PlayerLook look = null;
        int i = 0;
        foreach (var piece in CollectiblePickerPopup.TapestryLayout(size))
        {
            PlayerLook l = PlayerStatueGenerator.LookFromShape(capi, shape, new TapestryTextureSource(capi, rotten, type + piece.suffix, 1), atlas, name);
            l = Shifted(l, piece.dx * 16, -piece.dy * 16, 0);
            look = look == null ? l : Merged(look, l, "p" + (i++) + ":");
        }
        return look;
    }

    /// <summary>The model moved by (dx, dy, dz) shape units.</summary>
    static PlayerLook Shifted(PlayerLook look, double dx, double dy, double dz)
    {
        var root = new PlayerLookElement
        {
            Name = "shift", From = new double[] { dx, dy, dz }, To = new double[] { dx, dy, dz }, Origin = new double[] { 0, 0, 0 },
            Children = new List<PlayerLookElement>(look.Elements)
        };
        return new PlayerLook { Player = look.Player, Elements = new List<PlayerLookElement> { root }, Textures = look.Textures };
    }

    /// <summary>Two models in one; the second's texture codes get a prefix so equal codes of different textures don't mix.</summary>
    static PlayerLook Merged(PlayerLook a, PlayerLook b, string prefix = "2:")
    {
        var look = new PlayerLook { Player = a.Player, Elements = new List<PlayerLookElement>(a.Elements), Textures = new Dictionary<string, PlayerLookTexture>(a.Textures) };
        foreach (var kv in b.Textures) look.Textures[prefix + kv.Key] = kv.Value;
        void Rename(PlayerLookElement e)
        {
            if (e.Faces != null)
                foreach (PlayerLookFace f in e.Faces)
                    if (f != null && f.Tex != null) f.Tex = prefix + f.Tex;
            if (e.Children != null) foreach (PlayerLookElement c in e.Children) if (c != null) Rename(c);
        }
        foreach (PlayerLookElement e in b.Elements) if (e != null) { Rename(e); look.Elements.Add(e); }
        return look;
    }

    /// <summary>A block's or item's model with the textures the game gives it; flat items become a plate.</summary>
    static PlayerLook FromCollectible(ICoreClientAPI capi, CollectibleObject c)
    {
        bool isBlock = c is Block;
        CompositeShape cs = isBlock ? ((Block)c).Shape : ((Item)c).Shape;
#pragma warning disable CS0618
        ITexPositionSource src = isBlock ? capi.Tesselator.GetTextureSource((Block)c) : capi.Tesselator.GetTextureSource((Item)c);
#pragma warning restore CS0618
        Size2i atlas = isBlock ? capi.BlockTextureAtlas.Size : capi.ItemTextureAtlas.Size;
        Shape shape = null;
        if (cs?.Base != null)
            shape = Shape.TryGet(capi, cs.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
        string name = c.Code?.ToShortString() ?? "model";
        if (shape == null)
        {
            // a flat item: its first texture as a one-pixel plate, like the game voxelises it in the hand
            var textures = isBlock ? ((Block)c).Textures : ((Item)c).Textures;
            string code = null;
            if (textures != null) foreach (var kv in textures) { code = kv.Key; break; }
            if (code == null) throw new InvalidOperationException(Lang.L("This thing has no 3D model.", "У этой вещи нет 3D-модели."));
            shape = Plate(code);
        }
        else
        {
            shape = shape.Clone();
            // parts the item asks the game to leave out (the sailboat's "hideWater" plane...)
            if (cs.IgnoreElements != null && cs.IgnoreElements.Length > 0) shape.RemoveElements(cs.IgnoreElements);
        }
        // textures the shape file lists itself (a boat's sail cloth, rope, iron) the item doesn't: take them from the shape
        src = new ShapeOwnTextures(src, shape, isBlock ? capi.BlockTextureAtlas : capi.ItemTextureAtlas);
        // clothes, jewellery, armour: their boxes hang on body parts ("stepParentName"), so they are
        // put on an invisible player body first, or every piece lands at the body part's own origin
        bool worn = false;
        if (HasStepParent(shape))
        {
            Shape onBody = OnBody(capi, shape, name);
            if (onBody != null) { shape = onBody; worn = true; }
        }
        PlayerLook look = PlayerStatueGenerator.LookFromShape(capi, shape, src, atlas, name);
        if (!worn && cs != null && (cs.rotateX != 0 || cs.rotateY != 0 || cs.rotateZ != 0)) look = Turned(look, cs.rotateX, cs.rotateY, cs.rotateZ);
        return look;
    }

    const string BodyShape = "game:shapes/entity/humanoid/seraph-faceless.json";

    static bool HasStepParent(Shape s)
    {
        if (s?.Elements == null) return false;
        foreach (ShapeElement e in s.Elements) if (!string.IsNullOrEmpty(e?.StepParentName)) return true;
        return false;
    }

    /// <summary>
    /// A worn thing's shape hung on the player's body the way the game dresses a player (StepParentShape), with
    /// the body's own boxes left undrawn: only the thing stays, each piece where it sits on the body.
    /// </summary>
    static Shape OnBody(ICoreClientAPI capi, Shape gear, string name)
    {
        Shape body = Shape.TryGet(capi, BodyShape);
        if (body == null) return null;
        body = body.Clone();
        var bodyEls = new HashSet<ShapeElement>();
        PlayerStatueGenerator.Collect(body.Elements, bodyEls);
        foreach (ShapeElement e in bodyEls)
            if (e.FacesResolved != null) for (int i = 0; i < e.FacesResolved.Length; i++) e.FacesResolved[i] = null;
        if (!body.StepParentShape(gear.Clone(), name, "seraph", capi.Logger, (code, loc) => { })) return null;
        // the thing's texture size, for its codes without a size of their own
        body.TextureWidth = gear.TextureWidth;
        body.TextureHeight = gear.TextureHeight;
        body.Textures = gear.Textures;
        if (gear.TextureSizes != null) foreach (var kv in gear.TextureSizes) body.TextureSizes[kv.Key] = kv.Value;
        return body;
    }

    /// <summary>
    /// A texture source that falls back to the textures the shape file lists itself when the block's / item's
    /// own source doesn't know a code (what the game's ShapeTextureSource does).
    /// </summary>
    sealed class ShapeOwnTextures : ITexPositionSource
    {
        readonly ITexPositionSource inner;
        readonly Shape shape;
        readonly ITextureAtlasAPI atlas;

        public ShapeOwnTextures(ITexPositionSource inner, Shape shape, ITextureAtlasAPI atlas)
        {
            this.inner = inner;
            this.shape = shape;
            this.atlas = atlas;
        }

        public Size2i AtlasSize => atlas.Size;

        public TextureAtlasPosition this[string code]
        {
            get
            {
                TextureAtlasPosition p = null;
                try { p = inner?[code]; } catch { }
                if ((p == null || p == atlas.UnknownTexturePosition) && shape?.Textures != null
                    && shape.Textures.TryGetValue(code, out AssetLocation loc) && loc != null)
                {
                    try
                    {
                        atlas.GetOrInsertTexture(loc, out _, out TextureAtlasPosition tp);
                        if (tp != null) return tp;
                    }
                    catch { }
                }
                return p;
            }
        }
    }

    /// <summary>
    /// A creature by its type, without one being near: its shape and the textures of its type (the first
    /// texture variant), from the entity atlas the game already loaded them into.
    /// </summary>
    static PlayerLook FromEntityType(ICoreClientAPI capi, EntityProperties props)
    {
        CompositeShape cs = props.Client?.Shape;
        Shape shape = props.Client?.LoadedShape;
        if (shape == null && cs?.Base != null)
            shape = Shape.TryGet(capi, cs.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
        if (shape == null) throw new InvalidOperationException(Lang.L("This creature has no 3D model.", "У этого существа нет 3D-модели."));
        shape = shape.Clone();
        var drop = new List<string>();
        if (cs?.IgnoreElements != null) drop.AddRange(cs.IgnoreElements);
        try
        {
            var attrs = props.Attributes;
            if (attrs != null && attrs["disableElements"].Exists) drop.AddRange(attrs["disableElements"].AsArray<string>());
        }
        catch { }
        if (drop.Count > 0) shape.RemoveElements(drop.ToArray());
        string name = CollectiblePickerPopup.EntityName(props.Code);
        var src = new EntityTypeTextures(capi, props, shape);
        PlayerLook look = PlayerStatueGenerator.LookFromShape(capi, shape, src, capi.EntityTextureAtlas.Size, name);
        if (cs != null && (cs.rotateX != 0 || cs.rotateY != 0 || cs.rotateZ != 0)) look = Turned(look, cs.rotateX, cs.rotateY, cs.rotateZ);
        return look;
    }

    /// <summary>The textures of an entity type: its "textures" by code, else its first texture (like the game's fallback).</summary>
    sealed class EntityTypeTextures : ITexPositionSource
    {
        readonly ICoreClientAPI capi;
        readonly EntityProperties props;
        readonly Shape shape;

        public EntityTypeTextures(ICoreClientAPI capi, EntityProperties props, Shape shape)
        {
            this.capi = capi;
            this.props = props;
            this.shape = shape;
        }

        public Size2i AtlasSize => capi.EntityTextureAtlas.Size;

        TextureAtlasPosition Pos(CompositeTexture ct)
        {
            if (ct == null) return null;
            try
            {
                int sub = ct.Baked?.TextureSubId ?? 0;
                if (sub > 0 && sub < capi.EntityTextureAtlas.Positions.Length && capi.EntityTextureAtlas.Positions[sub] != null)
                    return capi.EntityTextureAtlas.Positions[sub];
                AssetLocation loc = ct.Baked?.BakedName ?? ct.Base;
                if (loc != null)
                {
                    capi.EntityTextureAtlas.GetOrInsertTexture(loc, out _, out TextureAtlasPosition tp);
                    return tp;
                }
            }
            catch { }
            return null;
        }

        public TextureAtlasPosition this[string code]
        {
            get
            {
                var tex = props.Client?.Textures;
                if (tex != null && tex.TryGetValue(code, out CompositeTexture ct)) return Pos(ct);
                // the shape's own list
                if (shape?.Textures != null && shape.Textures.TryGetValue(code, out AssetLocation loc) && loc != null)
                {
                    try
                    {
                        capi.EntityTextureAtlas.GetOrInsertTexture(loc, out _, out TextureAtlasPosition tp);
                        if (tp != null) return tp;
                    }
                    catch { }
                }
                // a code nobody defines: the creature's first texture, as the game draws it
                CompositeTexture first = null;
                try { first = props.Client?.FirstTexture; } catch { }
                return Pos(first);
            }
        }
    }

    static Shape Plate(string code)
    {
        var faces = new ShapeElementFace[6];
        faces[0] = new ShapeElementFace { Texture = code, Uv = new float[] { 16, 0, 0, 16 }, Enabled = true }; // north, seen from behind
        faces[2] = new ShapeElementFace { Texture = code, Uv = new float[] { 0, 0, 16, 16 }, Enabled = true }; // south, the front
        var el = new ShapeElement { Name = "plate", From = new double[] { 0, 0, 7.5 }, To = new double[] { 16, 16, 8.5 }, FacesResolved = faces };
        return new Shape { Elements = new[] { el }, TextureWidth = 16, TextureHeight = 16, TextureSizes = new Dictionary<string, int[]>() };
    }

    /// <summary>A shape file by its path, or a block / item by its code; textures from the shape's own list.</summary>
    static PlayerLook FromPath(ICoreClientAPI capi, string path)
    {
        var loc = new AssetLocation(path);
        Shape shape = Shape.TryGet(capi, loc.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
        if (shape == null)
        {
            CollectibleObject c = (CollectibleObject)capi.World.GetBlock(loc) ?? capi.World.GetItem(loc);
            if (c == null || c.Id == 0 || c.Code == null)
                throw new InvalidOperationException(Lang.L("No model or block/item \"" + path + "\".", "Нет модели или блока/предмета «" + path + "»."));
            return FromCollectible(capi, c);
        }
        var look = new PlayerLook { Player = loc.ToShortString() };
        var codes = new HashSet<string>();
        var tags = new Dictionary<ShapeElement, string>();
        if (shape.Elements != null) foreach (ShapeElement e in shape.Elements) look.Elements.Add(PlayerStatueGenerator.ConvertElement(e, codes, tags));
        foreach (string code in codes)
        {
            PlayerLookTexture tex = null;
            try
            {
                if (shape.Textures != null && shape.Textures.TryGetValue(code, out AssetLocation tl) && tl != null)
                {
                    IAsset a = capi.Assets.TryGet(tl.Clone().WithPathPrefixOnce("textures/").WithPathAppendixOnce(".png"));
                    if (a != null)
                    {
                        var bmp = capi.Render.BitmapCreateFromPng(a.Data);
                        try
                        {
                            int w = bmp.Width, h = bmp.Height;
                            var px = new byte[w * h * 4];
                            for (int y = 0; y < h; y++)
                                for (int x = 0; x < w; x++)
                                {
                                    var col = bmp.GetPixel(x, y);
                                    int o = (y * w + x) * 4;
                                    px[o] = col.Red; px[o + 1] = col.Green; px[o + 2] = col.Blue; px[o + 3] = col.Alpha;
                                }
                            double tw = shape.TextureWidth, th = shape.TextureHeight;
                            if (shape.TextureSizes != null && shape.TextureSizes.TryGetValue(code, out int[] sz) && sz != null && sz.Length >= 2) { tw = sz[0]; th = sz[1]; }
                            tex = new PlayerLookTexture { TW = tw, TH = th, W = w, H = h };
                            tex.SetPixels(px);
                        }
                        finally { (bmp as IDisposable)?.Dispose(); }
                    }
                }
            }
            catch { }
            look.Textures[code] = tex ?? PlayerStatueGenerator.Grey();
        }
        return look;
    }

    /// <summary>The model turned about the block centre (8, 8, 8), as the game turns block variants.</summary>
    static PlayerLook Turned(PlayerLook look, double rx, double ry, double rz)
    {
        var root = new PlayerLookElement
        {
            Name = "turn", From = new double[] { 0, 0, 0 }, To = new double[] { 0, 0, 0 }, Origin = new double[] { 8, 8, 8 },
            RX = rx, RY = ry, RZ = rz, Children = new List<PlayerLookElement>(look.Elements)
        };
        return new PlayerLook { Player = look.Player, Elements = new List<PlayerLookElement> { root }, Textures = look.Textures };
    }

    // ===================================================================== generate

    static readonly Dictionary<string, (long stamp, PlayerLook look)> fileCache = new Dictionary<string, (long, PlayerLook)>();
    static readonly List<(PlayerLook look, double sc, int turn, bool proto, PlayerStatueGenerator.Rest rest)> restCache = new List<(PlayerLook, double, int, bool, PlayerStatueGenerator.Rest)>();

    static PlayerLook GetLook(string source, string path)
    {
        if (source == "path" && File.Exists(path))
        {
            long stamp = File.GetLastWriteTimeUtc(path).Ticks;
            lock (lockObj)
            {
                if (fileCache.TryGetValue(path, out var c) && c.stamp == stamp) return c.look;
                PlayerLook l = JsonConvert.DeserializeObject<PlayerLook>(File.ReadAllText(path));
                if (l?.Elements == null || l.Textures == null) throw new InvalidOperationException(Lang.L("The saved look can't be read.", "Сохранённый облик не читается."));
                if (fileCache.Count >= 4) fileCache.Clear();
                fileCache[path] = (stamp, l);
                return l;
            }
        }
        lock (lockObj)
        {
            if (taken.TryGetValue(source, out var t)) return t.look;
            throw new InvalidOperationException(errors.TryGetValue(source, out string e) ? e
                : Lang.L("Nothing taken yet: open the generator again.", "Модель ещё не взята: откройте генератор снова."));
        }
    }

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        string source = p.GetString("source", "block");
        PlayerLook look = GetLook(source, (p.GetString("path", "") ?? "").Trim());
        double sc = ReadScale(p);
        int turn = int.TryParse(p.GetString("turn", "0"), out int tr) ? ((tr % 360) + 360) % 360 : 0;
        bool proto = p.GetString("proportions", "model") == "proto";
        // proto proportions put every body part into the proto statue's box (facing +Z): the turn is applied to the voxels after
        int lookTurn = proto ? 0 : turn;

        PlayerStatueGenerator.Rest rest = null;
        lock (lockObj)
        {
            foreach (var c in restCache) if (c.look == look && c.sc == sc && c.turn == lookTurn && c.proto == proto) { rest = c.rest; break; }
        }
        if (rest == null)
        {
            if (proto)
            {
                try { rest = PlayerStatueGenerator.BuildRest(look, false, sc, new HashSet<string>(), stands: true); }
                catch (InvalidOperationException e) when (e.Message.Contains("player body") || e.Message.Contains("тела игрока"))
                {
                    throw new InvalidOperationException(Lang.L(
                        "Proto statue proportions need a player (or a creature with a player's body). Choose \"As the model\".",
                        "Пропорции протостатуи — только для игрока (или существа с телом игрока). Выберите «Как у модели»."));
                }
            }
            else
            {
                PlayerLook src = lookTurn == 0 ? look : Turned(look, 0, lookTurn, 0);
                rest = PlayerStatueGenerator.BuildRest(src, false, sc, new HashSet<string>(), plain: true);
            }
            lock (lockObj)
            {
                // a few recent ones for quick back-and-forth, but not many big ones in memory
                long kept = rest.Big != null ? 0 : rest.St.Col.LongLength;
                foreach (var c in restCache) kept += c.rest.St.Col.LongLength;
                while (restCache.Count > 0 && (restCache.Count >= 4 || kept > 64L * 1024 * 1024))
                {
                    kept -= restCache[0].rest.St.Col.LongLength;
                    restCache.RemoveAt(0);
                }
                if (rest.Big == null) restCache.Add((look, sc, lookTurn, proto, rest)); // (a big one takes gigabytes: not kept)
            }
        }

        // ---- crop to the model and stand it on y = 0
        if (rest.Big != null)
        {
            return rest.Big.Whole(proto ? turn / 90 : 0)
                ?? throw new InvalidOperationException(Lang.L("The model has nothing solid.", "В модели нет ничего сплошного."));
        }
        SP.Statue st = rest.St;
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = -1, y1 = -1, z1 = -1;
        long count = 0;
        for (int x = 0; x < st.NX; x++)
            for (int y = 0; y < st.NY; y++)
                for (int z = 0; z < st.NZ; z++)
                    if (st.Col[st.Idx(x, y, z)] != 0)
                    {
                        count++;
                        if (x < x0) x0 = x; if (x > x1) x1 = x;
                        if (y < y0) y0 = y; if (y > y1) y1 = y;
                        if (z < z0) z0 = z; if (z > z1) z1 = z;
                    }
        if (count == 0) throw new InvalidOperationException(Lang.L("The model has nothing solid.", "В модели нет ничего сплошного."));
        GeneratorTools.CheckVoxelBudget(count);
        var shape = GeneratedShape.Sparse();
        for (int i = 1; i < 256; i++) if (st.Palette[i] != null) shape.Palette[i] = (byte[])st.Palette[i].Clone();
        if (proto && turn >= 90)
        {
            var parts = new byte[x1 - x0 + 1, y1 - y0 + 1, z1 - z0 + 1];
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                    for (int z = z0; z <= z1; z++)
                        parts[x - x0, y - y0, z - z0] = st.Col[st.Idx(x, y, z)];
            for (int q = 0; q < turn / 90; q++) parts = QuarterTurn(parts);
            shape.AddPart(parts, 0, 0, 0);
            return shape;
        }
        // straight into 16³ cells (no second copy of the whole box: big models stay light)
        for (int cx = 0; x0 + cx * 16 <= x1; cx++)
            for (int cy = 0; y0 + cy * 16 <= y1; cy++)
                for (int cz = 0; z0 + cz * 16 <= z1; cz++)
                {
                    byte[] cell = null;
                    for (int a = 0; a < 16; a++)
                    {
                        int x = x0 + cx * 16 + a;
                        if (x > x1) break;
                        for (int b = 0; b < 16; b++)
                        {
                            int y = y0 + cy * 16 + b;
                            if (y > y1) break;
                            int row = st.Idx(x, y, 0);
                            for (int c = 0; c < 16; c++)
                            {
                                int z = z0 + cz * 16 + c;
                                if (z > z1) break;
                                byte v = st.Col[row + z];
                                if (v == 0) continue;
                                if (cell == null) cell = new byte[4096];
                                cell[(a * 16 + b) * 16 + c] = v;
                            }
                        }
                    }
                    if (cell != null) shape.SetCell(cx, cy, cz, cell);
                }
        return shape;
    }

    /// <summary>A quarter turn around the vertical, the same way as the model turn (rotateY 90).</summary>
    static byte[,,] QuarterTurn(byte[,,] a)
    {
        int w = a.GetLength(0), h = a.GetLength(1), d = a.GetLength(2);
        var r = new byte[d, h, w];
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                for (int z = 0; z < d; z++)
                    r[z, y, w - 1 - x] = a[x, y, z];
        return r;
    }
}
