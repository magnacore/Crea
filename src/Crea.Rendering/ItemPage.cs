using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Crea.Core.Model;
using Crea.Rendering.Resources;

namespace Crea.Rendering;

/// <summary>What an item page shows besides the item itself.</summary>
/// <param name="Item">The item.</param>
/// <param name="FeedTitle">The title of the feed it came from, or null.</param>
/// <param name="IgnoreComments">Whether that feed ignores comment feeds.</param>
/// <param name="BaseUrl">The feed's base URL for relative links (<see cref="Crea.Core.Model.Node.BaseUrl"/>), or null.</param>
/// <param name="Duplicates">Titles of the other feeds holding the same item.</param>
public sealed record ItemView(Item Item, string? FeedTitle, bool IgnoreComments, string? BaseUrl, IReadOnlyList<string> Duplicates);

/// <summary>
/// The item page (liferea's item template and htmlview.js load_item), built in C#:
/// <list type="number">
/// <item>an extracted article (<c>richContent</c>, HTML5 extraction) replaces the description when it is longer, and its title the item's;</item>
/// <item>header: feed title, linked title, Slashdot section, author or creator, shared by, via, categories, rating, views, comments, likes;</item>
/// <item>description, audio and video enclosures with a chooser for several, and comments from the comment feed;</item>
/// <item>the description gets an outer paragraph; an element repeating the title is dropped;</item>
/// <item>without any image: the largest image enclosure that fits, else the thumbnail, else the gravatar, else an enclosure without type;</item>
/// <item>a media description (YouTube) is shown as text when the description does not already say it;</item>
/// <item>gopher items are monospaced with their addresses linked; tiny SVGs and empty media wrappers go.</item>
/// </list>
/// Everything from the feed is sanitized, header fields included. Thread-safe.
/// </summary>
public static partial class ItemPage
{
    /// <summary>SVGs narrower than this are decorations and dropped (liferea's svgMinWidth).</summary>
    public const int SvgMinWidth = 50;

    /// <summary>The minimum article size for extraction (liferea's Readability charThreshold).</summary>
    public const int ArticleCharThreshold = 100;

    private static readonly HtmlParser Parser = new();

    /// <summary>Renders an item.</summary>
    /// <param name="view">The item and its context.</param>
    /// <param name="options">Theme and viewport.</param>
    /// <returns>The page.</returns>
    public static RenderedPage Render(ItemView view, PageOptions options)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(options);
        Item item = view.Item;
        string title = item.Title;
        string description = item.Description ?? string.Empty;
        if (item.Metadata.Get("richContent") is { Length: > 0 } richContent && ExtractArticle(richContent, item.Link) is (string articleTitle, string articleContent))
        {
            if (articleContent.Length > description.Length)
            {
                description = articleContent;
            }

            // The article's title is often better than the feed's summary title.
            if (articleTitle.Length > 5)
            {
                title = articleTitle;
            }
        }

        StringBuilder body = new();
        body.Append("<div class=\"item\" dir=\"").Append(TextDirection.OfItem(item.Title, item.Description)).Append("\">");
        AppendHeader(body, view, title);
        body.Append("<div id=\"content\" class=\"content\"><div id=\"description\">").Append(Safe(description, view.BaseUrl)).Append("</div>");
        AppendEnclosures(body, item);
        AppendComments(body, view);
        body.Append("</div></div>");

        IHtmlDocument document = Parser.ParseDocument("<!DOCTYPE html><html><body>" + body + "</body></html>");
        IElement content = document.GetElementById("content")!;
        IElement descriptionElement = document.GetElementById("description")!;
        EnsureOuterParagraph(document, descriptionElement);
        RemoveTitleDuplicate(content, item.Title);
        if (document.QuerySelector("img") is null)
        {
            AddFallbackImage(document, descriptionElement, item, options.ViewportWidth);
        }

        AddMediaDescription(document, descriptionElement, item, view.BaseUrl);
        if (item.Link?.StartsWith("gopher://", StringComparison.Ordinal) == true)
        {
            content.ClassList.Add("gopher");
            LinkAddresses(document, content);
        }

        CleanUp(content);
        string json = JsonContracts.Item(item, view.FeedTitle, view.IgnoreComments, view.Duplicates);
        return new RenderedPage("item", title, PageShell.Build("item", title, view.BaseUrl, options, document.Body!.InnerHtml, json), view.BaseUrl);
    }

    /// <summary>Runs article extraction (liferea used Readability.js) over scraped content.</summary>
    /// <param name="html">The scraped page body.</param>
    /// <param name="link">The item link, as the article's address.</param>
    /// <returns>The article's title and content, or null when none was found.</returns>
    internal static (string Title, string Content)? ExtractArticle(string html, string? link)
    {
        string address = PageShell.IsWebUrl(link) ? link! : "https://localhost/";
        try
        {
            SmartReader.Reader reader = new(address, "<!DOCTYPE html><html><head></head><body>" + html + "</body></html>") { CharThreshold = ArticleCharThreshold };
            SmartReader.Article article = reader.GetArticle();
            if (!article.IsReadable || string.IsNullOrEmpty(article.Content))
            {
                return null;
            }

            // Readability.js took the page's only <h1> when the document title was missing, shorter
            // than 15 or longer than 150 characters; SmartReader does not.
            string title = article.Title ?? string.Empty;
            if (title.Length is < 15 or > 150)
            {
                IHtmlCollection<IElement> headings = Parser.ParseDocument("<!DOCTYPE html><html><body>" + html + "</body></html>").QuerySelectorAll("h1");
                if (headings.Length == 1)
                {
                    title = headings[0].TextContent.Trim();
                }
            }

            return (title, article.Content);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A page extraction cannot read is shown as it is.
            return null;
        }
    }

    /// <summary>Feed HTML made safe: lazily loaded images get their address, then everything is sanitized.</summary>
    /// <param name="html">The HTML.</param>
    /// <param name="baseUrl">The base for relative addresses.</param>
    /// <returns>Safe HTML.</returns>
    internal static string Safe(string? html, string? baseUrl)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        if (html.Contains("data-src", StringComparison.OrdinalIgnoreCase))
        {
            IHtmlDocument document = Parser.ParseDocument("<!DOCTYPE html><html><body>" + html + "</body></html>");
            foreach (IElement image in document.QuerySelectorAll("img[data-src]"))
            {
                image.SetAttribute("src", image.GetAttribute("data-src"));
            }

            html = document.Body!.InnerHtml;
        }

        return ContentSanitizer.Sanitize(html, baseUrl);
    }

    private static void AppendHeader(StringBuilder body, ItemView view, string title)
    {
        Item item = view.Item;
        MetadataList metadata = item.Metadata;
        body.Append("<header class=\"content\">");
        if (view.FeedTitle is not null)
        {
            body.Append("<div class=\"feedTitle\">").Append(PageShell.Encode(view.FeedTitle)).Append("</div>");
        }

        string href = PageShell.IsLinkable(item.Link) ? " href=\"" + PageShell.Encode(item.Link) + "\"" : string.Empty;
        body.Append("<h1>");
        if (title.Length > 0)
        {
            body.Append("<a").Append(href).Append('>').Append(PageShell.Encode(title)).Append("</a>");
        }
        else
        {
            body.Append("<a").Append(href).Append(" class=\"missingTitle\">").Append(PageShell.Encode(RenderingText.Get("LinkToPost"))).Append("</a>");
        }

        body.Append("</h1>");
        if (metadata.Get("slashSection") is string section)
        {
            body.Append("<div class=\"slash\"><span class=\"slashSection\">").Append(PageShell.Encode(RenderingText.Get("Section")))
                .Append("</span><span class=\"slashValue\">").Append(PageShell.Encode(section)).Append("</span>");
            if (metadata.Get("slashDepartment") is string department)
            {
                body.Append("<span class=\"slashDepartment\">").Append(PageShell.Encode(RenderingText.Get("Department")))
                    .Append("</span><span class=\"slashValue\">").Append(PageShell.Encode(department)).Append("</span>");
            }

            body.Append("</div>");
        }

        body.Append("<div class=\"metaHeader\">");
        if (metadata.Get("author") is string author)
        {
            Meta(body, "Author", Safe(author, view.BaseUrl));
        }
        else if (metadata.Get("creator") is string creator)
        {
            Meta(body, "Creator", Safe(creator, view.BaseUrl));
        }

        if (metadata.Get("sharedby") is string sharedBy)
        {
            Meta(body, "SharedBy", Safe(sharedBy, view.BaseUrl));
        }

        if (metadata.Get("via") is string via)
        {
            string link = PageShell.IsLinkable(via) ? "<a href=\"" + PageShell.Encode(via) + "\">" + PageShell.Encode(via) + "</a>" : PageShell.Encode(via);
            Meta(body, "Via", link);
        }

        IReadOnlyList<string> categories = metadata.GetValues("category");
        if (categories.Count > 0)
        {
            body.Append("<span class=\"meta categories\">").Append(PageShell.Encode(RenderingText.Get("FiledUnder")));
            foreach (string category in categories)
            {
                body.Append(" <span class=\"category\">").Append(Safe(category, view.BaseUrl)).Append("</span>");
            }

            body.Append("</span>");
        }

        if (metadata.Get("mediastarRatingcount") is string votes && metadata.Get("mediastarRatingavg") is string average)
        {
            Count(body, RenderingText.Get("StarRating", average, votes));
        }

        // liferea's template asked for "mediaViews"; the metadata key is "mediaviews", so views never showed.
        if (metadata.Get("mediaviews") is string views)
        {
            Count(body, RenderingText.Get("Views", views));
        }

        if (metadata.Get("slashComments") is string comments)
        {
            Count(body, RenderingText.Get("CommentCount", comments));
        }

        if (metadata.Get("mediaFavourites") is string likes)
        {
            Count(body, RenderingText.Get("Likes", likes));
        }

        body.Append("</div></header>");
    }

    private static void Meta(StringBuilder body, string label, string safeHtml) =>
        body.Append("<span class=\"meta\">").Append(PageShell.Encode(RenderingText.Get(label))).Append(": ").Append(safeHtml).Append("</span>");

    private static void Count(StringBuilder body, string text) =>
        body.Append("<span class=\"meta\">").Append(PageShell.Encode(text)).Append("</span>");

    private static void AppendEnclosures(StringBuilder body, Item item)
    {
        Enclosure[] playable = [.. item.Enclosures.Where(static enclosure => PageShell.IsLinkable(enclosure.Url))];
        AppendPlayer(body, "enclosureAudio", "audio", "MoreAudio", [.. playable.Where(static enclosure => enclosure.MimeType?.StartsWith("audio/", StringComparison.Ordinal) == true)]);
        AppendPlayer(body, "enclosureVideo", "video", "MoreVideos", [.. playable.Where(static enclosure => enclosure.MimeType?.StartsWith("video/", StringComparison.Ordinal) == true)]);
    }

    private static void AppendPlayer(StringBuilder body, string id, string element, string chooserLabel, Enclosure[] enclosures)
    {
        if (enclosures.Length == 0)
        {
            return;
        }

        body.Append("<div id=\"").Append(id).Append("\"><").Append(element).Append(" class=\"enclosure\" controls=\"controls\" preload=\"none\" src=\"")
            .Append(PageShell.Encode(enclosures[0].Url)).Append("\"></").Append(element).Append('>');
        if (enclosures.Length > 1)
        {
            body.Append("<select aria-label=\"").Append(PageShell.Encode(RenderingText.Get(chooserLabel))).Append("\">");
            foreach (Enclosure enclosure in enclosures)
            {
                body.Append("<option value=\"").Append(PageShell.Encode(enclosure.Url)).Append("\">").Append(PageShell.Encode(enclosure.Url)).Append("</option>");
            }

            body.Append("</select>");
        }

        body.Append("</div>");
    }

    /// <summary>Comments from the comment feed (metadata <c>commentFeedJson</c>), with the fetching and error states liferea left as a FIXME.</summary>
    private static void AppendComments(StringBuilder body, ItemView view)
    {
        MetadataList metadata = view.Item.Metadata;
        string? commentsUri = PageShell.IsLinkable(metadata.Get("commentsUri")) ? metadata.Get("commentsUri") : null;
        string? json = view.IgnoreComments ? null : metadata.Get("commentFeedJson");
        string heading = PageShell.Encode(RenderingText.Get("Comments"));
        if (json is null || ReadComments(json) is not var (status, comments, error))
        {
            if (commentsUri is not null)
            {
                body.Append("<p><a href=\"").Append(PageShell.Encode(commentsUri)).Append("\">").Append(heading).Append("</a></p>");
            }

            return;
        }

        string linkedHeading = commentsUri is null ? heading : "<a href=\"" + PageShell.Encode(commentsUri) + "\">" + heading + "</a>";
        body.Append("<hr/><div id=\"item_comments\"><h2>").Append(linkedHeading);
        if (status == "ok")
        {
            body.Append(" (").Append(comments.Count).Append(")</h2>");
            foreach ((string commentTitle, string commentBody) in comments)
            {
                body.Append("<div class=\"comment\"><div class=\"comment_title\">").Append(PageShell.Encode(commentTitle))
                    .Append("</div><div class=\"comment_body\">").Append(Safe(commentBody, view.BaseUrl)).Append("</div></div>");
            }
        }
        else
        {
            string message = status == "error" ? RenderingText.Get("CommentsFailed", error ?? string.Empty) : RenderingText.Get("CommentsLoading");
            body.Append("</h2><p class=\"commentsStatus\">").Append(PageShell.Encode(message)).Append("</p>");
        }

        body.Append("</div>");
    }

    private static (string Status, List<(string, string)> Comments, string? Error)? ReadComments(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            string status = root.TryGetProperty("status", out JsonElement statusElement) ? statusElement.GetString() ?? "ok" : "ok";
            string? error = root.TryGetProperty("error", out JsonElement errorElement) ? errorElement.GetString() : null;
            List<(string, string)> comments = [];
            if (root.TryGetProperty("items", out JsonElement items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement comment in items.EnumerateArray())
                {
                    comments.Add((Text(comment, "title"), Text(comment, "description")));
                }
            }

            return (status, comments, error);
        }
        catch (JsonException)
        {
            return null;
        }

        static string Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }

    /// <summary>
    /// Gives the description one outer paragraph (liferea's ensureOuterParagraph), for consistent
    /// margins. Only inline content is wrapped: a paragraph cannot hold block elements once the page
    /// is parsed again.
    /// </summary>
    private static void EnsureOuterParagraph(IHtmlDocument document, IElement description)
    {
        INode[] content = [.. description.ChildNodes.Where(static node => !(node is IText text && string.IsNullOrWhiteSpace(text.Data)))];
        // A single paragraph is a block too: nothing to do.
        if (content.Length == 0 || content.OfType<IElement>().Any(static element => IsBlock(element)))
        {
            return;
        }

        IElement paragraph = document.CreateElement("p");
        while (description.FirstChild is INode child)
        {
            paragraph.AppendChild(child);
        }

        description.AppendChild(paragraph);
    }

    private static bool IsBlock(IElement element) =>
        element.LocalName is "address" or "article" or "aside" or "blockquote" or "details" or "div" or "dl" or "fieldset" or "figure" or "footer" or "form"
            or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "header" or "hr" or "li" or "main" or "nav" or "ol" or "p" or "pre" or "section" or "table" or "ul" or "picture" or "video" or "audio";

    /// <summary>Drops the innermost element whose whole text is the item title (liferea's title duplicate elimination).</summary>
    private static void RemoveTitleDuplicate(IElement content, string title)
    {
        // An empty title would match any empty element.
        if (title.Length == 0)
        {
            return;
        }

        IElement? match = content.QuerySelectorAll("*").FirstOrDefault(element => element.TextContent.Trim() == title);
        if (match is null)
        {
            return;
        }

        while (match.Children.FirstOrDefault(child => child.TextContent.Trim() == title) is IElement inner)
        {
            match = inner;
        }

        match.Remove();
    }

    /// <summary>
    /// An item without any image gets one (liferea's image fallback): the largest image enclosure
    /// that fits the view, else the thumbnail, else the gravatar, else an enclosure without a type.
    /// liferea let an enclosure without a type override all of these.
    /// </summary>
    private static void AddFallbackImage(IHtmlDocument document, IElement description, Item item, int viewportWidth)
    {
        IReadOnlyList<Enclosure> enclosures = item.Enclosures;
        string? url = Largest([.. enclosures.Where(static enclosure => enclosure.MimeType?.StartsWith("image/", StringComparison.Ordinal) == true)], viewportWidth)
            ?? Usable(item.Metadata.Get("mediathumbnail"))
            ?? Usable(item.Metadata.Get("gravatar"))
            ?? Largest([.. enclosures.Where(static enclosure => enclosure.MimeType is null)], viewportWidth);
        if (url is null)
        {
            return;
        }

        IElement image = document.CreateElement("img");
        image.SetAttribute("src", url);
        image.SetAttribute("alt", item.Title);
        description.Prepend(image);
    }

    /// <summary>The widest enclosure that is no wider than the view, else the first (liferea's findLargestImage).</summary>
    internal static string? Largest(IReadOnlyList<Enclosure> enclosures, int viewportWidth)
    {
        Enclosure[] usable = [.. enclosures.Where(static enclosure => PageShell.IsLinkable(enclosure.Url))];
        if (usable.Length == 0)
        {
            return null;
        }

        Enclosure best = usable[0];
        int widest = 0;
        foreach (Enclosure enclosure in usable)
        {
            if (enclosure.Width is int width && width <= viewportWidth && width > widest)
            {
                widest = width;
                best = enclosure;
            }
        }

        return best.Url;
    }

    private static string? Usable(string? url) => PageShell.IsLinkable(url) ? url : null;

    /// <summary>
    /// Shows a media description (<c>media:description</c>, YouTube's video description) as text
    /// when the item's own description does not already contain it. liferea used it only as the
    /// thumbnail's alternative text; Crea must show it (AGENT.md).
    /// </summary>
    private static void AddMediaDescription(IHtmlDocument document, IElement description, Item item, string? baseUrl)
    {
        if (item.Metadata.Get("mediadescription") is not { Length: > 0 } mediaDescription)
        {
            return;
        }

        string safe = Safe(mediaDescription, baseUrl);
        IHtmlDocument parsed = Parser.ParseDocument("<!DOCTYPE html><html><body>" + safe + "</body></html>");
        string text = Normalize(parsed.Body!.TextContent);
        if (text.Length == 0 || Normalize(description.TextContent).Contains(text, StringComparison.Ordinal))
        {
            return;
        }

        IElement block = document.CreateElement("div");
        block.ClassList.Add("mediaDescription");
        block.InnerHtml = safe;
        description.AppendChild(block);

        static string Normalize(string text) => WhiteSpace().Replace(text, " ").Trim();
    }

    /// <summary>Links the web and gopher addresses in a gopher item's text (liferea did this on the raw HTML, inside tags too).</summary>
    private static void LinkAddresses(IHtmlDocument document, IElement content)
    {
        IText[] texts = [.. content.Descendants<IText>().Where(static text => text.ParentElement?.Closest("a") is null)];
        foreach (IText text in texts)
        {
            string data = text.Data;
            MatchCollection matches = Address().Matches(data);
            if (matches.Count == 0)
            {
                continue;
            }

            int position = 0;
            INode parent = text.Parent!;
            foreach (Match match in matches)
            {
                parent.InsertBefore(document.CreateTextNode(data[position..match.Index]), text);
                IElement link = document.CreateElement("a");
                link.SetAttribute("href", match.Value);
                link.TextContent = match.Value;
                parent.InsertBefore(link, text);
                position = match.Index + match.Length;
            }

            parent.InsertBefore(document.CreateTextNode(data[position..]), text);
            text.Remove();
        }
    }

    /// <summary>liferea's contentCleanup after sanitizing: tiny SVGs go, larger ones get their size; empty media wrappers go.</summary>
    internal static void CleanUp(IElement content)
    {
        foreach (IElement svg in content.QuerySelectorAll("svg").ToList())
        {
            string? width = svg.GetAttribute("width");
            string? height = svg.GetAttribute("height");
            if (width is not null && height is not null)
            {
                if (double.TryParse(width, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double w) && w < SvgMinWidth)
                {
                    svg.Remove();
                }

                continue;
            }

            string[] box = (svg.GetAttribute("viewBox") ?? svg.GetAttribute("viewbox") ?? string.Empty).Split((char[])[' ', ',', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries);
            double[] size = [.. box.Select(static part => double.TryParse(part, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) ? value : double.NaN)];
            if (size.Length != 4 || size.Any(double.IsNaN))
            {
                continue;
            }

            if (size[2] - size[0] < SvgMinWidth)
            {
                svg.Remove();
                continue;
            }

            // liferea set "heigth", so the height was never applied.
            svg.SetAttribute("width", (size[2] - size[0]).ToString(System.Globalization.CultureInfo.InvariantCulture));
            svg.SetAttribute("height", (size[3] - size[1]).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        foreach (IElement wrapper in content.QuerySelectorAll("picture:only-child, video:only-child, object:only-child, iframe:only-child").ToList())
        {
            if (wrapper.InnerHtml.Length == 1)
            {
                wrapper.Remove();
            }
        }
    }

    [GeneratedRegex(@"\b(https?://\S+|gopher://\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhiteSpace();
}
