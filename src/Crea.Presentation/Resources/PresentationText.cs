using System.Globalization;
using System.Resources;

namespace Crea.Presentation.Resources;

/// <summary>Looks up Crea.Presentation's localizable strings (Resources/PresentationStrings*.resx).</summary>
internal static class PresentationText
{
    private static readonly ResourceManager Manager = new("Crea.Presentation.Resources.PresentationStrings", typeof(PresentationText).Assembly);

    /// <summary>Returns the string <paramref name="name"/> formatted with <paramref name="args"/> in the current UI culture.</summary>
    /// <param name="name">The resource name.</param>
    /// <param name="args">Format arguments.</param>
    /// <returns>The localized text.</returns>
    public static string Get(string name, params object[] args)
    {
        string format = Manager.GetString(name, CultureInfo.CurrentUICulture)
            ?? throw new MissingManifestResourceException($"Missing presentation string '{name}'.");
        return args.Length == 0 ? format : string.Format(CultureInfo.CurrentCulture, format, args);
    }
}
