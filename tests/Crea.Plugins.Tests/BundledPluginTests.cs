using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Crea.Plugins.AddBookmarkSite;
using Crea.Plugins.DownloadManager;
using Crea.Plugins.GetFocus;
using Crea.Plugins.Keyring;
using Crea.Plugins.Notifications;
using Crea.Plugins.OpenWebsite;
using Crea.Plugins.TrayIcon;
using Crea.Sdk;

namespace Crea.Plugins.Tests;

/// <summary>liferea's trayicon plugin.</summary>
public sealed class TrayIconPluginTests
{
    private readonly FakeContext _context = new();
    private readonly TrayIconPlugin _plugin = new();

    private FakeShell Shell => _context.FakeShell;

    [Fact]
    public void TheIconOffersLifereasMenu()
    {
        _plugin.Activate(_context);

        FakeTray tray = Shell.Tray!;
        Assert.Equal("Crea", tray.Tooltip);
        Assert.Equal(["Show / Hide", "Minimize to tray on close", "Quit"], tray.Items.Select(static item => item.Label));
        Assert.True(tray.Items[1].Checked); // close-to-tray defaults to true
    }

    [Fact]
    public void ClickingAndShowHideToggleTheWindow()
    {
        _plugin.Activate(_context);

        Shell.Tray!.Click();
        Assert.False(Shell.IsVisible);
        Shell.Tray.Invoke("Show / Hide");
        Assert.True(Shell.IsVisible);
        Shell.Tray.Invoke("Quit");
        Assert.True(Shell.Quitted);
    }

    [Fact]
    public void ClosingHidesUnlessTheUserTurnedThatOff()
    {
        _plugin.Activate(_context);

        Assert.True(Shell.Close()); // hidden, not quit

        Shell.Tray!.Invoke("Minimize to tray on close", false);
        Assert.Equal("False", _context.Get(TrayIconPlugin.CloseToTrayKey));
        Assert.False(Shell.Close()); // quits
    }

    [Fact]
    public void AHiddenWindowIsShownOnActivationAndWhenThePluginGoes()
    {
        Shell.IsVisible = false;
        _plugin.Activate(_context);
        Assert.True(Shell.IsVisible);

        Shell.Hide();
        _plugin.Deactivate();
        Assert.True(Shell.IsVisible); // never hidden without an icon
        Assert.True(Shell.Tray!.Disposed);
        Assert.False(Shell.HasClosingHandlers);
    }

    [Fact]
    public void WithoutANotificationAreaNothingChanges()
    {
        Shell.HasTray = false;
        _plugin.Activate(_context);

        Assert.False(Shell.Close());
        Assert.False(Shell.HasClosingHandlers);
    }
}

/// <summary>liferea's libnotify plugin.</summary>
public sealed class NotificationsPluginTests
{
    private readonly FakeContext _context = new();
    private readonly NotificationsPlugin _plugin = new();

    [Fact]
    public void OneNotificationListsTheUpdatedFeeds()
    {
        _plugin.Activate(_context);

        _context.RaiseSubscriptionUpdated("Daily News");
        _context.RaiseSubscriptionUpdated("News"); // liferea took it for a duplicate of "Daily News"
        _context.RaiseSubscriptionUpdated("Daily News");

        Assert.Equal([("Feed Updates", "Daily News", 0u, 1u), ("Feed Updates", "Daily News\nNews", 1u, 1u)], _context.Shown);
    }

    [Fact]
    public void AClosedNotificationStartsOver()
    {
        _plugin.Activate(_context);
        _context.RaiseSubscriptionUpdated("A");

        _context.Close(1);
        _context.RaiseSubscriptionUpdated("B");
        _context.Close(99); // someone else's notification

        Assert.Equal(("Feed Updates", "B", 0u, 2u), _context.Shown[^1]);
        Assert.Equal(["B"], _plugin.Titles);
    }

    [Fact]
    public void UntitledFeedsAndDesktopsWithoutNotificationsShowNothing()
    {
        _plugin.Activate(_context);
        _context.RaiseSubscriptionUpdated(string.Empty);
        Assert.Empty(_context.Shown);

        FakeContext plain = new(withDesktop: false);
        new NotificationsPlugin().Activate(plain);
        Assert.False(plain.HasSubscriptionHandlers);
    }

    [Fact]
    public void DeactivatingStopsListening()
    {
        _plugin.Activate(_context);
        _plugin.Deactivate();

        Assert.False(_context.HasSubscriptionHandlers);
    }
}

/// <summary>liferea's libsecret plugin.</summary>
public sealed class KeyringPluginTests
{
    private readonly FakeContext _context = new();
    private readonly KeyringPlugin _plugin = new();

    [Fact]
    public async Task ALoginIsStoredAndFoundAgain()
    {
        _plugin.Activate(_context);

        await _plugin.StoreAsync("abc", new PluginCredentials("jane", "p@@@ss"), TestContext.Current.CancellationToken);

        Assert.Equal(new PluginCredentials("jane", "p@@@ss"), await _plugin.QueryAsync("abc", TestContext.Current.CancellationToken)); // liferea's "@@@" format broke here
        Assert.Equal("Crea subscription abc", _context.Keyring["subscription:abc"].Label);
        Assert.Null(await _plugin.QueryAsync("other", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EmptyCredentialsRemoveTheLogin()
    {
        _plugin.Activate(_context);
        await _plugin.StoreAsync("abc", new PluginCredentials("jane", "secret"), TestContext.Current.CancellationToken);

        await _plugin.StoreAsync("abc", new PluginCredentials(null, string.Empty), TestContext.Current.CancellationToken);

        Assert.Empty(_context.Keyring);
    }

    [Fact]
    public async Task ForeignSecretsAndMissingKeyringsGiveNothing()
    {
        _plugin.Activate(_context);
        _context.Keyring["subscription:abc"] = ("x", "jane@@@secret");
        Assert.Null(await _plugin.QueryAsync("abc", TestContext.Current.CancellationToken));

        KeyringPlugin unavailable = new();
        unavailable.Activate(new FakeContext(withDesktop: false));
        Assert.Null(await unavailable.QueryAsync("abc", TestContext.Current.CancellationToken));
        await unavailable.StoreAsync("abc", new PluginCredentials("a", "b"), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TheSecretIsJson()
    {
        _plugin.Activate(_context);
        await _plugin.StoreAsync("abc", new PluginCredentials("jane", "secret"), TestContext.Current.CancellationToken);

        using JsonDocument json = JsonDocument.Parse(_context.Keyring["subscription:abc"].Secret);
        Assert.Equal(("jane", "secret"), (json.RootElement.GetProperty("Username").GetString(), json.RootElement.GetProperty("Password").GetString()));
    }
}

/// <summary>liferea's open-website plugin.</summary>
public sealed class OpenWebsitePluginTests
{
    [Fact]
    public void ToolsDiscoverFeedsOpensTheFinderInATab()
    {
        FakeContext context = new();
        new OpenWebsitePlugin().Activate(context);

        PluginAction action = Assert.Single(context.MenuItems);
        Assert.Equal("Discover Feeds", action.Label);
        action.Invoke();

        Assert.Equal(["tab https://lwindolf.github.io/rss-finder/ Discover Feeds"], context.FakeShell.Calls);
    }
}

/// <summary>liferea's add-bookmark-site plugin.</summary>
public sealed class AddBookmarkSitePluginTests(HeadlessSession headless)
{
    private readonly FakeContext _context = new();
    private readonly AddBookmarkSitePlugin _plugin = new();

    [Fact]
    public void ASavedSiteIsAddedAndChosenNowAndAtTheNextStart()
    {
        _plugin.Activate(_context);

        Assert.True(_plugin.Save("Mine", "https://mine.example/add?u={url}&t={title}"));
        Assert.Equal("Mine", _context.SelectedSite);

        AddBookmarkSitePlugin later = new();
        FakeContext restarted = new();
        restarted.Set(AddBookmarkSitePlugin.NameKey, "Mine");
        restarted.Set(AddBookmarkSitePlugin.UrlKey, "https://mine.example/add?u={url}");
        later.Activate(restarted);
        Assert.Contains(restarted.Sites, static site => site.Name == "Mine");
        Assert.Equal("Mine", restarted.SelectedSite);
    }

    [Fact]
    public void UnusableSitesAreRefusedAndARenamedOneReplacesTheOld()
    {
        _plugin.Activate(_context);

        Assert.False(_plugin.Save(" ", "https://x.example/?u={url}"));
        Assert.False(_plugin.Save("Bad", "https://x.example/?t={title}"));
        Assert.Null(_context.Get(AddBookmarkSitePlugin.NameKey)); // nothing unusable is kept
        _plugin.Save("First", "https://x.example/?u={url}");
        _plugin.Save("Second", "https://y.example/?u={url}");

        Assert.DoesNotContain(_context.Sites, static site => site.Name == "First");
        _plugin.Deactivate();
        Assert.DoesNotContain(_context.Sites, static site => site.Name == "Second");
    }

    [Fact]
    public Task TheSettingsViewShowsTheSite() => headless.Session.Dispatch(() =>
    {
        _plugin.Activate(_context);
        _plugin.Save("Mine", "https://mine.example/?u={url}");

        StackPanel view = Assert.IsType<StackPanel>(_plugin.CreateConfigureView());

        Assert.Equal(["Mine", "https://mine.example/?u={url}"], view.Children.OfType<TextBox>().Select(static box => box.Text));
        return true;
    }, TestContext.Current.CancellationToken);
}

/// <summary>liferea's getfocus plugin.</summary>
public sealed class GetFocusPluginTests(HeadlessSession headless)
{
    [Fact]
    public Task TheFeedListIsDimmedUntilThePointerIsOverIt() => headless.Session.Dispatch(() =>
    {
        FakeContext context = new();
        Border feedList = new();
        context.FakeShell.FeedListView = feedList;
        GetFocusPlugin plugin = new();

        plugin.Activate(context);
        Assert.Equal(0.3, feedList.Opacity, 3);
        plugin.Enter();
        Assert.Equal(1, feedList.Opacity, 3);
        plugin.Leave();
        Assert.Equal(0.3, feedList.Opacity, 3);

        plugin.SetOpacity(0.6);
        Assert.Equal(0.6, feedList.Opacity, 3);
        Assert.Equal("0.6", context.Get(GetFocusPlugin.OpacityKey));
        plugin.SetOpacity(0);
        Assert.Equal(0.05, feedList.Opacity, 3);

        plugin.Deactivate();
        Assert.Equal(1, feedList.Opacity, 3);
        return true;
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task AStoredOpacityIsUsed() => headless.Session.Dispatch(() =>
    {
        FakeContext context = new();
        context.Set(GetFocusPlugin.OpacityKey, "0.5");
        Border feedList = new();
        context.FakeShell.FeedListView = feedList;

        new GetFocusPlugin().Activate(context);

        Assert.Equal(0.5, feedList.Opacity, 3);
        return true;
    }, TestContext.Current.CancellationToken);
}

/// <summary>liferea's download manager.</summary>
public sealed class DownloadManagerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("crea-downloads-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("https://a.example/media/episode.mp3", "episode.mp3")]
    [InlineData("https://a.example/media/my%20show.mp3?x=1", "my show.mp3")]
    [InlineData("https://a.example/..%2F..%2Fetc%2Fpasswd", "passwd")]
    [InlineData("https://a.example/a%5C..%5Cb.txt", "b.txt")]
    [InlineData("https://a.example/c%3A%2Fcon%3Fx.txt", "con_x.txt")]
    public void FileNamesStayInTheFolder(string url, string expected)
    {
        string? path = DownloadQueue.SafeFileName(_folder, url, static _ => false);

        Assert.Equal(Path.Combine(_folder, expected), path);
        Assert.Equal(_folder, Path.GetDirectoryName(path));
    }

    [Theory]
    [InlineData("https://a.example/")]
    [InlineData("https://a.example/..")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://a.example/file.txt")]
    public void AddressesWithoutAFileNameOrNotOnTheWebAreRefused(string url)
    {
        Assert.Null(DownloadQueue.SafeFileName(_folder, url, static _ => false));
    }

    [Fact]
    public void TakenNamesAreNumbered()
    {
        HashSet<string> taken = [Path.Combine(_folder, "a.mp3"), Path.Combine(_folder, "a_1.mp3")];

        Assert.Equal(Path.Combine(_folder, "a_2.mp3"), DownloadQueue.SafeFileName(_folder, "https://x.example/a.mp3", taken.Contains));
    }

    [Fact]
    public async Task FilesAreSavedAndFailuresReported()
    {
        File.WriteAllText(Path.Combine(_folder, "file.bin"), "existing");
        using DownloadQueue queue = new(new FakeHandler(), () => _folder, static action => action());

        Download saved = queue.Start("https://files.example/file.bin");
        Download missing = queue.Start("https://files.example/missing.bin");
        Download nameless = queue.Start("https://files.example/");
        await queue.WhenIdleAsync();

        Assert.Equal((DownloadState.Finished, 1d), (saved.State, saved.Fraction));
        Assert.Equal(Path.Combine(_folder, "file_1.bin"), saved.FileName); // never overwrites
        Assert.Equal(new string('x', 200_000), File.ReadAllText(saved.FileName!));
        Assert.Equal("existing", File.ReadAllText(Path.Combine(_folder, "file.bin")));
        Assert.Equal((DownloadState.Failed, "HTTP 404"), (missing.State, missing.Error));
        Assert.Equal(DownloadState.Failed, nameless.State);

        queue.Clear();
        Assert.Empty(queue.Downloads);
    }

    [Fact]
    public async Task ABrokenDownloadLeavesNoPartialFile()
    {
        using DownloadQueue queue = new(new BrokenHandler(), () => _folder, static action => action());

        Download broken = queue.Start("https://files.example/broken.bin");
        await queue.WhenIdleAsync();

        Assert.Equal(DownloadState.Failed, broken.State);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    [Fact]
    public async Task AFileThatAppearsDuringTheDownloadIsKept()
    {
        GatedHandler handler = new();
        using DownloadQueue queue = new(handler, () => _folder, static action => action());

        Download download = queue.Start("https://files.example/race.bin");
        await handler.WaitForAsync(1);
        string other = Path.Combine(_folder, "race.bin");
        File.WriteAllText(other, "someone else's"); // created after the name was chosen
        handler.Release();
        await queue.WhenIdleAsync();

        Assert.Equal("someone else's", File.ReadAllText(other));
        Assert.Equal((DownloadState.Finished, Path.Combine(_folder, "race_1.bin")), (download.State, download.FileName));
        Assert.Equal("ok", File.ReadAllText(download.FileName!));
    }

    [Fact]
    public async Task NoMoreThanThreeRunAtOnce()
    {
        GatedHandler handler = new();
        using DownloadQueue queue = new(handler, () => _folder, static action => action());

        Download[] downloads = [.. Enumerable.Range(1, 5).Select(index => queue.Start($"https://files.example/{index}.bin"))];
        await handler.WaitForAsync(3);
        await Task.Delay(200, TestContext.Current.CancellationToken);

        Assert.Equal(3, handler.Started);
        Assert.Equal(2, downloads.Count(static download => download.State == DownloadState.Pending));
        handler.Release();
        await queue.WhenIdleAsync();
        Assert.All(downloads, static download => Assert.Equal(DownloadState.Finished, download.State));
    }

    [Fact]
    public async Task ThePluginDownloadsIntoTheChosenFolderAndAddsToolsDownloads()
    {
        FakeContext context = new() { DownloadsDirectory = _folder };
        DownloadManagerPlugin plugin = new() { Handler = static () => new FakeHandler(), Post = static action => action() };
        plugin.Activate(context);

        Assert.Equal("Downloads", Assert.Single(context.MenuItems).Label);
        string chosen = Directory.CreateDirectory(Path.Combine(_folder, "chosen")).FullName;
        context.Set(DownloadManagerPlugin.FolderKey, chosen);
        plugin.Download("https://files.example/file.bin");
        await plugin.Queue!.WhenIdleAsync();

        Assert.True(File.Exists(Path.Combine(chosen, "file.bin")));
        context.Set(DownloadManagerPlugin.FolderKey, Path.Combine(_folder, "gone"));
        Assert.Equal(_folder, plugin.Folder); // a missing folder falls back to the downloads folder
        plugin.Deactivate();
        Assert.Null(plugin.Queue);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("file.bin", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', 200_000)) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>Sends part of a body, then loses the connection.</summary>
    private sealed class BrokenHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream()) });

        private sealed class BrokenStream : Stream
        {
            private bool _sent;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => 0; set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_sent)
                {
                    throw new IOException("Connection reset.");
                }

                _sent = true;
                buffer.AsSpan(offset, Math.Min(count, 10)).Fill((byte)'x');
                return Math.Min(count, 10);
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }

    private sealed class GatedHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _started;

        public int Started => Volatile.Read(ref _started);

        public void Release() => _gate.TrySetResult();

        public async Task WaitForAsync(int count)
        {
            while (Started < count)
            {
                await Task.Delay(20);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _started);
            await _gate.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") };
        }
    }
}
