using Crea.Core.Model;

namespace Crea.Sdk;

/// <summary>
/// A plugin (liferea's LifereaActivatable). Crea creates one instance of every public,
/// non-abstract type implementing this interface in a plugin's assembly (it needs a public
/// parameterless constructor) and activates it at the right time: plain plugins, auth and download
/// plugins once the feed list is loaded, <see cref="IShellPlugin"/>s once the main window exists.
/// </summary>
public interface IPlugin
{
    /// <summary>Starts the plugin. Subscribe to events and register actions through <paramref name="context"/>; they are removed automatically on deactivation.</summary>
    /// <param name="context">The plugin's view of Crea.</param>
    void Activate(IPluginContext context);

    /// <summary>Stops the plugin (it was disabled, or Crea quits). Release everything that is not owned by the context.</summary>
    void Deactivate();
}

/// <summary>A plugin with its own settings view in Preferences → Plugins (liferea's create_configure_widget).</summary>
public interface IConfigurablePlugin : IPlugin
{
    /// <summary>Creates the settings view.</summary>
    /// <returns>An Avalonia <c>Control</c>.</returns>
    object CreateConfigureView();
}

/// <summary>A plugin that needs the main window (liferea's LifereaShellActivatable): activated once <see cref="IPluginContext.Shell"/> is available.</summary>
public interface IShellPlugin : IPlugin
{
}

/// <summary>Stores and returns subscription credentials (liferea's LifereaAuthActivatable), e.g. in the OS keyring.</summary>
public interface IAuthPlugin : IPlugin
{
    /// <summary>The credentials stored for <paramref name="authId"/>.</summary>
    /// <param name="authId">The subscription's node id.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The credentials, or null when none are stored.</returns>
    Task<PluginCredentials?> QueryAsync(string authId, CancellationToken cancellationToken);

    /// <summary>Stores credentials for <paramref name="authId"/>; null values remove them.</summary>
    /// <param name="authId">The subscription's node id.</param>
    /// <param name="credentials">The credentials.</param>
    /// <param name="cancellationToken">Cancels the store.</param>
    /// <returns>Completes when stored.</returns>
    Task StoreAsync(string authId, PluginCredentials credentials, CancellationToken cancellationToken);
}

/// <summary>Downloads files for Crea (liferea's LifereaDownloadActivatable): enclosures, links the item view cannot show.</summary>
public interface IDownloadPlugin : IPlugin
{
    /// <summary>Starts downloading <paramref name="url"/>.</summary>
    /// <param name="url">The address.</param>
    void Download(string url);

    /// <summary>Shows the downloads (Tools → Downloads).</summary>
    void Show();
}

/// <summary>A user name and password.</summary>
/// <param name="Username">The user name, or null.</param>
/// <param name="Password">The password, or null.</param>
public sealed record PluginCredentials(string? Username, string? Password);

/// <summary>What a plugin declared about itself in its <c>plugin.json</c>.</summary>
/// <param name="Id">The unique id, also stored in <c>active-plugins</c>.</param>
/// <param name="Name">The name in the UI culture.</param>
/// <param name="Description">The description in the UI culture.</param>
/// <param name="Directory">The folder the plugin was found in.</param>
public sealed record PluginInfo(string Id, string Name, string Description, string Directory)
{
    /// <summary>The authors.</summary>
    public IReadOnlyList<string> Authors { get; init; } = [];

    /// <summary>The copyright line.</summary>
    public string? Copyright { get; init; }

    /// <summary>The plugin's website.</summary>
    public string? Website { get; init; }

    /// <summary>The plugin's help page.</summary>
    public string? Help { get; init; }

    /// <summary>An icon name.</summary>
    public string? Icon { get; init; }

    /// <summary>Whether the plugin is left out of Preferences → Plugins.</summary>
    public bool Hidden { get; init; }
}

/// <summary>Crea as a plugin sees it. Everything subscribed or registered through it is released when the plugin is deactivated.</summary>
public interface IPluginContext
{
    /// <summary>The plugin's own description.</summary>
    PluginInfo Info { get; }

    /// <summary>The feed list.</summary>
    IFeedListApi FeedList { get; }

    /// <summary>The item list and item state.</summary>
    IItemListApi ItemList { get; }

    /// <summary>Menu actions the plugin adds.</summary>
    IActionRegistry Actions { get; }

    /// <summary>The plugin's own settings, kept across restarts.</summary>
    IPluginSettings Settings { get; }

    /// <summary>The main window; null until it exists (only <see cref="IShellPlugin"/>s can rely on it).</summary>
    IShell? Shell { get; }

    /// <summary>A folder for the plugin's own files, created on first use.</summary>
    string DataDirectory { get; }

    /// <summary>Runs work on Crea's model (UI) thread; use it from background work before touching nodes or items.</summary>
    /// <param name="action">The work.</param>
    /// <returns>Completes when it has run.</returns>
    Task InvokeOnModelThreadAsync(Action action);
}

/// <summary>The feed list (liferea's FeedList and its signals). Events are raised on the model thread.</summary>
public interface IFeedListApi
{
    /// <summary>The invisible root node.</summary>
    Node Root { get; }

    /// <summary>The selected node, or null.</summary>
    Node? Selected { get; }

    /// <summary>The overall unread count.</summary>
    int UnreadCount { get; }

    /// <summary>New items since the user last looked.</summary>
    int NewItemCount { get; }

    /// <summary>Raised with the new item count (liferea's new-items).</summary>
    event EventHandler<int>? NewItems;

    /// <summary>Raised when a node's title, counts or state changed (liferea's node-updated).</summary>
    event EventHandler<Node>? NodeUpdated;

    /// <summary>Raised after a node was added.</summary>
    event EventHandler<Node>? NodeAdded;

    /// <summary>Raised for a node being removed.</summary>
    event EventHandler<Node>? NodeRemoved;

    /// <summary>Raised when the selection changed.</summary>
    event EventHandler<Node?>? NodeSelected;

    /// <summary>Finds a node by id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The node, or null.</returns>
    Node? Find(string id);

    /// <summary>Subscribes to a feed where new nodes go, as the user would.</summary>
    /// <param name="url">The feed address.</param>
    /// <returns>The new feed node, or null when the selected node source adds it later or is not logged in.</returns>
    Node? Subscribe(string url);

    /// <summary>Updates a node and everything below it, as the user would.</summary>
    /// <param name="node">The node.</param>
    void Update(Node node);

    /// <summary>Marks everything below a node read.</summary>
    /// <param name="node">The node.</param>
    void MarkAllRead(Node node);
}

/// <summary>The item list behind the item view, and item state. Events are raised on the model thread.</summary>
public interface IItemListApi
{
    /// <summary>The node whose items are listed, or null.</summary>
    Node? DisplayedNode { get; }

    /// <summary>The selected item's id, or 0.</summary>
    long SelectedId { get; }

    /// <summary>Raised when the selected item changed; null for none.</summary>
    event EventHandler<Item?>? ItemSelected;

    /// <summary>Raised when an item's state or content changed.</summary>
    event EventHandler<Item>? ItemUpdated;

    /// <summary>Loads an item.</summary>
    /// <param name="id">The item id.</param>
    /// <returns>The item, or null.</returns>
    Item? Load(long id);

    /// <summary>Marks an item read or unread.</summary>
    /// <param name="item">The item.</param>
    /// <param name="read">The new state.</param>
    void SetRead(Item item, bool read);

    /// <summary>Flags or unflags an item.</summary>
    /// <param name="item">The item.</param>
    /// <param name="flagged">The new state.</param>
    void SetFlag(Item item, bool flagged);
}

/// <summary>An action a plugin adds to the Tools menu (liferea plugins append menu items there).</summary>
/// <param name="Id">The action id, unique within the plugin.</param>
/// <param name="Label">The menu label.</param>
/// <param name="Invoke">What the action does; runs on the model thread.</param>
public sealed record PluginAction(string Id, string Label, Action Invoke);

/// <summary>Where a plugin adds actions.</summary>
public interface IActionRegistry
{
    /// <summary>Adds an action to the Tools menu.</summary>
    /// <param name="action">The action.</param>
    /// <returns>Removes the action again when disposed (also done on deactivation).</returns>
    IDisposable AddToolsMenuItem(PluginAction action);
}

/// <summary>A plugin's own settings: strings by key, saved with Crea's settings folder.</summary>
public interface IPluginSettings
{
    /// <summary>A setting.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The value, or null.</returns>
    string? Get(string key);

    /// <summary>Changes a setting and saves it; null removes it.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value, or null.</param>
    void Set(string key, string? value);
}

/// <summary>The main window (liferea's LifereaShell, as far as plugins used it).</summary>
public interface IShell
{
    /// <summary>Whether the window is shown.</summary>
    bool IsVisible { get; }

    /// <summary>Raised when the user closes the window; set <see cref="System.ComponentModel.CancelEventArgs.Cancel"/> to keep Crea running (close to tray).</summary>
    event EventHandler<System.ComponentModel.CancelEventArgs>? Closing;

    /// <summary>Shows and raises the window.</summary>
    void Present();

    /// <summary>Hides the window.</summary>
    void Hide();

    /// <summary>Quits Crea.</summary>
    void Quit();
}
