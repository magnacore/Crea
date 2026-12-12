using System.Text.Json;
using Crea.Core.Model;
using Crea.Net;
using Crea.Services.Sources;
using Crea.Sources.TinyTinyRss;

namespace Crea.Sources.Tests;

/// <summary>A fake TinyTinyRSS <c>/api/</c> endpoint, as in liferea's tests/ttrss_source.c.</summary>
internal sealed class FakeTtrss
{
    public const string Server = "https://ttrss.example/";
    public const string Api = "https://ttrss.example/api/";
    public const string Session = "testsession";
    public const string FeedUrlBase = "http://example.com/";

    private static readonly (string Label, int Id)[] Categories = [("myfolder", 1), ("otherfolder", 2)];

    public FakeTtrss(FakeServer server) => server.Route(Api, Answer);

    /// <summary>Remote subscriptions: "feedN" → category label, or "" for none.</summary>
    public Dictionary<string, string> Remote { get; } = [];

    /// <summary>Every request body, in order.</summary>
    public List<string> Ops { get; } = [];

    public string? FailOp { get; set; }

    public bool MarkRead { get; set; }

    public Func<string, string?>? Override { get; set; }

    public string Password { get; set; } = "pass";

    public int Count(string op) => Ops.Count(body => body.Contains($"\"op\":\"{op}\"", StringComparison.Ordinal));

    private static int CategoryId(string label) => Categories.FirstOrDefault(category => category.Label == label).Id;

    private static int FeedNumber(string id) => int.Parse(id.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture);

    private static UpdateResult Respond(UpdateRequest request, string content) => FakeServer.Answer(request, $"{{\"seq\":0,\"status\":0,\"content\":{content}}}");

    private static UpdateResult Error(UpdateRequest request, string error) => FakeServer.Answer(request, $"{{\"seq\":0,\"status\":1,\"content\":{{\"error\":\"{error}\"}}}}");

    private UpdateResult Answer(UpdateRequest request)
    {
        string post = request.PostData ?? string.Empty;
        JsonElement body;
        try
        {
            body = JsonDocument.Parse(post).RootElement.Clone();
        }
        catch (JsonException)
        {
            return FakeServer.Answer(request, "bad request", 400);
        }

        lock (Ops)
        {
            Ops.Add(post);
        }

        string op = body.TryGetProperty("op", out JsonElement o) ? o.GetString() ?? string.Empty : string.Empty;
        if (op == FailOp)
        {
            return FakeServer.Answer(request, "failure", 500);
        }

        if (Override?.Invoke(op) is string overridden)
        {
            return FakeServer.Answer(request, overridden);
        }

        if (op == "login")
        {
            return Get(body, "user") == "user" && Get(body, "password") == Password
                ? Respond(request, $"{{\"session_id\":\"{Session}\",\"api_level\":8}}")
                : Error(request, "LOGIN_ERROR");
        }

        if (Get(body, "sid") != Session)
        {
            return Error(request, "NOT_LOGGED_IN");
        }

        switch (op)
        {
            case "getFeedTree":
                return Respond(request, FeedTree());
            case "getFeeds":
                return Respond(request, "[" + string.Join(",", Remote.Select(pair =>
                    $"{{\"feed_url\":\"{FeedUrlBase}{pair.Key}\",\"title\":\"Feed {pair.Key}\",\"id\":{FeedNumber(pair.Key)},\"cat_id\":{CategoryId(pair.Value)}}}")) + "]");
            case "getHeadlines":
                string feedId = Get(body, "feed_id") ?? "0";
                return Respond(request, $"[{{\"id\":{feedId}01,\"unread\":{(MarkRead ? "false" : "true")},\"marked\":false,\"updated\":1767225600,\"title\":\"One\",\"link\":\"http://localhost/1\",\"feed_id\":\"{feedId}\",\"content\":\"Content\"}}]");
            case "subscribeToFeed":
                string url = Get(body, "feed_url") ?? string.Empty;
                if (url.StartsWith(FeedUrlBase, StringComparison.Ordinal))
                {
                    Remote[url[FeedUrlBase.Length..]] = string.Empty;
                }

                return Respond(request, "{\"status\":{\"code\":1}}");
            case "unsubscribeFeed":
                Remote.Remove("feed" + Get(body, "feed_id"));
                return Respond(request, "{\"status\":\"OK\"}");
            case "updateArticle":
                return Respond(request, "{\"status\":\"OK\",\"updated\":1}");
            default:
                return Error(request, "INCORRECT_USAGE");
        }
    }

    private string FeedTree()
    {
        IEnumerable<string> items = Categories.Select(category =>
        {
            string feeds = string.Join(",", Remote.Where(pair => pair.Value == category.Label)
                .Select(pair => $"{{\"id\":\"FEED:{FeedNumber(pair.Key)}\",\"bare_id\":{FeedNumber(pair.Key)},\"name\":\"Feed {pair.Key}\",\"type\":\"feed\"}}"));
            return $"{{\"id\":\"CAT:{category.Id}\",\"bare_id\":{category.Id},\"name\":\"{category.Label}\",\"type\":\"category\",\"items\":[{feeds}]}}";
        });
        return "{\"categories\":{\"identifier\":\"id\",\"label\":\"name\",\"items\":[" + string.Join(",", items) + "]}}";
    }

    private static string? Get(JsonElement body, string name) => body.TryGetProperty(name, out JsonElement value)
        ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText()
        : null;
}

/// <summary>TinyTinyRSS (liferea's ttrss_source*.c); cases 1–13 port liferea's tests/ttrss_source.c.</summary>
public sealed class TtrssSourceTests : IAsyncDisposable
{
    private readonly SourceFixture _f = new(new TtrssSourceType());
    private readonly FakeTtrss _server;

    public TtrssSourceTests() => _server = new FakeTtrss(_f.Server);

    public async ValueTask DisposeAsync() => await _f.DisposeAsync();

    private NodeSourceType Type => _f.Sources.FindType(TtrssSourceType.TypeId)!;

    private async Task<Node> CreateAsync(string password = "pass")
    {
        Node root = _f.Sources.Create(Type, "TinyTinyRSS", FakeTtrss.Server, "user", password);
        await _f.IdleAsync();
        return root;
    }

    private async Task UpdateAsync(Node root)
    {
        _f.Sources.Update(root, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();
    }

    private static Node? Feed(Node root, string name) =>
        SourceFixture.Below(root).FirstOrDefault(node => node.Subscription?.Source == FakeTtrss.FeedUrlBase + name);

    private NodeSource Source(Node root) => _f.Sources.Get(root)!;

    [Fact]
    public void TheTypeIsAnAccountThatSyncsReadState()
    {
        Assert.Equal(("fl_ttrss", "Tiny Tiny RSS", null), (Type.Id, Type.Name, Type.ServerUrl));
        Assert.Equal(NodeSourceSetup.Account, Type.Setup);
        Assert.True(Type.Has(NodeSourceCapabilities.CanLogin | NodeSourceCapabilities.ItemStateSync | NodeSourceCapabilities.AddFeed | NodeSourceCapabilities.WritableFeedList | NodeSourceCapabilities.ConvertToLocal));
        Assert.False(Type.Has(NodeSourceCapabilities.AddFolder));
        Assert.False(Type.Has(NodeSourceCapabilities.HierarchicFeedList));
    }

    [Fact] // 1
    public async Task LoginWithAnEmptyAccount()
    {
        Node root = await CreateAsync();

        Assert.Equal(NodeSourceLoginState.Active, Source(root).LoginState);
        Assert.Equal(FakeTtrss.Session, Source(root).AuthToken);
        Assert.True(root.IsAvailable);
        Assert.Empty(root.Children); // empty categories are dropped
        Assert.All(_f.Server.Requests, static request => Assert.False(request.AllowLocalSources)); // API requests go to the web only
    }

    [Fact]
    public async Task AFeedListedTwiceIsAddedOnce()
    {
        _server.Override = op => op == "getFeeds"
            ? "{\"seq\":0,\"status\":0,\"content\":[{\"feed_url\":\"http://example.com/feed1\",\"title\":\"A\",\"id\":1,\"cat_id\":1},{\"feed_url\":\"http://example.com/feed1\",\"title\":\"B\",\"id\":1,\"cat_id\":0}]}"
            : op == "getFeedTree"
                ? "{\"seq\":0,\"status\":0,\"content\":{\"categories\":{\"items\":[{\"bare_id\":1,\"name\":\"myfolder\",\"type\":\"category\",\"items\":[]}]}}}"
                : null;

        Node root = await CreateAsync();
        await UpdateAsync(root);

        Node feed = Assert.Single(SourceFixture.Below(root), static node => node.Subscription is not null);
        Assert.Equal(("A", "myfolder"), (feed.Title, feed.Parent!.Title)); // the first entry places it
    }

    [Fact]
    public async Task NumbersSentAsTextAreRead()
    {
        _server.Remote["feed1"] = string.Empty;
        _server.Override = op => op == "getHeadlines"
            ? "{\"seq\":0,\"status\":0,\"content\":[{\"id\":\"501\",\"unread\":\"0\",\"updated\":\"1767225600\",\"title\":\"Text\"}]}"
            : null;

        Node root = await CreateAsync();

        Item item = _f.H.Items.Load(Assert.Single(_f.H.Items.LoadIds(Feed(root, "feed1")!.Id)))!;
        Assert.Equal(("501", true), (item.SourceId, item.IsRead));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1767225600), item.Time);
    }

    [Fact] // 2
    public async Task AWrongPasswordFailsTheLogin()
    {
        _server.Remote["feed1"] = "myfolder";

        Node root = await CreateAsync("wrong");

        Assert.Equal(NodeSourceLoginState.AuthFailed, Source(root).LoginState);
        Assert.False(root.IsAvailable);
        Assert.Null(Source(root).AuthToken);
        Assert.Equal(0, _server.Count("getFeedTree"));
        Assert.Null(Feed(root, "feed1"));
        Assert.Equal("LOGIN_ERROR", root.Subscription!.UpdateError);
        Assert.Empty(_f.AuthRequests); // a start-up login does not ask
    }

    [Fact] // 3
    public async Task AFailingLoginRequestFailsTheLogin()
    {
        _server.FailOp = "login";

        Node root = await CreateAsync();

        Assert.Equal(NodeSourceLoginState.AuthFailed, Source(root).LoginState);
        Assert.Null(Source(root).AuthToken);
        Assert.Equal("Login request failed with HTTP error 500", root.Subscription!.UpdateError);
    }

    [Fact] // 4
    public async Task RemoteFeedsAreImportedWithTheirFolderAndItems()
    {
        _server.Remote["feed1"] = "myfolder";

        Node root = await CreateAsync();

        Node feed = Feed(root, "feed1")!;
        Assert.Equal(("myfolder", "Feed feed1", "1"), (feed.Parent!.Title, feed.Title, feed.Subscription!.Metadata.Get(TtrssSourceType.FeedIdKey)));
        Item item = _f.H.Items.Load(Assert.Single(_f.H.Items.LoadIds(feed.Id)))!;
        Assert.Equal(("101", "One", "http://localhost/1", false), (item.SourceId, item.Title, item.Link, item.IsRead));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1767225600), item.Time);
        Assert.Equal(1, feed.UnreadCount);
        Assert.Equal(1, _server.Count("getHeadlines")); // liferea asked twice for a new feed
        Assert.Contains("http://example.com/feed1", File.ReadAllText(NodeSourceFiles.PathOf(_f.Directory, root)));
    }

    [Fact]
    public async Task AFailingFeedListLeavesTheAccountUnavailable()
    {
        _server.Remote["feed1"] = string.Empty;
        _server.FailOp = "getFeeds";

        Node root = await CreateAsync();

        Assert.False(root.IsAvailable);
        Assert.Null(Feed(root, "feed1"));
    }

    [Fact]
    public async Task AFeedTreeWithoutCategoriesLeavesTheAccountUnavailable()
    {
        _server.Override = op => op == "getFeedTree" ? "{\"seq\":0,\"status\":0,\"content\":{}}" : null;

        Node root = await CreateAsync();

        Assert.False(root.IsAvailable);
        Assert.Equal(0, _server.Count("getFeeds"));
    }

    [Fact] // 5
    public async Task AFeedWithoutFolderGoesToTheRoot()
    {
        _server.Remote["feed1"] = string.Empty;

        Node root = await CreateAsync();

        Assert.Same(root, Feed(root, "feed1")!.Parent);
    }

    [Fact] // 6
    public async Task AFailingFeedTreeKeepsTheLogin()
    {
        _server.Remote["feed1"] = "myfolder";
        _server.FailOp = "getFeedTree";

        Node root = await CreateAsync();

        Assert.Equal(NodeSourceLoginState.Active, Source(root).LoginState);
        Assert.Null(Feed(root, "feed1"));
    }

    [Fact] // 7
    public async Task TheRemoteReadStateIsTaken()
    {
        _server.Remote["feed1"] = "myfolder";
        _server.MarkRead = true;

        Node root = await CreateAsync();

        Assert.Equal(0, Feed(root, "feed1")!.UnreadCount);
    }

    [Fact] // 8
    public async Task AFeedAddedRemotelyAppearsWithTheNextUpdate()
    {
        Node root = await CreateAsync();
        _server.Remote["feed1"] = "myfolder";

        await UpdateAsync(root);

        Node feed = Feed(root, "feed1")!;
        Assert.Equal("myfolder", feed.Parent!.Title);
        Assert.Single(_f.H.Items.LoadIds(feed.Id));
    }

    [Fact] // 9
    public async Task AFeedMovedRemotelyFollows()
    {
        _server.Remote["feed1"] = "myfolder";
        Node root = await CreateAsync();
        Node feed = Feed(root, "feed1")!;

        _server.Remote["feed1"] = "otherfolder";
        await UpdateAsync(root);
        Assert.Equal("otherfolder", feed.Parent!.Title);

        _server.Remote["feed1"] = string.Empty;
        await UpdateAsync(root);
        Assert.Same(root, feed.Parent);
        Assert.Same(feed, Feed(root, "feed1"));
    }

    [Fact] // 10
    public async Task AFeedRemovedRemotelyGoesWithItsEmptyFolder()
    {
        _server.Remote["feed1"] = "myfolder";
        Node root = await CreateAsync();

        _server.Remote.Remove("feed1");
        _server.Remote["feed2"] = string.Empty;
        await UpdateAsync(root);

        Assert.Null(Feed(root, "feed1"));
        Assert.NotNull(Feed(root, "feed2"));
        Assert.Null(_f.H.FeedList.Find($"{root.Id}-folder-1"));
    }

    [Fact] // 11
    public async Task SubscribingSubscribesOnTheServer()
    {
        Node root = await CreateAsync();
        _f.H.FeedList.Selected = root;

        Assert.Null(_f.Updates.AddSubscription(new Subscription(FakeTtrss.FeedUrlBase + "feed2")));
        await _f.IdleAsync();

        Assert.Equal(1, _server.Count("subscribeToFeed"));
        Assert.Equal("2", Feed(root, "feed2")!.Subscription!.Metadata.Get(TtrssSourceType.FeedIdKey));
    }

    [Fact] // 12
    public async Task RemovingAFeedUnsubscribesOnTheServer()
    {
        _server.Remote["feed1"] = "myfolder";
        Node root = await CreateAsync();

        _f.Sources.Remove(Feed(root, "feed1")!);
        await _f.IdleAsync();

        Assert.Contains(_server.Ops, static op => op.Contains("\"op\":\"unsubscribeFeed\"", StringComparison.Ordinal) && op.Contains("\"feed_id\":\"1\"", StringComparison.Ordinal));
        Assert.Null(Feed(root, "feed1"));
    }

    [Fact] // 13
    public async Task MarkingReadIsSentToTheServer()
    {
        _server.Remote["feed1"] = "myfolder";
        Node root = await CreateAsync();
        Node feed = Feed(root, "feed1")!;
        Item item = _f.H.Items.Load(Assert.Single(_f.H.Items.LoadIds(feed.Id)))!;

        _f.H.ItemState.SetRead(item, true);
        Assert.True(item.IsRead); // at once
        await _f.IdleAsync();

        string op = Assert.Single(_server.Ops, static op => op.Contains("\"op\":\"updateArticle\"", StringComparison.Ordinal));
        Assert.Contains("\"article_ids\":\"101\"", op);
        Assert.Contains("\"sid\":\"testsession\"", op);
        Assert.Contains("\"mode\":\"0\"", op);
        Assert.Contains("\"field\":\"2\"", op);
        Assert.All(_f.H.Items.LoadIds(feed.Id), id => Assert.True(_f.H.Items.Load(id)!.IsRead));
    }

    [Fact]
    public async Task StarringIsSentToTheServer()
    {
        _server.Remote["feed1"] = "myfolder";
        Node root = await CreateAsync();
        Item item = _f.H.Items.Load(Assert.Single(_f.H.Items.LoadIds(Feed(root, "feed1")!.Id)))!;

        _f.H.ItemState.SetFlag(item, true);
        await _f.IdleAsync();

        string op = Assert.Single(_server.Ops, static op => op.Contains("\"op\":\"updateArticle\"", StringComparison.Ordinal));
        Assert.Contains("\"mode\":\"1\"", op);
        Assert.Contains("\"field\":\"0\"", op);
    }

    [Fact]
    public async Task CredentialsAreSentAsJsonWhateverTheyContain()
    {
        _server.Password = "pa\"ss\\word"; // liferea printed it into the JSON unescaped

        Node root = await CreateAsync(_server.Password);

        Assert.Equal(NodeSourceLoginState.Active, Source(root).LoginState);
    }

    [Fact]
    public async Task AUsersUpdateAsksForCredentialsWhenTheLoginFails()
    {
        Node root = await CreateAsync("wrong");

        _f.Updates.UpdateNow(root.Subscription!, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();

        Assert.Equal(NodeSourceLoginState.AuthChallenge, Source(root).LoginState);
        Assert.Equal([root.Subscription!], _f.AuthRequests);
        Assert.Equal(2, _server.Count("login"));
    }

    [Fact]
    public async Task AnExpiredSessionLogsInAgain()
    {
        _server.Remote["feed1"] = "myfolder";
        Node root = await CreateAsync();
        _server.Override = op => op == "getHeadlines" ? "{\"seq\":0,\"status\":1,\"content\":{\"error\":\"NOT_LOGGED_IN\"}}" : null;

        _f.Updates.UpdateNow(Feed(root, "feed1")!.Subscription!, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();
        Assert.Equal(NodeSourceLoginState.None, Source(root).LoginState); // liferea kept the dead session forever
        Assert.Null(Source(root).AuthToken);

        _server.Override = null;
        await UpdateAsync(root);
        Assert.Equal(NodeSourceLoginState.Active, Source(root).LoginState);
        Assert.Equal(2, _server.Count("login"));
    }

    [Fact]
    public async Task AnErrorInsteadOfHeadlinesIsShown()
    {
        _server.Remote["feed1"] = "myfolder";
        _server.Override = op => op == "getHeadlines" ? "{\"seq\":0,\"status\":1,\"content\":{\"error\":\"UNKNOWN_METHOD\"}}" : null;

        Node root = await CreateAsync();

        Node feed = Feed(root, "feed1")!;
        Assert.False(feed.IsAvailable); // liferea showed an empty, working feed
        Assert.Equal(FetchError.Parse, feed.Subscription!.Error);
        Assert.Equal(["TinyTinyRSS API error: UNKNOWN_METHOD"], feed.Subscription.ParseErrors);
    }

    [Fact]
    public async Task RemoteTitleAndCategoryNameChangesAreTaken()
    {
        _server.Remote["feed1"] = "myfolder";
        Node root = await CreateAsync();
        Node feed = Feed(root, "feed1")!;
        _server.Override = op => op == "getFeeds"
            ? "{\"seq\":0,\"status\":0,\"content\":[{\"feed_url\":\"http://example.com/feed1\",\"title\":\"Renamed\",\"id\":1,\"cat_id\":1}]}"
            : op == "getFeedTree"
                ? "{\"seq\":0,\"status\":0,\"content\":{\"categories\":{\"items\":[{\"bare_id\":1,\"name\":\"News\",\"type\":\"category\",\"items\":[]}]}}}"
                : null;

        await UpdateAsync(root);

        Assert.Equal(("Renamed", "News"), (feed.Title, feed.Parent!.Title)); // liferea kept the first ones
    }

    [Fact]
    public async Task HeadlinesAreAskedForAsManyItemsAsTheFeedKeeps()
    {
        _server.Remote["feed1"] = string.Empty;
        Node root = await CreateAsync();
        Assert.Contains(_server.Ops, static op => op.Contains("\"limit\":\"100\"", StringComparison.Ordinal));

        Node feed = Feed(root, "feed1")!;
        feed.Subscription!.CacheLimit = CacheLimit.Unlimited;
        _f.Updates.UpdateNow(feed.Subscription, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();

        Assert.Contains(_server.Ops, static op => op.Contains("\"limit\":\"200\"", StringComparison.Ordinal)); // liferea sent -1
    }

    [Fact]
    public async Task SubscribingToAFeedTheServerHasIsNoError()
    {
        Node root = await CreateAsync();
        _f.H.FeedList.Selected = root;
        _server.Override = op => op == "subscribeToFeed" ? "{\"seq\":0,\"status\":0,\"content\":{\"status\":{\"code\":0}}}" : null;

        _f.Updates.AddSubscription(new Subscription("http://example.com/feed3"));
        await _f.IdleAsync();

        Assert.Empty(_f.Errors);
    }

    [Fact]
    public async Task NewFeedsGoToTheSelectedCategory()
    {
        _server.Remote["feed1"] = "otherfolder";
        Node root = await CreateAsync();
        _f.H.FeedList.Selected = Feed(root, "feed1");

        _f.Updates.AddSubscription(new Subscription("http://example.com/feed2"));
        await _f.IdleAsync();

        Assert.Contains(_server.Ops, static op => op.Contains("\"category_id\":2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConvertingToLocalKeepsTheFeedsAsPlainFeeds()
    {
        _server.Remote["feed1"] = "myfolder";
        Node root = await CreateAsync();
        Node feed = Feed(root, "feed1")!;

        _f.Sources.ConvertToLocal(root);

        Assert.Null(_f.Sources.TypeOf(feed.Subscription!));
        Assert.Same(NodeProviders.Folder, root.Provider);
        Assert.Equal("http://example.com/feed1", feed.Subscription!.Source);
    }
}
