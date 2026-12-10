using Crea.Core.Model;

namespace Crea.Core.Tests.Model;

/// <summary>
/// Enclosure storage formats, from liferea's src/tests/parse_enclosure.c (parsing and
/// serialization cases; the discovery cases belong to feed parsing).
/// </summary>
public sealed class EnclosureTests
{
    [Fact]
    public void Parse_LegacyBareUrl()
    {
        Enclosure? enclosure = Enclosure.Parse("https://example.com/file.mp3");
        Assert.Equal(new Enclosure("https://example.com/file.mp3"), enclosure);
    }

    [Fact]
    public void Parse_LegacyEncodedFull()
    {
        Enclosure? enclosure = Enclosure.Parse("enc:1:audio/ogg:237423414:https://example.com/cool.ogg");
        Assert.Equal(new Enclosure("https://example.com/cool.ogg", "audio/ogg", 237423414, downloaded: true), enclosure);
    }

    [Fact]
    public void Parse_LegacyEncodedEmptyMime()
    {
        Enclosure? enclosure = Enclosure.Parse("enc:0::12:https://example.com/blob.bin");
        Assert.Equal(new Enclosure("https://example.com/blob.bin", null, 12), enclosure);
    }

    [Theory]
    [InlineData("enc:0:audio/mpeg:not-a-number:https://example.com/broken.mp3")]
    [InlineData("{\"downloaded\":true,\"mime\":\"audio/ogg\",\"size\":2000}")]
    [InlineData("{\"downloaded\":true,\"mime\":\"audi")]
    [InlineData("{\"url\":null}")]
    public void Parse_RejectsMalformedValues(string value)
    {
        Assert.Null(Enclosure.Parse(value));
    }

    [Fact]
    public void Parse_Json()
    {
        Enclosure? enclosure = Enclosure.Parse("{\"downloaded\":true,\"mime\":\"audio/ogg\",\"size\":1500,\"url\":\"https://example.com/cool.ogg\"}");
        Assert.Equal(new Enclosure("https://example.com/cool.ogg", "audio/ogg", 1500, downloaded: true), enclosure);
    }

    [Fact]
    public void Parse_JsonWithDimensions()
    {
        Enclosure? enclosure = Enclosure.Parse("{\"mime\":\"video/mp4\",\"width\":400,\"height\":300,\"url\":\"https://example.com/cool.mp4\"}");
        Assert.Equal(new Enclosure("https://example.com/cool.mp4", "video/mp4", null, 400, 300), enclosure);
    }

    [Theory]
    [InlineData("https://example.com/cool.ogg", "audio/ogg", 237423414L, "{\"mime\":\"audio/ogg\",\"size\":237423414,\"url\":\"https://example.com/cool.ogg\"}")]
    [InlineData("https://example.com/nomime.bin", null, 0L, "{\"url\":\"https://example.com/nomime.bin\"}")]
    [InlineData("https://example.com/a b.mp3", "audio/mpeg", -1L, "{\"mime\":\"audio/mpeg\",\"url\":\"https://example.com/a%20b.mp3\"}")]
    public void Serialize_MatchesLiferea(string url, string? mime, long size, string expected)
    {
        Assert.Equal(expected, new Enclosure(url, mime, size).Serialize());
    }

    [Fact]
    public void Serialize_WritesAllFieldsInLifereaOrder()
    {
        Enclosure enclosure = new("https://example.com/v.mp4", "video/mp4", 10, 640, 390, downloaded: true);
        Assert.Equal(
            "{\"downloaded\":true,\"mime\":\"video/mp4\",\"size\":10,\"width\":640,\"height\":390,\"url\":\"https://example.com/v.mp4\"}",
            enclosure.Serialize());
    }

    [Fact]
    public void Serialize_RoundTrips()
    {
        Enclosure enclosure = new("https://example.com/ä.mp3", "audio/mpeg", 99, downloaded: true);
        Assert.Equal(enclosure with { Url = "https://example.com/%C3%A4.mp3" }, Enclosure.Parse(enclosure.Serialize()));
    }
}
