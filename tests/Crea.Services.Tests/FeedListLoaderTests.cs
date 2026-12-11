using System.Globalization;
using Crea.Core.Model;
using Crea.Storage;

namespace Crea.Services.Tests;

/// <summary>Loading the feed list at startup (liferea's node_source_import_feedlist).</summary>
public sealed class FeedListLoaderTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("crea-feedlist-").FullName;
    private readonly CreaDatabase _database = CreaDatabase.OpenInMemory();
    private readonly FeedListRepository _nodes;

    public FeedListLoaderTests()
    {
        _nodes = new FeedListRepository(_database);
    }

    private string FeedListPath => Path.Combine(_directory, "feedlist.opml");

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private FeedListLoadResult Load(string culture = "en-US") =>
        FeedListLoader.Load(FeedListPath, new NodeRegistry(), _nodes, CultureInfo.GetCultureInfo(culture));

    private static IEnumerable<Node> All(Node node) => node.Children.SelectMany(child => (IEnumerable<Node>)[child, .. All(child)]);

    [Fact]
    public void WithoutAFeedListTheDefaultListIsLoaded()
    {
        FeedListLoadResult result = Load();

        Assert.True(result.UsedDefault);
        Assert.Equal("root", result.Root.Title);
        Assert.Equal(["Example Feeds", "Unread", "Important"], result.Root.Children.Select(static node => node.Title));
        Assert.True(result.Root.Children[2].SearchFolder!.TotalCount);
        Assert.Equal("flagged", Assert.Single(result.Root.Children[2].SearchFolder!.Rules).RuleId);
        Node[] feeds = [.. All(result.Root).Where(static node => node.Subscription is not null)];
        Assert.Contains(feeds, static node => node.Subscription!.Source == "https://xkcd.com/atom.xml");
        Assert.Equal(feeds, result.NodesToUpdate); // new subscriptions update right away
        Assert.False(File.Exists(FeedListPath)); // written by the first save
    }

    [Theory]
    [InlineData("pt-BR", "Exemplos de Canais de Notícias")] // liferea never found the Brazilian list
    [InlineData("pt-PT", "Exemplos de Fontes")]
    [InlineData("de-DE", "Beispiel-Abonnements")]
    [InlineData("ja-JP", "Example Feeds")] // no Japanese list: English
    public void TheDefaultListFollowsTheLanguage(string culture, string firstFolder)
    {
        Assert.Equal(firstFolder, Load(culture).Root.Children[0].Title);
    }

    [Fact]
    public void AFeedListThatWasReadIsBackedUp()
    {
        File.WriteAllText(FeedListPath, """
            <?xml version="1.0"?>
            <opml version="1.0"><head><title>Liferea Feed List Export</title></head><body>
            <outline title="Mine" text="Mine" description="Mine" type="rss" id="abcdefg" xmlUrl="https://mine.example/feed" htmlUrl="" updateInterval="-1"/>
            </body></opml>
            """);

        FeedListLoadResult result = Load();

        Assert.False(result.UsedDefault);
        Node feed = Assert.Single(result.Root.Children);
        Assert.Equal(("abcdefg", "Mine"), (feed.Id, feed.Title));
        Assert.Empty(result.NodesToUpdate); // known (it has an id)
        Assert.Equal(File.ReadAllText(FeedListPath), File.ReadAllText(FeedListPath + ".backup"));
    }

    [Fact]
    public void AnUnreadableFeedListStopsTheStartAndKeepsTheBackup()
    {
        File.WriteAllText(FeedListPath, "this is not OPML");
        File.WriteAllText(FeedListPath + ".backup", "last good copy");

        FeedListLoadException error = Assert.Throws<FeedListLoadException>(() => Load());

        Assert.Contains(FeedListPath + ".backup", error.Message, StringComparison.Ordinal);
        Assert.Equal("last good copy", File.ReadAllText(FeedListPath + ".backup"));
    }

    [Fact]
    public void StoredStateIsRestoredAndGoneNodesAreForgotten()
    {
        File.WriteAllText(FeedListPath, """
            <?xml version="1.0"?>
            <opml version="1.0"><head><title>x</title></head><body>
            <outline title="Mine" text="Mine" type="rss" id="abcdefg" xmlUrl="https://mine.example/feed"/>
            </body></opml>
            """);
        NodeRegistry earlier = new();
        Node stored = earlier.Create(NodeProviders.Feed);
        earlier.TryChangeId(stored, "abcdefg");
        stored.AttachSubscription(new Subscription("https://mine.example/feed"));
        stored.Subscription!.UpdateState.ETag = "\"remembered\"";
        _nodes.SaveSubscription(stored);
        Node gone = earlier.Create(NodeProviders.Feed);
        earlier.TryChangeId(gone, "goneeee");
        _nodes.SaveNode(gone);

        FeedListLoadResult result = Load();

        Assert.Equal("\"remembered\"", result.Root.Children[0].Subscription!.UpdateState.ETag);
        Assert.Empty(_nodes.RemoveNodesNotIn(result.Root)); // "goneeee" already removed, "abcdefg" stored
    }
}
