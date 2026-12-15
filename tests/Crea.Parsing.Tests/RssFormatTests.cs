using Crea.Core.Model;

namespace Crea.Parsing.Tests;

/// <summary>RSS 0.9x/1.0/1.1/2.0. The first two tests are liferea's src/tests/parse_rss.c.</summary>
public sealed class RssFormatTests
{
    private const string XhtmlDiv = "<div xmlns=\"http://www.w3.org/1999/xhtml\">";

    [Fact]
    public void Parse_LifereaFeed1()
    {
        FeedParseResult result = ParserHarness.Parse("<rss version=\"2.0\"><channel><title>T</title><link>http://localhost</link><item><title>i1</title><link>http://localhost/item1.html</link><description>D</description></item><item><title>i2</title><link>https://localhost/item2.html</link></item></channel></rss>");

        Assert.True(result.Success);
        Assert.Equal("rss", result.Format);
        Assert.Equal("T", result.Title);
        Assert.Equal("http://localhost", result.Metadata.Get("homepage"));
        Assert.Collection(
            result.Items,
            first =>
            {
                Assert.Equal(("i1", "http://localhost/item1.html", XhtmlDiv + "D</div>"), (first.Title, first.Link, first.Description));
                Assert.False(first.HasValidTime || first.HasValidGuid || first.HasEnclosure || first.IsRead);
                Assert.Null(first.SourceId);
                Assert.Empty(first.Metadata.Entries);
            },
            second => Assert.Equal(("i2", "https://localhost/item2.html", (string?)null), (second.Title, second.Link, second.Description)));
    }

    [Fact]
    public void Parse_LifereaCommandInjectionInItemLinkIsDropped()
    {
        Item item = ParserHarness.SingleItem("<rss version=\"2.0\"><channel><title>T</title><item><title>i1</title><link>|date >/tmp/bad-item-link.txt</link></item></channel></rss>");
        Assert.Equal("i1", item.Title);
        Assert.Null(item.Link);
    }

    [Fact]
    public void Parse_Rdf10WithItemsBesideTheChannel()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" xmlns=\"http://purl.org/rss/1.0/\">"
            + "<channel rdf:about=\"https://example.com/\"><title>RDF</title><link>https://example.com/</link></channel>"
            + "<image><url>https://example.com/logo.png</url></image>"
            + "<item rdf:about=\"https://example.com/1\"><title>One</title></item>"
            + "<item rdf:about=\"https://example.com/2\"><title>Two</title><link>https://example.com/two</link></item></rdf:RDF>");

        Assert.Equal(("rss", "RDF"), (result.Format, result.Title));
        Assert.Equal("https://example.com/logo.png", result.Metadata.Get("imageUrl"));
        Assert.Collection(
            result.Items,
            one => Assert.Equal(("One", "https://example.com/1", "https://example.com/1"), (one.Title, one.Link, one.SourceId)),
            two => Assert.Equal(("Two", "https://example.com/two"), (two.Title, two.Link)));
    }

    [Fact]
    public void Parse_Rss11WithItemsList()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<Channel xmlns=\"http://purl.org/net/rss1.1#\" rdf:about=\"https://example.com/\" xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
            + "<title>R11</title><link>https://example.com/</link>"
            + "<items rdf:parseType=\"Collection\"><item rdf:about=\"https://example.com/a\"><title>A</title></item></items></Channel>");

        Assert.Equal(("rss", "R11"), (result.Format, result.Title));
        Assert.Equal("A", Assert.Single(result.Items).Title);
    }

    [Theory]
    [InlineData("<description>short</description><content:encoded>&lt;p&gt;the full content&lt;/p&gt;</content:encoded>")]
    [InlineData("<content:encoded>&lt;p&gt;the full content&lt;/p&gt;</content:encoded><description>short</description>")]
    public void Parse_ContentEncodedWinsOverDescriptionInEitherOrder(string elements)
    {
        Item item = ParserHarness.SingleItem($"<rss xmlns:content=\"http://purl.org/rss/1.0/modules/content/\"><channel><item>{elements}</item></channel></rss>");
        Assert.Equal(
            "<div xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:content=\"http://purl.org/rss/1.0/modules/content/\"><p>the full content</p></div>",
            item.Description);
    }

    [Fact]
    public void Parse_ALongerDescriptionNeverReplacesContentEncoded()
    {
        Item item = ParserHarness.SingleItem(
            "<rss xmlns:content=\"http://purl.org/rss/1.0/modules/content/\"><channel><item><content:encoded>full</content:encoded>"
            + "<description>a description that is much longer than the content</description></item></channel></rss>");
        Assert.Contains(">full</div>", item.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_AnUnreadableChannelDateKeepsTheParseTime()
    {
        // liferea set the feed date to 0 here, dating every undated item 1970.
        Item item = ParserHarness.SingleItem("<rss><channel><pubDate>someday</pubDate><item><title>x</title></item></channel></rss>");
        Assert.Equal(ParserHarness.Now, item.Time);
    }

    [Theory]
    [InlineData("<guid>https://example.com/p</guid>", "https://example.com/p")]
    [InlineData("<guid isPermaLink=\"true\">https://example.com/p</guid>", "https://example.com/p")]
    [InlineData("<guid isPermaLink=\"false\">https://example.com/p</guid>", null)]
    [InlineData("<link>https://example.com/link</link><guid>https://example.com/p</guid>", "https://example.com/link")]
    public void Parse_GuidIsTheLinkOnlyAsPermalinkWithoutLink(string elements, string? expectedLink)
    {
        Item item = ParserHarness.SingleItem($"<rss><channel><item>{elements}</item></channel></rss>");
        Assert.Equal("https://example.com/p", item.SourceId);
        Assert.True(item.HasValidGuid);
        Assert.Equal(expectedLink, item.Link);
    }

    [Fact]
    public void Parse_EmptyGuidIsIgnored()
    {
        Item item = ParserHarness.SingleItem("<rss><channel><item><guid></guid></item></channel></rss>");
        Assert.Null(item.SourceId);
        Assert.False(item.HasValidGuid);
    }

    [Fact]
    public void Parse_EnclosureAndSource()
    {
        Item item = ParserHarness.SingleItem(
            "<rss><channel><item><enclosure url=\"https://example.com/a.mp3\" type=\"audio/mpeg\" length=\"1337\"/>"
            + "<source url=\" https://origin.example/feed \"> Origin &amp; Co </source></item></channel></rss>");

        Assert.Equal([new Enclosure("https://example.com/a.mp3", "audio/mpeg", 1337)], item.Enclosures);
        Assert.Equal("https://origin.example/feed", item.Metadata.Get("realSourceUrl"));
        Assert.Equal("Origin & Co", item.Metadata.Get("realSourceTitle"));
    }

    [Fact]
    public void Parse_ChannelMetadata()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<rss><channel><title>A &amp;amp; B</title><description>&lt;b&gt;About&lt;/b&gt;</description>"
            + "<copyright>(c) me</copyright><webMaster>w@example.com</webMaster><language>en</language><generator>Gen</generator>"
            + "<category>one</category><category>two</category><ttl>90 minutes</ttl>"
            + "<pubDate>Wed, 05 Nov 2014 18:04:58 GMT</pubDate></channel></rss>");

        Assert.Equal("A & B", result.Title);
        Assert.Equal(XhtmlDiv + "<b>About</b></div>", result.Metadata.Get("description"));
        Assert.Equal("(c) me", result.Metadata.Get("copyright"));
        Assert.Equal("w@example.com", result.Metadata.Get("webmaster"));
        Assert.Equal("Gen", result.Metadata.Get("feedgenerator"));
        Assert.Equal(new[] { "one", "two" }, result.Metadata.GetValues("category"));
        Assert.Equal(90, result.Ttl);
        Assert.Equal("Wed, 05 Nov 2014 18:04:58 GMT", result.Metadata.Get("contentUpdateDate"));
        Assert.Equal(1415210698, result.FeedTime.ToUnixTimeSeconds());
    }

    [Fact]
    public void Parse_ItemsWithoutDateGetTheFeedDateWithoutBeingValid()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<rss><channel><pubDate>Wed, 05 Nov 2014 18:04:58 GMT</pubDate>"
            + "<item><title>dated</title><pubDate>Thu, 06 Nov 2014 10:00:00 GMT</pubDate></item><item><title>undated</title></item></channel></rss>");

        Item dated = result.Items[0];
        Item undated = result.Items[1];
        Assert.True(dated.HasValidTime);
        Assert.Equal(1415268000, dated.Time?.ToUnixTimeSeconds());
        Assert.False(undated.HasValidTime);
        Assert.Equal(1415210698, undated.Time?.ToUnixTimeSeconds());
    }

    [Fact]
    public void Parse_FeedWithoutDateUsesTheParseTime()
    {
        Item item = ParserHarness.SingleItem("<rss><channel><item><title>x</title></item></channel></rss>");
        Assert.Equal(ParserHarness.Now, item.Time);
    }

    [Fact]
    public void Parse_TextInputBecomesAnEscapedForm()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<rss><channel><textInput><title>Go</title><description>Search &amp;lt;all&amp;gt; \"quoted\"</description><name>q</name>"
            + "<link>https://example.com/search?a=1&amp;b=\"x\"</link></textInput></channel></rss>");

        Assert.Equal(
            "<p>Search &lt;all&gt; &quot;quoted&quot;<form class=\"rssform\" method=\"GET\" action=\"https://example.com/search?a=1&amp;b=&quot;x&quot;\">"
            + "<input class=\"rssformtext\" type=\"text\" value=\"\" name=\"q\" /><input class=\"rssformsubmit\" type=\"submit\" value=\"Go\" /></form></p>",
            result.Metadata.Get("textInput"));
    }

    [Fact]
    public void Parse_ElementsOfUnknownNamespacesFallThroughToPlainNames()
    {
        // liferea matches by local name when no handler knows the namespace (RDF depends on it).
        Item item = ParserHarness.SingleItem("<rss xmlns:x=\"urn:unknown\"><channel><item><x:title>Namespaced</x:title></item></channel></rss>");
        Assert.Equal("Namespaced", item.Title);
    }
}
