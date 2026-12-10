using Crea.Core.Model;

namespace Crea.Parsing;

/// <summary>
/// What a feed format and its namespace handlers build while parsing one document: the items,
/// the feed title and metadata, and update hints. Formats and namespace handlers write here
/// instead of to the subscription, so parsing has no side effects and can run in parallel.
/// </summary>
public sealed class FeedParseContext
{
    private readonly MetadataList _originalMetadata;
    private readonly List<Item> _items = [];
    private readonly List<string> _errors = [];

    /// <summary>Creates a context for one parse.</summary>
    /// <param name="source">The subscription source (URL, file or command).</param>
    /// <param name="metadata">The feed's metadata before parsing; copied, never changed.</param>
    /// <param name="now">The current time, the default feed date.</param>
    internal FeedParseContext(string? source, MetadataList metadata, DateTimeOffset now)
    {
        Source = source;
        _originalMetadata = metadata.Copy();
        Metadata = _originalMetadata.Copy();
        Now = now;
        FeedTime = now;
    }

    /// <summary>The subscription source the data came from.</summary>
    public string? Source { get; }

    /// <summary>The time the parse started.</summary>
    public DateTimeOffset Now { get; }

    /// <summary>The feed metadata being built (homepage, description, image, ...).</summary>
    public MetadataList Metadata { get; private set; }

    /// <summary>The feed's homepage so far.</summary>
    public string? Homepage => Metadata.Get("homepage");

    /// <summary>The feed title, if the feed declares one.</summary>
    public string? Title { get; set; }

    /// <summary>The feed's date: given to items without one. Defaults to <see cref="Now"/>.</summary>
    public DateTimeOffset FeedTime { get; set; }

    /// <summary>The RSS ttl in minutes, if given.</summary>
    public int? Ttl { get; set; }

    /// <summary>The syn:updatePeriod in minutes, if given.</summary>
    public int? SynPeriod { get; set; }

    /// <summary>The syn:updateFrequency, if given.</summary>
    public int? SynFrequency { get; set; }

    /// <summary>Whether the subscription must extract full content (gopher items carry none).</summary>
    public bool ForceHtml5Extract { get; set; }

    /// <summary>The parsed items, in the order added.</summary>
    public IReadOnlyList<Item> Items => _items;

    /// <summary>Problems found while parsing, for the feed's error display.</summary>
    public IReadOnlyList<string> Errors => _errors;

    /// <summary>Adds a parsed item.</summary>
    /// <param name="item">The item.</param>
    public void AddItem(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
    }

    /// <summary>Replaces the items (formats that order items after parsing).</summary>
    /// <param name="items">The items in their final order.</param>
    public void ReplaceItems(IEnumerable<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        List<Item> replacement = [.. items];
        _items.Clear();
        _items.AddRange(replacement);
    }

    /// <summary>Records a parse problem.</summary>
    /// <param name="message">The message.</param>
    public void AddError(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        _errors.Add(message);
    }

    /// <summary>Sets the homepage; a relative URL is resolved against <see cref="Source"/>. Null is ignored.</summary>
    /// <param name="homepage">The homepage.</param>
    public void SetHomepage(string? homepage)
    {
        if (homepage is not null)
        {
            Metadata.Set("homepage", Subscription.ResolveHomepage(homepage, Source));
        }
    }

    /// <summary>
    /// Discards what an earlier format attempt built (liferea's feed_parser_ctxt_cleanup): the
    /// metadata goes back to the subscription's original.
    /// </summary>
    internal void ResetForFormat()
    {
        Metadata = _originalMetadata.Copy();
        _items.Clear();
    }
}
