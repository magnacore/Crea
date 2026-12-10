using System.Text;
using System.Text.RegularExpressions;

namespace Crea.Core.Text;

/// <summary>
/// URI escaping and relative-reference resolution for feed content, ported from liferea's
/// common.c. Works on strings rather than <see cref="Uri"/> so URLs keep the exact form the feed
/// used (no host lowercasing, no unescaping, no added trailing slash).
/// </summary>
public static partial class UriText
{
    private const string HexDigits = "0123456789ABCDEF";

    /// <summary>
    /// Escapes what may not appear raw in a URI: every byte outside printable ASCII (spaces,
    /// controls, non-ASCII as UTF-8) and any '%' that does not start an escape. Existing
    /// <c>%XX</c> escapes are kept byte for byte, so the URL's meaning never changes. Surrounding
    /// whitespace is removed.
    /// </summary>
    /// <param name="url">The URL or relative reference.</param>
    /// <returns>The escaped form.</returns>
    public static string Escape(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        string trimmed = url.Trim();
        byte[] bytes = Encoding.UTF8.GetBytes(trimmed);
        StringBuilder result = new(bytes.Length + 16);
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            bool isEscape = b == '%' && i + 2 < bytes.Length && IsHex(bytes[i + 1]) && IsHex(bytes[i + 2]);
            if (b == '%' && !isEscape)
            {
                result.Append("%25");
            }
            else if (b is > 0x20 and < 0x7F)
            {
                result.Append((char)b);
            }
            else
            {
                result.Append('%').Append(HexDigits[b >> 4]).Append(HexDigits[b & 0xF]);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Makes a URL safe to store and request. liferea unescaped then re-escaped, which turned
    /// <c>%25</c> and <c>%2F</c> into different URLs; Crea normalizes in one pass instead
    /// (see docs/divergences.md).
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <returns>The sanitized URL.</returns>
    public static string Sanitize(string url) => Escape(url);

    /// <summary>
    /// Decodes <c>%XX</c> escapes and reads the bytes as UTF-8 (invalid sequences become U+FFFD).
    /// Malformed escapes are kept as they are.
    /// </summary>
    /// <param name="url">The escaped text.</param>
    /// <returns>The decoded text.</returns>
    public static string Unescape(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        byte[] bytes = Encoding.UTF8.GetBytes(url);
        List<byte> decoded = new(bytes.Length);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == '%' && i + 2 < bytes.Length && IsHex(bytes[i + 1]) && IsHex(bytes[i + 2]))
            {
                decoded.Add((byte)((HexValue(bytes[i + 1]) << 4) | HexValue(bytes[i + 2])));
                i += 2;
            }
            else
            {
                decoded.Add(bytes[i]);
            }
        }

        return Encoding.UTF8.GetString([.. decoded]);
    }

    /// <summary>
    /// Escapes <paramref name="url"/> and, when it is relative and <paramref name="baseUrl"/> is an
    /// absolute URI, resolves it against the base per RFC 3986 section 5.2. Without a usable base
    /// the escaped reference itself is returned, as liferea does.
    /// </summary>
    /// <param name="url">The URL or relative reference to resolve.</param>
    /// <param name="baseUrl">The base URI, or <see langword="null"/>.</param>
    /// <returns>The absolute URL, or the escaped reference if it cannot be resolved.</returns>
    public static string BuildUrl(string url, string? baseUrl)
    {
        string reference = Escape(url);
        if (baseUrl is null)
        {
            return reference;
        }

        UriParts r = UriParts.Parse(reference);
        if (r.Scheme is not null)
        {
            return reference;
        }

        UriParts b = UriParts.Parse(Escape(baseUrl));
        if (b.Scheme is null || !SchemePattern().IsMatch(b.Scheme))
        {
            return reference;
        }

        string? authority;
        string path;
        string? query;
        if (r.Authority is not null)
        {
            authority = r.Authority;
            path = RemoveDotSegments(r.Path);
            query = r.Query;
        }
        else
        {
            authority = b.Authority;
            if (r.Path.Length == 0)
            {
                path = b.Path;
                query = r.Query ?? b.Query;
            }
            else
            {
                path = RemoveDotSegments(r.Path.StartsWith('/') ? r.Path : Merge(b, r.Path));
                query = r.Query;
            }
        }

        return new UriParts(b.Scheme, authority, path, query, r.Fragment).ToString();
    }

    /// <summary>True when the text is an absolute URL in liferea's sense: it contains "://".</summary>
    /// <param name="value">The text to check.</param>
    /// <returns>Whether the text contains a scheme separator.</returns>
    public static bool IsAbsoluteUrl(string? value) =>
        value is not null && value.Contains("://", StringComparison.Ordinal);

    private static string Merge(UriParts baseParts, string relativePath)
    {
        if (baseParts.Authority is not null && baseParts.Path.Length == 0)
        {
            return "/" + relativePath;
        }

        int slash = baseParts.Path.LastIndexOf('/');
        return slash < 0 ? relativePath : baseParts.Path[..(slash + 1)] + relativePath;
    }

    /// <summary>RFC 3986 section 5.2.4: removes "." and ".." segments.</summary>
    private static string RemoveDotSegments(string path)
    {
        string input = path;
        StringBuilder output = new(path.Length);
        while (input.Length > 0)
        {
            if (input.StartsWith("../", StringComparison.Ordinal))
            {
                input = input[3..];
            }
            else if (input.StartsWith("./", StringComparison.Ordinal))
            {
                input = input[2..];
            }
            else if (input.StartsWith("/./", StringComparison.Ordinal))
            {
                input = input[2..];
            }
            else if (input == "/.")
            {
                input = "/";
            }
            else if (input.StartsWith("/../", StringComparison.Ordinal) || input == "/..")
            {
                input = input == "/.." ? "/" : input[3..];
                RemoveLastSegment(output);
            }
            else if (input is "." or "..")
            {
                input = string.Empty;
            }
            else
            {
                int start = input[0] == '/' ? 1 : 0;
                int next = input.IndexOf('/', start);
                int end = next < 0 ? input.Length : next;
                output.Append(input, 0, end);
                input = input[end..];
            }
        }

        return output.ToString();
    }

    private static void RemoveLastSegment(StringBuilder output)
    {
        string current = output.ToString();
        int slash = current.LastIndexOf('/');
        output.Length = slash < 0 ? 0 : slash;
    }

    private static bool IsHex(byte b) => char.IsAsciiHexDigit((char)b);

    private static int HexValue(byte b) => b <= '9' ? b - '0' : (b | 0x20) - 'a' + 10;

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9+.-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SchemePattern();

    [GeneratedRegex("^(?:(?<scheme>[^:/?#]+):)?(?://(?<authority>[^/?#]*))?(?<path>[^?#]*)(?:\\?(?<query>[^#]*))?(?:#(?<fragment>.*))?$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ReferencePattern();

    /// <summary>The five components of RFC 3986, Appendix B.</summary>
    private sealed record UriParts(string? Scheme, string? Authority, string Path, string? Query, string? Fragment)
    {
        public static UriParts Parse(string reference)
        {
            Match m = ReferencePattern().Match(reference);
            return new UriParts(
                m.Groups["scheme"].Success ? m.Groups["scheme"].Value : null,
                m.Groups["authority"].Success ? m.Groups["authority"].Value : null,
                m.Groups["path"].Value,
                m.Groups["query"].Success ? m.Groups["query"].Value : null,
                m.Groups["fragment"].Success ? m.Groups["fragment"].Value : null);
        }

        public override string ToString()
        {
            StringBuilder text = new();
            if (Scheme is not null)
            {
                text.Append(Scheme).Append(':');
            }

            if (Authority is not null)
            {
                text.Append("//").Append(Authority);
            }

            text.Append(Path);
            if (Query is not null)
            {
                text.Append('?').Append(Query);
            }

            if (Fragment is not null)
            {
                text.Append('#').Append(Fragment);
            }

            return text.ToString();
        }
    }
}
