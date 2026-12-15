using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Crea.App.Resources;
using Crea.Presentation.Dialogs;

namespace Crea.App.Dialogs;

/// <summary>The preferences window: the view model applies every change; this window only closes and hosts plugin settings.</summary>
public sealed partial class PreferencesWindow : Window
{
    /// <summary>Creates the window.</summary>
    /// <param name="preferences">The preferences.</param>
    public PreferencesWindow(PreferencesViewModel preferences)
    {
        InitializeComponent();
        DataContext = preferences;
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>Picks an existing file for Save Link (a new one is typed in): an open picker, since Crea only ever appends to it.</summary>
    private async void OnChooseSaveLinkFile(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = AppText.Get("SaveLinkSection"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Text") { Patterns = ["*.txt"] }, FilePickerFileTypes.All],
        }).ConfigureAwait(true);
        if (files.Count > 0 && files[0].TryGetLocalPath() is string path && DataContext is PreferencesViewModel preferences)
        {
            preferences.SaveLinkFile = path;
        }
    }

    /// <summary>A plugin's settings view in its own window (liferea's create_configure_widget).</summary>
    private void OnConfigure(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: PluginRowViewModel row } && row.CreateConfigureView() is Control view)
        {
            new Window
            {
                Title = row.Info.Name,
                Content = view,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            }.Show(this);
        }
    }
}
