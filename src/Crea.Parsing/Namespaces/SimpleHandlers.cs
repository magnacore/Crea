using System.Xml.Linq;
using Crea.Core.Markup;
using Crea.Core.Model;

namespace Crea.Parsing.Namespaces;

/// <summary>
/// <c>content:encoded</c> (liferea's ns_content.c): the full item content, which replaces a shorter
/// description.
/// </summary>
public sealed class ContentHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["content"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://purl.org/rss/1.0/modules/content/"];

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(element);
        if (element.Name.LocalName == "encoded")
        {
            item.SetDescription(Xhtml.Extract(element, XhtmlMode.EscapedHtml, null));
        }
    }
}

/// <summary>Slashdot's slash module (liferea's ns_slash.c): section, department and comment count.</summary>
public sealed class SlashHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["slash"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://purl.org/rss/1.0/modules/slash/"];

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(element);
        string? text = FeedXml.Text(element);
        if (text is null)
        {
            return;
        }

        switch (element.Name.LocalName)
        {
            case "section":
                item.Metadata.Set("slashSection", text);
                break;
            case "department":
                item.Metadata.Set("slashDepartment", text);
                break;
            case "comments" when text != "0":
                item.Metadata.Set("slashComments", text);
                break;
            default:
                break;
        }
    }
}

/// <summary>
/// The syndication module (liferea's ns_syn.c): how often the publisher expects the feed to change.
/// liferea counted "monthly" as 30 weeks; Crea uses 30 days (see docs/divergences.md).
/// </summary>
public sealed class SyndicationHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["syn"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://purl.org/rss/1.0/modules/syndication/"];

    /// <inheritdoc />
    public void ParseChannelElement(FeedParseContext context, XElement element)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(element);
        string? text = FeedXml.Text(element);
        if (text is null)
        {
            return;
        }

        if (element.Name.LocalName == "updatePeriod")
        {
            context.SynPeriod = text switch
            {
                "hourly" => 60,
                "daily" => 24 * 60,
                "weekly" => 7 * 24 * 60,
                "monthly" => 30 * 24 * 60,
                "yearly" => 365 * 24 * 60,
                _ => 0,
            };
        }
        else if (element.Name.LocalName == "updateFrequency")
        {
            context.SynFrequency = (int)Math.Clamp(FeedXml.LeadingNumber(text), int.MinValue, int.MaxValue);
        }
    }
}

/// <summary>The admin module (liferea's ns_admin.c): where to report errors and the generator's address.</summary>
public sealed class AdminHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["admin"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://webns.net/mvcb/"];

    /// <inheritdoc />
    public void ParseChannelElement(FeedParseContext context, XElement element)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(element);
        string? resource = FeedXml.Attribute(element, "resource");
        if (resource is null)
        {
            return; // liferea stored a null value here
        }

        if (element.Name.LocalName == "errorReportsTo")
        {
            context.Metadata.Set("errorReportsTo", resource);
        }
        else if (element.Name.LocalName == "generatorAgent")
        {
            context.Metadata.Set("feedgeneratorUri", resource);
        }
    }
}

/// <summary>Creative Commons licences for RSS 1.0 and 2.0 (liferea's ns_cC.c).</summary>
public sealed class CreativeCommonsHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["cc", "creativeCommons"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://web.resource.org/cc/", "http://backend.userland.com/creativeCommonsRssModule"];

    /// <inheritdoc />
    public void ParseChannelElement(FeedParseContext context, XElement element)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (License(element) is string license)
        {
            context.Metadata.Set("license", license);
        }
    }

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (License(element) is string license)
        {
            item.Metadata.Set("license", license);
        }
    }

    /// <summary>A link to the licence, "Creative Commons" without URL, or null for other elements (liferea stored null).</summary>
    private static string? License(XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Name.LocalName != "license")
        {
            return null;
        }

        string? url = FeedXml.Text(element);
        return url is null ? "Creative Commons" : $"<a href=\"{Xhtml.Escape(url)}\">{Xhtml.Escape(url)}</a>";
    }
}

/// <summary>The Well-Formed Web comment API (liferea's ns_wfw.c): an item's comment feed.</summary>
public sealed class WellFormedWebHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["wfw"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://wellformedweb.org/CommentAPI"];

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(element);
        if (element.Name.LocalName is "commentRss" or "commentRSS" && FeedXml.Text(element) is string uri)
        {
            item.Metadata.Set("commentFeedUri", uri);
        }
    }
}

/// <summary>Trackback (liferea's ns_trackback.c): the post an item refers to.</summary>
public sealed class TrackbackHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["trackback"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://madskills.com/public/xml/rss/module/trackback/"];

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(element);
        if (element.Name.LocalName != "about")
        {
            return; // "ping" is ignored
        }

        // RSS 1.0 puts the URL in an "about" attribute, RSS 2.0 in the text.
        if ((FeedXml.Attribute(element, "about") ?? FeedXml.Text(element)) is string related)
        {
            item.Metadata.Append("related", related);
        }
    }
}

/// <summary>GeoRSS (liferea's ns_georss.c): <c>georss:point</c> only.</summary>
public sealed class GeoRssHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["georss"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://www.georss.org/georss"];

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(element);
        if (element.Name.LocalName == "point" && FeedXml.Text(element) is string point)
        {
            item.Metadata.Set("point", point);
        }
    }
}

/// <summary>The source namespace (liferea's ns_source.c): the feed's blogroll OPML.</summary>
public sealed class SourceHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["source"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://source.scripting.com/"];

    /// <inheritdoc />
    public void ParseChannelElement(FeedParseContext context, XElement element)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(element);
        if (element.Name.LocalName == "blogroll" && FeedXml.Text(element) is string blogroll)
        {
            context.Metadata.Set("blogroll", blogroll);
        }
    }
}

/// <summary>
/// Apple's iTunes podcast tags (liferea's ns_itunes.c; RSS only): author, summary, artwork and
/// keywords for items; summary, categories and artwork for the channel.
/// </summary>
public sealed class ITunesHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["itunes"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://www.itunes.com/dtds/podcast-1.0.dtd"];

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(element);
        switch (element.Name.LocalName)
        {
            case "author":
                item.Metadata.Append("author", FeedXml.Text(element));
                break;
            case "summary":
                item.SetDescription(Xhtml.Extract(element, XhtmlMode.EscapedHtml, null));
                break;
            case "image" when FeedXml.Attribute(element, "href") is string image:
                item.Metadata.Set("mediathumbnail", image);
                break;
            case "keywords" when FeedXml.Text(element) is string keywords:
                foreach (string keyword in keywords.Split(','))
                {
                    string trimmed = keyword.TrimStart();
                    if (trimmed.Length > 0)
                    {
                        item.Metadata.Append("category", trimmed);
                    }
                }

                break;
            default:
                break;
        }
    }

    /// <inheritdoc />
    public void ParseChannelElement(FeedParseContext context, XElement element)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(element);
        switch (element.Name.LocalName)
        {
            case "summary" or "subtitle":
                string summary = Xhtml.Extract(element, XhtmlMode.EscapedHtml, null);
                string? old = context.Metadata.Get("description");
                if (old is null || old.Length < summary.Length)
                {
                    context.Metadata.Set("description", summary);
                }

                break;
            case "category" when FeedXml.Attribute(element, "text") is string category:
                context.Metadata.Append("category", category);
                break;
            case "image" when FeedXml.Attribute(element, "href") is string image:
                context.Metadata.Set("imageUrl", image);
                break;
            default:
                break;
        }
    }
}
