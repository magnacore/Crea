using System.Text;
using System.Xml.Linq;
using Crea.Core.Model;

namespace Crea.Services.Tests;

/// <summary>"Export Items To File" (liferea's node_save_items_to_file).</summary>
public sealed class ItemExportTests
{
    private static XElement Export(IEnumerable<Item> items, string? link = "https://site.example/")
    {
        using MemoryStream output = new();
        ItemExport.WriteRss(output, "Planet", link, items, static _ => "https://site.example/");
        return XDocument.Parse(Encoding.UTF8.GetString(output.ToArray())).Root!;
    }

    [Fact]
    public void ItemsBecomeAnRss20Channel()
    {
        Item item = Harness.NewItem("guid-1", day: 2);
        item.Link = "/post/1";
        item.Metadata.Set("author", "Jane <jane@example.org>");
        item.Metadata.Append("category", "news");
        item.Metadata.Append("category", "tech");
        item.Metadata.Set("commentsUri", "https://site.example/post/1#comments");
        item.Metadata.Append("enclosure", new Enclosure("https://site.example/a.mp3", "audio/mpeg", 1234).Serialize());

        XElement rss = Export([item]);

        Assert.Equal(("rss", "2.0"), (rss.Name.LocalName, (string?)rss.Attribute("version")));
        XElement channel = rss.Element("channel")!;
        Assert.Equal(("Planet", "https://site.example/", "Crea"), ((string?)channel.Element("title"), (string?)channel.Element("link"), (string?)channel.Element("generator")));
        Assert.False(string.IsNullOrEmpty((string?)channel.Element("description")));
        XElement exported = channel.Element("item")!;
        Assert.Equal("Title guid-1", (string?)exported.Element("title"));
        Assert.Equal("https://site.example/post/1", (string?)exported.Element("link"));
        Assert.Equal("guid-1", (string?)exported.Element("guid"));
        Assert.Equal("Thu, 03 Dec 2026 00:00:00 GMT", (string?)exported.Element("pubDate"));
        Assert.Equal("Jane <jane@example.org>", (string?)exported.Element("author"));
        Assert.Equal(["news", "tech"], exported.Elements("category").Select(static category => category.Value));
        Assert.Equal("https://site.example/post/1#comments", (string?)exported.Element("comments"));
        XElement enclosure = exported.Element("enclosure")!;
        Assert.Equal(("https://site.example/a.mp3", "audio/mpeg", "1234"), ((string?)enclosure.Attribute("url"), (string?)enclosure.Attribute("type"), (string?)enclosure.Attribute("length")));
        Assert.Equal("Body guid-1", (string?)exported.Element("description"));
    }

    [Fact]
    public void ADescriptionWithACdataEndSurvives()
    {
        Item item = Harness.NewItem("x");
        item.SetDescription("<p>a]]>b]]>c</p>");

        XElement exported = Export([item]).Element("channel")!.Element("item")!;

        Assert.Equal("<p>a]]>b]]>c</p>", exported.Element("description")!.Value);
    }

    [Fact]
    public void ItemsWithoutGuidOrDateLeaveThemOut()
    {
        Item item = new() { Title = "Bare", SourceId = "not-a-guid", HasValidGuid = false };

        XElement exported = Export([item], link: null).Element("channel")!.Element("item")!;

        Assert.Null(exported.Element("guid"));
        Assert.Null(exported.Element("pubDate"));
        Assert.Null(exported.Element("description"));
        Assert.Null(Export([item], link: null).Element("channel")!.Element("link"));
    }
}
