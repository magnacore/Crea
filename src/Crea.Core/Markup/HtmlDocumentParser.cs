using System.Xml;
using System.Xml.Linq;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Crea.Core.Markup;

/// <summary>
/// Lenient HTML parsing (liferea's xhtml_parse). Parses any text the way a browser would and
/// returns it as an <see cref="XDocument"/> without namespaces, so feed auto-discovery and other
/// liferea XPath expressions such as <c>/html/head/link[@rel='alternate']/@href</c> work
/// unchanged. The result always has <c>html</c>, <c>head</c> and <c>body</c> elements.
/// </summary>
public static class HtmlDocumentParser
{
    /// <summary>Parses <paramref name="html"/>; never fails.</summary>
    /// <param name="html">The HTML (or arbitrary) text.</param>
    /// <returns>The document tree.</returns>
    public static XDocument Parse(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        return new XDocument(Convert(ParseDom(html).DocumentElement));
    }

    /// <summary>Parses <paramref name="html"/> into AngleSharp's DOM.</summary>
    /// <param name="html">The HTML text.</param>
    /// <returns>The DOM document.</returns>
    internal static IHtmlDocument ParseDom(string html) => new HtmlParser().ParseDocument(html);

    /// <summary>
    /// Converts an element and its subtree. Element names that are not XML names are encoded;
    /// attributes that are not XML names (e.g. Vue's <c>@click</c>) are dropped, since nothing
    /// can query them.
    /// </summary>
    private static XElement Convert(IElement element)
    {
        XElement result = new(XmlConvert.EncodeLocalName(element.LocalName));
        foreach (IAttr attribute in element.Attributes)
        {
            if (IsXmlName(attribute.Name))
            {
                result.SetAttributeValue(attribute.Name, attribute.Value);
            }
        }

        foreach (INode child in element.ChildNodes)
        {
            switch (child)
            {
                case IElement childElement:
                    result.Add(Convert(childElement));
                    break;
                case IText text:
                    result.Add(new XText(text.Data));
                    break;
                default:
                    break; // comments, doctype and processing instructions are not queried
            }
        }

        return result;
    }

    private static bool IsXmlName(string name)
    {
        try
        {
            XmlConvert.VerifyNCName(name);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
