using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkiaSharp;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>One model or generator of the online catalog, as its list describes it.</summary>
internal sealed class CatalogEntry
{
    public string Id;

    /// <summary>A generator: the size and voxels are of its example, the file is the script.</summary>
    public bool IsGenerator;

    public string NameEn, NameRu;

    public string DescriptionEn, DescriptionRu;

    public string Author;

    public string[] Tags;

    /// <summary>Day it was added, "2026-12-23".</summary>
    public string Added;

    public int SizeX, SizeY, SizeZ;

    public long Voxels;

    /// <summary>How many of its colours come with a block.</summary>
    public int Materials;

    public long Bytes;

    public string Sha256;

    public string PreviewSha256;

    public string Name => Lang.L(NameEn, NameRu);

    public string Description => Lang.L(DescriptionEn, DescriptionRu);

    /// <summary>Every word of <paramref name="words"/> is somewhere in the names, author, tags or description (either language).</summary>
    public bool Matches(string[] words)
    {
        foreach (string w in words)
        {
            if (!Has(NameEn, w) && !Has(NameRu, w) && !Has(Author, w) && !Tags.Any(t => Has(t, w)) && !Has(DescriptionEn, w) && !Has(DescriptionRu, w))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Has(string text, string word) => text != null && text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>A failure with a text for the player, worded when it is shown.</summary>
internal sealed class CatalogException : Exception
{
    public readonly Func<string> Shown;

    public CatalogException(Func<string> shown, Exception inner = null)
        : base(shown(), inner)
    {
        Shown = shown;
    }
}

/// <summary>
/// The online catalog of models and generators: a static site (GitHub Pages) with index.json, models/&lt;id&gt;.chisel,
/// generators/&lt;id&gt;.cs and previews/&lt;id&gt;.png. Nothing is asked from the network until the player opens the catalog. Files are
/// taken only when they match the size and SHA-256 of the list, and addresses are made from the model's id, never
/// taken from the list. Everything here may run on any thread.
/// </summary>
internal static partial class Catalog
{
    public const string DefaultUrl = "https://hukk0.github.io/AutoChisel2-Catalog/";

    /// <summary>Subfolder of the models folder downloaded models go to.</summary>
    public const string Folder = "Catalog";

    /// <summary>Version of index.json this mod reads.</summary>
    private const int Format = 1;

    private const int MaxIndexBytes = 16 << 20;

    private const int MaxPreviewBytes = 1 << 20;

    private const int MaxPreviewSide = 1024;

    private const long MaxModelBytes = 32L << 20;

    private const long MaxScriptBytes = 1L << 20;

    private static readonly Regex IdPattern = new Regex("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant);

    private static readonly Regex ShaPattern = new Regex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);

    private static readonly Lazy<HttpClient> http = new Lazy<HttpClient>(() =>
    {
        HttpClient c = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer = 6,
            MaxAutomaticRedirections = 3,
            UseCookies = false
        });
        c.Timeout = Timeout.InfiniteTimeSpan;
        c.DefaultRequestHeaders.UserAgent.ParseAdd("AutoChisel2");
        return c;
    });

    private static string CacheDir => Path.Combine(ModPaths.Root, "cache", "catalog");

    // ---------------------------------------------------------------- running

    /// <summary>Runs a request off the game's threads and the mod's workers (it mostly waits) and hands the result to the main thread.</summary>
    public static void Run<T>(ICoreClientAPI capi, Func<Task<T>> work, Action<T> done, Action<Func<string>> failed)
    {
        Task.Run(async delegate
        {
            try
            {
                T result = await work().ConfigureAwait(false);
                BackgroundWork.Post(capi, () => done(result));
            }
            catch (OperationCanceledException)
            {
                BackgroundWork.Post(capi, () => failed(null));
            }
            catch (Exception ex)
            {
                capi.Logger.Warning("[AutoChisel] Catalog: " + ex.Message + (ex.InnerException != null ? " (" + ex.InnerException.Message + ")" : ""));
                Func<string> shown = (ex as CatalogException)?.Shown ?? Lang.Live("Something went wrong: {0}", "Что-то пошло не так: {0}", ex.Message);
                BackgroundWork.Post(capi, () => failed(shown));
            }
        });
    }

    // ---------------------------------------------------------------- list

    public static async Task<List<CatalogEntry>> LoadIndex(CancellationToken cancel)
    {
        byte[] data = await Get("index.json", MaxIndexBytes, cancel).ConfigureAwait(false);
        List<CatalogEntry> list = ParseIndex(System.Text.Encoding.UTF8.GetString(data));
        ForgetOldPreviews(list);
        return list;
    }

    /// <summary>Reads the list; an entry that makes no sense is left out, a list that makes no sense throws.</summary>
    internal static List<CatalogEntry> ParseIndex(string json)
    {
        JObject root;
        try
        {
            using JsonTextReader r = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            root = JObject.Load(r);
        }
        catch (JsonException ex)
        {
            throw new CatalogException(Lang.Live("The catalog's list is damaged.", "Список каталога повреждён."), ex);
        }
        if (root["format"]?.Type != JTokenType.Integer || root["models"] is not JArray models)
        {
            throw new CatalogException(Lang.Live("The catalog's list is damaged.", "Список каталога повреждён."));
        }
        if ((long)root["format"] > Format)
        {
            throw new CatalogException(Lang.Live("The catalog needs a newer version of the mod.", "Каталогу нужна более новая версия мода."));
        }
        List<CatalogEntry> list = new List<CatalogEntry>();
        HashSet<string> ids = new HashSet<string>();
        void Read(JArray from, bool generators)
        {
            foreach (JToken t in from)
            {
                CatalogEntry e = null;
                try
                {
                    e = (t is JObject o) ? ParseEntry(o, generators) : null;
                }
                catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException or InvalidCastException)
                {
                }
                if (e != null && ids.Add(e.Id))
                {
                    list.Add(e);
                }
            }
        }
        Read(models, generators: false);
        if (root["generators"] is JArray scripts)
        {
            Read(scripts, generators: true);
        }
        // Newest first.
        return list.OrderByDescending(e => e.Added, StringComparer.Ordinal).ToList();
    }

    private static CatalogEntry ParseEntry(JObject o, bool generator)
    {
        CatalogEntry e = new CatalogEntry
        {
            IsGenerator = generator,
            Id = Text(o["id"], 64),
            Author = Text(o["author"], 40) ?? "",
            Added = Text(o["added"], 10) ?? "",
            Voxels = (long?)o["voxels"] ?? 0,
            Materials = (int?)o["materials"] ?? 0,
            Bytes = (long?)o["bytes"] ?? 0,
            Sha256 = Text(o["sha256"], 64),
            PreviewSha256 = Text(o["preview"], 64),
            Tags = (o["tags"] as JArray)?.Take(8).Select(t => Text(t, 24)).Where(t => t != null).ToArray() ?? Array.Empty<string>()
        };
        (e.NameEn, e.NameRu) = Both(o["name"], 60);
        (e.DescriptionEn, e.DescriptionRu) = Both(o["description"], 300);
        if (e.Id == null || !IdPattern.IsMatch(e.Id) || e.NameEn == null || e.Sha256 == null || !ShaPattern.IsMatch(e.Sha256) || e.Bytes <= 0 || e.Bytes > (generator ? MaxScriptBytes : MaxModelBytes))
        {
            return null;
        }
        if (e.PreviewSha256 != null && !ShaPattern.IsMatch(e.PreviewSha256))
        {
            e.PreviewSha256 = null;
        }
        if (o["size"] is JArray { Count: 3 } s)
        {
            (e.SizeX, e.SizeY, e.SizeZ) = ((int)s[0], (int)s[1], (int)s[2]);
        }
        return e;
    }

    private static (string en, string ru) Both(JToken t, int max)
    {
        if (t is JObject o)
        {
            string en = Text(o["en"], max), ru = Text(o["ru"], max);
            return (en ?? ru, ru);
        }
        return (Text(t, max), null);
    }

    /// <summary>One line of plain text, or null.</summary>
    private static string Text(JToken t, int max)
    {
        if (t?.Type != JTokenType.String)
        {
            return null;
        }
        string s = new string(((string)t).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
        return (s.Length == 0) ? null : (s.Length > max) ? s.Substring(0, max) : s;
    }

    // ---------------------------------------------------------------- pictures

    /// <summary>A decoded preview: premultiplied BGRA, as a Cairo ARGB32 surface keeps it. Plain memory: nothing to dispose.</summary>
    public sealed class Picture
    {
        public int Width, Height;

        public byte[] Pixels;
    }

    private static string PreviewPath(CatalogEntry e) => Path.Combine(CacheDir, e.Id + "-" + e.PreviewSha256.Substring(0, 16) + ".png");

    /// <summary>The model's preview, from the disk when it was shown before. Null when it has none.</summary>
    public static async Task<Picture> LoadPreview(CatalogEntry e, CancellationToken cancel)
    {
        if (e.PreviewSha256 == null)
        {
            return null;
        }
        string path = PreviewPath(e);
        byte[] png = null;
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length <= MaxPreviewBytes)
            {
                png = File.ReadAllBytes(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        if (png == null || Sha(png) != e.PreviewSha256)
        {
            png = await Get("previews/" + e.Id + ".png?v=" + e.PreviewSha256.Substring(0, 8), MaxPreviewBytes, cancel).ConfigureAwait(false);
            if (Sha(png) != e.PreviewSha256)
            {
                throw Changed();
            }
            try
            {
                Directory.CreateDirectory(CacheDir);
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, png);
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Only the copy on the disk is missing.
            }
        }
        return Decode(png);
    }

    internal static Picture Decode(byte[] png)
    {
        using MemoryStream ms = new MemoryStream(png);
        using SKCodec codec = SKCodec.Create(ms);
        if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0 || codec.Info.Width > MaxPreviewSide || codec.Info.Height > MaxPreviewSide)
        {
            throw new CatalogException(Lang.Live("The picture is damaged.", "Картинка повреждена."));
        }
        SKImageInfo info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        Picture p = new Picture { Width = info.Width, Height = info.Height };
        using SKBitmap bmp = new SKBitmap(info);
        if (codec.GetPixels(info, bmp.GetPixels()) != SKCodecResult.Success)
        {
            throw new CatalogException(Lang.Live("The picture is damaged.", "Картинка повреждена."));
        }
        p.Pixels = bmp.Bytes;
        return p;
    }

    /// <summary>Pictures of models that are gone or drawn anew, and files a crash left behind.</summary>
    private static void ForgetOldPreviews(List<CatalogEntry> list)
    {
        try
        {
            if (!Directory.Exists(CacheDir))
            {
                return;
            }
            HashSet<string> keep = new HashSet<string>(list.Where(e => e.PreviewSha256 != null).Select(e => Path.GetFileName(PreviewPath(e))), StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(CacheDir))
            {
                bool old = File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-1);
                if (old && !keep.Contains(Path.GetFileName(file)))
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // ---------------------------------------------------------------- models

    /// <summary>
    /// Downloads the model into the Catalog subfolder of the models folder; returns its model name. The file is
    /// checked first and appears there only whole.
    /// </summary>
    public static async Task<string> Download(CatalogEntry e, CancellationToken cancel)
    {
        byte[] data = await Get("models/" + e.Id + ".chisel?v=" + e.Sha256.Substring(0, 8), e.Bytes, cancel).ConfigureAwait(false);
        if (data.Length != e.Bytes || Sha(data) != e.Sha256)
        {
            throw Changed();
        }
        Directory.CreateDirectory(CacheDir);
        string tmp = Path.Combine(CacheDir, e.Id + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(tmp, data);
            CompactModelFile.ReadInfo(tmp);
            // The model remembers where it came from, whatever it is renamed to.
            ModelExtras extras = CompactModelFile.ReadExtras(tmp) ?? new ModelExtras();
            extras.CatalogId = e.Id;
            CompactModelFile.WriteExtras(tmp, extras);
            Directory.CreateDirectory(Path.Combine(ModPaths.Models, Folder));
            string name = ModelFiles.UniqueName(Path.Combine(Folder, FileNameFor(e)));
            File.Move(tmp, ModelFiles.CompactPath(name));
            return name;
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

    /// <summary>Where the generator is on this computer once it was downloaded.</summary>
    public static string ScriptPath(string id) => Path.Combine(ModPaths.CatalogScripts, "catalog-" + id + ".cs");

    /// <summary>Downloads the generator into its own folder. It is compiled and checked first, and again whenever it is loaded.</summary>
    public static async Task<string> DownloadGenerator(CatalogEntry e, CancellationToken cancel)
    {
        byte[] script = await Get("generators/" + e.Id + ".cs?v=" + e.Sha256.Substring(0, 8), e.Bytes, cancel).ConfigureAwait(false);
        if (script.Length != e.Bytes || Sha(script) != e.Sha256)
        {
            throw Changed();
        }
        if (ScriptLoader.SharingProblem(script) is Func<string> why)
        {
            throw new CatalogException(Lang.Concat(Lang.Live("The generator was not taken. ", "Генератор не принят. "), why));
        }
        string path = ScriptPath(e.Id);
        Directory.CreateDirectory(ModPaths.CatalogScripts);
        // Not *.cs until it is whole: the folder may be read at any time.
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, script);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            File.Delete(tmp);
        }
        return path;
    }

    /// <summary>The model's shown name as a file name; its id when that can't be one.</summary>
    internal static string FileNameFor(CatalogEntry e)
    {
        char[] bad = Path.GetInvalidFileNameChars();
        string s = new string((e.Name ?? "").Select(c => (Array.IndexOf(bad, c) >= 0) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        // Windows keeps a few names for devices, with any extension.
        string stem = s.Split('.')[0].Trim();
        bool device = Regex.IsMatch(stem, "^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return (s.Length == 0 || s.Trim('_', '.', ' ').Length == 0 || device) ? "model-" + e.Id : s;
    }

    // ---------------------------------------------------------------- network

    private static CatalogException Changed()
    {
        return new CatalogException(Lang.Live("The file does not match the list. The catalog may have just been updated: refresh it in a few minutes.", "Файл не совпадает со списком. Возможно, каталог только что обновился: обновите его через несколько минут."));
    }

    private static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>One file of the catalog, at most <paramref name="limit"/> bytes. A folder on this computer works as a catalog too (to try one out before it is published).</summary>
    private static async Task<byte[]> Get(string rel, long limit, CancellationToken cancel)
    {
        string url = ModSettings.Instance.CatalogUrl;
        url = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url.Trim();
        if (Path.IsPathFullyQualified(url) && Directory.Exists(url))
        {
            string file = Path.Combine(url, rel.Split('?')[0].Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file))
            {
                throw NotThere();
            }
            using FileStream fs = File.OpenRead(file);
            return await ReadAll(fs, limit, cancel).ConfigureAwait(false);
        }
        Uri root = Address(url, DefaultUrl);
        using CancellationTokenSource limited = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limited.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            using HttpResponseMessage res = await http.Value.GetAsync(new Uri(root, rel), HttpCompletionOption.ResponseHeadersRead, limited.Token).ConfigureAwait(false);
            if (res.StatusCode == HttpStatusCode.NotFound)
            {
                throw NotThere();
            }
            if (!res.IsSuccessStatusCode)
            {
                throw new CatalogException(Lang.Live("The catalog does not answer now ({0}). Try again later.", "Каталог сейчас не отвечает ({0}). Попробуйте позже.", (int)res.StatusCode));
            }
            using Stream body = await res.Content.ReadAsStreamAsync(limited.Token).ConfigureAwait(false);
            return await ReadAll(body, limit, limited.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new CatalogException(Lang.Live("No connection to the catalog. Check the internet and try again.", "Нет связи с каталогом. Проверьте интернет и попробуйте ещё раз."), ex);
        }
    }

    /// <summary>The address from the settings, or the mod's own. Only https; plain http just to this computer.</summary>
    private static Uri Address(string url, string own)
    {
        url = string.IsNullOrWhiteSpace(url) ? own : url.Trim();
        if (!Uri.TryCreate(url.EndsWith('/') ? url : url + "/", UriKind.Absolute, out Uri root) || !(root.Scheme == Uri.UriSchemeHttps || (root.Scheme == Uri.UriSchemeHttp && root.IsLoopback)))
        {
            throw new CatalogException(Lang.Live("The catalog's address in settings.json is not an https address.", "Адрес каталога в settings.json — не https-адрес."));
        }
        return root;
    }

    private static CatalogException NotThere()
    {
        return new CatalogException(Lang.Live("The catalog is not there. It may be moving or not open yet.", "Каталог не найден. Возможно, он переезжает или ещё не открыт."));
    }

    private static async Task<byte[]> ReadAll(Stream from, long limit, CancellationToken cancel)
    {
        using MemoryStream ms = new MemoryStream();
        byte[] part = new byte[65536];
        int n;
        while ((n = await from.ReadAsync(part, cancel).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > limit)
            {
                // Longer than the list says: not the file that was asked for.
                throw Changed();
            }
            ms.Write(part, 0, n);
        }
        return ms.ToArray();
    }
}
