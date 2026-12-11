using Crea.Core.Model;

namespace Crea.Core.Tests.Model;

/// <summary>Ordered, typed metadata (liferea's metadata.c).</summary>
public sealed class MetadataListTests
{
    [Fact]
    public void Append_KeepsKeysInFirstAppendOrderAndSkipsDuplicateValues()
    {
        MetadataList metadata = new();
        metadata.Append("category", "b");
        metadata.Append("author", "x");
        metadata.Append("category", "a");
        metadata.Append("category", "b");

        Assert.Equal(new[] { "category", "author" }, metadata.Keys);
        Assert.Equal(new[] { "b", "a" }, metadata.GetValues("category"));
        Assert.Equal(new[] { ("category", "b"), ("category", "a"), ("author", "x") }, metadata.Entries);
    }

    [Fact]
    public void Append_IgnoresNull()
    {
        MetadataList metadata = new();
        metadata.Append("author", null);
        Assert.Empty(metadata.Keys);
    }

    [Fact]
    public void Append_TextIsStoredAsIs()
    {
        MetadataList metadata = new();
        metadata.Append("pubDate", "<b>not & checked</b>");
        Assert.Equal("<b>not & checked</b>", metadata.Get("pubDate"));
    }

    [Theory]
    [InlineData("https://example.com/a.png  ", "https://example.com/a.png")]
    [InlineData("https://example.com/?a=1&b=<2>", "https://example.com/?a=1&b=<2>")] // escaping keeps printable ASCII, as liferea does
    [InlineData("https://example.com/a b?x=1&y", "https://example.com/a%20b?x=1&y")]
    public void Append_UrlIsEscapedWhenItContainsMarkupAndTrimmed(string value, string expected)
    {
        MetadataList metadata = new();
        metadata.Append("homepage", value);
        Assert.Equal(expected, metadata.Get("homepage"));
    }

    [Theory]
    [InlineData("<b>Jane</b>", "<b>Jane</b>")]
    [InlineData("Tom & Jerry", "Tom &amp; Jerry")]
    [InlineData("<p onload='x()'>hi</p>", "<p>hi</p>")]
    public void Append_HtmlIsEscapedUnlessWellFormedAndStrippedOfDhtml(string value, string expected)
    {
        MetadataList metadata = new();
        metadata.Append("author", value);
        Assert.Equal(expected, metadata.Get("author"));
    }

    [Fact]
    public void Append_UnknownKeyIsTreatedAsHtml()
    {
        MetadataList metadata = new();
        metadata.Append("no-such-key", "a & b");
        Assert.Equal("a &amp; b", metadata.Get("no-such-key"));
    }

    [Fact]
    public void Append_UsesTypesRegisteredLater()
    {
        MetadataRegistry registry = MetadataRegistry.CreateDefault();
        registry.Register("feed-id", MetadataType.Text);
        MetadataList metadata = new(registry);
        metadata.Append("feed-id", "a & b");
        Assert.Equal("a & b", metadata.Get("feed-id"));
    }

    [Fact]
    public void Set_ReplacesAllValuesWithoutChecking()
    {
        MetadataList metadata = new();
        metadata.Append("homepage", "https://a.example/");
        metadata.Append("homepage", "https://b.example/");
        metadata.Set("homepage", "x & y");
        Assert.Equal(new[] { "x & y" }, metadata.GetValues("homepage"));
    }

    [Fact]
    public void Restore_KeepsStoredValuesAsTheyAreButSkipsDuplicates()
    {
        MetadataList metadata = new();
        metadata.Restore("author", "Tom & Jerry"); // Append would escape this
        metadata.Restore("author", "Tom & Jerry");
        Assert.Equal(new[] { "Tom & Jerry" }, metadata.GetValues("author"));
    }

    [Fact]
    public void Copy_IsIndependent()
    {
        MetadataList metadata = new();
        metadata.Append("category", "a");
        MetadataList copy = metadata.Copy();
        copy.Append("category", "b");
        Assert.Equal(new[] { "a" }, metadata.GetValues("category"));
        Assert.Equal(new[] { "a", "b" }, copy.GetValues("category"));
    }

    [Fact]
    public void Get_ReturnsNullForMissingKey()
    {
        MetadataList metadata = new();
        Assert.Null(metadata.Get("author"));
        Assert.Empty(metadata.GetValues("author"));
    }

    [Theory]
    [InlineData("mediathumbnail", MetadataType.Url)]
    [InlineData("mediadescription", MetadataType.Html)]
    [InlineData("enclosure", MetadataType.Text)]
    [InlineData("richContent", MetadataType.Html5)]
    public void DefaultRegistry_HasLifereaTypes(string key, MetadataType expected)
    {
        Assert.Equal(expected, MetadataRegistry.Default.GetType(key));
    }

    [Fact]
    public void ReplaceAll_TakesTheOtherListsKeysAndValuesOnly()
    {
        MetadataList list = new();
        list.Set("homepage", "https://old.example/");
        list.Set("description", "gone");
        MetadataList parsed = new();
        parsed.Set("homepage", "https://new.example/");
        parsed.Append("category", "a");
        parsed.Append("category", "b");

        list.ReplaceAll(parsed);
        parsed.Set("homepage", "https://changed-later.example/");

        Assert.Equal([("homepage", "https://new.example/"), ("category", "a"), ("category", "b")], list.Entries);
        list.ReplaceAll(list);
        Assert.Equal(3, list.Entries.Count);
    }
}
