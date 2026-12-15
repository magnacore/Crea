using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Crea.App.Resources;
using Crea.Platform;
using Crea.Presentation;

namespace Crea.App.Dialogs;

/// <summary>
/// The keyboard shortcuts (liferea's shortcuts window). liferea's window listed 14 of them; Crea
/// lists every accelerator from <see cref="ShortcutMap"/> plus the window's single keys.
/// </summary>
public sealed class ShortcutsWindow : Window
{
    /// <summary>Creates the window for an operating system's shortcuts.</summary>
    /// <param name="os">The operating system.</param>
    /// <param name="browseKeySetting">The <c>browse-key-setting</c> (which Space skims).</param>
    public ShortcutsWindow(OperatingSystemKind os, int browseKeySetting)
    {
        Title = AppText.Get("ShortcutsTitle");
        Width = 560;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        Grid grid = new() { Margin = new Thickness(20), ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 24, RowSpacing = 6 };
        int row = 0;
        void Add(string keys, string description)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            TextBlock key = new() { Text = keys, FontWeight = FontWeight.SemiBold };
            TextBlock text = new() { Text = description, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(key, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            grid.Children.Add(key);
            grid.Children.Add(text);
            row++;
        }

        foreach (IGrouping<AppAction, KeyChord> action in ShortcutMap.For(os).GroupBy(static entry => entry.Action, static entry => entry.Chord))
        {
            Add(string.Join("  ", action.Select(chord => chord.Label(os)).Distinct()), AppText.Get(DescriptionOf(action.Key)));
        }

        // The skim key stays Ctrl on macOS: Cmd+Space belongs to the system (Spotlight).
        ChordModifiers skim = browseKeySetting switch
        {
            1 => ChordModifiers.Control,
            2 => ChordModifiers.Alt,
            _ => ChordModifiers.None,
        };
        Add(new KeyChord("Space", skim).Label(os), AppText.Get("ShortcutSkim"));
        Add("N", AppText.Get("ShortcutLetterN"));
        Add("F", AppText.Get("ShortcutLetterF"));
        Add("B", AppText.Get("ShortcutLetterB"));
        Add("U", AppText.Get("ShortcutLetterU"));
        Add("D", AppText.Get("ShortcutLetterD"));
        Add("Y", AppText.Get("ShortcutLetterY"));
        Add("Delete", AppText.Get("ShortcutDelete"));

        Content = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    private static string DescriptionOf(AppAction action) => action switch
    {
        AppAction.UpdateAll => "ShortcutUpdateAll",
        AppAction.Quit => "ShortcutQuit",
        AppAction.NodeMarkAllRead => "ShortcutMarkAllRead",
        AppAction.NextUnreadItem => "ShortcutNextUnread",
        AppAction.PrevReadItem => "ShortcutPrevRead",
        AppAction.NextReadItem => "ShortcutNextRead",
        AppAction.ToggleSelectedItemReadStatus => "ShortcutToggleRead",
        AppAction.ToggleSelectedItemFlag => "ShortcutToggleFlag",
        AppAction.Fullscreen => "ShortcutFullscreen",
        AppAction.ZoomIn => "ShortcutZoomIn",
        AppAction.ZoomOut => "ShortcutZoomOut",
        AppAction.ZoomReset => "ShortcutZoomReset",
        AppAction.SearchFeeds => "ShortcutSearch",
        AppAction.ShowHelpContents => "ShortcutHelp",
        AppAction.ShowShortcuts => "ShortcutShortcuts",
        AppAction.LaunchSelectedItemInExternalBrowser => "ShortcutExternal",
        AppAction.CloseTab => "ShortcutCloseTab",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };
}
