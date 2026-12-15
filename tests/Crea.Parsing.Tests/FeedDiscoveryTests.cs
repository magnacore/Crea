namespace Crea.Parsing.Tests;

/// <summary>Feed and blogroll auto-discovery: liferea's src/tests/parse_html.c, all cases.</summary>
public sealed class FeedDiscoveryTests
{
    public static TheoryData<string, string?, string[]> FeedCases => new()
    {
        { "<link rel=\"alternate\" type=\"text/xml\" href='http://example.com/news.rss'>", "http://example.com", ["http://example.com/news.rss"] },
        { "<link rel=\"alternate\" type=\"text/xml\" href='news.rss'>", "http://example.com", ["http://example.com/news.rss"] },
        { "<link rel=\"alternate\" type=\"application/rdf+xml\" title=\"Aktuelle News von heise online (für ältere RSS-Reader)\" href=\"http://www.heise.de/newsticker/heise.rdf\">", "http://example.com", ["http://www.heise.de/newsticker/heise.rdf"] },
        { "<link rel=\"alternate\" type=\"application/rss+xml\" title=\"Aktuelle News von heise online (für ältere RSS-Reader)\" href=\"http://www.heise.de/newsticker/heise.rdf\">", "http://example.com", ["http://www.heise.de/newsticker/heise.rdf"] },
        { "<link rel=\"alternate\" type=\"application/atom+xml\" title=\"Aktuelle News von heise online\" href=\"http://www.heise.de/newsticker/heise-atom.xml\">", "http://example.com", ["http://www.heise.de/newsticker/heise-atom.xml"] },
        { "<link rel=\"alternate\" type=\"application/atom+xml\" title=\"Aktuelle News von heise online\" href=\"http://www.heise.de/newsticker/heise-atom.xml\"><link rel=\"alternate\" type=\"application/atom+xml\" title=\"Aktuelle News von heise online\" href=\"http://www.heise.de/newsticker/heise-atom2.xml\">", "http://example.com", ["http://www.heise.de/newsticker/heise-atom.xml", "http://www.heise.de/newsticker/heise-atom2.xml"] },
        { "<link rel=\"alternate\" type=\"application/atom+xml\"", "http://example.com", [] },
        { "wqdfkjfkj ööö .4sjj>jdjdj", "http:::::://///.com!", [] },
        { "<html><head><link rel=\"alternate\" type=\"application/atom+xml\" title=\"Aktuelle News von heise online\" href=\"http://www.heise.de/newsticker/heise-atom.xml\"></head></html>", "http://example.com", ["http://www.heise.de/newsticker/heise-atom.xml"] },
        { "<html><head><link rel=\"alternate\" type=\"application/atom+xml\" href=\"http://www.heise.de/newsticker/heise-atom.xml\"><link rel=\"alternate\" type=\"application/atom+xml\" href=\"http://www.heise.de/newsticker/heise-atom2.xml\"></head></html>", "http://example.com", ["http://www.heise.de/newsticker/heise-atom.xml", "http://www.heise.de/newsticker/heise-atom2.xml"] },
        // HTML5 page with a relative Atom link (liferea issue #1033)
        { "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"UTF-8\" /><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" /><title>About - Site</title><link href=\"&#x2F;atom.xml\" rel=\"alternate\" type=\"application/atom+xml\" /></head><body></body></html>", "/", ["/atom.xml"] },
        // a '|' command must never become a subscription
        { "<html><head><link rel=\"alternate\" type=\"application/rss+xml\" href=\"|date &gt;/tmp/bad-feed-discovery.txt\"></html>", null, [] },
    };

    [Theory]
    [MemberData(nameof(FeedCases))]
    public void FindFeedLinks_ReadsLifereaCases(string html, string? baseUrl, string[] expected)
    {
        Assert.Equal(expected, FeedDiscovery.FindFeedLinks(html, baseUrl));
    }

    [Fact]
    public void FindFeedLinks_HonoursTheBaseElement()
    {
        string html = "<html><head><base href=\"https://cdn.example.org/blog/\"><link rel=\"alternate\" type=\"application/rss+xml\" href=\"feed.xml\"></head></html>";
        Assert.Equal(["https://cdn.example.org/blog/feed.xml"], FeedDiscovery.FindFeedLinks(html, "https://example.com/"));
    }

    [Fact]
    public void FindFeedLinks_FallsBackToTagSoupScanning()
    {
        // In the body, so the head XPath finds nothing; the dirty scanner still does.
        string html = "<body><p>x</p><LINK REL=\"alternate\" TYPE=\"application/rss+xml\" HREF=\"/rss?a=1&amp;b=2\"></body>";
        Assert.Equal(["https://example.com/rss?a=1&b=2"], FeedDiscovery.FindFeedLinks(html, "https://example.com/"));
    }

    [Fact]
    public void FindFeedLinks_DropsDuplicates()
    {
        string html = "<head><link rel=\"alternate\" type=\"application/rss+xml\" href=\"/a\"><link rel=\"alternate\" type=\"application/atom+xml\" href=\"/a\"></head>";
        Assert.Equal(["https://example.com/a"], FeedDiscovery.FindFeedLinks(html, "https://example.com/"));
    }

    [Theory]
    [InlineData("<html><head><link rel=\"blogroll\" href=\"http://example.com/blogroll.opml\"></head>\n</html>", "http://example.com/blogroll.opml")]
    [InlineData("<html><head><link rel=\"blogroll\" href=\"/blogroll.opml\"></head>\n</html>", "http://example.com/blogroll.opml")]
    [InlineData("<html><head><link rel=\"blogroll\" type=\"application/opml+xml\" href=\"http://example.com/blogroll.opml\"></head>\n</html>", "http://example.com/blogroll.opml")]
    [InlineData("  <link rel=\"blogroll\" type=\"text/xml\" href=\"/.well-known/recommendations.opml\">", "http://example.com/.well-known/recommendations.opml")]
    [InlineData("<html><head><title>HEllo</title></head></html>", null)]
    public void FindBlogroll_ReadsLifereaCases(string html, string? expected)
    {
        Assert.Equal(expected, FeedDiscovery.FindBlogroll(html, "http://example.com"));
    }

    [Fact]
    public void FindFavicons_PrefersLargeIconsAndEndsWithThePlainFavicon()
    {
        string html = "<html><head>"
            + "<link rel=\"icon\" href=\"/favicon.ico\">"
            + "<link rel=\"icon\" sizes=\"32x32\" href=\"/icon-32.png\">"
            + "<link rel=\"apple-touch-icon\" href=\"/apple.png\">"
            + "<link rel=\"mask-icon\" href=\"/mask.svg\">"
            + "<meta name=\"msapplication-TileImage\" content=\"/tile.png\">"
            + "<link rel=\"apple-touch-icon\" sizes=\"180x180\" href=\"/apple-180.png\">"
            + "<link rel=\"icon\" sizes=\"192x192\" href=\"/icon-192.png\">"
            + "</head></html>";

        Assert.Equal(
            [
                "https://example.com/icon-192.png", "https://example.com/apple-180.png", "https://example.com/tile.png",
                "https://example.com/mask.svg", "https://example.com/apple.png", "https://example.com/icon-32.png",
                "https://example.com/favicon.ico",
            ],
            FeedDiscovery.FindFavicons(html, "https://example.com/blog/"));
    }

    [Fact]
    public void FindFavicons_UsesTheBaseElementAndDropsDuplicates()
    {
        string html = "<html><head><base href=\"https://cdn.example.org/\"><link rel=\"shortcut icon\" href=\"i.ico\"><link rel=\"SHORTCUT ICON\" href=\"i.ico\"></head></html>";
        Assert.Equal(["https://cdn.example.org/i.ico"], FeedDiscovery.FindFavicons(html, "https://example.com/"));
    }

    [Fact]
    public void FindFavicons_FindsNothingOnAPageWithoutIcons()
    {
        Assert.Empty(FeedDiscovery.FindFavicons("<html><head><title>x</title></head></html>", "https://example.com/"));
    }
}
