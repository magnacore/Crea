using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Services.Resources;

namespace Crea.Services;

/// <summary>
/// When subscriptions update (liferea's default_source.c and node_update_subscription): optionally
/// everything at startup, then every <see cref="AutoUpdateTick"/> the subscriptions whose interval
/// has passed while Crea is online; on request a node and everything below it; and new
/// subscriptions right away. Model thread.
/// </summary>
public sealed class FeedUpdates : IDisposable
{
    /// <summary>How often automatic updates are checked (liferea: 10 s).</summary>
    public static readonly TimeSpan AutoUpdateTick = TimeSpan.FromSeconds(10);

    private readonly FeedList _feedList;
    private readonly SubscriptionUpdater _updater;
    private readonly INetworkMonitor _network;
    private readonly IModelDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly List<Task> _running = [];
    private ITimer? _timer;

    /// <summary>Creates the coordinator.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="updater">Updates single subscriptions.</param>
    /// <param name="network">Whether Crea is online.</param>
    /// <param name="dispatcher">Runs timer work on the model thread.</param>
    /// <param name="time">The clock and timers.</param>
    public FeedUpdates(FeedList feedList, SubscriptionUpdater updater, INetworkMonitor network, IModelDispatcher dispatcher, TimeProvider time)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _updater = updater ?? throw new ArgumentNullException(nameof(updater));
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>
    /// Starts updating (liferea's default_source_start_updating): subscriptions new to Crea first,
    /// everything when <c>startup-feed-action</c> is 0, then the automatic update timer.
    /// </summary>
    /// <param name="startupFeedAction">The <c>startup-feed-action</c> setting: 0 updates all subscriptions at startup.</param>
    /// <param name="newSubscriptions">Subscriptions the feed list load reported as new.</param>
    public void Start(int startupFeedAction, IEnumerable<Node> newSubscriptions)
    {
        UpdateNew(newSubscriptions);
        if (startupFeedAction == 0)
        {
            Update(_feedList.Root, UpdateFlags.None);
        }

        _timer ??= _time.CreateTimer(_ => _dispatcher.InvokeAsync(AutoUpdate), null, AutoUpdateTick, AutoUpdateTick);
    }

    /// <summary>Updates subscriptions new to Crea right away (liferea's needsUpdate after an import).</summary>
    /// <param name="newSubscriptions">Nodes of new subscriptions.</param>
    public void UpdateNew(IEnumerable<Node> newSubscriptions)
    {
        ArgumentNullException.ThrowIfNull(newSubscriptions);
        foreach (Node node in newSubscriptions)
        {
            if (node.Subscription is Subscription subscription)
            {
                Track(_updater.UpdateAsync(subscription, UpdateFlags.None));
            }
        }
    }

    /// <summary>
    /// Updates a node and everything below it (liferea's node_update_subscription): each
    /// subscription whose feed allows an update now. The user's updates pass <see cref="UpdateFlags.PriorityHigh"/>.
    /// </summary>
    /// <param name="node">The node, or the root for everything.</param>
    /// <param name="flags">The update flags.</param>
    public void Update(Node node, UpdateFlags flags)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Subscription is Subscription subscription && UpdatePolicy.CanUpdateNow(subscription, _time.GetUtcNow()))
        {
            Track(_updater.UpdateAsync(subscription, flags));
        }

        foreach (Node child in node.Children.ToList())
        {
            Update(child, flags);
        }
    }

    /// <summary>
    /// Updates one subscription now, whatever its feed asks (liferea's subscription_update): after
    /// "Force Update", new credentials or a changed source.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="flags">The update flags.</param>
    public void UpdateNow(Subscription subscription, UpdateFlags flags)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        Track(_updater.UpdateAsync(subscription, flags));
    }

    /// <summary>One automatic update pass (liferea's default_source_auto_update): due subscriptions, only while online.</summary>
    public void AutoUpdate()
    {
        if (!_network.IsOnline)
        {
            return;
        }

        foreach (Node node in _feedList.Nodes().ToList())
        {
            if (node.Subscription is Subscription subscription)
            {
                Track(_updater.AutoUpdateAsync(subscription));
            }
        }
    }

    /// <summary>
    /// Subscribes to a source (liferea's default_source_add_subscription): a feed titled
    /// "New Subscription" is added where new nodes go and updated at once, taking the feed's title.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>The new feed node.</returns>
    public Node AddSubscription(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        Node feed = _feedList.Registry.Create(NodeProviders.Feed);
        feed.Title = ServicesText.Get("NewSubscription");
        feed.AttachSubscription(subscription);
        _feedList.AddNode(feed);
        Track(_updater.UpdateAsync(subscription, UpdateFlags.ResetTitle | UpdateFlags.PriorityHigh));
        return feed;
    }

    /// <summary>Completes when every update started so far has finished (tests and shutdown).</summary>
    /// <returns>The task.</returns>
    public Task WhenIdleAsync()
    {
        Task[] running;
        lock (_running)
        {
            running = [.. _running];
        }

        return Task.WhenAll(running);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void Track(Task update)
    {
        lock (_running)
        {
            _running.RemoveAll(static task => task.IsCompleted);
            if (!update.IsCompleted)
            {
                _running.Add(update);
            }
        }
    }
}
