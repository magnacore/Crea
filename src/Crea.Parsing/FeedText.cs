using System.Text;
using System.Text.RegularExpressions;

namespace Crea.Parsing;

/// <summary>
/// Turns downloaded bytes into text the way libxml2 decided for liferea: a byte order mark wins,
/// then the encoding named in the XML declaration, else UTF-8. The HTTP charset is ignored, as
/// liferea ignored it. Legacy code pages (ISO-8859-x, windows-125x, KOI8, ...) are supported.
/// </summary>
public static partial class FeedText
{
    static FeedText()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Decodes <paramref name="data"/>; undecodable bytes become U+FFFD.</summary>
    /// <param name="data">The downloaded bytes.</param>
    /// <returns>The text, without a byte order mark.</returns>
    public static string Decode(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return Encoding.UTF8.GetString(data[3..]);
        }

        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00]))
        {
            return Encoding.UTF32.GetString(data[4..]);
        }

        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return Encoding.Unicode.GetString(data[2..]);
        }

        if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return Encoding.BigEndianUnicode.GetString(data[2..]);
        }

        return DeclaredEncoding(data).GetString(data);
    }

    /// <summary>The encoding named in an XML declaration at the very start, or UTF-8.</summary>
    private static Encoding DeclaredEncoding(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith("<?xml"u8))
        {
            return Encoding.UTF8;
        }

        ReadOnlySpan<byte> head = data[..Math.Min(data.Length, 200)];
        int end = head.IndexOf("?>"u8);
        if (end < 0)
        {
            return Encoding.UTF8;
        }

        Match match = EncodingAttribute().Match(Encoding.ASCII.GetString(head[..end]));
        if (!match.Success)
        {
            return Encoding.UTF8;
        }

        try
        {
            Encoding declared = Encoding.GetEncoding(match.Groups["name"].Value);

            // A declaration read as ASCII cannot really be UTF-16/32; such documents carry a BOM.
            return declared is UnicodeEncoding or UTF32Encoding ? Encoding.UTF8 : declared;
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8; // unknown encoding name
        }
    }

    [GeneratedRegex("encoding\\s*=\\s*[\"'](?<name>[A-Za-z][A-Za-z0-9._:-]*)[\"']", RegexOptions.CultureInvariant)]
    private static partial Regex EncodingAttribute();
}
