using Crea.Core.Model;

namespace Crea.Core.Tests.Model;

/// <summary>Search folder rules: liferea's tests/rule.c cases, plus the combination of rules (itemset_check_item).</summary>
public sealed class SearchRulesTests
{
    private static readonly RuleNodeFacts PlanetExample = new("Planet Example", "https://example.com/feed.xml", "Tech Folder");

    /// <summary>liferea's make_item.</summary>
    private static Item MakeItem()
    {
        Item item = new() { Title = "Mixed Case Title", IsRead = false, IsFlagged = true, ParentNodeId = "feedid" };
        item.SetDescription("Body with KEYWORD and details");
        item.Metadata.Append("author", "Jane Writer");
        item.Metadata.Append("creator", "John Creator");
        item.Metadata.Append("category", "Tech");
        item.AddEnclosure(new Enclosure("https://example.com/file"));
        return item;
    }

    private static bool Eval(string ruleId, string value, Item item) =>
        SearchRules.Check(new SearchRule(ruleId, value, Additive: true), item, id => id == "feedid" ? PlanetExample : null);

    [Fact]
    public void ItemRules()
    {
        Item item = MakeItem();
        Assert.True(Eval("exact", "keyword", item));
        Assert.True(Eval("exact", "mixed", item));
        Assert.True(Eval("exact_title", "mixed", item));
        Assert.False(Eval("exact_title", "keyword", item));
        Assert.True(Eval("exact_desc", "details", item));
        Assert.False(Eval("exact_desc", "notfound", item));
        Assert.False(Eval("exact_desc", "mixed", item));
    }

    [Fact]
    public void AuthorRules()
    {
        Item item = MakeItem();
        Assert.True(Eval("exact_author", "writer", item));
        Assert.True(Eval("exact_author", "creator", item));
        Assert.False(Eval("exact_author", "nobody", item));
    }

    [Fact]
    public void StatusRules()
    {
        Item item = MakeItem();
        Assert.True(Eval("unread", string.Empty, item));
        Assert.True(Eval("flagged", string.Empty, item));
        Assert.True(Eval("enclosure", string.Empty, item));

        Item plain = new() { Title = "x", IsRead = true, IsFlagged = false };
        Assert.False(Eval("unread", string.Empty, plain));
        Assert.False(Eval("flagged", string.Empty, plain));
        Assert.False(Eval("enclosure", string.Empty, plain));
    }

    [Fact]
    public void CategoryRuleIsExactAndCaseSensitive()
    {
        Item item = MakeItem();
        Assert.True(Eval("category", "Tech", item));
        Assert.False(Eval("category", "News", item));
        Assert.False(Eval("category", "tech", item));
        Assert.False(Eval("category", "Te", item));
    }

    [Theory]
    [InlineData("audio/ogg", true)]
    [InlineData("audio/mpeg", true)]
    [InlineData("video/mp4", false)]
    [InlineData(null, false)]
    public void PodcastRule(string? mime, bool expected)
    {
        Item item = new() { Title = "x" };
        item.AddEnclosure(new Enclosure("https://example.com/media", mime, 123));
        Assert.Equal(expected, Eval("podcast", string.Empty, item));
    }

    [Fact]
    public void FeedRules()
    {
        Item item = MakeItem();
        Assert.True(Eval("feed_title", "planet", item));
        Assert.True(Eval("feed_source", "example.com", item));
        Assert.True(Eval("parent_folder", "tech", item));
        Assert.False(Eval("feed_title", "different", item));
        Assert.False(Eval("feed_source", "other-domain", item));
        Assert.False(Eval("parent_folder", "other-folder", item));

        item.ParentNodeId = "gone";
        Assert.False(Eval("feed_title", "planet", item));
    }

    [Fact]
    public void NodeFactsComeFromTheFeedList()
    {
        NodeRegistry registry = new();
        Node folder = registry.Create(NodeProviders.Folder);
        folder.Title = "Tech Folder";
        Node feed = registry.Create(NodeProviders.Feed);
        feed.Title = "Planet Example";
        feed.AttachSubscription(new Subscription("https://example.com/feed.xml"));
        folder.InsertChild(feed);

        Assert.Equal(PlanetExample, RuleNodeFacts.Of(feed));
        Assert.Equal(new RuleNodeFacts("Tech Folder", null, null), RuleNodeFacts.Of(folder));
    }

    [Fact]
    public void SingleQuotesInValuesAreIgnored()
    {
        Item item = new() { Title = "Dont panic" };
        Assert.True(Eval("exact_title", "don't", item));
    }

    [Fact]
    public void UnknownRulesNeverHold() => Assert.False(Eval("no_such_rule", "x", MakeItem()));

    [Theory]
    // any: one holding rule is enough; a negated rule holds when its check fails
    [InlineData(true, new[] { "unread+", "flagged+" }, true)]
    [InlineData(true, new[] { "exact_title:nothing+", "flagged+" }, true)]
    [InlineData(true, new[] { "exact_title:nothing+", "exact_desc:nothing+" }, false)]
    [InlineData(true, new[] { "exact_title:nothing-" }, true)] // liferea: false (negation ignored)
    [InlineData(true, new[] { "unread-", "exact_title:nothing+" }, false)]
    [InlineData(true, new[] { "unread-", "flagged+" }, true)]
    // all: every rule must hold
    [InlineData(false, new[] { "unread+", "flagged+" }, true)]
    [InlineData(false, new[] { "unread+", "flagged-" }, false)]
    [InlineData(false, new[] { "unread+", "exact_title:nothing-" }, true)]
    // no rules, or only unknown ones: everything matches (liferea)
    [InlineData(true, new string[0], true)]
    [InlineData(false, new string[0], true)]
    [InlineData(true, new[] { "bogus:x+" }, true)]
    public void RulesCombine(bool anyMatch, string[] rules, bool expected)
    {
        SearchFolderDefinition definition = new() { AnyMatch = anyMatch };
        foreach (string rule in rules)
        {
            bool additive = rule.EndsWith('+');
            string[] parts = rule[..^1].Split(':');
            definition.Rules.Add(new SearchRule(parts[0], parts.Length > 1 ? parts[1] : string.Empty, additive));
        }

        Assert.Equal(expected, SearchRules.Matches(definition, MakeItem(), _ => null));
    }
}
