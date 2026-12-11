using System.Diagnostics;
using System.Text;

namespace Crea.Platform;

/// <summary>A browser command that cannot be split into arguments.</summary>
/// <param name="message">What is wrong with it.</param>
public sealed class BrowserCommandException(string message) : Exception(message);

/// <summary>
/// The external browser's manual command (liferea's browser_execute, <c>browser</c> with
/// <c>browser-id</c> = manual): the command is split into arguments the way a POSIX shell would
/// quote them (<c>g_shell_parse_argv</c>), every <c>%s</c> is replaced by the address (which is
/// appended when the command has none), and the program runs directly, never through a shell, so
/// an address can never become a command.
/// </summary>
public static class ExternalBrowser
{
    /// <summary>The process start information for opening <paramref name="url"/> with <paramref name="command"/>.</summary>
    /// <param name="command">The command, e.g. <c>firefox --new-tab %s</c>.</param>
    /// <param name="url">The address, already sanitized.</param>
    /// <returns>The start information (no shell, no window for console programs).</returns>
    /// <exception cref="BrowserCommandException">The command is empty or its quoting is unbalanced.</exception>
    public static ProcessStartInfo CreateStartInfo(string command, string url)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(url);

        // Mozilla's "-remote openURL(...)" separates arguments with commas (liferea SF #2901447).
        string address = command.Contains("openURL(", StringComparison.Ordinal) ? url.Replace(",", "%2C", StringComparison.Ordinal) : url;
        IReadOnlyList<string> words = Split(command.Contains("%s", StringComparison.Ordinal) ? command : command + " %s");

        // The program comes from the user's setting, never from the address.
        if (words.Count == 0 || words[0].Contains("%s", StringComparison.Ordinal))
        {
            throw new BrowserCommandException("The browser command names no program.");
        }

        ProcessStartInfo start = new(words[0]) { UseShellExecute = false };
        foreach (string word in words.Skip(1))
        {
            start.ArgumentList.Add(word.Replace("%s", address, StringComparison.Ordinal));
        }

        return start;
    }

    /// <summary>
    /// Splits a command line into words with POSIX shell quoting (<c>g_shell_parse_argv</c>):
    /// whitespace separates words; single quotes keep everything literally; double quotes keep
    /// everything but backslash escapes of <c>$ ` " \</c> and newline; a backslash outside quotes
    /// escapes the next character. Nothing is expanded.
    /// </summary>
    /// <param name="commandLine">The command line.</param>
    /// <returns>The words.</returns>
    /// <exception cref="BrowserCommandException">A quote is not closed or the line ends in a backslash.</exception>
    public static IReadOnlyList<string> Split(string commandLine)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        List<string> words = [];
        StringBuilder word = new();
        bool inWord = false;
        for (int index = 0; index < commandLine.Length; index++)
        {
            char c = commandLine[index];
            switch (c)
            {
                case ' ' or '\t' or '\n' or '\r':
                    if (inWord)
                    {
                        words.Add(word.ToString());
                        word.Clear();
                        inWord = false;
                    }

                    break;
                case '\'':
                    int close = commandLine.IndexOf('\'', index + 1);
                    if (close < 0)
                    {
                        throw new BrowserCommandException("A single quote is not closed.");
                    }

                    word.Append(commandLine, index + 1, close - index - 1);
                    index = close;
                    inWord = true;
                    break;
                case '"':
                    index = ReadDoubleQuoted(commandLine, index + 1, word);
                    inWord = true;
                    break;
                case '\\':
                    if (index + 1 >= commandLine.Length)
                    {
                        throw new BrowserCommandException("The command ends in a backslash.");
                    }

                    index++;
                    if (commandLine[index] != '\n')
                    {
                        word.Append(commandLine[index]);
                    }

                    inWord = true;
                    break;
                default:
                    word.Append(c);
                    inWord = true;
                    break;
            }
        }

        if (inWord)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    /// <summary>Reads a double-quoted part starting after the quote; returns the index of the closing quote.</summary>
    private static int ReadDoubleQuoted(string text, int index, StringBuilder word)
    {
        for (; index < text.Length; index++)
        {
            char c = text[index];
            if (c == '"')
            {
                return index;
            }

            if (c == '\\' && index + 1 < text.Length && text[index + 1] is '$' or '`' or '"' or '\\' or '\n')
            {
                index++;
                if (text[index] != '\n')
                {
                    word.Append(text[index]);
                }

                continue;
            }

            word.Append(c);
        }

        throw new BrowserCommandException("A double quote is not closed.");
    }
}
