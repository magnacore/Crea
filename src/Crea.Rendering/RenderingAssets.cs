using System.Reflection;

namespace Crea.Rendering;

/// <summary>An asset served to the pages.</summary>
/// <param name="Data">The bytes.</param>
/// <param name="MimeType">The MIME type.</param>
public sealed record PageAsset(byte[] Data, string MimeType);

/// <summary>
/// The files pages load from <c>crea://app/</c> (liferea's <c>liferea://</c> scheme): Crea's
/// stylesheet and script, and the user's own <c>user.css</c> and <c>user.js</c> from the
/// configuration folder, seeded from templates on first use (liferea's common.c did the same with
/// <c>liferea.css</c> and <c>user.js</c>). A user file that is missing or unreadable serves empty, so a
/// page never breaks over it (liferea's UI bug 16).
/// </summary>
public sealed class RenderingAssets
{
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
