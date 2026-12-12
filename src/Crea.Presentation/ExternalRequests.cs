using Crea.Core.Model;
using Crea.Platform;
using Crea.Presentation.Dialogs;

namespace Crea.Presentation;

/// <summary>
/// Addresses handed to Crea from outside: the command line, a second start, the feed reader
/// D-Bus interface (liferea's on_app_open and dbus Subscribe).
/// </summary>
public static class ExternalAddress
{
    /// <summary>
    /// The address to subscribe to, or null to refuse it. Web addresses are taken (a <c>feed:</c>
    /// prefix dropped, and the <c>feed:///https:/</c> form GLib made of it repaired); local files
    /// only from the command line, as full paths. liferea took anything, so a page could start
    /// <c>feed:|command</c> through the desktop's handler and run it.
    /// </summary>
    /// <param name="argument">The argument as given.</param>
    /// <param name="workingDirectory">The folder relative file names are in.</param>
    /// <param name="allowFiles">Whether a local file may be subscribed to (the user's own command line).</param>
    /// <param name="fileExists">Whether a file exists.</param>
    /// <returns>The address, or null.</returns>
    public static string? Accept(string argument, string workingDirectory, bool allowFiles, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(argument);
        ArgumentNullException.ThrowIfNull(fileExists);
        string text = argument.Trim();

        // liferea bug #1359: an empty argument became the working folder and was subscribed to.
        if (text.Length == 0)
        {
            return null;
        }

        foreach (string scheme in (string[])["https", "http"])
        {
            string mangled = $"feed:///{scheme}:/";
            if (text.StartsWith(mangled, StringComparison.Ordinal))
            {
                text = $"{scheme}://{text[mangled.Length..]}";
            }
        }

        string? source = new Subscription(text).Source;
        if (SubscriptionSource.IsSafeFromPage(source))
        {
            return source;
        }

        if (!allowFiles || text.StartsWith('|'))
        {
            return null;
        }

        string? path = text.StartsWith("file://", StringComparison.Ordinal)
            ? Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) ? uri.LocalPath : null
            : Uri.TryCreate(text, UriKind.Absolute, out Uri? other) && !other.IsFile ? null : Path.GetFullPath(text, workingDirectory);
        return path is not null && fileExists(path) ? path : null;
    }
}

/// <summary>The feed reader D-Bus methods, run on the model thread against the window's model.</summary>
/// <param name="main">The main window's model.</param>
public sealed class FeedReaderCommands(MainViewModel main) : IFeedReaderCommands
{
    /// <inheritdoc />
    public Task<bool> SetOnlineAsync(bool online) => main.OnModelThreadAsync(() =>
    {
        main.Runtime.Network.SetOnline(online);
        return Task.FromResult(true);
    });

    /// <inheritdoc />
    public Task<bool> SubscribeAsync(string url) => main.OnModelThreadAsync(async () =>
    {
        main.ShowWindow();
        return await main.SubscribeFromOutsideAsync(url, string.Empty, allowFiles: false).ConfigureAwait(true);
    });

    /// <inheritdoc />
    public Task<int> UnreadItemsAsync() => main.OnModelThreadAsync(() => Task.FromResult(main.Runtime.FeedList.UnreadCount));

    /// <inheritdoc />
    public Task<int> NewItemsAsync() => main.OnModelThreadAsync(() => Task.FromResult(main.Runtime.FeedList.NewItemCount));

    /// <inheritdoc />
    public Task<bool> RefreshAsync() => main.OnModelThreadAsync(() =>
    {
        main.Runtime.Updates.Update(main.Runtime.FeedList.Root, Crea.Net.UpdateFlags.None);
        return Task.FromResult(true);
    });
}
