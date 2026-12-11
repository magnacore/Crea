using System.Runtime.Versioning;
using Tmds.DBus.Protocol;

namespace Crea.Platform;

/// <summary>
/// The Linux colour scheme from the XDG desktop portal (<c>org.freedesktop.portal.Settings</c>):
/// read once with <c>Read</c>, then followed through the <c>SettingChanged</c> signal. Any failure
/// (no session bus, no portal, an unexpected answer) leaves <see cref="OsColorScheme.Unknown"/>.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class FreedesktopColorSchemeMonitor : IColorSchemeMonitor
{
    private const string Portal = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const string SettingsInterface = "org.freedesktop.portal.Settings";

    private readonly Lock _gate = new();
    private Connection? _connection;
    private IDisposable? _subscription;
    private OsColorScheme _current = OsColorScheme.Unknown;

    /// <inheritdoc />
    public event EventHandler<OsColorScheme>? Changed;

    /// <inheritdoc />
    public OsColorScheme Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (Address.Session is not string address)
        {
            return;
        }

        try
        {
            _connection = new Connection(address);
            await _connection.ConnectAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
            _subscription = await _connection.AddMatchAsync(
                new MatchRule { Type = MessageType.Signal, Path = PortalPath, Interface = SettingsInterface, Member = "SettingChanged" },
                static (Message message, object? _) => ReadChange(message),
                (Exception? error, OsColorScheme? scheme, object? _, object? _) =>
                {
                    if (error is null && scheme is OsColorScheme value)
                    {
                        Set(value);
                    }
                },
                ObserverFlags.None,
                null,
                null,
                false).ConfigureAwait(false);
            Set(await ReadAsync(_connection).WaitAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is DBusException or ConnectException or DisconnectedException or InvalidOperationException or ProtocolException or TimeoutException)
        {
            // No portal: the theme rule treats an unreadable preference as dark.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _subscription?.Dispose();
        _connection?.Dispose();
    }

    private static OsColorScheme? ReadChange(Message message)
    {
        Reader reader = message.GetBodyReader();
        string settingsNamespace = reader.ReadString();
        string key = reader.ReadString();
        VariantValue value = reader.ReadVariantValue();
        return settingsNamespace == PortalColorScheme.Namespace && key == PortalColorScheme.Key ? PortalColorScheme.Decode(value) : null;
    }

    private static Task<OsColorScheme> ReadAsync(Connection connection)
    {
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Portal, path: PortalPath, @interface: SettingsInterface, member: "Read", signature: "ss");
            writer.WriteString(PortalColorScheme.Namespace);
            writer.WriteString(PortalColorScheme.Key);
            request = writer.CreateMessage();
        }

        return connection.CallMethodAsync(request, static (Message message, object? _) => PortalColorScheme.Decode(message.GetBodyReader().ReadVariantValue()), null);
    }

    private void Set(OsColorScheme scheme)
    {
        lock (_gate)
        {
            if (_current == scheme)
            {
                return;
            }

            _current = scheme;
        }

        Changed?.Invoke(this, scheme);
    }
}
