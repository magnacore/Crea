using System.Text;
using System.Text.Json;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Crea.Core.Model;
using Crea.Net;
using Node = Crea.Core.Model.Node;

namespace Crea.Rendering.Tests;

/// <summary>Feed pages, the update monitor, gopher pages and what every page shares.</summary>
public sealed class PagesTests
{
    private static readonly PageOptions Light = new(PageTheme.Light);

    private static IHtmlDocument Parse(RenderedPage page) => new HtmlParser().ParseDocument(page.Html);

    private static Node Feed(string title = "Planet")
    {
        Node node = new NodeRegistry().Create(NodeProviders.Feed);
        node.Title = title;
        node.AttachSubscription(new Subscription("https://planet.example/feed.xml"));
        return node;
    }

    [Fact]
    public void AFeedPageShowsTheFeedsDescription()
    {
        Node feed = Feed();
        MetadataList metadata = feed.Subscription!.Metadata;
        metadata.Set("homepage", "https://planet.example/");
        metadata.Set("author", "<i>Ann</i><img src=x onerror=alert(1)>");
        metadata.Set("publisher", "Pub");
        metadata.Set("copyright", "© 2026");
        metadata.Append("category", "Linux");
        metadata.Set("imageUrl", "https://planet.example/logo.png");
        metadata.Set("description", "<p>About this feed</p><script>alert(1)</script>");

        IHtmlDocument document = Parse(NodePage.Render(new NodeView(feed, "https://planet.example/"), Light));

        IElement title = document.QuerySelector("h1 a")!;
        Assert.Equal(("Planet", "https://planet.example/"), (title.TextContent, title.GetAttribute("href")));
        string header = document.QuerySelector("header")!.InnerHtml;
        Assert.Contains("https://planet.example/feed.xml", header, StringComparison.Ordinal);
        Assert.Contains("<i>Ann</i>", header, StringComparison.Ordinal);
        Assert.DoesNotContain("onerror", header, StringComparison.Ordinal);
        Assert.Contains("Publisher: Pub", document.QuerySelector("header")!.TextContent, StringComparison.Ordinal);
        Assert.Equal("Linux", document.QuerySelector(".category")!.TextContent);
        Assert.Equal("https://planet.example/logo.png", document.QuerySelector("#content img")!.GetAttribute("src"));
        Assert.Equal("<p>About this feed</p>", document.GetElementById("description")!.InnerHtml);
        Assert.Null(document.GetElementById("errors"));
        Assert.Contains("\"type\":\"feed\"", document.GetElementById("crea-data")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ACommandSourceIsShownButNotLinked()
    {
        Node feed = new NodeRegistry().Create(NodeProviders.Feed);
        feed.AttachSubscription(new Subscription("| ./my-script"));
        IHtmlDocument document = Parse(NodePage.Render(new NodeView(feed, null), Light));
        Assert.Contains("| ./my-script", document.QuerySelector("header")!.TextContent, StringComparison.Ordinal);
        Assert.Null(document.QuerySelector("header div a"));
    }

    [Fact]
    public void ADiscontinuedFeedSaysSo()
    {
        Node feed = Feed();
        feed.Subscription!.IsDiscontinued = true;
        IHtmlDocument document = Parse(NodePage.Render(new NodeView(feed, null), Light));
        Assert.Equal("This feed is discontinued. Crea won't update it anymore.", document.GetElementById("errors")!.TextContent); // liferea: "won't updated"
    }

    [Theory]
    [InlineData(FetchError.Auth, "⛔ 1. Authentication|⬜ 2. Download|⬜ 3. Feed Discovery|⬜ 4. Parsing", "Authentication failed")]
    [InlineData(FetchError.Net, "✅ 1. Authentication|⛔ 2. Download|⬜ 3. Feed Discovery|⬜ 4. Parsing", "HTTP 404 Not found")]
    [InlineData(FetchError.Discover, "✅ 1. Authentication|✅ 2. Download|⛔ 3. Feed Discovery|⬜ 4. Parsing", "does not point directly to a feed")]
    [InlineData(FetchError.Parse, "✅ 1. Authentication|✅ 2. Download|✅ 3. Feed Discovery|⛔ 4. Parsing", "could not be parsed")]
    public void FetchErrorsGetAChecklistAndDetails(FetchError error, string steps, string detail)
    {
        Node feed = Feed();
        Subscription subscription = feed.Subscription!;
        subscription.Error = error;
        subscription.HttpErrorCode = 404;
        subscription.HttpError = "Not found";
        subscription.UpdateError = "<connection refused>";
        subscription.ParseErrors = ["line 3: not XML"];

        IHtmlDocument document = Parse(NodePage.Render(new NodeView(feed, null), Light));

        IElement box = document.GetElementById("errors")!;
        Assert.Equal(steps, string.Join("|", box.QuerySelectorAll("li").Select(static step => step.TextContent.Trim())));
        Assert.Contains(detail, box.TextContent, StringComparison.Ordinal);
        if (error == FetchError.Net)
        {
            Assert.Equal("<connection refused>", box.QuerySelector("pre")!.TextContent);
        }

        if (error == FetchError.Parse)
        {
            Assert.Equal("line 3: not XML", box.QuerySelector("pre")!.TextContent);
        }
    }

    [Fact]
    public void TheBlogrollIsShownAsATree()
    {
        Node feed = Feed();
        feed.Subscription!.Metadata.Set("blogroll", "https://planet.example/blogroll.opml");
        feed.Subscription.Metadata.Set("blogrollData", """
            <opml version="2.0"><head><title>Friends</title><dateModified>Mon, 01 Dec 2026</dateModified></head><body>
              <outline text="Group" category="a, b">
                <outline title="Ann's blog" type="rss" xmlUrl="https://ann.example/feed" htmlUrl="https://ann.example/"/>
                <outline text="Atom one" type="atom" xmlUrl="https://atom.example/feed"/>
                <outline description="Only described" htmlUrl="javascript:alert(1)"/>
              </outline>
            </body></opml>
            """);

        IHtmlDocument document = Parse(NodePage.Render(new NodeView(feed, null), Light));

        Assert.Equal("https://planet.example/blogroll.opml", document.QuerySelector("#content p a")!.GetAttribute("href"));
        IElement group = document.QuerySelector("ul.blogroll > li")!;
        Assert.Equal(["a", "b"], group.QuerySelectorAll(":scope > .categories .category").Select(static category => category.TextContent));
        IElement[] entries = [.. group.QuerySelectorAll("ul > li")];
        Assert.Equal(["https://ann.example/", "https://ann.example/feed"], entries[0].QuerySelectorAll("a").Select(static link => link.GetAttribute("href")));
        Assert.Empty(entries[1].QuerySelectorAll("a")); // the feed link is liferea's for type "rss" only
        Assert.Equal("Only described", entries[2].TextContent.Trim());
        Assert.Empty(entries[2].QuerySelectorAll("a"));
        Assert.Contains("Last updated: Mon, 01 Dec 2026", document.GetElementById("content")!.TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("fl_dummy", null, "Unknown account type 'fl_dummy'")]
    [InlineData("fl_ttrss", 3, "Account login for 'My TT-RSS' failed!")]
    [InlineData("fl_ttrss", 4, "Please check your credentials!")]
    [InlineData("fl_ttrss", 1, "is in progress")]
    [InlineData("fl_ttrss", 0, "has not yet started")]
    public void NodeSourceProblemsAreShown(string type, int? loginState, string expected)
    {
        IHtmlDocument document = Parse(NodePage.Render(new NodeView(Feed(), null, new NodeSourceFacts("My TT-RSS", type, loginState)), Light));
        Assert.Contains(expected, document.GetElementById("errors")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void AnActiveAccountShowsNoBox()
    {
        IHtmlDocument document = Parse(NodePage.Render(new NodeView(Feed(), null, new NodeSourceFacts("Account", "fl_ttrss", 2)), Light));
        Assert.Null(document.GetElementById("errors"));
    }

    [Theory]
    [InlineData(true, false, 10, 600, true, "updating")]
    [InlineData(false, true, 10, 600, true, "bad")]
    [InlineData(false, false, 10, 600, true, "ok")]
    [InlineData(false, false, 10, 600, false, "ok refrain_from_update")]
    [InlineData(false, false, 900, 600, true, "warn")]
    [InlineData(false, false, 10, 0, true, "warn")]
    [InlineData(false, false, 600, 600, true, "warn")]
    public void UpdateMonitorStates(bool updating, bool error, long age, long interval, bool canUpdateNow, string expected) =>
        Assert.Equal(expected, new MonitoredSubscription("id", "t", "s", interval, age, canUpdateNow, updating, error).Status);

    [Fact]
    public void TheUpdateMonitorCollectsTheFeedListAndQueue()
    {
        DateTimeOffset now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        Node fresh = Feed("Fresh");
        fresh.Subscription!.UpdateState.LastPoll = now.AddMinutes(-5);
        Node broken = Feed("Broken");
        broken.Subscription!.Error = FetchError.Net;
        Node folder = new NodeRegistry().Create(NodeProviders.Folder);
        UpdateQueueSnapshot queue = new([new QueueLaneState("high priority requests", 0, 1, 3), new QueueLaneState("normal requests", 4, 3, 3)], [new QueuedRequestState("https://busy.example/feed", true, UpdateFlags.PriorityHigh)]);

        UpdateMonitorData data = UpdateMonitorData.Collect([fresh, broken, folder], subscription => subscription == fresh.Subscription, queue, 60, now);

        Assert.Equal(["Fresh", "Broken"], data.Subscriptions.Select(static subscription => subscription.Title));
        Assert.Equal((3600L, 300L, true), (data.Subscriptions[0].IntervalSeconds, data.Subscriptions[0].AgeSeconds, data.Subscriptions[0].Updating));
        using JsonDocument json = JsonDocument.Parse(data.ToJson());
        Assert.True(json.RootElement.GetProperty("subscriptions")[1].GetProperty("error").GetBoolean());
        Assert.Equal(4, json.RootElement.GetProperty("queues")[1].GetProperty("pending").GetInt32());
        Assert.Equal("running", json.RootElement.GetProperty("jobs")[0].GetProperty("state").GetString());

        IHtmlDocument document = Parse(UpdateMonitorPage.Render(data, Light));
        Assert.Equal(["update_monitor_feed update_monitor_status updating", "update_monitor_feed update_monitor_status bad"], document.QuerySelectorAll("#update_monitor_feeds span.update_monitor_feed").Select(static box => box.ClassName));
        Assert.Contains("You currently have no accounts configured.", document.GetElementById("update_monitor_accounts")!.TextContent, StringComparison.Ordinal);
        Assert.Equal(["high priority requests", "0", "1", "3"], document.QuerySelectorAll("#update_monitor_queues tbody tr")[0].Children.Select(static cell => cell.TextContent));
        Assert.Equal("https://busy.example/feed", document.QuerySelector("#update_monitor_jobs tbody td")!.TextContent);
    }

    [Fact]
    public void EveryUpdateMonitorStateIsStyled()
    {
        UpdateMonitorData data = new(
            [
                new MonitoredSubscription("1", "Fresh", "s", 600, 10, true, false, false),
                new MonitoredSubscription("2", "Refrain", "s", 600, 10, false, false, false),
                new MonitoredSubscription("3", "Old", "s", 600, 900, true, false, false),
                new MonitoredSubscription("4", "Busy", "s", 600, 10, true, true, false),
                new MonitoredSubscription("5", "Broken", "s", 600, 10, true, false, true),
            ],
            [],
            new UpdateQueueSnapshot([], []));
        IHtmlDocument document = Parse(UpdateMonitorPage.Render(data, Light));
        string kind = document.Body!.GetAttribute("data-kind")!;
        string css = Encoding.UTF8.GetString(new RenderingAssets(Path.GetTempPath()).Get("/css/crea.css")!.Data);
        string[] classes = [.. document.QuerySelectorAll("#update_monitor_feeds span, #update_monitor_legend span").SelectMany(static span => span.ClassList).Distinct()];

        Assert.Equal(["update_monitor_feed", "update_monitor_status", "ok", "refrain_from_update", "warn", "updating", "bad"], classes);
        foreach (string name in classes)
        {
            Assert.Matches($@"body\[data-kind=""{kind}""\] [^{{,]*\.{name}\b", css);
        }
    }

    [Fact]
    public void TheUpdateMonitorListsAccountsAndTheirFeeds()
    {
        UpdateMonitorData data = new(
            [new MonitoredSubscription("src", "Account", "https://a.example", 0, 0, true, false, false, 0, "src"), new MonitoredSubscription("f1", "Feed", "https://a.example/1", 0, 0, true, false, false, 5, "src")],
            [new MonitoredNodeSource("src", "Account", 3)],
            new UpdateQueueSnapshot([], []));
        IElement row = Parse(UpdateMonitorPage.Render(data, Light)).QuerySelector("#update_monitor_accounts tr")!;
        Assert.Equal("Login failed!", row.QuerySelector(".update_monitor_source_state")!.TextContent);
        Assert.Equal("update_monitor_feed update_monitor_status updating", Assert.Single(row.QuerySelectorAll(".update_monitor_sync_feeds span")).ClassName);
    }

    [Theory]
    [InlineData("gopher://hole.example/1/menu", '1')]
    [InlineData("gopher://hole.example:7070/0/file.txt", '0')]
    [InlineData("gopher://hole.example/", '1')]
    [InlineData("gopher://hole.example", '1')]
    [InlineData("gopher://hole.example/I/pic.png", 'I')]
    public void GopherItemTypes(string url, char expected) => Assert.Equal(expected, GopherPage.ItemType(url));

    [Fact]
    public void AGopherMenuIsListedWithIconsAndLinks()
    {
        string menu = "iWelcome <script>alert(1)</script>\tfake\t(NULL)\t0\r\n1Directory\t/dir\thole.example\t70\r\n0About\t/about.txt\thole.example\t7070\r\nIPicture\t/p.png\thole.example\t70\r\n3Error line\r\n.\r\n0After end\t/x\th\t70\r\n";
        IHtmlDocument document = Parse(GopherPage.Render("gopher://hole.example/1/", Encoding.UTF8.GetBytes(menu), Light));

        IElement[] items = [.. document.QuerySelectorAll(".gopher-item")];
        Assert.Equal(5, items.Length); // nothing after the end line
        Assert.Equal("Welcome <script>alert(1)</script>", items[0].TextContent);
        Assert.Null(document.QuerySelector("#content script"));
        Assert.Equal("gopher://hole.example:70/1/dir", items[1].QuerySelector("a")!.GetAttribute("href")); // liferea kept the "\r"
        Assert.StartsWith("📁", items[1].TextContent, StringComparison.Ordinal);
        Assert.Equal("gopher://hole.example:7070/0/about.txt", items[2].QuerySelector("a")!.GetAttribute("href"));
        Assert.StartsWith("🖼️", items[3].TextContent, StringComparison.Ordinal);
        Assert.Equal("3Error line", items[4].TextContent);
    }

    [Fact]
    public void AGopherTextIsEscapedWithLinkedAddresses()
    {
        IHtmlDocument document = Parse(GopherPage.Render("gopher://hole.example/0/t", Encoding.UTF8.GetBytes("<b>not bold</b> see https://web.example/x and gopher://hole.example/1/"), Light));
        IElement content = document.GetElementById("content")!;
        Assert.Null(content.QuerySelector("b"));
        Assert.Equal(["https://web.example/x", "gopher://hole.example/1/"], content.QuerySelectorAll("a").Select(static link => link.GetAttribute("href")));
    }

    [Fact]
    public void UnsupportedGopherTypesPointToTheWebProxy()
    {
        IHtmlDocument document = Parse(GopherPage.Render("gopher://hole.example/9/file.zip", [1, 2], Light));
        Assert.StartsWith("https://gopher.floodgap.com/gopher/1/gopher%3A%2F%2F", document.QuerySelector("a")!.GetAttribute("href"), StringComparison.Ordinal);
    }

    [Fact]
    public void GopherTextIsUtf8WhenItIsElseLatin1()
    {
        Assert.Equal("Grüße 😀", GopherPage.Decode(Encoding.UTF8.GetBytes("Grüße 😀")));
        Assert.Equal("Grüße", GopherPage.Decode(Encoding.Latin1.GetBytes("Grüße")));
        Assert.True(GopherPage.IsPage('0') && GopherPage.IsPage('1') && !GopherPage.IsPage('I'));
        Assert.True(GopherPage.IsMedia('I') && GopherPage.IsMedia(';') && !GopherPage.IsMedia('0'));
    }

    [Theory]
    [InlineData("<p onclick=\"x()\">a</p>", "<p>a</p>")]
    [InlineData("<a href=\"javascript:alert(1)\">a</a>", "<a>a</a>")]
    [InlineData("<a href=\"gopher://h/1/\">a</a>", "<a href=\"gopher://h/1/\">a</a>")]
    [InlineData("<a href=\"mailto:a@b.example\">a</a>", "<a href=\"mailto:a@b.example\">a</a>")]
    [InlineData("<a href=\"/rel\">a</a>", "<a href=\"https://site.example/rel\">a</a>")]
    [InlineData("<img src=\"data:image/png;base64,AAAA\">", "<img src=\"data:image/png;base64,AAAA\">")]
    [InlineData("<a href=\"data:text/html,x\">a</a>", "<a>a</a>")]
    [InlineData("<img src=\"data:text/html,x\">", "<img>")]
    [InlineData("<iframe src=\"https://x.example\"></iframe>b", "b")]
    [InlineData("<form><input></form>c", "c")]
    [InlineData("<video controls src=\"https://v.example/a.mp4\"></video>", "<video controls=\"\" src=\"https://v.example/a.mp4\"></video>")]
    public void TheSanitizerKeepsContentAndDropsWhatCouldRun(string html, string expected) =>
        Assert.Equal(expected, ContentSanitizer.Sanitize(html, "https://site.example/"));

    [Fact]
    public void TheSanitizerKeepsDrawings()
    {
        string svg = ContentSanitizer.Sanitize("<svg viewBox=\"0 0 100 50\" onload=\"x()\"><path d=\"M0 0L10 10\" fill=\"red\"/><script>x</script></svg>", null);
        Assert.Contains("viewBox=\"0 0 100 50\"", svg, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<path d=\"M0 0L10 10\" fill=\"red\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("onload", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("script", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryPageHasThePolicyThemeAndAssets()
    {
        IHtmlDocument document = Parse(NodePage.Render(new NodeView(Feed(), "javascript:alert(1)"), new PageOptions(PageTheme.Dark)));
        Assert.Equal("dark", document.DocumentElement.GetAttribute("data-theme"));
        Assert.Equal("dark", document.QuerySelector("meta[name=color-scheme]")!.GetAttribute("content"));
        string policy = document.QuerySelector("meta[http-equiv=Content-Security-Policy]")!.GetAttribute("content")!;
        Assert.Contains("script-src crea:;", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline' 'unsafe-eval", policy, StringComparison.Ordinal);
        Assert.Null(document.QuerySelector("base")); // only web addresses
        Assert.Equal(["crea://app/css/crea.css", "crea://app/user/user.css"], document.QuerySelectorAll("link[rel=stylesheet]").Select(static link => link.GetAttribute("href")));
        Assert.Equal(["crea://app/user/user.js", "crea://app/js/crea.js"], document.QuerySelectorAll("script[src]").Select(static script => script.GetAttribute("src")));
    }

    [Fact]
    public void PageDataCannotCloseItsScript()
    {
        Item item = new() { Title = "</script><script>alert(1)</script>", Id = 1 };
        IHtmlDocument document = Parse(ItemPage.Render(new ItemView(item, null, false, null, []), Light));
        Assert.Equal(3, document.QuerySelectorAll("script").Length); // the data, user.js and crea.js: the title did not end the data
        Assert.Contains("\\u003C/script\\u003E", document.GetElementById("crea-data")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ItemJsonUsesLifereasFieldNames()
    {
        Item item = new() { Title = "T", Link = "https://a.example/", Id = 5, SourceId = "g", HasValidGuid = true, NodeId = "n", ParentNodeId = "p", IsRead = true };
        item.SetDescription("<p>D</p>");
        item.SetTime(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        item.Metadata.Append("category", "C");
        item.AddEnclosure(new Enclosure("https://a.example/a.mp3", "audio/mpeg", 10));

        using JsonDocument json = JsonDocument.Parse(JsonContracts.Item(item, "Feed", ignoreComments: true, ["Other"]));

        JsonElement root = json.RootElement;
        Assert.Equal((5L, "T", "<p>D</p>", "https://a.example/"), (root.GetProperty("id").GetInt64(), root.GetProperty("title").GetString(), root.GetProperty("description").GetString(), root.GetProperty("source").GetString()));
        Assert.True(root.GetProperty("readStatus").GetBoolean() && root.GetProperty("validTime").GetBoolean() && root.GetProperty("hasEnclosure").GetBoolean());
        Assert.Equal(1767225600, root.GetProperty("time").GetInt64());
        Assert.Equal("C", root.GetProperty("metadata")[0].GetProperty("category").GetString());
        Assert.Equal("audio/mpeg", root.GetProperty("metadata")[1].GetProperty("enclosure").GetProperty("mime").GetString());
        Assert.Equal(("Feed", true), (root.GetProperty("feedTitle").GetString(), root.GetProperty("ignoreComments").GetBoolean()));
        Assert.Equal("Other", root.GetProperty("duplicates")[0].GetString());
    }

    [Fact]
    public void NodeJsonUsesLifereasFieldNames()
    {
        Node feed = Feed();
        feed.UnreadCount = 3;
        feed.Subscription!.Error = FetchError.Parse;
        feed.Subscription.ParseErrors = ["a", "b"];
        using JsonDocument json = JsonDocument.Parse(JsonContracts.Node(feed, new NodeSourceFacts("S", "fl_default", null)));
        JsonElement root = json.RootElement;
        Assert.Equal(("feed", "Planet", 3, 8), (root.GetProperty("type").GetString(), root.GetProperty("title").GetString(), root.GetProperty("unreadCount").GetInt32(), root.GetProperty("error").GetInt32()));
        Assert.Equal("https://planet.example/feed.xml", root.GetProperty("source").GetString());
        Assert.Contains("a", root.GetProperty("parseError").GetString(), StringComparison.Ordinal);
        Assert.False(root.GetProperty("nodeSource").TryGetProperty("loginState", out _));
    }

    [Theory]
    [InlineData("Hello", "ltr")]
    [InlineData("שלום", "rtl")]
    [InlineData("مرحبا", "rtl")]
    [InlineData("123 — שלום", "rtl")]
    [InlineData("123 — Hello שלום", "ltr")]
    [InlineData("", "ltr")]
    [InlineData(null, "ltr")]
    public void TextDirections(string? text, string expected) => Assert.Equal(expected, TextDirection.Of(text));

    [Fact]
    public void AnItemsDirectionComesFromItsTitleElseItsDescription()
    {
        Assert.Equal("rtl", TextDirection.OfItem(string.Empty, "<p>שלום</p>"));
        Assert.Equal("ltr", TextDirection.OfItem("Title", "<p>שלום</p>"));
    }

    [Fact]
    public void AssetsAndUserFiles()
    {
        string directory = Directory.CreateTempSubdirectory("crea-assets-").FullName;
        try
        {
            RenderingAssets assets = new(directory);
            Assert.Equal("text/css", assets.Get("/css/crea.css")!.MimeType);
            Assert.Contains("data-theme=\"dark\"", Encoding.UTF8.GetString(assets.Get("/css/crea.css")!.Data), StringComparison.Ordinal);
            Assert.Equal("text/javascript", assets.Get("/js/crea.js")!.MimeType);
            Assert.Empty(assets.Get("/user/user.css")!.Data); // not seeded yet: served empty
            Assert.Null(assets.Get("/../../etc/passwd"));

            File.WriteAllText(assets.UserJsPath, "// mine");
            assets.EnsureUserFiles();
            Assert.Equal("// mine", File.ReadAllText(assets.UserJsPath)); // never overwritten
            Assert.Contains("--text-color", File.ReadAllText(assets.UserCssPath), StringComparison.Ordinal);
            Assert.Equal("// mine", Encoding.UTF8.GetString(assets.Get("/user/user.js")!.Data));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
