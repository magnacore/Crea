using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Parsing;
using Crea.Storage;

namespace Crea.Services;

/// <summary>What a merge stored.</summary>
/// <param name="Node">The node merged into.</param>
/// <param name="NewItems">The items new to the node, as stored.</param>
/// <param name="UpdatedItems">Existing items that changed.</param>
/// <param name="DroppedItemIds">Items deleted to respect the cache limit.</param>
public sealed record MergeOutcome(Node Node, IReadOnlyList<Item> NewItems, IReadOnlyList<Item> UpdatedItems, IReadOnlyList<long> DroppedItemIds);

/// <summary>
/// Stores what a subscription update brought (liferea's feed_process_update_result,
/// itemset_merge_items and the persisting half of subscription_process_update_result). The merge
/// itself runs in the background against the database; counters, events and follow-up work
/// (HTML5 enrichment, enclosure downloads) happen on the model thread.
/// </summary>
public sealed class ItemMerging
{
    private readonly FeedList _feedList;
    private readonly ItemRepository _items;
    private readonly FeedListRepository _nodes;
    private readonly SearchFolders _searchFolders;
    private readonly IModelDispatcher _dispatcher;
    private readonly Func<int> _defaultMaxItems;
    private readonly Func<Node, bool> _syncsItemState;

    /// <summary>Creates the service.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="items">Item storage.</param>
    /// <param name="nodes">Node and subscription storage.</param>
    /// <param name="searchFolders">Search folder membership.</param>
    /// <param name="dispatcher">Runs work on the model thread.</param>
    /// <param name="defaultMaxItems">Reads the <c>maxitemcount</c> setting.</param>
    /// <param name="syncsItemState">Whether a node belongs to a node source that syncs read and flag state (its downloads may change them); none when null.</param>
    public ItemMerging(FeedList feedList, ItemRepository items, FeedListRepository nodes, SearchFolders searchFolders, IModelDispatcher dispatcher, Func<int> defaultMaxItems, Func<Node, bool>? syncsItemState = null)
    {
        _syncsItemState = syncsItemState ?? (static _ => false);
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _items = items ?? throw new ArgumentNullException(nameof(items));
        _nodes = nodes ?? throw new ArgumentNullException(nameof(nodes));
        _searchFolders = searchFolders ?? throw new ArgumentNullException(nameof(searchFolders));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _defaultMaxItems = defaultMaxItems ?? throw new ArgumentNullException(nameof(defaultMaxItems));
    }

    /// <summary>Raised on the model thread after new items were stored for a subscription with HTML5 extraction on: fetch their articles.</summary>
    public event EventHandler<MergeOutcome>? EnrichmentWanted;

    /// <summary>Raised on the model thread with an enclosure URL of a new item, for subscriptions that download enclosures automatically.</summary>
    public event EventHandler<string>? EnclosureDownloadWanted;

    /// <summary>
    /// Raised on the model thread after an update that brought new items or failed (liferea's
    /// node-updated from subscription_process_update_result): the node, the new item count, and
    /// whether it failed.
    /// </summary>
    public event EventHandler<(Node Node, int NewItems, bool Failed)>? SubscriptionUpdated;

    /// <summary>Raised on the model thread after a merge was stored.</summary>
    public event EventHandler<MergeOutcome>? Merged;

    /// <summary>
    /// Handles <see cref="SubscriptionUpdater.Updated"/>: merges parsed items, then saves the
    /// subscription and node, recounts and reports new items. Model thread.
    /// </summary>
    /// <param name="update">The update.</param>
    /// <returns>Completes when everything is stored.</returns>
    public async Task OnUpdatedAsync(SubscriptionUpdatedEventArgs update)
    {
        ArgumentNullException.ThrowIfNull(update);
        Subscription subscription = update.Subscription;
        if (subscription.Node is not Node node || node.Parent is null)
        {
            return; // removed meanwhile
        }

        MergeOutcome? outcome = null;
        if (update.Parse is FeedParseResult parse)
        {
            MergeOptions options = new(
                CacheLimit.MaxItems(subscription.CacheLimit, _defaultMaxItems(), parse.Items.Count),
                AllowUpdates: parse.IsValidXml,
                AllowStateChanges: _syncsItemState(node), // liferea's NODE_SOURCE_CAPABILITY_ITEM_STATE_SYNC
                MarkAsRead: subscription.MarkAsRead);
            SearchFolderSnapshot snapshot = _searchFolders.Snapshot();
            string nodeId = node.Id;
            outcome = await Task.Run(() => Merge(node, nodeId, parse.Items, options, snapshot)).ConfigureAwait(false);
        }

        await _dispatcher.InvokeAsync(() => Finish(subscription, node, outcome)).ConfigureAwait(false);
    }

    /// <summary>The database half of a merge (any thread).</summary>
    private MergeOutcome Merge(Node node, string nodeId, IReadOnlyList<Item> incoming, MergeOptions options, SearchFolderSnapshot snapshot)
    {
        List<Item> existing = [];
        foreach (long id in _items.LoadIds(nodeId))
        {
            if (_items.Load(id) is Item item)
            {
                existing.Add(item);
            }
        }

        MergePlan plan = ItemMerger.Merge(existing, incoming, options);
        foreach (Item item in plan.NewItems)
        {
            item.NodeId = nodeId;
            item.ParentNodeId ??= nodeId;

            // An item already known from another feed (same guid) arrives read. liferea set this
            // after storing the item and never stored it again, so the item stayed unread.
            if (item.HasValidGuid && item.SourceId is string guid && _items.FindIdsByGuid(guid).Count > 0)
            {
                item.IsRead = true;
            }

            _items.Save(item, snapshot.MembershipOf(item));
        }

        foreach (Item item in plan.UpdatedItems)
        {
            _items.Save(item, snapshot.MembershipOf(item));
        }

        foreach (Item item in plan.DroppedItems)
        {
            _items.Remove(item.Id);
        }

        return new MergeOutcome(node, plan.NewItems, plan.UpdatedItems, [.. plan.DroppedItems.Select(static item => item.Id)]);
    }

    /// <summary>The model-thread half: save the subscription, recount, report (liferea's steps 3 and 4).</summary>
    private void Finish(Subscription subscription, Node node, MergeOutcome? outcome)
    {
        if (node.Parent is null)
        {
            return;
        }

        _nodes.SaveSubscription(node);
        _nodes.SaveNode(node);
        _feedList.MarkSearchFoldersForRecount();
        _feedList.MarkRecount(node);
        int newCount = outcome?.NewItems.Count ?? 0;
        if (subscription.Error != FetchError.None || newCount > 0)
        {
            // The unread count is needed to cap the new item count.
            _feedList.FlushRecounts();
            _feedList.AddNewItems(newCount);
            _feedList.NodeWasUpdated(node);
            SubscriptionUpdated?.Invoke(this, (node, newCount, subscription.Error != FetchError.None));
        }

        if (outcome is null)
        {
            return;
        }

        if (outcome.NewItems.Count > 0 && subscription.Html5Extract)
        {
            EnrichmentWanted?.Invoke(this, outcome);
        }

        if (subscription.AutoDownloadEnclosures)
        {
            foreach (Enclosure enclosure in outcome.NewItems.SelectMany(static item => item.Enclosures))
            {
                EnclosureDownloadWanted?.Invoke(this, enclosure.Url);
            }
        }

        Merged?.Invoke(this, outcome);
    }
}
