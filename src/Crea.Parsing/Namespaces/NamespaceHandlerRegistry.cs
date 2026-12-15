using System.Collections.Frozen;
using System.Xml.Linq;

namespace Crea.Parsing.Namespaces;

/// <summary>
/// Finds the handler for an element's namespace: by namespace URI first, then by the prefix the
/// document uses, as liferea does (so a feed using a known prefix with an unusual URI still works).
/// Immutable and thread-safe.
/// </summary>
public sealed class NamespaceHandlerRegistry
{
    private readonly FrozenDictionary<string, INamespaceHandler> _byUri;
    private readonly FrozenDictionary<string, INamespaceHandler> _byPrefix;

    /// <summary>Creates a registry; later handlers win on duplicate URIs or prefixes.</summary>
    /// <param name="handlers">The handlers.</param>
    public NamespaceHandlerRegistry(IEnumerable<INamespaceHandler> handlers)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        Dictionary<string, INamespaceHandler> byUri = new(StringComparer.Ordinal);
        Dictionary<string, INamespaceHandler> byPrefix = new(StringComparer.Ordinal);
        foreach (INamespaceHandler handler in handlers)
        {
            foreach (string uri in handler.NamespaceUris)
            {
                byUri[uri] = handler;
            }

            foreach (string prefix in handler.Prefixes)
            {
                byPrefix[prefix] = handler;
            }
        }

        _byUri = byUri.ToFrozenDictionary(StringComparer.Ordinal);
        _byPrefix = byPrefix.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>The namespaces liferea supports in RSS: all of them.</summary>
    public static NamespaceHandlerRegistry Rss { get; } = new(
    [
        new DublinCoreHandler(), new SlashHandler(), new ContentHandler(), new SyndicationHandler(), new AdminHandler(),
        new CreativeCommonsHandler(), new WellFormedWebHandler(), new MediaRssHandler(), new ITunesHandler(),
        new TrackbackHandler(), new GeoRssHandler(), new SourceHandler(),
    ]);

    /// <summary>The namespaces liferea supports in Atom: all but iTunes.</summary>
    public static NamespaceHandlerRegistry Atom { get; } = new(
    [
        new DublinCoreHandler(), new SlashHandler(), new ContentHandler(), new SyndicationHandler(), new AdminHandler(),
        new CreativeCommonsHandler(), new WellFormedWebHandler(), new MediaRssHandler(), new TrackbackHandler(),
        new GeoRssHandler(), new SourceHandler(),
    ]);

    /// <summary>The handler for <paramref name="element"/>'s namespace.</summary>
    /// <param name="element">An element with a namespace.</param>
    /// <returns>The handler, or null if the namespace is not supported.</returns>
    public INamespaceHandler? Find(XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Name.Namespace == XNamespace.None)
        {
            return null;
        }

        if (_byUri.TryGetValue(element.Name.NamespaceName, out INamespaceHandler? handler))
        {
            return handler;
        }

        string? prefix = FeedXml.Prefix(element);
        return prefix is not null && _byPrefix.TryGetValue(prefix, out handler) ? handler : null;
    }
}
