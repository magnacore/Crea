using System.Text;

namespace Crea.Services;

/// <summary>Why a link could not be saved.</summary>
public enum LinkFileProblem
{
    /// <summary>Saved.</summary>
    None,

    /// <summary>No file is chosen (Preferences → Folders).</summary>
    NoFile,

    /// <summary>The file is not an absolute path (or <c>~/…</c>).</summary>
    NotAbsolute,

    /// <summary>The folder the file would be in does not exist (Crea does not create folders).</summary>
    NoFolder,

    /// <summary>There is no link to save.</summary>
    NoLink,

    /// <summary>The file could not be written (permissions, a full disk, a folder of that name).</summary>
    WriteFailed,
}

/// <summary>What saving a link did.</summary>
/// <param name="Problem">Why it was not saved, or <see cref="LinkFileProblem.None"/>.</param>
/// <param name="Path">The file it went to (expanded), or null when there is none.</param>
/// <param name="Error">The system's message for <see cref="LinkFileProblem.WriteFailed"/>, or null.</param>
public sealed record LinkFileResult(LinkFileProblem Problem, string? Path, string? Error = null)
{
    /// <summary>Whether the link was saved.</summary>
    public bool Saved => Problem == LinkFileProblem.None;
}

/// <summary>
/// "Save Link" (Crea's own feature): appends a link to a text file of the user's choice, one link
/// per line. The file is created when missing and never overwritten or truncated; a last line
/// without a line end gets one first, so every link stays on its own line. Folders are not created,
/// so a mistyped path does not scatter folders over the disk.
/// </summary>
public static class LinkFile
{
    /// <summary>Appends a link.</summary>
    /// <param name="file">The file, absolute or starting with <c>~/</c>; empty when none is chosen.</param>
    /// <param name="link">The link.</param>
    /// <param name="home">The home folder <c>~</c> stands for.</param>
    /// <returns>What happened.</returns>
    public static LinkFileResult Append(string? file, string? link, string home)
    {
        ArgumentNullException.ThrowIfNull(home);
        if (string.IsNullOrWhiteSpace(file))
        {
            return new LinkFileResult(LinkFileProblem.NoFile, null);
        }

        string path = Expand(file.Trim(), home);
        if (!Path.IsPathFullyQualified(path))
        {
            return new LinkFileResult(LinkFileProblem.NotAbsolute, path);
        }

        // One line per link: a line break inside a link would split it.
        string line = string.Concat((link ?? string.Empty).Where(static character => character is not '\r' and not '\n')).Trim();
        if (line.Length == 0)
        {
            return new LinkFileResult(LinkFileProblem.NoLink, path);
        }

        if (Path.GetDirectoryName(path) is not string folder || !Directory.Exists(folder))
        {
            return new LinkFileResult(LinkFileProblem.NoFolder, path);
        }

        try
        {
            using FileStream stream = new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            bool needsLineEnd = false;
            if (stream.Length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                needsLineEnd = stream.ReadByte() != '\n';
            }

            stream.Seek(0, SeekOrigin.End);
            byte[] bytes = Encoding.UTF8.GetBytes((needsLineEnd ? "\n" : string.Empty) + line + "\n");
            stream.Write(bytes);
            return new LinkFileResult(LinkFileProblem.None, path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new LinkFileResult(LinkFileProblem.WriteFailed, path, exception.Message);
        }
    }

    /// <summary>A path with a leading <c>~/</c> (or <c>~</c> alone) for the home folder.</summary>
    /// <param name="file">The path as typed.</param>
    /// <param name="home">The home folder.</param>
    /// <returns>The path.</returns>
    public static string Expand(string file, string home)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(home);
        return file == "~" ? home
            : file.StartsWith("~/", StringComparison.Ordinal) || file.StartsWith("~\\", StringComparison.Ordinal) ? Path.Combine(home, file[2..])
            : file;
    }
}
