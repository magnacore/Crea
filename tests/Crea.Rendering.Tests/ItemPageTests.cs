using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Crea.Core.Model;
using Crea.Parsing;

namespace Crea.Rendering.Tests;

/// <summary>The item page (liferea's item template and htmlview.js load_item).</summary>
public sealed class ItemPageTests
{
    private static readonly PageOptions Dark = new(PageTheme.Dark, ViewportWidth: 800);

    /// <summary>A YouTube channel feed as YouTube serves it (the Parsing tests' synthetic fixture).</summary>
    private const string YouTubeFeed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <feed xmlns:yt="http://www.youtube.com/xml/schemas/2015" xmlns:media="http://search.yahoo.com/mrss/" xmlns="http://www.w3.org/2005/Atom">
         <title>Example Channel</title>
         <link rel="alternate" href="https://www.youtube.com/channel/UCexample0000000000000a"/>
         <entry>
          <id>yt:video:abcDEF12345</id>
          <title>Video &amp; Title</title>
          <link rel="alternate" href="https://www.youtube.com/watch?v=abcDEF12345"/>
          <published>2026-09-01T10:00:00+00:00</published>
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

    private static Item NewItem(string title = "A title", string? description = "<p>Body text</p>", string? link = "https://site.example/post")
    {
        Item item = new() { Title = title, Link = link, Id = 7, NodeId = "feednod", ParentNodeId = "feednod", SourceId = "guid", HasValidGuid = true };
        item.SetDescription(description);
        return item;
    }

    private static (RenderedPage Page, IHtmlDocument Document) Render(Item item, string? feedTitle = "The Feed", bool ignoreComments = false, PageOptions? options = null, string? baseUrl = "https://site.example/")
    {
        RenderedPage page = ItemPage.Render(new ItemView(item, feedTitle, ignoreComments, baseUrl, ["Other Feed"]), options ?? Dark);
        return (page, new HtmlParser().ParseDocument(page.Html));
    }

    private static IElement Description(IHtmlDocument document) => document.GetElementById("description")!;

    [Fact]
    public void YouTubeItemsShowTheThumbnailAndTheVideoDescription()
    {
        Item video = Assert.Single(new FeedParser().Parse(new FeedParseRequest(YouTubeFeed, "https://www.youtube.com/feeds/videos.xml?channel_id=x", new MetadataList())).Items);

        (RenderedPage page, IHtmlDocument document) = Render(video, baseUrl: "https://www.youtube.com/channel/UCexample0000000000000a");

        IElement image = Assert.Single(document.QuerySelectorAll("#description img"));
        Assert.Equal("https://i1.ytimg.com/vi/abcDEF12345/hqdefault.jpg", image.GetAttribute("src"));
        IElement text = document.QuerySelector("#description div.mediaDescription")!;
        Assert.Contains("First line & more", text.TextContent, StringComparison.Ordinal);
        Assert.Contains("Second line https://example.com/link", text.TextContent, StringComparison.Ordinal);
        Assert.Contains("5.00 ⭐ (42 votes)", document.QuerySelector(".metaHeader")!.TextContent, StringComparison.Ordinal);
        Assert.Contains("1234 Views", document.QuerySelector(".metaHeader")!.TextContent, StringComparison.Ordinal); // liferea's "mediaViews" never matched
        Assert.Equal("Video & Title", page.Title);
    }

    [Fact]
    public void AMediaDescriptionTheItemAlreadySaysIsNotRepeated()
    {
        Item item = NewItem(description: "<p>The same words</p>");
        item.Metadata.Set("mediadescription", "The  same\nwords");
        (_, IHtmlDocument document) = Render(item);
        Assert.Null(document.QuerySelector("div.mediaDescription"));
    }

    [Fact]
    public void TheHeaderShowsTheItemsMetadata()
    {
        Item item = NewItem();
        item.Metadata.Set("author", "<b>Jane</b><img src=x onerror=alert(1)><script>alert(2)</script>");
        item.Metadata.Set("via", "https://via.example/");
        item.Metadata.Append("category", "News");
        item.Metadata.Append("category", "Tech <b>");
        item.Metadata.Set("slashSection", "science");
        item.Metadata.Set("slashDepartment", "fun-dept");
        item.Metadata.Set("slashComments", "12");
        item.Metadata.Set("mediaFavourites", "3");
        item.Metadata.Set("mediastarRatingcount", "9"); // without an average: no rating

        (_, IHtmlDocument document) = Render(item);

        IElement header = document.QuerySelector("header")!;
        Assert.Equal("The Feed", header.QuerySelector(".feedTitle")!.TextContent);
        IElement title = header.QuerySelector("h1 a")!;
        Assert.Equal(("A title", "https://site.example/post"), (title.TextContent, title.GetAttribute("href")));
        string meta = header.QuerySelector(".metaHeader")!.InnerHtml;
        Assert.Contains("<b>Jane</b>", meta, StringComparison.Ordinal); // liferea inserted the author raw, outside DOMPurify's reach
        Assert.DoesNotContain("onerror", meta, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", meta, StringComparison.Ordinal);
        Assert.Equal("https://via.example/", header.QuerySelector(".metaHeader a")!.GetAttribute("href"));
        Assert.Equal(["News", "Tech <b>"], header.QuerySelectorAll(".category").Select(static category => category.TextContent));
        Assert.Contains("12 Comments", meta, StringComparison.Ordinal);
        Assert.Contains("3 Likes", meta, StringComparison.Ordinal);
        Assert.DoesNotContain("votes", meta, StringComparison.Ordinal);
        Assert.Equal("science", header.QuerySelector(".slash .slashValue")!.TextContent);
        Assert.Contains("fun-dept", header.QuerySelector(".slash")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCreatorStandsInForAMissingAuthor()
    {
        Item item = NewItem();
        item.Metadata.Set("creator", "Joe");
        (_, IHtmlDocument document) = Render(item);
        Assert.Contains("Creator: Joe", document.QuerySelector(".metaHeader")!.TextContent, StringComparison.Ordinal);

        item.Metadata.Set("author", "Ann");
        (_, document) = Render(item);
        Assert.DoesNotContain("Joe", document.QuerySelector(".metaHeader")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AnItemWithoutTitleLinksToThePost()
    {
        (_, IHtmlDocument document) = Render(NewItem(title: string.Empty, description: "<p><img src=\"https://site.example/a.png\"></p><p>Text</p>"));
        IElement link = document.QuerySelector("h1 a.missingTitle")!;
        Assert.Equal("Link to post", link.TextContent);
        Assert.NotNull(document.QuerySelector("#description img")); // an element without text is not the empty title
    }

    [Fact]
    public void TheDescriptionIsSanitizedAndLazyImagesLoad()
    {
        (_, IHtmlDocument document) = Render(NewItem(description: "<p onclick=\"x()\">Hi <a href=\"javascript:alert(1)\">x</a><img data-src=\"/lazy.png\"><iframe src=\"https://evil.example\"></iframe></p><script>alert(1)</script>"));
        IElement description = Description(document);
        Assert.DoesNotContain("onclick", description.InnerHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript:", description.InnerHtml, StringComparison.Ordinal);
        Assert.Null(description.QuerySelector("script, iframe"));
        Assert.Equal("https://site.example/lazy.png", description.QuerySelector("img")!.GetAttribute("src"));
    }

    [Theory]
    [InlineData("Just text <b>bold</b>", true)]
    [InlineData("<p>One paragraph</p>", false)]
    [InlineData("<div>A block</div>text", false)]
    public void InlineDescriptionsGetAnOuterParagraph(string description, bool wrapped)
    {
        (_, IHtmlDocument document) = Render(NewItem(description: description));
        IElement element = Description(document);
        Assert.Equal(wrapped, element.Children.Length == 1 && element.Children[0].LocalName == "p" && element.Children[0].TextContent != "One paragraph");
        Assert.Null(element.QuerySelector("p p"));
        Assert.DoesNotContain(element.QuerySelectorAll("p"), static paragraph => paragraph.InnerHtml.Trim().Length == 0); // a paragraph around blocks falls apart into empty ones
    }

    [Fact]
    public void AnElementRepeatingTheTitleIsDropped()
    {
        (_, IHtmlDocument document) = Render(NewItem(title: "Same Title", description: "<div><h2><span>Same Title</span></h2><p>Rest</p></div>"));
        IElement description = Description(document);
        Assert.DoesNotContain("Same Title", description.TextContent, StringComparison.Ordinal);
        Assert.NotNull(description.QuerySelector("h2")); // only the innermost element goes
    }

    [Fact]
    public void TheLargestImageEnclosureThatFitsIsShown()
    {
        Item item = NewItem(description: "<p>No images</p>");
        item.AddEnclosure(new Enclosure("https://img.example/small.jpg", "image/jpeg", width: 300));
        item.AddEnclosure(new Enclosure("https://img.example/fits.jpg", "image/jpeg", width: 780));
        item.AddEnclosure(new Enclosure("https://img.example/too-wide.jpg", "image/jpeg", width: 2000));
        item.AddEnclosure(new Enclosure("https://img.example/untyped.bin"));
        item.Metadata.Set("mediathumbnail", "https://img.example/thumb.jpg");

        (_, IHtmlDocument document) = Render(item);

        Assert.Equal("https://img.example/fits.jpg", Description(document).QuerySelector("img")!.GetAttribute("src")); // liferea let the untyped one win
    }

    [Theory]
    [InlineData(true, false, "https://img.example/thumb.jpg")]
    [InlineData(false, true, "https://www.gravatar.com/avatar/x")]
    [InlineData(false, false, "https://img.example/untyped.bin")]
    public void FallbackImagesInLifereasOrder(bool thumbnail, bool gravatar, string expected)
    {
        Item item = NewItem(description: "<p>No images</p>");
        item.AddEnclosure(new Enclosure("https://img.example/untyped.bin"));
        if (thumbnail)
        {
            item.Metadata.Set("mediathumbnail", "https://img.example/thumb.jpg");
        }

        if (gravatar)
        {
            item.Metadata.Set("gravatar", "https://www.gravatar.com/avatar/x");
        }

        (_, IHtmlDocument document) = Render(item);
        Assert.Equal(expected, Description(document).QuerySelector("img")!.GetAttribute("src"));
    }

    [Fact]
    public void NoFallbackImageWhenTheItemHasOneOrTheAddressIsNotWeb()
    {
        Item withImage = NewItem(description: "<p><img src=\"https://site.example/own.png\"></p>");
        withImage.Metadata.Set("mediathumbnail", "https://img.example/thumb.jpg");
        Assert.Single(Render(withImage).Document.QuerySelectorAll("img"));

        Item local = NewItem(description: "<p>Text</p>");
        local.Metadata.Set("mediathumbnail", "file:///etc/passwd");
        Assert.Empty(Render(local).Document.QuerySelectorAll("img"));
    }

    [Fact]
    public void AudioAndVideoEnclosuresGetPlayers()
    {
        Item item = NewItem();
        item.AddEnclosure(new Enclosure("https://cdn.example/a.mp3", "audio/mpeg"));
        item.AddEnclosure(new Enclosure("https://cdn.example/b.ogg", "audio/ogg"));
        item.AddEnclosure(new Enclosure("https://cdn.example/c.mp4", "video/mp4"));
        item.AddEnclosure(new Enclosure("file:///etc/d.mp4", "video/mp4"));

        (_, IHtmlDocument document) = Render(item);

        IElement audio = document.QuerySelector("#enclosureAudio audio")!;
        Assert.Equal(("https://cdn.example/a.mp3", "none"), (audio.GetAttribute("src"), audio.GetAttribute("preload")));
        Assert.Equal(["https://cdn.example/a.mp3", "https://cdn.example/b.ogg"], document.QuerySelectorAll("#enclosureAudio option").Select(static option => option.GetAttribute("value")));
        Assert.Equal("https://cdn.example/c.mp4", document.QuerySelector("#enclosureVideo video")!.GetAttribute("src"));
        Assert.Null(document.QuerySelector("#enclosureVideo select")); // one usable video only
    }

    [Fact]
    public void CommentsFromTheCommentFeed()
    {
        Item item = NewItem();
        item.Metadata.Set("commentsUri", "https://site.example/post#comments");
        item.Metadata.Set("commentFeedJson", "{\"items\":[{\"title\":\"Nice\",\"description\":\"<b>Great</b><script>x</script>\"}],\"status\":\"ok\"}");

        (_, IHtmlDocument document) = Render(item);

        Assert.Equal("https://site.example/post#comments", document.QuerySelector("#item_comments h2 a")!.GetAttribute("href"));
        Assert.Contains("(1)", document.QuerySelector("#item_comments h2")!.TextContent, StringComparison.Ordinal);
        Assert.Equal("Nice", document.QuerySelector(".comment_title")!.TextContent);
        Assert.Equal("<b>Great</b>", document.QuerySelector(".comment_body")!.InnerHtml);
    }

    [Theory]
    [InlineData("{\"items\":[],\"status\":\"fetching\"}", "Loading comments")]
    [InlineData("{\"items\":[],\"status\":\"error\",\"error\":\"HTTP 404\"}", "The comments could not be loaded: HTTP 404")]
    public void CommentStatesAreShown(string json, string expected)
    {
        Item item = NewItem();
        item.Metadata.Set("commentFeedJson", json);
        (_, IHtmlDocument document) = Render(item);
        Assert.Contains(expected, document.QuerySelector(".commentsStatus")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void FeedsIgnoringCommentsShowOnlyTheLink()
    {
        Item item = NewItem();
        item.Metadata.Set("commentsUri", "https://site.example/c");
        item.Metadata.Set("commentFeedJson", "{\"items\":[{\"title\":\"Nice\",\"description\":\"x\"}],\"status\":\"ok\"}");
        (_, IHtmlDocument document) = Render(item, ignoreComments: true);
        Assert.Null(document.GetElementById("item_comments"));
        Assert.Equal("https://site.example/c", document.QuerySelector("#content p a")!.GetAttribute("href"));
    }

    [Fact]
    public void GopherItemsAreMonospacedWithLinkedAddresses()
    {
        Item item = NewItem(description: "<pre>See gopher://hole.example/1/ and <a href=\"https://web.example/x\">https://web.example/x</a></pre>", link: "gopher://hole.example/0/text");
        (_, IHtmlDocument document) = Render(item, baseUrl: null);
        IElement content = document.GetElementById("content")!;
        Assert.Contains("gopher", content.ClassList);
        Assert.Equal(["gopher://hole.example/1/", "https://web.example/x"], content.QuerySelectorAll("a").Select(static link => link.GetAttribute("href")));
    }

    [Fact]
    public void TinySvgsGoAndLargerOnesGetTheirSize()
    {
        (_, IHtmlDocument document) = Render(NewItem(description: "<p>x</p><svg viewBox=\"0 0 20 20\"><path d=\"M0 0\"/></svg><svg viewBox=\"0 0 300 150\"><rect width=\"10\" height=\"10\"/></svg><svg width=\"16\" height=\"16\"></svg><div><picture> </picture></div>"));
        Assert.Null(Description(document).QuerySelector("picture")); // an empty media wrapper
        IElement svg = Assert.Single(Description(document).QuerySelectorAll("svg"));
        Assert.Equal(("300", "150"), (svg.GetAttribute("width"), svg.GetAttribute("height"))); // liferea set "heigth"
    }

    [Fact]
    public void AnExtractedArticleReplacesAShorterDescription()
    {
        string paragraph = "<p>" + string.Concat(Enumerable.Repeat("This is the long article text that readers want to see. ", 20)) + "</p>";
        Item item = NewItem(title: "Short", description: "<p>Teaser</p>");
        item.Metadata.Set("richContent", "<nav><a href=\"/\">Home</a></nav><article><h1>The Real Article Title</h1>" + paragraph + paragraph + "</article><footer>Copyright</footer>");

        (RenderedPage page, IHtmlDocument document) = Render(item);

        Assert.Contains("long article text", Description(document).TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Teaser", Description(document).TextContent, StringComparison.Ordinal);
        Assert.Equal("The Real Article Title", page.Title);
    }

    [Fact]
    public void ALongerDescriptionStaysOverAShortArticle()
    {
        string longDescription = "<p>" + string.Concat(Enumerable.Repeat("Feed text. ", 300)) + "</p>";
        Item item = NewItem(description: longDescription);
        item.Metadata.Set("richContent", "<article><p>" + string.Concat(Enumerable.Repeat("Page text. ", 30)) + "</p></article>");
        (_, IHtmlDocument document) = Render(item);
        Assert.Contains("Feed text.", Description(document).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void RightToLeftItemsAreMarked()
    {
        (_, IHtmlDocument document) = Render(NewItem(title: "שלום עולם"));
        Assert.Equal("rtl", document.QuerySelector("div.item")!.GetAttribute("dir"));
    }

    [Fact]
    public void ThePageCarriesTheThemeBaseAndData()
    {
        (RenderedPage page, IHtmlDocument document) = Render(NewItem(), options: new PageOptions(PageTheme.Light));
        Assert.Equal("light", document.DocumentElement.GetAttribute("data-theme"));
        Assert.Equal("https://site.example/", document.QuerySelector("base")!.GetAttribute("href"));
        Assert.Equal("item", document.Body!.GetAttribute("data-kind"));
        Assert.Contains("\"feedTitle\":\"The Feed\"", document.GetElementById("crea-data")!.TextContent, StringComparison.Ordinal);
        Assert.Equal("https://site.example/", page.BaseUrl);
    }
}
