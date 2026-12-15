using Crea.Core.Model;

namespace Crea.Presentation.Tests;

/// <summary>The item list pane (liferea's item_list_view.c) and its sorting.</summary>
public sealed class ItemListViewModelTests : IAsyncDisposable
{
    private readonly Shell _shell = new();
    private readonly ItemListViewModel _vm;

    public ItemListViewModelTests()
    {
        _vm = new ItemListViewModel(_shell.Runtime.ItemList, _shell.Runtime.ItemState, _shell.Runtime.FeedList, _shell.Runtime.FaviconStore);
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();

    private string[] Guids() => [.. _vm.Rows.Select(static row => row.Item.SourceId!)];

    private void Show(Node node)
    {
        _shell.Runtime.FeedList.Selected = null;
        _shell.Runtime.FeedList.Selected = node;
    }

    [Fact]
    public void RowsListTheNodesItemsNewestFirst()
    {
        _shell.AddItem(_shell.A, "old", day: 0);
        _shell.AddItem(_shell.A, "new", day: 2);
        _shell.AddItem(_shell.A, "mid", day: 1);

        Show(_shell.A);

        Assert.Equal(["new", "mid", "old"], Guids());
        Assert.Same(_shell.A, _vm.DisplayedNode);
    }

    [Fact]
    public void SortingIsKeptWithTheNode()
    {
        _shell.AddItem(_shell.A, "b", day: 0, title: "beta");
        _shell.AddItem(_shell.A, "a", day: 1, title: "Alpha");
        _shell.AddItem(_shell.A, "c", day: 2, title: "gamma");
        Show(_shell.A);

        _vm.SortBy(NodeSortColumn.Title);
        Assert.Equal(["c", "b", "a"], Guids()); // still reversed
        _vm.ToggleReverse();
        Assert.Equal(["a", "b", "c"], Guids());
        Assert.Equal((NodeSortColumn.Title, false), (_shell.A.SortColumn, _shell.A.SortReversed));

        Show(_shell.B);
        Show(_shell.A);
        Assert.Equal(["a", "b", "c"], Guids());
    }

    [Fact]
    public void ReverseOrderIsSavedWithTheFeedListAndReadAtTheNextStart()
    {
        _shell.AddItem(_shell.A, "a", day: 0);
        Show(_shell.A);

        _vm.ToggleReverse(); // oldest first
        _shell.Clock.Advance(Crea.Services.FeedList.SaveDelay + TimeSpan.FromSeconds(1));

        string saved = File.ReadAllText(_shell.Runtime.Directories.FeedListFile);
        System.Xml.Linq.XElement outline = System.Xml.Linq.XDocument.Parse(saved).Descendants("outline").Single(element => (string?)element.Attribute("id") == "feed-a");
        Assert.Equal("false", (string?)outline.Attribute("sortReversed")); // liferea's attribute
        NodeRegistry registry = new();
        Node root = registry.Create(NodeProviders.Folder);
        using (MemoryStream stream = new(System.Text.Encoding.UTF8.GetBytes(saved)))
        {
            new Crea.Opml.OpmlImporter(registry).Import(stream, root, Crea.Opml.OpmlTrust.Trusted);
        }

        Assert.False(registry.Find("feed-a")!.SortReversed); // what the next start reads
    }

    [Fact]
    public void TheWideViewSortsByTimeInsteadOfTitle()
    {
        _shell.AddItem(_shell.A, "b", day: 0, title: "beta");
        _shell.AddItem(_shell.A, "a", day: 1, title: "Alpha");
        Show(_shell.A);
        _vm.SortBy(NodeSortColumn.Title);
        _vm.ToggleReverse();
        Assert.Equal(["a", "b"], Guids());

        _vm.IsWide = true;
        Assert.Equal(["b", "a"], Guids());

        _vm.IsWide = false;
        Assert.Equal(["a", "b"], Guids());
    }

    [Theory]
    [InlineData(NodeSortColumn.State)]
    [InlineData(NodeSortColumn.Parent)]
    public void TiesAreBrokenByTimeThenId(NodeSortColumn column)
    {
        Item older = new() { Id = 1, ParentNodeId = "p" };
        older.SetTime(Shell.Day);
        Item newer = new() { Id = 2, ParentNodeId = "p" };
        newer.SetTime(Shell.Day.AddDays(1));
        Item twin = new() { Id = 3, ParentNodeId = "p" };
        twin.SetTime(Shell.Day.AddDays(1));

        Assert.True(ItemSorter.Compare(older, newer, column, reversed: false, wide: false) < 0);
        Assert.True(ItemSorter.Compare(newer, twin, column, reversed: false, wide: false) < 0);
        Assert.True(ItemSorter.Compare(older, newer, column, reversed: true, wide: false) > 0);
    }

    [Fact]
    public void StateSortsFlaggedBeforeUnreadBeforeRead()
    {
        // Ids run against the expected order, so a tie broken by id would fail.
        Item read = new() { Id = 3, IsRead = true };
        Item unread = new() { Id = 2 };
        Item flagged = new() { Id = 1, IsRead = true, IsFlagged = true };

        Assert.True(ItemSorter.Compare(read, unread, NodeSortColumn.State, reversed: false, wide: false) < 0);
        Assert.True(ItemSorter.Compare(unread, flagged, NodeSortColumn.State, reversed: false, wide: false) < 0);
    }

    [Fact]
    public void SelectingARowSelectsAndReadsTheItem()
    {
        Item item = _shell.AddItem(_shell.A, "x");
        Show(_shell.A);
        ItemRowViewModel row = _vm.Rows.Single();
        Assert.True(row.IsUnread);
        Assert.Equal(ItemStateIcon.Unread, row.StateIcon);

        _vm.Selected = row;

        Assert.Equal(item.Id, _shell.Runtime.ItemList.SelectedId);
        Assert.False(row.IsUnread);
        Assert.Equal(ItemStateIcon.None, row.StateIcon);
        Assert.Same(row, _vm.Selected);
    }

    [Fact]
    public void ReorderingARowDoesNotSelectItsNeighbour()
    {
        _shell.AddItem(_shell.A, "b", day: 0);
        _shell.AddItem(_shell.A, "a", day: 1);
        Show(_shell.A);
        _vm.SortBy(NodeSortColumn.State);

        // A list view moves its selection to another row when the selected row is removed or moved.
        _vm.Rows.CollectionChanged += (_, e) =>
        {
            if (e.Action is System.Collections.Specialized.NotifyCollectionChangedAction.Remove or System.Collections.Specialized.NotifyCollectionChangedAction.Move
                && e.OldItems![0] == _vm.Selected)
            {
                _vm.Selected = _vm.Rows.FirstOrDefault(row => row != e.OldItems[0]);
            }
        };
        ItemRowViewModel first = _vm.Rows[0];

        _vm.Selected = first;

        Assert.Same(first, _vm.Selected);
        Assert.Equal(first.Id, _shell.Runtime.ItemList.SelectedId);
        Assert.Single(_vm.Rows, static row => row.IsUnread);
    }

    [Fact]
    public void FlagAndReadStateToggle()
    {
        _shell.AddItem(_shell.A, "x");
        Show(_shell.A);
        ItemRowViewModel row = _vm.Rows.Single();

        _vm.ToggleFlag(row);
        Assert.True(row.IsFlagged);
        Assert.Equal(ItemStateIcon.Flagged, row.StateIcon);

        _vm.ToggleRead(row);
        Assert.False(row.IsUnread);
        Assert.True(_shell.Runtime.ItemState.Load(row.Id)!.IsRead);
    }

    [Fact]
    public void RemovingTheSelectedItemSelectsTheNextThenThePrevious()
    {
        _shell.AddItem(_shell.A, "c", day: 0);
        _shell.AddItem(_shell.A, "b", day: 1);
        _shell.AddItem(_shell.A, "a", day: 2);
        Show(_shell.A);
        _vm.Selected = _vm.Rows[1];

        _vm.Remove(_vm.Selected);
        Assert.Equal(["a", "c"], Guids());
        Assert.Equal("c", _vm.Selected!.Item.SourceId);
        Assert.Equal(_vm.Selected.Id, _shell.Runtime.ItemList.SelectedId);

        _vm.Remove(_vm.Selected);
        Assert.Equal("a", _vm.Selected!.Item.SourceId);

        long last = _vm.Selected.Id;
        _vm.Remove(_vm.Selected);
        Assert.Empty(_vm.Rows);
        Assert.Null(_vm.Selected);
        Assert.Equal(0, _shell.Runtime.ItemList.SelectedId);
        Assert.Null(_shell.Runtime.ItemState.Load(last));
    }

    [Fact]
    public void RemovingAnUnselectedItemKeepsTheSelection()
    {
        _shell.AddItem(_shell.A, "b", day: 0);
        _shell.AddItem(_shell.A, "a", day: 1);
        Show(_shell.A);
        _vm.Selected = _vm.Rows[0];

        _vm.Remove(_vm.Rows[1]);

        Assert.Equal(["a"], Guids());
        Assert.Equal("a", _vm.Selected!.Item.SourceId);
    }

    [Fact]
    public void TheCursorMovesThroughTheRows()
    {
        _shell.AddItem(_shell.A, "b", day: 0);
        _shell.AddItem(_shell.A, "a", day: 1);
        Show(_shell.A);

        Assert.True(_vm.MoveCursor(+1));
        Assert.Equal("a", _vm.Selected!.Item.SourceId);
        Assert.True(_vm.MoveCursor(+1));
        Assert.Equal("b", _vm.Selected!.Item.SourceId);
        Assert.False(_vm.MoveCursor(+1));
        Assert.True(_vm.MoveCursor(-1));
        Assert.True(_vm.MoveCursorToFirst());
        Assert.Equal("a", _vm.Selected!.Item.SourceId);
    }

    [Fact]
    public void FindUnreadLooksAfterTheStartOnly()
    {
        _shell.AddItem(_shell.A, "c", day: 0);
        _shell.AddItem(_shell.A, "b", day: 1, read: true);
        _shell.AddItem(_shell.A, "a", day: 2);
        Show(_shell.A);
        long first = _vm.Rows[0].Id;
        long last = _vm.Rows[2].Id;

        Assert.Equal("a", _vm.FindUnread(0)!.Item.SourceId);
        Assert.Equal("c", _vm.FindUnread(first)!.Item.SourceId);
        Assert.Null(_vm.FindUnread(last));
    }

    [Fact]
    public void MergedItemsJoinInSortOrder()
    {
        _shell.AddItem(_shell.A, "old", day: 0);
        _shell.AddItem(_shell.A, "new", day: 2);
        Show(_shell.A);

        Item mid = _shell.AddItem(_shell.A, "mid", day: 1);
        _shell.Runtime.ItemList.MergeItems(_shell.A, [mid]);

        Assert.Equal(["new", "mid", "old"], Guids());
    }

    [Fact]
    public void UntitledItemsShowTheirTeaser()
    {
        _shell.AddItem(_shell.A, "x", title: string.Empty);
        Show(_shell.A);

        Assert.Equal("Body x...", _vm.Rows.Single().Headline);
    }

    [Fact]
    public void PreviewsArePlainText()
    {
        Item item = _shell.AddItem(_shell.A, "x", title: string.Empty);
        item.SetDescription("<p>Tom &amp; Jerry&#39;s <b>show</b></p>");
        _shell.Runtime.Items.Save(item);
        Show(_shell.A);

        Assert.Equal("Tom & Jerry's show", _vm.Rows.Single().Preview);
        Assert.Equal("Tom & Jerry's show...", _vm.Rows.Single().Headline);
    }

    [Fact]
    public void AFeedsOwnItemsShowNoFavicon()
    {
        _shell.AddItem(_shell.A, "x");
        Show(_shell.A);

        Assert.Null(_vm.Rows.Single().FaviconPath);
    }

    [Fact]
    public void AChosenRowIsSelectedAfterTheInputAndOnlyTheLatestChoiceCounts()
    {
        _shell.AddItem(_shell.A, "a", day: 0);
        _shell.AddItem(_shell.A, "b", day: 1);
        Queue<Action> later = [];
        ItemListViewModel vm = new(_shell.Runtime.ItemList, _shell.Runtime.ItemState, _shell.Runtime.FeedList, _shell.Runtime.FaviconStore, later.Enqueue);
        Show(_shell.A);

        ItemRowViewModel first = vm.Rows[0];
        ItemRowViewModel second = vm.Rows[1];
        vm.Selected = first;
        Assert.Equal(0, _shell.Runtime.ItemList.SelectedId); // the list is still handling the click: nothing changes yet
        vm.Selected = second; // a second click before the first was acted on
        while (later.TryDequeue(out Action? action))
        {
            action();
        }

        Assert.Equal(second.Id, _shell.Runtime.ItemList.SelectedId);
        Assert.True(first.IsUnread); // the first choice was dropped, not read
    }
}
