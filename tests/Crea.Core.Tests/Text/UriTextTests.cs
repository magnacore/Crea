using Crea.Core.Text;

namespace Crea.Core.Tests.Text;

/// <summary>
/// URI escaping and resolution. The first cases of each test are liferea's src/tests/parse_uri.c.
/// </summary>
public sealed class UriTextTests
{
    [Theory]
    [InlineData("https://example.com/?abc=123&def=15", "https://example.com/?abc=123&def=15")]
    [InlineData("https://example.com/?abc=1+2", "https://example.com/?abc=1+2")]
    [InlineData("https://example.com/?abc=1 2", "https://example.com/?abc=1%202")]
    [InlineData("https://example.com/?szukaj=%AF%F3%B3ty%20dom", "https://example.com/?szukaj=%AF%F3%B3ty%20dom")]
    [InlineData("https://example.com/?abc=äöü&def=?'\"", "https://example.com/?abc=%C3%A4%C3%B6%C3%BC&def=?'\"")]
    public void Sanitize_ReadsLifereaCases(string input, string expected)
    {
        Assert.Equal(expected, UriText.Sanitize(input));
    }

    [Theory]
    [InlineData("https://example.com/100%25.html", "https://example.com/100%25.html")]   // liferea turned %25 into a bare %
    [InlineData("https://example.com/a%2Fb", "https://example.com/a%2Fb")]               // liferea turned %2F into a path separator
    [InlineData("https://example.com/50% off", "https://example.com/50%25%20off")]       // a bare % is escaped
    [InlineData("  https://example.com/x  ", "https://example.com/x")]
    [InlineData("https://example.com/\u0001", "https://example.com/%01")]
    public void Sanitize_KeepsExistingEscapesAndEscapesTheRest(string input, string expected)
    {
        Assert.Equal(expected, UriText.Sanitize(input));
    }

    [Theory]
    [InlineData("https://example.com/a/b.html", "https://example.com", "https://example.com/a/b.html")]
    [InlineData("https://example.com/a/b.html", "http://example.com", "https://example.com/a/b.html")]
    [InlineData("https://example.com/a/b.html", "htp://example.com", "https://example.com/a/b.html")]
    [InlineData("/a/b.html", "https://example.com", "https://example.com/a/b.html")]
    [InlineData("a/b.html", "https://example.com", "https://example.com/a/b.html")]
    [InlineData("/b.html", "https://example.com/a", "https://example.com/b.html")]
    [InlineData("b.html", "https://example.com/a", "https://example.com/b.html")]
    [InlineData("/b.html", "https://example.com/a/", "https://example.com/b.html")]
    public void BuildUrl_ReadsLifereaCases(string url, string baseUrl, string expected)
    {
        Assert.Equal(expected, UriText.BuildUrl(url, baseUrl));
    }

    [Theory]
    [InlineData("../c.html", "https://example.com/a/b/index.html", "https://example.com/a/c.html")]
    [InlineData("./c.html", "https://example.com/a/b/", "https://example.com/a/b/c.html")]
    [InlineData("//cdn.example.org/x.png", "https://example.com/a/", "https://cdn.example.org/x.png")]
    [InlineData("?page=2", "https://example.com/list?page=1", "https://example.com/list?page=2")]
    [InlineData("#top", "https://example.com/a/b.html?q=1", "https://example.com/a/b.html?q=1#top")]
    [InlineData("", "https://example.com/a/b.html?q=1", "https://example.com/a/b.html?q=1")]
    [InlineData("c d.html", "https://example.com/a/", "https://example.com/a/c%20d.html")]
    [InlineData("../../../../x", "https://example.com/a/", "https://example.com/x")]
    public void BuildUrl_ResolvesRelativeReferencesPerRfc3986(string url, string baseUrl, string expected)
    {
        Assert.Equal(expected, UriText.BuildUrl(url, baseUrl));
    }

    [Theory]
    [InlineData("b.html", null, "b.html")]
    [InlineData("b.html", "not a uri", "b.html")]
    [InlineData("b.html", "/only/a/path", "b.html")]
    public void BuildUrl_ReturnsTheEscapedReferenceWithoutAUsableBase(string url, string? baseUrl, string expected)
    {
        Assert.Equal(expected, UriText.BuildUrl(url, baseUrl));
    }

    [Theory]
    [InlineData("a%20b", "a b")]
    [InlineData("%C3%A4", "ä")]
    [InlineData("100%", "100%")]
    [InlineData("%zz", "%zz")]
    public void Unescape_DecodesPercentEscapesAsUtf8(string input, string expected)
    {
        Assert.Equal(expected, UriText.Unescape(input));
    }

    [Theory]
    [InlineData("http://example.com", true)]
    [InlineData("gopher://example.com", true)]
    [InlineData("/local/file.xml", false)]
    [InlineData("|my-command", false)]
    public void IsAbsoluteUrl_RequiresSchemeSeparator(string value, bool expected)
    {
        Assert.Equal(expected, UriText.IsAbsoluteUrl(value));
    }
}
