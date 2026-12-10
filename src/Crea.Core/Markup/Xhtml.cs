using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AngleSharp.Html.Dom;
using Crea.Core.Text;

namespace Crea.Core.Markup;

/// <summary>How the content of a feed element is encoded (liferea's xhtmlMode).</summary>
public enum XhtmlMode
{
    /// <summary>The element's text is escaped HTML, as in RSS <c>description</c> (liferea mode 0).</summary>
    EscapedHtml = 0,

    /// <summary>The element's children are XHTML elements, as in Atom <c>type="xhtml"</c> (liferea modes 1 and 2).</summary>
    Xhtml = 1,
}

/// <summary>
/// XHTML helpers for feed content, ported from liferea's xml.c: extracting item content into an
/// XHTML <c>div</c>, checking well-formedness, removing dynamic HTML, and reducing markup to text.
/// </summary>
public static partial class Xhtml
{
    /// <summary>The XHTML namespace used on extracted content.</summary>
    public const string Namespace = "http://www.w3.org/1999/xhtml";

    /// <summary>How long one DHTML-stripping pattern may run before the input is left as it is.</summary>
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// liferea's DHTML strippers, applied in order. liferea compiled them case-insensitive,
    /// dot-matches-newline and ungreedy; the quantifiers here are written lazy to match.
    /// </summary>
    private static readonly Regex[] DhtmlPatterns =
    [
        Pattern(@"\s+?onload='[^']+?'"),
        Pattern(@"\s+?onload=""[^""]+?"""),
        Pattern(@"<\s*?meta[^>]*?>.*?</\s*?meta\s*?>"),
        Pattern(@"<\s*?script[^>]*?>.*?</\s*?script\s*?>"),
        Pattern(@"<\s*?iframe[^>]*?>.*?</\s*?iframe\s*?>"),
        Pattern(@"<\s*?(meta|script|iframe)[^>]*?/>"),
        Pattern(@"<\s*?/?wbr[^>]*?/?\s*?>"),
        Pattern(@"<\s*?/?body[^>]*?/?\s*?>"),
    ];

    /// <summary>
    /// Extracts the content of a feed element as an XHTML <c>div</c>, ready to store as an item
    /// description (liferea's xhtml_extract). The div carries the element's effective
    /// <c>xml:base</c> (or <paramref name="defaultBase"/>), and for escaped HTML the prefixed
    /// namespace declarations of the feed's root, so prefixed attributes in the content stay valid.
    /// </summary>
    /// <param name="element">The element whose content to extract.</param>
    /// <param name="mode">How the content is encoded.</param>
    /// <param name="defaultBase">The base URL to use when the element has no <c>xml:base</c>.</param>
    /// <returns>The serialized div; for empty content an empty div.</returns>
    public static string Extract(XElement element, XhtmlMode mode, string? defaultBase)
    {
        ArgumentNullException.ThrowIfNull(element);
        StringBuilder div = new("<div xmlns=\"" + Namespace + "\"");
        string content = string.Empty;

        if (mode == XhtmlMode.EscapedHtml)
        {
            string escaped = string.Concat(element.Nodes().OfType<XText>().Select(static text => text.Value)).Trim();
            if (escaped.Length > 0)
            {
                // liferea copies every namespace declaration of the root; a default declaration would
                // duplicate the div's xmlns attribute, so only prefixed ones are copied.
                foreach (XAttribute declaration in element.Document?.Root?.Attributes() ?? [])
                {
                    if (declaration.IsNamespaceDeclaration && declaration.Name.Namespace == XNamespace.Xmlns)
                    {
                        div.Append(" xmlns:").Append(declaration.Name.LocalName).Append("=\"").Append(EscapeAttribute(declaration.Value)).Append('"');
                    }
                }

                IHtmlDocument document = HtmlDocumentParser.ParseDom(escaped);
                content = document.Body?.InnerHtml ?? string.Empty;
            }
        }
        else
        {
            content = HtmlFragmentWriter.Write(element.Nodes());
        }

        string? baseUrl = GetBase(element) ?? defaultBase;
        if (baseUrl is not null)
        {
            div.Append(" xml:base=\"").Append(EscapeAttribute(baseUrl)).Append('"');
        }

        return div.Append('>').Append(content).Append("</div>").ToString();
    }

    /// <summary>True when <paramref name="data"/> is a well-formed XHTML fragment (named HTML entities allowed).</summary>
    /// <param name="data">The fragment.</param>
    /// <returns>Whether it parses as XML inside a wrapper element.</returns>
    public static bool IsWellFormed(string? data) =>
        data is not null && XmlDocumentParser.Parse("<test>" + data + "</test>", null) is not null;

    /// <summary>
    /// Removes dynamic HTML: <c>onload</c> attributes, <c>meta</c>, <c>script</c> and <c>iframe</c>
    /// elements with their content, and stray <c>wbr</c> and <c>body</c> tags (liferea's
    /// xhtml_strip_dhtml). Rendering sanitizes again; this keeps stored content clean.
    /// </summary>
    /// <param name="html">The HTML.</param>
    /// <returns>The stripped HTML; the input unchanged if a pattern times out on pathological text.</returns>
    public static string StripDhtml(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        string result = html;
        try
        {
            foreach (Regex pattern in DhtmlPatterns)
            {
                result = pattern.Replace(result, string.Empty);
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return html;
        }

        return result;
    }

    /// <summary>
    /// Reduces HTML to its text, decoding entities (liferea's unhtmlize). Text without markup is
    /// returned as it is, and so is input that contains no text at all.
    /// </summary>
    /// <param name="text">The HTML text.</param>
    /// <returns>The plain text.</returns>
    public static string Unhtmlize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!HasMarkup(text))
        {
            return text;
        }

        string result = HtmlDocumentParser.ParseDom(text).DocumentElement.TextContent;
        return result.Length > 0 ? result : text;
    }

    /// <summary>
    /// Reduces an XML document (typically an extracted XHTML div) to its text (liferea's
    /// unxmlize). Text read before a parse error is kept; if none was read the input is returned.
    /// Named HTML entities are understood (liferea stopped at them).
    /// </summary>
    /// <param name="text">The XML text.</param>
    /// <returns>The plain text.</returns>
    public static string Unxmlize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!HasMarkup(text))
        {
            return text;
        }

        StringBuilder result = new();
        try
        {
            using StringReader input = new(HtmlEntityReferences.ToNumeric(text));
            using XmlReader reader = XmlReader.Create(input, XmlDocumentParser.CreateSettings(DtdProcessing.Ignore));
            while (reader.Read())
            {
                if (reader.Depth > 0 && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    result.Append(reader.Value);
                }
            }
        }
        catch (XmlException)
        {
            // Keep the text read so far, as liferea's SAX-based version does.
        }

        return result.Length > 0 ? result.ToString() : text;
    }

    /// <summary>
    /// Escapes text for use in markup: <c>&amp; &lt; &gt; " '</c> only, leaving other characters
    /// as they are (liferea's g_markup_escape_text).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The escaped text.</returns>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.AsSpan().IndexOfAny("&<>\"'") < 0)
        {
            return text;
        }

        StringBuilder escaped = new(text.Length + 16);
        foreach (char c in text)
        {
            escaped.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => c.ToString(),
            });
        }

        return escaped.ToString();
    }

    /// <summary>
    /// The element's effective <c>xml:base</c>: every xml:base from the root down to the element,
    /// each resolved against the previous (libxml2's xmlNodeGetBase without a document URL).
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>The base URL, or <see langword="null"/> if no ancestor declares one.</returns>
    public static string? GetBase(XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        string? baseUrl = null;
        foreach (XElement current in element.AncestorsAndSelf().Reverse())
        {
            string? declared = (string?)current.Attribute(XNamespace.Xml + "base");
            if (declared is not null)
            {
                baseUrl = baseUrl is null ? declared : UriText.BuildUrl(declared, baseUrl);
            }
        }

        return baseUrl;
    }

    private static bool HasMarkup(string text) => text.AsSpan().IndexOfAny('&', '<', '>') >= 0;

    private static string EscapeAttribute(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal);

    private static Regex Pattern(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, PatternTimeout);
}
