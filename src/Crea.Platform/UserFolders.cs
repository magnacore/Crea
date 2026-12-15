namespace Crea.Platform;

/// <summary>The user's own folders, as the desktop names them.</summary>
public static class UserFolders
{
    /// <summary>
    /// The downloads folder (GLib's G_USER_DIRECTORY_DOWNLOAD, which liferea's download manager
    /// used): on Linux <c>XDG_DOWNLOAD_DIR</c> from <c>user-dirs.dirs</c>, else <c>~/Downloads</c>;
    /// <c>Downloads</c> in the home folder on Windows and macOS; the home folder when that is missing.
    /// </summary>
    /// <param name="os">The operating system.</param>
    /// <param name="home">The home folder.</param>
    /// <param name="environment">Reads environment variables.</param>
    /// <param name="readFile">Reads a file, or null when it is missing.</param>
    /// <param name="directoryExists">Whether a folder exists.</param>
    /// <returns>The folder.</returns>
    public static string Downloads(OperatingSystemKind os, string home, Func<string, string?> environment, Func<string, string?> readFile, Func<string, bool> directoryExists)
    {
        ArgumentException.ThrowIfNullOrEmpty(home);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(readFile);
        ArgumentNullException.ThrowIfNull(directoryExists);
        if (os == OperatingSystemKind.Linux)
        {
            string config = environment("XDG_CONFIG_HOME") is { Length: > 0 } xdg && Path.IsPathRooted(xdg) ? xdg : Path.Combine(home, ".config");
            if (readFile(Path.Combine(config, "user-dirs.dirs")) is string dirs && UserDir(dirs, "XDG_DOWNLOAD_DIR", home) is string configured)
            {
                return configured;
            }
        }

        string downloads = Path.Combine(home, "Downloads");
        return directoryExists(downloads) ? downloads : home;
    }

    /// <summary>The downloads folder of the current user.</summary>
    /// <returns>The folder.</returns>
    public static string DownloadsForCurrentUser() => Downloads(
        OperatingSystem.IsWindows() ? OperatingSystemKind.Windows : OperatingSystem.IsMacOS() ? OperatingSystemKind.MacOs : OperatingSystemKind.Linux,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetEnvironmentVariable,
        static path => File.Exists(path) ? File.ReadAllText(path) : null,
        Directory.Exists);

    /// <summary>One entry of <c>user-dirs.dirs</c> (<c>KEY="$HOME/Folder"</c> or an absolute path), as xdg-user-dirs writes it.</summary>
    private static string? UserDir(string file, string key, string home)
    {
        foreach (string raw in file.Split('\n'))
        {
            string line = raw.Trim();
            if (!line.StartsWith(key + "=", StringComparison.Ordinal))
            {
                continue;
            }

            string value = line[(key.Length + 1)..].Trim().Trim('"');
            if (value.StartsWith("$HOME", StringComparison.Ordinal))
            {
                value = home + value[5..];
            }

            // "$HOME/" alone means the desktop has no such folder: the home folder itself.
            return Path.IsPathRooted(value) ? Path.TrimEndingDirectorySeparator(value) : null;
        }

        return null;
    }
}
