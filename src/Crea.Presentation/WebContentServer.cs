using System.Text;
using Crea.Net;
using Crea.Rendering;

namespace Crea.Presentation;

/// <summary>An answer to a web view's request for one of Crea's own addresses.</summary>
/// <param name="Status">The HTTP status (200 or 404).</param>
/// <param name="MimeType">The content type.</param>
/// <param name="Data">The body.</param>
public sealed record WebResponse(int Status, string MimeType, byte[] Data)
{
    /// <summary>Nothing there.</summary>
    public static WebResponse NotFound { get; } = new(404, "text/plain", []);
}

/// <summary>
/// What the web views' own schemes serve (liferea's liferea:// and gopher:// scheme handlers):
/// <c>crea://app/</c> assets (stylesheet, script, user files), <c>crea://page/</c> pages Crea
/// rendered (so they run with the <c>crea:</c> origin their policy allows), and <c>gopher://</c>
/// resources fetched through the update queue, rendered as pages or served as media. Thread safe:
/// web engines ask from their own threads.
/// </summary>
public sealed class WebContentServer
{
    /// <summary>Where rendered pages are served.</summary>
    public const string PageBaseUrl = "crea://page/";

    /// <summary>How many rendered pages stay available (the shown ones and a few behind them for Back).</summary>
    public const int KeptPages = 32;

    private const string HtmlType = "text/html; charset=utf-8";

    private readonly RenderingAssets _assets;
    private readonly UpdateQueue _queue;
    private readonly Func<PageOptions> _options;
    private readonly Lock _gate = new();
    private readonly Dictionary<long, RenderedPage> _pages = [];
    private readonly Queue<long> _order = new();
    private long _next;

    /// <summary>Creates the server.</summary>
    /// <param name="assets">Stylesheet, script and user files.</param>
    /// <param name="queue">Fetches gopher resources.</param>
    /// <param name="options">The current theme (gopher pages).</param>
    public WebContentServer(RenderingAssets assets, UpdateQueue queue, Func<PageOptions> options)
    {
        _assets = assets ?? throw new ArgumentNullException(nameof(assets));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Makes a rendered page available and returns its address.</summary>
    /// <param name="page">The page.</param>
    /// <returns>The <c>crea://page/</c> address.</returns>
    public string Publish(RenderedPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        lock (_gate)
        {
            long id = ++_next;
            _pages[id] = page;
            _order.Enqueue(id);
            while (_order.Count > KeptPages)
            {
                _pages.Remove(_order.Dequeue());
            }

            return PageBaseUrl + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Whether a web view asks this server for an address (rather than the network).</summary>
    /// <param name="url">The address.</param>
    /// <returns>True for <c>crea:</c> and <c>gopher:</c>.</returns>
    public static bool Serves(string url) =>
        url is not null && (url.StartsWith(RenderingAssets.Scheme + ":", StringComparison.OrdinalIgnoreCase) || url.StartsWith("gopher:", StringComparison.OrdinalIgnoreCase));

    /// <summary>Answers a request.</summary>
    /// <param name="url">The address.</param>
    /// <param name="cancellationToken">Abandons a gopher fetch.</param>
    /// <returns>The answer; <see cref="WebResponse.NotFound"/> for anything unknown.</returns>
    public async Task<WebResponse> GetAsync(string url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.StartsWith(RenderingAssets.BaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            string path = "/" + Uri.UnescapeDataString(StripQuery(url[RenderingAssets.BaseUrl.Length..]));
            return _assets.Get(path) is PageAsset asset ? new WebResponse(200, asset.MimeType, asset.Data) : WebResponse.NotFound;
        }

        if (url.StartsWith(PageBaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(StripQuery(url[PageBaseUrl.Length..]).TrimEnd('/'), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long id) && Page(id) is RenderedPage page
                ? new WebResponse(200, HtmlType, Encoding.UTF8.GetBytes(page.Html))
                : WebResponse.NotFound;
        }

        if (url.StartsWith("gopher://", StringComparison.OrdinalIgnoreCase))
        {
            return await GopherAsync(StripFragment(url), cancellationToken).ConfigureAwait(false);
        }

        return WebResponse.NotFound;
    }

    /// <summary>
    /// The content type of media bytes, from their first bytes (liferea guessed it with
    /// g_content_type_guess); unknown bytes are <c>application/octet-stream</c>.
    /// </summary>
    /// <param name="data">The bytes.</param>
    /// <returns>The content type.</returns>
    public static string SniffMediaType(ReadOnlySpan<byte> data)
    {
        static bool Starts(ReadOnlySpan<byte> data, ReadOnlySpan<byte> prefix, int offset = 0) =>
            data.Length >= offset + prefix.Length && data.Slice(offset, prefix.Length).SequenceEqual(prefix);

        if (Starts(data, [0x89, (byte)'P', (byte)'N', (byte)'G']))
        {
            return "image/png";
        }

        if (Starts(data, "GIF8"u8))
        {
            return "image/gif";
        }

        if (Starts(data, [0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (Starts(data, "RIFF"u8) && Starts(data, "WEBP"u8, 8))
        {
            return "image/webp";
        }

        if (Starts(data, "RIFF"u8) && Starts(data, "WAVE"u8, 8))
        {
            return "audio/wav";
        }

        if (Starts(data, "BM"u8))
        {
            return "image/bmp";
        }

        if (Starts(data, "OggS"u8))
        {
            return "audio/ogg";
        }

        if (Starts(data, "fLaC"u8))
        {
            return "audio/flac";
        }

        if (Starts(data, "ID3"u8) || Starts(data, [0xFF, 0xFB]) || Starts(data, [0xFF, 0xF3]) || Starts(data, [0xFF, 0xF2]))
        {
            return "audio/mpeg";
        }

        if (Starts(data, "ftyp"u8, 4))
        {
            return "video/mp4";
        }

        if (Starts(data, [0x1A, 0x45, 0xDF, 0xA3]))
        {
            return "video/webm";
        }

        return "application/octet-stream";
    }

    private static string StripQuery(string path)
    {
        int end = path.IndexOfAny(['?', '#']);
        return end < 0 ? path : path[..end];
    }

    private static string StripFragment(string url)
    {
        int end = url.IndexOf('#', StringComparison.Ordinal);
        return end < 0 ? url : url[..end];
    }

    private RenderedPage? Page(long id)
    {
        lock (_gate)
        {
            return _pages.GetValueOrDefault(id);
        }
    }

    private async Task<WebResponse> GopherAsync(string url, CancellationToken cancellationToken)
    {
        UpdateResult result;
        try
        {
            result = await _queue.SubmitAsync(this, new UpdateRequest(url), UpdateFlags.PriorityHigh | UpdateFlags.NoFeed, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return WebResponse.NotFound;
        }

        if (result.Data is not { Length: > 0 } data)
        {
            return WebResponse.NotFound;
        }

        char type = GopherPage.ItemType(url);
        if (GopherPage.IsMedia(type))
        {
            return new WebResponse(200, SniffMediaType(data), data);
        }

        return new WebResponse(200, HtmlType, Encoding.UTF8.GetBytes(GopherPage.Render(url, data, _options()).Html));
    }
}
