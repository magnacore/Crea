using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Crea.Rendering;

/// <summary>An asset served to the pages.</summary>
/// <param name="Data">The bytes.</param>
/// <param name="MimeType">The MIME type.</param>
public sealed record PageAsset(byte[] Data, string MimeType);

/// <summary>
/// The files pages load from <c>crea://app/</c> (liferea's <c>liferea://</c> scheme): Crea's
/// help (liferea's help pages, <c>/help/</c>), Crea's
/// stylesheet and script, and the user's own <c>user.css</c> and <c>user.js</c> from the
/// configuration folder, seeded from templates on first use (liferea's common.c did the same with
/// <c>liferea.css</c> and <c>user.js</c>). A user file that is missing or unreadable serves empty, so a
/// page never breaks over it (liferea's UI bug 16).
/// </summary>
public sealed partial class RenderingAssets
{
    /// <summary>Where help pages are served: <c>topics.html</c> opens in the user's language.</summary>
    public const string HelpUrl = BaseUrl + "help/";

    private static readonly Dictionary<string, string> HelpTypes = new(StringComparer.Ordinal)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css",
        [".png"] = "image/png",
    };

    /// <summary>The scheme the web view serves the assets from.</summary>
    public const string Scheme = "crea";

    /// <summary>The address pages load assets from.</summary>
    public const string BaseUrl = "crea://app/";

    private static readonly Dictionary<string, string> Bundled = new(StringComparer.Ordinal)
    {
        ["/css/crea.css"] = "text/css",
        ["/js/crea.js"] = "text/javascript",
    };

    private static readonly Dictionary<string, string> UserFiles = new(StringComparer.Ordinal)
    {
        ["/user/user.css"] = "text/css",
        ["/user/user.js"] = "text/javascript",
    };

    private readonly string _configDirectory;

    /// <summary>Creates the asset store.</summary>
    /// <param name="configDirectory">The folder holding <c>user.css</c> and <c>user.js</c>.</param>
    public RenderingAssets(string configDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(configDirectory);
        _configDirectory = configDirectory;
    }

    /// <summary>The user's stylesheet.</summary>
    public string UserCssPath => Path.Combine(_configDirectory, "user.css");

    /// <summary>The user's script.</summary>
    public string UserJsPath => Path.Combine(_configDirectory, "user.js");

    /// <summary>Copies the user file templates into the configuration folder where they are missing; existing files are never touched.</summary>
    public void EnsureUserFiles()
    {
        Directory.CreateDirectory(_configDirectory);
        foreach ((string path, string template) in (ReadOnlySpan<(string, string)>)[(UserCssPath, "user/user.css"), (UserJsPath, "user/user.js")])
        {
            if (!File.Exists(path))
            {
                File.WriteAllBytes(path, Embedded(template)!);
            }
        }
    }

    /// <summary>An asset by its path below <see cref="BaseUrl"/>.</summary>
    /// <param name="path">The path, e.g. "/css/crea.css".</param>
    /// <returns>The asset, or null for unknown paths.</returns>
    public PageAsset? Get(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.StartsWith("/help/", StringComparison.Ordinal))
        {
            return Help(path["/help/".Length..], CultureInfo.CurrentUICulture);
        }

        if (Bundled.TryGetValue(path, out string? mime))
        {
            return new PageAsset(Embedded(path.TrimStart('/'))!, mime);
        }

        if (UserFiles.TryGetValue(path, out string? userMime))
        {
            string file = path == "/user/user.css" ? UserCssPath : UserJsPath;
            byte[] data;
            try
            {
                data = File.ReadAllBytes(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Missing (not seeded yet) or unreadable: the page goes on without it.
                data = [];
            }

            return new PageAsset(data, userMime);
        }

        return null;
    }

    /// <summary>
    /// A help file (liferea's create_help_url): <c>topics.html</c> is <c>topics_&lt;language&gt;.html</c>
    /// in the user's language, else English (liferea's common_get_localized_filename); files named
    /// with their language, the images and the stylesheet are served as they are.
    /// </summary>
    /// <param name="name">The file name below <c>/help/</c>.</param>
    /// <param name="culture">The user's language.</param>
    /// <returns>The file, or null for unknown names.</returns>
    public static PageAsset? Help(string name, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(culture);
        // Embedded resources are found by exact name: "../css/crea.css" names nothing here.
        if (!HelpTypes.TryGetValue(Path.GetExtension(name), out string? mime))
        {
            return null;
        }

        IEnumerable<string> candidates = LocalizedHelpName().Match(name) is { Success: true } plain
            ? [$"{plain.Groups[1].Value}_{culture.TwoLetterISOLanguageName}.html", $"{plain.Groups[1].Value}_en.html"]
            : [name];
        foreach (string candidate in candidates)
        {
            if (Embedded("help/" + candidate) is byte[] data)
            {
                return new PageAsset(data, mime);
            }
        }

        return null;
    }

    /// <summary>A help page named without a language (<c>topics.html</c>).</summary>
    [GeneratedRegex(@"^([a-z]+)\.html$")]
    private static partial Regex LocalizedHelpName();

    private static byte[]? Embedded(string relativePath)
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Assets/" + relativePath);
        if (stream is null)
        {
            return null;
        }

        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
