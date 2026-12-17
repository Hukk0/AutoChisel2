using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// "&lt; name &gt;" selectors whose name is also a dropdown box: the arrows step through the options, a click on
/// the box opens the whole list (the same look as the palette choice in the materials window).
/// A searchable list has a search line on top: typing filters the names, ↑/↓ move, Enter picks.
/// </summary>
public partial class ModelBrowserDialog
{
    private sealed class ChoiceBox
    {
        public string Id;

        public GuiElement Element;

        public string[] Names;

        public int Selected;

        public Action<int> Pick;

        /// <summary>The open list has a search line on top: typing filters the names.</summary>
        public bool Searchable;

        /// <summary>List width (unscaled) for a box without &lt; / &gt; arrows: the list then ends at the box's right edge.</summary>
        public double? ListW;
    }

    /// <summary>What was typed into the open list's search line.</summary>
    private string choiceFilter = "";

    /// <summary>Indices (into Names) of the lines that match <see cref="choiceFilter"/>, in list order.</summary>
    private List<int> choiceVisible = new List<int>();

    private LoadedTexture choiceSearchTex;

    private string choiceSearchTexText;

    private LoadedTexture choiceEmptyTex;

    /// <summary>The boxes of the current layout; filled again on every rebuild of the dialog.</summary>
    private readonly List<ChoiceBox> choiceBoxes = new List<ChoiceBox>();

    /// <summary>Id of the box whose list is open, or null.</summary>
    private string openChoiceId;

    private string[] openChoiceNames;

    private LoadedTexture[] choiceTextures = Array.Empty<LoadedTexture>();

    private LoadedTexture choiceListBg;

    private LoadedTexture choiceHoverTex;

    private double choiceListW;

    /// <summary>The middle of the letters in the list's name textures (see <see cref="VanillaWidgets.CapMiddle"/>).</summary>
    private double choiceTextMid;

    /// <summary>First shown line, as an index into <see cref="choiceVisible"/>.</summary>
    private int choiceScroll;

    /// <summary>The lit line (index into Names): the chosen one on opening, then the last one the mouse or arrows were on.</summary>
    private int choiceHovered;

    /// <summary>The game's scrollbar on the right of a long open list.</summary>
    private ListScrollbar choiceScrollbar;

    /// <summary>The line whose name is scrolling (a name wider than the list), and since when.</summary>
    private int choiceMarqueeId = -1;

    private long choiceMarqueeStart;

    private const double ChoiceLineH = 30.0;

    /// <summary>Every box has a &lt; / &gt; button on each side, a gap away: the open list reaches their outer edges.</summary>
    private const double ChoiceArrowSide = StepBtnW + StepGap;

    private const int ChoiceMaxRows = 12;


    /// <summary>Alphabetical by the shown name: no case, 90 before 180, an opening quote does not count («Сани» under С).</summary>
    private static readonly Comparer<string> ChoiceNameOrder = Comparer<string>.Create((a, b) =>
        CultureInfo.CurrentCulture.CompareInfo.Compare(ChoiceSortName(a), ChoiceSortName(b), CompareOptions.IgnoreCase | CompareOptions.NumericOrdering));

    /// <summary>The "nothing here" option of a list: value None / No ("Нет", "Без столбов", …), or a name that is or begins with "Нет" / "None".</summary>
    private static bool IsNoneChoice(string value, string name)
    {
        string v = (value ?? "").Trim();
        if (v.Equals("None", StringComparison.OrdinalIgnoreCase) || v.Equals("(none)", StringComparison.OrdinalIgnoreCase) || v.Equals("No", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        string n = (name ?? "").Trim();
        foreach (string word in new[] { "Нет", "None", "No", "Ничего", "Nothing" })
        {
            if (n.Equals(word, StringComparison.OrdinalIgnoreCase) || n.StartsWith(word + " (", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string ChoiceSortName(string name) => (name ?? "").TrimStart(' ', '"', '\'', '«', '„', '“', '”', '‘', '’');

    private static CairoFont ChoiceFont() => CairoFont.WhiteSmallishText();

    private static CairoFont ChoiceHintFont() => CairoFont.WhiteSmallishText().WithColor(new double[4] { 1.0, 1.0, 1.0, 0.4 });

    private static string ChoiceSearchHint => Lang.L("Type to search…", "Введите для поиска…");

    /// <summary>
    /// Adds the dropdown look at (x, y, w, h) of <paramref name="area"/> (draw it before the name text) and makes a
    /// click on it open the list of <paramref name="names"/>. <paramref name="id"/> keeps the list open across rebuilds.
    /// </summary>
    private void AddChoiceBox(GuiElementContainer area, string id, double x, double y, double w, double h, string[] names, int selected, Action<int> pick, bool searchable = false)
    {
        GuiElementCustomDraw box = new GuiElementCustomDraw(capi, ElementBounds.Fixed(x, y, w, h), delegate (Context ctx, ImageSurface s, ElementBounds b)
        {
            VanillaWidgets.DrawDropDownBox(capi, ctx, b.drawX, b.drawY, b.InnerWidth, b.InnerHeight);
        });
        area.Add(box);
        if (names == null || names.Length == 0)
        {
            return;
        }
        choiceBoxes.Add(new ChoiceBox
        {
            Id = id,
            Element = box,
            Names = names,
            Selected = GameMath.Clamp(selected, 0, names.Length - 1),
            Pick = pick,
            // Long lists get the search line too.
            Searchable = searchable || names.Length > ChoiceMaxRows
        });
    }

    /// <summary>The generator choice: "Your own generator" (scripts folder and AI help page) first, then every generator, as the arrows go.</summary>
    private void AddGeneratorChoiceBox(GuiElementContainer area, double x, double y, double w)
    {
        string[] names = new string[generators.Count + 1];
        names[0] = Lang.T("Your own generator");
        for (int i = 0; i < generators.Count; i++)
        {
            names[i + 1] = generators[i].DisplayName ?? generators[i].Name;
        }
        AddChoiceBox(area, "generator", x, y, w, 28.0, names, selectedGenerator + 1, delegate (int k)
        {
            selectedGenerator = k - 1;
            genPromptCopied = false;
            ResetGeneratorParams();
            SetupDialog();
        }, searchable: true);
    }

    private ChoiceBox FindChoice(string id)
    {
        return (id == null) ? null : choiceBoxes.FirstOrDefault(c => c.Id == id);
    }

    private bool ChoiceBoxVisible(ChoiceBox c, double mx, double my)
    {
        ElementBounds b = c.Element.Bounds;
        if (!IsInside(b, mx, my))
        {
            return false;
        }
        // Inside a scrolled tab only the part within the inset counts.
        return insetClipBounds == null || IsInside(insetClipBounds, mx, my);
    }

    private void DisposeChoiceTextures()
    {
        foreach (LoadedTexture t in choiceTextures)
        {
            t?.Dispose();
        }
        choiceTextures = Array.Empty<LoadedTexture>();
        choiceSearchTex?.Dispose();
        choiceSearchTex = null;
        choiceSearchTexText = null;
        choiceEmptyTex?.Dispose();
        choiceEmptyTex = null;
    }

    private void CloseChoiceList()
    {
        openChoiceId = null;
        openChoiceNames = null;
        choiceFilter = "";
        DisposeChoiceTextures();
    }

    private void OpenChoiceList(ChoiceBox c)
    {
        openChoiceId = c.Id;
        openChoiceNames = null;
        choiceFilter = "";
        choiceHovered = c.Selected;
        EnsureChoiceTextures(c);
        int rows = Math.Min(c.Names.Length, ChoiceMaxRows);
        choiceScroll = GameMath.Clamp(c.Selected - rows / 2, 0, Math.Max(0, choiceVisible.Count - rows));
    }

    /// <summary>Recomputes the matching lines; the lit line moves to the first match when it no longer matches.</summary>
    private void RefreshChoiceFilter(ChoiceBox c)
    {
        string f = (choiceFilter ?? "").Trim();
        choiceVisible = new List<int>(c.Names.Length);
        for (int i = 0; i < c.Names.Length; i++)
        {
            if (f.Length == 0 || (c.Names[i] ?? "").IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                choiceVisible.Add(i);
            }
        }
        if (!choiceVisible.Contains(choiceHovered))
        {
            choiceHovered = choiceVisible.Count > 0 ? choiceVisible[0] : -1;
        }
        int rows = Math.Min(c.Names.Length, ChoiceMaxRows);
        choiceScroll = GameMath.Clamp(choiceScroll, 0, Math.Max(0, choiceVisible.Count - rows));
        ScrollChoiceToHovered(rows);
    }

    private void ScrollChoiceToHovered(int rows)
    {
        int pos = choiceVisible.IndexOf(choiceHovered);
        if (pos < 0)
        {
            return;
        }
        if (pos < choiceScroll)
        {
            choiceScroll = pos;
        }
        else if (pos >= choiceScroll + rows)
        {
            choiceScroll = pos - rows + 1;
        }
    }

    /// <summary>Builds the name textures for the open list (again when a rebuild changed the names).</summary>
    private void EnsureChoiceTextures(ChoiceBox c)
    {
        if (openChoiceNames != null && openChoiceNames.SequenceEqual(c.Names) && choiceTextures.Length == c.Names.Length)
        {
            return;
        }
        DisposeChoiceTextures();
        openChoiceNames = c.Names.ToArray();
        CairoFont font = ChoiceFont();
        choiceTextMid = VanillaWidgets.CapMiddle(font);
        // From the < button to the > one around the box (as the palette list of the colours window); whole names,
        // one wider than the list scrolls while it is lit.
        choiceListW = c.ListW ?? (c.Element.Bounds.OuterWidth / GuiElement.scaled(1.0) + 2.0 * ChoiceArrowSide);
        choiceTextures = new LoadedTexture[c.Names.Length];
        for (int i = 0; i < c.Names.Length; i++)
        {
            choiceTextures[i] = capi.Gui.TextTexture.GenTextTexture(string.IsNullOrEmpty(c.Names[i]) ? " " : c.Names[i], font);
        }
        RefreshChoiceFilter(c);
    }

    /// <summary>The search line's text: the hint while empty, else what was typed (its end when too long).</summary>
    private void EnsureChoiceSearchTexture()
    {
        string shown = string.IsNullOrEmpty(choiceFilter) ? ChoiceSearchHint : choiceFilter + "_";
        if (choiceSearchTex != null && choiceSearchTexText == shown)
        {
            return;
        }
        choiceSearchTex?.Dispose();
        CairoFont font = string.IsNullOrEmpty(choiceFilter) ? ChoiceHintFont() : ChoiceFont();
        string text = shown;
        double avail = choiceListW - 24.0;
        while (text.Length > 1 && TextW(font, text) > avail)
        {
            text = text.Substring(1);
        }
        choiceSearchTex = capi.Gui.TextTexture.GenTextTexture(text, font);
        choiceSearchTexText = shown;
    }

    /// <summary>
    /// Where the open list lies on screen: below the box, or above it when the screen ends first. The list shrinks to
    /// the matching lines (at least one, for "Nothing found"); the side is chosen by the full size and the edge next to
    /// the box stays put, so filtering does not make it jump.
    /// </summary>
    private (double x, double y, double w, double lineH, int rows, int header) ChoiceListRect(ChoiceBox c)
    {
        double s = GuiElement.scaled(1.0);
        ElementBounds b = c.Element.Bounds;
        int fullRows = Math.Min(c.Names.Length, ChoiceMaxRows);
        int rows = Math.Max(1, Math.Min(choiceVisible.Count, fullRows));
        int header = c.Searchable ? 1 : 0;
        double lineH = ChoiceLineH * s;
        double w = choiceListW * s;
        double fullH = (fullRows + header) * lineH;
        double h = (rows + header) * lineH;
        // Centred on the box (kept on screen).
        double x = (c.ListW != null) ? Math.Max(0.0, b.absX + b.OuterWidth - w) : VanillaWidgets.ListSpan(capi, b.absX, b.OuterWidth, ChoiceArrowSide).x;
        double y = b.absY + b.OuterHeight + 2.0 * s;
        if (y + fullH > capi.Render.FrameHeight - 4.0 * s && b.absY - 2.0 * s - fullH >= 0.0)
        {
            y = b.absY - 2.0 * s - h;
        }
        return (x, y, w, lineH, rows, header);
    }

    /// <summary>The option under the mouse (index into Names), -2 on the search line, or -1.</summary>
    private int ChoiceItemAt(ChoiceBox c, double mx, double my)
    {
        var r = ChoiceListRect(c);
        if (mx < r.x || mx >= r.x + r.w || my < r.y || my >= r.y + (r.rows + r.header) * r.lineH)
        {
            return -1;
        }
        int line = (int)((my - r.y) / r.lineH);
        if (line < r.header)
        {
            return -2;
        }
        int pos = line - r.header + choiceScroll;
        return (pos >= 0 && pos < choiceVisible.Count) ? choiceVisible[pos] : -1;
    }

    private void BuildChoiceListBackground(int w, int h)
    {
        using ImageSurface surface = new ImageSurface(Format.Argb32, w, h);
        using Context ctx = new Context(surface);
        ctx.SetSourceRGBA(GuiStyle.DialogStrongBgColor);
        GuiElement.RoundRectangle(ctx, 0.0, 0.0, w, h, 1.0);
        ctx.FillPreserve();
        ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.5);
        ctx.LineWidth = 2.0;
        ctx.Stroke();
        choiceListBg ??= new LoadedTexture(capi);
        capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: false, ref choiceListBg);
    }

    private void RenderChoiceList()
    {
        if (openChoiceId == null)
        {
            return;
        }
        ChoiceBox c = FindChoice(openChoiceId);
        if (c == null || !IsOpened())
        {
            CloseChoiceList();
            return;
        }
        EnsureChoiceTextures(c);
        double s = GuiElement.scaled(1.0);
        var r = ChoiceListRect(c);
        choiceScroll = GameMath.Clamp(choiceScroll, 0, Math.Max(0, choiceVisible.Count - r.rows));
        float zb = 300f;
        int bw = Math.Max(1, (int)r.w), bh = Math.Max(1, (int)((r.rows + r.header) * r.lineH));
        if (choiceListBg == null || choiceListBg.TextureId == 0 || choiceListBg.Width != bw || choiceListBg.Height != bh)
        {
            BuildChoiceListBackground(bw, bh);
        }
        capi.Render.Render2DTexturePremultipliedAlpha(choiceListBg.TextureId, (float)r.x, (float)r.y, bw, bh, zb);
        if (r.header > 0)
        {
            EnsureChoiceSearchTexture();
            if (choiceSearchTex != null && choiceSearchTex.TextureId != 0)
            {
                capi.Render.Render2DTexturePremultipliedAlpha(choiceSearchTex.TextureId, (float)(r.x + 8.0 * s), (float)Math.Round(r.y + r.lineH / 2.0 - choiceTextMid), choiceSearchTex.Width, choiceSearchTex.Height, zb + 2f);
            }
            // Separator under the search line.
            capi.Render.RenderRectangle((float)(r.x + 4.0 * s), (float)(r.y + r.lineH - 1.0 * s), zb + 1f, (float)(r.w - 8.0 * s), (float)(1.0 * s), ColorUtil.ToRgba(120, 200, 200, 210));
        }
        double listY = r.y + r.header * r.lineH;
        bool scrolls = choiceVisible.Count > r.rows;
        // Like the game's dropdown: the lit line follows the mouse and stays on the last line it was on.
        int under = ChoiceItemAt(c, capi.Input.MouseX, capi.Input.MouseY);
        if (under >= 0)
        {
            choiceHovered = under;
        }
        int hovered = choiceHovered;
        if (hovered != choiceMarqueeId)
        {
            choiceMarqueeId = hovered;
            choiceMarqueeStart = capi.ElapsedMilliseconds;
        }
        double barW = ListScrollbar.Width * s;
        double textW = r.w - (scrolls ? 12.0 * s + barW : 16.0 * s);
        if (choiceVisible.Count == 0)
        {
            if (choiceEmptyTex == null)
            {
                choiceEmptyTex = capi.Gui.TextTexture.GenTextTexture(Lang.L("Nothing found", "Ничего не найдено"), ChoiceHintFont());
            }
            capi.Render.Render2DTexturePremultipliedAlpha(choiceEmptyTex.TextureId, (float)(r.x + 8.0 * s), (float)Math.Round(listY + r.lineH / 2.0 - choiceTextMid), choiceEmptyTex.Width, choiceEmptyTex.Height, zb + 2f);
        }
        for (int row = 0; row < r.rows; row++)
        {
            int pos = row + choiceScroll;
            if (pos >= choiceVisible.Count)
            {
                break;
            }
            int i = choiceVisible[pos];
            double ly = listY + row * r.lineH;
            LoadedTexture tex = (i < choiceTextures.Length) ? choiceTextures[i] : null;
            if (tex != null && tex.TextureId != 0)
            {
                double tx = r.x + 8.0 * s;
                double ty = Math.Round(ly + r.lineH / 2.0 - choiceTextMid);
                double shift = (i == hovered) ? VanillaWidgets.MarqueeShift(capi, tex.Width - textW, ref choiceMarqueeStart) : 0.0;
                capi.Render.GlScissor((int)tx, (int)(capi.Render.FrameHeight - ly - r.lineH), Math.Max(0, (int)textW), (int)r.lineH);
                capi.Render.GlScissorFlag(enable: true);
                capi.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, (float)(tx - shift), (float)ty, tex.Width, tex.Height, zb + 2f);
                capi.Render.GlScissorFlag(enable: false);
            }
            if (i == hovered)
            {
                // As the game does: 1 px in from the edges, drawn after the text so the text shows through tinted.
                int hw = (int)(r.w - (scrolls ? 6.0 * s + barW : 2.0)), hh = (int)r.lineH - 2;
                VanillaWidgets.BuildListHoverTexture(capi, hw, hh, ref choiceHoverTex);
                capi.Render.Render2DTexturePremultipliedAlpha(choiceHoverTex.TextureId, (float)(r.x + 1.0), (float)(ly + 1.0), hw, hh, zb + 3f);
            }
        }
        if (scrolls)
        {
            // The game's scrollbar along the right edge of the lines.
            choiceScrollbar ??= new ListScrollbar(capi, delegate (float v)
            {
                ChoiceBox cur = FindChoice(openChoiceId);
                int rowsNow = (cur == null) ? 1 : Math.Min(cur.Names.Length, ChoiceMaxRows);
                double lh = ChoiceLineH * GuiElement.scaled(1.0);
                choiceScroll = GameMath.Clamp((int)Math.Round(v / lh), 0, Math.Max(0, choiceVisible.Count - rowsNow));
            });
            double trackH = r.rows * r.lineH;
            choiceScrollbar.Layout(r.x + r.w - barW - 3.0 * s, listY + 2.0 * s, trackH - 4.0 * s, (float)trackH, (float)(choiceVisible.Count * r.lineH), (float)(choiceScroll * r.lineH));
            choiceScrollbar.Render(zb + 4f);
        }
    }

    /// <summary>The open list has a scrollbar and the point is on it.</summary>
    private bool ChoiceScrollbarAt(double mx, double my)
    {
        if (choiceScrollbar == null || openChoiceId == null)
        {
            return false;
        }
        ChoiceBox c = FindChoice(openChoiceId);
        return c != null && choiceVisible.Count > Math.Min(c.Names.Length, ChoiceMaxRows) && choiceScrollbar.Contains(mx, my);
    }

    private bool ChoiceMouseMove(MouseEvent args) => openChoiceId != null && choiceScrollbar != null && choiceScrollbar.MouseMove(args);

    private bool ChoiceMouseUp(MouseEvent args) => choiceScrollbar != null && choiceScrollbar.MouseUp(args);

    /// <summary>A click while the list is open closes it (a line picks it, the search line keeps it open); a click on a box opens its list.</summary>
    private bool ChoiceMouseDown(MouseEvent args)
    {
        if (openChoiceId != null)
        {
            ChoiceBox open = FindChoice(openChoiceId);
            // The scrollbar is grabbed, the list stays open.
            if (ChoiceScrollbarAt(args.X, args.Y))
            {
                choiceScrollbar.MouseDown(args);
                args.Handled = true;
                return true;
            }
            int item = (open != null) ? ChoiceItemAt(open, args.X, args.Y) : -1;
            args.Handled = true;
            if (item == -2)
            {
                return true;
            }
            CloseChoiceList();
            if (item >= 0 && item != open.Selected)
            {
                open.Pick(item);
            }
            return true;
        }
        foreach (ChoiceBox c in choiceBoxes)
        {
            if (ChoiceBoxVisible(c, args.X, args.Y))
            {
                args.Handled = true;
                OpenChoiceList(c);
                return true;
            }
        }
        return false;
    }

    private bool ChoiceMouseWheel(MouseWheelEventArgs args)
    {
        if (openChoiceId == null)
        {
            return false;
        }
        ChoiceBox c = FindChoice(openChoiceId);
        if (c != null)
        {
            int rows = Math.Min(c.Names.Length, ChoiceMaxRows);
            choiceScroll = GameMath.Clamp(choiceScroll - Math.Sign(args.delta), 0, Math.Max(0, choiceVisible.Count - rows));
        }
        args.SetHandled();
        return true;
    }

    public override void OnKeyDown(KeyEvent args)
    {
        if (openChoiceId != null)
        {
            ChoiceBox c = FindChoice(openChoiceId);
            if (args.KeyCode == (int)GlKeys.Escape || c == null)
            {
                CloseChoiceList();
                args.Handled = true;
                return;
            }
            int rows = Math.Min(c.Names.Length, ChoiceMaxRows);
            if (args.KeyCode == (int)GlKeys.Up || args.KeyCode == (int)GlKeys.Down)
            {
                int pos = choiceVisible.IndexOf(choiceHovered);
                pos = (pos < 0) ? 0 : pos + (args.KeyCode == (int)GlKeys.Up ? -1 : 1);
                if (choiceVisible.Count > 0)
                {
                    choiceHovered = choiceVisible[GameMath.Clamp(pos, 0, choiceVisible.Count - 1)];
                    ScrollChoiceToHovered(rows);
                }
                args.Handled = true;
                return;
            }
            if (args.KeyCode == (int)GlKeys.Enter || args.KeyCode == (int)GlKeys.KeypadEnter)
            {
                int item = choiceVisible.Contains(choiceHovered) ? choiceHovered : -1;
                CloseChoiceList();
                if (item >= 0 && item != c.Selected)
                {
                    c.Pick(item);
                }
                // No mouse release follows a key: whatever the pick left for it runs now.
                Action after = afterChoicePress;
                afterChoicePress = null;
                after?.Invoke();
                args.Handled = true;
                return;
            }
            if (c.Searchable)
            {
                if (args.KeyCode == (int)GlKeys.BackSpace)
                {
                    if (choiceFilter.Length > 0)
                    {
                        choiceFilter = choiceFilter.Substring(0, choiceFilter.Length - 1);
                        RefreshChoiceFilter(c);
                    }
                }
                // Typed letters go to the search line, not to game hotkeys.
                args.Handled = true;
                return;
            }
        }
        base.OnKeyDown(args);
    }

    public override void OnKeyPress(KeyEvent args)
    {
        if (openChoiceId != null)
        {
            ChoiceBox c = FindChoice(openChoiceId);
            if (c != null && c.Searchable && !char.IsControl(args.KeyChar))
            {
                if (choiceFilter.Length < 40)
                {
                    choiceFilter += args.KeyChar;
                    RefreshChoiceFilter(c);
                }
                args.Handled = true;
                return;
            }
        }
        base.OnKeyPress(args);
    }
}
