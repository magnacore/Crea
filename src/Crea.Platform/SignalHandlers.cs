using System.Runtime.InteropServices;

namespace Crea.Platform;

/// <summary>
/// Keeps .NET's handlers for termination signals. Chromium installs its own SIGTERM and SIGINT
/// handlers when its browsers start and then ends the process itself, so Crea never saved, closed
/// its database or cleaned up. The handlers .NET installed are taken before Chromium starts and put
/// back afterwards, so <see cref="PosixSignalRegistration"/> sees the signals again. Linux and macOS.
/// </summary>
public sealed partial class SignalHandlers : IDisposable
{
    /// <summary>SIGINT.</summary>
    public const int Interrupt = 2;

    /// <summary>SIGTERM.</summary>
    public const int Terminate = 15;

    // Larger than struct sigaction on every supported Unix (152 bytes on Linux x64 and arm64), so
    // the handler is copied without knowing its layout.
    private const int ActionSize = 512;

    private readonly Dictionary<int, IntPtr> _saved = [];

    private SignalHandlers()
    {
    }

    /// <summary>Takes the current handlers of the signals.</summary>
    /// <param name="signals">The signal numbers.</param>
    /// <returns>The saved handlers, or null on Windows or when they cannot be read.</returns>
    public static SignalHandlers? Capture(params int[] signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        if (OperatingSystem.IsWindows())
        {
            return null;
        }

        SignalHandlers saved = new();
        foreach (int signal in signals)
        {
            IntPtr action = Marshal.AllocHGlobal(ActionSize);
            Marshal.Copy(new byte[ActionSize], 0, action, ActionSize);

            if (SigAction(signal, IntPtr.Zero, action) != 0)
            {
                Marshal.FreeHGlobal(action);
                saved.Dispose();
                return null;
            }

            saved._saved[signal] = action;
        }

        return saved;
    }

    /// <summary>The address of a signal's current handler (tests and diagnostics).</summary>
    /// <param name="signal">The signal number.</param>
    /// <returns>The handler's address, or 0.</returns>
    public static IntPtr CurrentHandler(int signal)
    {
        IntPtr action = Marshal.AllocHGlobal(ActionSize);
        try
        {
            return SigAction(signal, IntPtr.Zero, action) == 0 ? Marshal.ReadIntPtr(action) : IntPtr.Zero;
        }
        finally
        {
            Marshal.FreeHGlobal(action);
        }
    }

    /// <summary>Puts the saved handlers back.</summary>
    /// <returns>Whether every handler was restored.</returns>
    public bool Restore()
    {
        bool restored = true;
        foreach ((int signal, IntPtr action) in _saved)
        {
            restored &= SigAction(signal, action, IntPtr.Zero) == 0;
        }

        return restored;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (IntPtr action in _saved.Values)
        {
            Marshal.FreeHGlobal(action);
        }

        _saved.Clear();
    }

    [LibraryImport("libc", EntryPoint = "sigaction", SetLastError = true)]
    private static partial int SigAction(int signal, IntPtr action, IntPtr old);
}
