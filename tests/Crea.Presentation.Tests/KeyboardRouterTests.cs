namespace Crea.Presentation.Tests;

/// <summary>liferea's window, feed list and item list key handlers: skimming and the single-letter keys.</summary>
public sealed class KeyboardRouterTests
{
    [Theory]
    [InlineData("N", KeyCommand.NextUnread)]
    [InlineData("F", KeyCommand.NextItem)]
    [InlineData("B", KeyCommand.PreviousItem)]
    [InlineData("U", KeyCommand.PreviousFeed)]
    [InlineData("D", KeyCommand.NextFeed)]
    [InlineData("Delete", KeyCommand.RemoveItem)]
    [InlineData("X", KeyCommand.None)]
    public void LettersWorkWithoutModifiersOutsideTextAndPages(string key, KeyCommand expected)
    {
        Assert.Equal(expected, KeyboardRouter.Route(key, ChordModifiers.None, FocusArea.ItemList, 0));
        Assert.Equal(expected, KeyboardRouter.Route(key, ChordModifiers.None, FocusArea.Other, 0));
        Assert.Equal(KeyCommand.None, KeyboardRouter.Route(key, ChordModifiers.Alt, FocusArea.Other, 0));
        Assert.Equal(KeyCommand.None, KeyboardRouter.Route(key, ChordModifiers.Shift, FocusArea.Other, 0));
    }

    [Theory]
    [InlineData(FocusArea.TextEntry)]
    [InlineData(FocusArea.WebView)]
    public void LettersAreLeftToTextEntriesAndPages(FocusArea focus)
    {
        foreach (string key in (string[])["N", "F", "B", "U", "D", "Delete"])
        {
            Assert.Equal(KeyCommand.None, KeyboardRouter.Route(key, ChordModifiers.None, focus, 0));
        }
    }

    [Fact]
    public void DeleteInTheFeedListAsksAndShiftDeleteDoesNot()
    {
        Assert.Equal(KeyCommand.FeedListDelete, KeyboardRouter.Route("Delete", ChordModifiers.None, FocusArea.FeedList, 0));
        Assert.Equal(KeyCommand.FeedListDeleteNow, KeyboardRouter.Route("Delete", ChordModifiers.Shift, FocusArea.FeedList, 0));
        Assert.Equal(KeyCommand.None, KeyboardRouter.Route("Delete", ChordModifiers.Control, FocusArea.FeedList, 0));
    }

    [Fact]
    public void TheItemListHandlesDeleteSpaceAndEnterItself()
    {
        Assert.Equal(KeyCommand.RemoveItem, KeyboardRouter.Route("Delete", ChordModifiers.Shift, FocusArea.ItemList, 0));
        Assert.Equal(KeyCommand.ToggleRead, KeyboardRouter.Route("Space", ChordModifiers.None, FocusArea.ItemList, 1));
        Assert.Equal(KeyCommand.ToggleRead, KeyboardRouter.Route("Space", ChordModifiers.Control, FocusArea.ItemList, 0));
        Assert.Equal(KeyCommand.LaunchItem, KeyboardRouter.Route("Return", ChordModifiers.None, FocusArea.ItemList, 0));
        Assert.Equal(KeyCommand.LaunchItem, KeyboardRouter.Route("Enter", ChordModifiers.None, FocusArea.ItemList, 0));
        Assert.Equal(KeyCommand.None, KeyboardRouter.Route("Return", ChordModifiers.None, FocusArea.FeedList, 0));
    }

    [Theory]
    [InlineData(0, ChordModifiers.None)]
    [InlineData(1, ChordModifiers.Control)]
    [InlineData(2, ChordModifiers.Alt)]
    public void TheBrowseKeySettingChoosesTheSkimKey(int setting, ChordModifiers modifiers)
    {
        Assert.Equal(KeyCommand.Skim, KeyboardRouter.Route("Space", modifiers, FocusArea.ItemList, setting));
        Assert.Equal(KeyCommand.Skim, KeyboardRouter.Route("Space", modifiers, FocusArea.Other, setting));
        foreach (ChordModifiers other in (ChordModifiers[])[ChordModifiers.None, ChordModifiers.Control, ChordModifiers.Alt])
        {
            if (other != modifiers)
            {
                Assert.Equal(KeyCommand.None, KeyboardRouter.Route("Space", other, FocusArea.Other, setting));
            }
        }
    }

    [Fact]
    public void PlainSpaceIsLeftToThePageAndToTextEntries()
    {
        Assert.Equal(KeyCommand.None, KeyboardRouter.Route("Space", ChordModifiers.None, FocusArea.WebView, 0));
        Assert.Equal(KeyCommand.None, KeyboardRouter.Route("Space", ChordModifiers.None, FocusArea.TextEntry, 0));
        Assert.Equal(KeyCommand.Skim, KeyboardRouter.Route("Space", ChordModifiers.Control, FocusArea.WebView, 1));
        Assert.Equal(KeyCommand.None, KeyboardRouter.Route("Space", ChordModifiers.Control, FocusArea.TextEntry, 1));
    }

    [Theory]
    [InlineData(0x51, "Q")]
    [InlineData(0x30, "D0")]
    [InlineData(0x60, "NumPad0")]
    [InlineData(0x70, "F1")]
    [InlineData(0x7A, "F11")]
    [InlineData(0x20, "Space")]
    [InlineData(0x0D, "Return")]
    [InlineData(0x2E, "Delete")]
    [InlineData(0xBB, "OemPlus")]
    [InlineData(0xBD, "OemMinus")]
    [InlineData(0xBF, "OemQuestion")]
    [InlineData(0x6B, "Add")]
    [InlineData(0x6D, "Subtract")]
    [InlineData(0x10, null)]
    public void ChromiumKeyCodesBecomeKeyNames(int code, string? expected) => Assert.Equal(expected, VirtualKeys.NameOf(code));

    [Fact]
    public void EveryShortcutKeyHasAVirtualKeyCode()
    {
        HashSet<string> names = [.. Enumerable.Range(0, 256).Select(VirtualKeys.NameOf).OfType<string>()];

        Assert.All(ShortcutMap.For(Crea.Platform.OperatingSystemKind.Linux), entry => Assert.Contains(entry.Chord.Key, names));
        Assert.All((string[])["Space", "N", "F", "B", "U", "D", "Delete", "Return"], key => Assert.Contains(key, names));
    }

    [Fact]
    public void CreaTakesItsShortcutsInPagesButLeavesTypingAlone()
    {
        Assert.True(KeyboardRouter.Takes(Crea.Platform.OperatingSystemKind.Linux, "Q", ChordModifiers.Control, FocusArea.WebView, 0));
        Assert.True(KeyboardRouter.Takes(Crea.Platform.OperatingSystemKind.Linux, "Space", ChordModifiers.Control, FocusArea.WebView, 1));
        Assert.False(KeyboardRouter.Takes(Crea.Platform.OperatingSystemKind.Linux, "N", ChordModifiers.None, FocusArea.WebView, 0));
        Assert.False(KeyboardRouter.Takes(Crea.Platform.OperatingSystemKind.Linux, "Space", ChordModifiers.None, FocusArea.WebView, 0));
        Assert.False(KeyboardRouter.Takes(Crea.Platform.OperatingSystemKind.MacOs, "Q", ChordModifiers.Control, FocusArea.WebView, 0));
        Assert.True(KeyboardRouter.Takes(Crea.Platform.OperatingSystemKind.MacOs, "Q", ChordModifiers.Meta, FocusArea.WebView, 0));
    }
}
