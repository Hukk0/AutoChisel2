// Builds a PlayerLook from the game's asset files, the way the game dresses a player (for headless tests of
// PlayerStatue): the faceless seraph, skin parts (face, nose, ears, hair, beard) and clothes hung on body parts
// by stepParentName, textures decoded from the PNGs. The skin is skin + underwear + eyes painted together.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public static class FakeLook
{
    const string Assets = @"D:\Vintage Story\Vintagestory Official\assets";
    static readonly string[] FaceNames = { "north", "east", "south", "west", "up", "down" };

    /// <summary>
    /// spec: "skin=skin5;eyes=jade;underwear=twopiece;hair=longflowing;hairextra=ponytail;haircolor=darklava;
    /// beard=brd-full05-cleanfull;mustache=none;face=neutral;nose=straight;ears=round;
    /// wear=upperbody/longsleeve,lowerbody/pants7,foot/high-leather-boots,head/broadbrim,shoulder/cape"
    /// </summary>
    public static PlayerLook Build(string spec)
    {
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string kv in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int e = kv.IndexOf('=');
            if (e > 0) o[kv.Substring(0, e).Trim()] = kv.Substring(e + 1).Trim();
        }
        string Get(string k, string d) => o.TryGetValue(k, out string v) ? v : d;

        var look = new PlayerLook { Player = "Test" };
        string sp = Path.Combine(Assets, @"game\shapes\entity\humanoid\");
        JObject seraph = Read(Path.Combine(sp, "seraph-faceless.json"));
        foreach (JToken el in (JArray)seraph["elements"]) look.Elements.Add(Element(el, null, ""));

        // skin: base + underwear + eyes, like EntityBehaviorExtraSkinnable renders it into the atlas
        string tx = Path.Combine(Assets, @"game\textures\entity\humanoid\seraphskinparts\");
        var skin = Png.Load(Path.Combine(tx, "body", Get("skin", "skin5") + ".png"));
        string under = Get("underwear", "twopiece");
        if (under != "none" && File.Exists(Path.Combine(tx, "underwear", under + ".png"))) Over(skin, Png.Load(Path.Combine(tx, "underwear", under + ".png")), 0, 0);
        Over(skin, Png.Load(Path.Combine(tx, "eyes", Get("eyes", "jade") + ".png")), 57, 0);
        look.Textures["seraph"] = Tex(skin, 32, 76);
        var hairTex = Png.Load(Path.Combine(tx, "hair", Get("haircolor", "darklava") + ".png"));

        string parts = Path.Combine(sp, "seraphskinparts");
        void Part(string folder, string name)
        {
            if (string.IsNullOrEmpty(name) || name == "none") return;
            string f = Path.Combine(parts, folder, name + ".json");
            if (!File.Exists(f)) throw new FileNotFoundException(f);
            Attach(look, Read(f), "game", "", code => code == "hair" ? (hairTex, 0) : (null, 0));
        }
        Part("face", Get("face", "neutral"));
        Part("nose", Get("nose", "straight"));
        Part("ears", Get("ears", "round"));
        Part("hair-base", Get("hair", "longflowing"));
        Part("hair-extra", Get("hairextra", "none"));
        Part("hair-face", Get("beard", "none"));
        Part("hair-face", Get("mustache", "none"));

        string cloth = Path.Combine(Assets, @"survival\shapes\entity\humanoid\seraph\");
        int n = 0;
        // wear=upperbody/longsleeve (clothing), armor/antique/blackguard-pristine/body (armour), bag/backpack-normal-attached
        foreach (string w in Get("wear", "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] seg = w.Split('/');
            string f, slot;
            if (seg[0] == "bag") { f = Path.Combine(Assets, @"survival\shapes\item\bag", seg[^1] + ".json"); slot = "bag"; }
            else if (seg[0] == "armor") { f = Path.Combine(cloth, w.Replace('/', '\\') + ".json"); slot = "armor" + seg[^1]; }
            else { f = Path.Combine(cloth, "clothing", w.Replace('/', '\\') + ".json"); slot = seg[0]; }
            if (!File.Exists(f)) throw new FileNotFoundException(f);
            Attach(look, Read(f), "survival", "w" + (n++) + "-", code => (null, 0), slot);
        }
        foreach (string del in new[] { "hair-covered", "showshoeR", "showshoeL", "hoodtight" }) Remove(look.Elements, del);
        return look;
    }

    /// <summary>Any game shape file with the textures of its own "textures" list (others grey), as GameModel takes it by path.</summary>
    public static PlayerLook FromShapeFile(string file)
    {
        var look = new PlayerLook { Player = Path.GetFileNameWithoutExtension(file) };
        string domain = file.Contains(@"\survival\") ? "survival" : file.Contains(@"\creative\") ? "creative" : "game";
        Attach(look, Read(file), domain, "", code => (null, 0));
        // codes without a texture in the file (block variants fill them in the game): grey, like the generator does
        var used = new HashSet<string>();
        void Walk(List<PlayerLookElement> l)
        {
            if (l == null) return;
            foreach (var e in l)
            {
                foreach (var f in e.Faces) if (f != null) used.Add(f.Tex);
                Walk(e.Children);
            }
        }
        Walk(look.Elements);
        foreach (string c in used)
            if (!look.Textures.ContainsKey(c))
            {
                var t = new PlayerLookTexture { TW = 1, TH = 1, W = 1, H = 1 };
                t.SetPixels(new byte[] { 150, 150, 150, 255 });
                look.Textures[c] = t;
            }
        return look;
    }

    static JObject Read(string f) => JObject.Parse(File.ReadAllText(f), new JsonLoadSettings { CommentHandling = CommentHandling.Ignore });

    /// <summary>Hangs a shape's elements on the body by stepParentName and adds its textures (codes get the prefix).</summary>
    static void SetSlot(PlayerLookElement e, string slot)
    {
        e.Slot = slot;
        if (e.Children != null) foreach (var c in e.Children) SetSlot(c, slot);
    }

    static void Attach(PlayerLook look, JObject shape, string domain, string prefix, Func<string, (Png img, int _)> special, string slot = null)
    {
        double tw = (double?)shape["textureWidth"] ?? 16, th = (double?)shape["textureHeight"] ?? 16;
        var sizes = shape["textureSizes"] as JObject;
        var texPaths = shape["textures"] as JObject;
        var codes = new HashSet<string>();
        foreach (JToken el in (JArray)shape["elements"])
        {
            PlayerLookElement e = Element(el, codes, prefix);
            if (slot != null) SetSlot(e, slot);
            string parent = (string)el["stepParentName"];
            PlayerLookElement p = string.IsNullOrEmpty(parent) ? null : Find(look.Elements, parent);
            if (p == null) look.Elements.Add(e);
            else (p.Children ??= new List<PlayerLookElement>()).Add(e);
        }
        foreach (string code in codes)
        {
            string bare = code.Substring(prefix.Length);
            if (bare == "seraph" && prefix == "") continue; // the skin
            if (look.Textures.ContainsKey(code)) continue;
            double w = tw, h = th;
            if (sizes?[bare] is JArray sz && sz.Count >= 2) { w = (double)sz[0]; h = (double)sz[1]; }
            Png img = special(bare).img;
            if (img == null)
            {
                string path = (string)texPaths?[bare];
                if (path == null) { Console.Error.WriteLine("no texture for " + bare); continue; }
                img = LoadTexture(path, domain);
                if (img == null) { Console.Error.WriteLine("texture not found: " + path); continue; }
            }
            look.Textures[code] = Tex(img, w, h);
        }
    }

    static Png LoadTexture(string path, string domain)
    {
        string dom = domain;
        int c = path.IndexOf(':');
        if (c > 0) { dom = path.Substring(0, c); path = path.Substring(c + 1); }
        foreach (string d in new[] { dom, "survival", "game" })
        {
            string f = Path.Combine(Assets, d, "textures", path.Replace('/', '\\') + ".png");
            if (File.Exists(f)) return Png.Load(f);
        }
        return null;
    }

    static PlayerLookElement Element(JToken el, HashSet<string> codes, string prefix)
    {
        var e = new PlayerLookElement
        {
            Name = (string)el["name"],
            From = el["from"]?.ToObject<double[]>(),
            To = el["to"]?.ToObject<double[]>(),
            Origin = el["rotationOrigin"]?.ToObject<double[]>(),
            RX = (double?)el["rotationX"] ?? 0, RY = (double?)el["rotationY"] ?? 0, RZ = (double?)el["rotationZ"] ?? 0,
            SX = (double?)el["scaleX"] ?? 1, SY = (double?)el["scaleY"] ?? 1, SZ = (double?)el["scaleZ"] ?? 1,
        };
        if (el["faces"] is JObject faces)
            for (int i = 0; i < 6; i++)
            {
                if (!(faces[FaceNames[i]] is JObject f)) continue;
                if (((bool?)f["enabled"] ?? true) == false) continue;
                string tex = (string)f["texture"];
                if (string.IsNullOrEmpty(tex)) continue;
                tex = prefix + tex.TrimStart('#');
                double[] uv = f["uv"]?.ToObject<double[]>();
                e.Faces[i] = new PlayerLookFace { Tex = tex, Uv = uv != null && uv.Length == 4 ? uv : null, Rot = ((((int?)(double?)f["rotation"] ?? 0) / 90) % 4 + 4) % 4 };
                codes?.Add(tex);
            }
        if (el["children"] is JArray ch)
        {
            e.Children = new List<PlayerLookElement>();
            foreach (JToken c in ch) e.Children.Add(Element(c, codes, prefix));
        }
        return e;
    }

    static PlayerLookElement Find(List<PlayerLookElement> list, string name)
    {
        if (list == null) return null;
        foreach (var e in list)
        {
            if (string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return e;
            var c = Find(e.Children, name);
            if (c != null) return c;
        }
        return null;
    }

    static void Remove(List<PlayerLookElement> list, string name)
    {
        if (list == null) return;
        list.RemoveAll(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        foreach (var e in list) Remove(e.Children, name);
    }

    static PlayerLookTexture Tex(Png img, double tw, double th)
    {
        var t = new PlayerLookTexture { TW = tw, TH = th, W = img.W, H = img.H };
        t.SetPixels(img.Rgba);
        return t;
    }

    /// <summary>Paints src over dst at (x, y) with alpha.</summary>
    static void Over(Png dst, Png src, int ox, int oy)
    {
        for (int y = 0; y < src.H; y++)
            for (int x = 0; x < src.W; x++)
            {
                int dx = x + ox, dy = y + oy;
                if (dx < 0 || dy < 0 || dx >= dst.W || dy >= dst.H) continue;
                int s = (y * src.W + x) * 4, d = (dy * dst.W + dx) * 4;
                int a = src.Rgba[s + 3];
                if (a == 0) continue;
                for (int k = 0; k < 3; k++) dst.Rgba[d + k] = (byte)((src.Rgba[s + k] * a + dst.Rgba[d + k] * (255 - a)) / 255);
                dst.Rgba[d + 3] = (byte)Math.Max(dst.Rgba[d + 3], a);
            }
    }
}

/// <summary>Minimal PNG reader: 8-bit grey/RGB/RGBA/grey+alpha and 1/2/4/8-bit palette, not interlaced.</summary>
public class Png
{
    public int W, H;
    public byte[] Rgba;

    public static Png Load(string path)
    {
        byte[] b = File.ReadAllBytes(path);
        int pos = 8, w = 0, h = 0, depth = 0, type = 0, interlace = 0;
        byte[] plte = null, trns = null;
        var idat = new MemoryStream();
        while (pos + 8 <= b.Length)
        {
            int len = (b[pos] << 24) | (b[pos + 1] << 16) | (b[pos + 2] << 8) | b[pos + 3];
            string t = System.Text.Encoding.ASCII.GetString(b, pos + 4, 4);
            int d = pos + 8;
            if (t == "IHDR")
            {
                w = (b[d] << 24) | (b[d + 1] << 16) | (b[d + 2] << 8) | b[d + 3];
                h = (b[d + 4] << 24) | (b[d + 5] << 16) | (b[d + 6] << 8) | b[d + 7];
                depth = b[d + 8]; type = b[d + 9]; interlace = b[d + 12];
            }
            else if (t == "PLTE") { plte = new byte[len]; Array.Copy(b, d, plte, 0, len); }
            else if (t == "tRNS") { trns = new byte[len]; Array.Copy(b, d, trns, 0, len); }
            else if (t == "IDAT") idat.Write(b, d, len);
            else if (t == "IEND") break;
            pos = d + len + 4;
        }
        if (interlace != 0) throw new NotSupportedException("interlaced png: " + path);
        int ch = type switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException("png type " + type) };
        if (type != 3 && depth != 8) throw new NotSupportedException("png depth " + depth + ": " + path);
        int bitsPP = ch * depth, bpp = Math.Max(1, bitsPP / 8), stride = (w * bitsPP + 7) / 8;
        idat.Position = 2; // zlib header
        byte[] raw;
        using (var z = new DeflateStream(idat, CompressionMode.Decompress))
        using (var ms = new MemoryStream()) { z.CopyTo(ms); raw = ms.ToArray(); }
        var cur = new byte[stride];
        var prev = new byte[stride];
        var img = new Png { W = w, H = h, Rgba = new byte[w * h * 4] };
        int rp = 0;
        for (int y = 0; y < h; y++)
        {
            int filter = raw[rp++];
            Array.Copy(raw, rp, cur, 0, stride);
            rp += stride;
            for (int i = 0; i < stride; i++)
            {
                int a = i >= bpp ? cur[i - bpp] : 0, up = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                int v = cur[i];
                switch (filter)
                {
                    case 1: v += a; break;
                    case 2: v += up; break;
                    case 3: v += (a + up) / 2; break;
                    case 4:
                        int p = a + up - c, pa = Math.Abs(p - a), pb = Math.Abs(p - up), pc = Math.Abs(p - c);
                        v += pa <= pb && pa <= pc ? a : pb <= pc ? up : c;
                        break;
                }
                cur[i] = (byte)v;
            }
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                switch (type)
                {
                    case 0: img.Rgba[o] = img.Rgba[o + 1] = img.Rgba[o + 2] = cur[x]; img.Rgba[o + 3] = 255; break;
                    case 2: img.Rgba[o] = cur[x * 3]; img.Rgba[o + 1] = cur[x * 3 + 1]; img.Rgba[o + 2] = cur[x * 3 + 2]; img.Rgba[o + 3] = 255; break;
                    case 4: img.Rgba[o] = img.Rgba[o + 1] = img.Rgba[o + 2] = cur[x * 2]; img.Rgba[o + 3] = cur[x * 2 + 1]; break;
                    case 6: Array.Copy(cur, x * 4, img.Rgba, o, 4); break;
                    case 3:
                        int bit = x * depth, idx = (cur[bit >> 3] >> (8 - depth - (bit & 7))) & ((1 << depth) - 1);
                        img.Rgba[o] = plte[idx * 3]; img.Rgba[o + 1] = plte[idx * 3 + 1]; img.Rgba[o + 2] = plte[idx * 3 + 2];
                        img.Rgba[o + 3] = trns != null && idx < trns.Length ? trns[idx] : (byte)255;
                        break;
                }
            }
            (prev, cur) = (cur, prev);
        }
        return img;
    }
}
