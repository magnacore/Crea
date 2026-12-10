using System.Globalization;
using System.Xml.Linq;
using Crea.Core.Markup;
using Crea.Core.Model;

namespace Crea.Opml;

/// <summary>Whether an OPML file is Crea's own feed list or comes from elsewhere.</summary>
public enum OpmlTrust
{
    /// <summary>
    /// A file from the user or the web ("Import Feed List"). Node ids are not kept, commands are
    /// neutralised, and the file's title names the folder it is imported into.
    /// </summary>
    Untrusted,

    /// <summary>Crea's own feed list: ids, sorting, expansion, search folders and all settings are kept.</summary>
    Trusted,
}

/// <summary>What an OPML import produced.</summary>
public sealed class OpmlImportResult
{
    /// <summary>Whether the document was read; false for unreadable or non-OPML files.</summary>
    public required bool Success { get; init; }

    /// <summary>Why the import failed, or problems with single outlines.</summary>
    public required IReadOnlyList<string> Errors { get; init; }

    /// <summary>Every node created, parents before children.</summary>
    public required IReadOnlyList<Node> ImportedNodes { get; init; }

    /// <summary>Subscriptions new to Crea (no stored id): liferea updates these immediately.</summary>
    public required IReadOnlyList<Node> NodesToUpdate { get; init; }
}

/// <summary>
/// Reads OPML into feed list nodes (liferea's import_OPML_feedlist and the node providers' import
/// functions). Parsing is safe for untrusted files: no external entities, capped expansion, and a
/// subscription can never run a command from an untrusted file.
/// </summary>
/// <param name="registry">Creates the nodes and keeps their ids unique.</param>
public sealed class OpmlImporter(NodeRegistry registry)
{
    /// <summary>Prefix that disables a command coming from an untrusted file (liferea's wording, kept).</summary>
    public const string UnsafeCommandPrefix = "unsafe command: ";

    /// <summary>The feed format names liferea stores as an outline's type.</summary>
    private static readonly HashSet<string> FeedFormats = new(StringComparer.Ordinal) { "rss", "atom", "ldjson", "html5", "gopher" };

    private readonly NodeRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    /// <summary>Imports an OPML file below <paramref name="parent"/>.</summary>
    /// <param name="path">The file.</param>
    /// <param name="parent">The node to add the outlines to.</param>
    /// <param name="trust">Whether the file is Crea's own feed list.</param>
    /// <returns>What was imported.</returns>
    public OpmlImportResult ImportFile(string path, Node parent, OpmlTrust trust)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Import(stream, parent, trust);
    }

    /// <summary>Imports OPML below <paramref name="parent"/>.</summary>
    /// <param name="opml">The OPML bytes; not closed.</param>
    /// <param name="parent">The node to add the outlines to.</param>
    /// <param name="trust">Whether this is Crea's own feed list.</param>
    /// <returns>What was imported.</returns>
    public OpmlImportResult Import(Stream opml, Node parent, OpmlTrust trust)
    {
        ArgumentNullException.ThrowIfNull(opml);
        ArgumentNullException.ThrowIfNull(parent);
        List<string> errors = [];
        XElement? root = XmlDocumentParser.Parse(opml, errors)?.Root;
        if (root is null || root.Name.LocalName != "opml")
        {
            if (root is not null)
            {
                errors.Add("Not an OPML document: the root element is <" + root.Name.LocalName + ">.");
            }

            return new OpmlImportResult { Success = false, Errors = errors, ImportedNodes = [], NodesToUpdate = [] };
        }

        if (trust == OpmlTrust.Untrusted
            && root.Elements().FirstOrDefault(e => e.Name.LocalName == "head")?.Elements().FirstOrDefault(e => e.Name.LocalName == "title") is XElement title)
        {
            parent.Title = title.Value;
        }

        ImportState state = new(trust, errors);
        foreach (XElement body in root.Elements().Where(e => e.Name.LocalName == "body"))
        {
            ImportOutlines(body, parent, state);
        }

        return new OpmlImportResult { Success = true, Errors = errors, ImportedNodes = state.Imported, NodesToUpdate = state.ToUpdate };
    }

    private void ImportOutlines(XElement container, Node parent, ImportState state)
    {
        foreach (XElement outline in container.Elements().Where(e => e.Name.LocalName == "outline"))
        {
            ImportOutline(outline, parent, state);
        }
    }

    private void ImportOutline(XElement outline, Node parent, ImportState state)
    {
        string? url = FeedUrl(outline);
        string? type = Attribute(outline, "type");
        if (type is null)
        {
            // Untrusted outlines whose only clue is a command URL are dropped entirely.
            if (url is not null && state.Trust == OpmlTrust.Untrusted && url.StartsWith('|'))
            {
                state.Errors.Add("Skipped an outline with an unsafe command: " + url);
                return;
            }

            type = url is null ? "folder" : "feed";
        }

        (INodeProvider provider, string? format) = Kind(type, url);
        if (ReferenceEquals(provider, NodeProviders.Source) && Attribute(outline, "sourceType") is null)
        {
            state.Errors.Add("Skipped a node source without sourceType: " + Attribute(outline, "title"));
            return;
        }

        Node node = _registry.Create(provider);
        parent.InsertChild(node);
        state.Imported.Add(node);

        bool needsUpdate = true;
        if (state.Trust == OpmlTrust.Trusted && Attribute(outline, "id") is string id && _registry.TryChangeId(node, id))
        {
            needsUpdate = false; // a duplicated id keeps the fresh one and is treated as new
        }

        string? title = Attribute(outline, "title");
        node.Title = string.IsNullOrEmpty(title) ? Attribute(outline, "text") : title;
        if (Attribute(outline, "sortColumn") is string sort)
        {
            node.SetSort(SortColumn(sort), node.SortReversed);
        }

        if (Attribute(outline, "sortReversed") == "false")
        {
            node.SetSort(node.SortColumn, reversed: false);
        }

        node.IsExpanded = Attribute(outline, "expanded") == "true";

        if (ReferenceEquals(provider, NodeProviders.Folder))
        {
            ImportOutlines(outline, node, state);
        }

        if (ReferenceEquals(provider, NodeProviders.Feed))
        {
            Subscription subscription = ImportSubscription(outline, url, state.Trust);
            subscription.FeedFormat = format;
            node.AttachSubscription(subscription);
        }
        else if (ReferenceEquals(provider, NodeProviders.NewsBin))
        {
            Subscription subscription = ImportSubscription(outline, url, state.Trust);
            subscription.CacheLimit = CacheLimit.Unlimited;
            node.AttachSubscription(subscription);
        }
        else if (ReferenceEquals(provider, NodeProviders.Source))
        {
            node.SourceType = Attribute(outline, "sourceType");
            node.AttachSubscription(ImportSubscription(outline, url, state.Trust));
        }
        else if (ReferenceEquals(provider, NodeProviders.SearchFolder))
        {
            node.SearchFolder = ImportSearchFolder(outline);
            if (node.Title.Length == 0)
            {
                node.Title = SearchFolderDefinition.DefaultTitle(CultureInfo.CurrentUICulture);
            }
        }

        if (needsUpdate && node.Subscription is not null)
        {
            state.ToUpdate.Add(node);
        }
    }

    /// <summary>
    /// The node kind for an outline type. Unknown types (liferea had no provider for them) become a
    /// feed when the outline has a URL and a folder otherwise.
    /// </summary>
    private static (INodeProvider Provider, string? Format) Kind(string type, string? url) => type switch
    {
        "folder" or "root" => (NodeProviders.Folder, null),
        "vfolder" => (NodeProviders.SearchFolder, null),
        "newsbin" => (NodeProviders.NewsBin, null),
        "source" => (NodeProviders.Source, null),
        "feed" or "" => (NodeProviders.Feed, null),
        _ when FeedFormats.Contains(type) => (NodeProviders.Feed, type),
        _ => url is null ? (NodeProviders.Folder, null) : (NodeProviders.Feed, null),
    };

    private static NodeSortColumn SortColumn(string value) => value switch
    {
        "title" => NodeSortColumn.Title,
        "parent" => NodeSortColumn.Parent,
        "state" => NodeSortColumn.State,
        _ => NodeSortColumn.Time,
    };

    /// <summary>
    /// The subscription attributes (liferea's subscription_import). Commands from untrusted files
    /// are prefixed so they can never run.
    /// </summary>
    private static Subscription ImportSubscription(XElement outline, string? url, OpmlTrust trust)
    {
        Subscription subscription = new(null);
        if (url is not null)
        {
            subscription.SetSource(Neutralise(url, trust));
            if (Attribute(outline, "htmlUrl") is { Length: > 0 } homepage)
            {
                subscription.SetHomepage(homepage);
            }

            if (Attribute(outline, "filtercmd") is string filter)
            {
                subscription.FilterCommand = trust == OpmlTrust.Untrusted ? UnsafeCommandPrefix + filter : filter;
            }

            subscription.UpdateInterval = (int)ParseLong(Attribute(outline, "updateInterval"), UpdateInterval.UseDefault);
            subscription.UpdateOptions.DontUseProxy = Attribute(outline, "dontUseProxy") == "true";
        }

        string? cacheLimit = Attribute(outline, "cacheLimit");
        subscription.CacheLimit = cacheLimit == "unlimited" ? CacheLimit.Unlimited : (int)ParseLong(cacheLimit, CacheLimit.Default);
        subscription.AutoDownloadEnclosures = Attribute(outline, "encAutoDownload") == "true";
        subscription.IgnoreComments = Attribute(outline, "ignoreComments") == "true";
        subscription.MarkAsRead = Attribute(outline, "markAsRead") == "true";
        subscription.Html5Extract = Attribute(outline, "html5Extract") == "true";
        subscription.LoadItemLink = Attribute(outline, "loadItemLink") == "true";
        subscription.AlwaysShowInReducedMode = Attribute(outline, "alwaysShowInReducedMode") == "true";
        return subscription;
    }

    private static string Neutralise(string command, OpmlTrust trust) =>
        trust == OpmlTrust.Untrusted && command.StartsWith('|') ? UnsafeCommandPrefix + command : command;

    /// <summary>The search folder's options and rules; rules of unknown kinds or without a value are dropped.</summary>
    private static SearchFolderDefinition ImportSearchFolder(XElement outline)
    {
        SearchFolderDefinition definition = new()
        {
            AnyMatch = Attribute(outline, "matchType") != "all",
            UnreadOnly = Attribute(outline, "unreadOnly") == "true",
            TotalCount = Attribute(outline, "totalCount") == "true",
        };

        foreach (XElement rule in outline.Elements().Where(e => e.Name.LocalName == "outline" && Attribute(e, "type") == "rule"))
        {
            string? ruleId = Attribute(rule, "rule");
            string? value = Attribute(rule, "value");
            if (ruleId is not null && value is not null && RuleCatalog.Find(ruleId) is not null)
            {
                definition.Rules.Add(new SearchRule(ruleId, value, Attribute(rule, "additive") == "true"));
            }
        }

        return definition;
    }

    /// <summary>
    /// The outline's feed URL. liferea recognised AmphetaDesk's "xmlurl" and LiveJournal's "xmlURL"
    /// when guessing the type but then read only "xmlUrl", losing the URL; all three are read here.
    /// </summary>
    private static string? FeedUrl(XElement outline) =>
        Attribute(outline, "xmlUrl") ?? Attribute(outline, "xmlurl") ?? Attribute(outline, "xmlURL");

    /// <summary>An attribute by local name in any namespace (libxml2's xmlGetProp).</summary>
    private static string? Attribute(XElement element, string name) =>
        element.Attributes().FirstOrDefault(a => !a.IsNamespaceDeclaration && a.Name.LocalName == name)?.Value;

    /// <summary>C's sscanf("%ld"): a leading signed number, or <paramref name="fallback"/>.</summary>
    private static long ParseLong(string? value, long fallback)
    {
        if (value is null)
        {
            return fallback;
        }

        ReadOnlySpan<char> span = value.AsSpan().TrimStart();
        int length = span.Length > 0 && span[0] is '+' or '-' ? 1 : 0;
        while (length < span.Length && char.IsAsciiDigit(span[length]) && length < 19)
        {
            length++;
        }

        return long.TryParse(span[..length], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number) ? number : fallback;
    }

    /// <summary>Accumulates the outcome of one import.</summary>
    private sealed record ImportState(OpmlTrust Trust, List<string> Errors)
    {
        public List<Node> Imported { get; } = [];

        public List<Node> ToUpdate { get; } = [];
    }
}
