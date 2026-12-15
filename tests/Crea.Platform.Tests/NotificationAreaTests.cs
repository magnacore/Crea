using Tmds.DBus.Protocol;

namespace Crea.Platform.Tests;

/// <summary>Whether the desktop shows tray icons (liferea's stray watcher_exists).</summary>
public sealed class NotificationAreaTests
{
    [Fact]
    public async Task OnLinuxATrayHostMustOwnTheStatusNotifierWatcher()
    {
        List<string> asked = [];

        Assert.True(await NotificationArea.IsAvailableAsync(OperatingSystemKind.Linux, name => { asked.Add(name); return Task.FromResult(true); }));
        Assert.False(await NotificationArea.IsAvailableAsync(OperatingSystemKind.Linux, static _ => Task.FromResult(false))); // qtile with only its XEmbed Systray
        Assert.Equal(["org.kde.StatusNotifierWatcher"], asked);
    }

    [Fact]
    public async Task NoSessionBusMeansNoTrayAndOtherSystemsAlwaysHaveOne()
    {
        Assert.False(await NotificationArea.IsAvailableAsync(OperatingSystemKind.Linux, static _ => throw new ConnectException("no bus")));
        Assert.False(await NotificationArea.IsAvailableAsync(OperatingSystemKind.Linux, static _ => throw new OperationCanceledException()));
        Assert.True(await NotificationArea.IsAvailableAsync(OperatingSystemKind.Windows, static _ => throw new InvalidOperationException("not asked")));
        Assert.True(await NotificationArea.IsAvailableAsync(OperatingSystemKind.MacOs, static _ => throw new InvalidOperationException("not asked")));
        Assert.False(await NotificationArea.NameHasOwnerAsync(null, NotificationArea.WatcherService));
    }

    [Fact]
    public async Task TheSessionBusAnswersWhetherANameIsOwned()
    {
        Assert.SkipWhen(Address.Session is null, "No session bus here.");

        Assert.True(await NotificationArea.NameHasOwnerAsync(Address.Session, "org.freedesktop.DBus")); // the bus owns its own name
        Assert.False(await NotificationArea.NameHasOwnerAsync(Address.Session, "org.crea.tests.NobodyOwnsThis"));
    }
}
