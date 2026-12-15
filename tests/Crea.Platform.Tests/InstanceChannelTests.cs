using System.Net.Sockets;
using System.Text;

namespace Crea.Platform.Tests;

/// <summary>One Crea per user (liferea's unique GApplication).</summary>
public sealed class InstanceChannelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("crea-instance-").FullName;

    private string SocketPath => Path.Combine(_folder, "run", "instance.sock");

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task WithoutARunningCreaNothingIsSent()
    {
        Assert.False(await InstanceChannel.TrySendAsync(SocketPath, new InstanceMessage(null, [], "/"), Timeout));
    }

    [Fact]
    public async Task ALaterStartHandsItsCommandLineToTheRunningOne()
    {
        TaskCompletionSource<InstanceMessage> received = new();
        using InstanceChannel channel = InstanceChannel.Listen(SocketPath, message =>
        {
            received.SetResult(message);
            return Task.CompletedTask;
        })!;

        Assert.True(await InstanceChannel.TrySendAsync(SocketPath, new InstanceMessage("hidden", ["https://a.example/feed", "feed.xml"], "/home/someone"), Timeout));

        InstanceMessage message = await received.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.Equal(("hidden", "/home/someone"), (message.WindowState, message.WorkingDirectory));
        Assert.Equal(["https://a.example/feed", "feed.xml"], message.Subscriptions);
    }

    [Fact]
    public void TheSocketFolderIsTheUsersOnly()
    {
        using InstanceChannel channel = InstanceChannel.Listen(SocketPath, static _ => Task.CompletedTask)!;

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(SocketPath)!));
        }
    }

    [Fact]
    public void OnlyOneStartListens()
    {
        using InstanceChannel first = InstanceChannel.Listen(SocketPath, static _ => Task.CompletedTask)!;

        Assert.NotNull(first);
        Assert.Null(InstanceChannel.Listen(SocketPath, static _ => Task.CompletedTask));
    }

    [Fact]
    public async Task ASocketLeftByACrashIsReplaced()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SocketPath)!);
        await File.WriteAllTextAsync(SocketPath, string.Empty, TestContext.Current.CancellationToken); // a leftover nobody answers on
        Assert.False(await InstanceChannel.TrySendAsync(SocketPath, new InstanceMessage(null, [], "/"), Timeout));
        using InstanceChannel channel = InstanceChannel.Listen(SocketPath, static _ => Task.CompletedTask)!;
        Assert.NotNull(channel);
    }

    [Fact]
    public async Task ClosingRemovesTheSocket()
    {
        InstanceChannel channel = InstanceChannel.Listen(SocketPath, static _ => Task.CompletedTask)!;

        channel.Dispose();

        Assert.False(File.Exists(SocketPath));
        Assert.False(await InstanceChannel.TrySendAsync(SocketPath, new InstanceMessage(null, [], "/"), Timeout));
    }

    [Fact]
    public async Task GarbageIsDroppedAndTheChannelKeepsWorking()
    {
        int handled = 0;
        using InstanceChannel channel = InstanceChannel.Listen(SocketPath, _ =>
        {
            Interlocked.Increment(ref handled);
            return Task.CompletedTask;
        })!;

        using (Socket garbage = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            await garbage.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), TestContext.Current.CancellationToken);
            await garbage.SendAsync(Encoding.UTF8.GetBytes("not json\n"), SocketFlags.None, TestContext.Current.CancellationToken);
            byte[] answer = new byte[16];
            Assert.Equal(0, await garbage.ReceiveAsync(answer, SocketFlags.None, TestContext.Current.CancellationToken)); // closed without "ok"
        }

        using (Socket huge = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            await huge.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), TestContext.Current.CancellationToken);
            try
            {
                await huge.SendAsync(new byte[InstanceChannel.MaxMessageBytes + 8192], SocketFlags.None, TestContext.Current.CancellationToken);
            }
            catch (SocketException)
            {
                // The channel may close it first.
            }
        }

        Assert.True(await InstanceChannel.TrySendAsync(SocketPath, new InstanceMessage(null, [], "/"), Timeout));
        Assert.Equal(1, Volatile.Read(ref handled));
    }

    [Fact]
    public async Task AListenerThatNeverAnswersHasNotTakenTheMessage()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SocketPath)!);
        using Socket mute = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        mute.Bind(new UnixDomainSocketEndPoint(SocketPath));
        mute.Listen(1);

        Assert.False(await InstanceChannel.TrySendAsync(SocketPath, new InstanceMessage(null, [], "/"), TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task AnOversizedMessageIsDropped()
    {
        int handled = 0;
        using InstanceChannel channel = InstanceChannel.Listen(SocketPath, _ =>
        {
            Interlocked.Increment(ref handled);
            return Task.CompletedTask;
        })!;

        Assert.False(await InstanceChannel.TrySendAsync(SocketPath, new InstanceMessage(null, [new string('x', InstanceChannel.MaxMessageBytes + 1)], "/"), Timeout));
        Assert.Equal(0, Volatile.Read(ref handled));
    }

    [Theory]
    [InlineData(OperatingSystemKind.Linux, "/run/user/1000", "/run/user/1000/crea/instance.sock")]
    [InlineData(OperatingSystemKind.Linux, null, "/home/u/.local/share/crea/instance.sock")]
    [InlineData(OperatingSystemKind.Linux, "relative", "/home/u/.local/share/crea/instance.sock")]
    [InlineData(OperatingSystemKind.MacOs, "/run/user/1000", "/home/u/.local/share/crea/instance.sock")]
    public void TheSocketLivesInTheRuntimeFolderOrTheDataFolder(OperatingSystemKind os, string? runtime, string expected)
    {
        // Unix folders, compared with / separators (Windows joins with \).
        Assert.Equal(expected, InstanceChannel.PathFor(os, "/home/u/.local/share/crea", name => name == "XDG_RUNTIME_DIR" ? runtime : null).Replace('\\', '/'));
    }
}
