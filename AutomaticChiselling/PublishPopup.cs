using System;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace AutomaticChiselling;

/// <summary>"Publish in the catalog": what to say about the model or generator, then sending it.</summary>
internal sealed class PublishPopup : OneTimeDialog
{
    private const double W = 560.0, Margin = 15.0, RowH = 30.0, Gap = 10.0;

    private static readonly double[] Bad = new double[4] { 0.95, 0.55, 0.5, 1.0 };

    private static readonly double[] Good = new double[4] { 0.55, 0.9, 0.55, 1.0 };

    private readonly Func<CatalogOffer, CancellationToken, Task<string>> send;

    private readonly bool generator;

    private readonly CatalogOffer offer = new CatalogOffer();

    /// <summary>It can't be sent at all: only the reason and "Close" are shown.</summary>
    private readonly bool refused;

    /// <summary>The catalog took it.</summary>
    public Action OnSent;

    private bool sending, sent;

    private Func<string> status;

    public override string ToggleKeyCombinationCode => null;

    /// <param name="send">Sends it with what the player typed; returns its id in the catalog.</param>
    /// <param name="refusal">Why it can't be sent, or null.</param>
    public PublishPopup(ICoreClientAPI capi, bool generator, string name, string about, Func<CatalogOffer, CancellationToken, Task<string>> send, Func<string> refusal = null)
        : base(capi)
    {
        this.generator = generator;
        this.send = send;
        refused = refusal != null;
        status = refusal;
        offer.Name = name;
        offer.Description = Short(about);
        offer.Author = ModSettings.Instance.PublishAuthor ?? capi.World?.Player?.PlayerName ?? "";
        CloseOpen<PublishPopup>(capi);
        Compose();
    }

    /// <summary>A ready description cut to what the catalog takes, at the end of a sentence when there is one.</summary>
    private static string Short(string about)
    {
        string s = CatalogOffer.OneLine((about ?? "").Replace('\n', ' '));
        if (s.Length <= CatalogOffer.MaxDescription)
        {
            return s;
        }
        s = s.Substring(0, CatalogOffer.MaxDescription);
        int end = s.LastIndexOf(". ", StringComparison.Ordinal);
        return (end > 0) ? s.Substring(0, end + 1) : s.Substring(0, s.Length - 1).TrimEnd() + "…";
    }

    private void Compose()
    {
        CairoFont label = CairoFont.WhiteSmallText();
        CairoFont detail = CairoFont.WhiteDetailText();
        bool form = !refused && !sent;
        ElementBounds bg = ElementBounds.Fixed(0.0, 0.0, W, 100.0);
        GuiComposer c = capi.Gui.CreateCompo("autochisel_publish", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
            .AddShadedDialogBG(bg)
            .AddDialogTitleBar(Lang.L("Publish in the catalog", "Опубликовать в каталоге"), () => TryClose());
        double y = GuiStyle.TitleBarHeight + Margin;

        double Wrapped(string text, CairoFont font, double x, double top, double w)
        {
            double h = Math.Ceiling(capi.Gui.Text.GetMultilineTextHeight(font, text, GuiElement.scaled(w)) / RuntimeEnv.GUIScale);
            c.AddStaticText(text, font, ElementBounds.Fixed(x, top, w, h + 2.0));
            return h;
        }

        if (form)
        {
            string[] names = { Lang.L("Name", "Название"), Lang.L("Author", "Автор"), Lang.L("Description", "Описание"), Lang.L("Tags", "Теги") };
            string[] keys = { "name", "author", "description", "tags" };
            double labelW = 0.0;
            foreach (string n in names)
            {
                labelW = Math.Max(labelW, Math.Ceiling(ModelBrowserDialog.TextW(label, n)));
            }
            double x = Margin + labelW + Gap;
            double shift = RowH / 2.0 - VanillaWidgets.CapMiddle(label) / RuntimeEnv.GUIScale;
            for (int i = 0; i < names.Length; i++)
            {
                int field = i;
                c.AddStaticText(names[i], label, ElementBounds.Fixed(Margin, y + shift, labelW + 2.0, RowH - shift));
                c.AddTextInput(ElementBounds.Fixed(x, y, W - Margin - x, RowH), text => Typed(field, text), CairoFont.WhiteSmallishText(), keys[i]);
                y += RowH + Gap;
            }
            string note = generator
                ? Lang.L("The generator appears in the catalog once the catalog's owner approves it. Everyone will be able to download it and see its code. The model shown now will be its picture.",
                    "Генератор появится в каталоге, когда его одобрит владелец каталога. Любой сможет скачать его и увидеть код. Картинкой станет модель, которая показана сейчас.")
                : Lang.L("The model appears in the catalog in a few minutes. Everyone will be able to download it with its materials.",
                    "Модель появится в каталоге через несколько минут. Любой сможет скачать её вместе с материалами.");
            note += "\n" + Lang.L("Publish only your own work, or what its author allowed you to share.", "Публикуйте только своё или то, чем разрешил делиться автор.");
            y += Wrapped(note, detail, Margin, y, W - Margin * 2.0) + Gap;
        }
        if (status != null)
        {
            CairoFont font = (sent || sending || refused) ? label.Clone() : detail.Clone();
            if (sent)
            {
                font = font.WithColor(Good);
            }
            else if (!sending && !refused)
            {
                font = font.WithColor(Bad);
            }
            y += Wrapped(status(), font, Margin, y, W - Margin * 2.0) + Gap;
        }

        y += Margin - Gap;
        string close = (form && !sending) ? Lang.L("Cancel", "Отмена") : Lang.L("Close", "Закрыть");
        double closeW = ButtonWidth(close);
        Button(c, close, W - Margin - closeW, y, closeW, 32.0, () => TryClose());
        if (form && !sending)
        {
            string ok = Lang.L("Publish", "Опубликовать");
            double okW = ButtonWidth(ok);
            Button(c, ok, W - Margin - closeW - Gap - okW, y, okW, 32.0, Send);
        }
        bg.fixedHeight = y + 32.0 + Margin;
        SingleComposer = c.Compose(focusFirstElement: form && !sending);
        if (form)
        {
            SingleComposer.GetTextInput("name").SetValue(offer.Name);
            SingleComposer.GetTextInput("author").SetValue(offer.Author);
            SingleComposer.GetTextInput("description").SetValue(offer.Description);
            // A long one is shown from its beginning.
            SingleComposer.GetTextInput("description").SetCaretPos(0);
            SingleComposer.GetTextInput("tags").SetPlaceHolderText(Lang.L("house, stone", "дом, камень"));
            SingleComposer.GetTextInput("tags").SetValue(offer.Tags);
        }
    }

    private void Button(GuiComposer c, string text, double x, double y, double w, double h, Action onClick)
    {
        c.AddInteractiveElement(new FixedSizeTextButton(capi, text, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            onClick();
            return true;
        }, ElementBounds.Fixed(x, y, w, h), EnumButtonStyle.Small));
    }

    private static double ButtonWidth(string text)
    {
        CairoFont font = CairoFont.ButtonText();
        font.UnscaledFontsize = FixedSizeTextButton.WordSize;
        return Math.Ceiling(Math.Max(100.0, ModelBrowserDialog.TextW(font, text) + 24.0));
    }

    private void Typed(int field, string text)
    {
        // While it is sent the fields only show what went out.
        if (sending)
        {
            return;
        }
        switch (field)
        {
        case 0:
            offer.Name = text;
            break;
        case 1:
            offer.Author = text;
            break;
        case 2:
            offer.Description = text;
            break;
        case 3:
            offer.Tags = text;
            break;
        }
    }

    private void Send()
    {
        if (sending || sent)
        {
            return;
        }
        status = offer.Problem();
        if (status != null)
        {
            Compose();
            return;
        }
        ModSettings.Instance.PublishAuthor = CatalogOffer.OneLine(offer.Author);
        ModSettings.Instance.Save(capi);
        sending = true;
        status = Lang.Live("Sending…", "Отправка…");
        Compose();
        string name = CatalogOffer.OneLine(offer.Name);
        // Closing the window does not stop it: the answer then comes to the chat.
        Catalog.Run(capi, () => send(offer, CancellationToken.None), delegate (string id)
        {
            sending = false;
            sent = true;
            OnSent?.Invoke();
            Finished(name, generator
                ? Lang.Live("Sent. The generator will appear in the catalog once it is approved.", "Отправлено. Генератор появится в каталоге после одобрения.")
                : Lang.Live("Sent. The model will appear in the catalog in a few minutes.", "Отправлено. Модель появится в каталоге через несколько минут."));
        }, delegate (Func<string> why)
        {
            sending = false;
            Finished(name, why ?? Lang.Live("Not sent.", "Не отправлено."));
        });
    }

    private void Finished(string name, Func<string> text)
    {
        status = text;
        if (IsOpened())
        {
            Compose();
        }
        else
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + name.Replace("<", "&lt;").Replace(">", "&gt;") + ": " + text());
        }
    }

    public override bool CaptureAllInputs()
    {
        return true;
    }
}
