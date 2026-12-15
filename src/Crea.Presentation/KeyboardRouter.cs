using Crea.Platform;

namespace Crea.Presentation;

/// <summary>Where the keyboard focus is, as far as the window's key handler cares.</summary>
public enum FocusArea
{
    /// <summary>Nothing in particular (the window, a button).</summary>
    Other,

    /// <summary>The feed list.</summary>
    FeedList,

    /// <summary>The item list.</summary>
    ItemList,

    /// <summary>A text entry (search, URL).</summary>
    TextEntry,

    /// <summary>The web view.</summary>
    WebView,
}

/// <summary>What a key does in the main window besides the shortcuts.</summary>
public enum KeyCommand
{
    /// <summary>Nothing: the key goes to the focused control.</summary>
    None,

    /// <summary>Scroll the item view a page; at its end, go to the next unread item (headline skimming).</summary>
    Skim,

    /// <summary>Next unread item.</summary>
    NextUnread,

    /// <summary>Next item.</summary>
    NextItem,

    /// <summary>Previous item.</summary>
    PreviousItem,

    /// <summary>Previous feed, then its first item.</summary>
    PreviousFeed,

    /// <summary>Next feed, then its first item.</summary>
    NextFeed,

    /// <summary>Save Link: the selected item's link to the chosen file (Crea's own key, y).</summary>
    SaveLink,

    /// <summary>Remove the selected item.</summary>
    RemoveItem,

    /// <summary>Delete the selected node, asking first (Delete in the feed list).</summary>
    FeedListDelete,

    /// <summary>Delete the selected node without asking (Shift+Delete in the feed list).</summary>
    FeedListDeleteNow,

    /// <summary>Toggle the selected item's read state (Space in the item list when it does not skim).</summary>
    ToggleRead,

    /// <summary>Open the selected item's link (Enter in the item list).</summary>
    LaunchItem,
}

/// <summary>
/// The key handlers of liferea's main window, in the order GTK runs them: the window's handler
/// (on_shell_key_pressed_event, capture phase) first, then the focused list's own
/// (feed_list_view_key_pressed_cb, on_item_list_view_key_pressed_event).
/// The window: Space skims when its modifier matches <c>browse-key-setting</c> (plain Space is left
/// to the web view when it has focus); n, f, b, u, d and Delete work without modifiers, outside
/// text entries and the web view. The feed list: Delete asks before deleting the node,
/// Shift+Delete does not. The item list: Delete removes the item, Space toggles its read state,
/// Enter opens it. liferea's plain Space also skimmed while typing in the search box (UI bug 1);
/// Crea leaves text entries alone.
/// </summary>
public static class KeyboardRouter
{
    /// <summary>Decides what a key does.</summary>
    /// <param name="key">The Avalonia key name.</param>
    /// <param name="modifiers">The modifiers held.</param>
    /// <param name="focus">Where the focus is.</param>
    /// <param name="browseKeySetting">The <c>browse-key-setting</c>: 0 Space, 1 Ctrl+Space, 2 Alt+Space.</param>
    /// <returns>The command.</returns>
    public static KeyCommand Route(string key, ChordModifiers modifiers, FocusArea focus, int browseKeySetting)
    {
        ArgumentNullException.ThrowIfNull(key);
        KeyCommand window = RouteWindow(key, modifiers, focus, browseKeySetting);
        if (window != KeyCommand.None)
        {
            return window;
        }

        return focus switch
        {
            FocusArea.FeedList when key == "Delete" && modifiers == ChordModifiers.None => KeyCommand.FeedListDelete,
            FocusArea.FeedList when key == "Delete" && modifiers.HasFlag(ChordModifiers.Shift) => KeyCommand.FeedListDeleteNow,
            FocusArea.ItemList => key switch
            {
                "Delete" => KeyCommand.RemoveItem,
                "Space" => KeyCommand.ToggleRead,
                "Enter" or "Return" => KeyCommand.LaunchItem,
                _ => KeyCommand.None,
            },
            _ => KeyCommand.None,
        };
    }

    /// <summary>Whether Crea takes a key at all (an accelerator or a window key), so it must not reach the focused control.</summary>
    /// <param name="os">The operating system (accelerators).</param>
    /// <param name="key">The key name.</param>
    /// <param name="modifiers">The modifiers held.</param>
    /// <param name="focus">Where the focus is.</param>
    /// <param name="browseKeySetting">The <c>browse-key-setting</c>.</param>
    /// <returns>True when Crea handles the key.</returns>
    public static bool Takes(OperatingSystemKind os, string key, ChordModifiers modifiers, FocusArea focus, int browseKeySetting) =>
        ShortcutMap.Find(os, new KeyChord(key, modifiers)) is not null || Route(key, modifiers, focus, browseKeySetting) != KeyCommand.None;

    private static KeyCommand RouteWindow(string key, ChordModifiers modifiers, FocusArea focus, int browseKeySetting)
    {
        if (key == "Space" && focus != FocusArea.TextEntry)
        {
            bool matches = browseKeySetting switch
            {
                1 => modifiers.HasFlag(ChordModifiers.Control),
                2 => modifiers.HasFlag(ChordModifiers.Alt),
                _ => modifiers == ChordModifiers.None && focus != FocusArea.WebView,
            };
            if (matches)
            {
                return KeyCommand.Skim;
            }
        }

        if (modifiers != ChordModifiers.None || focus is FocusArea.TextEntry or FocusArea.WebView)
        {
            return KeyCommand.None;
        }

        return key switch
        {
            // The window passes Delete on to the feed list, which handles it itself.
            "Delete" => focus == FocusArea.FeedList ? KeyCommand.None : KeyCommand.RemoveItem,
            "N" => KeyCommand.NextUnread,
            "F" => KeyCommand.NextItem,
            "B" => KeyCommand.PreviousItem,
            "U" => KeyCommand.PreviousFeed,
            "D" => KeyCommand.NextFeed,
            "Y" => KeyCommand.SaveLink, // Crea's own: liferea left y free
            _ => KeyCommand.None,
        };
    }
}

/// <summary>
/// Windows virtual-key codes (what Chromium reports for every platform) as the key names
/// <see cref="ShortcutMap"/> and <see cref="KeyboardRouter"/> use, so keys pressed while a web view
/// has the focus reach Crea's shortcuts too.
/// </summary>
public static class VirtualKeys
{
    /// <summary>The key name of a virtual-key code.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The name, or null for keys Crea never uses.</returns>
    public static string? NameOf(int code) => code switch
    {
        >= 0x41 and <= 0x5A => ((char)code).ToString(),
        >= 0x30 and <= 0x39 => "D" + (char)code,
        >= 0x60 and <= 0x69 => "NumPad" + (char)('0' + code - 0x60),
        >= 0x70 and <= 0x87 => "F" + (code - 0x6F).ToString(System.Globalization.CultureInfo.InvariantCulture),
        0x08 => "Back",
        0x09 => "Tab",
        0x0D => "Return",
        0x1B => "Escape",
        0x20 => "Space",
        0x2E => "Delete",
        0x6B => "Add",
        0x6D => "Subtract",
        0xBB => "OemPlus",
        0xBD => "OemMinus",
        0xBF => "OemQuestion",
        _ => null,
    };
}
