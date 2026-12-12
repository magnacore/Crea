using Crea.Core.Model;

namespace Crea.Services.Tests;

/// <summary>The feed list (liferea's feedlist.c): structure, counters, saving, selection.</summary>
public sealed class FeedListTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void NewNodesGoAfterTheSelectedFeedOrIntoTheSelectedFolder()
    {
        Node folder = _h.AddFolder("Folder");
        Node first = _h.AddFeed("First", folder);
        Node last = _h.AddFeed("Last", folder);

        Node atRoot = _h.FeedList.AddFolder("At root");
        Assert.Equal(_h.Root, atRoot.Parent);

        _h.FeedList.Selected = first;
        Node afterFirst = _h.FeedList.AddFolder("After first");
        Assert.Equal([first, afterFirst, last], folder.Children);

        _h.FeedList.Selected = folder;
        Node inFolder = _h.FeedList.AddFolder("In folder");
        Assert.Equal(inFolder, folder.Children[^1]);
    }

    [Fact]
    public void SortFeedsOrdersOneFolderByTitleIgnoringCase()
    {
        Node folder = _h.AddFolder("Folder");
        Node b = _h.AddFeed("Banana", folder);
        Node a = _h.AddFeed("apple", folder);
        Node inner = _h.AddFolder("cherry", folder);
        Node deep = _h.AddFeed("Zebra", inner);
        Node deeper = _h.AddFeed("aardvark", inner);
        List<Node> moved = [];
        _h.FeedList.NodeMoved += (_, node) => moved.Add(node);
        int saves = _h.Saves;

        _h.FeedList.SortChildren(folder);

        Assert.Equal([a, b, inner], folder.Children);
        Assert.Equal([deep, deeper], inner.Children); // not recursive
        Assert.Equal([a, b, inner], moved);
        _h.Clock.Advance(FeedList.SaveDelay);
        Assert.Equal(saves + 1, _h.Saves);

        moved.Clear();
        _h.FeedList.SortChildren(folder);
        Assert.Empty(moved);
    }

    [Fact]
    public void AddingANodeStoresItAndSchedulesASave()
    {
        List<Node> added = [];
        _h.FeedList.NodeAdded += (_, node) => added.Add(node);
        Node feed = _h.Registry.Create(NodeProviders.Feed);
        feed.AttachSubscription(new Subscription("https://a.example/feed"));
        feed.Subscription!.UpdateState.ETag = "\"stored\"";

        _h.FeedList.AddNode(feed);

        Assert.Equal([feed], added);
        NodeRegistry other = new();
        Node reloaded = other.Create(NodeProviders.Feed);
        other.TryChangeId(reloaded, feed.Id);
        reloaded.AttachSubscription(new Subscription("https://a.example/feed"));
        _h.Nodes.LoadSubscription(reloaded);
        Assert.Equal("\"stored\"", reloaded.Subscription!.UpdateState.ETag);
        Assert.Equal(0, _h.Saves);
        _h.Clock.Advance(FeedList.SaveDelay);
        Assert.Equal(1, _h.Saves);
        Assert.Throws<InvalidOperationException>(() => _h.FeedList.AddNode(feed));
    }

    [Fact]
    public void SavesAreCollectedForFiveSeconds()
    {
        _h.FeedList.ScheduleSave();
        _h.Clock.Advance(TimeSpan.FromSeconds(3));
        _h.FeedList.ScheduleSave();
        _h.FeedList.ScheduleSave();
        Assert.Equal(0, _h.Saves);
        _h.Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(1, _h.Saves);
        _h.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, _h.Saves);

        _h.FeedList.ScheduleSave();
        _h.FeedList.SaveNow();
        _h.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(2, _h.Saves);
    }

    [Fact]
    public void CountsComeFromTheItemsAndFoldersAddUpTheirChildren()
    {
        Node folder = _h.AddFolder("Folder");
        Node inner = _h.AddFolder("Inner", folder);
        Node a = _h.AddFeed("A", folder);
        Node b = _h.AddFeed("B", inner);
        Node unread = _h.AddSearchFolder("Unread", true, new SearchRule("unread", string.Empty, true));
        folder.InsertChild(_h.AddSearchFolder("Nested", true, new SearchRule("unread", string.Empty, true)));
        _h.AddItem(a, "a1");
        _h.AddItem(a, "a2", read: true);
        _h.AddItem(b, "b1");

        _h.Recount();

        Assert.Equal((1, 2), (a.UnreadCount, a.ItemCount));
        Assert.Equal((1, 1), (b.UnreadCount, b.ItemCount));
        Assert.Equal((1, 0), (inner.UnreadCount, inner.ItemCount));
        Assert.Equal(2, folder.UnreadCount); // search folders inside are not added
        Assert.Equal((2, 2), (unread.UnreadCount, unread.ItemCount));
        Assert.Equal(2, _h.Root.UnreadCount);
        Assert.Equal(2, _h.FeedList.UnreadCount);
    }

    [Fact]
    public void RecountsWaitHalfASecondAndRaiseEventsOnlyForChanges()
    {
        Node folder = _h.AddFolder("Folder");
        Node feed = _h.AddFeed("Feed", folder);
        Node other = _h.AddFeed("Other");
        _h.Recount();
        List<Node> updated = [];
        _h.FeedList.NodeUpdated += (_, node) => updated.Add(node);

        _h.AddItem(feed, "x");
        _h.FeedList.MarkRecount(feed);
        Assert.Equal(0, feed.UnreadCount);
        _h.Clock.Advance(FeedList.RecountDelay);

        Assert.Equal(1, feed.UnreadCount);
        Assert.Equal(1, folder.UnreadCount); // the parent was counted after its child
        Assert.Equal([feed, folder, _h.Root], updated);
        Assert.DoesNotContain(other, updated);
    }

    [Fact]
    public void RemovingANodeRemovesEverythingBelowIt()
    {
        Node folder = _h.AddFolder("Folder");
        Node feed = _h.AddFeed("Feed", folder);
        Node unread = _h.AddSearchFolder("Unread", true, new SearchRule("unread", string.Empty, true));
        Item item = _h.AddItem(feed, "x");
        _h.Recount();
        List<Node> removed = [];
        _h.FeedList.NodeRemoved += (_, node) => removed.Add(node);
        _h.FeedList.Selected = feed;

        _h.FeedList.Remove(folder);
        _h.FeedList.FlushRecounts();

        Assert.Equal([feed, folder], removed);
        Assert.DoesNotContain(_h.Root.Children, static node => node.SearchFolder is null);
        Assert.Null(_h.Items.Load(item.Id));
        Assert.Null(_h.FeedList.Find(feed.Id));
        Assert.Null(_h.FeedList.Selected);
        Assert.Equal(0, unread.UnreadCount);
        Assert.Equal(0, _h.Root.UnreadCount);
        Assert.DoesNotContain(feed.Id, _h.Nodes.RemoveNodesNotIn(_h.Root)); // already deleted
        Assert.Throws<InvalidOperationException>(() => _h.FeedList.Remove(_h.Root));
    }

    [Fact]
    public void RemovingASearchFolderForgetsItsItems()
    {
        Node feed = _h.AddFeed("Feed");
        Node unread = _h.AddSearchFolder("Unread", true, new SearchRule("unread", string.Empty, true));
        Item item = _h.AddItem(feed, "x");
        Assert.Single(_h.Nodes.LoadSearchFolderIds(unread.Id));

        _h.FeedList.Remove(unread);

        Assert.Empty(_h.Nodes.LoadSearchFolderIds(unread.Id));
        Assert.NotNull(_h.Items.Load(item.Id));
    }

    [Theory]
    [InlineData(0, 2, new[] { "B", "A", "C" })] // down: lands before the old third
    [InlineData(0, 3, new[] { "B", "C", "A" })]
    [InlineData(2, 0, new[] { "C", "A", "B" })]
    [InlineData(1, -1, new[] { "A", "C", "B" })]
    public void MovingWithinAParent(int from, int to, string[] expected)
    {
        Node folder = _h.AddFolder("Folder");
        Node[] feeds = [_h.AddFeed("A", folder), _h.AddFeed("B", folder), _h.AddFeed("C", folder)];

        _h.FeedList.Move(feeds[from], folder, to);

        Assert.Equal(expected, folder.Children.Select(static node => node.Title));
    }

    [Fact]
    public void MovingToAnotherFolderRecountsBoth()
    {
        Node from = _h.AddFolder("From");
        Node to = _h.AddFolder("To");
        Node feed = _h.AddFeed("Feed", from);
        _h.AddItem(feed, "x");
        _h.Recount();
        List<Node> moved = [];
        _h.FeedList.NodeMoved += (_, node) => moved.Add(node);

        _h.FeedList.Move(feed, to, 0);
        _h.FeedList.FlushRecounts();

        Assert.Equal([feed], moved);
        Assert.Equal((0, 1), (from.UnreadCount, to.UnreadCount));
    }

    [Fact]
    public void TheNewItemCountNeverExceedsTheUnreadCountAndSelectionResetsIt()
    {
        Node feed = _h.AddFeed("Feed");
        _h.AddItem(feed, "x");
        _h.AddItem(feed, "y");
        _h.Recount();
        List<int> reported = [];
        _h.FeedList.NewItems += (_, count) => reported.Add(count);

        _h.FeedList.AddNewItems(1);
        _h.FeedList.AddNewItems(5);
        Assert.Equal(2, _h.FeedList.NewItemCount);

        _h.FeedList.Selected = feed;
        Assert.Equal(0, _h.FeedList.NewItemCount);
        Assert.Equal([1, 2, 0], reported);
    }

    [Fact]
    public void FindsTheNextFeedWithUnreadItems()
    {
        Node folder = _h.AddFolder("Folder");
        Node a = _h.AddFeed("A", folder);
        Node b = _h.AddFeed("B");
        Node c = _h.AddFeed("C");
        _h.AddItem(a, "a");
        _h.AddItem(c, "c");
        _h.Recount();

        Assert.Equal(a, _h.FeedList.FindUnreadFeed());
        _h.FeedList.Selected = a;
        Assert.Equal(c, _h.FeedList.FindUnreadFeed());
        _h.FeedList.Selected = c;
        Assert.Equal(a, _h.FeedList.FindUnreadFeed()); // wraps around
        _h.FeedList.Selected = b; // selected counts as unread
        Assert.Equal(c, _h.FeedList.FindUnreadFeed());
    }

    [Fact]
    public void FindsNodesByUrlAndFolderTitle()
    {
        Node folder = _h.AddFolder("News");
        Node feed = _h.AddFeed("Feed", folder, "https://news.example/rss");
        Assert.Equal(feed, _h.FeedList.FindByUrl("https://news.example/rss"));
        Assert.Null(_h.FeedList.FindByUrl("https://other.example/rss"));
        Assert.Equal(folder, _h.FeedList.FindFolderByTitle("News"));
        Assert.Null(_h.FeedList.FindFolderByTitle("Feed"));
    }

    [Fact]
    public void ImportingPutsAnUntrustedFileIntoANewFolder()
    {
        string path = Path.Combine(Path.GetTempPath(), $"crea-import-{Guid.NewGuid():N}.opml");
        File.WriteAllText(path, """
            <?xml version="1.0"?>
            <opml version="1.0"><head><title>Friends</title></head><body>
            <outline text="Blog" id="abcdefg" xmlUrl="https://friend.example/feed"/>
            <outline text="Script" type="rss" xmlUrl="| rm -rf ~"/>
            </body></opml>
            """);
        List<Node> added = [];
        _h.FeedList.NodeAdded += (_, node) => added.Add(node);
        try
        {
            Crea.Opml.OpmlImportResult result = _h.FeedList.ImportFeedList(path);

            Node folder = Assert.Single(_h.Root.Children);
            Assert.Equal("Friends", folder.Title);
            Node blog = folder.Children[0];
            Assert.NotEqual("abcdefg", blog.Id); // ids from elsewhere are not kept
            Assert.Equal("unsafe command: | rm -rf ~", folder.Children[1].Subscription!.Source);
            Assert.Contains(blog, result.NodesToUpdate);
            Assert.Contains(blog, added);
            Assert.Contains(folder, added);
            Assert.Equal(0, _h.Saves);
            _h.Clock.Advance(FeedList.SaveDelay);
            Assert.Equal(1, _h.Saves);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AFileThatIsNotOpmlLeavesNoFolder()
    {
        string path = Path.Combine(Path.GetTempPath(), $"crea-import-{Guid.NewGuid():N}.opml");
        File.WriteAllText(path, "<html/>");
        try
        {
            Assert.False(_h.FeedList.ImportFeedList(path).Success);
            Assert.Empty(_h.Root.Children);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AFileWithoutATitleGoesIntoImportedFeedList()
    {
        string path = Path.Combine(Path.GetTempPath(), $"crea-import-{Guid.NewGuid():N}.opml");
        File.WriteAllText(path, "<opml version=\"1.0\"><body><outline text=\"A\" xmlUrl=\"https://a.example/feed\"/></body></opml>");
        try
        {
            _h.FeedList.ImportFeedList(path);
            Assert.Equal("Imported feed list", Assert.Single(_h.Root.Children).Title);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ExportingWritesFeedsWithoutCreasIds()
    {
        Node feed = _h.AddFeed("Feed", _h.AddFolder("Folder"), "https://export.example/feed");
        string path = Path.Combine(Path.GetTempPath(), $"crea-export-{Guid.NewGuid():N}.opml");
        try
        {
            _h.FeedList.ExportFeedList(path);
            string opml = File.ReadAllText(path);
            Assert.Contains("xmlUrl=\"https://export.example/feed\"", opml, StringComparison.Ordinal);
            Assert.DoesNotContain(feed.Id, opml, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
