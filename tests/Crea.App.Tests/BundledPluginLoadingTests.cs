using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Crea.Platform;
using Crea.Presentation.Tests;
using Crea.Sdk;
using Crea.Services;

namespace Crea.App.Tests;

/// <summary>
/// The bundled plugins as Crea ships them: built to <c>plugins/&lt;id&gt;</c> beside the app, found
/// by the plugin engine, loaded into their own load contexts beside the real Avalonia, and started,
/// stopped and started again without a problem.
/// </summary>
public sealed class BundledPluginLoadingTests(HeadlessSession headless)
{
    private static readonly string[] Ids = ["add-bookmark-site", "download-manager", "getfocus", "gnome-keyring", "libnotify", "open-website", "trayicon"];

    [Fact]
    public void EachPluginsFilesStayInItsOwnFolder()
    {
        // A plugin's files beside the app (seven plugin.json files on one path) broke publishing.
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "plugin.json")));
        Assert.All(Ids, static id => Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "plugins", id, "plugin.json")), id));
    }

    [Fact]
    public Task EveryBundledPluginLoadsStartsAndStops() => headless.RunAsync(async () =>
    {
        string home = Directory.CreateTempSubdirectory("crea-bundled-").FullName;
        try
        {
            using Crea.Net.NetworkMonitor network = new(watchSystem: false);
            AppDirectories directories = new(Path.Combine(home, "config"), Path.Combine(home, "data"), Path.Combine(home, "cache"));
            await using CreaRuntime runtime = CreaRuntime.Start(directories, new SerialDispatcher(), CultureInfo.GetCultureInfo("en-US"), new CreaRuntimeOptions
            {
                Fetcher = new NoFetcher(),
                Network = network,
                Environment = static _ => null,
                PluginDirectories = [Path.Combine(AppContext.BaseDirectory, "plugins")],
                DownloadsDirectory = home,
            });

            await runtime.StartPluginsAsync();
            RecordingShell shell = new();
            runtime.ShellReady(shell);

            Assert.Equal(Ids, runtime.Plugins.Available.Select(static info => info.Id).Order(StringComparer.Ordinal));
            Assert.Empty(runtime.Plugins.Problems);
            Assert.True(runtime.Plugins.IsLoaded("gnome-keyring")); // liferea's default
            Assert.True(runtime.Plugins.IsLoaded("download-manager")); // always loaded
            Assert.True(runtime.Plugins.HasCredentialStore);

            foreach (string id in Ids)
            {
                runtime.Plugins.SetEnabled(id, true);
            }

            Assert.All(Ids, id => Assert.True(runtime.Plugins.IsLoaded(id), id));
            Assert.Equal(["Discover Feeds", "Downloads"], runtime.Plugins.Actions.Select(static action => action.Action.Label).Order(StringComparer.Ordinal));
            Assert.Equal(1, shell.Trays);
            Assert.Equal(0.3, shell.FeedList.Opacity, 3);
            Assert.True(runtime.Plugins.IsConfigurable("getfocus"));
            Assert.IsType<StackPanel>(runtime.Plugins.CreateConfigureView("add-bookmark-site"));

            foreach (string id in Ids)
            {
                runtime.Plugins.SetEnabled(id, false);
            }

            Assert.Equal(["download-manager"], Ids.Where(runtime.Plugins.IsLoaded));
            Assert.Equal(1, shell.FeedList.Opacity, 3);
            Assert.False(shell.HasClosingHandlers);

            runtime.Plugins.SetEnabled("trayicon", true);
            Assert.Equal(2, shell.Trays);
            Assert.Empty(runtime.Plugins.Problems);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    });

    [Fact]
    public async Task ANewAccountsLoginGoesToTheKeyring()
    {
        string home = Directory.CreateTempSubdirectory("crea-bundled-").FullName;
        try
        {
            using Crea.Net.NetworkMonitor network = new(watchSystem: false);
            FakeSecretService keyring = new();
            AppDirectories directories = new(Path.Combine(home, "config"), Path.Combine(home, "data"), Path.Combine(home, "cache"));
            await using CreaRuntime runtime = CreaRuntime.Start(directories, new SerialDispatcher(), CultureInfo.GetCultureInfo("en-US"), new CreaRuntimeOptions
            {
                Fetcher = new NoFetcher(),
                Network = network,
                Environment = static _ => null,
                PluginDirectories = [Path.Combine(AppContext.BaseDirectory, "plugins")],
                Secrets = keyring,
                NodeSourceTypes = [TestSourceType.Account],
            });
            await runtime.StartPluginsAsync(); // the keyring plugin is on by default
            FakeUi ui = new()
            {
                DialogHandler = async dialog =>
                {
                    switch (dialog)
                    {
                        case Crea.Presentation.Dialogs.SourceTypeChooserViewModel chooser:
                            chooser.SelectedIndex = 0;
                            return await chooser.AcceptAsync();
                        case Crea.Presentation.Dialogs.SourceAccountViewModel account:
                            account.Server = "https://reader.example/";
                            account.Username = "jane";
                            account.Password = "secret";
                            return await account.AcceptAsync();
                        default:
                            return false;
                    }
                },
            };
            using Crea.Presentation.MainViewModel vm = new(runtime, ui, OperatingSystemKind.Linux, TimeProvider.System);

            await vm.OpenAsync(Crea.Presentation.DialogKind.NewSource);

            (IReadOnlyDictionary<string, string> attributes, string secret) = Assert.Single(keyring.Stored);
            Assert.Equal("gnome-keyring", attributes["crea-plugin"]);
            Assert.Contains("\"Username\":\"jane\"", secret, StringComparison.Ordinal);
            Assert.Contains("\"Password\":\"secret\"", secret, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public Task PluginsSpeakTheUsersLanguage() => headless.RunAsync(async () =>
    {
        CultureInfo before = CultureInfo.CurrentUICulture;
        string home = Directory.CreateTempSubdirectory("crea-bundled-").FullName;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            using Crea.Net.NetworkMonitor network = new(watchSystem: false);
            AppDirectories directories = new(Path.Combine(home, "config"), Path.Combine(home, "data"), Path.Combine(home, "cache"));
            await using CreaRuntime runtime = CreaRuntime.Start(directories, new SerialDispatcher(), CultureInfo.GetCultureInfo("de-DE"), new CreaRuntimeOptions
            {
                Fetcher = new NoFetcher(),
                Network = network,
                Environment = static _ => null,
                PluginDirectories = [Path.Combine(AppContext.BaseDirectory, "plugins")],
                DownloadsDirectory = home,
            });
            await runtime.StartPluginsAsync();
            RecordingShell shell = new();
            runtime.ShellReady(shell);

            runtime.Plugins.SetEnabled("trayicon", true); // its own load context finds its German strings

            Assert.Equal(["Anzeigen / Verstecken", "Beim Schliessen nur verstecken", "Beenden"], shell.TrayLabels);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
            Directory.Delete(home, recursive: true);
        }
    });

    /// <summary>A desktop keyring, recorded.</summary>
    private sealed class FakeSecretService : ISecretStorage
    {
        public List<(IReadOnlyDictionary<string, string> Attributes, string Secret)> Stored { get; } = [];

        public Task<string?> LookupAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<bool> StoreAsync(string label, IReadOnlyDictionary<string, string> attributes, string secret, CancellationToken cancellationToken)
        {
            Stored.Add((attributes, secret));
            return Task.FromResult(true);
        }

        public Task DeleteAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>The main window as plugins see it, with a real control for the feed list.</summary>
    private sealed class RecordingShell : IShell
    {
        public event EventHandler<CancelEventArgs>? Closing;

        public Border FeedList { get; } = new();

        public int Trays { get; private set; }

        public List<string> TrayLabels { get; } = [];

        public bool HasClosingHandlers => Closing is not null;

        public bool IsVisible => true;

        public object FeedListView => FeedList;

        public void Present()
        {
        }

        public void Hide()
        {
        }

        public void Quit()
        {
        }

        public ITrayIcon? CreateTrayIcon(string tooltip)
        {
            Trays++;
            return new Tray(TrayLabels);
        }

        public void OpenTab(string url, string title)
        {
        }

        public void OpenExternally(string target)
        {
        }

        private sealed class Tray(List<string> labels) : ITrayIcon
        {
            public event EventHandler? Clicked
            {
                add { }
                remove { }
            }

            public void AddItem(string label, Action invoke) => labels.Add(label);

            public void AddCheckItem(string label, bool isChecked, Action<bool> toggled) => labels.Add(label);

            public void Dispose()
            {
            }
        }
    }
}
