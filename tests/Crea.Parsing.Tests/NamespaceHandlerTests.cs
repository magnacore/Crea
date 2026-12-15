using Crea.Core.Model;

namespace Crea.Parsing.Tests;

/// <summary>RSS/Atom extension namespaces (liferea's parsers/ns_*.c).</summary>
public sealed class NamespaceHandlerTests
{
    /// <summary>A YouTube channel feed as YouTube serves it (synthetic channel and video).</summary>
    private const string YouTubeFeed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <feed xmlns:yt="http://www.youtube.com/xml/schemas/2015" xmlns:media="http://search.yahoo.com/mrss/" xmlns="http://www.w3.org/2005/Atom">
         <link rel="self" href="https://www.youtube.com/feeds/videos.xml?channel_id=UCexample0000000000000a"/>
         <id>yt:channel:example0000000000000a</id>
         <yt:channelId>example0000000000000a</yt:channelId>
         <title>Example Channel</title>
         <link rel="alternate" href="https://www.youtube.com/channel/UCexample0000000000000a"/>
         <author><name>Example Channel</name><uri>https://www.youtube.com/channel/UCexample0000000000000a</uri></author>
         <published>2015-01-01T00:00:00+00:00</published>
         <entry>
          <id>yt:video:abcDEF12345</id>
          <yt:videoId>abcDEF12345</yt:videoId>
          <yt:channelId>UCexample0000000000000a</yt:channelId>
          <title>Video &amp; Title</title>
          <link rel="alternate" href="https://www.youtube.com/watch?v=abcDEF12345"/>
          <author><name>Example Channel</name><uri>https://www.youtube.com/channel/UCexample0000000000000a</uri></author>
          <published>2026-09-01T10:00:00+00:00</published>
          <updated>2026-09-02T11:00:00+00:00</updated>
          <media:group>
           <media:title>Video &amp; Title</media:title>
           <media:content url="https://www.youtube.com/v/abcDEF12345?version=3" type="application/x-shockwave-flash" width="640" height="390"/>
           <media:thumbnail url="https://i1.ytimg.com/vi/abcDEF12345/hqdefault.jpg" width="480" height="360"/>
           <media:description>First line &amp; more
        Second line https://example.com/link</media:description>
           <media:community>
            <media:starRating count="42" average="5.00" min="1" max="5"/>
            <media:statistics views="1234"/>
           </media:community>
          </media:group>
         </entry>
        </feed>
        """;

    [Fact]
    public void YouTube_FeedYieldsThumbnailAndDescription()
    {
        FeedParseResult result = ParserHarness.Parse(YouTubeFeed, "https://www.youtube.com/feeds/videos.xml?channel_id=UCexample0000000000000a");
        Item video = Assert.Single(result.Items);

        Assert.Equal(("atom", "Example Channel"), (result.Format, result.Title));
        Assert.Equal("https://www.youtube.com/channel/UCexample0000000000000a", result.Metadata.Get("homepage"));
        Assert.Equal("Video & Title", video.Title);
        Assert.Equal("https://www.youtube.com/watch?v=abcDEF12345", video.Link);
        Assert.Equal(("yt:video:abcDEF12345", true), (video.SourceId, video.HasValidGuid));
        Assert.Equal(new DateTimeOffset(2026, 9, 1, 10, 0, 0, TimeSpan.Zero), video.Time);

        Assert.Equal("https://i1.ytimg.com/vi/abcDEF12345/hqdefault.jpg", video.Metadata.Get("mediathumbnail"));
        Assert.Equal("First line & more\nSecond line https://example.com/link", video.Metadata.Get("mediadescription"));
        Assert.Equal([new Enclosure("https://www.youtube.com/v/abcDEF12345?version=3", "application/x-shockwave-flash", null, 640, 390)], video.Enclosures);
        Assert.Equal(("42", "5.00", "5"), (video.Metadata.Get("mediastarRatingcount"), video.Metadata.Get("mediastarRatingavg"), video.Metadata.Get("mediastarRatingmax")));
        Assert.Equal("1234", video.Metadata.Get("mediaviews"));
        Assert.Null(video.Description); // YouTube entries carry no content or summary
    }

    [Fact]
    public void Media_IsFoundByPrefixUnderAnUnregisteredUri()
    {
        Item item = ParserHarness.SingleItem("<rss xmlns:media=\"urn:some-other-mrss\"><channel><item><media:thumbnail url=\"https://example.com/t.jpg\"/></item></channel></rss>");
        Assert.Equal("https://example.com/t.jpg", item.Metadata.Get("mediathumbnail"));
    }

    [Fact]
    public void Media_IsFoundByTheYahooUriUnderAnotherPrefix()
    {
        // liferea found Yahoo's URI only through the "media" prefix.
        Item item = ParserHarness.SingleItem("<rss xmlns:m=\"http://search.yahoo.com/mrss/\"><channel><item><m:thumbnail url=\"https://example.com/t.jpg\"/></item></channel></rss>");
        Assert.Equal("https://example.com/t.jpg", item.Metadata.Get("mediathumbnail"));
    }

    [Fact]
    public void Media_GravatarsAndImagesInTheDescriptionAreNotEnclosures()
    {
        Item item = ParserHarness.SingleItem(
            "<rss xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><item><description>&lt;img src=\"https://example.com/in.png\"&gt;</description>"
            + "<media:content url=\"https://www.gravatar.com/avatar/x\" medium=\"image\"/>"
            + "<media:content url=\"https://example.com/in.png\" medium=\"image\"/></item></channel></rss>");

        Assert.Equal("https://www.gravatar.com/avatar/x", item.Metadata.Get("gravatar"));
        Assert.Empty(item.Enclosures);
    }

    [Fact]
    public void Media_RelativeContentResolvesAgainstTheHomepage()
    {
        Item item = ParserHarness.SingleItem(
            "<rss xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><link>https://example.com/show/</link>"
            + "<item><media:content url=\"ep1.mp3\" type=\"audio/mpeg\" fileSize=\"99\"/></item></channel></rss>");
        Assert.Equal([new Enclosure("https://example.com/show/ep1.mp3", "audio/mpeg", 99)], item.Enclosures);
    }

    [Fact]
    public void Media_ZeroStatisticsAndRatingsWithoutAverageAreSkipped()
    {
        Item item = ParserHarness.SingleItem(
            "<rss xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><item><media:statistics views=\"0\" favorites=\"3\"/>"
            + "<media:starRating count=\"5\"/></item></channel></rss>");
        Assert.Null(item.Metadata.Get("mediaviews"));
        Assert.Equal("3", item.Metadata.Get("mediaFavourites"));
        Assert.Null(item.Metadata.Get("mediastarRatingcount"));
    }

    // Enclosure discovery cases from liferea's src/tests/parse_enclosure.c.
    public static TheoryData<string, Enclosure[]> EnclosureCases => new()
    {
        {
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><feed xmlns=\"http://www.w3.org/2005/Atom\"><title>T</title><link href=\"http://localhost\"/><entry><title>i1</title><link href=\"http://localhost/item1.html\"/><summary>D</summary><link rel=\"enclosure\" type=\"audio/mpeg\" length=\"1337\" href=\"http://example.org/audio/ph34r_my_podcast.mp3\"/></entry></feed>",
            [new("http://example.org/audio/ph34r_my_podcast.mp3", "audio/mpeg", 1337)]
        },
        {
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><feed xmlns=\"http://www.w3.org/2005/Atom\"><title>T</title><link href=\"http://localhost\"/><entry><title>i1</title><link href=\"http://localhost/item1.html\"/><summary>D</summary><link rel=\"enclosure\" type=\"audio/mpeg\" length=\"1337\" href=\"http://example.org/audio/ph34r_my_podcast.mp3\"/><link rel=\"enclosure\" type=\"audio/mpeg\" length=\"1337\" href=\"http://example.org/audio/ph34r_my_podcast2.mp3\"/></entry></feed>",
            [new("http://example.org/audio/ph34r_my_podcast.mp3", "audio/mpeg", 1337), new("http://example.org/audio/ph34r_my_podcast2.mp3", "audio/mpeg", 1337)]
        },
        {
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"2.0\" xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><title>T</title><link>http://localhost</link><item><title>i1</title><link>http://localhost/item1.html</link><description>D</description><media:content url=\"https://example.com/cool.ogg\" type=\"audio/ogg\"/></item></channel></rss>",
            [new("https://example.com/cool.ogg", "audio/ogg")]
        },
        {
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"2.0\" xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><title>T</title><link>http://localhost</link><item><title>i1</title><link>http://localhost/item1.html</link><description>D</description><media:content url=\"https://example.com/cool.mp4\" type=\"video/mp4\" width=\"400\" height=\"300\"/></item></channel></rss>",
            [new("https://example.com/cool.mp4", "video/mp4", null, 400, 300)]
        },
        {
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"2.0\" xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><title>T</title><link>http://localhost</link><item><title>i1</title><link>http://localhost/item1.html</link><description>D</description><media:content url=\"https://example.com/cool.mp4\" type=\"video/mp4\" width=\"400\" height=\"300\"/><media:content url=\"https://example.com/cool.ogg\" type=\"audio/ogg\"/></item></channel></rss>",
            [new("https://example.com/cool.mp4", "video/mp4", null, 400, 300), new("https://example.com/cool.ogg", "audio/ogg")]
        },
        {
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"1.0\"><channel><title>T</title><link>http://localhost</link><item><title>i1</title><link>http://localhost/item1.html</link><description>D</description><enclosure url=\"https://example.com/cool.ogg\" type=\"audio/ogg\" length=\"1337\"/></item></channel></rss>",
            [new("https://example.com/cool.ogg", "audio/ogg", 1337)]
        },
    };

    [Theory]
    [MemberData(nameof(EnclosureCases))]
    public void Enclosures_AreDiscoveredAsInLiferea(string feed, Enclosure[] expected)
    {
        Item item = ParserHarness.SingleItem(feed);
        Assert.True(item.HasEnclosure);
        Assert.Equal(expected, item.Enclosures);
    }

    [Fact]
    public void Enclosures_MediaDescriptionDivKeepsTheMediaNamespace()
    {
        // liferea's expected description for the media cases.
        Item item = ParserHarness.SingleItem("<rss version=\"2.0\" xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><item><description>D</description></item></channel></rss>");
        Assert.Equal("<div xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:media=\"http://search.yahoo.com/mrss/\">D</div>", item.Description);
    }

    [Fact]
    public void DublinCore_ItemDateTitleAndMetadata()
    {
        Item item = ParserHarness.SingleItem(
            "<rss xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><channel><item><dc:date>2014-11-05T19:00:00+01:00</dc:date>"
            + "<dc:title>DC title</dc:title><dc:creator>Ann</dc:creator><dc:subject>topic</dc:subject><dc:rights>CC</dc:rights><dc:type>  </dc:type></item></channel></rss>");

        Assert.Equal(1415210400, item.Time?.ToUnixTimeSeconds());
        Assert.True(item.HasValidTime);
        Assert.Equal("DC title", item.Title);
        Assert.Equal(new[] { ("creator", "Ann"), ("category", "topic"), ("copyright", "CC") }, item.Metadata.Entries);
    }

    [Fact]
    public void DublinCore_ChannelMetadataIgnoresBlankValues()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<rss xmlns:dc=\"http://purl.org/dc/elements/1.0/\"><channel><dc:title>Feed</dc:title><dc:publisher>Pub</dc:publisher><dc:language> </dc:language></channel></rss>");
        Assert.Equal(new[] { ("feedTitle", "Feed"), ("publisher", "Pub") }, result.Metadata.Entries);
    }

    [Fact]
    public void Slash_SectionDepartmentAndNonZeroComments()
    {
        Item withComments = ParserHarness.SingleItem(
            "<rss xmlns:slash=\"http://purl.org/rss/1.0/modules/slash/\"><channel><item><slash:section>news</slash:section>"
            + "<slash:department>dept</slash:department><slash:comments>7</slash:comments></item></channel></rss>");
        Item noComments = ParserHarness.SingleItem(
            "<rss xmlns:slash=\"http://purl.org/rss/1.0/modules/slash/\"><channel><item><slash:comments>0</slash:comments></item></channel></rss>");

        Assert.Equal(new[] { ("slashSection", "news"), ("slashDepartment", "dept"), ("slashComments", "7") }, withComments.Metadata.Entries);
        Assert.Empty(noComments.Metadata.Entries);
    }

    [Theory]
    [InlineData("hourly", 60)]
    [InlineData("daily", 1440)]
    [InlineData("weekly", 10080)]
    [InlineData("monthly", 43200)] // 30 days; liferea had 30 weeks
    [InlineData("yearly", 525600)]
    [InlineData("sometimes", 0)]
    public void Syndication_UpdatePeriod(string period, int minutes)
    {
        FeedParseResult result = ParserHarness.Parse(
            $"<rss xmlns:sy=\"http://purl.org/rss/1.0/modules/syndication/\"><channel><sy:updatePeriod>{period}</sy:updatePeriod><sy:updateFrequency>2</sy:updateFrequency></channel></rss>");
        Assert.Equal(minutes, result.SynPeriod);
        Assert.Equal(2, result.SynFrequency);
    }

    [Fact]
    public void Admin_ResourcesAndMissingResource()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<rss xmlns:admin=\"http://webns.net/mvcb/\" xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><channel>"
            + "<admin:errorReportsTo rdf:resource=\"mailto:e@example.com\"/><admin:generatorAgent rdf:resource=\"https://gen.example/\"/>"
            + "<admin:errorReportsTo/></channel></rss>");
        Assert.Equal(new[] { ("errorReportsTo", "mailto:e@example.com"), ("feedgeneratorUri", "https://gen.example/") }, result.Metadata.Entries);
    }

    [Fact]
    public void CreativeCommons_LicenseLinkIsEscaped()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<rss xmlns:creativeCommons=\"http://backend.userland.com/creativeCommonsRssModule\"><channel>"
            + "<creativeCommons:license>https://cc.example/?a=1&amp;b=\"2\"</creativeCommons:license><creativeCommons:License/>"
            + "<item><creativeCommons:license/></item></channel></rss>");
        Assert.Equal("<a href=\"https://cc.example/?a=1&amp;b=&quot;2&quot;\">https://cc.example/?a=1&amp;b=&quot;2&quot;</a>", result.Metadata.Get("license"));
        Assert.Equal("Creative Commons", result.Items[0].Metadata.Get("license"));
    }

    [Theory]
    [InlineData("commentRss")]
    [InlineData("commentRSS")]
    public void WellFormedWeb_CommentFeed(string element)
    {
        Item item = ParserHarness.SingleItem($"<rss xmlns:wfw=\"http://wellformedweb.org/CommentAPI\"><channel><item><wfw:{element}>https://example.com/c.xml</wfw:{element}></item></channel></rss>");
        Assert.Equal("https://example.com/c.xml", item.Metadata.Get("commentFeedUri"));
    }

    [Fact]
    public void ITunes_ItemTags()
    {
        Item item = ParserHarness.SingleItem(
            "<rss xmlns:itunes=\"http://www.itunes.com/dtds/podcast-1.0.dtd\"><channel><item><itunes:author>Host</itunes:author>"
            + "<itunes:summary>Episode notes</itunes:summary><itunes:image href=\"https://example.com/ep.jpg\"/>"
            + "<itunes:keywords>tech, news,,  science,</itunes:keywords></item></channel></rss>");

        Assert.Equal("Host", item.Author);
        Assert.Equal("<div xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:itunes=\"http://www.itunes.com/dtds/podcast-1.0.dtd\">Episode notes</div>", item.Description);
        Assert.Equal("https://example.com/ep.jpg", item.Metadata.Get("mediathumbnail"));
        Assert.Equal(new[] { "tech", "news", "science" }, item.Metadata.GetValues("category"));
    }

    [Fact]
    public void ITunes_ChannelSummaryReplacesOnlyAShorterDescription()
    {
        FeedParseResult longer = ParserHarness.Parse(
            "<rss xmlns:itunes=\"http://www.itunes.com/dtds/podcast-1.0.dtd\"><channel><description>D</description><itunes:summary>A much longer summary</itunes:summary>"
            + "<itunes:category text=\"Technology\"/><itunes:image href=\"https://example.com/show.jpg\"/></channel></rss>");
        Assert.Contains("A much longer summary", longer.Metadata.Get("description"), StringComparison.Ordinal);
        Assert.Equal("Technology", longer.Metadata.Get("category"));
        Assert.Equal("https://example.com/show.jpg", longer.Metadata.Get("imageUrl"));

        FeedParseResult shorter = ParserHarness.Parse(
            "<rss xmlns:itunes=\"http://www.itunes.com/dtds/podcast-1.0.dtd\"><channel><description>A much longer description</description><itunes:subtitle>S</itunes:subtitle></channel></rss>");
        Assert.Contains("A much longer description", shorter.Metadata.Get("description"), StringComparison.Ordinal);
    }

    [Fact]
    public void ITunes_IsNotSupportedInAtom()
    {
        Item item = ParserHarness.SingleItem(
            "<feed xmlns=\"http://www.w3.org/2005/Atom\" xmlns:itunes=\"http://www.itunes.com/dtds/podcast-1.0.dtd\"><entry><itunes:author>Host</itunes:author></entry></feed>");
        Assert.Null(item.Author);
    }

    [Fact]
    public void Trackback_AboutAttributeOrText()
    {
        Item rss1 = ParserHarness.SingleItem(
            "<rss xmlns:trackback=\"http://madskills.com/public/xml/rss/module/trackback/\"><channel><item><trackback:about about=\"https://a.example/\"/><trackback:ping>x</trackback:ping></item></channel></rss>");
        Item rss2 = ParserHarness.SingleItem(
            "<rss xmlns:trackback=\"http://madskills.com/public/xml/rss/module/trackback/\"><channel><item><trackback:about>https://b.example/</trackback:about></item></channel></rss>");
        Assert.Equal(new[] { ("related", "https://a.example/") }, rss1.Metadata.Entries);
        Assert.Equal("https://b.example/", rss2.Metadata.Get("related"));
    }

    [Fact]
    public void GeoRssAndSource()
    {
        FeedParseResult result = ParserHarness.Parse(
            "<rss xmlns:georss=\"http://www.georss.org/georss\" xmlns:source=\"http://source.scripting.com/\"><channel>"
            + "<source:blogroll>https://example.com/blogroll.opml</source:blogroll><item><georss:point>45.256 -71.92</georss:point></item></channel></rss>");
        Assert.Equal("https://example.com/blogroll.opml", result.Metadata.Get("blogroll"));
        Assert.Equal("45.256 -71.92", result.Items[0].Metadata.Get("point"));
    }
}
