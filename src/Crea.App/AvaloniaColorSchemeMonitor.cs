using Avalonia.Platform;
using Crea.Platform;

namespace Crea.App;

/// <summary>
/// The OS colour scheme on Windows and macOS, from Avalonia's platform settings (both systems
/// always state light or dark). Linux uses <see cref="FreedesktopColorSchemeMonitor"/>, which can
/// tell "no preference" apart.
/// </summary>
public sealed class AvaloniaColorSchemeMonitor : IColorSchemeMonitor
{
    private readonly IPlatformSettings? _settings;

    /// <summary>Creates the monitor.</summary>
    /// <param name="settings">Avalonia's platform settings, or null when unavailable.</param>
    public AvaloniaColorSchemeMonitor(IPlatformSettings? settings)
    {
        _settings = settings;
        if (_settings is not null)
        {
            _settings.ColorValuesChanged += OnChanged;
        }
    }

    /// <inheritdoc />
    public event EventHandler<OsColorScheme>? Changed;

    /// <inheritdoc />
    public OsColorScheme Current { get; private set; } = OsColorScheme.Unknown;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_settings is not null)
        {
            Current = Read(_settings.GetColorValues());
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_settings is not null)
        {
            _settings.ColorValuesChanged -= OnChanged;
        }
    }

    private static OsColorScheme Read(PlatformColorValues values) =>
        values.ThemeVariant == PlatformThemeVariant.Light ? OsColorScheme.Light : OsColorScheme.Dark;

    private void OnChanged(object? sender, PlatformColorValues values)
    {
        OsColorScheme scheme = Read(values);
        if (scheme != Current)
        {
            Current = scheme;
            Changed?.Invoke(this, scheme);
        }
    }
}
