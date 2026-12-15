using Crea.Sdk;
using Crea.Plugins.Notifications.Resources;

namespace Crea.Plugins.Notifications;

/// <summary>
/// liferea's libnotify plugin: one "Feed Updates" notification, kept up to date with the title of
/// every feed whose update brought new items or failed, until the user closes it. Each title is
/// listed once (liferea checked for the title as a substring, so "News" was never added after
/// "Daily News").
/// </summary>
public sealed class NotificationsPlugin : IPlugin
{
    /// <summary>The notification's title (liferea's "Feed Updates", translated).</summary>
    public static string Title => NotificationsText.Get("FeedUpdates");

    private readonly List<string> _titles = [];
    private IPluginContext? _context;
    private IDesktopNotifications? _notifications;
    private uint _shown;

    /// <summary>The titles in the notification now.</summary>
    public IReadOnlyList<string> Titles => _titles;

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _notifications = context.Notifications;
        if (_notifications is null)
        {
            return; // no notification service on this desktop
        }

        context.FeedList.SubscriptionUpdated += OnSubscriptionUpdated;
        _notifications.Closed += OnClosed;
    }

    /// <inheritdoc />
    public void Deactivate()
    {
        if (_context is not null && _notifications is not null)
        {
            _context.FeedList.SubscriptionUpdated -= OnSubscriptionUpdated;
            _notifications.Closed -= OnClosed;
        }

        _context = null;
        _notifications = null;
        _titles.Clear();
        _shown = 0;
    }

    private async void OnSubscriptionUpdated(object? sender, SubscriptionUpdate update)
    {
        string title = update.Node.Title;
        if (_notifications is null || title.Length == 0 || _titles.Contains(title, StringComparer.Ordinal))
        {
            return;
        }

        _titles.Add(title);
        _shown = await _notifications.ShowAsync(Title, string.Join('\n', _titles), _shown).ConfigureAwait(true);
    }

    private void OnClosed(object? sender, uint id)
    {
        if (id == _shown)
        {
            _titles.Clear();
            _shown = 0;
        }
    }
}
