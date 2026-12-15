using Crea.Platform;

namespace Crea.Presentation;

/// <summary>The main window's actions (liferea's <c>app.*</c> actions).</summary>
public enum AppAction
{
    /// <summary>Update the whole feed list.</summary>
    UpdateAll,

    /// <summary>Quit Crea.</summary>
    Quit,

    /// <summary>Mark the selected node read.</summary>
    NodeMarkAllRead,

    /// <summary>Select the next unread item, in this feed or the next one.</summary>
    NextUnreadItem,

    /// <summary>Go back in the item history.</summary>
    PrevReadItem,

    /// <summary>Go forward in the item history.</summary>
    NextReadItem,

    /// <summary>Toggle the selected item's read state.</summary>
    ToggleSelectedItemReadStatus,

    /// <summary>Toggle the selected item's flag.</summary>
    ToggleSelectedItemFlag,

    /// <summary>Toggle full screen.</summary>
    Fullscreen,

    /// <summary>Zoom the active page in.</summary>
    ZoomIn,

    /// <summary>Zoom the active page out.</summary>
    ZoomOut,

    /// <summary>Reset the active page's zoom.</summary>
    ZoomReset,

    /// <summary>Show or hide the search box.</summary>
    SearchFeeds,

    /// <summary>Open the help.</summary>
    ShowHelpContents,

    /// <summary>Show the keyboard shortcuts.</summary>
    ShowShortcuts,

    /// <summary>Open the selected item's link in the external browser.</summary>
    LaunchSelectedItemInExternalBrowser,

    /// <summary>Close the current browser tab.</summary>
    CloseTab,
}

/// <summary>Modifier keys of a shortcut.</summary>
[Flags]
public enum ChordModifiers
{
    /// <summary>No modifier.</summary>
    None = 0,

    /// <summary>Control.</summary>
    Control = 1,

    /// <summary>Shift.</summary>
    Shift = 2,

    /// <summary>Alt.</summary>
    Alt = 4,

    /// <summary>Command (macOS) or the Windows/Super key.</summary>
    Meta = 8,
}

/// <summary>A key with modifiers. <see cref="Key"/> is an Avalonia <c>Key</c> name.</summary>
/// <param name="Key">The key name ("U", "F11", "OemPlus", "D0", ...).</param>
/// <param name="Modifiers">The modifiers.</param>
public sealed record KeyChord(string Key, ChordModifiers Modifiers)
{
    /// <summary>How the shortcut is written for the user ("Ctrl+U", "⌘U").</summary>
    /// <param name="os">The operating system.</param>
    /// <returns>The label.</returns>
    public string Label(OperatingSystemKind os)
    {
        string key = Key switch
        {
            "OemPlus" => "+",
            "OemMinus" => "-",
            "D0" => "0",
            "OemQuestion" => "?",
            "Add" => "+",
            _ => Key,
        };
        if (os == OperatingSystemKind.MacOs)
        {
            return (Modifiers.HasFlag(ChordModifiers.Control) ? "⌃" : string.Empty)
                + (Modifiers.HasFlag(ChordModifiers.Alt) ? "⌥" : string.Empty)
                + (Modifiers.HasFlag(ChordModifiers.Shift) ? "⇧" : string.Empty)
                + (Modifiers.HasFlag(ChordModifiers.Meta) ? "⌘" : string.Empty)
                + key;
        }

        return (Modifiers.HasFlag(ChordModifiers.Control) ? "Ctrl+" : string.Empty)
            + (Modifiers.HasFlag(ChordModifiers.Alt) ? "Alt+" : string.Empty)
            + (Modifiers.HasFlag(ChordModifiers.Shift) ? "Shift+" : string.Empty)
            + (Modifiers.HasFlag(ChordModifiers.Meta) ? "Super+" : string.Empty)
            + key;
    }
}

/// <summary>
/// liferea's accelerators (liferea_shell.c, browser_tabs.c), exactly. On macOS Control becomes
/// Command and nothing else changes (AGENT.md).
/// </summary>
public static class ShortcutMap
{
    private static readonly (AppAction Action, KeyChord Chord)[] Liferea =
    [
        (AppAction.UpdateAll, new KeyChord("U", ChordModifiers.Control)),
        (AppAction.Quit, new KeyChord("Q", ChordModifiers.Control)),
        (AppAction.NodeMarkAllRead, new KeyChord("R", ChordModifiers.Control)),
        (AppAction.NextUnreadItem, new KeyChord("N", ChordModifiers.Control)),
        (AppAction.PrevReadItem, new KeyChord("N", ChordModifiers.Control | ChordModifiers.Shift)),
        (AppAction.ToggleSelectedItemReadStatus, new KeyChord("M", ChordModifiers.Control)),
        (AppAction.ToggleSelectedItemFlag, new KeyChord("T", ChordModifiers.Control)),
        (AppAction.Fullscreen, new KeyChord("F11", ChordModifiers.None)),
        (AppAction.ZoomIn, new KeyChord("OemPlus", ChordModifiers.Control)),
        (AppAction.ZoomIn, new KeyChord("Add", ChordModifiers.Control)),
        (AppAction.ZoomIn, new KeyChord("OemPlus", ChordModifiers.Control | ChordModifiers.Shift)),
        (AppAction.ZoomOut, new KeyChord("OemMinus", ChordModifiers.Control)),
        (AppAction.ZoomOut, new KeyChord("Subtract", ChordModifiers.Control)),
        (AppAction.ZoomReset, new KeyChord("D0", ChordModifiers.Control)),
        (AppAction.ZoomReset, new KeyChord("NumPad0", ChordModifiers.Control)),
        (AppAction.SearchFeeds, new KeyChord("F", ChordModifiers.Control)),
        (AppAction.ShowHelpContents, new KeyChord("F1", ChordModifiers.None)),
        (AppAction.ShowShortcuts, new KeyChord("OemQuestion", ChordModifiers.Control | ChordModifiers.Shift)),
        (AppAction.LaunchSelectedItemInExternalBrowser, new KeyChord("D", ChordModifiers.Control)),
        (AppAction.CloseTab, new KeyChord("W", ChordModifiers.Control)),
    ];

    /// <summary>
    /// The shortcuts for an operating system. liferea's <c>&lt;Control&gt;plus</c> and
    /// <c>&lt;Control&gt;equal</c> are the same key on US keyboards (<c>OemPlus</c>, with and without
    /// Shift), plus the keypad; <c>&lt;Control&gt;question</c> is Ctrl+Shift+/.
    /// </summary>
    /// <param name="os">The operating system.</param>
    /// <returns>Every action's shortcuts.</returns>
    public static IReadOnlyList<(AppAction Action, KeyChord Chord)> For(OperatingSystemKind os) =>
        os == OperatingSystemKind.MacOs ? [.. Liferea.Select(static entry => (entry.Action, ToCommand(entry.Chord)))] : Liferea;

    /// <summary>The action of a pressed key, if any.</summary>
    /// <param name="os">The operating system.</param>
    /// <param name="chord">The key.</param>
    /// <returns>The action, or null.</returns>
    public static AppAction? Find(OperatingSystemKind os, KeyChord chord) =>
        For(os).Where(entry => entry.Chord == chord).Select(static entry => (AppAction?)entry.Action).FirstOrDefault();

    private static KeyChord ToCommand(KeyChord chord) =>
        chord.Modifiers.HasFlag(ChordModifiers.Control)
            ? chord with { Modifiers = (chord.Modifiers & ~ChordModifiers.Control) | ChordModifiers.Meta }
            : chord;
}
