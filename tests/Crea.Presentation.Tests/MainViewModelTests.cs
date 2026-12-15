using Crea.Core.Model;
using Crea.Platform;

namespace Crea.Presentation.Tests;

/// <summary>The main window (liferea_shell.c and the shell, node, item and link actions).</summary>
public sealed class MainViewModelTests : IAsyncDisposable
{
    private readonly Shell _shell = new();
    private readonly FakeUi _ui = new();
    private readonly MainViewModel _vm;

    public MainViewModelTests()
    {
        _vm = _shell.CreateMain(_ui);
    }

    public async ValueTask DisposeAsync()
    {
        _vm.Dispose();
        await _shell.DisposeAsync();
    }

    private Task<bool> Key(string key, ChordModifiers modifiers = ChordModifiers.None, FocusArea focus = FocusArea.ItemList) =>
        _vm.HandleKeyAsync(key, modifiers, focus);

    private void Show(Node node)
    {
        _shell.Runtime.FeedList.Selected = null;
        _shell.Runtime.FeedList.Selected = node;
    }

    [Fact]
    public void TheLastSelectedNodeIsSelectedAgain()
    {
        Assert.False(_vm.RestoreSelection());

        _shell.Runtime.Settings.LastNodeSelected = "feed-b";
        Assert.True(_vm.RestoreSelection());
        Assert.Same(_shell.B, _shell.Runtime.FeedList.Selected);
        Assert.Same(_vm.FeedList.Row(_shell.B), _vm.FeedList.Selected);

        _shell.Runtime.FeedList.Selected = null;
        _shell.Runtime.Settings.LastNodeSelected = "gone";
        Assert.False(_vm.RestoreSelection());
        Assert.Null(_shell.Runtime.FeedList.Selected);
    }

    [Fact]
    public async Task CtrlUUpdatesEverything()
    {
        Assert.True(await Key("U", ChordModifiers.Control));
        await _shell.Runtime.WhenIdleAsync();

        Assert.Contains("https://a.example/feed", _shell.Fetcher.Requested);
        Assert.Contains("https://b.example/feed", _shell.Fetcher.Requested);
        Assert.Contains("https://c.example/feed", _shell.Fetcher.Requested);
        Assert.Null(_vm.Toast);
    }

    [Fact]
    public async Task UpdatingOfflineOnlySaysSo()
    {
        _shell.Network.SetOnline(false);

        await _vm.ExecuteAsync(AppAction.UpdateAll);
        await _vm.UpdateNodeAsync(_shell.A);
        await _shell.Runtime.WhenIdleAsync();

        Assert.Empty(_shell.Fetcher.Requested);
        Assert.Equal("Crea is in offline mode. No update possible.", _vm.Toast);
    }

    [Fact]
    public async Task CommandKeyIsUsedOnMacOs()
    {
        using MainViewModel mac = _shell.CreateMain(_ui, OperatingSystemKind.MacOs);

        Assert.False(await mac.HandleKeyAsync("Q", ChordModifiers.Control, FocusArea.Other));
        Assert.True(await mac.HandleKeyAsync("Q", ChordModifiers.Meta, FocusArea.Other));
        Assert.Equal(1, _ui.Quits);
    }

    [Fact]
    public async Task ToastsStackUpAndEachStaysFiveSeconds()
    {
        _vm.ShowToast("one");
        _shell.Clock.Advance(TimeSpan.FromSeconds(2));
        _vm.ShowToast("two"); // shown at once, below the first (liferea's waited behind it)
        Assert.Equal(["one", "two"], _vm.Toasts.Select(static toast => toast.Message));
        Assert.Equal("two", _vm.Toast); // the newest

        _shell.Clock.Advance(TimeSpan.FromSeconds(3)); // the first has had its five seconds
        Assert.Equal(["two"], _vm.Toasts.Select(static toast => toast.Message));
        _shell.Clock.Advance(TimeSpan.FromSeconds(1.9));
        Assert.Single(_vm.Toasts);
        _shell.Clock.Advance(TimeSpan.FromSeconds(0.1));
        Assert.Empty(_vm.Toasts);
        Assert.Null(_vm.Toast);
        await Task.CompletedTask;
    }

    [Fact]
    public void AtMostFourToastsAreShownTheOldestMakingWay()
    {
        int timers = _shell.Clock.LiveTimers;
        for (int index = 1; index <= MainViewModel.MaxToasts + 2; index++)
        {
            _vm.ShowToast("Saved " + index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Assert.Equal(["Saved 3", "Saved 4", "Saved 5", "Saved 6"], _vm.Toasts.Select(static toast => toast.Message));
        Assert.Equal(timers + MainViewModel.MaxToasts, _shell.Clock.LiveTimers); // a toast pushed out takes its timer along
        _vm.ShowToast("Saved 6"); // the same message again is a toast of its own
        Assert.Equal(["Saved 4", "Saved 5", "Saved 6", "Saved 6"], _vm.Toasts.Select(static toast => toast.Message));

        _shell.Clock.Advance(MainViewModel.ToastDuration);
        Assert.Empty(_vm.Toasts);
    }

    [Fact]
    public void TheSameMessageTwiceIsTwoToastsOnTheirOwnTimers()
    {
        _vm.ShowToast("“A video” saved to youtube.txt.");
        _shell.Clock.Advance(TimeSpan.FromSeconds(3));
        _vm.ShowToast("“A video” saved to youtube.txt.");

        _shell.Clock.Advance(TimeSpan.FromSeconds(2)); // the first is done
        Assert.Single(_vm.Toasts);
        _shell.Clock.Advance(TimeSpan.FromSeconds(3)); // so is the second: neither took the other's timer
        Assert.Empty(_vm.Toasts);
    }

    [Fact]
    public async Task UpdateNotificationsBecomeToasts()
    {
        _shell.Fetcher.Statuses["https://a.example/feed"] = 410;

        await _vm.UpdateNodeAsync(_shell.A);
        await _shell.Runtime.WhenIdleAsync();

        Assert.Equal("\"A\" is discontinued. Crea won't update it anymore!", _vm.Toast);
    }

    [Fact]
    public async Task TheSubtitleCountsRunningUpdates()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _shell.Fetcher.Gate = gate;
        try
        {
            _vm.UpdateAll();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (_vm.Subtitle is null)
            {
                await Task.Delay(10, timeout.Token);
            }

            Assert.Matches(@"^Updating \(\d+ / 3\) \.\.\.$", _vm.Subtitle);
        }
        finally
        {
            gate.SetResult();
        }

        await _shell.Runtime.WhenIdleAsync();
        await _shell.Runtime.Dispatcher.InvokeAsync(static () => { });
        Assert.Null(_vm.Subtitle);
    }

    [Fact]
    public async Task MarkAllReadAsksFirstWhenConfigured()
    {
        _shell.AddItem(_shell.A, "x");
        _shell.Runtime.FeedList.Selected = _shell.A;
        _ui.ConfirmAnswer = false;

        await Key("R", ChordModifiers.Control);
        Assert.Equal(1, _shell.A.UnreadCount);
        Assert.Equal("Are you sure you want to mark all items in A as read ?", _ui.Confirmations.Single());
        Assert.True(_ui.Requests.Single().OfferDontAskAgain);

        _ui.ConfirmAnswer = true;
        await Key("R", ChordModifiers.Control);
        _shell.Runtime.FeedList.FlushRecounts();
        Assert.Equal(0, _shell.A.UnreadCount);

        _shell.AddItem(_shell.A, "y");
        _shell.Runtime.Settings.ConfirmMarkAllRead = false;
        _ui.ConfirmAnswer = false;
        await Key("R", ChordModifiers.Control);
        _shell.Runtime.FeedList.FlushRecounts();
        Assert.Equal(0, _shell.A.UnreadCount);
        Assert.Equal(2, _ui.Confirmations.Count);
    }

    [Fact]
    public async Task MarkingEverythingReadNamesAllFeedsAndDoNotAskAgainSticks()
    {
        _shell.AddItem(_shell.A, "x");
        _shell.AddItem(_shell.C, "y");
        _ui.ConfirmAnswer = false;
        _ui.DontAskAgainAnswer = true;

        await _vm.MarkAllFeedsReadAsync();
        Assert.Equal("Are you sure you want to mark all items in all feeds as read ?", _ui.Confirmations.Single());
        Assert.False(_shell.Runtime.Settings.ConfirmMarkAllRead);
        _shell.Runtime.FeedList.FlushRecounts();
        Assert.Equal(1, _shell.C.UnreadCount);

        await _vm.MarkAllFeedsReadAsync();
        _shell.Runtime.FeedList.FlushRecounts();
        Assert.Single(_ui.Confirmations);
        Assert.Equal((0, 0), (_shell.A.UnreadCount, _shell.C.UnreadCount));
    }

    [Fact]
    public async Task DeleteInTheFeedListAsksAndShiftDeleteDoesNot()
    {
        _shell.Runtime.FeedList.Selected = _shell.Folder;
        _ui.ConfirmAnswer = false;

        Assert.True(await Key("Delete", focus: FocusArea.FeedList));
        Assert.NotNull(_shell.Runtime.FeedList.Find("folder"));
        Assert.Equal("Are you sure that you want to delete \"Folder\" and its contents?", _ui.Confirmations.Single());
        Assert.Equal(("Deletion Confirmation", "_Delete"), (_ui.Requests[0].Title, _ui.Requests[0].AcceptLabel));

        _shell.Runtime.FeedList.Selected = _shell.C;
        Assert.True(await Key("Delete", focus: FocusArea.FeedList));
        Assert.Equal("Are you sure that you want to delete \"C\"?", _ui.Confirmations[1]);

        Assert.True(await Key("Delete", ChordModifiers.Shift, FocusArea.FeedList));
        Assert.Null(_shell.Runtime.FeedList.Find("feed-c"));
        Assert.Equal(2, _ui.Confirmations.Count);
    }

    [Fact]
    public async Task AnEmptyFolderIsStillAskedAboutAsAFolder()
    {
        Node empty = _shell.Runtime.FeedList.AddFolder("Empty");
        _ui.ConfirmAnswer = false;

        await _vm.DeleteNodeAsync(empty);

        Assert.Equal("Are you sure that you want to delete \"Empty\" and its contents?", _ui.Confirmations.Single());
        Assert.NotNull(_shell.Runtime.FeedList.Find(empty.Id));
    }

    [Fact]
    public async Task ASingleUpdateShowsNoSubtitle()
    {
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _shell.Fetcher.Gate = gate;
        try
        {
            await _vm.UpdateNodeAsync(_shell.A);
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            while (!_shell.Fetcher.Requested.Contains("https://a.example/feed"))
            {
                await Task.Delay(10, timeout.Token);
            }

            Assert.Equal(1, _shell.Runtime.Queue.Progress.Count);
            Assert.Null(_vm.Subtitle);
        }
        finally
        {
            gate.SetResult();
        }

        await _shell.Runtime.WhenIdleAsync();
    }

    [Fact]
    public async Task DeleteInTheItemListRemovesTheSelectedItem()
    {
        Item item = _shell.AddItem(_shell.A, "x");
        Show(_shell.A);
        _vm.Items.Selected = _vm.Items.Rows.Single();

        Assert.True(await Key("Delete"));

        Assert.Empty(_vm.Items.Rows);
        Assert.Null(_shell.Runtime.ItemState.Load(item.Id));

        Assert.True(await Key("Delete"));
        Assert.Equal("No item has been selected", _vm.Toast);
    }

    [Fact]
    public async Task NextUnreadGoesOnInTheListThenWrapsThenToTheNextFeed()
    {
        _shell.AddItem(_shell.A, "a3", day: 0);
        _shell.AddItem(_shell.A, "a2", day: 1, read: true);
        _shell.AddItem(_shell.A, "a1", day: 2);
        _shell.AddItem(_shell.C, "c1");
        Show(_shell.A);
        _vm.Items.Selected = _vm.Items.Rows[1];

        Assert.True(await Key("N"));
        Assert.Equal("a3", _vm.Items.Selected!.Item.SourceId);

        Assert.True(await Key("N", ChordModifiers.Control));
        Assert.Equal("a1", _vm.Items.Selected!.Item.SourceId);

        Assert.True(_vm.NextUnread());
        Assert.Same(_shell.C, _shell.Runtime.FeedList.Selected);
        Assert.Equal("c1", _vm.Items.Selected!.Item.SourceId);

        Assert.False(_vm.NextUnread());
    }

    [Fact]
    public async Task NextUnreadShowsTheHeadlines()
    {
        _shell.AddItem(_shell.A, "x");
        Show(_shell.A);
        _vm.Tabs.Open("https://elsewhere.example");

        Assert.True(await Key("N"));
        Assert.Same(_vm.Tabs.Headlines, _vm.Tabs.Current);
    }

    [Fact]
    public async Task SkimmingScrollsUntilThePageEndsThenGoesToTheNextUnread()
    {
        _shell.Runtime.Settings.BrowseKeySetting = 0;
        _shell.AddItem(_shell.A, "b", day: 0);
        _shell.AddItem(_shell.A, "a", day: 1);
        Show(_shell.A);
        _vm.Items.Selected = _vm.Items.Rows[0];
        FakeHeadlinesView view = new(pages: 1);
        _vm.HeadlinesView = view;

        Assert.True(await Key("Space"));
        Assert.Equal("a", _vm.Items.Selected!.Item.SourceId);

        Assert.True(await Key("Space"));
        Assert.Equal("b", _vm.Items.Selected!.Item.SourceId);
        Assert.Equal(2, view.Scrolls);
    }

    [Fact]
    public async Task SpaceTogglesReadInTheItemListWhenSkimmingUsesAModifier()
    {
        _shell.Runtime.Settings.BrowseKeySetting = 1;
        _shell.AddItem(_shell.A, "x");
        Show(_shell.A);
        _vm.Items.Selected = _vm.Items.Rows.Single();
        Assert.False(_vm.Items.Selected.IsUnread);

        Assert.True(await Key("Space"));

        Assert.True(_vm.Items.Rows.Single().IsUnread);
    }

    [Fact]
    public async Task LettersMoveThroughItemsAndFeeds()
    {
        _shell.AddItem(_shell.A, "a2", day: 0);
        _shell.AddItem(_shell.A, "a1", day: 1);
        _shell.AddItem(_shell.B, "b1");
        Show(_shell.A);
        _vm.FeedList.Selected = _vm.FeedList.Row(_shell.A);

        await Key("F");
        Assert.Equal("a1", _vm.Items.Selected!.Item.SourceId);
        await Key("F");
        Assert.Equal("a2", _vm.Items.Selected!.Item.SourceId);
        await Key("B");
        Assert.Equal("a1", _vm.Items.Selected!.Item.SourceId);

        await Key("D");
        Assert.Same(_shell.B, _shell.Runtime.FeedList.Selected);
        Assert.Equal("b1", _vm.Items.Selected!.Item.SourceId);

        await Key("U");
        Assert.Same(_shell.A, _shell.Runtime.FeedList.Selected);
        Assert.Equal("a1", _vm.Items.Selected!.Item.SourceId);
    }

    [Fact]
    public async Task ReadAndFlagShortcutsToggleTheSelectedItem()
    {
        _shell.AddItem(_shell.A, "x");
        Show(_shell.A);
        _vm.Items.Selected = _vm.Items.Rows.Single();

        await Key("M", ChordModifiers.Control);
        Assert.True(_vm.Items.Selected.IsUnread);
        await Key("T", ChordModifiers.Control);
        Assert.True(_vm.Items.Selected.IsFlagged);
    }

    [Fact]
    public async Task ZoomIsChangedAndRemembered()
    {
        await Key("OemPlus", ChordModifiers.Control);
        Assert.Equal(1.2, _vm.Tabs.Current.Zoom, 3);
        Assert.Equal(120, _shell.Runtime.Settings.LastZoomLevel);

        await Key("OemMinus", ChordModifiers.Control);
        Assert.Equal(0.96, _vm.Tabs.Current.Zoom, 3);
        Assert.Equal(96, _shell.Runtime.Settings.LastZoomLevel);

        await Key("D0", ChordModifiers.Control);
        Assert.Equal(1.0, _vm.Tabs.Current.Zoom, 3);
        Assert.Equal(100, _shell.Runtime.Settings.LastZoomLevel);
    }

    [Fact]
    public async Task TheRememberedZoomIsUsedAtStart()
    {
        _shell.Runtime.Settings.LastZoomLevel = 150;
        using MainViewModel again = _shell.CreateMain(_ui);

        Assert.Equal(1.5, again.Tabs.Headlines.Zoom, 3);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task WithoutRememberingTheZoomAStartShowsPagesAt100Percent()
    {
        _shell.Runtime.Settings.LastZoomLevel = 150;
        await _vm.OpenAsync(DialogKind.Preferences);
        Assert.True(_ui.Preferences!.RememberZoomLevel);

        _ui.Preferences.RememberZoomLevel = false;
        using MainViewModel again = _shell.CreateMain(_ui);

        Assert.False(_shell.Runtime.Settings.RememberZoomLevel);
        Assert.Equal(1.0, again.Tabs.Headlines.Zoom, 3);
        Assert.Equal(150, _shell.Runtime.Settings.LastZoomLevel); // kept for when remembering is on again
    }

    [Fact]
    public void AnOutOfRangeRememberedZoomIsClamped()
    {
        _shell.Runtime.Settings.LastZoomLevel = 4000;
        using MainViewModel again = _shell.CreateMain(_ui);

        Assert.Equal(5.0, again.Tabs.Headlines.Zoom, 3);
    }

    [Fact]
    public void TheViewModeIsRememberedAndAutomaticFollowsTheWindow()
    {
        _vm.ViewMode = ViewMode.Wide;
        Assert.Equal(1, _shell.Runtime.Settings.DefaultViewMode);
        Assert.Equal(ViewMode.Wide, _vm.EffectiveViewMode);
        Assert.True(_vm.Items.IsWide);

        _vm.ViewMode = ViewMode.Automatic;
        Assert.Equal(2, _shell.Runtime.Settings.DefaultViewMode);
        _vm.UpdateLayout(1000, 200, 900);
        Assert.Equal(ViewMode.Normal, _vm.EffectiveViewMode);
        Assert.False(_vm.Items.IsWide);
        _vm.UpdateLayout(2000, 200, 900);
        Assert.True(_vm.Items.IsWide);
    }

    [Fact]
    public async Task WindowShortcutsReachTheWindow()
    {
        await Key("F11");
        await Key("Q", ChordModifiers.Control);
        await Key("OemQuestion", ChordModifiers.Control | ChordModifiers.Shift);

        Assert.Equal(1, _ui.FullscreenToggles);
        Assert.Equal(1, _ui.Quits);
        Assert.Equal(DialogKind.Shortcuts, _ui.Dialogs.Single().Kind);
    }

    [Fact]
    public async Task F1OpensTheHelpTopicsInATab()
    {
        await Key("F1");

        Assert.Equal(MainViewModel.HelpTopicsUrl, _vm.Tabs.Current.Url);
        Assert.Equal("Help Topics", _vm.Tabs.Current.Title);
        Assert.True(_vm.Tabs.Current.IsUrlBarHidden);

        await Key("W", ChordModifiers.Control);
        Assert.Same(_vm.Tabs.Headlines, _vm.Tabs.Current);
    }

    [Fact]
    public async Task SearchListsMatchingItemsAndClosingTheSearchDropsThem()
    {
        _shell.AddItem(_shell.A, "x");
        _shell.AddItem(_shell.C, "y");
        _shell.Runtime.FeedList.Selected = _shell.A;

        await Key("F", ChordModifiers.Control);
        Assert.True(_vm.IsSearchVisible);
        _vm.SearchText = "Body y";
        await _vm.SearchAsync();

        Assert.Null(_shell.Runtime.FeedList.Selected);
        Assert.Equal("y", _vm.Items.Rows.Single().Item.SourceId);
        Assert.Equal("Search Result: Body y", _vm.Items.DisplayedNode!.Title);

        await Key("F", ChordModifiers.Control);
        Assert.False(_vm.IsSearchVisible);
        Assert.Empty(_vm.Items.Rows);
        Assert.Null(_vm.Items.DisplayedNode);
    }

    [Fact]
    public async Task AnEmptySearchDoesNothing()
    {
        _shell.Runtime.FeedList.Selected = _shell.A;
        _vm.SearchText = "   ";

        await _vm.SearchAsync();

        Assert.Same(_shell.A, _shell.Runtime.FeedList.Selected);
    }

    [Fact]
    public async Task ItemsOpenWhereTheSettingSays()
    {
        _shell.AddItem(_shell.A, "x", link: "https://a.example/x");
        _shell.AddItem(_shell.A, "nolink", day: 1);
        Show(_shell.A);
        ItemRowViewModel linked = _vm.Items.Rows.Single(static row => row.Item.SourceId == "x");

        _vm.Items.Selected = linked;
        await Key("Return");
        Assert.Equal(["https://a.example/x"], _ui.Opened);

        _shell.Runtime.Settings.BrowseInsideApplication = true;
        await Key("Return");
        Assert.Equal("https://a.example/x", _vm.Tabs.Current.Url);

        await Key("D", ChordModifiers.Control);
        Assert.Equal(2, _ui.Opened.Count);

        _vm.OpenItem(_vm.Items.Rows.Single(static row => row.Item.SourceId == "nolink"));
        Assert.Equal("This item has no link.", _vm.Toast);
    }

    [Fact]
    public void LinksFollowLifereasPolicy()
    {
        Assert.False(_vm.LinkClicked("https://x.example", middleClick: false, inTab: false));
        Assert.Equal(["https://x.example"], _ui.Opened);

        Assert.True(_vm.LinkClicked("https://y.example", middleClick: false, inTab: true));

        Assert.False(_vm.LinkClicked("https://z.example", middleClick: true, inTab: false));
        Assert.Equal("https://z.example", _vm.Tabs.Current.Url);

        _shell.Runtime.Settings.BrowseInsideApplication = true;
        Assert.True(_vm.LinkClicked("https://w.example", middleClick: false, inTab: false));
        Assert.Single(_ui.Opened);
    }

    [Fact]
    public async Task SubscribingToAKnownAddressAsksFirst()
    {
        _ui.ConfirmAnswer = false;
        Assert.Null(await _vm.SubscribeAsync("feed:https://a.example/feed"));
        Assert.Contains("(\"A\")", _ui.Confirmations.Single(), StringComparison.Ordinal);

        Node? added = await _vm.SubscribeAsync("feed:https://new.example/feed");
        await _shell.Runtime.WhenIdleAsync();
        Assert.Equal("https://new.example/feed", added!.Subscription!.Source);
        Assert.Single(_ui.Confirmations);
    }

    [Fact]
    public void ItemLinksAndAuthorsAreUsed()
    {
        _shell.AddItem(_shell.A, "x", link: "https://a.example/x", author: "Jane Doe <jane@example.org>", title: "Hello world");
        _shell.AddItem(_shell.A, "anon", day: 1, author: "Anonymous");
        Show(_shell.A);
        ItemRowViewModel x = _vm.Items.Rows.Single(static row => row.Item.SourceId == "x");

        _vm.CopyItemLocation(x);
        Assert.Equal(["https://a.example/x"], _ui.Copied);

        Assert.True(_vm.EmailAuthor(x));
        Assert.Equal("mailto:jane@example.org?subject=Hello%20world", _ui.Opened.Single());
        Assert.False(_vm.EmailAuthor(_vm.Items.Rows.Single(static row => row.Item.SourceId == "anon")));
    }

    [Fact]
    public void SavingALinkWithoutADownloadPluginSaysSo()
    {
        _vm.SaveLink("https://a.example/file.mp3");

        Assert.Equal("No download plugin is active. Enable one in Preferences → Plugins.", _vm.Toast);
    }

    [Fact]
    public void LinksOpenByDefaultWhereTheSettingSays()
    {
        _vm.OpenLinkDefault("https://x.example");
        Assert.Equal(["https://x.example"], _ui.Opened);

        _shell.Runtime.Settings.BrowseInsideApplication = true;
        _vm.OpenLinkDefault("https://y.example");
        Assert.Equal("https://y.example", _vm.Tabs.Current.Url);
        Assert.Single(_ui.Opened);
    }

    [Fact]
    public void ItemsAreCopiedToNewsBins()
    {
        _shell.AddItem(_shell.A, "x");
        Node bin = _shell.Runtime.NewsBins.Create("Bin", alwaysShowInReducedMode: false);
        Show(_shell.A);

        Assert.Equal([bin], _vm.NewsBinTargets);
        _vm.CopyToNewsBin(_vm.Items.Rows.Single(), bin);

        Assert.Single(_shell.Runtime.ItemState.ItemIdsOf(bin));
    }

    [Fact]
    public void DiscoverFeedsAndTheUpdateMonitor()
    {
        _vm.DiscoverFeeds();
        Assert.Equal([MainViewModel.DiscoverFeedsUrl], _ui.Opened);

        _vm.ShowUpdateMonitor();
        Assert.True(_vm.Tabs.Current.IsUpdateMonitor);
        Assert.Contains("A", _vm.UpdateMonitorPage(new Rendering.PageOptions(Rendering.PageTheme.Dark)).Html, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandingAFolderSavesTheFeedList()
    {
        _vm.FeedList.Row(_shell.Folder)!.IsExpanded = false;
        _shell.Clock.Advance(TimeSpan.FromSeconds(6));

        string saved = File.ReadAllText(_shell.Runtime.Directories.FeedListFile);
        Assert.Contains("expanded=\"false\"", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheThemeFollowsTheOsAndPagesAreRenderedAgain()
    {
        _shell.AddItem(_shell.A, "x");
        Show(_shell.A);
        await _shell.Runtime.ContentView.WhenIdleAsync();
        List<Rendering.RenderedPage> refreshed = [];
        _vm.PageRefreshed += (_, page) => refreshed.Add(page);
        Assert.Equal(Rendering.PageTheme.Dark, _vm.Theme);

        _vm.ApplyColorScheme(OsColorScheme.NoPreference);
        _vm.ApplyColorScheme(OsColorScheme.Unknown);
        await _shell.Runtime.ContentView.WhenIdleAsync();
        Assert.Empty(refreshed);

        _vm.ApplyColorScheme(OsColorScheme.Light);
        await _shell.Runtime.ContentView.WhenIdleAsync();
        Assert.Equal(Rendering.PageTheme.Light, _vm.Theme);
        Assert.Contains("data-theme=\"light\"", refreshed.Single().Html, StringComparison.Ordinal);

        _vm.ApplyColorScheme(OsColorScheme.NoPreference);
        await _shell.Runtime.ContentView.WhenIdleAsync();
        Assert.Equal(Rendering.PageTheme.Dark, _vm.Theme);
        Assert.Contains("data-theme=\"dark\"", refreshed[1].Html, StringComparison.Ordinal);
    }

    [Fact]
    public void TheViewportWidthReachesThePageOptions()
    {
        _vm.UpdateViewportWidth(812.4);
        Assert.Equal(812, _shell.Runtime.PageOptions.ViewportWidth);

        _vm.UpdateViewportWidth(0);
        Assert.Equal(812, _shell.Runtime.PageOptions.ViewportWidth);
    }

    [Fact]
    public async Task ShownPagesAndRequestedAddressesReachTheItemView()
    {
        _shell.AddItem(_shell.A, "x", link: "https://a.example/x");
        Show(_shell.A);
        await _shell.Runtime.ContentView.WhenIdleAsync();

        Assert.Equal("node", _vm.HeadlinesPage!.Kind);
        Assert.Null(_vm.HeadlinesUrl);

        _shell.A.Subscription!.LoadItemLink = true;
        _vm.Items.Selected = _vm.Items.Rows.Single();
        Assert.Null(_vm.HeadlinesPage);
        Assert.Equal("https://a.example/x", _vm.HeadlinesUrl);
    }

    [Theory]
    [InlineData("https://new.example/feed", "https://new.example/feed")]
    [InlineData("  feed:https://new.example/rss  ", "feed:https://new.example/rss")]
    [InlineData("# a comment\r\nhttps://first.example/\r\nhttps://second.example/", "https://first.example/")]
    [InlineData("feed:|rm -rf ~", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("just some words", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OnlyWebAddressesDroppedFromOutsideSubscribe(string? text, string? expected) =>
        Assert.Equal(expected, MainViewModel.DroppedAddress(text));

    [Fact]
    public async Task SaveLinkAppendsTheSelectedItemsLinkAndSaysSo()
    {
        string folder = Directory.CreateTempSubdirectory("crea-savelink-").FullName;
        try
        {
            string file = Path.Combine(folder, "youtube.txt");
            await _vm.OpenAsync(DialogKind.Preferences);
            _ui.Preferences!.SaveLinkFile = "  " + file + "  ";
            Assert.Equal(file, _shell.Runtime.Settings.SaveLinkFile); // kept, trimmed

            _shell.AddItem(_shell.A, "v1", title: "How the bus works", link: "https://www.youtube.com/watch?v=abc");
            _shell.Runtime.FeedList.Selected = _shell.A;
            _vm.Items.Selected = _vm.Items.Rows[0];

            Assert.True(_vm.SaveLinkToFile().Saved);
            Assert.Equal("https://www.youtube.com/watch?v=abc\n", File.ReadAllText(file));
            Assert.Equal("“How the bus works” saved to youtube.txt.", _vm.Toast); // which item went in, and where

            _vm.Tabs.Open("https://www.youtube.com/@channel"); // a page in front: its address
            _vm.SaveLinkButtonCommand.Execute(null);
            Assert.Equal("https://www.youtube.com/watch?v=abc\nhttps://www.youtube.com/@channel\n", File.ReadAllText(file));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("Short title", "Short title")]
    [InlineData("A very long video title that goes on and on about many things until it is far too long for a toast message", "A very long video title that goes on and on about many things until it is far…")]
    [InlineData("Averyveryveryveryveryveryveryveryveryveryveryveryveryveryveryveryveryveryveryverylongword", "Averyveryveryveryveryveryveryveryveryveryveryveryveryveryveryveryveryveryveryve…")] // no space to cut at: 79 characters and …
    public void ToastTitlesAreShortenedAtAWord(string title, string expected)
    {
        Assert.Equal(expected, MainViewModel.Shorten(title));
        Assert.True(MainViewModel.Shorten(title).Length <= 80);
    }

    [Fact]
    public void AnItemWithoutATitleIsNamedByItsLink()
    {
        string folder = Directory.CreateTempSubdirectory("crea-savelink-").FullName;
        try
        {
            _shell.Runtime.Settings.SaveLinkFile = Path.Combine(folder, "links.txt");
            _shell.AddItem(_shell.A, "v2", title: " ", link: "https://www.youtube.com/watch?v=xyz");
            _shell.Runtime.FeedList.Selected = _shell.A;
            _vm.Items.Selected = _vm.Items.Rows[0];

            _vm.SaveLinkToFile();

            Assert.Equal("“https://www.youtube.com/watch?v=xyz” saved to links.txt.", _vm.Toast);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void SaveLinkSaysWhatIsMissing()
    {
        Assert.False(_vm.SaveLinkToFile().Saved);
        Assert.Equal("Choose a file for saved links in Preferences → Folders.", _vm.Toast);

        _shell.Runtime.Settings.SaveLinkFile = Path.Combine(Path.GetTempPath(), "crea-no-such-folder", "links.txt");
        _vm.ShowToast(string.Empty);
        Assert.Equal(Crea.Services.LinkFileProblem.NoLink, _vm.SaveLinkToFile().Problem); // nothing selected
    }

    [Fact]
    public async Task TheYKeySavesTheSelectedLinkLikeTheButton()
    {
        string folder = Directory.CreateTempSubdirectory("crea-savelink-").FullName;
        try
        {
            _shell.Runtime.Settings.SaveLinkFile = Path.Combine(folder, "youtube.txt");
            _shell.AddItem(_shell.A, "v1", title: "A video", link: "https://www.youtube.com/watch?v=abc");
            _shell.Runtime.FeedList.Selected = _shell.A;
            _vm.Items.Selected = _vm.Items.Rows[0];

            Assert.True(await _vm.HandleKeyAsync("Y", ChordModifiers.None, FocusArea.ItemList));
            Assert.False(await _vm.HandleKeyAsync("Y", ChordModifiers.None, FocusArea.TextEntry)); // typing a y in the search box
            Assert.False(await _vm.HandleKeyAsync("Y", ChordModifiers.None, FocusArea.WebView)); // a page's own keys

            Assert.Equal("https://www.youtube.com/watch?v=abc\n", File.ReadAllText(Path.Combine(folder, "youtube.txt")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
