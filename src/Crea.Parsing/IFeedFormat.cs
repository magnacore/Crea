using System.Xml.Linq;
using Crea.Core.Model;

namespace Crea.Parsing;

/// <summary>Which representation of the downloaded data a format reads.</summary>
public enum FeedFormatKind
{
    /// <summary>Well-formed XML (RSS, Atom).</summary>
    Xml,

    /// <summary>Raw text, tried only when the data is not XML (gopher).</summary>
    Text,

    /// <summary>Leniently parsed HTML, tried after feed auto-discovery (ld+json, HTML5 articles).</summary>
    Html,
}

/// <summary>
/// A feed format (liferea's feedHandler). <see cref="FeedParser"/> asks each format in order
/// whether it recognises the document and lets the first that does parse it. Implementations must
/// be stateless and thread-safe; plugins can add formats.
/// </summary>
public interface IFeedFormat
{
    /// <summary>The format id stored as the feed's type ("rss", "atom", ...).</summary>
    string Id { get; }

    /// <summary>Which representation of the data the format reads.</summary>
    FeedFormatKind Kind { get; }

    /// <summary>For XML and HTML formats: whether the document is in this format.</summary>
    /// <param name="root">The document's root element.</param>
    /// <returns>True if this format should parse the document.</returns>
    bool CanParse(XElement root) => false;

    /// <summary>For XML and HTML formats: parses the document into <paramref name="context"/>.</summary>
    /// <param name="context">Receives items, title and metadata.</param>
    /// <param name="root">The document's root element.</param>
    void Parse(FeedParseContext context, XElement root) => throw new NotSupportedException($"Format {Id} does not parse XML.");

    /// <summary>For text formats: whether the data is in this format.</summary>
    /// <param name="data">The downloaded text.</param>
    /// <param name="source">The subscription source.</param>
    /// <returns>True if this format should parse the data.</returns>
    bool CanParseText(string data, string? source) => false;

    /// <summary>For text formats: parses the data into <paramref name="context"/>.</summary>
    /// <param name="context">Receives items, title and metadata.</param>
    /// <param name="data">The downloaded text.</param>
    void ParseText(FeedParseContext context, string data) => throw new NotSupportedException($"Format {Id} does not parse text.");
}

/// <summary>
/// A handler for one XML namespace extension of RSS and Atom (liferea's NsHandler), such as Dublin
/// Core or Media RSS. Found by the element's namespace URI first, then by its prefix.
/// </summary>
public interface INamespaceHandler
{
    /// <summary>The usual prefixes, used when the namespace URI is not one of <see cref="NamespaceUris"/>.</summary>
    IReadOnlyList<string> Prefixes { get; }

    /// <summary>The namespace URIs this handler understands.</summary>
    IReadOnlyList<string> NamespaceUris { get; }

    /// <summary>Handles an element of this namespace at feed/channel level.</summary>
    /// <param name="context">The parse context.</param>
    /// <param name="element">The element.</param>
    void ParseChannelElement(FeedParseContext context, XElement element)
    {
    }

    /// <summary>Handles an element of this namespace inside an item or entry.</summary>
    /// <param name="context">The parse context.</param>
    /// <param name="item">The item being parsed.</param>
    /// <param name="element">The element.</param>
    void ParseItemElement(FeedParseContext context, Item item, XElement element)
    {
    }
}
