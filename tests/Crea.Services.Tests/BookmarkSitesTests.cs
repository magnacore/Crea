using Crea.Storage.Settings;

namespace Crea.Services.Tests;

/// <summary>Social bookmarking (liferea's social.c and tests/social.c).</summary>
public sealed class BookmarkSitesTests
{
    private readonly CreaSettings _settings = new();
    private int _saves;

    private BookmarkSites Create() => new(_settings, () => _saves++);

    [Theory] // liferea's four cases, with the link and title escaped
    [InlineData("https://example.com/add?u={url}&t={title}", "https://example.com/add?u=https%3A%2F%2Fcoolsite.org&t=TITLE")]
    [InlineData("https://example.com/add?u={url}&abc", "https://example.com/add?u=https%3A%2F%2Fcoolsite.org&abc")]
    [InlineData("https://example.com/add?t={title}&u={url}&abc", "https://example.com/add?t=TITLE&u=https%3A%2F%2Fcoolsite.org&abc")]
    public void TheAddressCarriesTheLinkAndTitle(string url, string expected)
    {
        BookmarkSites sites = Create();
        Assert.True(sites.Register("test", url));
        Assert.True(sites.Select("test"));

        Assert.Equal(expected, sites.BookmarkUrl("https://coolsite.org", "TITLE"));
    }

    [Fact]
    public void ATitleCannotCutTheAddress()
    {
        BookmarkSites sites = Create();
        sites.Register("test", "https://example.com/add?u={url}&t={title}");
        sites.Select("test");

        Assert.Equal("https://example.com/add?u=https%3A%2F%2Fa.example%2F%3Fx%3D1%26y%3D2&t=Tom%20%26%20Jerry", sites.BookmarkUrl("https://a.example/?x=1&y=2", "Tom & Jerry"));
    }

    [Fact]
    public void LifereasSitesComeFirstAndTheFirstIsTheDefault()
    {
        BookmarkSites sites = Create();

        Assert.Equal(11, sites.Sites.Count);
        Assert.Equal(["blogmarks", "digg", "diigo", "Facebook", "Google Bookmarks", "Instapaper", "Linkagogo", "Linkroll", "netvouz", "Reddit", "Twitter"], sites.Sites.Select(static site => site.Name));
        Assert.Equal("blogmarks", sites.Selected.Name);
        _settings.SocialBookmarkSite = "Reddit";
        Assert.Equal("Reddit", sites.Selected.Name);
        _settings.SocialBookmarkSite = "Gone";
        Assert.Equal("blogmarks", sites.Selected.Name);
    }

    [Fact]
    public void ASiteWithoutAUrlPlaceholderIsRefused()
    {
        BookmarkSites sites = Create();

        Assert.False(sites.Register("broken", "https://example.com/add?t={title}"));
        Assert.DoesNotContain(sites.Sites, static site => site.Name == "broken");
    }

    [Fact]
    public void ChoosingSavesAndUnknownNamesChangeNothing()
    {
        BookmarkSites sites = Create();
        sites.Select("digg");

        Assert.False(sites.Select("nowhere"));
        sites.Unregister("nowhere");

        Assert.Equal(("digg", "digg", 1), (sites.Selected.Name, _settings.SocialBookmarkSite, _saves)); // liferea's lookup changed the choice
    }

    [Fact]
    public void ASiteRegisteredAgainIsReplacedAndCanBeRemoved()
    {
        BookmarkSites sites = Create();
        int changes = 0;
        sites.Changed += (_, _) => changes++;

        sites.Register("Mine", "https://one.example/?u={url}");
        sites.Register("Mine", "https://two.example/?u={url}");

        Assert.Single(sites.Sites, static site => site.Name == "Mine");
        Assert.Equal("https://two.example/?u={url}", sites.Sites[^1].Url);
        sites.Unregister("Mine");
        Assert.DoesNotContain(sites.Sites, static site => site.Name == "Mine");
        Assert.Equal(3, changes);
    }

    [Fact]
    public void TheLastSiteStays()
    {
        BookmarkSites sites = Create();

        foreach (string name in sites.Sites.Select(static site => site.Name).ToList())
        {
            sites.Unregister(name);
        }

        BookmarkSite last = Assert.Single(sites.Sites);
        Assert.Equal(last, sites.Selected); // "Bookmark at" always has a site
    }
}
