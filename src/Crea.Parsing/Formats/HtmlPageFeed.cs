using System.Xml.Linq;
using System.Xml.XPath;
using Crea.Core.Markup;

namespace Crea.Parsing.Formats;

/// <summary>What the two HTML page formats (HTML5 articles, ld+json events) share.</summary>
internal static class HtmlPageFeed
{
    /// <summary>
    /// Reads the page-level details: the page is its own homepage and base URL, the title comes
    /// from &lt;title&gt;, the description from &lt;meta name="description" content=...&gt;
    /// (liferea read the element's text, which is always empty, so it never had one).
    /// </summary>
    /// <param name="context">The parse context.</param>
    /// <param name="root">The page's html element.</param>
    public static void ParsePage(FeedParseContext context, XElement root)
    {
        context.FeedTime = context.Now;
        context.SetHomepage(context.Source);
        if (Xhtml.GetBase(root) is null && context.Source is not null)
        {
            root.SetAttributeValue(XNamespace.Xml + "base", context.Source);
        }

        if (root.XPathSelectElement("/html/head/title") is XElement title)
        {
            context.Title = Xhtml.Unxmlize(Xhtml.Extract(title, XhtmlMode.EscapedHtml, null));
        }

        if (root.XPathSelectElement("/html/head/meta[@name = 'description']")?.Attribute("content")?.Value is string description)
        {
            context.Metadata.Set("description", Xhtml.Escape(description));
        }
    }
}
