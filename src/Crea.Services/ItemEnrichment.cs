using System.Text.Json;
using System.Xml.Linq;
using System.Xml.XPath;
using Crea.Core.Markup;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Parsing;
using Crea.Services.Resources;

namespace Crea.Services;

/// <summary>
/// Fetches more about items after they arrived (liferea's subscription_enrich_item and comments.c):
/// the full article of an item for subscriptions with HTML5 extraction (metadata <c>richContent</c>),
/// and on demand an item's comment feed (metadata <c>commentFeedJson</c>). Requests go through the
/// update queue without being counted as feed updates; results are stored on the model thread.
/// </summary>
public sealed class ItemEnrichment
{
    private readonly FeedList _feedList;
    private readonly UpdateQueue _queue;
    private readonly FeedParser _parser;
    private readonly ItemState _itemState;
    private readonly IModelDispatcher _dispatcher;

    /// <summary>Creates the service.</summary>
    /// <param name="feedList">Finds the node an item belongs to; its removal cancels the item's requests.</param>
    /// <param name="queue">The update queue.</param>
    /// <param name="parser">Parses comment feeds.</param>
    /// <param name="itemState">Loads and stores items.</param>
    /// <param name="dispatcher">Runs work on the model thread.</param>
    public ItemEnrichment(FeedList feedList, UpdateQueue queue, FeedParser parser, ItemState itemState, IModelDispatcher dispatcher)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _parser = parser ?? throw new ArgumentNullException(nameof(parser));
        _itemState = itemState ?? throw new ArgumentNullException(nameof(itemState));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    /// <summary>
    /// Fetches an item's article into <c>richContent</c>, once (liferea's subscription_enrich_item):
    /// the page's body for web links, the text in a <c>pre</c> block for gopher links. The feed's
    /// download options (credentials, proxy) are used. Model thread.
    /// </summary>
    /// <param name="subscription">The item's subscription.</param>
    /// <param name="item">The item.</param>
    /// <returns>Completes when the article is stored or the fetch failed.</returns>
    public async Task EnrichAsync(Subscription subscription, Item item)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(item);
        if (item.Link is not string link || item.Metadata.Get("richContent") is not null || !IsFetchable(link))
        {
            return;
        }

        // liferea tested strstr ("gopher://", link), the wrong way round, so gopher items never got their text.
        bool gopher = link.StartsWith("gopher://", StringComparison.Ordinal);
        UpdateRequest request = new(link)
        {
            Username = subscription.UpdateOptions.Username,
            Password = subscription.UpdateOptions.Password,
            DontUseProxy = subscription.UpdateOptions.DontUseProxy,
        };
        UpdateResult result;
        try
        {
            result = await _queue.SubmitAsync((object?)subscription.Node ?? subscription, request, UpdateFlags.NoFeed).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (result.Data is not { Length: > 0 } data || result.HttpStatus >= 400)
        {
            return;
        }

        string? content = gopher ? TextArticle(data) : HtmlArticle(data, result.Source);
        if (content is null)
        {
            return;
        }

        long itemId = item.Id;
        await _dispatcher.InvokeAsync(() =>
        {
            if (_itemState.Load(itemId) is Item stored)
            {
                stored.Metadata.Set("richContent", content);
                _itemState.Save(stored);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Fetches an item's comment feed once (liferea's comments_refresh): marks it as fetching, then
    /// stores the comments, or an error, as JSON in <c>commentFeedJson</c>. Model thread.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>Completes when the comments are stored.</returns>
    public async Task RefreshCommentsAsync(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Metadata.Get("commentFeedJson") is not null || item.Metadata.Get("commentFeedUri") is not string url)
        {
            return;
        }

        item.Metadata.Set("commentFeedJson", CommentsJson.Fetching());
        _itemState.Save(item);
        if (!IsFetchable(url))
        {
            await StoreCommentsAsync(item.Id, CommentsJson.Error(ServicesText.Get("UnsupportedAddress", url))).ConfigureAwait(false);
            return;
        }

        UpdateResult result;
        try
        {
            object owner = (object?)_feedList.Find(item.NodeId) ?? item;
            result = await _queue.SubmitAsync(owner, new UpdateRequest(url), UpdateFlags.PriorityHigh | UpdateFlags.NoFeed).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        string? error = null;
        string? json = null;
        if (result.HttpStatus != 304 && result.Data is not null)
        {
            FeedParseResult parse = _parser.Parse(new FeedParseRequest(FeedText.Decode(result.Data), result.Source, new MetadataList()));
            if (parse.Success && parse.DiscoveredFeedUrl is null)
            {
                json = CommentsJson.Items(parse.Items);
            }
            else
            {
                error = string.Join(" ", parse.Errors);
            }
        }

        if (error is null && (result.HttpStatus < 200 || result.HttpStatus >= 400))
        {
            error = Net.Fetching.HttpStatusText.Describe(result.HttpStatus);
        }

        if (error is not null)
        {
            json = CommentsJson.Error(error);
        }

        if (json is not null)
        {
            await StoreCommentsAsync(item.Id, json).ConfigureAwait(false);
        }
    }

    /// <summary>The body of an HTML page as XHTML, with AMP images made plain images (liferea's html5 enrich callback).</summary>
    /// <param name="data">The page.</param>
    /// <param name="baseUrl">The page's URL.</param>
    /// <returns>The article.</returns>
    internal static string HtmlArticle(byte[] data, string baseUrl)
    {
        XDocument document = HtmlDocumentParser.Parse(FeedText.Decode(data));
        XElement? body = document.XPathSelectElement("/html/body") ?? document.Root;
        string article = body is null ? "<div></div>" : Xhtml.Extract(body, XhtmlMode.Xhtml, baseUrl);
        return article.Replace("<amp-img", "<img", StringComparison.Ordinal);
    }

    /// <summary>A text document in a <c>pre</c> block. liferea inserted the text unescaped, so it could carry markup.</summary>
    /// <param name="data">The text.</param>
    /// <returns>The block.</returns>
    internal static string TextArticle(byte[] data) => "<pre>" + Xhtml.Escape(FeedText.Decode(data)) + "</pre>";

    /// <summary>Only web and gopher addresses are fetched for items; never files or commands named by a feed.</summary>
    /// <param name="url">The address.</param>
    /// <returns>Whether it may be fetched.</returns>
    internal static bool IsFetchable(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" or "gopher";

    private Task StoreCommentsAsync(long itemId, string json) => _dispatcher.InvokeAsync(() =>
    {
        if (_itemState.Load(itemId) is Item stored)
        {
            stored.Metadata.Set("commentFeedJson", json);
            _itemState.Save(stored);
        }
    });
}

/// <summary>The JSON liferea's item view reads from <c>commentFeedJson</c> (comments_to_json).</summary>
internal static class CommentsJson
{
    /// <summary>The marker stored while comments are fetched.</summary>
    /// <returns>The JSON.</returns>
    public static string Fetching() => Write(writer => writer.WriteString("status", "fetching"), []);

    /// <summary>An error instead of comments. liferea pasted the message into the JSON unescaped.</summary>
    /// <param name="message">The error.</param>
    /// <returns>The JSON.</returns>
    public static string Error(string message) => Write(writer =>
    {
        writer.WriteString("status", "error");
        writer.WriteString("error", message);
    }, []);

    /// <summary>The comments: title, source, time (Unix seconds) and description of each.</summary>
    /// <param name="items">The comment items.</param>
    /// <returns>The JSON.</returns>
    public static string Items(IReadOnlyList<Item> items) => Write(writer => writer.WriteString("status", "ok"), items);

    private static string Write(Action<Utf8JsonWriter> status, IReadOnlyList<Item> items)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("items");
            foreach (Item item in items)
            {
                writer.WriteStartObject();
                writer.WriteString("title", item.Title);
                writer.WriteString("source", item.Link);
                writer.WriteNumber("time", item.Time?.ToUnixTimeSeconds() ?? 0);
                writer.WriteString("description", item.Description);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            status(writer);
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}
