using System.Text;

namespace Crea.Parsing.Tests;

/// <summary>Bytes to text as libxml2 decided: BOM, then XML declaration, else UTF-8.</summary>
public sealed class FeedTextTests
{
    static FeedTextTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [Fact]
    public void Decode_DefaultsToUtf8()
    {
        Assert.Equal("<rss>ä🥷</rss>", FeedText.Decode(Encoding.UTF8.GetBytes("<rss>ä🥷</rss>")));
    }

    [Fact]
    public void Decode_HonoursTheXmlDeclaration()
    {
        byte[] latin1 = Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss>caf\u00e9</rss>");
        Assert.Contains("caf\u00e9", FeedText.Decode(latin1), StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_SupportsLegacyCodePages()
    {
        byte[] windows1252 = Encoding.GetEncoding(1252).GetBytes("<?xml version='1.0' encoding='windows-1252'?><t>\u20ac</t>");
        Assert.Contains("\u20ac", FeedText.Decode(windows1252), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")] // a declaration readable as ASCII cannot be UTF-16
    [InlineData("no-such-encoding")]
    public void Decode_FallsBackToUtf8(string declared)
    {
        byte[] data = Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"{declared}\"?><t>ä</t>");
        Assert.Contains("<t>ä</t>", FeedText.Decode(data), StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_ByteOrderMarksWinAndAreRemoved()
    {
        Assert.Equal("<t>ä</t>", FeedText.Decode([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("<t>ä</t>")]));
        Assert.Equal("<t>ä</t>", FeedText.Decode([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("<t>ä</t>")]));
        Assert.Equal("<t>ä</t>", FeedText.Decode([.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes("<t>ä</t>")]));
    }

    [Fact]
    public void Decode_ParsesAfterDecodingADeclaredLegacyEncoding()
    {
        byte[] latin1 = Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss><channel><title>Caf\u00e9</title></channel></rss>");
        FeedParseResult result = ParserHarness.Parse(FeedText.Decode(latin1));
        Assert.Equal("Caf\u00e9", result.Title);
    }
}
