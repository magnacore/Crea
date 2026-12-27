using System.Net;
using System.Net.Sockets;
using System.Text;
using Crea.Net.Fetching;

namespace Crea.Net.Tests;

/// <summary>
/// Files, commands, filters and gopher (liferea's update_job.c and gopher.c). The script cases are
/// liferea's src/tests/update.c with its two test scripts.
/// </summary>
public sealed class LocalFetcherTests : IDisposable
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(20);
    private readonly string _directory = Directory.CreateTempSubdirectory("crea-fetch-").FullName;
    private readonly SourceFetcher _fetcher;

    public LocalFetcherTests()
    {
        HttpFetcher http = new(ScriptedHandler.Always("<rss>http</rss>"), ScriptedHandler.Always("<rss>http</rss>"), new NetworkPreferences(), new HostCooldowns(TimeProvider.System), new CookieContainer(), "Crea-Test");
        _fetcher = new SourceFetcher(http, CommandTimeout);
        File.WriteAllText(Path.Combine(_directory, "test-feed-script.sh"), "#!/bin/sh\necho \"TEST STRING\"\n");
        File.WriteAllText(Path.Combine(_directory, "test-feed-script-fail.sh"), "#!/bin/sh\necho \"ERROR!\"\nexit 1\n");
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Script(string name) => "sh " + Path.Combine(_directory, name);

    private Task<UpdateResult> Fetch(UpdateRequest request) => _fetcher.FetchAsync(request, TestContext.Current.CancellationToken);

    private static string Text(UpdateResult result) => Encoding.UTF8.GetString(result.Data ?? []);

    [Theory]
    [InlineData("https://www.youtube.com/feeds/videos.xml?channel_id=x", null, true)]
    [InlineData("http://example.com/feed", null, true)]
    [InlineData("HTTPS://example.com/feed", null, true)]
    [InlineData("gopher://gopher.example/1/", null, true)]
    [InlineData("https://example.com/feed", "xsltproc filter.xsl -", false)] // a command runs on the result
    [InlineData("|echo <rss/>", null, false)]
    [InlineData("/home/someone/feed.xml", null, false)]
    [InlineData("file:///home/someone/feed.xml", null, false)]
    [InlineData("feed.xml", null, false)]
    public void OnlyWebDownloadsWaitOnTheNetwork(string source, string? filter, bool expected) =>
        Assert.Equal(expected, _fetcher.WaitsOnNetwork(new UpdateRequest(source) { FilterCommand = filter }));

    [Fact]
    public async Task File_IsReadFromPathOrFileUrl()
    {
        string path = Path.Combine(_directory, "feed.xml");
        File.WriteAllText(path, "<rss>file</rss>");

        Assert.Equal((200, "<rss>file</rss>"), ((await Fetch(new UpdateRequest(path))).HttpStatus, Text(await Fetch(new UpdateRequest(path)))));
        Assert.Equal(200, (await Fetch(new UpdateRequest(new Uri(path).AbsoluteUri + "#anchor"))).HttpStatus);
        Assert.Equal("<rss>file</rss>", Text(await Fetch(new UpdateRequest(path + "#anchor")))); // liferea cut the anchor off plain paths too
    }

    [Fact]
    public async Task File_MissingIs404AndEmptyIs403()
    {
        string empty = Path.Combine(_directory, "empty.xml");
        File.WriteAllText(empty, string.Empty);
        Assert.Equal(404, (await Fetch(new UpdateRequest(Path.Combine(_directory, "missing.xml")))).HttpStatus);
        Assert.Equal(403, (await Fetch(new UpdateRequest(empty))).HttpStatus);
        Assert.Equal(403, (await Fetch(new UpdateRequest(_directory))).HttpStatus);
    }

    [Fact]
    public async Task Command_ScriptOk()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX shell scripts.");
        UpdateResult result = await Fetch(new UpdateRequest("|" + Script("test-feed-script.sh")) { AllowCommands = true });
        Assert.Equal(200, result.HttpStatus);
        Assert.Contains("TEST STRING", Text(result), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("test-feed-script-fail.sh")]
    [InlineData("test-missing-script.sh")]
    public async Task Command_FailingOrMissingScriptIs500(string script)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX shell scripts.");
        UpdateResult result = await Fetch(new UpdateRequest("|" + Script(script)) { AllowCommands = true });
        Assert.Equal(500, result.HttpStatus);
    }

    [Fact]
    public async Task Command_NotAllowedIs403()
    {
        UpdateResult result = await Fetch(new UpdateRequest("|" + Script("test-feed-script.sh")));
        Assert.Equal(403, result.HttpStatus);
        Assert.Null(result.Data);
        Assert.NotNull(result.UpdateError);
    }

    [Fact]
    public async Task ServerProvidedSourcesNeverRunCommandsOrReadFiles()
    {
        string path = Path.Combine(_directory, "secret.xml");
        File.WriteAllText(path, "<rss>secret</rss>");

        foreach (string source in (string[])["|" + Script("test-feed-script.sh"), path, new Uri(path).AbsoluteUri])
        {
            UpdateResult result = await Fetch(new UpdateRequest(source) { AllowCommands = true, AllowLocalSources = false });
            Assert.Null(result.Data);
            Assert.StartsWith("Only web addresses can be fetched", result.UpdateError, StringComparison.Ordinal);
        }

        Assert.Equal("<rss>http</rss>", Text(await Fetch(new UpdateRequest("https://a.example/feed") { AllowLocalSources = false })));
    }

    [Fact]
    public async Task Command_TimeoutIs504()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX shell.");
        HttpFetcher http = new(ScriptedHandler.Always(), ScriptedHandler.Always(), new NetworkPreferences(), new HostCooldowns(TimeProvider.System), new CookieContainer(), "x");
        SourceFetcher impatient = new(http, TimeSpan.FromMilliseconds(300));
        UpdateResult result = await impatient.FetchAsync(new UpdateRequest("|sleep 30") { AllowCommands = true }, TestContext.Current.CancellationToken);
        Assert.Equal(504, result.HttpStatus);
    }

    [Theory]
    [InlineData("CREA_FEED_CMD_TIMEOUT", "5", 5)]
    [InlineData("CREA_FEED_CMD_TIMEOUT", "0", 60)]
    [InlineData("CREA_FEED_CMD_TIMEOUT", "x", 60)]
    [InlineData("OTHER", "5", 60)]
    public void Command_TimeoutComesFromTheEnvironment(string name, string value, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), CommandFetcher.Timeout(variable => variable == name ? value : null));
    }

    [Fact]
    public async Task Filter_CommandReplacesTheData()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX shell scripts.");
        UpdateResult result = await Fetch(new UpdateRequest("https://example.com/") { FilterCommand = Script("test-feed-script.sh") });
        Assert.Equal(200, result.HttpStatus);
        Assert.Contains("TEST STRING", Text(result), StringComparison.Ordinal);
        Assert.Null(result.FilterErrors);
    }

    [Theory]
    [InlineData("test-feed-script-fail.sh")]
    [InlineData("test-feed-script-missing.sh")]
    public async Task Filter_FailureEmptiesTheDataAndReportsWhy(string script)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX shell scripts.");
        UpdateResult result = await Fetch(new UpdateRequest("https://example.com/") { FilterCommand = Script(script) });
        Assert.Empty(result.Data!);
        Assert.NotNull(result.FilterErrors);
    }

    [Fact]
    public async Task Filter_ReceivesTheDownloadedData()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX shell.");
        UpdateResult result = await Fetch(new UpdateRequest("https://example.com/") { FilterCommand = "tr a-z A-Z" });
        Assert.Equal("<RSS>HTTP</RSS>", Text(result));
    }

    [Fact]
    public async Task Filter_XsltStylesheetTransformsTheFeed()
    {
        string stylesheet = Path.Combine(_directory, "fix.xsl");
        File.WriteAllText(stylesheet, """
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:output method="xml" omit-xml-declaration="yes"/>
              <xsl:template match="/rss"><feed><xsl:value-of select="."/></feed></xsl:template>
            </xsl:stylesheet>
            """);
        UpdateResult result = await Fetch(new UpdateRequest("https://example.com/") { FilterCommand = stylesheet });
        Assert.Null(result.FilterErrors);
        Assert.Equal("<feed>http</feed>", Text(result));
    }

    [Fact]
    public async Task Filter_BrokenOrScriptingStylesheetIsReported()
    {
        string broken = Path.Combine(_directory, "broken.xsl");
        File.WriteAllText(broken, "<xsl:stylesheet");
        string scripting = Path.Combine(_directory, "scripting.xsl");
        File.WriteAllText(scripting, """
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
              <xsl:template match="/"><xsl:copy-of select="document('/etc/hostname')"/></xsl:template>
            </xsl:stylesheet>
            """);

        Assert.NotNull((await Fetch(new UpdateRequest("https://example.com/") { FilterCommand = broken })).FilterErrors);
        Assert.NotNull((await Fetch(new UpdateRequest("https://example.com/") { FilterCommand = scripting })).FilterErrors); // document() is disabled
    }

    [Fact]
    public async Task UnhandledSourceIsAnError()
    {
        UpdateResult result = await Fetch(new UpdateRequest("abc"));
        Assert.NotNull(result.UpdateError);
        Assert.Null(result.Data);
    }

    [Theory]
    [InlineData("gopher://host.example/1/news", "host.example", 70, "/news")]
    [InlineData("gopher://host.example:7070/0/a%20b.txt", "host.example", 7070, "/a b.txt")]
    [InlineData("gopher://host.example/", "host.example", 70, "")]
    [InlineData("gopher://host.example", "host.example", 70, "")]
    public void Gopher_UrlParts(string url, string host, int port, string selector)
    {
        Assert.Equal((host, port, selector), GopherFetcher.Parse(url));
    }

    [Fact]
    public async Task Gopher_SendsTheSelectorAndReturnsTheMenu()
    {
        TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        Task<string> serve = Task.Run(async () =>
        {
            using TcpClient client = await server.AcceptTcpClientAsync();
            using StreamReader reader = new(client.GetStream());
            string? selector = await reader.ReadLineAsync();
            byte[] menu = Encoding.UTF8.GetBytes("0About\t/about.txt\tlocalhost\t70\r\n");
            await client.GetStream().WriteAsync(menu);
            return selector ?? string.Empty;
        });

        UpdateResult result = await Fetch(new UpdateRequest($"gopher://127.0.0.1:{port}/1/menu"));
        server.Stop();

        Assert.Equal("/menu", await serve); // liferea sent "//menu"
        Assert.Equal(200, result.HttpStatus); // liferea left 0
        Assert.StartsWith("0About", Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gopher_ConnectionFailureEndsWithAnError()
    {
        TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        UpdateResult result = await Fetch(new UpdateRequest($"gopher://127.0.0.1:{port}/1/"));
        Assert.NotNull(result.UpdateError); // liferea never finished such an update
    }

    [Fact]
    public async Task Gopher_ASilentServerEndsWithAnErrorAfterTheTimeout()
    {
        TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        Task<TcpClient> accepted = server.AcceptTcpClientAsync(TestContext.Current.CancellationToken).AsTask();

        UpdateResult result = await GopherFetcher.FetchAsync(new UpdateRequest($"gopher://127.0.0.1:{port}/1/"), TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        (await accepted).Dispose();
        server.Stop();

        Assert.NotNull(result.UpdateError);
        Assert.Equal(0, result.HttpStatus);
    }
}
