using Tmds.DBus.Protocol;

namespace Crea.Platform.Tests;

/// <summary>The portal's <c>color-scheme</c> values.</summary>
public sealed class ColorSchemeTests
{
    [Theory]
    [InlineData(0u, OsColorScheme.NoPreference)]
    [InlineData(1u, OsColorScheme.Dark)]
    [InlineData(2u, OsColorScheme.Light)]
    [InlineData(3u, OsColorScheme.Unknown)]
    public void PortalValuesAreRead(uint value, OsColorScheme expected) => Assert.Equal(expected, PortalColorScheme.FromValue(value));

    [Fact]
    public void TheReadAnswersWrappingIsUnwrapped()
    {
        Assert.Equal(OsColorScheme.Dark, PortalColorScheme.Decode(VariantValue.UInt32(1)));
        Assert.Equal(OsColorScheme.Light, PortalColorScheme.Decode(VariantValue.Variant(VariantValue.UInt32(2))));
        Assert.Equal(OsColorScheme.NoPreference, PortalColorScheme.Decode(VariantValue.Variant(VariantValue.Variant(VariantValue.UInt32(0)))));
    }

    [Fact]
    public void AnswersOfAnotherTypeAreUnknown()
    {
        Assert.Equal(OsColorScheme.Unknown, PortalColorScheme.Decode(VariantValue.String("dark")));
        Assert.Equal(OsColorScheme.Unknown, PortalColorScheme.Decode(VariantValue.Int32(1)));
    }
}
