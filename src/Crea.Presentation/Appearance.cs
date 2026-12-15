using Crea.Platform;
using Crea.Rendering;

namespace Crea.Presentation;

/// <summary>Crea's theme rule (AGENT.md): follow the OS; dark when the OS states no preference or cannot be read.</summary>
public static class ThemeResolver
{
    /// <summary>The theme for an OS preference.</summary>
    /// <param name="scheme">The OS preference.</param>
    /// <returns>Light only when the OS asks for light.</returns>
    public static PageTheme Resolve(OsColorScheme scheme) => scheme == OsColorScheme.Light ? PageTheme.Light : PageTheme.Dark;
}

/// <summary>The item list layout (liferea's <c>default-view-mode</c>).</summary>
public enum ViewMode
{
    /// <summary>Item list above the item view.</summary>
    Normal = 0,

    /// <summary>Item list left of the item view.</summary>
    Wide = 1,

    /// <summary>Wide when the window is wider than tall (beside the feed list), else Normal.</summary>
    Automatic = 2,
}

/// <summary>liferea's layout rule (liferea_shell_update_layout).</summary>
public static class ViewModes
{
    /// <summary>How long the window must keep its size before Automatic is decided again (liferea: 100 ms).</summary>
    public static readonly TimeSpan ResizeDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>The layout to use.</summary>
    /// <param name="mode">The chosen mode.</param>
    /// <param name="windowWidth">The window width.</param>
    /// <param name="feedListWidth">The feed list width.</param>
    /// <param name="windowHeight">The window height.</param>
    /// <returns>Normal or Wide.</returns>
    public static ViewMode Effective(ViewMode mode, double windowWidth, double feedListWidth, double windowHeight) =>
        mode == ViewMode.Automatic ? (windowWidth - feedListWidth > windowHeight ? ViewMode.Wide : ViewMode.Normal) : mode;

    /// <summary>The <c>default-view-mode</c> setting as a mode (unknown values are Normal).</summary>
    /// <param name="setting">The setting.</param>
    /// <returns>The mode.</returns>
    public static ViewMode FromSetting(int setting) => setting is >= 0 and <= 2 ? (ViewMode)setting : ViewMode.Normal;
}
