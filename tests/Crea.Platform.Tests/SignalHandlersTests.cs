using System.Runtime.InteropServices;

namespace Crea.Platform.Tests;

/// <summary>Keeping .NET's signal handlers when native code (Chromium) replaces them.</summary>
public sealed partial class SignalHandlersTests
{
    private const int WindowChange = 28; // SIGWINCH: harmless to send to the test process

    [Fact]
    public async Task ARegistrationWorksAgainAfterTheHandlersAreRestored()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        int received = 0;
        using PosixSignalRegistration registration = PosixSignalRegistration.Create(PosixSignal.SIGWINCH, _ => Interlocked.Increment(ref received));
        using SignalHandlers saved = SignalHandlers.Capture(WindowChange)!;
        IntPtr dotnet = SignalHandlers.CurrentHandler(WindowChange);

        TakeOver(WindowChange); // what Chromium does to SIGTERM and SIGINT
        Assert.NotEqual(dotnet, SignalHandlers.CurrentHandler(WindowChange));
        Raise(WindowChange);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref received));

        Assert.True(saved.Restore());
        Assert.Equal(dotnet, SignalHandlers.CurrentHandler(WindowChange));
        Raise(WindowChange);
        for (int wait = 0; wait < 50 && Volatile.Read(ref received) == 0; wait++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, Volatile.Read(ref received));
    }

    [Fact]
    public void NothingIsTakenOnWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Null(SignalHandlers.Capture(SignalHandlers.Terminate));
        }
        else
        {
            using SignalHandlers? saved = SignalHandlers.Capture(SignalHandlers.Terminate);
            Assert.NotNull(saved);
        }
    }

    /// <summary>Sets the signal to "ignore" the way native code replaces a handler.</summary>
    private static void TakeOver(int signal)
    {
        IntPtr action = Marshal.AllocHGlobal(512);
        try
        {
            Marshal.Copy(new byte[512], 0, action, 512);
            Marshal.WriteIntPtr(action, new IntPtr(1)); // SIG_IGN
            Assert.Equal(0, SigAction(signal, action, IntPtr.Zero));
        }
        finally
        {
            Marshal.FreeHGlobal(action);
        }
    }

    private static void Raise(int signal) => Assert.Equal(0, Kill(Environment.ProcessId, signal));

    [LibraryImport("libc", EntryPoint = "sigaction")]
    private static partial int SigAction(int signal, IntPtr action, IntPtr old);

    [LibraryImport("libc", EntryPoint = "kill")]
    private static partial int Kill(int pid, int signal);
}
