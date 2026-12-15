using Crea.Core.Model;
using Crea.Net;
using Crea.Parsing;

namespace Crea.Services.Tests;

/// <summary>Storing what an update brought (liferea's feed_process_update_result and itemset_merge_items).</summary>
public sealed class ItemMergingTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private static string Rss(params string[] guids) =>
        "<rss version=\"2.0\"><channel><title>Feed</title><link>https://feed.example/</link>"
        + string.Concat(guids.Select(static guid =>
            $"<item><title>Title {guid}</title><guid>{guid}</guid><description>Body {guid}</description>"
            + $"<enclosure url=\"https://feed.example/{guid}.mp3\" type=\"audio/mpeg\" length=\"1\"/></item>"))
        + "</channel></rss>";

    private static SubscriptionUpdatedEventArgs Update(Node node, string? rss)
    {
        FeedParseResult? parse = rss is null ? null : new FeedParser().Parse(new FeedParseRequest(rss, node.Subscription!.Source, node.Subscription.Metadata.Copy()));
        return new SubscriptionUpdatedEventArgs(node.Subscription!, UpdateFlags.None, parse);
    }

    [Fact]
    public async Task NewItemsAreStoredCountedAndReported()
    {
        Node feed = _h.AddFeed("Feed");
        Node unread = _h.AddSearchFolder("Unread", true, new SearchRule("unread", string.Empty, true));
        feed.Subscription!.UpdateState.ETag = "\"v2\"";
        List<MergeOutcome> merged = [];
        List<Node> updated = [];
        _h.Merging.Merged += (_, outcome) => merged.Add(outcome);
        _h.FeedList.NodeUpdated += (_, node) => updated.Add(node);

        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("b", "a")));

        MergeOutcome outcome = Assert.Single(merged);
        Assert.Equal(["a", "b"], outcome.NewItems.Select(static item => item.SourceId));
        Assert.All(outcome.NewItems, item => Assert.Equal((feed.Id, feed.Id), (item.NodeId, item.ParentNodeId)));
        Assert.Equal(2, _h.Items.LoadIds(feed.Id).Count);
        Assert.Equal((2, 2), (feed.UnreadCount, feed.ItemCount));
        Assert.Equal(2, _h.FeedList.NewItemCount);
        Assert.Contains(feed, updated);
        Assert.Equal(2, _h.Nodes.LoadSearchFolderIds(unread.Id).Count);
    }

    [Fact]
    public async Task TheSameFeedTwiceAddsNothing()
    {
        Node feed = _h.AddFeed("Feed");
        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("b", "a")));
        List<MergeOutcome> merged = [];
        _h.Merging.Merged += (_, outcome) => merged.Add(outcome);

        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("c", "b", "a")));

        Assert.Equal(["c"], Assert.Single(merged).NewItems.Select(static item => item.SourceId));
        Assert.Equal(3, _h.Items.LoadIds(feed.Id).Count);
    }

    [Fact]
    public async Task AnItemKnownFromAnotherFeedArrivesRead()
    {
        Node first = _h.AddFeed("First");
        Node second = _h.AddFeed("Second");
        _h.AddItem(first, "shared");

        await _h.Merging.OnUpdatedAsync(Update(second, Rss("shared", "fresh")));

        IReadOnlyList<Item> stored = [.. _h.Items.LoadIds(second.Id).Select(id => _h.Items.Load(id)!)];
        Assert.True(stored.Single(static item => item.SourceId == "shared").IsRead); // liferea forgot to store this
        Assert.False(stored.Single(static item => item.SourceId == "fresh").IsRead);
        Assert.Equal(1, second.UnreadCount);
    }

    [Fact]
    public async Task TheCacheLimitDropsTheOldestItems()
    {
        Node feed = _h.AddFeed("Feed");
        _h.Settings.MaxItemCount = 2;
        Item oldest = _h.AddItem(feed, "old1", day: 1);
        Item flagged = _h.AddItem(feed, "old2", day: 2, flagged: true);
        List<MergeOutcome> merged = [];
        _h.Merging.Merged += (_, outcome) => merged.Add(outcome);

        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("new")));

        Assert.Equal([oldest.Id], Assert.Single(merged).DroppedItemIds);
        Assert.Null(_h.Items.Load(oldest.Id));
        Assert.NotNull(_h.Items.Load(flagged.Id));

        feed.Subscription!.CacheLimit = CacheLimit.Unlimited;
        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("another")));
        Assert.Equal(3, _h.Items.LoadIds(feed.Id).Count);
    }

    [Fact]
    public async Task MarkAsReadSubscriptionsGetReadItems()
    {
        Node feed = _h.AddFeed("Feed");
        feed.Subscription!.MarkAsRead = true;
        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("a")));
        Assert.Equal(0, feed.UnreadCount);
        Assert.Equal(1, feed.ItemCount);
        Assert.Equal(0, _h.FeedList.NewItemCount); // capped by the unread count
    }

    [Fact]
    public async Task AFailedUpdateIsStillSavedAndReported()
    {
        Node feed = _h.AddFeed("Feed");
        feed.Subscription!.Error = FetchError.Net;
        feed.Subscription.UpdateState.LastModified = "Wed";
        List<Node> updated = [];
        List<MergeOutcome> merged = [];
        _h.FeedList.NodeUpdated += (_, node) => updated.Add(node);
        _h.Merging.Merged += (_, outcome) => merged.Add(outcome);

        await _h.Merging.OnUpdatedAsync(Update(feed, null));

        Assert.Contains(feed, updated);
        Assert.Empty(merged);
        NodeRegistry other = new();
        Node copy = other.Create(NodeProviders.Feed);
        other.TryChangeId(copy, feed.Id);
        copy.AttachSubscription(new Subscription("x"));
        _h.Nodes.LoadSubscription(copy);
        Assert.Equal("Wed", copy.Subscription!.UpdateState.LastModified);
    }

    [Fact]
    public async Task NothingNewAndNoErrorIsQuiet()
    {
        Node feed = _h.AddFeed("Feed");
        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("a")));
        _h.FeedList.FlushRecounts();
        List<Node> updated = [];
        _h.FeedList.NodeUpdated += (_, node) => updated.Add(node);

        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("a")));
        _h.FeedList.FlushRecounts();

        Assert.Empty(updated);
    }

    [Fact]
    public async Task EnrichmentAndEnclosureDownloadsAreAskedFor()
    {
        Node feed = _h.AddFeed("Feed");
        List<MergeOutcome> enrich = [];
        List<string> downloads = [];
        _h.Merging.EnrichmentWanted += (_, outcome) => enrich.Add(outcome);
        _h.Merging.EnclosureDownloadWanted += (_, url) => downloads.Add(url);

        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("a")));
        Assert.Empty(enrich);
        Assert.Empty(downloads);

        feed.Subscription!.Html5Extract = true;
        feed.Subscription.AutoDownloadEnclosures = true;
        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("b", "a")));

        Assert.Equal(["b"], Assert.Single(enrich).NewItems.Select(static item => item.SourceId));
        Assert.Equal(["https://feed.example/b.mp3"], downloads);
    }

    [Fact]
    public async Task ARemovedNodeIsLeftAlone()
    {
        Node feed = _h.AddFeed("Feed");
        _h.FeedList.Remove(feed);
        await _h.Merging.OnUpdatedAsync(Update(feed, Rss("a")));
        Assert.Empty(_h.Items.LoadIds(feed.Id));
    }
}
