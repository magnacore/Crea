using System.ComponentModel;
using Avalonia.Controls;
using Crea.Presentation;
using Crea.Sdk;

namespace Crea.App;

/// <summary>
/// The main window as plugins see it (liferea's LifereaShell): visibility, presenting, hiding,
/// quitting, and closing that a plugin may turn into hiding (close to tray), which liferea's tray
/// plugin did by taking over the shell's close handler (UI bug 20).
/// </summary>
public sealed class WindowShell : IShell
{
    private readonly Window _window;
    private readonly IUiServices _ui;
    private readonly MainViewModel _main;
    private readonly Control _feedList;

    /// <summary>Creates the adapter.</summary>
    /// <param name="window">The main window.</param>
    /// <param name="ui">Quits Crea, opens files.</param>
    /// <param name="main">The window's model (tabs).</param>
    /// <param name="feedList">The feed list's view.</param>
    public WindowShell(Window window, IUiServices ui, MainViewModel main, Control feedList)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _main = main ?? throw new ArgumentNullException(nameof(main));
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        window.Closing += (_, e) =>
        {
            if (e.IsProgrammatic)
            {
                return;
            }

            CancelEventArgs args = new();
            Closing?.Invoke(this, args);
            if (args.Cancel)
            {
                e.Cancel = true;
                window.Hide();
            }
        };
    }

    /// <inheritdoc />
    public event EventHandler<CancelEventArgs>? Closing;

    /// <inheritdoc />
    public bool IsVisible => _window.IsVisible;

    /// <inheritdoc />
    public void Present()
    {
        _window.Show();
        _window.Activate();
    }

    /// <inheritdoc />
    public void Hide() => _window.Hide();

    /// <inheritdoc />
    public void Quit() => _ui.Quit();

    /// <inheritdoc />
    public object FeedListView => _feedList;

    /// <inheritdoc />
    public ITrayIcon? CreateTrayIcon(string tooltip) => HasNotificationArea ? new AppTrayIcon(tooltip) : null;

    /// <summary>
    /// Whether the desktop shows tray icons (<see cref="Crea.Platform.NotificationArea"/>). Without one there is no
    /// icon (as in liferea), so the tray plugin cannot turn closing the window into hiding it: on a
    /// desktop with only an XEmbed tray (qtile's Systray) Crea hid itself with no way back and kept
    /// running after its window was closed.
    /// </summary>
    public bool HasNotificationArea { get; set; } = true;

    /// <inheritdoc />
    public void OpenTab(string url, string title) => _main.Tabs.Open(url, title);

    /// <inheritdoc />
    public void OpenExternally(string target) => _ui.OpenExternally(target);
}
