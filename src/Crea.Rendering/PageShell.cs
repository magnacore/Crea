using System.Net;
using System.Text;

namespace Crea.Rendering;

/// <summary>
/// The document around every rendered page (liferea's template head): character set, content
/// security policy, theme, base URL, Crea's and the user's stylesheet, the page data for user
/// scripts, the user's script and Crea's.
/// </summary>
internal static class PageShell
{
    /// <summary>
    /// What a page may load (liferea: <c>default-src 'self'</c>, inline and eval scripts, images and
    /// media from anywhere, no objects). Crea renders in C#, so only its own scripts run: nothing
    /// inline, nothing from the web.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'none'; script-src crea:; style-src crea: 'unsafe-inline'; img-src * data: gopher: crea:; media-src * data: gopher:; font-src * data:; base-uri *; form-action 'none'";

    /// <summary>Builds the document.</summary>
    /// <param name="kind">The page kind (body <c>data-kind</c>).</param>
    /// <param name="title">The document title.</param>
    /// <param name="baseUrl">The base for relative links (http or https only), or null.</param>
    /// <param name="options">Theme and direction.</param>
    /// <param name="body">The body HTML, already safe.</param>
    /// <param name="dataJson">The page data, or null.</param>
    /// <returns>The document.</returns>
    public static string Build(string kind, string title, string? baseUrl, PageOptions options, string body, string? dataJson)
    {
        string theme = options.Theme == PageTheme.Dark ? "dark" : "light";
        StringBuilder html = new();
        html.Append("<!DOCTYPE html>\n<html data-theme=\"").Append(theme).Append("\">\n<head>\n")
            .Append("<meta charset=\"utf-8\">\n")
            .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"").Append(ContentSecurityPolicy).Append("\">\n")
            .Append("<meta name=\"color-scheme\" content=\"").Append(theme).Append("\">\n")
            .Append("<title>").Append(Encode(title)).Append("</title>\n");
        if (IsWebUrl(baseUrl))
        {
            // liferea skipped this for the literal "(null)" only (UI bug 17).
            html.Append("<base href=\"").Append(Encode(baseUrl!)).Append("\">\n");
        }

        html.Append("<link rel=\"stylesheet\" href=\"").Append(RenderingAssets.BaseUrl).Append("css/crea.css\">\n")
            .Append("<link rel=\"stylesheet\" href=\"").Append(RenderingAssets.BaseUrl).Append("user/user.css\">\n")
            .Append("</head>\n<body data-kind=\"").Append(kind).Append("\">\n")
            .Append(body).Append('\n');
        if (dataJson is not null)
        {
            html.Append("<script type=\"application/json\" id=\"crea-data\">").Append(dataJson).Append("</script>\n");
        }

        html.Append("<script src=\"").Append(RenderingAssets.BaseUrl).Append("user/user.js\"></script>\n")
            .Append("<script src=\"").Append(RenderingAssets.BaseUrl).Append("js/crea.js\"></script>\n")
            .Append("</body>\n</html>\n");
        return html.ToString();
    }

    /// <summary>Encodes text for an element or attribute.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The encoded text.</returns>
    public static string Encode(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    /// <summary>Whether a URL is an absolute http(s) address.</summary>
    /// <param name="url">The URL.</param>
    /// <returns>True for http and https.</returns>
    public static bool IsWebUrl(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https";

    /// <summary>Whether a URL may be put into a link or a media element: http, https or gopher.</summary>
    /// <param name="url">The URL.</param>
    /// <returns>True when it may.</returns>
    public static bool IsLinkable(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" or "gopher";
}
