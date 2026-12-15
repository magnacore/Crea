using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Crea.Rendering.Tests;

/// <summary>liferea's help pages, served by Crea at crea://app/help/ (F1 opens topics.html).</summary>
public sealed partial class HelpTests
{
    private static readonly string[] Languages = ["en", "de", "it", "ru"];

    private static string Text(PageAsset asset) => Encoding.UTF8.GetString(asset.Data);

    [GeneratedRegex("(?:href|src)=\"([^\"]+)\"")]
    private static partial Regex Reference();

    [Fact]
    public void EveryAssetIsEmbeddedUnderAForwardSlashName()
    {
        // MSBuild's %(RecursiveDir) wrote backslashes on Windows, where then nothing was found.
        string[] names = typeof(RenderingAssets).Assembly.GetManifestResourceNames();

        Assert.DoesNotContain(names, static name => name.Contains('\\', StringComparison.Ordinal));
        foreach (string expected in (string[])["Assets/css/crea.css", "Assets/js/crea.js", "Assets/user/user.css", "Assets/user/user.js", "Assets/help/topics_en.html", "Assets/help/reference.css", "Assets/help/help_folder.png"])
        {
            Assert.Contains(expected, names);
        }
    }

    [Fact]
    public void TheTopicsOpenInTheUsersLanguageElseEnglish()
    {
        Assert.Contains("Endnutzerdokumentation", Text(RenderingAssets.Help("topics.html", CultureInfo.GetCultureInfo("de-AT"))!));
        Assert.Contains("documentazione", Text(RenderingAssets.Help("topics.html", CultureInfo.GetCultureInfo("it"))!));
        Assert.Contains("This user documentation applies for Crea", Text(RenderingAssets.Help("topics.html", CultureInfo.GetCultureInfo("fr"))!)); // no French help
        Assert.Equal("text/html; charset=utf-8", RenderingAssets.Help("topics.html", CultureInfo.InvariantCulture)!.MimeType);
    }

    [Fact]
    public void FilesNamedWithTheirLanguageImagesAndTheStylesheetAreServedAsTheyAre()
    {
        Assert.Contains("lang=\"it\"", Text(RenderingAssets.Help("about_it.html", CultureInfo.GetCultureInfo("de"))!));
        Assert.Equal("image/png", RenderingAssets.Help("help_prefs_browser_1.14.0.png", CultureInfo.InvariantCulture)!.MimeType);
        Assert.Contains("color-scheme: light dark", Text(RenderingAssets.Help("reference.css", CultureInfo.InvariantCulture)!)); // follows the OS theme
    }

    [Theory]
    [InlineData("../css/crea.css")]
    [InlineData("../../Assets/css/crea.css")]
    [InlineData("sub/topics.html")]
    [InlineData("topics.html/..")]
    [InlineData("topics.exe")]
    [InlineData("missing.html")]
    [InlineData("")]
    public void NothingButAHelpFileIsServed(string name) => Assert.Null(RenderingAssets.Help(name, CultureInfo.InvariantCulture));

    [Fact]
    public void TheAssetStoreServesHelpInTheCurrentLanguage()
    {
        CultureInfo before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru");
            Assert.Contains("lang=\"ru\"", Text(new RenderingAssets(Path.GetTempPath()).Get("/help/topics.html")!));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void EveryLinkAndImageOfAPageResolves(string page)
    {
        string html = Text(RenderingAssets.Help(page, CultureInfo.InvariantCulture)!);
        foreach (string target in Reference().Matches(html).Select(static match => match.Groups[1].Value).Where(static target => !target.Contains(':', StringComparison.Ordinal) && !target.StartsWith('#')))
        {
            string file = target.Split('#')[0];
            Assert.True(file.Length == 0 || RenderingAssets.Help(file, CultureInfo.InvariantCulture) is not null, $"{page} -> {target}");
        }
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void PagesNameCreaAndLinkToItsProject(string page)
    {
        string html = Text(RenderingAssets.Help(page, CultureInfo.InvariantCulture)!);
        string withoutKnownMentions = html.Replace("(Liferea 2.0)", string.Empty, StringComparison.Ordinal);
        withoutKnownMentions = Regex.Replace(withoutKnownMentions, "<a href=\"https://lzone.de/liferea\">[^<]*</a>", string.Empty);

        Assert.DoesNotContain("Liferea", withoutKnownMentions, StringComparison.Ordinal);
        Assert.DoesNotContain("github.com/lwindolf/liferea", html, StringComparison.Ordinal);
    }

    public static TheoryData<string> Pages()
    {
        TheoryData<string> pages = [];
        foreach (string topic in (string[])["topics", "about", "concepts", "subscriptions", "headlines", "folders", "updating", "preferences", "searching", "newsbin", "onlineservices"])
        {
            foreach (string language in Languages)
            {
                if (RenderingAssets.Help($"{topic}_{language}.html", CultureInfo.InvariantCulture) is not null)
                {
                    pages.Add($"{topic}_{language}.html");
                }
            }
        }

        return pages;
    }
}
