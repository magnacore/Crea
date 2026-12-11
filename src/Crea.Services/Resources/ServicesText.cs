using System.Globalization;
using System.Resources;

namespace Crea.Services.Resources;

/// <summary>Looks up Crea.Services's localizable strings (Resources/ServicesStrings*.resx).</summary>
internal static class ServicesText
{
    private static readonly ResourceManager Manager = new("Crea.Services.Resources.ServicesStrings", typeof(ServicesText).Assembly);

    /// <summary>Returns the string <paramref name="name"/> formatted with <paramref name="args"/> in the current UI culture.</summary>
    /// <param name="name">The resource name.</param>
    /// <param name="args">Format arguments.</param>
    /// <returns>The localized text.</returns>
    public static string Get(string name, params object[] args)
    {
        string format = Manager.GetString(name, CultureInfo.CurrentUICulture)
            ?? throw new MissingManifestResourceException($"Missing services string '{name}'.");
        return args.Length == 0 ? format : string.Format(CultureInfo.CurrentCulture, format, args);
    }
}
