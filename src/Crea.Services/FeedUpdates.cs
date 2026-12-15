using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Services.Resources;
using Crea.Services.Sources;

namespace Crea.Services;

/// <summary>
/// When subscriptions update (liferea's default_source.c and node_update_subscription): optionally
/// everything at startup, then every <see cref="AutoUpdateTick"/> the subscriptions whose interval
/// has passed while Crea is online; on request a node and everything below it; and new
/// subscriptions right away. Node sources update their own trees: passes stop at their roots and
/// hand them to <see cref="NodeSources"/>. Model thread.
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
    private readonly NodeSources? _sources;
    private readonly List<Task> _running = [];
    private ITimer? _timer;

    /// <summary>Creates the coordinator.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="updater">Updates single subscriptions.</param>
    /// <param name="network">Whether Crea is online.</param>
    /// <param name="dispatcher">Runs timer work on the model thread.</param>
    /// <param name="time">The clock and timers.</param>
    /// <param name="sources">The node sources, or null when there are none.</param>
    public FeedUpdates(FeedList feedList, SubscriptionUpdater updater, INetworkMonitor network, IModelDispatcher dispatcher, TimeProvider time, NodeSources? sources = null)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _updater = updater ?? throw new ArgumentNullException(nameof(updater));
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _sources = sources;
        sources?.UseUpdates(this);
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
    /// subscription whose feed allows an update now; a node source root is updated as a source and
    /// updates its own tree. The user's updates pass <see cref="UpdateFlags.PriorityHigh"/>.
    /// </summary>
    /// <param name="node">The node, or the root for everything.</param>
    /// <param name="flags">The update flags.</param>
    public void Update(Node node, UpdateFlags flags)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_sources?.Get(node) is not null)
        {
            _sources.Update(node, flags);
            return;
        }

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
        if (_sources?.RetriesLogin(subscription, flags) == true)
        {
            return;
        }

        Submit(subscription, flags);
    }

    /// <summary>
    /// One automatic update pass (liferea's default_source_auto_update and
    /// node_auto_update_subscription): due subscriptions, only while online; node sources decide
    /// for their own trees.
    /// </summary>
    public void AutoUpdate()
    {
        if (!_network.IsOnline)
        {
            return;
        }

        foreach (Node child in _feedList.Root.Children.ToList())
        {
            AutoUpdate(child);
        }
    }

    /// <summary>Starts an update of one subscription, without any check of its own (liferea's subscription_update).</summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="flags">The update flags.</param>
    internal void Submit(Subscription subscription, UpdateFlags flags) => Track(_updater.UpdateAsync(subscription, flags));

    /// <summary>Updates one subscription if it is due (liferea's subscription_auto_update).</summary>
    /// <param name="subscription">The subscription.</param>
    internal void AutoUpdateSubscription(Subscription subscription) => Track(_updater.AutoUpdateAsync(subscription));

    private void AutoUpdate(Node node)
    {
        if (_sources?.Get(node) is not null)
        {
            _sources.AutoUpdate(node);
            return;
        }

        if (node.Subscription is Subscription subscription)
        {
            AutoUpdateSubscription(subscription);
        }

        foreach (Node child in node.Children.ToList())
        {
            AutoUpdate(child);
        }
    }

    /// <summary>
    /// Subscribes to a source (liferea's feedlist_add_subscription and
    /// default_source_add_subscription): inside a node source that adds feeds, the source does it;
    /// otherwise a feed titled "New Subscription" is added where new nodes go (the local feed list
    /// root when that is inside a source that adds none: liferea dropped the subscription) and
    /// updated at once, taking the feed's title.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>The new feed node, or null when a node source adds it later or is not logged in yet.</returns>
    public Node? AddSubscription(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (_sources is not null && _sources.TryAddSubscription(subscription, out Node? added))
        {
            return added;
        }

        Node feed = _feedList.Registry.Create(NodeProviders.Feed);
        feed.Title = ServicesText.Get("NewSubscription");
        feed.AttachSubscription(subscription);
        if (_sources is null)
        {
            _feedList.AddNode(feed);
        }
        else
        {
            AddLocal(feed);
        }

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

    private void AddLocal(Node node)
    {
        Node parent = _sources!.LocalParentForNewNodes();
        if (parent == _feedList.ParentForNewNodes())
        {
            _feedList.AddNode(node);
        }
        else
        {
            _feedList.AddNode(node, parent);
        }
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
