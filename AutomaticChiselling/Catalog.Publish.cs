using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AutomaticChiselling;

/// <summary>What the player says about a model or a generator sent to the catalog.</summary>
internal sealed class CatalogOffer
{
    public const int MaxName = 60, MaxAuthor = 40, MaxDescription = 300, MaxTags = 8, MaxTag = 24;

    public string Name = "", Author = "", Description = "", Tags = "";

    /// <summary>Tags as typed: "house, stone" (or with #).</summary>
    public string[] TagList => Tags.Split(',', ';', '#').Select(OneLine).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>The text without invisible characters, which the catalog refuses.</summary>
    public static string OneLine(string s)
    {
        return new string((s ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c) && char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator)).ToArray()).Trim();
    }

    /// <summary>What is still wrong, or null.</summary>
    public Func<string> Problem()
    {
        string name = OneLine(Name), author = OneLine(Author), about = OneLine(Description);
        string[] tags = TagList;
        if (name.Length == 0)
        {
            return Lang.Live("Give it a name.", "Укажите название.");
        }
        if (author.Length == 0)
        {
            return Lang.Live("Say who made it.", "Укажите автора.");
        }
        if (name.Length > MaxName)
        {
            return Lang.Live("The name is too long: {0} characters of {1}.", "Название слишком длинное: символов {0} из {1}.", name.Length, MaxName);
        }
        if (author.Length > MaxAuthor)
        {
            return Lang.Live("The author's name is too long: {0} characters of {1}.", "Имя автора слишком длинное: символов {0} из {1}.", author.Length, MaxAuthor);
        }
        if (about.Length > MaxDescription)
        {
            return Lang.Live("The description is too long: {0} characters of {1}.", "Описание слишком длинное: символов {0} из {1}.", about.Length, MaxDescription);
        }
        if (tags.Length > MaxTags || tags.Any(t => t.Length > MaxTag))
        {
            return Lang.Live("At most {0} tags, up to {1} characters each.", "Не больше {0} тегов, до {1} символов каждый.", MaxTags, MaxTag);
        }
        return null;
    }

    public byte[] ToJson()
    {
        JObject o = new JObject { ["name"] = OneLine(Name), ["author"] = OneLine(Author) };
        string about = OneLine(Description);
        if (about.Length > 0)
        {
            o["description"] = about;
        }
        string[] tags = TagList;
        if (tags.Length > 0)
        {
            o["tags"] = new JArray(tags);
        }
        // The window asks to publish only what the player may share: the press of its button says so.
        o["rights"] = true;
        return Encoding.UTF8.GetBytes(o.ToString(Formatting.None));
    }
}

/// <summary>
/// Sending a model or a generator to the catalog. It goes to a small service that opens a pull request in the catalog's
/// repository; its file is checked there. A model is then published by itself in a few minutes, a generator when the
/// owner has read it. Sent are the model's file with its materials (or the script and an example of what it makes) and
/// what the player typed, nothing else.
/// </summary>
internal static partial class Catalog
{
    public const string DefaultUploadUrl = "https://autochisel2-catalog.autochisel.workers.dev/";

    /// <summary>The service's limit.</summary>
    internal const int MaxSentBytes = 2 << 20;

    // Limits of the catalog's own check (tools/build.mjs): a model over them would be refused later, unseen by the player.
    private const int MaxSentCells = 2_000_000;

    private const int MaxSentSide = 16384;

    private const long MaxSentRaw = 256L << 20;

    private const long MaxVoxToConvert = 64L << 20;

    /// <summary>Sends the model in <paramref name="file"/>; <paramref name="extras"/> are its materials. Returns its id in the catalog.</summary>
    public static async Task<string> Publish(string file, ModelExtras extras, CatalogOffer offer, CancellationToken cancel)
    {
        return await Send("models", offer, null, PrepareModel(file, extras, TooLarge), cancel).ConfigureAwait(false);
    }

    /// <summary>Limit of the catalog for a script.</summary>
    private const int MaxSentScript = 256 << 10;

    /// <summary>Why this script can't be sent, or null. Compiles it: not for the main thread.</summary>
    internal static Func<string> ScriptProblem(byte[] script)
    {
        if (script.Length > MaxSentScript)
        {
            return Lang.Live("The script is too large for the catalog: it may be up to {0} KB.", "Скрипт слишком большой для каталога: он может быть до {0} КБ.", MaxSentScript >> 10);
        }
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(script).TrimStart('\uFEFF');
        }
        catch (ArgumentException)
        {
            return Lang.Live("The script is not saved as UTF-8.", "Скрипт сохранён не в UTF-8.");
        }
        // The catalog refuses characters that make a text look other than it is.
        int odd = text.ToList().FindIndex(c => (char.IsControl(c) && c is not ('\t' or '\r' or '\n')) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator);
        if (odd >= 0)
        {
            return Lang.Live("The script has an invisible character in line {0}.", "В скрипте есть невидимый символ, строка {0}.", 1 + text.Take(odd).Count(c => c == '\n'));
        }
        // "C:\Users\name": the player's name on this computer is not for everyone.
        System.Text.RegularExpressions.Match own = System.Text.RegularExpressions.Regex.Match(text, @"[A-Za-z]:[\\/]+Users[\\/]", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (own.Success)
        {
            return Lang.Live("The script names a folder of this computer in line {0}. Remove it first.", "В строке {0} скрипта указана папка этого компьютера. Сначала уберите её.", 1 + text.Take(own.Index).Count(c => c == '\n'));
        }
        return ScriptLoader.SharingProblem(script);
    }

    /// <summary>Sends the script in <paramref name="file"/> with a model it made (<paramref name="example"/>), which gives the picture.</summary>
    public static async Task<string> PublishGenerator(string file, Func<GeneratedShape> example, Func<MaterialMapping> materials, CatalogOffer offer, CancellationToken cancel)
    {
        if (!File.Exists(file))
        {
            throw new CatalogException(Lang.Live("The generator's script is gone.", "Скрипта генератора больше нет."));
        }
        byte[] script = File.ReadAllBytes(file);
        if (ScriptProblem(script) is Func<string> why)
        {
            throw new CatalogException(why);
        }
        GeneratedShape shape = example();
        if (shape == null || shape.IsEmpty)
        {
            throw new CatalogException(Lang.Live("The generator returned an empty result.", "Генератор ничего не выдал."));
        }
        Directory.CreateDirectory(CacheDir);
        string tmp = Path.Combine(CacheDir, "send." + Guid.NewGuid().ToString("N") + ModelFiles.CompactExt);
        try
        {
            CompactModelFile.Write(tmp, shape, shape.BlockAligned);
            byte[] model = PrepareModel(tmp, new ModelExtras { Current = materials() }, () => new CatalogException(Lang.Live("The example is too large for the catalog. Make the model smaller in the generator's settings and share again.", "Пример слишком большой для каталога. Уменьшите модель в настройках генератора и поделитесь снова.")));
            return await Send("generators", offer, script, model, cancel).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    private static async Task<string> Send(string where, CatalogOffer offer, byte[] script, byte[] model, CancellationToken cancel)
    {
        using MemoryStream ms = new MemoryStream();
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            byte[] json = offer.ToJson();
            w.Write(json.Length);
            w.Write(json);
            if (script != null)
            {
                w.Write(script.Length);
                w.Write(script);
            }
            w.Write(model);
        }
        byte[] body = ms.ToArray();

        Uri to = new Uri(Address(ModSettings.Instance.CatalogUploadUrl, DefaultUploadUrl), where);
        using CancellationTokenSource limited = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limited.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            using ByteArrayContent content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, to) { Content = content };
            using HttpResponseMessage res = await http.Value.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limited.Token).ConfigureAwait(false);
            using Stream s = await res.Content.ReadAsStreamAsync(limited.Token).ConfigureAwait(false);
            JObject said = null;
            try
            {
                said = JObject.Parse(Encoding.UTF8.GetString(await ReadAll(s, 1 << 16, limited.Token).ConfigureAwait(false)));
            }
            catch (Exception ex) when (ex is JsonException or CatalogException)
            {
            }
            if (res.IsSuccessStatusCode && said?["ok"]?.Type == JTokenType.Boolean && (bool)said["ok"])
            {
                return Text(said["id"], 64) ?? "";
            }
            throw Refused(Text(said?["error"], 20), Text(said?["field"], 20), (int)res.StatusCode, script != null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new CatalogException(Lang.Live("No connection to the catalog. Check the internet and try again.", "Нет связи с каталогом. Проверьте интернет и попробуйте ещё раз."), ex);
        }
    }

    private static CatalogException Refused(string error, string field, int status, bool generator)
    {
        return new CatalogException(error switch
        {
            "closed" or "full" => Lang.Live("The catalog takes nothing new now. Try again later.", "Каталог сейчас ничего не принимает. Попробуйте позже."),
            "busy" => Lang.Live("Too many in a row. Try again in a minute.", "Слишком много отправок подряд. Попробуйте через минуту."),
            "sent" when generator => Lang.Live("This generator has already been sent and waits for approval.", "Этот генератор уже отправлен и ждёт одобрения."),
            "sent" => Lang.Live("This model has already been sent and will be in the catalog soon.", "Эта модель уже отправлена и скоро появится в каталоге."),
            "there" when generator => Lang.Live("This generator is already in the catalog.", "Этот генератор уже есть в каталоге."),
            "there" => Lang.Live("This model is already in the catalog.", "Эта модель уже есть в каталоге."),
            "size" => TooLarge().Shown,
            "format" => Lang.Live("The catalog could not read the file.", "Каталог не смог прочитать файл."),
            "meta" => Lang.Live("The catalog did not accept this field: {0}.", "Каталог не принял поле: {0}.", field ?? "?"),
            "github" => Lang.Live("The catalog could not save it. Try again later.", "Каталог не смог это сохранить. Попробуйте позже."),
            _ => Lang.Live("The catalog did not take it ({0}). A newer version of the mod may be needed.", "Каталог это не принял ({0}). Возможно, нужна более новая версия мода.", error ?? status.ToString())
        });
    }

    private static CatalogException TooLarge()
    {
        return new CatalogException(Lang.Live("The model is too large for the catalog: its file may be up to {0} MB.", "Модель слишком большая для каталога: файл может быть до {0} МБ.", MaxSentBytes >> 20));
    }

    /// <summary>The bytes to send, made in a copy: the player's own file is not touched.</summary>
    private static byte[] PrepareModel(string file, ModelExtras extras, Func<CatalogException> tooLarge)
    {
        if (file == null || !File.Exists(file))
        {
            throw new CatalogException(Lang.Live("The model's file is gone.", "Файла модели больше нет."));
        }
        Directory.CreateDirectory(CacheDir);
        string tmp = Path.Combine(CacheDir, "send." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            if (!ModelFiles.IsCompactName(file))
            {
                if (new FileInfo(file).Length > MaxVoxToConvert)
                {
                    throw tooLarge();
                }
                ModelConvert.VoxToCompact(file, tmp);
            }
            else
            {
                if (ModelFiles.DataLength(file, new FileInfo(file).Length) > MaxSentBytes)
                {
                    throw tooLarge();
                }
                File.Copy(file, tmp);
                File.SetAttributes(tmp, FileAttributes.Normal);
                if (CompactModelFile.ReadInfo(tmp).Note is not ("" or "shape" or "vox"))
                {
                    // A free text of an unknown origin is not for everyone.
                    SourceVoxels src = CompactModelFile.Read(tmp, out CompactModelFile.Info was);
                    CompactModelFile.Write(tmp, src, was.Palette, was.BlockAligned);
                }
            }
            CompactModelFile.WriteExtras(tmp, extras);
            CompactModelFile.Info info = CompactModelFile.ReadInfo(tmp);
            long side = Math.Max((long)info.MaxX - info.MinX, Math.Max((long)info.MaxY - info.MinY, (long)info.MaxZ - info.MinZ)) + 1;
            if (info.FileSize > MaxSentBytes || info.CellCount > MaxSentCells || side > MaxSentSide || info.Groups.Sum(g => (long)g.RawSize) > MaxSentRaw)
            {
                throw tooLarge();
            }
            return File.ReadAllBytes(tmp);
        }
        catch (InvalidDataException ex)
        {
            throw new CatalogException(Lang.Live("The model's file is damaged.", "Файл модели повреждён."), ex);
        }
        finally
        {
            try
            {
                File.Delete(tmp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
