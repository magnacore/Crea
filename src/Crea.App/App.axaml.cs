using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Crea.App.Dialogs;
using Crea.App.Resources;
using Crea.App.Web;
using Crea.Platform;
using Crea.Presentation;
using Crea.Rendering;
using Crea.Services;
using Crea.Sources;

namespace Crea.App;

/// <summary>
/// The application and Crea's composition root: starts the runtime on the UI thread, opens the
/// main window, follows the OS theme, starts plugins, then updates (liferea_application_startup and
/// liferea_shell_create).
/// </summary>
public sealed class App : Application
{
    private IColorSchemeMonitor? _colorScheme;

    /// <summary>The model dispatcher (detached by <see cref="Program"/> after the UI loop ends).</summary>
    public static AvaloniaModelDispatcher Dispatcher { get; } = new();

    /// <summary>The running Crea, once started.</summary>
    public static CreaRuntime? Runtime { get; private set; }

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            Start(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The operating system Crea runs on.</summary>
    public static OperatingSystemKind CurrentOperatingSystem =>
        OperatingSystem.IsWindows() ? OperatingSystemKind.Windows : OperatingSystem.IsMacOS() ? OperatingSystemKind.MacOs : OperatingSystemKind.Linux;

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        AppDirectories directories = AppDirectories.ForCurrentUser();
        CreaRuntime runtime;
        try
        {
            runtime = CreaRuntime.Start(directories, Dispatcher, CultureInfo.CurrentUICulture, new CreaRuntimeOptions { NodeSourceTypes = BuiltInSources.Create() });
        }
        catch (FeedListLoadException exception)
        {
            // liferea refuses to start over a feed list it cannot read, so nothing is overwritten.
            Window error = new() { Title = AppText.Get("AppTitle"), Width = 1, Height = 1, ShowInTaskbar = false };
            desktop.MainWindow = error;
            error.Opened += async (_, _) =>
            {
                await MessageDialog.ShowAsync(error, AppText.Get("AppTitle"), AppText.Get("FeedListLoadFailed", exception.Message)).ConfigureAwait(true);
                error.Close();
            };
            return;
        }

        Runtime = runtime;
        runtime.PageOptions = runtime.PageOptions with { AppDirection = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? "rtl" : "ltr" };
        OperatingSystemKind os = CurrentOperatingSystem;
        AvaloniaUiServices ui = new(runtime, os);
        MainViewModel vm = new(runtime, ui, os, TimeProvider.System);
        ui.Message += (_, message) => vm.ShowToast(message);
        CreaSchemes.Attach(vm.Server, url => _ = vm.SubscribeFromPageAsync(url));
        ui.OpenInBrowser = vm.OpenInExternalBrowser;

        MainWindow window = new(vm, runtime.Settings);
        ui.Window = window;
        desktop.MainWindow = window;
        WindowShell shell = new(window, ui);
        FollowColorScheme(vm);
        vm.RestoreSelection();
        window.Opened += async (_, _) =>
        {
            if (runtime.LoadProblems.Count > 0)
            {
                await MessageDialog.ShowAsync(window, AppText.Get("AppTitle"), AppText.Get("LoadProblems", string.Join(Environment.NewLine, runtime.LoadProblems))).ConfigureAwait(true);
            }

            // Plugins first, so the first downloads have their credentials (CreaRuntime.StartPluginsAsync).
            await runtime.StartPluginsAsync().ConfigureAwait(true);
            foreach (string problem in runtime.Plugins.Problems)
            {
                vm.ShowToast(problem);
            }

            runtime.ShellReady(shell);
            runtime.StartUpdating();
        };
        desktop.Exit += (_, _) =>
        {
            _colorScheme?.Dispose();
            vm.Dispose();
        };
    }

    /// <summary>Crea's theme rule (AGENT.md): follow the OS, dark when it states no preference or cannot be read; the window and pages alike.</summary>
    private void FollowColorScheme(MainViewModel vm)
    {
        _colorScheme = OperatingSystem.IsLinux() ? new FreedesktopColorSchemeMonitor() : new AvaloniaColorSchemeMonitor(PlatformSettings);
        void Apply(OsColorScheme scheme)
        {
            vm.ApplyColorScheme(scheme);
            RequestedThemeVariant = vm.Theme == PageTheme.Light ? ThemeVariant.Light : ThemeVariant.Dark;
        }

        Apply(_colorScheme.Current);
        _colorScheme.Changed += (_, scheme) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Apply(scheme));
        IColorSchemeMonitor monitor = _colorScheme;
        _ = monitor.StartAsync().ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(() => Apply(monitor.Current)), TaskScheduler.Default);
    }
}
