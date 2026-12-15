using Crea.Core.Model;
using Crea.Parsing.Formats;

namespace Crea.Parsing.Tests;

/// <summary>The parse pipeline (liferea's feed_parse) and the page and gopher formats.</summary>
public sealed class FeedParserTests
{
    private const string PageSource = "https://example.com/page.html";

    private static string Articles(int count, string extra = "") =>
        "<html><head><title>Site &amp; News</title><meta name=\"description\" content=\"About &lt;us&gt;\"></head><body>"
        + string.Concat(Enumerable.Range(1, count).Select(i =>
            $"<article><h2>Post {i}</h2><time datetime=\"2026-0{i}-01T10:00:00Z\">x</time><a href=\"/posts/{i}\">more</a><p>Body {i}</p></article>"))
        + extra + "</body></html>";

    private static string Events(int count, string extra = "") =>
        "<html><head><title>Venue</title></head><body>"
        + string.Concat(Enumerable.Range(1, count).Select(i =>
            $"<script type=\"application/ld+json\">{{\"@type\":\"MusicEvent\",\"name\":\"Band {i}\",\"startDate\":\"2026-0{i}-12T17:00:00+01:00\",\"url\":\"/events/{i}\",\"description\":\"Show {i}\"}}</script>"))
        + extra + "</body></html>";

    [Fact]
    public void Html5_PageWithThreeArticlesIsAFeed()
    {
        FeedParseResult result = ParserHarness.Parse(Articles(3), PageSource);

        Assert.Equal(("html5", "Site & News"), (result.Format, result.Title));
        Assert.Equal(PageSource, result.Metadata.Get("homepage"));
        Assert.Equal("About &lt;us&gt;", result.Metadata.Get("description")); // liferea read the meta's text: always empty
        Item first = result.Items[0];
        Assert.Equal(("Post 1", "https://example.com/posts/1", "/posts/1"), (first.Title, first.Link, first.SourceId));
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero), first.Time); // liferea never read article dates
        Assert.True(first.HasValidTime);
        Assert.StartsWith("<div xmlns=\"http://www.w3.org/1999/xhtml\" xml:base=\"https://example.com/page.html\"><h2>Post 1</h2>", first.Description, StringComparison.Ordinal);
        Assert.Equal(3, result.Items.Count);
    }

    [Fact]
    public void Html5_TwoArticlesAreNotEnough()
    {
        FeedParseResult result = ParserHarness.Parse(Articles(2), PageSource);
        Assert.False(result.Success);
        Assert.Equal(FeedParseError.Discover, result.Error);
    }

    [Fact]
    public void Html5_ArticlesWithoutLinkOrHeadingAreSkipped()
    {
        FeedParseResult result = ParserHarness.Parse(Articles(3, "<article><h3>No link</h3></article><article><a href=\"/x\">no heading</a></article>"), PageSource);
        Assert.Equal(3, result.Items.Count);
    }

    [Fact]
    public void LdJson_ThreeEventsAreAFeed()
    {
        FeedParseResult result = ParserHarness.Parse(Events(3), PageSource);

        Assert.Equal(("ldjson", "Venue"), (result.Format, result.Title));
        Item first = result.Items[0];
        Assert.Equal(("Band 1", "https://example.com/events/1", "/events/1", "Show 1"), (first.Title, first.Link, first.SourceId, first.Description));
        Assert.Equal(new DateTimeOffset(2026, 1, 12, 16, 0, 0, TimeSpan.Zero), first.Time);
    }

    [Fact]
    public void LdJson_StatusImageAndWebPage()
    {
        string extra =
            "<script type=\"application/ld+json\">[{\"@type\":\"Event\",\"name\":\"Fair\",\"url\":\"https://example.com/fair\",\"eventStatus\":\"https://schema.org/EventCancelled\",\"image\":\"https://example.com/f'.jpg\",\"description\":\"D\"},"
            + "{\"@type\":\"WebPage\",\"name\":\"The Venue\",\"url\":\"https://venue.example/\",\"logo\":{\"url\":\"https://venue.example/logo.png\"}}]</script>"
            + "<script type=\"application/ld+json\">{ not json</script>";
        FeedParseResult result = ParserHarness.Parse(Events(3, extra), PageSource);

        Item fair = result.Items.Single(i => i.SourceId == "https://example.com/fair");
        Assert.Equal("🎪 Fair (Cancelled)", fair.Title);
        Assert.Equal("<p><img src='https://example.com/f&#39;.jpg'/></p>D<p>Status: Cancelled</p>", fair.Description);
        Assert.Equal("The Venue", result.Title);
        Assert.Equal("https://venue.example/", result.Metadata.Get("homepage"));
        Assert.Equal("https://venue.example/logo.png", result.Metadata.Get("imageUrl"));
    }

    [Fact]
    public void LdJson_WinsOverHtml5WhenBothMatch()
    {
        string page = Events(3).Replace("</body>", string.Concat(Enumerable.Range(1, 3).Select(i => $"<article><h1>A{i}</h1><a href=\"/a{i}\">x</a></article>")) + "</body>", StringComparison.Ordinal);
        Assert.Equal("ldjson", ParserHarness.Parse(page, PageSource).Format);
    }

    [Fact]
    public void Gopher_TextDocumentsBecomeItems()
    {
        string menu = "iWelcome\t\terror.host\t1\r\n0About this server\t/about.txt\tgopher.example\t70\r\n1A menu\t/menu\tgopher.example\t70\r\n0News\t/news.txt\tgopher.example\t7070\n";
        FeedParseResult result = ParserHarness.Parse(menu, "gopher://gopher.example/1/");

        Assert.Equal(("gopher", "gopher.example/1/"), (result.Format, result.Title));
        Assert.True(result.ForceHtml5Extract);
        Assert.Equal("gopher://gopher.example/1/", result.Metadata.Get("homepage"));
        Assert.Collection(
            result.Items,
            about => Assert.Equal(("About this server", "gopher://gopher.example:70/0/about.txt", "gopher://gopher.example:70/0/about.txt"), (about.Title, about.Link, about.SourceId)),
            news => Assert.Equal("gopher://gopher.example:7070/0/news.txt", news.Link));
    }

    [Fact]
    public void Gopher_TakesAtMostTwentyFiveItems()
    {
        string menu = string.Concat(Enumerable.Range(1, 40).Select(i => $"0Doc {i}\t/{i}\th\t70\n"));
        Assert.Equal(GopherFormat.MaxItems, ParserHarness.Parse(menu, "| curl -s gopher://h/1/").Items.Count);
    }

    [Fact]
    public void Gopher_IsOnlyTriedForNonXmlData()
    {
        FeedParseResult result = ParserHarness.Parse("<rss><channel><title>XML wins</title></channel></rss>", "gopher://h/1/");
        Assert.Equal("rss", result.Format);
    }

    [Fact]
    public void AutoDiscovery_ReportsTheFirstFeedLinkWithoutParsingThePageAsAFeed()
    {
        string page = Articles(3).Replace("<head>", "<head><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/feed.xml\"><link rel=\"alternate\" type=\"application/atom+xml\" href=\"/atom.xml\">", StringComparison.Ordinal);
        FeedParseResult result = ParserHarness.Parse(page, PageSource, tries: 2);

        Assert.True(result.Success);
        Assert.Equal("https://example.com/feed.xml", result.DiscoveredFeedUrl);
        Assert.Null(result.Format); // liferea also parsed the page's articles here; Crea follows the feed
        Assert.Empty(result.Items);
        Assert.Equal(FeedParseError.None, result.Error);
        Assert.Equal(3, result.AutoDiscoveryTries);
    }

    [Fact]
    public void AutoDiscovery_StopsAfterFiveRedirects()
    {
        string page = "<html><head><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/feed.xml\"></head></html>";
        FeedParseResult result = ParserHarness.Parse(page, PageSource, tries: FeedParser.MaxAutoDiscoveryTries);

        Assert.False(result.Success);
        Assert.Null(result.DiscoveredFeedUrl);
        Assert.Equal(FeedParseError.Discover, result.Error);
        Assert.Equal(FeedParser.MaxAutoDiscoveryTries + 1, result.AutoDiscoveryTries);
    }

    [Fact]
    public void AutoDiscovery_IgnoresALinkToThePageItself()
    {
        string page = "<html><head><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/page.html\"><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/other.xml\"></head></html>";
        FeedParseResult result = ParserHarness.Parse(page, PageSource);
        Assert.Null(result.DiscoveredFeedUrl); // only the first link is considered, as in liferea
        Assert.False(result.Success);
    }

    [Fact]
    public void AutoDiscovery_RecordsTheBlogroll()
    {
        string page = "<html><head><link rel=\"blogroll\" href=\"/blogroll.opml\"><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/feed.xml\"></head></html>";
        Assert.Equal("https://example.com/blogroll.opml", ParserHarness.Parse(page, PageSource).Metadata.Get("blogroll"));
    }

    [Fact]
    public void SuccessfulParseResetsTheDiscoveryCounter()
    {
        FeedParseResult result = ParserHarness.Parse("<rss><channel/></rss>", tries: 4);
        Assert.Equal(0, result.AutoDiscoveryTries);
    }

    [Fact]
    public void MalformedXmlIsAParseErrorWithMessages()
    {
        FeedParseResult result = ParserHarness.Parse("<rss><channel><title>broken</rss>");

        Assert.False(result.Success);
        Assert.False(result.IsValidXml);
        Assert.Equal(FeedParseError.Parse, result.Error);
        Assert.Contains(result.Errors, e => e.StartsWith("Line 1", StringComparison.Ordinal));
    }

    [Fact]
    public void EmptyInputIsAParseError()
    {
        FeedParseResult result = ParserHarness.Parse(string.Empty);
        Assert.Equal((false, FeedParseError.Parse, false), (result.Success, result.Error, result.IsValidXml));
        Assert.Contains("Empty input!", result.Errors);
    }

    [Fact]
    public void UnknownXmlIsAParseErrorButValid()
    {
        FeedParseResult result = ParserHarness.Parse("<note><to>x</to></note>");
        Assert.Equal((false, FeedParseError.None, true), (result.Success, result.Error, result.IsValidXml));
    }

    [Fact]
    public void ParsingNeverChangesTheGivenMetadata()
    {
        MetadataList metadata = new();
        metadata.Set("homepage", "https://old.example/");
        FeedParseResult result = ParserHarness.Parse("<rss><channel><link>https://new.example/</link></channel></rss>", metadata: metadata);

        Assert.Equal("https://new.example/", result.Metadata.Get("homepage"));
        Assert.Equal("https://old.example/", metadata.Get("homepage"));
    }

    [Fact]
    public void ExistingMetadataIsKeptUnlessTheFeedReplacesIt()
    {
        MetadataList metadata = new();
        metadata.Set("blogroll", "https://example.com/blogroll.opml");
        FeedParseResult result = ParserHarness.Parse("<rss><channel><title>T</title></channel></rss>", metadata: metadata);
        Assert.Equal("https://example.com/blogroll.opml", result.Metadata.Get("blogroll"));
    }

    [Theory]
    [InlineData("rss")]
    [InlineData("atom")]
    [InlineData("ldjson")]
    [InlineData("html5")]
    [InlineData("gopher")]
    public void FindFormat_ByStoredType(string id)
    {
        Assert.Equal(id, ParserHarness.Parser.FindFormat(id)?.Id);
    }

    [Fact]
    public void Parse_IsSafeToRunInParallel()
    {
        string[] feeds = [.. Enumerable.Range(0, 64).Select(i => $"<rss><channel><title>F{i}</title><item><title>I{i}</title></item></channel></rss>")];
        FeedParseResult[] results = new FeedParseResult[feeds.Length];
        Parallel.For(0, feeds.Length, i => results[i] = ParserHarness.Parse(feeds[i]));
        for (int i = 0; i < feeds.Length; i++)
        {
            Assert.Equal(($"F{i}", $"I{i}"), (results[i].Title, results[i].Items.Single().Title));
        }
    }
}
