using System.Diagnostics;

namespace Crea.Platform;

/// <summary>What a shell command produced.</summary>
/// <param name="Started">Whether the shell could be started at all.</param>
/// <param name="ExitCode">The exit code (meaningless if not started or timed out).</param>
/// <param name="Output">Everything written to standard output.</param>
/// <param name="TimedOut">Whether the command was killed for running too long.</param>
public sealed record CommandResult(bool Started, int ExitCode, byte[] Output, bool TimedOut);

/// <summary>
/// Runs a command line through the system shell, as liferea did for '|' feed sources
/// (<c>/bin/sh -c</c>) and filters (popen): <c>/bin/sh -c</c> on Linux and macOS,
/// <c>cmd.exe /d /s /c</c> on Windows. Standard error is discarded. Command lines come only from
/// the user's own feed list; untrusted ones are neutralised before they get here.
/// </summary>
public static class ShellCommand
{
    /// <summary>How the shell is started for <paramref name="commandLine"/> on <paramref name="kind"/>.</summary>
    /// <param name="commandLine">The command line, passed to the shell unchanged.</param>
    /// <param name="kind">The operating system family.</param>
    /// <returns>The start information, with all streams redirected.</returns>
    public static ProcessStartInfo CreateStartInfo(string commandLine, OperatingSystemKind kind)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        ProcessStartInfo start = new()
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (kind == OperatingSystemKind.Windows)
        {
            start.FileName = "cmd.exe";
            start.Arguments = "/d /s /c \"" + commandLine + "\"";
        }
        else
        {
            start.FileName = "/bin/sh";
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(commandLine);
        }

        return start;
    }

    /// <summary>
    /// Runs <paramref name="commandLine"/>, writes <paramref name="input"/> (if any) to its standard
    /// input, and collects its standard output. A command running longer than
    /// <paramref name="timeout"/> is killed with its child processes.
    /// </summary>
    /// <param name="commandLine">The command line.</param>
    /// <param name="input">Data for standard input, or null.</param>
    /// <param name="timeout">The longest the command may run.</param>
    /// <param name="cancellationToken">Cancels the command (it is killed).</param>
    /// <returns>The outcome.</returns>
    public static async Task<CommandResult> RunAsync(string commandLine, byte[]? input, TimeSpan timeout, CancellationToken cancellationToken)
    {
        OperatingSystemKind kind = OperatingSystem.IsWindows() ? OperatingSystemKind.Windows : OperatingSystemKind.Linux;
        using Process process = new() { StartInfo = CreateStartInfo(commandLine, kind) };
        try
        {
            if (!process.Start())
            {
                return new CommandResult(false, -1, [], false);
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new CommandResult(false, -1, [], false);
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            using MemoryStream output = new();
            Task copyOutput = process.StandardOutput.BaseStream.CopyToAsync(output, limit.Token);
            Task drainErrors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
            await WriteInputAsync(process, input, limit.Token).ConfigureAwait(false);
            await Task.WhenAll(copyOutput, drainErrors).ConfigureAwait(false);
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            return new CommandResult(true, process.ExitCode, output.ToArray(), false);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            cancellationToken.ThrowIfCancellationRequested();
            return new CommandResult(true, -1, [], true);
        }
    }

    private static async Task WriteInputAsync(Process process, byte[]? input, CancellationToken cancellationToken)
    {
        // A command may exit without reading its input; writing to, flushing or closing the pipe then
        // fails with "Pipe is broken". Its output and exit code still count.
        try
        {
            if (input is not null)
            {
                await process.StandardInput.BaseStream.WriteAsync(input, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
        }

        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
        catch (InvalidOperationException)
        {
            // already exited
        }
    }
}
