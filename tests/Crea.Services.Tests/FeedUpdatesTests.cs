using System.Text;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Parsing;

namespace Crea.Services.Tests;

/// <summary>A fetcher answering by URL (404 otherwise), recording requests.</summary>
internal sealed class RoutedFetcher : IUpdateFetcher
{
    public Dictionary<string, Func<UpdateRequest, UpdateResult>> Routes { get; } = [];

    public List<UpdateRequest> Requests { get; } = [];

    /// <summary>When set, every answer waits for it (a test looks at the state before the download lands).</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<string> Requested
    {
        get
        {
            lock (Requests)
            {
                return [.. Requests.Select(static request => request.Source)];
            }
        }
    }

    public void Serve(string url, string body, string contentType = "application/rss+xml") =>
        Routes[url] = request => new UpdateResult { Source = request.Source, HttpStatus = 200, ContentType = contentType, Data = Encoding.UTF8.GetBytes(body) };

    public async Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(request);
        }

        if (Gate is TaskCompletionSource gate)
        {
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        }

        return Routes.TryGetValue(request.Source, out Func<UpdateRequest, UpdateResult>? route)
            ? route(request)
            : new UpdateResult { Source = request.Source, HttpStatus = 404, Data = [] };
    }
}

/// <summary>When subscriptions update (liferea's default_source.c and node_update_subscription).</summary>
public sealed class FeedUpdatesTests : IAsyncDisposable
{
    private readonly Harness _h = new();
    private readonly RoutedFetcher _fetcher = new();
    private readonly NetworkMonitor _network = new(watchSystem: false);
    private readonly UpdatePreferences _preferences = new() { DefaultUpdateInterval = 60 };
    private readonly UpdateQueue _queue;
    private readonly SubscriptionUpdater _updater;
    private readonly FeedUpdates _updates;

    public FeedUpdatesTests()
    {
        _queue = new UpdateQueue(_fetcher, 2, _h.Clock);
        _updater = new SubscriptionUpdater(_queue, new FeedParser(), InlineModelDispatcher.Instance, _preferences, _network, _h.Clock);
        _updates = new FeedUpdates(_h.FeedList, _updater, _network, InlineModelDispatcher.Instance, _h.Clock);
    }

    public async ValueTask DisposeAsync()
    {
        _updates.Dispose();
        await _queue.DisposeAsync();
        _network.Dispose();
        _h.Dispose();
    }

    [Fact]
    public async Task StartupUpdatesNewSubscriptionsAndEverythingWhenConfigured()
    {
        Node folder = _h.AddFolder("Folder");
        Node a = _h.AddFeed("A", folder);
        Node b = _h.AddFeed("B");

        _updates.Start(startupFeedAction: 1, newSubscriptions: [b]);
        await _updates.WhenIdleAsync();
        Assert.Equal([b.Subscription!.Source!], _fetcher.Requested);

        _fetcher.Requests.Clear();
        _h.Clock.Advance(FeedUpdates.AutoUpdateTick); // the first automatic pass: a was never updated, b just was
        await _updates.WhenIdleAsync();
        Assert.Equal([a.Subscription!.Source!], _fetcher.Requested);
    }

    [Fact]
    public async Task UpdateNowIgnoresTheFeedsBackOffButUpdateDoesNot()
    {
        Node feed = _h.AddFeed("A");
        feed.Subscription!.UpdateState.Ttl = 60;
        feed.Subscription.UpdateState.LastPoll = _h.Clock.GetUtcNow();

        _updates.Update(feed, UpdateFlags.PriorityHigh);
        await _updates.WhenIdleAsync();
        Assert.Empty(_fetcher.Requested);

        _updates.UpdateNow(feed.Subscription, UpdateFlags.PriorityHigh);
        await _updates.WhenIdleAsync();
        Assert.Equal([feed.Subscription.Source!], _fetcher.Requested);
    }

    [Fact]
    public async Task StartupFeedActionZeroUpdatesEverythingAtOnce()
    {
        _h.AddFeed("A", _h.AddFolder("Folder"));
        _h.AddFeed("B");

        _updates.Start(startupFeedAction: 0, newSubscriptions: []);
        await _updates.WhenIdleAsync();

        Assert.Equal(2, _fetcher.Requested.Count);
    }

    [Fact]
    public async Task AutomaticUpdatesWaitForTheIntervalAndTheNetwork()
    {
        Node feed = _h.AddFeed("Feed");
        feed.Subscription!.UpdateState.LastPoll = _h.Clock.GetUtcNow();
        _updates.Start(1, []);

        _h.Clock.Advance(TimeSpan.FromMinutes(30));
        await _updates.WhenIdleAsync();
        Assert.Empty(_fetcher.Requested);

        _network.SetOnline(false);
        _h.Clock.Advance(TimeSpan.FromMinutes(31));
        await _updates.WhenIdleAsync();
        Assert.Empty(_fetcher.Requested);

        _network.SetOnline(true);
        _h.Clock.Advance(FeedUpdates.AutoUpdateTick);
        await _updates.WhenIdleAsync();
        Assert.Single(_fetcher.Requested);
    }

    [Fact]
    public async Task UpdatingANodeUpdatesWhatIsBelowItWhenTheFeedAllows()
    {
        Node folder = _h.AddFolder("Folder");
        Node a = _h.AddFeed("A", folder);
        Node b = _h.AddFeed("B", folder);
        Node outside = _h.AddFeed("Outside");
        b.Subscription!.UpdateState.Ttl = 120;
        b.Subscription.UpdateState.LastPoll = _h.Clock.GetUtcNow();

        _updates.Update(folder, UpdateFlags.PriorityHigh);
        await _updates.WhenIdleAsync();

        Assert.Equal([a.Subscription!.Source!], _fetcher.Requested); // b's ttl has not passed (liferea checks it for manual updates too)
        Assert.DoesNotContain(outside.Subscription!.Source!, _fetcher.Requested);
    }

    [Fact]
    public async Task SubscribingAddsAFeedAndTakesItsTitle()
    {
        _fetcher.Serve("https://new.example/feed", "<rss version=\"2.0\"><channel><title>The Feed</title><item><title>x</title></item></channel></rss>");
        Node folder = _h.AddFolder("Folder");
        _h.FeedList.Selected = folder;

        // The download waits until the placeholder title was seen: under load it could land first.
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fetcher.Gate = gate;
        Node feed;
        try
        {
            feed = Assert.IsType<Node>(_updates.AddSubscription(new Subscription("https://new.example/feed")));
            Assert.Equal("New Subscription", feed.Title);
            Assert.Equal(folder, feed.Parent);
        }
        finally
        {
            gate.TrySetResult();
        }

        await _updates.WhenIdleAsync();

        Assert.Equal("The Feed", feed.Title);
    }
}
