using System.Globalization;
using System.Resources;

namespace Crea.Core.Resources;

/// <summary>Looks up Crea.Core's localizable strings (Resources/CoreStrings*.resx).</summary>
internal static class CoreText
{
    private static readonly ResourceManager Manager = new("Crea.Core.Resources.CoreStrings", typeof(CoreText).Assembly);

    /// <summary>Returns the string <paramref name="name"/> for <paramref name="culture"/>.</summary>
    /// <param name="name">The resource name.</param>
    /// <param name="culture">The culture to look up.</param>
    /// <returns>The localized string.</returns>
    /// <exception cref="MissingManifestResourceException">The resource does not exist.</exception>
    public static string Get(string name, CultureInfo culture) =>
        Manager.GetString(name, culture) ?? throw new MissingManifestResourceException($"Missing core string '{name}'.");
}
