using Avalonia.Controls;
using Crea.Rendering;

namespace Crea.App.Web;

/// <summary>
/// The item view of the Headlines page. liferea allowed scripts in its own pages and applied
/// <c>disable-javascript</c> only to web pages; Chromium fixes scripting per browser, so this view
/// holds one browser for Crea's pages and one for web pages and shows whichever was used last.
/// </summary>
public sealed class HeadlinesWebView : IWebContentView
{
    private readonly IWebContentView _pages;
    private IWebContentView _web;
    private readonly Panel _host = new();
    private IWebContentView _shown;

    /// <summary>Creates the view.</summary>
    /// <param name="pages">The browser for Crea's pages (scripts on).</param>
    /// <param name="web">The browser for web pages (scripts as configured).</param>
    public HeadlinesWebView(IWebContentView pages, IWebContentView web)
    {
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
        _web = web ?? throw new ArgumentNullException(nameof(web));
        _shown = pages;
        _host.Children.Add(pages.Control);
        _host.Children.Add(web.Control);
        web.Control.IsVisible = false;
        Wire(pages);
        Wire(web);
    }

    /// <inheritdoc />
    public event EventHandler<WebLinkRequest>? LinkRequested;

    /// <inheritdoc />
    public event EventHandler<string>? SubscribeRequested;

    /// <inheritdoc />
    public event EventHandler<WebMenuRequest>? MenuCommand;

    /// <inheritdoc />
    public event EventHandler<(string Key, Crea.Presentation.ChordModifiers Modifiers)>? KeyPressed;

    /// <inheritdoc />
    public event EventHandler? CloseRequested;

    /// <inheritdoc />
    public event EventHandler<string>? TitleChanged;

    /// <inheritdoc />
    public event EventHandler<string>? AddressChanged;

    /// <inheritdoc />
    public event EventHandler<(bool IsLoading, bool CanGoBack, bool CanGoForward)>? LoadingChanged;

    /// <inheritdoc />
    public Control Control => _host;

    /// <inheritdoc />
    public bool LoadsLinksItself { get; init; }

    /// <inheritdoc />
    public Func<string, Crea.Presentation.ChordModifiers, bool>? KeyFilter
    {
        get => _pages.KeyFilter;
        set
        {
            _pages.KeyFilter = value;
            _web.KeyFilter = value;
        }
    }

    /// <inheritdoc />
    public double Zoom
    {
        get => _pages.Zoom;
        set
        {
            _pages.Zoom = value;
            _web.Zoom = value;
        }
    }

    /// <inheritdoc />
    public PageTheme Theme
    {
        get => _pages.Theme;
        set
        {
            _pages.Theme = value;
            _web.Theme = value;
        }
    }

    /// <summary>
    /// Replaces the web page browser (a changed <c>disable-javascript</c>: Chromium fixes scripting
    /// when a browser is created). The caller loads the shown address again.
    /// </summary>
    /// <param name="web">The new browser.</param>
    public void ReplaceWeb(IWebContentView web)
    {
        ArgumentNullException.ThrowIfNull(web);
        bool shown = _shown == _web;
        IWebContentView old = _web;
        _host.Children.Remove(old.Control);
        old.Dispose();
        _web = web;
        web.Zoom = _pages.Zoom;
        web.Theme = _pages.Theme;
        web.KeyFilter = _pages.KeyFilter;
        Wire(web);
        _host.Children.Add(web.Control);
        web.Control.IsVisible = false;
        if (shown)
        {
            Show(_pages);
        }
    }

    /// <inheritdoc />
    public void ShowPage(string url, bool keepScroll)
    {
        Show(_pages);
        _pages.ShowPage(url, keepScroll);
    }

    /// <inheritdoc />
    public void Navigate(string url)
    {
        Show(_web);
        _web.Navigate(url);
    }

    /// <inheritdoc />
    public void RunScript(string code) => _shown.RunScript(code);

    /// <inheritdoc />
    public void GoBack() => _shown.GoBack();

    /// <inheritdoc />
    public void GoForward() => _shown.GoForward();

    /// <inheritdoc />
    public void Reload() => _shown.Reload();

    /// <inheritdoc />
    public Task<bool> ScrollPageAsync() => _shown.ScrollPageAsync();

    /// <inheritdoc />
    public void Dispose()
    {
        _pages.Dispose();
        _web.Dispose();
    }

    private void Show(IWebContentView view)
    {
        _shown = view;
        _pages.Control.IsVisible = view == _pages;
        _web.Control.IsVisible = view == _web;
    }

    private void Wire(IWebContentView view)
    {
        view.LinkRequested += (_, request) => LinkRequested?.Invoke(this, request);
        view.SubscribeRequested += (_, url) => SubscribeRequested?.Invoke(this, url);
        view.MenuCommand += (_, request) => MenuCommand?.Invoke(this, request);
        view.KeyPressed += (_, key) => KeyPressed?.Invoke(this, key);
        view.CloseRequested += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        view.TitleChanged += (_, title) => Forward(view, () => TitleChanged?.Invoke(this, title));
        view.AddressChanged += (_, address) => Forward(view, () => AddressChanged?.Invoke(this, address));
        view.LoadingChanged += (_, state) => Forward(view, () => LoadingChanged?.Invoke(this, state));
    }

    private void Forward(IWebContentView source, Action raise)
    {
        if (source == _shown)
        {
            raise();
        }
    }
}
