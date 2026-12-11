using Crea.Core.Model;
using Crea.Storage.Settings;

namespace Crea.Services;

/// <summary>
/// The item list behind the item view (liferea's itemlist.c), without any UI: which node is shown,
/// which of its items pass the display rules, which item is selected. The rules are a search
/// folder's own (and its "unread only"), or "unread only" for folders when
/// <c>folder-display-hide-read</c> is set; folders show their children's items only with
/// <c>folder-display-children</c>. Items with a guid already listed are not listed twice. An item
/// that stops passing the rules while selected stays until it is unselected; then it is hidden
/// (<c>defer-delete-mode</c>) or removed from the list. Model thread.
/// </summary>
public sealed class ItemList
{
    private readonly FeedList _feedList;
    private readonly ItemState _itemState;
    private readonly CreaSettings _settings;
    private readonly HashSet<long> _listed = [];
    private readonly HashSet<string> _guids = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _guidOf = [];
    private readonly HashSet<long> _hidden = [];
    private SearchFolderDefinition? _filter;
    private SearchFolderSnapshot? _rules;
    private bool _deferredRemove;
    private int _loading;

    /// <summary>Creates the item list and follows the feed list selection and item changes.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="itemState">Item state changes.</param>
    /// <param name="merging">Newly merged items.</param>
    /// <param name="settings">The settings (folder display, defer delete mode).</param>
    /// <param name="searchFolders">Evaluates rules with feed list facts.</param>
    public ItemList(FeedList feedList, ItemState itemState, ItemMerging merging, CreaSettings settings, SearchFolders searchFolders)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _itemState = itemState ?? throw new ArgumentNullException(nameof(itemState));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        SearchFolders = searchFolders ?? throw new ArgumentNullException(nameof(searchFolders));
        ArgumentNullException.ThrowIfNull(merging);

        _feedList.NodeSelected += (_, node) =>
        {
            Unload();
            if (node is not null)
            {
                Load(node);
            }
        };
        _itemState.ItemUpdated += (_, item) => UpdateItem(item);
        _itemState.ItemRemoved += (_, item) => RemoveFromList(item.Id);
        _itemState.AllItemsRemoved += (_, node) =>
        {
            if (node == DisplayedNode)
            {
                Clear();
                AllItemsRemoved?.Invoke(this, EventArgs.Empty);
            }
        };
        merging.Merged += (_, outcome) =>
        {
            MergeItems(outcome.Node, outcome.NewItems);
            foreach (long id in outcome.DroppedItemIds)
            {
                RemoveFromList(id);
            }
        };
    }

    /// <summary>Raised when an item joins the list.</summary>
    public event EventHandler<Item>? ItemAdded;

    /// <summary>Raised when a listed item changed (also when it is hidden but stays selected).</summary>
    public event EventHandler<Item>? ItemUpdated;

    /// <summary>Raised with an item id when it leaves the list.</summary>
    public event EventHandler<long>? ItemRemoved;

    /// <summary>Raised when every item left the list.</summary>
    public event EventHandler? AllItemsRemoved;

    /// <summary>Raised when the selection changed; null for none.</summary>
    public event EventHandler<Item?>? ItemSelected;

    /// <summary>Raised when the list is about to be filled for a node.</summary>
    public event EventHandler? BatchStarted;

    /// <summary>Raised when the list was filled for a node.</summary>
    public event EventHandler<Node?>? BatchEnded;

    /// <summary>Evaluates search folder rules.</summary>
    public SearchFolders SearchFolders { get; }

    /// <summary>The node whose items are listed, or null.</summary>
    public Node? DisplayedNode { get; private set; }

    /// <summary>The selected item's id, or 0.</summary>
    public long SelectedId { get; private set; }

    /// <summary>The ids of the listed items.</summary>
    public IReadOnlyCollection<long> ListedIds => _listed;

    /// <summary>Whether a listed item is hidden (it no longer passes the rules but was kept, see <c>defer-delete-mode</c>).</summary>
    /// <param name="id">The item id.</param>
    /// <returns>True if hidden.</returns>
    public bool IsHidden(long id) => _hidden.Contains(id);

    /// <summary>Lists a node's items (liferea's itemlist_load).</summary>
    /// <param name="node">The node.</param>
    public void Load(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        BatchStarted?.Invoke(this, EventArgs.Empty);
        bool hideRead = false;
        if (FeedList.IsFolderLike(node) || node.Children.Count > 0)
        {
            if (!_settings.FolderDisplayChildren)
            {
                BatchEnded?.Invoke(this, null);
                return;
            }

            hideRead = _settings.FolderDisplayHideRead;
        }

        if (hideRead)
        {
            _filter = new SearchFolderDefinition { AnyMatch = true };
            _filter.Rules.Add(new SearchRule("unread", string.Empty, Additive: true));
        }

        _loading++;
        DisplayedNode = node;
        _rules = SearchFolders.Snapshot();
        foreach (long id in _itemState.ItemIdsOf(node))
        {
            if (_itemState.Load(id) is Item item)
            {
                Merge(item);
            }
        }

        _loading--;
        BatchEnded?.Invoke(this, node);
    }

    /// <summary>
    /// Lists search results (liferea's itemlist_add_search_result): a search folder node that is not
    /// in the feed list, with the ids its search found. The search folder's rules filter as usual.
    /// </summary>
    /// <param name="searchResult">The temporary search folder node.</param>
    /// <param name="ids">The matching item ids.</param>
    public void ShowSearchResult(Node searchResult, IReadOnlyList<long> ids)
    {
        ArgumentNullException.ThrowIfNull(searchResult);
        ArgumentNullException.ThrowIfNull(ids);
        Unload();
        BatchStarted?.Invoke(this, EventArgs.Empty);
        _loading++;
        DisplayedNode = searchResult;
        _rules = SearchFolders.Snapshot();
        foreach (long id in ids)
        {
            if (_itemState.Load(id) is Item item)
            {
                Merge(item);
            }
        }

        _loading--;
        BatchEnded?.Invoke(this, searchResult);
    }

    /// <summary>Stops listing (liferea's itemlist_unload): the selected item's deferred hiding or removal happens now.</summary>
    public void Unload()
    {
        bool wasShown = DisplayedNode is not null;
        if (wasShown)
        {
            CheckForDeferredAction();
        }

        SetSelected(null);
        Clear();
        DisplayedNode = null;
        _filter = null;
        _rules = null;

        // liferea's itemlist_unload clears the item view too.
        if (wasShown)
        {
            AllItemsRemoved?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// The user selected an item (liferea's itemlist_selection_changed): the previously selected
    /// item is hidden or removed if it no longer passes the rules, the new one is marked read.
    /// </summary>
    /// <param name="item">The item, or null.</param>
    public void Select(Item? item)
    {
        if (item is not null && item.Id == SelectedId)
        {
            return;
        }

        if (_loading == 0)
        {
            CheckForDeferredAction();
            SetSelected(item);
            _feedList.ResetNewItemCount();
        }
    }

    /// <summary>Lists newly merged items of <paramref name="node"/> if it is displayed, directly or through a folder or search folder (liferea's itemlist_merge_itemset).</summary>
    /// <param name="node">The node the items were merged into.</param>
    /// <param name="items">The items.</param>
    public void MergeItems(Node node, IEnumerable<Item> items)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(items);
        if (!ShowsItemsOf(node))
        {
            return;
        }

        _rules = SearchFolders.Snapshot();
        foreach (Item item in items)
        {
            Merge(item);
        }
    }

    /// <summary>A listed item changed (liferea's itemlist_update_item): it is hidden, shown again or refreshed.</summary>
    /// <param name="item">The item.</param>
    public void UpdateItem(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_listed.Contains(item.Id))
        {
            return;
        }

        if (!PassesRules(item))
        {
            // The selected item stays until it is unselected.
            if (item.Id != SelectedId)
            {
                RemoveFromList(item.Id);
            }
            else
            {
                ItemUpdated?.Invoke(this, item);
            }

            return;
        }

        _hidden.Remove(item.Id);
        ItemUpdated?.Invoke(this, item);
    }

    /// <summary>Removes an item from the database; a selected item is removed when it is unselected (liferea's itemlist_request_remove_item).</summary>
    /// <param name="item">The item.</param>
    public void RequestRemove(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Id == SelectedId)
        {
            _deferredRemove = true;
            ItemUpdated?.Invoke(this, item);
            return;
        }

        _itemState.Remove(item);
    }

    private bool ShowsItemsOf(Node node)
    {
        if (DisplayedNode is null)
        {
            return false;
        }

        if (DisplayedNode.SearchFolder is null && DisplayedNode != node && !DisplayedNode.IsAncestorOf(node))
        {
            return false;
        }

        return !(FeedList.IsFolderLike(DisplayedNode) && !_settings.FolderDisplayChildren);
    }

    private bool PassesRules(Item item)
    {
        SearchFolderSnapshot rules = _rules ??= SearchFolders.Snapshot();
        if (DisplayedNode?.SearchFolder is SearchFolderDefinition searchFolder)
        {
            // liferea read "unread only" from the wrong structure for folder views; the search folder's own flag is used.
            return !(searchFolder.UnreadOnly && item.IsRead) && rules.Matches(searchFolder, item);
        }

        return _filter is null || rules.Matches(_filter, item);
    }

    private void Merge(Item item)
    {
        if (_listed.Contains(item.Id) || (item.HasValidGuid && item.SourceId is string guid && _guids.Contains(guid)))
        {
            return;
        }

        if (!PassesRules(item))
        {
            return;
        }

        _listed.Add(item.Id);
        if (item.HasValidGuid && item.SourceId is string itemGuid)
        {
            _guids.Add(itemGuid);
            _guidOf[item.Id] = itemGuid;
        }

        ItemAdded?.Invoke(this, item);
    }

    private void CheckForDeferredAction()
    {
        if (SelectedId == 0)
        {
            return;
        }

        long id = SelectedId;
        Item? item = _itemState.Load(id);
        SelectedId = 0;
        if (item is not null && !PassesRules(item))
        {
            if (_settings.DeferDeleteMode)
            {
                _hidden.Add(id);
                ItemUpdated?.Invoke(this, item);
            }
            else
            {
                RemoveFromList(id);
            }
        }

        if (_deferredRemove)
        {
            _deferredRemove = false;
            if (item is not null)
            {
                _itemState.Remove(item);
            }
        }
    }

    private void SetSelected(Item? item)
    {
        SelectedId = item?.Id ?? 0;
        if (item is not null && !item.IsRead)
        {
            _itemState.SetRead(item, true);
        }

        ItemSelected?.Invoke(this, item);
    }

    private void RemoveFromList(long id)
    {
        bool wasSelected = id == SelectedId;
        if (wasSelected)
        {
            SelectedId = 0;
            _deferredRemove = false;
        }

        if (_listed.Remove(id))
        {
            _hidden.Remove(id);
            if (_guidOf.Remove(id, out string? guid))
            {
                _guids.Remove(guid);
            }

            ItemRemoved?.Invoke(this, id);
        }

        // A view may already have selected the next item in reply to ItemRemoved (liferea: "avoid
        // last item in the list not unselecting" only when nothing was selected again).
        if (wasSelected && SelectedId == 0)
        {
            ItemSelected?.Invoke(this, null);
        }
    }

    private void Clear()
    {
        _listed.Clear();
        _guids.Clear();
        _guidOf.Clear();
        _hidden.Clear();
    }
}
