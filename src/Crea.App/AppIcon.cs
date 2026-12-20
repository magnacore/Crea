using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Crea.App;

/// <summary>
/// Crea's icon, as the app shows it: every window's icon (set for all windows by a style in
/// <c>App.axaml</c>), the tray icon and the About window's logo. The images are
/// <c>packaging/icons/crea-*.png</c>, made by <c>tools/make-icons.sh</c> from the master
/// <c>crea.png</c> and linked in as Avalonia resources; each is loaded once, on first use.
/// </summary>
public static class AppIcon
{
    /// <summary>Where the window icon (256 pixels) is served.</summary>
    public const string WindowUri = "avares://crea/Assets/crea-256.png";

    /// <summary>Where the tray icon (64 pixels) is served.</summary>
    public const string TrayUri = "avares://crea/Assets/crea-64.png";

    private static readonly Lazy<Bitmap> LargeImage = new(static () => Load(WindowUri));
    private static readonly Lazy<WindowIcon> WindowImage = new(static () => new WindowIcon(LargeImage.Value));
    private static readonly Lazy<WindowIcon> TrayImage = new(static () => new WindowIcon(Load(TrayUri)));

    /// <summary>The icon of every Crea window (title bar, task bar, window switcher).</summary>
    public static WindowIcon Window => WindowImage.Value;

    /// <summary>The icon in the desktop's notification area (one instance for every tray icon).</summary>
    public static WindowIcon Tray => TrayImage.Value;

    /// <summary>The large image, for the About window's logo.</summary>
    public static Bitmap Logo => LargeImage.Value;

    private static Bitmap Load(string uri)
    {
        using Stream stream = AssetLoader.Open(new Uri(uri));
        return new Bitmap(stream);
    }
}
