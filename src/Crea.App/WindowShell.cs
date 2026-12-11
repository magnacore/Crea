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

    /// <summary>Creates the adapter.</summary>
    /// <param name="window">The main window.</param>
    /// <param name="ui">Quits Crea.</param>
    public WindowShell(Window window, IUiServices ui)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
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
}
