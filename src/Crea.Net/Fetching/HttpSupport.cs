using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Reflection;

namespace Crea.Net.Fetching;

/// <summary>
/// Hosts that answered HTTP 429, and until when Crea leaves them alone (liferea's http429 table).
/// liferea keyed the table with an integer comparison on the host string, so it compared only the
/// first four bytes ("www.a.com" blocked "www.b.org"); hosts are compared by name here. Thread-safe.
/// </summary>
/// <param name="time">The clock.</param>
public sealed class HostCooldowns(TimeProvider time)
{
    /// <summary>How long to wait when the server gives no usable Retry-After (liferea's 5 minutes).</summary>
    public const int DefaultRetryAfterSeconds = 5 * 60;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _until = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>
    /// Reads a Retry-After header the way liferea does: a positive number of seconds, otherwise
    /// <see cref="DefaultRetryAfterSeconds"/> (HTTP dates are not supported, as in liferea).
    /// </summary>
    /// <param name="header">The header value, or null.</param>
    /// <returns>The seconds to wait.</returns>
    public static int ParseRetryAfter(string? header) =>
        int.TryParse(header, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds) && seconds > 0 ? seconds : DefaultRetryAfterSeconds;

    /// <summary>Records that <paramref name="host"/> asked to be left alone.</summary>
    /// <param name="host">The host name.</param>
    /// <param name="retryAfterHeader">The Retry-After header, or null.</param>
    public void Block(string host, string? retryAfterHeader) =>
        _until[host] = _time.GetUtcNow().AddSeconds(ParseRetryAfter(retryAfterHeader));

    /// <summary>How long <paramref name="host"/> is still blocked.</summary>
    /// <param name="host">The host name.</param>
    /// <returns>The remaining time, or null when requests may be made.</returns>
    public TimeSpan? Remaining(string host)
    {
        if (_until.TryGetValue(host, out DateTimeOffset until))
        {
            TimeSpan left = until - _time.GetUtcNow();
            if (left > TimeSpan.Zero)
            {
                return left;
            }

            _until.TryRemove(host, out _);
        }

        return null;
    }
}

/// <summary>
/// Liferea's session cookie file (<c>session_cookies.txt</c> in the configuration folder): cookies in
/// the Netscape/curl format that users place there for feeds behind a login. Read once, never
/// written (liferea opened it read-only); cookies servers set are not kept.
/// </summary>
public static class CookieFile
{
    private const string HttpOnlyPrefix = "#HttpOnly_";

    /// <summary>Reads a cookie file; a missing file gives an empty container. Malformed lines are skipped.</summary>
    /// <param name="path">The cookie file.</param>
    /// <returns>The cookies.</returns>
    public static CookieContainer Load(string path)
    {
        CookieContainer cookies = new();
        if (!File.Exists(path))
        {
            return cookies;
        }

        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.StartsWith(HttpOnlyPrefix, StringComparison.Ordinal) ? rawLine[HttpOnlyPrefix.Length..] : rawLine;
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            // domain, include subdomains, path, secure, expiry (unix seconds), name, value
            string[] fields = line.Split('\t');
            if (fields.Length < 7)
            {
                continue;
            }

            try
            {
                string domain = fields[0].TrimStart('.');
                bool includeSubdomains = fields[1].Equals("TRUE", StringComparison.OrdinalIgnoreCase);
                bool secure = fields[3].Equals("TRUE", StringComparison.OrdinalIgnoreCase);

                // A domain cookie also goes to subdomains; a host-only cookie is added for its host alone.
                Cookie cookie = includeSubdomains
                    ? new(fields[5], fields[6], fields[2], "." + domain) { Secure = secure }
                    : new(fields[5], fields[6], fields[2]) { Secure = secure };
                if (long.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out long expiry) && expiry > 0)
                {
                    cookie.Expires = DateTimeOffset.FromUnixTimeSeconds(expiry).UtcDateTime;
                }

                if (includeSubdomains)
                {
                    cookies.Add(cookie);
                }
                else
                {
                    cookies.Add(new Uri("https://" + domain + "/"), cookie); // the scheme only names the host
                }
            }
            catch (CookieException)
            {
                // a malformed cookie is skipped, as libsoup skipped it
            }
        }

        return cookies;
    }
}

/// <summary>The User-Agent Crea sends (liferea's network_get_user_agent, with Crea's name and homepage).</summary>
public static class UserAgent
{
    /// <summary>Crea's homepage, sent in the user agent.</summary>
    public const string Homepage = "https://github.com/magnacore/Crea";

    /// <summary>
    /// The user agent: <c>CREA_UA</c> if set; with <c>CREA_UA_ANONYMOUS</c> set, one with a random
    /// version; otherwise liferea's mobile-style agent with Crea's version (sites then serve light pages).
    /// </summary>
    /// <param name="environment">Reads an environment variable.</param>
    /// <returns>The user agent.</returns>
    public static string Create(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (environment("CREA_UA") is { Length: > 0 } custom)
        {
            return custom;
        }

        if (environment("CREA_UA_ANONYMOUS") is not null)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Crea/{Random.Shared.NextDouble():0.00}.0 (Android; Mobile; {Homepage}) AppleWebKit (KHTML, like Gecko)");
        }

        string version = typeof(UserAgent).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
        return $"Crea/{version} (Android 14; Mobile; {Homepage}) AppleWebKit (KHTML, like Gecko)";
    }
}
