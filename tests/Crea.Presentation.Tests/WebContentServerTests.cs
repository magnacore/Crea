using System.Text;
using Crea.Rendering;

namespace Crea.Presentation.Tests;

/// <summary>What the web views' own schemes serve (liferea's liferea:// and gopher:// handlers).</summary>
public sealed class WebContentServerTests : IAsyncDisposable
{
    private readonly Shell _shell = new();
    private readonly WebContentServer _server;

    public WebContentServerTests()
    {
        _server = new WebContentServer(_shell.Runtime.Assets, _shell.Runtime.Queue, () => _shell.Runtime.PageOptions);
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();

    private static string Text(WebResponse response) => Encoding.UTF8.GetString(response.Data);

    [Fact]
    public async Task AssetsAreServedFromCreaApp()
    {
        WebResponse css = await _server.GetAsync("crea://app/css/crea.css?v=1", TestContext.Current.CancellationToken);
        WebResponse js = await _server.GetAsync(RenderingAssets.BaseUrl + "js/crea.js", TestContext.Current.CancellationToken);

        Assert.Equal((200, "text/css"), (css.Status, css.MimeType.Split(';')[0]));
        Assert.Equal(200, js.Status);
        Assert.Equal(404, (await _server.GetAsync("crea://app/nothing.css", TestContext.Current.CancellationToken)).Status);
        Assert.Equal(404, (await _server.GetAsync("crea://app/../settings.json", TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task TheHelpF1OpensIsServedWithItsImages()
    {
        WebResponse topics = await _server.GetAsync(MainViewModel.HelpTopicsUrl, TestContext.Current.CancellationToken);
        WebResponse image = await _server.GetAsync(RenderingAssets.HelpUrl + "help_folder.png", TestContext.Current.CancellationToken);

        Assert.Equal((200, "text/html"), (topics.Status, topics.MimeType.Split(';')[0]));
        Assert.Contains("<a href=\"about_en.html\">", Text(topics), StringComparison.Ordinal); // English under the tests' language
        Assert.Equal((200, "image/png"), (image.Status, image.MimeType));
        Assert.Equal(404, (await _server.GetAsync(RenderingAssets.HelpUrl + "../css/crea.css", TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task PublishedPagesAreServedUntilTheyAreTooOld()
    {
        string first = _server.Publish(new RenderedPage("item", "First", "<p>first</p>", null));
        string second = _server.Publish(new RenderedPage("item", "Second", "<p>second</p>", null));

        Assert.StartsWith(WebContentServer.PageBaseUrl, first, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
        WebResponse page = await _server.GetAsync(first, TestContext.Current.CancellationToken);
        Assert.Equal((200, "<p>first</p>"), (page.Status, Text(page)));
        Assert.StartsWith("text/html", page.MimeType, StringComparison.Ordinal);

        for (int index = 0; index < WebContentServer.KeptPages - 1; index++)
        {
            _server.Publish(new RenderedPage("item", "Later", "<p>later</p>", null));
        }

        Assert.Equal(404, (await _server.GetAsync(first, TestContext.Current.CancellationToken)).Status);
        Assert.Equal(200, (await _server.GetAsync(second, TestContext.Current.CancellationToken)).Status);
        Assert.Equal(404, (await _server.GetAsync(WebContentServer.PageBaseUrl + "x", TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task GopherDirectoriesAreRenderedAsPages()
    {
        _shell.Fetcher.Bodies["gopher://hole.example/1/"] = Encoding.UTF8.GetBytes("0About this hole\t/about.txt\thole.example\t70\r\n.\r\n");

        WebResponse page = await _server.GetAsync("gopher://hole.example/1/", TestContext.Current.CancellationToken);

        Assert.Equal(200, page.Status);
        Assert.StartsWith("text/html", page.MimeType, StringComparison.Ordinal);
        Assert.Contains("About this hole", Text(page), StringComparison.Ordinal);
        Assert.Contains("data-theme=\"dark\"", Text(page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GopherMediaIsServedAsItIs()
    {
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10];
        _shell.Fetcher.Bodies["gopher://hole.example/Ipicture.png"] = png;

        WebResponse image = await _server.GetAsync("gopher://hole.example/Ipicture.png", TestContext.Current.CancellationToken);

        Assert.Equal((200, "image/png"), (image.Status, image.MimeType));
        Assert.Equal(png, image.Data);
    }

    [Fact]
    public async Task FailedGopherFetchesAreNotFound()
    {
        Assert.Equal(404, (await _server.GetAsync("gopher://down.example/1/", TestContext.Current.CancellationToken)).Status);
        Assert.Equal(404, (await _server.GetAsync("https://example.org/", TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public void OnlyCreaAndGopherAreServed()
    {
        Assert.True(WebContentServer.Serves("crea://app/css/crea.css"));
        Assert.True(WebContentServer.Serves("gopher://hole.example/"));
        Assert.False(WebContentServer.Serves("https://example.org/"));
        Assert.False(WebContentServer.Serves("file:///etc/passwd"));
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0 }, "image/png")]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, "image/gif")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50 }, "image/webp")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x41, 0x56, 0x45 }, "audio/wav")]
    [InlineData(new byte[] { 0x4F, 0x67, 0x67, 0x53 }, "audio/ogg")]
    [InlineData(new byte[] { 0x49, 0x44, 0x33, 4 }, "audio/mpeg")]
    [InlineData(new byte[] { 0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70 }, "video/mp4")]
    [InlineData(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }, "video/webm")]
    [InlineData(new byte[] { 1, 2, 3 }, "application/octet-stream")]
    [InlineData(new byte[0], "application/octet-stream")]
    public void MediaTypesAreSniffed(byte[] data, string expected) => Assert.Equal(expected, WebContentServer.SniffMediaType(data));
}
