using System.Text;
using System.Xml;
using Crea.Core.Model;
using Crea.Core.Text;
using Crea.Services.Resources;

namespace Crea.Services;

/// <summary>
/// "Export Items To File" (liferea's node_save_items_to_file): a node's items as an RSS 2.0 file
/// with title, link, guid, date, author, comments, categories, enclosures and the description.
/// </summary>
public static class ItemExport
{
    /// <summary>Writes the items as an RSS 2.0 document.</summary>
    /// <param name="output">Where to write.</param>
    /// <param name="title">The channel title (the node's).</param>
    /// <param name="link">The channel link (the node's base URL), or null.</param>
    /// <param name="items">The items, in the node's order.</param>
    /// <param name="baseUrlOf">The base URL of an item's own node, for relative item links.</param>
    public static void WriteRss(Stream output, string title, string? link, IEnumerable<Item> items, Func<Item, string?> baseUrlOf)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(baseUrlOf);
        XmlWriterSettings settings = new() { Encoding = new UTF8Encoding(false), Indent = true, CloseOutput = false };
        using XmlWriter writer = XmlWriter.Create(output, settings);
        writer.WriteStartDocument();
        writer.WriteStartElement("rss");
        writer.WriteAttributeString("version", "2.0");
        writer.WriteStartElement("channel");
        writer.WriteElementString("title", title);
        if (!string.IsNullOrEmpty(link))
        {
            writer.WriteElementString("link", link);
        }

        // RSS 2.0 requires a description.
        writer.WriteElementString("description", ServicesText.Get("ExportedFeedDescription"));
        writer.WriteElementString("generator", "Crea");
        foreach (Item item in items)
        {
            WriteItem(writer, item, baseUrlOf(item));
        }

        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    private static void WriteItem(XmlWriter writer, Item item, string? baseUrl)
    {
        writer.WriteStartElement("item");
        if (item.Title.Length > 0)
        {
            writer.WriteElementString("title", item.Title);
        }

        if (item.MakeLink(baseUrl) is string link)
        {
            writer.WriteElementString("link", link);
        }

        if (item.SourceId is not null && item.HasValidGuid)
        {
            writer.WriteElementString("guid", item.SourceId);
        }

        if (item.Time is DateTimeOffset time && time > DateTimeOffset.UnixEpoch)
        {
            writer.WriteElementString("pubDate", FeedDate.FormatRfc822Gmt(time));
        }

        if (item.Author is string author)
        {
            writer.WriteElementString("author", author);
        }

        foreach (string key in item.Metadata.Keys.Distinct(StringComparer.Ordinal))
        {
            foreach (string value in item.Metadata.GetValues(key))
            {
                WriteMetadata(writer, key, value);
            }
        }

        if (item.Description is string description)
        {
            writer.WriteStartElement("description");

            // "]]>" cannot appear inside one CDATA section: it is split across two.
            string[] parts = description.Split("]]>");
            for (int index = 0; index < parts.Length; index++)
            {
                writer.WriteCData((index > 0 ? ">" : string.Empty) + parts[index] + (index < parts.Length - 1 ? "]]" : string.Empty));
            }

            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    private static void WriteMetadata(XmlWriter writer, string key, string value)
    {
        switch (key)
        {
            case "commentsUri":
                writer.WriteElementString("comments", value);
                break;
            case "category":
                writer.WriteElementString("category", value);
                break;
            case "enclosure" when Enclosure.Parse(value) is Enclosure enclosure && enclosure.Url.Length > 0:
                writer.WriteStartElement("enclosure");
                writer.WriteAttributeString("url", enclosure.Url);
                if (enclosure.MimeType is not null)
                {
                    writer.WriteAttributeString("type", enclosure.MimeType);
                }

                if (enclosure.Size is long size)
                {
                    writer.WriteAttributeString("length", size.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                writer.WriteEndElement();
                break;
        }
    }
}
