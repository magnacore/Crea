using Ganss.Xss;

namespace Crea.Rendering;

/// <summary>
/// Makes feed HTML safe to show (liferea ran DOMPurify over the item content). Scripts, event
/// handlers, forms and their fields, frames, objects and unknown elements go; web, gopher and mail links stay;
/// images may also be inline data. Media elements and a drawing subset of SVG are kept. Relative
/// addresses are made absolute against the feed's base URL. Thread-safe.
/// </summary>
public static class ContentSanitizer
{
    private static readonly string[] MediaTags = ["audio", "video", "source", "track", "picture", "figure", "figcaption", "time", "mark", "details", "summary"];

    private static readonly string[] SvgTags =
        ["svg", "g", "path", "circle", "ellipse", "rect", "line", "polyline", "polygon", "text", "tspan", "title", "desc", "defs", "lineargradient", "radialgradient", "stop"];

    private static readonly string[] ExtraAttributes =
    [
        "controls", "preload", "poster", "loop", "muted", "srcset", "sizes", "datetime", "open",
        "viewbox", "d", "fill", "fill-rule", "clip-rule", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin", "opacity", "fill-opacity", "stroke-opacity",
        "transform", "x", "y", "x1", "y1", "x2", "y2", "cx", "cy", "r", "rx", "ry", "points", "offset", "stop-color", "stop-opacity", "gradientunits", "preserveaspectratio", "xmlns",
    ];

    private static readonly HtmlSanitizer Sanitizer = Create();

    /// <summary>Sanitizes a fragment.</summary>
    /// <param name="html">The feed HTML.</param>
    /// <param name="baseUrl">The base for relative addresses, or null.</param>
    /// <returns>Safe HTML.</returns>
    public static string Sanitize(string? html, string? baseUrl)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        lock (Sanitizer)
        {
            return Sanitizer.Sanitize(html, baseUrl is not null && Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" ? baseUrl : string.Empty);
        }
    }

    private static HtmlSanitizer Create()
    {
        HtmlSanitizer sanitizer = new();
        foreach (string tag in MediaTags.Concat(SvgTags))
        {
            sanitizer.AllowedTags.Add(tag);
        }

        foreach (string attribute in ExtraAttributes)
        {
            sanitizer.AllowedAttributes.Add(attribute);
        }

        // Feeds have no use for forms; a fake login form is a phishing tool (DOMPurify kept them).
        foreach (string tag in (string[])["form", "input", "button", "textarea", "select", "option", "optgroup", "fieldset", "legend", "label"])
        {
            sanitizer.AllowedTags.Remove(tag);
        }

        sanitizer.AllowedSchemes.Add("gopher");
        sanitizer.AllowedSchemes.Add("mailto");
        sanitizer.UriAttributes.Add("poster");
        sanitizer.FilterUrl += (_, e) =>
        {
            // Inline images (data:image/...) are fine; other data URLs could carry documents.
            if (e.OriginalUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) && e.Tag?.TagName is "IMG" or "SOURCE")
            {
                e.SanitizedUrl = e.OriginalUrl;
            }
        };
        return sanitizer;
    }
}
