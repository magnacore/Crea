using System.Collections;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Xml.XPath;
using Crea.Core.Markup;
using Crea.Core.Text;

namespace Crea.Parsing;

/// <summary>
/// Finds feed and blogroll links in HTML pages (liferea's html.c). Proper parsing comes first; for
/// pages too broken for that, liferea's tag-soup scanning is used as a fallback.
/// </summary>
public static partial class FeedDiscovery
{
    private const string AlternateFeedLinks =
        "/html/head/link[@rel='alternate'][@type='application/atom+xml' or @type='application/rss+xml' or @type='application/rdf+xml' or @type='text/xml']";

    private static readonly string[] FeedTypeMarkers = ["text/xml", "rss+xml", "rdf+xml", "atom+xml"];

    /// <summary>
    /// liferea's favicon XPath expressions in preference order (html.c): icons with guaranteed
    /// large sizes first, then probably large ones, the plain favicon last. The second value says
    /// whether the URL is in "content" (meta) rather than "href" (link).
    /// </summary>
    private static readonly (string XPath, bool FromContent)[] FaviconQueries =
    [
        ("/html/head/link[@rel='icon' or @rel='shortcut icon'][@sizes='192x192' or @sizes='144x144' or @sizes='128x128']", false),
        ("/html/head/link[@rel='apple-touch-icon' or @rel='apple-touch-icon-precomposed'][@sizes='180x180' or @sizes='152x152' or @sizes='144x144' or @sizes='120x120']", false),
        ("/html/head/meta[@name='msapplication-TileImage']", true),
        ("/html/head/link[@rel='mask-icon']", false),
        ("/html/head/link[@rel='apple-touch-icon' or @rel='apple-touch-icon-precomposed'][not(@sizes)]", false),
        ("/html/head/link[@rel='icon' or @rel='shortcut icon'][@sizes]", false),
        ("/html/head/link[@rel='apple-touch-icon' or @rel='apple-touch-icon-precomposed'][@sizes]", false),
        ("/html/head/link[@rel='icon' or @rel='shortcut icon' or @rel='SHORTCUT ICON'][not(@sizes)]", false),
    ];

    /// <summary>
    /// The feed links a page announces, made absolute against its &lt;base&gt; or
    /// <paramref name="defaultBaseUrl"/>. Only http(s) and root-relative results are kept, so a
    /// page can never announce a '|' command (or another scheme) as its feed.
    /// </summary>
    /// <param name="html">The page.</param>
    /// <param name="defaultBaseUrl">The page's own URL.</param>
    /// <returns>The links in page order, without duplicates.</returns>
    public static IReadOnlyList<string> FindFeedLinks(string html, string? defaultBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(html);
        XDocument document = HtmlDocumentParser.Parse(html);
        string? baseUrl = document.XPathSelectElement("/html/head/base")?.Attribute("href")?.Value
            ?? FindTagHrefDirty(html, "base")
            ?? defaultBaseUrl;

        List<string> links = [];
        foreach (XAttribute href in ((IEnumerable)document.XPathEvaluate(AlternateFeedLinks)).OfType<XElement>().Select(static e => e.Attribute("href")).OfType<XAttribute>())
        {
            if (!links.Contains(href.Value, StringComparer.Ordinal))
            {
                links.Add(href.Value);
            }
        }

        if (links.Count == 0 && FindAlternateLinkDirty(html) is string dirty)
        {
            links.Add(dirty);
        }

        List<string> valid = [];
        foreach (string link in links)
        {
            string absolute = UriText.BuildUrl(link, baseUrl);
            if (absolute.StartsWith('h') || absolute.StartsWith('/'))
            {
                valid.Add(absolute);
            }
        }

        return valid;
    }

    /// <summary>
    /// The icons a page declares, best first (liferea's html_discover_favicon), made absolute against
    /// its &lt;base&gt; or <paramref name="defaultBaseUrl"/>. Duplicates are dropped.
    /// </summary>
    /// <param name="html">The page.</param>
    /// <param name="defaultBaseUrl">The page's own URL.</param>
    /// <returns>The icon URLs.</returns>
    public static IReadOnlyList<string> FindFavicons(string html, string? defaultBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(html);
        XDocument document = HtmlDocumentParser.Parse(html);
        string? baseUrl = document.XPathSelectElement("/html/head/base")?.Attribute("href")?.Value
            ?? FindTagHrefDirty(html, "base")
            ?? defaultBaseUrl;

        List<string> icons = [];
        foreach ((string xpath, bool fromContent) in FaviconQueries)
        {
            foreach (XElement element in ((IEnumerable)document.XPathEvaluate(xpath)).OfType<XElement>())
            {
                if (element.Attribute(fromContent ? "content" : "href")?.Value is string value)
                {
                    string absolute = UriText.BuildUrl(value, baseUrl);
                    if (!icons.Contains(absolute, StringComparer.Ordinal))
                    {
                        icons.Add(absolute);
                    }
                }
            }
        }

        return icons;
    }

    /// <summary>The page's blogroll OPML link (<c>&lt;link rel="blogroll" href=...&gt;</c>), made absolute.</summary>
    /// <param name="html">The page.</param>
    /// <param name="defaultBaseUrl">The page's own URL.</param>
    /// <returns>The blogroll URL, or null.</returns>
    public static string? FindBlogroll(string html, string? defaultBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(html);
        Match match = BlogrollPattern().Match(html);
        return match.Success ? UriText.BuildUrl(match.Groups[1].Value, defaultBaseUrl) : null;
    }

    /// <summary>Tag-soup search for the href of the first &lt;tagName ...&gt; (liferea's search_tag_link_dirty).</summary>
    private static string? FindTagHrefDirty(string html, string tagName)
    {
        int start = html.IndexOf("<" + tagName, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return null;
        }

        int end = html.IndexOf('>', start);
        if (end < 0)
        {
            return null;
        }

        string? href = GetHrefDirty(html[start..end]);
        return href is null ? null : Xhtml.Unhtmlize(href);
    }

    /// <summary>Tag-soup search for the first feed &lt;link&gt; (liferea's search_links_dirty).</summary>
    private static string? FindAlternateLinkDirty(string html)
    {
        int position = 0;
        while (true)
        {
            int start = html.IndexOf("<link", position, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                return null;
            }

            int end = html.IndexOf('>', start);
            if (end < 0)
            {
                return null;
            }

            string tag = html[start..end];
            if (tag.Contains("alternate", StringComparison.OrdinalIgnoreCase)
                && FeedTypeMarkers.Any(marker => tag.Contains(marker, StringComparison.OrdinalIgnoreCase))
                && GetHrefDirty(tag) is string href)
            {
                return Xhtml.Unhtmlize(href);
            }

            position = end;
        }
    }

    /// <summary>
    /// Reads a quoted href value from a raw tag (liferea's html_get_attrib): finds "href" in any
    /// case, expects "=" and optional spaces, then a single- or double-quoted value.
    /// </summary>
    private static string? GetHrefDirty(string tag)
    {
        int at = tag.IndexOf("href", StringComparison.OrdinalIgnoreCase);
        if (at < 0 || at + 5 > tag.Length)
        {
            return null;
        }

        int cursor = at + 5; // past "href="
        while (cursor < tag.Length && tag[cursor] is not ('"' or '\''))
        {
            if (!char.IsWhiteSpace(tag[cursor]))
            {
                return null;
            }

            cursor++;
        }

        if (cursor >= tag.Length)
        {
            return null;
        }

        char quote = tag[cursor];
        int close = tag.IndexOf(quote, cursor + 1);
        return close < 0 ? tag[(cursor + 1)..] : tag[(cursor + 1)..close];
    }

    [GeneratedRegex("<link[^>]+rel=['\"]blogroll['\"][^>]+href=['\"]([^\"']+)['\"]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex BlogrollPattern();
}
