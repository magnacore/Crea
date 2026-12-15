using System.Globalization;
using System.Text.RegularExpressions;

namespace Crea.Core.Text;

/// <summary>
/// Parses and formats the date notations feeds use: RFC 822 (RSS) and ISO 8601 (Atom, Dublin Core).
/// Ported from liferea's date.c. A date without a time zone is taken as UTC, and anything that
/// cannot be read yields <see langword="null"/> ("no date") rather than an exception.
/// </summary>
public static partial class FeedDate
{
    private static readonly string[] MonthNames = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>
    /// Zone abbreviations seen in feeds, matched in this order by prefix, exactly as liferea does.
    /// The order matters: "IST" appears twice and the first (+01:00) wins, and longer names come
    /// before names they start with.
    /// </summary>
    private static readonly (string Name, int OffsetMinutes)[] ZoneAbbreviations =
    [
        ("IDLW", -12 * 60), ("HAST", -10 * 60), ("AKST", -9 * 60), ("AKDT", -8 * 60),
        ("WESZ", 60), ("WEST", 60), ("WEDT", 60), ("MEST", 120), ("MESZ", 120), ("CEST", 120),
        ("CEDT", 120), ("EEST", 180), ("EEDT", 180), ("IRST", 270), ("CNST", 480), ("ACST", 570),
        ("ACDT", 630), ("AEST", 600), ("AEDT", 660), ("IDLE", 720), ("NZST", 720), ("NZDT", 780),
        ("GMT", 0), ("EST", -5 * 60), ("EDT", -4 * 60), ("CST", -6 * 60), ("CDT", -5 * 60),
        ("MST", -7 * 60), ("MDT", -6 * 60), ("PST", -8 * 60), ("PDT", -7 * 60), ("HDT", -9 * 60),
        ("YST", -9 * 60), ("YDT", -8 * 60), ("AST", -4 * 60), ("ADT", -3 * 60), ("VST", -270),
        ("NST", -210), ("NDT", -150), ("WET", 0), ("WEZ", 0), ("IST", 60), ("CET", 60), ("MEZ", 60),
        ("EET", 120), ("MSK", 180), ("MSD", 240), ("IRT", 210), ("IST", 330), ("ICT", 420),
        ("JST", 540), ("NFT", 690), ("UT", 0), ("PT", -8 * 60), ("BT", 180), ("Z", 0), ("A", -60),
        ("M", -12 * 60), ("N", 60), ("Y", 12 * 60),
    ];

    /// <summary>
    /// Parses an RFC 822 date such as <c>Fri, 03 Dec 12 01:38:34 CET</c>. The day of week, the
    /// seconds and the zone are optional; whatever precedes the first comma is ignored. Two-digit
    /// years above 68 are 19xx, others 20xx.
    /// </summary>
    /// <param name="value">The text to parse.</param>
    /// <returns>The instant with the parsed offset, or <see langword="null"/> if unparseable.</returns>
    public static DateTimeOffset? ParseRfc822(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        int comma = value.IndexOf(',', StringComparison.Ordinal);
        string text = comma >= 0 ? value[(comma + 1)..] : value;
        int pos = 0;

        if (!TryReadNumber(text, ref pos, out long day) || pos >= text.Length)
        {
            return null;
        }

        SkipWhitespace(text, ref pos);
        if (text.Length - pos < 3)
        {
            return null;
        }

        int month = ParseMonth(text.AsSpan(pos, 3));
        pos += 3;

        if (!TryReadNumber(text, ref pos, out long year) || pos >= text.Length)
        {
            return null;
        }

        if (year < 100)
        {
            year += year > 68 ? 1900 : 2000;
        }

        if (!TryReadNumber(text, ref pos, out long hour) || pos >= text.Length || text[pos] != ':')
        {
            return null;
        }

        pos++;
        if (!TryReadNumber(text, ref pos, out long minute))
        {
            return null;
        }

        long second = 0;
        if (pos < text.Length && text[pos] == ':')
        {
            pos++;
            if (!TryReadNumber(text, ref pos, out second))
            {
                return null;
            }
        }

        SkipWhitespace(text, ref pos);
        TimeSpan offset = pos < text.Length ? ParseZone(text[pos..]) ?? TimeSpan.Zero : TimeSpan.Zero;
        return Create(year, month, day, hour, minute, second, 0, offset);
    }

    /// <summary>
    /// Parses an ISO 8601 date-time such as <c>2003-08-07T15:28:19+02:00</c>, or a plain
    /// <c>YYYY-MM-DD</c> date. Fractions of a second are accepted and dropped from the result's
    /// second resolution only if absent; a missing zone means UTC.
    /// </summary>
    /// <param name="value">The text to parse.</param>
    /// <returns>The instant with the parsed offset, or <see langword="null"/> if unparseable.</returns>
    public static DateTimeOffset? ParseIso8601(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        Match full = IsoDateTimePattern().Match(value);
        if (full.Success)
        {
            TimeSpan? offset = full.Groups["zone"].Success ? ParseIsoZone(full.Groups["zone"].Value) : TimeSpan.Zero;
            int milliseconds = full.Groups["fraction"].Success ? ParseFractionMilliseconds(full.Groups["fraction"].Value) : 0;
            DateTimeOffset? parsed = offset is null
                ? null
                : Create(
                    ReadInt(full.Groups["year"]), ReadInt(full.Groups["month"]), ReadInt(full.Groups["day"]),
                    ReadInt(full.Groups["hour"]), ReadInt(full.Groups["minute"]),
                    full.Groups["second"].Success ? ReadInt(full.Groups["second"]) : 0,
                    milliseconds, offset.Value);
            if (parsed is not null)
            {
                return parsed;
            }
        }

        // Fallback, as in liferea: a bare "Y-M-D" date with lenient number widths.
        string trimmed = value.Trim();
        int pos = 0;
        if (!TryReadNumber(trimmed, ref pos, out long year) || pos >= trimmed.Length || trimmed[pos] != '-')
        {
            return null;
        }

        pos++;
        if (!TryReadNumber(trimmed, ref pos, out long month) || pos >= trimmed.Length || trimmed[pos] != '-')
        {
            return null;
        }

        pos++;
        if (!TryReadNumber(trimmed, ref pos, out long day) || pos != trimmed.Length)
        {
            return null;
        }

        return Create(year, month, day, 0, 0, 0, 0, TimeSpan.Zero);
    }

    /// <summary>
    /// Formats an instant as an English RFC 822 date in GMT, for example
    /// <c>Wed, 05 Nov 2014 18:24:38 GMT</c> (used in exported RSS and HTTP headers).
    /// </summary>
    /// <param name="value">The instant to format.</param>
    /// <returns>The formatted date.</returns>
    public static string FormatRfc822Gmt(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Returns the month number (1-12) for a three-letter English name, or 0.</summary>
    private static int ParseMonth(ReadOnlySpan<char> name)
    {
        for (int i = 0; i < MonthNames.Length; i++)
        {
            if (name.Equals(MonthNames[i], StringComparison.OrdinalIgnoreCase))
            {
                return i + 1;
            }
        }

        return 0;
    }

    /// <summary>Reads a numeric offset (+hh, +hhmm, +hh:mm) or a zone abbreviation.</summary>
    private static TimeSpan? ParseZone(string token)
    {
        if (token[0] is '+' or '-')
        {
            int end = token.IndexOfAny([' ', '\t', '(']);
            return ParseIsoZone(end < 0 ? token : token[..end]);
        }

        string name = token[0] == '(' ? token[1..] : token;
        foreach ((string Name, int OffsetMinutes) zone in ZoneAbbreviations)
        {
            if (name.StartsWith(zone.Name, StringComparison.Ordinal))
            {
                return TimeSpan.FromMinutes(zone.OffsetMinutes);
            }
        }

        return null;
    }

    /// <summary>Reads Z, +hh, +hhmm or +hh:mm.</summary>
    private static TimeSpan? ParseIsoZone(string zone)
    {
        if (zone is "Z" or "z")
        {
            return TimeSpan.Zero;
        }

        Match match = NumericZonePattern().Match(zone);
        if (!match.Success)
        {
            return null;
        }

        int hours = ReadInt(match.Groups["hours"]);
        int minutes = match.Groups["minutes"].Success ? ReadInt(match.Groups["minutes"]) : 0;
        if (hours > 14 || minutes > 59)
        {
            return null;
        }

        TimeSpan offset = new(hours, minutes, 0);
        return match.Groups["sign"].Value == "-" ? -offset : offset;
    }

    private static int ParseFractionMilliseconds(string digits)
    {
        string padded = (digits.Length >= 3 ? digits[..3] : digits.PadRight(3, '0'));
        return int.Parse(padded, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    private static int ReadInt(Group group) => int.Parse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads an unsigned decimal number the way C's strtoull does: leading whitespace and a '+'
    /// are skipped, at least one digit is required, and <paramref name="pos"/> ends after it.
    /// </summary>
    private static bool TryReadNumber(string text, ref int pos, out long value)
    {
        int cursor = pos;
        SkipWhitespace(text, ref cursor);
        if (cursor < text.Length && text[cursor] == '+')
        {
            cursor++;
        }

        int start = cursor;
        value = 0;
        while (cursor < text.Length && char.IsAsciiDigit(text[cursor]))
        {
            if (value < 100_000_000)
            {
                value = (value * 10) + (text[cursor] - '0');
            }

            cursor++;
        }

        if (cursor == start)
        {
            return false;
        }

        pos = cursor;
        return true;
    }

    private static void SkipWhitespace(string text, ref int pos)
    {
        while (pos < text.Length && char.IsWhiteSpace(text[pos]))
        {
            pos++;
        }
    }

    /// <summary>Builds the instant, or returns null when any field is out of range.</summary>
    private static DateTimeOffset? Create(long year, long month, long day, long hour, long minute, long second, int milliseconds, TimeSpan offset)
    {
        if (year is < 1 or > 9999 || month is < 1 or > 12 || hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        if (day < 1 || day > DateTime.DaysInMonth((int)year, (int)month))
        {
            return null;
        }

        try
        {
            return new DateTimeOffset((int)year, (int)month, (int)day, (int)hour, (int)minute, (int)second, milliseconds, offset);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // the UTC equivalent falls outside the representable range
        }
    }

    [GeneratedRegex(@"^(?<year>\d{4})-?(?<month>\d{2})-?(?<day>\d{2})[Tt _](?<hour>\d{2}):?(?<minute>\d{2})(?::?(?<second>\d{2})(?:[.,](?<fraction>\d+))?)?(?<zone>[Zz]|[+-]\d{2}(?::?\d{2})?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex IsoDateTimePattern();

    [GeneratedRegex(@"^(?<sign>[+-])(?<hours>\d{2})(?::?(?<minutes>\d{2}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumericZonePattern();
}
