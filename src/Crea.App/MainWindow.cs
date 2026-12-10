using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using Xilium.CefGlue.Avalonia;

namespace Crea.App;

/// <summary>
/// Phase 0 spike window: proves that Chromium (CefGlue) renders inside Avalonia on this platform.
/// It shows a YouTube-style item with a thumbnail and a description, the case AGENT.md requires.
/// The real main window replaces this in the UI shell phase.
/// </summary>
public sealed class MainWindow : Window
{
    private const string SpikeHtml = """
        <!DOCTYPE html>
        <html><head><meta charset="utf-8"><title>Crea spike</title>
        <style>body{font-family:sans-serif;margin:2em} img{max-width:480px;display:block}</style></head>
        <body>
          <h1 id="engine">Crea: Chromium inside Avalonia</h1>
          <img alt="thumbnail" src="data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='480' height='270'><rect width='480' height='270' fill='%23c00'/><polygon points='200,95 200,175 270,135' fill='white'/></svg>">
          <p id="description">Video description text is rendered below the thumbnail.</p>
          <script>document.getElementById('engine').textContent += ' (' + navigator.userAgent.match(/Chrome\/[\d.]+/) + ')';</script>
        </body></html>
        """;

    /// <summary>Creates the spike window hosting one browser control.</summary>
    public MainWindow()
    {
        Title = "Crea";
        Width = 900;
        Height = 650;

        AvaloniaCefBrowser browser = new()
        {
            Address = "data:text/html;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(SpikeHtml)),
        };
        // CefGlue raises its events on Chromium's thread; UI changes must go through the dispatcher.
        browser.TitleChanged += (_, title) => Dispatcher.UIThread.Post(() => Title = "Crea – " + title);
        Content = browser;
    }
}
