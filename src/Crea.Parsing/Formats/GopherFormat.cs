using Crea.Core.Model;

namespace Crea.Parsing.Formats;

/// <summary>
/// A gopher menu as a feed (liferea's gopher.c): each text document line (type 0) becomes an
/// item linking to it, at most 25. Item content is fetched later, so full-content extraction is
/// forced on. Used for any source containing "gopher://", including commands such as
/// "| curl gopher://...".
/// </summary>
public sealed class GopherFormat : IFeedFormat
{
    /// <summary>The most items taken from one menu (liferea's check let 26 through).</summary>
    public const int MaxItems = 25;

    private const string Scheme = "gopher://";

    /// <inheritdoc />
    public string Id => "gopher";

    /// <inheritdoc />
    public FeedFormatKind Kind => FeedFormatKind.Text;

    /// <inheritdoc />
    public bool CanParseText(string data, string? source) =>
        source is not null && source.Contains(Scheme, StringComparison.Ordinal);

    /// <inheritdoc />
    public void ParseText(FeedParseContext context, string data)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(data);
        string source = context.Source ?? string.Empty;
        int scheme = source.IndexOf(Scheme, StringComparison.Ordinal);

        context.FeedTime = context.Now;
        context.ForceHtml5Extract = true;
        context.Title = scheme >= 0 ? source[(scheme + Scheme.Length)..] : source;
        context.SetHomepage(context.Source);

        foreach (string rawLine in data.Split('\n'))
        {
            // Menu line: <type><title>\t<selector>\t<host>\t<port>
            string[] fields = rawLine.TrimEnd().Split('\t', 5);
            if (fields.Length < 4 || fields[0].Length == 0 || fields[0][0] != '0')
            {
                continue;
            }

            Item item = new()
            {
                Title = fields[0][1..],
                Link = $"gopher://{fields[2]}:{fields[3]}/0{fields[1]}",
            };
            item.SourceId = item.Link;
            item.SetDescription(string.Empty); // content is fetched by full-content extraction
            item.SetFallbackTime(context.FeedTime);
            context.AddItem(item);
            if (context.Items.Count >= MaxItems)
            {
                break;
            }
        }
    }
}
