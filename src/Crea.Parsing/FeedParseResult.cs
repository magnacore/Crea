using Crea.Core.Model;

namespace Crea.Parsing;

/// <summary>What to parse: downloaded data and what is known about the subscription.</summary>
/// <param name="Data">The downloaded document.</param>
/// <param name="Source">The subscription source (URL, local file or '|' command).</param>
/// <param name="Metadata">The subscription's current metadata; copied, never changed.</param>
/// <param name="AutoDiscoveryTries">How many auto-discovery redirects this subscription has followed in a row.</param>
public sealed record FeedParseRequest(string Data, string? Source, MetadataList Metadata, int AutoDiscoveryTries = 0);

/// <summary>Why a parse failed (maps onto liferea's fetchError).</summary>
public enum FeedParseError
{
    /// <summary>No error.</summary>
    None,

    /// <summary>The document is not a feed that could be parsed (liferea's FETCH_ERROR_XML).</summary>
    Parse,

    /// <summary>An HTML page without a discoverable feed (liferea's FETCH_ERROR_DISCOVER).</summary>
    Discover,
}

/// <summary>
/// The outcome of parsing one document. The update pipeline applies it to the subscription:
/// title, metadata, update hints, items, and a redirect when a feed link was discovered.
/// </summary>
public sealed class FeedParseResult
{
    /// <summary>Whether a format parsed the document, or auto-discovery found a feed link to follow.</summary>
    public required bool Success { get; init; }

    /// <summary>The id of the format that parsed the document ("rss", "atom", "ldjson", "html5", "gopher").</summary>
    public required string? Format { get; init; }

    /// <summary>Whether the document was well-formed XML (liferea's subscription->valid; existing items are only updated from valid feeds).</summary>
    public required bool IsValidXml { get; init; }

    /// <summary>The error state for the subscription.</summary>
    public required FeedParseError Error { get; init; }

    /// <summary>Parse problems, for the feed's error display.</summary>
    public required IReadOnlyList<string> Errors { get; init; }

    /// <summary>The feed title, if declared.</summary>
    public required string? Title { get; init; }

    /// <summary>The parsed items, in feed order.</summary>
    public required IReadOnlyList<Item> Items { get; init; }

    /// <summary>The subscription metadata after parsing.</summary>
    public required MetadataList Metadata { get; init; }

    /// <summary>The feed's date.</summary>
    public required DateTimeOffset FeedTime { get; init; }

    /// <summary>The RSS ttl in minutes, if given.</summary>
    public required int? Ttl { get; init; }

    /// <summary>The syn:updatePeriod in minutes, if given.</summary>
    public required int? SynPeriod { get; init; }

    /// <summary>The syn:updateFrequency, if given.</summary>
    public required int? SynFrequency { get; init; }

    /// <summary>Whether the subscription must extract full item content (gopher).</summary>
    public required bool ForceHtml5Extract { get; init; }

    /// <summary>A feed link found on an HTML page; the subscription should switch to it and update again.</summary>
    public required string? DiscoveredFeedUrl { get; init; }

    /// <summary>The subscription's new auto-discovery counter (0 once a format parsed).</summary>
    public required int AutoDiscoveryTries { get; init; }
}
