using System.Globalization;
using System.Reflection;
using Crea.Core.Model;
using Crea.Sdk;
using Crea.Storage.Settings;

namespace Crea.Services.Plugins;

/// <summary>An action a plugin added to the Tools menu.</summary>
/// <param name="Plugin">The plugin.</param>
/// <param name="Action">The action.</param>
public sealed record RegisteredAction(PluginInfo Plugin, PluginAction Action);

/// <summary>
/// The plugin engine (liferea's plugins_engine.c over libpeas): finds plugins (one folder each with
/// a <c>plugin.json</c>) in the search folders, first folder first, loads the ones listed in
/// <c>active-plugins</c> plus the mandatory <c>download-manager</c>, each into its own collectible
/// load context, and activates them in two stages: plain, auth and download plugins at
/// <see cref="Start"/>, shell plugins at <see cref="ShellReady"/>. Enabling and disabling persist
/// at once. A plugin that throws is reported and, while activating, disabled for the session.
/// Plugins are code the user installed: they run with Crea's rights. Model thread.
/// </summary>
public sealed class PluginManager : IDisposable
{
    /// <summary>Plugins loaded whether or not they are listed (liferea's mandatory list).</summary>
    public static readonly IReadOnlyList<string> Mandatory = ["download-manager"];

    /// <summary>Plugin ids liferea removed from <c>active-plugins</c> as incompatible.</summary>
    public static readonly IReadOnlyList<string> Incompatible = ["webkit-settings", "plugin-installer"];

    private readonly IReadOnlyList<string> _searchDirectories;
    private readonly CreaSettings _settings;
    private readonly Action _saveSettings;
    private readonly PluginHostServices _host;
    private readonly CultureInfo _culture;
    private readonly Dictionary<string, (PluginInfo Info, string AssemblyPath)> _available = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LoadedPlugin> _loaded = new(StringComparer.Ordinal);
    private readonly List<string> _problems = [];
    private readonly List<RegisteredAction> _actions = [];
    private IShell? _shell;
    private bool _started;

    /// <summary>Creates the engine.</summary>
    /// <param name="searchDirectories">Folders holding plugin folders, in priority order (bundled first).</param>
    /// <param name="settings">The settings (<c>active-plugins</c>).</param>
    /// <param name="saveSettings">Saves the settings.</param>
    /// <param name="host">What plugins get access to.</param>
    /// <param name="culture">The UI culture for names and descriptions.</param>
    public PluginManager(IReadOnlyList<string> searchDirectories, CreaSettings settings, Action saveSettings, PluginHostServices host, CultureInfo culture)
    {
        _searchDirectories = searchDirectories ?? throw new ArgumentNullException(nameof(searchDirectories));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _saveSettings = saveSettings ?? throw new ArgumentNullException(nameof(saveSettings));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _culture = culture ?? throw new ArgumentNullException(nameof(culture));
    }

    /// <summary>Raised with a message when a plugin could not be read, loaded or run.</summary>
    public event EventHandler<string>? ProblemReported;

    /// <summary>Raised when the Tools menu actions changed.</summary>
    public event EventHandler? ActionsChanged;

    /// <summary>Every plugin found, in search order (Preferences → Plugins shows those not hidden).</summary>
    public IReadOnlyList<PluginInfo> Available => [.. _available.Values.Select(static entry => entry.Info)];

    /// <summary>What went wrong with plugins so far.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>The actions plugins added to the Tools menu.</summary>
    public IReadOnlyList<RegisteredAction> Actions => _actions;

    /// <summary>Whether any auth plugin is active (liferea's liferea_auth_has_active_store).</summary>
    public bool HasCredentialStore => Instances<IAuthPlugin>().Any();

    /// <summary>Whether a plugin is loaded.</summary>
    /// <param name="id">The plugin id.</param>
    /// <returns>True if loaded.</returns>
    public bool IsLoaded(string id) => _loaded.ContainsKey(id);

    /// <summary>
    /// Finds the plugins, drops incompatible ids from <c>active-plugins</c>, loads the active and
    /// mandatory ones and activates all but shell plugins (liferea's liferea_plugins_engine_init and
    /// _new). Call once the feed list is loaded.
    /// </summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        Discover();
        string[] active = [.. _settings.ActivePlugins.Where(id => !Incompatible.Contains(id)).Distinct(StringComparer.Ordinal)];
        if (active.Length != _settings.ActivePlugins.Length)
        {
            _settings.ActivePlugins = active;
            _saveSettings();
        }

        foreach (string id in active.Concat(Mandatory).Distinct(StringComparer.Ordinal))
        {
            if (_available.ContainsKey(id))
            {
                Load(id);
            }
            else if (!Mandatory.Contains(id))
            {
                Report($"The plugin '{id}' was not found.");
            }
        }
    }

    /// <summary>The main window exists: shell plugins are activated (liferea's register_shell_plugins).</summary>
    /// <param name="shell">The main window.</param>
    public void ShellReady(IShell shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _shell = shell;
        foreach (LoadedPlugin plugin in _loaded.Values.ToList())
        {
            plugin.Context.SetShell(shell);
            foreach (IPlugin instance in plugin.Instances.Where(static instance => instance is IShellPlugin or IDownloadPlugin).ToList())
            {
                Activate(plugin, instance);
            }
        }
    }

    /// <summary>Enables or disables a plugin and saves the choice (Preferences → Plugins).</summary>
    /// <param name="id">The plugin id.</param>
    /// <param name="enabled">The new state.</param>
    public void SetEnabled(string id, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(id);
        List<string> active = [.. _settings.ActivePlugins];
        if (enabled && !active.Contains(id))
        {
            active.Add(id);
        }
        else if (!enabled)
        {
            active.Remove(id);
        }

        _settings.ActivePlugins = [.. active];
        _saveSettings();
        if (!_started)
        {
            return;
        }

        if (enabled && !_loaded.ContainsKey(id) && _available.ContainsKey(id))
        {
            Load(id);
        }
        else if (!enabled && !Mandatory.Contains(id))
        {
            Unload(id);
        }
    }

    /// <summary>Whether a loaded plugin has a settings view.</summary>
    /// <param name="id">The plugin id.</param>
    /// <returns>True if it has one.</returns>
    public bool IsConfigurable(string id) => _loaded.TryGetValue(id, out LoadedPlugin? plugin) && plugin.Instances.Any(static instance => instance is IConfigurablePlugin);

    /// <summary>Creates a loaded plugin's settings view.</summary>
    /// <param name="id">The plugin id.</param>
    /// <returns>The view (an Avalonia control), or null.</returns>
    public object? CreateConfigureView(string id)
    {
        if (!_loaded.TryGetValue(id, out LoadedPlugin? plugin) || plugin.Instances.OfType<IConfigurablePlugin>().FirstOrDefault() is not IConfigurablePlugin configurable)
        {
            return null;
        }

        return Guard(plugin.Info, configurable.CreateConfigureView);
    }

    /// <summary>Runs a plugin's Tools menu action, containing its failures.</summary>
    /// <param name="action">The action.</param>
    public void Invoke(RegisteredAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Guard(action.Plugin, () =>
        {
            action.Action.Invoke();
            return 0;
        });
    }

    /// <summary>
    /// Fills in subscription credentials from the auth plugins (liferea's liferea_auth_info_query on
    /// import): the first stored credentials win.
    /// </summary>
    /// <param name="nodes">The nodes to look up.</param>
    /// <param name="cancellationToken">Cancels the lookups.</param>
    /// <returns>Completes when every lookup finished.</returns>
    public async Task LoadCredentialsAsync(IEnumerable<Node> nodes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        List<(LoadedPlugin Plugin, IAuthPlugin Store)> stores = [.. Instances<IAuthPlugin>()];
        foreach (Node node in nodes.Where(static node => node.Subscription is not null).ToList())
        {
            foreach ((LoadedPlugin plugin, IAuthPlugin store) in stores)
            {
                PluginCredentials? credentials = await GuardAsync(plugin.Info, () => store.QueryAsync(node.Id, cancellationToken)).ConfigureAwait(true);
                if (credentials is not null)
                {
                    await _host.Dispatcher.InvokeAsync(() =>
                    {
                        node.Subscription!.UpdateOptions.Username = credentials.Username;
                        node.Subscription.UpdateOptions.Password = credentials.Password;
                    }).ConfigureAwait(true);
                    break;
                }
            }
        }
    }

    /// <summary>Hands a subscription's credentials to every auth plugin (liferea's liferea_auth_info_store, after the auth dialog).</summary>
    /// <param name="node">The node.</param>
    /// <param name="cancellationToken">Cancels the stores.</param>
    /// <returns>Completes when stored.</returns>
    public async Task StoreCredentialsAsync(Node node, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Subscription is not Subscription subscription)
        {
            return;
        }

        PluginCredentials credentials = new(subscription.UpdateOptions.Username, subscription.UpdateOptions.Password);
        foreach ((LoadedPlugin plugin, IAuthPlugin store) in Instances<IAuthPlugin>().ToList())
        {
            await GuardAsync(plugin.Info, async () =>
            {
                await store.StoreAsync(node.Id, credentials, cancellationToken).ConfigureAwait(true);
                return 0;
            }).ConfigureAwait(true);
        }
    }

    /// <summary>Hands a download to the download plugin (liferea's download_url).</summary>
    /// <param name="url">The address.</param>
    /// <returns>Whether a download plugin took it.</returns>
    public bool Download(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (Instances<IDownloadPlugin>().FirstOrDefault() is not (LoadedPlugin plugin, IDownloadPlugin downloads))
        {
            return false;
        }

        Guard(plugin.Info, () =>
        {
            downloads.Download(url);
            return 0;
        });
        return true;
    }

    /// <summary>Shows the downloads (Tools → Downloads).</summary>
    public void ShowDownloads()
    {
        if (Instances<IDownloadPlugin>().FirstOrDefault() is (LoadedPlugin plugin, IDownloadPlugin downloads))
        {
            Guard(plugin.Info, () =>
            {
                downloads.Show();
                return 0;
            });
        }
    }

    /// <summary>Deactivates and unloads every plugin (Crea quits).</summary>
    public void Dispose()
    {
        foreach (string id in _loaded.Keys.ToList())
        {
            Unload(id);
        }
    }

    /// <summary>Unloads a plugin; returns a handle that is collected once nothing holds the plugin's code (for tests).</summary>
    /// <param name="id">The plugin id.</param>
    /// <returns>A weak reference to the plugin's load context, or null if it was not loaded.</returns>
    internal WeakReference? UnloadForTest(string id) => Unload(id);

    private void Discover()
    {
        foreach (string directory in _searchDirectories.Where(Directory.Exists))
        {
            foreach (string pluginDirectory in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
            {
                string manifestPath = Path.Combine(pluginDirectory, PluginManifest.FileName);
                if (!File.Exists(manifestPath))
                {
                    continue;
                }

                if (PluginManifest.TryRead(manifestPath, _culture, out PluginInfo? info, out string? assemblyPath) is string problem)
                {
                    Report(problem);
                }
                else if (_available.ContainsKey(info!.Id))
                {
                    Report($"The plugin '{info.Id}' in {pluginDirectory} is ignored: one with that id was found first.");
                }
                else
                {
                    _available[info.Id] = (info, assemblyPath!);
                }
            }
        }
    }

    private void Load(string id)
    {
        (PluginInfo info, string assemblyPath) = _available[id];
        PluginLoadContext loadContext = new(assemblyPath);
        List<IPlugin> instances;
        try
        {
            Assembly assembly = loadContext.LoadFromAssemblyPath(assemblyPath);
            instances = [.. assembly.GetExportedTypes()
                .Where(static type => typeof(IPlugin).IsAssignableFrom(type) && type is { IsAbstract: false, IsInterface: false } && type.GetConstructor(Type.EmptyTypes) is not null)
                .Select(static type => (IPlugin)Activator.CreateInstance(type)!)];
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException or ReflectionTypeLoadException or TargetInvocationException or TypeLoadException or MissingMethodException)
        {
            loadContext.Unload();
            Report($"The plugin '{id}' could not be loaded: {exception.Message}");
            return;
        }

        if (instances.Count == 0)
        {
            loadContext.Unload();
            Report($"The plugin '{id}' contains no plugin type.");
            return;
        }

        PluginContext context = new(info, _host, _shell, (plugin, exception) => Report($"The plugin '{plugin.Id}' failed: {exception.Message}"), OnActionChanged);
        LoadedPlugin loaded = new(info, loadContext, context, instances);
        _loaded[id] = loaded;
        foreach (IPlugin instance in instances.ToList())
        {
            if (instance is not (IShellPlugin or IDownloadPlugin) || _shell is not null)
            {
                Activate(loaded, instance);
            }
        }
    }

    private void Activate(LoadedPlugin plugin, IPlugin instance)
    {
        // A plugin whose other type failed to activate is gone already.
        if (!_loaded.ContainsKey(plugin.Info.Id) || !plugin.Active.Add(instance))
        {
            return;
        }

        try
        {
            instance.Activate(plugin.Context);
        }
        catch (Exception exception)
        {
            Report($"The plugin '{plugin.Info.Id}' could not be activated: {exception.Message}");
            Unload(plugin.Info.Id);
        }
    }

    private WeakReference? Unload(string id)
    {
        if (!_loaded.Remove(id, out LoadedPlugin? plugin))
        {
            return null;
        }

        foreach (IPlugin instance in plugin.Active.ToList())
        {
            try
            {
                instance.Deactivate();
            }
            catch (Exception exception)
            {
                Report($"The plugin '{id}' failed while deactivating: {exception.Message}");
            }
        }

        plugin.Context.Detach();
        plugin.Active.Clear();
        plugin.Instances.Clear();
        WeakReference handle = new(plugin.LoadContext);
        plugin.LoadContext.Unload();
        return handle;
    }

    private IEnumerable<(LoadedPlugin Plugin, T Instance)> Instances<T>()
        where T : class, IPlugin =>
        _loaded.Values.SelectMany(plugin => plugin.Active.OfType<T>().Select(instance => (plugin, instance)));

    private void OnActionChanged(PluginInfo plugin, PluginAction action, bool added)
    {
        if (added)
        {
            _actions.Add(new RegisteredAction(plugin, action));
        }
        else
        {
            _actions.RemoveAll(entry => entry.Plugin.Id == plugin.Id && ReferenceEquals(entry.Action, action));
        }

        ActionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private T? Guard<T>(PluginInfo plugin, Func<T> call)
    {
        try
        {
            return call();
        }
        catch (Exception exception)
        {
            Report($"The plugin '{plugin.Id}' failed: {exception.Message}");
            return default;
        }
    }

    private async Task<T?> GuardAsync<T>(PluginInfo plugin, Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Report($"The plugin '{plugin.Id}' failed: {exception.Message}");
            return default;
        }
    }

    private void Report(string problem)
    {
        _problems.Add(problem);
        ProblemReported?.Invoke(this, problem);
    }

    private sealed record LoadedPlugin(PluginInfo Info, PluginLoadContext LoadContext, PluginContext Context, List<IPlugin> Instances)
    {
        public HashSet<IPlugin> Active { get; } = new(ReferenceEqualityComparer.Instance);
    }
}
