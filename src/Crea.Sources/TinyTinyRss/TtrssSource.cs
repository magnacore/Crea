using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Crea.Core.Model;
using Crea.Net;
using Crea.Parsing;
using Crea.Services.Sources;
using Crea.Sources.Resources;

namespace Crea.Sources.TinyTinyRss;

/// <summary>"Tiny Tiny RSS" (liferea's fl_ttrss): an account on a TinyTinyRSS server, through its JSON API.</summary>
public sealed class TtrssSourceType : NodeSourceType
{
    /// <summary>liferea's type id.</summary>
    public const string TypeId = "fl_ttrss";

    /// <summary>The subscription metadata holding a feed's id on the server.</summary>
    public const string FeedIdKey = "ttrss-feed-id";

    /// <summary>Registers <see cref="FeedIdKey"/>, so the stored feed ids load (liferea's source_new did this).</summary>
    static TtrssSourceType() => MetadataRegistry.Default.Register(FeedIdKey, MetadataType.Text);

    /// <inheritdoc />
    public override string Id => TypeId;

    /// <inheritdoc />
    public override string Name => SourcesText.Get("TtrssName");

    /// <inheritdoc />
    public override string? AddInfo => SourcesText.Get("TtrssAddInfo");

    /// <inheritdoc />
    public override NodeSourceCapabilities Capabilities =>
        NodeSourceCapabilities.DynamicCreation | NodeSourceCapabilities.CanLogin | NodeSourceCapabilities.ItemStateSync
        | NodeSourceCapabilities.WritableFeedList | NodeSourceCapabilities.AddFeed | NodeSourceCapabilities.ConvertToLocal;

    /// <inheritdoc />
    public override NodeSource Create(Node root, NodeSources sources) => new TtrssSource(this, root, sources);
}

/// <summary>
/// One TinyTinyRSS account (liferea's ttrss_source*.c): logs in for a session id, mirrors the
/// server's categories and feeds (getFeedTree, then getFeeds), fetches each feed's headlines with
/// their read and starred state, and sends the user's read, star, subscribe and unsubscribe
/// changes. JSON is written by System.Text.Json (liferea printed it unescaped); an expired session
/// logs in again (liferea never did).
/// </summary>
public sealed class TtrssSource : RemoteSource
{
    /// <summary>How many headlines the API returns at most.</summary>
    public const int MaxHeadlines = 200;

    private readonly Dictionary<(int Field, int Mode), List<string>> _pendingArticles = [];
    private bool _flushScheduled;
    private bool _reloadWanted;

    /// <summary>Creates the instance.</summary>
    /// <param name="type">The type.</param>
    /// <param name="root">The root.</param>
    /// <param name="sources">The node source manager.</param>
    public TtrssSource(NodeSourceType type, Node root, NodeSources sources)
        : base(type, root, sources)
    {
        SourceSubscriptionType = new FeedTreeType(this);
        FeedSubscriptionType = new HeadlinesType(this);
    }

    /// <inheritdoc />
    public override ISubscriptionType SourceSubscriptionType { get; }

    /// <inheritdoc />
    public override ISubscriptionType FeedSubscriptionType { get; }

    /// <summary>The API address: the server address the user gave with <c>api/</c> appended (liferea doubled a trailing slash).</summary>
    public string ApiUrl => (Subscription?.OriginalSource ?? Subscription?.Source ?? string.Empty).TrimEnd('/') + "/api/";

    /// <summary>Logs in (liferea's ttrss_source_login): a session id makes the source active and updates its feed list.</summary>
    /// <param name="flags">The flags of the update that needed the login; a user's update asks for credentials on failure.</param>
    protected override void Login(UpdateFlags flags)
    {
        UpdateOptions? options = Subscription?.UpdateOptions;
        Send(Api("login", writer =>
        {
            writer.WriteString("user", options?.Username ?? string.Empty);
            writer.WriteString("password", options?.Password ?? string.Empty);
        }), flags, result =>
        {
            if (result.HttpStatus != 200 || result.Data is null)
            {
                LoginFailed(SourcesText.Get("TtrssLoginHttpError", result.HttpStatus), flags);
                return;
            }

            if (Json.Parse(result.Data) is not JsonElement response)
            {
                LoginFailed(SourcesText.Get("TtrssLoginInvalidJson"), flags);
                return;
            }

            JsonElement content = response.Member("content") ?? default;
            if (content.String("error") is string error)
            {
                LoginFailed(error, flags);
            }
            else if (content.String("session_id") is string session)
            {
                SetAuthToken(session);
                if (Subscription is Subscription subscription)
                {
                    subscription.UpdateError = null;
                    SetActive();
                    Update(subscription, flags);
                }
            }
            else
            {
                LoginFailed(SourcesText.Get("TtrssNoSession"), flags);
            }
        });
    }

    /// <summary>Subscribes on the server, in the selected category (liferea's ttrss_source_add_subscription); the feed appears with the next list update.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>Null: the server adds the feed.</returns>
    protected override Node? AddSubscription(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        long category = CategoryOf(Sources.FeedList.Selected);
        Send(Api("subscribeToFeed", writer =>
        {
            writer.WriteString("feed_url", subscription.Source);
            writer.WriteNumber("category_id", category);
            if (subscription.UpdateOptions.Username is string login)
            {
                writer.WriteString("login", login);
                writer.WriteString("password", subscription.UpdateOptions.Password ?? string.Empty);
            }
        }), UpdateFlags.PriorityHigh, result =>
        {
            if (Check(result, SourcesText.Get("TtrssSubscribeFailed")) is not JsonElement content)
            {
                return;
            }

            // 1 subscribed, 0 already subscribed (liferea reported the latter as a failure).
            if (content.Member("status")?.Long("code") is 0 or 1)
            {
                ReloadFeedList();
            }
            else
            {
                ShowError(SourcesText.Get("TtrssSubscribeFailed"));
            }
        });
        return null;
    }

    /// <summary>Unsubscribes on the server (liferea's ttrss_source_remove_node); a folder's feeds all go (liferea crashed).</summary>
    /// <param name="node">The node.</param>
    /// <returns>True: the source handles it.</returns>
    protected override bool RemoveNode(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        IEnumerable<Node> feeds = node.Subscription is not null ? [node] : Below(node).Where(static child => child.Subscription is not null);
        foreach (Node feed in feeds.ToList())
        {
            if (feed.Subscription?.Metadata.Get(TtrssSourceType.FeedIdKey) is not string id)
            {
                continue;
            }

            Send(Api("unsubscribeFeed", writer => writer.WriteString("feed_id", id)), UpdateFlags.PriorityHigh, result =>
            {
                if (Check(result, SourcesText.Get("TtrssUnsubscribeFailed")) is not null && feed.Parent is not null)
                {
                    Sources.FeedList.Remove(feed);
                }
            });
        }

        return true;
    }

    /// <summary>Sends a read change (liferea's ttrss_source_item_mark_read).</summary>
    /// <param name="item">The item.</param>
    /// <param name="read">The new state.</param>
    protected override void ItemReadChanged(Item item, bool read) => QueueArticle(item, field: 2, mode: read ? 0 : 1);

    /// <summary>Sends a star change (liferea's ttrss_source_item_set_flag).</summary>
    /// <param name="item">The item.</param>
    /// <param name="flagged">The new state.</param>
    protected override void ItemFlagChanged(Item item, bool flagged) => QueueArticle(item, field: 0, mode: flagged ? 1 : 0);

    private static IEnumerable<Node> Below(Node node) => node.Children.SelectMany(child => (IEnumerable<Node>)[child, .. Below(child)]);

    private void LoginFailed(string message, UpdateFlags flags)
    {
        if (Subscription is Subscription subscription)
        {
            subscription.UpdateError = message;
        }

        SetAuthToken(null);
        SetAuthFailed(challenge: flags.HasFlag(UpdateFlags.PriorityHigh));
    }

    /// <summary>A POST to the API with <c>op</c>, the session id (once logged in) and more members.</summary>
    private UpdateRequest Api(string op, Action<Utf8JsonWriter> members)
    {
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("op", op);
            if (op != "login" && AuthToken is string session)
            {
                writer.WriteString("sid", session);
            }

            members(writer);
            writer.WriteEndObject();
        }

        return NewRequest(ApiUrl) with
        {
            Method = "POST",
            PostData = Encoding.UTF8.GetString(buffer.WrittenSpan),
            ContentType = "application/json; charset=utf-8",
        };
    }

    /// <summary>
    /// The content of an API answer, or null after telling the user why not: the server could not be
    /// reached, answered with an error, or ended the session (then the next update logs in again).
    /// </summary>
    private JsonElement? Check(UpdateResult result, string failure)
    {
        if (result.HttpStatus != 200 || Json.Parse(result.Data) is not JsonElement response)
        {
            ShowError(SourcesText.Get("TtrssNotReachable"));
            return null;
        }

        JsonElement content = response.Member("content") ?? default;
        if (IsSessionGone(content))
        {
            ShowError(failure);
            return null;
        }

        if (response.Long("status") != 0 || content.String("error") is not null)
        {
            ShowError(failure);
            return null;
        }

        return content;
    }

    private bool IsSessionGone(JsonElement content)
    {
        if (content.String("error") != "NOT_LOGGED_IN")
        {
            return false;
        }

        ResetLogin();
        return true;
    }

    /// <summary>The category id of the folder new feeds go to: the selected folder, or the selected feed's folder.</summary>
    private long CategoryOf(Node? selected)
    {
        Node? folder = selected?.Subscription is not null && selected != Root ? selected.Parent : selected;
        string prefix = Root.Id + "-folder-";
        return folder is not null && folder.Id.StartsWith(prefix, StringComparison.Ordinal)
            && long.TryParse(folder.Id.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out long category)
            ? category : 0;
    }

    private void ReloadFeedList()
    {
        if (Subscription is not Subscription subscription)
        {
            return;
        }

        // liferea dropped the reload when the list was being updated just then.
        if (Sources.Updater.IsUpdating(subscription))
        {
            _reloadWanted = true;
        }
        else
        {
            Update(subscription, UpdateFlags.PriorityHigh);
        }
    }

    /// <summary>Collects state changes made in one go (mark all read) into one request per kind; liferea sent one per item.</summary>
    private void QueueArticle(Item item, int field, int mode)
    {
        if (item.SourceId is not string id || AuthToken is null)
        {
            return;
        }

        if (!_pendingArticles.TryGetValue((field, mode), out List<string>? ids))
        {
            ids = [];
            _pendingArticles[(field, mode)] = ids;
        }

        ids.Add(id);
        if (!_flushScheduled)
        {
            _flushScheduled = true;
            Sources.Track(Sources.Dispatcher.InvokeAsync(FlushArticles));
        }
    }

    private void FlushArticles()
    {
        _flushScheduled = false;
        foreach (((int field, int mode), List<string> ids) in _pendingArticles.ToList())
        {
            string articles = string.Join(',', ids);
            Send(Api("updateArticle", writer =>
            {
                writer.WriteString("article_ids", articles);
                writer.WriteString("mode", mode.ToString(CultureInfo.InvariantCulture));
                writer.WriteString("field", field.ToString(CultureInfo.InvariantCulture));
            }), UpdateFlags.PriorityHigh, result =>
            {
                if (result.HttpStatus == 200 && Json.Parse(result.Data) is JsonElement response)
                {
                    IsSessionGone(response.Member("content") ?? default);
                }
            });
        }

        _pendingArticles.Clear();
    }

    /// <summary>getFeedTree: the categories become folders, then getFeeds places the feeds (liferea's ttrss_source_feed_list.c).</summary>
    private sealed class FeedTreeType(TtrssSource source) : ISubscriptionType
    {
        public UpdateRequest? Prepare(Subscription subscription, UpdateRequest request) =>
            source.AuthToken is null ? null : source.Api("getFeedTree", static writer => writer.WriteString("include_empty", "true"));

        public FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags)
        {
            if (Json.Parse(result.Data) is not JsonElement response)
            {
                return null;
            }

            JsonElement content = response.Member("content") ?? default;
            if (source.IsSessionGone(content))
            {
                return null;
            }

            if (content.Member("categories") is not JsonElement categories || categories.Member("items") is not { ValueKind: JsonValueKind.Array })
            {
                source.Root.IsAvailable = false;
                return null;
            }

            source.MergeCategories(categories, source.Root);
            source.RequestFeeds();
            return null;
        }
    }

    /// <summary>getHeadlines: a feed's articles with their read and starred state (liferea's ttrss_source_feed.c).</summary>
    private sealed class HeadlinesType(TtrssSource source) : ISubscriptionType
    {
        public UpdateRequest? Prepare(Subscription subscription, UpdateRequest request)
        {
            // liferea deleted a feed without an id; it is only skipped until the next list update gives one.
            if (source.AuthToken is null || subscription.Metadata.Get(TtrssSourceType.FeedIdKey) is not string id)
            {
                return null;
            }

            int limit = subscription.CacheLimit switch
            {
                > 0 and int count => Math.Min(count, MaxHeadlines),
                CacheLimit.Default => Math.Min(source.Sources.DefaultMaxItems, MaxHeadlines),
                _ => MaxHeadlines, // liferea sent -1 for unlimited, which the API does not take
            };

            // The account's HTTP options, not the feed's (liferea used the feed's).
            return source.Api("getHeadlines", writer =>
            {
                writer.WriteString("feed_id", id);
                writer.WriteString("limit", limit.ToString(CultureInfo.InvariantCulture));
                writer.WriteString("show_content", "true");
                writer.WriteString("view_mode", "all_articles");
                writer.WriteString("include_attachments", "true");
            });
        }

        public FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags)
        {
            Node? node = subscription.Node;
            JsonElement? response = Json.Parse(result.Data);
            JsonElement content = response?.Member("content") ?? default;
            if (response is not null && source.IsSessionGone(content))
            {
                return null;
            }

            if (response is null || content.ValueKind != JsonValueKind.Array)
            {
                // liferea showed an error object as an empty, working feed.
                subscription.Error = FetchError.Parse;
                subscription.ParseErrors = [content.String("error") is string error ? SourcesText.Get("TtrssApiError", error) : SourcesText.Get("TtrssInvalidJson")];
                if (node is not null)
                {
                    node.IsAvailable = false;
                }

                return null;
            }

            subscription.ParseErrors = [];
            if (node is not null)
            {
                node.IsAvailable = true;
            }

            List<Item> items = [.. content.EnumerateArray().Select(Headline).OfType<Item>()];
            return RemoteItems.Result(items, source.Sources.Time.GetUtcNow());
        }

        private static Item? Headline(JsonElement headline)
        {
            if (headline.Long("id") is not long id)
            {
                return null;
            }

            Item item = new()
            {
                SourceId = id.ToString(CultureInfo.InvariantCulture),
                Title = headline.String("title"),
                Link = headline.String("link"),
                IsRead = headline.Bool("unread") != true,
                IsFlagged = headline.Bool("marked") == true,
            };
            if (headline.String("content") is { Length: > 0 } body)
            {
                item.SetDescription(body);
            }

            if (headline.Long("updated") is long updated)
            {
                item.SetTime(DateTimeOffset.FromUnixTimeSeconds(updated));
            }

            foreach (JsonElement attachment in headline.Array("attachments"))
            {
                // liferea passed the duration as the length.
                if (attachment.String("content_url") is string url)
                {
                    item.AddEnclosure(new Enclosure(url, attachment.String("content_type")));
                }
            }

            return item;
        }
    }

    private void MergeCategories(JsonElement container, Node parent)
    {
        foreach (JsonElement element in container.Array("items"))
        {
            if (element.String("type") != "category" || element.Long("bare_id") is not > 0 || element.String("name") is not string name)
            {
                continue;
            }

            string id = element.Long("bare_id")!.Value.ToString(CultureInfo.InvariantCulture);
            Node folder = FindOrCreateFolder(parent, id, name);

            // liferea never renamed or moved a folder once made.
            if (folder.Title != name)
            {
                folder.Title = name;
                Sources.FeedList.NodeWasUpdated(folder);
            }

            if (folder.Parent != parent)
            {
                MoveToFolder(folder, parent == Root ? null : parent);
            }

            MergeCategories(element, folder);
        }
    }

    private void RequestFeeds()
    {
        Send(Api("getFeeds", static writer =>
        {
            writer.WriteString("cat_id", "-3");
            writer.WriteString("include_nested", "true");
        }), UpdateFlags.PriorityHigh, MergeFeeds);
    }

    /// <summary>getFeeds: places, adds and removes feeds, saves the tree, then updates the feeds.</summary>
    private void MergeFeeds(UpdateResult result)
    {
        JsonElement content = default;
        if (result.HttpStatus != 200 || Json.Parse(result.Data) is not JsonElement response
            || IsSessionGone(content = response.Member("content") ?? default) || content.ValueKind != JsonValueKind.Array)
        {
            // liferea still updated the feeds on some of these failures and not on others.
            Root.IsAvailable = false;
            return;
        }

        Dictionary<string, Node> known = new(StringComparer.Ordinal);
        foreach (Node node in Below(Root).Where(static node => node.Subscription is not null))
        {
            foreach (string? address in (string?[])[node.Subscription!.Source, node.Subscription.OriginalSource])
            {
                if (address is not null)
                {
                    known.TryAdd(address, node);
                }
            }
        }

        HashSet<Node> listed = [];
        HashSet<Node> created = [];
        foreach (JsonElement element in content.EnumerateArray())
        {
            if (element.String("feed_url") is not string url || url.StartsWith('|'))
            {
                continue;
            }

            long category = element.Long("cat_id") ?? 0;
            Node folder = category > 0 ? FindOrCreateFolder(Root, category.ToString(CultureInfo.InvariantCulture), category.ToString(CultureInfo.InvariantCulture)) : Root;
            string title = element.String("title") ?? url;
            string? id = element.String("id");
            if (known.TryGetValue(url, out Node? feed))
            {
                if (!listed.Add(feed))
                {
                    continue;
                }

                if (feed.Parent != folder)
                {
                    MoveToFolder(feed, folder == Root ? null : folder);
                }

                // liferea kept the first title and id for good.
                if (feed.Title != title)
                {
                    feed.Title = title;
                    Sources.FeedList.NodeWasUpdated(feed);
                }

                if (id is not null)
                {
                    feed.Subscription!.Metadata.Set(TtrssSourceType.FeedIdKey, id);
                }

                feed.SyncState &= ~NodeSyncState.InitialImport;
                continue;
            }

            Node node = Sources.FeedList.Registry.Create(NodeProviders.Feed);
            node.Title = title;
            Subscription subscription = new(url);
            if (id is not null)
            {
                subscription.Metadata.Set(TtrssSourceType.FeedIdKey, id);
            }

            node.AttachSubscription(subscription);
            Sources.FeedList.AddNode(node, folder);
            known[url] = node;
            listed.Add(node);
            created.Add(node);
            Update(subscription, UpdateFlags.PriorityHigh);
        }

        RemoveUnlisted(Root, listed);
        ExportTree();
        Root.IsAvailable = true;
        foreach (Node node in Below(Root).Where(node => node.Subscription is not null && !created.Contains(node)).ToList())
        {
            UpdateNode(node, UpdateFlags.None);
        }

        if (_reloadWanted)
        {
            _reloadWanted = false;
            ReloadFeedList();
        }
    }

    /// <summary>Removes feeds the server no longer lists, then folders left empty (empty categories are not kept, as in liferea).</summary>
    private void RemoveUnlisted(Node parent, HashSet<Node> listed)
    {
        foreach (Node child in parent.Children.ToList())
        {
            if (child.Subscription is not null)
            {
                if (!listed.Contains(child))
                {
                    Sources.FeedList.Remove(child);
                }
            }
            else
            {
                RemoveUnlisted(child, listed);
                if (child.Children.Count == 0)
                {
                    Sources.FeedList.Remove(child);
                }
            }
        }
    }
}
