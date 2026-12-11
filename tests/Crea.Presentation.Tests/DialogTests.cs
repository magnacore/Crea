using Crea.Core.Model;
using Crea.Presentation.Dialogs;

namespace Crea.Presentation.Tests;

/// <summary>The dialogs' logic (liferea's subscription, folder, news bin and search folder dialogs).</summary>
public sealed class DialogTests : IAsyncDisposable
{
    private readonly Shell _shell = new();

    public ValueTask DisposeAsync() => _shell.DisposeAsync();

    private SubscriptionPropertiesViewModel Properties(Node? node, Subscription? subscription = null) =>
        new(_shell.Runtime.FeedList, _shell.Runtime.Updates, subscription ?? node!.Subscription!, node, _shell.Runtime.Settings.DefaultUpdateInterval);

    [Theory]
    [InlineData("example.org", "https://example.org/")]
    [InlineData("  example.org/feed  ", "https://example.org/feed")]
    [InlineData("http://example.org", "http://example.org/")]
    [InlineData("https://example.org/x?y", "https://example.org/x?y")]
    public void TypedAddressesGetASchemeAndAPath(string typed, string expected) =>
        Assert.Equal(expected, SubscriptionSource.CreateUrl(typed));

    [Fact]
    public void CredentialsGoIntoTheAddressEscaped()
    {
        Assert.Equal("https://jo%40home:p%3As@example.org/feed", SubscriptionSource.CreateUrl("example.org/feed", "jo@home", "p:s"));
        Assert.Equal("https://new:pw@example.org/", SubscriptionSource.CreateUrl("https://old:x@example.org/", "new", "pw"));
    }

    [Theory]
    [InlineData("|my-command --x", SourceKind.Command, "my-command --x", null, null)]
    [InlineData("/home/me/feed.xml", SourceKind.File, "/home/me/feed.xml", null, null)]
    [InlineData("https://example.org/feed", SourceKind.Url, "https://example.org/feed", null, null)]
    [InlineData("https://jo%40home:p%3As@example.org/feed", SourceKind.Url, "https://example.org/feed", "jo@home", "p:s")]
    [InlineData("https://jo@example.org", SourceKind.Url, "https://example.org", "jo", null)]
    public void SourcesAreTakenApart(string source, SourceKind kind, string text, string? user, string? password) =>
        Assert.Equal(new SourceParts(kind, text, user, password), SubscriptionSource.Decode(source));

    [Fact]
    public void SourcesAreEncodedByKind()
    {
        Assert.Equal("|fetch.sh", SubscriptionSource.Encode(SourceKind.Command, "fetch.sh", null, null));
        Assert.Equal("feed.xml", SubscriptionSource.Encode(SourceKind.File, "feed.xml", null, null));
        Assert.Equal("https://u:p@a.example/", SubscriptionSource.Encode(SourceKind.Url, "a.example", "u", "p"));
    }

    [Theory]
    [InlineData("https://a.example/feed", true)]
    [InlineData("http://a.example/feed", true)]
    [InlineData("|rm -rf ~", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("gopher://a.example/", false)]
    [InlineData(null, false)]
    public void PagesMaySubscribeToWebAddressesOnly(string? source, bool expected) =>
        Assert.Equal(expected, SubscriptionSource.IsSafeFromPage(source));

    [Theory]
    [InlineData(2880, 2, IntervalUnit.Days)]
    [InlineData(120, 2, IntervalUnit.Hours)]
    [InlineData(90, 90, IntervalUnit.Minutes)]
    [InlineData(0, 0, IntervalUnit.Minutes)]
    public void IntervalsSplitIntoTheLargestUnit(int minutes, int value, IntervalUnit unit)
    {
        Assert.Equal((value, unit), Intervals.Split(minutes));
        Assert.Equal(minutes, Intervals.ToMinutes(value, unit));
    }

    [Fact]
    public async Task TheSimpleDialogSubscribesToTheCompletedAddress()
    {
        List<string> subscribed = [];
        SimpleSubscriptionViewModel dialog = new(url =>
        {
            subscribed.Add(url);
            return Task.FromResult<Node?>(null);
        });

        Assert.False(await dialog.AcceptAsync());
        dialog.Url = "example.org";
        Assert.True(await dialog.AcceptAsync());

        Assert.Equal(["https://example.org/"], subscribed);
        Assert.Equal("_Add", dialog.AcceptLabel);
    }

    [Fact]
    public void AdvancedKeepsWhatWasTyped()
    {
        SimpleSubscriptionViewModel dialog = new(static _ => Task.FromResult<Node?>(null)) { Url = "example.org/rss" };

        dialog.ChooseAdvanced();

        Assert.True(dialog.AdvancedChosen);
        Assert.Equal("https://example.org/rss", dialog.AdvancedSubscription().Source);
        Assert.Equal("https://", new SimpleSubscriptionViewModel(static _ => Task.FromResult<Node?>(null)).AdvancedSubscription().Source);
    }

    [Fact]
    public void PropertiesLoadTheSubscription()
    {
        Subscription subscription = _shell.A.Subscription!;
        subscription.SetSource("https://jo:secret@a.example/feed");
        subscription.UpdateInterval = 120;
        subscription.CacheLimit = 25;
        subscription.FilterCommand = "convert.sh";
        subscription.LoadItemLink = true;
        subscription.UpdateState.Ttl = 30;

        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);

        Assert.Equal(("A", IntervalMode.Specific, 2, IntervalUnit.Hours), (dialog.Name, dialog.IntervalMode, dialog.IntervalValue, dialog.IntervalUnit));
        Assert.Equal("The provider of this feed suggests an update interval of 30 minutes.", dialog.SuggestedIntervalText);
        Assert.Equal((SourceKind.Url, "https://a.example/feed", true, "jo", "secret"), (dialog.SourceKind, dialog.Source, dialog.UseAuthentication, dialog.Username, dialog.Password));
        Assert.Equal((true, "convert.sh"), (dialog.UseFilter, dialog.Filter));
        Assert.Equal((CacheMode.Limited, 25), (dialog.CacheMode, dialog.CacheItems));
        Assert.True(dialog.LoadItemLink);
        Assert.False(dialog.IsNew);
        Assert.True(dialog.IsFeed);
    }

    [Fact]
    public void ADefaultIntervalShowsTheSuggestionOrTheGlobalDefault()
    {
        _shell.Runtime.Settings.DefaultUpdateInterval = 180;
        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);

        Assert.Equal((IntervalMode.Default, 3, IntervalUnit.Hours, false), (dialog.IntervalMode, dialog.IntervalValue, dialog.IntervalUnit, dialog.IsIntervalEditable));
        Assert.Equal("This feed specifies no default update interval.", dialog.SuggestedIntervalText);
    }

    [Fact]
    public void TheFeedsSuggestionPrefillsTheSpecificInterval()
    {
        _shell.Runtime.Settings.DefaultUpdateInterval = 180;
        _shell.A.Subscription!.UpdateState.Ttl = 45;

        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);

        Assert.Equal((IntervalMode.Default, 45, IntervalUnit.Minutes), (dialog.IntervalMode, dialog.IntervalValue, dialog.IntervalUnit));
    }

    [Fact]
    public void ASubscriptionNeverUpdatedLoadsAsNever()
    {
        _shell.A.Subscription!.UpdateInterval = UpdateInterval.Never;

        Assert.Equal(IntervalMode.Never, Properties(_shell.A).IntervalMode);
    }

    [Fact]
    public async Task ChangedPropertiesAreSavedAndANewSourceIsFetched()
    {
        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);
        dialog.Name = "Renamed";
        dialog.Source = "https://moved.example/feed";
        dialog.IntervalMode = IntervalMode.Specific;
        dialog.IntervalValue = 3;
        dialog.IntervalUnit = IntervalUnit.Days;
        dialog.CacheMode = CacheMode.Unlimited;
        dialog.IgnoreComments = true;
        dialog.Html5Extract = true;
        dialog.DontUseProxy = true;

        Assert.True(await dialog.AcceptAsync());
        await _shell.Runtime.WhenIdleAsync();

        Subscription subscription = _shell.A.Subscription!;
        Assert.Equal("Renamed", _shell.A.Title);
        Assert.Equal("https://moved.example/feed", subscription.Source);
        Assert.Equal(3 * 1440, subscription.UpdateInterval);
        Assert.Equal(CacheLimit.Unlimited, subscription.CacheLimit);
        Assert.True(subscription.IgnoreComments && subscription.Html5Extract && subscription.UpdateOptions.DontUseProxy);
        Assert.Contains("https://moved.example/feed", _shell.Fetcher.Requested);
    }

    [Fact]
    public async Task ANewSourceIsNoLongerDiscontinued()
    {
        _shell.A.Subscription!.IsDiscontinued = true;
        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);
        dialog.Source = "https://revived.example/feed";

        await dialog.AcceptAsync();

        Assert.False(_shell.A.Subscription.IsDiscontinued);
    }

    [Fact]
    public async Task UnchangedSourcesAreNotFetched()
    {
        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);
        dialog.MarkAsRead = true;

        Assert.True(await dialog.AcceptAsync());
        await _shell.Runtime.WhenIdleAsync();

        Assert.True(_shell.A.Subscription!.MarkAsRead);
        Assert.Empty(_shell.Fetcher.Requested);
    }

    [Fact]
    public async Task ACommandSourceCanBeSet()
    {
        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);
        dialog.SourceKind = SourceKind.Command;
        dialog.Source = "my-feed-script --all";
        dialog.UseAuthentication = true;

        Assert.False(dialog.CanUseAuthentication);
        Assert.True(await dialog.AcceptAsync());

        Assert.Equal("|my-feed-script --all", _shell.A.Subscription!.Source);
    }

    [Fact]
    public async Task AFilterIsSetAndRemoved()
    {
        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);
        dialog.UseFilter = true;
        dialog.Filter = "  tidy.sh ";
        await dialog.AcceptAsync();
        Assert.Equal("tidy.sh", _shell.A.Subscription!.FilterCommand);

        dialog = Properties(_shell.A);
        dialog.UseFilter = false;
        await dialog.AcceptAsync();
        Assert.Null(_shell.A.Subscription!.FilterCommand);
    }

    [Fact]
    public async Task AnEmptySourceKeepsTheDialogOpen()
    {
        SubscriptionPropertiesViewModel dialog = Properties(_shell.A);
        dialog.Source = "  ";

        Assert.False(await dialog.AcceptAsync());
        Assert.Equal("https://a.example/feed", _shell.A.Subscription!.Source);
    }

    [Fact]
    public async Task ANewSubscriptionJoinsTheFeedListWithItsOptions()
    {
        SubscriptionPropertiesViewModel dialog = Properties(null, new Subscription("https://"));
        dialog.Source = "new.example/feed";
        dialog.IntervalMode = IntervalMode.Never;
        dialog.AutoDownloadEnclosures = true;

        Assert.True(dialog.IsNew);
        Assert.True(await dialog.AcceptAsync());
        await _shell.Runtime.WhenIdleAsync();

        Node added = _shell.Runtime.FeedList.FindByUrl("https://new.example/feed")!;
        Assert.Equal(UpdateInterval.Never, added.Subscription!.UpdateInterval);
        Assert.True(added.Subscription.AutoDownloadEnclosures);
    }

    [Fact]
    public async Task ANewFolderIsAddedAndSelected()
    {
        _shell.Runtime.FeedList.Selected = _shell.Folder;
        NameDialogViewModel dialog = NameDialogViewModel.NewFolder(_shell.Runtime.FeedList);

        Assert.False(await dialog.AcceptAsync());
        dialog.Name = " Inner ";
        Assert.True(await dialog.AcceptAsync());

        Node inner = _shell.Runtime.FeedList.Selected!;
        Assert.Equal(("Inner", _shell.Folder), (inner.Title, inner.Parent));
        Assert.Equal(("New Folder", "_Create"), (dialog.Title, dialog.AcceptLabel));
    }

    [Fact]
    public async Task AFolderIsRenamed()
    {
        NameDialogViewModel dialog = NameDialogViewModel.Rename(_shell.Runtime.FeedList, _shell.Folder);
        Assert.Equal("Folder", dialog.Name);

        List<Node> updated = [];
        _shell.Runtime.FeedList.NodeUpdated += (_, node) => updated.Add(node);
        dialog.Name = "Renamed";
        await dialog.AcceptAsync();

        Assert.Equal("Renamed", _shell.Folder.Title);
        Assert.Contains(_shell.Folder, updated);
    }

    [Fact]
    public async Task NewsBinsAreCreatedAndEdited()
    {
        NewsBinViewModel create = new(_shell.Runtime.FeedList, _shell.Runtime.NewsBins, null) { Name = "Keep", AlwaysShowInReducedMode = true };
        Assert.Equal("Create News Bin", create.Title);
        Assert.True(await create.AcceptAsync());
        Node bin = _shell.Runtime.NewsBins.All().Single();
        Assert.True(bin.Subscription!.AlwaysShowInReducedMode);

        NewsBinViewModel edit = new(_shell.Runtime.FeedList, _shell.Runtime.NewsBins, bin);
        Assert.Equal(("News Bin Properties", "Keep", true), (edit.Title, edit.Name, edit.AlwaysShowInReducedMode));
        edit.Name = "Archive";
        edit.AlwaysShowInReducedMode = false;
        await edit.AcceptAsync();
        Assert.Equal(("Archive", false), (bin.Title, bin.Subscription.AlwaysShowInReducedMode));
    }

    [Fact]
    public void ChangingARulesTypeKeepsTheValueAndMakesItPositive()
    {
        RuleRowViewModel row = new(new SearchRule("exact_title", "news", Additive: false));
        Assert.Equal((1, "does not contain"), (row.TypeIndex, row.Logics[row.LogicIndex]));

        row.TypeIndex = RuleTypes.IndexOf("feed_title");

        Assert.Equal(new SearchRule("feed_title", "news", true), row.ToRule());
        row.TypeIndex = RuleTypes.IndexOf("unread");
        Assert.Equal(new SearchRule("unread", string.Empty, true), row.ToRule());
        Assert.Equal(["is unread", "is read"], row.Logics);
        Assert.Equal(0, RuleTypes.IndexOf("no-such-rule"));
        Assert.Equal(12, RuleTypes.All.Count);
    }

    [Fact]
    public async Task ANewSearchFolderJoinsOnlyWhenAcceptedAndIsBuilt()
    {
        _shell.AddItem(_shell.A, "flagged", flagged: true);
        _shell.AddItem(_shell.A, "plain");
        Node folder = _shell.Runtime.FeedList.Registry.Create(NodeProviders.SearchFolder);
        folder.Title = "New Search Folder";
        folder.SearchFolder = new SearchFolderDefinition();
        SearchFolderViewModel dialog = new(_shell.Runtime.FeedList, _shell.Runtime.SearchFolders, _shell.Runtime.ItemList, folder);
        dialog.Rules.Add().TypeIndex = RuleTypes.IndexOf("flagged");
        dialog.Name = "Flagged";
        dialog.TotalCount = true;

        Assert.Null(folder.Parent);
        Assert.True(await dialog.AcceptAsync());
        await dialog.Rebuilt;
        _shell.Runtime.FeedList.FlushRecounts();

        Assert.NotNull(folder.Parent);
        Assert.Equal("Flagged", folder.Title);
        Assert.True(folder.SearchFolder.TotalCount);
        Assert.Equal(1, folder.ItemCount);
    }

    [Fact]
    public async Task EditingASearchFolderReplacesItsRules()
    {
        _shell.AddItem(_shell.A, "x");
        Node folder = _shell.Runtime.FeedList.Registry.Create(NodeProviders.SearchFolder);
        folder.SearchFolder = new SearchFolderDefinition();
        folder.SearchFolder.Rules.Add(new SearchRule("flagged", string.Empty, true));
        _shell.Runtime.FeedList.AddNode(folder);
        SearchFolderViewModel dialog = new(_shell.Runtime.FeedList, _shell.Runtime.SearchFolders, _shell.Runtime.ItemList, folder);

        dialog.Rules.Rows.Single().Remove();
        RuleRowViewModel row = dialog.Rules.Add();
        row.Value = "Body x";
        dialog.AnyMatch = false;
        await dialog.AcceptAsync();
        await dialog.Rebuilt;
        _shell.Runtime.FeedList.FlushRecounts();

        Assert.Equal([new SearchRule("exact", "Body x", true)], folder.SearchFolder.Rules);
        Assert.False(folder.SearchFolder.AnyMatch);
        Assert.Equal(1, folder.ItemCount);
    }

    [Fact]
    public void ThePluginConfigureButtonFollowsTheSwitch()
    {
        PluginRowViewModel row = new(_shell.Runtime.Plugins, new Crea.Sdk.PluginInfo("crea.test", "Test", "A test plugin", "/nowhere"), enabled: false);
        List<string?> changed = [];
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        row.IsEnabled = true;

        Assert.Contains(nameof(PluginRowViewModel.CanConfigure), changed);
        Assert.Contains("crea.test", _shell.Runtime.Settings.ActivePlugins);
        row.IsEnabled = false;
        Assert.DoesNotContain("crea.test", _shell.Runtime.Settings.ActivePlugins);
    }
}
