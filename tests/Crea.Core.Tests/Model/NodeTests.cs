using Crea.Core.Model;

namespace Crea.Core.Tests.Model;

/// <summary>The feed list tree (liferea's node.c and node providers).</summary>
public sealed class NodeTests
{
    private readonly NodeRegistry _registry = new();

    [Fact]
    public void Create_AssignsUniqueSevenLetterIds()
    {
        HashSet<string> ids = [];
        for (int i = 0; i < 500; i++)
        {
            Node node = _registry.Create(NodeProviders.Feed);
            Assert.Matches("^[a-z]{7}$", node.Id);
            Assert.True(ids.Add(node.Id));
            Assert.Same(node, _registry.Find(node.Id));
        }
    }

    [Fact]
    public void Create_DrawsAgainWhenAnIdIsTaken()
    {
        // The first two ids drawn are both "aaaaaaa"; the second node must get the next draw instead.
        NodeRegistry registry = new(new ScriptedRandom([.. Enumerable.Repeat(0, 14), .. Enumerable.Repeat(1, 7)]));
        Node first = registry.Create(NodeProviders.Feed);
        Node second = registry.Create(NodeProviders.Feed);
        Assert.Equal(("aaaaaaa", "bbbbbbb"), (first.Id, second.Id));
    }

    [Fact]
    public void Create_StartsWithLifereaDefaults()
    {
        Node node = _registry.Create(NodeProviders.Folder);
        Assert.Equal(NodeSortColumn.Time, node.SortColumn);
        Assert.True(node.SortReversed);
        Assert.Equal(string.Empty, node.Title);
        Assert.Same(NodeProviders.Folder, node.Provider);
    }

    [Fact]
    public void ChangeId_MovesTheRegistration()
    {
        Node node = _registry.Create(NodeProviders.Feed);
        string old = node.Id;
        Assert.True(_registry.TryChangeId(node, "custom1"));
        Assert.Equal("custom1", node.Id);
        Assert.Same(node, _registry.Find("custom1"));
        Assert.Null(_registry.Find(old));
    }

    [Fact]
    public void ChangeId_RefusesAnIdInUse()
    {
        Node first = _registry.Create(NodeProviders.Feed);
        Node second = _registry.Create(NodeProviders.Feed);
        Assert.False(_registry.TryChangeId(second, first.Id));
        Assert.Same(first, _registry.Find(first.Id));
    }

    [Fact]
    public void Remove_ForgetsTheId()
    {
        Node node = _registry.Create(NodeProviders.Feed);
        _registry.Remove(node);
        Assert.Null(_registry.Find(node.Id));
    }

    [Fact]
    public void Title_DropsLineBreaksAndTrims()
    {
        Node node = _registry.Create(NodeProviders.Feed);
        node.Title = " My\nFeed ";
        Assert.Equal("My Feed", node.Title);
    }

    [Fact]
    public void InsertChild_PlacesAtPositionAndSetsParent()
    {
        Node folder = _registry.Create(NodeProviders.Folder);
        Node a = _registry.Create(NodeProviders.Feed);
        Node b = _registry.Create(NodeProviders.Feed);
        Node c = _registry.Create(NodeProviders.Feed);

        folder.InsertChild(a);
        folder.InsertChild(c);
        folder.InsertChild(b, 1);

        Assert.Equal([a, b, c], folder.Children);
        Assert.Same(folder, b.Parent);
    }

    [Fact]
    public void InsertChild_MovesANodeFromItsOldParent()
    {
        Node first = _registry.Create(NodeProviders.Folder);
        Node second = _registry.Create(NodeProviders.Folder);
        Node feed = _registry.Create(NodeProviders.Feed);
        first.InsertChild(feed);

        second.InsertChild(feed);

        Assert.Empty(first.Children);
        Assert.Equal([feed], second.Children);
        Assert.Same(second, feed.Parent);
    }

    [Fact]
    public void InsertChild_RefusesCycles()
    {
        Node outer = _registry.Create(NodeProviders.Folder);
        Node inner = _registry.Create(NodeProviders.Folder);
        outer.InsertChild(inner);

        Assert.Throws<InvalidOperationException>(() => inner.InsertChild(outer));
        Assert.Throws<InvalidOperationException>(() => outer.InsertChild(outer));
    }

    [Fact]
    public void RemoveChild_DetachesTheNode()
    {
        Node folder = _registry.Create(NodeProviders.Folder);
        Node feed = _registry.Create(NodeProviders.Feed);
        folder.InsertChild(feed);

        Assert.True(folder.RemoveChild(feed));
        Assert.Empty(folder.Children);
        Assert.Null(feed.Parent);
    }

    [Fact]
    public void IsAncestorOf_FollowsParents()
    {
        Node root = _registry.Create(NodeProviders.Root);
        Node folder = _registry.Create(NodeProviders.Folder);
        Node feed = _registry.Create(NodeProviders.Feed);
        root.InsertChild(folder);
        folder.InsertChild(feed);

        Assert.True(root.IsAncestorOf(feed));
        Assert.True(folder.IsAncestorOf(feed));
        Assert.False(feed.IsAncestorOf(root));
        Assert.False(feed.IsAncestorOf(feed));
    }

    [Fact]
    public void SetSort_ReportsWhetherAnythingChanged()
    {
        Node node = _registry.Create(NodeProviders.Feed);
        Assert.False(node.SetSort(NodeSortColumn.Time, reversed: true));
        Assert.True(node.SetSort(NodeSortColumn.Title, reversed: false));
        Assert.Equal((NodeSortColumn.Title, false), (node.SortColumn, node.SortReversed));
    }

    [Theory]
    [InlineData("https://example.com/feed.xml", "https://example.com/", "https://example.com/")]
    [InlineData("https://example.com/feed.xml", null, "https://example.com/feed.xml")]
    [InlineData("|generate-feed.sh", null, null)]
    [InlineData("|curl -s https://example.com/feed.xml", null, null)]
    [InlineData("/home/user/feed.xml", null, null)]
    public void BaseUrl_PrefersHomepageAndIgnoresCommandsAndFiles(string source, string? homepage, string? expected)
    {
        Node node = _registry.Create(NodeProviders.Feed);
        Subscription subscription = new(source);
        if (homepage is not null)
        {
            subscription.SetHomepage(homepage);
        }

        node.AttachSubscription(subscription);
        Assert.Equal(expected, node.BaseUrl);
    }

    [Fact]
    public void BaseUrl_IsNullWithoutSubscription()
    {
        Assert.Null(_registry.Create(NodeProviders.Folder).BaseUrl);
    }

    [Fact]
    public void AttachSubscription_LinksBothWaysOnce()
    {
        Node node = _registry.Create(NodeProviders.Feed);
        Subscription subscription = new("https://example.com/feed.xml");
        node.AttachSubscription(subscription);

        Assert.Same(subscription, node.Subscription);
        Assert.Same(node, subscription.Node);
        Assert.Throws<InvalidOperationException>(() => node.AttachSubscription(new Subscription("https://other.example/")));
    }

    [Fact]
    public void TypeName_IsTheFeedFormatForFeedsAndTheProviderIdOtherwise()
    {
        Node feed = _registry.Create(NodeProviders.Feed);
        Assert.Null(feed.TypeName);
        feed.AttachSubscription(new Subscription("https://example.com/feed.xml") { FeedFormat = "atom" });
        Assert.Equal("atom", feed.TypeName);
        Assert.Equal("vfolder", _registry.Create(NodeProviders.SearchFolder).TypeName);
        Assert.Equal("newsbin", _registry.Create(NodeProviders.NewsBin).TypeName);
    }

    [Fact]
    public void RuleCatalog_HasLifereasRulesWithLabels()
    {
        Assert.Equal(
            new[] { "exact", "exact_title", "exact_desc", "exact_author", "unread", "flagged", "enclosure", "podcast", "category", "feed_title", "feed_source", "parent_folder" },
            RuleCatalog.All.Select(static k => k.Id));
        Assert.Equal("Item title", RuleCatalog.Find("exact_title")?.Title(System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(RuleCatalog.Find("unread")?.NeedsParameter);
        Assert.Null(RuleCatalog.Find("no_such_rule"));
    }

    [Fact]
    public void SearchFolderDefinition_DefaultsToAnyMatch()
    {
        SearchFolderDefinition definition = new();
        Assert.True(definition.AnyMatch);
        Assert.False(definition.UnreadOnly || definition.TotalCount);
        Assert.Empty(definition.Rules);
    }

    [Theory]
    [InlineData("feed", NodeCapabilities.Update | NodeCapabilities.Export | NodeCapabilities.ShowUnreadCount)]
    [InlineData("folder", NodeCapabilities.AddChildren | NodeCapabilities.Subfolders | NodeCapabilities.Export)]
    [InlineData("root", NodeCapabilities.AddChildren | NodeCapabilities.Reorder)]
    [InlineData("vfolder", NodeCapabilities.ShowItemFavicons | NodeCapabilities.ExportItems)]
    [InlineData("newsbin", NodeCapabilities.ReceiveItems | NodeCapabilities.ShowItemCount)]
    [InlineData("source", NodeCapabilities.Update | NodeCapabilities.UpdateChildren)]
    public void Providers_HaveLifereaCapabilities(string id, NodeCapabilities expected)
    {
        INodeProvider provider = NodeProviders.All.Single(p => p.Id == id);
        Assert.Equal(expected, provider.Capabilities & expected);
    }

    [Theory]
    [InlineData("feed", NodeCapabilities.AddChildren)]
    [InlineData("vfolder", NodeCapabilities.Update | NodeCapabilities.Export)]
    [InlineData("newsbin", NodeCapabilities.Update | NodeCapabilities.Export)]
    [InlineData("root", NodeCapabilities.ShowItemFavicons)]
    public void Providers_LackCapabilitiesLifereaDoesNotGrant(string id, NodeCapabilities absent)
    {
        INodeProvider provider = NodeProviders.All.Single(p => p.Id == id);
        Assert.Equal(NodeCapabilities.None, provider.Capabilities & absent);
    }

    /// <summary>A <see cref="Random"/> that returns a fixed sequence from <see cref="Next(int)"/>.</summary>
    private sealed class ScriptedRandom(int[] values) : Random
    {
        private int _index;

        public override int Next(int maxValue) => values[_index++];
    }
}
