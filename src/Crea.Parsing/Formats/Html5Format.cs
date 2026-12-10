using System.Xml.Linq;
using System.Xml.XPath;
using Crea.Core.Markup;
using Crea.Core.Model;
using Crea.Core.Text;

namespace Crea.Parsing.Formats;

/// <summary>
/// Reads a web page as a feed when it has at least three &lt;article&gt; elements with a heading
/// (liferea's html5_feed.c). Each article becomes an item: its first link, heading, date and body.
/// </summary>
public sealed class Html5Format : IFeedFormat
{
    private const int MinimumArticles = 3;
    private static readonly string[] Headings = ["h1", "h2", "h3", "h4", "h5"];

    /// <inheritdoc />
    public string Id => "html5";

    /// <inheritdoc />
    public FeedFormatKind Kind => FeedFormatKind.Html;

    /// <inheritdoc />
    public bool CanParse(XElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Articles(root).Count(static article => Headings.Any(h => article.Descendants(h).Any())) >= MinimumArticles;
    }

    /// <inheritdoc />
    public void Parse(FeedParseContext context, XElement root)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(root);
        HtmlPageFeed.ParsePage(context, root);
        foreach (XElement article in Articles(root))
        {
            if (ParseArticle(context, article) is Item item)
            {
                context.AddItem(item);
            }
        }
    }

    private static IEnumerable<XElement> Articles(XElement root) => root.XPathSelectElements("/html/body//article");

    private static Item? ParseArticle(FeedParseContext context, XElement article)
    {
        Item item = new();

        // liferea read the datetime attribute through XHTML extraction and as RFC 822, so it
        // never found a date; Crea reads the attribute itself, ISO 8601 first.
        if (article.Descendants("time").Attributes("datetime").FirstOrDefault()?.Value is string datetime
            && (FeedDate.ParseIso8601(datetime) ?? FeedDate.ParseRfc822(datetime)) is DateTimeOffset date)
        {
            item.SetTime(date);
        }

        item.SetFallbackTime(context.FeedTime);

        if (article.Descendants("a").Attributes("href").FirstOrDefault()?.Value is string href)
        {
            item.Link = UriText.BuildUrl(href, context.Source);
            item.SourceId = href;
        }

        bool hasTitle = false;
        foreach (string heading in Headings)
        {
            if (article.Descendants(heading).FirstOrDefault() is XElement title)
            {
                item.Title = Xhtml.Unxmlize(Xhtml.Extract(title, XhtmlMode.Xhtml, null)).Trim();
                hasTitle = true;
                break;
            }
        }

        item.SetDescription(Xhtml.Extract(article, XhtmlMode.Xhtml, null));
        return item.SourceId is not null && hasTitle ? item : null;
    }
}
