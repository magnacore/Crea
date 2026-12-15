using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Crea.App.Dialogs;
using Crea.App.Resources;
using Crea.Core.Model;
using Crea.Opml;
using Crea.Platform;
using Crea.Presentation;
using Crea.Presentation.Dialogs;
using Crea.Services;

namespace Crea.App;

/// <summary>
/// <see cref="IUiServices"/> for the main window: confirmations, dialogs, the external browser,
/// the clipboard, full screen and quitting. Dialogs that arrive with the dialogs phase say so.
/// </summary>
public sealed class AvaloniaUiServices : IUiServices
{
    private readonly CreaRuntime _runtime;
    private readonly OperatingSystemKind _os;
    private Window? _window;
    private PreferencesWindow? _preferences;

    /// <summary>Creates the services.</summary>
    /// <param name="runtime">The runtime (import, export, settings).</param>
    /// <param name="os">The operating system (shortcut labels).</param>
    public AvaloniaUiServices(CreaRuntime runtime, OperatingSystemKind os)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _os = os;
    }

    /// <summary>Raised with a message to show as a toast.</summary>
    public event EventHandler<string>? Message;

    /// <summary>The main window, once it exists.</summary>
    public Window Window
    {
        get => _window ?? throw new InvalidOperationException("The main window does not exist yet.");
        set => _window = value;
    }

    /// <inheritdoc />
    public Task<ConfirmResult> ConfirmAsync(ConfirmRequest request) => MessageDialog.ConfirmAsync(Window, request);

    /// <inheritdoc />
    public void ShowDialog(DialogKind kind, Node? node = null)
    {
        switch (kind)
        {
            case DialogKind.Shortcuts:
                new ShortcutsWindow(_os, _runtime.Settings.BrowseKeySetting).Show(Window);
                break;
            case DialogKind.About:
                new AboutWindow(url => OpenInBrowser?.Invoke(url)).Show(Window);
                break;
            case DialogKind.ImportFeedList:
                _ = ImportAsync();
                break;
            case DialogKind.ExportFeedList:
                _ = ExportAsync();
                break;
            default:
                Message?.Invoke(this, AppText.Get("NotYetAvailable"));
                break;
        }
    }

    /// <summary>Opens an address in the external browser as the settings say (set by the app: <c>MainViewModel.OpenInExternalBrowser</c>).</summary>
    public Action<string>? OpenInBrowser { get; set; }

    /// <inheritdoc />
    public Task<bool> ShowDialogAsync(DialogViewModel dialog) => new DialogWindow(dialog).ShowAsync(Window);

    /// <inheritdoc />
    public void ShowPreferences(PreferencesViewModel preferences)
    {
        // One preferences window at a time, as liferea's.
        if (_preferences is { IsVisible: true })
        {
            _preferences.Activate();
            return;
        }

        _preferences = new PreferencesWindow(preferences);
        _preferences.Show(Window);
    }

    /// <inheritdoc />
    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string fileTypeName, IReadOnlyList<string> patterns)
    {
        IStorageFile? file = await Window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            FileTypeChoices = [new FilePickerFileType(fileTypeName) { Patterns = [.. patterns] }, FilePickerFileTypes.All],
            ShowOverwritePrompt = true,
        }).ConfigureAwait(true);
        return file?.TryGetLocalPath();
    }

    /// <inheritdoc />
    public void SetWindowVisible(bool visible)
    {
        if (!visible)
        {
            Window.Hide();
            return;
        }

        Window.Show();
        if (Window.WindowState == WindowState.Minimized)
        {
            Window.WindowState = WindowState.Normal;
        }

        Window.Activate();
    }

    /// <inheritdoc />
    public async Task<string?> PickOpenFileAsync(string title, string fileTypeName, IReadOnlyList<string> patterns)
    {
        IReadOnlyList<IStorageFile> files = await Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(fileTypeName) { Patterns = [.. patterns] }, FilePickerFileTypes.All],
        }).ConfigureAwait(true);
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    /// <inheritdoc />
    public Task ShowErrorAsync(string message) => MessageDialog.ShowAsync(Window, AppText.Get("AppTitle"), message);

    /// <inheritdoc />
    public Task ShowInfoAsync(string message) => MessageDialog.ShowAsync(Window, AppText.Get("AppTitle"), message);

    /// <inheritdoc />
    public void StartProcess(System.Diagnostics.ProcessStartInfo start)
    {
        ArgumentNullException.ThrowIfNull(start);
        System.Diagnostics.Process.Start(start)?.Dispose();
    }

    /// <inheritdoc />
    public void OpenExternally(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            _ = TopLevel.GetTopLevel(Window)?.Launcher.LaunchUriAsync(uri);
        }
    }

    /// <inheritdoc />
    public void CopyToClipboard(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _ = TopLevel.GetTopLevel(Window)?.Clipboard?.SetTextAsync(text);
    }

    /// <inheritdoc />
    public void Post(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);

    /// <inheritdoc />
    public void ToggleFullscreen() =>
        Window.WindowState = Window.WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;

    /// <inheritdoc />
    public void Quit()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    private static FilePickerFileType OpmlType => new(AppText.Get("OpmlFiles")) { Patterns = ["*.opml", "*.xml"], MimeTypes = ["text/x-opml", "text/xml"] };

    private async Task ImportAsync()
    {
        IReadOnlyList<IStorageFile> files = await Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = AppText.Plain("ImportFeedList"),
            AllowMultiple = false,
            FileTypeFilter = [OpmlType, FilePickerFileTypes.All],
        }).ConfigureAwait(true);
        if (files.Count == 0 || files[0].TryGetLocalPath() is not string path)
        {
            return;
        }

        OpmlImportResult result = _runtime.ImportFeedList(path);
        if (!result.Success)
        {
            await MessageDialog.ShowAsync(Window, AppText.Plain("ImportFeedList"), AppText.Get("ImportFailed", string.Join(Environment.NewLine, result.Errors))).ConfigureAwait(true);
        }
    }

    private async Task ExportAsync()
    {
        IStorageFile? file = await Window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = AppText.Plain("ExportFeedList"),
            SuggestedFileName = "feedlist.opml",
            DefaultExtension = "opml",
            FileTypeChoices = [OpmlType],
            ShowOverwritePrompt = true,
        }).ConfigureAwait(true);
        if (file?.TryGetLocalPath() is not string path)
        {
            return;
        }

        try
        {
            _runtime.FeedList.ExportFeedList(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await MessageDialog.ShowAsync(Window, AppText.Plain("ExportFeedList"), AppText.Get("ExportFailed", exception.Message)).ConfigureAwait(true);
        }
    }
}
