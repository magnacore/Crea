using Tmds.DBus.Protocol;

namespace Crea.Platform;

/// <summary>
/// Whether the desktop shows tray icons. On Linux, Crea's tray icon is a StatusNotifierItem, shown
/// only where something owns <c>org.kde.StatusNotifierWatcher</c> on the session bus (KDE, GNOME
/// with the AppIndicator extension, qtile's StatusNotifier widget, waybar, ...); liferea's tray
/// plugin checked the same (stray's watcher_exists) and gave up without one. Desktops with only an
/// XEmbed system tray (qtile's Systray widget) show no icon. Windows and macOS always have one.
/// </summary>
public static class NotificationArea
{
    /// <summary>The D-Bus name a tray host owns (the StatusNotifierWatcher).</summary>
    public const string WatcherService = "org.kde.StatusNotifierWatcher";

    /// <summary>Whether tray icons are shown.</summary>
    /// <param name="kind">The operating system family.</param>
    /// <param name="nameHasOwner">Asks the session bus whether a name is owned.</param>
    /// <returns>True when an icon would be seen.</returns>
    public static async Task<bool> IsAvailableAsync(OperatingSystemKind kind, Func<string, Task<bool>> nameHasOwner)
    {
        ArgumentNullException.ThrowIfNull(nameHasOwner);
        if (kind != OperatingSystemKind.Linux)
        {
            return true;
        }

        try
        {
            return await nameHasOwner(WatcherService).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DBusException or ConnectException or DisconnectedException or InvalidOperationException or ProtocolException or TimeoutException or OperationCanceledException)
        {
            return false; // no session bus: no tray host either
        }
    }

    /// <summary>Whether tray icons are shown on this desktop.</summary>
    /// <returns>True when an icon would be seen.</returns>
    public static Task<bool> IsAvailableForCurrentUserAsync() => IsAvailableAsync(AppDirectories.CurrentSystem, name => NameHasOwnerAsync(Address.Session, name));

    /// <summary>org.freedesktop.DBus.NameHasOwner on a bus (read-only).</summary>
    /// <param name="address">The bus address, or null when there is no session bus.</param>
    /// <param name="name">The name.</param>
    /// <returns>Whether something owns the name.</returns>
    public static async Task<bool> NameHasOwnerAsync(string? address, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (address is null)
        {
            return false;
        }

        using Connection connection = new(address);
        await connection.ConnectAsync().ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: "org.freedesktop.DBus", path: "/org/freedesktop/DBus", @interface: "org.freedesktop.DBus", member: "NameHasOwner", signature: "s");
            writer.WriteString(name);
            request = writer.CreateMessage();
        }

        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(5));
        return await connection.CallMethodAsync(request, static (Message message, object? _) => message.GetBodyReader().ReadBool(), null).WaitAsync(limit.Token).ConfigureAwait(false);
    }
}
