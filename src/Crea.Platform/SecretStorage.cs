using System.Text;
using Tmds.DBus.Protocol;

namespace Crea.Platform;

/// <summary>Secrets in the desktop's keyring, found by attributes (libsecret's model, which liferea's keyring plugin used).</summary>
public interface ISecretStorage
{
    /// <summary>The secret stored with exactly these attributes.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The secret, or null when none is stored or the keyring stayed locked.</returns>
    Task<string?> LookupAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken);

    /// <summary>Stores a secret, replacing one with the same attributes.</summary>
    /// <param name="label">The label the keyring shows.</param>
    /// <param name="attributes">The attributes.</param>
    /// <param name="secret">The secret.</param>
    /// <param name="cancellationToken">Cancels the store.</param>
    /// <returns>Whether it was stored.</returns>
    Task<bool> StoreAsync(string label, IReadOnlyDictionary<string, string> attributes, string secret, CancellationToken cancellationToken);

    /// <summary>Deletes the secrets stored with these attributes.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    /// <returns>Completes when done.</returns>
    Task DeleteAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken);
}

/// <summary>The Secret Service calls <see cref="SecretServiceStorage"/> needs (org.freedesktop.Secret.*), so its logic is testable without a bus.</summary>
public interface ISecretServiceBus
{
    /// <summary>Service.OpenSession with the "plain" algorithm.</summary>
    /// <returns>The session's path.</returns>
    Task<string> OpenSessionAsync();

    /// <summary>Service.ReadAlias.</summary>
    /// <param name="alias">The alias ("default").</param>
    /// <returns>The collection's path, or "/" when there is none.</returns>
    Task<string> ReadAliasAsync(string alias);

    /// <summary>Service.SearchItems.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <returns>Unlocked and locked items.</returns>
    Task<(string[] Unlocked, string[] Locked)> SearchItemsAsync(IReadOnlyDictionary<string, string> attributes);

    /// <summary>Service.Unlock.</summary>
    /// <param name="objects">Items or collections.</param>
    /// <returns>The objects unlocked at once and a prompt for the rest ("/" for none).</returns>
    Task<(string[] Unlocked, string Prompt)> UnlockAsync(string[] objects);

    /// <summary>Prompt.Prompt, then waits for Completed.</summary>
    /// <param name="prompt">The prompt's path.</param>
    /// <returns>False when the user dismissed it.</returns>
    Task<bool> PromptAsync(string prompt);

    /// <summary>Item.GetSecret.</summary>
    /// <param name="item">The item's path.</param>
    /// <param name="session">The session's path.</param>
    /// <returns>The secret's bytes.</returns>
    Task<byte[]> GetSecretAsync(string item, string session);

    /// <summary>Collection.CreateItem with a plain text secret.</summary>
    /// <param name="collection">The collection's path.</param>
    /// <param name="label">The label.</param>
    /// <param name="attributes">The attributes.</param>
    /// <param name="session">The session's path.</param>
    /// <param name="secret">The secret's bytes.</param>
    /// <returns>The item ("/" when a prompt must be answered first) and the prompt ("/" for none).</returns>
    Task<(string Item, string Prompt)> CreateItemAsync(string collection, string label, IReadOnlyDictionary<string, string> attributes, string session, byte[] secret);

    /// <summary>Item.Delete.</summary>
    /// <param name="item">The item's path.</param>
    /// <returns>A prompt ("/" for none).</returns>
    Task<string> DeleteAsync(string item);
}

/// <summary>
/// Secrets in the desktop keyring through the freedesktop Secret Service (GNOME Keyring, KWallet,
/// KeePassXC). Items go into the default collection (liferea created its own "liferea" collection,
/// which made the keyring ask for a new password); locked items are unlocked through the keyring's
/// prompt.
/// </summary>
/// <param name="bus">The Secret Service calls.</param>
public sealed class SecretServiceStorage(ISecretServiceBus bus) : ISecretStorage
{
    private const string None = "/";
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private string? _session;

    /// <inheritdoc />
    public async Task<string?> LookupAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        (string[] unlocked, string[] locked) = await bus.SearchItemsAsync(attributes).WaitAsync(cancellationToken).ConfigureAwait(false);
        string? item = unlocked.FirstOrDefault();
        if (item is null && locked.Length > 0 && await UnlockAsync([locked[0]], cancellationToken).ConfigureAwait(false))
        {
            item = locked[0];
        }

        if (item is null)
        {
            return null;
        }

        string session = await SessionAsync().ConfigureAwait(false);
        byte[] secret = await bus.GetSecretAsync(item, session).WaitAsync(cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(secret);
    }

    /// <inheritdoc />
    public async Task<bool> StoreAsync(string label, IReadOnlyDictionary<string, string> attributes, string secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(secret);
        string collection = await bus.ReadAliasAsync("default").WaitAsync(cancellationToken).ConfigureAwait(false);
        if (collection == None || !await UnlockAsync([collection], cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        string session = await SessionAsync().ConfigureAwait(false);
        (string item, string prompt) = await bus.CreateItemAsync(collection, label, attributes, session, Encoding.UTF8.GetBytes(secret)).WaitAsync(cancellationToken).ConfigureAwait(false);
        return item != None || (prompt != None && await bus.PromptAsync(prompt).WaitAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task DeleteAsync(IReadOnlyDictionary<string, string> attributes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        (string[] unlocked, string[] locked) = await bus.SearchItemsAsync(attributes).WaitAsync(cancellationToken).ConfigureAwait(false);
        List<string> items = [.. unlocked];
        if (locked.Length > 0 && await UnlockAsync(locked, cancellationToken).ConfigureAwait(false))
        {
            items.AddRange(locked);
        }

        foreach (string item in items)
        {
            string prompt = await bus.DeleteAsync(item).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (prompt != None)
            {
                await bus.PromptAsync(prompt).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> UnlockAsync(string[] objects, CancellationToken cancellationToken)
    {
        (string[] unlocked, string prompt) = await bus.UnlockAsync(objects).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (unlocked.Length == objects.Length)
        {
            return true;
        }

        return prompt != None && await bus.PromptAsync(prompt).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> SessionAsync()
    {
        await _sessionGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return _session ??= await bus.OpenSessionAsync().ConfigureAwait(false);
        }
        finally
        {
            _sessionGate.Release();
        }
    }
}

/// <summary>The Secret Service calls on the session bus. Linux only; connects on first use.</summary>
public sealed class DBusSecretServiceBus : ISecretServiceBus, IDisposable
{
    private const string Service = "org.freedesktop.secrets";
    private const string ServicePath = "/org/freedesktop/secrets";
    private const string ServiceInterface = "org.freedesktop.Secret.Service";
    private const string ItemInterface = "org.freedesktop.Secret.Item";
    private const string CollectionInterface = "org.freedesktop.Secret.Collection";
    private const string PromptInterface = "org.freedesktop.Secret.Prompt";

    private readonly string _address;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Connection? _connection;

    private DBusSecretServiceBus(string address) => _address = address;

    /// <summary>The bus, when there is a session bus.</summary>
    /// <param name="address">The bus address; the session bus when null.</param>
    /// <returns>The bus, or null.</returns>
    public static DBusSecretServiceBus? Create(string? address = null) =>
        OperatingSystem.IsLinux() && (address ?? Address.Session) is string bus ? new DBusSecretServiceBus(bus) : null;

    /// <inheritdoc />
    public async Task<string> OpenSessionAsync()
    {
        Connection connection = await ConnectAsync().ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Service, path: ServicePath, @interface: ServiceInterface, member: "OpenSession", signature: "sv");
            writer.WriteString("plain");
            writer.WriteVariant((VariantValue)string.Empty);
            request = writer.CreateMessage();
        }

        return await connection.CallMethodAsync(request, static (Message message, object? _) =>
        {
            Reader reader = message.GetBodyReader();
            reader.ReadVariantValue();
            return reader.ReadObjectPathAsString();
        }, null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string> ReadAliasAsync(string alias)
    {
        Connection connection = await ConnectAsync().ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Service, path: ServicePath, @interface: ServiceInterface, member: "ReadAlias", signature: "s");
            writer.WriteString(alias);
            request = writer.CreateMessage();
        }

        return await connection.CallMethodAsync(request, static (Message message, object? _) => message.GetBodyReader().ReadObjectPathAsString(), null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(string[] Unlocked, string[] Locked)> SearchItemsAsync(IReadOnlyDictionary<string, string> attributes)
    {
        Connection connection = await ConnectAsync().ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Service, path: ServicePath, @interface: ServiceInterface, member: "SearchItems", signature: "a{ss}");
            WriteAttributes(writer, attributes);
            request = writer.CreateMessage();
        }

        return await connection.CallMethodAsync(request, static (Message message, object? _) =>
        {
            Reader reader = message.GetBodyReader();
            return (Paths(reader.ReadArrayOfObjectPath()), Paths(reader.ReadArrayOfObjectPath()));
        }, null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(string[] Unlocked, string Prompt)> UnlockAsync(string[] objects)
    {
        Connection connection = await ConnectAsync().ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Service, path: ServicePath, @interface: ServiceInterface, member: "Unlock", signature: "ao");
            writer.WriteArray(objects.Select(static path => new ObjectPath(path)).ToArray());
            request = writer.CreateMessage();
        }

        return await connection.CallMethodAsync(request, static (Message message, object? _) =>
        {
            Reader reader = message.GetBodyReader();
            return (Paths(reader.ReadArrayOfObjectPath()), reader.ReadObjectPathAsString());
        }, null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> PromptAsync(string prompt)
    {
        Connection connection = await ConnectAsync().ConfigureAwait(false);
        TaskCompletionSource<bool> completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable match = await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Path = prompt, Interface = PromptInterface, Member = "Completed" },
            static (Message message, object? _) => message.GetBodyReader().ReadBool(),
            (Exception? error, bool dismissed, object? _, object? _) => completed.TrySetResult(error is null && !dismissed),
            ObserverFlags.None,
            null,
            null,
            false).ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Service, path: prompt, @interface: PromptInterface, member: "Prompt", signature: "s");
            writer.WriteString(string.Empty);
            request = writer.CreateMessage();
        }

        await connection.CallMethodAsync(request).ConfigureAwait(false);
        return await completed.Task.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<byte[]> GetSecretAsync(string item, string session)
    {
        Connection connection = await ConnectAsync().ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Service, path: item, @interface: ItemInterface, member: "GetSecret", signature: "o");
            writer.WriteObjectPath(session);
            request = writer.CreateMessage();
        }

        return await connection.CallMethodAsync(request, static (Message message, object? _) =>
        {
            Reader reader = message.GetBodyReader();
            reader.AlignStruct();
            reader.ReadObjectPath();
            reader.ReadArrayOfByte();
            return reader.ReadArrayOfByte();
        }, null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(string Item, string Prompt)> CreateItemAsync(string collection, string label, IReadOnlyDictionary<string, string> attributes, string session, byte[] secret)
    {
        Connection connection = await ConnectAsync().ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Service, path: collection, @interface: CollectionInterface, member: "CreateItem", signature: "a{sv}(oayays)b");
            writer.WriteDictionary(new Dictionary<string, VariantValue>
            {
                ["org.freedesktop.Secret.Item.Label"] = label,
                ["org.freedesktop.Secret.Item.Attributes"] = new Dict<string, string>(attributes.ToDictionary()).AsVariantValue(),
            });
            writer.WriteStructureStart();
            writer.WriteObjectPath(session);
            writer.WriteArray(Array.Empty<byte>());
            writer.WriteArray(secret);
            writer.WriteString("text/plain; charset=utf8");
            writer.WriteBool(true);
            request = writer.CreateMessage();
        }

        return await connection.CallMethodAsync(request, static (Message message, object? _) =>
        {
            Reader reader = message.GetBodyReader();
            return (reader.ReadObjectPathAsString(), reader.ReadObjectPathAsString());
        }, null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string> DeleteAsync(string item)
    {
        Connection connection = await ConnectAsync().ConfigureAwait(false);
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Service, path: item, @interface: ItemInterface, member: "Delete", signature: string.Empty);
            request = writer.CreateMessage();
        }

        return await connection.CallMethodAsync(request, static (Message message, object? _) => message.GetBodyReader().ReadObjectPathAsString(), null).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _connection?.Dispose();
        _gate.Dispose();
    }

    private static string[] Paths(ObjectPath[] paths) => [.. paths.Select(static path => path.ToString())];

    private static void WriteAttributes(MessageWriter writer, IReadOnlyDictionary<string, string> attributes)
    {
        ArrayStart start = writer.WriteDictionaryStart();
        foreach ((string key, string value) in attributes)
        {
            writer.WriteDictionaryEntryStart();
            writer.WriteString(key);
            writer.WriteString(value);
        }

        writer.WriteDictionaryEnd(start);
    }

    private async Task<Connection> ConnectAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection is null)
            {
                Connection connection = new(_address);
                await connection.ConnectAsync().ConfigureAwait(false);
                _connection = connection;
            }

            return _connection;
        }
        finally
        {
            _gate.Release();
        }
    }
}
