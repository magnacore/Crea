using System.Xml.Linq;
using Crea.Core.Markup;
using Crea.Core.Model;
using Crea.Net;
using Crea.Parsing;
using Crea.Services.Sources;
using Crea.Sources.Resources;

namespace Crea.Sources.Opml;

/// <summary>
/// "Planet, BlogRoll, OPML" (liferea's fl_opml): a read-only feed list mirrored from an OPML
/// document, a local file or a web address the user gives. Neither logs in nor syncs anything back.
/// </summary>
public sealed class OpmlSourceType : NodeSourceType
{
    /// <summary>liferea's type id.</summary>
    public const string TypeId = "fl_opml";

    /// <summary>How often the document is fetched again, in minutes: once a day (liferea's 86400 meant 60 days, the constant being taken for seconds).</summary>
    public const int UpdateIntervalMinutes = 24 * 60;

    /// <inheritdoc />
    public override string Id => TypeId;

    /// <inheritdoc />
    public override string Name => SourcesText.Get("OpmlSourceName");

    /// <inheritdoc />
    public override NodeSourceCapabilities Capabilities => NodeSourceCapabilities.DynamicCreation;

    /// <inheritdoc />
    public override NodeSourceSetup Setup => NodeSourceSetup.Location;

    /// <summary>The title of a new OPML source until the document names itself (liferea's OPML_SOURCE_DEFAULT_TITLE).</summary>
    public static string DefaultTitle => SourcesText.Get("OpmlSourceDefaultTitle");

    /// <inheritdoc />
    public override NodeSource Create(Node root, NodeSources sources) => new OpmlSource(this, root, sources);
}

/// <summary>
/// One OPML source (liferea's opml_source.c). Each download of the document is mirrored into the
/// tree below the root: feeds are matched by address (also the address the document gave before a
/// permanent redirect), folders by title within their parent; what the document no longer lists is
/// removed, what it newly lists is added and fetched, and a feed the document moved to another
/// folder moves too. liferea matched with XPath built from the titles and addresses (a quote broke
/// it), ignored moves, re-created redirected feeds on every update and dropped folders it could not
/// place.
/// </summary>
public sealed class OpmlSource : NodeSource, ISubscriptionType
{
    /// <summary>Creates the instance.</summary>
    /// <param name="type">The type.</param>
    /// <param name="root">The root.</param>
    /// <param name="sources">The node source manager.</param>
    public OpmlSource(NodeSourceType type, Node root, NodeSources sources)
        : base(type, root, sources)
    {
    }

    /// <inheritdoc />
    public override ISubscriptionType? SourceSubscriptionType => this;

    /// <inheritdoc />
    public UpdateRequest? Prepare(Subscription subscription, UpdateRequest request) => request;

    /// <summary>Mirrors a download of the document into the tree (liferea's opml_subscription_process_update_result), then updates the feeds that are due.</summary>
    /// <param name="subscription">The root's subscription.</param>
    /// <param name="result">The download.</param>
    /// <param name="flags">The update flags.</param>
    /// <returns>Null: the document holds no items.</returns>
    public FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(result);
        Root.IsAvailable = false;
        HashSet<Node> created = [];
        List<string> errors = [];
        XDocument? document = XmlDocumentParser.Parse(FeedText.Decode(result.Data ?? []), errors);
        XElement? body = document?.Root?.Elements().FirstOrDefault(static element => element.Name.LocalName == "body");
        if (document?.Root?.Name.LocalName != "opml" || body is null)
        {
            subscription.Error = FetchError.Parse;
            subscription.ParseErrors = [SourcesText.Get("OpmlUnreadable", string.Join("; ", errors))];
        }
        else
        {
            subscription.ParseErrors = [];
            TakeTitle(document.Root);
            Mirror(body, created);
            ExportTree();
            Root.IsAvailable = true;
        }

        // New feeds are being fetched already; liferea asked for them twice.
        foreach (Node node in Descendants(Root).Where(node => node.Subscription is not null && !created.Contains(node)).ToList())
        {
            UpdateNode(node, UpdateFlags.None);
        }

        return null;
    }

    /// <summary>Called at creation and every start (liferea's opml_source_new): the document is fetched once a day.</summary>
    protected override void Initialize()
    {
        if (Subscription is Subscription subscription)
        {
            subscription.UpdateInterval = OpmlSourceType.UpdateIntervalMinutes;
        }
    }

    /// <summary>
    /// The automatic update pass: the document when due, and each feed when its own interval is
    /// due. liferea stopped at the root, so the feeds were fetched only after a new download of the
    /// document (every 60 days, given its interval bug).
    /// </summary>
    protected override void AutoUpdate()
    {
        base.AutoUpdate();
        AutoUpdateTree();
    }

    private void TakeTitle(XElement opml)
    {
        // The default title in any language: liferea compared with the current translation only.
        if (Root.Title != OpmlSourceType.DefaultTitle && Root.Title != SourcesText.Invariant("OpmlSourceDefaultTitle"))
        {
            return;
        }

        string? title = opml.Elements().FirstOrDefault(static element => element.Name.LocalName == "head")?
            .Elements().FirstOrDefault(static element => element.Name.LocalName == "title")?.Value.Trim();
        if (!string.IsNullOrEmpty(title))
        {
            Root.Title = title;
            Sources.FeedList.NodeWasUpdated(Root);
        }
    }

    private void Mirror(XElement body, HashSet<Node> created)
    {
        Dictionary<string, Node> feeds = new(StringComparer.Ordinal);
        foreach (Node node in Descendants(Root).Where(static node => node.Subscription is not null))
        {
            foreach (string? address in (string?[])[node.Subscription!.Source, node.Subscription.OriginalSource])
            {
                if (address is not null)
                {
                    feeds.TryAdd(address, node);
                }
            }
        }

        HashSet<Node> listed = [Root];
        MirrorOutlines(body, Root, feeds, listed, created);
        foreach (Node gone in Descendants(Root).Where(node => !listed.Contains(node)).ToList())
        {
            // A folder that is gone takes its remaining (also gone) children with it.
            if (gone.Parent is not null)
            {
                Sources.FeedList.Remove(gone);
            }
        }
    }

    private void MirrorOutlines(XElement container, Node parent, Dictionary<string, Node> feeds, HashSet<Node> listed, HashSet<Node> created)
    {
        foreach (XElement outline in container.Elements().Where(static element => element.Name.LocalName == "outline"))
        {
            string? url = Attribute(outline, "xmlUrl");
            string? title = Attribute(outline, "title") ?? Attribute(outline, "description") ?? Attribute(outline, "text");
            if (url is not null)
            {
                MirrorFeed(url, title, parent, feeds, listed, created);
            }
            else if (title is not null)
            {
                MirrorOutlines(outline, Folder(title, parent, listed), feeds, listed, created);
            }
            else
            {
                // Neither title nor address: liferea dropped the outline and everything in it.
                MirrorOutlines(outline, parent, feeds, listed, created);
            }
        }
    }

    private void MirrorFeed(string url, string? title, Node parent, Dictionary<string, Node> feeds, HashSet<Node> listed, HashSet<Node> created)
    {
        if (url.StartsWith('|'))
        {
            Root.Subscription!.ParseErrors = [.. Root.Subscription.ParseErrors, SourcesText.Get("OpmlCommandSkipped", url)];
            return;
        }

        if (feeds.TryGetValue(url, out Node? feed) || feeds.TryGetValue(new Subscription(url).Source ?? url, out feed))
        {
            if (listed.Add(feed) && feed.Parent != parent)
            {
                MoveToFolder(feed, parent);
            }

            feed.SyncState = NodeSyncState.InSync;
            return;
        }

        Node node = Sources.FeedList.Registry.Create(NodeProviders.Feed);
        node.Title = title ?? url;
        Subscription subscription = new(url);
        node.AttachSubscription(subscription);
        Sources.FeedList.AddNode(node, parent);
        listed.Add(node);
        created.Add(node);
        feeds[url] = node;
        Update(subscription, UpdateFlags.ResetTitle | UpdateFlags.PriorityHigh);
    }

    private Node Folder(string title, Node parent, HashSet<Node> listed)
    {
        Node? folder = parent.Children.FirstOrDefault(child => ReferenceEquals(child.Provider, NodeProviders.Folder) && child.Title == title && !listed.Contains(child));
        if (folder is null)
        {
            folder = Sources.FeedList.Registry.Create(NodeProviders.Folder);
            folder.Title = title;
            Sources.FeedList.AddNode(folder, parent);
        }

        folder.SyncState = NodeSyncState.InSync;
        listed.Add(folder);
        return folder;
    }

    private static string? Attribute(XElement outline, string name)
    {
        string? value = outline.Attribute(name)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (Node child in node.Children)
        {
            yield return child;
            foreach (Node descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
