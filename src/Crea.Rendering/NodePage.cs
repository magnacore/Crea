using System.Text;
using System.Xml.Linq;
using Crea.Core.Markup;
using Crea.Core.Model;
using Crea.Rendering.Resources;

namespace Crea.Rendering;

/// <summary>What a feed page shows besides the node.</summary>
/// <param name="Node">The node.</param>
/// <param name="BaseUrl">The node's base URL for relative links, or null.</param>
/// <param name="NodeSource">Its node source (remote accounts, phase 11), or null.</param>
public sealed record NodeView(Node Node, string? BaseUrl, NodeSourceFacts? NodeSource = null);

/// <summary>
/// The feed page shown when a node is selected (liferea's node template and htmlview.js load_node):
/// title linked to the homepage, source, author, publisher, copyright and topics; node source
/// login problems; the discontinued notice; the fetch error checklist with details; the feed
/// logo, description and blogroll. Thread-safe.
/// </summary>
public static class NodePage
{
    /// <summary>Renders a node.</summary>
    /// <param name="view">The node and its context.</param>
    /// <param name="options">Theme and direction.</param>
    /// <returns>The page.</returns>
    public static RenderedPage Render(NodeView view, PageOptions options)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(options);
        Node node = view.Node;
        Subscription? subscription = node.Subscription;
        MetadataList metadata = subscription?.Metadata ?? new MetadataList();
        StringBuilder body = new();
        body.Append("<div class=\"item\" dir=\"").Append(options.AppDirection == "rtl" ? "rtl" : "ltr").Append("\"><header class=\"content\"><h1>");
        string? homepage = metadata.Get("homepage");
        body.Append(PageShell.IsLinkable(homepage) ? "<a href=\"" + PageShell.Encode(homepage) + "\">" : "<a>").Append(PageShell.Encode(node.Title)).Append("</a></h1>");
        if (subscription?.Source is string source)
        {
            string shown = PageShell.IsLinkable(source) ? "<a href=\"" + PageShell.Encode(source) + "\">" + PageShell.Encode(source) + "</a>" : PageShell.Encode(source);
            Line(body, "Source", shown);
        }

        foreach ((string key, string label) in (ReadOnlySpan<(string, string)>)[("author", "Author"), ("publisher", "Publisher"), ("copyright", "Copyright")])
        {
            if (metadata.Get(key) is string value)
            {
                Line(body, label, ItemPage.Safe(value, view.BaseUrl));
            }
        }

        IReadOnlyList<string> categories = metadata.GetValues("category");
        if (categories.Count > 0)
        {
            body.Append("<span class=\"meta categories\">").Append(PageShell.Encode(RenderingText.Get("Topics")));
            foreach (string category in categories)
            {
                body.Append(" <span class=\"category\">").Append(ItemPage.Safe(category, view.BaseUrl)).Append("</span>");
            }

            body.Append("</span>");
        }

        body.Append("</header>");
        AppendNodeSource(body, view.NodeSource);
        if (subscription?.IsDiscontinued == true)
        {
            Error(body, PageShell.Encode(RenderingText.Get("Discontinued")));
        }

        if (subscription is not null && subscription.Error != FetchError.None)
        {
            AppendFetchError(body, subscription);
        }

        body.Append("<div id=\"content\" class=\"content\">");
        if (PageShell.IsLinkable(metadata.Get("imageUrl")))
        {
            body.Append("<img src=\"").Append(PageShell.Encode(metadata.Get("imageUrl"))).Append("\" alt=\"").Append(PageShell.Encode(RenderingText.Get("FeedLogo"))).Append("\">");
        }

        if (metadata.Get("description") is { Length: > 0 } description)
        {
            body.Append("<div id=\"description\">").Append(ItemPage.Safe(description, view.BaseUrl)).Append("</div>");
        }

        if (metadata.Get("blogrollData") is { Length: > 0 } opml && Blogroll.Parse(opml) is Blogroll blogroll)
        {
            AppendBlogroll(body, blogroll, metadata.Get("blogroll"));
        }

        body.Append("</div></div>");
        string json = JsonContracts.Node(node, view.NodeSource);
        return new RenderedPage("node", node.Title, PageShell.Build("node", node.Title, view.BaseUrl, options, body.ToString(), json), view.BaseUrl);
    }

    private static void Line(StringBuilder body, string label, string safeHtml) =>
        body.Append("<div>").Append(PageShell.Encode(RenderingText.Get(label))).Append(": ").Append(safeHtml).Append("</div>");

    private static void Error(StringBuilder body, string safeHtml) =>
        body.Append("<div id=\"errors\">").Append(safeHtml).Append("</div>");

    /// <summary>Login problems of a remote account (liferea's node source boxes; login states 0 none, 1 in progress, 3 and 4 failed).</summary>
    private static void AppendNodeSource(StringBuilder body, NodeSourceFacts? source)
    {
        if (source is null)
        {
            return;
        }

        if (source.Type == "fl_dummy")
        {
            Error(body, "<p>" + PageShell.Encode(RenderingText.Get("UnknownAccountType", source.StoredType ?? source.Type)) + "</p>");
        }

        string title = source.Title;
        switch (source.LoginState)
        {
            case 3:
            case 4:
                Error(body, "<p>" + PageShell.Encode(RenderingText.Get("LoginFailed", title)) + "</p><p>" + PageShell.Encode(RenderingText.Get("CheckCredentials")) + "</p>");
                break;
            case 1:
                Error(body, PageShell.Encode(RenderingText.Get("LoginInProgress", title)));
                break;
            case 0:
                Error(body, PageShell.Encode(RenderingText.Get("LoginNotStarted", title)));
                break;
        }
    }

    /// <summary>The fetch error checklist (authentication, download, discovery, parsing) and its details.</summary>
    private static void AppendFetchError(StringBuilder body, Subscription subscription)
    {
        int error = (int)subscription.Error;
        body.Append("<div id=\"errors\">").Append(PageShell.Encode(RenderingText.Get("FetchProblem"))).Append("<ul>");
        Step(body, error, 1, "StepAuthentication");
        Step(body, error, 2, "StepDownload");
        Step(body, error, 4, "StepDiscovery");
        Step(body, error, 8, "StepParsing");
        body.Append("</ul><span class=\"details\"><b>").Append(PageShell.Encode(RenderingText.Get("Details"))).Append("</b>");
        switch (error)
        {
            case 1:
                Paragraph(body, RenderingText.Get("AuthFailedDetail"));
                break;
            case 2:
                if (subscription.HttpError is string httpError)
                {
                    string code = subscription.HttpErrorCode > 99 ? "HTTP " + subscription.HttpErrorCode + " " : string.Empty;
                    Paragraph(body, code + httpError);
                }

                if (subscription.UpdateError is string updateError)
                {
                    body.Append("<p>").Append(PageShell.Encode(RenderingText.Get("DownloadErrorDetail"))).Append("<pre class=\"errorOutput\">").Append(PageShell.Encode(updateError)).Append("</pre></p>");
                }

                if (subscription.FilterError is string filterError)
                {
                    body.Append("<p>").Append(PageShell.Encode(RenderingText.Get("FilterErrorDetail"))).Append("<pre class=\"errorOutput\">").Append(PageShell.Encode(filterError)).Append("</pre></p>");
                }

                break;
            case 4:
                Paragraph(body, RenderingText.Get("DiscoveryErrorDetail"));
                break;
            case 8:
                Paragraph(body, RenderingText.Get("ParseErrorDetail"));
                body.Append("<pre class=\"errorOutput\">").Append(PageShell.Encode(string.Join("\n", subscription.ParseErrors))).Append("</pre>");
                Paragraph(body, RenderingText.Get("ContactWebmaster"));
                break;
        }

        body.Append("</span></div>");
    }

    /// <summary>One checklist line: ⛔ for the failed step, ✅ for steps before it, ⬜ for steps after it.</summary>
    private static void Step(StringBuilder body, int error, int step, string label)
    {
        string mark = error == step ? "⛔" : error > step ? "✅" : "⬜";
        body.Append("<li>").Append(mark).Append(' ').Append(PageShell.Encode(RenderingText.Get(label))).Append("</li>");
    }

    private static void Paragraph(StringBuilder body, string text) =>
        body.Append("<p>").Append(PageShell.Encode(text)).Append("</p>");

    private static void AppendBlogroll(StringBuilder body, Blogroll blogroll, string? opmlUrl)
    {
        body.Append("<h2>").Append(PageShell.Encode(RenderingText.Get("Blogroll"))).Append("</h2><p>").Append(PageShell.Encode(blogroll.Title));
        if (PageShell.IsLinkable(opmlUrl))
        {
            body.Append(" (<a href=\"").Append(PageShell.Encode(opmlUrl)).Append("\">OPML</a>)");
        }

        body.Append("</p><ul class=\"blogroll\">");
        foreach (BlogrollEntry entry in blogroll.Entries)
        {
            AppendEntry(body, entry);
        }

        body.Append("</ul>");
        if (blogroll.LastUpdated is string lastUpdated)
        {
            body.Append(PageShell.Encode(RenderingText.Get("LastUpdated", lastUpdated)));
        }
    }

    private static void AppendEntry(StringBuilder body, BlogrollEntry entry)
    {
        body.Append("<li>");
        body.Append(PageShell.IsLinkable(entry.HtmlUrl) ? "<a href=\"" + PageShell.Encode(entry.HtmlUrl) + "\">" + PageShell.Encode(entry.Title) + "</a>" : PageShell.Encode(entry.Title));
        if (entry.Type == "rss" && PageShell.IsLinkable(entry.XmlUrl))
        {
            body.Append(" (<a href=\"").Append(PageShell.Encode(entry.XmlUrl)).Append("\">").Append(PageShell.Encode(RenderingText.Get("Feed"))).Append("</a>)");
        }

        body.Append(" <span class=\"meta categories\">");
        foreach (string category in entry.Categories)
        {
            body.Append("<span class=\"category\">").Append(PageShell.Encode(category)).Append("</span>");
        }

        body.Append("</span>");
        if (entry.Children.Count > 0)
        {
            body.Append("<ul>");
            foreach (BlogrollEntry child in entry.Children)
            {
                AppendEntry(body, child);
            }

            body.Append("</ul>");
        }

        body.Append("</li>");
    }
}

/// <summary>An entry of a blogroll (an OPML outline).</summary>
/// <param name="Title">The title (title, else text, else description).</param>
/// <param name="Type">The outline type.</param>
/// <param name="XmlUrl">The feed address.</param>
/// <param name="HtmlUrl">The website.</param>
/// <param name="Categories">The categories.</param>
/// <param name="Children">Nested entries.</param>
public sealed record BlogrollEntry(string Title, string? Type, string? XmlUrl, string? HtmlUrl, IReadOnlyList<string> Categories, IReadOnlyList<BlogrollEntry> Children);

/// <summary>A feed's blogroll (liferea's parse_opml in htmlview.js), read with Crea's safe XML parser.</summary>
/// <param name="Title">The OPML title.</param>
/// <param name="LastUpdated">The OPML <c>dateModified</c>.</param>
/// <param name="Entries">The top-level entries.</param>
public sealed record Blogroll(string? Title, string? LastUpdated, IReadOnlyList<BlogrollEntry> Entries)
{
    /// <summary>Reads a blogroll.</summary>
    /// <param name="opml">The OPML text.</param>
    /// <returns>The blogroll, or null for a document that is not XML.</returns>
    public static Blogroll? Parse(string opml)
    {
        ArgumentNullException.ThrowIfNull(opml);
        XElement? root = XmlDocumentParser.Parse(opml, null)?.Root;
        if (root is null)
        {
            return null;
        }

        XElement? head = Child(root, "head");
        XElement body = Child(root, "body") ?? root;
        return new Blogroll(Child(head, "title")?.Value, Child(head, "dateModified")?.Value, [.. Outlines(body)]);
    }

    private static IEnumerable<BlogrollEntry> Outlines(XElement parent) =>
        parent.Elements().Where(static element => element.Name.LocalName == "outline").Select(static outline => new BlogrollEntry(
            (string?)outline.Attribute("title") is { Length: > 0 } title ? title
                : (string?)outline.Attribute("text") is { Length: > 0 } text ? text
                : (string?)outline.Attribute("description") ?? string.Empty,
            (string?)outline.Attribute("type"),
            (string?)outline.Attribute("xmlUrl"),
            (string?)outline.Attribute("htmlUrl"),
            ((string?)outline.Attribute("category") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            [.. Outlines(outline)]));

    private static XElement? Child(XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(element => element.Name.LocalName == name);
}
