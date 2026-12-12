using Crea.Core.Model;
using Crea.Parsing;

namespace Crea.Sources;

/// <summary>Items an API returned, handed to the merge like a parsed feed.</summary>
internal static class RemoteItems
{
    /// <summary>A successful "parse" holding only <paramref name="items"/>: the feed's own fields are left alone.</summary>
    /// <param name="items">The items.</param>
    /// <param name="now">The current time (items without a date get it).</param>
    /// <returns>The result.</returns>
    public static FeedParseResult Result(IReadOnlyList<Item> items, DateTimeOffset now)
    {
        foreach (Item item in items)
        {
            item.SetFallbackTime(now);
        }

        return new FeedParseResult
        {
            Success = true,
            Format = null,
            IsValidXml = true,
            Error = FeedParseError.None,
            Errors = [],
            Title = null,
            Items = items,
            Metadata = new MetadataList(),
            FeedTime = now,
            Ttl = null,
            SynPeriod = null,
            SynFrequency = null,
            ForceHtml5Extract = false,
            DiscoveredFeedUrl = null,
            AutoDiscoveryTries = 0,
        };
    }
}
