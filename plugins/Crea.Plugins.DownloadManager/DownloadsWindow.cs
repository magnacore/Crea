using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Crea.Plugins.DownloadManager.Resources;

namespace Crea.Plugins.DownloadManager;

/// <summary>
/// liferea's "Liferea Download Manager" window: one row per download (address, progress or status,
/// an Open button when saved), "Download Location" and "Clear" at the top. Closing hides it.
/// </summary>
internal sealed class DownloadsWindow : Window
{
    private readonly DownloadQueue _queue;
    private readonly Action<string> _open;
    private readonly Action<string> _setFolder;
    private readonly StackPanel _rows = new() { Spacing = 6, Margin = new Avalonia.Thickness(6) };

    public DownloadsWindow(DownloadQueue queue, Action<string> open, Func<string> folder, Action<string> setFolder)
    {
        _queue = queue;
        _open = open;
        _setFolder = setFolder;
        Title = DownloadManagerText.Get("WindowTitle");
        Width = 640;
        Height = 400;
        Button location = new() { Content = DownloadManagerText.Get("DownloadLocation") };
        location.Click += async (_, _) =>
        {
            IStorageFolder? start = await StorageProvider.TryGetFolderFromPathAsync(folder()).ConfigureAwait(true);
            IReadOnlyList<IStorageFolder> chosen = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = DownloadManagerText.Get("DownloadLocation"), SuggestedStartLocation = start, AllowMultiple = false }).ConfigureAwait(true);
            if (chosen.Count > 0 && chosen[0].TryGetLocalPath() is string path)
            {
                _setFolder(path);
            }
        };
        Button clear = new() { Content = DownloadManagerText.Get("Clear") };
        clear.Click += (_, _) =>
        {
            _queue.Clear();
            Rebuild();
        };
        DockPanel layout = new();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Avalonia.Thickness(6) };
        buttons.Children.Add(location);
        buttons.Children.Add(clear);
        DockPanel.SetDock(buttons, Dock.Top);
        layout.Children.Add(buttons);
        layout.Children.Add(new ScrollViewer { Content = _rows });
        Content = layout;
        Closing += (_, e) =>
        {
            if (!e.IsProgrammatic)
            {
                e.Cancel = true;
                Hide();
            }
        };
        queue.Changed += (_, _) => Rebuild();
        Rebuild();
    }

    private void Rebuild()
    {
        _rows.Children.Clear();
        foreach (Download download in _queue.Downloads)
        {
            DockPanel row = new();
            StackPanel text = new() { Spacing = 4 };
            text.Children.Add(new TextBlock { Text = download.Url, TextTrimming = TextTrimming.CharacterEllipsis });
            switch (download.State)
            {
                case DownloadState.Pending:
                    text.Children.Add(new TextBlock { Text = DownloadManagerText.Get("Pending") });
                    break;
                case DownloadState.Running:
                    text.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = download.Fraction ?? 0, IsIndeterminate = download.Fraction is null, ShowProgressText = download.Fraction is not null });
                    break;
                case DownloadState.Failed:
                    text.Children.Add(new TextBlock { Text = download.Error is null ? DownloadManagerText.Get("Failed") : DownloadManagerText.Format("FailedBecause", download.Error), Foreground = Brushes.IndianRed });
                    break;
                case DownloadState.Finished when download.FileName is string file:
                    Button open = new() { Content = DownloadManagerText.Get("Open"), Margin = new Avalonia.Thickness(6, 0, 0, 0) };
                    open.Click += (_, _) => _open(file);
                    DockPanel.SetDock(open, Dock.Right);
                    row.Children.Add(open);
                    text.Children.Add(new TextBlock { Text = file, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
                    break;
            }

            row.Children.Add(text);
            _rows.Children.Add(row);
            _rows.Children.Add(new Separator());
        }
    }
}
