using System.Globalization;
using System.Resources;

namespace Crea.Rendering.Resources;

/// <summary>Looks up Crea.Rendering's localizable strings (Resources/RenderingStrings*.resx).</summary>
internal static class RenderingText
{
    private static readonly ResourceManager Manager = new("Crea.Rendering.Resources.RenderingStrings", typeof(RenderingText).Assembly);

    /// <summary>Returns the string <paramref name="name"/> formatted with <paramref name="args"/> in the current UI culture.</summary>
    /// <param name="name">The resource name.</param>
    /// <param name="args">Format arguments.</param>
    /// <returns>The localized text.</returns>
    public static string Get(string name, params object[] args)
    {
        string format = Manager.GetString(name, CultureInfo.CurrentUICulture)
            ?? throw new MissingManifestResourceException($"Missing rendering string '{name}'.");
        return args.Length == 0 ? format : string.Format(CultureInfo.CurrentCulture, format, args);
    }
}
