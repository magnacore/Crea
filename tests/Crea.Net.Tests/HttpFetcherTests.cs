using System.Net;
using System.Net.Sockets;
using System.Text;
using Crea.Net.Fetching;

namespace Crea.Net.Tests;

/// <summary>HTTP downloads (liferea's net.c): headers, validators, redirects, authentication, rate limits.</summary>
public sealed class HttpFetcherTests
{
    private readonly NetworkPreferences _preferences = new();
    private readonly FakeTime _time = new();
    private readonly HostCooldowns _cooldowns;
    private readonly CookieContainer _sessionCookies = new();

    public HttpFetcherTests()
    {
        _cooldowns = new HostCooldowns(_time);
    }

    private HttpFetcher Fetcher(ScriptedHandler proxied, ScriptedHandler? direct = null) =>
        new(proxied, direct ?? new ScriptedHandler(_ => throw new InvalidOperationException("direct handler used")), _preferences, _cooldowns, _sessionCookies, "Crea-Test/1.0");

    private static Task<UpdateResult> Fetch(HttpFetcher fetcher, UpdateRequest request) =>
        fetcher.FetchAsync(request, TestContext.Current.CancellationToken);

    [Fact]
    public async Task SendsLifereasHeaders()
    {
        ScriptedHandler handler = ScriptedHandler.Always();
        await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed"));

        Assert.Equal("Crea-Test/1.0", handler.Header(0, "User-Agent"));
        Assert.Equal(HttpFetcher.AcceptHeader, handler.Header(0, "Accept")?.Replace("; ", ";", StringComparison.Ordinal)); // .NET re-spaces it when read back
        Assert.Null(handler.Header(0, "A-IM")); // only with validators
        Assert.Null(handler.Header(0, "DNT"));
        Assert.Null(handler.Header(0, "Sec-GPC"));
        Assert.NotNull(handler.Header(0, "Accept-Language"));
    }

    [Fact]
    public async Task AsksForHttp2AndAcceptsLess()
    {
        ScriptedHandler handler = ScriptedHandler.Always();
        await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed"));

        Assert.Equal(HttpVersion.Version20, handler.Requests[0].Version);
        Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, handler.Requests[0].VersionPolicy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheNetworkHandlerSharesConnectionsWithinLimits(bool useProxy)
    {
        using SocketsHttpHandler handler = HttpFetcher.CreateHandler(useProxy);

        Assert.Equal(useProxy, handler.UseProxy);
        Assert.Equal(HttpFetcher.MaxConnectionsPerServer, handler.MaxConnectionsPerServer);
        Assert.InRange(HttpFetcher.MaxConnectionsPerServer, 2, 16);
        Assert.True(handler.EnableMultipleHttp2Connections);
        Assert.False(handler.AllowAutoRedirect); // redirects are followed by the fetcher, which tracks permanent moves
        Assert.False(handler.UseCookies);
    }

    [Fact]
    public async Task ConditionalRequestCarriesValidatorsAndAim()
    {
        ScriptedHandler handler = ScriptedHandler.Always();
        await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed") { ETag = "\"v1\"", LastModified = "Wed, 05 Nov 2014 18:04:58 GMT" });

        Assert.Equal("\"v1\"", handler.Header(0, "If-None-Match"));
        Assert.Equal("Wed, 05 Nov 2014 18:04:58 GMT", handler.Header(0, "If-Modified-Since"));
        Assert.Equal("feed", handler.Header(0, "A-IM"));
    }

    [Theory]
    [InlineData("\"v1\"", null)]
    [InlineData(null, "Wed, 05 Nov 2014 18:04:58 GMT")]
    public async Task EitherValidatorAsksForDeltas(string? etag, string? lastModified)
    {
        ScriptedHandler handler = ScriptedHandler.Always();
        await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed") { ETag = etag, LastModified = lastModified });

        Assert.Equal("feed", handler.Header(0, "A-IM"));
        Assert.Equal(etag, handler.Header(0, "If-None-Match"));
        Assert.Equal(lastModified, handler.Header(0, "If-Modified-Since"));
    }

    [Theory]
    [InlineData(true, false, "1", null)]
    [InlineData(false, true, null, "1")] // liferea sent Sec-GPC for Do Not Track instead
    [InlineData(true, true, "1", "1")]
    public async Task PrivacyHeadersFollowThePreferences(bool doNotTrack, bool doNotSell, string? dnt, string? gpc)
    {
        _preferences.DoNotTrack = doNotTrack;
        _preferences.DoNotSell = doNotSell;
        ScriptedHandler handler = ScriptedHandler.Always();
        await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed"));
        Assert.Equal((dnt, gpc), (handler.Header(0, "DNT"), handler.Header(0, "Sec-GPC")));
    }

    [Fact]
    public async Task ReturnsDataStatusAndNewValidators()
    {
        ScriptedHandler handler = new(_ =>
        {
            HttpResponseMessage response = ScriptedHandler.Ok("<rss>ä</rss>");
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v2\"");
            response.Content.Headers.TryAddWithoutValidation("Last-Modified", "Thu, 06 Nov 2014 10:00:00 GMT");
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/rss+xml");
            return response;
        });

        UpdateResult result = await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed"));

        Assert.Equal((200, "<rss>ä</rss>"), (result.HttpStatus, Encoding.UTF8.GetString(result.Data!)));
        Assert.Equal(("\"v2\"", "Thu, 06 Nov 2014 10:00:00 GMT", "application/rss+xml"), (result.ETag, result.LastModified, result.ContentType));
        Assert.Equal("https://example.com/feed", result.Source);
        Assert.Null(result.PermanentRedirect);
    }

    [Fact]
    public async Task NotModifiedKeepsTheRequestValidators()
    {
        ScriptedHandler handler = new(_ => ScriptedHandler.Status(304));
        UpdateResult result = await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed") { ETag = "\"v1\"", LastModified = "lm" });
        Assert.Equal((304, "\"v1\"", "lm"), (result.HttpStatus, result.ETag, result.LastModified));
    }

    [Theory]
    [InlineData(3600, null, 60)]
    [InlineData(90, null, 2)]   // liferea's integer division gave 1
    [InlineData(120, 30, 2)]    // max-age minus Age
    [InlineData(60, 120, 0)]    // already stale
    public async Task CacheControlBecomesAMinimumInterval(int maxAge, int? age, int expectedMinutes)
    {
        ScriptedHandler handler = new(_ =>
        {
            HttpResponseMessage response = ScriptedHandler.Ok("<rss/>");
            response.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { MaxAge = TimeSpan.FromSeconds(maxAge) };
            if (age is int seconds)
            {
                response.Headers.Age = TimeSpan.FromSeconds(seconds);
            }

            return response;
        });

        Assert.Equal(expectedMinutes, (await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed"))).MaxAgeMinutes);
    }

    [Fact]
    public async Task PermanentRedirectIsReportedAndFollowed()
    {
        ScriptedHandler handler = new(request => request.RequestUri!.AbsolutePath == "/old"
            ? ScriptedHandler.Redirect(301, "/new")
            : ScriptedHandler.Ok("<rss/>"));

        UpdateResult result = await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/old"));

        Assert.Equal(200, result.HttpStatus);
        Assert.Equal("https://example.com/new", result.Source);
        Assert.Equal("https://example.com/new", result.PermanentRedirect);
    }

    [Theory]
    [InlineData(302)]
    [InlineData(307)]
    public async Task TemporaryRedirectsAreFollowedButNotReported(int status)
    {
        ScriptedHandler handler = new(request => request.RequestUri!.AbsolutePath == "/old" ? ScriptedHandler.Redirect(status, "https://example.com/temp") : ScriptedHandler.Ok("<rss/>"));
        UpdateResult result = await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/old"));
        Assert.Equal(("https://example.com/temp", (string?)null), (result.Source, result.PermanentRedirect));
    }

    [Fact]
    public async Task APermanentMoveAfterATemporaryOneIsNotReported()
    {
        ScriptedHandler handler = new(request => request.RequestUri!.AbsolutePath switch
        {
            "/a" => ScriptedHandler.Redirect(302, "/b"),
            "/b" => ScriptedHandler.Redirect(308, "/c"),
            _ => ScriptedHandler.Ok("<rss/>"),
        });
        Assert.Null((await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/a"))).PermanentRedirect);
    }

    [Fact]
    public async Task RedirectLoopsEndWithAnError()
    {
        ScriptedHandler handler = new(_ => ScriptedHandler.Redirect(302, "/loop"));
        UpdateResult result = await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/loop"));
        Assert.NotNull(result.UpdateError);
        Assert.Equal(HttpFetcher.MaxRedirects + 1, handler.Requests.Count);
    }

    [Fact]
    public async Task SeeOtherSwitchesToGet()
    {
        ScriptedHandler handler = new(request => request.RequestUri!.AbsolutePath == "/api" ? ScriptedHandler.Redirect(303, "/result") : ScriptedHandler.Ok("{}"));
        await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/api") { Method = "POST", PostData = "a=1" });
        Assert.Equal((HttpMethod.Post, HttpMethod.Get), (handler.Requests[0].Method, handler.Requests[1].Method));
    }

    [Fact]
    public async Task CredentialsAndCookiesNeverFollowARedirectToAnotherHost()
    {
        ScriptedHandler handler = new(request => request.RequestUri!.Host == "example.com" ? ScriptedHandler.Redirect(302, "https://elsewhere.example/feed") : ScriptedHandler.Ok("<rss/>"));
        await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/feed") { AuthValue = "Bearer secret", Cookies = "session=1" });

        Assert.Equal(("Bearer secret", "session=1"), (handler.Header(0, "Authorization"), handler.Header(0, "Cookie")));
        Assert.Equal(((string?)null, (string?)null), (handler.Header(1, "Authorization"), handler.Header(1, "Cookie")));
    }

    [Fact]
    public async Task BasicCredentialsAreSentWhenTheServerAsks()
    {
        ScriptedHandler handler = new(request =>
        {
            if (request.Headers.Authorization is null)
            {
                HttpResponseMessage challenge = ScriptedHandler.Status(401);
                challenge.Headers.WwwAuthenticate.ParseAdd("Basic realm=\"feeds\"");
                return challenge;
            }

            return ScriptedHandler.Ok("<rss/>");
        });

        UpdateResult result = await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/private") { Username = "jane", Password = "s3cret" });

        Assert.Equal(200, result.HttpStatus);
        Assert.Null(handler.Header(0, "Authorization")); // not sent before the server asks
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("jane:s3cret")), handler.Header(1, "Authorization"));
    }

    [Fact]
    public async Task CredentialsInTheUrlAreUsedAndNotSentInTheUrl()
    {
        ScriptedHandler handler = new(request =>
        {
            if (request.Headers.Authorization is null)
            {
                HttpResponseMessage challenge = ScriptedHandler.Status(401);
                challenge.Headers.WwwAuthenticate.ParseAdd("Basic realm=\"x\"");
                return challenge;
            }

            return ScriptedHandler.Ok("<rss/>");
        });

        await Fetch(Fetcher(handler), new UpdateRequest("https://jane:pa%40ss@example.com/private"));

        Assert.Equal(string.Empty, handler.Requests[0].RequestUri!.UserInfo);
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("jane:pa@ss")), handler.Header(1, "Authorization"));
    }

    [Fact]
    public async Task UnauthorizedWithoutCredentialsIsReported()
    {
        ScriptedHandler handler = new(_ => ScriptedHandler.Status(401));
        Assert.Equal(401, (await Fetch(Fetcher(handler), new UpdateRequest("https://example.com/private"))).HttpStatus);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task WrongCredentialsAreTriedOnce()
    {
        ScriptedHandler handler = new(_ =>
        {
            HttpResponseMessage challenge = ScriptedHandler.Status(401);
            challenge.Headers.WwwAuthenticate.ParseAdd("Basic realm=\"feeds\"");
            return challenge;
        });
        // On a thread of its own: a retry loop against this synchronous handler would never yield.
        UpdateResult result = await Task.Run(() => Fetch(Fetcher(handler), new UpdateRequest("https://example.com/private") { Username = "jane", Password = "wrong" }), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(401, result.HttpStatus);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task FeedCookiesReplaceSessionCookies()
    {
        _sessionCookies.Add(new Cookie("jar", "1", "/", "example.com"));
        ScriptedHandler handler = ScriptedHandler.Always();
        HttpFetcher fetcher = Fetcher(handler);

        await Fetch(fetcher, new UpdateRequest("https://example.com/feed"));
        await Fetch(fetcher, new UpdateRequest("https://example.com/feed") { Cookies = "own=2" });

        Assert.Equal("jar=1", handler.Header(0, "Cookie"));
        Assert.Equal("own=2", handler.Header(1, "Cookie"));
    }

    [Fact]
    public async Task RateLimitedHostsAreLeftAloneForRetryAfter()
    {
        ScriptedHandler handler = new(request =>
        {
            if (request.RequestUri!.Host != "www.busy.example")
            {
                return ScriptedHandler.Ok("<rss/>");
            }

            HttpResponseMessage response = ScriptedHandler.Status(429);
            response.Headers.TryAddWithoutValidation("Retry-After", "120");
            return response;
        });
        HttpFetcher fetcher = Fetcher(handler);

        Assert.Equal(429, (await Fetch(fetcher, new UpdateRequest("https://www.busy.example/feed"))).HttpStatus);
        UpdateResult blocked = await Fetch(fetcher, new UpdateRequest("https://www.busy.example/other"));
        UpdateResult otherHost = await Fetch(fetcher, new UpdateRequest("https://www.calm.example/feed")); // liferea blocked hosts sharing four leading bytes

        Assert.Equal(429, blocked.HttpStatus);
        Assert.Contains("2 minute", blocked.UpdateError, StringComparison.Ordinal);
        Assert.Equal(200, otherHost.HttpStatus);
        Assert.Equal(2, handler.Requests.Count); // the blocked request never reached the server

        _time.Advance(TimeSpan.FromSeconds(121));
        await Fetch(fetcher, new UpdateRequest("https://www.busy.example/again"));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Theory]
    [InlineData(true, ProxyMode.Automatic)]
    [InlineData(false, ProxyMode.None)]
    public async Task ProxyBypassUsesTheDirectHandler(bool dontUseProxy, ProxyMode mode)
    {
        _preferences.ProxyMode = mode;
        ScriptedHandler proxied = new(_ => throw new InvalidOperationException("proxied handler used"));
        ScriptedHandler direct = ScriptedHandler.Always();
        await Fetch(Fetcher(proxied, direct), new UpdateRequest("https://example.com/feed") { DontUseProxy = dontUseProxy });
        Assert.Single(direct.Requests);
    }

    [Theory]
    [InlineData("htps://localhost")]
    [InlineData("not a url")]
    public async Task InvalidSourcesAreReported(string source)
    {
        ScriptedHandler handler = ScriptedHandler.Always();
        UpdateResult result = await Fetch(Fetcher(handler), new UpdateRequest(source));
        Assert.Equal((0, (byte[]?)null), (result.HttpStatus, result.Data));
        Assert.NotNull(result.UpdateError);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ConnectionFailureIsReportedWithoutData()
    {
        // liferea's tc_port_fail, against a port that was just free.
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        using HttpFetcher real = HttpFetcher.CreateDefault(_preferences, _cooldowns, _sessionCookies, "Crea-Test/1.0");
        UpdateResult result = await Fetch(real, new UpdateRequest($"http://127.0.0.1:{port}/") { DontUseProxy = true });

        Assert.Equal((0, (byte[]?)null), (result.HttpStatus, result.Data));
        Assert.NotNull(result.UpdateError);
    }

    [Theory]
    [InlineData("123", 123)]
    [InlineData("", 300)]
    [InlineData("abc", 300)]
    [InlineData("-10", 300)]
    [InlineData("0", 300)]
    [InlineData("-1", 300)]
    [InlineData("1", 1)]
    [InlineData(null, 300)]
    public void RetryAfter_ReadsLifereaCases(string? header, int expected)
    {
        Assert.Equal(expected, HostCooldowns.ParseRetryAfter(header));
    }

    [Fact]
    public void Cooldown_HostNamesAreCaseInsensitive()
    {
        _cooldowns.Block("News.Example.COM", "60");
        Assert.NotNull(_cooldowns.Remaining("news.example.com"));
        Assert.Null(_cooldowns.Remaining("news.example.org"));
    }

    private sealed class FakeTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
