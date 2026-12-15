using System.Xml.Linq;
using Crea.Core.Model;
using Crea.Core.Text;

namespace Crea.Parsing.Namespaces;

/// <summary>
/// Dublin Core (liferea's ns_dc.c). On items <c>dc:date</c> sets the date and <c>dc:title</c> the
/// title; other elements map to metadata. Empty or whitespace-only values are ignored.
/// </summary>
public sealed class DublinCoreHandler : INamespaceHandler
{
    private static readonly Dictionary<string, string> FeedMapping = new(StringComparer.Ordinal)
    {
        ["title"] = "feedTitle", ["creator"] = "creator", ["subject"] = "category", ["description"] = "description",
        ["publisher"] = "publisher", ["contributor"] = "contributor", ["language"] = "language", ["rights"] = "copyright",
    };

    private static readonly Dictionary<string, string> ItemMapping = new(StringComparer.Ordinal)
    {
        ["creator"] = "creator", ["subject"] = "category", ["description"] = "description", ["publisher"] = "publisher",
        ["contributor"] = "contributor", ["language"] = "language", ["rights"] = "copyright",
    };

    /// <inheritdoc />
    public IReadOnlyList<string> Prefixes { get; } = ["dc"];

    /// <inheritdoc />
    public IReadOnlyList<string> NamespaceUris { get; } = ["http://purl.org/dc/elements/1.1/", "http://purl.org/dc/elements/1.0/"];

    /// <inheritdoc />
    public void ParseChannelElement(FeedParseContext context, XElement element)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(element);
        if (FeedMapping.TryGetValue(element.Name.LocalName, out string? key) && NonBlankText(element) is string value)
        {
            context.Metadata.Append(key, value);
        }
    }

    /// <inheritdoc />
    public void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(element);
        switch (element.Name.LocalName)
        {
            case "date":
                if (FeedDate.ParseIso8601(FeedXml.Text(element)) is DateTimeOffset date)
                {
                    item.SetTime(date);
                }

                return;
            case "title":
                if (FeedXml.Text(element) is string title)
                {
                    item.Title = title;
                }

                return;
            default:
                if (ItemMapping.TryGetValue(element.Name.LocalName, out string? key) && NonBlankText(element) is string value)
                {
                    item.Metadata.Append(key, value);
                }

                return;
        }
    }

    private static string? NonBlankText(XElement element) =>
        FeedXml.Text(element) is string text && !string.IsNullOrWhiteSpace(text) ? text : null;
}
