namespace Crea.Net;

/// <summary>How a request is treated (liferea's updateFlags).</summary>
[Flags]
public enum UpdateFlags
{
    /// <summary>A normal background update.</summary>
    None = 0,

    /// <summary>The feed's title should be reset from the feed (new subscriptions, discovered feeds).</summary>
    ResetTitle = 1 << 0,

    /// <summary>The user asked for this update: it is queued first and overrides "never update".</summary>
    PriorityHigh = 1 << 1,

    /// <summary>Not a feed (favicons, blogrolls): not counted in the "Updating (n / m)" status.</summary>
    NoFeed = 1 << 2,

    /// <summary>A node source updates only its subscription list, not each feed in it (liferea's NODE_SOURCE_UPDATE_ONLY_LIST).</summary>
    OnlyList = 1 << 16,
}

/// <summary>
/// What to fetch (liferea's UpdateRequest). <see cref="Source"/> is an http(s) URL, a local file
/// (<c>file://</c> or an absolute path), a <c>gopher://</c> URL, or a command prefixed with '|'.
/// </summary>
/// <param name="Source">Where to fetch from.</param>
public sealed record UpdateRequest(string Source)
{
    /// <summary>The HTTP method.</summary>
    public string Method { get; init; } = "GET";

    /// <summary>
    /// Whether the source may be a command or a local file. False for subscriptions an online
    /// account or a remote OPML list created: their addresses come from a server and must stay web
    /// addresses.
    /// </summary>
    public bool AllowLocalSources { get; init; } = true;

    /// <summary>A request body (node source APIs), or null.</summary>
    public string? PostData { get; init; }

    /// <summary>The body's content type; form encoding by default.</summary>
    public string? ContentType { get; init; }

    /// <summary>A complete Authorization header value (node source APIs), or null.</summary>
    public string? AuthValue { get; init; }

    /// <summary>The HTTP authentication user, used when the server asks (Basic).</summary>
    public string? Username { get; init; }

    /// <summary>The HTTP authentication password.</summary>
    public string? Password { get; init; }

    /// <summary>Bypass the proxy for this request.</summary>
    public bool DontUseProxy { get; init; }

    /// <summary>A post-filter: an XSLT file (".xsl") or a command reading the data on standard input.</summary>
    public string? FilterCommand { get; init; }

    /// <summary>Whether a '|' command source may run (only for the user's own subscriptions).</summary>
    public bool AllowCommands { get; init; }

    /// <summary>Last-Modified from the previous download, for a conditional request.</summary>
    public string? LastModified { get; init; }

    /// <summary>ETag from the previous download, for a conditional request.</summary>
    public string? ETag { get; init; }

    /// <summary>A Cookie header for this feed; replaces the session cookies.</summary>
    public string? Cookies { get; init; }
}

/// <summary>What a fetch produced (liferea's UpdateResult).</summary>
public sealed record UpdateResult
{
    /// <summary>Where the data finally came from (after redirects).</summary>
    public required string Source { get; init; }

    /// <summary>The HTTP status; 200 for successful files and commands; 0 when nothing could be fetched.</summary>
    public int HttpStatus { get; init; }

    /// <summary>The downloaded bytes, or null.</summary>
    public byte[]? Data { get; init; }

    /// <summary>The response's content type, or null.</summary>
    public string? ContentType { get; init; }

    /// <summary>Why the post-filter failed, or null.</summary>
    public string? FilterErrors { get; init; }

    /// <summary>Why the fetch failed, or null.</summary>
    public string? UpdateError { get; init; }

    /// <summary>The Last-Modified to send next time.</summary>
    public string? LastModified { get; init; }

    /// <summary>The ETag to send next time.</summary>
    public string? ETag { get; init; }

    /// <summary>The minimum update interval the server asked for (Cache-Control max-age minus Age), in minutes; 0 if none.</summary>
    public int MaxAgeMinutes { get; init; }

    /// <summary>The new URL when the source moved permanently (HTTP 301/308), or null.</summary>
    public string? PermanentRedirect { get; init; }
}

/// <summary>Proxy use (liferea's proxy-detect-mode; manual mode is treated as automatic, as in liferea).</summary>
public enum ProxyMode
{
    /// <summary>Use the system proxy settings.</summary>
    Automatic = 0,

    /// <summary>Never use a proxy.</summary>
    None = 1,

    /// <summary>Liferea's removed manual mode; behaves as <see cref="Automatic"/>.</summary>
    Manual = 2,
}

/// <summary>Preferences the network layer reads on every request; the app keeps them in sync with the settings.</summary>
public sealed class NetworkPreferences
{
    private volatile bool _doNotTrack;
    private volatile bool _doNotSell;
    private volatile int _proxyMode;

    /// <summary>Send "DNT: 1".</summary>
    public bool DoNotTrack { get => _doNotTrack; set => _doNotTrack = value; }

    /// <summary>Send "Sec-GPC: 1" (liferea sent it for Do Not Track instead).</summary>
    public bool DoNotSell { get => _doNotSell; set => _doNotSell = value; }

    /// <summary>Whether requests go through the system proxy.</summary>
    public ProxyMode ProxyMode { get => (ProxyMode)_proxyMode; set => _proxyMode = (int)value; }
}

/// <summary>Update preferences the subscription updater reads on every decision; the app keeps them in sync with the settings.</summary>
public sealed class UpdatePreferences
{
    private volatile int _defaultUpdateInterval;

    /// <summary>The <c>default-update-interval</c> setting in minutes; 0 or less turns automatic updates off for subscriptions using the default.</summary>
    public int DefaultUpdateInterval { get => _defaultUpdateInterval; set => _defaultUpdateInterval = value; }
}

/// <summary>Fetches one request (strategy; <see cref="Fetching.SourceFetcher"/> dispatches by source kind).</summary>
public interface IUpdateFetcher
{
    /// <summary>Fetches <paramref name="request"/>. Never throws for network, file or command failures: they are reported in the result.</summary>
    /// <param name="request">What to fetch.</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>The result.</returns>
    Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Whether fetching <paramref name="request"/> mostly waits on the network rather than keeping a
    /// worker busy (a download, not a command or a file). <see cref="UpdateQueue"/> runs such requests
    /// many at a time instead of one per <c>max-update-threads</c> worker, as liferea's workers only
    /// started a download and moved on. Requests it is unsure of are not network-bound.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>True for a download that only waits on the network.</returns>
    bool WaitsOnNetwork(UpdateRequest request) => false;
}
