using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace AutomaticChiselling;

public class TextInputPopup : OneTimeDialog
{
	private const int DLG_W = 520;

	private const int DLG_H = 170;

	private readonly string title;

	private readonly string initial;

	public Action<string> OnSave;

	public override string ToggleKeyCombinationCode => null;

	private readonly string okText;

	public TextInputPopup(ICoreClientAPI capi, string title, string initial, string okText = null)
		: base(capi)
	{
		this.title = title ?? "";
		this.initial = initial ?? "";
		this.okText = okText ?? Lang.L("Save", "Сохранить");
		SetupDialog();
	}

	/// <summary>Button width that fits <paramref name="text"/> at the current GUI scale (at least 100).</summary>
	internal static double ButtonWidth(string text)
	{
		double w;
		try
		{
			w = CairoFont.ButtonText().GetTextExtents(text).XAdvance / Math.Max(0.0001, RuntimeEnv.GUIScale);
		}
		catch
		{
			w = text.Length * 12.0;
		}
		return Math.Ceiling(Math.Max(100.0, w + 32.0));
	}

	private void SetupDialog()
	{
		ElementBounds bounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
		ElementBounds bounds2 = ElementBounds.Fixed(0.0, 0.0, 520.0, 170.0);
		ElementBounds bounds3 = ElementBounds.Fixed(15.0, 45.0, 490.0, 32.0);
		// Buttons sized to their captions, right-aligned: a translated caption is never cut.
		string cancelText = Lang.L("Cancel", "Отмена");
		double cancelW = ButtonWidth(cancelText);
		double okW = ButtonWidth(okText);
		ElementBounds bounds5 = ElementBounds.Fixed(505.0 - cancelW, 105.0, cancelW, 32.0);
		ElementBounds bounds4 = ElementBounds.Fixed(505.0 - cancelW - 8.0 - okW, 105.0, okW, 32.0);
		CloseOpen<TextInputPopup>(capi);
		base.SingleComposer = capi.Gui.CreateCompo("autochisel_textinput", bounds).AddShadedDialogBG(bounds2).AddDialogTitleBar(title, delegate
		{
			TryClose();
		})
			.AddTextInput(bounds3, delegate
			{
			}, CairoFont.TextInput(), "input")
			.AddButton(okText, OnSaveClicked, bounds4)
			.AddButton(cancelText, OnCancelClicked, bounds5, EnumButtonStyle.Small)
			.Compose();
		base.SingleComposer.GetTextInput("input")?.SetValue(initial);
	}

	private bool OnSaveClicked()
	{
		string obj = (base.SingleComposer?.GetTextInput("input"))?.GetText() ?? "";
		OnSave?.Invoke(obj);
		TryClose();
		return true;
	}

	private bool OnCancelClicked()
	{
		TryClose();
		return true;
	}

	public override bool CaptureAllInputs()
	{
		return true;
	}
}
