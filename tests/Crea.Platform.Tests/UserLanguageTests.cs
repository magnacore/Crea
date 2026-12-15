using System.Globalization;

namespace Crea.Platform.Tests;

/// <summary>The language Crea speaks: gettext's LANGUAGE list on Linux, as liferea followed it.</summary>
public sealed class UserLanguageTests
{
    private static readonly HashSet<string> Translated = ["de", "fr", "pt-BR", "sr"];

    private static CultureInfo? Resolve(OperatingSystemKind kind, params (string Name, string Value)[] variables)
    {
        Dictionary<string, string> environment = variables.ToDictionary(static variable => variable.Name, static variable => variable.Value);
        return UserLanguage.Resolve(kind, name => environment.GetValueOrDefault(name), static culture => Translated.Contains(culture.Name));
    }

    [Fact]
    public void TheFirstListedLanguageWithATranslationWins()
    {
        Assert.Equal("fr", Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "xx:fr:de"), ("LANG", "en_US.UTF-8"))?.Name);
        Assert.Equal("fr", Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "es:fr"), ("LANG", "es_ES.UTF-8"))?.Name); // Spanish is a language, but Crea has no Spanish here
        Assert.Equal("de-AT", Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "de_AT:fr"), ("LANG", "de_AT.UTF-8"))?.Name); // de covers de-AT
        Assert.Equal("pt-BR", Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "pt_BR"), ("LC_ALL", "pt_BR.UTF-8"))?.Name);
        Assert.Equal("en-GB", Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "en_GB:de"), ("LANG", "de_DE.UTF-8"))?.Name); // English is Crea's own
    }

    [Fact]
    public void LanguageIsIgnoredWithoutALocaleOrAnything()
    {
        Assert.Null(Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "de"), ("LANG", "C")));
        Assert.Null(Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "de"), ("LC_ALL", "POSIX"), ("LANG", "de_DE.UTF-8"))); // LC_ALL decides first
        Assert.Null(Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "de"))); // no locale at all is C
        Assert.Null(Resolve(OperatingSystemKind.Linux, ("LANG", "de_DE.UTF-8"))); // .NET reads LANG itself
        Assert.Null(Resolve(OperatingSystemKind.Linux, ("LANGUAGE", "xx:yy"), ("LANG", "de_DE.UTF-8"))); // nothing Crea speaks
    }

    [Fact]
    public void OnlyLinuxFollowsLanguage()
    {
        Assert.Null(Resolve(OperatingSystemKind.Windows, ("LANGUAGE", "de"), ("LANG", "de_DE.UTF-8")));
        Assert.Null(Resolve(OperatingSystemKind.MacOs, ("LANGUAGE", "de"), ("LANG", "de_DE.UTF-8")));
    }

    [Theory]
    [InlineData("pt_BR", "pt-BR")]
    [InlineData("de_DE.UTF-8", "de-DE")]
    [InlineData("sr@latin", "sr")]
    [InlineData("zh_CN", "zh-CN")]
    [InlineData("C", null)]
    [InlineData("POSIX", null)]
    [InlineData("", null)]
    [InlineData("not a language", null)]
    public void GettextNamesBecomeCultures(string name, string? expected) => Assert.Equal(expected, UserLanguage.CultureOf(name)?.Name);
}
