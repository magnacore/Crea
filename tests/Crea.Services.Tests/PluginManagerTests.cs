using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Parsing;
using Crea.Sdk;
using Crea.Services.Plugins;

namespace Crea.Services.Tests;

/// <summary>The plugin engine (liferea's plugins_engine.c): discovery, loading, stages, isolation, brokers.</summary>
public sealed class PluginManagerTests : IAsyncDisposable
{
    private static readonly string BuiltPlugins = Path.Combine(AppContext.BaseDirectory, "TestPlugins");

    private readonly Harness _h = new();
    private readonly string _root = Directory.CreateTempSubdirectory("crea-plugins-").FullName;
    private readonly UpdateQueue _queue;
    private readonly PluginHostServices _services;
    private int _saves;

    public PluginManagerTests()
    {
        _queue = new UpdateQueue(new RoutedFetcher(), 1, _h.Clock);
        NetworkMonitor network = new(watchSystem: false);
        SubscriptionUpdater updater = new(_queue, new FeedParser(), InlineModelDispatcher.Instance, new UpdatePreferences(), network, _h.Clock);
        FeedUpdates updates = new(_h.FeedList, updater, network, InlineModelDispatcher.Instance, _h.Clock);
        ItemList itemList = new(_h.FeedList, _h.ItemState, _h.Merging, _h.Settings, _h.SearchFolders);
        _services = new PluginHostServices(_h.FeedList, updates, _h.ItemState, itemList, InlineModelDispatcher.Instance, Path.Combine(_root, "config"), Path.Combine(_root, "data"))
        {
            Merging = _h.Merging,
            BookmarkSites = new BookmarkSites(_h.Settings, () => _saves++),
            DownloadsDirectory = Path.Combine(_root, "downloads"),
        };

        // The engine's tests start without liferea's default (the keyring plugin is not installed here).
        _h.Settings.ActivePlugins = [];
    }

    private string Bundled => Path.Combine(_root, "bundled");

    private string User => Path.Combine(_root, "user");

    public async ValueTask DisposeAsync()
    {
        await _queue.DisposeAsync();
        _h.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>Copies a built plugin into a search folder, optionally under another id.</summary>
    private string Install(string built, string searchDirectory, string? id = null, string? folder = null)
    {
        string target = Path.Combine(searchDirectory, folder ?? id ?? built);
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(BuiltPlugins, built)))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        if (id is not null)
        {
            string manifest = Path.Combine(target, "plugin.json");
            File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"test-plugin\"", $"\"{id}\"", StringComparison.Ordinal));
        }

        return target;
    }

    private PluginManager Manager(string culture = "en-US") =>
        new([Bundled, User], _h.Settings, () => _saves++, _services, CultureInfo.GetCultureInfo(culture));

    private void Configure(string id, string key, string value)
    {
        Directory.CreateDirectory(Path.Combine(_root, "config"));
        string path = Path.Combine(_root, "config", id + ".json");
        Dictionary<string, string> values = File.Exists(path) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))! : [];
        values[key] = value;
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(values));
    }

    private string[] Journal(string id = "test-plugin")
    {
        string path = Path.Combine(_root, "data", id, "journal.txt");
        return File.Exists(path) ? File.ReadAllLines(path) : [];
    }

    [Fact]
    public void FindsPluginsAndReportsBrokenOnes()
    {
        Install("sample", Bundled);
        Install("test-plugin", User);
        Install("test-plugin", User, id: "../escape", folder: "bad-id");
        string badAssembly = Install("test-plugin", User, id: "bad-assembly");
        File.WriteAllText(Path.Combine(badAssembly, "plugin.json"), "{ \"id\": \"bad-assembly\", \"assembly\": \"../Crea.TestPlugin.dll\" }");
        Install("test-plugin", User, folder: "duplicate");
        Directory.CreateDirectory(Path.Combine(User, "not-a-plugin"));
        using PluginManager manager = Manager("de-DE");

        manager.Start();

        Assert.Equal(["sample-new-items-log", "test-plugin"], manager.Available.Select(static info => info.Id));
        Assert.Equal("Protokoll neuer Artikel", manager.Available[0].Name);
        Assert.Equal(Path.Combine(Bundled, "sample"), manager.Available[0].Directory);
        Assert.Equal(3, manager.Problems.Count); // bad id, bad assembly path, duplicate id
        Assert.Contains(manager.Problems, static problem => problem.Contains("one with that id was found first", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyActivePluginsAreLoadedAndIncompatibleIdsAreDropped()
    {
        Install("sample", Bundled);
        Install("test-plugin", Bundled);
        _h.Settings.ActivePlugins = ["test-plugin", "webkit-settings", "missing"];
        using PluginManager manager = Manager();

        manager.Start();

        Assert.True(manager.IsLoaded("test-plugin"));
        Assert.False(manager.IsLoaded("sample-new-items-log"));
        Assert.Equal(["test-plugin", "missing"], _h.Settings.ActivePlugins);
        Assert.Equal(1, _saves);
        Assert.Contains(manager.Problems, static problem => problem.Contains("'missing' was not found", StringComparison.Ordinal));
    }

    [Fact]
    public void ShellAndDownloadPluginsWaitForTheShell()
    {
        Install("test-plugin", Bundled);
        _h.Settings.ActivePlugins = ["test-plugin"];
        using PluginManager manager = Manager();

        manager.Start();
        Assert.Equal(new[] { "activate auth shell=False", "activate plain" }, Journal().Order(StringComparer.Ordinal));
        Assert.False(manager.Download("https://a.example/file.mp3")); // no download plugin active yet

        FakeShell shell = new();
        manager.ShellReady(shell);
        Assert.Equal(new[] { "activate auth shell=False", "activate download", "activate plain", "activate shell True" }, Journal().Order(StringComparer.Ordinal));

        Assert.True(manager.Download("https://a.example/file.mp3"));
        manager.ShowDownloads();
        Assert.Contains("download https://a.example/file.mp3", Journal());
        Assert.Contains("show downloads", Journal());

        Assert.True(shell.Close()); // the plugin keeps Crea running
        Assert.False(shell.IsVisible);
    }

    [Fact]
    public void HostEventsReachThePluginAndItsFailuresStayInside()
    {
        Install("test-plugin", Bundled);
        _h.Settings.ActivePlugins = ["test-plugin"];
        using PluginManager manager = Manager();
        manager.Start();
        Node feed = _h.AddFeed("Feed");

        _h.FeedList.NodeWasUpdated(feed);
        Assert.Contains("updated Feed", Journal());

        Configure("test-plugin", "throw-on-event", "true");
        manager.SetEnabled("test-plugin", false);
        manager.SetEnabled("test-plugin", true);
        bool hostHandlerRan = false;
        _h.FeedList.NodeUpdated += (_, _) => hostHandlerRan = true;
        _h.FeedList.NodeWasUpdated(feed);

        Assert.True(hostHandlerRan);
        Assert.Contains(manager.Problems, static problem => problem.Contains("event failure", StringComparison.Ordinal));
    }

    [Fact]
    public void APluginThatFailsToActivateIsUnloaded()
    {
        Install("test-plugin", Bundled);
        Install("sample", Bundled);
        Configure("test-plugin", "throw-on-activate", "true");
        _h.Settings.ActivePlugins = ["test-plugin", "sample-new-items-log"];
        using PluginManager manager = Manager();

        manager.Start();

        Assert.False(manager.IsLoaded("test-plugin"));
        Assert.True(manager.IsLoaded("sample-new-items-log"));
        Assert.Contains(manager.Problems, static problem => problem.Contains("asked to fail", StringComparison.Ordinal));
        Assert.DoesNotContain(manager.Actions, static action => action.Plugin.Id == "test-plugin");
        Assert.DoesNotContain(Journal(), static line => line.StartsWith("activate auth", StringComparison.Ordinal)); // its other types never start
    }

    [Fact]
    public void APluginShippingItsOwnSdkStillSharesTheHosts()
    {
        string folder = Install("test-plugin", Bundled);
        // The plugin ships the SDK and Core and its dependency file names them, as a plugin built
        // with copy-local references would.
        string depsPath = Path.Combine(folder, "Crea.TestPlugin.deps.json");
        System.Text.Json.Nodes.JsonNode deps = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(depsPath))!;
        System.Text.Json.Nodes.JsonObject targets = deps["targets"]![".NETCoreApp,Version=v10.0"]!.AsObject();
        System.Text.Json.Nodes.JsonObject libraries = deps["libraries"]!.AsObject();
        foreach (string shared in (string[])["Crea.Sdk", "Crea.Core"])
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, shared + ".dll"), Path.Combine(folder, shared + ".dll"));
            targets[shared + "/0.1.0"] = new System.Text.Json.Nodes.JsonObject { ["runtime"] = new System.Text.Json.Nodes.JsonObject { [shared + ".dll"] = new System.Text.Json.Nodes.JsonObject() } };
            libraries[shared + "/0.1.0"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "project", ["serviceable"] = false, ["sha512"] = string.Empty };
        }

        File.WriteAllText(depsPath, deps.ToJsonString());

        _h.Settings.ActivePlugins = ["test-plugin"];
        using PluginManager manager = Manager();
        manager.Start();

        Assert.True(manager.IsLoaded("test-plugin"));
        Assert.Contains("activate plain", Journal());
    }

    [Fact]
    public void ActionsComeAndGoWithThePlugin()
    {
        Install("test-plugin", Bundled);
        using PluginManager manager = Manager();
        int changes = 0;
        manager.ActionsChanged += (_, _) => changes++;
        manager.Start();

        manager.SetEnabled("test-plugin", true);
        RegisteredAction hello = Assert.Single(manager.Actions);
        Assert.Equal("Hello", hello.Action.Label);
        manager.Invoke(hello);
        Assert.Contains("action hello", Journal());

        manager.SetEnabled("test-plugin", false);
        Assert.Empty(manager.Actions);
        Assert.Equal(2, changes);
        Assert.Contains("deactivate plain", Journal());
        Assert.Empty(_h.Settings.ActivePlugins);
        Assert.Equal(2, _saves);
    }

    [Fact]
    public void ADisabledPluginHearsNothingAndIsUnloaded()
    {
        Install("test-plugin", Bundled);
        _h.Settings.ActivePlugins = ["test-plugin"];
        using PluginManager manager = Manager();
        manager.Start();
        Node feed = _h.AddFeed("Feed");

        WeakReference handle = UnloadAndForget(manager);
        _h.FeedList.NodeWasUpdated(feed);

        Assert.DoesNotContain("updated Feed", Journal());
        for (int attempt = 0; attempt < 20 && handle.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(handle.IsAlive); // nothing in the host holds the plugin's code
    }

    [Fact]
    public void TheDownloadManagerIsAlwaysLoaded()
    {
        Install("test-plugin", Bundled, id: "download-manager");
        using PluginManager manager = Manager();
        manager.Start();
        Assert.True(manager.IsLoaded("download-manager"));

        manager.SetEnabled("download-manager", false);
        Assert.True(manager.IsLoaded("download-manager"));
    }

    [Fact]
    public async Task CredentialsComeFromAndGoToAuthPlugins()
    {
        Install("test-plugin", Bundled);
        _h.Settings.ActivePlugins = ["test-plugin"];
        Node stored = _h.AddFeed("Stored");
        Node other = _h.AddFeed("Other");
        Configure("test-plugin", "user:" + stored.Id, "jane");
        Configure("test-plugin", "password:" + stored.Id, "secret");
        using PluginManager manager = Manager();
        manager.Start();
        Assert.True(manager.HasCredentialStore);

        await manager.LoadCredentialsAsync(_h.FeedList.Nodes(), TestContext.Current.CancellationToken);

        Assert.Equal(("jane", "secret"), (stored.Subscription!.UpdateOptions.Username, stored.Subscription.UpdateOptions.Password));
        Assert.Null(other.Subscription!.UpdateOptions.Username);

        other.Subscription.UpdateOptions.Username = "joe";
        other.Subscription.UpdateOptions.Password = "pw";
        await manager.StoreCredentialsAsync(other, TestContext.Current.CancellationToken);
        Assert.Contains("\"user:" + other.Id + "\":\"joe\"", File.ReadAllText(Path.Combine(_root, "config", "test-plugin.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void ConfigurablePluginsGiveTheirView()
    {
        Install("test-plugin", Bundled);
        Install("sample", Bundled);
        _h.Settings.ActivePlugins = ["test-plugin", "sample-new-items-log"];
        using PluginManager manager = Manager();
        manager.Start();

        Assert.True(manager.IsConfigurable("test-plugin"));
        Assert.Equal("configure view", manager.CreateConfigureView("test-plugin"));
        Assert.False(manager.IsConfigurable("sample-new-items-log"));
        Assert.Null(manager.CreateConfigureView("sample-new-items-log"));
    }

    [Fact]
    public void APluginIsLoadedFromMemorySoItsFilesStayFree()
    {
        string folder = Install("test-plugin", Bundled);
        _h.Settings.ActivePlugins = ["test-plugin"];
        using PluginManager manager = Manager();
        manager.Start();

        System.Reflection.Assembly plugin = manager.Actions.Single(action => action.Plugin.Id == "test-plugin").Action.Invoke.Method.Module.Assembly;
        Assert.Equal(string.Empty, plugin.Location); // not mapped from its file: Windows would lock it
        Directory.Delete(folder, recursive: true); // removable while the plugin runs
    }

    [Fact]
    public void TheSamplePluginLogsNewItemsAndKeepsItsSettings()
    {
        Install("sample", Bundled);
        _h.Settings.ActivePlugins = ["sample-new-items-log"];
        Node feed = _h.AddFeed("Feed");
        _h.AddItem(feed, "a");
        _h.Recount();
        string log = Path.Combine(_root, "data", "sample-new-items-log", "new-items.log");

        using (PluginManager manager = Manager())
        {
            manager.Start();
            _h.FeedList.AddNewItems(1);
            Assert.EndsWith("\t1", File.ReadAllLines(log).Single(), StringComparison.Ordinal);

            manager.Invoke(Assert.Single(manager.Actions));
            Assert.False(File.Exists(log));
        }

        using (PluginManager again = Manager())
        {
            again.Start();
        }

        Assert.Contains("\"activations\":\"2\"", File.ReadAllText(Path.Combine(_root, "config", "sample-new-items-log.json")), StringComparison.Ordinal);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference UnloadAndForget(PluginManager manager) => manager.UnloadForTest("test-plugin")!;

    private sealed class FakeShell : IShell
    {
        public bool IsVisible { get; private set; } = true;

        public event EventHandler<CancelEventArgs>? Closing;

        /// <summary>The user closes the window.</summary>
        /// <returns>Whether closing was cancelled.</returns>
        public bool Close()
        {
            CancelEventArgs args = new();
            Closing?.Invoke(this, args);
            return args.Cancel;
        }

        public void Present() => IsVisible = true;

        public void Hide() => IsVisible = false;

        public void Quit()
        {
        }

        public List<string> Tabs { get; } = [];

        public object FeedListView => new object();

        public ITrayIcon? CreateTrayIcon(string tooltip) => null;

        public void OpenTab(string url, string title) => Tabs.Add(url);

        public void OpenExternally(string target)
        {
        }
    }
}
