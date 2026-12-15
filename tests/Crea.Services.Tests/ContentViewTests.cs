using Crea.Core.Model;
using Crea.Net;
using Crea.Parsing;
using Crea.Rendering;

namespace Crea.Services.Tests;

/// <summary>What the content pane shows (liferea's content_view.c).</summary>
public sealed class ContentViewTests : IAsyncDisposable
{
    private readonly Harness _h = new();
    private readonly RoutedFetcher _fetcher = new();
    private readonly UpdateQueue _queue;
    private readonly ItemList _itemList;
    private readonly ContentView _view;
    private readonly List<RenderedPage> _ready = [];
    private readonly List<RenderedPage> _updated = [];
    private readonly List<string> _urls = [];

    public ContentViewTests()
    {
        _queue = new UpdateQueue(_fetcher, 2, _h.Clock);
        SerialDispatcher dispatcher = new();
        ItemEnrichment enrichment = new(_h.FeedList, _queue, new FeedParser(), _h.ItemState, dispatcher);
        _itemList = new ItemList(_h.FeedList, _h.ItemState, _h.Merging, _h.Settings, _h.SearchFolders);
        _view = new ContentView(_h.FeedList, _itemList, _h.ItemState, _h.Items, enrichment, dispatcher, () => new PageOptions(PageTheme.Light));
        _view.PageReady += (_, page) => _ready.Add(page);
        _view.PageUpdated += (_, page) => _updated.Add(page);
        _view.UrlRequested += (_, url) => _urls.Add(url);
    }

    public async ValueTask DisposeAsync()
    {
        await _queue.DisposeAsync();
        _h.Dispose();
    }

    private Item AddItem(Node feed, string guid, string? link = null)
    {
        Item item = _h.AddItem(feed, guid);
        item.Link = link ?? $"https://site.example/{guid}";
        _h.Items.Save(item);
        return _h.Items.Load(item.Id)!;
    }

    [Fact]
    public async Task SelectingANodeShowsItsPageAndAnItemItsPage()
    {
        Node feed = _h.AddFeed("Planet");
        Item item = AddItem(feed, "a");

        _h.FeedList.Selected = feed;
        await _view.WhenIdleAsync();
        _itemList.Select(item);
        await _view.WhenIdleAsync();

        Assert.Equal(["node", "item"], _ready.Select(static page => page.Kind));
        Assert.Equal("Planet", _ready[0].Title);
        Assert.Equal("Title a", _ready[1].Title);
        Assert.Contains("<div class=\"feedTitle\">Planet</div>", _ready[1].Html, StringComparison.Ordinal);
        Assert.Equal(ContentView.ContentMode.Item, _view.Mode);
    }

    [Fact]
    public async Task AnItemShownAgainAfterItsNodeIsRenderedAgain()
    {
        Node feed = _h.AddFeed("Planet");
        Item item = AddItem(feed, "a");
        _h.FeedList.Selected = feed;

        _view.ShowItem(item);
        _view.ShowItem(item); // the same item: nothing new
        await _view.WhenIdleAsync();
        _view.ShowNode(feed);
        _view.ShowItem(item); // liferea skipped this one (UI bug 5)
        await _view.WhenIdleAsync();
        _view.ShowNode(feed); // and the node after an item
        await _view.WhenIdleAsync();

        Assert.Equal(["node", "item", "node", "item", "node"], _ready.Select(static page => page.Kind));
    }

    [Fact]
    public async Task ChangesToTheShownItemOrNodeRefreshThePage()
    {
        Node feed = _h.AddFeed("Planet");
        Node other = _h.AddFeed("Other");
        Item item = AddItem(feed, "a");
        _view.ShowItem(item);
        await _view.WhenIdleAsync();

        _h.ItemState.SetFlag(item, true);
        _h.ItemState.SetFlag(AddItem(other, "b"), true); // not shown: no refresh
        await _view.WhenIdleAsync();
        Assert.Equal("Title a", Assert.Single(_updated).Title);

        _view.ShowNode(feed);
        await _view.WhenIdleAsync();
        feed.Title = "Renamed";
        _h.FeedList.NodeWasUpdated(feed);
        _h.FeedList.NodeWasUpdated(other);
        await _view.WhenIdleAsync();
        Assert.Equal(2, _updated.Count);
        Assert.Equal("Renamed", _updated[1].Title);
    }

    [Fact]
    public async Task RefreshRendersTheShownPageAgainAsAnUpdate()
    {
        _view.Refresh();
        await _view.WhenIdleAsync();
        Assert.Empty(_updated);

        Node feed = _h.AddFeed("Planet");
        Item item = AddItem(feed, "a");
        _h.FeedList.Selected = feed;
        await _view.WhenIdleAsync();
        _view.Refresh();
        await _view.WhenIdleAsync();
        Assert.Equal(["node"], _updated.Select(static page => page.Kind));

        _itemList.Select(item);
        await _view.WhenIdleAsync();
        _view.Refresh();
        await _view.WhenIdleAsync();
        Assert.Equal(["node", "item"], _updated.Select(static page => page.Kind));
        Assert.Equal(2, _ready.Count);
    }

    [Fact]
    public async Task LoadItemLinkFeedsOpenTheLink()
    {
        Node feed = _h.AddFeed("Planet");
        feed.Subscription!.LoadItemLink = true;
        Item item = AddItem(feed, "a", "https://site.example/full");

        _view.ShowItem(item);
        await _view.WhenIdleAsync();

        Assert.Equal(["https://site.example/full"], _urls);
        Assert.Empty(_ready);
    }

    [Fact]
    public async Task CommentFeedsAreFetchedUnlessTheFeedIgnoresComments()
    {
        Node feed = _h.AddFeed("Planet");
        Item item = AddItem(feed, "a");
        item.Metadata.Set("commentFeedUri", "https://site.example/a/comments.xml");
        _h.Items.Save(item);

        feed.Subscription!.IgnoreComments = true;
        _view.ShowItem(_h.Items.Load(item.Id)!);
        await _view.WhenIdleAsync();
        Assert.Empty(_fetcher.Requested); // liferea fetched them anyway

        feed.Subscription.IgnoreComments = false;
        _view.ShowNode(feed);
        _view.ShowItem(_h.Items.Load(item.Id)!);
        await _view.WhenIdleAsync();
        Assert.Equal(["https://site.example/a/comments.xml"], _fetcher.Requested);
    }

    [Fact]
    public async Task TheItemPageNamesTheOtherFeedsWithTheSameItem()
    {
        Node feed = _h.AddFeed("Planet");
        Node other = _h.AddFeed("Aggregator");
        Item item = AddItem(feed, "shared");
        AddItem(other, "shared");

        _view.ShowItem(item);
        await _view.WhenIdleAsync();

        Assert.Contains("\"duplicates\":[\"Aggregator\"]", _ready.Single().Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APageForAnEarlierSelectionIsDropped()
    {
        Node feed = _h.AddFeed("Planet");
        Item first = AddItem(feed, "first");
        Item second = AddItem(feed, "second");
        HeldDispatcher held = new();
        ContentView view = new(_h.FeedList, _itemList, _h.ItemState, _h.Items, new ItemEnrichment(_h.FeedList, _queue, new FeedParser(), _h.ItemState, held), held, () => new PageOptions(PageTheme.Light));
        List<string> shown = [];
        view.PageReady += (_, page) => shown.Add(page.Title);

        view.ShowItem(first);
        view.ShowItem(second);
        await held.ReleaseWhenQueuedAsync(2);
        await view.WhenIdleAsync();

        Assert.Equal(["Title second"], shown);
    }

    /// <summary>Holds model-thread work until released, so the order of deliveries is under the test's control.</summary>
    private sealed class HeldDispatcher : Crea.Core.Threading.IModelDispatcher
    {
        private readonly List<(Action Action, TaskCompletionSource Done)> _held = [];

        public Task InvokeAsync(Action action)
        {
            TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_held)
            {
                _held.Add((action, done));
            }

            return done.Task;
        }

        /// <summary>Waits until <paramref name="count"/> deliveries wait, then runs them in order.</summary>
        public async Task ReleaseWhenQueuedAsync(int count)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(10);
            while (true)
            {
                lock (_held)
                {
                    if (_held.Count >= count)
                    {
                        break;
                    }
                }

                Assert.True(DateTime.UtcNow < end, "deliveries never queued");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            lock (_held)
            {
                foreach ((Action action, TaskCompletionSource done) in _held)
                {
                    action();
                    done.SetResult();
                }

                _held.Clear();
            }
        }
    }
}
