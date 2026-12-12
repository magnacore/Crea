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
