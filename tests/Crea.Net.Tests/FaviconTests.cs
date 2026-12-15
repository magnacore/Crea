using System.Buffers.Binary;
using System.Text;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net.Favicons;
using SkiaSharp;

namespace Crea.Net.Tests;

/// <summary>Favicons (liferea's tests/favicon.c, favicon.c and subscription_icon.c).</summary>
public sealed class FaviconTests : IAsyncDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("crea-favicons-").FullName;
    private readonly RoutedFetcher _fetcher = new();
    private readonly UpdateQueue _queue;
    private readonly FaviconUpdater _updater;
    private readonly List<Subscription> _iconChanges = [];
    private readonly List<Subscription> _blogrollUpdates = [];

    public FaviconTests()
    {
        _queue = new UpdateQueue(_fetcher, 2, TimeProvider.System);
        _updater = new FaviconUpdater(_queue, new FaviconStore(_directory), InlineModelDispatcher.Instance, TimeProvider.System);
        _updater.IconChanged += (_, subscription) => _iconChanges.Add(subscription);
        _updater.BlogrollUpdated += (_, subscription) => _blogrollUpdates.Add(subscription);
    }

    public async ValueTask DisposeAsync()
    {
        await _queue.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }

    public static TheoryData<string, string, string?, string[]> LifereaCases => new()
    {
        // tc1: a feed on its site's domain without an icon
        { "https://slashdot.org/slashdot.rss", "https://slashdot.org/", null, ["https://slashdot.org", "https://slashdot.org/favicon.ico"] },

        // tc2: the feed declares an icon
        {
            "https://slashdot.org/feed/slashdot.rss", "https://slashdot.org/news/", "https://slashdot.org/favicon.ico",
            ["https://slashdot.org/favicon.ico", "https://slashdot.org/news", "https://slashdot.org/feed", "https://slashdot.org/feed/favicon.ico"]
        },

        // tc3: the feed on another domain
        {
            "https://example.com/atom.xml", "https://news.com/news/", null,
            ["https://news.com/news", "https://example.com", "https://news.com/favicon.ico", "https://example.com/favicon.ico"]
        },

        // tc4 to tc6: garbage gives nothing
        { "", "", null, [] },
        { "/", "aslkslkslkj", null, [] },
        { "::::", "//", null, [] },

        // a command source gives only the homepage's candidates
        { "| curl https://example.com/feed", "https://example.com/blog/", null, ["https://example.com/blog", "https://example.com/favicon.ico"] },
    };

    [Theory]
    [MemberData(nameof(LifereaCases))]
    public void CandidateUrls(string feedSource, string htmlSource, string? iconUrl, string[] expected)
    {
        Subscription subscription = new(null);
        subscription.SetSource(feedSource);
        if (iconUrl is not null)
        {
            subscription.Metadata.Set("icon", iconUrl);
        }

        Assert.Equal(expected, FaviconCandidates.GetUrls(subscription, htmlSource));
    }

    [Theory]
    [InlineData("image/png", "https://a.example/x", true)]
    [InlineData("IMAGE/GIF", "https://a.example/x", true)]
    [InlineData("image/jpeg", "https://a.example/x", true)]
    [InlineData("image/svg+xml", "https://a.example/x", true)] // liferea's unescaped '+' never matched
    [InlineData("image/svggxml", "https://a.example/x", false)]
    [InlineData("text/html", "https://a.example/favicon.ICO", true)]
    [InlineData(null, "https://a.example/icon.png", true)]
    [InlineData("text/html", "https://a.example/", false)]
    [InlineData("text/html", "https://a.example/icon.png?v=2", false)]
    public void ImagesAreRecognisedByTypeOrExtension(string? contentType, string source, bool expected) =>
        Assert.Equal(expected, FaviconUpdater.IsImage(new UpdateResult { Source = source, ContentType = contentType }));

    [Theory]
    [InlineData("https://a.example/icon.png", true)]
    [InlineData("http://a.example/", true)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("| cat /etc/passwd", false)]
    [InlineData("gopher://a.example/1", false)]
    [InlineData("", false)]
    public void OnlyWebUrlsAreFetched(string url, bool expected) => Assert.Equal(expected, FaviconUpdater.IsWebUrl(url));

    [Fact]
    public void StoresAnImageAsPng()
    {
        FaviconStore store = new(_directory);
        Assert.True(store.Save("abcdefg", Png(32, 32)));
        string? path = store.Find("abcdefg");
        Assert.NotNull(path);
        using SKBitmap stored = SKBitmap.Decode(path);
        Assert.Equal((32, 32), (stored.Width, stored.Height));
        using SKCodec codec = SKCodec.Create(path); // disposed: Windows cannot delete a file still open
        Assert.Equal(SKEncodedImageFormat.Png, codec.EncodedFormat);
    }

    [Fact]
    public void StoresAnIcoFile()
    {
        FaviconStore store = new(_directory);
        Assert.True(store.Save("icofile", Ico(Png(16, 16))));
        using SKBitmap stored = SKBitmap.Decode(store.Find("icofile"));
        Assert.Equal((16, 16), (stored.Width, stored.Height));
    }

    [Theory]
    [InlineData(512, 256, 256, 128)]
    [InlineData(300, 600, 128, 256)]
    [InlineData(1024, 1024, 256, 256)]
    [InlineData(256, 100, 256, 100)]
    public void LargeImagesAreScaledKeepingTheirShape(int width, int height, int expectedWidth, int expectedHeight)
    {
        byte[]? png = FaviconStore.ToPng(Png(width, height));
        Assert.NotNull(png);
        using SKBitmap stored = SKBitmap.Decode(png);
        Assert.Equal((expectedWidth, expectedHeight), (stored.Width, stored.Height));
    }

    [Fact]
    public void ImagesClaimingTooManyPixelsAreNotDecoded()
    {
        Assert.NotNull(FaviconStore.ToPng(Png(1, 1)));
        Assert.Null(FaviconStore.ToPng(WithPngSize(Png(1, 1), 5000, 5000)));
        Assert.NotNull(FaviconStore.ToPng(WithPngSize(Png(1, 1), 1, 1)));
    }

    [Fact]
    public void RefusesDataThatIsNotAnImage()
    {
        FaviconStore store = new(_directory);
        Assert.False(store.Save("notimg", Encoding.UTF8.GetBytes("<html>404</html>")));
        Assert.False(store.Save("notimg", []));
        Assert.Null(store.Find("notimg"));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("a/b")]
    [InlineData("a.b")]
    [InlineData("")]
    public void RefusesIdsThatAreNotNodeIds(string id) =>
        Assert.ThrowsAny<ArgumentException>(() => new FaviconStore(_directory).GetPath(id));

    [Fact]
    public void RemovesAFavicon()
    {
        FaviconStore store = new(_directory);
        store.Save("removed", Png(8, 8));
        Assert.True(store.Remove("removed"));
        Assert.Null(store.Find("removed"));
        Assert.False(store.Remove("removed"));
    }

    [Fact]
    public async Task TheFeedsOwnIconIsTriedFirst()
    {
        Subscription subscription = Feed();
        subscription.Metadata.Set("icon", "https://cdn.example/logo.png");
        _fetcher.Routes["https://cdn.example/logo.png"] = Image(Png(16, 16));

        await _updater.UpdateAsync(subscription);

        Assert.Equal(["https://cdn.example/logo.png"], _fetcher.Requested);
        Assert.Equal([subscription], _iconChanges);
        Assert.True(File.Exists(Path.Combine(_directory, subscription.Node!.Id + ".png")));
        Assert.NotNull(subscription.UpdateState.LastFaviconPoll);
    }

    [Fact]
    public async Task TheHomepagesIconsReplaceTheGuessesAndItsBlogrollIsFetched()
    {
        Subscription subscription = Feed();
        subscription.UpdateOptions.Username = "jane";
        subscription.UpdateOptions.Password = "secret";
        subscription.UpdateOptions.DontUseProxy = true;
        _fetcher.Routes["https://example.com"] = Html("""
            <html><head>
            <link rel="icon" href="/static/icon.png">
            <link rel="blogroll" href="/roll.opml">
            </head></html>
            """);
        _fetcher.Routes["https://example.com/static/icon.png"] = Image(Png(48, 48));
        _fetcher.Routes["https://example.com/roll.opml"] = new() { Source = "https://example.com/roll.opml", HttpStatus = 200, Data = Encoding.UTF8.GetBytes("<opml/>") };

        await _updater.UpdateAsync(subscription);

        Assert.Equal(["https://example.com", "https://example.com/static/icon.png", "https://example.com/roll.opml"], _fetcher.Requested);
        Assert.Equal([subscription], _iconChanges);
        Assert.Equal("https://example.com/roll.opml", subscription.Metadata.Get("blogroll"));
        Assert.Equal("<opml/>", subscription.Metadata.Get("blogrollData"));
        Assert.Equal([subscription], _blogrollUpdates);
        Assert.All(_fetcher.Requests, request =>
        {
            Assert.Null(request.Username);
            Assert.Null(request.Password);
            Assert.False(request.AllowCommands);
        });
        Assert.All(_fetcher.Requests.Take(2), request => Assert.True(request.DontUseProxy));
    }

    [Fact]
    public async Task AKnownBlogrollIsRefreshedAndAFailedOneIsKept()
    {
        Subscription subscription = Feed();
        subscription.Metadata.Set("blogroll", "https://example.com/roll.opml");
        subscription.Metadata.Set("blogrollData", "<old/>");
        _fetcher.Routes["https://example.com/roll.opml"] = new() { Source = "https://example.com/roll.opml", HttpStatus = 404, Data = [1] };

        await _updater.UpdateAsync(subscription);

        Assert.Contains("https://example.com/roll.opml", _fetcher.Requested);
        Assert.Equal("<old/>", subscription.Metadata.Get("blogrollData"));
        Assert.Empty(_blogrollUpdates);
        Assert.Empty(_iconChanges);
    }

    [Fact]
    public async Task AtMostTenUrlsAreTriedAndNoneTwice()
    {
        Subscription subscription = Feed();
        StringBuilder page = new("<html><head>");
        page.Append("<link rel=\"icon\" href=\"https://example.com\">"); // the page itself, already tried
        page.Append("<link rel=\"icon\" href=\"file:///etc/passwd.png\">"); // never fetched
        for (int i = 0; i < 20; i++)
        {
            page.Append($"<link rel=\"icon\" href=\"/icon{i}.png\">");
        }

        _fetcher.Routes["https://example.com"] = Html(page.Append("</head></html>").ToString());

        await _updater.UpdateAsync(subscription);

        Assert.Equal(FaviconUpdater.MaxUrls, _fetcher.Requested.Count);
        Assert.Equal(_fetcher.Requested.Distinct().Count(), _fetcher.Requested.Count);
        Assert.DoesNotContain(_fetcher.Requested, url => url.StartsWith("file:", StringComparison.Ordinal));
        Assert.Empty(_iconChanges);
    }

    [Fact]
    public async Task AnIconUrlAlreadyTriedIsNotFetchedAgain()
    {
        Subscription subscription = Feed();
        _fetcher.Routes["https://example.com"] = Html("<html><head><link rel=\"icon\" href=\"/icons.html\"></head></html>");
        _fetcher.Routes["https://example.com/icons.html"] = Html("""
            <html><head>
            <link rel="icon" href="/icons.html">
            <link rel="icon" href="/icon.png">
            </head></html>
            """);
        _fetcher.Routes["https://example.com/icon.png"] = Image(Png(16, 16));

        await _updater.UpdateAsync(subscription);

        Assert.Equal(["https://example.com", "https://example.com/icons.html", "https://example.com/icon.png"], _fetcher.Requested);
        Assert.Equal([subscription], _iconChanges);
    }

    [Fact]
    public async Task AnImageWithoutAContentTypeIsNotStored()
    {
        Subscription subscription = Feed();
        subscription.Metadata.Set("icon", "https://cdn.example/logo.png");
        _fetcher.Routes["https://cdn.example/logo.png"] = Image(Png(16, 16)) with { ContentType = null };
        _fetcher.Routes["https://example.com/favicon.ico"] = Image(Png(16, 16)) with { ContentType = "image/x-icon" };

        await _updater.UpdateAsync(subscription);

        Assert.Equal("https://example.com/favicon.ico", _fetcher.Requested[^1]); // liferea wanted a content type, though it did not trust it
        Assert.Equal([subscription], _iconChanges);
    }

    private static Subscription Feed()
    {
        Node node = new NodeRegistry().Create(NodeProviders.Feed);
        Subscription subscription = new("https://example.com/feed.xml");
        node.AttachSubscription(subscription);
        subscription.SetHomepage("https://example.com/");
        return subscription;
    }

    private static UpdateResult Image(byte[] data) => new() { Source = "set-by-fetcher", HttpStatus = 200, ContentType = "image/png", Data = data };

    private static UpdateResult Html(string html) => new() { Source = "set-by-fetcher", HttpStatus = 200, ContentType = "text/html", Data = Encoding.UTF8.GetBytes(html) };

    private static byte[] Png(int width, int height)
    {
        using SKBitmap bitmap = new(width, height);
        bitmap.Erase(SKColors.Teal);
        using SKData data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>An ICO file holding one PNG image (the Vista format).</summary>
    private static byte[] Ico(byte[] png)
    {
        using SKBitmap bitmap = SKBitmap.Decode(png);
        byte[] ico = new byte[6 + 16 + png.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2), 1); // type: icon
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4), 1); // one image
        ico[6] = (byte)bitmap.Width;
        ico[7] = (byte)bitmap.Height;
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(10), 1); // planes
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(12), 32); // bits per pixel
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(14), (uint)png.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(18), 22);
        png.CopyTo(ico, 22);
        return ico;
    }

    /// <summary>A PNG whose header claims another size (with a valid header checksum).</summary>
    private static byte[] WithPngSize(byte[] png, int width, int height)
    {
        byte[] patched = (byte[])png.Clone();
        BinaryPrimitives.WriteInt32BigEndian(patched.AsSpan(16), width); // IHDR data starts at 16
        BinaryPrimitives.WriteInt32BigEndian(patched.AsSpan(20), height);
        BinaryPrimitives.WriteUInt32BigEndian(patched.AsSpan(29), Crc32(patched.AsSpan(12, 17))); // type + 13 data bytes
        return patched;
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>A fetcher answering by URL (404 otherwise), recording requests.</summary>
    private sealed class RoutedFetcher : IUpdateFetcher
    {
        public Dictionary<string, UpdateResult> Routes { get; } = [];

        public List<UpdateRequest> Requests { get; } = [];

        public List<string> Requested => [.. Requests.Select(request => request.Source)];

        public Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request);
            }

            UpdateResult result = Routes.TryGetValue(request.Source, out UpdateResult? routed)
                ? routed with { Source = request.Source }
                : new UpdateResult { Source = request.Source, HttpStatus = 404, ContentType = "text/html", Data = Encoding.UTF8.GetBytes("<html>not found</html>") };
            return Task.FromResult(result);
        }
    }
}
