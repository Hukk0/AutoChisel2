using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace AutomaticChiselling;

/// <summary>How a colour finds its block (main settings). Used by every tool the same way.</summary>
public enum ColorMatchMode
{
    /// <summary>Closest in Lab to the colour a chiselled face shows.</summary>
    AutoChisel,
    /// <summary>Exactly like Chisel Wizard: its block search, its block colour and its weighted RGB distance.</summary>
    ChiselWizard
}

/// <summary>
/// Finds the closest block of a pool for a colour, in the mode chosen in the settings.
/// Create on the main thread (reads textures); Best() is safe on any thread.
/// </summary>
public sealed class BlockMatcher
{
    public static bool WizzMode => ModSettings.Instance.ColorMatch == ColorMatchMode.ChiselWizard;

    public readonly List<Block> Blocks = new List<Block>();

    private readonly bool wizz;

    private readonly List<PixelArtCore.Rgb> wizzCols = new List<PixelArtCore.Rgb>();

    private readonly List<(double L, double a, double b)> labs = new List<(double, double, double)>();

    private readonly List<double> penalty = new List<double>();

    private BlockMatcher(bool wizz)
    {
        this.wizz = wizz;
    }

    public int Count => Blocks.Count;

    /// <param name="rankPenalty">AutoChisel mode: earlier blocks of the pool are preferred (curated "All blocks" order).</param>
    public static BlockMatcher Create(ICoreClientAPI capi, IList<Block> pool, bool rankPenalty = false)
    {
        BlockMatcher m = new BlockMatcher(WizzMode);
        if (capi == null || pool == null)
        {
            return m;
        }
        for (int i = 0; i < pool.Count; i++)
        {
            Block block = pool[i];
            if (block?.Code == null)
            {
                continue;
            }
            if (m.wizz)
            {
                m.Blocks.Add(block);
                m.wizzCols.Add(WizzPalette.AvgBlockColour(capi, block));
            }
            else
            {
                byte[] c = MaterialColors.Get(capi, block);
                if (c == null)
                {
                    continue;
                }
                m.Blocks.Add(block);
                m.labs.Add(BlockColorPicker.Lab(c[0], c[1], c[2]));
                m.penalty.Add(rankPenalty ? (6.0 * Math.Log(1.0 + i) / Math.Log(2.0)) : 0.0);
            }
        }
        return m;
    }

    /// <summary>Index into <see cref="Blocks"/> of the closest block, or -1 when the pool is empty.</summary>
    /// <param name="allowed">Only these blocks may be picked (null = all).</param>
    public int Best(int r, int g, int b, bool[] allowed = null)
    {
        if (Blocks.Count == 0)
        {
            return -1;
        }
        if (wizz)
        {
            if (allowed == null)
            {
                return PixelArtCore.WizzBestFit(wizzCols, new PixelArtCore.Rgb(r, g, b));
            }
            List<int> map = new List<int>();
            List<PixelArtCore.Rgb> sub = new List<PixelArtCore.Rgb>();
            for (int k = 0; k < wizzCols.Count; k++)
            {
                if (allowed[k])
                {
                    map.Add(k);
                    sub.Add(wizzCols[k]);
                }
            }
            if (sub.Count == 0)
            {
                return -1;
            }
            return map[PixelArtCore.WizzBestFit(sub, new PixelArtCore.Rgb(r, g, b))];
        }
        var l = BlockColorPicker.Lab((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255));
        int best = -1;
        double bd = double.MaxValue;
        for (int k = 0; k < labs.Count; k++)
        {
            if (allowed != null && !allowed[k])
            {
                continue;
            }
            double d0 = labs[k].L - l.L, d1 = labs[k].a - l.a, d2 = labs[k].b - l.b;
            double d = d0 * d0 + d1 * d1 + d2 * d2 + penalty[k];
            if (d < bd)
            {
                bd = d;
                best = k;
            }
        }
        return best;
    }
}
