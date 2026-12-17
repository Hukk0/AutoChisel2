using System;
using System.Collections.Generic;
using System.Globalization;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

public class CopyModeHud : HudElement
{
    private CopyModeState state = CopyModeState.Inactive;

    private int blockCount;

    public Action OnSaveClicked;

    public Action OnCancelClicked;

    public Action<BlockFacing, int> OnResizeClicked;

    private static readonly (string en, string ru, BlockFacing facing)[] ResizeFaces = new (string, string, BlockFacing)[6]
    {
        ("N", "С", BlockFacing.NORTH),
        ("S", "Ю", BlockFacing.SOUTH),
        ("W", "З", BlockFacing.WEST),
        ("E", "В", BlockFacing.EAST),
        ("Up", "Верх", BlockFacing.UP),
        ("Down", "Низ", BlockFacing.DOWN)
    };

    private bool mouseHeld = false;

    private bool deferredRecompose = false;

    public override string ToggleKeyCombinationCode => null;

    public override bool Focusable => false;

    public CopyModeHud(ICoreClientAPI capi)
        : base(capi)
    {
    }

    public void Show(CopyModeState state, int blockCount)
    {
        this.state = state;
        this.blockCount = blockCount;
        ComposeHud();
        if (!IsOpened())
        {
            TryOpen();
        }
    }

    public void Update(CopyModeState state, int blockCount)
    {
        this.state = state;
        this.blockCount = blockCount;
        if (mouseHeld)
        {
            deferredRecompose = true;
        }
        else
        {
            ComposeHud();
        }
    }

    public void Hide()
    {
        state = CopyModeState.Inactive;
        blockCount = 0;
        TryClose();
    }

    public override void OnMouseDown(MouseEvent args)
    {
        mouseHeld = true;
        base.OnMouseDown(args);
    }

    public override void OnMouseUp(MouseEvent args)
    {
        base.OnMouseUp(args);
        mouseHeld = false;
        if (deferredRecompose)
        {
            deferredRecompose = false;
            ComposeHud();
        }
    }

    private void ComposeHud()
    {
        if (state == CopyModeState.Inactive)
        {
            return;
        }
        try
        {
            bool selected = state == CopyModeState.Selected && blockCount > 0;
            string hint = BuildHint();

            // Как у панели модели: счётчик по центру экрана, подсказка над ним, кнопки одинаковой ширины по бокам.
            double rowWidth = 2.0 * (SideW + ProgressHud.BarGap) + ProgressHud.BarW;
            double totalWidth = Math.Max(rowWidth, ProgressHud.MessageWidth(capi, hint));
            double leftX = (totalWidth - rowWidth) / 2.0;
            double rowY = ProgressHud.MessageH + 4.0;
            ElementBounds hintBounds = ElementBounds.Fixed(0.0, 0.0, totalWidth, ProgressHud.MessageH);
            ElementBounds cancelBounds = ElementBounds.Fixed(leftX, rowY, SideW, ProgressHud.RowH);
            ElementBounds countBounds = ElementBounds.Fixed(leftX + SideW + ProgressHud.BarGap, rowY, ProgressHud.BarW, ProgressHud.RowH);
            ElementBounds saveBounds = ElementBounds.Fixed(leftX + rowWidth - SideW, rowY, SideW, ProgressHud.RowH);

            // 2-я строка: стороны выделения, по ширине ровно как 1-я.
            double btnH = 26.0;
            double signW = 24.0;
            double resizeRowY = rowY + ProgressHud.RowH + 8.0;
            double groupsWidth = 0.0;
            for (int i = 0; i < 6; i++)
            {
                groupsWidth += 2.0 * (signW + 2.0) + FaceLabelWidth(i);
            }
            double groupGap = (rowWidth - groupsWidth) / 5.0;
            ElementBounds[] faceLabelBounds = new ElementBounds[6];
            ElementBounds[] faceMinusBounds = new ElementBounds[6];
            ElementBounds[] facePlusBounds = new ElementBounds[6];
            double x = leftX;
            for (int i = 0; i < 6; i++)
            {
                faceMinusBounds[i] = ElementBounds.Fixed(x, resizeRowY, signW, btnH);
                x += signW + 2.0;
                faceLabelBounds[i] = ElementBounds.Fixed(x, resizeRowY, FaceLabelWidth(i), btnH);
                x += FaceLabelWidth(i) + 2.0;
                facePlusBounds[i] = ElementBounds.Fixed(x, resizeRowY, signW, btnH);
                x += signW + groupGap;
            }

            ElementBounds bounds = ElementStdBounds.AutosizedMainDialog
                .WithAlignment(EnumDialogArea.CenterTop)
                .WithFixedOffset(0.0, 60.0);

            ElementBounds background = ElementBounds.Fill.WithFixedPadding(12.0);
            background.BothSizing = ElementSizing.FitToChildren;

            List<ElementBounds> allBounds = new List<ElementBounds> { hintBounds, cancelBounds, countBounds, saveBounds };
            if (selected)
            {
                allBounds.AddRange(faceMinusBounds);
                allBounds.AddRange(faceLabelBounds);
                allBounds.AddRange(facePlusBounds);
            }
            background.WithChildren(allBounds.ToArray());

            GuiComposer composer = capi.Gui.CreateCompo("autochisel_copyhud", bounds)
                .BeginChildElements(background)
                .AddStaticCustomDraw(hintBounds, (ctx, surface, b) => ProgressHud.DrawMessage(ctx, b, hint))
                .AddStaticCustomDraw(countBounds, DrawCountPanel)
                .AddSmallButton(Lang.T("Cancel"), OnCancelBtn, cancelBounds, EnumButtonStyle.Small, "btnCancel")
                .AddSmallButton(Lang.T("Save"), OnSaveBtn, saveBounds, EnumButtonStyle.Small, "btnSave");

            if (selected)
            {
                for (int j = 0; j < 6; j++)
                {
                    BlockFacing facing = ResizeFaces[j].facing;
                    string faceLabel = Lang.L(ResizeFaces[j].en, ResizeFaces[j].ru);
                    composer = composer.AddSmallButton("-", () => OnResizeBtn(facing, -1), faceMinusBounds[j], EnumButtonStyle.Small, "btnResizeMinus" + j)
                        .AddStaticCustomDraw(faceLabelBounds[j], (ctx, surface, elBounds) => DrawFaceLabel(ctx, elBounds, faceLabel))
                        .AddSmallButton("+", () => OnResizeBtn(facing, 1), facePlusBounds[j], EnumButtonStyle.Small, "btnResizePlus" + j);
                }
            }

            Composers["autochisel_copyhud"] = composer.EndChildElements().Compose();
        }
        catch (Exception ex)
        {
            capi.Logger?.Warning("[AutoChisel] Copy HUD compose failed: " + ex);
        }
    }

    /// <summary>Ширина кнопок «Отмена» и «Сохранить» по бокам счётчика.</summary>
    private const double SideW = 126.0;

    /// <summary>Стороны света — одна буква, «Верх» и «Низ» — слова.</summary>
    private static double FaceLabelWidth(int i) => (i < 4) ? 18.0 : 47.0;

    private string BuildHint()
    {
        return state switch
        {
            CopyModeState.WaitingFirst => Lang.L("Right-click the first corner block with an empty hand", "Нажмите ПКМ пустой рукой по блоку — первый угол"),
            CopyModeState.WaitingSecond => Lang.L("Right-click the second corner block", "Нажмите ПКМ по блоку — второй угол"),
            CopyModeState.Selected => Lang.L("Right-click moves the corners in turn, left-click the first one", "ПКМ двигает углы по очереди, ЛКМ — первый угол"),
            _ => "",
        };
    }

    private void DrawCountPanel(Context ctx, ImageSurface surface, ElementBounds bounds)
    {
        double drawX = bounds.drawX;
        double drawY = bounds.drawY;
        double innerWidth = bounds.InnerWidth;
        double innerHeight = bounds.InnerHeight;
        double r = Math.Min(4.0, innerHeight / 2.0);
        ctx.SetSourceRGBA(0.07, 0.07, 0.09, 0.9);
        ProgressHud.RoundRect(ctx, drawX, drawY, innerWidth, innerHeight, r);
        ctx.Fill();
        string text = ((state == CopyModeState.WaitingFirst && blockCount == 0) ? Lang.T("no selection yet") : ((blockCount != 0) ? string.Format(Lang.T("{0} block(s) selected"), blockCount.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ')) : "—"));
        ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Bold);
        ctx.SetFontSize(GuiElement.scaled(13.0));
        TextExtents textExtents = ctx.TextExtents(text);
        double num = drawX + (innerWidth - textExtents.Width) / 2.0 - textExtents.XBearing;
        double num2 = drawY + (innerHeight + ctx.TextExtents("H").Height) / 2.0;
        ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.55);
        ctx.MoveTo(num + 1.0, num2 + 1.0);
        ctx.ShowText(text);
        ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.95);
        ctx.MoveTo(num, num2);
        ctx.ShowText(text);
    }

    private void DrawFaceLabel(Context ctx, ElementBounds bounds, string label)
    {
        ctx.SelectFontFace("Sans", FontSlant.Normal, FontWeight.Bold);
        ctx.SetFontSize(GuiElement.scaled(15.0));
        TextExtents textExtents = ctx.TextExtents(label);
        double num = bounds.drawX + (bounds.InnerWidth - textExtents.Width) / 2.0 - textExtents.XBearing;
        double num2 = bounds.drawY + (bounds.InnerHeight + ctx.TextExtents("H").Height) / 2.0;
        ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.55);
        ctx.MoveTo(num + 1.0, num2 + 1.0);
        ctx.ShowText(label);
        ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.95);
        ctx.MoveTo(num, num2);
        ctx.ShowText(label);
    }

    private bool OnSaveBtn()
    {
        OnSaveClicked?.Invoke();
        return true;
    }

    private bool OnCancelBtn()
    {
        OnCancelClicked?.Invoke();
        return true;
    }

    private bool OnResizeBtn(BlockFacing facing, int delta)
    {
        OnResizeClicked?.Invoke(facing, delta);
        return true;
    }

    public override void OnRenderGUI(float deltaTime)
    {
        if (state != CopyModeState.Inactive)
        {
            base.OnRenderGUI(deltaTime);
        }
    }

    public override bool ShouldReceiveMouseEvents()
    {
        return state != CopyModeState.Inactive;
    }

    public override bool ShouldReceiveKeyboardEvents()
    {
        return false;
    }
}