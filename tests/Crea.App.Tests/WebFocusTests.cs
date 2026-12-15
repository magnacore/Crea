using Avalonia.Controls;
using Crea.App.Web;
using Xilium.CefGlue;

namespace Crea.App.Tests;

/// <summary>Who may move the keyboard focus into a web view.</summary>
public sealed class WebFocusTests
{
    [Fact]
    public void LoadingAPageNeverTakesTheFocus()
    {
        // Selecting an item loads its page; the focus must stay in the item list so Up and Down
        // keep moving through it.
        Assert.False(CefWebContentView.FocusPolicy.Allows(CefFocusSource.Navigation));
    }

    [Fact]
    public void TheHandlerCancelsFocusFromNavigationOnly()
    {
        System.Reflection.MethodInfo onSetFocus = typeof(CefWebContentView.FocusPolicy).GetMethod("OnSetFocus", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        CefWebContentView.FocusPolicy handler = new();

        // OnSetFocus returns true to cancel the focus change.
        Assert.True((bool)onSetFocus.Invoke(handler, [null, CefFocusSource.Navigation])!);
        Assert.False((bool)onSetFocus.Invoke(handler, [null, CefFocusSource.System])!);
    }

    [Fact]
    public void TheUserCanStillFocusAPage()
    {
        Assert.True(CefWebContentView.FocusPolicy.Allows(CefFocusSource.System));
    }
}

/// <summary>Downloads Chromium would start (liferea's download-started).</summary>
public sealed class WebDownloadTests
{
    [Fact]
    public void ChromiumsDownloadsGoToCreasDownloadPluginByTheirRequestedAddress()
    {
        List<string> handed = [];
        CefWebContentView.DownloadPolicy policy = new(handed.Add);

        Assert.True(policy.Take("https://a.example/file.pdf", "https://cdn.example/file.pdf"));
        Assert.True(policy.Take(string.Empty, "https://b.example/redirected.zip"));
        Assert.True(policy.Take(null, null));
        Assert.True(policy.Take(string.Empty, string.Empty));

        Assert.Equal(["https://a.example/file.pdf", "https://b.example/redirected.zip"], handed);
    }

    [Fact]
    public void TheHandlerTakesEveryDownload()
    {
        System.Reflection.MethodInfo onBefore = typeof(CefWebContentView.DownloadPolicy).GetMethod("OnBeforeDownload", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        CefWebContentView.DownloadPolicy policy = new(static _ => { });

        // True keeps Chromium's own handling (a download shelf) away; the callback is never continued.
        Assert.True((bool)onBefore.Invoke(policy, [null, null, "file.pdf", null])!);
    }
}

/// <summary>Crea's zoom factor as Chromium's zoom level.</summary>
public sealed class WebZoomTests
{
    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(1.2, 1.0)]
    [InlineData(1.44, 2.0)]
    [InlineData(1 / 1.2, -1.0)]
    public void TheLevelIsAPowerOf1Point2(double zoom, double level) =>
        Assert.Equal(level, CefWebContentView.ChromiumZoomLevel(zoom), 6);
}

/// <summary>The browsers' settings.</summary>
public sealed class WebSettingsTests
{
    [Theory]
    [InlineData(true, CefState.Enabled)]
    [InlineData(false, CefState.Disabled)]
    public void ScriptsAsAskedAndNoZoomBubble(bool allowJavaScript, CefState scripts)
    {
        CefBrowserSettings settings = new();

        CefWebContentView.Configure(settings, allowJavaScript);

        Assert.Equal(scripts, settings.JavaScript);
        Assert.Equal(CefState.Disabled, settings.ChromeZoomBubble); // it popped up at every click (zoom is set on each load)
    }
}

/// <summary>The web view's right-click menu, drawn by Crea (Chromium's native menu stopped appearing).</summary>
public sealed class WebContextMenuTests(HeadlessSession headless)
{
    private static string[] Labels(IEnumerable<WebMenuEntry> entries) => [.. entries.Select(static entry => entry.IsSeparator ? "-" : entry.Label)];

    [Fact]
    public void ALinkOffersToOpenCopySaveAndSubscribe()
    {
        IReadOnlyList<WebMenuEntry> entries = CefWebContentView.MenuHandler.Entries("https://www.youtube.com/watch?v=abc", null);

        Assert.Equal(
            [Crea.App.Resources.AppText.Plain("OpenLinkInTab"), Crea.App.Resources.AppText.Plain("OpenLinkInBrowser"), Crea.App.Resources.AppText.Plain("OpenLinkInExternalBrowser"), "-",
             Crea.App.Resources.AppText.Plain("CopyLinkLocation"), Crea.App.Resources.AppText.Plain("SaveLinkAs"), "-", Crea.App.Resources.AppText.Plain("SubscribeLink")],
            Labels(entries));
        Assert.Equal(CefWebContentView.MenuHandler.CopyLink, entries.Single(entry => entry.Label == Crea.App.Resources.AppText.Plain("CopyLinkLocation")).CommandId);
    }

    [Fact]
    public void ElsewhereCopyAndTextSize()
    {
        Assert.Equal([Crea.App.Resources.AppText.Plain("Copy"), "-", Crea.App.Resources.AppText.Plain("IncreaseTextSize"), Crea.App.Resources.AppText.Plain("DecreaseTextSize")], Labels(CefWebContentView.MenuHandler.Entries(null, null)));
        Assert.Contains(Crea.App.Resources.AppText.Plain("CopyImageLocation"), Labels(CefWebContentView.MenuHandler.Entries(null, "https://i.ytimg.com/vi/abc/hq.jpg")));
    }

    [Fact]
    public void CreaDrawsTheMenuInsteadOfChromium()
    {
        // Without its own RunContextMenu, CefGlue lets Chromium draw a native menu, which no longer appeared.
        Assert.NotNull(typeof(CefWebContentView.MenuHandler).GetMethod("RunContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly));
    }

    [Fact]
    public Task ChoosingAnEntryAnswersChromiumOnceWithItsCommand() => headless.Run(() =>
    {
        List<int> chosen = [];
        int cancelled = 0;
        Window window = new() { Width = 300, Height = 200 };
        window.Show();
        ContextMenu menu = CefWebContentView.BuildMenu(CefWebContentView.MenuHandler.Entries("https://a.example/", null), chosen.Add, () => cancelled++);
        menu.Open(window);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        MenuItem copy = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Crea.App.Resources.AppText.Plain("CopyLinkLocation")));

        copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close(); // closing after the choice is no second answer
        copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        window.Close();

        Assert.Equal([CefWebContentView.MenuHandler.CopyLink], chosen);
        Assert.Equal(0, cancelled);
        Assert.Equal(2, menu.Items.OfType<Separator>().Count()); // the separators are drawn too
    });

    [Fact]
    public Task ClosingWithoutAChoiceCancelsOnce() => headless.Run(() =>
    {
        List<int> chosen = [];
        int cancelled = 0;
        Window window = new() { Width = 300, Height = 200 };
        window.Show();
        ContextMenu menu = CefWebContentView.BuildMenu(CefWebContentView.MenuHandler.Entries(null, null), chosen.Add, () => cancelled++);
        menu.Open(window);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        menu.Close();
        menu.Close();
        window.Close();

        Assert.Empty(chosen);
        Assert.Equal(1, cancelled);
    });
}
