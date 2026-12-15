using System.Net.NetworkInformation;

namespace Crea.Net;

/// <summary>Whether Crea is online (liferea's net_monitor.c): automatic updates run only when it is.</summary>
public interface INetworkMonitor
{
    /// <summary>Whether Crea is online.</summary>
    bool IsOnline { get; }

    /// <summary>Raised with the new state when <see cref="IsOnline"/> changes (on any thread).</summary>
    event EventHandler<bool>? OnlineChanged;

    /// <summary>Goes online or offline (the user's "Work Offline", D-Bus, or a network change).</summary>
    /// <param name="online">The new state.</param>
    void SetOnline(bool online);
}

/// <summary>
/// The network monitor. It starts online and follows the system's network availability: losing
/// every connection goes offline, regaining one goes online, as liferea did with NetworkManager's
/// state. .NET reports any usable interface as available, so liferea's distinction between site
/// (intranet) and global connectivity is not made: see docs/divergences.md.
/// </summary>
public sealed class NetworkMonitor : INetworkMonitor, IDisposable
{
    private readonly bool _watchingSystem;
    private volatile bool _online = true;

    /// <summary>Creates the monitor.</summary>
    /// <param name="watchSystem">Whether to follow the system's network availability changes.</param>
    public NetworkMonitor(bool watchSystem = true)
    {
        _watchingSystem = watchSystem;
        if (watchSystem)
        {
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        }
    }

    /// <inheritdoc />
    public event EventHandler<bool>? OnlineChanged;

    /// <inheritdoc />
    public bool IsOnline => _online;

    /// <inheritdoc />
    public void SetOnline(bool online)
    {
        if (_online != online)
        {
            _online = online;
            OnlineChanged?.Invoke(this, online);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_watchingSystem)
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        }
    }

    /// <summary>
    /// Follows a system availability change (liferea's on_network_state_changed_cb): losing the
    /// network goes offline, regaining it goes online, also after the user chose to work offline.
    /// </summary>
    /// <param name="available">Whether the system has a usable network.</param>
    internal void SystemAvailabilityChanged(bool available) => SetOnline(available);

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => SystemAvailabilityChanged(e.IsAvailable);
}
