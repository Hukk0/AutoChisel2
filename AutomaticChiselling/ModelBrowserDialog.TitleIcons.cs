using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

public partial class ModelBrowserDialog
{
    /// <summary>A small drawn icon in the title bar, left of the game's menu and close icons.</summary>
    internal sealed class TitleIcon : GuiElement
    {
        private readonly Action<Context, double, double, double> draw;

        private readonly Func<bool> isActive;

        private LoadedTexture normalTex;

        private LoadedTexture hoverTex;

        private LoadedTexture activeTex;

        private readonly bool warning;

        /// <param name="warning">Red instead of gold while active: the next press deletes.</param>
        public TitleIcon(ICoreClientAPI capi, ElementBounds bounds, Action<Context, double, double, double> draw, Func<bool> isActive, bool warning = false)
            : base(capi, bounds)
        {
            this.draw = draw;
            this.isActive = isActive;
            this.warning = warning;
        }

        private LoadedTexture Build(double r, double g, double b, double a)
        {
            int w = Math.Max(1, (int)Bounds.InnerWidth);
            int h = Math.Max(1, (int)Bounds.InnerHeight);
            using ImageSurface surface = new ImageSurface(Format.Argb32, w, h);
            using Context ctx = new Context(surface);
            double size = Math.Min(w, h) * 0.8;
            ctx.SetSourceRGBA(r, g, b, a);
            draw(ctx, (w - size) / 2.0, (h - size) / 2.0, size);
            LoadedTexture tex = new LoadedTexture(api);
            generateTexture(surface, ref tex);
            return tex;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (normalTex == null)
            {
                // Same soft beige as the game's text and title bar icons; gold on hover and for the open settings tab.
                double[] c = GuiStyle.DialogDefaultTextColor;
                normalTex = Build(c[0], c[1], c[2], c[3]);
                hoverTex = Build(0.98, 0.8, 0.4, 1.0);
                activeTex = warning ? Build(1.0, 0.55, 0.48, 1.0) : Build(0.98, 0.8, 0.4, 1.0);
            }
            bool hover = Bounds.PointInside(api.Input.MouseX, api.Input.MouseY);
            LoadedTexture tex = (warning && isActive()) ? activeTex : hover ? hoverTex : (isActive() ? activeTex : normalTex);
            api.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, Bounds.renderX, Bounds.renderY, Bounds.InnerWidth, Bounds.InnerHeight);
        }

        public override void Dispose()
        {
            normalTex?.Dispose();
            hoverTex?.Dispose();
            activeTex?.Dispose();
            base.Dispose();
        }
    }

    /// <summary>Title bar icons and what a click on each does; rebuilt with the dialog.</summary>
    private readonly List<(ElementBounds Bounds, Action OnClick)> titleIcons = new List<(ElementBounds, Action)>();

    /// <summary>Adds the title bar icons (call right after BeginChildElements). None at the moment:
    /// the folder moved next to the settings button.</summary>
    private void AddTitleIcons(GuiComposer composer)
    {
        titleIcons.Clear();
    }

    /// <summary>Square "open folder" button, left of the settings button.</summary>
    private void AddFolderButton(GuiComposer composer, ElementBounds buttonBounds, ElementBounds iconBounds)
    {
        composer.AddSmallButton("", OnOpenFolder, buttonBounds, EnumButtonStyle.Small, "btnOpenFolder");
        composer.AddInteractiveElement(new TitleIcon(capi, iconBounds, DrawFolderIcon, () => false));
    }

    /// <summary>Square button with a globe, left of the folder button: the online catalog.</summary>
    private void AddCatalogButton(GuiComposer composer, ElementBounds buttonBounds, ElementBounds iconBounds)
    {
        composer.AddSmallButton("", delegate
        {
            SwitchTab(TAB_CATALOG);
            return true;
        }, buttonBounds, (currentTab == TAB_CATALOG) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabCatalog");
        composer.AddInteractiveElement(new TitleIcon(capi, iconBounds, DrawGlobeIcon, () => currentTab == TAB_CATALOG));
    }

    /// <summary>The sign of the internet: a globe of thick bars, three meridians and two parallels.</summary>
    private static void DrawGlobeIcon(Context ctx, double x, double y, double s)
    {
        double cx = x + s / 2.0, cy = y + s / 2.0, r = s / 2.0;
        double rim = Math.Max(2.0, Math.Round(s * 0.1));
        // Straight bars are an even number of whole pixels wide, or they blur.
        double bar = 2.0 * Math.Max(1.0, Math.Round(s * 0.04));
        ctx.Save();
        ctx.NewPath();
        ctx.Arc(cx, cy, r - rim / 2.0, 0.0, Math.PI * 2.0);
        ctx.LineWidth = rim;
        ctx.Stroke();
        ctx.Save();
        ctx.Translate(cx, cy);
        ctx.Scale(r * 0.52, r - rim / 2.0);
        ctx.Arc(0.0, 0.0, 1.0, 0.0, Math.PI * 2.0);
        ctx.Restore();
        ctx.LineWidth = s * 0.08;
        ctx.Stroke();
        ctx.Arc(cx, cy, r - rim / 2.0, 0.0, Math.PI * 2.0);
        ctx.Clip();
        ctx.Rectangle(cx - bar / 2.0, y, bar, s);
        ctx.Fill();
        foreach (double at in new[] { -0.4, 0.4 })
        {
            ctx.Rectangle(x, Math.Round(cy + r * at) - bar / 2.0, s, bar);
            ctx.Fill();
        }
        ctx.Restore();
    }

    /// <summary>Square settings button with a gear, after the last tab.</summary>
    private void AddSettingsTabButton(GuiComposer composer, ElementBounds buttonBounds, ElementBounds iconBounds)
    {
        composer.AddSmallButton("", delegate
        {
            SwitchTab(3);
            return true;
        }, buttonBounds, (currentTab == 3) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, "tabSettings");
        composer.AddInteractiveElement(new TitleIcon(capi, iconBounds, DrawGearIcon, () => currentTab == 3));
    }

    /// <summary>Square 32×28 button with a drawn icon on it, inside a scroll container.</summary>
    private void AddGenIconButton(GuiElementContainer area, double x, double y, Action<Context, double, double, double> draw, Func<bool> active, Action onClick, bool warning = false)
    {
        area.Add(new GuiElementTextButton(capi, "", CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            onClick();
            return true;
        }, ElementBounds.Fixed(x, y, 32.0, 28.0), EnumButtonStyle.Small));
        // Drawn over the button; clicks still reach the button, which comes first.
        area.Add(new TitleIcon(capi, ElementBounds.Fixed(x + 5.0, y + 3.0, 22.0, 22.0), draw, active, warning));
    }

    /// <summary>Floppy disk: body with a cut corner, shutter on top, label below.</summary>
    internal static void DrawSaveIcon(Context ctx, double x, double y, double s)
    {
        double c = s * 0.2;
        ctx.NewPath();
        ctx.MoveTo(x, y);
        ctx.LineTo(x + s - c, y);
        ctx.LineTo(x + s, y + c);
        ctx.LineTo(x + s, y + s);
        ctx.LineTo(x, y + s);
        ctx.ClosePath();
        // Shutter (top) and label (bottom) cut out of the body.
        ctx.Rectangle(x + s * 0.24, y + s * 0.1, s * 0.44, s * 0.26);
        ctx.Rectangle(x + s * 0.16, y + s * 0.52, s * 0.68, s * 0.36);
        ctx.FillRule = FillRule.EvenOdd;
        ctx.Fill();
        // Slot in the shutter.
        ctx.FillRule = FillRule.Winding;
        ctx.Rectangle(x + s * 0.52, y + s * 0.13, s * 0.1, s * 0.2);
        ctx.Fill();
    }

    /// <summary>Counter-clockwise arrow (↺): back to defaults.</summary>
    internal static void DrawResetIcon(Context ctx, double x, double y, double s)
    {
        double cx = x + s / 2.0;
        double cy = y + s / 2.0;
        double r = s * 0.34;
        // Ring from the top-left going clockwise almost all the way round; arrowhead at the start points back (ccw).
        double a0 = -Math.PI / 2.0 - 0.55;
        double a1 = a0 + Math.PI * 2.0 - 0.95;
        ctx.NewPath();
        ctx.LineWidth = Math.Max(1.5, s * 0.13);
        ctx.LineCap = LineCap.Round;
        ctx.Arc(cx, cy, r, a0, a1);
        ctx.Stroke();
        double ex = cx + Math.Cos(a0) * r;
        double ey = cy + Math.Sin(a0) * r;
        double tx = Math.Sin(a0), ty = -Math.Cos(a0);   // tangent (counter-clockwise)
        double nx = Math.Cos(a0), ny = Math.Sin(a0);
        double head = s * 0.24;
        ctx.NewPath();
        ctx.MoveTo(ex + tx * head, ey + ty * head);
        ctx.LineTo(ex - tx * head * 0.35 + nx * head * 0.8, ey - ty * head * 0.35 + ny * head * 0.8);
        ctx.LineTo(ex - tx * head * 0.35 - nx * head * 0.8, ey - ty * head * 0.35 - ny * head * 0.8);
        ctx.ClosePath();
        ctx.Fill();
    }

    private void AddTitleIcon(GuiComposer composer, double rightOffset, Action<Context, double, double, double> draw, Func<bool> active, Action onClick)
    {
        const double size = 24.0;
        // The title bar's parent has no width when bounds are calculated, so place from the left edge:
        // the window is the 820 px content + 20 px scrollbar + padding on both sides.
        double dialogW = 840.0 + 2.0 * GuiStyle.ElementToDialogPadding;
        double x = dialogW - rightOffset - size;
        double y = (GuiStyle.TitleBarHeight - size) / 2.0;
        ElementBounds b = ElementBounds.Fixed(x, y, size, size);
        composer.AddInteractiveElement(new TitleIcon(capi, b, draw, active));
        titleIcons.Add((b, onClick));
    }

    /// <summary>Handles a click on a title bar icon; true when one was hit.</summary>
    private bool TitleIconMouseDown(MouseEvent args)
    {
        foreach (var (bounds, onClick) in titleIcons)
        {
            if (IsInside(bounds, args.X, args.Y))
            {
                args.Handled = true;
                onClick();
                return true;
            }
        }
        return false;
    }

    private static void DrawFolderIcon(Context ctx, double x, double y, double s)
    {
        // Tab on the top-left, then the folder body.
        double top = y + s * 0.08;
        ctx.NewPath();
        ctx.MoveTo(x, top);
        ctx.LineTo(x + s * 0.38, top);
        ctx.LineTo(x + s * 0.48, top + s * 0.12);
        ctx.LineTo(x + s, top + s * 0.12);
        ctx.LineTo(x + s, y + s * 0.92);
        ctx.LineTo(x, y + s * 0.92);
        ctx.ClosePath();
        ctx.Fill();
    }

    /// <summary>Solid left arrow: one folder up.</summary>
    private static void DrawBackIcon(Context ctx, double x, double y, double s)
    {
        ctx.Save();
        ctx.Translate(x + s, y);
        ctx.Scale(-1.0, 1.0);
        DrawConvertArrowIcon(ctx, 0.0, 0.0, s);
        ctx.Restore();
    }

    /// <summary>The folder with an arrow cut out of it ("move to folder").</summary>
    private static void DrawMoveIcon(Context ctx, double x, double y, double s)
    {
        double top = y + s * 0.08;
        ctx.NewPath();
        ctx.MoveTo(x, top);
        ctx.LineTo(x + s * 0.38, top);
        ctx.LineTo(x + s * 0.48, top + s * 0.12);
        ctx.LineTo(x + s, top + s * 0.12);
        ctx.LineTo(x + s, y + s * 0.92);
        ctx.LineTo(x, y + s * 0.92);
        ctx.ClosePath();
        double cy = y + s * 0.56;
        double shaft = s * 0.065;
        double head = s * 0.22;
        ctx.MoveTo(x + s * 0.2, cy - shaft);
        ctx.LineTo(x + s * 0.52, cy - shaft);
        ctx.LineTo(x + s * 0.52, cy - head);
        ctx.LineTo(x + s * 0.82, cy);
        ctx.LineTo(x + s * 0.52, cy + head);
        ctx.LineTo(x + s * 0.52, cy + shaft);
        ctx.LineTo(x + s * 0.2, cy + shaft);
        ctx.ClosePath();
        ctx.FillRule = FillRule.EvenOdd;
        ctx.Fill();
    }

    /// <summary>Pencil pointing down-left: the sharpened body, and its end after a gap.</summary>
    private static void DrawPencilIcon(Context ctx, double x, double y, double s)
    {
        // Along the pencil from the tip (d) and across it (w), turned by 45°.
        double tipX = x + s * 0.03;
        double tipY = y + s * 0.97;
        double k = Math.Sqrt(0.5) * s;
        double half = 0.155;
        void Point(double d, double w, bool first = false)
        {
            double px = tipX + (d + w) * k;
            double py = tipY - (d - w) * k;
            if (first)
            {
                ctx.MoveTo(px, py);
            }
            else
            {
                ctx.LineTo(px, py);
            }
        }
        ctx.NewPath();
        Point(0.0, 0.0, first: true);
        Point(0.3, half);
        Point(0.93, half);
        Point(0.93, -half);
        Point(0.3, -half);
        ctx.ClosePath();
        Point(1.02, half, first: true);
        Point(1.18, half);
        Point(1.18, -half);
        Point(1.02, -half);
        ctx.ClosePath();
        ctx.Fill();
    }

    /// <summary>Arrow up out of a tray: publish in the catalog.</summary>
    private static void DrawPublishIcon(Context ctx, double x, double y, double s)
    {
        double cx = x + s / 2.0;
        double shaft = Math.Max(1.0, Math.Round(s * 0.09));
        double bar = Math.Max(2.0, Math.Round(s * 0.14));
        double neck = y + Math.Round(s * 0.36);
        double side = y + Math.Round(s * 0.6);
        double bottom = y + s;
        ctx.NewPath();
        ctx.MoveTo(cx, y);
        ctx.LineTo(cx + s * 0.32, neck);
        ctx.LineTo(cx + shaft, neck);
        ctx.LineTo(cx + shaft, y + Math.Round(s * 0.74));
        ctx.LineTo(cx - shaft, y + Math.Round(s * 0.74));
        ctx.LineTo(cx - shaft, neck);
        ctx.LineTo(cx - s * 0.32, neck);
        ctx.ClosePath();
        ctx.MoveTo(x, side);
        ctx.LineTo(x + bar, side);
        ctx.LineTo(x + bar, bottom - bar);
        ctx.LineTo(x + s - bar, bottom - bar);
        ctx.LineTo(x + s - bar, side);
        ctx.LineTo(x + s, side);
        ctx.LineTo(x + s, bottom);
        ctx.LineTo(x, bottom);
        ctx.ClosePath();
        ctx.Fill();
    }

    /// <summary>Bin: a lid with a handle over a body with three slots cut out.</summary>
    private static void DrawTrashIcon(Context ctx, double x, double y, double s)
    {
        // Thin parts are whole pixels wide and the middle slot an even number of them, so nothing is blurred.
        double cx = x + s / 2.0;
        double bar = Math.Max(1.0, Math.Round(s * 0.11));
        double gap = Math.Max(1.0, Math.Round(s * 0.07));
        double slot = 2.0 * Math.Max(1.0, Math.Round(s * 0.04));
        double lid = y + Math.Round(s * 0.12);
        double body = lid + bar + gap;
        double bottom = y + s;
        double handle = Math.Round(s * 0.17);
        ctx.NewPath();
        ctx.Rectangle(cx - handle, y, handle * 2.0, lid - y);
        ctx.Rectangle(x + s * 0.04, lid, s * 0.92, bar);
        ctx.MoveTo(x + s * 0.12, body);
        ctx.LineTo(x + s * 0.88, body);
        ctx.LineTo(x + s * 0.81, bottom);
        ctx.LineTo(x + s * 0.19, bottom);
        ctx.ClosePath();
        double slotTop = body + Math.Round(s * 0.12);
        double slotH = bottom - Math.Round(s * 0.12) - slotTop;
        double pitch = Math.Max(2.0 * slot, Math.Round(s * 0.19));
        for (int i = -1; i <= 1; i++)
        {
            ctx.Rectangle(cx - slot / 2.0 + i * pitch, slotTop, slot, slotH);
        }
        ctx.FillRule = FillRule.EvenOdd;
        ctx.Fill();
    }

    /// <summary>Circular arrow (↻): an open ring with an arrowhead at its end.</summary>
    private static void DrawRefreshIcon(Context ctx, double x, double y, double s)
    {
        double cx = x + s / 2.0;
        double cy = y + s / 2.0;
        double r = s * 0.34;
        // Ring from the top going clockwise, leaving a gap before the top-right for the arrowhead.
        double a0 = -Math.PI / 2.0 + 0.55;
        double a1 = a0 + Math.PI * 2.0 - 0.95;
        ctx.NewPath();
        ctx.LineWidth = Math.Max(1.5, s * 0.13);
        ctx.LineCap = LineCap.Round;
        ctx.Arc(cx, cy, r, a0, a1);
        ctx.Stroke();
        // Arrowhead at the ring's end, pointing along the clockwise direction.
        double ex = cx + Math.Cos(a1) * r;
        double ey = cy + Math.Sin(a1) * r;
        double tx = -Math.Sin(a1), ty = Math.Cos(a1);   // tangent (clockwise)
        double nx = Math.Cos(a1), ny = Math.Sin(a1);    // outward normal
        double head = s * 0.24;
        ctx.NewPath();
        ctx.MoveTo(ex + tx * head, ey + ty * head);
        ctx.LineTo(ex - tx * head * 0.35 + nx * head * 0.8, ey - ty * head * 0.35 + ny * head * 0.8);
        ctx.LineTo(ex - tx * head * 0.35 - nx * head * 0.8, ey - ty * head * 0.35 - ny * head * 0.8);
        ctx.ClosePath();
        ctx.Fill();
    }

    private static void DrawGearIcon(Context ctx, double x, double y, double s)
    {
        double cx = x + s / 2.0;
        double cy = y + s / 2.0;
        double outer = s * 0.5;
        double inner = s * 0.36;
        double hole = s * 0.15;
        const int teeth = 8;
        ctx.NewPath();
        for (int i = 0; i < teeth; i++)
        {
            double a0 = (i - 0.22) * Math.PI * 2.0 / teeth;
            double a1 = (i + 0.22) * Math.PI * 2.0 / teeth;
            double aNext = (i + 1 - 0.22) * Math.PI * 2.0 / teeth;
            if (i == 0)
            {
                ctx.MoveTo(cx + Math.Cos(a0) * outer, cy + Math.Sin(a0) * outer);
            }
            else
            {
                ctx.LineTo(cx + Math.Cos(a0) * outer, cy + Math.Sin(a0) * outer);
            }
            ctx.LineTo(cx + Math.Cos(a1) * outer, cy + Math.Sin(a1) * outer);
            ctx.Arc(cx, cy, inner, a1 + 0.1, aNext - 0.1);
        }
        ctx.ClosePath();
        // Centre hole cut out with even-odd fill.
        ctx.NewSubPath();
        ctx.Arc(cx, cy, hole, 0.0, Math.PI * 2.0);
        ctx.FillRule = FillRule.EvenOdd;
        ctx.Fill();
    }
}
