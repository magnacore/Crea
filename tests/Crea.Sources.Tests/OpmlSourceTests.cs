using Crea.Core.Model;
using Crea.Net;
using Crea.Services.Sources;
using Crea.Sources.Opml;

namespace Crea.Sources.Tests;

/// <summary>"Planet, BlogRoll, OPML" (liferea's opml_source.c). liferea had no tests for it.</summary>
public sealed class OpmlSourceTests : IAsyncDisposable
{
    private const string Url = "https://planet.example/opml.xml";

    private const string Planet = """
        <?xml version="1.0"?>
        <opml version="1.0">
          <head><title>Planet Example</title></head>
          <body>
            <outline text="Alice" xmlUrl="https://alice.example/feed"/>
            <outline title="Friends">
              <outline title="Bob's blog" xmlUrl="https://bob.example/feed?a='1'"/>
              <outline description="Carol" xmlUrl="https://carol.example/feed"/>
            </outline>
          </body>
        </opml>
        """;

    private const string Rss = """<rss version="2.0"><channel><title>Fetched title</title><item><title>i</title><guid>g</guid></item></channel></rss>""";

    private readonly SourceFixture _f = new(new OpmlSourceType());

    public async ValueTask DisposeAsync() => await _f.DisposeAsync();

    private NodeSourceType Type => _f.Sources.FindType(OpmlSourceType.TypeId)!;

    private Node Create(string location = Url) => _f.Sources.Create(Type, OpmlSourceType.DefaultTitle, location);

    private void ServeFeeds(params string[] urls)
    {
        foreach (string url in urls)
        {
            _f.Server.Serve(url, Rss);
        }
    }

    private Node Feed(Node root, string url) => SourceFixture.Below(root).Single(node => node.Subscription?.Source == url);

    [Fact]
    public void TheTypeIsAReadOnlyListCreatedFromALocation()
    {
        Assert.Equal("fl_opml", Type.Id);
        Assert.Equal("Planet, BlogRoll, OPML", Type.Name);
        Assert.Equal(NodeSourceCapabilities.DynamicCreation, Type.Capabilities);
        Assert.Equal(NodeSourceSetup.Location, Type.Setup);
    }

    [Fact]
    public async Task ANewSourceMirrorsTheDocumentAndFetchesItsFeeds()
    {
        _f.Server.Serve(Url, Planet);
        ServeFeeds("https://alice.example/feed", "https://bob.example/feed?a='1'");

        Node root = Create();
        await _f.IdleAsync();

        Assert.Equal("Planet Example", root.Title);
        Assert.True(root.IsAvailable);
        Assert.Equal(OpmlSourceType.UpdateIntervalMinutes, root.Subscription!.UpdateInterval);
        Assert.Equal(NodeSourceLoginState.Active, _f.Sources.Get(root)!.LoginState);
        Assert.Equal("Fetched title\nFriends/\n  Fetched title\n  Carol\n", SourceFixture.Tree(root)); // titles from the feeds once fetched
        Assert.Equal(Url, _f.Server.Requested[0]);
        Assert.Contains("https://carol.example/feed", _f.Server.Requested);
        Assert.True(File.Exists(NodeSourceFiles.PathOf(_f.Directory, root)));
        Assert.Single(_f.H.Items.LoadIds(Feed(root, "https://alice.example/feed").Id));
    }

    [Fact]
    public async Task LaterDownloadsAddRemoveAndMoveWhatTheDocumentChanged()
    {
        _f.Server.Serve(Url, Planet);
        Node root = Create();
        await _f.IdleAsync();
        Node alice = Feed(root, "https://alice.example/feed");
        Node carol = Feed(root, "https://carol.example/feed");
        Node bob = Feed(root, "https://bob.example/feed?a='1'");
        _f.H.AddItem(bob, "bob-item");
        Node friends = bob.Parent!;
        alice.SyncState = NodeSyncState.InitialImport;

        _f.Server.Serve(Url, """
            <opml version="1.0"><head><title>Renamed planet</title></head><body>
              <outline text="Alice" xmlUrl="https://alice.example/feed"/>
              <outline title="Friends">
                <outline title="Dave" xmlUrl="https://dave.example/feed"/>
              </outline>
              <outline title="Elsewhere">
                <outline title="Carol" xmlUrl="https://carol.example/feed"/>
              </outline>
            </body></opml>
            """);
        _f.Server.Requests.Clear();
        _f.Sources.Update(root, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();

        Assert.Contains("https://alice.example/feed", _f.Server.Requested); // feeds already there are fetched after each download
        Assert.Single(_f.Server.Requested, static url => url == "https://dave.example/feed"); // a new one once
        Assert.Equal("Planet Example", root.Title); // a title once taken stays
        Assert.Equal("Alice\nFriends/\n  Dave\nElsewhere/\n  Carol\n", SourceFixture.Tree(root));
        Assert.Same(alice, Feed(root, "https://alice.example/feed"));
        Assert.Equal(NodeSyncState.InSync, alice.SyncState);
        Assert.Same(carol, Feed(root, "https://carol.example/feed")); // moved, not re-created (liferea ignored moves)
        Assert.Equal("Elsewhere", carol.Parent!.Title);
        Assert.Null(bob.Parent);
        Assert.Empty(_f.H.Items.LoadIds(bob.Id));
        Assert.Same(friends, Feed(root, "https://dave.example/feed").Parent); // the folder is kept, not re-created
    }

    [Fact]
    public async Task AFeedThatMovedPermanentlyIsKept()
    {
        _f.Server.Serve(Url, Planet);
        _f.Server.Route("https://alice.example/feed", static request => new UpdateResult { Source = request.Source, HttpStatus = 200, PermanentRedirect = "https://alice.example/new", Data = System.Text.Encoding.UTF8.GetBytes(Rss) });
        Node root = Create();
        await _f.IdleAsync();
        Node alice = Feed(root, "https://alice.example/new");

        _f.Sources.Update(root, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();

        Assert.Same(alice, Feed(root, "https://alice.example/new")); // liferea deleted and re-added it on every update
        Assert.Single(SourceFixture.Below(root), static node => node.Subscription?.Source?.StartsWith("https://alice.example/", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task TheDocumentCannotRunCommandsOrReadFiles()
    {
        _f.Server.Serve(Url, """
            <opml version="1.0"><body>
              <outline title="Command" xmlUrl="|cat /etc/passwd"/>
              <outline title="File" xmlUrl="/etc/passwd"/>
            </body></opml>
            """);

        Node root = Create();
        await _f.IdleAsync();

        Assert.DoesNotContain(SourceFixture.Below(root), static node => node.Title == "Command");
        Node file = Assert.Single(root.Children);
        UpdateRequest request = _f.Server.Requests.Single(static request => request.Source == "/etc/passwd");
        Assert.False(request.AllowLocalSources); // the fetcher refuses it
        Assert.False(request.AllowCommands);
        Assert.NotNull(file);
    }

    [Fact]
    public async Task AnUnreadableDocumentLeavesTheTreeAsItWas()
    {
        _f.Server.Serve(Url, Planet);
        Node root = Create();
        await _f.IdleAsync();
        string before = SourceFixture.Tree(root);

        _f.Server.Serve(Url, "<opml><body><outline");
        _f.Sources.Update(root, UpdateFlags.PriorityHigh);
        await _f.IdleAsync();

        Assert.Equal(before, SourceFixture.Tree(root));
        Assert.False(root.IsAvailable);
        Assert.Equal(FetchError.Parse, root.Subscription!.Error);
        Assert.NotEmpty(root.Subscription.ParseErrors);
    }

    [Fact]
    public async Task OutlinesWithoutTitleOrAddressKeepTheirContents()
    {
        _f.Server.Serve(Url, """
            <opml version="1.0"><body>
              <outline><outline title="Inner" xmlUrl="https://inner.example/feed"/></outline>
            </body></opml>
            """);

        Node root = Create();
        await _f.IdleAsync();

        Assert.Equal("https://inner.example/feed", Assert.Single(root.Children).Subscription!.Source);
    }

    [Fact]
    public async Task ALocalDocumentIsReadAndItsTitleIsTakenOnlyOnce()
    {
        string path = Path.Combine(_f.Directory, "planet.opml");
        await File.WriteAllTextAsync(path, Planet, TestContext.Current.CancellationToken);
        _f.Server.Route(path, static request => Crea.Net.Fetching.FileFetcher.FetchAsync(request, CancellationToken.None).GetAwaiter().GetResult());

        Node root = _f.Sources.Create(Type, "My planet", path);
        await _f.IdleAsync();

        Assert.Equal("My planet", root.Title);
        Assert.True(_f.Server.Requests.Single(request => request.Source == path).AllowLocalSources); // the user's own address
        Assert.Equal(3, SourceFixture.Below(root).Count(static node => node.Subscription is not null));
    }

    [Fact]
    public async Task FeedsUpdateOnTheirOwnIntervalAndTheDocumentDaily()
    {
        _f.Server.Serve(Url, Planet);
        ServeFeeds("https://alice.example/feed");
        Node root = Create();
        await _f.IdleAsync();
        _f.Server.Requests.Clear();

        _f.H.Clock.Advance(TimeSpan.FromMinutes(61));
        _f.Updates.AutoUpdate();
        await _f.IdleAsync();
        Assert.DoesNotContain(Url, _f.Server.Requested);
        Assert.Contains("https://alice.example/feed", _f.Server.Requested); // liferea waited for the next document download

        _f.Server.Requests.Clear();
        _f.H.Clock.Advance(TimeSpan.FromDays(1));
        _f.Updates.AutoUpdate();
        await _f.IdleAsync();
        Assert.Contains(Url, _f.Server.Requested);
    }

    [Fact]
    public async Task TheTreeIsReadBackAtStartupWithoutAFetch()
    {
        _f.Server.Serve(Url, Planet);
        Node root = Create();
        await _f.IdleAsync();
        _f.Sources.ExportAll();
        string feedList = Path.Combine(_f.Directory, "feedlist.opml");
        Crea.Opml.OpmlExporter.ExportFile(_f.H.Root, feedList, Crea.Opml.OpmlTrust.Trusted);

        Crea.Services.FeedListLoadResult load = Crea.Services.FeedListLoader.Load(feedList, new NodeRegistry(), _f.H.Nodes, System.Globalization.CultureInfo.InvariantCulture, _f.Directory);

        Node loaded = Assert.Single(load.Root.Children);
        Assert.Equal(("source", "fl_opml"), (loaded.Provider.Id, loaded.SourceType));
        Assert.Equal(SourceFixture.Tree(root), SourceFixture.Tree(loaded));
        Assert.All(SourceFixture.Below(loaded), static node => Assert.Equal(NodeSyncState.InitialImport, node.SyncState));
    }
}
