using System.Xml.Linq;
using Crea.Core.Markup;
using Crea.Parsing.Formats;
using Crea.Parsing.Resources;

namespace Crea.Parsing;

/// <summary>
/// Parses downloaded feed data (liferea's feed_parse) without side effects, so many feeds can be
/// parsed in parallel. The steps, in liferea's order:
/// <list type="number">
/// <item>parse the data as strict XML and let the first XML format that recognises it parse it;
/// if it is not XML, let a text format (gopher) try;</item>
/// <item>if no format matched, look for a feed link in the page (auto-discovery, at most
/// <see cref="MaxAutoDiscoveryTries"/> redirects in a row) and report it for the caller to follow;</item>
/// <item>otherwise let an HTML format (ld+json events, HTML5 articles) read the page itself.</item>
/// </list>
/// liferea also ran the HTML formats after a successful feed parse or discovery; Crea does not
/// (see docs/divergences.md). Thread-safe.
/// </summary>
public sealed class FeedParser
{
    /// <summary>How many auto-discovery redirects may follow each other before giving up.</summary>
    public const int MaxAutoDiscoveryTries = 5;

    private readonly IReadOnlyList<IFeedFormat> _formats;
    private readonly TimeProvider _time;

    /// <summary>Creates a parser with liferea's formats and the system clock.</summary>
    public FeedParser()
        : this(DefaultFormats, TimeProvider.System)
    {
    }

    /// <summary>Creates a parser with the given formats (tried in order) and clock.</summary>
    /// <param name="formats">The formats.</param>
    /// <param name="time">The clock giving the default feed date.</param>
    public FeedParser(IEnumerable<IFeedFormat> formats, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(formats);
        ArgumentNullException.ThrowIfNull(time);
        _formats = [.. formats];
        _time = time;
    }

    /// <summary>liferea's formats in its order: RSS, Atom, ld+json, HTML5, gopher.</summary>
    public static IReadOnlyList<IFeedFormat> DefaultFormats { get; } =
        [new RssFormat(), new AtomFormat(), new LdJsonFormat(), new Html5Format(), new GopherFormat()];

    /// <summary>Finds a format by id (the feed type stored in the feed list).</summary>
    /// <param name="id">The format id.</param>
    /// <returns>The format, or null.</returns>
    public IFeedFormat? FindFormat(string? id) => _formats.FirstOrDefault(format => format.Id == id);

    /// <summary>Parses one downloaded document.</summary>
    /// <param name="request">The data and what is known about the subscription.</param>
    /// <returns>The outcome.</returns>
    public FeedParseResult Parse(FeedParseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        FeedParseContext context = new(request.Source, request.Metadata, _time.GetUtcNow());

        // 1. Strict XML.
        List<string> xmlErrors = [];
        XElement? xmlRoot = null;
        FeedParseError error = FeedParseError.None;
        if (request.Data.Length == 0)
        {
            context.AddError(ParsingText.Get("EmptyInput"));
            error = FeedParseError.Parse;
        }
        else
        {
            xmlRoot = XmlDocumentParser.Parse(request.Data, xmlErrors)?.Root;
            if (xmlRoot is null)
            {
                error = FeedParseError.Parse;
                foreach (string message in xmlErrors)
                {
                    context.AddError(message);
                }
            }
        }

        // 2. Feed formats: XML ones on XML, text ones on anything that is not XML.
        IFeedFormat? parsedBy = null;
        foreach (IFeedFormat format in _formats)
        {
            if (xmlRoot is not null && format.Kind == FeedFormatKind.Xml && format.CanParse(xmlRoot))
            {
                context.ResetForFormat();
                format.Parse(context, xmlRoot);
                parsedBy = format;
                break;
            }

            if (xmlRoot is null && format.Kind == FeedFormatKind.Text && format.CanParseText(request.Data, request.Source))
            {
                context.ResetForFormat();
                format.ParseText(context, request.Data);
                parsedBy = format;
                break;
            }
        }

        // 3. Auto-discovery on pages that are not feeds.
        int tries = request.AutoDiscoveryTries;
        string? discovered = null;
        if (parsedBy is null)
        {
            tries++;
            if (tries <= MaxAutoDiscoveryTries)
            {
                if (FeedDiscovery.FindBlogroll(request.Data, request.Source) is string blogroll)
                {
                    context.Metadata.Set("blogroll", blogroll);
                }

                // liferea follows the first link only, and not when it is the page itself (after a 404).
                string? first = FeedDiscovery.FindFeedLinks(request.Data, request.Source).FirstOrDefault();
                discovered = string.Equals(first, request.Source, StringComparison.Ordinal) ? null : first;
            }
        }

        // 4. The page itself as a feed, only when there is no feed and no feed link.
        if (parsedBy is null && discovered is null && request.Data.Length > 0)
        {
            XElement htmlRoot = HtmlDocumentParser.Parse(request.Data).Root!;
            foreach (IFeedFormat format in _formats.Where(static f => f.Kind == FeedFormatKind.Html))
            {
                if (format.CanParse(htmlRoot))
                {
                    context.ResetForFormat();
                    format.Parse(context, htmlRoot);
                    parsedBy = format;
                    break;
                }
            }
        }

        // 5. Error state.
        bool success = parsedBy is not null || discovered is not null;
        if (success)
        {
            error = FeedParseError.None;
            if (parsedBy is not null)
            {
                tries = 0;
            }
        }
        else if (LooksLikeHtml(request.Data))
        {
            error = FeedParseError.Discover;
        }

        return new FeedParseResult
        {
            Success = success,
            Format = parsedBy?.Id,
            IsValidXml = request.Data.Length > 0 && xmlErrors.Count == 0,
            Error = error,
            Errors = context.Errors,
            Title = context.Title,
            Items = context.Items,
            Metadata = context.Metadata,
            FeedTime = context.FeedTime,
            Ttl = context.Ttl,
            SynPeriod = context.SynPeriod,
            SynFrequency = context.SynFrequency,
            ForceHtml5Extract = context.ForceHtml5Extract,
            DiscoveredFeedUrl = discovered,
            AutoDiscoveryTries = tries,
        };
    }

    /// <summary>liferea's fuzzy HTML test for choosing the "discovery failed" error.</summary>
    private static bool LooksLikeHtml(string data) =>
        data.Contains("<html>", StringComparison.Ordinal) || data.Contains("<HTML>", StringComparison.Ordinal)
        || data.Contains("<html ", StringComparison.Ordinal) || data.Contains("<HTML ", StringComparison.Ordinal);
}
