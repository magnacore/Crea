using System.Text.Json;
using Crea.Storage.Settings;

namespace Crea.Storage.Tests;

/// <summary>The JSON settings store with liferea's GSettings keys and defaults (conf.c).</summary>
public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("crea-settings-").FullName;

    private string SettingsFile => Path.Combine(_directory, "settings.json");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    /// <summary>Every key of liferea's net.sf.liferea*.gschema.xml with its default, as JSON.</summary>
    public static TheoryData<string, string> LifereaDefaults => new()
    {
        { "schema-version", "1" }, // 0 in the schema, migrated to 1 on load
        { "browse-inside-application", "false" }, { "browse-key-setting", "1" }, { "browser", "\"firefox %s\"" },
        { "browser-id", "\"default\"" }, { "confirm-mark-all-read", "true" }, { "default-view-mode", "2" },
        { "defer-delete-mode", "false" }, { "default-update-interval", "0" }, { "disable-javascript", "true" },
        { "disable-toolbar", "false" }, { "last-hpane-pos", "0" }, { "last-vpane-pos", "0" }, { "last-window-height", "0" },
        { "last-window-maximized", "false" }, { "last-window-fullscreen", "false" }, { "last-window-width", "0" },
        { "last-window-x", "0" }, { "last-window-y", "0" }, { "last-zoomlevel", "100" }, { "last-node-selected", "\"\"" },
        { "maxitemcount", "100" }, { "startup-feed-action", "0" }, { "folder-display-mode", "1" },
        { "folder-display-children", "true" }, { "folder-display-hide-read", "true" }, { "reduced-feedlist", "false" },
        { "proxy-detect-mode", "0" }, { "proxy-host", "\"\"" }, { "proxy-port", "8080" }, { "proxy-use-authentication", "false" },
        { "proxy-authentication-user", "\"\"" }, { "proxy-authentication-password", "\"\"" }, { "social-bm-site", "\"\"" },
        { "last-wpane-pos", "0" }, { "enable-itp", "true" }, { "enable-reader-mode", "true" }, { "browser-font", "\"\"" },
        { "do-not-track", "false" }, { "do-not-sell", "false" },
        { "list-view-column-order", "[\"state\",\"favicon\",\"headline\",\"enclosure\",\"date\"]" },
        { "intranet-connectivity", "false" }, { "max-update-threads", "3" }, { "close-to-tray", "true" },
    };

    [Theory]
    [MemberData(nameof(LifereaDefaults))]
    public void Defaults_MatchLifereasSchema(string key, string expectedJson)
    {
        SettingsStore store = new(SettingsFile);
        store.Save(store.Load().Settings);
        using JsonDocument saved = JsonDocument.Parse(File.ReadAllText(SettingsFile));
        Assert.Equal(expectedJson, JsonSerializer.Serialize(saved.RootElement.GetProperty(key))); // compact form
    }

    [Fact]
    public void Defaults_CoverEveryLifereaKey()
    {
        SettingsStore store = new(SettingsFile);
        store.Save(store.Load().Settings);
        using JsonDocument saved = JsonDocument.Parse(File.ReadAllText(SettingsFile));
        // 43 keys of net.sf.liferea, active-plugins, close-to-tray and Crea's remember-zoomlevel and save-link-file
        Assert.Equal(47, saved.RootElement.EnumerateObject().Count());
        Assert.Equal(string.Empty, saved.RootElement.GetProperty("save-link-file").GetString()); // no file until the user chooses one
        Assert.True(saved.RootElement.GetProperty("remember-zoomlevel").GetBoolean()); // liferea always remembered
    }

    [Fact]
    public void Load_MissingFileGivesDefaults()
    {
        SettingsLoadResult result = new SettingsStore(SettingsFile).Load();
        Assert.Null(result.Problem);
        Assert.Equal(100, result.Settings.MaxItemCount);
        Assert.False(File.Exists(SettingsFile));
    }

    [Fact]
    public void TheKeyringPluginIsActiveByDefaultAsInLiferea()
    {
        Assert.Equal(["gnome-keyring"], new CreaSettings().ActivePlugins);
    }

    [Fact]
    public void SaveAndLoad_RoundTrip()
    {
        SettingsStore store = new(SettingsFile);
        CreaSettings settings = store.Load().Settings;
        settings.MaxItemCount = 250;
        settings.Browser = "custom %s";
        settings.ActivePlugins = ["keyring", "tray"];
        store.Save(settings);

        CreaSettings loaded = store.Load().Settings;
        Assert.Equal((250, "custom %s"), (loaded.MaxItemCount, loaded.Browser));
        Assert.Equal(["keyring", "tray"], loaded.ActivePlugins);
    }

    [Fact]
    public void Load_MigratesSchemaVersionZero()
    {
        File.WriteAllText(SettingsFile, "{\"schema-version\":0,\"folder-display-mode\":2,\"folder-display-children\":false}");
        CreaSettings settings = new SettingsStore(SettingsFile).Load().Settings;
        Assert.True(settings.FolderDisplayChildren);
        Assert.Equal(1, settings.SchemaVersion);
    }

    [Fact]
    public void Load_DoesNotMigrateAgain()
    {
        File.WriteAllText(SettingsFile, "{\"schema-version\":1,\"folder-display-mode\":2,\"folder-display-children\":false}");
        Assert.False(new SettingsStore(SettingsFile).Load().Settings.FolderDisplayChildren);
    }

    [Fact]
    public void Migration_WithFolderModeZeroLeavesChildrenAsSet()
    {
        File.WriteAllText(SettingsFile, "{\"schema-version\":0,\"folder-display-mode\":0,\"folder-display-children\":false}");
        Assert.False(new SettingsStore(SettingsFile).Load().Settings.FolderDisplayChildren);
    }

    [Fact]
    public void UnknownKeysSurviveASave()
    {
        File.WriteAllText(SettingsFile, "{\"schema-version\":1,\"plugin-x-option\":{\"a\":[1,2]}}");
        SettingsStore store = new(SettingsFile);
        store.Save(store.Load().Settings);
        using JsonDocument saved = JsonDocument.Parse(File.ReadAllText(SettingsFile));
        Assert.Equal("{\"a\":[1,2]}", JsonSerializer.Serialize(saved.RootElement.GetProperty("plugin-x-option")));
    }

    [Fact]
    public void Load_MovesAnUnreadableFileAsideInsteadOfLosingIt()
    {
        File.WriteAllText(SettingsFile, "{ this is not json");
        SettingsStore store = new(SettingsFile, new FixedTime(new DateTimeOffset(2026, 12, 10, 8, 30, 0, TimeSpan.Zero)));

        SettingsLoadResult result = store.Load();

        Assert.NotNull(result.Problem);
        string aside = Path.Combine(_directory, "settings.json.corrupt-20261210083000");
        Assert.Equal(aside, result.MovedAsideTo);
        Assert.Equal("{ this is not json", File.ReadAllText(aside));
        Assert.False(File.Exists(SettingsFile));
        Assert.Equal(100, result.Settings.MaxItemCount);
    }

    [Fact]
    public void Save_IsAtomicAndPrivate()
    {
        File.WriteAllText(SettingsFile, "{}");
        SettingsStore store = new(SettingsFile);
        store.Save(new CreaSettings());

        Assert.False(File.Exists(SettingsFile + "~"));
        Assert.Equal((byte)'{', File.ReadAllBytes(SettingsFile)[0]);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(SettingsFile));
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
