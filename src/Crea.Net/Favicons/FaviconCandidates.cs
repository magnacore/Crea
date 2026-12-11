using Crea.Core.Model;

namespace Crea.Net.Favicons;

/// <summary>Where to look for a subscription's favicon (liferea's favicon_get_urls).</summary>
public static class FaviconCandidates
{
    /// <summary>
    /// The URLs to try, in order, without duplicates and without a trailing slash:
    /// <list type="number">
    /// <item>the icon the feed declared (metadata <c>icon</c>);</item>
    /// <item>the homepage, whose HTML may name icons;</item>
    /// <item>the source's directory;</item>
    /// <item><c>favicon.ico</c> at the homepage's host;</item>
    /// <item><c>favicon.ico</c> in the source's directory;</item>
    /// <item><c>favicon.ico</c> at the source's host.</item>
    /// </list>
    /// Commands give no source candidates.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="htmlUrl">The node's base URL (its homepage), or null.</param>
    /// <returns>The candidate URLs.</returns>
    public static IReadOnlyList<string> GetUrls(Subscription subscription, string? htmlUrl)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        List<string> urls = [];
        string source = subscription.Source ?? string.Empty;
        bool isCommand = source.StartsWith('|');

        // 1. The feed's own icon.
        if (subscription.Metadata.Get("icon") is string icon)
        {
            Append(urls, icon.Trim());
        }

        // 2. The homepage.
        if (htmlUrl is not null && htmlUrl.Contains("://", StringComparison.Ordinal))
        {
            Append(urls, htmlUrl.Trim());
        }

        // 3. The source's directory.
        if (!isCommand)
        {
            string trimmed = source.Trim();
            if (trimmed.EndsWith('/'))
            {
                trimmed = trimmed[..^1];
            }

            int lastSlash = trimmed.LastIndexOf('/');
            if (lastSlash >= 0)
            {
                Append(urls, trimmed[..lastSlash]);
            }
        }

        // 4. favicon.ico at the homepage's host.
        if (htmlUrl is not null && CountSlashes(htmlUrl) > 2 && HostPrefix(htmlUrl.Trim()) is string htmlHost)
        {
            Append(urls, htmlHost + "/favicon.ico");
        }

        if (!isCommand && CountSlashes(source) > 2)
        {
            // 5. favicon.ico in the source's directory.
            string trimmed = source.Trim();
            int lastSlash = trimmed.LastIndexOf('/');
            if (lastSlash >= 0)
            {
                Append(urls, trimmed[..lastSlash] + "/favicon.ico");
            }

            // 6. favicon.ico at the source's host.
            if (HostPrefix(trimmed) is string sourceHost)
            {
                Append(urls, sourceHost + "/favicon.ico");
            }
        }

        return urls;
    }

    /// <summary>The URL up to the first '/' after "://", or null.</summary>
    private static string? HostPrefix(string url)
    {
        int scheme = url.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0)
        {
            return null;
        }

        int path = url.IndexOf('/', scheme + 3);
        return path >= 0 ? url[..path] : null;
    }

    private static int CountSlashes(string text) => text.Count(static c => c == '/');

    private static void Append(List<string> urls, string url)
    {
        if (url.EndsWith('/'))
        {
            url = url[..^1];
        }

        if (!urls.Contains(url, StringComparer.Ordinal))
        {
            urls.Add(url);
        }
    }
}
