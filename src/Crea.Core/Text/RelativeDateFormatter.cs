using System.Globalization;
using Crea.Core.Resources;

namespace Crea.Core.Text;

/// <summary>
/// Formats item dates for the item list the way liferea's date_format_nice does: "Today 7:24 PM",
/// "Yesterday 7:24 PM", the weekday for the last six days, month and day for this year, and month,
/// day and year for older dates. Time and month patterns come from the culture.
/// </summary>
public static class RelativeDateFormatter
{
    /// <summary>Formats <paramref name="value"/> relative to the current local time.</summary>
    /// <param name="value">The date, or <see langword="null"/> for "no date".</param>
    /// <returns>The formatted date, or an empty string for no date.</returns>
    public static string Format(DateTimeOffset? value) =>
        Format(value, DateTimeOffset.Now, TimeZoneInfo.Local, CultureInfo.CurrentCulture);

    /// <summary>Formats <paramref name="value"/> relative to <paramref name="now"/>.</summary>
    /// <param name="value">The date, or <see langword="null"/> for "no date".</param>
    /// <param name="now">The current instant.</param>
    /// <param name="zone">The time zone whose calendar days decide "today" and "yesterday".</param>
    /// <param name="culture">The culture providing patterns and words.</param>
    /// <returns>The formatted date, or an empty string for no date.</returns>
    public static string Format(DateTimeOffset? value, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(culture);
        if (value is null)
        {
            return string.Empty;
        }

        DateTime then = TimeZoneInfo.ConvertTime(value.Value, zone).DateTime;
        DateTime current = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        string time = then.ToString(culture.DateTimeFormat.ShortTimePattern, culture);

        string text;
        if (then.Date == current.Date)
        {
            text = string.Format(culture, CoreText.Get("DateToday", culture), time);
        }
        else if (then.Date == current.Date.AddDays(-1))
        {
            text = string.Format(culture, CoreText.Get("DateYesterday", culture), time);
        }
        else if (current > then && then.Date >= current.Date.AddDays(-6))
        {
            text = then.ToString("ddd", culture) + " " + time;
        }
        else if (then.Year == current.Year)
        {
            text = then.ToString("MMM dd", culture) + " " + time;
        }
        else
        {
            text = then.ToString("MMM dd yyyy", culture);
        }

        // liferea collapses the double spaces left by padded format codes.
        while (text.Contains("  ", StringComparison.Ordinal))
        {
            text = text.Replace("  ", " ", StringComparison.Ordinal);
        }

        return text.Trim();
    }
}
