using System.Globalization;
using Crea.Core.Text;

namespace Crea.Core.Tests.Text;

/// <summary>
/// The item list's date column, ported from liferea's date_format_nice: today, yesterday, the
/// last week, this year and older dates each get their own form.
/// </summary>
public sealed class RelativeDateFormatterTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    // Wednesday 2014-11-05 20:00 UTC
    private static readonly DateTimeOffset Now = new(2014, 11, 5, 20, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Formats and replaces the narrow no-break space ICU puts before AM/PM with a plain space,
    /// so expectations stay readable; both render the same.
    /// </summary>
    private static string Format(DateTimeOffset? value, TimeZoneInfo zone, CultureInfo culture) =>
        RelativeDateFormatter.Format(value, Now, zone, culture).Replace('\u202F', ' ');

    [Theory]
    [InlineData("2014-11-05T07:24:00Z", "Today 7:24 AM")]
    [InlineData("2014-11-04T19:24:00Z", "Yesterday 7:24 PM")]
    [InlineData("2014-11-01T09:05:00Z", "Sat 9:05 AM")]
    [InlineData("2014-10-30T09:05:00Z", "Thu 9:05 AM")]       // exactly six days back still counts as this week
    [InlineData("2014-10-29T09:05:00Z", "Oct 29 9:05 AM")]
    [InlineData("2014-01-02T23:59:00Z", "Jan 02 11:59 PM")]
    [InlineData("2013-12-31T10:00:00Z", "Dec 31 2013")]
    public void Format_ChoosesFormByAge(string value, string expected)
    {
        DateTimeOffset date = DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);
        Assert.Equal(expected, Format(date, Utc, English));
    }

    [Fact]
    public void Format_FutureDateInSameYearIsNotTreatedAsThisWeek()
    {
        DateTimeOffset tomorrow = new(2014, 11, 6, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal("Nov 06 8:00 AM", Format(tomorrow, Utc, English));
    }

    [Fact]
    public void Format_UsesTheGivenTimeZoneForDayBoundaries()
    {
        // 23:30 UTC on Nov 4 is already Nov 5 in UTC+2, so it is "today" there.
        TimeZoneInfo plusTwo = TimeZoneInfo.CreateCustomTimeZone("UTC+2", TimeSpan.FromHours(2), "UTC+2", "UTC+2");
        DateTimeOffset date = new(2014, 11, 4, 23, 30, 0, TimeSpan.Zero);
        Assert.Equal("Today 1:30 AM", Format(date, plusTwo, English));
    }

    [Fact]
    public void Format_UsesTheCulturesTimePattern()
    {
        DateTimeOffset date = new(2014, 11, 5, 19, 24, 0, TimeSpan.Zero);
        CultureInfo german = CultureInfo.GetCultureInfo("de-DE");
        Assert.EndsWith("19:24", Format(date, Utc, german), StringComparison.Ordinal);
    }

    [Fact]
    public void Format_ReturnsEmptyTextForNoDate()
    {
        Assert.Equal(string.Empty, Format(null, Utc, English));
    }
}
