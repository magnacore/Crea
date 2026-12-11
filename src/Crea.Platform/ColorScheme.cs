using Tmds.DBus.Protocol;

namespace Crea.Platform;

/// <summary>What the operating system says about light and dark.</summary>
public enum OsColorScheme
{
    /// <summary>The OS could not be asked, or answered something unknown.</summary>
    Unknown,

    /// <summary>The user stated no preference (portal value 0).</summary>
    NoPreference,

    /// <summary>Dark (portal value 1).</summary>
    Dark,

    /// <summary>Light (portal value 2).</summary>
    Light,
}

/// <summary>Follows the operating system's light/dark preference.</summary>
public interface IColorSchemeMonitor : IDisposable
{
    /// <summary>Raised with the new preference when it changes (on any thread).</summary>
    event EventHandler<OsColorScheme>? Changed;

    /// <summary>The preference as last read.</summary>
    OsColorScheme Current { get; }

    /// <summary>Reads the preference and starts watching it; failures leave <see cref="OsColorScheme.Unknown"/>.</summary>
    /// <param name="cancellationToken">Cancels the first read.</param>
    /// <returns>Completes when the first value is known.</returns>
    Task StartAsync(CancellationToken cancellationToken = default);
}

/// <summary>Reading the freedesktop portal's <c>org.freedesktop.appearance color-scheme</c>.</summary>
public static class PortalColorScheme
{
    /// <summary>The settings namespace.</summary>
    public const string Namespace = "org.freedesktop.appearance";

    /// <summary>The setting.</summary>
    public const string Key = "color-scheme";

    /// <summary>The portal's value as a preference.</summary>
    /// <param name="value">0 no preference, 1 dark, 2 light.</param>
    /// <returns>The preference; other values are <see cref="OsColorScheme.Unknown"/>.</returns>
    public static OsColorScheme FromValue(uint value) => value switch
    {
        0 => OsColorScheme.NoPreference,
        1 => OsColorScheme.Dark,
        2 => OsColorScheme.Light,
        _ => OsColorScheme.Unknown,
    };

    /// <summary>Unwraps the portal's answer: <c>Read</c> wraps the value in a second variant, <c>ReadOne</c> does not.</summary>
    /// <param name="value">The answer.</param>
    /// <returns>The preference.</returns>
    internal static OsColorScheme Decode(VariantValue value)
    {
        while (value.Type == VariantValueType.Variant)
        {
            value = value.GetVariantValue();
        }

        return value.Type == VariantValueType.UInt32 ? PortalColorScheme.FromValue(value.GetUInt32()) : OsColorScheme.Unknown;
    }
}
