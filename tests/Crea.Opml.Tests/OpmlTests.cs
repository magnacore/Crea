using System.Text;
using Crea.Core.Model;

namespace Crea.Opml.Tests;

/// <summary>
/// OPML import and export (liferea's export.c and node provider import/export). Round trips are
/// checked byte for byte against files written in liferea's exact format.
/// </summary>
public sealed class OpmlTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    private readonly NodeRegistry _registry = new();

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(Fixtures, name), Encoding.UTF8);

    private Node NewFolder() => _registry.Create(NodeProviders.Folder);

    private OpmlImportResult Import(string opml, Node parent, OpmlTrust trust)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(opml));
        return new OpmlImporter(_registry).Import(stream, parent, trust);
    }

    private static string Outline(string attributes, string children = "") =>
        $"<opml version=\"1.0\"><head><title>From Elsewhere</title></head><body><outline {attributes}>{children}</outline></body></opml>";

    private Node ImportSingle(string attributes, OpmlTrust trust = OpmlTrust.Untrusted, string children = "")
    {
        Node parent = NewFolder();
        Assert.True(Import(Outline(attributes, children), parent, trust).Success);
        return Assert.Single(parent.Children);
    }

    [Fact]
    public void Untrusted_RoundTripIsByteIdenticalToLifereasExport()
    {
        string original = Fixture("youtube-export.opml");
        Node folder = NewFolder();
        OpmlImportResult result = Import(original, folder, OpmlTrust.Untrusted);

        Assert.True(result.Success);
        Assert.Equal(original, OpmlExporter.Export(folder, OpmlTrust.Untrusted));
    }

    [Fact]
    public void Untrusted_ImportReadsTheTreeAndNamesTheFolderAfterTheFile()
    {
        Node folder = NewFolder();
        OpmlImportResult result = Import(Fixture("youtube-export.opml"), folder, OpmlTrust.Untrusted);

        Assert.Equal("Liferea Feed List Export", folder.Title);
        Node person = folder.Children[0];
        Assert.Equal(("Example Person", 3), (person.Title, person.Children.Count));
        Node science = person.Children[0];
        Assert.Equal("Science & Tech", science.Title);
        Node charlie = science.Children[2];
        Assert.Equal("🥷 Charlie Tips 📡", charlie.Title);
        Assert.Same(NodeProviders.Feed, charlie.Provider);
        Assert.Equal("atom", charlie.Subscription?.FeedFormat);
        Assert.Equal("https://www.youtube.com/feeds/videos.xml?channel_id=UCexample0000000000000002", charlie.Subscription?.Source);
        Assert.Equal("https://www.youtube.com/channel/UCexample0000000000000002", charlie.Subscription?.Homepage);
        Assert.Equal(UpdateInterval.UseDefault, charlie.Subscription?.UpdateInterval);
        Assert.Equal(5, result.NodesToUpdate.Count); // every feed is new: liferea updates them at once
        Assert.Equal(9, result.ImportedNodes.Count); // 4 folders, 5 feeds
    }

    [Fact]
    public void Untrusted_ImportNeverKeepsIds()
    {
        Node feed = ImportSingle("title=\"F\" type=\"rss\" id=\"keepme1\" xmlUrl=\"https://example.com/f\"");
        Assert.NotEqual("keepme1", feed.Id);
    }

    [Fact]
    public void RealOpml_RoundTripsByteForByte()
    {
        // Opt-in: CREA_REAL_OPML=/path/to/liferea_export.opml. The file never enters the repository.
        string? path = Environment.GetEnvironmentVariable("CREA_REAL_OPML");
        Assert.SkipWhen(string.IsNullOrEmpty(path), "Set CREA_REAL_OPML to a liferea OPML export to run this test.");

        string original = File.ReadAllText(path!, Encoding.UTF8);
        Node folder = NewFolder();
        OpmlImportResult result = new OpmlImporter(_registry).ImportFile(path!, folder, OpmlTrust.Untrusted);

        Assert.True(result.Success);
        Assert.Empty(result.Errors);
        Assert.Equal(original, OpmlExporter.Export(folder, OpmlTrust.Untrusted));
    }

    [Fact]
    public void Trusted_RoundTripIsByteIdentical()
    {
        string original = Fixture("feedlist-trusted.opml");
        Node root = _registry.Create(NodeProviders.Root);
        OpmlImportResult result = Import(original, root, OpmlTrust.Trusted);

        Assert.True(result.Success);
        Assert.Equal(original, OpmlExporter.Export(root, OpmlTrust.Trusted));
    }

    [Fact]
    public void Trusted_ImportKeepsIdsSettingsAndKinds()
    {
        Node root = _registry.Create(NodeProviders.Root);
        OpmlImportResult result = Import(Fixture("feedlist-trusted.opml"), root, OpmlTrust.Trusted);

        Node news = _registry.Find("aaaaaaa")!;
        Assert.True(news.IsExpanded);
        Node full = _registry.Find("bbbbbbb")!;
        Assert.Equal((NodeSortColumn.Title, false), (full.SortColumn, full.SortReversed));
        Subscription settings = full.Subscription!;
        Assert.Equal(("xsltproc fix.xsl -", 90, 50), (settings.FilterCommand, settings.UpdateInterval, settings.CacheLimit));
        Assert.True(settings.UpdateOptions.DontUseProxy && settings.AutoDownloadEnclosures && settings.IgnoreComments && settings.MarkAsRead
            && settings.Html5Extract && settings.LoadItemLink && settings.AlwaysShowInReducedMode);
        Assert.Equal(CacheLimit.Disabled, _registry.Find("ccccccc")!.Subscription!.CacheLimit);
        Assert.Equal(UpdateInterval.Never, _registry.Find("ccccccc")!.Subscription!.UpdateInterval);
        Assert.Equal("|my-feed-script.sh --all", _registry.Find("ddddddd")!.Subscription!.Source); // trusted commands are kept
        Assert.Equal(CacheLimit.Unlimited, _registry.Find("ddddddd")!.Subscription!.CacheLimit);
        Assert.Null(_registry.Find("fffffff")!.Subscription!.FeedFormat);

        Node searchFolder = _registry.Find("ggggggg")!;
        Assert.Same(NodeProviders.SearchFolder, searchFolder.Provider);
        Assert.False(searchFolder.SearchFolder!.AnyMatch);
        Assert.True(searchFolder.SearchFolder.UnreadOnly);
        Assert.Equal([new SearchRule("podcast", "", true), new SearchRule("exact_title", "interview", false)], searchFolder.SearchFolder.Rules);
        Assert.Empty(searchFolder.Children); // rule outlines are not nodes

        Node newsBin = _registry.Find("hhhhhhh")!;
        Assert.Equal(CacheLimit.Unlimited, newsBin.Subscription!.CacheLimit);
        Node source = _registry.Find("iiiiiii")!;
        Assert.Equal(("fl_ttrss", "https://rss.example.org"), (source.SourceType, source.Subscription!.Source));

        Assert.Empty(result.NodesToUpdate); // everything kept its id
        Assert.Equal(string.Empty, root.Title); // only untrusted files name their folder
    }

    [Fact]
    public void Trusted_DuplicateIdGetsAFreshIdAndAnUpdate()
    {
        Node root = _registry.Create(NodeProviders.Root);
        string opml = "<opml><body><outline title=\"A\" type=\"rss\" id=\"same111\" xmlUrl=\"https://a.example/\"/><outline title=\"B\" type=\"rss\" id=\"same111\" xmlUrl=\"https://b.example/\"/></body></opml>";
        OpmlImportResult result = Import(opml, root, OpmlTrust.Trusted);

        Assert.Equal("same111", root.Children[0].Id);
        Assert.NotEqual("same111", root.Children[1].Id);
        Assert.Equal([root.Children[1]], result.NodesToUpdate);
    }

    [Fact]
    public void UntrustedExport_LeavesOutSearchFoldersNewsBinsAndSources()
    {
        Node root = _registry.Create(NodeProviders.Root);
        Import(Fixture("feedlist-trusted.opml"), root, OpmlTrust.Trusted);
        string exported = OpmlExporter.Export(root, OpmlTrust.Untrusted);

        Assert.DoesNotContain("vfolder", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("newsbin", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("fl_ttrss", exported, StringComparison.Ordinal);
        Assert.DoesNotContain(" id=", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("cacheLimit", exported, StringComparison.Ordinal);
        Assert.Contains("<outline title=\"Full Settings\" text=\"Full Settings\" description=\"Full Settings\" type=\"rss\" xmlUrl=\"https://example.com/rss\" htmlUrl=\"https://example.com/\" filtercmd=\"xsltproc fix.xsl -\" updateInterval=\"90\" dontUseProxy=\"true\"/>", exported, StringComparison.Ordinal);
    }

    [Fact]
    public void Untrusted_CommandWithoutTypeIsSkipped()
    {
        Node parent = NewFolder();
        OpmlImportResult result = Import(Outline("title=\"Evil\" xmlUrl=\"|rm -rf ~\""), parent, OpmlTrust.Untrusted);
        Assert.Empty(parent.Children);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Untrusted_CommandsAreNeutralised()
    {
        Node feed = ImportSingle("title=\"Evil\" type=\"rss\" xmlUrl=\"|date &gt; /tmp/x\" filtercmd=\"sh -c bad\"");
        Assert.Equal("unsafe command: |date > /tmp/x", feed.Subscription?.Source);
        Assert.Equal("unsafe command: sh -c bad", feed.Subscription?.FilterCommand);
    }

    [Fact]
    public void Trusted_CommandsAreKept()
    {
        Node feed = ImportSingle("title=\"Mine\" type=\"rss\" xmlUrl=\"|my-script\" filtercmd=\"my-filter\"", OpmlTrust.Trusted);
        Assert.Equal(("|my-script", "my-filter"), (feed.Subscription?.Source, feed.Subscription?.FilterCommand));
    }

    [Theory]
    [InlineData("xmlUrl")]
    [InlineData("xmlurl")] // AmphetaDesk
    [InlineData("xmlURL")] // LiveJournal; liferea lost the URL for these two
    public void MissingType_WithUrlIsAFeed(string attribute)
    {
        Node feed = ImportSingle($"text=\"F\" {attribute}=\"https://example.com/f\"");
        Assert.Same(NodeProviders.Feed, feed.Provider);
        Assert.Equal("https://example.com/f", feed.Subscription?.Source);
        Assert.Null(feed.Subscription?.FeedFormat);
    }

    [Fact]
    public void MissingType_WithoutUrlIsAFolderWithChildren()
    {
        Node folder = ImportSingle("text=\"Group\"", children: "<outline text=\"Inner\" type=\"atom\" xmlUrl=\"https://example.com/a\"/>");
        Assert.Same(NodeProviders.Folder, folder.Provider);
        Assert.Equal("Inner", Assert.Single(folder.Children).Title);
    }

    [Theory]
    [InlineData("link", "xmlUrl=\"https://example.com/f\"", "feed")]
    [InlineData("include", "", "folder")]
    [InlineData("", "xmlUrl=\"https://example.com/f\"", "feed")]
    [InlineData("feed", "xmlUrl=\"https://example.com/f\"", "feed")]
    public void UnusualTypes(string type, string url, string expectedProvider)
    {
        Node node = ImportSingle($"text=\"N\" type=\"{type}\" {url}");
        Assert.Equal(expectedProvider, node.Provider.Id);
    }

    [Theory]
    [InlineData("title=\"Title\" text=\"Text\"", "Title")]
    [InlineData("title=\"\" text=\"Text\"", "Text")]
    [InlineData("text=\"Text\"", "Text")]
    public void Title_FallsBackToText(string attributes, string expected)
    {
        Assert.Equal(expected, ImportSingle(attributes + " type=\"folder\"").Title);
    }

    [Fact]
    public void SearchFolder_WithoutTitleGetsTheDefaultAndDropsBadRules()
    {
        Node searchFolder = ImportSingle(
            "type=\"vfolder\"",
            OpmlTrust.Trusted,
            "<outline type=\"rule\" rule=\"no_such_rule\" value=\"x\" additive=\"true\"/><outline type=\"rule\" rule=\"exact\" additive=\"true\"/>"
            + "<outline type=\"rule\" rule=\"flagged\" value=\"\"/>");

        Assert.Equal("New Search Folder", searchFolder.Title);
        Assert.Equal([new SearchRule("flagged", "", false)], searchFolder.SearchFolder!.Rules);
        Assert.True(searchFolder.SearchFolder.AnyMatch);
    }

    [Fact]
    public void Source_WithoutSourceTypeIsSkipped()
    {
        Node parent = NewFolder();
        OpmlImportResult result = Import(Outline("title=\"S\" type=\"source\" xmlUrl=\"https://x.example\""), parent, OpmlTrust.Trusted);
        Assert.Empty(parent.Children);
        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [InlineData("<rss><channel/></rss>")]
    [InlineData("<opml><body><outline></body></opml>")]
    [InlineData("")]
    public void Import_RejectsMalformedOrNonOpmlDocuments(string document)
    {
        Node parent = NewFolder();
        OpmlImportResult result = Import(document, parent, OpmlTrust.Untrusted);
        Assert.False(result.Success);
        Assert.NotEmpty(result.Errors);
        Assert.Empty(parent.Children);
    }

    [Fact]
    public void Import_ReadsOpmlInOtherEncodings()
    {
        byte[] latin1 = Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><opml><body><outline text=\"Café\" type=\"folder\"/></body></opml>");
        Node parent = NewFolder();
        using MemoryStream stream = new(latin1);
        new OpmlImporter(_registry).Import(stream, parent, OpmlTrust.Untrusted);
        Assert.Equal("Café", parent.Children[0].Title);
    }

    [Fact]
    public void Export_EscapesLikeLibxml2()
    {
        Node root = _registry.Create(NodeProviders.Root);
        Node folder = _registry.Create(NodeProviders.Folder);
        folder.Title = "A <b> & \"c\" 'd'\ttab";
        root.InsertChild(folder);

        Assert.Contains(
            "<outline title=\"A &lt;b&gt; &amp; &quot;c&quot; 'd'&#9;tab\"",
            OpmlExporter.Export(root, OpmlTrust.Untrusted),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Export_OmitsTheTypeOfAFeedNeverDownloaded()
    {
        Node root = _registry.Create(NodeProviders.Root);
        Node feed = _registry.Create(NodeProviders.Feed);
        feed.Title = "New";
        feed.AttachSubscription(new Subscription("https://example.com/f"));
        root.InsertChild(feed);

        Assert.Contains(
            "<outline title=\"New\" text=\"New\" description=\"New\" xmlUrl=\"https://example.com/f\" htmlUrl=\"\" updateInterval=\"-1\"/>",
            OpmlExporter.Export(root, OpmlTrust.Untrusted),
            StringComparison.Ordinal);
    }

    [Fact]
    public void ExportFile_ReplacesTheTargetAtomicallyAndLeavesNoTemporaryFile()
    {
        string directory = Directory.CreateTempSubdirectory("crea-opml-").FullName;
        try
        {
            string path = Path.Combine(directory, "feedlist.opml");
            File.WriteAllText(path, "old content");
            Node root = _registry.Create(NodeProviders.Root);
            Import(Fixture("feedlist-trusted.opml"), root, OpmlTrust.Trusted);

            OpmlExporter.ExportFile(root, path, OpmlTrust.Trusted);

            Assert.Equal(Fixture("feedlist-trusted.opml"), File.ReadAllText(path, Encoding.UTF8));
            Assert.False(File.Exists(path + "~"));
            Assert.Equal((byte)'<', File.ReadAllBytes(path)[0]); // no byte order mark
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExportFile_GivesExchangeFilesReadPermissionForOthers()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix permissions only.");
            return;
        }

        string directory = Directory.CreateTempSubdirectory("crea-opml-").FullName;
        try
        {
            string path = Path.Combine(directory, "export.opml");
            OpmlExporter.ExportFile(_registry.Create(NodeProviders.Root), path, OpmlTrust.Untrusted);
            Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.OtherRead));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExportFile_FailureLeavesTheTargetUntouched()
    {
        string directory = Directory.CreateTempSubdirectory("crea-opml-").FullName;
        try
        {
            string path = Path.Combine(directory, "feedlist.opml");
            File.WriteAllText(path, "precious");
            Directory.CreateDirectory(path + "~"); // the temporary file cannot be created

            Assert.ThrowsAny<SystemException>(() => OpmlExporter.ExportFile(_registry.Create(NodeProviders.Root), path, OpmlTrust.Trusted));
            Assert.Equal("precious", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ImportFile_ReadsFromDisk()
    {
        Node folder = NewFolder();
        OpmlImportResult result = new OpmlImporter(_registry).ImportFile(Path.Combine(Fixtures, "youtube-export.opml"), folder, OpmlTrust.Untrusted);
        Assert.True(result.Success);
        Assert.Equal(2, folder.Children.Count);
    }
}
