using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Crea.App.Resources;

namespace Crea.App.Dialogs;

/// <summary>About Crea (liferea's about dialog): name, version, what it is, the licence and the website.</summary>
public sealed class AboutWindow : Window
{
    /// <summary>Where Crea lives.</summary>
    public const string Website = "https://github.com/magnacore/Crea";

    /// <summary>Creates the window.</summary>
    /// <param name="openWebsite">Opens the website in the external browser.</param>
    public AboutWindow(Action<string> openWebsite)
    {
        ArgumentNullException.ThrowIfNull(openWebsite);
        Title = AppText.Get("AboutTitle");
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        Button website = new() { Content = AppText.Get("AboutWebsite"), HorizontalAlignment = HorizontalAlignment.Center };
        website.Click += (_, _) => openWebsite(Website);
        Button close = new() { Content = AppText.Get("Close"), IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Center };
        close.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(32, 24),
            Spacing = 10,
            Width = 380,
            Children =
            {
                new TextBlock { Text = "Crea", FontSize = 26, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = Program.ProductVersion, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = AppText.Get("AboutComments"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                new TextBlock { Text = AppText.Get("AboutLicense"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Opacity = 0.75 },
                website,
                close,
            },
        };
    }
}
