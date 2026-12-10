using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Crea.Core.Text;

namespace Crea.Core.Model;

/// <summary>
/// A file attached to an item (podcast audio, video, image), ported from liferea's enclosure.c.
/// Stored in an item's <c>enclosure</c> metadata as JSON; older liferea data may hold a bare URL or
/// <c>enc:&lt;downloaded&gt;:&lt;mime&gt;:&lt;size&gt;:&lt;url&gt;</c>, which <see cref="Parse"/> still reads.
/// </summary>
public sealed partial record Enclosure
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Creates an enclosure. Empty MIME types and non-positive sizes mean "not set".</summary>
    /// <param name="url">The download URL.</param>
    /// <param name="mimeType">The MIME type, if known.</param>
    /// <param name="size">The size in bytes, if known.</param>
    /// <param name="width">The width in pixels, if known.</param>
    /// <param name="height">The height in pixels, if known.</param>
    /// <param name="downloaded">Whether the file has been downloaded.</param>
    public Enclosure(string url, string? mimeType = null, long? size = null, int? width = null, int? height = null, bool downloaded = false)
    {
        ArgumentNullException.ThrowIfNull(url);
        Url = url;
        MimeType = string.IsNullOrEmpty(mimeType) ? null : mimeType;
        Size = size > 0 ? size : null;
        Width = width > 0 ? width : null;
        Height = height > 0 ? height : null;
        Downloaded = downloaded;
    }

    /// <summary>The download URL.</summary>
    public string Url { get; init; }

    /// <summary>The MIME type, or <see langword="null"/> if unknown.</summary>
    public string? MimeType { get; init; }

    /// <summary>The size in bytes, or <see langword="null"/> if unknown.</summary>
    public long? Size { get; init; }

    /// <summary>The width in pixels, or <see langword="null"/> if unknown.</summary>
    public int? Width { get; init; }

    /// <summary>The height in pixels, or <see langword="null"/> if unknown.</summary>
    public int? Height { get; init; }

    /// <summary>Whether the file has been downloaded.</summary>
    public bool Downloaded { get; init; }

    /// <summary>Reads any of the three stored forms.</summary>
    /// <param name="value">The stored value.</param>
    /// <returns>The enclosure, or <see langword="null"/> if the value is malformed or has no URL.</returns>
    public static Enclosure? Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.StartsWith('{'))
        {
            return ParseJson(value);
        }

        if (!value.StartsWith("enc:", StringComparison.Ordinal))
        {
            return new Enclosure(value);
        }

        Match legacy = LegacyPattern().Match(value);
        if (!legacy.Success || !long.TryParse(legacy.Groups["size"].Value, out long size))
        {
            return null;
        }

        return new Enclosure(legacy.Groups["url"].Value, legacy.Groups["mime"].Value, size, downloaded: legacy.Groups["downloaded"].Value == "1");
    }

    /// <summary>
    /// Serializes as compact JSON with keys in liferea's order (downloaded, mime, size, width,
    /// height, url), writing only the fields that are set, and the URL escaped.
    /// </summary>
    /// <returns>The JSON text.</returns>
    public string Serialize()
    {
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer, WriterOptions))
        {
            WriteJson(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Writes this enclosure as a JSON object (the form <see cref="Serialize"/> returns).</summary>
    /// <param name="writer">The writer.</param>
    public void WriteJson(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        if (Downloaded)
        {
            writer.WriteBoolean("downloaded", true);
        }

        if (MimeType is not null)
        {
            writer.WriteString("mime", MimeType);
        }

        if (Size is long size)
        {
            writer.WriteNumber("size", size);
        }

        if (Width is int width)
        {
            writer.WriteNumber("width", width);
        }

        if (Height is int height)
        {
            writer.WriteNumber("height", height);
        }

        writer.WriteString("url", UriText.Escape(Url));
        writer.WriteEndObject();
    }

    private static Enclosure? ParseJson(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("url", out JsonElement url)
                || url.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return new Enclosure(
                url.GetString()!,
                GetString(root, "mime"),
                GetInt64(root, "size"),
                GetInt32(root, "width"),
                GetInt32(root, "height"),
                root.TryGetProperty("downloaded", out JsonElement downloaded) && downloaded.ValueKind == JsonValueKind.True);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? GetInt64(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number)
            ? number
            : null;

    private static int? GetInt32(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)
            ? number
            : null;

    [GeneratedRegex(@"^enc:(?<downloaded>[01]?):(?<mime>[^:]*):(?<size>\d+):(?<url>.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex LegacyPattern();
}
