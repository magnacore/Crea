using Crea.Core.Model;

namespace Crea.Core.Tests.Model;

/// <summary>Item rules from liferea's item.c.</summary>
public sealed class ItemTests
{
    [Theory]
    [InlineData("  A\r\ntitle\n ", "A  title")]
    [InlineData(null, "")]
    public void Title_DropsLineBreaksAndTrims(string? title, string expected)
    {
        Item item = new() { Title = title };
        Assert.Equal(expected, item.Title);
    }

    [Fact]
    public void SetDescription_KeepsTheLongestDescription()
    {
        Item item = new();
        item.SetDescription("short");
        item.SetDescription("a longer description");
        item.SetDescription("tiny");
        item.SetDescription(null);
        Assert.Equal("a longer description", item.Description);
    }

    [Theory]
    [InlineData("  https://example.com/post  ", "https://example.com/post")] // liferea dropped this link
    [InlineData("\n  https://example.com/post\n", "https://example.com/post")]
    [InlineData("http://example.com/post", "http://example.com/post")]
    [InlineData("gopher://example.com/0/post", "gopher://example.com/0/post")]
    [InlineData("/relative/post", "/relative/post")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("ftp://example.com/file", null)]
    [InlineData("relative/post", null)]
    [InlineData(null, null)]
    public void Link_AcceptsOnlyWebGopherAndRootRelativeLinks(string? link, string? expected)
    {
        Item item = new() { Link = link };
        Assert.Equal(expected, item.Link);
    }

    [Fact]
    public void SetTime_MarksTheTimeValid()
    {
        Item item = new();
        Assert.False(item.HasValidTime);
        item.SetTime(DateTimeOffset.FromUnixTimeSeconds(1415211878));
        Assert.True(item.HasValidTime);
        Assert.Equal(1415211878, item.Time?.ToUnixTimeSeconds());
    }

    [Fact]
    public void SetTime_AtTheEpochIsNotAValidTime()
    {
        Item item = new();
        item.SetTime(DateTimeOffset.UnixEpoch);
        Assert.False(item.HasValidTime);
    }

    [Fact]
    public void SetFallbackTime_FillsAMissingDateWithoutMarkingItValid()
    {
        Item item = new();
        item.SetFallbackTime(DateTimeOffset.FromUnixTimeSeconds(500));
        Assert.Equal(500, item.Time?.ToUnixTimeSeconds());
        Assert.False(item.HasValidTime);
    }

    [Fact]
    public void SetFallbackTime_KeepsAnExistingDate()
    {
        Item item = new();
        item.SetTime(DateTimeOffset.FromUnixTimeSeconds(100));
        item.SetFallbackTime(DateTimeOffset.FromUnixTimeSeconds(500));
        Assert.Equal(100, item.Time?.ToUnixTimeSeconds());
        Assert.True(item.HasValidTime);
    }

    [Fact]
    public void AddEnclosure_StoresItInMetadata()
    {
        Item item = new();
        item.AddEnclosure(new Enclosure("https://example.com/a.mp3", "audio/mpeg"));
        Assert.True(item.HasEnclosure);
        Assert.Equal("{\"mime\":\"audio/mpeg\",\"url\":\"https://example.com/a.mp3\"}", item.Metadata.Get("enclosure"));
        Assert.Equal([new Enclosure("https://example.com/a.mp3", "audio/mpeg")], item.Enclosures);
    }

    [Fact]
    public void Author_ComesFromMetadata()
    {
        Item item = new();
        item.Metadata.Append("author", "Jane");
        Assert.Equal("Jane", item.Author);
    }

    [Fact]
    public void Teaser_IsPlainCollapsedEscapedText()
    {
        Item item = new();
        item.SetDescription("<div xmlns=\"http://www.w3.org/1999/xhtml\"><p>Hello</p>\n\n<p>world   &amp; &lt;more&gt;</p></div>");
        Assert.Equal("Hello world &amp; &lt;more&gt;", item.Teaser);
    }

    [Fact]
    public void Teaser_IsCutAtTheLastSpaceBefore200Characters()
    {
        string words = string.Join(' ', Enumerable.Repeat("abcdefghijk", 30)); // 359 characters; character 200 is mid-word
        Item item = new();
        item.SetDescription("<div>" + words + "</div>");
        Assert.Equal(string.Join(' ', Enumerable.Repeat("abcdefghijk", 16)), item.Teaser); // 191 characters: back to the last whole word
    }

    [Fact]
    public void Teaser_IsEmptyWithoutDescription()
    {
        Assert.Equal(string.Empty, new Item().Teaser);
    }

    [Theory]
    [InlineData("https://example.com/post", "https://other.example/", "https://example.com/post")]
    [InlineData("/post", "https://example.com/blog/", "https://example.com/post")]
    [InlineData("/post", null, "/post")]
    public void MakeLink_ResolvesRelativeLinksAgainstTheFeedBase(string link, string? baseUrl, string expected)
    {
        Item item = new() { Link = link };
        Assert.Equal(expected, item.MakeLink(baseUrl));
    }

    [Fact]
    public void MakeLink_IsNullWithoutLink()
    {
        Assert.Null(new Item().MakeLink("https://example.com/"));
    }

    [Fact]
    public void Copy_KeepsContentAndStateButNotOwnership()
    {
        Item item = new() { Id = 42, Title = "T", Link = "https://example.com/p", SourceId = "guid", HasValidGuid = true, IsRead = true, IsFlagged = true, NodeId = "abcdefg", ParentNodeId = "abcdefg" };
        item.SetDescription("D");
        item.SetTime(DateTimeOffset.FromUnixTimeSeconds(100));
        item.AddEnclosure(new Enclosure("https://example.com/a.mp3"));
        item.Metadata.Append("category", "one");
        item.Metadata.Append("category", "two");

        Item copy = item.Copy();
        copy.Metadata.Append("category", "only-in-copy");

        Assert.Equal(0, copy.Id);
        Assert.Null(copy.NodeId);
        Assert.Equal(42, copy.SourceNr);
        Assert.Equal(("T", "https://example.com/p", "guid", "D"), (copy.Title, copy.Link, copy.SourceId, copy.Description));
        Assert.True(copy.IsRead && copy.IsFlagged && copy.HasValidGuid && copy.HasValidTime && copy.HasEnclosure);
        Assert.Equal(item.Time, copy.Time);
        Assert.Equal(new[] { "one", "two", "only-in-copy" }, copy.Metadata.GetValues("category"));
        Assert.Equal(new[] { "one", "two" }, item.Metadata.GetValues("category"));
    }
}
