using System.Text;
using System.Xml.Linq;
using Crea.Core.Markup;
using Crea.Core.Model;
using Crea.Core.Text;
using Crea.Parsing.Namespaces;
using Crea.Parsing.Resources;

namespace Crea.Parsing.Formats;

/// <summary>
/// Atom 1.0, RFC 4287 (liferea's atom10.c). Elements outside the Atom namespace go to extension
/// handlers (Media RSS for YouTube, Dublin Core, ...) or are ignored.
/// </summary>
public sealed class AtomFormat : IFeedFormat
{
    /// <summary>The Atom 1.0 namespace.</summary>
    public const string Namespace = "http://www.w3.org/2005/Atom";

    /// <summary>Categories Google Reader clones add for their own bookkeeping; never shown.</summary>
    private static readonly HashSet<string> HiddenCategories = new(StringComparer.Ordinal) { "reading-list", "read" };

    private readonly NamespaceHandlerRegistry _namespaces;

    /// <summary>Creates the format with liferea's Atom namespace handlers.</summary>
    public AtomFormat()
        : this(NamespaceHandlerRegistry.Atom)
    {
    }

    /// <summary>Creates the format with the given namespace handlers.</summary>
    /// <param name="namespaces">The namespace handlers.</param>
    public AtomFormat(NamespaceHandlerRegistry namespaces)
    {
        ArgumentNullException.ThrowIfNull(namespaces);
        _namespaces = namespaces;
    }

    /// <inheritdoc />
    public string Id => "atom";

    /// <inheritdoc />
    public FeedFormatKind Kind => FeedFormatKind.Xml;

    /// <inheritdoc />
    public bool CanParse(XElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return root.Name.LocalName == "feed" && root.Name.NamespaceName == Namespace;
    }

    /// <inheritdoc />
    public void Parse(FeedParseContext context, XElement root)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(root);
        foreach (XElement element in root.Elements())
        {
            if (_namespaces.Find(element) is INamespaceHandler handler)
            {
                handler.ParseChannelElement(context, element);
                continue;
            }

            if (element.Name.NamespaceName != Namespace)
            {
                continue;
            }

            switch (element.Name.LocalName)
            {
                case "author" when ParsePerson(element) is string author:
                    context.Metadata.Append("author", author);
                    break;
                case "contributor" when ParsePerson(element) is string contributor:
                    context.Metadata.Append("contributor", contributor);
                    break;
                case "category" when CategoryLabel(element) is string category:
                    context.Metadata.Append("category", Xhtml.Escape(category));
                    break;
                case "generator":
                    ParseGenerator(context, element);
                    break;
                case "icon" when FeedXml.Text(element) is string icon:
                    context.Metadata.Set("icon", icon);
                    break;
                case "link":
                    ParseFeedLink(context, root, element);
                    break;
                case "logo" when ParseText(element, htmlified: false) is string logo:
                    context.Metadata.Set("imageUrl", logo);
                    break;
                case "rights" when ParseText(element, htmlified: false) is string rights:
                    context.Metadata.Set("copyright", rights);
                    break;
                case "subtitle" when ParseText(element, htmlified: true) is string subtitle:
                    context.Metadata.Set("description", subtitle);
                    break;
                case "title" when ParseText(element, htmlified: false) is string title:
                    context.Title = title;
                    break;
                case "updated" when FeedXml.Text(element) is string updated:
                    context.Metadata.Set("contentUpdateDate", updated);
                    if (FeedDate.ParseIso8601(updated) is DateTimeOffset feedTime)
                    {
                        context.FeedTime = feedTime;
                    }

                    break;
                case "entry":
                    context.AddItem(ParseEntry(context, element));
                    break;
                default:
                    break; // "id" is not used, as in liferea
            }
        }

        // Newest first. A stable sort keeps document order among equal dates (liferea reversed them).
        context.ReplaceItems([.. context.Items.OrderByDescending(static item => item.Time)]);
    }

    private Item ParseEntry(FeedParseContext context, XElement entry)
    {
        Item item = new();
        foreach (XElement element in entry.Elements())
        {
            if (_namespaces.Find(element) is INamespaceHandler handler)
            {
                handler.ParseItemElement(context, item, element);
                continue;
            }

            if (element.Name.NamespaceName != Namespace)
            {
                continue;
            }

            switch (element.Name.LocalName)
            {
                case "author" when ParsePerson(element) is string author:
                    item.Metadata.Append("author", author);
                    break;
                case "contributor" when ParsePerson(element) is string contributor:
                    item.Metadata.Append("contributor", contributor);
                    break;
                case "category" when CategoryLabel(element) is string category
                    && !HiddenCategories.Contains(category) && !category.Contains("user/-/label/", StringComparison.Ordinal):
                    item.Metadata.Append("category", Xhtml.Escape(category));
                    break;
                case "content":
                    item.SetDescription(ParseContent(element));
                    break;
                case "id" when !string.IsNullOrEmpty(FeedXml.Text(element)):
                    item.SourceId = FeedXml.Text(element);
                    item.HasValidGuid = true;
                    break;
                case "link":
                    if (item.Link is not null && FeedXml.Attribute(element, "rel") == "self")
                    {
                        break;
                    }

                    if (ParseLink(context, item, element) is string link)
                    {
                        item.Link = link;
                    }

                    break;
                case "published" when FeedXml.Text(element) is string published:
                    if (FeedDate.ParseIso8601(published) is DateTimeOffset publishedTime)
                    {
                        item.SetTime(publishedTime);
                    }

                    item.Metadata.Set("pubDate", published);
                    break;
                case "rights" when ParseText(element, htmlified: false) is string rights:
                    item.Metadata.Set("copyright", rights);
                    break;
                case "summary":
                    // used as the description when there is no (longer) content
                    item.SetDescription(ParseText(element, htmlified: true));
                    break;
                case "title" when ParseText(element, htmlified: false) is string title:
                    item.Title = title;
                    break;
                case "updated" when FeedXml.Text(element) is string updated:
                    if (item.Metadata.Get("pubDate") is null && FeedDate.ParseIso8601(updated) is DateTimeOffset updatedTime)
                    {
                        item.SetTime(updatedTime);
                    }

                    item.Metadata.Set("contentUpdateDate", updated);
                    break;
                default:
                    break;
            }
        }

        item.SetFallbackTime(context.FeedTime);
        return item;
    }

    private static void ParseGenerator(FeedParseContext context, XElement element)
    {
        if (FeedXml.Text(element) is not string text || Xhtml.Unhtmlize(text) is not { Length: > 0 } generator)
        {
            return;
        }

        if (FeedXml.UnqualifiedAttribute(element, "version") is string version)
        {
            generator = generator + " " + version;
        }

        if (FeedXml.UnqualifiedAttribute(element, "uri") is string uri)
        {
            generator = $"<a href=\"{Xhtml.Escape(uri)}\">{Xhtml.Escape(generator)}</a>";
        }

        // liferea stored null here when neither version nor uri was given
        context.Metadata.Set("feedgenerator", generator);
    }

    /// <summary>
    /// A feed-level link sets the homepage, unless it is "self" and a homepage is already known.
    /// The first homepage also becomes the document's base for relative URLs in entries.
    /// </summary>
    private static void ParseFeedLink(FeedParseContext context, XElement root, XElement element)
    {
        if (context.Homepage is not null && FeedXml.Attribute(element, "rel") == "self")
        {
            return;
        }

        if (ParseLink(context, null, element) is string href)
        {
            bool hadBase = Xhtml.GetBase(root) is not null;
            context.SetHomepage(href);
            if (!hadBase)
            {
                root.SetAttributeValue(XNamespace.Xml + "base", href);
            }
        }
    }

    /// <summary>
    /// Resolves a link and handles it by relation (liferea's atom10_parse_link, used for feed and
    /// entry links). Returns the URL when the link names the page itself: no relation, "alternate",
    /// "self" (unless replaced by an earlier link), or an unknown relation.
    /// </summary>
    private static string? ParseLink(FeedParseContext context, Item? item, XElement element)
    {
        if (FeedXml.UnqualifiedAttribute(element, "href") is not string href)
        {
            return null; // @href is required; not valid Atom
        }

        string? baseUrl = Xhtml.GetBase(element);
        string? homepage = context.Homepage;
        if (baseUrl is null && homepage is not null && !homepage.StartsWith('|') && UriText.IsAbsoluteUrl(homepage))
        {
            baseUrl = homepage;
        }

        string url = UriText.BuildUrl(href, baseUrl);
        string? type = FeedXml.UnqualifiedAttribute(element, "type");
        string? relation = FeedXml.UnqualifiedAttribute(element, "rel");

        switch (relation)
        {
            case null or "alternate":
                return url;
            case "self" when type == "text/html":
                return url;
            case "replies":
                if (type is null or "application/atom+xml" && item is not null)
                {
                    item.Metadata.Set("commentFeedUri", UriText.BuildUrl(url, homepage));
                }

                return null;
            case "enclosure":
                item?.AddEnclosure(new Enclosure(url, type, FeedXml.LeadingNumber(FeedXml.UnqualifiedAttribute(element, "length"))));
                return null;
            case "related" or "via":
                item?.Metadata.Append(relation, url);
                return null;
            default:
                return url;
        }
    }

    private static string? CategoryLabel(XElement element) =>
        FeedXml.UnqualifiedAttribute(element, "label") ?? FeedXml.UnqualifiedAttribute(element, "term");

    /// <summary>
    /// A person construct as HTML: the name, then " (Website)" linking the URI and " - email"
    /// linking the address. Null without a name, or with more than one URI or email.
    /// </summary>
    private static string? ParsePerson(XElement element)
    {
        string? name = null, uri = null, email = null;
        bool invalid = false;
        foreach (XElement child in element.Elements().Where(e => e.Name.NamespaceName == Namespace))
        {
            string text = FeedXml.Text(child) ?? string.Empty;
            switch (child.Name.LocalName)
            {
                case "name":
                    name = FeedXml.Text(child);
                    break;
                case "email":
                    invalid |= email is not null;
                    email = $" - <a href=\"mailto:{Xhtml.Escape(text)}\">{Xhtml.Escape(text)}</a>";
                    break;
                case "uri":
                    invalid |= uri is not null;
                    uri = $" (<a href=\"{Xhtml.Escape(text)}\">{Xhtml.Escape(ParsingText.Get("Website"))}</a>)";
                    break;
                default:
                    break;
            }
        }

        return name is null || invalid ? null : name + uri + email;
    }

    /// <summary>Atom content (liferea's atom10_parse_content_construct): HTML, text, XHTML, or nothing for out-of-line and unknown types.</summary>
    private static string? ParseContent(XElement element)
    {
        if (element.Attribute("src") is not null)
        {
            return null; // out-of-line content: the summary is used instead
        }

        string? type = FeedXml.UnqualifiedAttribute(element, "type");
        if (type == "html" || string.Equals(type, "text/html", StringComparison.OrdinalIgnoreCase))
        {
            return Xhtml.Extract(element, XhtmlMode.EscapedHtml, null);
        }

        if (type is null || type == "text" || type.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
        {
            string text = (FeedXml.Text(element) ?? string.Empty).Trim();
            return type is null || string.Equals(type, "text", StringComparison.OrdinalIgnoreCase)
                ? MarkUpText(text)
                : "<pre>" + Xhtml.Escape(text) + "</pre>";
        }

        if (type == "xhtml" || string.Equals(type, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase))
        {
            return Xhtml.Extract(element, XhtmlMode.Xhtml, null);
        }

        return null; // unsupported content type
    }

    /// <summary>
    /// An Atom text construct (liferea's atom10_parse_text_construct). <paramref name="htmlified"/>
    /// returns markup for display; otherwise plain text (titles, rights, logo URLs).
    /// </summary>
    private static string? ParseText(XElement element, bool htmlified)
    {
        string? type = FeedXml.UnqualifiedAttribute(element, "type");
        switch (type)
        {
            case null or "text":
                string? text = FeedXml.Text(element)?.Trim();
                return text is not null && htmlified ? MarkUpText(text) : text;
            case "html":
                string html = Xhtml.Extract(element, XhtmlMode.EscapedHtml, null);
                return htmlified ? html : Xhtml.Unhtmlize(Xhtml.Unxmlize(html));
            case "xhtml":
                string xhtml = Xhtml.Extract(element, XhtmlMode.Xhtml, null);
                return htmlified ? xhtml : Xhtml.Unhtmlize(xhtml);
            default:
                return ParsingText.Get("InvalidAtomText");
        }
    }

    /// <summary>Plain text as HTML: one paragraph escaped as is, several (split on blank lines) each in &lt;p&gt;.</summary>
    private static string MarkUpText(string content)
    {
        if (content.Length == 0)
        {
            return content;
        }

        string[] tokens = content.Split("\n\n");
        if (tokens.Length == 1)
        {
            return Xhtml.Escape(tokens[0]);
        }

        StringBuilder html = new();
        for (int i = 0; i < tokens.Length; i++)
        {
            if (i > 0)
            {
                html.Append('\n');
            }

            string paragraph = tokens[i].Trim();
            if (paragraph.Length > 0)
            {
                html.Append("<p>").Append(Xhtml.Escape(paragraph)).Append("</p>");
            }
        }

        return html.ToString();
    }
}
