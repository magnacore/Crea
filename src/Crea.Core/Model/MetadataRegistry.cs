using System.Collections.Concurrent;

namespace Crea.Core.Model;

/// <summary>How a metadata value is checked when it is appended (liferea's METADATA_TYPE_*).</summary>
public enum MetadataType
{
    /// <summary>Stored as is; the renderer escapes it.</summary>
    Text,

    /// <summary>A URL: escaped if it contains markup characters, trailing whitespace removed.</summary>
    Url,

    /// <summary>XHTML: escaped unless well-formed, then stripped of dynamic HTML.</summary>
    Html,

    /// <summary>HTML5 content already extracted as XHTML; stored as is.</summary>
    Html5,
}

/// <summary>
/// The known metadata keys and their types. Node sources and plugins register extra keys at run
/// time (e.g. <c>feed-id</c>); a key that was never registered is treated as <see cref="MetadataType.Html"/>,
/// the safest choice. Thread-safe.
/// </summary>
public sealed class MetadataRegistry
{
    private readonly ConcurrentDictionary<string, MetadataType> _types = new(StringComparer.Ordinal);

    private MetadataRegistry()
    {
    }

    /// <summary>The process-wide registry, preloaded with liferea's keys.</summary>
    public static MetadataRegistry Default { get; } = CreateDefault();

    /// <summary>Creates a registry preloaded with liferea's keys.</summary>
    /// <returns>A new registry.</returns>
    public static MetadataRegistry CreateDefault()
    {
        MetadataRegistry registry = new();

        // generic
        registry.Register(MetadataType.Html, "author", "contributor", "copyright", "language", "managingEditor", "webmaster",
            "feedgenerator", "textInput", "errorReportsTo", "category", "feedTitle", "description");
        registry.Register(MetadataType.Text, "pubDate", "contentUpdateDate", "enclosure", "commentFeedJson");
        registry.Register(MetadataType.Url, "imageUrl", "icon", "homepage", "feedgeneratorUri", "commentsUri", "commentFeedUri");
        registry.Register(MetadataType.Html5, "richContent");

        // aggregation, blogChannel (deprecated), creative commons
        registry.Register(MetadataType.Url, "agSource");
        registry.Register(MetadataType.Text, "agTimestamp");
        registry.Register(MetadataType.Html, "blogChannel", "license");

        // Dublin Core
        registry.Register(MetadataType.Html, "creator", "publisher", "type", "format", "identifier", "coverage");
        registry.Register(MetadataType.Url, "source");

        // slash
        registry.Register(MetadataType.Html, "slash", "slashSection", "slashDepartment");
        registry.Register(MetadataType.Text, "slashComments");

        // gravatar, real source (RSS 2.0 and news bins), trackback, via, georss
        registry.Register(MetadataType.Url, "gravatar", "realSourceUrl", "realSourceTitle", "related", "via");
        registry.Register(MetadataType.Text, "point");

        // Media RSS
        registry.Register(MetadataType.Html, "mediadescription");
        registry.Register(MetadataType.Url, "mediathumbnail");
        registry.Register(MetadataType.Text, "mediastarRatingcount", "mediastarRatingavg", "mediastarRatingmax", "mediaFavourites", "mediaviews");

        // source (blogroll)
        registry.Register(MetadataType.Url, "blogroll");
        registry.Register(MetadataType.Text, "blogrollData");
        return registry;
    }

    /// <summary>Registers (or re-types) a key.</summary>
    /// <param name="key">The metadata key.</param>
    /// <param name="type">Its type.</param>
    public void Register(string key, MetadataType type)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        _types[key] = type;
    }

    /// <summary>Whether <paramref name="key"/> has been registered.</summary>
    /// <param name="key">The metadata key.</param>
    /// <returns>True if registered.</returns>
    public bool IsRegistered(string key) => _types.ContainsKey(key);

    /// <summary>The type of <paramref name="key"/>; <see cref="MetadataType.Html"/> if unregistered.</summary>
    /// <param name="key">The metadata key.</param>
    /// <returns>The key's type.</returns>
    public MetadataType GetType(string key) => _types.TryGetValue(key, out MetadataType type) ? type : MetadataType.Html;

    private void Register(MetadataType type, params string[] keys)
    {
        foreach (string key in keys)
        {
            Register(key, type);
        }
    }
}
