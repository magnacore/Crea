using Crea.Core.Model;
using Crea.Storage;

namespace Crea.Services;

/// <summary>A read or flag state the user set on an item.</summary>
/// <param name="Item">The item, already stored with the new state.</param>
/// <param name="Value">The new state: read, or flagged.</param>
public sealed record ItemStateChange(Item Item, bool Value);

/// <summary>
/// Changes to items made by the user (liferea's item_state.c and the state half of itemlist.c):
/// read and flag state, deleting items, and marking whole nodes read. Every change is stored with
/// the item's new search folder membership, recounts the item's node, its parents and the search
/// folders, and is announced. Reading an item also reads its copies in other feeds (same guid).
/// Call it on the model thread.
/// </summary>
public sealed class ItemState
{
    private readonly FeedList _feedList;
    private readonly ItemRepository _items;
    private readonly FeedListRepository _nodes;
    private readonly SearchFolders _searchFolders;

    /// <summary>Creates the service.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="items">Item storage.</param>
    /// <param name="nodes">Search folder storage.</param>
    /// <param name="searchFolders">Search folder membership.</param>
    public ItemState(FeedList feedList, ItemRepository items, FeedListRepository nodes, SearchFolders searchFolders)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _items = items ?? throw new ArgumentNullException(nameof(items));
        _nodes = nodes ?? throw new ArgumentNullException(nameof(nodes));
        _searchFolders = searchFolders ?? throw new ArgumentNullException(nameof(searchFolders));
    }

    /// <summary>Raised after an item's state or content changed and was stored.</summary>
    public event EventHandler<Item>? ItemUpdated;

    /// <summary>
    /// Raised after the user's action changed an item's read state, once per item (copies and
    /// "Mark All As Read" included): node sources that sync item state send it on (liferea's
    /// node_source_item_mark_read). Downloads that bring a state never raise it.
    /// </summary>
    public event EventHandler<ItemStateChange>? ReadChanged;

    /// <summary>Raised after the user flagged or unflagged an item (liferea's node_source_item_set_flag).</summary>
    public event EventHandler<ItemStateChange>? FlagChanged;

    /// <summary>Raised after an item was deleted.</summary>
    public event EventHandler<Item>? ItemRemoved;

    /// <summary>Raised after all items of a node were deleted.</summary>
    public event EventHandler<Node>? AllItemsRemoved;

    /// <summary>Loads an item.</summary>
    /// <param name="id">The item id.</param>
    /// <returns>The item, or null when it is gone.</returns>
    public Item? Load(long id) => _items.Load(id);

    /// <summary>The items a node shows: its own, a search folder's matches, or a folder's children's (liferea's node_get_itemset).</summary>
    /// <param name="node">The node.</param>
    /// <returns>The item ids.</returns>
    public IReadOnlyList<long> ItemIdsOf(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.SearchFolder is not null)
        {
            return _nodes.LoadSearchFolderIds(node.Id);
        }

        if (FeedList.IsFolderLike(node))
        {
            return [.. node.Children.SelectMany(ItemIdsOf)];
        }

        return _items.LoadIds(node.Id);
    }

    /// <summary>Marks an item read or unread (liferea's item_set_read_state); reading also reads its copies elsewhere.</summary>
    /// <param name="item">The item.</param>
    /// <param name="read">The new state.</param>
    public void SetRead(Item item, bool read)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsRead == read)
        {
            return;
        }

        item.IsRead = read;
        StoreState(item);
        ReadChanged?.Invoke(this, new ItemStateChange(item, read));
        if (read && item.HasValidGuid && item.SourceId is string guid)
        {
            foreach (long duplicateId in _items.FindIdsByGuid(guid))
            {
                // Items of nodes no longer in the feed list are left alone.
                if (duplicateId != item.Id && _items.Load(duplicateId) is Item duplicate && _feedList.Find(duplicate.NodeId) is not null)
                {
                    SetRead(duplicate, true);
                }
            }
        }
    }

    /// <summary>Flags or unflags an item (liferea's item_set_flag_state).</summary>
    /// <param name="item">The item.</param>
    /// <param name="flagged">The new state.</param>
    public void SetFlag(Item item, bool flagged)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsFlagged == flagged)
        {
            return;
        }

        item.IsFlagged = flagged;
        StoreState(item);
        FlagChanged?.Invoke(this, new ItemStateChange(item, flagged));
    }

    /// <summary>Toggles the read state (liferea's itemlist_toggle_read_status).</summary>
    /// <param name="item">The item.</param>
    public void ToggleRead(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        SetRead(item, !item.IsRead);
    }

    /// <summary>Toggles the flag (liferea's itemlist_toggle_flag).</summary>
    /// <param name="item">The item.</param>
    public void ToggleFlag(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        SetFlag(item, !item.IsFlagged);
    }

    /// <summary>Stores an item whose content or metadata changed (enrichment, comments, news bins) and announces it.</summary>
    /// <param name="item">The item.</param>
    public void Save(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Save(item, _searchFolders.MembershipOf(item));
        Recount(item);
        ItemUpdated?.Invoke(this, item);
    }

    /// <summary>Deletes an item (liferea's itemlist_remove_item).</summary>
    /// <param name="item">The item.</param>
    public void Remove(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Remove(item.Id);
        Recount(item);
        ItemRemoved?.Invoke(this, item);
    }

    /// <summary>Deletes every item of a node (liferea's itemlist_remove_all_items).</summary>
    /// <param name="node">The feed or news bin.</param>
    public void RemoveAll(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        _items.RemoveAll(node.Id);
        _feedList.MarkSearchFoldersForRecount();
        _feedList.MarkRecount(node);
        AllItemsRemoved?.Invoke(this, node);
    }

    /// <summary>
    /// Marks everything below a node read (liferea's feedlist_mark_all_read and node_mark_all_read):
    /// resets the new item count, reads the items of every node with unread items (search folders
    /// always), and announces the change.
    /// </summary>
    /// <param name="node">The node, or the root for everything.</param>
    public void MarkAllRead(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        _feedList.ResetNewItemCount();
        if (node == _feedList.Root)
        {
            foreach (Node child in node.Children)
            {
                MarkNodeRead(child);
            }
        }
        else
        {
            MarkNodeRead(node);
        }

        _feedList.RaiseItemsUpdated(node);
    }

    private void MarkNodeRead(Node node)
    {
        if (node.UnreadCount > 0 || node.SearchFolder is not null)
        {
            foreach (long id in ItemIdsOf(node))
            {
                if (_items.Load(id) is Item item && !item.IsRead)
                {
                    SetRead(item, true);
                }
            }
        }

        foreach (Node child in node.Children)
        {
            MarkNodeRead(child);
        }
    }

    private void StoreState(Item item)
    {
        _items.SaveState(item, _searchFolders.MembershipOf(item));
        Recount(item);
        ItemUpdated?.Invoke(this, item);
    }

    private void Recount(Item item)
    {
        _feedList.MarkSearchFoldersForRecount();
        if (_feedList.Find(item.NodeId) is Node node)
        {
            _feedList.MarkRecount(node);
        }
    }
}
