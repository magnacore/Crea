using System.Diagnostics;

namespace Crea.Platform;

/// <summary>
/// Desktop notifications on macOS through osascript's <c>display notification</c>, which needs no
/// app bundle or signing. The title and text reach the script as arguments (<c>on run argv</c>),
/// never as script text, so nothing in a feed title can run as AppleScript. macOS offers this way
/// no replacing and no closed signal: each update is a new notification, and <see cref="Closed"/>
/// never fires (the notification plugin then keeps adding titles until Crea restarts).
/// </summary>
/// <param name="run">Starts a process and completes with its exit code (tests pass a recorder).</param>
public sealed class MacNotifier(Func<ProcessStartInfo, Task<int>> run) : IDesktopNotifier
{
    private int _lastId;

    /// <summary>Notifications through /usr/bin/osascript.</summary>
    public MacNotifier()
        : this(RunAsync)
    {
    }

    /// <inheritdoc />
    public event EventHandler<uint>? Closed
    {
        add { }
        remove { }
    }

    /// <summary>The osascript call that shows a notification.</summary>
    /// <param name="title">The title.</param>
    /// <param name="body">The text.</param>
    /// <returns>The process to start.</returns>
    public static ProcessStartInfo Command(string title, string body)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);
        ProcessStartInfo start = new("/usr/bin/osascript") { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in (string[])["-e", "on run argv", "-e", "display notification (item 2 of argv) with title (item 1 of argv)", "-e", "end run", title, body])
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    /// <inheritdoc />
    public async Task<uint> NotifyAsync(string title, string body, uint replaces)
    {
        try
        {
            await run(Command(title, body)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // No osascript: notifications are a nicety, never a failure.
        }

        return (uint)Interlocked.Increment(ref _lastId);
    }

    private static async Task<int> RunAsync(ProcessStartInfo start)
    {
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("osascript did not start");
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(10));
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return -1;
        }

        return process.ExitCode;
    }
}

/// <summary>The desktop's notifications and keyring for this system (each null where Crea has none).</summary>
public static class DesktopServices
{
    /// <summary>Notifications: freedesktop on Linux, osascript on macOS; none on Windows yet (TODO.md phase 15).</summary>
    /// <param name="kind">The operating system family.</param>
    /// <returns>The notifier, or null.</returns>
    public static IDesktopNotifier? CreateNotifier(OperatingSystemKind kind) => kind switch
    {
        OperatingSystemKind.Linux => FreedesktopNotifier.Create(),
        OperatingSystemKind.MacOs => new MacNotifier(),
        _ => null,
    };

    /// <summary>The keyring: the Secret Service on Linux, Credential Manager on Windows, the Keychain on macOS.</summary>
    /// <param name="kind">The operating system family.</param>
    /// <param name="owned">What the caller disposes when it is done (the D-Bus connection on Linux).</param>
    /// <returns>The storage, or null.</returns>
    public static ISecretStorage? CreateSecretStorage(OperatingSystemKind kind, out IDisposable? owned)
    {
        owned = null;
        switch (kind)
        {
            case OperatingSystemKind.Linux:
                DBusSecretServiceBus? bus = DBusSecretServiceBus.Create();
                owned = bus;
                return bus is null ? null : new SecretServiceStorage(bus);
            case OperatingSystemKind.Windows:
                return new WindowsCredentialStorage(new Win32Credentials());
            case OperatingSystemKind.MacOs:
                return new MacKeychainStorage(new SecurityFrameworkKeychain());
            default:
                return null;
        }
    }
}
