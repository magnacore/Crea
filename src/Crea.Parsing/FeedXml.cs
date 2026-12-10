using System.Globalization;
using System.Xml.Linq;

namespace Crea.Parsing;

/// <summary>
/// The libxml2 accessors liferea's parsers are written against, over LINQ to XML, so the ported
/// rules read the same values liferea did.
/// </summary>
public static class FeedXml
{
    /// <summary>
    /// The concatenated text and CDATA children of <paramref name="element"/>, ignoring child
    /// elements (libxml2's xmlNodeListGetString). <see langword="null"/> when there is no text child.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>The text, or null.</returns>
    public static string? Text(XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        string? result = null;
        foreach (XText text in element.Nodes().OfType<XText>())
        {
            result += text.Value;
        }

        return result;
    }

    /// <summary>
    /// The value of the first attribute with local name <paramref name="name"/> in any namespace
    /// (libxml2's xmlGetProp), so <c>rdf:about</c> is found as "about".
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="name">The attribute's local name.</param>
    /// <returns>The value, or null.</returns>
    public static string? Attribute(XElement element, string name)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Attributes().FirstOrDefault(a => !a.IsNamespaceDeclaration && a.Name.LocalName == name)?.Value;
    }

    /// <summary>The value of the attribute <paramref name="name"/> without namespace (libxml2's xmlGetNsProp with no namespace).</summary>
    /// <param name="element">The element.</param>
    /// <param name="name">The attribute name.</param>
    /// <returns>The value, or null.</returns>
    public static string? UnqualifiedAttribute(XElement element, string name)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Attribute(name)?.Value;
    }

    /// <summary>The prefix the document uses for the element's namespace, or null.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The prefix, or null for the default namespace or no namespace.</returns>
    public static string? Prefix(XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Name.Namespace == XNamespace.None ? null : element.GetPrefixOfNamespace(element.Name.Namespace);
    }

    /// <summary>
    /// Reads a leading decimal number the way C's atol does: whitespace and a sign are allowed,
    /// digits are read until the first non-digit, and text without digits gives 0.
    /// </summary>
    /// <param name="text">The text, or null.</param>
    /// <returns>The number, or 0.</returns>
    public static long LeadingNumber(string? text)
    {
        if (text is null)
        {
            return 0;
        }

        ReadOnlySpan<char> span = text.AsSpan().TrimStart();
        bool negative = false;
        if (span.Length > 0 && span[0] is '+' or '-')
        {
            negative = span[0] == '-';
            span = span[1..];
        }

        int digits = 0;
        while (digits < span.Length && char.IsAsciiDigit(span[digits]) && digits < 18)
        {
            digits++;
        }

        if (digits == 0)
        {
            return 0;
        }

        long value = long.Parse(span[..digits], NumberStyles.None, CultureInfo.InvariantCulture);
        return negative ? -value : value;
    }
}
