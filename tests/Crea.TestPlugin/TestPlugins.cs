using System.ComponentModel;
using Crea.Core.Model;
using Crea.Sdk;

namespace Crea.TestPlugin;

/// <summary>Records calls in a log file in its data folder, so tests can see what the host did.</summary>
public static class Journal
{
    /// <summary>Appends a line.</summary>
    /// <param name="context">The plugin context.</param>
    /// <param name="line">The line.</param>
    public static void Write(IPluginContext context, string line)
    {
        ArgumentNullException.ThrowIfNull(context);
        File.AppendAllText(Path.Combine(context.DataDirectory, "journal.txt"), line + "\n");
    }
}

/// <summary>A plain plugin: logs activation and node updates; throws when asked to.</summary>
public sealed class PlainTestPlugin : IPlugin, IConfigurablePlugin
{
    private IPluginContext? _context;

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Settings.Get("throw-on-activate") == "true")
        {
            throw new InvalidOperationException("asked to fail");
        }

        _context = context;
        Journal.Write(context, "activate plain");
        context.FeedList.NodeUpdated += OnNodeUpdated;
        context.Actions.AddToolsMenuItem(new PluginAction("hello", "Hello", () => Journal.Write(context, "action hello")));
    }

    /// <inheritdoc />
    public void Deactivate()
    {
        if (_context is not null)
        {
            Journal.Write(_context, "deactivate plain");
        }
    }

    /// <inheritdoc />
    public object CreateConfigureView() => "configure view";

    private void OnNodeUpdated(object? sender, Node node)
    {
        if (_context!.Settings.Get("throw-on-event") == "true")
        {
            throw new InvalidOperationException("event failure");
        }

        Journal.Write(_context, "updated " + node.Title);
    }
}

/// <summary>An auth plugin keeping credentials in its settings.</summary>
public sealed class TestAuthPlugin : IAuthPlugin
{
    private IPluginContext? _context;

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        Journal.Write(context, "activate auth shell=" + (context.Shell is not null));
    }

    /// <inheritdoc />
    public void Deactivate()
    {
    }

    /// <inheritdoc />
    public Task<PluginCredentials?> QueryAsync(string authId, CancellationToken cancellationToken) =>
        Task.FromResult(_context!.Settings.Get("user:" + authId) is string user ? new PluginCredentials(user, _context.Settings.Get("password:" + authId)) : null);

    /// <inheritdoc />
    public Task StoreAsync(string authId, PluginCredentials credentials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        _context!.Settings.Set("user:" + authId, credentials.Username);
        _context.Settings.Set("password:" + authId, credentials.Password);
        return Task.CompletedTask;
    }
}

/// <summary>A download plugin journaling what it is given.</summary>
public sealed class TestDownloadPlugin : IDownloadPlugin
{
    private IPluginContext? _context;

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        _context = context;
        Journal.Write(context, "activate download");
    }

    /// <inheritdoc />
    public void Deactivate()
    {
    }

    /// <inheritdoc />
    public void Download(string url) => Journal.Write(_context!, "download " + url);

    /// <inheritdoc />
    public void Show() => Journal.Write(_context!, "show downloads");
}

/// <summary>A shell plugin that keeps the window open on close (close to tray).</summary>
public sealed class TestShellPlugin : IShellPlugin
{
    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Journal.Write(context, "activate shell " + (context.Shell is not null));
        context.Shell!.Closing += (_, e) =>
        {
            e.Cancel = true;
            context.Shell.Hide();
        };
    }

    /// <inheritdoc />
    public void Deactivate()
    {
    }
}

/// <summary>Not a plugin: abstract types and types without a parameterless constructor are skipped.</summary>
public abstract class AbstractPlugin : IPlugin
{
    /// <inheritdoc />
    public abstract void Activate(IPluginContext context);

    /// <inheritdoc />
    public abstract void Deactivate();
}

/// <summary>Kept for the compiler: proves <see cref="CancelEventArgs"/> comes from the shared framework.</summary>
public static class Shared
{
    /// <summary>A cancel event.</summary>
    /// <returns>An instance.</returns>
    public static CancelEventArgs Create() => new();
}
