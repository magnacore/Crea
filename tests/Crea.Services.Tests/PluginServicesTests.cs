using System.ComponentModel;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Parsing;
using Crea.Platform;
using Crea.Sdk;
using Crea.Services.Plugins;

namespace Crea.Services.Tests;

/// <summary>The platform services plugins see through their context.</summary>
public sealed class PluginServicesTests : IAsyncDisposable
{
    private readonly Harness _h = new();
    private readonly UpdateQueue _queue;
    private readonly FakeNotifier _notifier = new();
    private readonly FakeSecrets _secrets = new();
    private readonly TrayShell _shell = new();
    private readonly List<Exception> _failures = [];
    private readonly PluginHostServices _services;

    public PluginServicesTests()
    {
        _queue = new UpdateQueue(new RoutedFetcher(), 1, _h.Clock);
        NetworkMonitor network = new(watchSystem: false);
        SubscriptionUpdater updater = new(_queue, new FeedParser(), InlineModelDispatcher.Instance, new UpdatePreferences(), network, _h.Clock);
        FeedUpdates updates = new(_h.FeedList, updater, network, InlineModelDispatcher.Instance, _h.Clock);
        _services = new PluginHostServices(_h.FeedList, updates, _h.ItemState, new ItemList(_h.FeedList, _h.ItemState, _h.Merging, _h.Settings, _h.SearchFolders), new MarkingDispatcher(), "/tmp/unused-config", "/tmp/unused-data")
        {
            Merging = _h.Merging,
            BookmarkSites = new BookmarkSites(_h.Settings, static () => { }),
            Notifier = _notifier,
            Secrets = _secrets,
            DownloadsDirectory = "/home/someone/Downloads",
        };
    }

    public async ValueTask DisposeAsync()
    {
        await _queue.DisposeAsync();
        _h.Dispose();
    }

    private PluginContext Context(string id = "plugin") => new(new PluginInfo(id, id, string.Empty, "/"), _services, _shell, (_, exception) => _failures.Add(exception), static (_, _, _) => { });

    [Fact]
    public async Task EachPluginsSecretsLiveApart()
    {
        ISecretStore keyring = Context("gnome-keyring").Secrets!;
        ISecretStore other = Context("other").Secrets!;

        await keyring.StoreAsync("subscription:abc", "label", "secret", TestContext.Current.CancellationToken);

        Assert.Equal("secret", await keyring.LookupAsync("subscription:abc", TestContext.Current.CancellationToken));
        Assert.Null(await other.LookupAsync("subscription:abc", TestContext.Current.CancellationToken));
        Assert.Equal(new Dictionary<string, string> { ["application"] = "crea", ["crea-plugin"] = "gnome-keyring", ["crea-key"] = "subscription:abc" }, _secrets.Stored.Keys.Single());
        await keyring.DeleteAsync("subscription:abc", TestContext.Current.CancellationToken);
        Assert.Empty(_secrets.Stored);
    }

    [Fact]
    public async Task NotificationsAreShownAndTheirClosingComesOnTheModelThread()
    {
        PluginContext context = Context();
        IDesktopNotifications notifications = context.Notifications!;
        List<(uint Id, bool OnModelThread)> closed = [];
        notifications.Closed += (_, id) => closed.Add((id, MarkingDispatcher.IsCurrent));

        Assert.Equal(7u, await notifications.ShowAsync("Feed Updates", "A", 0));
        await Task.Run(() => _notifier.Close(7), TestContext.Current.CancellationToken);

        Assert.Equal([(7u, true)], closed);
        Assert.Equal(("Feed Updates", "A", 0u), _notifier.Shown.Single());

        context.Detach();
        await Task.Run(() => _notifier.Close(8), TestContext.Current.CancellationToken);
        Assert.Single(closed); // nothing after the plugin is gone
    }

    [Fact]
    public void WithoutDesktopServicesThereAreNone()
    {
        PluginContext context = new(new PluginInfo("p", "p", string.Empty, "/"), _services with { Notifier = null, Secrets = null }, null, static (_, _) => { }, static (_, _, _) => { });

        Assert.Null(context.Notifications);
        Assert.Null(context.Secrets);
        Assert.Equal("/home/someone/Downloads", context.DownloadsDirectory);
    }

    [Fact]
    public async Task SubscriptionUpdatesReachPluginsAsLifereasNodeUpdated()
    {
        PluginContext context = Context();
        List<SubscriptionUpdate> updates = [];
        context.FeedList.SubscriptionUpdated += (_, update) => updates.Add(update);
        Node feed = _h.AddFeed("Feed");
        FeedParseResult parse = new FeedParser().Parse(new FeedParseRequest("<rss version=\"2.0\"><channel><title>t</title><item><guid>a</guid><title>A</title></item></channel></rss>", "https://feed.example/", new MetadataList()));

        await _h.Merging.OnUpdatedAsync(new SubscriptionUpdatedEventArgs(feed.Subscription!, UpdateFlags.None, parse));
        await _h.Merging.OnUpdatedAsync(new SubscriptionUpdatedEventArgs(feed.Subscription!, UpdateFlags.None, parse)); // nothing new: no update
        feed.Subscription!.Error = FetchError.Net;
        await _h.Merging.OnUpdatedAsync(new SubscriptionUpdatedEventArgs(feed.Subscription, UpdateFlags.None, null));

        Assert.Equal([new SubscriptionUpdate(feed, 1, false), new SubscriptionUpdate(feed, 0, true)], updates);
        context.Detach();
        await _h.Merging.OnUpdatedAsync(new SubscriptionUpdatedEventArgs(feed.Subscription, UpdateFlags.None, null));
        Assert.Equal(2, updates.Count);
    }

    [Fact]
    public void ATrayIconsCallbacksCannotBreakCreaAndGoWithThePlugin()
    {
        PluginContext context = Context();
        ITrayIcon icon = context.Shell!.CreateTrayIcon("Crea")!;
        icon.AddItem("Boom", static () => throw new InvalidOperationException("plugin bug"));
        icon.Clicked += static (_, _) => throw new InvalidOperationException("click bug");

        _shell.Icon!.Items["Boom"]();
        _shell.Icon.Click();

        Assert.Equal(2, _failures.Count);
        context.Detach();
        Assert.True(_shell.Icon.Disposed);
    }

    [Fact]
    public void BookmarkSitesTabsAndFilesGoToCrea()
    {
        PluginContext context = Context();

        Assert.True(context.BookmarkSites.Register("Mine", "https://mine.example/?u={url}"));
        Assert.True(context.BookmarkSites.Select("Mine"));
        Assert.Equal("Mine", context.BookmarkSites.Selected);
        Assert.Contains("Mine", context.BookmarkSites.Names);
        context.Shell!.OpenTab("https://a.example/", "A");
        context.Shell.OpenExternally("/home/someone/Downloads/file.mp3");

        Assert.Equal(["tab https://a.example/ A", "open /home/someone/Downloads/file.mp3"], _shell.Calls);
        Assert.Same(_shell.FeedListView, context.Shell.FeedListView);
    }

    private sealed class FakeNotifier : IDesktopNotifier
    {
        public event EventHandler<uint>? Closed;

        public List<(string Title, string Body, uint Replaces)> Shown { get; } = [];

        public Task<uint> NotifyAsync(string title, string body, uint replaces)
        {
            Shown.Add((title, body, replaces));
            return Task.FromResult(7u);
        }

        public void Close(uint id) => Closed?.Invoke(this, id);
    }

    private sealed class FakeSecrets : ISecretStorage
    {
        public Dictionary<IReadOnlyDictionary<string, string>, string> Stored { get; } = new(new AttributesComparer());

        public Task<string?> LookupAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken) =>
            Task.FromResult(Stored.GetValueOrDefault(attributes));

        public Task<bool> StoreAsync(string label, IReadOnlyDictionary<string, string> attributes, string secret, CancellationToken cancellationToken)
        {
            Stored[attributes] = secret;
            return Task.FromResult(true);
        }

        public Task DeleteAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken)
        {
            Stored.Remove(attributes);
            return Task.CompletedTask;
        }

        private sealed class AttributesComparer : IEqualityComparer<IReadOnlyDictionary<string, string>>
        {
            public bool Equals(IReadOnlyDictionary<string, string>? x, IReadOnlyDictionary<string, string>? y) =>
                x is not null && y is not null && x.Count == y.Count && x.All(pair => y.GetValueOrDefault(pair.Key) == pair.Value);

            public int GetHashCode(IReadOnlyDictionary<string, string> obj) => obj.Count;
        }
    }

    private sealed class FakeTray : ITrayIcon
    {
        public event EventHandler? Clicked;

        public Dictionary<string, Action> Items { get; } = [];

        public bool Disposed { get; private set; }

        public void AddItem(string label, Action invoke) => Items[label] = invoke;

        public void AddCheckItem(string label, bool isChecked, Action<bool> toggled) => Items[label] = () => toggled(!isChecked);

        public void Click() => Clicked?.Invoke(this, EventArgs.Empty);

        public void Dispose() => Disposed = true;
    }

    private sealed class TrayShell : IShell
    {
        public bool IsVisible => true;

        public event EventHandler<CancelEventArgs>? Closing
        {
            add { }
            remove { }
        }

        public FakeTray? Icon { get; private set; }

        public List<string> Calls { get; } = [];

        public object FeedListView { get; } = new();

        public void Present()
        {
        }

        public void Hide()
        {
        }

        public void Quit()
        {
        }

        public ITrayIcon? CreateTrayIcon(string tooltip) => Icon = new FakeTray();

        public void OpenTab(string url, string title) => Calls.Add($"tab {url} {title}");

        public void OpenExternally(string target) => Calls.Add("open " + target);
    }

    /// <summary>Runs work inline and marks it as model-thread work.</summary>
    private sealed class MarkingDispatcher : IModelDispatcher
    {
        private static readonly AsyncLocal<bool> Marker = new();

        public static bool IsCurrent => Marker.Value;

        public Task InvokeAsync(Action action)
        {
            bool previous = Marker.Value;
            Marker.Value = true;
            try
            {
                action();
            }
            finally
            {
                Marker.Value = previous;
            }

            return Task.CompletedTask;
        }
    }
}
