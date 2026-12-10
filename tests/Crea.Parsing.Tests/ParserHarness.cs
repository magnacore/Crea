using Crea.Core.Model;

namespace Crea.Parsing.Tests;

/// <summary>Parses test documents with a fixed clock.</summary>
internal static class ParserHarness
{
    /// <summary>The "current time" every test parse sees.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A parser with liferea's formats and the fixed clock.</summary>
    public static FeedParser Parser { get; } = new(FeedParser.DefaultFormats, new FixedTime(Now));

    /// <summary>Parses <paramref name="data"/> as if downloaded from <paramref name="source"/>.</summary>
    public static FeedParseResult Parse(string data, string? source = "https://example.com/feed.xml", MetadataList? metadata = null, int tries = 0) =>
        Parser.Parse(new FeedParseRequest(data, source, metadata ?? new MetadataList(), tries));

    /// <summary>Parses and returns the only item.</summary>
    public static Item SingleItem(string data, string? source = "https://example.com/feed.xml") =>
        Assert.Single(Parse(data, source).Items);

    /// <summary>A clock that always returns one instant.</summary>
    public sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => now;
    }
}
