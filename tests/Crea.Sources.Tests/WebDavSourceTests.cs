using System.Text;
using Crea.Core.Model;
using Crea.Net;
using Crea.Services.Sources;
using Crea.Sources.WebDav;

namespace Crea.Sources.Tests;

/// <summary>A fake WebDAV server below <see cref="Base"/>, as in liferea's tests/webdav_source.c.</summary>
internal sealed class FakeDav
{
    public const string Base = "https://dav.example/dav";
    public const string Collection = Base + "/Liferea%20Sync";
    public const string Feed = "https://dav.example/feeds/test.atom";

    private readonly HashSet<string> _collections = new(StringComparer.Ordinal) { Base };

    public FakeDav(FakeServer server)
    {
        server.Fallback = Answer;
        server.Serve(Feed, """
            <feed xmlns="http://www.w3.org/2005/Atom"><id>urn:feed</id><title>Test feed</title><updated>2026-01-01T00:00:00Z</updated>
            <entry><id>urn:1</id><title>One</title><updated>2026-01-01T00:00:00Z</updated><link href="http://localhost/1"/></entry></feed>
            """);
    }

    public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

    public Dictionary<(string Method, string Url), int> Failures { get; } = [];

    public string Password { get; set; } = "pass";

    public int IndexMisses { get; private set; }

    public List<(string Method, string Url)> Log { get; } = [];

    public bool HasCollection(string url) => _collections.Contains(url.TrimEnd('/'));

    public string? Index => Files.GetValueOrDefault(Collection + "/index.json");

    public void SetIndex(string nodes)
    {
        _collections.Add(Collection);
        Files[Collection + "/index.json"] = "{\"nodes\":[" + nodes + "]}";
    }

    public static string FolderEntry(string id, string title, string? parent = null) =>
        $"{{\"type\":\"folder\",\"id\":\"{id}\",\"title\":\"{title}\"{(parent is null ? string.Empty : $",\"parent\":\"{parent}\"")}}}";

    public static string FeedEntry(string id, string title, string? parent, long mtime, string source = Feed) =>
        $"{{\"type\":\"feed\",\"id\":\"{id}\",\"title\":\"{title}\"{(parent is null ? string.Empty : $",\"parent\":\"{parent}\"")},\"source\":\"{source}\",\"feed_mtime\":{mtime},\"state_mtime\":{mtime}}}";

    public int Count(string method, string suffix) => Log.Count(entry => entry.Method == method && entry.Url.EndsWith(suffix, StringComparison.Ordinal));

    private static UpdateResult Status(UpdateRequest request, int status, string body = "") =>
        new() { Source = request.Source, HttpStatus = status, Data = Encoding.UTF8.GetBytes(body) };

    private UpdateResult? Answer(UpdateRequest request)
    {
        string url = request.Source;
        if (!url.StartsWith(Base, StringComparison.Ordinal))
        {
            return null;
        }

        Log.Add((request.Method, url));
        if (request.AuthValue != "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("user:" + Password)))
        {
            return Status(request, 401);
        }

        if (Failures.TryGetValue((request.Method, url), out int failure))
        {
            Failures.Remove((request.Method, url));
            return Status(request, failure);
        }

        string key = url.TrimEnd('/');
        string parent = key[..key.LastIndexOf('/')];
        switch (request.Method)
        {
            case "MKCOL":
                if (_collections.Contains(key))
                {
                    return Status(request, 405);
                }

                if (!_collections.Contains(parent))
                {
                    return Status(request, 409);
                }

                _collections.Add(key);
                return Status(request, 201);
            case "PUT":
                if (!_collections.Contains(parent))
                {
                    return Status(request, 409);
                }

                bool existed = Files.ContainsKey(key);
                Files[key] = request.PostData ?? string.Empty;
                return Status(request, existed ? 204 : 201);
            case "DELETE":
                if (_collections.Remove(key))
                {
                    foreach (string file in Files.Keys.Where(file => file.StartsWith(key + "/", StringComparison.Ordinal)).ToList())
                    {
                        Files.Remove(file);
                    }

                    return Status(request, 204);
                }

                return Files.Remove(key) ? Status(request, 204) : Status(request, 404);
            default:
                if (Files.TryGetValue(key, out string? body))
                {
                    return Status(request, 200, body);
                }

                if (key.EndsWith("/index.json", StringComparison.Ordinal))
                {
                    IndexMisses++;
                }

                return Status(request, 404);
        }
    }
}

/// <summary>WebDAV Sync (liferea's webdav_source*.c); cases 1–15 port liferea's tests/webdav_source.c.</summary>
public sealed class WebDavSourceTests : IAsyncDisposable
{
    private readonly SourceFixture _f = new(new WebDavSourceType());
    private readonly FakeDav _dav;
    private readonly long _remoteTime;

    public WebDavSourceTests()
    {
        _dav = new FakeDav(_f.Server);
        _remoteTime = _f.H.Clock.GetUtcNow().ToUnixTimeSeconds() + 1000;
    }

    public async ValueTask DisposeAsync() => await _f.DisposeAsync();

    private NodeSourceType Type => _f.Sources.FindType(WebDavSourceType.TypeId)!;

    private NodeSource Source(Node root) => _f.Sources.Get(root)!;

    private async Task<Node> StartAsync(string password = "pass")
    {
        Node root = _f.Sources.Create(Type, "WebDAV", FakeDav.Base, "user", password);
        await _f.IdleAsync();
        return root;
    }

    private async Task UpdateAsync(Node root, UpdateFlags flags = UpdateFlags.None)
    {
        _f.Sources.Update(root, flags);
        await _f.IdleAsync();
    }

    private async Task WaitAsync(TimeSpan delay)
    {
        _f.H.Clock.Advance(delay);
        await _f.IdleAsync();
    }

    private static Node? ById(Node root, string id) => SourceFixture.Below(root).FirstOrDefault(node => node.Id == id || node.Subscription?.Metadata.Get(WebDavSourceType.FeedIdKey) == id);

    /// <summary>A source root as loaded at startup with a stored tree.</summary>
    private Node Loaded(params Node[] children)
    {
        Node root = _f.H.Registry.Create(NodeProviders.Source);
        root.Title = "WebDAV";
        root.SourceType = WebDavSourceType.TypeId;
        root.AttachSubscription(new Subscription(FakeDav.Base) { UpdateOptions = { Username = "user", Password = "pass" } });
        foreach (Node child in children)
        {
            root.InsertChild(child);
        }

        _f.H.Root.InsertChild(root);
        _f.Sources.AttachAll();
        return root;
    }

    private Node NewFeed(string id, string title, NodeSyncState state = NodeSyncState.InitialImport)
    {
        Node feed = _f.H.Registry.Create(NodeProviders.Feed);
        _f.H.Registry.TryChangeId(feed, id);
        feed.Title = title;
        feed.SyncState = state;
        feed.AttachSubscription(new Subscription(FakeDav.Feed));
        return feed;
    }

    [Fact]
    public void TheTypeIsAHierarchicWritableAccount()
    {
        Assert.Equal(("fl_webdav", "WebDAV Sync"), (Type.Id, Type.Name));
        Assert.True(Type.Has(NodeSourceCapabilities.CanLogin | NodeSourceCapabilities.AddFolder | NodeSourceCapabilities.HierarchicFeedList | NodeSourceCapabilities.WritableFeedList | NodeSourceCapabilities.ConvertToLocal));
        Assert.False(Type.Has(NodeSourceCapabilities.ItemStateSync));
    }

    [Fact] // 1
    public async Task AnEmptyAccountCreatesTheSharedFolder()
    {
        Node root = await StartAsync();

        Assert.Equal(NodeSourceLoginState.Active, Source(root).LoginState);
        Assert.True(root.IsAvailable);
        Assert.True(_dav.HasCollection(FakeDav.Collection));
        Assert.Contains("\"nodes\"", _dav.Index);
        Assert.Contains(_dav.Log, static entry => entry.Method == "MKCOL");
    }

    [Fact] // 2
    public async Task RemoteFeedsAreImported()
    {
        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1") + "," + FakeDav.FeedEntry("feed1", "Feed 1", "folder1", _remoteTime));

        Node root = await StartAsync();

        Node feed = ById(root, "feed1")!;
        Assert.Equal(("folder1", "Feed 1"), (feed.Parent!.Title, feed.Title));
        Assert.Single(_f.H.Items.LoadIds(feed.Id));
    }

    [Fact] // 3
    public async Task LocalFeedsAreUploaded()
    {
        Node root = Loaded(NewFeed("localfeed", "Local"));

        await UpdateAsync(root);
        await WaitAsync(WebDavSource.FeedDelay);

        Assert.Contains(FakeDav.Feed, _dav.Files[FakeDav.Collection + "/localfeed/node.json"]);
        Assert.True(_dav.HasCollection(FakeDav.Collection + "/localfeed"));
        Assert.Contains("\"id\":\"localfeed\"", _dav.Index);
    }

    [Fact] // 4
    public async Task AWrongPasswordFailsTheLogin()
    {
        Node root = await StartAsync("wrong");

        Assert.Equal(NodeSourceLoginState.AuthFailed, Source(root).LoginState);
        Assert.False(_dav.HasCollection(FakeDav.Collection));
        Assert.Equal((FetchError.Auth, 401), (root.Subscription!.Error, root.Subscription.HttpErrorCode));
        Assert.NotNull(root.Subscription.HttpError);
    }

    [Fact] // 5
    public async Task AFailedLoginIsRetriedOnlyByTheUser()
    {
        Node root = await StartAsync("wrong");
        root.Subscription!.UpdateOptions.Password = "pass";
        _dav.Log.Clear();

        _f.H.Clock.Advance(TimeSpan.FromDays(1));
        _f.Updates.AutoUpdate();
        await _f.IdleAsync();
        Assert.Equal(NodeSourceLoginState.AuthFailed, Source(root).LoginState);
        Assert.Empty(_dav.Log);

        _f.Updates.UpdateNow(root.Subscription, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();
        Assert.Equal(NodeSourceLoginState.Active, Source(root).LoginState);
        Assert.Equal(FetchError.None, root.Subscription.Error);
    }

    [Fact] // 6
    public async Task AFailingFolderCreationFailsTheLogin()
    {
        _dav.Failures[("MKCOL", FakeDav.Collection + "/")] = 500;

        Node root = await StartAsync();

        Assert.Equal(NodeSourceLoginState.AuthFailed, Source(root).LoginState);
        Assert.False(root.IsAvailable);
        Assert.Equal((FetchError.Net, 500), (root.Subscription!.Error, root.Subscription.HttpErrorCode));
    }

    [Fact] // 7
    public async Task TheFirstIndexIsUploadedBeforeItIsRead()
    {
        Node root = await StartAsync();

        Assert.NotNull(_dav.Index);
        Assert.Equal(1, _dav.IndexMisses);
        Assert.Equal(FetchError.None, root.Subscription!.Error);
    }

    [Fact] // 8
    public async Task AFeedAddedRemotelyAppears()
    {
        Node root = await StartAsync();

        _dav.SetIndex(FakeDav.FeedEntry("feed2", "Feed 2", null, _remoteTime));
        await UpdateAsync(root);

        Node feed = ById(root, "feed2")!;
        Assert.Same(root, feed.Parent);
        Assert.Single(_f.H.Items.LoadIds(feed.Id));
    }

    [Fact] // 9
    public async Task AFeedAddedHereIsUploaded()
    {
        Node root = await StartAsync();
        await WaitAsync(WebDavSource.StateDelay); // the index from the start is in
        _f.H.FeedList.Selected = root;

        Node feed = _f.Updates.AddSubscription(new Subscription(FakeDav.Feed))!;
        await _f.IdleAsync();
        await WaitAsync(WebDavSource.FeedDelay);

        Assert.Contains(FakeDav.Feed, _dav.Files[$"{FakeDav.Collection}/{feed.Id}/node.json"]);
        Assert.Contains("urn:1", _dav.Files[$"{FakeDav.Collection}/{feed.Id}/state.json"]);
        Assert.Contains($"\"id\":\"{feed.Id}\"", _dav.Index);
        Assert.Contains(FakeDav.Feed.Replace("/", "\\u002F", StringComparison.Ordinal), _dav.Index!.Replace("/", "\\u002F", StringComparison.Ordinal));
    }

    [Fact] // 10
    public async Task AFeedMovedRemotelyFollows()
    {
        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1") + "," + FakeDav.FolderEntry("folder2", "folder2") + "," + FakeDav.FeedEntry("feed1", "Feed 1", "folder1", _remoteTime));
        Node root = await StartAsync();

        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1") + "," + FakeDav.FolderEntry("folder2", "folder2") + "," + FakeDav.FeedEntry("feed1", "Feed 1", "folder2", _remoteTime + 10));
        await UpdateAsync(root);

        Assert.Equal("folder2", ById(root, "feed1")!.Parent!.Title);
    }

    [Fact] // 11
    public async Task AFeedMovedHereMovesInTheIndex()
    {
        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1") + "," + FakeDav.FolderEntry("folder2", "folder2") + "," + FakeDav.FeedEntry("feed1", "Feed 1", "folder1", _remoteTime));
        Node root = await StartAsync();

        _f.Sources.Move(ById(root, "feed1")!, ById(root, "folder2")!, -1);
        await _f.IdleAsync();

        Assert.Contains("\"parent\":\"folder2\"", _dav.Index);
        Assert.DoesNotContain("\"parent\":\"folder1\"", _dav.Index);
    }

    [Fact] // 12
    public async Task AFeedRemovedRemotelyGoesHereButNotItsFolder()
    {
        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1") + "," + FakeDav.FeedEntry("feed1", "Feed 1", "folder1", _remoteTime));
        Node root = await StartAsync();

        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1"));
        await UpdateAsync(root);
        await WaitAsync(WebDavSource.FeedDelay);

        Assert.Null(ById(root, "feed1"));
        Assert.NotNull(ById(root, "folder1"));
        Assert.DoesNotContain("feed1", _dav.Index);
        Assert.Equal(0, _dav.Count("PUT", "/feed1/node.json"));
    }

    [Fact] // 13
    public async Task AFolderRemovedRemotelyGoesWithItsFeed()
    {
        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1") + "," + FakeDav.FolderEntry("folder2", "folder2") + "," + FakeDav.FeedEntry("feed1", "Feed 1", "folder1", _remoteTime));
        Node root = await StartAsync();

        _dav.SetIndex(FakeDav.FolderEntry("folder2", "folder2"));
        await UpdateAsync(root);

        Assert.Null(ById(root, "feed1"));
        Assert.Null(ById(root, "folder1"));
        Assert.NotNull(ById(root, "folder2"));
        Assert.DoesNotContain("folder1", _dav.Index);
    }

    [Fact] // 14
    public async Task AFeedRemovedHereGoesFromTheSharedFolder()
    {
        _dav.SetIndex(FakeDav.FeedEntry("feed1", "Feed 1", null, _remoteTime));
        _dav.Files[FakeDav.Collection + "/feed1/node.json"] = "{}";
        _dav.HasCollection(FakeDav.Collection);
        Node root = await StartAsync();

        _f.Sources.Remove(ById(root, "feed1")!);
        await _f.IdleAsync();
        await UpdateAsync(root);

        Assert.DoesNotContain("feed1", _dav.Index);
        Assert.Equal(1, _dav.Count("DELETE", "/feed1/"));
        Assert.Null(ById(root, "feed1"));
    }

    [Fact] // 15
    public async Task AFolderRemovedHereGoesWithItsFeeds()
    {
        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1") + "," + FakeDav.FeedEntry("feed1", "Feed 1", "folder1", _remoteTime));
        Node root = await StartAsync();

        _f.Sources.Remove(ById(root, "folder1")!);
        await _f.IdleAsync();
        await UpdateAsync(root);

        Assert.DoesNotContain("folder1", _dav.Index);
        Assert.DoesNotContain("feed1", _dav.Index);
        Assert.Equal(1, _dav.Count("DELETE", "/feed1/"));
        Assert.Null(ById(root, "folder1"));
    }

    [Fact]
    public async Task IdsAreEscapedInAddresses()
    {
        _dav.SetIndex(FakeDav.FeedEntry("../escape", "Escape", null, _remoteTime));

        await StartAsync();

        Assert.Contains(_dav.Log, static entry => entry.Url == FakeDav.Collection + "/..%2Fescape/state.json"); // liferea built "/../escape/"
    }

    [Fact]
    public async Task SharedStateIsTakenBothWaysWithoutBeingSentBack()
    {
        _dav.SetIndex(FakeDav.FeedEntry("feed1", "Feed 1", null, _remoteTime));
        Node root = await StartAsync();
        Node feed = ById(root, "feed1")!;
        Item item = _f.H.Items.Load(Assert.Single(_f.H.Items.LoadIds(feed.Id)))!;
        await _f.Dispatcher.InvokeAsync(() => _f.H.ItemState.SetRead(item, true));
        await WaitAsync(WebDavSource.StateDelay);
        int uploads = _dav.Count("PUT", "/feed1/state.json");

        _dav.Files[FakeDav.Collection + "/feed1/state.json"] = "{\"urn:1\":{\"read\":false,\"flagged\":true}}";
        _dav.SetIndex(FakeDav.FeedEntry("feed1", "Feed 1", null, _remoteTime + 100));
        await UpdateAsync(root);
        await WaitAsync(WebDavSource.StateDelay);

        Item stored = _f.H.Items.Load(item.Id)!;
        Assert.Equal((false, true), (stored.IsRead, stored.IsFlagged)); // liferea never cleared read
        Assert.Equal(uploads, _dav.Count("PUT", "/feed1/state.json")); // liferea uploaded it again
    }

    [Fact]
    public async Task FeedsSharedBeforeAndGoneFromTheIndexAreRemovedAfterARestart()
    {
        Node shared = NewFeed("feed1", "Shared", NodeSyncState.InSync);
        shared.Subscription!.Metadata.Set(WebDavSourceType.FeedTimeKey, "100");
        Node root = Loaded(shared);
        _dav.SetIndex(string.Empty);

        await UpdateAsync(root);

        Assert.Null(shared.Parent); // liferea forgot what it had seen and uploaded it again
    }

    [Fact]
    public async Task CounterChangesUploadNothing()
    {
        _dav.SetIndex(FakeDav.FeedEntry("feed1", "Feed 1", null, _remoteTime));
        Node root = await StartAsync();

        _f.H.FeedList.NodeWasUpdated(ById(root, "feed1")!);
        await WaitAsync(WebDavSource.FeedDelay);

        Assert.Equal(0, _dav.Count("PUT", "/node.json"));
    }

    [Fact]
    public async Task AnUnchangedIndexIsNotUploadedAgain()
    {
        _dav.SetIndex(FakeDav.FeedEntry("feed1", "Feed 1", null, _remoteTime));
        Node root = await StartAsync();
        int puts = _dav.Count("PUT", "/index.json");

        await UpdateAsync(root);
        await UpdateAsync(root);

        Assert.Equal(puts, _dav.Count("PUT", "/index.json")); // liferea uploaded it on every update
    }

    [Fact]
    public async Task AFailedUploadIsTriedAgain()
    {
        Node root = await StartAsync();
        _f.H.FeedList.Selected = root;
        Node feed = _f.Updates.AddSubscription(new Subscription(FakeDav.Feed))!;
        await _f.IdleAsync();
        _dav.Failures[("PUT", $"{FakeDav.Collection}/{feed.Id}/state.json")] = 500;

        await WaitAsync(WebDavSource.StateDelay);
        Assert.Null(feed.Subscription!.Metadata.Get(WebDavSourceType.StateTimeKey)); // liferea marked it done first
        Assert.True(feed.SyncState.HasFlag(NodeSyncState.DirtyItems));

        Item item = _f.H.Items.Load(_f.H.Items.LoadIds(feed.Id)[0])!;
        await _f.Dispatcher.InvokeAsync(() => _f.H.ItemState.SetFlag(item, true));
        await WaitAsync(WebDavSource.StateDelay);
        Assert.NotNull(feed.Subscription.Metadata.Get(WebDavSourceType.StateTimeKey));
        Assert.Contains("\"flagged\":true", _dav.Files[$"{FakeDav.Collection}/{feed.Id}/state.json"]);
    }

    [Fact]
    public async Task RemoteRenamesAreTaken()
    {
        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1") + "," + FakeDav.FeedEntry("feed1", "Feed 1", "folder1", _remoteTime));
        Node root = await StartAsync();

        _dav.SetIndex(FakeDav.FolderEntry("folder1", "Renamed folder") + "," + FakeDav.FeedEntry("feed1", "Renamed feed", "folder1", _remoteTime + 10));
        await UpdateAsync(root);
        await WaitAsync(WebDavSource.FeedDelay);

        Assert.Equal(("Renamed feed", "Renamed folder"), (ById(root, "feed1")!.Title, ById(root, "folder1")!.Title)); // liferea kept feed titles
        Assert.Equal(0, _dav.Count("PUT", "/feed1/node.json")); // not sent back
    }

    [Fact]
    public async Task ANewFolderHereSurvivesAnUpdateBeforeItsIndexLands()
    {
        Node root = await StartAsync();
        _f.H.FeedList.Selected = root;
        _dav.Failures[("PUT", FakeDav.Collection + "/index.json")] = 500;

        Node folder = _f.Sources.AddFolder("Mine")!;
        await _f.IdleAsync();
        await UpdateAsync(root);

        Assert.Same(root, folder.Parent); // liferea deleted it
        Assert.Contains("Mine", _dav.Index);
    }

    [Fact]
    public async Task ATrailingSlashInTheAddressIsFine()
    {
        Node root = _f.Sources.Create(Type, "WebDAV", FakeDav.Base + "/", "user", "pass");
        await _f.IdleAsync();

        Assert.Equal(NodeSourceLoginState.Active, Source(root).LoginState);
        Assert.True(_dav.HasCollection(FakeDav.Collection));
    }

    [Fact]
    public async Task AFeedNeverSharedIsKeptAndShared()
    {
        _dav.SetIndex(string.Empty);
        Node local = NewFeed("unshared", "Unshared", NodeSyncState.InSync);
        Node root = Loaded(local);

        await UpdateAsync(root);

        Assert.Same(root, local.Parent); // no shared time: not removed elsewhere, just not uploaded yet
    }

    [Fact]
    public async Task IndexFoldersNeverTakeNodesOfOtherLists()
    {
        Node localFolder = _f.H.Registry.Create(NodeProviders.Folder);
        _f.H.Registry.TryChangeId(localFolder, "taken");
        localFolder.Title = "Local folder";
        _f.H.FeedList.AddNode(localFolder, _f.H.Root);
        _dav.SetIndex(FakeDav.FolderEntry("taken", "Remote folder"));

        await StartAsync();

        Assert.Same(_f.H.Root, localFolder.Parent); // liferea looked ids up everywhere
        Assert.Equal("Local folder", localFolder.Title);
    }

    [Fact]
    public async Task ARemoteFolderRenameIsAnnounced()
    {
        _dav.SetIndex(FakeDav.FolderEntry("folder1", "folder1"));
        Node root = await StartAsync();
        Node folder = ById(root, "folder1")!;
        List<Node> updated = [];
        _f.H.FeedList.NodeUpdated += (_, node) => updated.Add(node);

        _dav.SetIndex(FakeDav.FolderEntry("folder1", "Renamed"));
        await UpdateAsync(root);

        Assert.Contains(folder, updated);
    }

    [Fact]
    public async Task StateThatArrivesBeforeTheItemsIsAppliedLater()
    {
        _f.Server.Serve(FakeDav.Feed, "not yet", 404);
        _dav.SetIndex(FakeDav.FeedEntry("feed1", "Feed 1", null, _remoteTime));
        _dav.Files[FakeDav.Collection + "/feed1/state.json"] = "{\"urn:1\":{\"read\":true,\"flagged\":false}}";
        Node root = await StartAsync();
        Node feed = ById(root, "feed1")!;
        Assert.Null(feed.Subscription!.Metadata.Get(WebDavSourceType.StateTimeKey)); // liferea stored it and never applied it

        _f.Server.Serve(FakeDav.Feed, """
            <feed xmlns="http://www.w3.org/2005/Atom"><id>urn:feed</id><title>Test feed</title><updated>2026-01-01T00:00:00Z</updated>
            <entry><id>urn:1</id><title>One</title><updated>2026-01-01T00:00:00Z</updated></entry></feed>
            """);
        _f.Updates.UpdateNow(feed.Subscription, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();
        await UpdateAsync(root);

        Assert.True(_f.H.Items.Load(Assert.Single(_f.H.Items.LoadIds(feed.Id)))!.IsRead);
    }
}
