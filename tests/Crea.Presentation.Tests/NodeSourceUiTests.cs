using Crea.Core.Model;
using Crea.Presentation.Dialogs;
using Crea.Services.Sources;

namespace Crea.Presentation.Tests;

/// <summary>Node sources in the window: "New Source...", the feed list menu, deleting, dragging, sorting and converting.</summary>
public sealed class NodeSourceUiTests : IAsyncDisposable
{
    private readonly Shell _shell = new();
    private readonly FakeUi _ui = new();
    private readonly MainViewModel _vm;

    public NodeSourceUiTests() => _vm = _shell.CreateMain(_ui);

    public async ValueTask DisposeAsync()
    {
        _vm.Dispose();
        await _shell.DisposeAsync();
    }

    private NodeSources Sources => _shell.Runtime.Sources;

    private Node AddSource(TestSourceType type, string title)
    {
        Node root = _shell.Runtime.FeedList.Registry.Create(NodeProviders.Source);
        root.Title = title;
        root.SourceType = type.Id;
        root.AttachSubscription(new Subscription("https://server.example/"));
        _shell.Runtime.FeedList.AddNode(root, _shell.Runtime.FeedList.Root);
        return root;
    }

    private Node AddFeed(Node parent, string title)
    {
        Node feed = _shell.Runtime.FeedList.Registry.Create(NodeProviders.Feed);
        feed.Title = title;
        feed.AttachSubscription(new Subscription($"https://{title.ToLowerInvariant()}.example/feed"));
        _shell.Runtime.FeedList.AddNode(feed, parent);
        return feed;
    }

    [Fact]
    public async Task NewSourceAsksForTheTypeThenTheAccount()
    {
        List<DialogViewModel> shown = [];
        _ui.DialogHandler = async dialog =>
        {
            shown.Add(dialog);
            switch (dialog)
            {
                case SourceTypeChooserViewModel chooser:
                    Assert.Equal(["Test fl_test_account", "Test fl_test_list"], chooser.Names); // creatable types, in order
                    Assert.False(await chooser.AcceptAsync()); // nothing selected yet
                    chooser.SelectedIndex = 0;
                    return await chooser.AcceptAsync();
                case SourceAccountViewModel account:
                    Assert.Equal("Test fl_test_account", account.Name);
                    Assert.Equal("Your test account & more.", account.Info);
                    Assert.True(account.ShowServer);
                    Assert.False(await account.AcceptAsync()); // "https://" alone is no server
                    account.Server = "https://reader.example/";
                    account.Username = "jane";
                    account.Password = "secret";
                    return await account.AcceptAsync();
                default:
                    return false;
            }
        };

        await _vm.OpenAsync(DialogKind.NewSource);

        Assert.Equal(2, shown.Count);
        Node root = Assert.IsType<SourceAccountViewModel>(shown[1]).Created!;
        Assert.Equal(("fl_test_account", "Test fl_test_account", "https://reader.example/", "jane", "secret"),
            (root.SourceType, root.Title, root.Subscription!.Source, root.Subscription.UpdateOptions.Username, root.Subscription.UpdateOptions.Password));
        Assert.Same(TestSourceType.Account, Sources.Get(root)!.Type);
    }

    [Fact]
    public async Task ALocationSourceIsMadeFromAFileOrAddress()
    {
        _ui.OpenFile = "/home/someone/planet.opml";
        OpmlSourceViewModel? location = null;
        _ui.DialogHandler = async dialog =>
        {
            switch (dialog)
            {
                case SourceTypeChooserViewModel chooser:
                    chooser.SelectedIndex = 1;
                    return await chooser.AcceptAsync();
                case OpmlSourceViewModel opml:
                    location = opml;
                    Assert.False(await opml.AcceptAsync()); // liferea accepted an empty location
                    await opml.SelectFileCommand.ExecuteAsync(null);
                    Assert.Equal("/home/someone/planet.opml", opml.Location);
                    return await opml.AcceptAsync();
                default:
                    return false;
            }
        };

        await _vm.OpenAsync(DialogKind.NewSource);

        Node root = location!.Created!;
        Assert.Equal(("Default fl_test_list", "/home/someone/planet.opml"), (root.Title, root.Subscription!.Source));
    }

    [Fact]
    public async Task AnAccountNeedsATitleAndAServerUnlessTheTypeHasOne()
    {
        SourceAccountViewModel account = new(Sources, TestSourceType.Account) { Server = "https://ok.example/", Name = " " };
        Assert.False(await account.AcceptAsync());
        account.Server = "ftp://ok.example/";
        account.Name = "Mine";
        Assert.False(await account.AcceptAsync());

        TestSourceType hosted = new("fl_hosted", NodeSourceCapabilities.DynamicCreation, NodeSourceSetup.Account, "https://hosted.example/reader");
        SourceAccountViewModel fixedServer = new(Sources, hosted);
        Assert.False(fixedServer.ShowServer);
        Assert.True(await fixedServer.AcceptAsync());
        Assert.Equal("https://hosted.example/reader", fixedServer.Created!.Subscription!.Source);
    }

    [Fact]
    public void TheMenuFollowsWhatTheNodesListAllows()
    {
        Node list = AddSource(TestSourceType.List, "List");
        Node listFeed = AddFeed(list, "Remote");
        Node account = AddSource(TestSourceType.Account, "Account");

        FeedListMenu listMenu = _vm.FeedList.MenuFor(list);
        Assert.True(listMenu.Delete); // liferea could not delete an OPML source from the menu
        Assert.True(listMenu.Properties);
        Assert.False(listMenu.New);
        Assert.False(listMenu.ConvertToLocal);
        Assert.False(listMenu.SortFeeds);

        FeedListMenu remote = _vm.FeedList.MenuFor(listFeed);
        Assert.False(remote.Delete);
        Assert.False(remote.Properties);

        FeedListMenu accountMenu = _vm.FeedList.MenuFor(account);
        Assert.True(accountMenu.NewSubscription);
        Assert.False(accountMenu.NewFolder);
        Assert.False(accountMenu.NewLocal);
        Assert.True(accountMenu.ConvertToLocal);

        FeedListMenu local = _vm.FeedList.MenuFor(_shell.Folder);
        Assert.True(local.NewSubscription && local.NewFolder && local.NewLocal);
        Assert.True(local.SortFeeds);
        Assert.False(local.ConvertToLocal);
    }

    [Fact]
    public async Task TheDeleteKeysLeaveNodesOfReadOnlyListsAlone()
    {
        Node list = AddSource(TestSourceType.List, "List");
        Node listFeed = AddFeed(list, "Remote");
        _shell.Runtime.FeedList.Selected = listFeed;

        await _vm.DeleteNodeAsync(listFeed);
        await _vm.DeleteNodeAsync(listFeed, confirm: false);

        Assert.Same(list, listFeed.Parent);
        Assert.Empty(_ui.Confirmations); // liferea's Delete key asked, then did nothing
    }

    [Fact]
    public void NodesAreDraggedOnlyWithinTheirList()
    {
        Node account = AddSource(TestSourceType.Account, "Account");
        Node remote = AddFeed(account, "Remote");

        Assert.False(_vm.FeedList.CanDrop(remote, _shell.Folder, DropPosition.Into));
        Assert.False(_vm.FeedList.CanDrop(_shell.C, account, DropPosition.Into));
        Assert.True(_vm.FeedList.CanDrop(account, _shell.Folder, DropPosition.Into));
        Assert.True(_vm.FeedList.Drop(account, _shell.Folder, DropPosition.Into));
        Assert.Same(_shell.Folder, account.Parent);
    }

    [Fact]
    public void SortFeedsFromTheToolsMenuSortsTheSelectedFeedsFolder()
    {
        Node folder = _shell.Folder;
        AddFeed(folder, "Aardvark");
        _shell.Runtime.FeedList.Selected = _shell.A;

        _vm.SortFeeds();

        Assert.Equal(["A", "Aardvark", "B"], folder.Children.Select(static node => node.Title));
    }

    [Fact]
    public void SortFeedsLeavesNodeSourcesAlone()
    {
        Node account = AddSource(TestSourceType.Account, "Account");
        AddFeed(account, "Zebra");
        AddFeed(account, "Ant");

        _vm.SortFeeds(account);

        Assert.Equal(["Zebra", "Ant"], account.Children.Select(static node => node.Title));
    }

    [Fact]
    public void ConvertToLocalTellsTheUser()
    {
        Node account = AddSource(TestSourceType.Account, "Account");

        _vm.ConvertToLocal(account);

        Assert.Same(NodeProviders.Folder, account.Provider);
        Assert.Equal(["The 'Account' subscription was successfully converted to local feeds!"], _ui.Infos);
    }

    [Fact]
    public async Task AFailedLoginAsksForTheAccountsCredentials()
    {
        Node root = Sources.Create(TestSourceType.Account, "Account", "https://server.example/", "fail", "wrong");
        await _shell.Runtime.WhenIdleAsync();

        AuthViewModel auth = Assert.IsType<AuthViewModel>(Assert.Single(_ui.Shown));
        Assert.Contains("Account", auth.Prompt);
        Assert.NotNull(root);
    }

    [Fact]
    public void ErrorsOfNodeSourcesAreShown()
    {
        Node account = AddSource(TestSourceType.Account, "Account");
        _shell.Runtime.FeedList.Selected = account;

        Assert.Null(Sources.AddFolder("Not now")); // the account adds no folders and is not logged in
        Assert.Null(_shell.Runtime.Updates.AddSubscription(new Subscription("https://new.example/feed")));

        Assert.Equal(2, _ui.Errors.Count(static error => error == "Login for 'Account' has not yet completed! Please wait until login is done."));
    }
}

/// <summary>"Bookmark at …" and "Post Bookmarks to".</summary>
public sealed class BookmarkUiTests : IAsyncDisposable
{
    private readonly Shell _shell = new();
    private readonly FakeUi _ui = new();
    private readonly MainViewModel _vm;

    public BookmarkUiTests() => _vm = _shell.CreateMain(_ui);

    public async ValueTask DisposeAsync()
    {
        _vm.Dispose();
        await _shell.DisposeAsync();
    }

    [Fact]
    public void AnItemIsBookmarkedAtTheChosenSiteInANewTab()
    {
        Item item = _shell.AddItem(_shell.A, "one", title: "Hello & bye", link: "https://a.example/1");
        _shell.Runtime.FeedList.Selected = _shell.A;
        Crea.Presentation.Dialogs.PreferencesViewModel preferences = new(_shell.Runtime, _vm);
        preferences.BookmarkSite = preferences.BookmarkSiteNames.ToList().IndexOf("Reddit");

        Assert.Equal("_Bookmark at Reddit", _vm.BookmarkLabel);
        _vm.BookmarkItem(_vm.Items.Rows.Single(row => row.Id == item.Id));

        TabViewModel tab = _vm.Tabs.Tabs[^1];
        Assert.Equal("Reddit", tab.Title);
        Assert.Equal("https://www.reddit.com/submit?url=https%3A%2F%2Fa.example%2F1&title=Hello%20%26%20bye", tab.Url);
        Assert.Equal("Reddit", _shell.Runtime.Settings.SocialBookmarkSite);
    }
}
