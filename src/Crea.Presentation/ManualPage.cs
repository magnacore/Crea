using System.Text;
using Crea.Platform;
using Crea.Presentation.Resources;

namespace Crea.Presentation;

/// <summary>
/// Crea's manual page (<c>crea --man</c>), in roff for man(1): liferea's liferea.1 for Crea, with
/// the options taken from the command line's own table so the manual cannot fall behind it. Always
/// English (liferea's manual is too). Packages generate it from the binary they ship with
/// <c>--clean</c>, which writes the default folders instead of this machine's, so nothing of the
/// machine that built a package ends up in it. No date: the same binary always prints the same page.
/// </summary>
public static class ManualPage
{
    /// <summary>The manual page.</summary>
    /// <param name="version">Crea's version.</param>
    /// <param name="folders">The folders to name: this user's, or <see cref="DefaultFolders"/> for <c>--clean</c>.</param>
    /// <returns>The page in roff.</returns>
    public static string Render(string version, AppDirectories folders)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(folders);
        StringBuilder page = new();
        page.Append(".TH CREA 1 \"\" \"Crea ").Append(Escape(version)).AppendLine("\" \"User Commands\"");
        page.AppendLine(".SH NAME");
        page.AppendLine(@"crea \- desktop news aggregator");
        page.AppendLine(".SH SYNOPSIS");
        page.AppendLine(".B crea");
        page.AppendLine(@"[\fIOPTION\fR...] [\fIURI\fR...]");

        page.AppendLine(".SH DESCRIPTION");
        Paragraph(page, @"\fBCrea\fP is an aggregator for online news feeds, a port of Liferea (Linux Feed Reader) to .NET. It can be used to maintain a list of subscribed feeds, browse and search through their items and display their contents. Additionally Crea syncs subscriptions and read headlines with online accounts like TinyTinyRSS, TheOldReader and Google Reader API services.", escape: false);
        Paragraph(page, "Addresses given as arguments are subscribed to, as with --add-feed. When Crea is already running, a new start hands the window state and the addresses to it and exits.");

        page.AppendLine(".SH OPTIONS");
        foreach ((string syntax, string key) in StartupOptions.HelpOptions)
        {
            Option(page, syntax, null, PresentationText.English(key));
        }

        foreach ((string syntax, string key, string? argument) in StartupOptions.ApplicationOptions)
        {
            Option(page, syntax, argument is null ? null : PresentationText.English(argument), PresentationText.English(key));
        }

        foreach ((string name, string key) in StartupOptions.DebugOptionDocs)
        {
            Option(page, "--" + name, null, PresentationText.English(key));
        }

        page.AppendLine(".SH ENVIRONMENT");
        Entry(page, "http_proxy, https_proxy, no_proxy", "Used as the proxy when the preferences ask for the system's proxy settings.");
        Entry(page, "CREA_FEED_CMD_TIMEOUT", "Overrides the timeout of commands that generate feeds with this number of seconds; invalid values are ignored.");
        Entry(page, "CREA_UA_ANONYMOUS", "If defined, the HTTP User-Agent names neither Crea's version nor the operating system.");
        Entry(page, "CREA_UA", "If defined, replaces the HTTP User-Agent; it takes precedence over CREA_UA_ANONYMOUS.");
        Entry(page, "CREA_CEF_LOG", "Writes the built-in browser's (Chromium's) log to this file.");
        Entry(page, "LANGUAGE", "On Linux, the languages to use in order of preference (\"de:fr\"), as with gettext; ignored under the C locale.");
        Entry(page, "XDG_CONFIG_HOME, XDG_DATA_HOME, XDG_CACHE_HOME", "On Linux, where the folders below are.");

        page.AppendLine(".SH EXAMPLES");
        Example(page, "http_proxy=\"http://proxy.example.com:3128\" crea", "Fetches every feed through proxy.example.com on port 3128.");
        Example(page, "CREA_UA_ANONYMOUS=1 crea --debug-update", "Hides Crea's version and the operating system from web servers and prints a line for every update.");
        Example(page, "crea --add-feed \"https://www.example.com/feed.rss\"", "Subscribes to the feed, in the running Crea if there is one.");

        page.AppendLine(".SH FILES");
        Entry(page, folders.FeedListFile, "The list of subscriptions.");
        Entry(page, folders.SettingsFile, "The preferences.");
        Entry(page, Path.Combine(folders.Config, "user.css"), "A stylesheet that overrides how items and feeds are shown.");
        Entry(page, Path.Combine(folders.Config, "user.js"), "A script run in item and feed pages.");
        Entry(page, folders.DatabaseFile, "The SQLite database with the subscriptions' state and their items.");
        Entry(page, Path.Combine(folders.Data, "plugins") + Path.DirectorySeparatorChar, "Plugins installed by the user, one folder each.");
        Entry(page, folders.FaviconDirectory + Path.DirectorySeparatorChar, "The feeds' icons.");

        page.AppendLine(".SH SEE ALSO");
        Paragraph(page, "The help topics in Crea (Help > Help Topics, F1). The project: https://github.com/magnacore/Crea");
        page.AppendLine(".SH AUTHORS");
        Paragraph(page, "Crea contributors. Based on Liferea's manual page by Lars Windolf and Lorenzo L. Ancora.");
        return page.ToString().ReplaceLineEndings("\n"); // a roff page is a Unix file, on Windows too
    }

    /// <summary>The folders a manual names for <c>--clean</c>: the defaults of this system for a user with no overrides (<c>~</c> for the home folder).</summary>
    /// <param name="kind">The operating system family.</param>
    /// <returns>The folders.</returns>
    public static AppDirectories DefaultFolders(OperatingSystemKind kind) => AppDirectories.Resolve(kind, "~", static _ => null);

    /// <summary>Text made safe for roff: backslashes and hyphens escaped, a line start that roff would read as a request protected.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The roff text.</returns>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string escaped = text.Replace(@"\", @"\e", StringComparison.Ordinal).Replace("-", @"\-", StringComparison.Ordinal);
        return escaped.StartsWith('.') || escaped.StartsWith('\'') ? @"\&" + escaped : escaped;
    }

    private static void Paragraph(StringBuilder page, string text, bool escape = true) =>
        page.AppendLine(".PP").AppendLine(escape ? Escape(text) : text);

    private static void Option(StringBuilder page, string syntax, string? argument, string description)
    {
        // .BI alternates bold and italic without spaces: "--add-feed=" then the value's name.
        page.AppendLine(".TP");
        page.AppendLine(argument is null
            ? @".B """ + Escape(syntax) + @""""
            : @".BI """ + Escape(syntax) + @""" """ + Escape(argument) + @"""");
        page.AppendLine(Escape(description) + ".");
    }

    private static void Entry(StringBuilder page, string term, string description) =>
        page.AppendLine(".TP").AppendLine(@".B """ + Escape(term) + @"""").AppendLine(Escape(description));

    private static void Example(StringBuilder page, string command, string description) =>
        page.AppendLine(".TP").AppendLine(".nf").AppendLine("$ " + Escape(command)).AppendLine(".fi").AppendLine(Escape(description));
}
