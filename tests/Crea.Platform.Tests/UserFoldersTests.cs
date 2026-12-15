namespace Crea.Platform.Tests;

/// <summary>The user's downloads folder (GLib's G_USER_DIRECTORY_DOWNLOAD).</summary>
public sealed class UserFoldersTests
{
    /// <summary>The downloads folder for a Unix home, with / separators (Windows joins with \).</summary>
    private static string Downloads(OperatingSystemKind os, string? userDirs, bool downloadsExists = true, string? configHome = null) =>
        UserFolders.Downloads(os, "/home/u", name => name == "XDG_CONFIG_HOME" ? configHome : null,
            path => U(path) == (configHome ?? "/home/u/.config") + "/user-dirs.dirs" ? userDirs : null,
            path => downloadsExists && U(path) == "/home/u/Downloads").Replace('\\', '/');

    private static string U(string path) => path.Replace('\\', '/');

    [Theory]
    [InlineData("XDG_DOWNLOAD_DIR=\"$HOME/Téléchargements\"", "/home/u/Téléchargements")]
    [InlineData("# comment\nXDG_DESKTOP_DIR=\"$HOME/Desktop\"\nXDG_DOWNLOAD_DIR=\"/data/dl/\"", "/data/dl")]
    [InlineData("XDG_DOWNLOAD_DIR=\"$HOME/\"", "/home/u")]
    public void LinuxReadsUserDirs(string userDirs, string expected)
    {
        Assert.Equal(expected, Downloads(OperatingSystemKind.Linux, userDirs));
    }

    [Fact]
    public void LinuxFollowsXdgConfigHome()
    {
        Assert.Equal("/home/u/Dl", Downloads(OperatingSystemKind.Linux, "XDG_DOWNLOAD_DIR=\"$HOME/Dl\"", configHome: "/cfg"));
    }

    [Theory]
    [InlineData(OperatingSystemKind.Linux, null, true, "/home/u/Downloads")]
    [InlineData(OperatingSystemKind.Linux, "XDG_DOWNLOAD_DIR=\"relative\"", true, "/home/u/Downloads")]
    [InlineData(OperatingSystemKind.Linux, null, false, "/home/u")]
    [InlineData(OperatingSystemKind.Windows, null, true, "/home/u/Downloads")]
    [InlineData(OperatingSystemKind.MacOs, "XDG_DOWNLOAD_DIR=\"/elsewhere\"", true, "/home/u/Downloads")]
    public void OtherwiseDownloadsInTheHomeFolder(OperatingSystemKind os, string? userDirs, bool exists, string expected)
    {
        Assert.Equal(expected, Downloads(os, userDirs, exists));
    }
}
