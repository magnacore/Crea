using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using Crea.App.Resources;
using Crea.Presentation;
using Crea.Rendering;
using Xilium.CefGlue;
using Xilium.CefGlue.Avalonia;
using Xilium.CefGlue.Common.Handlers;

namespace Crea.App.Web;

/// <summary>
/// <see cref="IWebContentView"/> over bundled Chromium (CefGlue). Navigation is decided on
/// Chromium's thread from immutable state; everything the window must do is posted to the UI thread.
/// </summary>
public sealed class CefWebContentView : IWebContentView
{
    private static readonly object LiveGate = new();
    private static int s_live;

    private readonly AvaloniaCefBrowser _browser = new();
    private double _zoom = 1.0;
    private PageTheme _theme = PageTheme.Dark;
    private volatile string? _allowed;
    private volatile bool _showingOwnPage;
    private double? _restoreScroll;
    private CefBrowser? _cef;

    private ContextMenu? _openMenu;

    /// <summary>Creates the view.</summary>
    /// <param name="allowJavaScript">Whether pages may run scripts (Crea's own pages always need them; web pages follow <c>disable-javascript</c>). Chromium fixes this when the browser is created.</param>
    public CefWebContentView(bool allowJavaScript = true)
    {
        Configure(_browser.Settings, allowJavaScript);

        // An empty browser paints white; it stays hidden until it has something to show.
        _browser.IsVisible = false;
        _browser.RequestHandler = new NavigationHandler(this);
        _browser.LifeSpanHandler = new PopupHandler(this);
        _browser.ContextMenuHandler = new MenuHandler(this);
        _browser.KeyboardHandler = new KeyHandler(this);
        _browser.FocusHandler = new FocusPolicy();
        _browser.DownloadHandler = new DownloadPolicy(url => PostMenu(WebMenuCommand.SaveLink, url));
        _browser.BrowserInitialized += () => Dispatcher.UIThread.Post(ApplyZoom);
        _browser.TitleChanged += (_, title) => Dispatcher.UIThread.Post(() => TitleChanged?.Invoke(this, title));
        _browser.AddressChanged += (_, address) => Dispatcher.UIThread.Post(() => AddressChanged?.Invoke(this, address));
        _browser.LoadingStateChange += (_, state) => Dispatcher.UIThread.Post(() => LoadingChanged?.Invoke(this, (state.IsLoading, state.CanGoBack, state.CanGoForward)));
        // Chromium keeps zoom per host: a page on another host (the first item after the start, any
        // web page) would open at 100 %. Each main frame load gets the view's zoom again.
        _browser.LoadStart += (_, state) =>
        {
            if (state.Frame.IsMain)
            {
                Dispatcher.UIThread.Post(ApplyZoom);
            }
        };
        _browser.LoadEnd += (_, state) =>
        {
            if (state.Frame.IsMain)
            {
                Dispatcher.UIThread.Post(ApplyZoom);
                Dispatcher.UIThread.Post(RestoreScroll);
            }
        };
    }

    /// <inheritdoc />
    public event EventHandler<WebLinkRequest>? LinkRequested;

    /// <inheritdoc />
    public event EventHandler<string>? SubscribeRequested;

    /// <inheritdoc />
    public event EventHandler<WebMenuRequest>? MenuCommand;

    /// <inheritdoc />
    public event EventHandler<(string Key, ChordModifiers Modifiers)>? KeyPressed;

    /// <inheritdoc />
    public event EventHandler? CloseRequested;

    /// <inheritdoc />
    public event EventHandler<string>? TitleChanged;

    /// <inheritdoc />
    public event EventHandler<string>? AddressChanged;

    /// <inheritdoc />
    public event EventHandler<(bool IsLoading, bool CanGoBack, bool CanGoForward)>? LoadingChanged;

    /// <inheritdoc />
    public Control Control => _browser;

    /// <inheritdoc />
    public bool LoadsLinksItself { get; init; }

    /// <inheritdoc />
    public Func<string, ChordModifiers, bool>? KeyFilter { get; set; }

    /// <inheritdoc />
    public double Zoom
    {
        get => _zoom;
        set
        {
            _zoom = value;
            ApplyZoom();
        }
    }

    /// <inheritdoc />
    public PageTheme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            ApplyTheme();
        }
    }

    /// <inheritdoc />
    public void ShowPage(string url, bool keepScroll)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (keepScroll && _browser.IsBrowserInitialized)
        {
            _ = ShowKeepingScrollAsync(url);
            return;
        }

        Load(url);
    }

    /// <inheritdoc />
    public void Navigate(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        Load(url);
    }

    /// <inheritdoc />
    public void RunScript(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (_browser.IsBrowserInitialized)
        {
            _browser.ExecuteJavaScript(code, "about:blank", 1);
        }
    }

    /// <inheritdoc />
    public void GoBack() => _browser.GoBack();

    /// <inheritdoc />
    public void GoForward() => _browser.GoForward();

    /// <inheritdoc />
    public void Reload() => _browser.Reload(ignoreCache: false);

    /// <inheritdoc />
    public async Task<bool> ScrollPageAsync()
    {
        if (!_browser.IsJavascriptEngineInitialized)
        {
            return false;
        }

        try
        {
            // liferea_browser_scroll: at the end of the page, report it so the next unread item follows.
            return await _browser.EvaluateJavaScript<bool>(
                "(function(){var d=document.scrollingElement||document.documentElement;if(window.scrollY+window.innerHeight>=d.scrollHeight-1)return false;window.scrollBy(0,window.innerHeight*0.9);return true;})()",
                timeout: TimeSpan.FromSeconds(2)).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is TaskCanceledException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _browser.Dispose();

    /// <summary>
    /// Waits until Chromium has closed every browser. Closing is asynchronous, and shutting
    /// Chromium down while a browser is still closing crashes the process (and leaves its cache).
    /// </summary>
    /// <param name="timeout">How long to wait.</param>
    /// <returns>Whether every browser closed in time.</returns>
    public static bool WaitForAllClosed(TimeSpan timeout)
    {
        DateTime end = DateTime.UtcNow + timeout;
        lock (LiveGate)
        {
            while (s_live > 0)
            {
                TimeSpan left = end - DateTime.UtcNow;
                if (left <= TimeSpan.Zero || !Monitor.Wait(LiveGate, left))
                {
                    return s_live == 0;
                }
            }

            return true;
        }
    }

    private static void BrowserCreated()
    {
        lock (LiveGate)
        {
            s_live++;
        }
    }

    private static void BrowserClosed()
    {
        lock (LiveGate)
        {
            s_live--;
            Monitor.PulseAll(LiveGate);
        }
    }

    private static bool IsOwnPage(string url) => url.StartsWith(WebContentServer.PageBaseUrl, StringComparison.OrdinalIgnoreCase);

    private void Load(string url)
    {
        _browser.IsVisible = true;
        _allowed = url;
        _showingOwnPage = IsOwnPage(url);
        _browser.Address = url;
    }

    private async Task ShowKeepingScrollAsync(string url)
    {
        try
        {
            _restoreScroll = await _browser.EvaluateJavaScript<double>("window.scrollY", timeout: TimeSpan.FromSeconds(1)).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is TaskCanceledException or InvalidOperationException)
        {
            _restoreScroll = null;
        }

        Load(url);
    }

    private void RestoreScroll()
    {
        if (_restoreScroll is double y)
        {
            _restoreScroll = null;
            _browser.ExecuteJavaScript("window.scrollTo(0," + y.ToString(CultureInfo.InvariantCulture) + ");", "about:blank", 1);
        }
    }

    /// <summary>
    /// The browser's settings: scripts as asked; no zoom bubble. Chromium shows its zoom bubble
    /// whenever a page's zoom is set from code, and Crea sets it on every page load (zoom is per
    /// host), so the bubble popped up at every click and could swallow the context menu; liferea's
    /// WebKit view showed nothing.
    /// </summary>
    /// <param name="settings">The browser's settings, before the browser is created.</param>
    /// <param name="allowJavaScript">Whether pages may run scripts.</param>
    internal static void Configure(CefBrowserSettings settings, bool allowJavaScript)
    {
        settings.JavaScript = allowJavaScript ? CefState.Enabled : CefState.Disabled;
        settings.ChromeZoomBubble = CefState.Disabled;
    }

    /// <summary>Chromium's zoom level for a zoom factor: the factor is 1.2 to the power of the level.</summary>
    /// <param name="zoom">The factor (1 is 100 %).</param>
    /// <returns>The level (0 is 100 %).</returns>
    internal static double ChromiumZoomLevel(double zoom) => Math.Log(zoom) / Math.Log(1.2);

    private void ApplyZoom()
    {
        if (_browser.IsBrowserInitialized)
        {
            double level = ChromiumZoomLevel(_zoom);
            if (Math.Abs(_browser.ZoomLevel - level) > 1e-6)
            {
                _browser.ZoomLevel = level;
            }
        }
    }

    /// <summary>Makes web pages see Crea's theme as <c>prefers-color-scheme</c> (Crea's own pages use <c>data-theme</c>); runs on Chromium's UI thread.</summary>
    private void ApplyTheme()
    {
        if (Volatile.Read(ref _cef) is CefBrowser browser)
        {
            PageTheme theme = _theme;
            CefRuntime.PostTask(CefThreadId.UI, new ActionTask(() => EmulateColorScheme(browser, theme)));
        }
    }

    /// <summary>Chromium's first navigation hands over the browser; the theme is applied before the page renders.</summary>
    private void Capture(CefBrowser browser)
    {
        if (Volatile.Read(ref _cef) is null)
        {
            Volatile.Write(ref _cef, browser);
            EmulateColorScheme(browser, _theme);
        }
    }

    private static void EmulateColorScheme(CefBrowser browser, PageTheme theme)
    {
        using CefDictionaryValue feature = CefDictionaryValue.Create();
        feature.SetString("name", "prefers-color-scheme");
        feature.SetString("value", theme == PageTheme.Dark ? "dark" : "light");
        using CefListValue features = CefListValue.Create();
        features.SetDictionary(0, feature);
        using CefDictionaryValue parameters = CefDictionaryValue.Create();
        parameters.SetList("features", features);
        browser.GetHost().ExecuteDevToolsMethod(0, "Emulation.setEmulatedMedia", parameters);
    }

    /// <summary>
    /// Decides a navigation on Chromium's thread. Crea's own loads pass; <c>feed:</c> subscribes;
    /// browser tabs load everything else; the item view hands links the user followed (and every
    /// link out of Crea's own pages) to the window, which applies liferea's link policy.
    /// </summary>
    private bool Intercept(string url, bool userGesture)
    {
        if (url == _allowed || IsOwnPage(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("devtools:", StringComparison.OrdinalIgnoreCase))
        {
            _allowed = null;
            _showingOwnPage = IsOwnPage(url);
            return false;
        }

        if (url.StartsWith("feed:", StringComparison.OrdinalIgnoreCase))
        {
            Dispatcher.UIThread.Post(() => SubscribeRequested?.Invoke(this, url));
            return true;
        }

        if (LoadsLinksItself || !(userGesture || _showingOwnPage))
        {
            _showingOwnPage = false;
            return false;
        }

        Dispatcher.UIThread.Post(() => LinkRequested?.Invoke(this, new WebLinkRequest(url, NewTab: false)));
        return true;
    }

    private void RequestNewTab(string url) =>
        Dispatcher.UIThread.Post(() => LinkRequested?.Invoke(this, new WebLinkRequest(url, NewTab: true)));

    /// <summary>
    /// An Avalonia menu of web menu entries: choosing one calls <paramref name="choose"/> with its
    /// command; closing it without a choice calls <paramref name="cancel"/>. Exactly one of the two
    /// is called, once (Chromium waits for the answer).
    /// </summary>
    /// <param name="entries">The entries.</param>
    /// <param name="choose">Runs the chosen command.</param>
    /// <param name="cancel">Tells Chromium nothing was chosen.</param>
    /// <returns>The menu, not yet open.</returns>
    internal static ContextMenu BuildMenu(IReadOnlyList<WebMenuEntry> entries, Action<int> choose, Action cancel)
    {
        bool answered = false;
        ContextMenu menu = new();
        foreach (WebMenuEntry entry in entries)
        {
            if (entry.IsSeparator)
            {
                menu.Items.Add(new Separator());
                continue;
            }

            MenuItem item = new() { Header = entry.Label };
            int command = entry.CommandId;
            item.Click += (_, _) =>
            {
                if (!answered)
                {
                    answered = true;
                    choose(command);
                }
            };
            menu.Items.Add(item);
        }

        menu.Closed += (_, _) =>
        {
            if (!answered)
            {
                answered = true;
                cancel();
            }
        };
        return menu;
    }

    /// <summary>Opens the web menu at a point of the browser (Chromium's view coordinates); one menu at a time.</summary>
    private void ShowContextMenu(IReadOnlyList<WebMenuEntry> entries, int x, int y, Action<int> choose, Action cancel)
    {
        _openMenu?.Close();
        if (entries.Count == 0)
        {
            cancel();
            return;
        }

        ContextMenu menu = BuildMenu(entries, choose, cancel);
        menu.Placement = PlacementMode.AnchorAndGravity;
        menu.PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.TopLeft;
        menu.PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.BottomRight;
        menu.PlacementRect = new Avalonia.Rect(x, y, 1, 1);
        menu.Closed += (_, _) => _openMenu = _openMenu == menu ? null : _openMenu;
        _openMenu = menu;
        menu.Open(_browser);
    }

    private void PostMenu(WebMenuCommand command, string? link) =>
        Dispatcher.UIThread.Post(() => MenuCommand?.Invoke(this, new WebMenuRequest(command, link)));

    private sealed class NavigationHandler(CefWebContentView owner) : RequestHandler
    {
        protected override bool OnBeforeBrowse(CefBrowser browser, CefFrame frame, CefRequest request, bool userGesture, bool isRedirect)
        {
            owner.Capture(browser);
            return frame.IsMain && !isRedirect && owner.Intercept(request.Url, userGesture);
        }

        protected override bool OnOpenUrlFromTab(CefBrowser browser, CefFrame frame, string targetUrl, CefWindowOpenDisposition targetDisposition, bool userGesture)
        {
            if (targetDisposition is CefWindowOpenDisposition.NewBackgroundTab or CefWindowOpenDisposition.NewForegroundTab or CefWindowOpenDisposition.NewWindow or CefWindowOpenDisposition.NewPopup)
            {
                owner.RequestNewTab(targetUrl);
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Chromium runs in its own native windows, so keys pressed in a page never pass through
    /// Avalonia: Crea's keys are taken here, before the page sees them, and handed to the window.
    /// </summary>
    private sealed class KeyHandler(CefWebContentView owner) : KeyboardHandler
    {
        protected override bool OnPreKeyEvent(CefBrowser browser, CefKeyEvent keyEvent, IntPtr os_event, out bool isKeyboardShortcut)
        {
            isKeyboardShortcut = false;
            if (keyEvent.EventType != CefKeyEventType.RawKeyDown || VirtualKeys.NameOf(keyEvent.WindowsKeyCode) is not string key)
            {
                return false;
            }

            // Chromium closes its own native window on Alt+F4, which crashes Avalonia's window around it.
            if (key == "F4" && (keyEvent.Modifiers & (CefEventFlags.AltDown | CefEventFlags.ControlDown | CefEventFlags.ShiftDown | CefEventFlags.CommandDown)) == CefEventFlags.AltDown)
            {
                Dispatcher.UIThread.Post(() => owner.CloseRequested?.Invoke(owner, EventArgs.Empty));
                return true;
            }

            if (owner.KeyFilter is not Func<string, ChordModifiers, bool> filter)
            {
                return false;
            }

            ChordModifiers modifiers = (keyEvent.Modifiers.HasFlag(CefEventFlags.ControlDown) ? ChordModifiers.Control : ChordModifiers.None)
                | (keyEvent.Modifiers.HasFlag(CefEventFlags.ShiftDown) ? ChordModifiers.Shift : ChordModifiers.None)
                | (keyEvent.Modifiers.HasFlag(CefEventFlags.AltDown) ? ChordModifiers.Alt : ChordModifiers.None)
                | (keyEvent.Modifiers.HasFlag(CefEventFlags.CommandDown) ? ChordModifiers.Meta : ChordModifiers.None);
            if (keyEvent.FocusOnEditableField || !filter(key, modifiers))
            {
                return false;
            }

            Dispatcher.UIThread.Post(() => owner.KeyPressed?.Invoke(owner, (key, modifiers)));
            return true;
        }
    }

    /// <summary>
    /// Chromium never takes the keyboard focus by itself. Loading a page asked for it (focus source
    /// "navigation"), so selecting an item with the mouse moved the focus into the item view and the
    /// arrow keys no longer moved through the item list; liferea's WebKit view did not do that. A click
    /// into a page still gives it the focus.
    /// </summary>
    internal sealed class FocusPolicy : FocusHandler
    {
        /// <summary>Whether Chromium may take the focus for a reason (the decision <see cref="OnSetFocus"/> makes).</summary>
        /// <param name="source">Why Chromium wants the focus.</param>
        /// <returns>True to let it.</returns>
        public static bool Allows(CefFocusSource source) => source != CefFocusSource.Navigation;

        /// <inheritdoc />
        protected override bool OnSetFocus(CefBrowser browser, CefFocusSource source)
        {
            return !Allows(source);
        }
    }

    /// <summary>
    /// liferea's download-started: Chromium never saves a file itself. A page it cannot show (or a
    /// link served as an attachment) is cancelled and its address goes to Crea's download plugin,
    /// whose window then opens, as "Save Link As" does.
    /// </summary>
    /// <param name="download">Hands an address to Crea (on a Chromium thread).</param>
    internal sealed class DownloadPolicy(Action<string> download) : DownloadHandler
    {
        /// <summary>Takes a download Chromium was about to start (what <see cref="OnBeforeDownload"/> does).</summary>
        /// <param name="originalUrl">The address that was asked for (liferea's download request).</param>
        /// <param name="url">The address after redirects.</param>
        /// <returns>Always true: Chromium's own handling (a download shelf or a cancel) never applies.</returns>
        public bool Take(string? originalUrl, string? url)
        {
            string? address = !string.IsNullOrEmpty(originalUrl) ? originalUrl : url;
            if (!string.IsNullOrEmpty(address))
            {
                download(address);
            }

            return true;
        }

        /// <inheritdoc />
        /// <remarks>The callback is never continued, so Chromium drops the download.</remarks>
        protected override bool OnBeforeDownload(CefBrowser browser, CefDownloadItem downloadItem, string suggestedName, CefBeforeDownloadCallback callback) =>
            Take(downloadItem?.OriginalUrl, downloadItem?.Url);

        /// <inheritdoc />
        protected override void OnDownloadUpdated(CefBrowser browser, CefDownloadItem downloadItem, CefDownloadItemCallback callback)
        {
            if (downloadItem.IsInProgress)
            {
                callback.Cancel(); // should Chromium start one anyway, it writes nothing
            }
        }
    }

    /// <summary>Runs an action on a Chromium thread.</summary>
    private sealed class ActionTask(Action action) : CefTask
    {
        protected override void Execute() => action();
    }

    /// <summary>New windows (target="_blank", window.open) open as tabs, as in liferea; counts live browsers for shutdown.</summary>
    private sealed class PopupHandler(CefWebContentView owner) : LifeSpanHandler
    {
        protected override void OnAfterCreated(CefBrowser browser)
        {
            BrowserCreated();
            base.OnAfterCreated(browser);
        }

        protected override void OnBeforeClose(CefBrowser browser)
        {
            base.OnBeforeClose(browser);
            BrowserClosed();
        }

        protected override bool OnBeforePopup(CefBrowser browser, CefFrame frame, int popupId, string targetUrl, string targetFrameName, CefWindowOpenDisposition targetDisposition, bool userGesture, CefPopupFeatures popupFeatures, CefWindowInfo windowInfo, ref CefClient client, CefBrowserSettings settings, ref CefDictionaryValue extraInfo, ref bool noJavascriptAccess)
        {
            if (!string.IsNullOrEmpty(targetUrl))
            {
                owner.RequestNewTab(targetUrl);
            }

            return true;
        }
    }

    /// <summary>liferea's web view popup menu: link entries, image entries, or copy and zoom.</summary>
    internal sealed class MenuHandler(CefWebContentView owner) : ContextMenuHandler
    {
        internal const int OpenLinkInTab = 26501;
        internal const int OpenLinkInBrowser = 26502;
        internal const int OpenLinkInExternalBrowser = 26503;
        internal const int CopyLink = 26504;
        internal const int ViewImage = 26505;
        internal const int CopyImage = 26506;
        internal const int SaveLink = 26507;
        internal const int SaveImage = 26508;
        internal const int Subscribe = 26509;
        internal const int Copy = 26510;
        internal const int ZoomIn = 26511;
        internal const int ZoomOut = 26512;

        /// <summary>
        /// The menu for what was right-clicked (liferea's web view menu): link entries, image
        /// entries, Save As, Subscribe; Copy and the text size elsewhere. A command id of 0 is a separator.
        /// </summary>
        /// <param name="link">The link under the pointer, or null.</param>
        /// <param name="image">The image under the pointer, or null.</param>
        /// <returns>The entries, in order.</returns>
        internal static IReadOnlyList<WebMenuEntry> Entries(string? link, string? image)
        {
            List<WebMenuEntry> entries = [];
            if (link is not null)
            {
                entries.Add(new(OpenLinkInTab, AppText.Plain("OpenLinkInTab")));
                entries.Add(new(OpenLinkInBrowser, AppText.Plain("OpenLinkInBrowser")));
                entries.Add(new(OpenLinkInExternalBrowser, AppText.Plain("OpenLinkInExternalBrowser")));
                entries.Add(WebMenuEntry.Separator);
                entries.Add(new(CopyLink, AppText.Plain("CopyLinkLocation")));
            }

            if (image is not null)
            {
                entries.Add(new(ViewImage, AppText.Plain("ViewImage")));
                entries.Add(new(CopyImage, AppText.Plain("CopyImageLocation")));
            }

            if (link is not null)
            {
                entries.Add(new(SaveLink, AppText.Plain("SaveLinkAs")));
            }

            if (image is not null)
            {
                entries.Add(new(SaveImage, AppText.Plain("SaveImageAs")));
            }

            if (link is not null)
            {
                entries.Add(WebMenuEntry.Separator);
                entries.Add(new(Subscribe, AppText.Plain("SubscribeLink")));
            }

            if (link is null && image is null)
            {
                entries.Add(new(Copy, AppText.Plain("Copy")));
                entries.Add(WebMenuEntry.Separator);
                entries.Add(new(ZoomIn, AppText.Plain("IncreaseTextSize")));
                entries.Add(new(ZoomOut, AppText.Plain("DecreaseTextSize")));
            }

            return entries;
        }

        protected override void OnBeforeContextMenu(CefBrowser browser, CefFrame frame, CefContextMenuParams state, CefMenuModel model)
        {
            model.Clear();
            foreach (WebMenuEntry entry in Entries(Link(state), Image(state)))
            {
                if (entry.IsSeparator)
                {
                    model.AddSeparator();
                }
                else
                {
                    model.AddItem(entry.CommandId, entry.Label);
                }
            }
        }

        /// <summary>
        /// Crea shows the menu itself, as an Avalonia menu at the pointer: Chromium's own native menu
        /// stopped appearing in Crea's embedded browser (it depends on Chromium's focus and windows,
        /// which Crea manages), so right-clicking an item's title offered nothing. Chromium still
        /// decides when a menu is wanted, and a chosen entry comes back through OnContextMenuCommand.
        /// </summary>
        protected override bool RunContextMenu(CefBrowser browser, CefFrame frame, CefContextMenuParams parameters, CefMenuModel model, CefRunContextMenuCallback callback)
        {
            IReadOnlyList<WebMenuEntry> entries = Entries(Link(parameters), Image(parameters));
            int x = parameters.X;
            int y = parameters.Y;
            Dispatcher.UIThread.Post(() => owner.ShowContextMenu(entries, x, y, id => callback.Continue(id, CefEventFlags.None), callback.Cancel));
            return true;
        }

        protected override bool OnContextMenuCommand(CefBrowser browser, CefFrame frame, CefContextMenuParams state, int commandId, CefEventFlags eventFlags)
        {
            string? link = Link(state);
            string? image = string.IsNullOrEmpty(state.SourceUrl) ? null : state.SourceUrl;
            switch (commandId)
            {
                case OpenLinkInTab:
                    owner.PostMenu(WebMenuCommand.OpenLinkInTab, link);
                    return true;
                case OpenLinkInBrowser:
                    owner.PostMenu(WebMenuCommand.OpenLinkInBrowser, link);
                    return true;
                case OpenLinkInExternalBrowser:
                    owner.PostMenu(WebMenuCommand.OpenLinkInExternalBrowser, link);
                    return true;
                case CopyLink:
                    owner.PostMenu(WebMenuCommand.CopyLink, link);
                    return true;
                case ViewImage:
                    owner.PostMenu(WebMenuCommand.OpenLinkInTab, image);
                    return true;
                case CopyImage:
                    owner.PostMenu(WebMenuCommand.CopyLink, image);
                    return true;
                case SaveLink:
                    owner.PostMenu(WebMenuCommand.SaveLink, link);
                    return true;
                case SaveImage:
                    owner.PostMenu(WebMenuCommand.SaveLink, image);
                    return true;
                case Subscribe:
                    owner.PostMenu(WebMenuCommand.SubscribeLink, link);
                    return true;
                case Copy:
                    frame.Copy();
                    return true;
                case ZoomIn:
                    owner.PostMenu(WebMenuCommand.ZoomIn, null);
                    return true;
                case ZoomOut:
                    owner.PostMenu(WebMenuCommand.ZoomOut, null);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The image under the pointer, or null.</summary>
        private static string? Image(CefContextMenuParams state) =>
            state.MediaType == CefContextMenuMediaType.Image && !string.IsNullOrEmpty(state.SourceUrl) ? state.SourceUrl : null;

        /// <summary>The link under the pointer; javascript: and data: links are not offered (liferea: "do not expose internal links").</summary>
        private static string? Link(CefContextMenuParams state)
        {
            string url = string.IsNullOrEmpty(state.LinkUrl) ? state.MediaType is CefContextMenuMediaType.Video or CefContextMenuMediaType.Audio ? state.SourceUrl : string.Empty : state.LinkUrl;
            return url.Length == 0 || url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? null : url;
        }
    }
}

/// <summary>One entry of the web view's context menu.</summary>
/// <param name="CommandId">The command; 0 for a separator.</param>
/// <param name="Label">What the menu shows.</param>
internal sealed record WebMenuEntry(int CommandId, string Label)
{
    /// <summary>A separator.</summary>
    public static WebMenuEntry Separator { get; } = new(0, string.Empty);

    /// <summary>Whether this is a separator.</summary>
    public bool IsSeparator => CommandId == 0;
}
