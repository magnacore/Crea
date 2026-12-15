using System.Globalization;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Net.Favicons;
using Crea.Net.Fetching;
using Crea.Opml;
using Crea.Parsing;
using Crea.Platform;
using Crea.Rendering;
using Crea.Sdk;
using Crea.Services.Plugins;
using Crea.Services.Sources;
using Crea.Storage;
using Crea.Storage.Settings;

namespace Crea.Services;

/// <summary>Replaceable parts of the runtime, for tests and other hosts.</summary>
public sealed class CreaRuntimeOptions
{
    /// <summary>The clock and timers; the system clock when null.</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>Fetches requests; the real HTTP, file, command and gopher fetchers when null.</summary>
    public IUpdateFetcher? Fetcher { get; init; }

    /// <summary>The network monitor; one following the system when null.</summary>
    public INetworkMonitor? Network { get; init; }

    /// <summary>Reads environment variables (user agent, command timeout); the process environment when null.</summary>
    public Func<string, string?>? Environment { get; init; }

    /// <summary>Folders holding plugin folders, first first; Crea's own <c>plugins</c> folder, then the user's, when null.</summary>
    public IReadOnlyList<string>? PluginDirectories { get; init; }

    /// <summary>Desktop notifications for plugins; the desktop's own when null and <see cref="PlatformServices"/> is set.</summary>
    public IDesktopNotifier? Notifier { get; init; }

    /// <summary>The keyring for plugins; the system's (Secret Service, Credential Manager, Keychain) when null and <see cref="PlatformServices"/> is set.</summary>
    public ISecretStorage? Secrets { get; init; }

    /// <summary>Whether the desktop's notification and keyring services are used (the app; tests leave them out).</summary>
    public bool PlatformServices { get; init; }

    /// <summary>The downloads folder for plugins; the user's own when null.</summary>
    public string? DownloadsDirectory { get; init; }

    /// <summary>Whether no plugin is loaded (the <c>--disable-plugins</c> option).</summary>
    public bool DisablePlugins { get; init; }

    /// <summary>The node source types to offer, in the order of the "Select source" dialog (the app passes Crea.Sources'); none when null.</summary>
    public IReadOnlyList<NodeSourceType>? NodeSourceTypes { get; init; }
}

/// <summary>
/// The composition root of everything below the UI (liferea's startup in liferea_application.c and
/// node_source_setup_root): settings, database, feed list, update pipeline, item services, wired
/// together. <see cref="Start"/> loads; <see cref="StartUpdating"/> begins downloading once the UI
/// has subscribed to the events; disposing saves the feed list and settings.
/// </summary>
public sealed class CreaRuntime : IAsyncDisposable
{
    private readonly SettingsStore _settingsStore;
    private readonly FeedListLoadResult _load;
    private readonly bool _ownsNetwork;
    private readonly bool _disablePlugins;
    private readonly TimeProvider _time;
    private readonly List<Task> _work = [];
    private readonly IDesktopNotifier? _ownedNotifier;
    private readonly IDisposable? _ownedSecretStore;
    private bool _disposed;

    private CreaRuntime(AppDirectories directories, IModelDispatcher dispatcher, CultureInfo culture, CreaRuntimeOptions options)
    {
        Directories = directories;
        Dispatcher = dispatcher;
        TimeProvider time = options.Time ?? TimeProvider.System;
        _time = time;
        Func<string, string?> environment = options.Environment ?? System.Environment.GetEnvironmentVariable;
        directories.EnsureCreated();

        _settingsStore = new SettingsStore(directories.SettingsFile);
        Settings = _settingsStore.Load().Settings;
        BookmarkSites = new BookmarkSites(Settings, () => _settingsStore.Save(Settings));
        Database = CreaDatabase.Open(directories.DatabaseFile);
        FeedListRepository nodes = new(Database);
        Items = new ItemRepository(Database);

        NodeRegistry registry = new();
        _load = FeedListLoader.Load(directories.FeedListFile, registry, nodes, culture, directories.Data);
        FeedList = new FeedList(registry, _load.Root, nodes, Items, root => SaveFeedList(root, directories.FeedListFile), dispatcher, time);
        FeedList.RecountAll();

        ApplySettings();
        IUpdateFetcher fetcher = options.Fetcher ?? new SourceFetcher(
            HttpFetcher.CreateDefault(NetworkPreferences, new HostCooldowns(time), CookieFile.Load(Path.Combine(directories.Config, "session_cookies.txt")), UserAgent.Create(environment)),
            CommandFetcher.Timeout(environment));
        Queue = new UpdateQueue(fetcher, Settings.MaxUpdateThreads, time);
        _ownsNetwork = options.Network is null;
        Network = options.Network ?? new NetworkMonitor();
        FaviconStore = new FaviconStore(directories.FaviconDirectory);
        Favicons = new FaviconUpdater(Queue, FaviconStore, dispatcher, time);
        FeedParser parser = new();
        Updater = new SubscriptionUpdater(Queue, parser, dispatcher, UpdatePreferences, Network, time, Favicons);

        SearchFolders = new SearchFolders(FeedList, nodes, Items, dispatcher);
        ItemState = new ItemState(FeedList, Items, nodes, SearchFolders);
        Sources = new NodeSources(FeedList, Updater, Queue, ItemState, dispatcher, time, directories.Data, _load.UnreadableSourceTrees, () => Settings.MaxItemCount);
        foreach (NodeSourceType type in options.NodeSourceTypes ?? [])
        {
            Sources.Register(type);
        }

        Sources.AttachAll();
        Merging = new ItemMerging(FeedList, Items, nodes, SearchFolders, dispatcher, () => Settings.MaxItemCount, Sources.SyncsItemState);
        Enrichment = new ItemEnrichment(FeedList, Queue, parser, ItemState, dispatcher);
        NewsBins = new NewsBins(FeedList, ItemState);
        Updates = new FeedUpdates(FeedList, Updater, Network, dispatcher, time, Sources);
        ItemList = new ItemList(FeedList, ItemState, Merging, Settings, SearchFolders);
        Assets = new RenderingAssets(directories.Config);
        Assets.EnsureUserFiles();
        ContentView = new ContentView(FeedList, ItemList, ItemState, Items, Enrichment, dispatcher, () => PageOptions, Sources.FactsOf);
        ItemList.ItemSelected += (_, item) =>
        {
            if (item is not null)
            {
                History.Add(item.Id);
            }
        };

        _disablePlugins = options.DisablePlugins;
        Plugins = new PluginManager(
            options.PluginDirectories ?? [Path.Combine(AppContext.BaseDirectory, "plugins"), Path.Combine(directories.Data, "plugins")],
            Settings,
            () => _settingsStore.Save(Settings),
            new PluginHostServices(FeedList, Updates, ItemState, ItemList, dispatcher, Path.Combine(directories.Config, "plugins"), Path.Combine(directories.Data, "plugin-data"))
            {
                Merging = Merging,
                BookmarkSites = BookmarkSites,
                Notifier = options.Notifier ?? (options.PlatformServices ? _ownedNotifier = DesktopServices.CreateNotifier(AppDirectories.CurrentSystem) : null),
                Secrets = options.Secrets ?? (options.PlatformServices ? DesktopServices.CreateSecretStorage(AppDirectories.CurrentSystem, out _ownedSecretStore) : null),
                DownloadsDirectory = options.DownloadsDirectory ?? UserFolders.DownloadsForCurrentUser(),
            },
            culture);
        Merging.EnclosureDownloadWanted += (_, url) => Plugins.Download(url);

        Updater.Updated += (_, update) => Track(Merging.OnUpdatedAsync(update));
        Merging.EnrichmentWanted += (_, outcome) =>
        {
            if (outcome.Node.Subscription is Subscription subscription)
            {
                foreach (Item item in outcome.NewItems)
                {
                    Track(Enrichment.EnrichAsync(subscription, item));
                }
            }
        };
        Favicons.BlogrollUpdated += (_, subscription) =>
        {
            if (subscription.Node is Node node && node.Parent is not null)
            {
                nodes.SaveSubscription(node);
                FeedList.NodeWasUpdated(node);
            }
        };
        Favicons.IconChanged += (_, subscription) =>
        {
            if (subscription.Node is Node node && node.Parent is not null)
            {
                FeedList.NodeWasUpdated(node);
            }
        };
        FeedList.NodeRemoved += (_, node) =>
        {
            if (node.Subscription is Subscription subscription)
            {
                Updater.Cancel(subscription);
            }

            Queue.CancelByOwner(node);
            FaviconStore.Remove(node.Id);
        };
    }

    /// <summary>The folders Crea uses.</summary>
    public AppDirectories Directories { get; }

    /// <summary>Runs work on the model thread.</summary>
    public IModelDispatcher Dispatcher { get; }

    /// <summary>The settings; call <see cref="ApplySettings"/> after changing them.</summary>
    public CreaSettings Settings { get; }

    /// <summary>Social bookmarking: the sites and the chosen one.</summary>
    public BookmarkSites BookmarkSites { get; }

    /// <summary>The item database.</summary>
    public CreaDatabase Database { get; }

    /// <summary>Item storage.</summary>
    public ItemRepository Items { get; }

    /// <summary>The feed list.</summary>
    public FeedList FeedList { get; }

    /// <summary>Preferences the network layer reads.</summary>
    public NetworkPreferences NetworkPreferences { get; } = new();

    /// <summary>Preferences the subscription updater reads.</summary>
    public UpdatePreferences UpdatePreferences { get; } = new();

    /// <summary>The update queue.</summary>
    public UpdateQueue Queue { get; }

    /// <summary>Whether Crea is online.</summary>
    public INetworkMonitor Network { get; }

    /// <summary>The favicon cache.</summary>
    public FaviconStore FaviconStore { get; }

    /// <summary>Favicon and blogroll downloads.</summary>
    public FaviconUpdater Favicons { get; }

    /// <summary>Single subscription updates.</summary>
    public SubscriptionUpdater Updater { get; }

    /// <summary>When subscriptions update.</summary>
    public FeedUpdates Updates { get; }

    /// <summary>The node sources (OPML documents and online accounts) in the feed list.</summary>
    public NodeSources Sources { get; }

    /// <summary>Search folders.</summary>
    public SearchFolders SearchFolders { get; }

    /// <summary>Item read, flag and delete.</summary>
    public ItemState ItemState { get; }

    /// <summary>Merging downloads.</summary>
    public ItemMerging Merging { get; }

    /// <summary>Articles and comments.</summary>
    public ItemEnrichment Enrichment { get; }

    /// <summary>News bins.</summary>
    public NewsBins NewsBins { get; }

    /// <summary>The item list behind the item view.</summary>
    public ItemList ItemList { get; }

    /// <summary>The files pages load from <c>crea://app/</c> (Crea's and the user's stylesheet and script).</summary>
    public RenderingAssets Assets { get; }

    /// <summary>What the content pane shows.</summary>
    public ContentView ContentView { get; }

    /// <summary>How pages are rendered: the app sets the resolved theme and the view's width.</summary>
    public PageOptions PageOptions { get; set; } = new(PageTheme.Dark);

    /// <summary>The plugins.</summary>
    public PluginManager Plugins { get; }

    /// <summary>The items the user read, for previous/next read item.</summary>
    public ItemHistory History { get; } = new();

    /// <summary>Problems reading the feed list (outlines skipped).</summary>
    public IReadOnlyList<string> LoadProblems => _load.Problems;

    /// <summary>Loads settings, database and feed list and wires the services. Model thread.</summary>
    /// <param name="directories">Crea's folders.</param>
    /// <param name="dispatcher">Runs work on the model thread.</param>
    /// <param name="culture">The UI culture (default feed list).</param>
    /// <param name="options">Replaceable parts, or null.</param>
    /// <returns>The runtime.</returns>
    /// <exception cref="FeedListLoadException">The feed list cannot be read.</exception>
    public static CreaRuntime Start(AppDirectories directories, IModelDispatcher dispatcher, CultureInfo culture, CreaRuntimeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(directories);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(culture);
        return new CreaRuntime(directories, dispatcher, culture, options ?? new CreaRuntimeOptions());
    }

    /// <summary>
    /// Loads and activates the plugins (unless disabled), then fills in subscription credentials from
    /// auth plugins. Call before <see cref="StartUpdating"/>, so the first downloads have them.
    /// </summary>
    /// <returns>Completes when the credentials are in.</returns>
    public async Task StartPluginsAsync()
    {
        if (_disablePlugins)
        {
            return;
        }

        Plugins.Start();
        await Plugins.LoadCredentialsAsync(FeedList.Nodes()).ConfigureAwait(true);
    }

    /// <summary>The main window exists: shell plugins start.</summary>
    /// <param name="shell">The main window.</param>
    public void ShellReady(IShell shell) => Plugins.ShellReady(shell);

    /// <summary>Starts downloading: new subscriptions, everything if configured, then automatic updates.</summary>
    public void StartUpdating() => Updates.Start(Settings.StartupFeedAction, _load.NodesToUpdate);

    /// <summary>
    /// Goes to the previous or next read item (liferea's itemlist_select_from_history): selects its
    /// node, then the item. liferea selected the item's parent node, so a news bin copy opened the
    /// original feed, where the copy is not listed.
    /// </summary>
    /// <param name="back">True for the previous item.</param>
    /// <returns>Whether an item was selected.</returns>
    public bool SelectFromHistory(bool back)
    {
        Func<long, bool> exists = id => Items.Load(id) is not null;
        long? id = back ? History.Previous(exists) : History.Next(exists);
        if (id is not long itemId || Items.Load(itemId) is not Item item || FeedList.Find(item.NodeId) is not Node node)
        {
            return false;
        }

        FeedList.Selected = node;
        ItemList.Select(item);
        return true;
    }

    /// <summary>"Import Feed List": imports an OPML file into a new folder and updates its subscriptions.</summary>
    /// <param name="path">The OPML file.</param>
    /// <returns>What was imported; on failure nothing was added.</returns>
    public OpmlImportResult ImportFeedList(string path)
    {
        OpmlImportResult result = FeedList.ImportFeedList(path, Sources.LocalParentForNewNodes());
        Updates.UpdateNew(result.NodesToUpdate);
        return result;
    }

    /// <summary>What the update monitor shows now (liferea's feedlist_to_json, refreshed every second).</summary>
    /// <returns>The data.</returns>
    public UpdateMonitorData UpdateMonitor() =>
        UpdateMonitorData.Collect(FeedList.Nodes(), Updater.IsUpdating, Queue.Snapshot(), Settings.DefaultUpdateInterval, _time.GetUtcNow(), Sources.RootOf, Sources.Monitored());

    /// <summary>Hands changed settings to the parts that read them on every request.</summary>
    public void ApplySettings()
    {
        NetworkPreferences.DoNotTrack = Settings.DoNotTrack;
        NetworkPreferences.DoNotSell = Settings.DoNotSell;
        NetworkPreferences.ProxyMode = (ProxyMode)Settings.ProxyDetectMode;
        UpdatePreferences.DefaultUpdateInterval = Settings.DefaultUpdateInterval;
    }

    /// <summary>A setting changed (Preferences apply at once, as liferea's GSettings did): hands it on and saves the settings file.</summary>
    public void SaveSettings()
    {
        ApplySettings();
        _settingsStore.Save(Settings);
    }

    /// <summary>"Update all favicons now" (liferea's node_update_favicon for every node).</summary>
    public void UpdateAllFavicons()
    {
        foreach (Node node in FeedList.Nodes())
        {
            if (node.Subscription is Subscription subscription && ReferenceEquals(node.Provider, NodeProviders.Feed))
            {
                Favicons.Start(subscription);
            }
        }
    }

    /// <summary>"Export Items To File": a node's items as RSS 2.0 (liferea's node_save_items_to_file).</summary>
    /// <param name="node">The node.</param>
    /// <param name="path">The file to write.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be written.</exception>
    public void ExportItems(Node node, string path)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrEmpty(path);
        IEnumerable<Item> items = ItemState.ItemIdsOf(node).Select(Items.Load).OfType<Item>()
            .OrderByDescending(static item => item.Time).ThenByDescending(static item => item.Id);
        using FileStream file = new(path, FileMode.Create, FileAccess.Write, FileShare.None);
        ItemExport.WriteRss(file, node.Title, node.BaseUrl, items, item => FeedList.Find(item.NodeId)?.BaseUrl);
    }

    /// <summary>Completes when every update, merge and enrichment started so far has finished.</summary>
    /// <returns>The task.</returns>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task[] work;
            lock (_work)
            {
                _work.RemoveAll(static task => task.IsCompleted);
                work = [.. _work];
            }

            Task updates = Task.WhenAll(Updates.WhenIdleAsync(), Sources.WhenIdleAsync());
            if (work.Length == 0 && updates.IsCompleted)
            {
                await updates.ConfigureAwait(false);
                return;
            }

            await Task.WhenAll([.. work, updates]).ConfigureAwait(false);
        }
    }

    /// <summary>Stops updating, saves the feed list and settings, and closes the database.</summary>
    /// <returns>The task.</returns>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Plugins.Dispose();
        Updates.Dispose();
        await Queue.DisposeAsync().ConfigureAwait(false);
        FeedList.SaveNow();
        Sources.Dispose();
        Settings.LastNodeSelected = FeedList.Selected?.Id ?? string.Empty;
        _settingsStore.Save(Settings);
        if (_ownsNetwork && Network is IDisposable network)
        {
            network.Dispose();
        }

        (_ownedNotifier as IDisposable)?.Dispose();
        _ownedSecretStore?.Dispose();
        Database.Dispose();
    }

    /// <summary>Writes the feed list and the tree of every node source (liferea's feedlist save with node_source_export).</summary>
    private void SaveFeedList(Node root, string path)
    {
        OpmlExporter.ExportFile(root, path, OpmlTrust.Trusted);

        // Saves are timed; the node sources exist before the first one.
        Sources?.ExportAll();
    }

    private void Track(Task task)
    {
        lock (_work)
        {
            _work.RemoveAll(static done => done.IsCompleted);
            if (!task.IsCompleted || task.IsFaulted)
            {
                _work.Add(task);
            }
        }
    }
}
