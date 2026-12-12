using Crea.Core.Model;
using Crea.Net;
using Crea.Services.Sources;
using Crea.Sources.GoogleReader;

namespace Crea.Sources.Tests;

/// <summary>A fake Google Reader API server for one service (liferea's tests/google_source.c, reedah_source.c, theoldreader_source.c).</summary>
internal sealed class FakeGoogleReader
{
    public const string Base = "https://reader.example";
    public const string Token = "testtoken";
    public const string EditToken = "edittoken";
    public const string FeedUrlBase = "http://example.com/";

    private readonly GoogleReaderFlavor _flavor;

    public FakeGoogleReader(FakeServer server, GoogleReaderFlavor flavor)
    {
        _flavor = flavor;
        server.Fallback = Answer;
    }

    /// <summary>Remote subscriptions: "feedN" → label, or "" for none.</summary>
    public Dictionary<string, string> Remote { get; } = [];

    /// <summary>Bodies of edit requests, in order.</summary>
    public List<string> Edits { get; } = [];

    public bool MarkRead { get; set; }

    public bool Starred { get; set; }

    public string Password { get; set; } = "pass";

    public string? FailPath { get; set; }

    public string? ListOverride { get; set; }

    /// <summary>When set, the reader refuses the token as expired.</summary>
    public bool TokenExpired { get; set; }

    public int Logins { get; private set; }

    /// <summary>The status and body every edit is answered with.</summary>
    public (int Status, string Body) EditAnswer { get; set; } = (200, "OK");

    /// <summary>The feed address the list gives (TheOldReader's own site addresses, as in liferea's test).</summary>
    public string UrlOf(string id) => _flavor.Fetch == GoogleReaderFeedFetch.Atom ? $"{Base}/site/{id}" : FeedUrlBase + id;

    /// <summary>The stream id of a feed: Google's own ids, Reedah's "feed/&lt;address&gt;".</summary>
    public string StreamOf(string id) => _flavor.ListHasUrls ? "feed/" + id : "feed/" + FeedUrlBase + id;

    private static UpdateResult Text(UpdateRequest request, string body, int status = 200) => FakeServer.Answer(request, body, status);

    private UpdateResult? Answer(UpdateRequest request)
    {
        string url = request.Source;
        if (FailPath is not null && url.Contains(FailPath, StringComparison.Ordinal))
        {
            return Text(request, "failure", 500);
        }

        if (url == Base + "/accounts/ClientLogin")
        {
            Logins++;
            return request.PostData?.Contains($"Email=user&Passwd={Uri.EscapeDataString(Password)}&", StringComparison.Ordinal) == true
                ? Text(request, $"SID=x\r\nLSID=y\r\nAuth={Token}\r\n")
                : Text(request, "Error=BadAuthentication\n", 403);
        }

        if (request.AuthValue != "GoogleLogin auth=" + Token || TokenExpired)
        {
            return Text(request, "Unauthorized", 401);
        }

        string api = Base + "/reader/api/0/";
        if (url.StartsWith(api + "subscription/list", StringComparison.Ordinal))
        {
            return Text(request, ListOverride ?? List());
        }

        if (url == api + "token")
        {
            return Text(request, EditToken + "\n");
        }

        if (url.StartsWith(api + "subscription/edit", StringComparison.Ordinal) || url.StartsWith(api + "edit-tag", StringComparison.Ordinal))
        {
            string body = request.PostData ?? string.Empty;
            if (!body.Contains("T=" + EditToken, StringComparison.Ordinal))
            {
                return Text(request, "bad token", 403);
            }

            lock (Edits)
            {
                Edits.Add(body);
            }

            Dictionary<string, string> form = Form(body);
            if (form.GetValueOrDefault("ac") == "subscribe" && form.GetValueOrDefault("s") is string add && add.StartsWith("feed/" + FeedUrlBase, StringComparison.Ordinal))
            {
                Remote[add[("feed/" + FeedUrlBase).Length..]] = form.TryGetValue("a", out string? label) ? label["user/-/label/".Length..] : string.Empty;
            }
            else if (form.GetValueOrDefault("ac") == "unsubscribe" && form.GetValueOrDefault("s") is string remove)
            {
                Remote.Remove(remove[(StreamOf(string.Empty).Length)..]);
            }

            return Text(request, EditAnswer.Body, EditAnswer.Status);
        }

        if (url.StartsWith(api + "stream/items/ids?s=", StringComparison.Ordinal))
        {
            string stream = Uri.UnescapeDataString(url[(api + "stream/items/ids?s=").Length..].Split('&')[0]);
            string id = stream["feed/".Length..];
            return Remote.ContainsKey(id) ? Text(request, $"{{\"itemRefs\":[{{\"id\":\"{id}-1\",\"directStreamIds\":[],\"timestampUsec\":\"1767225600000000\"}}]}}") : Text(request, "unknown", 404);
        }

        if (url == api + "stream/items/contents")
        {
            List<string> ids = [.. (request.PostData ?? string.Empty).Split('&').Where(static pair => pair.StartsWith("i=", StringComparison.Ordinal)).Select(static pair => Uri.UnescapeDataString(pair[2..]))];
            return Text(request, "{\"items\":[" + string.Join(",", ids.Select(Item)) + "]}");
        }

        if (url.StartsWith(api + "stream/contents/", StringComparison.Ordinal))
        {
            if (!url.Contains("feed%2F", StringComparison.Ordinal))
            {
                return Text(request, "stream ids are one path segment", 400);
            }

            string stream = Uri.UnescapeDataString(url[(api + "stream/contents/").Length..].Split('?')[0]);
            string id = stream[("feed/" + FeedUrlBase).Length..];
            return Text(request, Remote.ContainsKey(id) ? "{\"items\":[" + Item(id + "-1") + "]}" : "{\"items\":[]}");
        }

        if (url.StartsWith(Base + "/reader/atom/feed/", StringComparison.Ordinal))
        {
            string id = url[(Base + "/reader/atom/feed/").Length..];
            return Text(request, $"""
                <feed xmlns="http://www.w3.org/2005/Atom"><id>urn:{id}</id><title>Feed {id}</title><updated>2026-01-01T00:00:00Z</updated>
                <entry><id>urn:{id}:1</id><title>One</title><updated>2026-01-01T00:00:00Z</updated><link href="http://localhost/1"/>
                {(MarkRead ? "<category term=\"user/-/state/com.google/read\" label=\"read\"/>" : string.Empty)}
                {(Starred ? "<category term=\"user/-/state/com.google/starred\" label=\"starred\"/>" : string.Empty)}
                </entry></feed>
                """);
        }

        return null;
    }

    private string Item(string id)
    {
        List<string> categories = [MarkRead ? "\"user/-/state/com.google/read\"" : "\"user/-/state/com.google/reading-list\""];
        if (Starred)
        {
            categories.Add("\"user/-/state/com.google/starred\"");
        }

        return $"{{\"id\":\"tag:google.com,2005:reader/item/{id}\",\"title\":\"One\",\"published\":1767225600,\"updated\":1767225600,"
            + $"\"canonical\":[{{\"href\":\"http://localhost/1\"}}],\"summary\":{{\"content\":\"Content\"}},\"categories\":[{string.Join(",", categories)}]}}";
    }

    private string List() => "{\"subscriptions\":[" + string.Join(",", Remote.Select(pair =>
    {
        string categories = pair.Value.Length == 0 ? "[]" : $"[{{\"id\":\"user/-/label/{pair.Value}\",\"label\":\"{pair.Value}\"}}]";
        string url = _flavor.ListHasUrls ? $",\"url\":\"{UrlOf(pair.Key)}\"" : string.Empty;
        return $"{{\"id\":\"{StreamOf(pair.Key)}\",\"title\":\"Feed {pair.Key}\",\"categories\":{categories}{url}}}";
    })) + "]}";

    private static Dictionary<string, string> Form(string body) =>
        body.Split('&').Select(static pair => pair.Split('=', 2)).Where(static pair => pair.Length == 2)
            .GroupBy(static pair => pair[0]).ToDictionary(static group => group.Key, static group => Uri.UnescapeDataString(group.First()[1]));
}

/// <summary>The Google Reader API family (liferea's google_source, reedah_source and theoldreader_source tests, ported per service).</summary>
public sealed class GoogleReaderSourceTests
{
    public static TheoryData<string> Services => ["google", "reedah", "theoldreader", "miniflux"];

    private static GoogleReaderFlavor FlavorOf(string service) => service switch
    {
        "reedah" => GoogleReaderFlavor.Reedah with { ServerUrl = FakeGoogleReader.Base + "/reader", ApiServer = FakeGoogleReader.Base },
        "theoldreader" => GoogleReaderFlavor.TheOldReader with { ServerUrl = FakeGoogleReader.Base + "/reader", ApiServer = FakeGoogleReader.Base },
        "miniflux" => GoogleReaderFlavor.Miniflux,
        _ => GoogleReaderFlavor.Google,
    };

    private sealed class Setup : IAsyncDisposable
    {
        public Setup(string service)
        {
            Flavor = FlavorOf(service);
            Type = new GoogleReaderSourceType(Flavor);
            F = new SourceFixture(Type);
            Server = new FakeGoogleReader(F.Server, Flavor);
        }

        public GoogleReaderFlavor Flavor { get; }

        public GoogleReaderSourceType Type { get; }

        public SourceFixture F { get; }

        public FakeGoogleReader Server { get; }

        public NodeSource Source(Node root) => F.Sources.Get(root)!;

        public async Task<Node> StartAsync(string password = "pass")
        {
            string url = Flavor.ServerUrl ?? FakeGoogleReader.Base;
            Node root = F.Sources.Create(Type, "test", url, "user", password);
            await F.IdleAsync();
            return root;
        }

        public async Task UpdateAsync(Node root)
        {
            F.Sources.Update(root, UpdateFlags.None);
            await F.IdleAsync();
        }

        public Node? Feed(Node root, string id) =>
            SourceFixture.Below(root).FirstOrDefault(node => node.Subscription?.Source == Server.UrlOf(id));

        public IReadOnlyList<Item> Items(Node feed) => [.. F.H.Items.LoadIds(feed.Id).Select(id => F.H.Items.Load(id)!)];

        public async ValueTask DisposeAsync() => await F.DisposeAsync();
    }

    [Fact]
    public void TheTypesAreLiferea()
    {
        Assert.Equal(["fl_google_reader", "fl_miniflux", "fl_theoldreader", "fl_reedah"],
            new[] { GoogleReaderFlavor.Google, GoogleReaderFlavor.Miniflux, GoogleReaderFlavor.TheOldReader, GoogleReaderFlavor.Reedah }.Select(static flavor => flavor.Id));
        Assert.Equal(718, (int)GoogleReaderFlavor.Google.Capabilities);
        Assert.Equal(1998, (int)GoogleReaderFlavor.TheOldReader.Capabilities);
        Assert.Equal(974, (int)GoogleReaderFlavor.Reedah.Capabilities);
        GoogleReaderSourceType tor = new(GoogleReaderFlavor.TheOldReader);
        Assert.Equal(("TheOldReader", "https://theoldreader.com/reader"), (tor.Name, tor.ServerUrl));
        Assert.Equal("Miniflux", new GoogleReaderSourceType(GoogleReaderFlavor.Miniflux).Name);
    }

    [Theory] // 1
    [MemberData(nameof(Services))]
    public async Task Login(string service)
    {
        await using Setup s = new(service);

        Node root = await s.StartAsync();

        Assert.Equal(NodeSourceLoginState.Active, s.Source(root).LoginState);
        Assert.Equal(FakeGoogleReader.Token, s.Source(root).AuthToken); // liferea kept a trailing carriage return
        Assert.Equal(1, s.Server.Logins);
        Assert.True(root.IsAvailable);
        Assert.Empty(root.Children);
    }

    [Theory] // 2
    [MemberData(nameof(Services))]
    public async Task AWrongPasswordFailsTheLogin(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;

        Node root = await s.StartAsync("wrong");

        Assert.Equal(NodeSourceLoginState.AuthFailed, s.Source(root).LoginState);
        Assert.False(root.IsAvailable);
        Assert.Null(s.Source(root).AuthToken);
        Assert.DoesNotContain(s.F.Server.Requested, static url => url.Contains("/reader/api/", StringComparison.Ordinal));
        Assert.Null(s.Feed(root, "feed1"));
    }

    [Theory] // 3
    [MemberData(nameof(Services))]
    public async Task RemoteFeedsAreImportedWithTheirFolderAndItems(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = "myfolder";

        Node root = await s.StartAsync();

        Node feed = s.Feed(root, "feed1")!;
        Assert.Equal(("myfolder", "Feed feed1"), (feed.Parent!.Title, feed.Title));
        Assert.Equal(s.Server.StreamOf("feed1"), feed.Subscription!.Metadata.Get(s.Flavor.FeedIdKey));
        Item item = Assert.Single(s.Items(feed));
        Assert.False(item.IsRead);
        Assert.Equal("http://localhost/1", item.Link);
    }

    [Theory] // 4
    [MemberData(nameof(Services))]
    public async Task AFeedWithoutFolderGoesToTheRoot(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;

        Node root = await s.StartAsync();

        Assert.Same(root, s.Feed(root, "feed1")!.Parent);
    }

    [Theory] // 5
    [MemberData(nameof(Services))]
    public async Task AFailingSubscriptionListKeepsTheLogin(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        s.Server.FailPath = "subscription/list";

        Node root = await s.StartAsync();

        Assert.Equal(NodeSourceLoginState.Active, s.Source(root).LoginState);
        Assert.Null(s.Feed(root, "feed1"));
    }

    [Theory] // 6
    [MemberData(nameof(Services))]
    public async Task TheRemoteReadStateIsTaken(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        s.Server.MarkRead = true;

        Node root = await s.StartAsync();

        Assert.All(s.Items(s.Feed(root, "feed1")!), static item => Assert.True(item.IsRead));
    }

    [Theory] // 7
    [MemberData(nameof(Services))]
    public async Task AFeedAddedRemotelyAppears(string service)
    {
        await using Setup s = new(service);
        Node root = await s.StartAsync();
        Assert.Null(s.Feed(root, "feed1"));

        s.Server.Remote["feed1"] = "myfolder";
        await s.UpdateAsync(root);

        Node feed = s.Feed(root, "feed1")!;
        Assert.Equal("myfolder", feed.Parent!.Title);
        Assert.NotEmpty(s.Items(feed));
    }

    [Theory] // 8
    [MemberData(nameof(Services))]
    public async Task AFeedMovedRemotelyFollows(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = "myfolder";
        Node root = await s.StartAsync();
        Node feed = s.Feed(root, "feed1")!;

        s.Server.Remote["feed1"] = "otherfolder";
        await s.UpdateAsync(root);
        Assert.Equal("otherfolder", feed.Parent!.Title);

        s.Server.Remote["feed1"] = string.Empty;
        await s.UpdateAsync(root);
        Assert.Same(root, feed.Parent);
    }

    [Theory] // 9
    [MemberData(nameof(Services))]
    public async Task AFeedRemovedRemotelyGoesWithItsEmptyFolder(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = "myfolder";
        Node root = await s.StartAsync();

        s.Server.Remote.Remove("feed1");
        s.Server.Remote["feed2"] = string.Empty;
        await s.UpdateAsync(root);

        Assert.Null(s.Feed(root, "feed1"));
        Assert.NotNull(s.Feed(root, "feed2"));
        Assert.Null(s.F.H.FeedList.Find($"{root.Id}-folder-myfolder")); // liferea's TheOldReader check could not fail
    }

    [Theory] // 10
    [MemberData(nameof(Services))]
    public async Task SubscribingSubscribesOnTheServer(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        Node root = await s.StartAsync();
        s.F.H.FeedList.Selected = root;

        Assert.Null(s.F.Updates.AddSubscription(new Subscription(FakeGoogleReader.FeedUrlBase + "feed2")));
        await s.F.IdleAsync();

        string edit = Assert.Single(s.Server.Edits);
        Assert.Contains("ac=subscribe", edit);
        Assert.Contains("s=feed%2Fhttp%3A%2F%2Fexample.com%2Ffeed2", edit);
        Assert.True(s.Server.Remote.ContainsKey("feed2"));
        Node feed2 = SourceFixture.Below(root).Single(static node => node.Title == "Feed feed2");
        Assert.Equal(s.Server.StreamOf("feed2"), feed2.Subscription!.Metadata.Get(s.Flavor.FeedIdKey));
    }

    [Theory] // 11
    [MemberData(nameof(Services))]
    public async Task RemovingAFeedUnsubscribesOnTheServer(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = "myfolder";
        Node root = await s.StartAsync();
        Node feed = s.Feed(root, "feed1")!;

        s.F.Sources.Remove(feed);
        Assert.Null(feed.Parent); // at once
        await s.F.IdleAsync();

        string edit = Assert.Single(s.Server.Edits);
        Assert.Contains("ac=unsubscribe&", edit);
        Assert.Contains("s=" + Uri.EscapeDataString(s.Server.StreamOf("feed1")) + "&", edit);
        Assert.False(s.Server.Remote.ContainsKey("feed1"));
    }

    [Theory] // 12
    [MemberData(nameof(Services))]
    public async Task MarkingReadIsSentToTheServer(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        Node root = await s.StartAsync();
        Item item = Assert.Single(s.Items(s.Feed(root, "feed1")!));

        s.F.H.ItemState.SetRead(item, true);
        Assert.True(item.IsRead);
        await s.F.IdleAsync();

        string edit = Assert.Single(s.Server.Edits);
        Assert.Contains("ac=edit-tags", edit);
        Assert.Contains("a=user%2F-%2Fstate%2Fcom.google%2Fread", edit);
        Assert.Contains("i=" + Uri.EscapeDataString(item.SourceId!) + "&", edit);
        Assert.All(s.Items(s.Feed(root, "feed1")!), static stored => Assert.True(stored.IsRead));
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task TheRemoteStarIsTakenAndSent(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        s.Server.Starred = true;
        Node root = await s.StartAsync();
        Item item = Assert.Single(s.Items(s.Feed(root, "feed1")!));
        Assert.True(item.IsFlagged); // liferea read a field servers do not send, and unstarred everything

        s.F.H.ItemState.SetFlag(item, false);
        await s.F.IdleAsync();

        Assert.Contains("r=user%2F-%2Fstate%2Fcom.google%2Fstarred", Assert.Single(s.Server.Edits));
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task MarkingUnreadAddsTheKeptUnreadTags(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        s.Server.MarkRead = true;
        Node root = await s.StartAsync();
        Item item = Assert.Single(s.Items(s.Feed(root, "feed1")!));

        s.F.H.ItemState.SetRead(item, false);
        await s.F.IdleAsync();

        Assert.Equal(2, s.Server.Edits.Count);
        Assert.Contains(s.Server.Edits, static edit => edit.Contains("a=user%2F-%2Fstate%2Fcom.google%2Fkept-unread&r=user%2F-%2Fstate%2Fcom.google%2Fread", StringComparison.Ordinal));
        Assert.Contains(s.Server.Edits, static edit => edit.Contains("a=user%2F-%2Fstate%2Fcom.google%2Ftracking-kept-unread", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task CredentialsAreEscaped(string service)
    {
        await using Setup s = new(service);
        s.Server.Password = "p&ss=w%rd+";

        Node root = await s.StartAsync(s.Server.Password);

        Assert.Equal(NodeSourceLoginState.Active, s.Source(root).LoginState); // liferea broke Google logins with such passwords
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task AListWithoutSubscriptionsRemovesNothing(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        Node root = await s.StartAsync();

        s.Server.ListOverride = "{\"error\":\"maintenance\"}";
        await s.UpdateAsync(root);

        Assert.NotNull(s.Feed(root, "feed1")); // liferea's TheOldReader and Reedah removed every feed
        Assert.False(root.IsAvailable);
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task AnExpiredTokenLogsInAgain(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        Node root = await s.StartAsync();

        s.Server.TokenExpired = true;
        await s.UpdateAsync(root);
        Assert.Equal(NodeSourceLoginState.None, s.Source(root).LoginState); // liferea kept the dead token
        Assert.Empty(s.F.AuthRequests);

        s.Server.TokenExpired = false;
        await s.UpdateAsync(root);
        Assert.Equal(NodeSourceLoginState.Active, s.Source(root).LoginState);
        Assert.Equal(2, s.Server.Logins);
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task MarkingAllReadSendsOneEdit(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        s.Server.Remote["feed2"] = string.Empty;
        Node root = await s.StartAsync();
        s.F.H.FeedList.RecountAll();
        s.F.H.FeedList.FlushRecounts();

        await s.F.Dispatcher.InvokeAsync(() => s.F.H.ItemState.MarkAllRead(root));
        await s.F.IdleAsync();

        Assert.All(s.Server.Edits, static edit => Assert.Contains("ac=edit-tags", edit));
        Assert.Equal(2, s.Server.Edits.Sum(static edit => edit.Split('&').Count(static pair => pair.StartsWith("i=", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task TheOldReaderSponsoredPostsAreNotAdded()
    {
        await using Setup s = new("theoldreader");
        s.Server.ListOverride = "{\"subscriptions\":[{\"id\":\"feed/ads\",\"title\":\"The Old Reader Sponsored Posts\",\"categories\":[],\"url\":\"https://reader.example/site/ads\"}]}";

        Node root = await s.StartAsync();

        Assert.Empty(root.Children); // liferea added and removed it on every sync
    }

    [Fact]
    public async Task TheOldReaderMovesFeedsBetweenLabels()
    {
        await using Setup s = new("theoldreader");
        s.Server.Remote["feed1"] = "myfolder";
        s.Server.Remote["feed2"] = "otherfolder";
        Node root = await s.StartAsync();
        Node feed = s.Feed(root, "feed1")!;
        Node other = s.Feed(root, "feed2")!.Parent!;

        s.F.Sources.Move(feed, other, -1);
        await s.F.IdleAsync();

        string edit = Assert.Single(s.Server.Edits);
        Assert.Contains("a=user%2F-%2Flabel%2Fotherfolder", edit);
        Assert.Contains("r=user%2F-%2Flabel%2Fmyfolder", edit); // liferea left the old label on
        Assert.Contains("ac=edit", edit);
    }

    [Fact]
    public async Task TheOldReaderUnreadOnTheServerBecomesUnreadHere()
    {
        await using Setup s = new("theoldreader");
        s.Server.Remote["feed1"] = string.Empty;
        s.Server.MarkRead = true;
        Node root = await s.StartAsync();
        Node feed = s.Feed(root, "feed1")!;
        Assert.True(Assert.Single(s.Items(feed)).IsRead);

        s.Server.MarkRead = false;
        s.F.Updates.UpdateNow(feed.Subscription!, UpdateFlags.PriorityHigh);
        await s.F.IdleAsync();

        Assert.False(Assert.Single(s.Items(feed)).IsRead);
        Assert.Empty(s.Server.Edits); // not echoed back
    }

    [Fact]
    public async Task ACachedFeedWithoutIdIsKeptAndGetsItsId()
    {
        await using Setup s = new("theoldreader");
        s.Server.Remote["feed1"] = string.Empty;
        Node root = s.F.H.Registry.Create(NodeProviders.Source);
        root.Title = "test";
        root.SourceType = s.Type.Id;
        root.AttachSubscription(new Subscription(s.Flavor.ServerUrl!) { UpdateOptions = { Username = "user", Password = "pass" } });
        Node cached = s.F.H.Registry.Create(NodeProviders.Feed);
        cached.Title = "Local";
        cached.AttachSubscription(new Subscription(s.Server.UrlOf("feed1")));
        root.InsertChild(cached);
        Node local = s.F.H.Registry.Create(NodeProviders.Feed);
        local.Title = "Gone";
        local.AttachSubscription(new Subscription(s.Server.UrlOf("localfeed")));
        root.InsertChild(local);
        s.F.H.Root.InsertChild(root);
        s.F.Sources.AttachAll();

        s.F.Sources.Update(root, UpdateFlags.None);
        await s.F.IdleAsync();

        Assert.Same(cached, s.Feed(root, "feed1")); // liferea dropped and re-created it, losing its items
        Assert.Equal("feed/feed1", cached.Subscription!.Metadata.Get(s.Flavor.FeedIdKey));
        Assert.Null(local.Parent);
        Assert.DoesNotContain(s.F.Server.Requests, static request => request.Method == "POST" && request.Source.Contains("/reader/api/", StringComparison.Ordinal) && request.Source.Contains("edit", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task NewFeedsGoIntoTheSelectedFoldersLabel(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = "myfolder";
        Node root = await s.StartAsync();
        s.F.H.FeedList.Selected = s.Feed(root, "feed1");

        s.F.Updates.AddSubscription(new Subscription(FakeGoogleReader.FeedUrlBase + "feed2"));
        await s.F.IdleAsync();

        Assert.Contains("a=user%2F-%2Flabel%2Fmyfolder", Assert.Single(s.Server.Edits));
        Assert.Equal("myfolder", SourceFixture.Below(root).Single(static node => node.Title == "Feed feed2").Parent!.Title);
    }

    [Fact]
    public async Task OnlyTheOldReaderSendsMoves()
    {
        await using Setup s = new("google");
        s.Server.Remote["feed1"] = "myfolder";
        s.Server.Remote["feed2"] = "otherfolder";
        Node root = await s.StartAsync();

        s.F.Sources.Move(s.Feed(root, "feed1")!, s.Feed(root, "feed2")!.Parent!, -1);
        await s.F.IdleAsync();

        Assert.Empty(s.Server.Edits);
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task AnEditWaitsWhenNoEditTokenCameAndGoesWithTheNext(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        Node root = await s.StartAsync();
        Item item = Assert.Single(s.Items(s.Feed(root, "feed1")!));

        s.Server.FailPath = "/token";
        s.F.H.ItemState.SetRead(item, true);
        await s.F.IdleAsync();
        Assert.Empty(s.Server.Edits);

        s.Server.FailPath = null;
        s.F.H.ItemState.SetFlag(item, true);
        await s.F.IdleAsync();
        Assert.Equal(2, s.Server.Edits.Count); // liferea stalled the queue
    }

    [Theory]
    [InlineData("google", 500, "OK", false)] // liferea ignored the status
    [InlineData("google", 200, "{\"result\":true}", true)]
    [InlineData("reedah", 200, "{\"result\":true}", false)] // Reedah answers "OK" only
    public async Task AnEditCountsOnlyWhenTheServerSaysSo(string service, int status, string body, bool done)
    {
        await using Setup s = new(service);
        Node root = await s.StartAsync();
        s.F.H.FeedList.Selected = root;
        s.Server.EditAnswer = (status, body);

        s.F.Updates.AddSubscription(new Subscription(FakeGoogleReader.FeedUrlBase + "feed2"));
        await s.F.IdleAsync();

        Assert.Equal(done, s.F.Errors.Count == 0);
    }

    [Fact]
    public async Task TheFirstLabelIsTheFolder()
    {
        await using Setup s = new("google");
        s.Server.ListOverride = "{\"subscriptions\":[{\"id\":\"feed/feed1\",\"title\":\"Feed feed1\",\"url\":\"http://example.com/feed1\","
            + "\"categories\":[{\"id\":\"user/-/label/first\",\"label\":\"first\"},{\"id\":\"user/-/label/second\",\"label\":\"second\"}]}]}";

        Node root = await s.StartAsync();

        Assert.Equal("first", s.Feed(root, "feed1")!.Parent!.Title);
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task RemoteTitleChangesAreTaken(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        Node root = await s.StartAsync();
        Node feed = s.Feed(root, "feed1")!;
        feed.Title = "Local title";

        await s.UpdateAsync(root);

        Assert.Equal("Feed feed1", feed.Title); // liferea's Reedah kept the first title
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task FeedsAreFetchedAfterEachListUpdate(string service)
    {
        await using Setup s = new(service);
        s.Server.Remote["feed1"] = string.Empty;
        Node root = await s.StartAsync();
        s.F.Server.Requests.Clear();

        await s.UpdateAsync(root);

        Assert.Contains(s.F.Server.Requested, static url => url.Contains("feed1", StringComparison.Ordinal) && !url.Contains("subscription/list", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALocalChangeStillToBeSentBeatsTheServersState()
    {
        await using Setup s = new("theoldreader");
        s.Server.Remote["feed1"] = string.Empty;
        s.Server.MarkRead = true;
        Node root = await s.StartAsync();
        Node feed = s.Feed(root, "feed1")!;
        Item item = Assert.Single(s.Items(feed));

        s.Server.FailPath = "/token";
        s.F.H.ItemState.SetRead(item, false);
        s.F.H.ItemState.SetRead(item, true); // queued, not sent
        s.Server.MarkRead = false;
        s.F.Updates.UpdateNow(feed.Subscription!, UpdateFlags.PriorityHigh);
        await s.F.IdleAsync();

        Assert.True(Assert.Single(s.Items(feed)).IsRead);
    }
}
