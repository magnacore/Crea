using System.Collections;
using System.Xml.Linq;
using System.Xml.XPath;
using Crea.Core.Markup;

namespace Crea.Core.Tests.Markup;

/// <summary>
/// Strict XML and lenient HTML parsing. The XPath and stripper cases are liferea's
/// src/tests/parse_xml.c; the security cases are Crea's own.
/// </summary>
public sealed class MarkupParsingTests
{
    private static bool Finds(XDocument document, string xpath) =>
        document.XPathEvaluate(xpath) is IEnumerable results && results.Cast<object>().Any();

    [Theory]
    [InlineData("<?xml version = \"1.0\"?>\n<nothing/>", "/html/body")] // a body is always created
    [InlineData("<?xml version = \"1.0\"?>\n<html><body/></html>", "/html/body")]
    [InlineData("<!DOCTYPE html>\n<html lang=\"de\"\tdata-responsive>\n<head><title>Title</title>\n<body>jssj</body></html>", "/html/body")]
    [InlineData("<html><head><link rel=\"alternate\" type=\"application/atom+xml\" title=\"Aktuelle News von heise online\" href=\"https://www.heise.de/rss/heise-atom.xml\"></head></html>", "/html/head/link[@rel='alternate' and @type='application/atom+xml']/@href")]
    [InlineData("<?xml version=\"1.0\" encoding=\"utf-8\"?><feed xmlns=\"http://www.w3.org/2005/Atom\"><title>T</title><link rel=\"alternate\" href=\"http://localhost\"/><entry><title>i1</title><link href=\"http://localhost/item1.html\"/><summary>D</summary></entry></feed>", "//link[@rel='alternate']/@href")]
    public void ParseHtml_ProducesQueryableTree(string html, string xpath)
    {
        Assert.True(Finds(HtmlDocumentParser.Parse(html), xpath));
    }

    [Fact]
    public void ParseHtml_DropsAttributesThatAreNotXmlNames()
    {
        XDocument document = HtmlDocumentParser.Parse("<p @click=\"x\" :bound=\"y\" class=\"keep\">t</p>");
        XElement paragraph = document.Descendants("p").Single();
        Assert.Equal("keep", (string?)paragraph.Attribute("class"));
        Assert.Single(paragraph.Attributes());
    }

    [Theory]
    [InlineData("<div onload='alert(\"Hallo\");'></div>< div onload=\"alert('Hallo');\"></div>", "//div/@onload")]
    [InlineData("<head><meta http-equiv='Refresh' content='5' /></head>", "//meta")]
    [InlineData("<div><wbr/></div>", "//wbr")]
    [InlineData("<div><body>abc</body></div>", "//div/body")]
    [InlineData("<div><script type='text/javascript'>Some script\n</ script><script src='somewhere'/><script>alert('Hallo');</script></div>", "//script")]
    [InlineData("<div><iframe>Some iframe\n</iframe><iframe/><iframe>another iframe</iframe></div>", "//iframe")]
    public void StripDhtml_RemovesDynamicHtml(string html, string forbiddenXPath)
    {
        string stripped = Xhtml.StripDhtml(html);
        Assert.False(Finds(HtmlDocumentParser.Parse(stripped), forbiddenXPath));
    }

    [Fact]
    public void StripDhtml_KeepsOrdinaryContent()
    {
        Assert.Equal("<p class=\"x\">Hello <b>world</b></p>", Xhtml.StripDhtml("<p class=\"x\">Hello <b>world</b></p>"));
    }

    [Fact]
    public void ParseXml_ReadsWellFormedDocument()
    {
        XDocument? document = XmlDocumentParser.Parse("<rss><channel><title>T</title></channel></rss>", null);
        Assert.Equal("T", document?.Root?.Element("channel")?.Element("title")?.Value);
    }

    [Fact]
    public void ParseXml_RejectsMalformedDocumentAndReportsWhere()
    {
        List<string> errors = [];
        Assert.Null(XmlDocumentParser.Parse("<rss><channel></rss>", errors));
        Assert.Contains(errors, message => message.StartsWith("Line 1, Column", StringComparison.Ordinal));
    }

    [Fact]
    public void ParseXml_ResolvesNamedHtmlEntities()
    {
        XDocument? document = XmlDocumentParser.Parse("<t>a&nbsp;b&eacute;&amp;&mdash;</t>", null);
        Assert.Equal("a bé&—", document?.Root?.Value);
    }

    [Fact]
    public void ParseXml_LeavesEntityTextInsideCdataAlone()
    {
        XDocument? document = XmlDocumentParser.Parse("<t><![CDATA[a&nbsp;b]]></t>", null);
        Assert.Equal("a&nbsp;b", document?.Root?.Value);
    }

    [Fact]
    public void ParseXml_RejectsUnknownEntities()
    {
        Assert.Null(XmlDocumentParser.Parse("<t>&bogusentity;</t>", null));
    }

    [Fact]
    public void ParseXml_NeverReadsExternalEntities()
    {
        string path = Path.Combine(Path.GetTempPath(), "crea-xxe-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, "SECRET");
        try
        {
            string xml = $"<!DOCTYPE t [<!ENTITY x SYSTEM \"file://{path}\">]><t>&x;</t>";
            XDocument? document = XmlDocumentParser.Parse(xml, null);
            Assert.DoesNotContain("SECRET", document?.Root?.Value ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ParseXml_RefusesEntityExpansionBombs()
    {
        string xml = "<!DOCTYPE t [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\">"
            + "<!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\"><!ENTITY d \"&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;\">"
            + "<!ENTITY e \"&d;&d;&d;&d;&d;&d;&d;&d;&d;&d;\"><!ENTITY f \"&e;&e;&e;&e;&e;&e;&e;&e;&e;&e;\">"
            + "<!ENTITY g \"&f;&f;&f;&f;&f;&f;&f;&f;&f;&f;\">]><t>&g;</t>";
        List<string> errors = [];
        Assert.Null(XmlDocumentParser.Parse(xml, errors));
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void ParseXml_ExpandsSmallInternalEntities()
    {
        XDocument? document = XmlDocumentParser.Parse("<!DOCTYPE t [<!ENTITY who \"world\">]><t>hello &who;</t>", null);
        Assert.Equal("hello world", document?.Root?.Value);
    }

    [Fact]
    public void ParseStream_HonoursTheDeclaredEncoding()
    {
        byte[] latin1 = System.Text.Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><t>caf\u00e9</t>");
        using MemoryStream stream = new(latin1);
        Assert.Equal("caf\u00e9", XmlDocumentParser.Parse(stream, null)?.Root?.Value);
    }

    [Fact]
    public void ParseStream_RefusesEntityExpansionBombsAndReportsErrors()
    {
        string bomb = "<!DOCTYPE t [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\">"
            + "<!ENTITY d \"&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;\"><!ENTITY e \"&d;&d;&d;&d;&d;&d;&d;&d;&d;&d;\"><!ENTITY f \"&e;&e;&e;&e;&e;&e;&e;&e;&e;&e;\">"
            + "<!ENTITY g \"&f;&f;&f;&f;&f;&f;&f;&f;&f;&f;\">]><t>&g;</t>";
        using MemoryStream stream = new(System.Text.Encoding.UTF8.GetBytes(bomb));
        List<string> errors = [];
        Assert.Null(XmlDocumentParser.Parse(stream, errors));
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void ParseStream_LeavesTheStreamOpen()
    {
        using MemoryStream stream = new(System.Text.Encoding.UTF8.GetBytes("<t/>"));
        XmlDocumentParser.Parse(stream, null);
        Assert.True(stream.CanRead);
    }
}
