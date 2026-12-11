using System.Globalization;
using Crea.Sdk;

namespace Crea.Plugins.Sample;

/// <summary>
/// Appends "time, new item count" to <c>new-items.log</c> in the plugin's data folder whenever new
/// items arrive, counts its activations in its settings, and adds "Clear New Items Log" to the
/// Tools menu. Everything it subscribes or registers is released by Crea on deactivation.
/// </summary>
public sealed class NewItemsLogPlugin : IPlugin
{
    private IPluginContext? _context;

    /// <summary>The log file.</summary>
    public string? LogPath { get; private set; }

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        LogPath = Path.Combine(context.DataDirectory, "new-items.log");

        int activations = int.TryParse(context.Settings.Get("activations"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) ? count : 0;
        context.Settings.Set("activations", (activations + 1).ToString(CultureInfo.InvariantCulture));

        context.FeedList.NewItems += OnNewItems;
        context.Actions.AddToolsMenuItem(new PluginAction("clear-log", "Clear New Items Log", ClearLog));
    }

    /// <inheritdoc />
    public void Deactivate() => _context = null;

    private void OnNewItems(object? sender, int count)
    {
        if (count > 0 && LogPath is not null)
        {
            File.AppendAllText(LogPath, string.Create(CultureInfo.InvariantCulture, $"{DateTimeOffset.UtcNow:O}\t{count}{Environment.NewLine}"));
        }
    }

    private void ClearLog()
    {
        if (LogPath is not null && File.Exists(LogPath))
        {
            File.Delete(LogPath);
        }
    }
}
