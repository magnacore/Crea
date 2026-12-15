using Crea.Core.Model;
using Crea.Presentation.Dialogs;

namespace Crea.Presentation.Tests;

/// <summary>Which dialogs the window opens and what follows (node actions, auth, export, preferences).</summary>
public sealed class MainDialogTests : IAsyncDisposable
{
    private readonly Shell _shell = new();
    private readonly FakeUi _ui = new();
    private readonly MainViewModel _vm;

    public MainDialogTests()
    {
        _vm = _shell.CreateMain(_ui);
    }

    public async ValueTask DisposeAsync()
    {
        _vm.Dispose();
        await _shell.DisposeAsync();
    }

    private void BackOff(Node feed, int ttlMinutes)
    {
        feed.Subscription!.UpdateState.Ttl = ttlMinutes;
        feed.Subscription.UpdateState.LastPoll = _shell.Clock.GetUtcNow();
    }

    [Fact]
    public async Task PropertiesOpenTheDialogOfTheNodesType()
    {
        Node bin = _shell.Runtime.NewsBins.Create("Bin", false);
        Node search = _shell.Runtime.FeedList.Registry.Create(NodeProviders.SearchFolder);
        search.SearchFolder = new SearchFolderDefinition();
        _shell.Runtime.FeedList.AddNode(search);

        foreach (Node node in (Node[])[_shell.A, _shell.Folder, search, bin])
        {
            await _vm.OpenAsync(DialogKind.Properties, node);
        }

        Assert.IsType<SubscriptionPropertiesViewModel>(_ui.Shown[0]);
        Assert.Equal("Rename", Assert.IsType<NameDialogViewModel>(_ui.Shown[1]).Title);
        Assert.IsType<SearchFolderViewModel>(_ui.Shown[2]);
        Assert.IsType<NewsBinViewModel>(_ui.Shown[3]);
    }

    [Fact]
    public async Task NewNodesFromTheMenuGoIntoTheNodeTheMenuWasFor()
    {
        _ui.DialogHandler = static dialog =>
        {
            ((NameDialogViewModel)dialog).Name = "Inner";
            return dialog.AcceptAsync();
        };

        await _vm.OpenAsync(DialogKind.NewFolder, _shell.Folder);

        Assert.Equal(_shell.Folder, _shell.Runtime.FeedList.Find(_shell.Runtime.FeedList.Selected!.Id)!.Parent);
    }

    [Fact]
    public async Task AdvancedSubscribingFollowsTheSimpleDialog()
    {
        _ui.DialogHandler = static dialog =>
        {
            switch (dialog)
            {
                case SimpleSubscriptionViewModel simple:
                    simple.Url = "typed.example";
                    simple.ChooseAdvanced();
                    return Task.FromResult(false);
                case SubscriptionPropertiesViewModel properties:
                    return properties.AcceptAsync();
                default:
                    return Task.FromResult(false);
            }
        };

        await _vm.OpenAsync(DialogKind.NewSubscription);
        await _shell.Runtime.WhenIdleAsync();

        Assert.IsType<SubscriptionPropertiesViewModel>(_ui.Shown[1]);
        Assert.NotNull(_shell.Runtime.FeedList.FindByUrl("https://typed.example/"));
    }

    [Fact]
    public async Task ANewSearchFolderCancelledNeverJoins()
    {
        int before = _shell.Runtime.FeedList.Nodes().Count();

        await _vm.OpenAsync(DialogKind.NewSearchFolder);

        Assert.Equal("New Search Folder", ((SearchFolderViewModel)_ui.Shown.Single()).Name);
        Assert.Equal(before, _shell.Runtime.FeedList.Nodes().Count());
    }

    [Fact]
    public async Task AFeedAskingToWaitIsForcedOnlyAfterAQuestion()
    {
        BackOff(_shell.A, 60);
        _ui.ConfirmAnswer = false;

        await _vm.UpdateNodeAsync(_shell.A);
        await _shell.Runtime.WhenIdleAsync();
        Assert.Equal("The subscription indicates not to update more often than every 60 minutes!", _ui.Confirmations.Single());
        Assert.Equal(("Feed update back-off", "_Force Update"), (_ui.Requests[0].Title, _ui.Requests[0].AcceptLabel));
        Assert.Empty(_shell.Fetcher.Requested);

        _ui.ConfirmAnswer = true;
        BackOff(_shell.A, 1500);
        await _vm.UpdateNodeAsync(_shell.A);
        await _shell.Runtime.WhenIdleAsync();
        Assert.Equal("The subscription indicates not to update more often than every 1.04 days!", _ui.Confirmations[1]);
        Assert.Equal(["https://a.example/feed"], _shell.Fetcher.Requested);
    }

    [Fact]
    public async Task UpdatingAFolderNeverForcesItsFeeds()
    {
        BackOff(_shell.A, 90);

        await _vm.UpdateNodeAsync(_shell.Folder);
        await _shell.Runtime.WhenIdleAsync();

        Assert.Empty(_ui.Confirmations);
        Assert.Equal(["https://b.example/feed"], _shell.Fetcher.Requested);
    }

    [Fact]
    public async Task AServerAskingForCredentialsGetsThemOnce()
    {
        _shell.A.Subscription!.SetSource("https://jo@a.example/feed");
        TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.DialogHandler = _ => answer.Task;
        _shell.Fetcher.Statuses["https://jo@a.example/feed"] = 401;

        await _vm.UpdateNodeAsync(_shell.A);
        await _shell.Runtime.WhenIdleAsync();
        await _vm.UpdateNodeAsync(_shell.A);
        await _shell.Runtime.WhenIdleAsync();

        AuthViewModel auth = Assert.IsType<AuthViewModel>(Assert.Single(_ui.Shown));
        Assert.Equal("jo", auth.Username);
        Assert.Equal("Credentials requested by \"A\" (https://a.example/feed):", auth.Prompt);

        _shell.Fetcher.Statuses.Clear();
        auth.Password = "secret";
        await auth.AcceptAsync();
        answer.SetResult(true);
        await _shell.Runtime.WhenIdleAsync();
        Assert.Equal(("jo", "secret"), (_shell.A.Subscription.UpdateOptions.Username, _shell.A.Subscription.UpdateOptions.Password));
        Assert.Equal(3, _shell.Fetcher.Requested.Count);
    }

    [Fact]
    public async Task ItemsAreExportedWhereTheUserChose()
    {
        _shell.AddItem(_shell.A, "x");
        string path = Path.Combine(Path.GetTempPath(), "crea-export-" + Guid.NewGuid().ToString("N") + ".rss");
        try
        {
            await _vm.OpenAsync(DialogKind.ExportItems, _shell.A);
            Assert.False(File.Exists(path));

            _ui.SaveFile = path;
            await _vm.OpenAsync(DialogKind.ExportItems, _shell.A);
            Assert.Contains("<title>Title x</title>", File.ReadAllText(path), StringComparison.Ordinal);

            _ui.SaveFile = Path.Combine(path, "not-a-folder", "x.rss");
            await _vm.OpenAsync(DialogKind.ExportItems, _shell.A);
            Assert.StartsWith("Failed to create feed file: ", Assert.Single(_ui.Errors), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheManualBrowserCommandRunsWithoutAShell()
    {
        _vm.OpenInExternalBrowser("https://a.example/x y");
        Assert.Equal(["https://a.example/x y"], _ui.Opened);

        _shell.Runtime.Settings.BrowserId = "manual";
        _shell.Runtime.Settings.Browser = "my-browser --tab %s";
        _vm.OpenInExternalBrowser("https://a.example/x y");
        System.Diagnostics.ProcessStartInfo start = Assert.Single(_ui.Started);
        Assert.Equal("my-browser", start.FileName);
        Assert.Equal(["--tab", "https://a.example/x%20y"], start.ArgumentList);

        _shell.Runtime.Settings.Browser = "'unclosed %s";
        _vm.OpenInExternalBrowser("https://a.example/");
        Assert.StartsWith("Browser command failed: ", _vm.Toast, StringComparison.Ordinal);
        Assert.Single(_ui.Started);
    }

    [Fact]
    public async Task PagesCanSubscribeToWebAddressesOnly()
    {
        Assert.Null(await _vm.SubscribeFromPageAsync("feed:|touch /tmp/owned"));
        Assert.Null(await _vm.SubscribeFromPageAsync("feed:/etc/passwd"));
        Assert.StartsWith("Only web addresses can be subscribed to from a page: ", _vm.Toast, StringComparison.Ordinal);

        Node? added = await _vm.SubscribeFromPageAsync("feed:https://new.example/feed");
        await _shell.Runtime.WhenIdleAsync();

        Assert.Equal("https://new.example/feed", added!.Subscription!.Source);
        Assert.DoesNotContain(_shell.Runtime.FeedList.Nodes(), static node => node.Subscription?.Source?.StartsWith('|') == true);
    }

    [Fact]
    public async Task AdvancedSearchStartsFromTheSearchBoxFindsAndSaves()
    {
        _shell.AddItem(_shell.A, "x");
        _shell.AddItem(_shell.C, "y");
        _vm.ToggleSearch();
        _vm.SearchText = "Body y";
        AdvancedSearchViewModel? dialog = null;
        _ui.DialogHandler = async shown =>
        {
            dialog = (AdvancedSearchViewModel)shown;
            Assert.False(await shown.AcceptAsync());
            Assert.Equal("y", _vm.Items.Rows.Single().Item.SourceId);
            await dialog.SaveSearchAsync();
            return false;
        };

        await _vm.OpenAsync(DialogKind.AdvancedSearch);

        Assert.False(_vm.IsSearchVisible);
        Assert.Equal(new SearchRule("exact", "Body y", true), dialog!.Rules.Rows.Single().ToRule());
        Node saved = _shell.Runtime.FeedList.Nodes().Single(static node => node.Title == "Saved Search");
        Assert.Equal("exact", saved.SearchFolder!.Rules.Single().RuleId);
        _shell.Runtime.FeedList.FlushRecounts();
        Assert.Equal(1, saved.UnreadCount);
        Assert.Empty(_vm.Items.Rows); // closing drops the results
    }

    [Fact]
    public async Task PreferencesApplyAndSaveAtOnce()
    {
        await _vm.OpenAsync(DialogKind.Preferences);
        PreferencesViewModel preferences = _ui.Preferences!;
        int javaScriptChanges = 0;
        _vm.JavaScriptChanged += (_, _) => javaScriptChanges++;

        preferences.ViewMode = 1;
        preferences.DisableJavaScript = false;
        preferences.IntervalUnit = IntervalUnit.Hours;
        preferences.IntervalValue = 2;
        preferences.ProxyAutoDetect = false;
        preferences.Browser = 1;
        preferences.BrowserCommand = "firefox %s";
        preferences.UpdateAllAtStartup = true;

        Assert.Equal(ViewMode.Wide, _vm.ViewMode);
        Assert.Equal(1, javaScriptChanges);
        Assert.True(_vm.WebJavaScriptAllowed);
        Assert.Equal(120, _shell.Runtime.UpdatePreferences.DefaultUpdateInterval);
        Assert.True(preferences.IsManualBrowser);
        string saved = File.ReadAllText(_shell.Runtime.Directories.SettingsFile);
        Assert.Contains("\"default-update-interval\": 120", saved, StringComparison.Ordinal);
        Assert.Contains("\"default-view-mode\": 1", saved, StringComparison.Ordinal);
        Assert.Contains("\"proxy-detect-mode\": 1", saved, StringComparison.Ordinal);
        Assert.Contains("\"browser-id\": \"manual\"", saved, StringComparison.Ordinal);
        Assert.Contains("\"startup-feed-action\": 0", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FolderSettingsListTheShownFolderAgain()
    {
        _shell.AddItem(_shell.A, "read", read: true);
        _shell.AddItem(_shell.A, "unread");
        _shell.Runtime.FeedList.Selected = _shell.Folder;
        Assert.Single(_vm.Items.Rows);
        await _vm.OpenAsync(DialogKind.Preferences);

        _ui.Preferences!.FolderDisplayHideRead = false;

        Assert.Equal(2, _vm.Items.Rows.Count);
        _ui.Preferences.FolderDisplayChildren = false;
        Assert.Empty(_vm.Items.Rows);
    }

    [Fact]
    public void TheHeaderHistoryButtonsFollowTheHistory()
    {
        _shell.AddItem(_shell.A, "b", day: 0);
        _shell.AddItem(_shell.A, "a", day: 1);
        _shell.Runtime.FeedList.Selected = _shell.A;
        List<string?> changed = [];
        _vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(_vm.CanGoPrevious);

        _vm.Items.Selected = _vm.Items.Rows[0];
        _vm.Items.Selected = _vm.Items.Rows[1];

        Assert.True(_vm.CanGoPrevious);
        Assert.False(_vm.CanGoNext);
        Assert.Contains(nameof(MainViewModel.CanGoPrevious), changed);
        _shell.Runtime.SelectFromHistory(back: true);
        Assert.True(_vm.CanGoNext);
    }

    [Fact]
    public async Task NextItemGoesOnToItemsNotReadYetOnceTheHistoryEnds()
    {
        _shell.AddItem(_shell.A, "c", day: 0);
        _shell.AddItem(_shell.A, "b", day: 1);
        _shell.AddItem(_shell.A, "a", day: 2);
        _shell.Runtime.FeedList.Selected = _shell.A;
        string[] order = [.. _vm.Items.Rows.Select(static row => row.Headline)];
        Assert.True(_vm.CanGoNext); // nothing read yet, but there are items to go to

        Assert.True(_vm.GoForward()); // no history: the first item
        Assert.Equal(order[0], _vm.Items.Selected!.Headline);
        _vm.Tabs.Open("https://elsewhere.example");
        await _vm.ExecuteAsync(AppAction.NextReadItem); // the shortcut and the button do the same
        Assert.Equal(order[1], _vm.Items.Selected!.Headline);
        Assert.Same(_vm.Tabs.Headlines, _vm.Tabs.Current); // shown, not hidden behind a tab

        Assert.True(_vm.GoBack()); // history
        Assert.Equal(order[0], _vm.Items.Selected!.Headline);
        Assert.True(_vm.GoForward()); // history
        Assert.Equal(order[1], _vm.Items.Selected!.Headline);
        Assert.True(_vm.GoForward()); // history ended: the next item in the list
        Assert.Equal(order[2], _vm.Items.Selected!.Headline);
        Assert.False(_vm.CanGoNext);
        Assert.False(_vm.GoForward());
        Assert.Equal(order[2], _vm.Items.Selected!.Headline);
    }

    [Fact]
    public async Task PreviousItemFollowsTheHistoryAcrossFeedsThenTheList()
    {
        _shell.AddItem(_shell.A, "a1");
        _shell.AddItem(_shell.C, "c2", day: 0);
        _shell.AddItem(_shell.C, "c1", day: 1);
        _shell.Runtime.FeedList.Selected = _shell.A;
        _vm.Items.Selected = _vm.Items.Rows[0];
        _shell.Runtime.FeedList.Selected = _shell.C;
        _vm.Items.Selected = _vm.Items.Rows[1];

        await _vm.ExecuteAsync(AppAction.PrevReadItem); // Ctrl+Shift+N
        Assert.Same(_shell.A, _shell.Runtime.FeedList.Selected); // the history, not the row above
        Assert.Equal("Title a1", _vm.Items.Selected!.Headline);

        _shell.Runtime.FeedList.Selected = _shell.C;
        _vm.Items.Selected = _vm.Items.Rows[1];
        _shell.Runtime.History.Previous(static _ => false); // nothing left to go back to
        Assert.True(_vm.CanGoPrevious); // the row above
        ItemRowViewModel from = _vm.Items.Selected!;
        await _vm.ExecuteAsync(AppAction.PrevReadItem); // Ctrl+Shift+N too goes up the list
        Assert.Same(_vm.Items.Rows[0], _vm.Items.Selected);
        Assert.True(_vm.GoBack()); // the list move was read too: back to where it came from
        Assert.Same(from, _vm.Items.Selected);
    }

    [Fact]
    public void PreviousItemWithNothingSelectedAndNoHistoryDoesNothing()
    {
        _shell.AddItem(_shell.A, "a");
        _shell.Runtime.FeedList.Selected = _shell.A;
        List<string?> changed = [];
        _vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.False(_vm.CanGoPrevious);
        Assert.False(_vm.GoBack());
        Assert.Null(_vm.Items.Selected);
        _vm.Items.Selected = _vm.Items.Rows[0];
        Assert.False(_vm.CanGoNext);
        changed.Clear();

        _vm.Items.Selected = null; // no history change, yet Next Item can go to the first item again
        Assert.True(_vm.CanGoNext);
        Assert.Contains(nameof(MainViewModel.CanGoNext), changed); // the buttons follow the selection
    }
}
