using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Cairo;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// The online catalog (the globe button): models and generators other players shared, with a search line, a page of rows
/// like the ones of the Models tab and a Download button on each. The list is asked for when the tab is opened (see <see cref="Catalog"/>).
/// </summary>
public partial class ModelBrowserDialog
{
    public const int TAB_CATALOG = 8;

    /// <summary>Height of the pinned bar with the search line.</summary>
    private const double CatalogHeaderH = PreviewGap + CtrlH + 3.0;

    private const int CatalogPageSize = 20;

    private const int MaxCatalogPreviewJobs = 4;

    /// <summary>An older list is asked for again when the tab is opened.</summary>
    private const long CatalogFreshMs = 10 * 60 * 1000;

    private List<CatalogEntry> catalogEntries;

    /// <summary>The generators are shown, not the models.</summary>
    private bool catalogGenerators;

    private long catalogLoadedAt;

    private bool catalogLoading;

    private Func<string> catalogError;

    private string catalogSearch = "";

    private int catalogPage;

    private float lastCatalogScroll;

    /// <summary>The rows of the shown page.</summary>
    private List<CatalogEntry> catalogRows = new List<CatalogEntry>();

    private double catalogRowsTop;

    private sealed class CatalogPicture
    {
        public LoadedTexture Texture;

        public bool Busy, Failed;
    }

    /// <summary>Pictures of the shown page, by model id.</summary>
    private readonly Dictionary<string, CatalogPicture> catalogPictures = new Dictionary<string, CatalogPicture>();

    private int catalogPictureJobs;

    private readonly HashSet<string> catalogDownloading = new HashSet<string>();

    private readonly Dictionary<string, Func<string>> catalogFailed = new Dictionary<string, Func<string>>();

    /// <summary>Cancelled when the window closes: nobody waits for the list and the pictures then. Downloads go on.</summary>
    private CancellationTokenSource catalogShown;

    private bool catalogDisposed;

    // ---------------------------------------------------------------- list

    /// <summary>Asks for the list unless a fresh one is here (or <paramref name="again"/>).</summary>
    private void LoadCatalog(bool again)
    {
        if (catalogLoading || (!again && catalogEntries != null && Environment.TickCount64 - catalogLoadedAt < CatalogFreshMs))
        {
            return;
        }
        catalogLoading = true;
        catalogError = null;
        CancellationToken cancel = (catalogShown ??= new CancellationTokenSource()).Token;
        Catalog.Run(capi, () => Catalog.LoadIndex(cancel), delegate (List<CatalogEntry> list)
        {
            catalogLoading = false;
            if (catalogDisposed)
            {
                return;
            }
            catalogEntries = list;
            catalogLoadedAt = Environment.TickCount64;
            catalogFailed.Clear();
            DisposeCatalogPictures();
            CatalogChanged();
        }, delegate (Func<string> why)
        {
            catalogLoading = false;
            catalogError = why;
            CatalogChanged();
        });
    }

    private void CatalogChanged()
    {
        if (currentTab == TAB_CATALOG && !catalogDisposed && IsOpened())
        {
            needsRecompose = true;
        }
    }

    /// <summary>The window closed: the list and pictures under way are dropped, the shown pictures freed.</summary>
    private void CloseCatalog()
    {
        catalogShown?.Cancel();
        catalogShown = null;
        DisposeCatalogPictures();
    }

    private void DisposeCatalogPictures()
    {
        foreach (CatalogPicture p in catalogPictures.Values)
        {
            p.Texture?.Dispose();
        }
        catalogPictures.Clear();
    }

    /// <summary>Models of the player that came from the catalog: catalog id → model name.</summary>
    private Dictionary<string, string> CatalogModelsHere()
    {
        Dictionary<string, string> here = new Dictionary<string, string>();
        foreach (ModelInfo m in allModels)
        {
            if (ModelFiles.IsCompactName(m.Extension) && ModelMaterials.GetCatalogId(m.FileName) is string id)
            {
                here.TryAdd(id, m.FileName);
            }
        }
        return here;
    }

    /// <summary>What of the shown kind is on this computer: catalog id → model name or script file.</summary>
    private Dictionary<string, string> CatalogHere()
    {
        return catalogGenerators
            ? catalogRows.Where(e => File.Exists(Catalog.ScriptPath(e.Id))).ToDictionary(e => e.Id, e => Catalog.ScriptPath(e.Id))
            : CatalogModelsHere();
    }

    private void DownloadFromCatalog(CatalogEntry e)
    {
        if (!catalogDownloading.Add(e.Id))
        {
            return;
        }
        catalogFailed.Remove(e.Id);
        SetupDialog();
        Catalog.Run(capi, () => e.IsGenerator ? Catalog.DownloadGenerator(e, CancellationToken.None) : Catalog.Download(e, CancellationToken.None), delegate (string name)
        {
            catalogDownloading.Remove(e.Id);
            if (!catalogDisposed)
            {
                if (e.IsGenerator)
                {
                    LoadGenerators();
                }
                else
                {
                    NotifyModelSaved();
                }
                needsRecompose |= IsOpened();
            }
        }, delegate (Func<string> why)
        {
            catalogDownloading.Remove(e.Id);
            catalogFailed[e.Id] = why ?? (() => "");
            CatalogChanged();
        });
    }

    private void ChooseCatalogModel(string name)
    {
        TryClose();
        onModelSelected?.Invoke(name, MappingFor(name)?.Clone());
    }

    /// <summary>Shows a downloaded generator on the Generators tab.</summary>
    private void OpenCatalogGenerator(CatalogEntry e, string file)
    {
        int at = generators.FindIndex(g => ScriptLoader.SourceOf(g) == file);
        if (at < 0)
        {
            catalogFailed[e.Id] = Lang.Live("The generator does not start. The reason is in client-main.log.", "Генератор не запускается. Причина записана в client-main.log.");
            SetupDialog();
            return;
        }
        selectedGenerator = at;
        SwitchTab(1);
    }

    // ---------------------------------------------------------------- sharing

    /// <summary>Opens the publish window; the list is asked for anew when the catalog is opened next.</summary>
    private void OpenPublish(PublishPopup popup)
    {
        popup.OnSent = () => catalogLoadedAt = Environment.TickCount64 - CatalogFreshMs;
        modalPopup = popup;
        pressStartedHere = false;
        popup.TryOpen();
    }

    /// <summary>The script of a downloaded generator whose bin was pressed once; the second press deletes it.</summary>
    private string generatorDeleteArmed;

    /// <summary>Last in the row of the floppy disk: "share" for a generator of the player's own, a bin for one from the catalog. The generators of the mod have neither.</summary>
    private void AddGeneratorSharing(GuiElementContainer area, IShapeGenerator gen, double x, double y)
    {
        string file = ScriptLoader.SourceOf(gen);
        if (file == null)
        {
            return;
        }
        if (string.Equals(System.IO.Path.GetDirectoryName(file), ModPaths.CatalogScripts, StringComparison.OrdinalIgnoreCase))
        {
            AddGenIconButton(area, x, y, DrawTrashIcon, () => generatorDeleteArmed == file, delegate
            {
                if (generatorDeleteArmed == file)
                {
                    generatorDeleteArmed = null;
                    DeleteCatalogGenerator(gen, file);
                }
                else
                {
                    generatorDeleteArmed = file;
                }
            }, warning: true);
        }
        else if (!ModPaths.IsBundledScript(file))
        {
            AddGenIconButton(area, x, y, DrawPublishIcon, () => false, () => OnShareGenerator(gen, file));
        }
    }

    private void DeleteCatalogGenerator(IShapeGenerator gen, string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + ex.Message);
            return;
        }
        generators.RemoveAll(g => ScriptLoader.SourceOf(g) == file);
        selectedGenerator = Math.Min(selectedGenerator, generators.Count - 1);
        ResetGeneratorParams();
        LoadGenerators();
        SetupDialog();
    }

    private void OnShareGenerator(IShapeGenerator gen, string file)
    {
        GeneratorPreview state = ActivePreview;
        if (genBusy || state.Computing)
        {
            capi.ShowChatMessage(Lang.T("Still working on the previous request…"));
            return;
        }
        // The model in the preview becomes the picture in the catalog.
        Dictionary<string, object> p = new Dictionary<string, object>(generatorParams);
        GeneratedShape shown = (state.ShapeSignature == GenSignature(gen)) ? state.Shape : null;
        MaterialMapping materials = (gen.SupportsColorPicker && state.Mapping != null && !state.Mapping.IsEmpty) ? state.Mapping.Clone() : null;
        if (shown == null)
        {
            PrepareGenerator(gen, p);
        }
        OpenPublish(new PublishPopup(capi, generator: true, gen.DisplayName ?? gen.Name, gen.Description, (offer, cancel) => Catalog.PublishGenerator(file, delegate
        {
            GeneratedShape shape = shown ?? RunGenerator(gen, p);
            if (materials == null && shape?.Materials?.Count > 0)
            {
                materials = new MaterialMapping { Assignments = new Dictionary<byte, string>(shape.Materials) };
            }
            return shape;
        }, () => materials, offer, cancel)));
    }

    // ---------------------------------------------------------------- layout

    private void OnCatalogScrollChanged(float value)
    {
        lastCatalogScroll = value;
        GuiElementContainer c = base.SingleComposer?.GetContainer("catalog-content");
        if (c != null)
        {
            c.Bounds.fixedY = 3f - value;
            c.Bounds.CalcWorldBounds();
        }
    }

    private void OnCatalogSearchChanged(string text)
    {
        if (text == catalogSearch)
        {
            return;
        }
        catalogSearch = text;
        catalogPage = 0;
        lastCatalogScroll = 0f;
        needsRecompose = true;
    }

    /// <summary>From an empty list of another tab: the same kind in the catalog.</summary>
    private void OpenCatalog(bool ofGenerators)
    {
        catalogGenerators = ofGenerators;
        catalogPage = 0;
        lastCatalogScroll = 0f;
        SwitchTab(TAB_CATALOG);
    }

    /// <summary>Where something <paramref name="height"/> high starts to stand in the middle of the list frame, under a pinned bar of <paramref name="barH"/>.</summary>
    private static double MiddleOf(double barH, double height)
    {
        double list = 550.0 - barH - GuiStyle.HalfPadding * (barH > 0.0 ? 1.0 : 2.0);
        return Math.Max(0.0, Math.Floor((list - height) / 2.0));
    }

    private static CairoFont CatalogButtonFont()
    {
        CairoFont font = CairoFont.ButtonText();
        font.UnscaledFontsize = FixedSizeTextButton.WordSize;
        return font;
    }

    private static double CatalogButtonW() => Math.Ceiling(TextW(CatalogButtonFont(), Lang.L("Catalog", "Каталог"))) + 24.0;

    private void AddOpenCatalogButton(GuiElementContainer area, double x, double y, double w, bool ofGenerators)
    {
        area.Add(new FixedSizeTextButton(capi, Lang.L("Catalog", "Каталог"), CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            OpenCatalog(ofGenerators);
            return true;
        }, ElementBounds.Fixed(x, y, w, 32.0), EnumButtonStyle.Small));
    }

    private void ShowCatalogKind(bool ofGenerators)
    {
        catalogGenerators = ofGenerators;
        catalogPage = 0;
        lastCatalogScroll = 0f;
        SetupDialog();
    }

    /// <summary>The bar pinned over the list: models or generators, search line and refresh button.</summary>
    private void AddCatalogHeader(GuiComposer composer, ElementBounds header)
    {
        ElementBounds At(double x, double y, double w, double h)
        {
            ElementBounds b = ElementBounds.Fixed(x, y, w, h);
            header.WithChild(b);
            return b;
        }
        const double y = PreviewGap;
        // As the tabs above: the open one is bold, and both are wide enough for that.
        CairoFont font = CairoFont.SmallButtonText(EnumButtonStyle.Normal);
        double x = PreviewGap;
        foreach (bool kind in new[] { false, true })
        {
            string text = kind ? Lang.T("Generators") : Lang.T("Models");
            double w = Math.Ceiling(TextW(font, text)) + 24.0;
            composer.AddSmallButton(text, delegate
            {
                ShowCatalogKind(kind);
                return true;
            }, At(x, y, w, CtrlH), (catalogGenerators == kind) ? EnumButtonStyle.Normal : EnumButtonStyle.Small, kind ? "catalog-generators" : "catalog-models");
            x += w + 6.0;
        }
        x += PreviewGap - 6.0;
        composer.AddTextInput(At(x, y, 820.0 - PreviewGap - x - CtrlH - 6.0, CtrlH), OnCatalogSearchChanged, CairoFont.WhiteSmallishText(), "catalog-search");
        double bx = 820.0 - PreviewGap - CtrlH;
        composer.AddSmallButton("", delegate
        {
            LoadCatalog(again: true);
            SetupDialog();
            return true;
        }, At(bx, y, CtrlH, CtrlH), EnumButtonStyle.Small, "catalog-refresh");
        composer.AddInteractiveElement(new TitleIcon(capi, At(bx + 3.0, y + 3.0, CtrlH - 6.0, CtrlH - 6.0), DrawResetIcon, () => false));
    }

    /// <summary>Composes the tab; the typed text, its cursor and the focus outlive the new layout.</summary>
    private void ComposeCatalogTab(GuiComposer composer, ElementBounds header, ElementBounds clip, ElementBounds content, ElementBounds bar, bool sameTab)
    {
        GuiElementTextInput old = sameTab ? base.SingleComposer?.GetTextInput("catalog-search") : null;
        bool focused = old?.HasFocus ?? false;
        int caret = old?.CaretPosInLine ?? 0;
        if (!sameTab)
        {
            LoadCatalog(again: false);
        }
        AddCatalogHeader(composer, header);
        composer.BeginClip(clip).AddContainer(content, "catalog-content").EndClip()
            .AddVerticalScrollbar(OnCatalogScrollChanged, bar, "catalog-scrollbar");
        composer.EndChildElements();
        double height = BuildCatalogRows(composer.GetContainer("catalog-content"));
        // Not focused by itself: typed letters would stop moving the player.
        base.SingleComposer = composer.Compose(focusFirstElement: false);
        GuiElementTextInput search = base.SingleComposer.GetTextInput("catalog-search");
        search.SetPlaceHolderText(catalogEntries == null
            ? Lang.L("Search", "Поиск")
            : string.Format(Lang.L("Search {0:N0}: name, author, tag…", "Поиск ({0:N0}): название, автор, тег…"), catalogEntries.Count(e => e.IsGenerator == catalogGenerators)));
        search.SetValue(catalogSearch);
        if (focused)
        {
            base.SingleComposer.FocusElement(search.TabIndex);
            search.SetCaretPos(caret);
        }
        float visible = (float)(550.0 - CatalogHeaderH);
        float pos = Math.Max(0f, Math.Min(sameTab ? lastCatalogScroll : 0f, (float)height - visible));
        GuiElementScrollbar scrollbar = base.SingleComposer.GetScrollbar("catalog-scrollbar");
        scrollbar.SetHeights(visible, (float)height);
        scrollbar.CurrentYPosition = pos;
        OnCatalogScrollChanged(pos);
    }

    private double BuildCatalogRows(GuiElementContainer area)
    {
        catalogRows = new List<CatalogEntry>();
        CairoFont middle = CairoFont.WhiteSmallText();
        double y = 0.0;
        if (catalogEntries == null)
        {
            string text = catalogLoading || catalogError == null ? Lang.L("Loading the catalog…", "Загрузка каталога…") : catalogError();
            bool retry = !catalogLoading && catalogError != null;
            y = MiddleOf(CatalogHeaderH, TextH(middle, text, ModelRowW - 120.0) + (retry ? 14.0 + CtrlH : 0.0));
            y += AddWrapped(area, text, 60.0, y, ModelRowW - 120.0, middle, EnumTextOrientation.Center) + 14.0;
            if (retry)
            {
                string again = Lang.L("Try again", "Повторить");
                double w = ButtonW(again, 110.0);
                area.Add(new FixedSizeTextButton(capi, again, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
                {
                    LoadCatalog(again: true);
                    SetupDialog();
                    return true;
                }, ElementBounds.Fixed((ModelRowW - w) / 2.0, y, w, CtrlH), EnumButtonStyle.Small));
                y += CtrlH;
            }
            return y;
        }
        // The list stays when only its refresh failed.
        if (catalogLoading || catalogError != null)
        {
            string text = catalogLoading ? Lang.L("Loading the catalog…", "Загрузка каталога…") : catalogError();
            CairoFont font = CairoFont.WhiteDetailText().WithColor(catalogLoading ? NoteColor : CatalogBad);
            y += 4.0;
            y += AddWrapped(area, text, 6.0, y, ModelRowW - 12.0, font, EnumTextOrientation.Center) + 4.0;
        }
        string[] words = catalogSearch.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        List<CatalogEntry> found = catalogEntries.Where(e => e.IsGenerator == catalogGenerators && e.Matches(words)).ToList();
        if (found.Count == 0)
        {
            string text = (words.Length > 0) ? Lang.L("Nothing found.", "Ничего не найдено.")
                : catalogGenerators ? Lang.L("No generators here yet. Share yours: the arrow pointing up in the row of the floppy disk on the Generators tab.", "Генераторов пока нет. Поделитесь своим: значок со стрелкой вверх в ряду с дискеткой во вкладке «Генераторы».") : Lang.L("The catalog is empty so far.", "В каталоге пока пусто.");
            y = Math.Max(y, MiddleOf(CatalogHeaderH, TextH(middle, text, ModelRowW - 120.0)));
            return y + AddWrapped(area, text, 60.0, y, ModelRowW - 120.0, middle, EnumTextOrientation.Center);
        }
        int pages = (found.Count + CatalogPageSize - 1) / CatalogPageSize;
        catalogPage = Math.Clamp(catalogPage, 0, pages - 1);
        catalogRows = found.Skip(catalogPage * CatalogPageSize).Take(CatalogPageSize).ToList();
        HashSet<string> shown = new HashSet<string>(catalogRows.Select(e => e.Id));
        foreach (string id in catalogPictures.Keys.Where(id => !shown.Contains(id)).ToList())
        {
            catalogPictures[id].Texture?.Dispose();
            catalogPictures.Remove(id);
        }
        Dictionary<string, string> here = CatalogHere();
        catalogRowsTop = y;
        foreach (CatalogEntry e in catalogRows)
        {
            AddCatalogRow(area, e, here.GetValueOrDefault(e.Id), y);
            y += 140.0;
        }
        if (pages > 1)
        {
            y += 6.0;
            string at = string.Format(Lang.L("Page {0} of {1}", "Страница {0} из {1}"), catalogPage + 1, pages);
            CairoFont font = CairoFont.WhiteSmallishText();
            double textW = Math.Ceiling(TextW(font, string.Format(Lang.L("Page {0} of {1}", "Страница {0} из {1}"), pages, pages))) + 24.0;
            double x = (ModelRowW - textW) / 2.0;
            AddPageButton(area, "<", x - StepBtnW, y, catalogPage > 0, -1);
            area.Add(new GuiElementStaticText(capi, at, EnumTextOrientation.Center, ElementBounds.Fixed(x, TextTop(font, y), textW, 24.0), font));
            AddPageButton(area, ">", x + textW, y, catalogPage < pages - 1, 1);
            y += CtrlH + 5.0;
        }
        return y + TabEndRow - 3.0;
    }

    private void AddPageButton(GuiElementContainer area, string sign, double x, double y, bool on, int step)
    {
        if (!on)
        {
            return;
        }
        area.Add(new FixedSizeTextButton(capi, sign, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            catalogPage += step;
            lastCatalogScroll = 0f;
            SetupDialog();
            return true;
        }, ElementBounds.Fixed(x, y, StepBtnW, CtrlH), EnumButtonStyle.Small));
    }

    private static readonly double[] CatalogBad = new double[4] { 0.95, 0.55, 0.5, 1.0 };

    /// <summary>One model, drawn as a row of the Models tab; <paramref name="hereAs"/> is its name there when it was downloaded.</summary>
    private void AddCatalogRow(GuiElementContainer area, CatalogEntry e, string hereAs, double y)
    {
        area.Add(new GuiElementCustomDraw(capi, ElementBounds.Fixed(0.0, y, ModelRowW, 140.0), delegate (Context ctx, ImageSurface surface, ElementBounds b)
        {
            ctx.SetSourceRGBA(0.18, 0.18, 0.2, 0.7);
            RoundRect(ctx, b.drawX + 2.0, b.drawY + 3.0, b.InnerWidth - 4.0, b.InnerHeight - 6.0, 3.0);
            ctx.Fill();
            double side = b.InnerHeight - 12.0;
            ctx.SetSourceRGBA(0.1, 0.1, 0.12, 0.9);
            RoundRect(ctx, b.drawX + 6.0, b.drawY + 6.0, side, side, 3.0);
            ctx.Fill();
        }));
        string get = Lang.L("Download", "Скачать");
        // Short, or the button would be much wider than "Download" needs.
        string busy = Lang.L("Wait…", "Ждите…");
        CairoFont btnFont = CatalogButtonFont();
        string open = e.IsGenerator ? Lang.L("Open", "Открыть") : Lang.T("Load");
        double btnW = Math.Ceiling(new[] { get, busy, open }.Max(t => TextW(btnFont, t))) + 24.0;
        double bx = ModelRowW - 14.0 - btnW;
        const double X = 160.0;
        double w = bx - 14.0 - X;
        CairoFont nameFont = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold);
        area.Add(new GuiElementStaticText(capi, FitName(nameFont, e.Name, "", w), EnumTextOrientation.Left, ElementBounds.Fixed(X, y + 10.0, w, 22.0), nameFont));
        void Line(string text, double dy, double r, double g, double b)
        {
            CairoFont font = CairoFont.WhiteDetailText().WithColor(new double[4] { r, g, b, 1.0 });
            area.Add(new GuiElementStaticText(capi, Ellipsize(font, text, w), EnumTextOrientation.Left, ElementBounds.Fixed(X, y + dy, w, 16.0), font));
        }
        // The same order as on the Models tab: X × Z × Y.
        Line((e.IsGenerator ? Lang.L("In the picture: ", "На картинке: ") : "") + $"{e.SizeX} × {e.SizeZ} × {e.SizeY}  {Lang.T("voxels")}   ·   {Blocks(e.SizeX)} × {Blocks(e.SizeZ)} × {Blocks(e.SizeY)} {Lang.T("blocks")}", 36.0, 0.55, 0.78, 0.98);
        List<string> facts = new List<string>();
        if (e.Author.Length > 0)
        {
            facts.Add(string.Format(Lang.L("by {0}", "автор {0}"), e.Author));
        }
        if (DateTime.TryParseExact(e.Added, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day))
        {
            facts.Add(day.ToString(Lang.IsRussian ? "dd.MM.yyyy" : "yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        facts.Add(FormatSize(e.Bytes));
        if (!e.IsGenerator) facts.Add(e.Materials > 0 ? string.Format(Lang.L("{0} materials", "материалов {0}"), e.Materials) : Lang.L("no materials", "без материалов"));
        Line(string.Join("   ·   ", facts), 57.0, 0.97, 0.85, 0.45);
        // Why the download failed takes the description's place.
        bool failed = catalogFailed.TryGetValue(e.Id, out Func<string> why) && (hereAs == null || e.IsGenerator);
        string about = failed ? why() : e.Description;
        if (!string.IsNullOrEmpty(about))
        {
            CairoFont font = failed ? CairoFont.WhiteDetailText().WithColor(CatalogBad) : CairoFont.WhiteDetailText();
            area.Add(new GuiElementStaticText(capi, FitLines(font, about, w, 2), EnumTextOrientation.Left, ElementBounds.Fixed(X, y + 78.0, w, 34.0), font));
        }
        if (e.Tags.Length > 0)
        {
            Line(string.Join("   ", e.Tags.Select(t => "#" + t.Replace(' ', '_'))), 114.0, 0.6, 0.6, 0.62);
        }
        double by = y + (140.0 - 32.0) / 2.0;
        if (hereAs != null && !failed)
        {
            CairoFont font = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.55, 0.9, 0.55, 1.0 });
            area.Add(new GuiElementStaticText(capi, Lang.L("Downloaded", "Скачано"), EnumTextOrientation.Center, ElementBounds.Fixed(bx, by - 22.0, btnW, 16.0), font));
        }
        else if (failed)
        {
            CairoFont font = CairoFont.WhiteDetailText().WithColor(CatalogBad);
            area.Add(new GuiElementStaticText(capi, Lang.L("Failed", "Не удалось"), EnumTextOrientation.Center, ElementBounds.Fixed(bx, by - 22.0, btnW, 16.0), font));
        }
        // A new generator is compiled first.
        bool downloading = catalogDownloading.Contains(e.Id) || (e.IsGenerator && hereAs != null && generatorsLoading);
        string caption = downloading ? busy : (hereAs != null) ? open : get;
        area.Add(new FixedSizeTextButton(capi, caption, CairoFont.ButtonText(), CairoFont.ButtonPressedText(), delegate
        {
            if (downloading)
            {
                return true;
            }
            if (hereAs != null && e.IsGenerator)
            {
                OpenCatalogGenerator(e, hereAs);
            }
            else if (hereAs != null)
            {
                ChooseCatalogModel(hereAs);
            }
            else
            {
                DownloadFromCatalog(e);
            }
            return true;
        }, ElementBounds.Fixed(bx, by, btnW, 32.0), EnumButtonStyle.Small));
    }

    private static int Blocks(int voxels) => (voxels + 15) / 16;

    /// <summary>The text cut to so many lines of this width.</summary>
    private string FitLines(CairoFont font, string text, double width, int lines)
    {
        double limit = LineH(font) * (lines + 0.5);
        if (TextH(font, text, width) <= limit)
        {
            return text;
        }
        int lo = 0, hi = text.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (TextH(font, text.Substring(0, mid).TrimEnd() + "…", width) <= limit)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return text.Substring(0, lo).TrimEnd() + "…";
    }

    // ---------------------------------------------------------------- pictures

    /// <summary>Draws the pictures of the rows in sight and asks for the missing ones.</summary>
    private void RenderCatalogPictures()
    {
        GuiElementContainer container = base.SingleComposer?.GetContainer("catalog-content");
        if (container == null || insetClipBounds == null || catalogRows.Count == 0)
        {
            return;
        }
        double clipX = insetClipBounds.absX, clipY = insetClipBounds.absY, clipW = insetClipBounds.OuterWidth, clipH = insetClipBounds.OuterHeight;
        double side = GuiElement.scaled(126.0), rowH = GuiElement.scaled(140.0), pad = GuiElement.scaled(7.0);
        double x = container.Bounds.absX + pad;
        capi.Render.GlScissor((int)clipX, (int)(capi.Render.FrameHeight - clipY - clipH), (int)clipW, (int)clipH);
        capi.Render.GlScissorFlag(enable: true);
        for (int i = 0; i < catalogRows.Count; i++)
        {
            double y = container.Bounds.absY + GuiElement.scaled(catalogRowsTop) + i * rowH + pad;
            if (y + side < clipY || y > clipY + clipH)
            {
                continue;
            }
            CatalogEntry e = catalogRows[i];
            if (!catalogPictures.TryGetValue(e.Id, out CatalogPicture p))
            {
                catalogPictures[e.Id] = p = new CatalogPicture { Failed = e.PreviewSha256 == null };
            }
            if (p.Texture != null && p.Texture.TextureId != 0)
            {
                capi.Render.Render2DTexturePremultipliedAlpha(p.Texture.TextureId, (float)x, (float)y, (float)side, (float)side);
            }
            else if (!p.Busy && !p.Failed && catalogPictureJobs < MaxCatalogPreviewJobs)
            {
                LoadCatalogPicture(e, p);
            }
        }
        capi.Render.GlScissorFlag(enable: false);
    }

    private void LoadCatalogPicture(CatalogEntry e, CatalogPicture p)
    {
        p.Busy = true;
        catalogPictureJobs++;
        CancellationToken cancel = (catalogShown ??= new CancellationTokenSource()).Token;
        Catalog.Run(capi, () => Catalog.LoadPreview(e, cancel), delegate (Catalog.Picture img)
        {
            catalogPictureJobs--;
            p.Busy = false;
            // Another page, a new list or a closed window meanwhile: this row is no longer there.
            if (img == null || !catalogPictures.TryGetValue(e.Id, out CatalogPicture now) || now != p)
            {
                p.Failed = true;
                return;
            }
            ImageSurface surface = new ImageSurface(Format.Argb32, img.Width, img.Height);
            surface.Flush();
            for (int row = 0; row < img.Height; row++)
            {
                Marshal.Copy(img.Pixels, row * img.Width * 4, surface.DataPtr + row * surface.Stride, img.Width * 4);
            }
            surface.MarkDirty();
            p.Texture = ModelPreview.Upload(capi, surface);
        }, delegate
        {
            catalogPictureJobs--;
            p.Busy = false;
            p.Failed = true;
        });
    }
}
