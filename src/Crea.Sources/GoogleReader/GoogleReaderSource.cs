using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Crea.Core.Markup;
using Crea.Core.Model;
using Crea.Net;
using Crea.Parsing;
using Crea.Services.Sources;
using Crea.Sources.Resources;

namespace Crea.Sources.GoogleReader;

/// <summary>How a Google Reader API service gives a feed's items.</summary>
public enum GoogleReaderFeedFetch
{
    /// <summary>Item ids (<c>stream/items/ids</c>), then their contents (<c>stream/items/contents</c>): Google Reader API servers, Miniflux.</summary>
    IdsThenContents,

    /// <summary>One request (<c>stream/contents/&lt;feed&gt;</c>): Reedah.</summary>
    StreamContents,

    /// <summary>The service's Atom feed (<c>atom/&lt;feed&gt;</c>) with read state in its categories: TheOldReader.</summary>
    Atom,
}

/// <summary>What sets one Google Reader API service apart from the others (liferea's googleReaderApi struct and the per-service code).</summary>
/// <param name="Id">The type id.</param>
/// <param name="NameKey">The resource key of the type's name.</param>
/// <param name="AddInfoKey">The resource key of the account dialog text.</param>
/// <param name="ServerUrl">The fixed address of a hosted service (the account dialog hides the server field), or null.</param>
/// <param name="ApiServer">The server API requests go to (<c>/accounts/</c>, <c>/reader/api/0/</c>); null uses the account's address.</param>
/// <param name="FeedIdKey">The subscription metadata holding a feed's stream id.</param>
/// <param name="Capabilities">The capabilities.</param>
/// <param name="Fetch">How feeds are fetched.</param>
/// <param name="JsonEdits">Whether an edit answered with JSON counts as done (else only "OK").</param>
/// <param name="ListHasUrls">Whether the subscription list gives feed addresses (Reedah gives only <c>feed/&lt;address&gt;</c> ids).</param>
/// <param name="ListQuery">The subscription list's query.</param>
/// <param name="SubscribeExtra">What subscription edits add after the stream (<c>&amp;i=null</c> for Google and Reedah).</param>
/// <param name="ContinueUrl">The login's <c>continue</c> value; null uses the account's address.</param>
public sealed record GoogleReaderFlavor(
    string Id,
    string NameKey,
    string AddInfoKey,
    string? ServerUrl,
    string? ApiServer,
    string FeedIdKey,
    NodeSourceCapabilities Capabilities,
    GoogleReaderFeedFetch Fetch,
    bool JsonEdits,
    bool ListHasUrls,
    string ListQuery,
    string SubscribeExtra,
    string? ContinueUrl)
{
    private const NodeSourceCapabilities Common =
        NodeSourceCapabilities.DynamicCreation | NodeSourceCapabilities.CanLogin | NodeSourceCapabilities.WritableFeedList
        | NodeSourceCapabilities.AddFeed | NodeSourceCapabilities.ItemStateSync | NodeSourceCapabilities.ConvertToLocal;

    /// <summary>"Google Reader API" (liferea's fl_google_reader): any server speaking it, such as FreshRSS.</summary>
    public static GoogleReaderFlavor Google { get; } = new(
        "fl_google_reader", "GoogleReaderName", "GoogleReaderAddInfo", null, null, "feed-id", Common,
        GoogleReaderFeedFetch.IdsThenContents, JsonEdits: true, ListHasUrls: true, "?output=json", "&i=null", null);

    /// <summary>"Miniflux" (liferea's fl_miniflux): Google Reader API under another name.</summary>
    public static GoogleReaderFlavor Miniflux { get; } = Google with { Id = "fl_miniflux", NameKey = "MinifluxName" };

    /// <summary>"TheOldReader" (liferea's fl_theoldreader).</summary>
    public static GoogleReaderFlavor TheOldReader { get; } = new(
        "fl_theoldreader", "TheOldReaderName", "TheOldReaderAddInfo", "https://theoldreader.com/reader", "https://theoldreader.com", "theoldreader-feed-id",
        Common | NodeSourceCapabilities.GoogleReaderApi | NodeSourceCapabilities.ReparentNode,
        GoogleReaderFeedFetch.Atom, JsonEdits: true, ListHasUrls: true, "?output=json", string.Empty, "https://theoldreader.com");

    /// <summary>"Reedah" (liferea's fl_reedah).</summary>
    public static GoogleReaderFlavor Reedah { get; } = new(
        "fl_reedah", "ReedahName", "ReedahAddInfo", "https://www.reedah.com/reader", "https://www.reedah.com", "reedah-feed-id",
        Common | NodeSourceCapabilities.GoogleReaderApi,
        GoogleReaderFeedFetch.StreamContents, JsonEdits: false, ListHasUrls: false, string.Empty, "&i=null", "https://www.reedah.com");
}

/// <summary>A Google Reader API account type (liferea's google_source.c, theoldreader_source.c, reedah_source.c).</summary>
public sealed class GoogleReaderSourceType : NodeSourceType
{
    /// <summary>Creates the type.</summary>
    /// <param name="flavor">The service.</param>
    public GoogleReaderSourceType(GoogleReaderFlavor flavor)
    {
        Flavor = flavor ?? throw new ArgumentNullException(nameof(flavor));

        // liferea registered the id keys too: unregistered metadata is not loaded.
        MetadataRegistry.Default.Register(flavor.FeedIdKey, MetadataType.Text);
    }

    /// <summary>The service.</summary>
    public GoogleReaderFlavor Flavor { get; }

    /// <inheritdoc />
    public override string Id => Flavor.Id;

    /// <inheritdoc />
    public override string Name => SourcesText.Get(Flavor.NameKey);

    /// <inheritdoc />
    public override string? AddInfo => SourcesText.Get(Flavor.AddInfoKey);

    /// <inheritdoc />
    public override string? ServerUrl => Flavor.ServerUrl;

    /// <inheritdoc />
    public override NodeSourceCapabilities Capabilities => Flavor.Capabilities;

    /// <inheritdoc />
    public override NodeSource Create(Node root, NodeSources sources) => new GoogleReaderSource(this, root, sources);
}

/// <summary>
/// One Google Reader API account (liferea's google_*.c, theoldreader_*.c, reedah_*.c and
/// google_reader_api_edit.c): logs in for a token, mirrors the subscription list (labels become
/// folders), fetches each feed's items with their read and starred state, and sends the user's
/// changes through a queue of edits, one at a time, each with a fresh edit token.
/// </summary>
public sealed class GoogleReaderSource : RemoteSource
{
    /// <summary>The read state tag.</summary>
    public const string ReadTag = "user/-/state/com.google/read";

    /// <summary>The starred state tag.</summary>
    public const string StarredTag = "user/-/state/com.google/starred";

    /// <summary>The kept-unread state tag.</summary>
    public const string KeptUnreadTag = "user/-/state/com.google/kept-unread";

    /// <summary>The tracking state tag liferea added when marking unread.</summary>
    public const string TrackingKeptUnreadTag = "user/-/state/com.google/tracking-kept-unread";

    /// <summary>A TheOldReader feed made of advertisements; liferea added and removed it on every sync.</summary>
    public const string SponsoredTitle = "The Old Reader Sponsored Posts";

    private readonly GoogleReaderFlavor _flavor;
    private readonly LinkedList<Edit> _edits = new();
    private readonly Dictionary<(string Add, string Remove), List<string>> _pendingTags = [];
    private readonly Dictionary<Subscription, IReadOnlyList<string>> _pendingContents = [];
    private readonly Dictionary<string, string> _labels = new(StringComparer.Ordinal);
    private bool _editing;
    private bool _flushScheduled;
    private bool _applyingRemote;

    /// <summary>Creates the instance.</summary>
    /// <param name="type">The type.</param>
    /// <param name="root">The root.</param>
    /// <param name="sources">The node source manager.</param>
    public GoogleReaderSource(GoogleReaderSourceType type, Node root, NodeSources sources)
        : base(type, root, sources)
    {
        _flavor = type.Flavor;
        SourceSubscriptionType = new ListType(this);
        FeedSubscriptionType = new FeedType(this);
    }

    /// <inheritdoc />
    public override ISubscriptionType SourceSubscriptionType { get; }

    /// <inheritdoc />
    public override ISubscriptionType FeedSubscriptionType { get; }

    /// <summary>The account's address (liferea's subscription source).</summary>
    private string AccountUrl => (Subscription?.OriginalSource ?? Subscription?.Source ?? string.Empty).TrimEnd('/');

    /// <summary>The server API requests go to; one slash before each path (liferea doubled some).</summary>
    private string ApiServer => (_flavor.ApiServer ?? AccountUrl).TrimEnd('/');

    private string Api => ApiServer + "/reader/api/0/";

    /// <summary>Logs in with ClientLogin (liferea's *_source_login): the <c>Auth=</c> line is the token.</summary>
    /// <param name="flags">The update's flags; a user's update asks for credentials on failure.</param>
    protected override void Login(UpdateFlags flags)
    {
        UpdateOptions? options = Subscription?.UpdateOptions;
        string body = Form(
            ("service", "reader"),
            ("Email", options?.Username ?? string.Empty),
            ("Passwd", options?.Password ?? string.Empty),
            ("source", "Crea"),
            ("continue", _flavor.ContinueUrl ?? AccountUrl));
        Send(Post(ApiServer + "/accounts/ClientLogin", body), flags, result =>
        {
            string text = result.Data is null ? string.Empty : Encoding.UTF8.GetString(result.Data);
            string? token = result.HttpStatus == 200 ? AuthLine(text) : null;
            if (token is null)
            {
                if (Subscription is Subscription failed)
                {
                    failed.UpdateError = SourcesText.Get("GoogleReaderLoginFailed", result.HttpStatus, text.Trim());
                }

                SetAuthToken(null);
                SetAuthFailed(challenge: flags.HasFlag(UpdateFlags.PriorityHigh));
                return;
            }

            SetAuthToken(token);
            if (Subscription is Subscription subscription)
            {
                subscription.UpdateError = null;
                SetActive();
                Update(subscription, flags);
            }

            ProcessEdits();
        });
    }

    /// <summary>Subscribes on the server, into the selected folder's label (liferea did this for TheOldReader only); the feed appears with the next list update.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>Null: the server adds the feed.</returns>
    protected override Node? AddSubscription(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (subscription.Source is not string url)
        {
            return null;
        }

        string? label = LabelOf(FolderOf(Sources.FeedList.Selected));
        Push(new Edit(Api + "subscription/edit?client=Crea", token =>
            Form(("s", "feed/" + url)) + _flavor.SubscribeExtra + "&ac=subscribe" + (label is null ? string.Empty : Form(("a", label), first: false)) + Form(("T", token), first: false),
            success =>
            {
                if (success && Subscription is Subscription root)
                {
                    // liferea blanked and re-added existing nodes here, which aborted.
                    Update(root, UpdateFlags.OnlyList | UpdateFlags.PriorityHigh);
                }
                else if (!success)
                {
                    ShowError(SourcesText.Get("GoogleReaderSubscribeFailed", url));
                }
            }), atHead: true);
        return null;
    }

    /// <summary>Unsubscribes on the server and removes the feed at once (liferea's *_source_remove_node); a folder's feeds all go (liferea crashed or ignored it).</summary>
    /// <param name="node">The node.</param>
    /// <returns>True: handled.</returns>
    protected override bool RemoveNode(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        List<Node> feeds = node.Subscription is not null ? [node] : [.. Below(node).Where(static child => child.Subscription is not null)];
        foreach (Node feed in feeds)
        {
            if (StreamOf(feed) is string stream)
            {
                Push(new Edit(Api + "subscription/edit?client=Crea", token =>
                    Form(("s", stream)) + _flavor.SubscribeExtra + "&ac=unsubscribe" + Form(("T", token), first: false), null), atHead: true);
            }
        }

        Sources.FeedList.Remove(node);
        return true;
    }

    /// <summary>Sends a read change (liferea's google_reader_api_edit_mark_read); unread also adds the kept-unread tags as liferea did.</summary>
    /// <param name="item">The item.</param>
    /// <param name="read">The new state.</param>
    protected override void ItemReadChanged(Item item, bool read)
    {
        if (read)
        {
            QueueTag(item, ReadTag, string.Empty);
        }
        else
        {
            QueueTag(item, KeptUnreadTag, ReadTag);
            QueueTag(item, TrackingKeptUnreadTag, string.Empty);
        }
    }

    /// <summary>Sends a star change (liferea's google_reader_api_edit_mark_starred).</summary>
    /// <param name="item">The item.</param>
    /// <param name="flagged">The new state.</param>
    protected override void ItemFlagChanged(Item item, bool flagged) =>
        QueueTag(item, flagged ? StarredTag : string.Empty, flagged ? string.Empty : StarredTag);

    /// <summary>A feed moved between folders: its label follows (liferea's theoldreader_source_reparent_node, which left the old label on).</summary>
    /// <param name="node">The node.</param>
    /// <param name="oldParent">Where it was.</param>
    /// <param name="newParent">Where it is.</param>
    protected override void NodeMoved(Node node, Node oldParent, Node newParent)
    {
        if (!Type.Has(NodeSourceCapabilities.ReparentNode) || oldParent == newParent || StreamOf(node) is not string stream)
        {
            return;
        }

        string? remove = LabelOf(oldParent);
        string? add = LabelOf(newParent);
        Push(new Edit(Api + "subscription/edit?client=Crea", token =>
            Form(("s", stream)) + (add is null ? string.Empty : Form(("a", add), first: false)) + (remove is null ? string.Empty : Form(("r", remove), first: false))
            + "&ac=edit" + Form(("T", token), first: false), null), atHead: false);
    }

    private static IEnumerable<Node> Below(Node node) => node.Children.SelectMany(child => (IEnumerable<Node>)[child, .. Below(child)]);

    private static string? AuthLine(string text)
    {
        foreach (string line in text.Split('\n'))
        {
            // liferea kept a trailing carriage return in the token.
            string trimmed = line.Trim();
            if (trimmed.StartsWith("Auth=", StringComparison.Ordinal) && trimmed.Length > 5)
            {
                return trimmed[5..];
            }
        }

        return null;
    }

    /// <summary>Form fields, escaped (liferea left Google's credentials unescaped).</summary>
    private static string Form(params (string Name, string Value)[] fields) => Form(fields, first: true);

    private static string Form((string Name, string Value) field, bool first) => Form([field], first);

    private static string Form((string Name, string Value)[] fields, bool first) =>
        (first ? string.Empty : "&") + string.Join('&', fields.Select(static field => field.Name + "=" + Uri.EscapeDataString(field.Value)));

    private UpdateRequest Post(string url, string body) => NewRequest(url) with
    {
        Method = "POST",
        PostData = body,
        ContentType = "application/x-www-form-urlencoded",
        AuthValue = AuthToken is string token ? "GoogleLogin auth=" + token : null,
    };

    private UpdateRequest Get(string url) => NewRequest(url) with { AuthValue = "GoogleLogin auth=" + AuthToken };

    /// <summary>A feed's stream id: its stored id, else <c>feed/&lt;address&gt;</c>.</summary>
    private string? StreamOf(Node feed) =>
        feed.Subscription?.Metadata.Get(_flavor.FeedIdKey) ?? (feed.Subscription?.Source is string url ? "feed/" + url : null);

    private Node? FolderOf(Node? node)
    {
        Node? folder = node?.Subscription is not null && node != Root ? node.Parent : node;
        return folder is not null && Sources.SourceOf(folder) == this ? folder : null;
    }

    /// <summary>The label of a folder of this source: the server's category id, or <c>user/-/label/&lt;title&gt;</c>.</summary>
    private string? LabelOf(Node? folder) =>
        folder is null || folder == Root || folder.Subscription is not null ? null
        : _labels.TryGetValue(folder.Id, out string? label) ? label : "user/-/label/" + folder.Title;

    // ---- Edits --------------------------------------------------------------------------

    /// <summary>Collects tag changes made in one go into one request per kind (liferea sent one per item).</summary>
    private void QueueTag(Item item, string add, string remove)
    {
        if (_applyingRemote || item.SourceId is not string id)
        {
            return;
        }

        if (!_pendingTags.TryGetValue((add, remove), out List<string>? ids))
        {
            ids = [];
            _pendingTags[(add, remove)] = ids;
        }

        ids.Add(id);
        if (!_flushScheduled)
        {
            _flushScheduled = true;
            Sources.Track(Sources.Dispatcher.InvokeAsync(FlushTags));
        }
    }

    private void FlushTags()
    {
        _flushScheduled = false;
        foreach (((string add, string remove), List<string> ids) in _pendingTags.ToList())
        {
            List<string> items = [.. ids];
            Push(new Edit(Api + "edit-tag?client=Crea", token =>
                string.Join('&', items.Select(static id => "i=" + Uri.EscapeDataString(id)))
                + (add.Length > 0 ? Form(("a", add), first: false) : string.Empty)
                + (remove.Length > 0 ? Form(("r", remove), first: false) : string.Empty)
                + "&ac=edit-tags" + Form(("T", token), first: false) + "&async=true", null) { Items = items }, atHead: false);
        }

        _pendingTags.Clear();
    }

    private void Push(Edit edit, bool atHead)
    {
        if (atHead)
        {
            _edits.AddFirst(edit);
        }
        else
        {
            _edits.AddLast(edit);
        }

        if (LoginState == NodeSourceLoginState.Active)
        {
            ProcessEdits();
        }
    }

    /// <summary>
    /// Sends the next edit with a fresh edit token, one at a time (liferea sent several at once,
    /// judged answers without their status, and stopped for good after a failure).
    /// </summary>
    private void ProcessEdits()
    {
        if (_editing || _edits.First is not LinkedListNode<Edit> next || AuthToken is null)
        {
            return;
        }

        _editing = true;
        Send(Get(Api + "token"), UpdateFlags.PriorityHigh, tokenResult =>
        {
            if (tokenResult.HttpStatus != 200 || tokenResult.Data is null)
            {
                _editing = false;
                return; // kept, sent again with the next change or list update
            }

            string token = Encoding.UTF8.GetString(tokenResult.Data).Trim();
            Edit edit = next.Value;
            _edits.Remove(next);
            Send(Post(edit.Url, edit.Body(token)), UpdateFlags.PriorityHigh, result =>
            {
                _editing = false;
                bool success = IsDone(result);
                edit.Done?.Invoke(success);
                if (success)
                {
                    ProcessEdits();
                }
            });
        });
    }

    private bool IsDone(UpdateResult result)
    {
        if (result.HttpStatus != 200 || result.Data is null)
        {
            return false;
        }

        string text = Encoding.UTF8.GetString(result.Data).Trim();
        if (text == "OK")
        {
            return true;
        }

        return _flavor.JsonEdits && Json.Parse(result.Data) is JsonElement { ValueKind: JsonValueKind.Object } json && json.Member("error") is null;
    }

    private bool IsQueued(string itemId) =>
        _pendingTags.Values.Any(ids => ids.Contains(itemId)) || _edits.Any(edit => edit.Items?.Contains(itemId) == true);

    // ---- Subscription list ----------------------------------------------------------------

    /// <summary>The subscription list (liferea's *_source_feed_list.c).</summary>
    private void MergeList(JsonElement list, UpdateFlags flags)
    {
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
        foreach (JsonElement entry in list.Array("subscriptions"))
        {
            string? id = entry.String("id");
            string? url = _flavor.ListHasUrls ? entry.String("url")
                : id is not null && id.StartsWith("feed/", StringComparison.Ordinal) ? id[5..] : null;
            string title = entry.String("title") ?? url ?? string.Empty;
            if (url is null || url.StartsWith('|') || title == SponsoredTitle)
            {
                continue;
            }

            Node folder = Root;
            foreach (JsonElement category in entry.Array("categories"))
            {
                if (category.String("label") is string label)
                {
                    folder = FindOrCreateFolder(Root, label, label);
                    _labels[folder.Id] = category.String("id") ?? "user/-/label/" + label;
                    break;
                }
            }

            if (known.TryGetValue(url, out Node? feed))
            {
                if (!listed.Add(feed))
                {
                    continue;
                }

                feed.SyncState &= ~NodeSyncState.InitialImport;
                if (feed.Title != title)
                {
                    feed.Title = title; // liferea's Reedah kept the first title
                    Sources.FeedList.NodeWasUpdated(feed);
                }

                Describe(feed.Subscription!, id, entry);
                if (feed.Parent != folder)
                {
                    MoveToFolder(feed, folder == Root ? null : folder);
                }

                continue;
            }

            Node node = Sources.FeedList.Registry.Create(NodeProviders.Feed);
            node.Title = title;
            Subscription subscription = new(url);
            Describe(subscription, id, entry);
            node.AttachSubscription(subscription);
            Sources.FeedList.AddNode(node, folder);
            known[url] = node;
            listed.Add(node);
            created.Add(node);
            Update(subscription, UpdateFlags.ResetTitle | UpdateFlags.PriorityHigh);
        }

        RemoveUnlisted(Root, listed);
        ExportTree();
        Root.IsAvailable = true;
        if (!flags.HasFlag(UpdateFlags.OnlyList))
        {
            foreach (Node node in Below(Root).Where(node => node.Subscription is not null && !created.Contains(node)).ToList())
            {
                UpdateNode(node, UpdateFlags.None);
            }
        }

        ProcessEdits();
    }

    /// <summary>The stream id and, from TheOldReader, the homepage (liferea never updated the id of a known feed).</summary>
    private void Describe(Subscription subscription, string? id, JsonElement entry)
    {
        if (id is not null)
        {
            subscription.Metadata.Set(_flavor.FeedIdKey, id);
        }

        if (entry.String("htmlUrl") is string homepage && homepage != "null" && SubscriptionHomepage(homepage) is string web)
        {
            subscription.SetHomepage(web);
        }
    }

    private static string? SubscriptionHomepage(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? url : null;

    /// <summary>Removes feeds the server no longer lists, then folders left empty (liferea's TheOldReader removed folders before emptying them).</summary>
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

    // ---- Items ----------------------------------------------------------------------------

    /// <summary>A Google Reader API item (liferea's json_api_mapper with google_source_feed_item_cb).</summary>
    private static Item? JsonItem(JsonElement entry)
    {
        if (entry.String("id") is not string id)
        {
            return null;
        }

        Item item = new()
        {
            SourceId = id,
            Title = entry.String("title"),
            Link = FirstHref(entry, "canonical") ?? FirstHref(entry, "alternate"), // liferea ignored alternate links
        };
        string? body = (entry.Member("summary") ?? default).String("content") ?? (entry.Member("content") ?? default).String("content");
        if (!string.IsNullOrEmpty(body))
        {
            item.SetDescription(body);
        }

        // liferea never set a valid time, so dates never updated.
        if ((entry.Long("published") ?? entry.Long("updated")) is long seconds and > 0)
        {
            item.SetTime(DateTimeOffset.FromUnixTimeSeconds(seconds));
        }
        else if (entry.Long("timestampUsec") is long micro and > 0)
        {
            item.SetTime(DateTimeOffset.FromUnixTimeMilliseconds(micro / 1000));
        }

        if (entry.String("author") is { Length: > 0 } author)
        {
            item.Metadata.Set("author", author);
        }

        List<string> categories = [.. entry.Array("categories").Where(static category => category.ValueKind == JsonValueKind.String).Select(static category => category.GetString()!)];
        item.IsRead = categories.Any(static category => category.EndsWith("state/com.google/read", StringComparison.Ordinal));

        // liferea read the flag from a "marked" field servers do not send, so syncing unstarred everything.
        item.IsFlagged = categories.Any(static category => category.EndsWith("state/com.google/starred", StringComparison.Ordinal));
        foreach (JsonElement enclosure in entry.Array("enclosure"))
        {
            if (enclosure.String("href") is string href)
            {
                item.AddEnclosure(new Enclosure(href, enclosure.String("type"), enclosure.Long("length") is long length and > 0 ? length : null));
            }
        }

        return item;
    }

    private static string? FirstHref(JsonElement entry, string name) =>
        entry.Array(name).Select(static link => link.String("href")).FirstOrDefault(static href => href is not null);

    /// <summary>TheOldReader's Atom feed: the standard parse, with read and starred state from each entry's categories.</summary>
    private FeedParseResult? AtomItems(Subscription subscription, UpdateResult result)
    {
        string text = FeedText.Decode(result.Data ?? []);
        FeedParseResult parse = new FeedParser().Parse(new FeedParseRequest(text, subscription.Source, new MetadataList()));
        if (!parse.Success)
        {
            subscription.Error = FetchError.Parse;
            subscription.ParseErrors = parse.Errors;
            return null;
        }

        Dictionary<string, (bool Read, bool Starred)> states = new(StringComparer.Ordinal);
        if (XmlDocumentParser.Parse(text, null)?.Root is XElement feed)
        {
            foreach (XElement entry in feed.Elements().Where(static element => element.Name.LocalName == "entry"))
            {
                string? id = entry.Elements().FirstOrDefault(static element => element.Name.LocalName == "id")?.Value.Trim();
                List<XElement> categories = [.. entry.Elements().Where(static element => element.Name.LocalName == "category")];
                if (id is not null)
                {
                    states[id] = (
                        categories.Any(static category => (string?)category.Attribute("label") == "read" || ((string?)category.Attribute("term"))?.EndsWith("state/com.google/read", StringComparison.Ordinal) == true),
                        categories.Any(static category => (string?)category.Attribute("label") == "starred" || ((string?)category.Attribute("term"))?.EndsWith("state/com.google/starred", StringComparison.Ordinal) == true));
                }
            }
        }

        foreach (Item item in parse.Items)
        {
            if (item.SourceId is string id && states.TryGetValue(id, out (bool Read, bool Starred) state))
            {
                item.IsRead = state.Read;
                item.IsFlagged = state.Starred;
            }
        }

        ApplyRemoteUnread(subscription, states);
        return RemoteItems.Result(parse.Items, Sources.Time.GetUtcNow());
    }

    /// <summary>
    /// Items read here but unread on the server become unread here (liferea's TheOldReader state
    /// sync), unless a change of this item is still to be sent. The merge only ever marks read.
    /// </summary>
    private void ApplyRemoteUnread(Subscription subscription, Dictionary<string, (bool Read, bool Starred)> states)
    {
        if (subscription.Node is not Node node)
        {
            return;
        }

        _applyingRemote = true;
        try
        {
            foreach (long itemId in Sources.ItemState.ItemIdsOf(node))
            {
                if (Sources.ItemState.Load(itemId) is Item item && item.IsRead && item.SourceId is string id
                    && states.TryGetValue(id, out (bool Read, bool Starred) state) && !state.Read && !IsQueued(id))
                {
                    Sources.ItemState.SetRead(item, false);
                }
            }
        }
        finally
        {
            _applyingRemote = false;
        }
    }

    /// <summary>The subscription list as the root's update.</summary>
    private sealed class ListType(GoogleReaderSource source) : ISubscriptionType
    {
        public UpdateRequest? Prepare(Subscription subscription, UpdateRequest request) =>
            source.AuthToken is null ? null : source.Get(source.Api + "subscription/list" + source._flavor.ListQuery);

        public FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags)
        {
            if (Json.Parse(result.Data) is not JsonElement list || list.Member("subscriptions") is not { ValueKind: JsonValueKind.Array })
            {
                // liferea's TheOldReader and Reedah removed every feed when the list was missing.
                source.Root.IsAvailable = false;
                subscription.Error = FetchError.Parse;
                subscription.ParseErrors = [SourcesText.Get("GoogleReaderInvalidList")];
                return null;
            }

            subscription.ParseErrors = [];
            source.MergeList(list, flags);
            return null;
        }

        public bool Unauthorized(Subscription subscription)
        {
            source.SessionExpired();
            return true;
        }
    }

    /// <summary>A feed's items as its update.</summary>
    private sealed class FeedType(GoogleReaderSource source) : ISubscriptionType
    {
        private const int IdsPerRequest = 50;
        private const int ItemsPerStream = 30;

        public UpdateRequest? Prepare(Subscription subscription, UpdateRequest request)
        {
            // liferea removed a Reedah feed without an id here; it waits for the next list update.
            if (source.AuthToken is null || subscription.Metadata.Get(source._flavor.FeedIdKey) is not string stream)
            {
                return null;
            }

            return source._flavor.Fetch switch
            {
                GoogleReaderFeedFetch.Atom => source.Get(source.AccountUrl + "/atom/" + stream),
                GoogleReaderFeedFetch.StreamContents => source.Get(source.Api + "stream/contents/" + Uri.EscapeDataString(stream) + "?client=Crea&n=" + ItemsPerStream.ToString(CultureInfo.InvariantCulture)),
                _ when source._pendingContents.TryGetValue(subscription, out IReadOnlyList<string>? ids) =>
                    source.Post(source.Api + "stream/items/contents", "output=json&mediaRss=true&" + string.Join('&', ids.Select(static id => "i=" + Uri.EscapeDataString(id)))),
                _ => source.Get(source.Api + "stream/items/ids?s=" + Uri.EscapeDataString(stream) + "&client=Crea&n=" + IdsPerRequest.ToString(CultureInfo.InvariantCulture) + "&output=json&merge=true"),
            };
        }

        public FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags)
        {
            if (source._flavor.Fetch == GoogleReaderFeedFetch.Atom)
            {
                return Available(subscription, source.AtomItems(subscription, result));
            }

            JsonElement? json = Json.Parse(result.Data);
            if (source._flavor.Fetch == GoogleReaderFeedFetch.IdsThenContents && !source._pendingContents.Remove(subscription))
            {
                // Step one: the item ids; their contents are the second update.
                if (json is not JsonElement refs || refs.Member("itemRefs") is not { ValueKind: JsonValueKind.Array })
                {
                    return Failed(subscription);
                }

                List<string> ids = [.. refs.Array("itemRefs").Select(static entry => entry.String("id")).OfType<string>()];
                if (ids.Count == 0)
                {
                    return Available(subscription, RemoteItems.Result([], source.Sources.Time.GetUtcNow()));
                }

                source._pendingContents[subscription] = ids;
                source.Update(subscription, flags | UpdateFlags.PriorityHigh);
                return null;
            }

            if (json is not JsonElement contents || contents.Member("items") is not { ValueKind: JsonValueKind.Array })
            {
                return Failed(subscription);
            }

            List<Item> items = [.. contents.Array("items").Select(JsonItem).OfType<Item>()];
            return Available(subscription, RemoteItems.Result(items, source.Sources.Time.GetUtcNow()));
        }

        public bool Unauthorized(Subscription subscription)
        {
            source._pendingContents.Remove(subscription);
            source.SessionExpired();
            return true;
        }

        private static FeedParseResult? Available(Subscription subscription, FeedParseResult? items)
        {
            if (items is not null && subscription.Node is Node node)
            {
                subscription.ParseErrors = [];
                node.IsAvailable = true;
            }

            return items;
        }

        private FeedParseResult? Failed(Subscription subscription)
        {
            subscription.Error = FetchError.Parse;
            subscription.ParseErrors = [SourcesText.Get("GoogleReaderInvalidJson")];
            if (subscription.Node is Node node)
            {
                node.IsAvailable = false;
            }

            return null;
        }
    }

    /// <summary>The server refused the token: log in again with the next update (liferea kept the dead token forever).</summary>
    private void SessionExpired()
    {
        if (LoginState == NodeSourceLoginState.Active)
        {
            ResetLogin();
        }
    }

    /// <summary>An edit to send: where, the body for an edit token, which items it is about, and what to do afterwards.</summary>
    private sealed record Edit(string Url, Func<string, string> Body, Action<bool>? Done)
    {
        public IReadOnlyList<string>? Items { get; init; }
    }
}
