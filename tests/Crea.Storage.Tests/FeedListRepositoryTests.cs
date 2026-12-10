using Crea.Core.Model;
using Microsoft.Data.Sqlite;

namespace Crea.Storage.Tests;

/// <summary>Nodes, subscriptions and search folder contents (liferea's db_node_*, db_subscription_*, db_search_folder_*).</summary>
public sealed class FeedListRepositoryTests : IDisposable
{
    private readonly CreaDatabase _database = CreaDatabase.OpenInMemory();
    private readonly FeedListRepository _feedList;
    private readonly ItemRepository _items;
    private readonly NodeRegistry _registry = new();

    public FeedListRepositoryTests()
    {
        _feedList = new FeedListRepository(_database);
        _items = new ItemRepository(_database);
    }

    public void Dispose() => _database.Dispose();

    private List<string> Query(string sql) => _database.Run(connection =>
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> rows = [];
        while (reader.Read())
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
        }

        return rows;
    });

    private Node Feed(string source = "https://example.com/feed.xml")
    {
        Node node = _registry.Create(NodeProviders.Feed);
        node.AttachSubscription(new Subscription(source) { FeedFormat = "atom" });
        return node;
    }

    [Fact]
    public void SaveNode_WritesLifereasRow()
    {
        Node root = _registry.Create(NodeProviders.Root);
        Node feed = Feed();
        feed.Title = "My Feed";
        feed.IsExpanded = true;
        feed.SetSort(NodeSortColumn.State, reversed: false);
        root.InsertChild(feed);

        _feedList.SaveNode(feed);
        _feedList.SaveNode(root);

        Assert.Equal([$"{feed.Id}|{root.Id}|My Feed|atom|1|0|3|0"], Query($"SELECT node_id, parent_id, title, type, expanded, view_mode, sort_column, sort_reversed FROM node WHERE node_id = '{feed.Id}'"));
        Assert.Equal([$"{root.Id}|NULL|root"], Query($"SELECT node_id, parent_id, type FROM node WHERE node_id = '{root.Id}'"));
    }

    [Fact]
    public void Subscription_RoundTripsStateAndMetadata()
    {
        Node feed = Feed();
        Subscription subscription = feed.Subscription!;
        subscription.IsDiscontinued = true;
        subscription.FilterCommand = "filter";
        subscription.UpdateInterval = 90;
        subscription.SetHomepage("https://example.com/");
        subscription.Metadata.Append("category", "news");
        subscription.UpdateState.ETag = "\"abc\"";
        subscription.UpdateState.LastModified = "Wed, 05 Nov 2014 18:04:58 GMT";
        subscription.UpdateState.LastPoll = DateTimeOffset.FromUnixTimeMilliseconds(1415211878123);
        subscription.UpdateState.LastFaviconPoll = DateTimeOffset.FromUnixTimeSeconds(1415000000);
        subscription.UpdateState.Cookies = "a=b";
        subscription.UpdateState.MaxAgeMinutes = 5;
        subscription.UpdateState.SynFrequency = 2;
        subscription.UpdateState.SynPeriod = 60;
        subscription.UpdateState.Ttl = 30;
        feed.IsAvailable = false;

        _feedList.SaveSubscription(feed);

        Assert.Equal(
            [$"{feed.Id}|https://example.com/feed.xml|https://example.com/feed.xml|filter|90|0|1|0"],
            Query("SELECT node_id, source, orig_source, filter_cmd, update_interval, default_interval, discontinued, available FROM subscription"));
        Assert.Equal(["1415211878123000|1415000000000000"], Query("SELECT last_poll, last_favicon_poll FROM update_state")); // microseconds, as liferea

        Node sameId = NodeWithId(feed.Id);
        _feedList.LoadSubscription(sameId);

        Subscription loaded = sameId.Subscription!;
        Assert.True(loaded.IsDiscontinued);
        Assert.Equal(subscription.Metadata.Entries, loaded.Metadata.Entries);
        UpdateState state = loaded.UpdateState;
        Assert.Equal(("\"abc\"", "Wed, 05 Nov 2014 18:04:58 GMT", "a=b"), (state.ETag, state.LastModified, state.Cookies));
        Assert.Equal(subscription.UpdateState.LastPoll, state.LastPoll);
        Assert.Equal(subscription.UpdateState.LastFaviconPoll, state.LastFaviconPoll);
        Assert.Equal((5, 2, 60, 30), (state.MaxAgeMinutes, state.SynFrequency, state.SynPeriod, state.Ttl));
    }

    private Node NodeWithId(string id)
    {
        // A second registry stands for the next run of Crea, where the feed list recreates the node.
        NodeRegistry nextRun = new();
        Node node = nextRun.Create(NodeProviders.Feed);
        Assert.True(nextRun.TryChangeId(node, id));
        node.AttachSubscription(new Subscription("https://example.com/feed.xml"));
        return node;
    }

    [Fact]
    public void LoadSubscription_ReplacesMetadataSetBeforehand()
    {
        Node feed = Feed();
        feed.Subscription!.SetHomepage("https://stored.example/");
        _feedList.SaveSubscription(feed);

        Node next = NodeWithId(feed.Id);
        next.Subscription!.SetHomepage("https://from-opml.example/");
        next.Subscription.Metadata.Append("category", "only-before-load");
        _feedList.LoadSubscription(next);

        Assert.Equal(new[] { ("homepage", "https://stored.example/") }, next.Subscription.Metadata.Entries);
    }

    [Fact]
    public void LoadSubscription_WithoutRowsKeepsDefaults()
    {
        Node feed = Feed();
        _feedList.LoadSubscription(feed);
        Assert.False(feed.Subscription!.IsDiscontinued);
        Assert.Null(feed.Subscription.UpdateState.LastPoll);
    }

    [Fact]
    public void SaveSubscription_DoesNotLeaveStaleMetadata()
    {
        Node feed = Feed();
        feed.Subscription!.Metadata.Append("category", "a");
        feed.Subscription.Metadata.Append("category", "b");
        _feedList.SaveSubscription(feed);
        feed.Subscription.Metadata.Set("category", "c");
        _feedList.SaveSubscription(feed);

        Assert.Equal(["category|c"], Query("SELECT key, value FROM subscription_metadata"));
    }

    [Fact]
    public void RemoveSubscription_RemovesItsNodeRowAndState()
    {
        Node feed = Feed();
        _feedList.SaveNode(feed);
        _feedList.SaveSubscription(feed);

        _feedList.RemoveSubscription(feed.Id);

        Assert.Empty(Query("SELECT * FROM node"));
        Assert.Empty(Query("SELECT * FROM update_state"));
        Assert.Empty(Query("SELECT * FROM subscription_metadata"));
    }

    [Fact]
    public void RemoveNodesNotIn_DropsNodesNoLongerInTheTree()
    {
        Node root = _registry.Create(NodeProviders.Root);
        Node kept = Feed();
        Node gone = Feed();
        Node folder = _registry.Create(NodeProviders.Folder);
        root.InsertChild(folder);
        folder.InsertChild(kept);
        foreach (Node node in new[] { root, folder, kept, gone })
        {
            _feedList.SaveNode(node);
        }

        _feedList.SaveSubscription(kept);
        _feedList.SaveSubscription(gone);

        Assert.Equal([gone.Id], _feedList.RemoveNodesNotIn(root));
        Assert.Equal(new[] { root.Id, folder.Id, kept.Id }.Order(), Query("SELECT node_id FROM node").Order());
        Assert.Equal([kept.Id], Query("SELECT node_id FROM subscription"));
    }

    [Fact]
    public void SearchFolders_ResetAddAndCount()
    {
        Item read = new() { Title = "r", NodeId = "feed000", IsRead = true };
        Item unread = new() { Title = "u", NodeId = "feed000" };
        _items.Save(read);
        _items.Save(unread);

        _feedList.AddToSearchFolder("search1", [read, unread]);
        Assert.Equal((2, 1), (_feedList.CountSearchFolder("search1"), _feedList.CountSearchFolderUnread("search1")));
        Assert.Equal([read.Id, unread.Id], _feedList.LoadSearchFolderIds("search1"));
        Assert.Equal(["search1|feed000"], Query("SELECT DISTINCT node_id, parent_node_id FROM search_folder_items"));

        _feedList.ResetSearchFolder("search1");
        Assert.Equal(0, _feedList.CountSearchFolder("search1"));
    }

    [Fact]
    public void SubscriptionOperationsRequireASubscription()
    {
        Node folder = _registry.Create(NodeProviders.Folder);
        Assert.Throws<ArgumentException>(() => _feedList.SaveSubscription(folder));
        Assert.Throws<ArgumentException>(() => _feedList.LoadSubscription(folder));
    }
}
