using System.ComponentModel;
using Avalonia;
using Avalonia.Headless;
using Crea.Core.Model;
using Crea.Sdk;

[assembly: AssemblyFixture(typeof(Crea.Plugins.Tests.HeadlessSession))]

namespace Crea.Plugins.Tests;

/// <summary>A plain Avalonia application for headless tests of plugin controls.</summary>
public static class TestEntry
{
    /// <summary>The builder.</summary>
    /// <returns>The builder.</returns>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>One headless session for the assembly.</summary>
public sealed class HeadlessSession : IDisposable
{
    /// <summary>Starts the session.</summary>
    public HeadlessSession() => Session = HeadlessUnitTestSession.StartNew(typeof(TestEntry));

    /// <summary>Runs work on the UI thread.</summary>
    public HeadlessUnitTestSession Session { get; }

    /// <inheritdoc />
    public void Dispose() => Session.Dispose();

    /// <summary>
    /// Runs a test on the UI thread and rethrows its failure here. A failure must never escape into
    /// the session's dispatcher: that leaves it unable to shut down, so the test process reports
    /// the failure and then hangs at exit. Use this, never <c>Session.Dispatch</c> directly.
    /// </summary>
    /// <param name="test">The test.</param>
    /// <returns>Completes when the test has run.</returns>
    public async Task RunAsync(Func<Task> test)
    {
        ArgumentNullException.ThrowIfNull(test);
        Exception? failure = await Session.Dispatch(async () =>
        {
            try
            {
                await test();
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }, TestContext.Current.CancellationToken);
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>Runs a synchronous test on the UI thread (see <see cref="RunAsync"/>).</summary>
    /// <param name="test">The test.</param>
    /// <returns>Completes when the test has run.</returns>
    public Task Run(Action test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return RunAsync(() =>
        {
            test();
            return Task.CompletedTask;
        });
    }
}

/// <summary>Crea as a plugin sees it, recorded.</summary>
internal sealed class FakeContext : IPluginContext, IFeedListApi, IActionRegistry, IPluginSettings, IBookmarkSites, IDesktopNotifications, ISecretStore
{
    private readonly Dictionary<string, string> _settings = [];
    private uint _nextId;

    public FakeContext(bool withShell = true, bool withDesktop = true)
    {
        Shell = withShell ? FakeShell : null;
        Notifications = withDesktop ? this : null;
        Secrets = withDesktop ? this : null;
    }

    public NodeRegistry Registry { get; } = new();

    public FakeShell FakeShell { get; } = new();

    public List<PluginAction> MenuItems { get; } = [];

    public List<(string Title, string Body, uint Replaces, uint Id)> Shown { get; } = [];

    public Dictionary<string, (string Label, string Secret)> Keyring { get; } = [];

    public List<(string Name, string Url)> Sites { get; } = [("blogmarks", "https://blogmarks.net/?u={url}")];

    public string SelectedSite { get; private set; } = "blogmarks";

    // IPluginContext
    public PluginInfo Info { get; } = new("test", "Test", string.Empty, "/");

    public IFeedListApi FeedList => this;

    public IItemListApi ItemList => throw new NotSupportedException();

    public IActionRegistry Actions => this;

    public IPluginSettings Settings => this;

    public IShell? Shell { get; }

    public string DataDirectory => Path.GetTempPath();

    public string DownloadsDirectory { get; set; } = Path.GetTempPath();

    public IBookmarkSites BookmarkSites => this;

    public IDesktopNotifications? Notifications { get; }

    public ISecretStore? Secrets { get; }

    public Task InvokeOnModelThreadAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    // IFeedListApi
    public Node Root => throw new NotSupportedException();

    public Node? Selected => null;

    public int UnreadCount => 0;

    public int NewItemCount => 0;

    public event EventHandler<int>? NewItems;

    public event EventHandler<Node>? NodeUpdated;

    public event EventHandler<Node>? NodeAdded;

    public event EventHandler<Node>? NodeRemoved;

    public event EventHandler<Node?>? NodeSelected;

    public event EventHandler<SubscriptionUpdate>? SubscriptionUpdated;

    public bool HasSubscriptionHandlers => SubscriptionUpdated is not null;

    public Node? Find(string id) => null;

    public Node? Subscribe(string url) => null;

    public void Update(Node node)
    {
    }

    public void MarkAllRead(Node node)
    {
    }

    public void RaiseSubscriptionUpdated(string title, int newItems = 1, bool failed = false)
    {
        Node node = Registry.Create(NodeProviders.Feed);
        node.Title = title;
        SubscriptionUpdated?.Invoke(this, new SubscriptionUpdate(node, newItems, failed));
    }

    public void Unused()
    {
        NewItems?.Invoke(this, 0);
        NodeUpdated?.Invoke(this, null!);
        NodeAdded?.Invoke(this, null!);
        NodeRemoved?.Invoke(this, null!);
        NodeSelected?.Invoke(this, null);
    }

    // IActionRegistry
    public IDisposable AddToolsMenuItem(PluginAction action)
    {
        MenuItems.Add(action);
        return new Removal(() => MenuItems.Remove(action));
    }

    // IPluginSettings
    public string? Get(string key) => _settings.GetValueOrDefault(key);

    public void Set(string key, string? value)
    {
        if (value is null)
        {
            _settings.Remove(key);
        }
        else
        {
            _settings[key] = value;
        }
    }

    // IBookmarkSites
    IReadOnlyList<string> IBookmarkSites.Names => [.. Sites.Select(static site => site.Name)];

    string IBookmarkSites.Selected => SelectedSite;

    bool IBookmarkSites.Register(string name, string url)
    {
        if (!url.Contains("{url}", StringComparison.Ordinal))
        {
            return false;
        }

        Sites.RemoveAll(site => site.Name == name);
        Sites.Add((name, url));
        return true;
    }

    void IBookmarkSites.Unregister(string name) => Sites.RemoveAll(site => site.Name == name);

    bool IBookmarkSites.Select(string name)
    {
        if (Sites.All(site => site.Name != name))
        {
            return false;
        }

        SelectedSite = name;
        return true;
    }

    // IDesktopNotifications
    public event EventHandler<uint>? Closed;

    public Task<uint> ShowAsync(string title, string body, uint replaces)
    {
        uint id = replaces != 0 ? replaces : ++_nextId;
        Shown.Add((title, body, replaces, id));
        return Task.FromResult(id);
    }

    public void Close(uint id) => Closed?.Invoke(this, id);

    // ISecretStore
    public Task<string?> LookupAsync(string key, CancellationToken cancellationToken) => Task.FromResult(Keyring.TryGetValue(key, out (string Label, string Secret) entry) ? entry.Secret : null);

    public Task<bool> StoreAsync(string key, string label, string secret, CancellationToken cancellationToken)
    {
        Keyring[key] = (label, secret);
        return Task.FromResult(true);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        Keyring.Remove(key);
        return Task.CompletedTask;
    }

    private sealed class Removal(Action remove) : IDisposable
    {
        public void Dispose() => remove();
    }
}

/// <summary>The main window, recorded.</summary>
internal sealed class FakeShell : IShell
{
    public bool IsVisible { get; set; } = true;

    public event EventHandler<CancelEventArgs>? Closing;

    public bool HasClosingHandlers => Closing is not null;

    public bool HasTray { get; set; } = true;

    public FakeTray? Tray { get; private set; }

    public List<string> Calls { get; } = [];

    public object FeedListView { get; set; } = new();

    public bool Quitted { get; private set; }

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

    public void Quit() => Quitted = true;

    public ITrayIcon? CreateTrayIcon(string tooltip) => HasTray ? Tray = new FakeTray(tooltip) : null;

    public void OpenTab(string url, string title) => Calls.Add($"tab {url} {title}");

    public void OpenExternally(string target) => Calls.Add("open " + target);
}

/// <summary>A tray icon, recorded.</summary>
internal sealed class FakeTray(string tooltip) : ITrayIcon
{
    public event EventHandler? Clicked;

    public string Tooltip { get; } = tooltip;

    public List<(string Label, bool? Checked, Action<bool> Invoke)> Items { get; } = [];

    public bool Disposed { get; private set; }

    public void AddItem(string label, Action invoke) => Items.Add((label, null, _ => invoke()));

    public void AddCheckItem(string label, bool isChecked, Action<bool> toggled) => Items.Add((label, isChecked, toggled));

    public void Click() => Clicked?.Invoke(this, EventArgs.Empty);

    public void Invoke(string label, bool value = false) => Items.Single(item => item.Label == label).Invoke(value);

    public void Dispose() => Disposed = true;
}
