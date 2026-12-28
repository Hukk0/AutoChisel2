using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace AutomaticChiselling;

/// <summary>A yes / no question over the browser (e.g. deleting a folder with everything in it).</summary>
public class ConfirmPopup : OneTimeDialog
{
	private const double W = 520.0;

	public Action OnConfirm;

	public override string ToggleKeyCombinationCode => null;

	public ConfirmPopup(ICoreClientAPI capi, string title, string message, string confirmText, string cancelText)
		: base(capi)
	{
		CairoFont font = CairoFont.WhiteSmallText();
		// Height from the wrapped text, so a long translation never runs into the buttons.
		double textH = Math.Max(40.0, font.GetTextExtents("Ag").Height / RuntimeEnv.GUIScale * 1.4 * (1 + (int)(font.GetTextExtents(message ?? "").XAdvance / RuntimeEnv.GUIScale / (W - 40.0))) + 8.0);
		double h = 45.0 + textH + 60.0;
		ElementBounds bounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
		ElementBounds bg = ElementBounds.Fixed(0.0, 0.0, W, h);
		ElementBounds text = ElementBounds.Fixed(20.0, 45.0, W - 40.0, textH);
		double cancelW = Math.Max(120.0, TextInputPopup.ButtonWidth(cancelText)), okW = Math.Max(160.0, TextInputPopup.ButtonWidth(confirmText));
		ElementBounds cancel = ElementBounds.Fixed(W - 15.0 - cancelW, h - 47.0, cancelW, 32.0);
		ElementBounds ok = ElementBounds.Fixed(W - 15.0 - cancelW - 10.0 - okW, h - 47.0, okW, 32.0);
		CloseOpen<ConfirmPopup>(capi);
		SingleComposer = capi.Gui.CreateCompo("autochisel_confirm", bounds)
			.AddShadedDialogBG(bg)
			.AddDialogTitleBar(title ?? "", delegate
			{
				TryClose();
			})
			.AddStaticText(message ?? "", font, text)
			.AddButton(confirmText, delegate
			{
				TryClose();
				OnConfirm?.Invoke();
				return true;
			}, ok)
			.AddButton(cancelText, delegate
			{
				TryClose();
				return true;
			}, cancel, EnumButtonStyle.Small)
			.Compose();
	}

	public override bool CaptureAllInputs()
	{
		return true;
	}
}
