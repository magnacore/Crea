namespace Crea.Rendering;

/// <summary>The theme a page is drawn in: Crea's resolved light or dark theme (never Chromium's own guess).</summary>
public enum PageTheme
{
    /// <summary>Dark text on a light background.</summary>
    Light,

    /// <summary>Light text on a dark background.</summary>
    Dark,
}

/// <summary>How pages are rendered.</summary>
/// <param name="Theme">The resolved theme.</param>
/// <param name="ViewportWidth">The width of the item view in CSS pixels, for choosing among image enclosures.</param>
/// <param name="AppDirection">The UI's text direction ("ltr" or "rtl"), used for feed pages.</param>
public sealed record PageOptions(PageTheme Theme, int ViewportWidth = 1280, string AppDirection = "ltr");

/// <summary>A rendered page.</summary>
/// <param name="Kind">"item", "node", "update_monitor" or "gopher".</param>
/// <param name="Title">The document title.</param>
/// <param name="Html">The whole document.</param>
/// <param name="BaseUrl">The base URL relative links resolve against, or null.</param>
public sealed record RenderedPage(string Kind, string Title, string Html, string? BaseUrl);
