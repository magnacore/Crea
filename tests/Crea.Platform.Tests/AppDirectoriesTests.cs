namespace Crea.Platform.Tests;

/// <summary>Per-OS folders for configuration, data and cache (liferea used the XDG folders via GLib).</summary>
public sealed class AppDirectoriesTests
{
    private static Func<string, string?> Environment(params (string Name, string Value)[] variables) =>
        name => variables.FirstOrDefault(v => v.Name == name).Value;

    /// <summary>A path with / separators: these cases describe Unix folders, and Windows joins with \.</summary>
    private static string U(string path) => path.Replace('\\', '/');

    [Fact]
    public void Linux_UsesXdgDefaultsUnderHome()
    {
        AppDirectories directories = AppDirectories.Resolve(OperatingSystemKind.Linux, "/home/u", Environment());
        Assert.Equal(("/home/u/.config/crea", "/home/u/.local/share/crea", "/home/u/.cache/crea"), (U(directories.Config), U(directories.Data), U(directories.Cache)));
    }

    [Fact]
    public void Linux_HonoursAbsoluteXdgVariables()
    {
        AppDirectories directories = AppDirectories.Resolve(
            OperatingSystemKind.Linux,
            "/home/u",
            Environment(("XDG_CONFIG_HOME", "/cfg"), ("XDG_DATA_HOME", "/data"), ("XDG_CACHE_HOME", "/cache")));
        Assert.Equal(("/cfg/crea", "/data/crea", "/cache/crea"), (U(directories.Config), U(directories.Data), U(directories.Cache)));
    }

    [Fact]
    public void Linux_IgnoresRelativeXdgVariables()
    {
        // The XDG spec: relative paths are invalid and must be ignored.
        AppDirectories directories = AppDirectories.Resolve(OperatingSystemKind.Linux, "/home/u", Environment(("XDG_CONFIG_HOME", "relative/cfg"), ("XDG_DATA_HOME", "")));
        Assert.Equal(("/home/u/.config/crea", "/home/u/.local/share/crea"), (U(directories.Config), U(directories.Data)));
    }

    [Fact]
    public void MacOs_UsesLibraryFolders()
    {
        AppDirectories directories = AppDirectories.Resolve(OperatingSystemKind.MacOs, "/Users/u", Environment());
        Assert.Equal(
            ("/Users/u/Library/Application Support/Crea", "/Users/u/Library/Application Support/Crea", "/Users/u/Library/Caches/Crea"),
            (U(directories.Config), U(directories.Data), U(directories.Cache)));
    }

    [Fact]
    public void Windows_UsesRoamingForConfigAndLocalForDataAndCache()
    {
        AppDirectories directories = AppDirectories.Resolve(
            OperatingSystemKind.Windows,
            @"C:\Users\u",
            Environment(("APPDATA", @"C:\Users\u\AppData\Roaming"), ("LOCALAPPDATA", @"C:\Users\u\AppData\Local")));
        Assert.Equal(Path.Combine(@"C:\Users\u\AppData\Roaming", "Crea"), directories.Config);
        Assert.Equal(Path.Combine(@"C:\Users\u\AppData\Local", "Crea"), directories.Data);
        Assert.Equal(Path.Combine(@"C:\Users\u\AppData\Local", "Crea", "Cache"), directories.Cache);
    }

    [Fact]
    public void Files_HaveLifereasLayoutWithCreasNames()
    {
        AppDirectories directories = AppDirectories.Resolve(OperatingSystemKind.Linux, "/home/u", Environment());
        Assert.Equal("/home/u/.config/crea/feedlist.opml", U(directories.FeedListFile));
        Assert.Equal("/home/u/.config/crea/settings.json", U(directories.SettingsFile));
        Assert.Equal("/home/u/.local/share/crea/crea.db", U(directories.DatabaseFile));
        Assert.Equal("/home/u/.cache/crea/favicons", U(directories.FaviconDirectory));
    }

    [Fact]
    public void EnsureCreated_CreatesFoldersReadableOnlyByTheUser()
    {
        string root = Directory.CreateTempSubdirectory("crea-dirs-").FullName;
        try
        {
            AppDirectories directories = AppDirectories.Resolve(
                OperatingSystemKind.Linux,
                root,
                Environment());
            directories.EnsureCreated();

            foreach (string folder in new[] { directories.Config, directories.Data, directories.Cache, directories.FaviconDirectory })
            {
                Assert.True(Directory.Exists(folder));
                if (!OperatingSystem.IsWindows())
                {
                    Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
                }
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ForCurrentUser_MatchesThisMachine()
    {
        AppDirectories directories = AppDirectories.ForCurrentUser();
        Assert.EndsWith(OperatingSystem.IsLinux() ? "crea" : "Crea", directories.Config, StringComparison.Ordinal);
    }
}
