using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crea.App.Dialogs;
using Crea.Platform;
using Crea.Presentation;
using Crea.Presentation.Dialogs;
using Crea.Presentation.Tests;

namespace Crea.App.Tests;

/// <summary>Crea's icon: every window carries it, the tray shows it, About shows it as the logo.</summary>
public sealed class AppIconTests(HeadlessSession headless)
{
    [Fact]
    public Task TheImagesAreShippedAtTheirSizes() => headless.Run(() =>
    {
        foreach ((string uri, int size) in new[] { (AppIcon.WindowUri, 256), (AppIcon.TrayUri, 64) })
        {
            using Stream stream = AssetLoader.Open(new Uri(uri));
            using Bitmap image = new(stream);
            Assert.Equal(new PixelSize(size, size), image.PixelSize);
        }

        Assert.Equal(new PixelSize(256, 256), AppIcon.Logo.PixelSize);
    });

    [Fact]
    public Task EveryWindowCarriesTheIcon() => headless.RunAsync(async () =>
    {
        await using Shell shell = new();
        using MainViewModel vm = shell.CreateMain(new FakeUi { Posting = static action => Dispatcher.UIThread.Post(action) });
        Window[] windows =
        [
            new MainWindow(vm, shell.Runtime.Settings, FakeWebContentView.Create),
            new PreferencesWindow(new PreferencesViewModel(shell.Runtime, shell.CreateMain(new FakeUi()))),
            new DialogWindow(new SimpleSubscriptionViewModel(static _ => Task.FromResult<Crea.Core.Model.Node?>(null))),
            new AboutWindow(static _ => { }),
            new ShortcutsWindow(OperatingSystemKind.Linux, 0),
            new Window(), // any window a plugin or a later dialog opens
        ];

        foreach (Window window in windows)
        {
            window.Show(); // styles, the icon's among them, apply to a window as it is shown
            Dispatcher.UIThread.RunJobs();
            try
            {
                Assert.Same(AppIcon.Window, window.Icon);
            }
            finally
            {
                window.Close();
            }
        }
    });

    [Fact]
    public Task TheAboutWindowShowsTheLogo() => headless.Run(() =>
    {
        AboutWindow window = new(static _ => { });
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.Contains(window.GetVisualDescendants().OfType<Image>(), static image => ReferenceEquals(image.Source, AppIcon.Logo) && image.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task TheTrayShowsTheIcon() => headless.Run(() =>
    {
        using AppTrayIcon tray = new("Crea");
        Assert.Same(AppIcon.Tray, tray.Native.Icon);
    });
}
