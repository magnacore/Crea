using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Core.Model;
using Crea.Net.Favicons;
using Crea.Services;
using Crea.Services.Sources;

namespace Crea.Presentation;

/// <summary>Where a dragged node is dropped relative to the target.</summary>
public enum DropPosition
{
    /// <summary>Before the target, in its parent.</summary>
    Before,

    /// <summary>Into the target (a folder), at the end.</summary>
    Into,

    /// <summary>After the target, in its parent.</summary>
    After,
}

/// <summary>What the feed list's context menu offers for a node (liferea's capability-driven menu).</summary>
/// <param name="Update">"Update" (feeds) or "Update Folder" (folders).</param>
/// <param name="UpdateIsFolder">Whether the update entry reads "Update Folder".</param>
/// <param name="NewSubscription">"New Subscription..." in the "New" submenu.</param>
/// <param name="NewFolder">"New Folder..." in the "New" submenu.</param>
/// <param name="NewLocal">"New Search Folder...", "New Source..." and "New News Bin..." in the "New" submenu (the local feed list only).</param>
/// <param name="SortFeeds">"Sort Feeds" (a folder of the local feed list with children).</param>
/// <param name="MarkAllRead">"Mark All As Read".</param>
/// <param name="ExportItems">"Export Items To File".</param>
/// <param name="Rebuild">"Rebuild" (search folders).</param>
/// <param name="Delete">"Delete".</param>
/// <param name="Properties">"Properties".</param>
/// <param name="ConvertToLocal">"Convert To Local Subscriptions..." (node sources that allow it).</param>
public sealed record FeedListMenu(bool Update, bool UpdateIsFolder, bool NewSubscription, bool NewFolder, bool NewLocal, bool SortFeeds, bool MarkAllRead, bool ExportItems, bool Rebuild, bool Delete, bool Properties, bool ConvertToLocal)
{
    /// <summary>Whether the "New" submenu has any entry.</summary>
    public bool New => NewSubscription || NewFolder || NewLocal;
}

/// <summary>One row of the feed list (liferea's feed list rows): icon, title, count badge.</summary>
public sealed partial class FeedNodeViewModel : ObservableObject
{
    private readonly FeedListViewModel _owner;

    internal FeedNodeViewModel(Node node, FeedListViewModel owner)
    {
        Node = node;
        _owner = owner;
        Refresh();
    }

    /// <summary>The node.</summary>
    public Node Node { get; }

    /// <summary>The child rows.</summary>
    public ObservableCollection<FeedNodeViewModel> Children { get; } = [];

    /// <summary>The title.</summary>
    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>The count badge text, or empty for none.</summary>
    [ObservableProperty]
    private string _badge = string.Empty;

    /// <summary>The node's favicon file, or null for the type's icon.</summary>
    [ObservableProperty]
    private string? _iconPath;

    /// <summary>Whether the node could not be fetched (shown with the error icon).</summary>
    [ObservableProperty]
    private bool _isUnavailable;

    /// <summary>Whether the search folder is being rebuilt (shown in italics).</summary>
    [ObservableProperty]
    private bool _isRebuilding;

    /// <summary>Whether the row's children are shown.</summary>
    public bool IsExpanded
    {
        get => Node.IsExpanded;
        set
        {
            if (Node.IsExpanded != value)
            {
                Node.IsExpanded = value;
                OnPropertyChanged();
                _owner.ExpansionChanged(this);
            }
        }
    }

    /// <summary>Whether the row is a folder (shows children and takes drops).</summary>
    public bool IsFolder => FeedList.IsFolderLike(Node);

    /// <summary>The kind of icon when there is no favicon: "folder", "vfolder", "newsbin" or "feed".</summary>
    public string Kind => Node.Provider.Id;

    /// <summary>Reads the node's display state again.</summary>
    public void Refresh()
    {
        Title = Node.Title;
        Badge = BadgeFor(Node);
        string? icon = _owner.IconOf(Node);
        if (icon == IconPath)
        {
            // The same file may hold a new icon (FaviconUpdater.IconChanged): views load it again.
            OnPropertyChanged(nameof(IconPath));
        }

        IconPath = icon;
        IsUnavailable = !Node.IsAvailable;
        IsRebuilding = _owner.IsRebuilding(Node);
    }

    /// <summary>
    /// The badge (liferea's feed_list_view count label): a search folder set to "total count" shows
    /// its item count; otherwise the unread count, else the item count, as the node's capabilities
    /// allow; nothing when the count is 0.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The badge text.</returns>
    public static string BadgeFor(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.SearchFolder?.TotalCount == true)
        {
            return node.ItemCount.ToString(System.Globalization.CultureInfo.CurrentCulture);
        }

        if (node.Capabilities.HasFlag(NodeCapabilities.ShowUnreadCount) && node.UnreadCount > 0)
        {
            return node.UnreadCount.ToString(System.Globalization.CultureInfo.CurrentCulture);
        }

        if (node.Capabilities.HasFlag(NodeCapabilities.ShowItemCount) && node.ItemCount > 0)
        {
            return node.ItemCount.ToString(System.Globalization.CultureInfo.CurrentCulture);
        }

        return string.Empty;
    }
}

/// <summary>
/// The feed list pane (liferea's feed_list_view.c): a tree of rows that follows the feed list,
/// selection both ways, the context menu's entries, drag and drop rules, and moving the cursor
/// with u and d. Model thread.
/// </summary>
public sealed partial class FeedListViewModel : ObservableObject
{
    private readonly FeedList _feedList;
    private readonly FaviconStore _favicons;
    private readonly SearchFolders _searchFolders;
    private readonly NodeSources _sources;
    private readonly Dictionary<string, FeedNodeViewModel> _rows = new(StringComparer.Ordinal);
    private bool _syncing;

    /// <summary>Creates the pane model.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="favicons">The favicon cache.</param>
    /// <param name="searchFolders">Search folders (rebuild state).</param>
    /// <param name="sources">The node sources: what may change where.</param>
    public FeedListViewModel(FeedList feedList, FaviconStore favicons, SearchFolders searchFolders, NodeSources sources)
    {
        _sources = sources ?? throw new ArgumentNullException(nameof(sources));
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _favicons = favicons ?? throw new ArgumentNullException(nameof(favicons));
        _searchFolders = searchFolders ?? throw new ArgumentNullException(nameof(searchFolders));
        foreach (Node node in feedList.Root.Children)
        {
            Roots.Add(Build(node));
        }

        feedList.NodeUpdated += (_, node) => Row(node)?.Refresh();
        feedList.NodeAdded += (_, node) => Insert(node);
        feedList.NodeRemoved += (_, node) => Remove(node);
        feedList.NodeMoved += (_, node) =>
        {
            Remove(node);
            Insert(node);
        };
        feedList.NodeSelected += (_, node) =>
        {
            _syncing = true;
            Selected = node is null ? null : Row(node);
            _syncing = false;
        };
    }

    /// <summary>Raised when a node's expansion changed (the feed list file keeps it).</summary>
    public event EventHandler<Node>? ExpansionToggled;

    /// <summary>The top-level rows.</summary>
    public ObservableCollection<FeedNodeViewModel> Roots { get; } = [];

    /// <summary>The selected row; setting it selects the node in the feed list.</summary>
    [ObservableProperty]
    private FeedNodeViewModel? _selected;

    /// <summary>The row of a node.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The row, or null.</returns>
    public FeedNodeViewModel? Row(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return _rows.GetValueOrDefault(node.Id);
    }

    /// <summary>
    /// What the context menu offers for a node (liferea's feed list popup and node_actions_refresh):
    /// the node's capabilities, then what its list allows. A node source root is changed through
    /// the list around it, so an OPML source can be deleted and renamed (liferea's actions refused).
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The entries.</returns>
    public FeedListMenu MenuFor(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        NodeCapabilities capabilities = node.Capabilities;
        bool folder = FeedList.IsFolderLike(node);
        bool writable = _sources.AllowsModify(node);
        bool children = folder && capabilities.HasFlag(NodeCapabilities.AddChildren);
        return new FeedListMenu(
            Update: capabilities.HasFlag(NodeCapabilities.Update) || capabilities.HasFlag(NodeCapabilities.UpdateChildren),
            UpdateIsFolder: folder,
            NewSubscription: children && _sources.CanAddFeed(node),
            NewFolder: children && _sources.CanAddFolder(node),
            NewLocal: children && _sources.CanAddLocalNodes(node),
            SortFeeds: folder && writable && _sources.CanAddLocalNodes(node) && node.Children.Count > 0,
            MarkAllRead: true,
            ExportItems: capabilities.HasFlag(NodeCapabilities.ExportItems),
            Rebuild: node.SearchFolder is not null,
            Delete: writable,
            Properties: writable,
            ConvertToLocal: _sources.CanConvertToLocal(node));
    }

    /// <summary>
    /// Where a drop lands, as the tree shows it: before or after the row in its parent; into a
    /// folder at its end (liferea appended); after an open folder with children, as its first child,
    /// since the line under its row is drawn above that child; below every row (no target), at the
    /// end of the top level.
    /// </summary>
    /// <param name="target">The row it is over, or null for the empty area below the rows.</param>
    /// <param name="position">Before, into or after the target.</param>
    /// <returns>The new parent and the insert position (-1 for the end).</returns>
    public (Node Parent, int Index) DropDestination(Node? target, DropPosition position)
    {
        if (target is null)
        {
            return (_feedList.Root, -1);
        }

        if (position == DropPosition.Into)
        {
            return (target, -1);
        }

        if (position == DropPosition.After && FeedList.IsFolderLike(target) && target.IsExpanded && target.Children.Count > 0)
        {
            return (target, 0);
        }

        Node parent = target.Parent ?? _feedList.Root;
        int index = IndexOf(parent, target);
        return (parent, position == DropPosition.Before ? index : index + 1);
    }

    /// <summary>
    /// Whether a node may be dropped there (liferea's ui_dnd rules): never onto itself or into its
    /// own subtree, "into" only for folders, and only where its list allows it (<see cref="NodeSources.CanDrop"/>).
    /// </summary>
    /// <param name="dragged">The dragged node.</param>
    /// <param name="target">The row it is over, or null for the empty area below the rows.</param>
    /// <param name="position">Before, into or after the target.</param>
    /// <returns>Whether the drop is allowed.</returns>
    public bool CanDrop(Node dragged, Node? target, DropPosition position)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        if (dragged == target || (target is not null && dragged.IsAncestorOf(target)) || (position == DropPosition.Into && target is not null && !FeedList.IsFolderLike(target)))
        {
            return false;
        }

        return _sources.CanDrop(dragged, DropDestination(target, position).Parent);
    }

    /// <summary>Drops a node (liferea's feedlist_node_was_moved).</summary>
    /// <param name="dragged">The dragged node.</param>
    /// <param name="target">The row it was dropped on, or null for the empty area below the rows.</param>
    /// <param name="position">Before, into or after the target.</param>
    /// <returns>Whether it moved.</returns>
    public bool Drop(Node dragged, Node? target, DropPosition position)
    {
        if (!CanDrop(dragged, target, position))
        {
            return false;
        }

        (Node parent, int index) = DropDestination(target, position);
        _sources.Move(dragged, parent, index);
        return true;
    }

    /// <summary>
    /// Moves the selection to the previous or next visible row (liferea's feed_list_view_move_cursor,
    /// the u and d keys); from no selection, to the first row.
    /// </summary>
    /// <param name="step">-1 for previous, +1 for next.</param>
    /// <returns>Whether the selection moved.</returns>
    public bool MoveCursor(int step)
    {
        List<FeedNodeViewModel> visible = [.. Visible(Roots)];
        if (visible.Count == 0)
        {
            return false;
        }

        int index = Selected is null ? -1 : visible.IndexOf(Selected);
        int next = index < 0 ? 0 : index + step;
        if (next < 0 || next >= visible.Count || next == index)
        {
            return false;
        }

        Selected = visible[next];
        return true;
    }

    internal string? IconOf(Node node) => _favicons.Find(node.Id);

    internal bool IsRebuilding(Node node) => node.SearchFolder is not null && _searchFolders.IsRebuilding(node);

    internal void ExpansionChanged(FeedNodeViewModel row) => ExpansionToggled?.Invoke(this, row.Node);

    partial void OnSelectedChanged(FeedNodeViewModel? value)
    {
        if (!_syncing)
        {
            _feedList.Selected = value?.Node;
        }
    }

    private static IEnumerable<FeedNodeViewModel> Visible(IEnumerable<FeedNodeViewModel> rows)
    {
        foreach (FeedNodeViewModel row in rows)
        {
            yield return row;
            if (row.IsExpanded)
            {
                foreach (FeedNodeViewModel child in Visible(row.Children))
                {
                    yield return child;
                }
            }
        }
    }

    private FeedNodeViewModel Build(Node node)
    {
        FeedNodeViewModel row = new(node, this);
        _rows[node.Id] = row;
        foreach (Node child in node.Children)
        {
            row.Children.Add(Build(child));
        }

        return row;
    }

    private void Insert(Node node)
    {
        if (_rows.ContainsKey(node.Id) || node.Parent is not Node parent)
        {
            return;
        }

        ObservableCollection<FeedNodeViewModel>? siblings = parent == _feedList.Root ? Roots : Row(parent)?.Children;
        if (siblings is null)
        {
            return;
        }

        siblings.Insert(Math.Min(IndexOf(parent, node), siblings.Count), Build(node));
    }

    private void Remove(Node node)
    {
        if (!_rows.TryGetValue(node.Id, out FeedNodeViewModel? row))
        {
            return;
        }

        foreach (Node child in node.Children)
        {
            Remove(child);
        }

        _rows.Remove(node.Id);
        if (Selected == row)
        {
            Selected = null;
        }

        if (!Roots.Remove(row))
        {
            foreach (FeedNodeViewModel candidate in _rows.Values)
            {
                if (candidate.Children.Remove(row))
                {
                    break;
                }
            }
        }
    }

    private static int IndexOf(Node parent, Node child)
    {
        for (int index = 0; index < parent.Children.Count; index++)
        {
            if (parent.Children[index] == child)
            {
                return index;
            }
        }

        return parent.Children.Count;
    }
}
