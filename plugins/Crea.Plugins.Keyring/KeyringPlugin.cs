using System.Text.Json;
using System.Text.Json.Serialization;
using Crea.Sdk;
using Crea.Plugins.Keyring.Resources;

namespace Crea.Plugins.Keyring;

/// <summary>JSON of one stored login.</summary>
[JsonSerializable(typeof(StoredLogin))]
internal sealed partial class StoredLoginJson : JsonSerializerContext;

/// <summary>One stored login.</summary>
/// <param name="Username">The user name.</param>
/// <param name="Password">The password.</param>
internal sealed record StoredLogin(string? Username, string? Password);

/// <summary>
/// liferea's libsecret plugin: subscription credentials in the desktop keyring (GNOME Keyring,
/// KWallet, KeePassXC through the Secret Service). Each subscription's login is one secret, stored
/// as JSON (liferea joined user name and password with "@@@", which a password containing it broke).
/// </summary>
public sealed class KeyringPlugin : IAuthPlugin
{
    private ISecretStore? _secrets;

    /// <summary>The keyring key of a subscription.</summary>
    /// <param name="authId">The subscription's node id.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(string authId) => "subscription:" + authId;

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _secrets = context.Secrets;
    }

    /// <inheritdoc />
    public void Deactivate() => _secrets = null;

    /// <inheritdoc />
    public async Task<PluginCredentials?> QueryAsync(string authId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(authId);
        if (_secrets is null || await _secrets.LookupAsync(KeyOf(authId), cancellationToken).ConfigureAwait(false) is not string secret)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(secret, StoredLoginJson.Default.StoredLogin) is StoredLogin login
                ? new PluginCredentials(login.Username, login.Password)
                : null;
        }
        catch (JsonException)
        {
            return null; // not one of Crea's secrets
        }
    }

    /// <inheritdoc />
    public async Task StoreAsync(string authId, PluginCredentials credentials, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(authId);
        ArgumentNullException.ThrowIfNull(credentials);
        if (_secrets is null)
        {
            return;
        }

        if (string.IsNullOrEmpty(credentials.Username) && string.IsNullOrEmpty(credentials.Password))
        {
            await _secrets.DeleteAsync(KeyOf(authId), cancellationToken).ConfigureAwait(false);
            return;
        }

        string secret = JsonSerializer.Serialize(new StoredLogin(credentials.Username, credentials.Password), StoredLoginJson.Default.StoredLogin);
        await _secrets.StoreAsync(KeyOf(authId), KeyringText.Format("SecretLabel", authId), secret, cancellationToken).ConfigureAwait(false);
    }
}
