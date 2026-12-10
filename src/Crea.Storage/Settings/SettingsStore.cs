using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Crea.Storage.Settings;

/// <summary>The outcome of reading the settings file.</summary>
/// <param name="Settings">The settings (defaults when the file was missing or unreadable).</param>
/// <param name="Problem">Why the file could not be used, or null.</param>
/// <param name="MovedAsideTo">Where an unreadable file was moved so it is not lost, or null.</param>
public sealed record SettingsLoadResult(CreaSettings Settings, string? Problem, string? MovedAsideTo);

/// <summary>
/// Reads and writes <see cref="CreaSettings"/> as JSON (liferea's conf.c over GSettings). Writes
/// are atomic and private to the user; an unreadable file is moved aside rather than overwritten.
/// </summary>
/// <param name="path">The settings file.</param>
/// <param name="time">The clock used to name a moved-aside file.</param>
public sealed class SettingsStore(string path, TimeProvider time)
{
    private readonly string _path = string.IsNullOrEmpty(path) ? throw new ArgumentException("A settings path is required.", nameof(path)) : path;
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>Creates a store using the system clock.</summary>
    /// <param name="path">The settings file.</param>
    public SettingsStore(string path)
        : this(path, TimeProvider.System)
    {
    }

    /// <summary>
    /// Reads the settings and applies liferea's migrations. A missing file gives the defaults; a
    /// file that cannot be parsed is renamed to "settings.json.corrupt-&lt;timestamp&gt;" and the
    /// defaults are used.
    /// </summary>
    /// <returns>The settings and any problem.</returns>
    public SettingsLoadResult Load()
    {
        if (!File.Exists(_path))
        {
            return new SettingsLoadResult(Migrate(new CreaSettings()), null, null);
        }

        try
        {
            using FileStream stream = File.OpenRead(_path);
            CreaSettings settings = JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.CreaSettings)
                ?? throw new JsonException("The settings file holds no object.");
            return new SettingsLoadResult(Migrate(settings), null, null);
        }
        catch (JsonException exception)
        {
            string aside = _path + ".corrupt-" + _time.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            File.Move(_path, aside);
            return new SettingsLoadResult(Migrate(new CreaSettings()), exception.Message, aside);
        }
    }

    /// <summary>Writes the settings: to "&lt;path&gt;~" first, then renamed over the file; user-only permissions.</summary>
    /// <param name="settings">The settings.</param>
    public void Save(CreaSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string temporary = _path + "~";
        byte[] json = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(JsonSerializer.Serialize(settings, SettingsJsonContext.Default.CreaSettings) + "\n");
        FileStreamOptions options = new() { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (FileStream stream = new(temporary, options))
        {
            stream.Write(json);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, _path, overwrite: true);
    }

    /// <summary>liferea's conf_init migration: v0 turned the old folder display mode into folder-display-children.</summary>
    private static CreaSettings Migrate(CreaSettings settings)
    {
        if (settings.SchemaVersion < 1)
        {
            if (settings.FolderDisplayMode != 0)
            {
                settings.FolderDisplayChildren = true;
            }

            settings.SchemaVersion = 1;
        }

        return settings;
    }
}
