using Crea.Core.Model;

namespace Crea.Services.Tests;

/// <summary>Item state (liferea's item_state.c), search folder membership, news bins.</summary>
public sealed class ItemStateTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void ReadingStoresTheStateAndUpdatesCountsAndSearchFolders()
    {
        Node feed = _h.AddFeed("Feed");
        Node unread = _h.AddSearchFolder("Unread", true, new SearchRule("unread", string.Empty, true));
        Item item = _h.AddItem(feed, "x");
        _h.Recount();
        List<Item> updated = [];
        _h.ItemState.ItemUpdated += (_, changed) => updated.Add(changed);

        _h.ItemState.SetRead(item, true);
        _h.FeedList.FlushRecounts();

        Assert.True(_h.Items.Load(item.Id)!.IsRead);
        Assert.Equal([item], updated);
        Assert.Equal(0, feed.UnreadCount);
        Assert.Empty(_h.Nodes.LoadSearchFolderIds(unread.Id));
        Assert.Equal(0, unread.ItemCount);

        _h.ItemState.SetRead(item, true); // no change, no event
        Assert.Single(updated);
        Item other = _h.AddItem(feed, "y");
        _h.ItemState.SetRead(other, false);
        _h.ItemState.SetFlag(other, false);
        Assert.Single(updated);
        _h.ItemState.ToggleRead(item);
        Assert.Contains(item.Id, _h.Nodes.LoadSearchFolderIds(unread.Id));
    }

    [Fact]
    public void ReadingAnItemReadsItsCopiesInOtherFeeds()
    {
        Node a = _h.AddFeed("A");
        Node b = _h.AddFeed("B");
        Item original = _h.AddItem(a, "shared");
        Item copy = _h.AddItem(b, "shared");
        Item other = _h.AddItem(b, "other");
        Item orphan = _h.AddItem(_h.AddFeed("Gone"), "shared");
        _h.Root.RemoveChild(_h.FeedList.Find(orphan.NodeId)!);
        _h.Registry.Remove(_h.Registry.Find(orphan.NodeId)!);

        _h.ItemState.SetRead(original, true);

        Assert.True(_h.Items.Load(copy.Id)!.IsRead);
        Assert.False(_h.Items.Load(other.Id)!.IsRead);
        Assert.False(_h.Items.Load(orphan.Id)!.IsRead); // its node is not in the feed list

        _h.ItemState.SetRead(original, false);
        Assert.True(_h.Items.Load(copy.Id)!.IsRead); // only reading spreads
    }

    [Fact]
    public void FlaggingUpdatesTheImportantSearchFolder()
    {
        Node feed = _h.AddFeed("Feed");
        Node important = _h.AddSearchFolder("Important", true, new SearchRule("flagged", string.Empty, true));
        Item item = _h.AddItem(feed, "x");

        _h.ItemState.ToggleFlag(item);
        Assert.True(_h.Items.Load(item.Id)!.IsFlagged);
        Assert.Single(_h.Nodes.LoadSearchFolderIds(important.Id));

        _h.ItemState.SetFlag(item, false);
        Assert.Empty(_h.Nodes.LoadSearchFolderIds(important.Id));
    }

    [Fact]
    public void RemovingItems()
    {
        Node feed = _h.AddFeed("Feed");
        Item one = _h.AddItem(feed, "one");
        _h.AddItem(feed, "two");
        _h.Recount();
        List<Item> removed = [];
        List<Node> cleared = [];
        _h.ItemState.ItemRemoved += (_, item) => removed.Add(item);
        _h.ItemState.AllItemsRemoved += (_, node) => cleared.Add(node);

        _h.ItemState.Remove(one);
        _h.FeedList.FlushRecounts();
        Assert.Equal([one], removed);
        Assert.Equal(1, feed.ItemCount);

        _h.ItemState.RemoveAll(feed);
        _h.FeedList.FlushRecounts();
        Assert.Equal([feed], cleared);
        Assert.Equal(0, feed.ItemCount);
    }

    [Fact]
    public void MarkingAFolderReadReadsEverythingBelowIt()
    {
        Node folder = _h.AddFolder("Folder");
        Node a = _h.AddFeed("A", folder);
        Node b = _h.AddFeed("B", _h.AddFolder("Inner", folder));
        Node outside = _h.AddFeed("Outside");
        Item[] items = [_h.AddItem(a, "a"), _h.AddItem(b, "b")];
        Item kept = _h.AddItem(outside, "c");
        _h.FeedList.AddNewItems(0);
        _h.Recount();
        _h.FeedList.AddNewItems(3);
        List<Node> updated = [];
        _h.FeedList.ItemsUpdated += (_, node) => updated.Add(node);

        _h.ItemState.MarkAllRead(folder);
        _h.FeedList.FlushRecounts();

        Assert.All(items, item => Assert.True(_h.Items.Load(item.Id)!.IsRead));
        Assert.False(_h.Items.Load(kept.Id)!.IsRead);
        Assert.Equal(0, folder.UnreadCount);
        Assert.Equal(0, _h.FeedList.NewItemCount);
        Assert.Equal([folder], updated);
    }

    [Fact]
    public void MarkingTheRootOrASearchFolderRead()
    {
        Node a = _h.AddFeed("A");
        Node b = _h.AddFeed("B");
        Item ai = _h.AddItem(a, "a");
        Item bi = _h.AddItem(b, "b");
        Node important = _h.AddSearchFolder("Important", true, new SearchRule("flagged", string.Empty, true));
        _h.Recount();
        _h.ItemState.SetFlag(bi, true); // not recounted yet: a search folder is read whatever its count says

        _h.ItemState.MarkAllRead(important);
        Assert.True(_h.Items.Load(bi.Id)!.IsRead);
        Assert.False(_h.Items.Load(ai.Id)!.IsRead);

        _h.ItemState.MarkAllRead(_h.Root);
        Assert.True(_h.Items.Load(ai.Id)!.IsRead);
    }

    [Fact]
    public void ItemsOfAFolderAreItsChildrensItems()
    {
        Node folder = _h.AddFolder("Folder");
        Node a = _h.AddFeed("A", folder);
        Node b = _h.AddFeed("B", folder);
        Item[] items = [_h.AddItem(a, "a"), _h.AddItem(b, "b")];
        _h.AddItem(_h.AddFeed("C"), "c");

        Assert.Equal(items.Select(static item => item.Id).Order(), _h.ItemState.ItemIdsOf(folder).Order());
    }

    [Fact]
    public void NewsBinCopiesAreReadUnflaggedAndRememberTheirOrigin()
    {
        Node feed = _h.AddFeed("Origin", source: "https://origin.example/feed");
        feed.Subscription!.SetHomepage("https://origin.example/");
        Item item = _h.AddItem(feed, "x", flagged: true);
        Node bin = _h.NewsBins.Create("Keep", alwaysShowInReducedMode: true);

        Item copy = _h.NewsBins.AddItem(bin, item);

        Item stored = _h.Items.Load(copy.Id)!;
        Assert.NotEqual(item.Id, stored.Id);
        Assert.Equal((bin.Id, feed.Id, true, false), (stored.NodeId, stored.ParentNodeId, stored.IsRead, stored.IsFlagged));
        Assert.Equal("https://origin.example/", stored.Metadata.Get("realSourceUrl"));
        Assert.Equal("Origin", stored.Metadata.Get("realSourceTitle"));
        Assert.Equal(CacheLimit.Unlimited, bin.Subscription!.CacheLimit);
        Assert.True(bin.Subscription.AlwaysShowInReducedMode);
        Assert.Equal([bin], _h.NewsBins.All());
        Assert.Throws<ArgumentException>(() => _h.NewsBins.AddItem(feed, item));

        // A copy of a copy keeps the first origin.
        Item again = _h.NewsBins.AddItem(_h.NewsBins.Create("Second", false), stored);
        Assert.Equal("Origin", _h.Items.Load(again.Id)!.Metadata.Get("realSourceTitle"));
    }

    [Fact]
    public async Task RebuildingASearchFolderChecksEveryItemInBatches()
    {
        Node feed = _h.AddFeed("Feed");
        for (int i = 0; i < 250; i++)
        {
            _h.AddItem(feed, "i" + i, read: i % 2 == 0);
        }

        Node unread = _h.AddSearchFolder("Unread", true, new SearchRule("unread", string.Empty, true));
        Assert.Empty(_h.Nodes.LoadSearchFolderIds(unread.Id)); // created after the items
        int updates = 0;
        _h.FeedList.NodeUpdated += (_, node) => updates += node == unread ? 1 : 0;

        await _h.SearchFolders.RebuildAsync(unread, TestContext.Current.CancellationToken);
        _h.FeedList.FlushRecounts();

        Assert.Equal(125, _h.Nodes.LoadSearchFolderIds(unread.Id).Count);
        Assert.Equal(125, unread.UnreadCount);
        Assert.True(updates >= 3); // one per batch of 100
        Assert.False(_h.SearchFolders.IsRebuilding(unread));
        await Assert.ThrowsAsync<ArgumentException>(() => _h.SearchFolders.RebuildAsync(feed, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void FeedRulesSeeTheFeedListAsItIsNow()
    {
        Node folder = _h.AddFolder("Tech");
        Node feed = _h.AddFeed("Planet", folder);
        Node tech = _h.AddSearchFolder("Tech items", true, new SearchRule("parent_folder", "tech", true));
        Item item = _h.AddItem(feed, "x");
        Assert.Single(_h.Nodes.LoadSearchFolderIds(tech.Id));

        folder.Title = "Other";
        _h.ItemState.SetRead(item, true);
        Assert.Empty(_h.Nodes.LoadSearchFolderIds(tech.Id));
    }
}
