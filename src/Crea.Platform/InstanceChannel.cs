using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Crea.Platform;

/// <summary>What a second start of Crea hands to the running one (liferea's GApplication activate and open).</summary>
/// <param name="WindowState">"shown", "hidden", or null to just show the window.</param>
/// <param name="Subscriptions">Addresses to subscribe to, as given.</param>
/// <param name="WorkingDirectory">The second start's working folder, for relative file names.</param>
public sealed record InstanceMessage(string? WindowState, IReadOnlyList<string> Subscriptions, string WorkingDirectory);

/// <summary>JSON for <see cref="InstanceMessage"/>.</summary>
[JsonSerializable(typeof(InstanceMessage))]
internal sealed partial class InstanceMessageJson : JsonSerializerContext;

/// <summary>
/// One Crea per user (liferea's unique GApplication): the first start listens on a local socket in
/// a folder only the user can open; later starts hand their command line to it and exit. A socket
/// left behind by a crash is noticed (nobody answers) and replaced.
/// </summary>
public sealed class InstanceChannel : IDisposable
{
    /// <summary>The longest message accepted.</summary>
    public const int MaxMessageBytes = 64 * 1024;

    private const string Acknowledgement = "ok";

    private readonly Socket _listener;
    private readonly string _path;
    private readonly CancellationTokenSource _stop = new();

    private InstanceChannel(Socket listener, string path, Func<InstanceMessage, Task> handler)
    {
        _listener = listener;
        _path = path;
        _ = AcceptLoopAsync(handler);
    }

    /// <summary>
    /// Where the socket lives: <c>$XDG_RUNTIME_DIR/crea/</c> on Linux when set (a user-only folder by
    /// the spec), else Crea's data folder (created user-only).
    /// </summary>
    /// <param name="os">The operating system.</param>
    /// <param name="dataDirectory">Crea's data folder.</param>
    /// <param name="environment">Reads environment variables.</param>
    /// <returns>The socket path.</returns>
    public static string PathFor(OperatingSystemKind os, string dataDirectory, Func<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        ArgumentNullException.ThrowIfNull(environment);
        if (os == OperatingSystemKind.Linux && environment("XDG_RUNTIME_DIR") is { Length: > 0 } runtime && Path.IsPathRooted(runtime))
        {
            return Path.Combine(runtime, "crea", "instance.sock");
        }

        return Path.Combine(dataDirectory, "instance.sock");
    }

    /// <summary>Hands a message to the running Crea.</summary>
    /// <param name="path">The socket path.</param>
    /// <param name="message">The message.</param>
    /// <param name="timeout">How long to wait for the running Crea to take it.</param>
    /// <returns>True when a running Crea took it; false when none is running.</returns>
    public static async Task<bool> TrySendAsync(string path, InstanceMessage message, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(message);
        if (!File.Exists(path))
        {
            return false;
        }

        using CancellationTokenSource cancel = new(timeout);
        using Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), cancel.Token).ConfigureAwait(false);
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(message, InstanceMessageJson.Default.InstanceMessage);
            await socket.SendAsync(body.Append((byte)'\n').ToArray(), SocketFlags.None, cancel.Token).ConfigureAwait(false);
            string answer = await ReadLineAsync(socket, cancel.Token).ConfigureAwait(false) ?? string.Empty;
            return answer == Acknowledgement;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Becomes the running Crea: listens for later starts. A socket file nobody answers on is a
    /// crash's leftover and is replaced.
    /// </summary>
    /// <param name="path">The socket path.</param>
    /// <param name="handler">Handles each message (any thread).</param>
    /// <returns>The channel, or null when another Crea started listening first.</returns>
    public static InstanceChannel? Listen(string path, Func<InstanceMessage, Task> handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(handler);
        string folder = Path.GetDirectoryName(path)!;
        if (!Directory.Exists(folder))
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(folder);
            }
            else
            {
                Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        if (File.Exists(path) && !Answers(path))
        {
            File.Delete(path);
        }

        Socket listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(8);
        }
        catch (SocketException)
        {
            listener.Dispose();
            return null;
        }

        return new InstanceChannel(listener, path, handler);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        _stop.Cancel();
        _listener.Dispose();
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
            // Another start may have replaced it already.
        }
        catch (UnauthorizedAccessException)
        {
        }

        _stop.Dispose();
    }

    private static bool Answers(string path)
    {
        using Socket probe = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            probe.Connect(new UnixDomainSocketEndPoint(path));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task<string?> ReadLineAsync(Socket socket, CancellationToken cancellationToken)
    {
        List<byte> line = [];
        byte[] buffer = new byte[4096];
        while (line.Count <= MaxMessageBytes)
        {
            int read = await socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return line.Count == 0 ? null : Encoding.UTF8.GetString([.. line]);
            }

            int newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
            line.AddRange(buffer.AsSpan(0, newline < 0 ? read : newline).ToArray());
            if (line.Count > MaxMessageBytes)
            {
                return null; // too long, even when it ends in this chunk
            }

            if (newline >= 0)
            {
                return Encoding.UTF8.GetString([.. line]);
            }
        }

        return null; // too long
    }

    private async Task AcceptLoopAsync(Func<InstanceMessage, Task> handler)
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            _ = ServeAsync(client, handler);
        }
    }

    private async Task ServeAsync(Socket client, Func<InstanceMessage, Task> handler)
    {
        using (client)
        {
            try
            {
                using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                cancel.CancelAfter(TimeSpan.FromSeconds(10));
                string? line = await ReadLineAsync(client, cancel.Token).ConfigureAwait(false);
                if (line is null || JsonSerializer.Deserialize(line, InstanceMessageJson.Default.InstanceMessage) is not InstanceMessage message)
                {
                    return;
                }

                // Handled before it is acknowledged, so a later start that got "ok" knows it was taken.
                await handler(message).ConfigureAwait(false);
                await client.SendAsync(Encoding.UTF8.GetBytes(Acknowledgement + "\n"), SocketFlags.None, cancel.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException or IOException or JsonException or ObjectDisposedException)
            {
                // A broken or hostile client is dropped.
            }
        }
    }
}
