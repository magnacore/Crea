using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Crea.Net.Resources;
using Crea.Platform;

namespace Crea.Net.Fetching;

/// <summary>
/// Reads a local feed file (liferea's update_load_file): <c>file://</c> URLs and absolute paths;
/// an "#anchor" is ignored. 200 with the content; 404 if missing; 403 if empty or unreadable.
/// </summary>
public static class FileFetcher
{
    /// <summary>Whether <paramref name="source"/> names a local file.</summary>
    /// <param name="source">The source.</param>
    /// <returns>True for file URLs and fully qualified paths.</returns>
    public static bool Handles(string source) =>
        source.StartsWith("file://", StringComparison.Ordinal) || source.StartsWith('/') || Path.IsPathFullyQualified(source);

    /// <summary>Reads the file.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The result.</returns>
    public static async Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
    {
        string path = request.Source;
        if (path.StartsWith("file://", StringComparison.Ordinal))
        {
            path = Uri.TryCreate(path, UriKind.Absolute, out Uri? uri) ? uri.LocalPath : path[7..];
        }

        int anchor = path.IndexOf('#', StringComparison.Ordinal);
        if (anchor >= 0)
        {
            path = path[..anchor];
        }

        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return new UpdateResult { Source = request.Source, HttpStatus = 404, UpdateError = NetText.Get("FileMissing", path) };
        }

        try
        {
            byte[] data = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return data.Length == 0
                ? new UpdateResult { Source = request.Source, HttpStatus = 403, UpdateError = NetText.Get("FileUnreadable", path) }
                : new UpdateResult { Source = request.Source, HttpStatus = 200, Data = data };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new UpdateResult { Source = request.Source, HttpStatus = 403, UpdateError = NetText.Get("FileUnreadable", path) };
        }
    }
}

/// <summary>
/// Runs a '|' command source through the system shell (liferea's update_exec_cmd): 200 when it
/// exits 0, 500 otherwise, 504 when it runs longer than the timeout, 404 when it cannot start,
/// 403 when commands are not allowed for the request.
/// </summary>
public static class CommandFetcher
{
    /// <summary>The default timeout (liferea's LIFEREA_FEED_CMD_TIMEOUT default).</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The timeout: <c>CREA_FEED_CMD_TIMEOUT</c> seconds if positive, otherwise 60 seconds.</summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <returns>The timeout.</returns>
    public static TimeSpan Timeout(Func<string, string?> environment) =>
        int.TryParse(environment("CREA_FEED_CMD_TIMEOUT"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : DefaultTimeout;

    /// <summary>Runs the command.</summary>
    /// <param name="request">The request; its source starts with '|'.</param>
    /// <param name="timeout">How long the command may run.</param>
    /// <param name="cancellationToken">Cancels (kills) the command.</param>
    /// <returns>The result.</returns>
    public static async Task<UpdateResult> FetchAsync(UpdateRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (!request.AllowCommands)
        {
            return new UpdateResult { Source = request.Source, HttpStatus = 403, UpdateError = NetText.Get("CommandRefused") };
        }

        string command = request.Source[1..];
        CommandResult outcome = await ShellCommand.RunAsync(command, null, timeout, cancellationToken).ConfigureAwait(false);
        if (!outcome.Started)
        {
            return new UpdateResult { Source = request.Source, HttpStatus = 404, UpdateError = NetText.Get("CommandNotStarted", command) };
        }

        return outcome.TimedOut
            ? new UpdateResult { Source = request.Source, HttpStatus = 504 }
            : new UpdateResult { Source = request.Source, HttpStatus = outcome.ExitCode == 0 ? 200 : 500, Data = outcome.Output };
    }
}

/// <summary>
/// Fetches a <c>gopher://host[:port]/&lt;type&gt;&lt;selector&gt;</c> resource (liferea's
/// gopher_process_request). The selector is sent as RFC 1436 asks (liferea prefixed an extra '/'),
/// a successful fetch is status 200 (liferea left 0, shown as "request was cancelled"), and a failed
/// connection ends the update with an error (liferea left the update hanging).
/// </summary>
public static class GopherFetcher
{
    private const int DefaultPort = 70;
    private const int MaxBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    /// <summary>How long a whole gopher exchange may take, so a silent server cannot hold an update forever.</summary>
    public static readonly TimeSpan ExchangeTimeout = TimeSpan.FromSeconds(120);

    /// <summary>Splits a gopher URL into host, port and selector.</summary>
    /// <param name="source">The gopher URL.</param>
    /// <returns>The parts, or null if the URL has no host.</returns>
    public static (string Host, int Port, string Selector)? Parse(string source)
    {
        string rest = source["gopher://".Length..];
        int slash = rest.IndexOf('/', StringComparison.Ordinal);
        string authority = slash < 0 ? rest : rest[..slash];
        string path = slash < 0 ? string.Empty : rest[(slash + 1)..];
        string selector = path.Length > 1 ? path[1..] : string.Empty; // the first character is the item type
        int colon = authority.LastIndexOf(':');
        string host = colon < 0 ? authority : authority[..colon];
        int port = colon < 0 || !int.TryParse(authority[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? DefaultPort : parsed;
        return host.Length == 0 ? null : (host, port, Uri.UnescapeDataString(selector));
    }

    /// <summary>Fetches the resource.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>The result.</returns>
    public static Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken) =>
        FetchAsync(request, ExchangeTimeout, cancellationToken);

    /// <summary>Fetches the resource, giving up after <paramref name="exchangeTimeout"/>.</summary>
    /// <param name="request">The request.</param>
    /// <param name="exchangeTimeout">How long connecting, sending and reading may take together.</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>The result.</returns>
    internal static async Task<UpdateResult> FetchAsync(UpdateRequest request, TimeSpan exchangeTimeout, CancellationToken cancellationToken)
    {
        if (Parse(request.Source) is not (string host, int port, string selector))
        {
            return new UpdateResult { Source = request.Source, UpdateError = NetText.Get("InvalidSourceUri") };
        }

        try
        {
            using TcpClient client = new();
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(ConnectTimeout < exchangeTimeout ? ConnectTimeout : exchangeTimeout);
            await client.ConnectAsync(host, port, limit.Token).ConfigureAwait(false);
            limit.CancelAfter(exchangeTimeout);
            NetworkStream stream = client.GetStream();
            await stream.WriteAsync(Encoding.UTF8.GetBytes(selector + "\r\n"), limit.Token).ConfigureAwait(false);

            using MemoryStream data = new();
            byte[] buffer = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0 && data.Length < MaxBytes)
            {
                data.Write(buffer, 0, read);
            }

            return data.Length == 0
                ? new UpdateResult { Source = request.Source, UpdateError = NetText.Get("GopherFailed", "empty response") }
                : new UpdateResult { Source = request.Source, HttpStatus = 200, Data = data.ToArray() };
        }
        catch (Exception exception) when (exception is SocketException or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new UpdateResult { Source = request.Source, UpdateError = NetText.Get("GopherFailed", exception.Message) };
        }
    }
}
