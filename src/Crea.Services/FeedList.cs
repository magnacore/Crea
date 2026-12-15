using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Opml;
using Crea.Services.Resources;
using Crea.Storage;

namespace Crea.Services;

/// <summary>
/// The feed list (liferea's feedlist.c): the node tree, its counters, selection, structural
/// changes and saving. Counter changes are batched (<see cref="RecountDelay"/>, deepest nodes
/// first so folders add up fresh child counts) and the feed list file is saved at most every
/// <see cref="SaveDelay"/>. Call it on the model thread; its events are raised there.
/// </summary>
public sealed class FeedList
{
    /// <summary>How long changes are collected before the feed list file is written (liferea: 5 s).</summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(5);

    /// <summary>How long counter changes are collected before nodes are recounted (liferea: 500 ms).</summary>
    public static readonly TimeSpan RecountDelay = TimeSpan.FromMilliseconds(500);

    private readonly FeedListRepository _nodes;
    private readonly ItemRepository _items;
    private readonly IModelDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly Action<Node> _save;
    private readonly HashSet<Node> _dirty = new(ReferenceEqualityComparer.Instance);
    private ITimer? _saveTimer;
    private ITimer? _recountTimer;
    private Node? _selected;

    /// <summary>Creates the feed list around an existing root.</summary>
    /// <param name="registry">The node registry the tree was built with.</param>
    /// <param name="root">The root node.</param>
    /// <param name="nodes">Node and subscription storage.</param>
    /// <param name="items">Item storage, for counting.</param>
    /// <param name="save">Writes the feed list file for the root (OPML export).</param>
    /// <param name="dispatcher">Runs timer work on the model thread.</param>
    /// <param name="time">The clock and timers.</param>
    public FeedList(NodeRegistry registry, Node root, FeedListRepository nodes, ItemRepository items, Action<Node> save, IModelDispatcher dispatcher, TimeProvider time)
    {
        Registry = registry ?? throw new ArgumentNullException(nameof(registry));
        Root = root ?? throw new ArgumentNullException(nameof(root));
        _nodes = nodes ?? throw new ArgumentNullException(nameof(nodes));
        _items = items ?? throw new ArgumentNullException(nameof(items));
        _save = save ?? throw new ArgumentNullException(nameof(save));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Raised with the overall new item count when it changes (liferea's new-items).</summary>
    public event EventHandler<int>? NewItems;

    /// <summary>Raised when a node's title, counts or state changed.</summary>
    public event EventHandler<Node>? NodeUpdated;

    /// <summary>Raised when many of a node's items changed at once (mark all read).</summary>
    public event EventHandler<Node>? ItemsUpdated;

    /// <summary>Raised when the selection changed; null when nothing is selected.</summary>
    public event EventHandler<Node?>? NodeSelected;

    /// <summary>Raised after a node was added to the tree.</summary>
    public event EventHandler<Node>? NodeAdded;

    /// <summary>Raised for each node being removed (children first), before it leaves the tree: stop its updates, drop its icon.</summary>
    public event EventHandler<Node>? NodeRemoved;

    /// <summary>Raised after a node moved to another place.</summary>
    public event EventHandler<Node>? NodeMoved;

    /// <summary>The node registry.</summary>
    public NodeRegistry Registry { get; }

    /// <summary>The invisible root; its children are the top-level nodes.</summary>
    public Node Root { get; }

    /// <summary>How many new items arrived since the user last looked (liferea's newCount).</summary>
    public int NewItemCount { get; private set; }

    /// <summary>The overall unread count.</summary>
    public int UnreadCount => Math.Max(0, Root.UnreadCount);

    /// <summary>
    /// The selected node. Selecting another node resets the new item count (the user has seen the
    /// news, or is not interested any more) and raises <see cref="NodeSelected"/>.
    /// </summary>
    public Node? Selected
    {
        get => _selected;
        set
        {
            if (value == _selected)
            {
                return;
            }

            _selected = value;
            if (NewItemCount != 0)
            {
                ResetNewItemCount();
            }

            NodeSelected?.Invoke(this, value);
        }
    }

    /// <summary>Every node below the root, depth first, parents before children.</summary>
    /// <returns>The nodes.</returns>
    public IEnumerable<Node> Nodes() => Descendants(Root);

    /// <summary>Finds a node by id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The node, or null.</returns>
    public Node? Find(string? id) => id is null ? null : Registry.Find(id);

    /// <summary>The first node subscribed to <paramref name="url"/> (liferea's NODE_BY_URL), for the duplicate check.</summary>
    /// <param name="url">The source.</param>
    /// <returns>The node, or null.</returns>
    public Node? FindByUrl(string url) => Nodes().FirstOrDefault(node => node.Subscription?.Source is string source && source == url);

    /// <summary>The first folder titled <paramref name="title"/> (liferea's FOLDER_BY_TITLE).</summary>
    /// <param name="title">The title.</param>
    /// <returns>The folder, or null.</returns>
    public Node? FindFolderByTitle(string title) =>
        Nodes().FirstOrDefault(node => ReferenceEquals(node.Provider, NodeProviders.Folder) && node.Title == title);

    /// <summary>
    /// The next subscription with unread items after the selected one, else the first (liferea's
    /// feedlist_find_unread_feed). The selected node counts as having unread items.
    /// </summary>
    /// <returns>The node, or null when nothing is unread.</returns>
    public Node? FindUnreadFeed()
    {
        List<Node> candidates = [.. Nodes().Where(node => node.Children.Count == 0 && node.Subscription is not null && (node.UnreadCount > 0 || node == _selected))];
        if (candidates.Count == 0)
        {
            return null;
        }

        int selected = _selected is null ? -1 : candidates.IndexOf(_selected);
        return selected >= 0 && selected + 1 < candidates.Count ? candidates[selected + 1] : candidates[0];
    }

    /// <summary>Where new nodes go: the selected folder, else the selected node's parent, else the root (liferea's feedlist_get_parent_node).</summary>
    /// <returns>The parent for a new node.</returns>
    public Node ParentForNewNodes()
    {
        if (_selected is null)
        {
            return Root;
        }

        if (IsFolderLike(_selected))
        {
            return _selected;
        }

        return _selected.Parent ?? Root;
    }

    /// <summary>
    /// Adds a new node (liferea's feedlist_node_added): into <see cref="ParentForNewNodes"/>, right
    /// after the selected node when that is not a folder; then saves it.
    /// </summary>
    /// <param name="node">A registered node without a parent.</param>
    public void AddNode(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Parent is not null)
        {
            throw new InvalidOperationException($"Node {node.Id} is already in the feed list.");
        }

        Node parent = ParentForNewNodes();
        int position = -1;
        if (_selected is not null && !IsFolderLike(_selected) && _selected.Parent == parent)
        {
            position = IndexOf(parent, _selected) + 1;
        }

        AddNode(node, parent, position);
    }

    /// <summary>Adds a new node at a given place (liferea's node_set_parent and feedlist_node_imported), then saves it.</summary>
    /// <param name="node">A registered node without a parent.</param>
    /// <param name="parent">The new parent.</param>
    /// <param name="position">The index among the parent's children, or -1 for the end.</param>
    public void AddNode(Node node, Node parent, int position = -1)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(parent);
        if (node.Parent is not null)
        {
            throw new InvalidOperationException($"Node {node.Id} is already in the feed list.");
        }

        parent.InsertChild(node, position);
        if (node.Subscription is not null)
        {
            _nodes.SaveSubscription(node);
        }

        _nodes.SaveNode(node);
        NodeAdded?.Invoke(this, node);
        MarkRecount(node);
        ScheduleSave();
    }

    /// <summary>Creates and adds a folder (liferea's feedlist_add_folder).</summary>
    /// <param name="title">The folder title.</param>
    /// <returns>The folder.</returns>
    public Node AddFolder(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        Node folder = Registry.Create(NodeProviders.Folder);
        folder.Title = title;
        AddNode(folder);
        return folder;
    }

    /// <summary>
    /// Imports an OPML file from elsewhere (liferea's "Import Feed List"): into a new folder where
    /// new nodes go, titled by the file or "Imported feed list". Nothing from the file is trusted:
    /// fresh ids, commands neutralised. A file that cannot be read leaves no folder behind. The
    /// caller updates <see cref="OpmlImportResult.NodesToUpdate"/>.
    /// </summary>
    /// <param name="path">The OPML file.</param>
    /// <param name="parent">Where the folder goes; null for <see cref="ParentForNewNodes"/>.</param>
    /// <returns>What was imported.</returns>
    public OpmlImportResult ImportFeedList(string path, Node? parent = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Node folder = Registry.Create(NodeProviders.Folder);
        folder.Title = ServicesText.Get("ImportedFeedList");
        if (parent is null)
        {
            AddNode(folder);
        }
        else
        {
            AddNode(folder, parent);
        }

        OpmlImportResult result = new OpmlImporter(Registry).ImportFile(path, folder, OpmlTrust.Untrusted);
        if (!result.Success)
        {
            Remove(folder);
            return result;
        }

        foreach (Node node in result.ImportedNodes)
        {
            if (node.Subscription is not null)
            {
                _nodes.SaveSubscription(node);
            }

            _nodes.SaveNode(node);
            NodeAdded?.Invoke(this, node);
        }

        _nodes.SaveNode(folder);
        NodeWasUpdated(folder);
        return result;
    }

    /// <summary>Writes the feed list for use elsewhere (liferea's "Export Feed List"): feeds and folders only, without Crea's ids and settings.</summary>
    /// <param name="path">The file to write.</param>
    public void ExportFeedList(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        OpmlExporter.ExportFile(Root, path, OpmlTrust.Untrusted);
    }

    /// <summary>
    /// Removes a node and everything below it (liferea's feedlist_node_removed): children first,
    /// each announced by <see cref="NodeRemoved"/>, its items, subscription and search folder
    /// entries deleted; then saves.
    /// </summary>
    /// <param name="node">The node.</param>
    public void Remove(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node == Root)
        {
            throw new InvalidOperationException("The root cannot be removed.");
        }

        Node? parent = node.Parent;
        RemoveRecursively(node);
        if (parent is not null)
        {
            MarkRecount(parent);
        }

        MarkSearchFoldersForRecount();
        ScheduleSave();
    }

    /// <summary>
    /// Moves a node (liferea's feedlist_node_was_moved). <paramref name="position"/> is the index in
    /// the new parent's children before the move; moving down within one parent accounts for the
    /// node leaving its old place.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="newParent">The new parent.</param>
    /// <param name="position">The insert position, or -1 for the end.</param>
    public void Move(Node node, Node newParent, int position)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(newParent);
        if (node.Parent is not Node oldParent)
        {
            return;
        }

        int oldPosition = IndexOf(oldParent, node);
        if (oldParent == newParent && position > oldPosition)
        {
            position--;
        }

        newParent.InsertChild(node, position);
        _nodes.SaveNode(node);
        NodeMoved?.Invoke(this, node);
        NodeWasUpdated(node);
        NodeWasUpdated(oldParent);
        if (newParent != oldParent)
        {
            NodeWasUpdated(newParent);
        }
    }

    /// <summary>
    /// Sorts the children of a folder by title, ignoring case (liferea's feed_list_view_sort_folder,
    /// which 2.0.4 never reached); not recursive. Each child is announced as moved, then the list is saved.
    /// </summary>
    /// <param name="folder">The folder or root.</param>
    public void SortChildren(Node folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        List<Node> sorted = [.. folder.Children.OrderBy(static child => child.Title.ToLowerInvariant(), StringComparer.Ordinal)];
        if (sorted.SequenceEqual(folder.Children))
        {
            return;
        }

        for (int index = 0; index < sorted.Count; index++)
        {
            folder.InsertChild(sorted[index], index);
            NodeMoved?.Invoke(this, sorted[index]);
        }

        NodeWasUpdated(folder);
    }

    /// <summary>
    /// Turns a node source root into a folder holding its tree (liferea's
    /// node_source_convert_to_local): the source's subscription is deleted, the node kept.
    /// </summary>
    /// <param name="root">The node source root.</param>
    public void ConvertToFolder(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.ConvertToFolder() is not null)
        {
            _nodes.RemoveSubscription(root.Id);
        }

        _nodes.SaveNode(root);
        NodeWasUpdated(root);
    }

    /// <summary>A node's title or settings changed (liferea's feedlist_node_was_updated): recount, save, tell.</summary>
    /// <param name="node">The node.</param>
    public void NodeWasUpdated(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        MarkRecount(node);
        ScheduleSave();
        NodeUpdated?.Invoke(this, node);
    }

    /// <summary>Many items of <paramref name="node"/> changed at once (liferea's items-updated).</summary>
    /// <param name="node">The node.</param>
    public void RaiseItemsUpdated(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ItemsUpdated?.Invoke(this, node);
    }

    /// <summary>Adds to the new item count, never beyond the unread count (liferea's feedlist_new_items).</summary>
    /// <param name="count">Newly merged items.</param>
    public void AddNewItems(int count)
    {
        NewItemCount = Math.Min(NewItemCount + Math.Max(0, count), UnreadCount);
        NewItems?.Invoke(this, NewItemCount);
    }

    /// <summary>Forgets the new items (the user has looked).</summary>
    public void ResetNewItemCount()
    {
        NewItemCount = 0;
        NewItems?.Invoke(this, 0);
    }

    /// <summary>Marks a node and its ancestors for recounting within <see cref="RecountDelay"/> (liferea's node_update_counters).</summary>
    /// <param name="node">The node whose items changed.</param>
    public void MarkRecount(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        for (Node? current = node; current is not null; current = current.Parent)
        {
            _dirty.Add(current);
        }

        _recountTimer ??= _time.CreateTimer(_ => _dispatcher.InvokeAsync(FlushRecounts), null, RecountDelay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Marks every search folder for recounting (liferea's vfolder_foreach (node_update_counters)).</summary>
    public void MarkSearchFoldersForRecount()
    {
        foreach (Node searchFolder in Nodes().Where(static node => node.SearchFolder is not null))
        {
            MarkRecount(searchFolder);
        }
    }

    /// <summary>Recounts every marked node now, deepest first, raising <see cref="NodeUpdated"/> for changed counts.</summary>
    public void FlushRecounts()
    {
        _recountTimer?.Dispose();
        _recountTimer = null;
        List<Node> dirty = [.. _dirty.OrderByDescending(Depth)];
        _dirty.Clear();
        foreach (Node node in dirty)
        {
            RecountNow(node);
        }
    }

    /// <summary>Counts every node (startup), children before parents, without events for unchanged counts.</summary>
    public void RecountAll()
    {
        foreach (Node node in Nodes().OrderByDescending(Depth))
        {
            _dirty.Add(node);
        }

        _dirty.Add(Root);
        FlushRecounts();
    }

    /// <summary>Writes the feed list file within <see cref="SaveDelay"/>, collecting further changes (liferea's feedlist_schedule_save).</summary>
    public void ScheduleSave()
    {
        _saveTimer ??= _time.CreateTimer(_ => _dispatcher.InvokeAsync(SaveNow), null, SaveDelay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Writes the feed list file now.</summary>
    public void SaveNow()
    {
        _saveTimer?.Dispose();
        _saveTimer = null;
        _save(Root);
    }

    /// <summary>Whether new nodes can be placed inside <paramref name="node"/>.</summary>
    /// <param name="node">The node.</param>
    /// <returns>True for the root, folders and node sources.</returns>
    public static bool IsFolderLike(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return ReferenceEquals(node.Provider, NodeProviders.Folder)
            || ReferenceEquals(node.Provider, NodeProviders.Root)
            || ReferenceEquals(node.Provider, NodeProviders.Source);
    }

    private void RemoveRecursively(Node node)
    {
        if (node == _selected)
        {
            _selected = null;
        }

        foreach (Node child in node.Children.ToList())
        {
            RemoveRecursively(child);
        }

        NodeRemoved?.Invoke(this, node);
        _items.RemoveAll(node.Id);
        if (node.Subscription is not null)
        {
            _nodes.RemoveSubscription(node.Id);
        }

        if (node.SearchFolder is not null)
        {
            _nodes.ResetSearchFolder(node.Id);
        }

        _nodes.RemoveNode(node.Id);
        _dirty.Remove(node);
        node.Parent?.RemoveChild(node);
        Registry.Remove(node);
    }

    private void RecountNow(Node node)
    {
        int unread;
        int total;
        if (node.SearchFolder is not null)
        {
            total = _nodes.CountSearchFolder(node.Id);
            unread = _nodes.CountSearchFolderUnread(node.Id);
        }
        else if (IsFolderLike(node))
        {
            total = 0;
            unread = node.Children.Where(static child => child.SearchFolder is null).Sum(static child => child.UnreadCount);
        }
        else
        {
            total = _items.Count(node.Id);
            unread = _items.CountUnread(node.Id);
        }

        if (unread != node.UnreadCount || total != node.ItemCount)
        {
            node.UnreadCount = unread;
            node.ItemCount = total;
            NodeUpdated?.Invoke(this, node);
        }
    }

    private static int Depth(Node node)
    {
        int depth = 0;
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            depth++;
        }

        return depth;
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

        return -1;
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
