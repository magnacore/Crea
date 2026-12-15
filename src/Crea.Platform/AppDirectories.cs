namespace Crea.Platform;

/// <summary>The operating system families Crea supports.</summary>
public enum OperatingSystemKind
{
    /// <summary>Linux and other freedesktop.org systems (XDG folders).</summary>
    Linux,

    /// <summary>Windows.</summary>
    Windows,

    /// <summary>macOS.</summary>
    MacOs,
}

/// <summary>
/// Where Crea keeps its files, per operating system (liferea used GLib's XDG folders on every
/// platform). Configuration holds the feed list and settings, data the item database, and cache the
/// favicons. Liferea's layout is kept with Crea's names (<c>crea.db</c>, <c>settings.json</c>).
/// </summary>
/// <param name="Config">The configuration folder.</param>
/// <param name="Data">The data folder.</param>
/// <param name="Cache">The cache folder.</param>
public sealed record AppDirectories(string Config, string Data, string Cache)
{
    private const string LinuxName = "crea";
    private const string ProductName = "Crea";

    /// <summary>The feed list (liferea's <c>feedlist.opml</c>).</summary>
    public string FeedListFile => Path.Combine(Config, "feedlist.opml");

    /// <summary>The settings (liferea used GSettings).</summary>
    public string SettingsFile => Path.Combine(Config, "settings.json");

    /// <summary>The item database (liferea's <c>liferea.db</c>).</summary>
    public string DatabaseFile => Path.Combine(Data, "crea.db");

    /// <summary>Cached feed icons.</summary>
    public string FaviconDirectory => Path.Combine(Cache, "favicons");

    /// <summary>The operating system family Crea runs on.</summary>
    public static OperatingSystemKind CurrentSystem =>
        OperatingSystem.IsWindows() ? OperatingSystemKind.Windows
        : OperatingSystem.IsMacOS() ? OperatingSystemKind.MacOs
        : OperatingSystemKind.Linux;

    /// <summary>The folders for the current user on this machine.</summary>
    /// <returns>The folders.</returns>
    public static AppDirectories ForCurrentUser()
    {
        return Resolve(CurrentSystem, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable);
    }

    /// <summary>The folders for a given system, home folder and environment (testable form of <see cref="ForCurrentUser"/>).</summary>
    /// <param name="kind">The operating system family.</param>
    /// <param name="home">The user's home folder.</param>
    /// <param name="environment">Reads an environment variable.</param>
    /// <returns>The folders.</returns>
    public static AppDirectories Resolve(OperatingSystemKind kind, string home, Func<string, string?> environment)
    {
        ArgumentException.ThrowIfNullOrEmpty(home);
        ArgumentNullException.ThrowIfNull(environment);
        switch (kind)
        {
            case OperatingSystemKind.Windows:
                string roaming = environment("APPDATA") is { Length: > 0 } a ? a : Path.Combine(home, "AppData", "Roaming");
                string local = environment("LOCALAPPDATA") is { Length: > 0 } l ? l : Path.Combine(home, "AppData", "Local");
                return new AppDirectories(Path.Combine(roaming, ProductName), Path.Combine(local, ProductName), Path.Combine(local, ProductName, "Cache"));
            case OperatingSystemKind.MacOs:
                string support = Path.Combine(home, "Library", "Application Support", ProductName);
                return new AppDirectories(support, support, Path.Combine(home, "Library", "Caches", ProductName));
            default:
                return new AppDirectories(
                    Path.Combine(Xdg(environment, "XDG_CONFIG_HOME", Path.Combine(home, ".config")), LinuxName),
                    Path.Combine(Xdg(environment, "XDG_DATA_HOME", Path.Combine(home, ".local", "share")), LinuxName),
                    Path.Combine(Xdg(environment, "XDG_CACHE_HOME", Path.Combine(home, ".cache")), LinuxName));
        }
    }

    /// <summary>Creates the folders, readable only by the user on Unix (as liferea did).</summary>
    public void EnsureCreated()
    {
        foreach (string folder in new[] { Config, Data, Cache, FaviconDirectory })
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(folder);
            }
            else
            {
                Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }

    /// <summary>An XDG base directory variable, if set to an absolute path (relative values are invalid per the spec).</summary>
    private static string Xdg(Func<string, string?> environment, string variable, string fallback) =>
        environment(variable) is { Length: > 0 } value && Path.IsPathRooted(value) ? value : fallback;
}
