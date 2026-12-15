using System.Xml.Linq;
using Crea.Core.Model;
using Crea.Core.Text;

namespace Crea.Parsing.Namespaces;

/// <summary>
/// Media RSS (liferea's ns_media.c), the namespace YouTube feeds use: <c>media:content</c> becomes
/// an enclosure, <c>media:thumbnail</c> the item thumbnail (<c>mediathumbnail</c>),
/// <c>media:description</c> the video description (<c>mediadescription</c>), plus star rating and
/// view counts. <c>media:group</c> and <c>media:community</c> are walked recursively.
/// <para>
/// liferea registered only the rssboard URI and found YouTube's <c>http://search.yahoo.com/mrss/</c>
/// through the "media" prefix alone; Crea registers both URIs.
/// </para>
/// </summary>
public sealed class MediaRssHandler : INamespaceHandler
{
    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["media"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://www.rssboard.org/media-rss", "http://search.yahoo.com/mrss/"];

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(element);
        switch (element.Name.LocalName)
        {
            case "content":
                ParseContent(context, item, element);
                break;
            case "group" or "community":
                foreach (XElement child in element.Elements())
                {
                    ParseItemElement(context, item, child);
                }

                break;
            case "thumbnail" when FeedXml.Attribute(element, "url") is string thumbnail:
                item.Metadata.Set("mediathumbnail", thumbnail);
                break;
            case "description" when FeedXml.Text(element) is string description:
                item.Metadata.Set("mediadescription", description);
                break;
            case "starRating" when FeedXml.Attribute(element, "average") is string average:
                SetIfPresent(item, "mediastarRatingcount", FeedXml.Attribute(element, "count"));
                item.Metadata.Set("mediastarRatingavg", average);
                SetIfPresent(item, "mediastarRatingmax", FeedXml.Attribute(element, "max"));
                break;
            case "statistics":
                SetIfCounted(item, "mediaviews", FeedXml.Attribute(element, "views"));
                SetIfCounted(item, "mediaFavourites", FeedXml.Attribute(element, "favorites"));
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// A media:content becomes an enclosure, except gravatars (kept as <c>gravatar</c>) and images
    /// already shown in the description. A relative URL is resolved against the homepage
    /// (liferea glued "homepage/url" together).
    /// </summary>
    private static void ParseContent(FeedParseContext context, Item item, XElement element)
    {
        string? url = FeedXml.Attribute(element, "url");
        if (url is null)
        {
            return;
        }

        string? homepage = context.Homepage;
        if (!UriText.IsAbsoluteUrl(url) && homepage is not null && !homepage.StartsWith('|') && UriText.IsAbsoluteUrl(homepage))
        {
            url = UriText.BuildUrl(url, homepage);
        }

        if (FeedXml.Attribute(element, "medium") == "image" && url.Contains("www.gravatar.com", StringComparison.Ordinal))
        {
            item.Metadata.Set("gravatar", url);
        }
        else if (item.Description is null || !item.Description.Contains(url, StringComparison.Ordinal))
        {
            item.AddEnclosure(new Enclosure(
                url,
                FeedXml.Attribute(element, "type"),
                FeedXml.LeadingNumber(FeedXml.Attribute(element, "fileSize")),
                (int)Math.Clamp(FeedXml.LeadingNumber(FeedXml.Attribute(element, "width")), 0, int.MaxValue),
                (int)Math.Clamp(FeedXml.LeadingNumber(FeedXml.Attribute(element, "height")), 0, int.MaxValue)));
        }
    }

    private static void SetIfPresent(Item item, string key, string? value)
    {
        if (value is not null)
        {
            item.Metadata.Set(key, value); // liferea stored null for a missing count or max
        }
    }

    private static void SetIfCounted(Item item, string key, string? value)
    {
        if (value is not null && value != "0")
        {
            item.Metadata.Set(key, value);
        }
    }
}
