using System.Globalization;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Crea.Core.Markup;

/// <summary>
/// Strict XML parsing for feeds and other remote documents (liferea's xml_parse).
/// <para>
/// Safe for untrusted input: external entities and DTDs are never fetched (no resolver), and
/// entity expansion is capped so expansion bombs fail instead of exhausting memory. Named HTML
/// entities such as <c>&amp;nbsp;</c>, which many feeds use without declaring them, are accepted
/// as liferea does.
/// </para>
/// </summary>
public static class XmlDocumentParser
{
    /// <summary>The most characters entity expansion may produce in one document.</summary>
    public const long MaxCharactersFromEntities = 1_000_000;

    /// <summary>Parses <paramref name="data"/> as a well-formed XML document.</summary>
    /// <param name="data">The document text.</param>
    /// <param name="errors">Receives one "Line l, Column c: message" entry on failure; may be null.</param>
    /// <returns>The document, or <see langword="null"/> if it is not well-formed.</returns>
    public static XDocument? Parse(string data, ICollection<string>? errors)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            using StringReader text = new(HtmlEntityReferences.ToNumeric(data));
            using XmlReader reader = XmlReader.Create(text, CreateSettings(DtdProcessing.Parse));
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException exception)
        {
            errors?.Add(string.Create(CultureInfo.InvariantCulture, $"Line {exception.LineNumber}, Column {exception.LinePosition}: {exception.Message}"));
            return null;
        }
    }

    /// <summary>
    /// Parses a well-formed XML document from bytes, honouring its encoding declaration (files such
    /// as OPML). Same protections as <see cref="Parse(string, ICollection{string})"/>, but named HTML
    /// entities are not accepted: only feeds need that leniency.
    /// </summary>
    /// <param name="data">The document bytes; read to the end, not closed.</param>
    /// <param name="errors">Receives one "Line l, Column c: message" entry on failure; may be null.</param>
    /// <returns>The document, or <see langword="null"/> if it is not well-formed.</returns>
    public static XDocument? Parse(Stream data, ICollection<string>? errors)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            XmlReaderSettings settings = CreateSettings(DtdProcessing.Parse);
            settings.CloseInput = false;
            using XmlReader reader = XmlReader.Create(data, settings);
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException exception)
        {
            errors?.Add(string.Create(CultureInfo.InvariantCulture, $"Line {exception.LineNumber}, Column {exception.LinePosition}: {exception.Message}"));
            return null;
        }
    }

    /// <summary>Reader settings shared by every strict parse: no network, no file access, bounded expansion.</summary>
    /// <param name="dtdProcessing">How to treat a DOCTYPE.</param>
    /// <returns>New settings.</returns>
    internal static XmlReaderSettings CreateSettings(DtdProcessing dtdProcessing) => new()
    {
        DtdProcessing = dtdProcessing,
        XmlResolver = null,
        MaxCharactersFromEntities = MaxCharactersFromEntities,
        CheckCharacters = true,
        CloseInput = true,
    };
}

/// <summary>
/// Rewrites named HTML entity references (<c>&amp;nbsp;</c>, <c>&amp;eacute;</c>, ...) as numeric
/// character references so a strict XML parser accepts them. The five XML entities, unknown names,
/// CDATA sections, comments and processing instructions are left untouched.
/// </summary>
internal static class HtmlEntityReferences
{
    private static readonly HashSet<string> XmlPredefined = ["amp", "lt", "gt", "quot", "apos"];

    /// <summary>Returns <paramref name="xml"/> with known HTML entity names made numeric.</summary>
    /// <param name="xml">The XML text.</param>
    /// <returns>The rewritten text (the same instance when there is nothing to rewrite).</returns>
    public static string ToNumeric(string xml)
    {
        if (!xml.Contains('&', StringComparison.Ordinal))
        {
            return xml;
        }

        StringBuilder result = new(xml.Length + 32);
        int i = 0;
        while (i < xml.Length)
        {
            if (TrySkip(xml, i, "<![CDATA[", "]]>", result, out int next)
                || TrySkip(xml, i, "<!--", "-->", result, out next)
                || TrySkip(xml, i, "<?", "?>", result, out next))
            {
                i = next;
                continue;
            }

            if (xml[i] == '&' && TryReadEntityName(xml, i, out string name, out int end) && !XmlPredefined.Contains(name))
            {
                string reference = "&" + name + ";";
                string decoded = WebUtility.HtmlDecode(reference);
                if (decoded != reference)
                {
                    foreach (Rune rune in decoded.EnumerateRunes())
                    {
                        result.Append("&#x").Append(rune.Value.ToString("X", CultureInfo.InvariantCulture)).Append(';');
                    }

                    i = end;
                    continue;
                }
            }

            result.Append(xml[i]);
            i++;
        }

        return result.ToString();
    }

    /// <summary>Copies a whole construct (e.g. a CDATA section) verbatim if one starts at <paramref name="start"/>.</summary>
    private static bool TrySkip(string xml, int start, string open, string close, StringBuilder result, out int next)
    {
        next = start;
        if (!xml.AsSpan(start).StartsWith(open, StringComparison.Ordinal))
        {
            return false;
        }

        int closeAt = xml.IndexOf(close, start + open.Length, StringComparison.Ordinal);
        next = closeAt < 0 ? xml.Length : closeAt + close.Length;
        result.Append(xml, start, next - start);
        return true;
    }

    /// <summary>Reads "&amp;name;" at <paramref name="start"/>; <paramref name="end"/> is just past the ';'.</summary>
    private static bool TryReadEntityName(string xml, int start, out string name, out int end)
    {
        int cursor = start + 1;
        while (cursor < xml.Length && char.IsAsciiLetterOrDigit(xml[cursor]))
        {
            cursor++;
        }

        bool valid = cursor > start + 1 && cursor < xml.Length && xml[cursor] == ';' && char.IsAsciiLetter(xml[start + 1]);
        name = valid ? xml[(start + 1)..cursor] : string.Empty;
        end = cursor + 1;
        return valid;
    }
}
