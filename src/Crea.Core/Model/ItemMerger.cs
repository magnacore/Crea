namespace Crea.Core.Model;

/// <summary>How a downloaded feed is merged into a node's items.</summary>
/// <param name="MaxItems">How many items the node keeps (<see cref="CacheLimit.MaxItems"/>); flagged items are kept beyond it.</param>
/// <param name="AllowUpdates">Whether existing items may take new content (the parse was valid XML).</param>
/// <param name="AllowStateChanges">Whether the feed carries read and flag states to take over (remote sources that sync item state).</param>
/// <param name="MarkAsRead">Whether new items arrive read (the subscription's "mark downloaded items as read").</param>
public sealed record MergeOptions(int MaxItems, bool AllowUpdates, bool AllowStateChanges, bool MarkAsRead);

/// <summary>What a merge changed; the caller saves it.</summary>
public sealed class MergePlan
{
    /// <summary>Items new to the node, in the order to save them (bottom of the feed first, so later items get later ids).</summary>
    public required IReadOnlyList<Item> NewItems { get; init; }

    /// <summary>Existing items that took new content or state.</summary>
    public required IReadOnlyList<Item> UpdatedItems { get; init; }

    /// <summary>Existing items to delete because the node holds more than it keeps (never flagged ones).</summary>
    public required IReadOnlyList<Item> DroppedItems { get; init; }
}

/// <summary>
/// Merges downloaded items into a node's items (liferea's itemset_merge_items). Pure: it changes
/// only the items it is given and reports what to save. The steps, in liferea's order:
/// <list type="number">
/// <item>raise the limit when flagged items would leave no room for the download;</item>
/// <item>cut the download to the limit, so items beyond it are not added and dropped every time;</item>
/// <item>merge bottom to top: an item is known if its guid matches, or, without guids, if neither
/// title nor description differ; known items take new state (sync sources) and content;</item>
/// <item>drop the oldest unflagged items beyond the limit.</item>
/// </list>
/// </summary>
public static class ItemMerger
{
    /// <summary>Plans the merge.</summary>
    /// <param name="existing">The node's items.</param>
    /// <param name="incoming">The downloaded items, in feed order (top first).</param>
    /// <param name="options">Limits and permissions.</param>
    /// <returns>What to save.</returns>
    public static MergePlan Merge(IReadOnlyList<Item> existing, IReadOnlyList<Item> incoming, MergeOptions options)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(options);

        int length = incoming.Count;
        int max = options.MaxItems;
        int flagCount = existing.Count(static item => item.IsFlagged);

        // 1. Make room for the new items in a cache full of flagged ones. Not when the download
        // alone exceeds the limit, or large feeds would never drop anything.
        if (length < max && max - length < flagCount)
        {
            max = flagCount + length;
        }

        // 2. Never take more than the limit from one download.
        IReadOnlyList<Item> candidates = length > max ? [.. incoming.Take(max)] : incoming;

        // 3. Merge bottom to top, so the top item ends up newest.
        List<Item> items = [.. existing];
        List<Item> added = [];
        List<Item> updated = [];
        Dictionary<Item, long> mergeOrder = new(ReferenceEqualityComparer.Instance);
        long nextOrder = existing.Count == 0 ? 1 : existing.Max(static item => item.Id) + 1;
        for (int index = candidates.Count - 1; index >= 0; index--)
        {
            Item item = candidates[index];
            if (options.MarkAsRead)
            {
                item.IsRead = true;
            }

            Item? known = FindKnown(items, item, options.AllowStateChanges, out bool equal);
            if (known is null)
            {
                added.Add(item);
                items.Insert(0, item);
                mergeOrder[item] = nextOrder++;
            }
            else if (!equal && options.AllowUpdates)
            {
                known.ReplaceContent(item);
                if (options.AllowStateChanges)
                {
                    // Sync sources never make a read item unread again.
                    if (!known.IsRead && item.IsRead)
                    {
                        known.IsRead = true;
                    }

                    known.IsFlagged = item.IsFlagged;
                }

                if (!mergeOrder.ContainsKey(known) && !updated.Contains(known))
                {
                    updated.Add(known);
                }
            }
        }

        // 4. Drop the oldest unflagged items beyond the limit.
        int toBeDropped = Math.Max(0, items.Count - max);
        List<Item> dropped = [];
        if (toBeDropped > 0)
        {
            IEnumerable<Item> oldestFirst = items
                .OrderBy(item => item.Time ?? DateTimeOffset.MinValue)
                .ThenBy(item => mergeOrder.TryGetValue(item, out long order) ? order : item.Id);
            foreach (Item item in oldestFirst)
            {
                if (toBeDropped == 0)
                {
                    break;
                }

                if (!item.IsFlagged)
                {
                    dropped.Add(item);
                    toBeDropped--;
                }
            }
        }

        HashSet<Item> droppedSet = new(dropped, ReferenceEqualityComparer.Instance);
        return new MergePlan
        {
            NewItems = [.. added.Where(item => !droppedSet.Contains(item))],
            UpdatedItems = [.. updated.Where(item => !droppedSet.Contains(item))],
            DroppedItems = [.. dropped.Where(item => !mergeOrder.ContainsKey(item))],
        };
    }

    /// <summary>liferea's itemset_generic_merge_check: finds the known version of <paramref name="item"/>.</summary>
    private static Item? FindKnown(List<Item> items, Item item, bool allowStateChanges, out bool equal)
    {
        equal = false;
        foreach (Item old in items)
        {
            // An item with a guid never matches one without.
            if ((old.SourceId is null) != (item.SourceId is null))
            {
                continue;
            }

            if (old.SourceId is null)
            {
                bool titleDiffers = !string.Equals(old.Title, item.Title, StringComparison.Ordinal);
                bool descriptionDiffers = old.Description is not null && item.Description is not null
                    && !string.Equals(old.Description, item.Description, StringComparison.Ordinal);
                if (!titleDiffers && !descriptionDiffers)
                {
                    equal = true;
                    return old;
                }

                continue;
            }

            if (string.Equals(old.SourceId, item.SourceId, StringComparison.Ordinal))
            {
                equal = !allowStateChanges || (old.IsRead == item.IsRead && old.IsFlagged == item.IsFlagged);
                return old;
            }
        }

        return null;
    }
}
