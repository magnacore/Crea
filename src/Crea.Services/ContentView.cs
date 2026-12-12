using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Rendering;
using Crea.Storage;

namespace Crea.Services;

/// <summary>
/// What the content pane shows (liferea's content_view.c): the selected item's page, or the
/// selected node's page, refreshed when that item or node changes. A subscription set to "load
/// item link" opens the item's link instead. Comment feeds are fetched when an item is shown,
/// unless its feed ignores comments (liferea fetched them regardless). Pages are rendered in the
/// background; a page that arrives after the selection moved on is dropped. Model thread.
/// </summary>
public sealed class ContentView
{
    private readonly FeedList _feedList;
    private readonly ItemRepository _items;
    private readonly ItemEnrichment _enrichment;
    private readonly IModelDispatcher _dispatcher;
    private readonly Func<PageOptions> _options;
    private readonly Func<Node, NodeSourceFacts?> _nodeSourceFacts;
    private readonly List<Task> _work = [];
    private long _currentItemId;
    private string? _currentNodeId;
    private int _generation;

    /// <summary>Creates the content view and follows the selection.</summary>
    /// <param name="feedList">The feed list (node selection and updates).</param>
    /// <param name="itemList">The item list (item selection).</param>
    /// <param name="itemState">Item changes.</param>
    /// <param name="items">Item storage (copies of an item in other feeds).</param>
    /// <param name="enrichment">Fetches comment feeds.</param>
    /// <param name="dispatcher">Runs work on the model thread.</param>
    /// <param name="options">The current theme and viewport.</param>
    /// <param name="nodeSourceFacts">What the node page says about a node's node source; nothing when null.</param>
    public ContentView(FeedList feedList, ItemList itemList, ItemState itemState, ItemRepository items, ItemEnrichment enrichment, IModelDispatcher dispatcher, Func<PageOptions> options, Func<Node, NodeSourceFacts?>? nodeSourceFacts = null)
    {
        _nodeSourceFacts = nodeSourceFacts ?? (static _ => null);
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _items = items ?? throw new ArgumentNullException(nameof(items));
        _enrichment = enrichment ?? throw new ArgumentNullException(nameof(enrichment));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        ArgumentNullException.ThrowIfNull(itemList);
        ArgumentNullException.ThrowIfNull(itemState);
        itemList.ItemSelected += (_, item) =>
        {
            if (item is not null)
            {
                ShowItem(item);
            }
        };
        itemState.ItemUpdated += (_, item) =>
        {
            if (Mode == ContentMode.Item && item.Id == _currentItemId)
            {
                Track(RenderItemAsync(item, update: true));
            }
        };
        feedList.NodeSelected += (_, node) =>
        {
            if (node is not null)
            {
                ShowNode(node);
            }
        };
        feedList.NodeUpdated += (_, node) =>
        {
            if (Mode == ContentMode.Node && node.Id == _currentNodeId)
            {
                Track(RenderNodeAsync(node, update: true));
            }
        };
    }

    /// <summary>What is shown.</summary>
    public enum ContentMode
    {
        /// <summary>Nothing yet.</summary>
        None,

        /// <summary>A node's page.</summary>
        Node,

        /// <summary>An item's page.</summary>
        Item,
    }

    /// <summary>Raised on the model thread with a new page to show.</summary>
    public event EventHandler<RenderedPage>? PageReady;

    /// <summary>Raised on the model thread with a fresh version of the page shown (the item or node changed); keep the scroll position.</summary>
    public event EventHandler<RenderedPage>? PageUpdated;

    /// <summary>Raised on the model thread when a web page is to be shown instead (subscriptions set to load the item link).</summary>
    public event EventHandler<string>? UrlRequested;

    /// <summary>What is shown.</summary>
    public ContentMode Mode { get; private set; }

    /// <summary>Shows an item (liferea's content_view_item_selected).</summary>
    /// <param name="item">The item.</param>
    public void ShowItem(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (Mode == ContentMode.Item && item.Id == _currentItemId)
        {
            return;
        }

        // The mode is part of the check: liferea compared ids only, so item → node → same item showed nothing (UI bug 5).
        Mode = ContentMode.Item;
        _currentItemId = item.Id;
        Node? node = _feedList.Find(item.NodeId);
        Subscription? feed = _feedList.Find(item.ParentNodeId)?.Subscription ?? node?.Subscription;
        if (feed?.IgnoreComments != true)
        {
            Track(_enrichment.RefreshCommentsAsync(item));
        }

        if (node?.Subscription?.LoadItemLink == true && item.MakeLink(node.BaseUrl) is string link)
        {
            UrlRequested?.Invoke(this, link);
            return;
        }

        Track(RenderItemAsync(item, update: false));
    }

    /// <summary>Shows a node (liferea's content_view_node_selected).</summary>
    /// <param name="node">The node.</param>
    public void ShowNode(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (Mode == ContentMode.Node && node.Id == _currentNodeId)
        {
            return;
        }

        Mode = ContentMode.Node;
        _currentNodeId = node.Id;
        Track(RenderNodeAsync(node, update: false));
    }

    /// <summary>
    /// Renders the shown item or node again as an update (<see cref="PageUpdated"/>), for a change
    /// that is not the item's or node's own: the theme or the text direction.
    /// </summary>
    public void Refresh()
    {
        switch (Mode)
        {
            case ContentMode.Item when _items.Load(_currentItemId) is Item item:
                Track(RenderItemAsync(item, update: true));
                break;
            case ContentMode.Node when _feedList.Find(_currentNodeId) is Node node:
                Track(RenderNodeAsync(node, update: true));
                break;
        }
    }

    /// <summary>Completes when every page asked for so far is delivered (tests).</summary>
    /// <returns>The task.</returns>
    public Task WhenIdleAsync()
    {
        Task[] work;
        lock (_work)
        {
            work = [.. _work];
        }

        return Task.WhenAll(work);
    }

    private async Task RenderItemAsync(Item item, bool update)
    {
        int generation = ++_generation;
        Node? feed = _feedList.Find(item.ParentNodeId);
        Node? node = _feedList.Find(item.NodeId);
        List<string> duplicates = [];
        if (item.HasValidGuid && item.SourceId is string guid)
        {
            foreach (string nodeId in _items.FindNodeIdsByGuid(guid))
            {
                if (nodeId != item.NodeId && _feedList.Find(nodeId) is Node duplicate)
                {
                    duplicates.Add(duplicate.Title);
                }
            }
        }

        ItemView view = new(WithIdentity(item.Copy(), item), feed?.Title, feed?.Subscription?.IgnoreComments == true, node?.BaseUrl, duplicates);
        PageOptions options = _options();
        RenderedPage page = await Task.Run(() => ItemPage.Render(view, options)).ConfigureAwait(false);
        await Deliver(page, generation, update).ConfigureAwait(false);
    }

    private async Task RenderNodeAsync(Node node, bool update)
    {
        int generation = ++_generation;
        PageOptions options = _options();

        // Node pages are small; rendered here, where the node may be read safely.
        RenderedPage page = NodePage.Render(new NodeView(node, node.BaseUrl, _nodeSourceFacts(node)), options);
        await Deliver(page, generation, update).ConfigureAwait(false);
    }

    private Task Deliver(RenderedPage page, int generation, bool update) => _dispatcher.InvokeAsync(() =>
    {
        if (generation != _generation)
        {
            return;
        }

        (update ? PageUpdated : PageReady)?.Invoke(this, page);
    });

    /// <summary>A copy for background rendering keeps the original's identity fields.</summary>
    private static Item WithIdentity(Item copy, Item original)
    {
        copy.Id = original.Id;
        copy.NodeId = original.NodeId;
        copy.ParentNodeId = original.ParentNodeId;
        return copy;
    }

    private void Track(Task task)
    {
        lock (_work)
        {
            _work.RemoveAll(static done => done.IsCompleted && !done.IsFaulted);
            _work.Add(task);
        }
    }
}
