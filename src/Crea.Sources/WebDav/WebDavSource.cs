using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Crea.Core.Model;
using Crea.Net;
using Crea.Parsing;
using Crea.Services.Sources;
using Crea.Sources.Resources;

namespace Crea.Sources.WebDav;

/// <summary>"WebDAV Sync" (liferea's fl_webdav): the feed list and item state kept in a WebDAV folder, shared with other installations.</summary>
public sealed class WebDavSourceType : NodeSourceType
{
    /// <summary>liferea's type id.</summary>
    public const string TypeId = "fl_webdav";

    /// <summary>The metadata holding a feed's id in the shared folder (liferea's "feed-id").</summary>
    public const string FeedIdKey = "feed-id";

    /// <summary>The metadata holding when the shared copy of a feed last changed (liferea kept this in memory only, so a restart re-downloaded and resurrected everything).</summary>
    public const string FeedTimeKey = "webdav-feed-mtime";

    /// <summary>The metadata holding when the shared item state of a feed last changed.</summary>
    public const string StateTimeKey = "webdav-state-mtime";

    /// <summary>Registers the metadata keys, so they load.</summary>
    static WebDavSourceType()
    {
        MetadataRegistry.Default.Register(FeedIdKey, MetadataType.Text);
        MetadataRegistry.Default.Register(FeedTimeKey, MetadataType.Text);
        MetadataRegistry.Default.Register(StateTimeKey, MetadataType.Text);
    }

    /// <inheritdoc />
    public override string Id => TypeId;

    /// <inheritdoc />
    public override string Name => SourcesText.Get("WebDavName");

    /// <inheritdoc />
    public override string? AddInfo => SourcesText.Get("WebDavAddInfo");

    /// <inheritdoc />
    public override NodeSourceCapabilities Capabilities =>
        NodeSourceCapabilities.DynamicCreation | NodeSourceCapabilities.CanLogin | NodeSourceCapabilities.WritableFeedList
        | NodeSourceCapabilities.AddFeed | NodeSourceCapabilities.AddFolder | NodeSourceCapabilities.HierarchicFeedList
        | NodeSourceCapabilities.ConvertToLocal;

    /// <inheritdoc />
    public override NodeSource Create(Node root, NodeSources sources) => new WebDavSource(this, root, sources);
}

/// <summary>
/// One WebDAV sync (liferea's webdav_source*.c). The folder <c>Liferea Sync</c> below the address
/// holds <c>index.json</c> (folders and feeds), and per feed <c>&lt;id&gt;/node.json</c> and
/// <c>&lt;id&gt;/state.json</c> (read and flag state by item id), in liferea's format so both can
/// share one folder. Each update downloads the index and applies what changed; local changes are
/// uploaded after a short delay. The feeds themselves are fetched from their own addresses.
/// </summary>
public sealed class WebDavSource : RemoteSource
{
    /// <summary>The shared folder's name (liferea's).</summary>
    public const string CollectionName = "Liferea Sync";

    /// <summary>How long a changed feed waits before its node.json is uploaded (liferea's lazy delay).</summary>
    public static readonly TimeSpan FeedDelay = TimeSpan.FromSeconds(30);

    /// <summary>How long changed item state waits before its state.json is uploaded.</summary>
    public static readonly TimeSpan StateDelay = TimeSpan.FromSeconds(5);

    private readonly Dictionary<Node, ITimer> _feedTimers = [];
    private readonly Dictionary<Node, ITimer> _stateTimers = [];
    private readonly HashSet<Node> _uploading = [];
    private readonly Dictionary<Node, (string Title, Node? Parent, string? Source)> _uploaded = [];
    private string? _lastIndex;
    private bool _applyingRemote;
    private bool _disposed;

    /// <summary>Creates the instance.</summary>
    /// <param name="type">The type.</param>
    /// <param name="root">The root.</param>
    /// <param name="sources">The node source manager.</param>
    public WebDavSource(NodeSourceType type, Node root, NodeSources sources)
        : base(type, root, sources)
    {
        SourceSubscriptionType = new IndexType(this);
        sources.FeedList.NodeUpdated += OnNodeUpdated;
        sources.FeedList.NodeMoved += OnNodeMoved;
        sources.FeedList.NodeAdded += OnNodeAdded;
    }

    /// <inheritdoc />
    public override ISubscriptionType SourceSubscriptionType { get; }

    /// <summary>The shared folder's address.</summary>
    public string Collection => (Subscription?.OriginalSource ?? Subscription?.Source ?? string.Empty).TrimEnd('/') + "/" + Uri.EscapeDataString(CollectionName);

    /// <summary>Checks the shared folder (liferea's bootstrap): creates it if missing, uploads the local index if there is none, then updates.</summary>
    /// <param name="flags">The update's flags; a user's update asks for credentials on failure.</param>
    protected override void Login(UpdateFlags flags)
    {
        if (!Uri.TryCreate(Subscription?.Source, UriKind.Absolute, out Uri? address) || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
        {
            // liferea crashed later on an empty address.
            Failed(SourcesText.Get("WebDavNoAddress"), 0, flags);
            return;
        }

        Send(Dav("MKCOL", Collection + "/"), flags, made =>
        {
            if (!made.IsSuccess() && made.HttpStatus != 405)
            {
                Failed(made, flags);
                return;
            }

            Send(Dav("GET", Collection + "/index.json"), flags, index =>
            {
                if (index.HttpStatus == 401)
                {
                    Failed(index, flags);
                    return;
                }

                SetActive();
                ClearError();

                // liferea stopped here when the index could not be read, until a restart.
                void Start()
                {
                    if (Subscription is Subscription subscription)
                    {
                        Update(subscription, flags);
                    }
                }

                if (index.HttpStatus == 404)
                {
                    PutIndex(force: true, then: Start);
                }
                else
                {
                    Start();
                }
            });
        });
    }

    /// <summary>A feed where new nodes go (liferea's webdav_source_add_subscription), uploaded after the delay.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>The node.</returns>
    protected override Node? AddSubscription(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        Node feed = Sources.FeedList.Registry.Create(NodeProviders.Feed);
        feed.Title = SourcesText.Get("NewSubscription");
        feed.AttachSubscription(subscription);
        Sources.FeedList.AddNode(feed, ParentForNew());
        Update(subscription, UpdateFlags.ResetTitle | UpdateFlags.PriorityHigh);
        MarkFeedDirty(feed);
        MarkStateDirty(feed);
        PutIndex(force: false);
        return feed;
    }

    /// <summary>A folder where new nodes go (liferea's webdav_source_add_folder).</summary>
    /// <param name="title">The title.</param>
    /// <returns>The folder.</returns>
    protected override Node? AddFolder(string title)
    {
        Node folder = Sources.FeedList.Registry.Create(NodeProviders.Folder);
        folder.Title = title;

        // Not in the shared index yet: an update must not take it for removed (liferea did).
        folder.SyncState |= NodeSyncState.DirtyFeed;
        Sources.FeedList.AddNode(folder, ParentForNew());
        PutIndex(force: false);
        return folder;
    }

    /// <summary>Removes a node and its feeds' shared copies (liferea's webdav_source_remove_node): the index first, then the feed folders.</summary>
    /// <param name="node">The node.</param>
    /// <returns>True.</returns>
    protected override bool RemoveNode(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        List<string> ids = [.. FeedsBelow(node, includeSelf: true).Select(RemoteId).OfType<string>()];
        foreach (Node feed in FeedsBelow(node, includeSelf: true))
        {
            StopTimers(feed);
        }

        Sources.FeedList.Remove(node);
        PutIndex(force: false, then: () =>
        {
            foreach (string id in ids)
            {
                Send(Dav("DELETE", Collection + "/" + Uri.EscapeDataString(id) + "/"), UpdateFlags.PriorityHigh, static _ => { });
            }
        });
        return true;
    }

    /// <summary>Item state changed: uploaded after the delay (liferea's webdav_source_item_mark_read).</summary>
    /// <param name="item">The item.</param>
    /// <param name="read">The new state.</param>
    protected override void ItemReadChanged(Item item, bool read) => StateChanged(item);

    /// <summary>Item flag changed: uploaded after the delay.</summary>
    /// <param name="item">The item.</param>
    /// <param name="flagged">The new state.</param>
    protected override void ItemFlagChanged(Item item, bool flagged) => StateChanged(item);

    /// <summary>A node was moved by the user: the index says where it is now.</summary>
    /// <param name="node">The node.</param>
    /// <param name="oldParent">Where it was.</param>
    /// <param name="newParent">Where it is.</param>
    protected override void NodeMoved(Node node, Node oldParent, Node newParent)
    {
        if (node.Subscription is not null)
        {
            MarkFeedDirty(node);
        }

        PutIndex(force: false);
    }

    /// <summary>Remembers how every node of the stored tree looks, so later changes can be told from counter updates.</summary>
    protected override void Initialize()
    {
        foreach (Node node in Below(Root))
        {
            _uploaded[node] = (node.Title, node.Parent, node.Subscription?.Source);
        }
    }

    /// <summary>Feeds update on their own interval too (liferea updated them only after a changed index).</summary>
    protected override void AutoUpdate()
    {
        base.AutoUpdate();
        AutoUpdateTree();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            Sources.FeedList.NodeUpdated -= OnNodeUpdated;
            Sources.FeedList.NodeMoved -= OnNodeMoved;
            Sources.FeedList.NodeAdded -= OnNodeAdded;
            foreach (ITimer timer in _feedTimers.Values.Concat(_stateTimers.Values))
            {
                timer.Dispose();
            }

            _feedTimers.Clear();
            _stateTimers.Clear();
        }

        base.Dispose(disposing);
    }

    private static IEnumerable<Node> Below(Node node) => node.Children.SelectMany(child => (IEnumerable<Node>)[child, .. Below(child)]);

    private static long UnixTime(string? text) => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : 0;

    private IEnumerable<Node> FeedsBelow(Node node, bool includeSelf) =>
        (includeSelf ? [node, .. Below(node)] : Below(node)).Where(static child => child.Subscription is not null);

    /// <summary>A feed's id in the shared folder: its stored id, else its node id.</summary>
    private static string? RemoteId(Node feed) =>
        feed.Subscription?.Metadata.Get(WebDavSourceType.FeedIdKey) is { Length: > 0 } id ? id : feed.Subscription is null ? null : feed.Id;

    private Node ParentForNew()
    {
        Node? selected = Sources.FeedList.Selected;
        Node? folder = selected is not null && FeedListIsFolder(selected) ? selected : selected?.Parent;
        return folder is not null && Sources.SourceOf(folder) == this ? folder : Root;
    }

    private static bool FeedListIsFolder(Node node) => ReferenceEquals(node.Provider, NodeProviders.Folder) || ReferenceEquals(node.Provider, NodeProviders.Source);

    /// <summary>A WebDAV request with preemptive Basic authentication when there is a user (liferea sent none with the index download).</summary>
    private UpdateRequest Dav(string method, string url, string? body = null)
    {
        UpdateOptions? options = Subscription?.UpdateOptions;
        string? auth = options?.Username is { Length: > 0 } user
            ? "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + (options.Password ?? string.Empty)))
            : null;
        return NewRequest(url) with
        {
            Method = method,
            PostData = body,
            ContentType = body is null ? null : "application/json",
            AuthValue = auth,
        };
    }

    private void Failed(UpdateResult result, UpdateFlags flags) =>
        Failed(result.HttpStatus == 0 ? result.UpdateError ?? SourcesText.Get("WebDavCancelled") : $"HTTP {result.HttpStatus}", result.HttpStatus, flags);

    /// <summary>liferea's webdav_flow_set_error with the login outcome: credentials asked for on a user's 401.</summary>
    private void Failed(string message, int status, UpdateFlags flags)
    {
        if (Subscription is Subscription subscription)
        {
            subscription.Error = status == 401 ? FetchError.Auth : FetchError.Net;
            subscription.HttpErrorCode = status;
            subscription.HttpError = message;
        }

        Root.IsAvailable = false;
        SetAuthFailed(challenge: status == 401 && flags.HasFlag(UpdateFlags.PriorityHigh));
    }

    private void ClearError()
    {
        if (Subscription is Subscription subscription)
        {
            subscription.Error = FetchError.None;
            subscription.HttpErrorCode = 0;
            subscription.HttpError = null;
        }
    }

    // ---- Download ------------------------------------------------------------------------------

    private sealed record IndexEntry(string Type, string Id, string? Parent, string? Title, string? Source, long FeedTime, long StateTime);

    /// <summary>Reads index.json (liferea's webdav_index_parse): <c>nodes</c>, or the older <c>feeds</c>.</summary>
    private static List<IndexEntry>? ParseIndex(byte[]? data)
    {
        if (Json.Parse(data) is not JsonElement root || root.ValueKind != JsonValueKind.Object
            || (root.Member("nodes") ?? root.Member("feeds")) is not { ValueKind: JsonValueKind.Array } nodes)
        {
            return null;
        }

        List<IndexEntry> entries = [];
        foreach (JsonElement node in nodes.EnumerateArray())
        {
            if (node.ValueKind == JsonValueKind.Object && node.String("id") is { Length: > 0 } id)
            {
                entries.Add(new IndexEntry(node.String("type") ?? "feed", id, node.String("parent"), node.String("title"), node.String("source"),
                    node.Long("feed_mtime") ?? 0, node.Long("state_mtime") ?? 0));
            }
        }

        return entries;
    }

    /// <summary>Applies a downloaded index (liferea's webdav_source_feed_list download handler).</summary>
    private void ApplyIndex(List<IndexEntry> index, string text, UpdateFlags flags)
    {
        // Changes made here come from the shared folder: not to be uploaded back.
        _applyingRemote = true;
        try
        {
            ApplyIndexNow(index, text, flags);
        }
        finally
        {
            _applyingRemote = false;
        }

        foreach (Node node in Below(Root))
        {
            _uploaded[node] = (node.Title, node.Parent, node.Subscription?.Source);
        }

        PutIndex(force: false);
    }

    private void ApplyIndexNow(List<IndexEntry> index, string text, UpdateFlags flags)
    {
        _lastIndex = text;
        Dictionary<string, Node> feeds = new(StringComparer.Ordinal);
        foreach (Node feed in FeedsBelow(Root, includeSelf: false))
        {
            if (RemoteId(feed) is string id)
            {
                feeds.TryAdd(id, feed);
            }
        }

        HashSet<string> listed = new(index.Where(static entry => entry.Type != "folder").Select(static entry => entry.Id), StringComparer.Ordinal);

        // 1. Feeds removed elsewhere: shared before (they have a time), gone from the index, nothing to upload.
        foreach ((string id, Node feed) in feeds.ToList())
        {
            if (!listed.Contains(id) && UnixTime(feed.Subscription!.Metadata.Get(WebDavSourceType.FeedTimeKey)) > 0
                && !_feedTimers.ContainsKey(feed) && !_uploading.Contains(feed))
            {
                StopTimers(feed);
                Sources.FeedList.Remove(feed);
                feeds.Remove(id);
            }
        }

        // 2. Folders, in index order.
        Dictionary<string, IndexEntry> folders = index.Where(static entry => entry.Type == "folder").GroupBy(static entry => entry.Id).ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
        HashSet<Node> listedFolders = [];
        foreach (IndexEntry entry in folders.Values)
        {
            if (Folder(entry, folders, []) is Node folder)
            {
                listedFolders.Add(folder);
            }
        }

        // 3. Feeds.
        HashSet<Node> created = [];
        foreach (IndexEntry entry in index.Where(static entry => entry.Type != "folder"))
        {
            Node parent = entry.Parent is string parentId && folders.TryGetValue(parentId, out IndexEntry? folderEntry) && Folder(folderEntry, folders, []) is Node folder ? folder : Root;
            ApplyFeed(entry, parent, feeds, created);
        }

        // 4. Local feeds not shared yet (liferea checked only the top level).
        foreach (Node feed in FeedsBelow(Root, includeSelf: false))
        {
            // Still marked when the shared copy has no time yet (a time clears the mark above).
            if (feed.SyncState.HasFlag(NodeSyncState.InitialImport))
            {
                feed.SyncState &= ~NodeSyncState.InitialImport;
                MarkFeedDirty(feed);
                MarkStateDirty(feed);
            }
        }

        // 5. Folders removed elsewhere: empty, not listed, not new here.
        foreach (Node folder in Below(Root).Where(static node => ReferenceEquals(node.Provider, NodeProviders.Folder)).Reverse().ToList())
        {
            if (!listedFolders.Contains(folder) && folder.Children.Count == 0 && !folder.SyncState.HasFlag(NodeSyncState.DirtyFeed))
            {
                Sources.FeedList.Remove(folder);
            }
        }

        ExportTree();
        Root.IsAvailable = true;
        if (!flags.HasFlag(UpdateFlags.OnlyList))
        {
            foreach (Node feed in FeedsBelow(Root, includeSelf: false).Where(node => !created.Contains(node)).ToList())
            {
                UpdateNode(feed, UpdateFlags.None);
            }
        }
    }

    /// <summary>The local folder of an index folder, made, renamed or moved as needed; ids are looked up in this source only (liferea looked everywhere).</summary>
    private Node? Folder(IndexEntry entry, Dictionary<string, IndexEntry> folders, HashSet<string> path)
    {
        if (!path.Add(entry.Id))
        {
            return null; // a cycle
        }

        Node parent = entry.Parent is string parentId && folders.TryGetValue(parentId, out IndexEntry? parentEntry) && Folder(parentEntry, folders, path) is Node found ? found : Root;
        Node? folder = Sources.FeedList.Find(entry.Id);
        if (folder is not null && (Sources.SourceOf(folder) != this || !ReferenceEquals(folder.Provider, NodeProviders.Folder)))
        {
            return null;
        }

        string title = entry.Title ?? entry.Id;
        if (folder is null)
        {
            folder = Sources.FeedList.Registry.Create(NodeProviders.Folder);
            Sources.FeedList.Registry.TryChangeId(folder, entry.Id);
            folder.Title = title;
            Sources.FeedList.AddNode(folder, parent);
            _uploaded[folder] = (folder.Title, parent, null);
            return folder;
        }

        folder.SyncState &= ~NodeSyncState.DirtyFeed;
        if (folder.Title != title)
        {
            folder.Title = title;
            _uploaded[folder] = (title, folder.Parent, null);
            Sources.FeedList.NodeWasUpdated(folder); // liferea did not save the new name
        }

        if (folder.Parent != parent && !folder.IsAncestorOf(parent))
        {
            _uploaded[folder] = (title, parent, null);
            MoveToFolder(folder, parent == Root ? null : parent);
        }

        return folder;
    }

    /// <summary>One feed of the index: made, renamed, moved or re-addressed when the shared copy is newer; its state downloaded when newer.</summary>
    private void ApplyFeed(IndexEntry entry, Node parent, Dictionary<string, Node> feeds, HashSet<Node> created)
    {
        feeds.TryGetValue(entry.Id, out Node? feed);
        if (feed is null)
        {
            // The index has the address and title liferea fetched node.json for.
            if (entry.Source is not string source || source.StartsWith('|'))
            {
                return;
            }

            feed = Sources.FeedList.Registry.Create(NodeProviders.Feed);
            Sources.FeedList.Registry.TryChangeId(feed, entry.Id);
            feed.Title = entry.Title ?? source;
            Subscription subscription = new(source);
            subscription.Metadata.Set(WebDavSourceType.FeedIdKey, entry.Id);
            feed.AttachSubscription(subscription);
            Sources.FeedList.AddNode(feed, parent);
            feeds[entry.Id] = feed;
            created.Add(feed);

            // The shared title, not the feed's own: another installation chose it.
            Update(subscription, UpdateFlags.PriorityHigh);
        }

        Subscription stored = feed.Subscription!;
        if (entry.FeedTime > 0)
        {
            feed.SyncState &= ~NodeSyncState.InitialImport;
        }

        bool pending = _feedTimers.ContainsKey(feed) || _uploading.Contains(feed);
        if (!pending && (entry.FeedTime <= 0 || entry.FeedTime > UnixTime(stored.Metadata.Get(WebDavSourceType.FeedTimeKey))))
        {
            // liferea never took a new title or address of a known feed.
            if (entry.Title is string title && feed.Title != title && !created.Contains(feed))
            {
                feed.Title = title;
                Sources.FeedList.NodeWasUpdated(feed);
            }

            if (entry.Source is string source && !source.StartsWith('|') && stored.Source != source)
            {
                stored.SetSource(source);
            }

            if (feed.Parent != parent)
            {
                MoveToFolder(feed, parent == Root ? null : parent);
            }

            stored.Metadata.Set(WebDavSourceType.FeedIdKey, entry.Id);
            stored.Metadata.Set(WebDavSourceType.FeedTimeKey, entry.FeedTime.ToString(CultureInfo.InvariantCulture));
            _uploaded[feed] = (feed.Title, feed.Parent, stored.Source);
        }

        bool statePending = _stateTimers.ContainsKey(feed) || _uploading.Contains(feed);
        if (!statePending && (entry.StateTime <= 0 || entry.StateTime > UnixTime(stored.Metadata.Get(WebDavSourceType.StateTimeKey))))
        {
            Node target = feed;
            long time = entry.StateTime;
            Send(Dav("GET", Collection + "/" + Uri.EscapeDataString(entry.Id) + "/state.json"), UpdateFlags.None, result =>
            {
                if (result.IsSuccess() && Json.Parse(result.Data) is JsonElement state && state.ValueKind == JsonValueKind.Object && target.Parent is not null)
                {
                    ApplyState(target, state, time);
                }
            });
        }
    }

    /// <summary>
    /// Shared read and flag state for a feed's items (liferea's webdav state download). Each item
    /// takes the shared state both ways (liferea only ever set read and flagged), without sending it
    /// back (liferea uploaded it again).
    /// </summary>
    private void ApplyState(Node feed, JsonElement state, long time)
    {
        _applyingRemote = true;
        bool any = false;
        try
        {
            foreach (long id in Sources.ItemState.ItemIdsOf(feed))
            {
                if (Sources.ItemState.Load(id) is not Item item || item.SourceId is not { Length: > 0 } key || state.Member(key) is not JsonElement entry)
                {
                    continue;
                }

                any = true;
                if (entry.Bool("read") is bool read)
                {
                    Sources.ItemState.SetRead(item, read);
                }

                if (entry.Bool("flagged") is bool flagged)
                {
                    Sources.ItemState.SetFlag(item, flagged);
                }
            }
        }
        finally
        {
            _applyingRemote = false;
        }

        // liferea remembered the time with no items to apply it to, so the state never arrived.
        if (any && feed.Subscription is Subscription subscription)
        {
            subscription.Metadata.Set(WebDavSourceType.StateTimeKey, time.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The index as the root's update.</summary>
    private sealed class IndexType(WebDavSource source) : ISubscriptionType
    {
        public UpdateRequest? Prepare(Subscription subscription, UpdateRequest request) =>
            source.Dav("GET", source.Collection + "/index.json");

        public FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags)
        {
            if (ParseIndex(result.Data) is not List<IndexEntry> index)
            {
                source.Root.IsAvailable = false;
                subscription.Error = FetchError.Parse;
                subscription.ParseErrors = [SourcesText.Get("WebDavInvalidIndex")];
                return null;
            }

            subscription.ParseErrors = [];
            source.ApplyIndex(index, Encoding.UTF8.GetString(result.Data ?? []), flags);
            return null;
        }
    }

    // ---- Upload ------------------------------------------------------------------------------

    private void StateChanged(Item item)
    {
        if (!_applyingRemote && Sources.FeedList.Find(item.NodeId) is Node feed && feed.Subscription is not null)
        {
            MarkStateDirty(feed);
        }
    }

    /// <summary>
    /// A node's title, place or address changed: folders go into the index at once, feeds after the
    /// delay. Counter changes do nothing (liferea re-uploaded node.json for every unread count change).
    /// </summary>
    private void OnNodeUpdated(object? sender, Node node)
    {
        if (_applyingRemote || node == Root || Sources.SourceOf(node) != this)
        {
            return;
        }

        (string Title, Node? Parent, string? Source) now = (node.Title, node.Parent, node.Subscription?.Source);
        if (_uploaded.TryGetValue(node, out (string Title, Node? Parent, string? Source) before) && before == now)
        {
            return;
        }

        if (!_uploaded.ContainsKey(node))
        {
            _uploaded[node] = now;
            return;
        }

        _uploaded[node] = now;
        if (node.Subscription is not null)
        {
            MarkFeedDirty(node);
        }
        else
        {
            PutIndex(force: false);
        }
    }

    private void OnNodeAdded(object? sender, Node node)
    {
        if (Sources.SourceOf(node) == this && node != Root)
        {
            _uploaded.TryAdd(node, (node.Title, node.Parent, node.Subscription?.Source));
        }
    }

    private void OnNodeMoved(object? sender, Node node)
    {
        if (Sources.SourceOf(node) == this)
        {
            OnNodeUpdated(sender, node);
        }
    }

    private void MarkFeedDirty(Node feed)
    {
        feed.SyncState |= NodeSyncState.DirtyFeed;
        Restart(_feedTimers, feed, FeedDelay, () => Upload(feed, node: true));
    }

    private void MarkStateDirty(Node feed)
    {
        feed.SyncState |= NodeSyncState.DirtyItems;
        Restart(_stateTimers, feed, StateDelay, () => Upload(feed, node: false));
    }

    /// <summary>A trailing delay per feed: each change starts it again.</summary>
    private void Restart(Dictionary<Node, ITimer> timers, Node feed, TimeSpan delay, Action fire)
    {
        if (timers.Remove(feed, out ITimer? old))
        {
            old.Dispose();
        }

        timers[feed] = Sources.Time.CreateTimer(_ => Sources.Track(Sources.Dispatcher.InvokeAsync(() =>
        {
            if (timers.Remove(feed, out ITimer? done))
            {
                done.Dispose();
                fire();
            }
        })), null, delay, Timeout.InfiniteTimeSpan);
    }

    private void StopTimers(Node feed)
    {
        foreach (Dictionary<Node, ITimer> timers in (Dictionary<Node, ITimer>[])[_feedTimers, _stateTimers])
        {
            if (timers.Remove(feed, out ITimer? timer))
            {
                timer.Dispose();
            }
        }
    }

    /// <summary>
    /// Uploads a feed's node.json or state.json, then the index (liferea's upload flow). Its time
    /// and clean state are set only once the upload succeeded (liferea set them first, so a failed
    /// upload was never tried again).
    /// </summary>
    private void Upload(Node feed, bool node)
    {
        if (LoginState != NodeSourceLoginState.Active || feed.Parent is null || Sources.SourceOf(feed) != this || RemoteId(feed) is not string id)
        {
            return; // liferea uploaded before the login too
        }

        _uploading.Add(feed);
        string folder = Collection + "/" + Uri.EscapeDataString(id) + "/";
        Send(Dav("MKCOL", folder), UpdateFlags.None, made =>
        {
            if (!made.IsSuccess() && made.HttpStatus != 405)
            {
                UploadFailed(feed, made);
                return;
            }

            string file = node ? "node.json" : "state.json";
            Send(Dav("PUT", folder + file, node ? NodeJson(feed, id) : StateJson(feed)), UpdateFlags.None, put =>
            {
                _uploading.Remove(feed);
                if (!put.IsSuccess())
                {
                    UploadFailed(feed, put);
                    return;
                }

                if (feed.Subscription is Subscription subscription)
                {
                    string now = Sources.Time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
                    subscription.Metadata.Set(WebDavSourceType.FeedIdKey, id);
                    subscription.Metadata.Set(node ? WebDavSourceType.FeedTimeKey : WebDavSourceType.StateTimeKey, now);
                    feed.SyncState &= node ? ~NodeSyncState.DirtyFeed : ~NodeSyncState.DirtyItems;
                    _uploaded[feed] = (feed.Title, feed.Parent, subscription.Source);
                }

                PutIndex(force: true);
            });
        });
    }

    private void UploadFailed(Node feed, UpdateResult result)
    {
        _uploading.Remove(feed);
        if (result.HttpStatus == 401)
        {
            Failed(result, UpdateFlags.None);
        }
        else if (Subscription is Subscription subscription)
        {
            subscription.Error = FetchError.Net;
            subscription.HttpErrorCode = result.HttpStatus;
            subscription.HttpError = $"HTTP {result.HttpStatus}";
        }
    }

    /// <summary>Uploads the index when it differs from the shared one (liferea uploaded it on every update).</summary>
    private void PutIndex(bool force, Action? then = null)
    {
        if (LoginState != NodeSourceLoginState.Active)
        {
            return;
        }

        string index = IndexJson();
        if (!force && index == _lastIndex)
        {
            then?.Invoke();
            return;
        }

        Send(Dav("PUT", Collection + "/index.json", index), UpdateFlags.None, result =>
        {
            if (result.IsSuccess())
            {
                _lastIndex = index;
                foreach (Node folder in Below(Root).Where(static node => ReferenceEquals(node.Provider, NodeProviders.Folder)))
                {
                    folder.SyncState &= ~NodeSyncState.DirtyFeed;
                }

                then?.Invoke();
            }
        });
    }

    /// <summary>index.json: folders and feeds depth first, in liferea's format.</summary>
    private string IndexJson() => Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray("nodes");
        WriteIndex(writer, Root);
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    private void WriteIndex(Utf8JsonWriter writer, Node parent)
    {
        foreach (Node child in parent.Children)
        {
            bool folder = ReferenceEquals(child.Provider, NodeProviders.Folder);
            if (!folder && child.Subscription is null)
            {
                continue;
            }

            writer.WriteStartObject();
            writer.WriteString("type", folder ? "folder" : "feed");
            writer.WriteString("id", folder ? child.Id : RemoteId(child));
            if (parent != Root)
            {
                writer.WriteString("parent", parent.Id);
            }

            writer.WriteString("title", child.Title);
            if (!folder)
            {
                writer.WriteString("source", child.Subscription!.Source);
            }

            writer.WriteNumber("feed_mtime", folder ? 0 : UnixTime(child.Subscription!.Metadata.Get(WebDavSourceType.FeedTimeKey)));
            writer.WriteNumber("state_mtime", folder ? 0 : UnixTime(child.Subscription!.Metadata.Get(WebDavSourceType.StateTimeKey)));
            writer.WriteEndObject();
            if (folder)
            {
                WriteIndex(writer, child);
            }
        }
    }

    /// <summary>node.json: the feed (liferea's node_to_json, of which only id, title and source are read); no items.</summary>
    private static string NodeJson(Node feed, string id) => Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartObject("node");
        writer.WriteString("id", id);
        writer.WriteString("title", feed.Title);
        writer.WriteString("source", feed.Subscription?.Source);
        writer.WriteEndObject();
        writer.WriteStartArray("items");
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    /// <summary>state.json: read and flag state by item id (one entry per id: liferea wrote duplicates).</summary>
    private string StateJson(Node feed) => Write(writer =>
    {
        writer.WriteStartObject();
        HashSet<string> written = new(StringComparer.Ordinal);
        foreach (long id in Sources.ItemState.ItemIdsOf(feed))
        {
            if (Sources.ItemState.Load(id) is Item item && item.SourceId is { Length: > 0 } key && written.Add(key))
            {
                writer.WriteStartObject(key);
                writer.WriteBoolean("read", item.IsRead);
                writer.WriteBoolean("flagged", item.IsFlagged);
                writer.WriteEndObject();
            }
        }

        writer.WriteEndObject();
    });

    private static string Write(Action<Utf8JsonWriter> write)
    {
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}

/// <summary>WebDAV answer helpers.</summary>
internal static class DavResults
{
    /// <summary>A 2xx answer.</summary>
    public static bool IsSuccess(this UpdateResult result) => result.HttpStatus is >= 200 and < 300;
}
