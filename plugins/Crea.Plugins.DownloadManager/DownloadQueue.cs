using System.Net;
using Crea.Plugins.DownloadManager.Resources;

namespace Crea.Plugins.DownloadManager;

/// <summary>Where a download is.</summary>
public enum DownloadState
{
    /// <summary>Waiting for a free slot (liferea's "Pending").</summary>
    Pending,

    /// <summary>Downloading.</summary>
    Running,

    /// <summary>Saved.</summary>
    Finished,

    /// <summary>Failed.</summary>
    Failed,
}

/// <summary>One download.</summary>
/// <param name="url">The address.</param>
/// <param name="fileName">Where it is saved, or null when the address names no file.</param>
public sealed class Download(string url, string? fileName)
{
    /// <summary>The address.</summary>
    public string Url { get; } = url;

    /// <summary>Where it is saved, or null when the address names no file.</summary>
    public string? FileName { get; internal set; } = fileName;

    /// <summary>The state.</summary>
    public DownloadState State { get; internal set; } = DownloadState.Pending;

    /// <summary>How much is done (0 to 1), or null when the size is unknown.</summary>
    public double? Fraction { get; internal set; }

    /// <summary>Why it failed, or null.</summary>
    public string? Error { get; internal set; }

    /// <summary>Whether it is over (saved or failed).</summary>
    public bool IsOver => State is DownloadState.Finished or DownloadState.Failed;
}

/// <summary>
/// liferea's download manager without its window: up to three downloads at once into a folder,
/// each under the file name its address ends in, numbered (<c>name_1.ext</c>) when that exists.
/// Only web addresses are fetched, and names are cleaned so nothing is written outside the folder.
/// Progress is reported through <see cref="Changed"/> on the poster's thread.
/// </summary>
public sealed class DownloadQueue : IDisposable
{
    /// <summary>How many downloads run at once (liferea's max_concurrent_downloads).</summary>
    public const int MaxConcurrent = 3;

    /// <summary>Characters no file name gets, on any system, so a name is the same everywhere.</summary>
    private const string InvalidNameCharacters = "<>:\"/\\|?*";

    private readonly HttpClient _http;
    private readonly Func<string> _folder;
    private readonly Action<Action> _post;
    private readonly SemaphoreSlim _slots = new(MaxConcurrent, MaxConcurrent);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Download> _downloads = [];
    private readonly List<Task> _running = [];

    /// <summary>Creates the queue.</summary>
    /// <param name="handler">The HTTP handler (tests pass a fake); the queue owns it.</param>
    /// <param name="folder">The download folder, read for each new download.</param>
    /// <param name="post">Runs progress updates on the UI thread.</param>
    public DownloadQueue(HttpMessageHandler handler, Func<string> folder, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _http = new HttpClient(handler, disposeHandler: true);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Crea");
        _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        _post = post ?? throw new ArgumentNullException(nameof(post));
    }

    /// <summary>Raised on the UI thread when a download was added or changed.</summary>
    public event EventHandler<Download>? Changed;

    /// <summary>The downloads, oldest first.</summary>
    public IReadOnlyList<Download> Downloads => _downloads;

    /// <summary>
    /// The file a download of <paramref name="url"/> goes to (liferea's safe_filename): the last
    /// part of the address's path, decoded and stripped of anything that could leave the folder,
    /// numbered when taken.
    /// </summary>
    /// <param name="folder">The download folder.</param>
    /// <param name="url">The address.</param>
    /// <param name="exists">Whether a file exists.</param>
    /// <returns>The path, or null when the address names no file or is not a web address.</returns>
    public static string? SafeFileName(string folder, string url, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(exists);
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        string name = Uri.UnescapeDataString(uri.AbsolutePath);
        name = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        name = string.Concat(name.Select(static character => InvalidNameCharacters.Contains(character) || char.IsControl(character) ? '_' : character)).Trim().TrimEnd('.');
        if (name.Length == 0 || name.All(static character => character == '.'))
        {
            return null;
        }

        string path = Path.Combine(folder, name);
        string stem = Path.GetFileNameWithoutExtension(name);
        string extension = Path.GetExtension(name);
        for (int counter = 1; exists(path); counter++)
        {
            path = Path.Combine(folder, $"{stem}_{counter}{extension}");
        }

        return path;
    }

    /// <summary>Starts downloading an address (liferea's do_download).</summary>
    /// <param name="url">The address.</param>
    /// <returns>The download.</returns>
    public Download Start(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        Download download = new(url, SafeFileName(_folder(), url, File.Exists));
        _downloads.Add(download);
        Changed?.Invoke(this, download);
        lock (_running)
        {
            _running.RemoveAll(static task => task.IsCompleted);
            _running.Add(Task.Run(() => RunAsync(download)));
        }

        return download;
    }

    /// <summary>Removes the downloads that are over (liferea's Clear).</summary>
    public void Clear() => _downloads.RemoveAll(static download => download.IsOver);

    /// <summary>Completes when every download started so far is over (tests).</summary>
    /// <returns>The task.</returns>
    public Task WhenIdleAsync()
    {
        lock (_running)
        {
            return Task.WhenAll([.. _running]);
        }
    }

    /// <summary>Stops every download (liferea left its threads running).</summary>
    public void Dispose()
    {
        _stop.Cancel();
        _http.Dispose();
        _slots.Dispose();
        _stop.Dispose();
    }

    private async Task RunAsync(Download download)
    {
        if (download.FileName is null)
        {
            Report(download, DownloadState.Failed, null, DownloadManagerText.Get("NoFile"));
            return;
        }

        try
        {
            await _slots.WaitAsync(_stop.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }

        string? created = null; // the file this download created, until it is complete
        try
        {
            Report(download, DownloadState.Running, 0, null);
            using HttpResponseMessage response = await _http.GetAsync(download.Url, HttpCompletionOption.ResponseHeadersRead, _stop.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                Report(download, DownloadState.Failed, null, $"HTTP {(int)response.StatusCode}");
                return;
            }

            long? total = response.Content.Headers.ContentLength;
            await using Stream body = await response.Content.ReadAsStreamAsync(_stop.Token).ConfigureAwait(false);
            await using FileStream file = Create(download);
            created = file.Name;
            byte[] buffer = new byte[64 * 1024];
            long done = 0;
            int read;
            while ((read = await body.ReadAsync(buffer, _stop.Token).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), _stop.Token).ConfigureAwait(false);
                done += read;
                if (total is > 0)
                {
                    Report(download, DownloadState.Running, (double)done / total.Value, null);
                }
            }

            await file.FlushAsync(_stop.Token).ConfigureAwait(false);
            created = null;
            Report(download, DownloadState.Finished, 1, null);
        }
        catch (OperationCanceledException)
        {
            // Crea quits or the plugin was disabled.
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            Report(download, DownloadState.Failed, null, exception.Message);
        }
        finally
        {
            DeletePartial(created);
            try
            {
                _slots.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    /// <summary>Removes what a failed or stopped download wrote: only a file it created itself.</summary>
    private static void DeletePartial(string? created)
    {
        if (created is null)
        {
            return;
        }

        try
        {
            File.Delete(created);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left behind; the user can remove it.
        }
    }

    /// <summary>Creates the file without ever overwriting one; a name taken meanwhile gets the next number.</summary>
    private static FileStream Create(Download download)
    {
        while (true)
        {
            try
            {
                return new FileStream(download.FileName!, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (File.Exists(download.FileName!))
            {
                download.FileName = SafeFileName(Path.GetDirectoryName(download.FileName!)!, download.Url, File.Exists)!;
            }
        }
    }

    private void Report(Download download, DownloadState state, double? fraction, string? error) => _post(() =>
    {
        download.State = state;
        download.Fraction = fraction;
        download.Error = error;
        Changed?.Invoke(this, download);
    });
}
