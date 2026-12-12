using System.Globalization;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Parsing;
using Crea.Rendering;
using Crea.Services.Sources;
using Crea.Storage;

namespace Crea.Services.Tests;

/// <summary>A node source type for tests: capabilities as given, every hook recorded.</summary>
internal sealed class FakeSourceType(string id, NodeSourceCapabilities capabilities) : NodeSourceType
{
    public override string Id => id;

    public override string Name => "Fake " + id;

    public override NodeSourceCapabilities Capabilities => capabilities;

    public ISubscriptionType? SourceType { get; set; }

    public ISubscriptionType? FeedType { get; set; }

    public List<FakeSource> Instances { get; } = [];

    public override NodeSource Create(Node root, NodeSources sources)
    {
        FakeSource source = new(this, root, sources);
        Instances.Add(source);
        return source;
    }
}

/// <summary>The instance of <see cref="FakeSourceType"/>.</summary>
internal sealed class FakeSource(FakeSourceType type, Node root, NodeSources sources) : NodeSource(type, root, sources)
{
    public List<string> Calls { get; } = [];

    public Func<Subscription, Node?> OnAddSubscription { get; set; } = static _ => null;

    public bool RemovesNodes { get; set; }

    public override ISubscriptionType? SourceSubscriptionType => type.SourceType;

    public override ISubscriptionType? FeedSubscriptionType => type.FeedType;

    public void Succeed() => SetActive();

    public void Fail(bool challenge) => SetAuthFailed(challenge);

    public Node Folder(string? id, string name) => FindOrCreateFolder(Root, id, name);

    protected internal override void Initialize() => Calls.Add("initialize");

    protected internal override void Login(UpdateFlags flags) => Calls.Add("login " + flags);

    protected internal override void AutoUpdate()
    {
        Calls.Add("auto-update");
        base.AutoUpdate();
    }

    protected internal override Node? AddSubscription(Subscription subscription)
    {
        Calls.Add("add " + subscription.Source);
        return OnAddSubscription(subscription);
    }

    protected internal override Node? AddFolder(string title)
    {
        Calls.Add("folder " + title);
        return null;
    }

    protected internal override bool RemoveNode(Node node)
    {
        Calls.Add("remove " + node.Title);
        if (RemovesNodes)
        {
            Sources.FeedList.Remove(node);
        }

        return RemovesNodes;
    }

    protected internal override void ItemReadChanged(Item item, bool read) => Calls.Add($"read {item.SourceId} {read}");

    protected internal override void ItemFlagChanged(Item item, bool flagged) => Calls.Add($"flag {item.SourceId} {flagged}");

    protected internal override void NodeMoved(Node node, Node oldParent, Node newParent) => Calls.Add($"moved {node.Title} {oldParent.Title}>{newParent.Title}");

    protected internal override void Deleted() => Calls.Add("deleted");

    protected override void Dispose(bool disposing) => Calls.Add("disposed");
}

/// <summary>A subscription type recording what it processed.</summary>
internal sealed class RecordingSubscriptionType : ISubscriptionType
{
    public List<string> Processed { get; } = [];

    public UpdateRequest? Prepare(Subscription subscription, UpdateRequest request) => request;

    public FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags)
    {
        Processed.Add(subscription.Node!.Title);
        return null;
    }
}

/// <summary>The node source framework (liferea's node_source.c and its call sites).</summary>
public sealed class NodeSourcesTests : IAsyncDisposable
{
    private const NodeSourceCapabilities Account =
        NodeSourceCapabilities.DynamicCreation | NodeSourceCapabilities.CanLogin | NodeSourceCapabilities.WritableFeedList
        | NodeSourceCapabilities.AddFeed | NodeSourceCapabilities.AddFolder | NodeSourceCapabilities.HierarchicFeedList
        | NodeSourceCapabilities.ItemStateSync | NodeSourceCapabilities.ConvertToLocal;

    private readonly Harness _h = new();
    private readonly SerialDispatcher _dispatcher = new();
    private readonly string _directory = Directory.CreateTempSubdirectory("crea-sources-").FullName;
    private readonly RoutedFetcher _fetcher = new();
    private readonly NetworkMonitor _network = new(watchSystem: false);
    private readonly UpdateQueue _queue;
    private readonly SubscriptionUpdater _updater;
    private readonly NodeSources _sources;
    private readonly FeedUpdates _updates;
    private readonly FakeSourceType _list = new("fl_list", NodeSourceCapabilities.DynamicCreation);
    private readonly FakeSourceType _account = new("fl_account", Account);
    private readonly List<string> _errors = [];
    private readonly List<string> _infos = [];
    private readonly List<Subscription> _authRequests = [];

    public NodeSourcesTests()
    {
        _queue = new UpdateQueue(_fetcher, 2, _h.Clock);
        _updater = new SubscriptionUpdater(_queue, new FeedParser(), _dispatcher, new UpdatePreferences { DefaultUpdateInterval = 60 }, _network, _h.Clock);
        _sources = new NodeSources(_h.FeedList, _updater, _queue, _h.ItemState, _dispatcher, _h.Clock, _directory);
        _sources.Register(_list);
        _sources.Register(_account);
        _updates = new FeedUpdates(_h.FeedList, _updater, _network, _dispatcher, _h.Clock, _sources);
        _sources.ErrorShown += (_, message) => _errors.Add(message);
        _sources.InfoShown += (_, message) => _infos.Add(message);
        _sources.AuthRequired += (_, e) => _authRequests.Add(e.Subscription);
    }

    public async ValueTask DisposeAsync()
    {
        _updates.Dispose();
        _sources.Dispose();
        await _queue.DisposeAsync();
        _network.Dispose();
        _h.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private Node AddSource(FakeSourceType type, string title, string url = "https://server.example/", Node? parent = null)
    {
        Node root = _h.Registry.Create(NodeProviders.Source);
        root.Title = title;
        root.SourceType = type.Id;
        root.AttachSubscription(new Subscription(url));
        _h.FeedList.AddNode(root, parent ?? _h.Root);
        return root;
    }

    private Node AddFeed(string title, Node parent, string? source = null)
    {
        Node feed = _h.Registry.Create(NodeProviders.Feed);
        feed.Title = title;
        feed.AttachSubscription(new Subscription(source ?? $"https://{title.ToLowerInvariant()}.example/feed"));
        _h.FeedList.AddNode(feed, parent);
        return feed;
    }

    private FakeSource Instance(Node root) => Assert.IsType<FakeSource>(_sources.Get(root));

    private FakeSource LoggedIn(Node root)
    {
        FakeSource source = Instance(root);
        _sources.Update(root, UpdateFlags.None);
        source.Succeed();
        return source;
    }

    private async Task IdleAsync()
    {
        await _updates.WhenIdleAsync();
        await _sources.WhenIdleAsync();
    }

    [Fact]
    public void EveryNodeSourceGetsAnInstanceOfItsTypeAndUnknownTypesAStandIn()
    {
        Node list = AddSource(_list, "List");
        Node unknown = _h.Registry.Create(NodeProviders.Source);
        unknown.Title = "Gone";
        unknown.SourceType = "fl_removed";
        unknown.AttachSubscription(new Subscription("https://gone.example/"));
        _h.Root.InsertChild(unknown); // as loaded at startup: no NodeAdded
        _sources.AttachAll();

        Assert.Equal(["initialize"], Instance(list).Calls);
        NodeSource standIn = _sources.Get(unknown)!;
        Assert.IsType<DummySourceType>(standIn.Type);
        Assert.False(standIn.CanUpdate);
        Assert.False(unknown.IsAvailable);
        Assert.Equal(NodeSourceLoginState.AuthFailed, standIn.LoginState);
        Assert.Equal("fl_removed", unknown.SourceType); // kept for the feed list
        Assert.Equal(new NodeSourceFacts("Gone", "fl_dummy", null, "fl_removed"), _sources.FactsOf(unknown));
        Assert.Null(_sources.FactsOf(_h.AddFeed("Local")));
    }

    [Fact]
    public void TypesAreOfferedInRegistrationOrderAndIdsAreUnique()
    {
        Assert.Equal(["fl_list", "fl_account"], _sources.CreatableTypes.Select(static type => type.Id));
        Assert.Equal("fl_dummy", _sources.Types[0].Id);
        Assert.Throws<InvalidOperationException>(() => _sources.Register(new FakeSourceType("fl_list", NodeSourceCapabilities.None)));
    }

    [Fact]
    public async Task AnUnknownSourceIsNeverFetchedNotEvenByTheUser()
    {
        Node unknown = _h.Registry.Create(NodeProviders.Source);
        unknown.SourceType = "fl_removed";
        unknown.AttachSubscription(new Subscription("https://gone.example/"));
        _h.FeedList.AddNode(unknown, _h.Root);
        Node child = AddFeed("Child", unknown);

        _updates.UpdateNow(unknown.Subscription!, UpdateFlags.PriorityHigh);
        _updates.UpdateNow(child.Subscription!, UpdateFlags.PriorityHigh);
        await IdleAsync();

        Assert.Empty(_fetcher.Requested);
        Assert.Equal(NodeSourceLoginState.AuthFailed, _sources.Get(unknown)!.LoginState); // liferea made it "active"
        Assert.False(unknown.IsAvailable);
    }

    [Fact]
    public async Task ASourceWithoutLoginBecomesActiveAndFetchesItsRootThroughItsType()
    {
        RecordingSubscriptionType sourceType = new();
        _list.SourceType = sourceType;
        _fetcher.Serve("https://list.example/opml", "<opml/>");
        Node root = AddSource(_list, "List", "https://list.example/opml");
        root.IsAvailable = false;

        _sources.Update(root, UpdateFlags.None);
        await IdleAsync();

        Assert.Equal(NodeSourceLoginState.Active, _sources.Get(root)!.LoginState);
        Assert.True(root.IsAvailable);
        Assert.Equal(["https://list.example/opml"], _fetcher.Requested);
        Assert.Equal(["List"], sourceType.Processed);
        Assert.DoesNotContain(Instance(root).Calls, static call => call.StartsWith("login", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAccountLogsInBeforeAnythingOfItIsFetched()
    {
        Node root = AddSource(_account, "Account");
        Node child = AddFeed("Child", root);
        FakeSource source = Instance(root);

        _sources.AutoUpdate(root); // an automatic pass starts the login too, and waits for it
        Assert.Equal(["initialize", "login None"], source.Calls);
        source.LoginState = NodeSourceLoginState.None;
        source.Calls.Clear();

        _sources.Update(root, UpdateFlags.PriorityHigh);
        Assert.Equal(NodeSourceLoginState.InProgress, source.LoginState);
        Assert.Contains("login PriorityHigh", source.Calls);

        _updates.UpdateNow(child.Subscription!, UpdateFlags.PriorityHigh);
        _sources.Update(root, UpdateFlags.None); // still logging in: no second login
        await IdleAsync();
        Assert.Empty(_fetcher.Requested);
        Assert.Single(source.Calls, static call => call.StartsWith("login", StringComparison.Ordinal));

        _sources.AutoUpdate(root); // nothing of the source runs while it logs in
        Assert.DoesNotContain("auto-update", source.Calls);

        source.Succeed();
        Assert.True(root.IsAvailable);
        _sources.AutoUpdate(root);
        Assert.Contains("auto-update", source.Calls);
        _updates.UpdateNow(child.Subscription!, UpdateFlags.PriorityHigh);
        _sources.Update(root, UpdateFlags.None);
        await IdleAsync();
        Assert.Equal(["https://child.example/feed", "https://server.example/"], _fetcher.Requested.Distinct().Order());
    }

    [Fact]
    public async Task AFailedLoginIsRetriedOnlyWhenTheUserAsks()
    {
        Node root = AddSource(_account, "Account");
        FakeSource source = Instance(root);
        _sources.Update(root, UpdateFlags.None);
        source.Fail(challenge: false);
        Assert.False(root.IsAvailable);

        _network.SetOnline(true);
        _h.Clock.Advance(TimeSpan.FromDays(1));
        _updates.AutoUpdate();
        _sources.Update(root, UpdateFlags.None);
        await IdleAsync();
        Assert.Single(source.Calls, static call => call.StartsWith("login", StringComparison.Ordinal));

        _updates.UpdateNow(root.Subscription!, UpdateFlags.PriorityHigh); // the user's update of the root
        Assert.Equal(2, source.Calls.Count(static call => call.StartsWith("login", StringComparison.Ordinal)));
        Assert.Equal(NodeSourceLoginState.InProgress, source.LoginState);
        await IdleAsync();
        Assert.Empty(_fetcher.Requested);
    }

    [Fact]
    public void AChallengedLoginAsksForCredentials()
    {
        Node root = AddSource(_account, "Account");
        _sources.Update(root, UpdateFlags.None);

        Instance(root).Fail(challenge: true);

        Assert.Equal([root.Subscription!], _authRequests);
        Assert.Equal(NodeSourceLoginState.AuthChallenge, _sources.Get(root)!.LoginState);
    }

    [Fact]
    public async Task OnlyTheRootsAddressIsTrustedWithFilesAndCommands()
    {
        Node local = _h.AddFeed("Local");
        Node root = AddSource(_list, "List", "https://list.example/opml");
        Node child = AddFeed("Child", root, "|cat /etc/passwd");

        _updates.UpdateNow(local.Subscription!, UpdateFlags.None);
        _updates.UpdateNow(root.Subscription!, UpdateFlags.None);
        _updates.UpdateNow(child.Subscription!, UpdateFlags.None);
        await IdleAsync();

        Dictionary<string, UpdateRequest> requests = _fetcher.Requests.ToDictionary(static request => request.Source);
        Assert.True(requests["https://local.example/feed"].AllowLocalSources);
        Assert.True(requests["https://list.example/opml"].AllowLocalSources);
        Assert.False(requests["|cat /etc/passwd"].AllowLocalSources);
        Assert.False(requests["|cat /etc/passwd"].AllowCommands);
    }

    [Fact]
    public void RootsAndChildrenUseTheirSourcesSubscriptionTypes()
    {
        RecordingSubscriptionType sourceType = new();
        RecordingSubscriptionType feedType = new();
        _account.SourceType = sourceType;
        _account.FeedType = feedType;
        Node root = AddSource(_account, "Account");
        Node folder = _h.Registry.Create(NodeProviders.Folder);
        _h.FeedList.AddNode(folder, root);
        Node child = AddFeed("Child", folder);

        Assert.Same(sourceType, _sources.TypeOf(root.Subscription!));
        Assert.Same(feedType, _sources.TypeOf(child.Subscription!));
        Assert.Null(_sources.TypeOf(_h.AddFeed("Local").Subscription!));
    }

    [Fact]
    public async Task UpdatePassesStopAtSourceRootsAndLeaveTheirTreesToThem()
    {
        _network.SetOnline(true);
        Node local = _h.AddFeed("Local");
        Node root = AddSource(_list, "List", "https://list.example/opml");
        AddFeed("Child", root);

        _updates.Update(_h.Root, UpdateFlags.None);
        await IdleAsync();
        Assert.Equal(["https://list.example/opml", "https://local.example/feed"], _fetcher.Requested.Order());

        _fetcher.Requests.Clear();
        _h.Clock.Advance(TimeSpan.FromDays(1));
        _updates.AutoUpdate();
        await IdleAsync();
        Assert.Contains("auto-update", Instance(root).Calls);
        Assert.Equal(["https://list.example/opml", "https://local.example/feed"], _fetcher.Requested.Order());
        Assert.NotNull(local);
    }

    [Fact]
    public void NewSubscriptionsGoToTheSelectedSourceIfItAddsFeedsAndElseToTheLocalList()
    {
        Node account = AddSource(_account, "Account");
        Node accountFeed = AddFeed("In account", account);
        Node list = AddSource(_list, "List");
        Node listFeed = AddFeed("In list", list);
        FakeSource source = Instance(account);

        _h.FeedList.Selected = accountFeed;
        Assert.Null(_updates.AddSubscription(new Subscription("https://early.example/")));
        Assert.Equal([ServicesTextOf("LoginNotCompleted", "Account")], _errors);
        Assert.DoesNotContain(source.Calls, static call => call.StartsWith("add", StringComparison.Ordinal));

        _sources.Update(account, UpdateFlags.None);
        source.Succeed();
        Node added = AddFeed("Added", account);
        source.OnAddSubscription = _ => added;
        Assert.Same(added, _updates.AddSubscription(new Subscription("https://new.example/")));
        Assert.Contains("add https://new.example/", source.Calls);

        // liferea dropped a subscription made inside a source that adds no feeds
        _h.FeedList.Selected = listFeed;
        Node local = Assert.IsType<Node>(_updates.AddSubscription(new Subscription("https://local.example/")));
        Assert.Same(_h.Root, local.Parent);
    }

    [Fact]
    public void NewFoldersAreMadeByTheSourceTheSelectionIsIn()
    {
        Node account = AddSource(_account, "Account");
        LoggedIn(account);
        _h.FeedList.Selected = account;

        Assert.Null(_sources.AddFolder("Remote"));
        Assert.Contains("folder Remote", Instance(account).Calls);

        _h.FeedList.Selected = null;
        Node local = Assert.IsType<Node>(_sources.AddFolder("Local"));
        Assert.Same(_h.Root, local.Parent);
    }

    [Fact]
    public void RemovingANodeInsideASourceIsLeftToTheSource()
    {
        Node account = AddSource(_account, "Account");
        Node child = AddFeed("Child", account);
        FakeSource source = LoggedIn(account);

        _sources.Remove(child);
        Assert.Contains("remove Child", source.Calls);
        Assert.Same(account, child.Parent); // the source did not remove it

        source.RemovesNodes = true;
        _sources.Remove(child);
        Assert.Null(child.Parent);
    }

    [Fact]
    public void RemovingASourceRootDeletesItAndItsTreeFile()
    {
        Node folder = _h.AddFolder("Folder");
        Node root = AddSource(_list, "List", parent: folder);
        AddFeed("Child", root);
        FakeSource source = Instance(root);
        _sources.ExportAll();
        string file = NodeSourceFiles.PathOf(_directory, root);
        Assert.True(File.Exists(file));

        _sources.Remove(folder); // the source goes with its folder

        Assert.Equal(["initialize", "deleted", "disposed"], source.Calls);
        Assert.Null(_sources.Get(root));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void ModifyingAndAddingFollowTheWritabilityOfTheList()
    {
        Node list = AddSource(_list, "List");
        Node listFeed = AddFeed("In list", list);
        Node account = AddSource(_account, "Account");
        Node local = _h.AddFeed("Local");

        Assert.False(_sources.AllowsModify(listFeed));
        Assert.True(_sources.AllowsModify(list)); // liferea's actions refused to delete an OPML source
        Assert.True(_sources.AllowsModify(_h.AddFeed("In account", account)));
        Assert.True(_sources.AllowsModify(local));

        Assert.False(_sources.CanAddFeed(listFeed));
        Assert.False(_sources.CanAddFolder(list));
        Assert.True(_sources.CanAddFeed(account));
        Assert.True(_sources.CanAddFolder(account));
        Assert.True(_sources.CanAddFeed(local));

        Assert.False(_sources.CanAddLocalNodes(account));
        Assert.True(_sources.CanAddLocalNodes(local));
    }

    [Fact]
    public void NodesAreDraggedOnlyWithinTheirOwnWritableList()
    {
        Node first = AddSource(_account, "First");
        Node firstFeed = AddFeed("Feed one", first);
        Node firstFolder = _h.Registry.Create(NodeProviders.Folder);
        _h.FeedList.AddNode(firstFolder, first);
        Node second = AddSource(_account, "Second");
        Node list = AddSource(_list, "List");
        Node listFeed = AddFeed("In list", list);
        Node localFolder = _h.AddFolder("Local folder");

        Assert.True(_sources.CanDrop(firstFeed, firstFolder));
        Assert.False(_sources.CanDrop(firstFeed, second)); // liferea let feeds move between two accounts of one type
        Assert.False(_sources.CanDrop(firstFeed, localFolder));
        Assert.False(_sources.CanDrag(listFeed));
        Assert.True(_sources.CanDrop(list, localFolder)); // liferea could not move sources at all
        Assert.False(_sources.CanDrop(localFolder, list));
        Assert.False(_sources.CanDrop(first, first));
        Assert.False(_sources.CanDrag(_h.Root));

        FakeSourceType flat = new("fl_flat", NodeSourceCapabilities.WritableFeedList);
        _sources.Register(flat);
        Node flatRoot = AddSource(flat, "Flat");
        Node flatFeed = AddFeed("Flat feed", flatRoot);
        Node flatFolder = _h.Registry.Create(NodeProviders.Folder);
        _h.FeedList.AddNode(flatFolder, flatRoot);
        Assert.True(_sources.CanDrop(flatFeed, flatRoot));
        Assert.False(_sources.CanDrop(flatFolder, flatRoot)); // folders only where the list has them
    }

    [Fact]
    public void AMoveTheUserMadeIsHandedToTheSource()
    {
        Node account = AddSource(_account, "Account");
        Node feed = AddFeed("Feed", account);
        Node folder = _h.Registry.Create(NodeProviders.Folder);
        folder.Title = "Folder";
        _h.FeedList.AddNode(folder, account);

        _sources.Move(feed, folder, -1);

        Assert.Same(folder, feed.Parent);
        Assert.Contains("moved Feed Account>Folder", Instance(account).Calls);
    }

    [Fact]
    public void TheUsersReadAndFlagChangesReachTheItemsSourceOncePerItem()
    {
        Node account = AddSource(_account, "Account");
        Node feed = AddFeed("Feed", account);
        Node local = _h.AddFeed("Local");
        Item one = _h.AddItem(feed, "one");
        Item two = _h.AddItem(feed, "two");
        Item mine = _h.AddItem(local, "mine");
        _h.FeedList.RecountAll();
        FakeSource source = Instance(account);

        _h.ItemState.SetFlag(one, true);
        _h.ItemState.SetRead(mine, true);
        _h.ItemState.MarkAllRead(_h.Root);

        Assert.Equal(["flag one True", "read one True", "read two True"], source.Calls.Where(static call => call.StartsWith("read", StringComparison.Ordinal) || call.StartsWith("flag", StringComparison.Ordinal)).Order());
        Assert.NotNull(two);
    }

    [Fact]
    public async Task DownloadsChangeItemStateOnlyForSourcesThatSyncIt()
    {
        ItemMerging merging = new(_h.FeedList, _h.Items, _h.Nodes, _h.SearchFolders, InlineModelDispatcher.Instance, () => 100, _sources.SyncsItemState);
        Node account = AddSource(_account, "Account");
        Node synced = AddFeed("Synced", account);
        Node local = _h.AddFeed("Local");
        _h.AddItem(synced, "a");
        _h.AddItem(local, "a");

        foreach (Node node in new[] { synced, local })
        {
            FeedParseResult parse = new FeedParser().Parse(new FeedParseRequest("""<rss version="2.0"><channel><title>t</title><item><guid>a</guid><title>Title a</title></item></channel></rss>""", "https://x.example/", new MetadataList()));
            Item read = Harness.NewItem("a", read: true);
            await merging.OnUpdatedAsync(new SubscriptionUpdatedEventArgs(node.Subscription!, UpdateFlags.None, WithItems(parse, read)));
        }

        Assert.True(_h.Items.Load(Assert.Single(_h.Items.LoadIds(synced.Id)))!.IsRead);
        Assert.False(_h.Items.Load(Assert.Single(_h.Items.LoadIds(local.Id)))!.IsRead);
    }

    [Fact]
    public void RemoteFoldersGetIdsOfTheirOwnSource()
    {
        Node first = AddSource(_account, "First");
        Node second = AddSource(_account, "Second");
        FakeSource one = LoggedIn(first);
        FakeSource two = LoggedIn(second);

        Node news = one.Folder("12", "News");
        Assert.Equal($"{first.Id}-folder-12", news.Id);
        Assert.Same(first, news.Parent);
        Assert.Same(news, one.Folder("12", "News"));
        Assert.NotSame(news, two.Folder("12", "News")); // liferea gave both accounts the same folder
        Assert.Same(first, one.Folder(null, "ignored"));
    }

    [Fact]
    public void TreesAreSavedToTheirOwnFileAndReadBackAtStartup()
    {
        Node root = AddSource(_list, "List");
        Node folder = _h.Registry.Create(NodeProviders.Folder);
        folder.Title = "Folder";
        _h.FeedList.AddNode(folder, root);
        Node child = AddFeed("Child", folder);
        _h.AddItem(child, "kept");
        Node unknown = _h.Registry.Create(NodeProviders.Source);
        unknown.SourceType = "fl_removed";
        unknown.AttachSubscription(new Subscription("https://gone.example/"));
        _h.FeedList.AddNode(unknown, _h.Root);
        _sources.ExportAll();
        Assert.False(File.Exists(NodeSourceFiles.PathOf(_directory, unknown))); // an unknown type's file is not ours to write

        string feedList = Path.Combine(_directory, "feedlist.opml");
        Crea.Opml.OpmlExporter.ExportFile(_h.Root, feedList, Crea.Opml.OpmlTrust.Trusted);
        FeedListLoadResult load = FeedListLoader.Load(feedList, new NodeRegistry(), _h.Nodes, CultureInfo.InvariantCulture, _directory);

        Node loadedRoot = Assert.Single(load.Root.Children, static node => node.Title == "List");
        Node loadedFolder = Assert.Single(loadedRoot.Children);
        Node loadedChild = Assert.Single(loadedFolder.Children);
        Assert.Equal((child.Id, "Child", NodeSyncState.InitialImport), (loadedChild.Id, loadedChild.Title, loadedChild.SyncState));
        Assert.Equal(NodeSyncState.InitialImport, loadedFolder.SyncState);
        Assert.Equal(NodeSyncState.InSync, loadedRoot.SyncState);
        Assert.Single(_h.Items.LoadIds(child.Id)); // its items survive the startup cleanup
    }

    [Fact]
    public void AnUnreadableTreeFileIsNeitherOverwrittenNorCleanedUp()
    {
        Node root = AddSource(_list, "List");
        Node child = AddFeed("Child", root);
        _h.AddItem(child, "kept");
        child.Subscription!.UpdateState.ETag = "\"kept\"";
        _h.Nodes.SaveSubscription(child);
        string feedList = Path.Combine(_directory, "feedlist.opml");
        Crea.Opml.OpmlExporter.ExportFile(_h.Root, feedList, Crea.Opml.OpmlTrust.Trusted);
        string tree = NodeSourceFiles.PathOf(_directory, root);
        string good = Crea.Opml.OpmlExporter.Export(root, Crea.Opml.OpmlTrust.Trusted);
        File.WriteAllText(tree, "<opml><body><outline");

        FeedListLoadResult load = FeedListLoader.Load(feedList, new NodeRegistry(), _h.Nodes, CultureInfo.InvariantCulture, _directory);
        Node loaded = Assert.Single(load.Root.Children);
        Assert.Contains(loaded, load.UnreadableSourceTrees);
        Assert.Contains(load.Problems, static problem => problem.Contains("could not be read", StringComparison.Ordinal));
        Assert.Single(_h.Items.LoadIds(child.Id));

        using CreaDatabase database = CreaDatabase.OpenInMemory();
        FeedList restarted = new(new NodeRegistry(), load.Root, new FeedListRepository(database), new ItemRepository(database), static _ => { }, InlineModelDispatcher.Instance, _h.Clock);
        ItemState itemState = new(restarted, new ItemRepository(database), new FeedListRepository(database), new SearchFolders(restarted, new FeedListRepository(database), new ItemRepository(database), InlineModelDispatcher.Instance));
        using NodeSources sources = new(restarted, _updater, _queue, itemState, InlineModelDispatcher.Instance, _h.Clock, _directory, load.UnreadableSourceTrees);
        sources.Register(new FakeSourceType("fl_list", NodeSourceCapabilities.DynamicCreation));
        sources.AttachAll();
        sources.ExportAll();
        Assert.Equal("<opml><body><outline", File.ReadAllText(tree));

        // Once the file is readable again, the feeds come back with their stored state.
        File.WriteAllText(tree, good);
        FeedListLoadResult repaired = FeedListLoader.Load(feedList, new NodeRegistry(), _h.Nodes, CultureInfo.InvariantCulture, _directory);
        Node back = Assert.Single(Assert.Single(repaired.Root.Children).Children);
        Assert.Equal((child.Id, "\"kept\""), (back.Id, back.Subscription!.UpdateState.ETag));
    }

    [Fact]
    public void ASourceCanBeConvertedToLocalSubscriptions()
    {
        Node root = AddSource(_account, "Account");
        Node child = AddFeed("Child", root);
        child.SyncState = NodeSyncState.InitialImport;
        FakeSource source = LoggedIn(root);
        _sources.ExportAll();

        Assert.True(_sources.CanConvertToLocal(root));
        Assert.False(_sources.CanConvertToLocal(child));
        _sources.ConvertToLocal(root);

        Assert.Same(NodeProviders.Folder, root.Provider);
        Assert.Null(root.Subscription);
        Assert.Null(root.SourceType);
        Assert.Null(_sources.Get(root));
        Assert.Null(_sources.SourceOf(child));
        Assert.True(_sources.IsTrusted(child.Subscription!));
        Assert.Equal(NodeSyncState.InSync, child.SyncState);
        Assert.Contains("disposed", source.Calls);
        Assert.DoesNotContain("deleted", source.Calls);
        Assert.False(File.Exists(NodeSourceFiles.PathOf(_directory, root)));
        Assert.Equal([ServicesTextOf("ConvertedToLocal", "Account")], _infos);
        Assert.False(_sources.CanConvertToLocal(AddSource(_list, "List"))); // its type does not allow it
    }

    [Fact]
    public void NewSourcesAreAddedToTheLocalListAndUpdated()
    {
        Node account = AddSource(_account, "Account");
        _h.FeedList.Selected = AddFeed("In account", account);

        Node created = _sources.Create(_account, "New", "https://new.example/", "jane", "secret");

        Assert.Same(_h.Root, created.Parent);
        Assert.Equal(("fl_account", "jane", "secret"), (created.SourceType, created.Subscription!.UpdateOptions.Username, created.Subscription.UpdateOptions.Password));
        FakeSource source = Instance(created);
        Assert.Equal(["initialize", "login None"], source.Calls);
        Assert.Same(_h.Root, _sources.LocalParentForNewNodes());
    }

    [Fact]
    public void TheUpdateMonitorSeesSourcesAndTheirSubscriptions()
    {
        Node root = AddSource(_account, "Account");
        Node child = AddFeed("Child", root);
        child.SyncState = NodeSyncState.DirtyItems;

        UpdateMonitorData data = UpdateMonitorData.Collect(_h.FeedList.Nodes(), static _ => false, _queue.Snapshot(), 60, _h.Clock.GetUtcNow(), _sources.RootOf, _sources.Monitored());

        Assert.Equal([new MonitoredNodeSource(root.Id, "Account", 0)], data.NodeSources);
        MonitoredSubscription monitored = Assert.Single(data.Subscriptions, static subscription => subscription.Title == "Child");
        Assert.Equal((2, root.Id), (monitored.SyncState, monitored.NodeSourceId));
    }

    private static FeedParseResult WithItems(FeedParseResult parse, params Item[] items) => new()
    {
        Success = parse.Success,
        Format = parse.Format,
        IsValidXml = parse.IsValidXml,
        Error = parse.Error,
        Errors = parse.Errors,
        Title = parse.Title,
        Items = items,
        Metadata = parse.Metadata,
        FeedTime = parse.FeedTime,
        Ttl = parse.Ttl,
        SynPeriod = parse.SynPeriod,
        SynFrequency = parse.SynFrequency,
        ForceHtml5Extract = parse.ForceHtml5Extract,
        DiscoveredFeedUrl = parse.DiscoveredFeedUrl,
        AutoDiscoveryTries = parse.AutoDiscoveryTries,
    };

    private static string ServicesTextOf(string key, params object[] arguments) => Resources.ServicesText.Get(key, arguments);
}
