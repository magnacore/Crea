using Crea.Platform;

namespace Crea.Presentation.Tests;

/// <summary>liferea's accelerators, and Ctrl becoming Cmd on macOS only.</summary>
public sealed class ShortcutsTests
{
    public static TheoryData<string, ChordModifiers, AppAction> Liferea => new()
    {
        { "U", ChordModifiers.Control, AppAction.UpdateAll },
        { "Q", ChordModifiers.Control, AppAction.Quit },
        { "R", ChordModifiers.Control, AppAction.NodeMarkAllRead },
        { "N", ChordModifiers.Control, AppAction.NextUnreadItem },
        { "N", ChordModifiers.Control | ChordModifiers.Shift, AppAction.PrevReadItem },
        { "M", ChordModifiers.Control, AppAction.ToggleSelectedItemReadStatus },
        { "T", ChordModifiers.Control, AppAction.ToggleSelectedItemFlag },
        { "F11", ChordModifiers.None, AppAction.Fullscreen },
        { "OemPlus", ChordModifiers.Control, AppAction.ZoomIn },
        { "OemPlus", ChordModifiers.Control | ChordModifiers.Shift, AppAction.ZoomIn },
        { "Add", ChordModifiers.Control, AppAction.ZoomIn },
        { "OemMinus", ChordModifiers.Control, AppAction.ZoomOut },
        { "Subtract", ChordModifiers.Control, AppAction.ZoomOut },
        { "D0", ChordModifiers.Control, AppAction.ZoomReset },
        { "NumPad0", ChordModifiers.Control, AppAction.ZoomReset },
        { "F", ChordModifiers.Control, AppAction.SearchFeeds },
        { "F1", ChordModifiers.None, AppAction.ShowHelpContents },
        { "OemQuestion", ChordModifiers.Control | ChordModifiers.Shift, AppAction.ShowShortcuts },
        { "D", ChordModifiers.Control, AppAction.LaunchSelectedItemInExternalBrowser },
        { "W", ChordModifiers.Control, AppAction.CloseTab },
    };

    [Theory]
    [MemberData(nameof(Liferea))]
    public void LinuxAndWindowsUseLifereasAccelerators(string key, ChordModifiers modifiers, AppAction action)
    {
        Assert.Equal(action, ShortcutMap.Find(OperatingSystemKind.Linux, new KeyChord(key, modifiers)));
        Assert.Equal(action, ShortcutMap.Find(OperatingSystemKind.Windows, new KeyChord(key, modifiers)));
    }

    [Theory]
    [MemberData(nameof(Liferea))]
    public void MacOsSwapsControlForCommandAndNothingElse(string key, ChordModifiers modifiers, AppAction action)
    {
        ChordModifiers mac = modifiers.HasFlag(ChordModifiers.Control) ? (modifiers & ~ChordModifiers.Control) | ChordModifiers.Meta : modifiers;

        Assert.Equal(action, ShortcutMap.Find(OperatingSystemKind.MacOs, new KeyChord(key, mac)));
        if (modifiers.HasFlag(ChordModifiers.Control))
        {
            Assert.Null(ShortcutMap.Find(OperatingSystemKind.MacOs, new KeyChord(key, modifiers)));
            Assert.Null(ShortcutMap.Find(OperatingSystemKind.Linux, new KeyChord(key, mac)));
        }
    }

    [Fact]
    public void EveryShortcutIsListedAndNoChordIsTakenTwice()
    {
        IReadOnlyList<(AppAction Action, KeyChord Chord)> map = ShortcutMap.For(OperatingSystemKind.Linux);

        Assert.Equal(Liferea.Count, map.Count);
        Assert.Equal(map.Count, map.Select(static entry => entry.Chord).Distinct().Count());
    }

    [Fact]
    public void KeysWithoutTheirModifiersDoNothing()
    {
        Assert.Null(ShortcutMap.Find(OperatingSystemKind.Linux, new KeyChord("U", ChordModifiers.None)));
        Assert.Null(ShortcutMap.Find(OperatingSystemKind.Linux, new KeyChord("U", ChordModifiers.Control | ChordModifiers.Alt)));
    }

    [Fact]
    public void LabelsAreWrittenTheWayEachSystemWritesThem()
    {
        KeyChord shortcuts = new("OemQuestion", ChordModifiers.Control | ChordModifiers.Shift);
        KeyChord macShortcuts = ShortcutMap.For(OperatingSystemKind.MacOs).Single(static entry => entry.Action == AppAction.ShowShortcuts).Chord;

        Assert.Equal("Ctrl+Shift+?", shortcuts.Label(OperatingSystemKind.Linux));
        Assert.Equal("⇧⌘?", macShortcuts.Label(OperatingSystemKind.MacOs));
        Assert.Equal("Ctrl+0", new KeyChord("D0", ChordModifiers.Control).Label(OperatingSystemKind.Windows));
        Assert.Equal("F11", new KeyChord("F11", ChordModifiers.None).Label(OperatingSystemKind.MacOs));
    }
}
