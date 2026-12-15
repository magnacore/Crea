using System.Globalization;
using Crea.Core.Model;
using SkiaSharp;
using Crea.Net;
using Crea.Platform;
using Crea.Storage;

namespace Crea.Services.Tests;

/// <summary>The runtime end to end: first start, an update, saving, a second start.</summary>
public sealed class CreaRuntimeTests : IDisposable
{
    private const string Xkcd = "https://xkcd.com/atom.xml";

    private readonly string _home = Directory.CreateTempSubdirectory("crea-runtime-").FullName;
    private readonly RoutedFetcher _fetcher = new();
    private readonly TestClock _clock = new();

    public CreaRuntimeTests()
    {
        _fetcher.Serve(Xkcd, """
            <feed xmlns="http://www.w3.org/2005/Atom"><title>xkcd.com</title><link href="https://xkcd.com/"/>
              <entry><title>Comic 2</title><id>https://xkcd.com/2/</id><link href="https://xkcd.com/2/"/><link rel="enclosure" href="https://xkcd.com/2.png" type="image/png" length="1"/><updated>2026-12-10T00:00:00Z</updated><summary>Two</summary></entry>
              <entry><title>Comic 1</title><id>https://xkcd.com/1/</id><link href="https://xkcd.com/1/"/><updated>2026-12-09T00:00:00Z</updated><summary>One</summary></entry>
            </feed>
            """, "application/atom+xml");
    }

    private AppDirectories Directories => new(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"));

    public void Dispose() => Directory.Delete(_home, recursive: true);

    private string PluginDirectory => Path.Combine(_home, "plugins");

    private CreaRuntime Start(bool disablePlugins = false) => CreaRuntime.Start(Directories, new SerialDispatcher(), CultureInfo.GetCultureInfo("en-US"), new CreaRuntimeOptions
    {
        Time = _clock,
        Fetcher = _fetcher,
        Network = new NetworkMonitor(watchSystem: false),
        Environment = static _ => null,
        PluginDirectories = [PluginDirectory],
        DisablePlugins = disablePlugins,
    });

    private void InstallTestPlugin()
    {
        string target = Path.Combine(PluginDirectory, "test-plugin");
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "TestPlugins", "test-plugin")))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }
    }

    [Fact]
    public async Task FirstStartUpdatesTheDefaultFeedsAndASecondStartKeepsEverything()
    {
        string xkcdId;
        await using (CreaRuntime runtime = Start())
        {
            Node xkcd = runtime.FeedList.FindByUrl(Xkcd)!;
            xkcdId = xkcd.Id;
            List<Node> unreadChanges = [];
            runtime.FeedList.NodeUpdated += (_, node) => unreadChanges.Add(node);

            runtime.StartUpdating();
            await runtime.WhenIdleAsync();
            runtime.FeedList.FlushRecounts();

            Assert.Contains(Xkcd, _fetcher.Requested);
            Assert.Equal(1, _fetcher.Requested.Count(static url => url == Xkcd)); // new subscriptions, then "update all" skips the fresh ones
            Assert.Equal((2, 2), (xkcd.UnreadCount, xkcd.ItemCount));
            Assert.Equal("xkcd", xkcd.Title); // the default list's title is kept; only new subscriptions take the feed's
            Node unread = runtime.FeedList.Nodes().Single(static node => node.Title == "Unread");
            Assert.Equal(2, unread.UnreadCount);
            Assert.Equal(2, runtime.FeedList.NewItemCount);
            Assert.False(runtime.FeedList.Nodes().Single(static node => node.Subscription?.Source == "https://xkcd.com/atom.xml").Subscription!.Error.HasFlag(FetchError.Net));
            Assert.Contains(xkcd, unreadChanges);

            runtime.FeedList.Selected = xkcd;
            Item first = runtime.Items.Load(runtime.ItemList.ListedIds.First())!;
            runtime.ItemList.Select(first);
            Assert.Equal([first.Id], runtime.History.Items);
        }

        Assert.True(File.Exists(Directories.FeedListFile));
        Assert.True(File.Exists(Directories.SettingsFile));

        _fetcher.Requests.Clear();
        await using (CreaRuntime again = Start())
        {
            Node xkcd = again.FeedList.Find(xkcdId)!;
            Assert.Equal(Xkcd, xkcd.Subscription!.Source);
            Assert.Equal((1, 2), (xkcd.UnreadCount, xkcd.ItemCount)); // one was read
            Assert.Equal(xkcdId, again.Settings.LastNodeSelected);

            again.StartUpdating();
            await again.WhenIdleAsync();
            Assert.Equal(1, _fetcher.Requested.Count(static url => url == Xkcd)); // startup-feed-action 0: update all
            Assert.Equal(2, again.Items.LoadIds(xkcdId).Count); // nothing new
        }
    }

    [Fact]
    public async Task NewItemsOfHtml5SubscriptionsGetTheirArticles()
    {
        _fetcher.Serve("https://xkcd.com/2/", "<html><body><p>The whole comic</p></body></html>", "text/html");
        await using CreaRuntime runtime = Start();
        Node xkcd = runtime.FeedList.FindByUrl(Xkcd)!;
        xkcd.Subscription!.Html5Extract = true;

        runtime.StartUpdating();
        await runtime.WhenIdleAsync();

        Item second = runtime.Items.LoadIds(xkcd.Id).Select(id => runtime.Items.Load(id)!).Single(static item => item.Title == "Comic 2");
        Assert.Contains("The whole comic", second.Metadata.Get("richContent"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FaviconsAndBlogrollsAreStoredAndAnnounced()
    {
        using SKBitmap bitmap = new(16, 16);
        using SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        byte[] icon = png.ToArray();
        _fetcher.Serve("https://xkcd.com", "<html><head><link rel=\"icon\" href=\"/favicon.png\"><link rel=\"blogroll\" href=\"/roll.opml\"></head></html>", "text/html");
        _fetcher.Routes["https://xkcd.com/favicon.png"] = request => new UpdateResult { Source = request.Source, HttpStatus = 200, ContentType = "image/png", Data = icon };
        _fetcher.Serve("https://xkcd.com/roll.opml", "<opml/>", "text/xml");
        await using CreaRuntime runtime = Start();
        Node xkcd = runtime.FeedList.FindByUrl(Xkcd)!;
        bool announcedWithIcon = false;
        runtime.FeedList.NodeUpdated += (_, node) => announcedWithIcon |= node == xkcd && runtime.FaviconStore.Find(xkcd.Id) is not null;

        runtime.StartUpdating();
        await runtime.WhenIdleAsync();
        FeedListRepository stored = new(runtime.Database);
        NodeRegistry other = new();
        Node copy = other.Create(NodeProviders.Feed);
        other.TryChangeId(copy, xkcd.Id);
        copy.AttachSubscription(new Subscription(Xkcd));
        DateTime end = DateTime.UtcNow.AddSeconds(10);
        while (copy.Subscription!.Metadata.Get("blogrollData") is null && DateTime.UtcNow < end)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            stored.LoadSubscription(copy);
        }

        Assert.Equal("<opml/>", copy.Subscription.Metadata.Get("blogrollData")); // saved when it arrived
        Assert.NotNull(runtime.FaviconStore.Find(xkcd.Id));
        Assert.True(announcedWithIcon);
    }

    [Fact]
    public async Task HistoryGoesBackToANewsBinCopyInItsNewsBin()
    {
        await using CreaRuntime runtime = Start();
        runtime.StartUpdating();
        await runtime.WhenIdleAsync();
        Node xkcd = runtime.FeedList.FindByUrl(Xkcd)!;
        Node bin = runtime.NewsBins.Create("Keep", false);
        Item copy = runtime.NewsBins.AddItem(bin, runtime.Items.Load(runtime.Items.LoadIds(xkcd.Id)[0])!);
        runtime.FeedList.Selected = bin;
        runtime.ItemList.Select(runtime.Items.Load(copy.Id));
        runtime.FeedList.Selected = xkcd;
        runtime.ItemList.Select(runtime.Items.Load(runtime.Items.LoadIds(xkcd.Id)[1]));

        Assert.True(runtime.SelectFromHistory(back: true));

        Assert.Equal(bin, runtime.FeedList.Selected); // liferea opened the original feed, where the copy is not listed
        Assert.Contains(copy.Id, runtime.ItemList.ListedIds);
    }

    [Fact]
    public async Task ImportedSubscriptionsAreUpdatedAtOnce()
    {
        string path = Path.Combine(_home, "import.opml");
        File.WriteAllText(path, "<opml version=\"1.0\"><body><outline text=\"Imported\" xmlUrl=\"https://imported.example/feed\"/></body></opml>");
        await using CreaRuntime runtime = Start();

        runtime.ImportFeedList(path);
        await runtime.WhenIdleAsync();

        Assert.Contains("https://imported.example/feed", _fetcher.Requested);
    }

    [Fact]
    public async Task PluginCredentialsArriveBeforeTheFirstDownload()
    {
        InstallTestPlugin();
        string xkcdId;
        await using (CreaRuntime first = Start())
        {
            xkcdId = first.FeedList.FindByUrl(Xkcd)!.Id;
            first.Settings.ActivePlugins = ["test-plugin"];
        }

        Directory.CreateDirectory(Path.Combine(Directories.Config, "plugins"));
        File.WriteAllText(Path.Combine(Directories.Config, "plugins", "test-plugin.json"), $"{{\"user:{xkcdId}\":\"jane\",\"password:{xkcdId}\":\"pw\"}}");
        await using CreaRuntime runtime = Start();

        await runtime.StartPluginsAsync();
        runtime.StartUpdating();
        await runtime.WhenIdleAsync();

        Assert.True(runtime.Plugins.IsLoaded("test-plugin"));
        UpdateRequest request = _fetcher.Requests.Last(static request => request.Source == Xkcd);
        Assert.Equal(("jane", "pw"), (request.Username, request.Password));
        await runtime.DisposeAsync();
        Assert.Contains("deactivate plain", File.ReadAllLines(Path.Combine(Directories.Data, "plugin-data", "test-plugin", "journal.txt"))); // plugins stop when Crea quits
    }

    [Fact]
    public async Task DisabledPluginsAreNotLoaded()
    {
        InstallTestPlugin();
        await using CreaRuntime runtime = Start(disablePlugins: true);
        runtime.Settings.ActivePlugins = ["test-plugin"];

        await runtime.StartPluginsAsync();

        Assert.False(runtime.Plugins.IsLoaded("test-plugin"));
    }

    [Fact]
    public async Task EnclosuresOfAutoDownloadFeedsGoToTheDownloadPlugin()
    {
        InstallTestPlugin();
        await using CreaRuntime runtime = Start();
        runtime.Settings.ActivePlugins = ["test-plugin"];
        await runtime.StartPluginsAsync();
        runtime.ShellReady(new NoShell());
        runtime.FeedList.FindByUrl(Xkcd)!.Subscription!.AutoDownloadEnclosures = true;

        runtime.StartUpdating();
        await runtime.WhenIdleAsync();

        Assert.Contains("download https://xkcd.com/2.png", File.ReadAllLines(Path.Combine(Directories.Data, "plugin-data", "test-plugin", "journal.txt")));
    }

    private sealed class NoShell : Crea.Sdk.IShell
    {
        public bool IsVisible => true;

        public event EventHandler<System.ComponentModel.CancelEventArgs>? Closing
        {
            add { }
            remove { }
        }

        public void Present()
        {
        }

        public void Hide()
        {
        }

        public void Quit()
        {
        }

        public object FeedListView => new object();

        public Crea.Sdk.ITrayIcon? CreateTrayIcon(string tooltip) => null;

        public void OpenTab(string url, string title)
        {
        }

        public void OpenExternally(string target)
        {
        }
    }

    [Fact]
    public async Task TheUpdateMonitorAndUserFilesComeWithTheRuntime()
    {
        await using CreaRuntime runtime = Start();

        Crea.Rendering.UpdateMonitorData data = runtime.UpdateMonitor();

        Assert.Contains(data.Subscriptions, static subscription => subscription.Source == Xkcd);
        Assert.Equal(2, data.Queue.Lanes.Count);
        Assert.True(File.Exists(Path.Combine(Directories.Config, "user.css")));
        Assert.True(File.Exists(Path.Combine(Directories.Config, "user.js")));
        Assert.Equal("text/css", runtime.Assets.Get("/user/user.css")!.MimeType);
    }

    [Fact]
    public async Task RemovingAFeedStopsItsWorkAndDropsItsIcon()
    {
        await using CreaRuntime runtime = Start();
        Node xkcd = runtime.FeedList.FindByUrl(Xkcd)!;
        Directory.CreateDirectory(Directories.FaviconDirectory);
        File.WriteAllBytes(runtime.FaviconStore.GetPath(xkcd.Id), [1]);

        runtime.FeedList.Remove(xkcd);

        Assert.Null(runtime.FaviconStore.Find(xkcd.Id));
        Assert.Null(runtime.FeedList.FindByUrl(Xkcd));
    }

    [Fact]
    public async Task SettingsReachTheNetworkLayer()
    {
        await using CreaRuntime runtime = Start();
        runtime.Settings.DoNotTrack = true;
        runtime.Settings.DefaultUpdateInterval = 15;

        runtime.ApplySettings();

        Assert.True(runtime.NetworkPreferences.DoNotTrack);
        Assert.Equal(15, runtime.UpdatePreferences.DefaultUpdateInterval);
    }

    [Fact]
    public async Task HistoryNavigationSelectsTheItemsNode()
    {
        await using CreaRuntime runtime = Start();
        runtime.StartUpdating();
        await runtime.WhenIdleAsync();
        Node xkcd = runtime.FeedList.FindByUrl(Xkcd)!;
        runtime.FeedList.Selected = xkcd;
        long[] ids = [.. runtime.ItemList.ListedIds];
        runtime.ItemList.Select(runtime.Items.Load(ids[0]));
        runtime.ItemList.Select(runtime.Items.Load(ids[1]));
        runtime.FeedList.Selected = runtime.FeedList.Nodes().First(static node => node.Title == "Unread");

        Assert.True(runtime.SelectFromHistory(back: true));

        Assert.Equal(xkcd, runtime.FeedList.Selected);
        Assert.Equal(ids[0], runtime.ItemList.SelectedId);
        Assert.False(runtime.SelectFromHistory(back: true));
    }

    [Fact]
    public async Task ChangedSettingsAreSavedAndHandedOn()
    {
        await using CreaRuntime runtime = Start();
        runtime.Settings.DefaultUpdateInterval = 90;
        runtime.Settings.DoNotTrack = true;

        runtime.SaveSettings();

        Assert.Equal(90, runtime.UpdatePreferences.DefaultUpdateInterval);
        Assert.True(runtime.NetworkPreferences.DoNotTrack);
        Assert.Contains("\"default-update-interval\": 90", File.ReadAllText(Directories.SettingsFile), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFoldersItemsAreExportedAsRss()
    {
        await using CreaRuntime runtime = Start();
        runtime.StartUpdating();
        await runtime.WhenIdleAsync();
        Node xkcd = runtime.FeedList.FindByUrl(Xkcd)!;
        string path = Path.Combine(_home, "export.rss");

        runtime.ExportItems(xkcd.Parent!, path);

        System.Xml.Linq.XElement channel = System.Xml.Linq.XDocument.Load(path).Root!.Element("channel")!;
        Assert.Equal(xkcd.Parent!.Title, (string?)channel.Element("title"));
        Assert.Equal(["Comic 2", "Comic 1"], channel.Elements("item").Select(static item => (string?)item.Element("title")));
    }
}
