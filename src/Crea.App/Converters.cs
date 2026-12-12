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

/// <summary>The icon of a node type (feed, folder, search folder, news bin, node source) from the window's geometry resources.</summary>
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
            "source" => "IconSource",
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

/// <summary><c>{app:Text Key}</c>: a localized label from <c>Resources/AppStrings.resx</c>.</summary>
public sealed class TextExtension : Avalonia.Markup.Xaml.MarkupExtension
{
    /// <summary>Creates the extension.</summary>
    public TextExtension()
    {
    }

    /// <summary>Creates the extension for a key.</summary>
    /// <param name="key">The resource name.</param>
    public TextExtension(string key)
    {
        Key = key;
    }

    /// <summary>The resource name.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Whether to drop the access key underscore (for text that is not a label or button content).</summary>
    public bool Plain { get; set; }

    /// <inheritdoc />
    public override object ProvideValue(IServiceProvider serviceProvider) => Plain ? Resources.AppText.Plain(Key) : Resources.AppText.Get(Key);
}

/// <summary>An enum value as a radio button's checked state: checked when it equals the parameter (the member's name); checking selects it.</summary>
public sealed class EnumMatchConverter : IValueConverter
{
    /// <summary>The shared instance.</summary>
    public static EnumMatchConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && parameter is string name && value.ToString() == name;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is string name ? Enum.Parse(targetType, name) : Avalonia.Data.BindingOperations.DoNothing;
}

/// <summary>An enum value as a combo box's selected index.</summary>
public sealed class EnumIndexConverter : IValueConverter
{
    /// <summary>The shared instance.</summary>
    public static EnumIndexConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Enum member ? System.Convert.ToInt32(member, CultureInfo.InvariantCulture) : 0;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int index && index >= 0 ? Enum.ToObject(targetType, index) : Avalonia.Data.BindingOperations.DoNothing;
}

/// <summary>A boolean as "Any Rule Matches" (true) or "All Rules Must Match": the parameter says which button.</summary>
public sealed class BoolMatchConverter : IValueConverter
{
    /// <summary>The shared instance.</summary>
    public static BoolMatchConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool flag && parameter is string expected && flag == bool.Parse(expected);

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is string expected ? bool.Parse(expected) : Avalonia.Data.BindingOperations.DoNothing;
}
