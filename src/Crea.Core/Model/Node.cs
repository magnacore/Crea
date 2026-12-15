using System.Diagnostics.CodeAnalysis;
using Crea.Core.Text;

namespace Crea.Core.Model;

/// <summary>
/// A feed list node: a feed, folder, search folder, news bin, node source or the root (liferea's
/// Node). Nodes form a tree (Composite pattern); what a node can do comes from its
/// <see cref="Provider"/>. Create nodes through <see cref="NodeRegistry.Create"/> so ids stay unique.
/// Not thread-safe: the feed list owns the tree.
/// </summary>
public sealed class Node
{
    private readonly List<Node> _children = [];
    private string _title = string.Empty;

    /// <summary>Creates a node; only <see cref="NodeRegistry"/> does this.</summary>
    internal Node(string id, INodeProvider provider)
    {
        Id = id;
        Provider = provider;
    }

    /// <summary>The unique node id.</summary>
    public string Id { get; internal set; }

    /// <summary>The node kind.</summary>
    public INodeProvider Provider { get; private set; }

    /// <summary>What this node supports.</summary>
    public NodeCapabilities Capabilities => Provider.Capabilities;

    /// <summary>The label in the feed list; line breaks become spaces, surrounding whitespace is removed, null becomes empty.</summary>
    [AllowNull]
    public string Title
    {
        get => _title;
        set => _title = NormalizeTitle(value);
    }

    /// <summary>The parent node, or <see langword="null"/> for the root and detached nodes.</summary>
    public Node? Parent { get; private set; }

    /// <summary>The children, in feed list order.</summary>
    public IReadOnlyList<Node> Children => _children;

    /// <summary>The subscription of a feed or node source, if any.</summary>
    public Subscription? Subscription { get; private set; }

    /// <summary>Whether the node's source could be read at the last update (shown with an error icon otherwise).</summary>
    public bool IsAvailable { get; set; } = true;

    /// <summary>How many items the node shows as unread (its own, or its children's for folders); kept by the feed list.</summary>
    public int UnreadCount { get; set; }

    /// <summary>How many items the node holds (0 for folders); kept by the feed list.</summary>
    public int ItemCount { get; set; }

    /// <summary>Whether the node is expanded in the feed list (folders and sources).</summary>
    public bool IsExpanded { get; set; }

    /// <summary>The search folder's rules and options; set only for search folders.</summary>
    public SearchFolderDefinition? SearchFolder { get; set; }

    /// <summary>How far this node of an online account is in sync (only used inside node sources).</summary>
    public NodeSyncState SyncState { get; set; }

    /// <summary>The node source type id (e.g. "fl_ttrss"); set only for node sources.</summary>
    public string? SourceType { get; set; }

    /// <summary>The item list column this node sorts by.</summary>
    public NodeSortColumn SortColumn { get; private set; } = NodeSortColumn.Time;

    /// <summary>Whether sorting is reversed; true by default so the newest items come first.</summary>
    public bool SortReversed { get; private set; } = true;

    /// <summary>
    /// The base URL for relative links in this node's items: the subscription's homepage, else its
    /// source; never a command or local file.
    /// </summary>
    public string? BaseUrl
    {
        get
        {
            string? baseUrl = Subscription?.Homepage ?? Subscription?.Source;
            return baseUrl is not null && !baseUrl.StartsWith('|') && UriText.IsAbsoluteUrl(baseUrl) ? baseUrl : null;
        }
    }

    /// <summary>
    /// Inserts <paramref name="child"/> at <paramref name="position"/> (or at the end), detaching it
    /// from its previous parent first.
    /// </summary>
    /// <param name="child">The node to insert.</param>
    /// <param name="position">The index, or -1 to append.</param>
    /// <exception cref="InvalidOperationException">The child is this node or one of its ancestors.</exception>
    public void InsertChild(Node child, int position = -1)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (child == this || child.IsAncestorOf(this))
        {
            throw new InvalidOperationException($"Node {child.Id} cannot become a child of itself or its descendant {Id}.");
        }

        child.Parent?._children.Remove(child);
        int index = position < 0 || position > _children.Count ? _children.Count : position;
        _children.Insert(index, child);
        child.Parent = this;
    }

    /// <summary>Detaches <paramref name="child"/> from this node.</summary>
    /// <param name="child">The child to remove.</param>
    /// <returns>True if it was a child.</returns>
    public bool RemoveChild(Node child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (!_children.Remove(child))
        {
            return false;
        }

        child.Parent = null;
        return true;
    }

    /// <summary>Whether this node is a (strict) ancestor of <paramref name="node"/>.</summary>
    /// <param name="node">The possible descendant.</param>
    /// <returns>True if this node lies on <paramref name="node"/>'s parent chain.</returns>
    public bool IsAncestorOf(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (current == this)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The type name stored in the feed list and the database (liferea's node_provider_get_name):
    /// the provider id, except for feeds, which store their format ("rss", "atom", ...) or nothing
    /// before the first download.
    /// </summary>
    public string? TypeName => ReferenceEquals(Provider, NodeProviders.Feed) ? Subscription?.FeedFormat : Provider.Id;

    /// <summary>Sets the item list sort for this node.</summary>
    /// <param name="column">The sort column.</param>
    /// <param name="reversed">Whether to reverse the order.</param>
    /// <returns>True if anything changed.</returns>
    public bool SetSort(NodeSortColumn column, bool reversed)
    {
        if (SortColumn == column && SortReversed == reversed)
        {
            return false;
        }

        SortColumn = column;
        SortReversed = reversed;
        return true;
    }

    /// <summary>Attaches the node's subscription; a node has at most one, for its whole life.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <exception cref="InvalidOperationException">Either side is already attached.</exception>
    public void AttachSubscription(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (Subscription is not null || subscription.Node is not null)
        {
            throw new InvalidOperationException($"Node {Id} or the subscription is already attached.");
        }

        Subscription = subscription;
        subscription.Node = this;
    }

    /// <summary>
    /// Turns a node source root into a plain folder (liferea's node_source_convert_to_local): the
    /// source's subscription is detached and its type forgotten; id, title and children stay.
    /// </summary>
    /// <returns>The detached subscription, or null.</returns>
    /// <exception cref="InvalidOperationException">The node is not a node source.</exception>
    public Subscription? ConvertToFolder()
    {
        if (!ReferenceEquals(Provider, NodeProviders.Source))
        {
            throw new InvalidOperationException($"Node {Id} is not a node source.");
        }

        Subscription? detached = Subscription;
        if (detached is not null)
        {
            detached.Node = null;
            Subscription = null;
        }

        Provider = NodeProviders.Folder;
        SourceType = null;
        SyncState = NodeSyncState.InSync;
        return detached;
    }

    /// <inheritdoc />
    public override string ToString() => $"{Provider.Id} {Id} \"{Title}\"";

    /// <summary>Replaces CR and LF with spaces and trims, as liferea does for titles.</summary>
    /// <param name="title">The raw title, or null.</param>
    /// <returns>The normalized title; empty for null.</returns>
    internal static string NormalizeTitle(string? title) =>
        title is null ? string.Empty : title.Replace('\r', ' ').Replace('\n', ' ').Trim();
}
