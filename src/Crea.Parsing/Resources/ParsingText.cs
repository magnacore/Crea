using System.Globalization;
using System.Resources;

namespace Crea.Parsing.Resources;

/// <summary>Looks up Crea.Parsing's localizable strings (Resources/ParsingStrings*.resx).</summary>
internal static class ParsingText
{
    private static readonly ResourceManager Manager = new("Crea.Parsing.Resources.ParsingStrings", typeof(ParsingText).Assembly);

    /// <summary>Returns the string <paramref name="name"/> in the current UI culture.</summary>
    /// <param name="name">The resource name.</param>
    /// <returns>The localized string.</returns>
    /// <exception cref="MissingManifestResourceException">The resource does not exist.</exception>
    public static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? throw new MissingManifestResourceException($"Missing parsing string '{name}'.");
}
