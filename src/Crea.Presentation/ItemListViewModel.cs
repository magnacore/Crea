using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Core.Model;
using Crea.Core.Text;
using Crea.Net.Favicons;
using Crea.Rendering;
using Crea.Services;

namespace Crea.Presentation;

/// <summary>The state icon of an item row: the flag beats unread.</summary>
public enum ItemStateIcon
{
    /// <summary>Read and not flagged.</summary>
    None,

    /// <summary>Unread.</summary>
    Unread,

    /// <summary>Flagged.</summary>
    Flagged,
}

/// <summary>
/// One item row (liferea's item list rows). Normal: state icon, favicon (not for a plain feed),
/// headline (bold when unread), date. Wide: bigger favicon and headline, and a preview line (teaser,
/// "important" when flagged, date). Untitled items show their teaser and "...".
/// </summary>
public sealed partial class ItemRowViewModel : ObservableObject
{
    internal ItemRowViewModel(Item item, string? faviconPath)
    {
        Item = item;
        FaviconPath = faviconPath;
        Update(item);
    }

    /// <summary>The item as last loaded.</summary>
    public Item Item { get; private set; }

    /// <summary>The item id.</summary>
    public long Id => Item.Id;

    /// <summary>The headline.</summary>
    [ObservableProperty]
    private string _headline = string.Empty;

    /// <summary>Whether the item is unread (bold headline).</summary>
    [ObservableProperty]
    private bool _isUnread;

    /// <summary>Whether the item is flagged.</summary>
    [ObservableProperty]
    private bool _isFlagged;

    /// <summary>The state icon.</summary>
    [ObservableProperty]
    private ItemStateIcon _stateIcon;

    /// <summary>The date as shown.</summary>
    [ObservableProperty]
    private string _dateLabel = string.Empty;

    /// <summary>The preview line of the Wide view (teaser).</summary>
    [ObservableProperty]
    private string _preview = string.Empty;

    /// <summary>"rtl" or "ltr" for the headline.</summary>
    [ObservableProperty]
    private string _direction = "ltr";

    /// <summary>The favicon of the item's feed, or null when not shown.</summary>
    public string? FaviconPath { get; }

    /// <summary>The headline as a tooltip.</summary>
    public string Tooltip => Headline;

    /// <summary>Takes a fresh copy of the item.</summary>
    /// <param name="item">The item.</param>
    public void Update(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
        // liferea's teaser is escaped for GTK's markup labels; Crea's rows show plain text.
        string teaser = System.Net.WebUtility.HtmlDecode(item.Teaser);
        Headline = item.Title.Length > 0 ? item.Title : teaser + "...";
        IsUnread = !item.IsRead;
        IsFlagged = item.IsFlagged;
        StateIcon = item.IsFlagged ? ItemStateIcon.Flagged : item.IsRead ? ItemStateIcon.None : ItemStateIcon.Unread;
        DateLabel = RelativeDateFormatter.Format(item.Time);
        Preview = teaser;
        Direction = TextDirection.Of(Headline);
        OnPropertyChanged(nameof(Tooltip));
    }
}

/// <summary>
/// Item sorting (liferea's item list sort functions): time, casefolded title, feed (parent node id)
/// or state (flag 2 + unread 1), ties broken by time, then id; reversed as the node says. The Wide
/// view sorts by time instead of title.
/// </summary>
public static class ItemSorter
{
    /// <summary>Compares two items.</summary>
    /// <param name="a">The first item.</param>
    /// <param name="b">The second item.</param>
    /// <param name="column">The sort column.</param>
    /// <param name="reversed">Whether the order is reversed (the default: newest first).</param>
    /// <param name="wide">Whether the Wide view is shown.</param>
    /// <returns>The order.</returns>
    public static int Compare(Item a, Item b, NodeSortColumn column, bool reversed, bool wide)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (wide && column == NodeSortColumn.Title)
        {
            column = NodeSortColumn.Time;
        }

        int result = column switch
        {
            NodeSortColumn.Title => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase),
            NodeSortColumn.Parent => string.CompareOrdinal(a.ParentNodeId, b.ParentNodeId),
            NodeSortColumn.State => State(a).CompareTo(State(b)),
            _ => 0,
        };
        if (result == 0)
        {
            result = Nullable.Compare(a.Time, b.Time);
        }

        if (result == 0)
        {
            result = a.Id.CompareTo(b.Id);
        }

        return reversed ? -result : result;
    }

    private static int State(Item item) => (item.IsFlagged ? 2 : 0) + (item.IsRead ? 0 : 1);
}

/// <summary>
/// The item list pane (liferea's item_list_view.c): rows in the node's sort order following the
/// item list, selection both ways, cursor moves, "next unread", sorting by the context menu.
/// Model thread.
/// </summary>
public sealed partial class ItemListViewModel : ObservableObject
{
    private readonly ItemList _itemList;
    private readonly ItemState _itemState;
    private readonly FeedList _feedList;
    private readonly FaviconStore _favicons;
    private readonly Dictionary<long, ItemRowViewModel> _rows = [];
    private readonly Action<Action> _afterInput;
    private bool _syncing;

    /// <summary>Creates the pane model and follows the item list.</summary>
    /// <param name="itemList">The item list.</param>
    /// <param name="itemState">Item state.</param>
    /// <param name="feedList">The feed list (saving sort choices).</param>
    /// <param name="favicons">The favicon cache.</param>
    /// <param name="afterInput">Runs work once the current input event is handled (<see cref="IUiServices.Post"/>); at once when null.</param>
    public ItemListViewModel(ItemList itemList, ItemState itemState, FeedList feedList, FaviconStore favicons, Action<Action>? afterInput = null)
    {
        _afterInput = afterInput ?? (static action => action());
        _itemList = itemList ?? throw new ArgumentNullException(nameof(itemList));
        _itemState = itemState ?? throw new ArgumentNullException(nameof(itemState));
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _favicons = favicons ?? throw new ArgumentNullException(nameof(favicons));
        itemList.BatchStarted += (_, _) => Clear();
        itemList.BatchEnded += (_, node) => OnPropertyChanged(nameof(DisplayedNode));
        itemList.ItemAdded += (_, item) => Add(item);
        itemList.ItemUpdated += (_, item) => Refresh(item);
        itemList.ItemRemoved += (_, id) => RemoveRow(id);
        itemList.AllItemsRemoved += (_, _) =>
        {
            Clear();
            OnPropertyChanged(nameof(DisplayedNode));
        };
        itemList.ItemSelected += (_, item) =>
        {
            _syncing = true;
            Selected = item is null ? null : _rows.GetValueOrDefault(item.Id);
            _syncing = false;
        };
    }

    /// <summary>The rows, in sort order.</summary>
    public ObservableCollection<ItemRowViewModel> Rows { get; } = [];

    /// <summary>The selected row; setting it selects (and reads) the item.</summary>
    [ObservableProperty]
    private ItemRowViewModel? _selected;

    /// <summary>Whether the Wide view is shown (title sorting becomes time sorting).</summary>
    [ObservableProperty]
    private bool _isWide;

    /// <summary>The node whose items are listed.</summary>
    public Node? DisplayedNode => _itemList.DisplayedNode;

    /// <summary>The sort column of the listed node (time when none).</summary>
    public NodeSortColumn SortColumn => DisplayedNode?.SortColumn ?? NodeSortColumn.Time;

    /// <summary>Whether the listed node sorts in reverse (newest first by default).</summary>
    public bool SortReversed => DisplayedNode?.SortReversed ?? true;

    /// <summary>Sorts by a column (the context menu's Sort entries); the choice is kept with the node.</summary>
    /// <param name="column">The column.</param>
    public void SortBy(NodeSortColumn column) => SetSort(column, SortReversed);

    /// <summary>Reverses the order (the context menu's "Reverse Order").</summary>
    public void ToggleReverse() => SetSort(SortColumn, !SortReversed);

    /// <summary>Moves the selection up or down (liferea's item_list_view_move_cursor, the f and b keys).</summary>
    /// <param name="step">+1 next, -1 previous.</param>
    /// <returns>Whether the selection moved.</returns>
    public bool MoveCursor(int step)
    {
        if (Rows.Count == 0)
        {
            return false;
        }

        int index = Selected is null ? -1 : Rows.IndexOf(Selected);
        int next = index < 0 ? 0 : index + step;
        if (next < 0 || next >= Rows.Count || next == index)
        {
            return false;
        }

        Selected = Rows[next];
        return true;
    }

    /// <summary>Selects the first row (after u and d).</summary>
    /// <returns>Whether a row was selected.</returns>
    public bool MoveCursorToFirst()
    {
        if (Rows.Count == 0)
        {
            return false;
        }

        Selected = Rows[0];
        return true;
    }

    /// <summary>The first unread row after <paramref name="startId"/>, or from the top for 0 (liferea's item_list_view_find_unread_item).</summary>
    /// <param name="startId">The item to start after, or 0.</param>
    /// <returns>The row, or null.</returns>
    public ItemRowViewModel? FindUnread(long startId)
    {
        int start = 0;
        if (startId != 0 && _rows.TryGetValue(startId, out ItemRowViewModel? from))
        {
            start = Rows.IndexOf(from) + 1;
        }

        for (int index = start; index < Rows.Count; index++)
        {
            if (Rows[index].IsUnread)
            {
                return Rows[index];
            }
        }

        return null;
    }

    /// <summary>Toggles an item's read state (middle click, Ctrl+M).</summary>
    /// <param name="row">The row.</param>
    public void ToggleRead(ItemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_itemState.Load(row.Id) is Item item)
        {
            _itemState.ToggleRead(item);
        }
    }

    /// <summary>Toggles an item's flag (clicking the state icon, Ctrl+T).</summary>
    /// <param name="row">The row.</param>
    public void ToggleFlag(ItemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_itemState.Load(row.Id) is Item item)
        {
            _itemState.ToggleFlag(item);
        }
    }

    /// <summary>
    /// Removes an item at once (Delete, "Remove Item"; liferea's itemlist_remove_item); when it was
    /// selected, the selection moves to the next row, else the previous one.
    /// </summary>
    /// <param name="row">The row.</param>
    public void Remove(ItemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_itemState.Load(row.Id) is Item item)
        {
            _itemState.Remove(item);
        }
    }

    /// <summary>
    /// A row the user selected becomes the selected item once the list has finished handling the
    /// click: selecting reads the item, which may hide the previous one (a folder hiding read items)
    /// or move rows (sorting by state), and changing the rows inside the list's own selection change
    /// crashed Avalonia when the removed row was the last one.
    /// </summary>
    partial void OnSelectedChanged(ItemRowViewModel? value)
    {
        if (_syncing || value is null)
        {
            return;
        }

        _afterInput(() =>
        {
            // Another row may have been chosen meanwhile; only the latest choice counts.
            if (Selected == value && _itemState.Load(value.Id) is Item item)
            {
                _itemList.Select(item);
            }
        });
    }

    partial void OnIsWideChanged(bool value) => Resort();

    private void SetSort(NodeSortColumn column, bool reversed)
    {
        if (DisplayedNode is Node node && node.SetSort(column, reversed))
        {
            _feedList.ScheduleSave();
            OnPropertyChanged(nameof(SortColumn));
            OnPropertyChanged(nameof(SortReversed));
            Resort();
        }
    }

    private void Clear()
    {
        _rows.Clear();
        Rows.Clear();
        _syncing = true;
        Selected = null;
        _syncing = false;
    }

    private void Add(Item item)
    {
        if (_rows.ContainsKey(item.Id))
        {
            return;
        }

        bool showFavicon = DisplayedNode is Node node && !ReferenceEquals(node.Provider, NodeProviders.Feed);
        ItemRowViewModel row = new(item, showFavicon ? _favicons.Find(item.ParentNodeId ?? string.Empty) : null);
        _rows[item.Id] = row;
        Rows.Insert(Position(item), row);
    }

    private void Refresh(Item item)
    {
        if (!_rows.TryGetValue(item.Id, out ItemRowViewModel? row))
        {
            return;
        }

        row.Update(item);
        int current = Rows.IndexOf(row);
        int target = Position(item, skip: current);
        if (target == current)
        {
            return;
        }

        // A list view may select another row while this one moves; that is not the user's choice,
        // so it must not select (and read) that row.
        ItemRowViewModel? selected = Selected;
        _syncing = true;
        Rows.Move(current, target);
        Selected = selected;
        _syncing = false;
    }

    /// <summary>Removes a row; a selected row passes the selection to the next row, else the previous one.</summary>
    private void RemoveRow(long id)
    {
        if (!_rows.Remove(id, out ItemRowViewModel? row))
        {
            return;
        }

        int index = Rows.IndexOf(row);
        ItemRowViewModel? selected = Selected;
        bool wasSelected = selected == row;
        _syncing = true;
        Rows.RemoveAt(index);
        Selected = wasSelected ? null : selected;
        _syncing = false;
        if (wasSelected)
        {
            ItemRowViewModel? neighbour = index < Rows.Count ? Rows[index] : index > 0 ? Rows[index - 1] : null;
            if (neighbour is null)
            {
                _syncing = true;
                Selected = null;
                _syncing = false;
            }
            else
            {
                Selected = neighbour;
            }
        }
    }

    private void Resort()
    {
        List<ItemRowViewModel> sorted = [.. Rows];
        sorted.Sort((a, b) => ItemSorter.Compare(a.Item, b.Item, SortColumn, SortReversed, IsWide));
        ItemRowViewModel? selected = Selected;
        _syncing = true;
        Rows.Clear();
        foreach (ItemRowViewModel row in sorted)
        {
            Rows.Add(row);
        }

        Selected = selected;
        _syncing = false;
    }

    /// <summary>Where an item belongs in the sorted rows, ignoring the row at <paramref name="skip"/> (the item's own, when it moves).</summary>
    private int Position(Item item, int skip = -1)
    {
        int low = 0;
        int high = skip < 0 ? Rows.Count : Rows.Count - 1;
        while (low < high)
        {
            int middle = (low + high) / 2;
            int index = skip >= 0 && middle >= skip ? middle + 1 : middle;
            if (ItemSorter.Compare(Rows[index].Item, item, SortColumn, SortReversed, IsWide) <= 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
