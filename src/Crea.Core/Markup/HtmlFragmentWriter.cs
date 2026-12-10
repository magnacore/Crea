using System.Text;
using System.Xml.Linq;

namespace Crea.Core.Markup;

/// <summary>
/// Serializes XML nodes as HTML, the way liferea's htmlNodeDump does for XHTML feed content:
/// void elements have no end tag, other elements always do, and text is escaped except inside
/// <c>script</c> and <c>style</c>.
/// </summary>
internal static class HtmlFragmentWriter
{
    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr",
    };

    private static readonly HashSet<string> RawTextElements = new(StringComparer.OrdinalIgnoreCase) { "script", "style" };

    /// <summary>Serializes <paramref name="nodes"/>.</summary>
    /// <param name="nodes">The nodes, in document order.</param>
    /// <returns>The HTML text.</returns>
    public static string Write(IEnumerable<XNode> nodes)
    {
        StringBuilder html = new();
        foreach (XNode node in nodes)
        {
            Write(node, html, rawText: false);
        }

        return html.ToString();
    }

    private static void Write(XNode node, StringBuilder html, bool rawText)
    {
        switch (node)
        {
            case XElement element:
                WriteElement(element, html);
                break;
            case XText text:
                html.Append(rawText ? text.Value : EscapeText(text.Value));
                break;
            case XComment comment:
                html.Append("<!--").Append(comment.Value).Append("-->");
                break;
            default:
                break; // processing instructions and document types have no HTML form
        }
    }

    private static void WriteElement(XElement element, StringBuilder html)
    {
        string name = QualifiedName(element, element.Name);
        html.Append('<').Append(name);
        foreach (XAttribute attribute in element.Attributes())
        {
            html.Append(' ').Append(AttributeName(element, attribute)).Append("=\"").Append(EscapeAttribute(attribute.Value)).Append('"');
        }

        html.Append('>');
        if (VoidElements.Contains(element.Name.LocalName))
        {
            return;
        }

        bool raw = RawTextElements.Contains(element.Name.LocalName);
        foreach (XNode child in element.Nodes())
        {
            Write(child, html, raw);
        }

        html.Append("</").Append(name).Append('>');
    }

    /// <summary>XHTML and unqualified names are written bare; other namespaces keep their prefix.</summary>
    private static string QualifiedName(XElement scope, XName name)
    {
        if (name.Namespace == XNamespace.None || name.NamespaceName == Xhtml.Namespace)
        {
            return name.LocalName;
        }

        string? prefix = scope.GetPrefixOfNamespace(name.Namespace);
        return prefix is null ? name.LocalName : prefix + ":" + name.LocalName;
    }

    private static string AttributeName(XElement scope, XAttribute attribute)
    {
        if (attribute.IsNamespaceDeclaration)
        {
            return attribute.Name.Namespace == XNamespace.None ? "xmlns" : "xmlns:" + attribute.Name.LocalName;
        }

        if (attribute.Name.Namespace == XNamespace.Xml)
        {
            return "xml:" + attribute.Name.LocalName;
        }

        return attribute.Name.Namespace == XNamespace.None ? attribute.Name.LocalName : QualifiedName(scope, attribute.Name);
    }

    private static string EscapeText(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    private static string EscapeAttribute(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);
}
