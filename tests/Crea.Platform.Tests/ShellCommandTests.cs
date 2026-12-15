using System.Diagnostics;
using System.Text;

namespace Crea.Platform.Tests;

/// <summary>Running a feed command or filter through the system shell (liferea used /bin/sh -c and popen).</summary>
public sealed class ShellCommandTests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(20);

    [Fact]
    public void StartInfo_UsesShOnUnixAndCmdOnWindows()
    {
        ProcessStartInfo unix = ShellCommand.CreateStartInfo("echo hi | tr a-z A-Z", OperatingSystemKind.Linux);
        Assert.Equal("/bin/sh", unix.FileName);
        Assert.Equal(["-c", "echo hi | tr a-z A-Z"], unix.ArgumentList);

        ProcessStartInfo mac = ShellCommand.CreateStartInfo("echo hi", OperatingSystemKind.MacOs);
        Assert.Equal("/bin/sh", mac.FileName);

        ProcessStartInfo windows = ShellCommand.CreateStartInfo("type feed.xml", OperatingSystemKind.Windows);
        Assert.Equal("cmd.exe", windows.FileName);
        Assert.Equal("/d /s /c \"type feed.xml\"", windows.Arguments);
    }

    [Fact]
    public async Task Run_CollectsStandardOutputAndExitCode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses a POSIX shell.");
        CommandResult result = await ShellCommand.RunAsync("echo 'TEST STRING'; echo oops >&2", null, Generous, TestContext.Current.CancellationToken);

        Assert.True(result.Started);
        Assert.False(result.TimedOut);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("TEST STRING\n", Encoding.UTF8.GetString(result.Output)); // stderr is discarded
    }

    [Fact]
    public async Task Run_ReportsFailureExitCodes()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses a POSIX shell.");
        CommandResult failing = await ShellCommand.RunAsync("echo ERROR!; exit 1", null, Generous, TestContext.Current.CancellationToken);
        CommandResult missing = await ShellCommand.RunAsync("./no-such-script-for-crea.sh", null, Generous, TestContext.Current.CancellationToken);

        Assert.Equal(1, failing.ExitCode);
        Assert.Equal(127, missing.ExitCode);
    }

    [Fact]
    public async Task Run_PipesInputToTheCommand()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses a POSIX shell.");
        byte[] input = Encoding.UTF8.GetBytes("<rss>ä</rss>");
        CommandResult result = await ShellCommand.RunAsync("tr a-z A-Z", input, Generous, TestContext.Current.CancellationToken);
        Assert.Equal("<RSS>ä</RSS>", Encoding.UTF8.GetString(result.Output));
    }

    [Fact]
    public async Task Run_ToleratesACommandThatIgnoresItsInput()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses a POSIX shell.");
        byte[] input = new byte[4 * 1024 * 1024]; // far beyond a pipe buffer: the write meets the closed pipe
        for (int run = 0; run < 5; run++)
        {
            CommandResult result = await ShellCommand.RunAsync("echo done; exit 3", input, Generous, TestContext.Current.CancellationToken);
            Assert.Equal(3, result.ExitCode);
            Assert.Equal("done\n", Encoding.UTF8.GetString(result.Output));
        }
    }

    [Fact]
    public async Task Run_KillsACommandThatRunsTooLong()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses a POSIX shell.");
        Stopwatch clock = Stopwatch.StartNew();
        CommandResult result = await ShellCommand.RunAsync("sleep 30", null, TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Run_HonoursCancellation()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses a POSIX shell.");
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ShellCommand.RunAsync("sleep 30", null, Generous, cancel.Token));
    }
}
