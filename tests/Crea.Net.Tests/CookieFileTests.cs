using System.Net;
using Crea.Net.Fetching;

namespace Crea.Net.Tests;

/// <summary>The session cookie file (liferea's read-only <c>session_cookies.txt</c> jar, Netscape format).</summary>
public sealed class CookieFileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"crea-cookies-{Guid.NewGuid():N}.txt");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void AMissingFileGivesNoCookies()
    {
        Assert.Equal(0, CookieFile.Load(_path).Count);
    }

    [Fact]
    public void ReadsNetscapeCookieLines()
    {
        File.WriteAllLines(_path,
        [
            "# Netscape HTTP Cookie File",
            "",
            ".example.com\tTRUE\t/\tFALSE\t0\tsession\tabc",
            "#HttpOnly_login.example.org\tFALSE\t/\tTRUE\t4102444800\tauth\txyz",
            "only\tthree\tfields",
            ".old.example\tTRUE\t/\tFALSE\t1\texpired\tgone",
            "exact.example\tFALSE\t/feeds\tFALSE\t0\tscoped\t1",
        ]);

        CookieContainer cookies = CookieFile.Load(_path);

        Assert.Equal("session=abc", cookies.GetCookieHeader(new Uri("https://example.com/feed")));
        Assert.Equal("session=abc", cookies.GetCookieHeader(new Uri("https://www.example.com/feed"))); // include subdomains
        Assert.Equal("auth=xyz", cookies.GetCookieHeader(new Uri("https://login.example.org/"))); // an HttpOnly line is a cookie, not a comment
        Assert.Equal(string.Empty, cookies.GetCookieHeader(new Uri("http://login.example.org/"))); // secure only
        Assert.Equal(string.Empty, cookies.GetCookieHeader(new Uri("https://old.example/"))); // expired
        Assert.Equal("scoped=1", cookies.GetCookieHeader(new Uri("https://exact.example/feeds/a.xml")));
        Assert.Equal(string.Empty, cookies.GetCookieHeader(new Uri("https://exact.example/other")));
        Assert.Equal(string.Empty, cookies.GetCookieHeader(new Uri("https://sub.exact.example/feeds/a.xml"))); // no subdomains
    }
}
