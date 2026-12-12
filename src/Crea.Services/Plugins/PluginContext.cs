using System.ComponentModel;
using System.Text.Json;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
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
    string DataDirectory);

/// <summary>
/// One plugin's view of Crea. It forwards host events to the plugin's handlers, each call shielded
/// so a failing plugin cannot break Crea, and remembers everything the plugin subscribed or
/// registered so <see cref="Detach"/> removes it all: nothing in the host keeps the plugin's code
/// alive after it is disabled.
/// </summary>
internal sealed class PluginContext : IPluginContext, IFeedListApi, IItemListApi, IActionRegistry, IShell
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

    /// <summary>The main window now exists.</summary>
    /// <param name="shell">The shell.</param>
    public void SetShell(IShell shell) => _shell = shell;

    /// <summary>Removes every handler and action of the plugin.</summary>
    public void Detach()
    {
        foreach (IRelay relay in (IRelay[])[_newItems, _nodeUpdated, _nodeAdded, _nodeRemoved, _nodeSelected, _itemSelected, _itemUpdated, _closing])
        {
            relay.Detach();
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
