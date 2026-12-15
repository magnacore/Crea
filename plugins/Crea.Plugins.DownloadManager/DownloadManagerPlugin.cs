using Avalonia.Threading;
using Crea.Sdk;
using Crea.Plugins.DownloadManager.Resources;

namespace Crea.Plugins.DownloadManager;

/// <summary>
/// liferea's download manager (built in, always loaded): Crea's downloads (enclosures, "Save Link
/// As") run here, three at a time, into the downloads folder or the one chosen in the window, which
/// Tools → Downloads shows. liferea forgot the chosen folder at exit; Crea keeps it.
/// </summary>
public sealed class DownloadManagerPlugin : IDownloadPlugin
{
    /// <summary>The setting holding the chosen folder.</summary>
    public const string FolderKey = "download-dir";

    private IPluginContext? _context;
    private DownloadQueue? _queue;
    private DownloadsWindow? _window;

    /// <summary>The folder downloads go to.</summary>
    public string Folder => _context?.Settings.Get(FolderKey) is { Length: > 0 } chosen && Directory.Exists(chosen) ? chosen : _context?.DownloadsDirectory ?? Environment.CurrentDirectory;

    /// <summary>The queue (tests).</summary>
    internal DownloadQueue? Queue => _queue;

    /// <summary>The HTTP handler for new queues (tests replace it).</summary>
    internal Func<HttpMessageHandler> Handler { get; set; } = static () => new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, MaxAutomaticRedirections = 10 };

    /// <summary>Runs work on the UI thread (tests run it inline).</summary>
    internal Action<Action> Post { get; set; } = static action => Dispatcher.UIThread.Post(action);

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _queue = new DownloadQueue(Handler(), () => Folder, Post);
        context.Actions.AddToolsMenuItem(new PluginAction("DownloadManager", DownloadManagerText.Get("Downloads"), Show));
    }

    /// <inheritdoc />
    public void Deactivate()
    {
        _window?.Close();
        _window = null;
        _queue?.Dispose();
        _queue = null;
        _context = null;
    }

    /// <inheritdoc />
    public void Download(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        _queue?.Start(url);
    }

    /// <inheritdoc />
    public void Show()
    {
        if (_queue is null || _context is null)
        {
            return;
        }

        IPluginContext context = _context;
        _window ??= new DownloadsWindow(_queue, file => context.Shell?.OpenExternally(file), () => Folder, folder => context.Settings.Set(FolderKey, folder));
        _window.Show();
        _window.Activate();
    }
}
