using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Crea.Core.Markup;
using Crea.Core.Text;

namespace Crea.Core.Model;

/// <summary>
/// A feed entry (liferea's LifereaItem). The setters carry liferea's rules: titles lose line
/// breaks, links must be web, gopher or root-relative, and a description is only ever replaced by a
/// longer one (so <c>content:encoded</c> wins over a short <c>description</c>). Not thread-safe.
/// </summary>
public sealed partial class Item
{
    private const int TeaserLength = 200;
    private string _title = string.Empty;
    private string? _link;

    /// <summary>The database id; 0 until stored.</summary>
    public long Id { get; set; }

    /// <summary>The title; line breaks become spaces, whitespace is trimmed, null becomes empty.</summary>
    [AllowNull]
    public string Title
    {
        get => _title;
        set => _title = Node.NormalizeTitle(value);
    }

    /// <summary>
    /// The link to the item online, trimmed. Only <c>http://</c>, <c>https://</c>, <c>gopher://</c>
    /// and root-relative (<c>/...</c>) links are kept; anything else is dropped. liferea checked
    /// before trimming and so dropped links of pretty-printed feeds (see docs/divergences.md).
    /// </summary>
    public string? Link
    {
        get => _link;
        set
        {
            string? trimmed = value?.Trim();
            _link = trimmed is not null && IsAcceptedLink(trimmed) ? trimmed : null;
        }
    }

    /// <summary>The feed's id for the item (RSS guid, Atom id).</summary>
    public string? SourceId { get; set; }

    /// <summary>Whether <see cref="SourceId"/> is a real GUID usable for duplicate detection.</summary>
    public bool HasValidGuid { get; set; }

    /// <summary>The content as an XHTML string.</summary>
    public string? Description { get; private set; }

    /// <summary>The item's date.</summary>
    public DateTimeOffset? Time { get; private set; }

    /// <summary>Whether <see cref="Time"/> came from the feed rather than the download time.</summary>
    public bool HasValidTime { get; private set; }

    /// <summary>Whether the item has been read.</summary>
    public bool IsRead { get; set; }

    /// <summary>Whether the item is flagged.</summary>
    public bool IsFlagged { get; set; }

    /// <summary>Whether the item has at least one enclosure (stored in its metadata).</summary>
    public bool HasEnclosure => Metadata.GetValues("enclosure").Count > 0;

    /// <summary>The id of the feed list node that holds the item.</summary>
    public string? NodeId { get; set; }

    /// <summary>The id of the feed the item came from (differs from <see cref="NodeId"/> in news bins).</summary>
    public string? ParentNodeId { get; set; }

    /// <summary>The id of the item this one was copied from, or its own id.</summary>
    public long SourceNr { get; set; }

    /// <summary>The item's metadata (author, categories, enclosures, media...).</summary>
    public MetadataList Metadata { get; private init; } = new();

    /// <summary>The author, from metadata.</summary>
    public string? Author => Metadata.Get("author");

    /// <summary>The enclosures stored in metadata; malformed entries are skipped.</summary>
    public IReadOnlyList<Enclosure> Enclosures =>
        [.. Metadata.GetValues("enclosure").Select(Enclosure.Parse).OfType<Enclosure>()];

    /// <summary>
    /// Up to 200 characters of plain text from the description, cut at a word boundary, with
    /// runs of whitespace collapsed, escaped for markup (shown in the wide item list).
    /// </summary>
    public string Teaser
    {
        get
        {
            string text = WhitespaceRun().Replace(Xhtml.Unxmlize(Description ?? string.Empty), " ");
            if (text.Length > TeaserLength)
            {
                text = text[..TeaserLength];
                int lastSpace = text.LastIndexOf(' ');
                if (lastSpace >= 0)
                {
                    text = text[..lastSpace];
                }
            }

            return Xhtml.Escape(text).Trim();
        }
    }

    /// <summary>Sets the description unless the current one is at least as long. Null is ignored.</summary>
    /// <param name="description">The XHTML description.</param>
    public void SetDescription(string? description)
    {
        if (description is not null && (Description is null || description.Length > Description.Length))
        {
            Description = description;
        }
    }

    /// <summary>Sets the date; a date after the Unix epoch marks the time as valid (it never becomes invalid again).</summary>
    /// <param name="time">The date.</param>
    public void SetTime(DateTimeOffset time)
    {
        Time = time;
        if (time > DateTimeOffset.UnixEpoch)
        {
            HasValidTime = true;
        }
    }

    /// <summary>
    /// Gives an item without a date the feed's date, without marking it valid (liferea assigns
    /// the field directly for this). Does nothing if the item already has a date.
    /// </summary>
    /// <param name="time">The fallback date, usually the feed's date or the download time.</param>
    public void SetFallbackTime(DateTimeOffset time) => Time ??= time;

    /// <summary>
    /// Takes the content of a newer version of this item (liferea's merge update): title,
    /// description (even when shorter or missing), date when the newer one has a valid date, and
    /// metadata. Ids, node and state stay.
    /// </summary>
    /// <param name="newer">The newer version.</param>
    public void ReplaceContent(Item newer)
    {
        ArgumentNullException.ThrowIfNull(newer);
        Title = newer.Title;
        Description = newer.Description;
        if (newer.HasValidTime && newer.Time is DateTimeOffset time)
        {
            SetTime(time);
        }

        Metadata.ReplaceAll(newer.Metadata);
    }

    /// <summary>Adds an enclosure to the metadata.</summary>
    /// <param name="enclosure">The enclosure.</param>
    public void AddEnclosure(Enclosure enclosure)
    {
        ArgumentNullException.ThrowIfNull(enclosure);
        Metadata.Append("enclosure", enclosure.Serialize());
    }

    /// <summary>The item link made absolute against the feed's base URL.</summary>
    /// <param name="baseUrl">The feed's base URL (<see cref="Node.BaseUrl"/>), or null.</param>
    /// <returns>The absolute link, the escaped relative link when there is no base, or null without a link.</returns>
    public string? MakeLink(string? baseUrl)
    {
        if (Link is null)
        {
            return null;
        }

        return UriText.IsAbsoluteUrl(Link) ? Link : UriText.BuildUrl(Link, baseUrl);
    }

    /// <summary>
    /// Copies the item for another node (news bins): content, state and metadata are copied, the
    /// copy is unowned and unsaved, and <see cref="SourceNr"/> points at the original.
    /// </summary>
    /// <returns>The copy.</returns>
    public Item Copy()
    {
        Item copy = new()
        {
            Title = Title,
            Link = Link,
            SourceId = SourceId,
            HasValidGuid = HasValidGuid,
            IsRead = IsRead,
            IsFlagged = IsFlagged,
            Description = Description,
            Time = Time,
            HasValidTime = HasValidTime,
            SourceNr = Id,
            Metadata = Metadata.Copy(),
        };
        return copy;
    }

    private static bool IsAcceptedLink(string link) =>
        link.StartsWith('/')
        || link.StartsWith("http://", StringComparison.Ordinal)
        || link.StartsWith("https://", StringComparison.Ordinal)
        || link.StartsWith("gopher://", StringComparison.Ordinal);

    [GeneratedRegex(@"(\n+|\s\s+)", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRun();
}
