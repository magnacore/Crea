using System.ComponentModel;
using System.Text.Json;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Platform;
using Crea.Sdk;

namespace Crea.Services.Plugins;

/// <summary>What plugins are given access to (built by <see cref="CreaRuntime"/>).</summary>
/// <param name="FeedList">The feed list.</param>
/// <param name="Updates">Subscribing and updating.</param>
/// <param name="ItemState">Item state.</param>
/// <param name="ItemList">The item list.</param>
/// <param name="Dispatcher">The model thread.</param>
/// <param name="SettingsDirectory">Where plugin settings files go.</param>
/// <param name="DataDirectory">Where plugin data folders go.</param>
public sealed record PluginHostServices(
    FeedList FeedList,
    FeedUpdates Updates,
    ItemState ItemState,
    ItemList ItemList,
    IModelDispatcher Dispatcher,
    string SettingsDirectory,
    string DataDirectory)
{
    /// <summary>Merging downloads (the "subscription updated" event).</summary>
    public required ItemMerging Merging { get; init; }

    /// <summary>Social bookmarking sites.</summary>
    public required BookmarkSites BookmarkSites { get; init; }

    /// <summary>Desktop notifications, or null.</summary>
    public IDesktopNotifier? Notifier { get; init; }

    /// <summary>The desktop keyring, or null.</summary>
    public ISecretStorage? Secrets { get; init; }

    /// <summary>The user's downloads folder.</summary>
    public required string DownloadsDirectory { get; init; }
}

/// <summary>
/// One plugin's view of Crea. It forwards host events to the plugin's handlers, each call shielded
/// so a failing plugin cannot break Crea, and remembers everything the plugin subscribed or
/// registered so <see cref="Detach"/> removes it all: nothing in the host keeps the plugin's code
/// alive after it is disabled.
/// </summary>
internal sealed class PluginContext : IPluginContext, IFeedListApi, IItemListApi, IActionRegistry, IShell, IBookmarkSites, IDesktopNotifications, ISecretStore
{
    private readonly PluginHostServices _host;
    private readonly Action<PluginInfo, Exception> _report;
    private readonly Action<PluginInfo, PluginAction, bool> _actionsChanged;
    private readonly List<PluginAction> _actions = [];
    private readonly Relay<int> _newItems;
    private readonly Relay<Node> _nodeUpdated;
    private readonly Relay<Node> _nodeAdded;
    private readonly Relay<Node> _nodeRemoved;
    private readonly Relay<Node?> _nodeSelected;
    private readonly Relay<Item?> _itemSelected;
    private readonly Relay<Item> _itemUpdated;
    private readonly Relay<CancelEventArgs> _closing;
    private readonly Relay<SubscriptionUpdate> _subscriptionUpdated;
    private readonly Relay<uint> _notificationClosed;
    private readonly List<ITrayIcon> _trayIcons = [];
    private IShell? _shell;

    public PluginContext(PluginInfo info, PluginHostServices host, IShell? shell, Action<PluginInfo, Exception> report, Action<PluginInfo, PluginAction, bool> actionsChanged)
    {
        Info = info;
        _host = host;
        _shell = shell;
        _report = report;
        _actionsChanged = actionsChanged;
        Settings = new PluginSettings(Path.Combine(host.SettingsDirectory, info.Id + ".json"));
        Action<Exception> failed = exception => report(info, exception);
        _newItems = new Relay<int>(this, h => host.FeedList.NewItems += h, h => host.FeedList.NewItems -= h, failed);
        _nodeUpdated = new Relay<Node>(this, h => host.FeedList.NodeUpdated += h, h => host.FeedList.NodeUpdated -= h, failed);
        _nodeAdded = new Relay<Node>(this, h => host.FeedList.NodeAdded += h, h => host.FeedList.NodeAdded -= h, failed);
        _nodeRemoved = new Relay<Node>(this, h => host.FeedList.NodeRemoved += h, h => host.FeedList.NodeRemoved -= h, failed);
        _nodeSelected = new Relay<Node?>(this, h => host.FeedList.NodeSelected += h, h => host.FeedList.NodeSelected -= h, failed);
        _itemSelected = new Relay<Item?>(this, h => host.ItemList.ItemSelected += h, h => host.ItemList.ItemSelected -= h, failed);
        _itemUpdated = new Relay<Item>(this, h => host.ItemState.ItemUpdated += h, h => host.ItemState.ItemUpdated -= h, failed);
        _closing = new Relay<CancelEventArgs>(this, h => _shell!.Closing += h, h => _shell?.Closing -= h, failed);
        Dictionary<EventHandler<SubscriptionUpdate>, EventHandler<(Node Node, int NewItems, bool Failed)>> updated = [];
        _subscriptionUpdated = new Relay<SubscriptionUpdate>(
            this,
            h => host.Merging.SubscriptionUpdated += updated[h] = (sender, e) => h(sender, new SubscriptionUpdate(e.Node, e.NewItems, e.Failed)),
            h =>
            {
                if (updated.Remove(h, out EventHandler<(Node Node, int NewItems, bool Failed)>? relay))
                {
                    host.Merging.SubscriptionUpdated -= relay;
                }
            },
            failed);
        Dictionary<EventHandler<uint>, EventHandler<uint>> closed = [];
        _notificationClosed = new Relay<uint>(
            this,
            h => host.Notifier!.Closed += closed[h] = (sender, id) => _ = host.Dispatcher.InvokeAsync(() => h(sender, id)),
            h =>
            {
                if (closed.Remove(h, out EventHandler<uint>? relay))
                {
                    host.Notifier!.Closed -= relay;
                }
            },
            failed);
    }

    // IPluginContext
    public PluginInfo Info { get; }

    public IFeedListApi FeedList => this;

    public IItemListApi ItemList => this;

    public IActionRegistry Actions => this;

    public IPluginSettings Settings { get; }

    public IShell? Shell => _shell is null ? null : this;

    public string DataDirectory
    {
        get
        {
            string directory = Path.Combine(_host.DataDirectory, Info.Id);
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    public string DownloadsDirectory => _host.DownloadsDirectory;

    public IBookmarkSites BookmarkSites => this;

    public IDesktopNotifications? Notifications => _host.Notifier is null ? null : this;

    public ISecretStore? Secrets => _host.Secrets is null ? null : this;

    /// <summary>The actions this plugin added.</summary>
    public IReadOnlyList<PluginAction> RegisteredActions => _actions;

    public Task InvokeOnModelThreadAsync(Action action) => _host.Dispatcher.InvokeAsync(action);

    // IFeedListApi
    public Node Root => _host.FeedList.Root;

    public Node? Selected => _host.FeedList.Selected;

    public int UnreadCount => _host.FeedList.UnreadCount;

    public int NewItemCount => _host.FeedList.NewItemCount;

    event EventHandler<int>? IFeedListApi.NewItems { add => _newItems.Add(value); remove => _newItems.Remove(value); }

    event EventHandler<Node>? IFeedListApi.NodeUpdated { add => _nodeUpdated.Add(value); remove => _nodeUpdated.Remove(value); }

    event EventHandler<Node>? IFeedListApi.NodeAdded { add => _nodeAdded.Add(value); remove => _nodeAdded.Remove(value); }

    event EventHandler<Node>? IFeedListApi.NodeRemoved { add => _nodeRemoved.Add(value); remove => _nodeRemoved.Remove(value); }

    event EventHandler<Node?>? IFeedListApi.NodeSelected { add => _nodeSelected.Add(value); remove => _nodeSelected.Remove(value); }

    event EventHandler<SubscriptionUpdate>? IFeedListApi.SubscriptionUpdated { add => _subscriptionUpdated.Add(value); remove => _subscriptionUpdated.Remove(value); }

    public Node? Find(string id) => _host.FeedList.Find(id);

    public Node? Subscribe(string url) => _host.Updates.AddSubscription(new Subscription(url));

    public void Update(Node node) => _host.Updates.Update(node, UpdateFlags.PriorityHigh);

    public void MarkAllRead(Node node) => _host.ItemState.MarkAllRead(node);

    // IItemListApi
    public Node? DisplayedNode => _host.ItemList.DisplayedNode;

    public long SelectedId => _host.ItemList.SelectedId;

    event EventHandler<Item?>? IItemListApi.ItemSelected { add => _itemSelected.Add(value); remove => _itemSelected.Remove(value); }

    event EventHandler<Item>? IItemListApi.ItemUpdated { add => _itemUpdated.Add(value); remove => _itemUpdated.Remove(value); }

    public Item? Load(long id) => _host.ItemState.Load(id);

    public void SetRead(Item item, bool read) => _host.ItemState.SetRead(item, read);

    public void SetFlag(Item item, bool flagged) => _host.ItemState.SetFlag(item, flagged);

    // IActionRegistry
    public IDisposable AddToolsMenuItem(PluginAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _actions.Add(action);
        _actionsChanged(Info, action, true);
        return new Registration(() =>
        {
            if (_actions.Remove(action))
            {
                _actionsChanged(Info, action, false);
            }
        });
    }

    // IShell
    public bool IsVisible => _shell?.IsVisible ?? false;

    event EventHandler<CancelEventArgs>? IShell.Closing { add => _closing.Add(value); remove => _closing.Remove(value); }

    public void Present() => _shell?.Present();

    public void Hide() => _shell?.Hide();

    public void Quit() => _shell?.Quit();

    public object FeedListView => _shell?.FeedListView ?? throw new InvalidOperationException("The main window does not exist yet.");

    public ITrayIcon? CreateTrayIcon(string tooltip)
    {
        if (_shell?.CreateTrayIcon(tooltip) is not ITrayIcon icon)
        {
            return null;
        }

        ShieldedTrayIcon shielded = new(icon, exception => _report(Info, exception), removed => _trayIcons.Remove(removed));
        _trayIcons.Add(shielded);
        return shielded;
    }

    public void OpenTab(string url, string title) => _shell?.OpenTab(url, title);

    public void OpenExternally(string target) => _shell?.OpenExternally(target);

    // IBookmarkSites
    IReadOnlyList<string> IBookmarkSites.Names => [.. _host.BookmarkSites.Sites.Select(static site => site.Name)];

    string IBookmarkSites.Selected => _host.BookmarkSites.Selected.Name;

    bool IBookmarkSites.Register(string name, string url) => _host.BookmarkSites.Register(name, url);

    void IBookmarkSites.Unregister(string name) => _host.BookmarkSites.Unregister(name);

    bool IBookmarkSites.Select(string name) => _host.BookmarkSites.Select(name);

    // IDesktopNotifications
    event EventHandler<uint>? IDesktopNotifications.Closed { add => _notificationClosed.Add(value); remove => _notificationClosed.Remove(value); }

    Task<uint> IDesktopNotifications.ShowAsync(string title, string body, uint replaces) => _host.Notifier!.NotifyAsync(title, body, replaces);

    // ISecretStore: each plugin's keys live apart from other plugins' and other applications' secrets.
    Task<string?> ISecretStore.LookupAsync(string key, CancellationToken cancellationToken) => _host.Secrets!.LookupAsync(SecretAttributes(key), cancellationToken);

    Task<bool> ISecretStore.StoreAsync(string key, string label, string secret, CancellationToken cancellationToken) => _host.Secrets!.StoreAsync(label, SecretAttributes(key), secret, cancellationToken);

    Task ISecretStore.DeleteAsync(string key, CancellationToken cancellationToken) => _host.Secrets!.DeleteAsync(SecretAttributes(key), cancellationToken);

    /// <summary>The keyring attributes of one of this plugin's keys.</summary>
    /// <param name="key">The plugin's key.</param>
    /// <returns>The attributes.</returns>
    public IReadOnlyDictionary<string, string> SecretAttributes(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return new Dictionary<string, string>(StringComparer.Ordinal) { ["application"] = "crea", ["crea-plugin"] = Info.Id, ["crea-key"] = key };
    }

    /// <summary>The main window now exists.</summary>
    /// <param name="shell">The shell.</param>
    public void SetShell(IShell shell) => _shell = shell;

    /// <summary>Removes every handler and action of the plugin.</summary>
    public void Detach()
    {
        foreach (IRelay relay in (IRelay[])[_newItems, _nodeUpdated, _nodeAdded, _nodeRemoved, _nodeSelected, _itemSelected, _itemUpdated, _closing, _subscriptionUpdated, _notificationClosed])
        {
            relay.Detach();
        }

        foreach (ITrayIcon icon in _trayIcons.ToList())
        {
            icon.Dispose();
        }

        foreach (PluginAction action in _actions.ToList())
        {
            _actions.Remove(action);
            _actionsChanged(Info, action, false);
        }
    }

    private interface IRelay
    {
        void Detach();
    }

    /// <summary>Forwards one host event to a plugin's handlers, shielding the host from their exceptions.</summary>
    private sealed class Relay<T>(object sender, Action<EventHandler<T>> subscribe, Action<EventHandler<T>> unsubscribe, Action<Exception> failed) : IRelay
    {
        private readonly List<EventHandler<T>> _handlers = [];
        private bool _attached;

        public void Add(EventHandler<T>? handler)
        {
            if (handler is null)
            {
                return;
            }

            _handlers.Add(handler);
            if (!_attached)
            {
                subscribe(OnHostEvent);
                _attached = true;
            }
        }

        public void Remove(EventHandler<T>? handler)
        {
            if (handler is not null && _handlers.Remove(handler) && _handlers.Count == 0)
            {
                Detach();
            }
        }

        public void Detach()
        {
            _handlers.Clear();
            if (_attached)
            {
                unsubscribe(OnHostEvent);
                _attached = false;
            }
        }

        private void OnHostEvent(object? hostSender, T args)
        {
            foreach (EventHandler<T> handler in _handlers.ToArray())
            {
                try
                {
                    handler(sender, args);
                }
                catch (Exception exception)
                {
                    failed(exception);
                }
            }
        }
    }

    /// <summary>A plugin's tray icon whose callbacks cannot break Crea, removed with the plugin.</summary>
    private sealed class ShieldedTrayIcon(ITrayIcon icon, Action<Exception> failed, Action<ITrayIcon> removed) : ITrayIcon
    {
        private readonly List<EventHandler> _clicked = [];
        private bool _disposed;

        public event EventHandler? Clicked
        {
            add
            {
                if (value is not null && _clicked.Count == 0)
                {
                    icon.Clicked += OnClicked;
                }

                if (value is not null)
                {
                    _clicked.Add(value);
                }
            }

            remove
            {
                if (value is not null && _clicked.Remove(value) && _clicked.Count == 0)
                {
                    icon.Clicked -= OnClicked;
                }
            }
        }

        public void AddItem(string label, Action invoke) => icon.AddItem(label, () => Shield(invoke));

        public void AddCheckItem(string label, bool isChecked, Action<bool> toggled) => icon.AddCheckItem(label, isChecked, value => Shield(() => toggled(value)));

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _clicked.Clear();
            icon.Clicked -= OnClicked;
            icon.Dispose();
            removed(this);
        }

        private void OnClicked(object? sender, EventArgs e)
        {
            foreach (EventHandler handler in _clicked.ToArray())
            {
                Shield(() => handler(this, e));
            }
        }

        private void Shield(Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failed(exception);
            }
        }
    }

    private sealed class Registration(Action remove) : IDisposable
    {
        private Action? _remove = remove;

        public void Dispose()
        {
            _remove?.Invoke();
            _remove = null;
        }
    }
}

/// <summary>A plugin's settings in <c>&lt;config&gt;/plugins/&lt;id&gt;.json</c>, written whole on every change.</summary>
/// <param name="path">The settings file.</param>
internal sealed class PluginSettings(string path) : IPluginSettings
{
    private Dictionary<string, string>? _values;

    public string? Get(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Values.GetValueOrDefault(key);
    }

    public void Set(string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (value is null)
        {
            Values.Remove(key);
        }
        else
        {
            Values[key] = value;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(Values));
        File.Move(temporary, path, overwrite: true);
    }

    private Dictionary<string, string> Values
    {
        get
        {
            if (_values is null)
            {
                _values = [];
                if (File.Exists(path))
                {
                    try
                    {
                        _values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [];
                    }
                    catch (JsonException)
                    {
                        // A damaged file gives defaults; it is rewritten on the next change.
                    }
                }
            }

            return _values;
        }
    }
}
