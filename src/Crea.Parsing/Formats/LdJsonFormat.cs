using System.Text.Json;
using System.Xml.Linq;
using System.Xml.XPath;
using Crea.Core.Markup;
using Crea.Core.Model;
using Crea.Core.Text;

namespace Crea.Parsing.Formats;

/// <summary>
/// Reads a web page as a feed from its schema.org ld+json data (liferea's ldjson_feed.c): at least
/// three Event or MusicEvent objects become items; a WebPage object supplies the feed's name,
/// homepage and logo.
/// </summary>
public sealed class LdJsonFormat : IFeedFormat
{
    private const int MinimumEvents = 3;
    private const string ScriptPath = "//script[@type='application/ld+json']";
    private const string EventStatusPrefix = "https://schema.org/Event";

    /// <inheritdoc />
    public string Id => "ldjson";

    /// <inheritdoc />
    public FeedFormatKind Kind => FeedFormatKind.Html;

    /// <inheritdoc />
    public bool CanParse(XElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        int events = 0;
        foreach (JsonElement entry in Entries(root))
        {
            if (GetString(entry, "@type") is "Event" or "MusicEvent")
            {
                events++;
            }
        }

        return events >= MinimumEvents;
    }

    /// <inheritdoc />
    public void Parse(FeedParseContext context, XElement root)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(root);
        HtmlPageFeed.ParsePage(context, root);
        foreach (JsonElement entry in Entries(root))
        {
            switch (GetString(entry, "@type"))
            {
                case "Event" or "MusicEvent":
                    if (ParseEvent(context, entry) is Item item)
                    {
                        context.AddItem(item);
                    }

                    break;
                case "WebPage":
                    ParseWebPage(context, entry);
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>Every top-level object of every ld+json script (arrays are flattened one level); invalid JSON is skipped.</summary>
    private static List<JsonElement> Entries(XElement root)
    {
        List<JsonElement> entries = [];
        foreach (XElement script in root.XPathSelectElements(ScriptPath))
        {
            string? json = FeedXml.Text(script);
            if (json is null)
            {
                continue;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                JsonElement value = document.RootElement.Clone();
                if (value.ValueKind == JsonValueKind.Object)
                {
                    entries.Add(value);
                }
                else if (value.ValueKind == JsonValueKind.Array)
                {
                    entries.AddRange(value.EnumerateArray().Where(static e => e.ValueKind == JsonValueKind.Object));
                }
            }
            catch (JsonException)
            {
                // a page's broken JSON is not our problem; skip it as liferea does
            }
        }

        return entries;
    }

    /// <summary>
    /// A WebPage's name becomes the feed title, its url the homepage and its logo the image.
    /// (liferea set the node title directly; here it is the parse result's title.)
    /// </summary>
    private static void ParseWebPage(FeedParseContext context, JsonElement page)
    {
        if (GetString(page, "name") is string name)
        {
            context.Title = name;
        }

        context.SetHomepage(GetString(page, "url"));
        if (page.TryGetProperty("logo", out JsonElement logo) && GetString(logo, "url") is string logoUrl)
        {
            context.Metadata.Set("imageUrl", logoUrl);
        }
    }

    private static Item? ParseEvent(FeedParseContext context, JsonElement entry)
    {
        Item item = new();
        string? type = GetString(entry, "@type");
        string? status = GetString(entry, "eventStatus") is string s && s.StartsWith(EventStatusPrefix, StringComparison.Ordinal)
            ? s[EventStatusPrefix.Length..]
            : null;

        if (GetString(entry, "startDate") is string start
            && (start.Contains(' ', StringComparison.Ordinal) ? FeedDate.ParseRfc822(start) : FeedDate.ParseIso8601(start)) is DateTimeOffset date)
        {
            item.SetTime(date);
        }

        item.SetFallbackTime(context.FeedTime);

        if (GetString(entry, "url") is string url)
        {
            item.Link = UriText.BuildUrl(url, context.Source);
            item.SourceId = url;
        }

        bool hasTitle = false;
        if (GetString(entry, "name") is string name)
        {
            item.Title = status is not null && status != "Scheduled"
                ? $"{(type == "MusicEvent" ? "🎹" : "🎪")} {name} ({status})"
                : name;
            hasTitle = true;
        }

        if (GetString(entry, "description") is string description)
        {
            string image = GetString(entry, "image") is string src ? $"<p><img src='{Xhtml.Escape(src)}'/></p>" : string.Empty;
            string statusLine = status is not null ? $"<p>Status: {Xhtml.Escape(status)}</p>" : string.Empty;
            item.SetDescription(image + description + statusLine);
        }

        return item.SourceId is not null && hasTitle ? item : null;
    }

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
