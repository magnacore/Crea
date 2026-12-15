using System.Text;
using Crea.Presentation.Resources;

namespace Crea.Presentation;

/// <summary>How the main window starts (liferea's <c>--mainwindow-state</c>).</summary>
public enum StartupWindowState
{
    /// <summary>Shown.</summary>
    Shown,

    /// <summary>Hidden (brought back by starting Crea again).</summary>
    Hidden,
}

/// <summary>liferea's debug topics (debug.h values), chosen with <c>--debug-*</c>.</summary>
[Flags]
public enum DebugTopics
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>The cache handling.</summary>
    Cache = 1 << 0,

    /// <summary>The configuration handling.</summary>
    Conf = 1 << 1,

    /// <summary>The feed update processing (also opens the update monitor at start).</summary>
    Update = 1 << 2,

    /// <summary>Parsing.</summary>
    Parsing = 1 << 3,

    /// <summary>The user interface.</summary>
    Gui = 1 << 4,

    /// <summary>HTML rendering (every rendered page is also written to the cache folder).</summary>
    Html = 1 << 6,

    /// <summary>Network activity.</summary>
    Net = 1 << 7,

    /// <summary>The database.</summary>
    Db = 1 << 8,

    /// <summary>Search folder matching.</summary>
    Vfolder = 1 << 10,

    /// <summary>Every topic (liferea's 0xffff).</summary>
    All = 0xffff,
}

/// <summary>
/// The command line (liferea_application.c's options): <c>-w/--mainwindow-state=STATE</c>,
/// <c>-v/--version</c>, <c>-a/--add-feed=URI</c>, <c>-p/--disable-plugins</c>, the
/// <c>--debug-*</c> group, GLib's help options and addresses to subscribe to. Options take their
/// value as <c>--name=value</c>, <c>--name value</c>, <c>-x value</c> or <c>-xvalue</c>, as GLib
/// does; <c>--</c> ends the options.
/// </summary>
/// <param name="WindowState">The main window's start state, or null for the default (shown).</param>
/// <param name="ShowVersion">Print the version and exit.</param>
/// <param name="Help">Which help to print and exit with, or null.</param>
/// <param name="DisablePlugins">Start without plugins.</param>
/// <param name="Subscriptions">Addresses to subscribe to (<c>--add-feed</c> and arguments), in order.</param>
/// <param name="Debug">The debug topics.</param>
/// <param name="Error">Why the command line is wrong, or null.</param>
public sealed record StartupOptions(
    StartupWindowState? WindowState,
    bool ShowVersion,
    StartupHelp? Help,
    bool DisablePlugins,
    IReadOnlyList<string> Subscriptions,
    DebugTopics Debug,
    string? Error)
{
    /// <summary>Print the manual page (roff) and exit (<c>--man</c>, Crea's own: packages generate their manual from the binary).</summary>
    public bool ShowManual { get; init; }

    /// <summary>With <see cref="ShowManual"/>: describe the default folders, not this machine's (<c>--clean</c>).</summary>
    public bool Clean { get; init; }

    /// <summary>GLib's help options: syntax and description key.</summary>
    internal static readonly (string Syntax, string Key)[] HelpOptions =
    [
        ("-h, --help", "HelpHelp"),
        ("--help-all", "HelpAll"),
        ("--help-debug", "HelpDebug"),
    ];

    /// <summary>The application options: syntax, description key and the key of the value's name.</summary>
    internal static readonly (string Syntax, string Key, string? ArgumentKey)[] ApplicationOptions =
    [
        ("-w, --mainwindow-state=", "HelpWindowState", "HelpStateArg"),
        ("-v, --version", "HelpVersion", null),
        ("-a, --add-feed=", "HelpAddFeed", "HelpUriArg"),
        ("-p, --disable-plugins", "HelpDisablePlugins", null),
        ("--man", "HelpMan", null),
        ("--clean", "HelpClean", null),
    ];

    /// <summary>The debug options: name (without <c>--</c>) and description key.</summary>
    internal static IEnumerable<(string Name, string Key)> DebugOptionDocs => DebugOptions.Select(static option => (option.Name, option.Key));
    private static readonly (string Name, DebugTopics Topic, string Key)[] DebugOptions =
    [
        ("debug-all", DebugTopics.All, "DebugAll"),
        ("debug-cache", DebugTopics.Cache, "DebugCache"),
        ("debug-conf", DebugTopics.Conf, "DebugConf"),
        ("debug-db", DebugTopics.Db, "DebugDb"),
        ("debug-gui", DebugTopics.Gui, "DebugGui"),
        ("debug-html", DebugTopics.Html, "DebugHtml"),
        ("debug-net", DebugTopics.Net, "DebugNet"),
        ("debug-parsing", DebugTopics.Parsing, "DebugParsing"),
        ("debug-update", DebugTopics.Update, "DebugUpdate"),
        ("debug-vfolder", DebugTopics.Vfolder, "DebugVfolder"),
    ];

    /// <summary>Reads the command line.</summary>
    /// <param name="args">The arguments, without the program name.</param>
    /// <returns>The options; <see cref="Error"/> says what was wrong.</returns>
    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        StartupWindowState? state = null;
        bool version = false;
        StartupHelp? help = null;
        bool noPlugins = false;
        bool manual = false;
        bool clean = false;
        List<string> subscriptions = [];
        DebugTopics debug = DebugTopics.None;
        bool optionsEnded = false;
        for (int index = 0; index < args.Count; index++)
        {
            string arg = args[index];
            if (optionsEnded || arg.Length < 2 || arg[0] != '-')
            {
                subscriptions.Add(arg);
                continue;
            }

            if (arg == "--")
            {
                optionsEnded = true;
                continue;
            }

            string name;
            string? inline = null;
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                int equals = arg.IndexOf('=', StringComparison.Ordinal);
                name = equals < 0 ? arg[2..] : arg[2..equals];
                inline = equals < 0 ? null : arg[(equals + 1)..];
            }
            else
            {
                name = arg[1..2];
                inline = arg.Length > 2 ? arg[2..] : null;
            }

            string? Value()
            {
                if (inline is not null)
                {
                    return inline;
                }

                return index + 1 < args.Count ? args[++index] : null;
            }

            switch (name)
            {
                case "w" or "mainwindow-state":
                    string? value = Value();
                    switch (value)
                    {
                        case "shown":
                            state = StartupWindowState.Shown;
                            break;
                        case "hidden":
                            state = StartupWindowState.Hidden;
                            break;
                        case null:
                            return Failed(PresentationText.Get("OptionNeedsValue", arg));
                        default:
                            return Failed(PresentationText.Get("BadWindowState", value));
                    }

                    break;
                case "v" or "version" when inline is null:
                    version = true;
                    break;
                case "a" or "add-feed":
                    if (Value() is not string feed)
                    {
                        return Failed(PresentationText.Get("OptionNeedsValue", arg));
                    }

                    subscriptions.Add(feed);
                    break;
                case "p" or "disable-plugins" when inline is null:
                    noPlugins = true;
                    break;
                case "h" or "?" or "help" when inline is null:
                    help = StartupHelp.Application;
                    break;
                case "help-all" when inline is null:
                    help = StartupHelp.All;
                    break;
                case "help-debug" when inline is null:
                    help = StartupHelp.Debug;
                    break;
                case "man" when inline is null:
                    manual = true;
                    break;
                case "clean" when inline is null:
                    clean = true;
                    break;
                default:
                    if (inline is null && DebugOptions.Any(option => option.Name == name))
                    {
                        debug |= DebugOptions.First(option => option.Name == name).Topic;
                        break;
                    }

                    return Failed(PresentationText.Get("UnknownOption", arg));
            }
        }

        if (clean && !manual)
        {
            return Failed(PresentationText.Get("CleanNeedsMan"));
        }

        return new StartupOptions(state, version, help, noPlugins, subscriptions, debug, null) { ShowManual = manual, Clean = clean };
    }

    /// <summary>What GLib prints after a command line error.</summary>
    /// <param name="program">The program name.</param>
    /// <returns>The hint.</returns>
    public static string ErrorHint(string program = "crea") => PresentationText.Get("HelpHint", program);

    /// <summary>The help text, as GLib prints it.</summary>
    /// <param name="help">Which help.</param>
    /// <param name="program">The program name.</param>
    /// <returns>The text.</returns>
    public static string HelpText(StartupHelp help, string program = "crea")
    {
        StringBuilder text = new();
        text.Append(PresentationText.Get("HelpUsage")).AppendLine(":");
        text.Append("  ").Append(program).Append(' ').AppendLine(PresentationText.Get("HelpSyntax"));
        text.AppendLine();
        text.Append(PresentationText.Get("HelpOptions")).AppendLine(":");
        foreach ((string syntax, string key) in HelpOptions)
        {
            Line(text, syntax, PresentationText.Get(key));
        }

        text.AppendLine();
        if (help is StartupHelp.Debug or StartupHelp.All)
        {
            text.Append(PresentationText.Get("HelpDebug")).AppendLine(":");
            foreach ((string name, DebugTopics _, string key) in DebugOptions)
            {
                Line(text, "--" + name, PresentationText.Get(key));
            }

            text.AppendLine();
        }

        if (help is StartupHelp.Application or StartupHelp.All)
        {
            text.Append(PresentationText.Get("HelpApplicationOptions")).AppendLine(":");
            foreach ((string syntax, string key, string? argument) in ApplicationOptions)
            {
                Line(text, syntax + (argument is null ? string.Empty : PresentationText.Get(argument)), PresentationText.Get(key));
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    private static void Line(StringBuilder text, string option, string description) =>
        text.Append("  ").Append(option.PadRight(30)).Append(' ').AppendLine(description);

    private static StartupOptions Failed(string error) => new(null, false, null, false, [], DebugTopics.None, error);
}

/// <summary>Which help the command line asked for.</summary>
public enum StartupHelp
{
    /// <summary><c>--help</c>: the application options.</summary>
    Application,

    /// <summary><c>--help-all</c>: every group.</summary>
    All,

    /// <summary><c>--help-debug</c>: the debug options.</summary>
    Debug,
}
