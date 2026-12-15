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
