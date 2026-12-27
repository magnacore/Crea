using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Crea.Net.Resources;

namespace Crea.Net.Fetching;

/// <summary>
/// Downloads http(s) sources (liferea's net.c over libsoup): conditional requests, liferea's
/// request headers, redirects with permanent-move detection, Basic authentication on challenge,
/// rate-limit cooldowns and Cache-Control hints. Thread-safe; one instance serves all requests.
/// </summary>
public sealed class HttpFetcher : IDisposable
{
    /// <summary>The Accept header liferea sends (content negotiation favouring Atom).</summary>
    public const string AcceptHeader = "application/atom+xml,application/xml;q=0.9,text/xml;q=0.8,*/*;q=0.7";

    /// <summary>The most redirects followed (libsoup's limit).</summary>
    public const int MaxRedirects = 20;

    /// <summary>The largest download accepted.</summary>
    public const int MaxResponseBytes = 50 * 1024 * 1024;

    /// <summary>
    /// Connections to one server. HTTP/2 servers take many downloads over each connection; an
    /// HTTP/1.1 server hosting many feeds gets at most this many at once, as a browser would.
    /// </summary>
    public const int MaxConnectionsPerServer = 6;

    private readonly HttpClient _proxied;
    private readonly HttpClient _direct;
    private readonly NetworkPreferences _preferences;
    private readonly HostCooldowns _cooldowns;
    private readonly CookieContainer _sessionCookies;
    private readonly string _userAgent;

    /// <summary>Creates a fetcher over the given handlers (tests pass scripted handlers).</summary>
    /// <param name="proxied">Handler for requests through the system proxy.</param>
    /// <param name="direct">Handler for requests that bypass the proxy.</param>
    /// <param name="preferences">DNT, Do-Not-Sell and proxy mode.</param>
    /// <param name="cooldowns">Hosts currently rate-limiting.</param>
    /// <param name="sessionCookies">Cookies sent when a feed has none of its own.</param>
    /// <param name="userAgent">The User-Agent header.</param>
    public HttpFetcher(HttpMessageHandler proxied, HttpMessageHandler direct, NetworkPreferences preferences, HostCooldowns cooldowns, CookieContainer sessionCookies, string userAgent)
    {
        ArgumentNullException.ThrowIfNull(proxied);
        ArgumentNullException.ThrowIfNull(direct);
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        _cooldowns = cooldowns ?? throw new ArgumentNullException(nameof(cooldowns));
        _sessionCookies = sessionCookies ?? throw new ArgumentNullException(nameof(sessionCookies));
        _userAgent = userAgent ?? throw new ArgumentNullException(nameof(userAgent));
        _proxied = new HttpClient(proxied) { Timeout = TimeSpan.FromSeconds(120), MaxResponseContentBufferSize = MaxResponseBytes };
        _direct = new HttpClient(direct) { Timeout = TimeSpan.FromSeconds(120), MaxResponseContentBufferSize = MaxResponseBytes };
    }

    /// <summary>Creates a fetcher with real network handlers (liferea's two libsoup sessions).</summary>
    /// <param name="preferences">DNT, Do-Not-Sell and proxy mode.</param>
    /// <param name="cooldowns">Hosts currently rate-limiting.</param>
    /// <param name="sessionCookies">Cookies sent when a feed has none of its own.</param>
    /// <param name="userAgent">The User-Agent header.</param>
    /// <returns>The fetcher.</returns>
    public static HttpFetcher CreateDefault(NetworkPreferences preferences, HostCooldowns cooldowns, CookieContainer sessionCookies, string userAgent) =>
        new(CreateHandler(useProxy: true), CreateHandler(useProxy: false), preferences, cooldowns, sessionCookies, userAgent);

    /// <inheritdoc />
    public void Dispose()
    {
        _proxied.Dispose();
        _direct.Dispose();
    }

    /// <summary>Fetches an http(s) source.</summary>
    /// <param name="request">What to fetch.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>The result; failures are reported in it, never thrown.</returns>
    public async Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Uri.TryCreate(request.Source, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https"))
        {
            return new UpdateResult { Source = request.Source, UpdateError = NetText.Get("InvalidSourceUri") };
        }

        if (_cooldowns.Remaining(uri.Host) is TimeSpan left)
        {
            int minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
            return new UpdateResult { Source = request.Source, HttpStatus = 429, UpdateError = NetText.Get("RateLimited", uri.Host, minutes) };
        }

        // Credentials come from the options or, failing that, from the URL's user info.
        (string? user, string? password) = Credentials(request, uri);
        Uri current = StripUserInfo(uri);
        Uri originalHost = current;
        HttpMethod method = new(request.Method);
        string? permanent = null;
        bool permanentSoFar = true;
        bool authenticated = false;
        HttpClient client = request.DontUseProxy || _preferences.ProxyMode == ProxyMode.None ? _direct : _proxied;

        try
        {
            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                bool sameHost = string.Equals(current.Host, originalHost.Host, StringComparison.OrdinalIgnoreCase);
                using HttpRequestMessage message = BuildMessage(request, method, current, sameHost, authenticated ? (user, password) : (null, null));
                using HttpResponseMessage response = await client.SendAsync(message, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
                int status = (int)response.StatusCode;

                if (status == 401 && !authenticated && user is not null && sameHost && request.AuthValue is null && OffersBasic(response))
                {
                    authenticated = true;
                    hop--;
                    continue;
                }

                if (status is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is Uri location)
                {
                    Uri next = location.IsAbsoluteUri ? location : new Uri(current, location);
                    if (status is 301 or 308 && permanentSoFar)
                    {
                        permanent = next.AbsoluteUri;
                    }
                    else
                    {
                        permanentSoFar = false;
                    }

                    if (status == 303)
                    {
                        method = HttpMethod.Get;
                    }

                    current = next;
                    continue;
                }

                return await ReadResultAsync(request, current, permanent, response, cancellationToken).ConfigureAwait(false);
            }

            return new UpdateResult { Source = current.AbsoluteUri, UpdateError = NetText.Get("TooManyRedirects") };
        }
        catch (HttpRequestException exception)
        {
            return new UpdateResult { Source = current.AbsoluteUri, UpdateError = exception.Message };
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateResult { Source = current.AbsoluteUri, HttpStatus = 408, UpdateError = HttpStatusText.Describe(408) };
        }
        catch (InvalidOperationException exception)
        {
            // e.g. a response larger than MaxResponseContentBufferSize
            return new UpdateResult { Source = current.AbsoluteUri, UpdateError = exception.Message.Contains("buffer", StringComparison.OrdinalIgnoreCase) ? NetText.Get("ResponseTooLarge", MaxResponseBytes / 1024 / 1024) : exception.Message };
        }
    }

    /// <summary>The real network handler (liferea's libsoup session: 30 s idle timeout).</summary>
    /// <param name="useProxy">Whether requests go through the system proxy.</param>
    /// <returns>The handler.</returns>
    internal static SocketsHttpHandler CreateHandler(bool useProxy) => new()
    {
        UseProxy = useProxy,
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        ConnectTimeout = TimeSpan.FromSeconds(30),
        MaxConnectionsPerServer = MaxConnectionsPerServer,
        // A server's stream limit (often 100) is no ceiling: another connection opens beside the first.
        EnableMultipleHttp2Connections = true,
    };

    private static (string? User, string? Password) Credentials(UpdateRequest request, Uri uri)
    {
        if (request.Username is not null)
        {
            return (request.Username, request.Password ?? string.Empty);
        }

        if (uri.UserInfo.Length > 0)
        {
            string[] parts = uri.UserInfo.Split(':', 2);
            return (Uri.UnescapeDataString(parts[0]), parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty);
        }

        return (null, null);
    }

    private static Uri StripUserInfo(Uri uri) =>
        uri.UserInfo.Length == 0 ? uri : new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty }.Uri;

    private static bool OffersBasic(HttpResponseMessage response) =>
        response.Headers.WwwAuthenticate.Any(static challenge => challenge.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase));

    private HttpRequestMessage BuildMessage(UpdateRequest request, HttpMethod method, Uri uri, bool sameHost, (string? User, string? Password) basic)
    {
        // HTTP/2 where the server offers it (over TLS), so many feeds from one host (YouTube's)
        // share one connection as they did in liferea's libsoup; HTTP/1.1 otherwise.
        HttpRequestMessage message = new(method, uri) { Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
        HttpRequestHeaders headers = message.Headers;
        headers.TryAddWithoutValidation("User-Agent", _userAgent);
        if (request.LastModified is not null)
        {
            headers.TryAddWithoutValidation("If-Modified-Since", request.LastModified);
        }

        if (request.ETag is not null)
        {
            headers.TryAddWithoutValidation("If-None-Match", request.ETag);
        }

        if (request.LastModified is not null || request.ETag is not null)
        {
            headers.TryAddWithoutValidation("A-IM", "feed");
        }

        headers.TryAddWithoutValidation("Accept", AcceptHeader);

        // Credentials and cookies never follow a redirect to another host.
        if (sameHost && request.AuthValue is not null)
        {
            headers.TryAddWithoutValidation("Authorization", request.AuthValue);
        }
        else if (sameHost && basic.User is not null)
        {
            headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(basic.User + ":" + basic.Password)));
        }

        string? cookies = sameHost && request.Cookies is not null ? request.Cookies : _sessionCookies.GetCookieHeader(uri);
        if (!string.IsNullOrEmpty(cookies))
        {
            headers.TryAddWithoutValidation("Cookie", cookies);
        }

        if (_preferences.DoNotTrack)
        {
            headers.TryAddWithoutValidation("DNT", "1");
        }

        if (_preferences.DoNotSell)
        {
            headers.TryAddWithoutValidation("Sec-GPC", "1");
        }

        headers.TryAddWithoutValidation("Accept-Language", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

        if (request.PostData is not null)
        {
            message.Content = new StringContent(request.PostData, Encoding.UTF8);
            message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(request.ContentType ?? "application/x-www-form-urlencoded");
        }

        return message;
    }

    private async Task<UpdateResult> ReadResultAsync(UpdateRequest request, Uri final, string? permanent, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        int status = (int)response.StatusCode;
        byte[] data = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

        if (status == 429)
        {
            _cooldowns.Block(final.Host, response.Headers.TryGetValues("Retry-After", out IEnumerable<string>? retry) ? retry.FirstOrDefault() : null);
        }

        bool revalidated = status == 304;
        return new UpdateResult
        {
            Source = final.AbsoluteUri,
            HttpStatus = status,
            Data = data,
            ContentType = response.Content.Headers.ContentType?.MediaType,
            LastModified = revalidated ? request.LastModified : Header(response, "Last-Modified"),
            ETag = revalidated ? request.ETag : response.Headers.ETag?.ToString() ?? Header(response, "ETag"),
            MaxAgeMinutes = MaxAgeMinutes(response),
            PermanentRedirect = permanent is not null && !string.Equals(permanent, request.Source, StringComparison.Ordinal) ? permanent : null,
        };
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out IEnumerable<string>? values) || response.Content.Headers.TryGetValues(name, out values)
            ? values.FirstOrDefault()
            : null;

    /// <summary>
    /// Cache-Control max-age minus Age, rounded up to minutes. liferea divided integers before
    /// rounding up, so 90 seconds became 1 minute instead of 2.
    /// </summary>
    private static int MaxAgeMinutes(HttpResponseMessage response)
    {
        if (response.Headers.CacheControl?.MaxAge is not TimeSpan maxAge || maxAge <= TimeSpan.Zero)
        {
            return 0;
        }

        double seconds = maxAge.TotalSeconds;
        if (response.Headers.Age is TimeSpan age && age > TimeSpan.Zero)
        {
            seconds -= age.TotalSeconds;
        }

        return seconds > 0 ? (int)Math.Ceiling(seconds / 60.0) : 0;
    }
}
