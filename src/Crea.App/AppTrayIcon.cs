using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Crea.Sdk;

namespace Crea.App;

/// <summary>
/// A plugin's icon in the desktop's notification area, on Avalonia's <see cref="TrayIcon"/>
/// (StatusNotifierItem on Linux, the notification area on Windows, the menu bar on macOS). UI thread.
/// </summary>
public sealed class AppTrayIcon : ITrayIcon
{
    private readonly TrayIcon _icon;
    private readonly NativeMenu _menu = [];

    /// <summary>Creates and shows the icon.</summary>
    /// <param name="tooltip">The tooltip.</param>
    public AppTrayIcon(string tooltip)
    {
        _icon = new TrayIcon { ToolTipText = tooltip, Icon = new WindowIcon(DrawIcon()), Menu = _menu, IsVisible = true };
        _icon.Clicked += (_, e) => Clicked?.Invoke(this, e);
        Icons.Add(_icon);
    }

    /// <inheritdoc />
    public event EventHandler? Clicked;

    private static TrayIcons Icons
    {
        get
        {
            Application application = Application.Current ?? throw new InvalidOperationException("No application.");
            if (TrayIcon.GetIcons(application) is not TrayIcons icons)
            {
                icons = [];
                TrayIcon.SetIcons(application, icons);
            }

            return icons;
        }
    }

    /// <inheritdoc />
    public void AddItem(string label, Action invoke)
    {
        ArgumentNullException.ThrowIfNull(invoke);
        NativeMenuItem item = new(label);
        item.Click += (_, _) => invoke();
        _menu.Add(item);
    }

    /// <inheritdoc />
    public void AddCheckItem(string label, bool isChecked, Action<bool> toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        NativeMenuItem item = new(label) { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = isChecked };
        item.Click += (_, _) =>
        {
            item.IsChecked = !item.IsChecked;
            toggled(item.IsChecked);
        };
        _menu.Add(item);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _icon.IsVisible = false;
        Icons.Remove(_icon);
        _icon.Dispose();
    }

    /// <summary>Crea's feed glyph on an orange square (no image files are shipped).</summary>
    private static Bitmap DrawIcon()
    {
        RenderTargetBitmap bitmap = new(new PixelSize(64, 64), new Vector(96, 96));
        using DrawingContext context = bitmap.CreateDrawingContext();
        context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xEE, 0x80, 0x22)), null, new RoundedRect(new Rect(0, 0, 64, 64), 12));
        if (Application.Current?.TryFindResource("IconFeed", out object? resource) == true && resource is Geometry glyph)
        {
            using (context.PushTransform(Matrix.CreateScale(2, 2) * Matrix.CreateTranslation(8, 8)))
            {
                context.DrawGeometry(Brushes.White, null, glyph);
            }
        }

        return bitmap;
    }
}
