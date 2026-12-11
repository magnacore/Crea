using Crea.Core.Text;

namespace Crea.Core.Model;

/// <summary>Special values of <see cref="Subscription.UpdateInterval"/> (minutes otherwise).</summary>
public static class UpdateInterval
{
    /// <summary>Use the global default update interval.</summary>
    public const int UseDefault = -1;

    /// <summary>Never update automatically; only on request.</summary>
    public const int Never = -2;
}

/// <summary>Special values of <see cref="Subscription.CacheLimit"/> (an item count otherwise).</summary>
public static class CacheLimit
{
    /// <summary>Keep no items beyond the current feed contents.</summary>
    public const int Disabled = 0;

    /// <summary>Use the global default item limit.</summary>
    public const int Default = -1;

    /// <summary>Keep every item.</summary>
    public const int Unlimited = -2;

    /// <summary>
    /// How many items a node keeps after a merge (liferea's subscription_get_max_item_count).
    /// <see cref="Disabled"/> keeps only what the feed currently contains; liferea treated it as
    /// <see cref="Unlimited"/> (see docs/divergences.md). Flagged items are kept beyond the limit.
    /// </summary>
    /// <param name="cacheLimit">The subscription's cache limit.</param>
    /// <param name="defaultMaxItems">The <c>maxitemcount</c> setting.</param>
    /// <param name="incomingCount">How many items the feed currently contains.</param>
    /// <returns>The item limit; <see cref="int.MaxValue"/> for no limit.</returns>
    public static int MaxItems(int cacheLimit, int defaultMaxItems, int incomingCount) => cacheLimit switch
    {
        Default => Math.Max(0, defaultMaxItems),
        Disabled => incomingCount,
        Unlimited => int.MaxValue,
        _ => cacheLimit > 0 ? cacheLimit : int.MaxValue,
    };
}

/// <summary>How a subscription is downloaded (liferea's updateOptions).</summary>
public sealed class UpdateOptions
{
    /// <summary>The HTTP authentication user name.</summary>
    public string? Username { get; set; }

    /// <summary>The HTTP authentication password.</summary>
    public string? Password { get; set; }

    /// <summary>Whether to bypass the proxy.</summary>
    public bool DontUseProxy { get; set; }
}

/// <summary>What the last downloads left behind for the next one (liferea's updateState).</summary>
public sealed class UpdateState
{
    /// <summary>The Last-Modified value the server sent.</summary>
    public string? LastModified { get; set; }

    /// <summary>The ETag the server sent.</summary>
    public string? ETag { get; set; }

    /// <summary>Cookies to send with the next request.</summary>
    public string? Cookies { get; set; }

    /// <summary>When the subscription was last downloaded.</summary>
    public DateTimeOffset? LastPoll { get; set; }

    /// <summary>When the favicon was last downloaded.</summary>
    public DateTimeOffset? LastFaviconPoll { get; set; }

    /// <summary>The minimum update interval the server asked for (Cache-Control max-age), in minutes.</summary>
    public int MaxAgeMinutes { get; set; }

    /// <summary>The feed's syn:updateFrequency.</summary>
    public int SynFrequency { get; set; }

    /// <summary>The feed's syn:updatePeriod, in minutes.</summary>
    public int SynPeriod { get; set; }

    /// <summary>The feed's RSS ttl, in minutes.</summary>
    public int Ttl { get; set; }

    /// <summary>
    /// The shortest update interval the feed or server allows, in minutes, or -1 when none is
    /// known (liferea's update_state_get_min_interval): the largest of the Cache-Control max-age,
    /// the RSS ttl and the syndication interval. The syndication interval is the period divided by
    /// the frequency (updateFrequency counts updates per updatePeriod); liferea multiplied them,
    /// see docs/divergences.md.
    /// </summary>
    public int MinIntervalMinutes
    {
        get
        {
            int interval = -1;
            if (MaxAgeMinutes > 0)
            {
                interval = MaxAgeMinutes;
            }

            if (Ttl > 0 && Ttl > interval)
            {
                interval = Ttl;
            }

            int syndication = SynFrequency > 0 && SynPeriod > 0 ? SynPeriod / SynFrequency : 0;
            if (syndication > 0 && syndication > interval)
            {
                interval = syndication;
            }

            return interval;
        }
    }
}

/// <summary>Why the last update of a subscription failed (liferea's fetchError).</summary>
[Flags]
public enum FetchError
{
    /// <summary>The last update succeeded.</summary>
    None = 0,

    /// <summary>The server asked for credentials (HTTP 401).</summary>
    Auth = 1 << 0,

    /// <summary>The download failed: network, HTTP error, filter or command failure.</summary>
    Net = 1 << 1,

    /// <summary>An HTML page without a discoverable feed.</summary>
    Discover = 1 << 2,

    /// <summary>The data could not be parsed as a feed (liferea's FETCH_ERROR_XML).</summary>
    Parse = 1 << 3,
}

/// <summary>
/// Where a feed or node source comes from and how it is updated (liferea's subscription). A source
/// is a URL, a local file path, or a command prefixed with '|'.
/// </summary>
public sealed class Subscription
{
    private const string FeedProtocolPrefix = "feed://";
    private const string FeedProtocolPrefix2 = "feed:";

    /// <summary>
    /// Creates a subscription. The source is trimmed, and a <c>feed://</c> or <c>feed:</c> prefix
    /// is removed (adding <c>http://</c> when what remains has no scheme).
    /// </summary>
    /// <param name="source">The source, or <see langword="null"/> (news bins have none).</param>
    /// <param name="options">The download options; new defaults when null.</param>
    public Subscription(string? source, UpdateOptions? options = null)
    {
        UpdateOptions = options ?? new UpdateOptions();
        if (source is null)
        {
            return;
        }

        string uri = source.Trim();
        bool feedPrefix = false;
        foreach (string prefix in (string[])[FeedProtocolPrefix, FeedProtocolPrefix2])
        {
            if (uri.StartsWith(prefix, StringComparison.Ordinal))
            {
                uri = uri[prefix.Length..];
                feedPrefix = true;
            }
        }

        if (feedPrefix && !UriText.IsAbsoluteUrl(uri))
        {
            uri = "http://" + uri;
        }

        SetSource(uri);
    }

    /// <summary>The node this subscription belongs to; set by <see cref="Model.Node.AttachSubscription"/>.</summary>
    public Node? Node { get; internal set; }

    /// <summary>The current source; redirects can change it.</summary>
    public string? Source { get; private set; }

    /// <summary>The source the subscription was created with.</summary>
    public string? OriginalSource { get; private set; }

    /// <summary>Download options.</summary>
    public UpdateOptions UpdateOptions { get; }

    /// <summary>State carried between downloads.</summary>
    public UpdateState UpdateState { get; } = new();

    /// <summary>Feed-level metadata (homepage, description, image, ...).</summary>
    public MetadataList Metadata { get; } = new();

    /// <summary>Update interval in minutes, or <see cref="Model.UpdateInterval.UseDefault"/> / <see cref="Model.UpdateInterval.Never"/>.</summary>
    public int UpdateInterval { get; set; } = Model.UpdateInterval.UseDefault;

    /// <summary>How many items to keep, or one of the <see cref="Model.CacheLimit"/> values.</summary>
    public int CacheLimit { get; set; } = Model.CacheLimit.Default;

    /// <summary>Whether the server said the feed is gone for good (HTTP 410); it is not updated any more.</summary>
    public bool IsDiscontinued { get; set; }

    /// <summary>The feed format that last parsed this subscription ("rss", "atom", ...), or null before the first download.</summary>
    public string? FeedFormat { get; set; }

    /// <summary>A command the downloaded data is piped through before parsing, or null.</summary>
    public string? FilterCommand { get; set; }

    /// <summary>Whether enclosures are downloaded automatically.</summary>
    public bool AutoDownloadEnclosures { get; set; }

    /// <summary>Whether comment feeds are ignored.</summary>
    public bool IgnoreComments { get; set; }

    /// <summary>Whether downloaded items are marked read.</summary>
    public bool MarkAsRead { get; set; }

    /// <summary>Whether full content is extracted from item pages (HTML5/AMP).</summary>
    public bool Html5Extract { get; set; }

    /// <summary>Whether selecting an item loads its link instead of its content.</summary>
    public bool LoadItemLink { get; set; }

    /// <summary>Whether the node is shown in the reduced feed list (kept for liferea feed list round trips).</summary>
    public bool AlwaysShowInReducedMode { get; set; }

    /// <summary>Why the last update failed; <see cref="FetchError.None"/> after a successful one.</summary>
    public FetchError Error { get; set; }

    /// <summary>The HTTP status of the last download (0 when no server answered).</summary>
    public int HttpErrorCode { get; set; }

    /// <summary>The description of <see cref="HttpErrorCode"/> when it is not a success status, else null.</summary>
    public string? HttpError { get; set; }

    /// <summary>Why the last download failed (network, command), or null.</summary>
    public string? UpdateError { get; set; }

    /// <summary>What the filter command reported when it failed, or null.</summary>
    public string? FilterError { get; set; }

    /// <summary>Problems the last parse reported (liferea's parseErrors); empty when it parsed cleanly.</summary>
    public IReadOnlyList<string> ParseErrors { get; set; } = [];

    /// <summary>How many feed links found on HTML pages were followed in a row (auto-discovery).</summary>
    public int AutoDiscoveryTries { get; set; }

    /// <summary>The feed's homepage (metadata key <c>homepage</c>).</summary>
    public string? Homepage => Metadata.Get("homepage");

    /// <summary>
    /// Changes the source (trailing whitespace removed). The first source ever set is kept as
    /// <see cref="OriginalSource"/>; cookies belong to the old source and are forgotten.
    /// </summary>
    /// <param name="source">The new source.</param>
    public void SetSource(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Source = source.TrimEnd();
        UpdateState.Cookies = null;
        OriginalSource ??= Source;
    }

    /// <summary>Sets the homepage; a relative URL is resolved against the source. Null is ignored.</summary>
    /// <param name="homepage">The homepage URL, absolute or relative.</param>
    public void SetHomepage(string? homepage)
    {
        if (homepage is not null)
        {
            Metadata.Set("homepage", ResolveHomepage(homepage, Source));
        }
    }

    /// <summary>
    /// Resolves a homepage URL the way liferea does: absolute URLs are kept (trailing whitespace
    /// removed), relative ones are resolved against the source. liferea first cut the source after its
    /// last '/'; RFC 3986 resolution drops the file name and query anyway, so the result is the same.
    /// </summary>
    /// <param name="homepage">The homepage URL, absolute or relative.</param>
    /// <param name="source">The subscription source, or null.</param>
    /// <returns>The homepage to store.</returns>
    public static string ResolveHomepage(string homepage, string? source)
    {
        ArgumentNullException.ThrowIfNull(homepage);
        return UriText.IsAbsoluteUrl(homepage) ? homepage.TrimEnd() : UriText.BuildUrl(homepage, source);
    }
}
