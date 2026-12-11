namespace Crea.Services;

/// <summary>
/// The items the user read, for "previous/next read item" (liferea's item_history.c): every
/// selection is appended, at most <see cref="MaxSize"/> entries, the oldest dropped first. Items
/// deleted since are skipped when going back and forth. Model thread.
/// </summary>
public sealed class ItemHistory
{
    /// <summary>The most entries kept (liferea's MAX_HISTORY_SIZE).</summary>
    public const int MaxSize = 250;

    private readonly List<long> _items = [];
    private int _current = -1;
    private long _lastId;

    /// <summary>Raised when the history or the position in it changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The entries, oldest first.</summary>
    public IReadOnlyList<long> Items => _items;

    /// <summary>Whether there is an entry after the current one.</summary>
    public bool HasNext => _items.Count > 0 && _current < _items.Count - 1;

    /// <summary>Whether there is an entry before the current one.</summary>
    public bool HasPrevious => _items.Count > 0 && _current > 0;

    /// <summary>
    /// Records a selected item (liferea's on_itemlist_selection_changed): not 0, not the last
    /// recorded one, not the current one. liferea never dropped old entries (its removal looked
    /// for the list itself); Crea drops the oldest beyond <see cref="MaxSize"/>.
    /// </summary>
    /// <param name="itemId">The selected item's id.</param>
    public void Add(long itemId)
    {
        if (itemId == 0 || itemId == _lastId || (_current >= 0 && _items[_current] == itemId))
        {
            return;
        }

        _items.Add(itemId);
        _current = _items.Count - 1;
        _lastId = itemId;
        if (_items.Count > MaxSize)
        {
            _items.RemoveAt(0);
            _current--;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Moves to the next entry that still exists (liferea's item_history_get_next).</summary>
    /// <param name="exists">Whether an item still exists.</param>
    /// <returns>The item id, or null.</returns>
    public long? Next(Func<long, bool> exists) => Move(+1, exists);

    /// <summary>Moves to the previous entry that still exists (liferea's item_history_get_previous).</summary>
    /// <param name="exists">Whether an item still exists.</param>
    /// <returns>The item id, or null.</returns>
    public long? Previous(Func<long, bool> exists) => Move(-1, exists);

    private long? Move(int step, Func<long, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        if (_current < 0)
        {
            return null;
        }

        long? found = null;
        while (found is null && (step > 0 ? HasNext : HasPrevious))
        {
            _current += step;
            if (exists(_items[_current]))
            {
                found = _items[_current];
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return found;
    }
}
