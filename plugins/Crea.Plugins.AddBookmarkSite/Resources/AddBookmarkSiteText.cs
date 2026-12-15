using System.Globalization;
using System.Resources;

namespace Crea.Plugins.AddBookmarkSite.Resources;

/// <summary>The plugin's user-visible strings, in Crea's language (English when there is no translation).</summary>
internal static class AddBookmarkSiteText
{
    private static readonly ResourceManager Manager = new("Crea.Plugins.AddBookmarkSite.Resources.AddBookmarkSiteStrings", typeof(AddBookmarkSiteText).Assembly);

    /// <summary>A string by name.</summary>
    /// <param name="name">The resource name.</param>
    /// <returns>The string.</returns>
    public static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? throw new MissingManifestResourceException($"Missing string '{name}'.");

    /// <summary>A formatted string by name.</summary>
    /// <param name="name">The resource name.</param>
    /// <param name="args">The values.</param>
    /// <returns>The string.</returns>
    public static string Format(string name, params object?[] args) => string.Format(CultureInfo.CurrentCulture, Get(name), args);
}
