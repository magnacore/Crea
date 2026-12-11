using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Storage;

namespace Crea.Services;

/// <summary>
/// The search folders and the facts their rules need, captured on the model thread so items can be
/// checked on any thread (a merge in the background).
/// </summary>
public sealed class SearchFolderSnapshot
{
    private readonly IReadOnlyList<(string Id, SearchFolderDefinition Definition)> _folders;
    private readonly IReadOnlyDictionary<string, RuleNodeFacts> _facts;

    /// <summary>Captures the search folders and node facts of a feed list.</summary>
    /// <param name="folders">Search folder ids and copies of their definitions.</param>
    /// <param name="facts">Facts of every node by id.</param>
    public SearchFolderSnapshot(IReadOnlyList<(string Id, SearchFolderDefinition Definition)> folders, IReadOnlyDictionary<string, RuleNodeFacts> facts)
    {
        _folders = folders ?? throw new ArgumentNullException(nameof(folders));
        _facts = facts ?? throw new ArgumentNullException(nameof(facts));
    }

    /// <summary>The search folders an item now does and does not belong to (liferea's vfolder_get_all_with(out)_item_id).</summary>
    /// <param name="item">The item.</param>
    /// <returns>The membership to store with the item.</returns>
    public SearchFolderMembership MembershipOf(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        List<string> matching = [];
        List<string> notMatching = [];
        foreach ((string id, SearchFolderDefinition definition) in _folders)
        {
            (Matches(definition, item) ? matching : notMatching).Add(id);
        }

        return new SearchFolderMembership(matching, notMatching);
    }

    /// <summary>Whether an item matches a search folder definition, with this snapshot's node facts.</summary>
    /// <param name="definition">The definition.</param>
    /// <param name="item">The item.</param>
    /// <returns>Whether it matches.</returns>
    public bool Matches(SearchFolderDefinition definition, Item item) =>
        SearchRules.Matches(definition, item, id => id is not null && _facts.TryGetValue(id, out RuleNodeFacts? facts) ? facts : null);
}

/// <summary>
/// Search folders (liferea's vfolder.c and vfolder_loader.c): membership is stored with every item
/// change; a search folder whose rules changed is rebuilt by scanning all items in batches of
/// <see cref="RebuildBatchSize"/> in the background.
/// </summary>
public sealed class SearchFolders
{
    /// <summary>Items checked per batch when rebuilding (liferea's VFOLDER_LOADER_BATCH_SIZE).</summary>
    public const int RebuildBatchSize = 100;

    private readonly FeedList _feedList;
    private readonly FeedListRepository _nodes;
    private readonly ItemRepository _items;
    private readonly IModelDispatcher _dispatcher;
    private readonly HashSet<Node> _rebuilding = new(ReferenceEqualityComparer.Instance);

    /// <summary>Creates the service.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="nodes">Search folder storage.</param>
    /// <param name="items">Item storage.</param>
    /// <param name="dispatcher">Runs work on the model thread.</param>
    public SearchFolders(FeedList feedList, FeedListRepository nodes, ItemRepository items, IModelDispatcher dispatcher)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _nodes = nodes ?? throw new ArgumentNullException(nameof(nodes));
        _items = items ?? throw new ArgumentNullException(nameof(items));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    /// <summary>Captures the current search folders and node facts. Model thread.</summary>
    /// <returns>The snapshot.</returns>
    public SearchFolderSnapshot Snapshot()
    {
        List<(string, SearchFolderDefinition)> folders = [];
        Dictionary<string, RuleNodeFacts> facts = new(StringComparer.Ordinal);
        foreach (Node node in _feedList.Nodes())
        {
            facts[node.Id] = RuleNodeFacts.Of(node);
            if (node.SearchFolder is SearchFolderDefinition definition)
            {
                folders.Add((node.Id, Copy(definition)));
            }
        }

        return new SearchFolderSnapshot(folders, facts);
    }

    /// <summary>The search folders an item belongs to now. Model thread.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The membership.</returns>
    public SearchFolderMembership MembershipOf(Item item) => Snapshot().MembershipOf(item);

    /// <summary>Whether a search folder is being rebuilt.</summary>
    /// <param name="searchFolder">The search folder node.</param>
    /// <returns>True while a rebuild runs.</returns>
    public bool IsRebuilding(Node searchFolder) => _rebuilding.Contains(searchFolder);

    /// <summary>
    /// Rebuilds a search folder after its rules changed (liferea's vfolder_rebuild): forgets its
    /// items, then checks every item in batches. Starts on the model thread; one rebuild per folder
    /// at a time. Counters are updated after each batch.
    /// </summary>
    /// <param name="searchFolder">The search folder node.</param>
    /// <param name="cancellationToken">Stops the rebuild.</param>
    /// <returns>Completes when the rebuild is done.</returns>
    public async Task RebuildAsync(Node searchFolder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(searchFolder);
        if (searchFolder.SearchFolder is not SearchFolderDefinition definition)
        {
            throw new ArgumentException($"Node {searchFolder.Id} is not a search folder.", nameof(searchFolder));
        }

        if (!_rebuilding.Add(searchFolder))
        {
            return;
        }

        try
        {
            string id = searchFolder.Id;
            SearchFolderSnapshot snapshot = Snapshot();
            SearchFolderDefinition rules = Copy(definition);
            _nodes.ResetSearchFolder(id);
            for (long offset = 0; ; offset += RebuildBatchSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool more = await Task.Run(() => AddBatch(id, rules, snapshot, offset), cancellationToken).ConfigureAwait(false);
                await _dispatcher.InvokeAsync(() =>
                {
                    if (searchFolder.Parent is not null)
                    {
                        _feedList.MarkRecount(searchFolder);
                        _feedList.NodeWasUpdated(searchFolder);
                    }
                }).ConfigureAwait(false);
                if (!more)
                {
                    break;
                }
            }
        }
        finally
        {
            await _dispatcher.InvokeAsync(() => _rebuilding.Remove(searchFolder)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Finds every item matching a definition that is not a stored search folder (liferea's inline
    /// search: a temporary search folder filled by the vfolder loader), in batches in the background.
    /// Starts on the model thread.
    /// </summary>
    /// <param name="definition">The rules.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The matching item ids.</returns>
    public async Task<IReadOnlyList<long>> SearchAsync(SearchFolderDefinition definition, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        SearchFolderSnapshot snapshot = Snapshot();
        SearchFolderDefinition rules = Copy(definition);
        return await Task.Run(() =>
        {
            List<long> matching = [];
            for (long offset = 0; ; offset += RebuildBatchSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<long> ids = _items.LoadIdsPage(offset, RebuildBatchSize);
                foreach (long id in ids)
                {
                    if (_items.Load(id) is Item item && snapshot.Matches(rules, item))
                    {
                        matching.Add(id);
                    }
                }

                if (ids.Count < RebuildBatchSize)
                {
                    return (IReadOnlyList<long>)matching;
                }
            }
        }, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>A copy of a definition, so background work never sees later edits.</summary>
    /// <param name="definition">The definition.</param>
    /// <returns>The copy.</returns>
    internal static SearchFolderDefinition Copy(SearchFolderDefinition definition)
    {
        SearchFolderDefinition copy = new() { AnyMatch = definition.AnyMatch, UnreadOnly = definition.UnreadOnly, TotalCount = definition.TotalCount };
        foreach (SearchRule rule in definition.Rules)
        {
            copy.Rules.Add(rule);
        }

        return copy;
    }

    private bool AddBatch(string searchFolderId, SearchFolderDefinition rules, SearchFolderSnapshot snapshot, long offset)
    {
        IReadOnlyList<long> ids = _items.LoadIdsPage(offset, RebuildBatchSize);
        List<Item> matching = [];
        foreach (long itemId in ids)
        {
            if (_items.Load(itemId) is Item item && snapshot.Matches(rules, item))
            {
                matching.Add(item);
            }
        }

        _nodes.AddToSearchFolder(searchFolderId, matching);
        return ids.Count == RebuildBatchSize;
    }
}
