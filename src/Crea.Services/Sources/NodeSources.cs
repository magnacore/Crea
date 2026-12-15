using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Rendering;
using Crea.Services.Resources;

namespace Crea.Services.Sources;

/// <summary>
/// The node sources in the feed list (liferea's node_source.c): the registered types, one
/// <see cref="NodeSource"/> per source root, their login state, their tree files, and where the
/// rest of Crea asks them first: updates (as the updater's <see cref="ISubscriptionPolicy"/>), new
/// subscriptions and folders, removals, moves, and the user's read and flag changes. The tree
/// outside any node source is liferea's default source, which needs no instance. Model thread.
/// </summary>
public sealed class NodeSources : ISubscriptionPolicy, IDisposable
{
    private readonly List<NodeSourceType> _types = [];
    private readonly Dictionary<Node, NodeSource> _instances = [];
    private readonly HashSet<Node> _unreadableTrees;
    private readonly List<Task> _work = [];
    private readonly Func<int> _defaultMaxItems;
    private FeedUpdates? _updates;

    /// <summary>Creates the manager and hooks it into the updater, the feed list and the item state.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="updater">Updates subscriptions; this becomes its policy.</param>
    /// <param name="queue">The update queue, for a source's own requests.</param>
    /// <param name="itemState">The user's item changes.</param>
    /// <param name="dispatcher">Runs work on the model thread.</param>
    /// <param name="time">The clock.</param>
    /// <param name="dataDirectory">Crea's data folder, holding the tree files.</param>
    /// <param name="unreadableTrees">Sources whose tree file could not be read at startup: never overwritten.</param>
    /// <param name="defaultMaxItems">Reads the <c>maxitemcount</c> setting (how many items a feed keeps); 100 when null.</param>
    public NodeSources(FeedList feedList, SubscriptionUpdater updater, UpdateQueue queue, ItemState itemState, IModelDispatcher dispatcher, TimeProvider time, string dataDirectory, IEnumerable<Node>? unreadableTrees = null, Func<int>? defaultMaxItems = null)
    {
        _defaultMaxItems = defaultMaxItems ?? (static () => 100);
        FeedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        Updater = updater ?? throw new ArgumentNullException(nameof(updater));
        Queue = queue ?? throw new ArgumentNullException(nameof(queue));
        ItemState = itemState ?? throw new ArgumentNullException(nameof(itemState));
        Dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        Time = time ?? throw new ArgumentNullException(nameof(time));
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        DataDirectory = dataDirectory;
        _unreadableTrees = [.. unreadableTrees ?? []];
        Register(new DummySourceType());

        updater.Policy = this;
        feedList.NodeAdded += (_, node) => Attach(node);
        feedList.NodeRemoved += (_, node) => Detach(node);
        itemState.ReadChanged += (_, change) => SourceOfItem(change.Item)?.ItemReadChanged(change.Item, change.Value);
        itemState.FlagChanged += (_, change) => SourceOfItem(change.Item)?.ItemFlagChanged(change.Item, change.Value);
    }

    /// <summary>Raised with an error for the user (liferea's ui_show_error_box).</summary>
    public event EventHandler<string>? ErrorShown;

    /// <summary>Raised with a message for the user (liferea's ui_show_info_box).</summary>
    public event EventHandler<string>? InfoShown;

    /// <summary>Raised when a login failed and the user is to be asked for credentials (liferea's AUTH_CHALLENGE auth dialog).</summary>
    public event EventHandler<SubscriptionEventArgs>? AuthRequired;

    /// <summary>The feed list.</summary>
    public FeedList FeedList { get; }

    /// <summary>Updates subscriptions.</summary>
    public SubscriptionUpdater Updater { get; }

    /// <summary>The update queue, for requests a source sends itself (logins, state changes); give the root as owner so removing it cancels them.</summary>
    public UpdateQueue Queue { get; }

    /// <summary>Item state.</summary>
    public ItemState ItemState { get; }

    /// <summary>Runs work on the model thread.</summary>
    public IModelDispatcher Dispatcher { get; }

    /// <summary>The clock.</summary>
    public TimeProvider Time { get; }

    /// <summary>Crea's data folder, holding the tree files.</summary>
    public string DataDirectory { get; }

    /// <summary>How many items a feed keeps by default (the <c>maxitemcount</c> setting), for sources that ask their server for that many.</summary>
    public int DefaultMaxItems => _defaultMaxItems();

    /// <summary>The registered types, in registration order (the order of the "Select source" dialog).</summary>
    public IReadOnlyList<NodeSourceType> Types => _types;

    /// <summary>The types the user can create (liferea's NODE_SOURCE_CAPABILITY_DYNAMIC_CREATION), in registration order.</summary>
    public IEnumerable<NodeSourceType> CreatableTypes => _types.Where(static type => type.Has(NodeSourceCapabilities.DynamicCreation));

    /// <summary>The node sources in the feed list.</summary>
    public IReadOnlyCollection<NodeSource> All => _instances.Values;

    /// <summary>Registers a type; its sources in the feed list are attached by <see cref="AttachAll"/>.</summary>
    /// <param name="type">The type.</param>
    /// <exception cref="InvalidOperationException">A type with the same id is registered.</exception>
    public void Register(NodeSourceType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (FindType(type.Id) is not null)
        {
            throw new InvalidOperationException($"A node source type with id {type.Id} is already registered.");
        }

        _types.Add(type);
    }

    /// <summary>The registered type with an id.</summary>
    /// <param name="id">The type id.</param>
    /// <returns>The type, or null.</returns>
    public NodeSourceType? FindType(string? id) => _types.FirstOrDefault(type => type.Id == id);

    /// <summary>Creates the instance of every node source in the feed list (liferea's node_source_import at startup). Call once the types are registered.</summary>
    public void AttachAll()
    {
        foreach (Node node in FeedList.Nodes().ToList())
        {
            Attach(node);
        }
    }

    /// <summary>The node source a node is the root of.</summary>
    /// <param name="root">The node.</param>
    /// <returns>The source, or null when the node is no node source root.</returns>
    public NodeSource? Get(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return _instances.GetValueOrDefault(root);
    }

    /// <summary>The node source a node belongs to (liferea's node->source): its own when it is a root, else its nearest root above.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The source, or null for the local feed list (liferea's default source).</returns>
    public NodeSource? SourceOf(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (_instances.TryGetValue(current, out NodeSource? source))
            {
                return source;
            }
        }

        return null;
    }

    /// <summary>
    /// The node source a node is managed by as an entry of a list: for a source root the source
    /// around it, as liferea's popup menu (not its actions) decided; for anything else <see cref="SourceOf"/>.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The source, or null for the local feed list.</returns>
    public NodeSource? OwnerOf(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return _instances.ContainsKey(node) ? (node.Parent is Node parent ? SourceOf(parent) : null) : SourceOf(node);
    }

    // ---- Updates ---------------------------------------------------------------------------

    /// <summary>
    /// Updates a node source (liferea's node_source_update): logs in first if needed, then fetches
    /// the root's subscription whatever its interval; the source updates its tree from there.
    /// </summary>
    /// <param name="root">The node source root.</param>
    /// <param name="flags">The update flags; only <see cref="UpdateFlags.PriorityHigh"/> retries a failed login.</param>
    public void Update(Node root, UpdateFlags flags)
    {
        if (Get(root) is NodeSource source && source.Subscription is Subscription subscription && EnsureLogin(source, flags))
        {
            RequireUpdates().Submit(subscription, flags);
        }
    }

    /// <summary>An automatic update pass reached a node source (liferea's node_source_auto_update): logs in if needed, then lets the source update what is due.</summary>
    /// <param name="root">The node source root.</param>
    public void AutoUpdate(Node root)
    {
        if (Get(root) is NodeSource source && EnsureLogin(source, UpdateFlags.None))
        {
            source.AutoUpdate();
        }
    }

    /// <summary>
    /// Whether a manual update of a subscription is to retry its source's login instead (liferea's
    /// subscription_update for a source root whose login failed).
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="flags">The update flags.</param>
    /// <returns>True when the login was retried and the update is not to run.</returns>
    public bool RetriesLogin(Subscription subscription, UpdateFlags flags)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (!flags.HasFlag(UpdateFlags.PriorityHigh) || subscription.Node is not Node node || Get(node) is not NodeSource source
            || source.LoginState is not (NodeSourceLoginState.AuthFailed or NodeSourceLoginState.AuthChallenge))
        {
            return false;
        }

        Update(node, flags);
        return true;
    }

    /// <inheritdoc />
    public bool MayUpdate(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (subscription.Node is not Node node || SourceOf(node) is not NodeSource source)
        {
            return true;
        }

        return source.CanUpdate
            && (!source.Type.Has(NodeSourceCapabilities.CanLogin) || source.LoginState == NodeSourceLoginState.Active);
    }

    /// <inheritdoc />
    public bool IsTrusted(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);

        // The root's address is what the user typed; everything below came from the server.
        return subscription.Node is not Node node || SourceOf(node) is not NodeSource source || source.Root == node;
    }

    /// <inheritdoc />
    public ISubscriptionType? TypeOf(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (subscription.Node is not Node node || SourceOf(node) is not NodeSource source)
        {
            return null;
        }

        return source.Root == node ? source.SourceSubscriptionType : source.FeedSubscriptionType;
    }

    /// <summary>Whether downloads for a node may change read and flag state (liferea's NODE_SOURCE_CAPABILITY_ITEM_STATE_SYNC).</summary>
    /// <param name="node">The node merged into.</param>
    /// <returns>True below a source that syncs item state.</returns>
    public bool SyncsItemState(Node node) => SourceOf(node)?.Type.Has(NodeSourceCapabilities.ItemStateSync) == true;

    // ---- Structure ------------------------------------------------------------------------

    /// <summary>
    /// Creates a node source (liferea's on_new_node_source and on_opml_source_selected): a root
    /// titled <paramref name="title"/> with the server or document address and credentials,
    /// added to the local feed list where new nodes go, then updated.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="title">The title in the feed list.</param>
    /// <param name="url">The server or document address.</param>
    /// <param name="username">The account's user name, or null.</param>
    /// <param name="password">The account's password, or null.</param>
    /// <returns>The root.</returns>
    public Node Create(NodeSourceType type, string title, string url, string? username = null, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(url);
        Node root = FeedList.Registry.Create(NodeProviders.Source);
        root.Title = title;
        root.SourceType = type.Id;
        Subscription subscription = new(url);
        subscription.UpdateOptions.Username = username;
        subscription.UpdateOptions.Password = password;
        root.AttachSubscription(subscription);
        AddLocal(root);
        Update(root, UpdateFlags.None);
        return root;
    }

    /// <summary>Where nodes that only the local feed list can hold go: <see cref="FeedList.ParentForNewNodes"/>, or the root when that is inside a node source.</summary>
    /// <returns>The parent.</returns>
    public Node LocalParentForNewNodes()
    {
        Node parent = FeedList.ParentForNewNodes();
        return SourceOf(parent) is null ? parent : FeedList.Root;
    }

    /// <summary>
    /// Subscribes where new nodes go (liferea's feedlist_add_subscription): inside a node source
    /// that adds feeds, it does so (once logged in); otherwise <see cref="FeedUpdates.AddSubscription"/>
    /// adds it to the local feed list.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="node">The new node, or null when the source adds it later or the login is not done.</param>
    /// <returns>True when a node source took the subscription.</returns>
    public bool TryAddSubscription(Subscription subscription, out Node? node)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        node = null;
        if (SourceOf(FeedList.ParentForNewNodes()) is not NodeSource source || !source.Type.Has(NodeSourceCapabilities.AddFeed))
        {
            return false;
        }

        if (IsLoggedIn(source))
        {
            node = source.AddSubscription(subscription);
        }

        return true;
    }

    /// <summary>
    /// Creates a folder where new nodes go (liferea's feedlist_add_folder): in the local feed list,
    /// or through the node source the selection is in.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <returns>The folder, or null when the source creates none (now).</returns>
    public Node? AddFolder(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (SourceOf(FeedList.ParentForNewNodes()) is not NodeSource source)
        {
            return FeedList.AddFolder(title);
        }

        return IsLoggedIn(source) ? source.AddFolder(title) : null;
    }

    /// <summary>
    /// Removes a node the user chose to delete (liferea's feedlist_remove_node): a node inside a
    /// source is left to the source; the local feed list and source roots are removed at once.
    /// </summary>
    /// <param name="node">The node.</param>
    public void Remove(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (SourceOf(node) is NodeSource source && source.Root != node)
        {
            if (IsLoggedIn(source))
            {
                source.RemoveNode(node);
            }

            return;
        }

        FeedList.Remove(node);
    }

    /// <summary>Whether the user may delete or edit a node (liferea's allowModify): its list must be writable.</summary>
    /// <param name="node">The node.</param>
    /// <returns>True in the local feed list and in writable sources.</returns>
    public bool AllowsModify(Node node) => IsWritable(OwnerOf(node));

    /// <summary>Whether "New Subscription" may add below the node (liferea's allowModify and node_can_add_child_feed).</summary>
    /// <param name="node">The selected node.</param>
    /// <returns>True when the node's list takes feeds.</returns>
    public bool CanAddFeed(Node node) => SourceOf(node) is not NodeSource source
        || source.Type.Has(NodeSourceCapabilities.WritableFeedList | NodeSourceCapabilities.AddFeed);

    /// <summary>Whether "New Folder" may add below the node (liferea's allowModify and node_can_add_child_folder).</summary>
    /// <param name="node">The selected node.</param>
    /// <returns>True when the node's list takes folders.</returns>
    public bool CanAddFolder(Node node) => SourceOf(node) is not NodeSource source
        || source.Type.Has(NodeSourceCapabilities.WritableFeedList | NodeSourceCapabilities.AddFolder);

    /// <summary>Whether search folders, news bins and node sources may be added with the node selected (liferea: only in the local feed list).</summary>
    /// <param name="node">The selected node.</param>
    /// <returns>True in the local feed list.</returns>
    public bool CanAddLocalNodes(Node node) => SourceOf(node) is null;

    /// <summary>Whether a node source can be converted to local subscriptions (its type allows it; unknown types too, as their page says).</summary>
    /// <param name="node">The node.</param>
    /// <returns>True for such a source root.</returns>
    public bool CanConvertToLocal(Node node) =>
        Get(node) is NodeSource source && (source.Type.Has(NodeSourceCapabilities.ConvertToLocal) || source.Type is DummySourceType);

    /// <summary>Whether a node may be dragged (liferea's ui_dnd drag check): its list must be writable.</summary>
    /// <param name="node">The node.</param>
    /// <returns>True when it may be dragged.</returns>
    public bool CanDrag(Node node) => node != FeedList.Root && IsWritable(OwnerOf(node));

    /// <summary>
    /// Whether a dragged node may go into <paramref name="newParent"/> (liferea's
    /// ui_dnd_feed_drop_possible): never into itself, only within its own list (liferea compared
    /// types, so feeds moved between two accounts of one type), only where that list is writable,
    /// and folders only where it has folders.
    /// </summary>
    /// <param name="node">The dragged node.</param>
    /// <param name="newParent">The drop parent.</param>
    /// <returns>True when the drop is allowed.</returns>
    public bool CanDrop(Node node, Node newParent)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(newParent);
        if (node == newParent || node.IsAncestorOf(newParent) || !CanDrag(node))
        {
            return false;
        }

        NodeSource? target = SourceOf(newParent);
        if (target != OwnerOf(node) || !IsWritable(target))
        {
            return false;
        }

        return target is null || !FeedList.IsFolderLike(node) || target.Type.Has(NodeSourceCapabilities.HierarchicFeedList);
    }

    /// <summary>
    /// Moves a node the user dragged (liferea's feedlist_node_was_moved, interactive): then tells
    /// its source, which may sync the move.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="newParent">The new parent.</param>
    /// <param name="position">The insert position, or -1 for the end.</param>
    public void Move(Node node, Node newParent, int position)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(newParent);
        if (node.Parent is not Node oldParent)
        {
            return;
        }

        FeedList.Move(node, newParent, position);
        if (SourceOf(newParent) is NodeSource source && source.Root != node)
        {
            source.NodeMoved(node, oldParent, newParent);
        }
    }

    /// <summary>
    /// "Convert To Local Subscriptions..." (liferea's node_source_convert_to_local, which crashed in
    /// 2.0.4): stops the source's work, turns its root into a plain folder and its feeds into plain
    /// feeds, deletes its tree file and tells the user.
    /// </summary>
    /// <param name="root">The node source root.</param>
    public void ConvertToLocal(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!CanConvertToLocal(root) || Get(root) is not NodeSource source)
        {
            return;
        }

        source.LoginState = NodeSourceLoginState.Migrate;
        if (source.Subscription is Subscription subscription)
        {
            Updater.Cancel(subscription);
        }

        Queue.CancelByOwner(root);
        foreach (Node node in Descendants(root))
        {
            node.SyncState = NodeSyncState.InSync;
            if (node.Subscription is Subscription child)
            {
                Updater.Cancel(child);
            }

            Queue.CancelByOwner(node);
        }

        _instances.Remove(root);
        source.Dispose();
        root.IsAvailable = true;
        FeedList.ConvertToFolder(root);
        DeleteTree(root);
        FeedList.ScheduleSave();
        InfoShown?.Invoke(this, ServicesText.Get("ConvertedToLocal", root.Title));
    }

    /// <summary>What the node page says about a node's source (liferea's node_source_to_json): only for nodes in a node source.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The facts, or null in the local feed list.</returns>
    public NodeSourceFacts? FactsOf(Node node)
    {
        if (SourceOf(node) is not NodeSource source)
        {
            return null;
        }

        int? state = source.Type.Has(NodeSourceCapabilities.CanLogin) ? (int)source.LoginState : null;
        return new NodeSourceFacts(source.Root.Title, source.Type.Id, state, source.Type is DummySourceType ? source.Root.SourceType : null);
    }

    /// <summary>The node sources as the update monitor lists them (liferea's feedlist_to_json nodeSources).</summary>
    /// <returns>Id, title and login state of each, in feed list order.</returns>
    public IReadOnlyList<MonitoredNodeSource> Monitored() =>
        [.. FeedList.Nodes().Where(_instances.ContainsKey).Select(node => new MonitoredNodeSource(node.Id, node.Title, (int)_instances[node].LoginState))];

    /// <summary>The node source root a node belongs to, for the update monitor.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The root, or null in the local feed list.</returns>
    public Node? RootOf(Node node) => SourceOf(node)?.Root;

    // ---- Persistence ----------------------------------------------------------------------

    /// <summary>Writes the tree of every node source to its file (liferea's node_source_export on each feed list save).</summary>
    public void ExportAll()
    {
        foreach (NodeSource source in _instances.Values)
        {
            ExportTree(source);
        }
    }

    /// <summary>Completes when the requests node sources sent themselves have finished (tests and shutdown).</summary>
    /// <returns>The task.</returns>
    public Task WhenIdleAsync()
    {
        lock (_work)
        {
            _work.RemoveAll(static task => task.IsCompleted);
            return Task.WhenAll([.. _work]);
        }
    }

    /// <summary>Keeps track of a request a source sent, for <see cref="WhenIdleAsync"/>.</summary>
    /// <param name="work">The request.</param>
    public void Track(Task work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_work)
        {
            _work.RemoveAll(static task => task.IsCompleted);
            if (!work.IsCompleted || work.IsFaulted)
            {
                _work.Add(work);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (NodeSource source in _instances.Values)
        {
            source.Dispose();
        }

        _instances.Clear();
    }

    // ---- What sources call ----------------------------------------------------------------

    /// <summary>Hands the update coordinator to the manager; <see cref="FeedUpdates"/> does this when it is created.</summary>
    /// <param name="updates">The update coordinator.</param>
    internal void UseUpdates(FeedUpdates updates) => _updates = updates;

    /// <summary>Updates one subscription if its interval is due.</summary>
    /// <param name="subscription">The subscription.</param>
    internal void AutoUpdateSubscription(Subscription subscription) => RequireUpdates().AutoUpdateSubscription(subscription);

    /// <summary>Shows an error to the user.</summary>
    /// <param name="message">The message.</param>
    internal void ShowError(string message) => ErrorShown?.Invoke(this, message);

    /// <summary>Updates a node and everything below it whose feed allows an update now.</summary>
    /// <param name="node">The node.</param>
    /// <param name="flags">The update flags.</param>
    internal void UpdateNode(Node node, UpdateFlags flags) => RequireUpdates().Update(node, flags);

    /// <summary>Starts an update of one subscription whatever its interval.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="flags">The update flags.</param>
    internal void SubmitUpdate(Subscription subscription, UpdateFlags flags) => RequireUpdates().Submit(subscription, flags);

    /// <summary>Updates the subscriptions below a source root whose interval is due.</summary>
    /// <param name="source">The source.</param>
    internal void AutoUpdateTree(NodeSource source)
    {
        FeedUpdates updates = RequireUpdates();
        foreach (Node node in Descendants(source.Root).ToList())
        {
            if (node.Subscription is Subscription subscription)
            {
                updates.AutoUpdateSubscription(subscription);
            }
        }
    }

    /// <summary>Updates the subscriptions below a source root that allow it now.</summary>
    /// <param name="source">The source.</param>
    /// <param name="flags">The update flags.</param>
    internal void UpdateChildren(NodeSource source, UpdateFlags flags)
    {
        FeedUpdates updates = RequireUpdates();
        foreach (Node child in source.Root.Children.ToList())
        {
            updates.Update(child, flags);
        }
    }

    /// <summary>Changes a source's login state (liferea's node_source_set_state).</summary>
    /// <param name="source">The source.</param>
    /// <param name="state">The new state.</param>
    internal void SetState(NodeSource source, NodeSourceLoginState state)
    {
        if (source.LoginState == state)
        {
            return;
        }

        if (state == NodeSourceLoginState.Active)
        {
            source.Root.IsAvailable = true;
        }

        if (state == NodeSourceLoginState.AuthFailed)
        {
            source.Root.IsAvailable = false;
        }

        source.LoginState = state;
        if (state == NodeSourceLoginState.AuthChallenge && source.Subscription is Subscription subscription)
        {
            AuthRequired?.Invoke(this, new SubscriptionEventArgs(subscription, UpdateFlags.PriorityHigh));
        }

        if (source.Root.Parent is not null)
        {
            FeedList.NodeWasUpdated(source.Root);
        }
    }

    /// <summary>The folder for a remote folder id below a source, created if missing.</summary>
    internal Node FindOrCreateFolder(NodeSource source, Node parent, string? id, string name)
    {
        if (id is null)
        {
            return source.Root;
        }

        string folderId = $"{source.Root.Id}-folder-{id}";
        if (FeedList.Find(folderId) is Node existing && SourceOf(existing) == source)
        {
            return existing;
        }

        Node folder = FeedList.Registry.Create(NodeProviders.Folder);
        FeedList.Registry.TryChangeId(folder, folderId);
        folder.Title = name;
        FeedList.AddNode(folder, parent);
        return folder;
    }

    /// <summary>Moves a node into a folder of its source, without telling the source (liferea's node_source_update_folder).</summary>
    internal void MoveToFolder(NodeSource source, Node node, Node? folder)
    {
        Node target = folder ?? source.Root;
        if (node.Parent != target && IsLoggedIn(source))
        {
            FeedList.Move(node, target, -1);
        }
    }

    /// <summary>Writes a source's tree file, unless it belongs to an unknown type or could not be read.</summary>
    internal void ExportTree(NodeSource source)
    {
        if (source.ExportsTree && !_unreadableTrees.Contains(source.Root) && source.Root.Parent is not null)
        {
            NodeSourceFiles.Export(DataDirectory, source.Root);
        }
    }

    // ---- Internals -------------------------------------------------------------------------

    /// <summary>
    /// liferea's node_source_ensure_login: a failed login is retried only by the user; a source
    /// that needs no login becomes active; one that does starts logging in and is not updated yet.
    /// </summary>
    private bool EnsureLogin(NodeSource source, UpdateFlags flags)
    {
        // liferea let a manual update make an unknown source "active" though nothing could update.
        if (!source.CanUpdate)
        {
            return false;
        }

        if (source.LoginState is NodeSourceLoginState.AuthFailed or NodeSourceLoginState.AuthChallenge)
        {
            if (!flags.HasFlag(UpdateFlags.PriorityHigh))
            {
                return false;
            }

            SetState(source, NodeSourceLoginState.None);
        }

        if (source.LoginState == NodeSourceLoginState.None)
        {
            if (source.Type.Has(NodeSourceCapabilities.CanLogin))
            {
                SetState(source, NodeSourceLoginState.InProgress);
                source.Login(flags);
                return false;
            }

            SetState(source, NodeSourceLoginState.Active);
        }

        return source.LoginState != NodeSourceLoginState.InProgress;
    }

    /// <summary>liferea's node_source_is_logged_in: types that log in must have finished, or the user is told to wait.</summary>
    private bool IsLoggedIn(NodeSource source)
    {
        if (!source.Type.Has(NodeSourceCapabilities.CanLogin))
        {
            return true;
        }

        if (source.LoginState != NodeSourceLoginState.Active)
        {
            ErrorShown?.Invoke(this, ServicesText.Get("LoginNotCompleted", source.Root.Title));
            return false;
        }

        return true;
    }

    private static bool IsWritable(NodeSource? source) => source is null || source.Type.Has(NodeSourceCapabilities.WritableFeedList);

    private NodeSource? SourceOfItem(Item item) => FeedList.Find(item.NodeId) is Node node ? SourceOf(node) : null;

    private void AddLocal(Node node)
    {
        Node parent = FeedList.ParentForNewNodes();
        if (SourceOf(parent) is null)
        {
            FeedList.AddNode(node);
        }
        else
        {
            FeedList.AddNode(node, FeedList.Root);
        }
    }

    /// <summary>Creates the instance for a node source root that has none (startup, a new source, an imported one).</summary>
    private void Attach(Node node)
    {
        if (!ReferenceEquals(node.Provider, NodeProviders.Source) || _instances.ContainsKey(node))
        {
            return;
        }

        NodeSourceType type = FindType(node.SourceType) ?? FindType(DummySourceType.TypeId)!;
        NodeSource source = type.Create(node, this);
        _instances.Add(node, source);
        source.Initialize();
    }

    /// <summary>A node source root left the feed list (liferea's node_source_remove): the source cleans up, its tree file goes.</summary>
    private void Detach(Node node)
    {
        if (!_instances.Remove(node, out NodeSource? source))
        {
            return;
        }

        source.Deleted();
        source.Dispose();
        if (!_unreadableTrees.Contains(node))
        {
            DeleteTree(node);
        }
    }

    private void DeleteTree(Node root)
    {
        try
        {
            NodeSourceFiles.Delete(DataDirectory, root);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorShown?.Invoke(this, exception.Message);
        }
    }

    private FeedUpdates RequireUpdates() =>
        _updates ?? throw new InvalidOperationException("No FeedUpdates was created for these node sources.");

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (Node child in node.Children)
        {
            yield return child;
            foreach (Node descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
