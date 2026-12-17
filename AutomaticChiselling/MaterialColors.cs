using System;
using System.Collections.Generic;
using SkiaSharp;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// Average colour of a block taken from its real textures (like Chisel Wizard does), not the single
/// "map colour" the game reports. Chisel blocks show the side textures, so those are averaged.
/// Main thread only (reads game assets); results are cached per block id.
/// </summary>
public static class MaterialColors
{
    private static readonly string[] FaceKeys = new string[7] { "north", "east", "south", "west", "up", "down", "all" };

    private static readonly Dictionary<int, byte[]> cache = new Dictionary<int, byte[]>();

    private static readonly Dictionary<string, (double r, double g, double b, double n)?> textureCache = new Dictionary<string, (double, double, double, double)?>();

    /// <summary>RGBA of the block's textures; falls back to the game's block colour.</summary>
    public static byte[] Get(ICoreClientAPI capi, Block block)
    {
        if (capi == null || block == null || block.Id == 0)
        {
            return null;
        }
        lock (cache)
        {
            if (cache.TryGetValue(block.Id, out byte[] hit))
            {
                return hit;
            }
        }
        // The texture Chisel Wizard draws a chiselled face with; the old texture average gave plain rock
        // (obsidian, basalt …) the light map colour in game.
        byte[] col = WizzPalette.ShownColour(capi, block);
        try
        {
            col ??= FromTextures(capi, block);
        }
        catch
        {
        }
        col ??= BlockColorPicker.SampleBlockColor(capi, block, BlockColorPicker.PlayerSamplePos(capi));
        lock (cache)
        {
            cache[block.Id] = col;
        }
        return col;
    }

    /// <summary>Forgets the cached colours. Block ids (and loaded mods) differ between worlds, so call this on every world load.</summary>
    public static void ClearCache()
    {
        lock (cache)
        {
            cache.Clear();
        }
        lock (textureCache)
        {
            textureCache.Clear();
        }
        WizzPalette.ClearCache();
        MaterialPalettes.ClearResolved();
    }

    /// <summary>Cached colour or null when it was never computed (safe off the main thread).</summary>
    public static byte[] TryGetCached(int blockId)
    {
        lock (cache)
        {
            return cache.TryGetValue(blockId, out byte[] hit) ? hit : null;
        }
    }

    private static byte[] FromTextures(ICoreClientAPI capi, Block block)
    {
        if (block.Textures == null || block.Textures.Count == 0)
        {
            return null;
        }
        List<CompositeTexture> textures = new List<CompositeTexture>();
        HashSet<string> seen = new HashSet<string>();
        // A chiselled block shows its "inside-" textures when it has them (polished rock): the outer one is not seen.
        bool hasInside = false;
        foreach (string key in FaceKeys)
        {
            hasInside |= block.Textures.ContainsKey("inside-" + key);
        }
        foreach (string key in FaceKeys)
        {
            if (hasInside && !block.Textures.ContainsKey("inside-" + key))
            {
                continue;
            }
            string k = block.Textures.ContainsKey("inside-" + key) ? ("inside-" + key) : key;
            if (block.Textures.TryGetValue(k, out CompositeTexture tex) && tex?.Base != null && seen.Add(tex.Base.ToString()))
            {
                textures.Add(tex);
            }
        }
        if (textures.Count == 0)
        {
            foreach (CompositeTexture tex in block.Textures.Values)
            {
                if (tex?.Base != null && seen.Add(tex.Base.ToString()))
                {
                    textures.Add(tex);
                }
            }
        }
        double r = 0.0, g = 0.0, b = 0.0, n = 0.0;
        foreach (CompositeTexture tex in textures)
        {
            var avg = AverageOf(capi, tex);
            if (avg != null)
            {
                r += avg.Value.r;
                g += avg.Value.g;
                b += avg.Value.b;
                n += avg.Value.n;
            }
        }
        if (n <= 0.0)
        {
            return null;
        }
        return new byte[4]
        {
            (byte)Math.Clamp((int)Math.Round(r / n), 0, 255),
            (byte)Math.Clamp((int)Math.Round(g / n), 0, 255),
            (byte)Math.Clamp((int)Math.Round(b / n), 0, 255),
            255
        };
    }

    /// <summary>Sums of the opaque pixels of one texture (with its blended overlays).</summary>
    private static (double r, double g, double b, double n)? AverageOf(ICoreClientAPI capi, CompositeTexture tex)
    {
        string key = tex.Base.ToString();
        if (tex.BlendedOverlays != null)
        {
            foreach (BlendedOverlayTexture o in tex.BlendedOverlays)
            {
                key += "+" + o?.Base + ":" + o?.BlendMode;
            }
        }
        lock (textureCache)
        {
            if (textureCache.TryGetValue(key, out var hit))
            {
                return hit;
            }
        }
        (double, double, double, double)? result = null;
        using (SKBitmap bmp = LoadBitmap(capi, tex.Base))
        {
            if (bmp != null)
            {
                if (tex.BlendedOverlays != null)
                {
                    foreach (BlendedOverlayTexture overlay in tex.BlendedOverlays)
                    {
                        using SKBitmap over = LoadBitmap(capi, overlay?.Base);
                        if (over == null)
                        {
                            continue;
                        }
                        int w = Math.Min(bmp.Width, over.Width);
                        int h = Math.Min(bmp.Height, over.Height);
                        for (int x = 0; x < w; x++)
                        {
                            for (int y = 0; y < h; y++)
                            {
                                SKColor p = bmp.GetPixel(x, y);
                                SKColor q = over.GetPixel(x, y);
                                int baseCol = ColorUtil.ColorFromRgba(p.Red, p.Green, p.Blue, p.Alpha);
                                int overCol = ColorUtil.ColorFromRgba(q.Red, q.Green, q.Blue, q.Alpha);
                                byte[] mixed = ColorUtil.ToRGBABytes(ColorUtil.ReverseColorBytes(ColorBlend.Blend(overlay.BlendMode, baseCol, overCol)));
                                bmp.SetPixel(x, y, new SKColor(mixed[0], mixed[1], mixed[2], p.Alpha));
                            }
                        }
                    }
                }
                double r = 0.0, g = 0.0, b = 0.0, n = 0.0;
                for (int x = 0; x < bmp.Width; x++)
                {
                    for (int y = 0; y < bmp.Height; y++)
                    {
                        SKColor p = bmp.GetPixel(x, y);
                        if (p.Alpha < 128)
                        {
                            continue;
                        }
                        r += p.Red;
                        g += p.Green;
                        b += p.Blue;
                        n += 1.0;
                    }
                }
                if (n > 0.0)
                {
                    result = (r, g, b, n);
                }
            }
        }
        lock (textureCache)
        {
            textureCache[key] = result;
        }
        return result;
    }

    private static SKBitmap LoadBitmap(ICoreClientAPI capi, AssetLocation loc)
    {
        if (loc == null)
        {
            return null;
        }
        try
        {
            IAsset asset = capi.Assets.TryGet(loc.CopyWithPathPrefixAndAppendixOnce("textures/", ".png"));
            if (asset?.Data == null)
            {
                return null;
            }
            return SKBitmap.Decode(asset.Data);
        }
        catch
        {
            return null;
        }
    }
}
