using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crea.Sdk;

namespace Crea.Services.Plugins;

/// <summary>
/// A plugin's <c>plugin.json</c> (liferea's <c>.plugin</c> key file): id, assembly, names and
/// descriptions with translations, authors and links.
/// </summary>
internal sealed class PluginManifest
{
    /// <summary>The file every plugin folder holds.</summary>
    public const string FileName = "plugin.json";

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    [JsonPropertyName("id")] public string? Id { get; set; }

    [JsonPropertyName("assembly")] public string? Assembly { get; set; }

    [JsonPropertyName("name")] public string? Name { get; set; }

    [JsonPropertyName("description")] public string? Description { get; set; }

    [JsonPropertyName("localized")] public Dictionary<string, LocalizedText>? Localized { get; set; }

    [JsonPropertyName("authors")] public List<string>? Authors { get; set; }

    [JsonPropertyName("copyright")] public string? Copyright { get; set; }

    [JsonPropertyName("website")] public string? Website { get; set; }

    [JsonPropertyName("help")] public string? Help { get; set; }

    [JsonPropertyName("icon")] public string? Icon { get; set; }

    [JsonPropertyName("hidden")] public bool Hidden { get; set; }

    /// <summary>Reads and checks a manifest.</summary>
    /// <param name="path">The <c>plugin.json</c>.</param>
    /// <param name="culture">The UI culture for name and description.</param>
    /// <param name="info">The plugin's description.</param>
    /// <param name="assemblyPath">The plugin's main assembly.</param>
    /// <returns>Null when valid, else what is wrong.</returns>
    public static string? TryRead(string path, CultureInfo culture, out PluginInfo? info, out string? assemblyPath)
    {
        info = null;
        assemblyPath = null;
        PluginManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), Options);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return $"{path}: {exception.Message}";
        }

        if (manifest?.Id is not string id || !IsValidId(id))
        {
            return $"{path}: the id must be letters, digits, '.', '-' or '_'.";
        }

        // The assembly is a file in the plugin's own folder, nothing else.
        if (manifest.Assembly is not string assembly || assembly.Length == 0 || assembly != Path.GetFileName(assembly))
        {
            return $"{path}: \"assembly\" must name a file in the plugin's folder.";
        }

        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        LocalizedText? localized = manifest.Localized is null ? null
            : manifest.Localized.GetValueOrDefault(culture.Name) ?? manifest.Localized.GetValueOrDefault(culture.TwoLetterISOLanguageName);
        info = new PluginInfo(id, localized?.Name ?? manifest.Name ?? id, localized?.Description ?? manifest.Description ?? string.Empty, directory)
        {
            Authors = manifest.Authors ?? [],
            Copyright = manifest.Copyright,
            Website = manifest.Website,
            Help = manifest.Help,
            Icon = manifest.Icon,
            Hidden = manifest.Hidden,
        };
        assemblyPath = Path.Combine(directory, assembly);
        return null;
    }

    /// <summary>Whether an id is safe as a setting value and a file name.</summary>
    /// <param name="id">The id.</param>
    /// <returns>True if it only has letters, digits, '.', '-' and '_', and is not "." or "..".</returns>
    public static bool IsValidId(string id) =>
        id.Length is > 0 and <= 100 && id is not "." and not ".." && id.All(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    /// <summary>A translated name and description.</summary>
    internal sealed class LocalizedText
    {
        [JsonPropertyName("name")] public string? Name { get; set; }

        [JsonPropertyName("description")] public string? Description { get; set; }
    }
}
