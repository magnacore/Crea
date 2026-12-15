using SkiaSharp;

namespace Crea.Net.Favicons;

/// <summary>
/// The favicon cache (liferea's favicon.c): one PNG per node, <c>&lt;directory&gt;/&lt;node id&gt;.png</c>.
/// Downloaded images (PNG, ICO, GIF, JPEG, BMP, WebP) are decoded, scaled down to at most
/// <see cref="MaxSize"/> pixels per side and stored as PNG. Thread-safe.
/// </summary>
public sealed class FaviconStore
{
    /// <summary>The largest stored width and height (liferea's max_size).</summary>
    public const int MaxSize = 256;

    /// <summary>Images with more pixels than this are not decoded (a decompression bomb guard).</summary>
    public const long MaxSourcePixels = 4096L * 4096L;

    private readonly string _directory;

    /// <summary>Creates the store.</summary>
    /// <param name="directory">The favicon directory; created on the first save.</param>
    public FaviconStore(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = directory;
    }

    /// <summary>The file a node's favicon is stored in.</summary>
    /// <param name="nodeId">The node id: letters, digits, '-' and '_' only.</param>
    /// <returns>The path, whether or not the file exists.</returns>
    /// <exception cref="ArgumentException">The id could escape the directory.</exception>
    public string GetPath(string nodeId)
    {
        ArgumentException.ThrowIfNullOrEmpty(nodeId);
        if (!nodeId.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new ArgumentException($"Not a node id: '{nodeId}'.", nameof(nodeId));
        }

        return Path.Combine(_directory, nodeId + ".png");
    }

    /// <summary>The stored favicon's path, or null when the node has none.</summary>
    /// <param name="nodeId">The node id.</param>
    /// <returns>The path or null.</returns>
    public string? Find(string nodeId)
    {
        string path = GetPath(nodeId);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Decodes, scales and stores an image as the node's favicon (liferea's favicon_save_from_data).</summary>
    /// <param name="nodeId">The node id.</param>
    /// <param name="data">The downloaded image.</param>
    /// <returns>Whether the data was an image and was stored.</returns>
    public bool Save(string nodeId, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        string path = GetPath(nodeId);
        byte[]? png = ToPng(data);
        if (png is null)
        {
            return false;
        }

        Directory.CreateDirectory(_directory);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, png);
        File.Move(temporary, path, overwrite: true);
        return true;
    }

    /// <summary>Removes a node's favicon (liferea's favicon_remove_from_cache).</summary>
    /// <param name="nodeId">The node id.</param>
    /// <returns>Whether a favicon was removed.</returns>
    public bool Remove(string nodeId)
    {
        string path = GetPath(nodeId);
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    /// <summary>
    /// Converts an image to a PNG of at most <see cref="MaxSize"/> pixels per side, keeping the
    /// aspect ratio (liferea clamped each side separately, distorting wide icons).
    /// </summary>
    /// <param name="data">The image.</param>
    /// <returns>The PNG, or null when the data is not a decodable image.</returns>
    internal static byte[]? ToPng(byte[] data)
    {
        if (data.Length == 0)
        {
            return null;
        }

        using SKData encoded = SKData.CreateCopy(data);
        using SKCodec? codec = SKCodec.Create(encoded);
        if (codec is null)
        {
            return null;
        }

        SKImageInfo info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaxSourcePixels)
        {
            return null;
        }

        using SKBitmap? decoded = SKBitmap.Decode(codec, info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul));
        if (decoded is null)
        {
            return null;
        }

        SKBitmap image = decoded;
        SKBitmap? scaled = null;
        try
        {
            if (info.Width > MaxSize || info.Height > MaxSize)
            {
                double factor = Math.Min((double)MaxSize / info.Width, (double)MaxSize / info.Height);
                SKImageInfo target = decoded.Info.WithSize(
                    Math.Max(1, (int)Math.Round(info.Width * factor)),
                    Math.Max(1, (int)Math.Round(info.Height * factor)));
                scaled = decoded.Resize(target, SKFilterQuality.Medium);
                if (scaled is null)
                {
                    return null;
                }

                image = scaled;
            }

            using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
            return png?.ToArray();
        }
        finally
        {
            scaled?.Dispose();
        }
    }
}
