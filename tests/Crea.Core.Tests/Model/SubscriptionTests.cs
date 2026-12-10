using Crea.Core.Model;

namespace Crea.Core.Tests.Model;

/// <summary>Subscription rules from liferea's subscription.c.</summary>
public sealed class SubscriptionTests
{
    [Theory]
    [InlineData("https://example.com/feed.xml", "https://example.com/feed.xml")]
    [InlineData("  https://example.com/feed.xml \n", "https://example.com/feed.xml")]
    [InlineData("feed://example.com/rss", "http://example.com/rss")]
    [InlineData("feed://https://example.com/rss", "https://example.com/rss")]
    [InlineData("feed:https://example.com/rss", "https://example.com/rss")]
    [InlineData("|my-script.sh --arg", "|my-script.sh --arg")]
    [InlineData("/home/user/feed.xml", "/home/user/feed.xml")]
    public void Constructor_NormalizesTheSource(string source, string expected)
    {
        Subscription subscription = new(source);
        Assert.Equal(expected, subscription.Source);
        Assert.Equal(expected, subscription.OriginalSource);
    }

    [Fact]
    public void Constructor_UsesLifereaDefaults()
    {
        Subscription subscription = new("https://example.com/feed.xml");
        Assert.Equal(UpdateInterval.UseDefault, subscription.UpdateInterval);
        Assert.Equal(CacheLimit.Default, subscription.CacheLimit);
        Assert.NotNull(subscription.UpdateOptions);
        Assert.NotNull(subscription.UpdateState);
    }

    [Fact]
    public void Constructor_WithoutSourceLeavesItUnset()
    {
        Subscription subscription = new(null);
        Assert.Null(subscription.Source);
        Assert.Null(subscription.OriginalSource);
    }

    [Fact]
    public void SetSource_KeepsTheOriginalAndForgetsCookies()
    {
        Subscription subscription = new("https://example.com/old.xml");
        subscription.UpdateState.Cookies = "session=1";

        subscription.SetSource("https://example.com/new.xml  ");

        Assert.Equal("https://example.com/new.xml", subscription.Source);
        Assert.Equal("https://example.com/old.xml", subscription.OriginalSource);
        Assert.Null(subscription.UpdateState.Cookies);
    }

    [Theory]
    [InlineData("https://example.com/", "https://example.com/")]
    [InlineData("about.html", "https://example.com/feeds/about.html")]
    [InlineData("/about", "https://example.com/about")]
    public void SetHomepage_ExpandsRelativeUrlsAgainstTheSourceDirectory(string homepage, string expected)
    {
        Subscription subscription = new("https://example.com/feeds/rss.xml");
        subscription.SetHomepage(homepage);
        Assert.Equal(expected, subscription.Homepage);
        Assert.Equal(expected, subscription.Metadata.Get("homepage"));
    }

    [Fact]
    public void SetHomepage_IgnoresNull()
    {
        Subscription subscription = new("https://example.com/feed.xml");
        subscription.SetHomepage("https://example.com/");
        subscription.SetHomepage(null);
        Assert.Equal("https://example.com/", subscription.Homepage);
    }
}
