using Crea.Core.Text;

namespace Crea.Core.Tests.Text;

/// <summary>
/// Date parsing and formatting. The parse cases are liferea's src/tests/parse_date.c, where a date
/// without a zone is UTC and an unparseable date is "no date".
/// </summary>
public sealed class FeedDateTests
{
    [Theory]
    [InlineData("Mi, 05 Nov 2014 19:24:38 +0100", 1415211878L)]
    [InlineData("Wed, 5 Nov 2014 18:04", 1415210640L)]
    [InlineData("Mi, 05 Nov 2014 18:04:58 ", 1415210698L)]
    [InlineData("Mi, 05 Nov 2014 18:04 ", 1415210640L)]
    [InlineData("Mi, 05 Nov 2014 18:04 IRST", 1415194440L)]
    [InlineData("05 Nov 14 18:04:35", 1415210675L)]
    [InlineData("05 Nov 14 18:04", 1415210640L)]
    [InlineData("Wed, 05 Nov 14 17:04:35 -0100", 1415210675L)]
    [InlineData("Do, 05 Nov 2014 18:04:58", 1415210698L)]
    public void ParseRfc822_ReadsLifereaCases(string input, long expectedUnixSeconds)
    {
        Assert.Equal(expectedUnixSeconds, FeedDate.ParseRfc822(input)?.ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("")]
    [InlineData("blabla")]
    [InlineData("05 Foo 2014 18:04")]
    [InlineData("05 Nov 2014")]
    public void ParseRfc822_ReturnsNullForUnparseableInput(string input)
    {
        Assert.Null(FeedDate.ParseRfc822(input));
    }

    [Theory]
    [InlineData("Fri, 03 Dec 99 01:38:34 GMT", 944185114L)]  // two-digit year above 68 is 19xx
    [InlineData("Fri, 03 Dec 68 01:38:34 GMT", 3121724314L)] // 68 and below is 20xx
    [InlineData("Wed, 05 Nov 2014 18:04:58 EST", 1415228698L)]
    [InlineData("Wed, 05 Nov 2014 18:04:58 EEST", 1415199898L)]
    [InlineData("Wed, 05 Nov 2014 18:04:58 (CET)", 1415207098L)]
    [InlineData("Wed, 05 Nov 2014 18:04:58 +01:30", 1415205298L)]
    [InlineData("Wed, 05 Nov 2014 18:04:58 +0100 (CET)", 1415207098L)] // liferea fell back to UTC here
    public void ParseRfc822_HandlesYearsAndZones(string input, long expectedUnixSeconds)
    {
        Assert.Equal(expectedUnixSeconds, FeedDate.ParseRfc822(input)?.ToUnixTimeSeconds());
    }

    [Fact]
    public void ParseRfc822_PrefersFirstTableEntryForAmbiguousIst()
    {
        // liferea's table lists IST twice (+0100 Irish, then +0530 Indian); the first wins.
        DateTimeOffset? parsed = FeedDate.ParseRfc822("Wed, 05 Nov 2014 18:00:00 IST");
        Assert.Equal(TimeSpan.FromHours(1), parsed?.Offset);
    }

    [Theory]
    [InlineData("2014-11-05T19:00:00+0100", 1415210400L)]
    [InlineData("2014-11-05", 1415145600L)]
    [InlineData("2014-11-04T10:15:16Z", 1415096116L)]
    [InlineData("2022-12-14T22:02:55", 1671055375L)]
    [InlineData("2014-11-05T19:00:00.123+01:00", 1415210400L)]
    [InlineData(" 2014-1-5 ", 1388880000L)]
    public void ParseIso8601_ReadsLifereaCases(string input, long expectedUnixSeconds)
    {
        Assert.Equal(expectedUnixSeconds, FeedDate.ParseIso8601(input)?.ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("")]
    [InlineData("blabla")]
    [InlineData("2014-22-22T31")]
    [InlineData("2014-11-05Tjunk")]
    public void ParseIso8601_ReturnsNullForUnparseableInput(string input)
    {
        Assert.Null(FeedDate.ParseIso8601(input));
    }

    [Fact]
    public void FormatRfc822Gmt_WritesEnglishGmtForm()
    {
        Assert.Equal("Wed, 05 Nov 2014 18:24:38 GMT", FeedDate.FormatRfc822Gmt(DateTimeOffset.FromUnixTimeSeconds(1415211878)));
    }
}
