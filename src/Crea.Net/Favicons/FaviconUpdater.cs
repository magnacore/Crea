using System.Text.RegularExpressions;
using Crea.Core.Model;
using Crea.Core.Text;
using Crea.Core.Threading;
using Crea.Parsing;

namespace Crea.Net.Favicons;

/// <summary>
/// Downloads favicons and blogrolls (liferea's subscription_icon.c and subscription_set_blogroll).
/// The candidate URLs are tried in order: an image is stored; an HTML page replaces the remaining
/// candidates with the icons it names and may name a blogroll. Afterwards the blogroll, new or
/// known, is downloaded into the metadata <c>blogrollData</c>. Requests carry no credentials or
/// cookies, only the proxy choice, and only http(s) URLs are fetched.
/// </summary>
public sealed partial class FaviconUpdater : IFaviconUpdater
{
    /// <summary>How many URLs are tried per favicon (liferea's ICON_DOWNLOAD_MAX_URLS).</summary>
    public const int MaxUrls = 10;

    private readonly UpdateQueue _queue;
    private readonly FaviconStore _store;
    private readonly IModelDispatcher _dispatcher;
    private readonly TimeProvider _time;

    /// <summary>Creates the updater.</summary>
    /// <param name="queue">The update queue.</param>
    /// <param name="store">The favicon cache.</param>
    /// <param name="dispatcher">Runs work on the model thread.</param>
    /// <param name="time">The clock.</param>
    public FaviconUpdater(UpdateQueue queue, FaviconStore store, IModelDispatcher dispatcher, TimeProvider time)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Raised on the model thread when a subscription's favicon was stored: reload its icon.</summary>
    public event EventHandler<Subscription>? IconChanged;

    /// <summary>Raised on the model thread when a subscription's blogroll was downloaded: save the subscription.</summary>
    public event EventHandler<Subscription>? BlogrollUpdated;

    /// <inheritdoc />
    public void Start(Subscription subscription) => _ = UpdateAsync(subscription);

    /// <summary>Downloads the favicon, then the blogroll. Starts on the model thread; never throws.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>Completes when both downloads are done.</returns>
    internal async Task UpdateAsync(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        subscription.UpdateState.LastFaviconPoll = _time.GetUtcNow();
        if (subscription.Node is not Node node)
        {
            return;
        }

        string nodeId = node.Id;
        Queue<string> urls = new(FaviconCandidates.GetUrls(subscription, node.BaseUrl));
        bool dontUseProxy = subscription.UpdateOptions.DontUseProxy;
        HashSet<string> done = new(StringComparer.Ordinal);
        string? blogroll = null;
        bool stored = false;
        try
        {
            while (done.Count < MaxUrls && urls.TryDequeue(out string? url))
            {
                // Pages may name icons already tried; liferea kept a list of them but never looked.
                if (!IsWebUrl(url) || !done.Add(url))
                {
                    continue;
                }

                UpdateResult result = await _queue.SubmitAsync(
                    node,
                    new UpdateRequest(url) { DontUseProxy = dontUseProxy },
                    UpdateFlags.PriorityHigh | UpdateFlags.NoFeed).ConfigureAwait(false);
                if (result.Data is not { Length: > 0 } data)
                {
                    continue;
                }

                if (IsImage(result))
                {
                    // liferea did not trust the content type, but wanted one.
                    if (result.ContentType is not null && _store.Save(nodeId, data))
                    {
                        stored = true;
                        break;
                    }
                }
                else
                {
                    string html = FeedText.Decode(data);
                    blogroll ??= FeedDiscovery.FindBlogroll(html, result.Source);
                    IReadOnlyList<string> named = FeedDiscovery.FindFavicons(html, result.Source);
                    if (named.Count > 0)
                    {
                        // The page's own list, best first, replaces the guesses.
                        urls = new Queue<string>(named);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (IOException)
        {
            // The cache is not writable; the blogroll is still worth fetching.
        }
        catch (UnauthorizedAccessException)
        {
        }

        Task blogrollUpdate = Task.CompletedTask;
        await _dispatcher.InvokeAsync(() =>
        {
            if (stored)
            {
                IconChanged?.Invoke(this, subscription);
            }

            if ((blogroll ?? subscription.Metadata.Get("blogroll")) is string known)
            {
                blogrollUpdate = UpdateBlogrollAsync(subscription, known);
            }
        }).ConfigureAwait(false);
        await blogrollUpdate.ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads a blogroll into the metadata (liferea's subscription_set_blogroll). Starts on the
    /// model thread. The subscription's options are not passed, so its credentials never reach the
    /// blogroll's site (liferea's GitHub #678).
    /// </summary>
    private async Task UpdateBlogrollAsync(Subscription subscription, string blogroll)
    {
        string url = UriText.BuildUrl(blogroll, subscription.Source);
        subscription.Metadata.Set("blogroll", url);
        if (!IsWebUrl(url))
        {
            return;
        }

        UpdateResult result;
        try
        {
            result = await _queue.SubmitAsync((object?)subscription.Node ?? subscription, new UpdateRequest(url), UpdateFlags.NoFeed).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (result.HttpStatus >= 400 || result.Data is null)
        {
            return;
        }

        string opml = FeedText.Decode(result.Data);
        await _dispatcher.InvokeAsync(() =>
        {
            subscription.Metadata.Set("blogrollData", opml);
            BlogrollUpdated?.Invoke(this, subscription);
        }).ConfigureAwait(false);
    }

    /// <summary>Whether a download is an image: by MIME type, else by the URL's extension (liferea's two regexes).</summary>
    /// <param name="result">The download.</param>
    /// <returns>Whether to treat it as an image.</returns>
    internal static bool IsImage(UpdateResult result) =>
        (result.ContentType is not null && ImageMimeType().IsMatch(result.ContentType)) || ImageExtension().IsMatch(result.Source);

    /// <summary>Whether a URL may be fetched for a favicon or blogroll: http(s) only, never files or commands a page could name.</summary>
    /// <param name="url">The URL.</param>
    /// <returns>Whether it is an http(s) URL.</returns>
    internal static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // liferea wrote "svg+xml" unescaped, so image/svg+xml never matched.
    [GeneratedRegex(@"^image/(png|gif|jpeg|svg\+xml)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ImageMimeType();

    [GeneratedRegex(@"\.(ico|png|gif|jpg|svg)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ImageExtension();
}
