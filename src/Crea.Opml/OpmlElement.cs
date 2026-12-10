using System.Text;

namespace Crea.Opml;

/// <summary>
/// A minimal element tree serialized exactly as libxml2's xmlSaveFormatFileEnc writes liferea's
/// OPML: UTF-8 declaration, two-space indentation, LF line ends, <c>&lt;outline .../&gt;</c> without
/// a space before the slash, and libxml2's escaping. Matching byte for byte keeps exported files
/// identical to liferea's and diffs between exports meaningful.
/// </summary>
internal sealed class OpmlElement(string name)
{
    private readonly List<(string Name, string Value)> _attributes = [];
    private readonly List<OpmlElement> _children = [];

    /// <summary>The element name.</summary>
    public string Name { get; } = name;

    /// <summary>Text content (only for elements without children).</summary>
    public string? Text { get; set; }

    /// <summary>Adds an attribute; order is preserved.</summary>
    /// <param name="attributeName">The attribute name.</param>
    /// <param name="value">The value.</param>
    /// <returns>This element.</returns>
    public OpmlElement Attribute(string attributeName, string value)
    {
        _attributes.Add((attributeName, value));
        return this;
    }

    /// <summary>Adds and returns a child element.</summary>
    /// <param name="childName">The child's name.</param>
    /// <returns>The new child.</returns>
    public OpmlElement Add(string childName)
    {
        OpmlElement child = new(childName);
        _children.Add(child);
        return child;
    }

    /// <summary>Serializes this element as a whole document.</summary>
    /// <returns>The document text.</returns>
    public string ToDocument()
    {
        StringBuilder xml = new("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
        Write(xml, 0);
        return xml.ToString();
    }

    private void Write(StringBuilder xml, int depth)
    {
        xml.Append(' ', depth * 2).Append('<').Append(Name);
        foreach ((string attributeName, string value) in _attributes)
        {
            xml.Append(' ').Append(attributeName).Append("=\"").Append(EscapeAttribute(value)).Append('"');
        }

        if (_children.Count == 0 && Text is null)
        {
            xml.Append("/>\n");
            return;
        }

        if (_children.Count == 0)
        {
            xml.Append('>').Append(EscapeText(Text!)).Append("</").Append(Name).Append(">\n");
            return;
        }

        xml.Append(">\n");
        foreach (OpmlElement child in _children)
        {
            child.Write(xml, depth + 1);
        }

        xml.Append(' ', depth * 2).Append("</").Append(Name).Append(">\n");
    }

    /// <summary>libxml2's attribute escaping: markup characters and whitespace controls.</summary>
    private static string EscapeAttribute(string value)
    {
        StringBuilder escaped = new(value.Length);
        foreach (char c in value)
        {
            escaped.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\r' => "&#13;",
                '\n' => "&#10;",
                '\t' => "&#9;",
                _ => null,
            } ?? c.ToString());
        }

        return escaped.ToString();
    }

    /// <summary>libxml2's text escaping.</summary>
    private static string EscapeText(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\r", "&#13;", StringComparison.Ordinal);
}
