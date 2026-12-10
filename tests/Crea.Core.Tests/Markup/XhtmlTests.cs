using System.Xml.Linq;
using Crea.Core.Markup;

namespace Crea.Core.Tests.Markup;

/// <summary>XHTML extraction and markup-to-text conversion (liferea's xml.c).</summary>
public sealed class XhtmlTests
{
    private const string XhtmlDiv = "<div xmlns=\"http://www.w3.org/1999/xhtml\"";

    private static XElement FirstDescription(string xml) =>
        XmlDocumentParser.Parse(xml, null)!.Descendants("description").First();

    [Fact]
    public void Extract_Escaped_CopiesPrefixedNamespacesOfTheFeedRoot()
    {
        // Expected form taken from liferea's parse_enclosure.c discovery cases.
        XElement description = FirstDescription(
            "<rss version=\"2.0\" xmlns:media=\"http://search.yahoo.com/mrss/\"><channel><item><description>D</description></item></channel></rss>");
        Assert.Equal(
            XhtmlDiv + " xmlns:media=\"http://search.yahoo.com/mrss/\">D</div>",
            Xhtml.Extract(description, XhtmlMode.EscapedHtml, null));
    }

    [Fact]
    public void Extract_Escaped_WithoutPrefixedNamespacesGivesPlainDiv()
    {
        XElement description = FirstDescription("<rss version=\"1.0\"><channel><item><description>D</description></item></channel></rss>");
        Assert.Equal(XhtmlDiv + ">D</div>", Xhtml.Extract(description, XhtmlMode.EscapedHtml, null));
    }

    [Fact]
    public void Extract_Escaped_NeverDuplicatesTheDefaultNamespace()
    {
        // liferea copied the Atom default namespace too, emitting two xmlns attributes.
        XElement summary = XmlDocumentParser.Parse(
            "<feed xmlns=\"http://www.w3.org/2005/Atom\" xmlns:x=\"urn:x\"><summary>S</summary></feed>", null)!.Root!.Elements().First();
        Assert.Equal(XhtmlDiv + " xmlns:x=\"urn:x\">S</div>", Xhtml.Extract(summary, XhtmlMode.EscapedHtml, null));
    }

    [Fact]
    public void Extract_Escaped_ParsesEscapedHtml()
    {
        XElement description = FirstDescription("<rss><description>&lt;p&gt;Hi &amp;amp; bye&lt;br&gt;&lt;/p&gt;</description></rss>");
        Assert.Equal(XhtmlDiv + "><p>Hi &amp; bye<br></p></div>", Xhtml.Extract(description, XhtmlMode.EscapedHtml, null));
    }

    [Fact]
    public void Extract_Escaped_ReadsCdata()
    {
        XElement description = FirstDescription("<rss><description><![CDATA[<b>bold</b>]]></description></rss>");
        Assert.Equal(XhtmlDiv + "><b>bold</b></div>", Xhtml.Extract(description, XhtmlMode.EscapedHtml, null));
    }

    [Fact]
    public void Extract_Escaped_EmptyContentGivesEmptyDiv()
    {
        XElement description = FirstDescription("<rss><description>   </description></rss>");
        Assert.Equal(XhtmlDiv + "></div>", Xhtml.Extract(description, XhtmlMode.EscapedHtml, null));
    }

    [Fact]
    public void Extract_UsesInheritedXmlBaseResolvedAlongTheChain()
    {
        XElement description = FirstDescription(
            "<rss xml:base=\"https://example.com/blog/\"><item xml:base=\"posts/\"><description>D</description></item></rss>");
        Assert.Equal(
            XhtmlDiv + " xml:base=\"https://example.com/blog/posts/\">D</div>",
            Xhtml.Extract(description, XhtmlMode.EscapedHtml, "https://ignored.example/"));
    }

    [Fact]
    public void Extract_FallsBackToTheDefaultBase()
    {
        XElement description = FirstDescription("<rss><description>D</description></rss>");
        Assert.Equal(
            XhtmlDiv + " xml:base=\"https://example.com/\">D</div>",
            Xhtml.Extract(description, XhtmlMode.EscapedHtml, "https://example.com/"));
    }

    [Fact]
    public void Extract_Xhtml_SerializesChildElementsAsHtml()
    {
        XElement content = XmlDocumentParser.Parse(
            "<feed xmlns=\"http://www.w3.org/2005/Atom\"><content type=\"xhtml\"><div xmlns=\"http://www.w3.org/1999/xhtml\"><p>a &amp; b<br/><img src=\"x.png\"/></p></div></content></feed>",
            null)!.Root!.Elements().First();
        Assert.Equal(
            XhtmlDiv + "><div xmlns=\"http://www.w3.org/1999/xhtml\"><p>a &amp; b<br><img src=\"x.png\"></p></div></div>",
            Xhtml.Extract(content, XhtmlMode.Xhtml, null));
    }

    [Theory]
    [InlineData("<b>x</b>", true)]
    [InlineData("plain text", true)]
    [InlineData("a&nbsp;b", true)]
    [InlineData("a < b", false)]
    [InlineData("<a>", false)]
    [InlineData("&bogusentity;", false)]
    [InlineData(null, false)]
    public void IsWellFormed_ChecksXhtmlFragments(string? data, bool expected)
    {
        Assert.Equal(expected, Xhtml.IsWellFormed(data));
    }

    [Theory]
    [InlineData("a &amp; b", "a & b")]
    [InlineData("plain", "plain")]
    [InlineData("<b>bold</b> text", "bold text")]
    [InlineData("<br>", "<br>")] // no text at all: the input is kept
    [InlineData("&lt;b&gt;", "<b>")]
    public void Unhtmlize_ExtractsText(string input, string expected)
    {
        Assert.Equal(expected, Xhtml.Unhtmlize(input));
    }

    [Theory]
    [InlineData("<div xmlns=\"http://www.w3.org/1999/xhtml\">a &amp; <b>b</b></div>", "a & b")]
    [InlineData("a &amp; b", "a &amp; b")] // not a document: kept, as in liferea
    [InlineData("<div>x&nbsp;y</div>", "x y")]
    [InlineData("<div>kept</div><broken", "kept")] // text before an error survives
    [InlineData("no markup", "no markup")]
    public void Unxmlize_ExtractsText(string input, string expected)
    {
        Assert.Equal(expected, Xhtml.Unxmlize(input));
    }
}
