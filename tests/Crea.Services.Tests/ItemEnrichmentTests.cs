using System.Text;
using System.Text.Json;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Parsing;

namespace Crea.Services.Tests;

/// <summary>Articles and comment feeds (liferea's subscription_enrich_item and comments.c).</summary>
public sealed class ItemEnrichmentTests : IAsyncDisposable
{
    private readonly Harness _h = new();
    private readonly RoutedFetcher _fetcher = new();
    private readonly UpdateQueue _queue;
    private readonly ItemEnrichment _enrichment;

    public ItemEnrichmentTests()
    {
        _queue = new UpdateQueue(_fetcher, 2, _h.Clock);
        _enrichment = new ItemEnrichment(_h.FeedList, _queue, new FeedParser(), _h.ItemState, InlineModelDispatcher.Instance);
    }

    public async ValueTask DisposeAsync()
    {
        await _queue.DisposeAsync();
        _h.Dispose();
    }

    private Item ItemWith(Node feed, string? link, params (string Key, string Value)[] metadata)
    {
        Item item = _h.AddItem(feed, "x");
        item.Link = link;
        foreach ((string key, string value) in metadata)
        {
            item.Metadata.Set(key, value);
        }

        _h.Items.Save(item);
        return item;
    }

    [Fact]
    public async Task TheArticleIsTheLinkedPagesBodyWithPlainImages()
    {
        Node feed = _h.AddFeed("Feed");
        feed.Subscription!.UpdateOptions.Username = "jane";
        Item item = ItemWith(feed, "https://site.example/article");
        _fetcher.Serve("https://site.example/article", "<html><head><title>T</title></head><body><p>Full text</p><amp-img src=\"a.png\"></amp-img></body></html>", "text/html");

        await _enrichment.EnrichAsync(feed.Subscription, item);

        string rich = _h.Items.Load(item.Id)!.Metadata.Get("richContent")!;
        Assert.Contains("<p>Full text</p>", rich, StringComparison.Ordinal);
        Assert.Contains("<img", rich, StringComparison.Ordinal);
        Assert.DoesNotContain("<amp-img", rich, StringComparison.Ordinal); // liferea renamed opening tags only
        Assert.Equal("jane", Assert.Single(_fetcher.Requests).Username); // the feed's options

        await _enrichment.EnrichAsync(feed.Subscription, _h.Items.Load(item.Id)!);
        Assert.Single(_fetcher.Requests); // only once
    }

    [Fact]
    public async Task GopherItemsGetTheirTextEscaped()
    {
        Node feed = _h.AddFeed("Feed");
        Item item = ItemWith(feed, "gopher://hole.example/0/text");
        _fetcher.Serve("gopher://hole.example/0/text", "plain <b>text</b> & more", "text/plain");

        await _enrichment.EnrichAsync(feed.Subscription!, item);

        Assert.Equal("<pre>plain &lt;b&gt;text&lt;/b&gt; &amp; more</pre>", _h.Items.Load(item.Id)!.Metadata.Get("richContent"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("file:///etc/passwd")]
    [InlineData("| cat /etc/passwd")]
    public async Task ItemsWithoutAWebLinkAreNotFetched(string? link)
    {
        Node feed = _h.AddFeed("Feed");
        await _enrichment.EnrichAsync(feed.Subscription!, ItemWith(feed, link));
        Assert.Empty(_fetcher.Requests);
    }

    [Fact]
    public async Task AFailedFetchLeavesTheItemAlone()
    {
        Node feed = _h.AddFeed("Feed");
        Item item = ItemWith(feed, "https://site.example/missing");
        await _enrichment.EnrichAsync(feed.Subscription!, item);
        Assert.Null(_h.Items.Load(item.Id)!.Metadata.Get("richContent"));
    }

    [Fact]
    public async Task CommentsAreFetchedOnceAndStoredAsJson()
    {
        Node feed = _h.AddFeed("Feed");
        Item item = ItemWith(feed, null, ("commentFeedUri", "https://site.example/comments"));
        _fetcher.Serve("https://site.example/comments", "<rss version=\"2.0\"><channel><title>C</title><item><title>First \"quoted\"</title><link>https://site.example/c1</link><description>Nice</description></item></channel></rss>");

        await _enrichment.RefreshCommentsAsync(item);

        using JsonDocument json = JsonDocument.Parse(_h.Items.Load(item.Id)!.Metadata.Get("commentFeedJson")!);
        Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
        JsonElement comment = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().ToList());
        Assert.Equal("First \"quoted\"", comment.GetProperty("title").GetString());
        Assert.Equal("https://site.example/c1", comment.GetProperty("source").GetString());

        await _enrichment.RefreshCommentsAsync(_h.Items.Load(item.Id)!);
        Assert.Single(_fetcher.Requests);
    }

    [Fact]
    public async Task CommentErrorsAreValidJson()
    {
        Node feed = _h.AddFeed("Feed");
        Item missing = ItemWith(feed, null, ("commentFeedUri", "https://site.example/\"gone\""));
        await _enrichment.RefreshCommentsAsync(missing);
        using JsonDocument json = JsonDocument.Parse(_h.Items.Load(missing.Id)!.Metadata.Get("commentFeedJson")!);
        Assert.Equal("error", json.RootElement.GetProperty("status").GetString());
        Assert.Empty(json.RootElement.GetProperty("items").EnumerateArray());

        Item local = _h.AddItem(feed, "local");
        local.Metadata.Set("commentFeedUri", "file:///etc/passwd");
        await _enrichment.RefreshCommentsAsync(local);
        Assert.Contains("file:///etc/passwd", _h.Items.Load(local.Id)!.Metadata.Get("commentFeedJson"), StringComparison.Ordinal);
        Assert.Single(_fetcher.Requests); // the file was never read
    }

    [Fact]
    public async Task ItemsWithoutACommentFeedAreLeftAlone()
    {
        Node feed = _h.AddFeed("Feed");
        Item item = ItemWith(feed, null);
        await _enrichment.RefreshCommentsAsync(item);
        Assert.Null(_h.Items.Load(item.Id)!.Metadata.Get("commentFeedJson"));
    }

    [Fact]
    public void TheFetchingMarkerIsWhatTheItemViewExpects()
    {
        Assert.Equal("{\"items\":[],\"status\":\"fetching\"}", CommentsJson.Fetching());
        Assert.Equal(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(CommentsJson.Error("a\"b"))), CommentsJson.Error("a\"b"));
    }
}
