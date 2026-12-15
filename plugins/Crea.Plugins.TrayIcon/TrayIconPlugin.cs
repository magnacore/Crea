using System.ComponentModel;
using System.Globalization;
using Crea.Sdk;
using Crea.Plugins.TrayIcon.Resources;

namespace Crea.Plugins.TrayIcon;

/// <summary>
/// liferea's trayicon plugin: an icon in the desktop's notification area. Clicking it or "Show /
/// Hide" shows or hides the window; with "Minimize to tray on close" (<c>close-to-tray</c>, on by
/// default) closing the window hides it instead of quitting; "Quit" quits.
/// </summary>
public sealed class TrayIconPlugin : IShellPlugin
{
    /// <summary>The setting that turns closing into hiding.</summary>
    public const string CloseToTrayKey = "close-to-tray";

    private IPluginContext? _context;
    private ITrayIcon? _icon;

    /// <summary>Whether closing the window hides it (liferea's close-to-tray, default true).</summary>
    public bool CloseToTray => _context?.Settings.Get(CloseToTrayKey) is not string value || !bool.TryParse(value, out bool closeToTray) || closeToTray;

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        if (context.Shell is not IShell shell || shell.CreateTrayIcon("Crea") is not ITrayIcon icon)
        {
            return; // no notification area: liferea gave up the same way
        }

        _icon = icon;
        icon.AddItem(TrayIconText.Get("ShowHide"), ToggleWindow);
        icon.AddCheckItem(TrayIconText.Get("MinimizeOnClose"), CloseToTray, value => context.Settings.Set(CloseToTrayKey, value.ToString(CultureInfo.InvariantCulture)));
        icon.AddItem(TrayIconText.Get("Quit"), shell.Quit);
        icon.Clicked += (_, _) => ToggleWindow();
        shell.Closing += OnClosing;

        // liferea showed the window on activation so it could not stay hidden without an icon.
        if (!shell.IsVisible)
        {
            shell.Present();
        }
    }

    /// <inheritdoc />
    public void Deactivate()
    {
        if (_context?.Shell is IShell shell)
        {
            shell.Closing -= OnClosing;
            if (!shell.IsVisible)
            {
                shell.Present(); // the window must not stay hidden without the icon
            }
        }

        _icon?.Dispose();
        _icon = null;
        _context = null;
    }

    /// <summary>Shows a hidden window or hides a shown one (liferea's on_toggle_visibility).</summary>
    public void ToggleWindow()
    {
        if (_context?.Shell is not IShell shell)
        {
            return;
        }

        if (shell.IsVisible)
        {
            shell.Hide();
        }
        else
        {
            shell.Present();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e) => e.Cancel = CloseToTray;
}
