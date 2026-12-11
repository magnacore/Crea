using Crea.Core.Model;

namespace Crea.Services.Tests;

/// <summary>The item list (liferea's itemlist.c) and the item history (item_history.c).</summary>
public sealed class ItemListTests : IDisposable
{
    private readonly Harness _h = new();
    private readonly ItemList _list;
    private readonly List<string> _events = [];

    public ItemListTests()
    {
        _list = new ItemList(_h.FeedList, _h.ItemState, _h.Merging, _h.Settings, _h.SearchFolders);
        _list.ItemAdded += (_, item) => _events.Add("+" + item.SourceId);
        _list.ItemRemoved += (_, id) => _events.Add("-" + id);
        _list.ItemUpdated += (_, item) => _events.Add("~" + item.SourceId);
        _list.ItemSelected += (_, item) => _events.Add("*" + (item?.SourceId ?? "none"));
    }

    public void Dispose() => _h.Dispose();

    private IEnumerable<string?> Listed() => _list.ListedIds.Select(id => _h.Items.Load(id)?.SourceId).Order();

    [Fact]
    public void SelectingAFeedListsItsItems()
    {
        Node feed = _h.AddFeed("Feed");
        _h.AddItem(feed, "a");
        _h.AddItem(feed, "b", read: true);

        _h.FeedList.Selected = feed;

        Assert.Equal(feed, _list.DisplayedNode);
        Assert.Equal(["a", "b"], Listed());
    }

    [Fact]
    public void FoldersListTheirChildrensUnreadItemsByDefault()
    {
        Node folder = _h.AddFolder("Folder");
        Node feed = _h.AddFeed("Feed", folder);
        _h.AddItem(feed, "unread");
        _h.AddItem(feed, "read", read: true);

        _h.FeedList.Selected = folder;
        Assert.Equal(["unread"], Listed());

        _h.Settings.FolderDisplayHideRead = false;
        _h.FeedList.Selected = null;
        _h.FeedList.Selected = folder;
        Assert.Equal(["read", "unread"], Listed());

        _h.Settings.FolderDisplayChildren = false;
        _h.FeedList.Selected = null;
        _h.FeedList.Selected = folder;
        Assert.Empty(_list.ListedIds);
        Assert.Null(_list.DisplayedNode);
    }

    [Fact]
    public void SearchFoldersListTheirMatchesAndHonourUnreadOnly()
    {
        Node feed = _h.AddFeed("Feed");
        Node important = _h.AddSearchFolder("Important", true, new SearchRule("flagged", string.Empty, true));
        _h.AddItem(feed, "flagged-unread", flagged: true);
        _h.AddItem(feed, "flagged-read", flagged: true, read: true);
        _h.AddItem(feed, "plain");

        _h.FeedList.Selected = important;
        Assert.Equal(["flagged-read", "flagged-unread"], Listed());

        important.SearchFolder!.UnreadOnly = true;
        _h.FeedList.Selected = null;
        _h.FeedList.Selected = important;
        Assert.Equal(["flagged-unread"], Listed());
    }

    [Fact]
    public void RemovingTheSelectedItemKeepsTheSelectionAViewMovedOnTo()
    {
        Node feed = _h.AddFeed("Feed");
        Item a = _h.AddItem(feed, "a");
        Item b = _h.AddItem(feed, "b");
        _h.FeedList.Selected = feed;
        _list.Select(a);
        _list.ItemRemoved += (_, id) =>
        {
            if (id == a.Id)
            {
                _list.Select(_h.Items.Load(b.Id));
            }
        };
        _events.Clear();

        _h.ItemState.Remove(_h.Items.Load(a.Id)!);

        Assert.Equal(b.Id, _list.SelectedId);
        Assert.Equal("*b", _events.Last(static entry => entry.StartsWith('*')));
    }

    [Fact]
    public void RemovingTheSelectedItemUnselectsWhenNothingElseIsSelected()
    {
        Node feed = _h.AddFeed("Feed");
        Item a = _h.AddItem(feed, "a");
        _h.FeedList.Selected = feed;
        _list.Select(a);
        _events.Clear();

        _h.ItemState.Remove(_h.Items.Load(a.Id)!);

        Assert.Equal(0, _list.SelectedId);
        Assert.Equal(["-" + a.Id, "*none"], _events);
    }

    [Fact]
    public void UnloadingClearsTheViewOnce()
    {
        Node feed = _h.AddFeed("Feed");
        _h.AddItem(feed, "a");
        _h.FeedList.Selected = feed;
        int cleared = 0;
        _list.AllItemsRemoved += (_, _) => cleared++;

        _h.FeedList.Selected = null;
        Assert.Equal(1, cleared);
        Assert.Null(_list.DisplayedNode);

        _list.Unload(); // nothing shown: nothing to clear
        Assert.Equal(1, cleared);
    }

    [Fact]
    public void AnItemWithAGuidAlreadyListedIsNotListedTwice()
    {
        Node folder = _h.AddFolder("Folder");
        _h.AddItem(_h.AddFeed("A", folder), "shared");
        _h.AddItem(_h.AddFeed("B", folder), "shared");
        _h.Settings.FolderDisplayHideRead = false;

        _h.FeedList.Selected = folder;

        Assert.Single(_list.ListedIds);
    }

    [Fact]
    public void SelectingAnItemMarksItRead()
    {
        Node feed = _h.AddFeed("Feed");
        Item item = _h.AddItem(feed, "a");
        _h.FeedList.Selected = feed;

        _list.Select(item);

        Assert.True(_h.Items.Load(item.Id)!.IsRead);
        Assert.Equal(item.Id, _list.SelectedId);
        Assert.Contains("*a", _events);
    }

    [Fact]
    public void AReadItemLeavesAnUnreadOnlyListWhenUnselected()
    {
        Node folder = _h.AddFolder("Folder");
        Node feed = _h.AddFeed("Feed", folder);
        Item a = _h.AddItem(feed, "a");
        Item b = _h.AddItem(feed, "b");
        _h.FeedList.Selected = folder;
        _events.Clear();

        _list.Select(a); // read now, but kept while selected
        Assert.Contains(a.Id, _list.ListedIds);

        _list.Select(b); // a goes when unselected
        Assert.DoesNotContain(a.Id, _list.ListedIds);
        Assert.Equal(["~a", "*a", "-" + a.Id, "~b", "*b"], _events);
    }

    [Fact]
    public void DeferDeleteModeHidesInsteadOfRemoving()
    {
        _h.Settings.DeferDeleteMode = true;
        Node folder = _h.AddFolder("Folder");
        Node feed = _h.AddFeed("Feed", folder);
        Item a = _h.AddItem(feed, "a");
        Item b = _h.AddItem(feed, "b");
        _h.FeedList.Selected = folder;

        _list.Select(a);
        _list.Select(b);

        Assert.Contains(a.Id, _list.ListedIds);
        Assert.True(_list.IsHidden(a.Id));

        _h.ItemState.SetRead(_h.Items.Load(a.Id)!, false); // passes again
        Assert.False(_list.IsHidden(a.Id));
    }

    [Fact]
    public void AnUnselectedItemThatStopsMatchingLeavesAtOnce()
    {
        Node folder = _h.AddFolder("Folder");
        Item a = _h.AddItem(_h.AddFeed("Feed", folder), "a");
        _h.FeedList.Selected = folder;

        _h.ItemState.SetRead(a, true);

        Assert.DoesNotContain(a.Id, _list.ListedIds);
    }

    [Fact]
    public void RemovingTheSelectedItemIsDeferredUntilItIsUnselected()
    {
        Node feed = _h.AddFeed("Feed");
        Item a = _h.AddItem(feed, "a");
        Item b = _h.AddItem(feed, "b");
        _h.FeedList.Selected = feed;
        _list.Select(a);

        _list.RequestRemove(_h.Items.Load(a.Id)!);
        Assert.NotNull(_h.Items.Load(a.Id));

        _list.Select(b);
        Assert.Null(_h.Items.Load(a.Id));
        Assert.DoesNotContain(a.Id, _list.ListedIds);

        _list.RequestRemove(_h.Items.Load(b.Id)!); // selected: deferred
        _list.RequestRemove(_h.Items.Load(b.Id)!);
        _h.FeedList.Selected = null;
        Assert.Null(_h.Items.Load(b.Id));
    }

    [Fact]
    public void MergedItemsAppearInTheFeedAndInFoldersAboveIt()
    {
        Node folder = _h.AddFolder("Folder");
        Node feed = _h.AddFeed("Feed", folder);
        Node other = _h.AddFeed("Other");
        _h.FeedList.Selected = folder;
        Item fresh = _h.AddItem(feed, "fresh");
        Item elsewhere = _h.AddItem(other, "elsewhere");

        _list.MergeItems(feed, [fresh]);
        _list.MergeItems(other, [elsewhere]);
        _list.MergeItems(feed, [fresh]);

        Assert.Equal(["fresh"], Listed());
    }

    [Fact]
    public void RemovingAllItemsOfTheDisplayedNodeEmptiesTheList()
    {
        Node feed = _h.AddFeed("Feed");
        _h.AddItem(feed, "a");
        _h.FeedList.Selected = feed;
        int cleared = 0;
        _list.AllItemsRemoved += (_, _) => cleared++;

        _h.ItemState.RemoveAll(feed);

        Assert.Empty(_list.ListedIds);
        Assert.Equal(1, cleared);
    }

    [Fact]
    public void HistoryRecordsSelectionsAndSkipsDeletedItems()
    {
        ItemHistory history = new();
        HashSet<long> deleted = [3];
        bool Exists(long id) => !deleted.Contains(id);
        foreach (long id in new long[] { 0, 1, 1, 2, 3, 4 })
        {
            history.Add(id);
        }

        Assert.Equal([1L, 2, 3, 4], history.Items);
        Assert.False(history.HasNext);
        Assert.Equal(2, history.Previous(Exists)); // 3 is gone
        Assert.Equal(1, history.Previous(Exists));
        Assert.Null(history.Previous(Exists));
        Assert.Equal(2, history.Next(Exists));
        history.Add(2); // the current item: not recorded again
        Assert.Equal(4, history.Items.Count);
    }

    [Fact]
    public void HistoryKeepsAtMostTwoHundredFiftyItems()
    {
        ItemHistory history = new();
        for (long id = 1; id <= ItemHistory.MaxSize + 10; id++)
        {
            history.Add(id);
        }

        Assert.Equal(ItemHistory.MaxSize, history.Items.Count);
        Assert.Equal(11, history.Items[0]);
        Assert.Equal(ItemHistory.MaxSize + 9, history.Previous(static _ => true));
    }
}
