using System.Xml.Linq;
using Crea.Core.Markup;
using Crea.Core.Model;
using Crea.Core.Text;
using Crea.Parsing.Namespaces;
using Crea.Parsing.Resources;

namespace Crea.Parsing.Formats;

/// <summary>
/// RSS 0.9x, 1.0 (RDF), 1.1 and 2.0 (liferea's rss_channel.c and rss_item.c).
/// <para>
/// An element in a supported extension namespace goes to its handler. Anything else, including
/// elements of RSS 1.0's own namespace, is matched by local name: that fall-through is what makes
/// RDF feeds work, exactly as in liferea.
/// </para>
/// </summary>
public sealed class RssFormat : IFeedFormat
{
    private const string Rss11Namespace = "http://purl.org/net/rss1.1#";

    /// <summary>Channel and item elements copied verbatim into metadata.</summary>
    private static readonly Dictionary<string, string> MetadataMapping = new(StringComparer.Ordinal)
    {
        ["copyright"] = "copyright", ["webMaster"] = "webmaster", ["language"] = "language",
        ["managingEditor"] = "managingEditor", ["generator"] = "feedgenerator", ["publisher"] = "webmaster",
        ["author"] = "author", ["comments"] = "commentsUri",
    };

    private readonly NamespaceHandlerRegistry _namespaces;

    /// <summary>Creates the format with liferea's RSS namespace handlers.</summary>
    public RssFormat()
        : this(NamespaceHandlerRegistry.Rss)
    {
    }

    /// <summary>Creates the format with the given namespace handlers.</summary>
    /// <param name="namespaces">The namespace handlers.</param>
    public RssFormat(NamespaceHandlerRegistry namespaces)
    {
        ArgumentNullException.ThrowIfNull(namespaces);
        _namespaces = namespaces;
    }

    /// <inheritdoc />
    public string Id => "rss";

    /// <inheritdoc />
    public FeedFormatKind Kind => FeedFormatKind.Xml;

    /// <inheritdoc />
    public bool CanParse(XElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return root.Name.LocalName is "rss" or "rdf" or "RDF"
            || (root.Name.LocalName == "Channel" && root.Name.NamespaceName == Rss11Namespace);
    }

    /// <inheritdoc />
    public void Parse(FeedParseContext context, XElement root)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(root);

        // Which elements hold the channel's items, images and text inputs:
        //   RSS 0.9x/2.0  <rss><channel>...items...</channel></rss>
        //   RSS 1.0 (RDF) <rdf:RDF><channel/>...items...</rdf:RDF>
        //   RSS 1.1       <Channel>...<items>...</items></Channel>
        IEnumerable<XElement> contents;
        switch (root.Name.LocalName)
        {
            case "rss":
                XElement? channel = FindChannel(root.Elements());
                if (channel is not null)
                {
                    ParseChannel(context, channel);
                }

                contents = channel?.Elements() ?? [];
                break;
            case "rdf" or "RDF":
                XElement? rdfChannel = FindChannel(root.Elements());
                if (rdfChannel is not null)
                {
                    ParseChannel(context, rdfChannel);
                }

                contents = rdfChannel is null ? [] : [rdfChannel, .. rdfChannel.ElementsAfterSelf()];
                break;
            case "Channel":
                ParseChannel(context, root);
                contents = root.Elements();
                break;
            default:
                context.AddError(ParsingText.Get("NoRssHeader"));
                return;
        }

        foreach (XElement element in contents)
        {
            switch (element.Name.LocalName)
            {
                case "image":
                    if (element.Elements().FirstOrDefault(e => e.Name.LocalName == "url") is XElement url && FeedXml.Text(url) is string imageUrl)
                    {
                        context.Metadata.Set("imageUrl", imageUrl);
                    }

                    break;
                case "textinput" or "textInput":
                    if (ParseTextInput(element) is string form)
                    {
                        context.Metadata.Set("textInput", form);
                    }

                    break;
                case "items": // RSS 1.1
                    foreach (XElement item in element.Elements().Where(e => e.Name.LocalName == "item"))
                    {
                        AddItem(context, item);
                    }

                    break;
                case "item":
                    AddItem(context, element);
                    break;
                default:
                    break;
            }
        }
    }

    private static XElement? FindChannel(IEnumerable<XElement> elements) =>
        elements.FirstOrDefault(e => e.Name.LocalName is "channel" or "Channel");

    private void AddItem(FeedParseContext context, XElement element)
    {
        Item item = ParseItem(context, element);
        item.SetFallbackTime(context.FeedTime);
        context.AddItem(item);
    }

    private void ParseChannel(FeedParseContext context, XElement channel)
    {
        foreach (XElement element in channel.Elements())
        {
            if (_namespaces.Find(element) is INamespaceHandler handler)
            {
                handler.ParseChannelElement(context, element);
                continue;
            }

            string name = element.Name.LocalName;
            string? text = FeedXml.Text(element);
            if (MetadataMapping.TryGetValue(name, out string? key))
            {
                if (text is not null)
                {
                    context.Metadata.Set(key, text);
                }

                continue;
            }

            switch (name)
            {
                case "category" when text is not null:
                    context.Metadata.Append("category", text);
                    break;
                case "pubDate" or "lastBuildDate" when text is not null:
                    context.Metadata.Set("contentUpdateDate", text);
                    if (FeedDate.ParseRfc822(text) is DateTimeOffset feedTime)
                    {
                        context.FeedTime = feedTime;
                    }

                    break;
                case "ttl" when text is not null:
                    context.Ttl = (int)Math.Clamp(FeedXml.LeadingNumber(text), int.MinValue, int.MaxValue);
                    break;
                case "title" when text is not null:
                    context.Title = Xhtml.Unhtmlize(text);
                    break;
                case "link" when text is not null:
                    context.SetHomepage(Xhtml.Unhtmlize(text));
                    break;
                case "description":
                    context.Metadata.Set("description", Xhtml.Extract(element, XhtmlMode.EscapedHtml, null));
                    break;
                default:
                    break;
            }
        }
    }

    private Item ParseItem(FeedParseContext context, XElement element)
    {
        Item item = new();
        if (FeedXml.Attribute(element, "about") is string about)
        {
            item.SourceId = about;
            item.Link = about;
        }

        foreach (XElement child in element.Elements())
        {
            if (_namespaces.Find(child) is INamespaceHandler handler)
            {
                handler.ParseItemElement(context, item, child);
                continue;
            }

            string name = child.Name.LocalName;
            string? text = FeedXml.Text(child);
            if (MetadataMapping.TryGetValue(name, out string? key))
            {
                if (text is not null)
                {
                    item.Metadata.Set(key, text);
                }

                continue;
            }

            switch (name)
            {
                case "pubDate":
                    if (FeedDate.ParseRfc822(text) is DateTimeOffset date)
                    {
                        item.SetTime(date);
                    }

                    break;
                case "enclosure" when FeedXml.Attribute(child, "url") is string url:
                    item.AddEnclosure(new Enclosure(url, FeedXml.Attribute(child, "type"), FeedXml.LeadingNumber(FeedXml.Attribute(child, "length"))));
                    break;
                case "guid" when item.SourceId is null && !string.IsNullOrEmpty(text):
                    item.SourceId = text;
                    item.HasValidGuid = true;
                    string? permaLink = FeedXml.Attribute(child, "isPermaLink");
                    if (item.Link is null && (permaLink is null || permaLink == "true"))
                    {
                        item.Link = text; // per the RSS 2.0 spec
                    }

                    break;
                case "title" when text is not null:
                    item.Title = Xhtml.Unhtmlize(text);
                    break;
                case "link" when text is not null:
                    item.Link = Xhtml.Unhtmlize(text);
                    break;
                case "description" when item.Description is null:
                    // never overwrite a content:encoded description
                    item.SetDescription(Xhtml.Extract(child, XhtmlMode.EscapedHtml, null));
                    break;
                case "source":
                    if (FeedXml.Attribute(child, "url") is string sourceUrl)
                    {
                        item.Metadata.Set("realSourceUrl", sourceUrl.Trim());
                    }

                    if (text is not null)
                    {
                        item.Metadata.Set("realSourceTitle", Xhtml.Unhtmlize(text).Trim());
                    }

                    break;
                default:
                    break;
            }
        }

        return item;
    }

    /// <summary>
    /// Builds liferea's search form from a text input: description, then a GET form with the text
    /// field and submit button. Values are escaped (liferea inserted them raw).
    /// </summary>
    private static string? ParseTextInput(XElement element)
    {
        string? title = null, description = null, name = null, link = null;
        foreach (XElement child in element.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "title":
                    title = Xhtml.Unhtmlize(Xhtml.Extract(child, XhtmlMode.EscapedHtml, null));
                    break;
                case "description":
                    description = Xhtml.Unhtmlize(Xhtml.Extract(child, XhtmlMode.EscapedHtml, null));
                    break;
                case "name":
                    name = FeedXml.Text(child);
                    break;
                case "link":
                    link = FeedXml.Text(child);
                    break;
                default:
                    break;
            }
        }

        if (link is null || name is null || description is null || title is null)
        {
            return null;
        }

        return $"<p>{Xhtml.Escape(description)}<form class=\"rssform\" method=\"GET\" action=\"{Xhtml.Escape(link)}\">"
            + $"<input class=\"rssformtext\" type=\"text\" value=\"\" name=\"{Xhtml.Escape(name)}\" />"
            + $"<input class=\"rssformsubmit\" type=\"submit\" value=\"{Xhtml.Escape(title)}\" /></form></p>";
    }
}
