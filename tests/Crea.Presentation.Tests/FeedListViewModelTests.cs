using Crea.Core.Model;

namespace Crea.Presentation.Tests;

/// <summary>The feed list pane (liferea's feed_list_view.c).</summary>
public sealed class FeedListViewModelTests : IAsyncDisposable
{
    private readonly Shell _shell = new();
    private readonly FeedListViewModel _vm;

    public FeedListViewModelTests()
    {
        _vm = new FeedListViewModel(_shell.Runtime.FeedList, _shell.Runtime.FaviconStore, _shell.Runtime.SearchFolders, _shell.Runtime.Sources);
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();

    private static string[] Titles(IEnumerable<FeedNodeViewModel> rows) => [.. rows.Select(static row => row.Title)];

    [Fact]
    public void RowsMirrorTheFeedList()
    {
        Assert.Equal(["Folder", "C"], Titles(_vm.Roots));
        Assert.Equal(["A", "B"], Titles(_vm.Roots[0].Children));
        Assert.True(_vm.Roots[0].IsFolder);
        Assert.False(_vm.Roots[1].IsFolder);
        Assert.Same(_shell.A, _vm.Row(_shell.A)!.Node);
    }

    [Fact]
    public void SelectionGoesBothWays()
    {
        _vm.Selected = _vm.Row(_shell.A);
        Assert.Same(_shell.A, _shell.Runtime.FeedList.Selected);

        _shell.Runtime.FeedList.Selected = _shell.C;
        Assert.Same(_vm.Row(_shell.C), _vm.Selected);

        _vm.Selected = null;
        Assert.Null(_shell.Runtime.FeedList.Selected);
    }

    [Fact]
    public void BadgesFollowTheUnreadCounts()
    {
        Assert.Equal(string.Empty, _vm.Row(_shell.A)!.Badge);

        _shell.AddItem(_shell.A, "one");
        _shell.AddItem(_shell.A, "two");
        _shell.AddItem(_shell.B, "three");

        Assert.Equal("2", _vm.Row(_shell.A)!.Badge);
        Assert.Equal("3", _vm.Row(_shell.Folder)!.Badge);

        _shell.Runtime.ItemState.MarkAllRead(_shell.A);
        _shell.Runtime.FeedList.FlushRecounts();

        Assert.Equal(string.Empty, _vm.Row(_shell.A)!.Badge);
        Assert.Equal("1", _vm.Row(_shell.Folder)!.Badge);
    }

    [Fact]
    public void AnUpdatedNodeAnnouncesItsIconAgain()
    {
        List<string?> changed = [];
        _vm.Row(_shell.A)!.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _shell.Runtime.FeedList.NodeWasUpdated(_shell.A);

        Assert.Contains(nameof(FeedNodeViewModel.IconPath), changed);
    }

    [Fact]
    public void ASearchFolderSetToTotalCountShowsItsItemCount()
    {
        Node folder = new NodeRegistry().Create(NodeProviders.SearchFolder);
        folder.SearchFolder = new SearchFolderDefinition { TotalCount = true };
        folder.ItemCount = 4;

        Assert.Equal("4", FeedNodeViewModel.BadgeFor(folder));

        folder.SearchFolder.TotalCount = false;
        Assert.Equal(string.Empty, FeedNodeViewModel.BadgeFor(folder));
    }

    [Fact]
    public void AddedRemovedAndMovedNodesFollow()
    {
        Node added = _shell.Runtime.FeedList.AddFolder("New");
        Assert.Contains(_vm.Row(added)!, _vm.Roots);

        _shell.Runtime.FeedList.Remove(_shell.B);
        Assert.Equal(["A"], Titles(_vm.Roots[0].Children));

        _shell.Runtime.FeedList.Move(_shell.C, _shell.Folder, 0);
        Assert.Equal(["C", "A"], Titles(_vm.Roots[0].Children));
        Assert.DoesNotContain("C", Titles(_vm.Roots));
    }

    [Fact]
    public void RemovingTheSelectedNodeClearsTheSelection()
    {
        _vm.Selected = _vm.Row(_shell.C);

        _shell.Runtime.FeedList.Remove(_shell.C);

        Assert.Null(_vm.Selected);
        Assert.Null(_vm.Row(_shell.Folder)!.Children.FirstOrDefault(static row => row.Title == "C"));
    }

    [Fact]
    public void TheCursorWalksTheVisibleRows()
    {
        Assert.True(_vm.MoveCursor(+1));
        Assert.Equal("Folder", _vm.Selected!.Title);
        Assert.True(_vm.MoveCursor(+1));
        Assert.Equal("A", _vm.Selected!.Title);
        Assert.True(_vm.MoveCursor(+1));
        Assert.True(_vm.MoveCursor(+1));
        Assert.Equal("C", _vm.Selected!.Title);
        Assert.False(_vm.MoveCursor(+1));

        _vm.Row(_shell.Folder)!.IsExpanded = false;
        Assert.True(_vm.MoveCursor(-1));
        Assert.Equal("Folder", _vm.Selected!.Title);
        Assert.False(_vm.MoveCursor(-1));
    }

    [Fact]
    public void ExpandingARowIsKeptWithTheNodeAndAnnounced()
    {
        List<Node> toggled = [];
        _vm.ExpansionToggled += (_, node) => toggled.Add(node);

        _vm.Row(_shell.Folder)!.IsExpanded = false;
        _vm.Row(_shell.Folder)!.IsExpanded = false;

        Assert.False(_shell.Folder.IsExpanded);
        Assert.Equal([_shell.Folder], toggled);
    }

    [Fact]
    public void NodesCannotBeDroppedIntoThemselvesOrIntoFeeds()
    {
        Assert.False(_vm.CanDrop(_shell.Folder, _shell.A, DropPosition.Before));
        Assert.False(_vm.CanDrop(_shell.A, _shell.A, DropPosition.After));
        Assert.False(_vm.CanDrop(_shell.C, _shell.A, DropPosition.Into));
        Assert.True(_vm.CanDrop(_shell.C, _shell.Folder, DropPosition.Into));
        Assert.True(_vm.CanDrop(_shell.C, _shell.A, DropPosition.After));
    }

    [Fact]
    public void DroppingMovesTheNode()
    {
        Assert.True(_vm.Drop(_shell.C, _shell.A, DropPosition.After));
        Assert.Equal(["A", "C", "B"], Titles(_vm.Roots[0].Children));

        Assert.True(_vm.Drop(_shell.B, _shell.Folder, DropPosition.Before));
        Assert.Equal(["B", "Folder"], Titles(_vm.Roots));

        Assert.True(_vm.Drop(_shell.B, _shell.Folder, DropPosition.Into));
        Assert.Equal(["A", "C", "B"], Titles(_vm.Roots[0].Children));

        Assert.False(_vm.Drop(_shell.Folder, _shell.A, DropPosition.Before));
    }

    [Fact]
    public void BelowEveryRowANodeGoesToTheEndOfTheTopLevel()
    {
        Node sub = _shell.Runtime.FeedList.Registry.Create(NodeProviders.Folder);
        sub.Title = "Sub";
        _shell.Runtime.FeedList.AddNode(sub, _shell.Folder);

        Assert.Equal((_shell.Runtime.FeedList.Root, -1), _vm.DropDestination(null, DropPosition.After));
        Assert.True(_vm.CanDrop(sub, null, DropPosition.After));
        Assert.True(_vm.Drop(sub, null, DropPosition.After)); // out of its folder

        Assert.Equal(["Folder", "C", "Sub"], Titles(_vm.Roots));
        Assert.Equal(["A", "B"], Titles(_vm.Roots[0].Children));
    }

    [Fact]
    public void AfterAnOpenFolderMeansItsFirstChildAsTheLineShows()
    {
        Assert.True(_shell.Folder.IsExpanded);
        Assert.Equal((_shell.Folder, 0), _vm.DropDestination(_shell.Folder, DropPosition.After));
        Assert.True(_vm.Drop(_shell.C, _shell.Folder, DropPosition.After));
        Assert.Equal(["C", "A", "B"], Titles(_vm.Roots[0].Children));

        _vm.Row(_shell.Folder)!.IsExpanded = false; // closed: after the whole folder
        Assert.True(_vm.Drop(_shell.C, _shell.Folder, DropPosition.After));
        Assert.Equal(["Folder", "C"], Titles(_vm.Roots));

        Node empty = _shell.Runtime.FeedList.Registry.Create(NodeProviders.Folder);
        empty.Title = "Empty";
        empty.IsExpanded = true;
        _shell.Runtime.FeedList.AddNode(empty, _shell.Runtime.FeedList.Root);
        Assert.Equal((_shell.Runtime.FeedList.Root, 3), _vm.DropDestination(empty, DropPosition.After)); // open but empty: after it
    }

    [Fact]
    public void TheMenuOffersWhatTheNodeCanDo()
    {
        FeedListMenu feed = _vm.MenuFor(_shell.A);
        Assert.True(feed.Update);
        Assert.False(feed.UpdateIsFolder);
        Assert.False(feed.New);
        Assert.False(feed.Rebuild);

        FeedListMenu folder = _vm.MenuFor(_shell.Folder);
        Assert.True(folder.Update);
        Assert.True(folder.UpdateIsFolder);
        Assert.True(folder.New);

        Node search = _shell.Runtime.FeedList.Registry.Create(NodeProviders.SearchFolder);
        search.SearchFolder = new SearchFolderDefinition();
        Assert.True(_vm.MenuFor(search).Rebuild);
    }
}
