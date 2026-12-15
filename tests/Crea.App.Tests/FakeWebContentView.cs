using Avalonia.Controls;
using Crea.App.Web;
using Crea.Presentation;
using Crea.Rendering;

namespace Crea.App.Tests;

/// <summary>A web view without a browser, so the real main window can be built headlessly; it records what it was asked to show.</summary>
internal sealed class FakeWebContentView : IWebContentView
{
    public event EventHandler<WebLinkRequest>? LinkRequested;

    public event EventHandler<string>? SubscribeRequested;

    public event EventHandler<WebMenuRequest>? MenuCommand;

    public event EventHandler<(string Key, ChordModifiers Modifiers)>? KeyPressed;

    public event EventHandler? CloseRequested;

    public event EventHandler<string>? TitleChanged;

    public event EventHandler<string>? AddressChanged;

    public event EventHandler<(bool IsLoading, bool CanGoBack, bool CanGoForward)>? LoadingChanged;

    /// <summary>Every view the factory made, in order.</summary>
    public static List<FakeWebContentView> Created { get; } = [];

    public Control Control { get; } = new Border();

    public bool LoadsLinksItself { get; init; }

    public Func<string, ChordModifiers, bool>? KeyFilter { get; set; }

    public double Zoom { get; set; } = 1;

    public PageTheme Theme { get; set; }

    public List<string> Shown { get; } = [];

    /// <summary>The factory for <see cref="MainWindow"/>.</summary>
    public static IWebContentView Create(bool allowJavaScript, bool loadsLinksItself)
    {
        FakeWebContentView view = new() { LoadsLinksItself = loadsLinksItself };
        lock (Created)
        {
            Created.Add(view);
        }

        return view;
    }

    public void ShowPage(string url, bool keepScroll) => Shown.Add(url);

    public void Navigate(string url) => Shown.Add(url);

    public void RunScript(string code)
    {
    }

    public void GoBack()
    {
    }

    public void GoForward()
    {
    }

    public void Reload()
    {
    }

    public Task<bool> ScrollPageAsync() => Task.FromResult(false);

    public void Dispose()
    {
    }

    /// <summary>Keeps the compiler from flagging events nothing raises here.</summary>
    public void RaiseAll()
    {
        LinkRequested?.Invoke(this, new WebLinkRequest(string.Empty, false));
        SubscribeRequested?.Invoke(this, string.Empty);
        MenuCommand?.Invoke(this, new WebMenuRequest(WebMenuCommand.ZoomIn, null));
        KeyPressed?.Invoke(this, (string.Empty, ChordModifiers.None));
        CloseRequested?.Invoke(this, EventArgs.Empty);
        TitleChanged?.Invoke(this, string.Empty);
        AddressChanged?.Invoke(this, string.Empty);
        LoadingChanged?.Invoke(this, (false, false, false));
    }
}
