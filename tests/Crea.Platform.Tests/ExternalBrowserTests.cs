using System.Diagnostics;

namespace Crea.Platform.Tests;

/// <summary>The manual browser command (liferea's browser_execute): split like a shell, run without one.</summary>
public sealed class ExternalBrowserTests
{
    [Theory]
    [InlineData("firefox", new[] { "firefox" })]
    [InlineData("  firefox   --new-tab  %s ", new[] { "firefox", "--new-tab", "%s" })]
    [InlineData("'my browser' %s", new[] { "my browser", "%s" })]
    [InlineData("\"C:\\\\Program Files\\\\b.exe\" %s", new[] { "C:\\Program Files\\b.exe", "%s" })]
    [InlineData("a\\ b \"x\\\"y\" 'it''s'", new[] { "a b", "x\"y", "its" })]
    [InlineData("\"$HOME\" `x`", new[] { "$HOME", "`x`" })]
    [InlineData("", new string[0])]
    public void CommandsAreSplitLikeAShell(string command, string[] expected) =>
        Assert.Equal(expected, ExternalBrowser.Split(command));

    [Theory]
    [InlineData("firefox 'unclosed")]
    [InlineData("firefox \"unclosed")]
    [InlineData("firefox \\")]
    public void UnbalancedQuotingIsRefused(string command) =>
        Assert.Throws<BrowserCommandException>(() => ExternalBrowser.Split(command));

    [Fact]
    public void TheAddressReplacesEveryPlaceholder()
    {
        ProcessStartInfo start = ExternalBrowser.CreateStartInfo("browser --url=%s --again %s", "https://a.example/?q=1");

        Assert.Equal("browser", start.FileName);
        Assert.Equal(["--url=https://a.example/?q=1", "--again", "https://a.example/?q=1"], start.ArgumentList);
        Assert.False(start.UseShellExecute);
    }

    [Fact]
    public void TheAddressIsAppendedWithoutAPlaceholder()
    {
        ProcessStartInfo start = ExternalBrowser.CreateStartInfo("'my browser' -new", "https://a.example/");

        Assert.Equal("my browser", start.FileName);
        Assert.Equal(["-new", "https://a.example/"], start.ArgumentList);
    }

    [Fact]
    public void AnAddressNeverBecomesACommand()
    {
        ProcessStartInfo start = ExternalBrowser.CreateStartInfo("browser %s", "https://a.example/;rm -rf ~ 'x' \"y\"");

        Assert.Equal(["https://a.example/;rm -rf ~ 'x' \"y\""], start.ArgumentList);
    }

    [Fact]
    public void CommasAreEscapedForMozillaRemote()
    {
        Assert.Equal(["-remote", "openURL(https://a.example/x%2Cy)"], ExternalBrowser.CreateStartInfo("mozilla -remote openURL(%s)", "https://a.example/x,y").ArgumentList);
        Assert.Equal(["https://a.example/x,y"], ExternalBrowser.CreateStartInfo("other %s", "https://a.example/x,y").ArgumentList);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("%s --flag")]
    [InlineData("'%s'")]
    public void TheAddressNeverBecomesTheProgram(string command) =>
        Assert.Throws<BrowserCommandException>(() => ExternalBrowser.CreateStartInfo(command, "https://a.example/"));
}
