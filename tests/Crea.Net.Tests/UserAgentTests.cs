using Crea.Net.Fetching;

namespace Crea.Net.Tests;

/// <summary>The User-Agent (liferea's network_get_user_agent with LIFEREA_UA and LIFEREA_UA_ANONYMOUS).</summary>
public sealed class UserAgentTests
{
    [Fact]
    public void DefaultsToTheMobileStyleAgentWithCreasVersion()
    {
        string agent = UserAgent.Create(_ => null);
        Assert.Matches(@"^Crea/\d+\.\d+\.\d+ \(Android 14; Mobile; https://github\.com/magnacore/Crea\) AppleWebKit \(KHTML, like Gecko\)$", agent);
    }

    [Fact]
    public void CreaUaReplacesTheAgent()
    {
        Assert.Equal("Custom/1.0", UserAgent.Create(name => name == "CREA_UA" ? "Custom/1.0" : null));
        Assert.Equal("Custom/1.0", UserAgent.Create(name => name switch { "CREA_UA" => "Custom/1.0", "CREA_UA_ANONYMOUS" => "1", _ => null }));
    }

    [Fact]
    public void AnEmptyCreaUaIsIgnored()
    {
        Assert.StartsWith("Crea/", UserAgent.Create(name => name == "CREA_UA" ? string.Empty : null), StringComparison.Ordinal);
    }

    [Fact]
    public void AnonymousModeHidesTheVersionAndPlatform()
    {
        string agent = UserAgent.Create(name => name == "CREA_UA_ANONYMOUS" ? string.Empty : null);
        Assert.Matches(@"^Crea/\d\.\d\d\.0 \(Android; Mobile; https://github\.com/magnacore/Crea\) AppleWebKit \(KHTML, like Gecko\)$", agent);
    }
}
