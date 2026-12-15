namespace Crea.Services.Tests;

/// <summary>"Save Link": links appended to a text file, one per line.</summary>
public sealed class LinkFileTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("crea-links-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    private string File(string name) => Path.Combine(_home, name);

    [Fact]
    public void LinksAreAppendedOnePerLineToANewOrExistingFile()
    {
        string file = File("youtube.txt");

        Assert.True(LinkFile.Append(file, "https://www.youtube.com/watch?v=one", _home).Saved);
        Assert.True(LinkFile.Append(file, "https://www.youtube.com/watch?v=two", _home).Saved);

        Assert.Equal("https://www.youtube.com/watch?v=one\nhttps://www.youtube.com/watch?v=two\n", System.IO.File.ReadAllText(file));
    }

    [Fact]
    public void WhatIsThereStaysAndALastLineWithoutALineEndGetsOne()
    {
        string file = File("links.txt");
        System.IO.File.WriteAllText(file, "my notes\nhttps://old.example/");

        LinkFile.Append(file, "https://new.example/", _home);

        Assert.Equal("my notes\nhttps://old.example/\nhttps://new.example/\n", System.IO.File.ReadAllText(file)); // never overwritten
    }

    [Fact]
    public void TildeIsTheHomeFolderAndALinkStaysOnOneLine()
    {
        LinkFileResult result = LinkFile.Append("~/youtube.txt", "  https://a.example/\r\nnext  ", _home);

        Assert.Equal(File("youtube.txt"), result.Path);
        Assert.Equal("https://a.example/next\n", System.IO.File.ReadAllText(File("youtube.txt")));
    }

    [Fact]
    public void UnusableFilesAndMissingLinksAreRefusedWithTheReason()
    {
        Assert.Equal(LinkFileProblem.NoFile, LinkFile.Append("  ", "https://a.example/", _home).Problem);
        Assert.Equal(LinkFileProblem.NotAbsolute, LinkFile.Append("youtube.txt", "https://a.example/", _home).Problem);
        Assert.Equal(LinkFileProblem.NoFolder, LinkFile.Append(Path.Combine(_home, "missing", "youtube.txt"), "https://a.example/", _home).Problem);
        Assert.False(Directory.Exists(Path.Combine(_home, "missing"))); // folders are never created
        Assert.Equal(LinkFileProblem.NoLink, LinkFile.Append(File("youtube.txt"), " \n ", _home).Problem);
        Assert.False(System.IO.File.Exists(File("youtube.txt")));

        Directory.CreateDirectory(File("a-folder"));
        LinkFileResult folder = LinkFile.Append(File("a-folder"), "https://a.example/", _home);
        Assert.Equal(LinkFileProblem.WriteFailed, folder.Problem);
        Assert.NotNull(folder.Error);
    }
}
