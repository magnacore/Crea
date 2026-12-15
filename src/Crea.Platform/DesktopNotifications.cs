using Tmds.DBus.Protocol;

namespace Crea.Platform;

/// <summary>Desktop notifications (liferea's libnotify plugin used libnotify).</summary>
public interface IDesktopNotifier
{
    /// <summary>Raised with a notification's id when it was closed (by the user, a timeout or the desktop). Any thread.</summary>
    event EventHandler<uint>? Closed;

    /// <summary>Shows a notification, or updates one still shown.</summary>
    /// <param name="title">The summary.</param>
    /// <param name="body">The body text.</param>
    /// <param name="replaces">The id of the notification to update, or 0 for a new one.</param>
    /// <returns>The notification's id, or 0 when it could not be shown.</returns>
    Task<uint> NotifyAsync(string title, string body, uint replaces);
}

/// <summary>
/// Notifications through <c>org.freedesktop.Notifications</c> on the session bus (what libnotify
/// speaks). Linux only; connects on first use.
/// </summary>
public sealed class FreedesktopNotifier : IDesktopNotifier, IDisposable
{
    private const string Service = "org.freedesktop.Notifications";
    private const string ObjectPath = "/org/freedesktop/Notifications";

    private readonly string _address;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Connection? _connection;
    private IDisposable? _closedMatch;

    private FreedesktopNotifier(string address) => _address = address;

    /// <inheritdoc />
    public event EventHandler<uint>? Closed;

    /// <summary>The notifier, when there is a session bus.</summary>
    /// <param name="address">The bus address; the session bus when null.</param>
    /// <returns>The notifier, or null.</returns>
    public static FreedesktopNotifier? Create(string? address = null) =>
        OperatingSystem.IsLinux() && (address ?? Address.Session) is string bus ? new FreedesktopNotifier(bus) : null;

    /// <inheritdoc />
    public async Task<uint> NotifyAsync(string title, string body, uint replaces)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            Connection connection = await ConnectAsync().ConfigureAwait(false);
            MessageBuffer request;
            using (MessageWriter writer = connection.GetMessageWriter())
            {
                writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Service, member: "Notify", signature: "susssasa{sv}i");
                writer.WriteString("Crea");
                writer.WriteUInt32(replaces);
                writer.WriteString("crea");
                writer.WriteString(title);
                writer.WriteString(body);
                writer.WriteArray(Array.Empty<string>());
                writer.WriteDictionary(new Dictionary<string, VariantValue> { ["desktop-entry"] = "crea" });
                writer.WriteInt32(-1);
                request = writer.CreateMessage();
            }

            return await connection.CallMethodAsync(request, static (Message message, object? _) => message.GetBodyReader().ReadUInt32(), null).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DBusException or ConnectException or DisconnectedException or InvalidOperationException or ProtocolException or TimeoutException)
        {
            return 0; // no notification service: nothing to show
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _closedMatch?.Dispose();
        _connection?.Dispose();
        _gate.Dispose();
    }

    private async Task<Connection> ConnectAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection is not null)
            {
                return _connection;
            }

            Connection connection = new(_address);
            await connection.ConnectAsync().ConfigureAwait(false);
            _closedMatch = await connection.AddMatchAsync(
                new MatchRule { Type = MessageType.Signal, Path = ObjectPath, Interface = Service, Member = "NotificationClosed" },
                static (Message message, object? _) => message.GetBodyReader().ReadUInt32(),
                (Exception? error, uint id, object? _, object? _) =>
                {
                    if (error is null)
                    {
                        Closed?.Invoke(this, id);
                    }
                },
                ObserverFlags.None,
                null,
                null,
                false).ConfigureAwait(false);
            _connection = connection;
            return connection;
        }
        finally
        {
            _gate.Release();
        }
    }
}
