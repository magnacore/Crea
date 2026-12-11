using System.Globalization;
using System.Resources;

namespace Crea.App.Resources;

/// <summary>Looks up Crea.App's localizable strings (Resources/AppStrings*.resx).</summary>
public static class AppText
{
    private static readonly ResourceManager Manager = new("Crea.App.Resources.AppStrings", typeof(AppText).Assembly);

    /// <summary>Returns the string <paramref name="name"/> formatted with <paramref name="args"/> in the current UI culture.</summary>
    /// <param name="name">The resource name.</param>
    /// <param name="args">Format arguments.</param>
    /// <returns>The localized text.</returns>
    public static string Get(string name, params object[] args)
    {
        string format = Manager.GetString(name, CultureInfo.CurrentUICulture)
            ?? throw new MissingManifestResourceException($"Missing application string '{name}'.");
        return args.Length == 0 ? format : string.Format(CultureInfo.CurrentCulture, format, args);
    }

    /// <summary>A string without its mnemonic underscore, for places that show no access keys (Chromium menus, tooltips).</summary>
    /// <param name="name">The resource name.</param>
    /// <returns>The text.</returns>
    public static string Plain(string name) => Get(name).Replace("_", string.Empty, StringComparison.Ordinal);
}
