using System.Globalization;
using System.Resources;

namespace Crea.Sources.Resources;

/// <summary>Looks up Crea.Sources's localizable strings (Resources/SourcesStrings*.resx).</summary>
internal static class SourcesText
{
    private static readonly ResourceManager Manager = new("Crea.Sources.Resources.SourcesStrings", typeof(SourcesText).Assembly);

    /// <summary>Returns the string <paramref name="name"/> formatted with <paramref name="args"/> in the current UI culture.</summary>
    /// <param name="name">The resource name.</param>
    /// <param name="args">Format arguments.</param>
    /// <returns>The localized text.</returns>
    public static string Get(string name, params object[] args)
    {
        string format = Manager.GetString(name, CultureInfo.CurrentUICulture)
            ?? throw new MissingManifestResourceException($"Missing sources string '{name}'.");
        return args.Length == 0 ? format : string.Format(CultureInfo.CurrentCulture, format, args);
    }

    /// <summary>The English text of a string, whatever the UI culture.</summary>
    /// <param name="name">The resource name.</param>
    /// <returns>The text.</returns>
    public static string Invariant(string name) =>
        Manager.GetString(name, CultureInfo.InvariantCulture) ?? throw new MissingManifestResourceException($"Missing sources string '{name}'.");
}
