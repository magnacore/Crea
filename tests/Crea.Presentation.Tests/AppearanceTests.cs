using Crea.Platform;
using Crea.Rendering;

namespace Crea.Presentation.Tests;

/// <summary>The theme rule (follow the OS, dark by default) and liferea's view modes.</summary>
public sealed class AppearanceTests
{
    [Theory]
    [InlineData(OsColorScheme.Light, PageTheme.Light)]
    [InlineData(OsColorScheme.Dark, PageTheme.Dark)]
    [InlineData(OsColorScheme.NoPreference, PageTheme.Dark)]
    [InlineData(OsColorScheme.Unknown, PageTheme.Dark)]
    public void TheThemeFollowsTheOsAndIsDarkWithoutAPreference(OsColorScheme scheme, PageTheme expected) =>
        Assert.Equal(expected, ThemeResolver.Resolve(scheme));

    [Theory]
    [InlineData(0, ViewMode.Normal)]
    [InlineData(1, ViewMode.Wide)]
    [InlineData(2, ViewMode.Automatic)]
    [InlineData(7, ViewMode.Normal)]
    [InlineData(-1, ViewMode.Normal)]
    public void TheViewModeSettingIsRead(int setting, ViewMode expected) => Assert.Equal(expected, ViewModes.FromSetting(setting));

    [Fact]
    public void AutomaticIsWideWhenTheSpaceBesideTheFeedListIsWiderThanTheWindowIsHigh()
    {
        Assert.Equal(ViewMode.Wide, ViewModes.Effective(ViewMode.Automatic, 1600, 300, 900));
        Assert.Equal(ViewMode.Normal, ViewModes.Effective(ViewMode.Automatic, 1100, 300, 900));
        Assert.Equal(ViewMode.Normal, ViewModes.Effective(ViewMode.Automatic, 1200, 300, 900)); // equal is not wider
        Assert.Equal(ViewMode.Normal, ViewModes.Effective(ViewMode.Normal, 3000, 0, 100));
        Assert.Equal(ViewMode.Wide, ViewModes.Effective(ViewMode.Wide, 100, 0, 3000));
    }
}
