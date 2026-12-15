using Crea.Core.Model;

namespace Crea.Parsing.Tests;

/// <summary>Atom 1.0. The first three tests are liferea's src/tests/parse_atom.c.</summary>
public sealed class AtomFormatTests
{
    private const string Feed = "<feed xmlns=\"http://www.w3.org/2005/Atom\">";

    private static Item Entry(string entryContent, string feedContent = "") =>
        ParserHarness.SingleItem($"{Feed}{feedContent}<entry>{entryContent}</entry></feed>");

    [Fact]
    public void Parse_LifereaBasicFeed()
    {
        FeedParseResult result = ParserHarness.Parse("<?xml version=\"1.0\" encoding=\"utf-8\"?><feed xmlns=\"http://www.w3.org/2005/Atom\"><title>T</title><link href=\"http://localhost\"/><entry><title>i1</title><link href=\"http://localhost/item1.html\"/><summary>D</summary></entry></feed>");

        Assert.Equal(("atom", "T"), (result.Format, result.Title));
        Assert.Equal(new[] { ("homepage", "http://localhost") }, result.Metadata.Entries);
        Item item = Assert.Single(result.Items);
        Assert.Equal(("i1", "D", "http://localhost/item1.html"), (item.Title, item.Description, item.Link));
        Assert.False(item.HasValidTime);
        Assert.Empty(item.Metadata.Entries);
    }

    [Fact]
    public void Parse_LifereaAlternateWinsOverSelf()
    {
        FeedParseResult result = ParserHarness.Parse("<?xml version=\"1.0\" encoding=\"utf-8\"?><feed xmlns=\"http://www.w3.org/2005/Atom\"><title>Bits from Debian</title><link href=\"https://bits.debian.org/\" rel=\"alternate\"/><link href=\"https://bits.debian.org/feeds/atom.xml\" rel=\"self\"/><id>https://bits.debian.org/</id><updated>2025-09-21T13:05:00+02:00</updated><entry><title>Bits From Argentina - August 2025</title><link href=\"https://bits.debian.org/2025/09/bits-from-argentina-august-2025.html\" rel=\"alternate\"/><link href=\"nottobeused\" rel=\"self\"/><published>2025-09-21T13:05:00+02:00</published><updated>2025-09-21T13:05:00+02:00</updated><author><name>Emmanuel Arias</name></author><id>tag:bits.debian.org,2025-09-21:/2025/09/bits-from-argentina-august-2025.html</id><content type=\"html\"><p>DebConf26 is already ...</p></content><category term=\"events\"/><category term=\"debconf26\"/><category term=\"Argentina\"/></entry></feed>");

        Assert.Equal(
            new[] { ("homepage", "https://bits.debian.org/"), ("contentUpdateDate", "2025-09-21T13:05:00+02:00") },
            result.Metadata.Entries);
        Item item = Assert.Single(result.Items);
        Assert.Equal("Bits From Argentina - August 2025", item.Title);
        Assert.Equal("https://bits.debian.org/2025/09/bits-from-argentina-august-2025.html", item.Link);
        Assert.Equal("tag:bits.debian.org,2025-09-21:/2025/09/bits-from-argentina-august-2025.html", item.SourceId);
        Assert.True(item.HasValidTime);
        // Raw (unescaped) markup in type="html" content is not text, so the content is empty;
        // the div carries the base the feed's homepage provided.
        Assert.Equal("<div xmlns=\"http://www.w3.org/1999/xhtml\" xml:base=\"https://bits.debian.org/\"></div>", item.Description);
        Assert.Equal(
            new[]
            {
                ("pubDate", "2025-09-21T13:05:00+02:00"), ("contentUpdateDate", "2025-09-21T13:05:00+02:00"), ("author", "Emmanuel Arias"),
                ("category", "events"), ("category", "debconf26"), ("category", "Argentina"),
            },
            item.Metadata.Entries);
    }

    [Fact]
    public void Parse_LifereaSelfLinkOnly()
    {
        FeedParseResult result = ParserHarness.Parse("<?xml version=\"1.0\" encoding=\"utf-8\"?><feed xmlns=\"http://www.w3.org/2005/Atom\"><title>Bits from Debian</title><link href=\"https://bits.debian.org/feeds/atom.xml\" rel=\"self\"/><id>https://bits.debian.org/</id></feed>");
        Assert.True(result.Success);
        Assert.Empty(result.Items);
        Assert.Equal(new[] { ("homepage", "https://bits.debian.org/feeds/atom.xml") }, result.Metadata.Entries);
    }

    [Theory]
    [InlineData("<summary>One &amp; only</summary>", "One &amp; only")]
    [InlineData("<summary>  First\n\n \n\nSecond &lt;b&gt;  </summary>", "<p>First</p>\n\n<p>Second &lt;b&gt;</p>")]
    [InlineData("<content type=\"html\">&lt;i&gt;x&lt;/i&gt;</content>", "<div xmlns=\"http://www.w3.org/1999/xhtml\"><i>x</i></div>")]
    [InlineData("<content type=\"text/plain\">a &lt; b</content>", "<pre>a &lt; b</pre>")]
    [InlineData("<content type=\"xhtml\"><div xmlns=\"http://www.w3.org/1999/xhtml\"><p>x</p></div></content>", "<div xmlns=\"http://www.w3.org/1999/xhtml\"><div xmlns=\"http://www.w3.org/1999/xhtml\"><p>x</p></div></div>")]
    [InlineData("<summary>S</summary><content src=\"https://example.com/elsewhere\"/>", "S")]
    [InlineData("<summary>S</summary><content type=\"application/pdf\">ignored</content>", "S")]
    public void Parse_ContentAndSummaryConstructs(string elements, string expectedDescription)
    {
        Assert.Equal(expectedDescription, Entry(elements).Description);
    }

    [Theory]
    [InlineData("<title>  Plain &amp; simple </title>", "Plain & simple")]
    [InlineData("<title type=\"html\">&lt;b&gt;Bold&lt;/b&gt; &amp;amp; more</title>", "Bold & more")]
    [InlineData("<title type=\"xhtml\"><div xmlns=\"http://www.w3.org/1999/xhtml\"><b>X</b>HTML</div></title>", "XHTML")]
    [InlineData("<title type=\"bogus\">x</title>", "This attribute was invalidly specified in this Atom feed.")]
    public void Parse_TitlesArePlainText(string element, string expected)
    {
        Assert.Equal(expected, Entry(element).Title);
    }

    [Theory]
    [InlineData("<author><name>Jane</name></author>", "Jane")]
    [InlineData("<author><name>Jane</name><uri>https://jane.example/</uri><email>jane@example.com</email></author>",
        "Jane (<a href=\"https://jane.example/\">Website</a>) - <a href=\"mailto:jane@example.com\">jane@example.com</a>")]
    public void Parse_PersonConstructs(string element, string expected)
    {
        Assert.Equal(expected, Entry(element).Author);
    }

    [Theory]
    [InlineData("<author><uri>https://jane.example/</uri></author>")]
    [InlineData("<author><name>Jane</name><email>a@example.com</email><email>b@example.com</email></author>")]
    public void Parse_InvalidPersonConstructsAreDropped(string element)
    {
        Assert.Null(Entry(element).Author);
    }

    [Fact]
    public void Parse_CategoriesPreferLabelAndHideReaderBookkeeping()
    {
        Item item = Entry("<category term=\"t\" label=\"Label &amp; more\"/><category term=\"read\"/><category term=\"reading-list\"/><category term=\"user/-/label/x\"/><category term=\"kept\"/>");
        Assert.Equal(new[] { "Label &amp; more", "kept" }, item.Metadata.GetValues("category"));
    }

    [Fact]
    public void Parse_LinkRelations()
    {
        Item item = Entry(
            "<link rel=\"replies\" href=\"https://example.com/comments.xml\"/>"
            + "<link rel=\"replies\" type=\"text/html\" href=\"https://example.com/comments.html\"/>"
            + "<link rel=\"enclosure\" type=\"audio/mpeg\" length=\"1337\" href=\"https://example.org/a.mp3\"/>"
            + "<link rel=\"related\" href=\"https://example.com/related\"/><link rel=\"via\" href=\"https://example.com/via\"/>"
            + "<link rel=\"edit\" href=\"https://example.com/edit\"/>");

        Assert.Equal("https://example.com/comments.xml", item.Metadata.Get("commentFeedUri"));
        Assert.Equal([new Enclosure("https://example.org/a.mp3", "audio/mpeg", 1337)], item.Enclosures);
        Assert.Equal("https://example.com/related", item.Metadata.Get("related"));
        Assert.Equal("https://example.com/via", item.Metadata.Get("via"));
        Assert.Equal("https://example.com/edit", item.Link); // unknown relations name the item, as in liferea
    }

    [Fact]
    public void Parse_SelfLinkIsTheItemLinkOnlyWhenFirst()
    {
        Assert.Equal("https://example.com/self", Entry("<link rel=\"self\" href=\"https://example.com/self\"/>").Link);
        Assert.Equal(
            "https://example.com/alternate",
            Entry("<link href=\"https://example.com/alternate\"/><link rel=\"self\" href=\"https://example.com/self\"/>").Link);
    }

    [Fact]
    public void Parse_RelativeLinksResolveAgainstTheFeedHomepage()
    {
        Item item = Entry("<link href=\"posts/1\"/>", "<link href=\"https://example.com/blog/\"/>");
        Assert.Equal("https://example.com/blog/posts/1", item.Link);
    }

    [Fact]
    public void Parse_TheFirstHomepageBecomesTheBaseOfEntryContent()
    {
        Item item = Entry("<content type=\"html\">&lt;img src=\"a.png\"&gt;</content>", "<link href=\"https://example.com/blog/\"/>");
        Assert.Equal("<div xmlns=\"http://www.w3.org/1999/xhtml\" xml:base=\"https://example.com/blog/\"><img src=\"a.png\"></div>", item.Description);
    }

    [Fact]
    public void Parse_AnExistingXmlBaseIsKept()
    {
        Item item = ParserHarness.SingleItem(
            "<feed xmlns=\"http://www.w3.org/2005/Atom\" xml:base=\"https://cdn.example.org/\"><link href=\"https://example.com/\"/>"
            + "<entry><content type=\"html\">x</content></entry></feed>");
        Assert.Equal("<div xmlns=\"http://www.w3.org/1999/xhtml\" xml:base=\"https://cdn.example.org/\">x</div>", item.Description);
    }

    [Fact]
    public void Parse_PublishedWinsOverUpdated()
    {
        Item published = Entry("<updated>2020-01-02T00:00:00Z</updated><published>2020-01-01T00:00:00Z</published>");
        Item updatedOnly = Entry("<updated>2020-01-02T00:00:00Z</updated>");
        Item publishedFirst = Entry("<published>2020-01-01T00:00:00Z</published><updated>2020-01-02T00:00:00Z</updated>");

        Assert.Equal(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), published.Time);
        Assert.Equal(new DateTimeOffset(2020, 1, 2, 0, 0, 0, TimeSpan.Zero), updatedOnly.Time);
        Assert.Equal(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), publishedFirst.Time);
    }

    [Fact]
    public void Parse_FeedMetadata()
    {
        FeedParseResult result = ParserHarness.Parse(
            Feed + "<subtitle>Sub</subtitle><rights>CC</rights><icon>https://example.com/i.ico</icon><logo>https://example.com/l.png</logo>"
            + "<author><name>Ann</name></author><category term=\"news\"/>"
            + "<generator uri=\"https://gen.example/\" version=\"2.0\">Gen</generator></feed>");

        Assert.Equal("Sub", result.Metadata.Get("description"));
        Assert.Equal("CC", result.Metadata.Get("copyright"));
        Assert.Equal("https://example.com/i.ico", result.Metadata.Get("icon"));
        Assert.Equal("https://example.com/l.png", result.Metadata.Get("imageUrl"));
        Assert.Equal("Ann", result.Metadata.Get("author"));
        Assert.Equal("news", result.Metadata.Get("category"));
        Assert.Equal("<a href=\"https://gen.example/\">Gen 2.0</a>", result.Metadata.Get("feedgenerator"));
    }

    [Fact]
    public void Parse_GeneratorWithoutVersionOrUriIsStored()
    {
        // liferea stored a null value here.
        FeedParseResult result = ParserHarness.Parse(Feed + "<generator>Plain</generator></feed>");
        Assert.Equal("Plain", result.Metadata.Get("feedgenerator"));
    }

    [Fact]
    public void Parse_EntriesComeNewestFirstKeepingDocumentOrderForEqualDates()
    {
        FeedParseResult result = ParserHarness.Parse(
            Feed + "<updated>2020-01-01T00:00:00Z</updated>"
            + "<entry><title>old</title><published>2019-01-01T00:00:00Z</published></entry>"
            + "<entry><title>undated-1</title></entry>"
            + "<entry><title>new</title><published>2021-01-01T00:00:00Z</published></entry>"
            + "<entry><title>undated-2</title></entry></feed>");

        Assert.Equal(new[] { "new", "undated-1", "undated-2", "old" }, result.Items.Select(static i => i.Title));
    }

    [Fact]
    public void Parse_ElementsOutsideAtomAndKnownExtensionsAreIgnored()
    {
        Item item = Entry("<title>T</title><x:title xmlns:x=\"urn:unknown\">Other</x:title>");
        Assert.Equal("T", item.Title);
    }
}
