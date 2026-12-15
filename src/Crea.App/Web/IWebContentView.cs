using Avalonia.Controls;
using Crea.Rendering;

namespace Crea.App.Web;

/// <summary>A link the user followed in a web view.</summary>
/// <param name="Url">The address.</param>
/// <param name="NewTab">Whether a new tab was asked for (middle click, a new-window link).</param>
public sealed record WebLinkRequest(string Url, bool NewTab);

/// <summary>A command of a web view's context menu (liferea's web view popup).</summary>
public enum WebMenuCommand
{
    /// <summary>Open the link in a new tab.</summary>
    OpenLinkInTab,

    /// <summary>Open the link in the item view or a tab, as browsing inside the application would.</summary>
    OpenLinkInBrowser,

    /// <summary>Open the link in the external browser.</summary>
    OpenLinkInExternalBrowser,

    /// <summary>Copy the link's (or image's) address.</summary>
    CopyLink,

    /// <summary>Download the link's (or image's) target.</summary>
    SaveLink,

    /// <summary>Subscribe to the link.</summary>
    SubscribeLink,

    /// <summary>Zoom in.</summary>
    ZoomIn,

    /// <summary>Zoom out.</summary>
    ZoomOut,
}

/// <summary>A context menu command with the link it was used on.</summary>
/// <param name="Command">The command.</param>
/// <param name="LinkUrl">The link under the pointer, or null.</param>
public sealed record WebMenuRequest(WebMenuCommand Command, string? LinkUrl);

/// <summary>Creates a web view (Chromium in the app; views without a browser in headless tests).</summary>
/// <param name="allowJavaScript">Whether pages may run scripts (fixed when the view is created).</param>
/// <param name="loadsLinksItself">Whether the view follows links itself (browser tabs) instead of asking the window.</param>
/// <returns>The view.</returns>
public delegate IWebContentView WebViewFactory(bool allowJavaScript, bool loadsLinksItself);

/// <summary>
/// Crea's web view (liferea's LifereaBrowser over its web view), so the engine behind it can be
/// swapped. Every event is raised on the UI thread.
/// </summary>
public interface IWebContentView : IDisposable
{
    /// <summary>Raised when the user follows a link the view does not load by itself.</summary>
    event EventHandler<WebLinkRequest>? LinkRequested;

    /// <summary>Raised when a <c>feed:</c> link was followed.</summary>
    event EventHandler<string>? SubscribeRequested;

    /// <summary>Raised when a context menu command was chosen.</summary>
    event EventHandler<WebMenuRequest>? MenuCommand;

    /// <summary>Raised with a key Crea takes while the view has the focus (see <see cref="KeyFilter"/>).</summary>
    event EventHandler<(string Key, Crea.Presentation.ChordModifiers Modifiers)>? KeyPressed;

    /// <summary>Raised when Alt+F4 was pressed in the view: the main window closes (the engine would otherwise destroy its own window under Avalonia's).</summary>
    event EventHandler? CloseRequested;

    /// <summary>Raised when the page title changed.</summary>
    event EventHandler<string>? TitleChanged;

    /// <summary>Raised when the address changed.</summary>
    event EventHandler<string>? AddressChanged;

    /// <summary>Raised when loading starts or stops, with whether back and forward are possible.</summary>
    event EventHandler<(bool IsLoading, bool CanGoBack, bool CanGoForward)>? LoadingChanged;

    /// <summary>The control to place in the window.</summary>
    Control Control { get; }

    /// <summary>Whether every link is loaded in place (browser tabs) rather than reported (the item view).</summary>
    bool LoadsLinksItself { get; init; }

    /// <summary>
    /// Decides on the engine's thread whether Crea takes a key pressed in the view (liferea's window
    /// key handler sees keys before its web view does). Taken keys never reach the page.
    /// </summary>
    Func<string, Crea.Presentation.ChordModifiers, bool>? KeyFilter { get; set; }

    /// <summary>The zoom factor (1 = 100 %).</summary>
    double Zoom { get; set; }

    /// <summary>The colour scheme web pages see (<c>prefers-color-scheme</c>).</summary>
    PageTheme Theme { get; set; }

    /// <summary>Shows one of Crea's pages.</summary>
    /// <param name="url">The page's <c>crea://page/</c> address.</param>
    /// <param name="keepScroll">Whether to keep the scroll position (a fresh version of the same page).</param>
    void ShowPage(string url, bool keepScroll);

    /// <summary>Loads a web address.</summary>
    /// <param name="url">The address.</param>
    void Navigate(string url);

    /// <summary>Runs a script in the shown page (Crea's own pages only: the update monitor refreshes itself this way).</summary>
    /// <param name="code">The script.</param>
    void RunScript(string code);

    /// <summary>Goes back in the view's history.</summary>
    void GoBack();

    /// <summary>Goes forward in the view's history.</summary>
    void GoForward();

    /// <summary>Loads the page again.</summary>
    void Reload();

    /// <summary>Scrolls down a page (headline skimming).</summary>
    /// <returns>False when the view was already at the end.</returns>
    Task<bool> ScrollPageAsync();
}
