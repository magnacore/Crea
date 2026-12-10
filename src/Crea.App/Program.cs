using System.Reflection;
using Avalonia;
using Xilium.CefGlue;
using Xilium.CefGlue.BrowserProcess;
using Xilium.CefGlue.Common;

namespace Crea.App;

/// <summary>Process entry point for the `crea` executable.</summary>
public static class Program
{
    /// <summary>
    /// Starts Crea. Chromium launches this same executable for its helper processes, so the
    /// subprocess check must run before anything else.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>The process exit code.</returns>
    [STAThread]
    public static int Main(string[] args)
    {
        // Chromium starts its helper processes (renderer, GPU, utility) by re-running this
        // executable with a --type=... switch. Only those runs enter the subprocess path: called
        // from the main process it looks for icudtl.dat beside the executable and aborts.
        if (!OperatingSystem.IsMacOS() && args.Any(static arg => arg.StartsWith("--type=", StringComparison.Ordinal)))
        {
            CefSubProcess.Run(args, true);
            return 0;
        }

        // liferea's -v/--version: print "<name> <version>" and exit before any UI or Chromium work.
        // build.sh publish relies on this to check that the published binary starts at all.
        if (args.Any(static arg => arg is "-v" or "--version"))
        {
            Console.WriteLine($"Crea {ProductVersion}");
            return 0;
        }

        string cachePath = Path.Combine(Path.GetTempPath(), "crea-cef", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        CefSettings settings = new()
        {
            RootCachePath = cachePath,
            LogSeverity = CefLogSeverity.Warning,
            LogFile = Environment.GetEnvironmentVariable("CREA_CEF_LOG") ?? string.Empty,
        };

        int exitCode = BuildAvaloniaApp()
            .AfterSetup(_ => CefRuntimeLoader.Initialize(settings))
            .StartWithClassicDesktopLifetime(args);

        // CEF must shut down on the thread that initialized it (Avalonia's main thread), so this
        // runs here after the UI loop ends rather than in a ProcessExit handler.
        CefRuntime.Shutdown();
        DeleteOwnCache(cachePath);
        return exitCode;
    }

    /// <summary>
    /// The product version from <c>&lt;Version&gt;</c> in Directory.Build.props, without the
    /// source-revision suffix ("+commit") that the SDK appends to the informational version.
    /// </summary>
    public static string ProductVersion
    {
        get
        {
            string informational = typeof(Program).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
            int plus = informational.IndexOf('+', StringComparison.Ordinal);
            return plus < 0 ? informational : informational[..plus];
        }
    }

    /// <summary>
    /// Deletes the per-process Chromium cache this run created. The path always ends in this
    /// process's id under the temp folder, so no other run's data is touched.
    /// </summary>
    /// <param name="cachePath">The cache folder created for this process.</param>
    private static void DeleteOwnCache(string cachePath)
    {
        try
        {
            if (Directory.Exists(cachePath))
            {
                Directory.Delete(cachePath, recursive: true);
            }
        }
        catch (IOException)
        {
            // A Chromium helper may still hold a file; the temp folder is cleaned by the OS later.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above: leaving a temp cache behind is harmless.
        }
    }

    /// <summary>Configures Avalonia. Also used by the visual designer.</summary>
    /// <returns>The configured application builder.</returns>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
