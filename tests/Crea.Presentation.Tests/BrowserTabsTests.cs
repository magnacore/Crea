namespace Crea.Presentation.Tests;

/// <summary>The content notebook (liferea's browser_tabs.c) and where links open.</summary>
public sealed class BrowserTabsTests
{
    [Theory]
    [InlineData(true, false, false, LinkTarget.NewTab)]
    [InlineData(true, true, true, LinkTarget.NewTab)]
    [InlineData(false, true, false, LinkTarget.Internal)]
    [InlineData(false, false, true, LinkTarget.Internal)]
    [InlineData(false, false, false, LinkTarget.External)]
    public void LinksOpenWhereLifereaOpensThem(bool middleClick, bool inTab, bool browseInside, LinkTarget expected) =>
        Assert.Equal(expected, LinkPolicy.Decide(middleClick, inTab, browseInside));

    [Theory]
    [InlineData("https://example.org", "example.org")]
    [InlineData("http://a.example", "a.example")]
    [InlineData("A long title for a tab", "A long title for…")]
    [InlineData("", "Untitled")]
    [InlineData(null, "Untitled")]
    public void TabLabelsAreShortAndWithoutTheScheme(string? title, string expected)
    {
        Assert.Equal(expected, BrowserTabsViewModel.LabelFor(title));
        Assert.True(expected.Length <= BrowserTabsViewModel.LabelWidth);
    }

    [Fact]
    public void TheHeadlinesPageIsAlwaysThereAndCannotBeClosed()
    {
        BrowserTabsViewModel tabs = new();

        Assert.Single(tabs.Tabs);
        Assert.Same(tabs.Headlines, tabs.Current);
        Assert.False(tabs.ShowTabStrip);
        Assert.False(tabs.CloseCurrent());
        Assert.Single(tabs.Tabs);
    }

    [Fact]
    public void ClosingATabShowsTheOneBeforeIt()
    {
        BrowserTabsViewModel tabs = new();
        TabViewModel first = tabs.Open("https://one.example");
        TabViewModel second = tabs.Open("https://two.example");

        Assert.True(tabs.ShowTabStrip);
        Assert.Same(second, tabs.Current);
        Assert.True(tabs.CloseCurrent());
        Assert.Same(first, tabs.Current);
        Assert.True(tabs.Close(first));
        Assert.Same(tabs.Headlines, tabs.Current);
        Assert.False(tabs.ShowTabStrip);
    }

    [Fact]
    public void ClosingABackgroundTabKeepsTheShownOne()
    {
        BrowserTabsViewModel tabs = new();
        TabViewModel background = tabs.Open("https://one.example", activate: false);

        Assert.Same(tabs.Headlines, tabs.Current);
        Assert.True(tabs.Close(background));
        Assert.Same(tabs.Headlines, tabs.Current);
    }

    [Fact]
    public void TheUpdateMonitorOpensOnce()
    {
        BrowserTabsViewModel tabs = new();
        TabViewModel monitor = tabs.OpenUpdateMonitor();
        tabs.ShowHeadlines();

        Assert.Same(monitor, tabs.OpenUpdateMonitor());
        Assert.Equal(2, tabs.Tabs.Count);
        Assert.True(monitor.IsUpdateMonitor);
        Assert.Same(monitor, tabs.Current);
    }
}
