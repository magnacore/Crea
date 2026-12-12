using System.Text;
using Tmds.DBus.Protocol;

namespace Crea.Platform;

/// <summary>What the feed reader D-Bus interface asks Crea to do (liferea's dbus.c methods). Implementations run on the model thread.</summary>
public interface IFeedReaderCommands
{
    /// <summary>Goes online or offline.</summary>
    /// <param name="online">The new state.</param>
    /// <returns>True.</returns>
    Task<bool> SetOnlineAsync(bool online);

    /// <summary>Shows the window and subscribes to an address.</summary>
    /// <param name="url">The address.</param>
    /// <returns>Whether the address was taken.</returns>
    Task<bool> SubscribeAsync(string url);

    /// <summary>The number of unread items.</summary>
    /// <returns>The count.</returns>
    Task<int> UnreadItemsAsync();

    /// <summary>The number of new items.</summary>
    /// <returns>The count.</returns>
    Task<int> NewItemsAsync();

    /// <summary>Updates every subscription whose interval allows it.</summary>
    /// <returns>True.</returns>
    Task<bool> RefreshAsync();
}

/// <summary>A reply of the feed reader interface: a boolean, an integer, or an error.</summary>
/// <param name="Signature">"b", "i", or null for an error.</param>
/// <param name="Value">The value.</param>
/// <param name="Error">The D-Bus error name, or null.</param>
public sealed record FeedReaderReply(string? Signature, object? Value, string? Error);

/// <summary>
/// liferea's <c>org.gnome.feed.Reader</c> interface on the session bus (dbus.c): Ping, SetOnline,
/// Subscribe, GetUnreadItems, GetNewItems and Refresh at <c>/org/gnome/feed/Reader</c>. The name is
/// taken only when free and given up to a later reader that asks (liferea's ALLOW_REPLACEMENT).
/// Linux only.
/// </summary>
public sealed class FeedReaderBus : IDisposable
{
    /// <summary>The bus name.</summary>
    public const string ServiceName = "org.gnome.feed.Reader";

    /// <summary>The object path.</summary>
    public const string ObjectPath = "/org/gnome/feed/Reader";

    /// <summary>The interface.</summary>
    public const string Interface = "org.gnome.feed.Reader";

    /// <summary>The interface's introspection (liferea's).</summary>
    public const string IntrospectionXml = """
        <interface name="org.gnome.feed.Reader">
          <method name="Ping"><arg name="result" type="b" direction="out"/></method>
          <method name="SetOnline"><arg name="online" type="b" direction="in"/><arg name="result" type="b" direction="out"/></method>
          <method name="Subscribe"><arg name="url" type="s" direction="in"/><arg name="result" type="b" direction="out"/></method>
          <method name="GetUnreadItems"><arg name="result" type="i" direction="out"/></method>
          <method name="GetNewItems"><arg name="result" type="i" direction="out"/></method>
          <method name="Refresh"><arg name="result" type="b" direction="out"/></method>
        </interface>
        """;

    private const uint AllowReplacement = 1;
    private const uint DoNotQueue = 4;
    private const uint PrimaryOwner = 1;
    private const uint AlreadyOwner = 4;

    private readonly Connection _connection;

    private FeedReaderBus(Connection connection) => _connection = connection;

    /// <summary>
    /// Runs one method (liferea's handle_method_call): the member and its arguments in, the reply
    /// out. Unknown members or arguments of the wrong type give <c>UnknownMethod</c> (liferea only
    /// logged them and never answered).
    /// </summary>
    /// <param name="commands">What the methods do.</param>
    /// <param name="member">The method.</param>
    /// <param name="signature">The arguments' signature.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The reply.</returns>
    public static async Task<FeedReaderReply> InvokeAsync(IFeedReaderCommands commands, string member, string signature, IReadOnlyList<object> arguments)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(arguments);
        return (member, signature) switch
        {
            ("Ping", "") => new FeedReaderReply("b", true, null),
            ("SetOnline", "b") when arguments is [bool online] => new FeedReaderReply("b", await commands.SetOnlineAsync(online).ConfigureAwait(false), null),
            ("Subscribe", "s") when arguments is [string url] => new FeedReaderReply("b", await commands.SubscribeAsync(url).ConfigureAwait(false), null),
            ("GetUnreadItems", "") => new FeedReaderReply("i", await commands.UnreadItemsAsync().ConfigureAwait(false), null),
            ("GetNewItems", "") => new FeedReaderReply("i", await commands.NewItemsAsync().ConfigureAwait(false), null),
            ("Refresh", "") => new FeedReaderReply("b", await commands.RefreshAsync().ConfigureAwait(false), null),
            _ => new FeedReaderReply(null, null, "org.freedesktop.DBus.Error.UnknownMethod"),
        };
    }

    /// <summary>Offers the interface on the session bus, if there is one and no other feed reader holds the name.</summary>
    /// <param name="commands">What the methods do.</param>
    /// <param name="address">The bus address; the session bus when null.</param>
    /// <returns>The running service, or null.</returns>
    public static async Task<FeedReaderBus?> StartAsync(IFeedReaderCommands commands, string? address = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if ((address ?? Address.Session) is not string busAddress)
        {
            return null;
        }

        Connection connection = new(busAddress);
        try
        {
            await connection.ConnectAsync().ConfigureAwait(false);
            connection.AddMethodHandler(new Handler(commands));
            uint result = await RequestNameAsync(connection).ConfigureAwait(false);
            if (result is PrimaryOwner or AlreadyOwner)
            {
                return new FeedReaderBus(connection);
            }
        }
        catch (Exception exception) when (exception is DBusException or ConnectException or DisconnectedException or InvalidOperationException or ProtocolException or TimeoutException)
        {
            // No session bus: Crea works without the interface.
        }

        connection.Dispose();
        return null;
    }

    /// <inheritdoc />
    public void Dispose() => _connection.Dispose();

    private static Task<uint> RequestNameAsync(Connection connection)
    {
        MessageBuffer request;
        using (MessageWriter writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(destination: Connection.DBusServiceName, path: Connection.DBusObjectPath, @interface: Connection.DBusInterface, member: "RequestName", signature: "su");
            writer.WriteString(ServiceName);
            writer.WriteUInt32(AllowReplacement | DoNotQueue);
            request = writer.CreateMessage();
        }

        return connection.CallMethodAsync(request, static (Message message, object? _) => message.GetBodyReader().ReadUInt32(), null);
    }

    /// <summary>The wire half: reads the arguments, runs the method, writes the reply.</summary>
    private sealed class Handler(IFeedReaderCommands commands) : IMethodHandler
    {
        private static readonly ReadOnlyMemory<byte> Introspection = Encoding.UTF8.GetBytes(IntrospectionXml);

        public string Path => ObjectPath;

        public bool RunMethodHandlerSynchronously(Message message) => false;

        public async ValueTask HandleMethodAsync(MethodContext context)
        {
            if (context.IsDBusIntrospectRequest)
            {
                context.ReplyIntrospectXml([Introspection]);
                return;
            }

            Message request = context.Request;
            string member = request.MemberAsString ?? string.Empty;
            string signature = request.SignatureAsString ?? string.Empty;
            List<object> arguments = [];
            if (request.InterfaceAsString is not (Interface or null))
            {
                context.ReplyError("org.freedesktop.DBus.Error.UnknownInterface", request.InterfaceAsString);
                return;
            }

            Reader reader = request.GetBodyReader();
            if (signature == "b")
            {
                arguments.Add(reader.ReadBool());
            }
            else if (signature == "s")
            {
                arguments.Add(reader.ReadString());
            }

            FeedReaderReply reply = await InvokeAsync(commands, member, signature, arguments).ConfigureAwait(false);
            if (context.NoReplyExpected)
            {
                return;
            }

            if (reply.Error is string error)
            {
                context.ReplyError(error, $"No method {member} with arguments \"{signature}\"");
                return;
            }

            using MessageWriter writer = context.CreateReplyWriter(reply.Signature!);
            if (reply.Value is bool value)
            {
                writer.WriteBool(value);
            }
            else
            {
                writer.WriteInt32((int)reply.Value!);
            }

            context.Reply(writer.CreateMessage());
        }
    }
}
