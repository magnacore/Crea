using System.Collections.Concurrent;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Crea.App;

/// <summary>Loads an image file (a favicon) as a bitmap; a file rewritten since it was loaded is read again.</summary>
public sealed class FileBitmapConverter : IValueConverter
{
    private static readonly ConcurrentDictionary<string, (DateTime Written, Bitmap Bitmap)> Cache = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path)
        {
            return null;
        }

        try
        {
            DateTime written = File.GetLastWriteTimeUtc(path);
            if (Cache.TryGetValue(path, out (DateTime Written, Bitmap Bitmap) cached) && cached.Written == written)
            {
                return cached.Bitmap;
            }

            Bitmap bitmap = new(path);
            Cache[path] = (written, bitmap);
            return bitmap;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // A broken or vanished favicon: the row shows its type icon instead.
            return null;
        }
    }

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The icon of a node type (feed, folder, search folder, news bin) from the window's geometry resources.</summary>
public sealed class NodeKindIconConverter : IValueConverter
{
    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string key = value switch
        {
            "folder" => "IconFolder",
            "vfolder" => "IconSearch",
            "newsbin" => "IconNewsBin",
            _ => "IconFeed",
        };
        return Application.Current?.TryFindResource(key, out object? geometry) == true ? geometry as Geometry : null;
    }

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>"rtl" or "ltr" as a flow direction.</summary>
public sealed class DirectionConverter : IValueConverter
{
    /// <summary>The shared instance.</summary>
    public static DirectionConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value as string == "rtl" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Labels the window's XAML shows directly.</summary>
public static class AppLabels
{
    /// <summary>The Wide view's badge of flagged items.</summary>
    public static string Important => Resources.AppText.Get("Important");
}
