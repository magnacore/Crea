using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net.Fetching;
using Crea.Parsing;
using Crea.Net.Resources;

namespace Crea.Net;

/// <summary>Downloads a subscription's favicon (liferea's subscription_icon_update).</summary>
public interface IFaviconUpdater
{
    /// <summary>Starts downloading the favicon in the background. Called on the model thread.</summary>
    /// <param name="subscription">The subscription.</param>
    void Start(Subscription subscription);
}

/// <summary>A subscription and the update flags it was updated with.</summary>
/// <param name="Subscription">The subscription.</param>
/// <param name="Flags">The flags of the update.</param>
public class SubscriptionEventArgs(Subscription Subscription, UpdateFlags Flags) : EventArgs
{
    /// <summary>The subscription.</summary>
    public Subscription Subscription { get; } = Subscription;

    /// <summary>The flags of the update.</summary>
    public UpdateFlags Flags { get; } = Flags;
}

/// <summary>A finished update, applied to the subscription; the feed list merges and saves it.</summary>
/// <param name="Subscription">The updated subscription.</param>
/// <param name="Flags">The flags of the update.</param>
/// <param name="Parse">The parse result when new data was parsed (its items still need merging), else null.</param>
public sealed class SubscriptionUpdatedEventArgs(Subscription Subscription, UpdateFlags Flags, FeedParseResult? Parse)
    : SubscriptionEventArgs(Subscription, Flags)
{
    /// <summary>The parse result when a feed was parsed (its items are to be merged), else null.</summary>
    public FeedParseResult? Parse { get; } = Parse;
}

/// <summary>
/// Updates subscriptions (liferea's subscription_update, subscription_auto_update and
/// subscription_process_update_result): checks the update rules, queues the download, parses it in
/// the background and applies the outcome to the subscription on the model thread. It then raises
/// <see cref="Updated"/>, after which the feed list merges the items and saves the subscription.
/// Call its methods on the model thread.
/// </summary>
public sealed class SubscriptionUpdater
{
    /// <summary>How often a favicon is downloaded again (liferea's ONE_MONTH_MICROSECONDS, 31 days).</summary>
    public static readonly TimeSpan FaviconInterval = TimeSpan.FromDays(31);

    private readonly UpdateQueue _queue;
    private readonly FeedParser _parser;
    private readonly IModelDispatcher _dispatcher;
    private readonly UpdatePreferences _preferences;
    private readonly INetworkMonitor _network;
    private readonly TimeProvider _time;
    private readonly IFaviconUpdater? _favicons;
    private readonly Dictionary<Subscription, object> _running = new(ReferenceEqualityComparer.Instance);
    private readonly Lock _runningLock = new();

    /// <summary>Creates the updater.</summary>
    /// <param name="queue">The update queue.</param>
    /// <param name="parser">The feed parser.</param>
    /// <param name="dispatcher">Runs work on the model thread.</param>
    /// <param name="preferences">The update preferences.</param>
    /// <param name="network">Whether Crea is online.</param>
    /// <param name="time">The clock.</param>
    /// <param name="favicons">Downloads favicons monthly, or null for none.</param>
    public SubscriptionUpdater(
        UpdateQueue queue,
        FeedParser parser,
        IModelDispatcher dispatcher,
        UpdatePreferences preferences,
        INetworkMonitor network,
        TimeProvider time,
        IFaviconUpdater? favicons = null)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _parser = parser ?? throw new ArgumentNullException(nameof(parser));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _favicons = favicons;
    }

    /// <summary>Raised on the model thread after an update was applied to its subscription.</summary>
    public event EventHandler<SubscriptionUpdatedEventArgs>? Updated;

    /// <summary>Raised on the model thread with a message for the user (liferea's shell toasts).</summary>
    public event EventHandler<string>? Notification;

    /// <summary>Raised on the model thread when the server asked for credentials (HTTP 401): the app shows the authentication dialog.</summary>
    public event EventHandler<SubscriptionEventArgs>? AuthRequired;

    /// <summary>The node sources' say over updates (login gate, trust, subscription types); null for plain feeds only.</summary>
    public ISubscriptionPolicy? Policy { get; set; }

    /// <summary>Whether an update of <paramref name="subscription"/> is running.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>Whether it is being updated.</returns>
    public bool IsUpdating(Subscription subscription)
    {
        lock (_runningLock)
        {
            return _running.ContainsKey(subscription);
        }
    }

    /// <summary>
    /// Updates a subscription if it can be updated (liferea's subscription_update). The user's own
    /// updates pass <see cref="UpdateFlags.PriorityHigh"/>, and are told why one cannot run.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="flags">The update flags.</param>
    /// <returns>Completes when the update was applied, refused or cancelled; when it discovered a feed link, after that feed's update too.</returns>
    public async Task UpdateAsync(Subscription subscription, UpdateFlags flags)
    {
        ArgumentNullException.ThrowIfNull(subscription);

        // liferea's subscription_can_be_updated: a feed of an account that is not logged in waits
        // silently (the source updates it once the login succeeds).
        if (Policy?.MayUpdate(subscription) == false && !IsUpdating(subscription))
        {
            return;
        }

        UpdateRefusal refusal = UpdatePolicy.CheckCanBeUpdated(subscription, flags, IsUpdating(subscription));
        if (refusal != UpdateRefusal.None)
        {
            if (flags.HasFlag(UpdateFlags.PriorityHigh))
            {
                string? message = refusal switch
                {
                    UpdateRefusal.AlreadyRunning => "AlreadyUpdating",
                    UpdateRefusal.Discontinued => "WasDiscontinued",
                    UpdateRefusal.InvalidSource => "InvalidSubscriptionSource",
                    _ => null,
                };
                if (message is not null)
                {
                    Notify(message, subscription);
                }
            }

            return;
        }

        ISubscriptionType? type = Policy?.TypeOf(subscription);
        UpdateRequest? prepared = CreateRequest(subscription);
        if (Policy?.IsTrusted(subscription) == false)
        {
            prepared = prepared with { AllowLocalSources = false, AllowCommands = false };
        }

        if (type is not null)
        {
            prepared = type.Prepare(subscription, prepared);
            if (prepared is null)
            {
                return;
            }
        }

        UpdateRequest request = prepared;
        object run = new();
        lock (_runningLock)
        {
            _running[subscription] = run;
        }

        subscription.UpdateState.LastPoll = _time.GetUtcNow();
        MetadataList metadata = subscription.Metadata.Copy();
        int discoveryTries = subscription.AutoDiscoveryTries;

        UpdateResult result;
        FeedParseResult? parse;
        try
        {
            result = await _queue.SubmitAsync(subscription, request, flags).ConfigureAwait(false);
            parse = type is null && IsProcessable(result) ? Parse(result, request.Source, metadata, discoveryTries) : null;
        }
        catch (OperationCanceledException)
        {
            EndRun(subscription, run);
            return;
        }

        // liferea's feed_parse: a feed link found on an HTML page is subscribed instead and updated
        // at once, so the follow-up starts on the model thread too.
        Task followUp = Task.CompletedTask;
        await _dispatcher.InvokeAsync(() =>
        {
            if (EndRun(subscription, run) && Apply(subscription, request, result, parse, flags, type, metadata))
            {
                followUp = UpdateAsync(subscription, UpdateFlags.ResetTitle);
            }
        }).ConfigureAwait(false);
        await followUp.ConfigureAwait(false);
    }

    /// <summary>
    /// Updates a subscription if an automatic update is due (liferea's subscription_auto_update):
    /// Crea is online, the feed's minimum interval has passed, and so has the update interval.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="flags">The update flags.</param>
    /// <returns>Completes when the update, if any, is done.</returns>
    public Task AutoUpdateAsync(Subscription subscription, UpdateFlags flags = UpdateFlags.None)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (!_network.IsOnline || !UpdatePolicy.IsAutoUpdateDue(subscription, _preferences.DefaultUpdateInterval, _time.GetUtcNow()))
        {
            return Task.CompletedTask;
        }

        return UpdateAsync(subscription, flags);
    }

    /// <summary>Cancels a running update (liferea's subscription_cancel_update); its result is dropped.</summary>
    /// <param name="subscription">The subscription.</param>
    public void Cancel(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        bool wasRunning;
        lock (_runningLock)
        {
            wasRunning = _running.Remove(subscription);
        }

        if (wasRunning)
        {
            _queue.CancelByOwner(subscription);
        }
    }

    /// <summary>The request for a subscription: its source, validators, options and filter; commands allowed.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>The request.</returns>
    internal static UpdateRequest CreateRequest(Subscription subscription) =>
        new(subscription.Source ?? throw new InvalidOperationException("The subscription has no source."))
        {
            LastModified = subscription.UpdateState.LastModified,
            ETag = subscription.UpdateState.ETag,
            Cookies = subscription.UpdateState.Cookies,
            Username = subscription.UpdateOptions.Username,
            Password = subscription.UpdateOptions.Password,
            DontUseProxy = subscription.UpdateOptions.DontUseProxy,
            FilterCommand = subscription.FilterCommand,
            AllowCommands = true,
        };

    /// <summary>
    /// The parse started from the metadata as it was before the download; keys changed meanwhile
    /// (a node source's sync state) keep their new values instead of being reset by the parse.
    /// liferea copied the metadata after the download, so it had no such window.
    /// </summary>
    private static void KeepChangesMadeMeanwhile(MetadataList before, MetadataList now, MetadataList parsed)
    {
        foreach (string key in now.Keys.Concat(before.Keys).Distinct(StringComparer.Ordinal).ToList())
        {
            if (!now.GetValues(key).SequenceEqual(before.GetValues(key), StringComparer.Ordinal))
            {
                parsed.SetValues(key, now.GetValues(key));
            }
        }
    }

    private static bool IsProcessable(UpdateResult result) =>
        result.HttpStatus is not 304 and < 400 && result.Data is not null && result.FilterErrors is null && result.UpdateError is null;

    private FeedParseResult Parse(UpdateResult result, string source, MetadataList metadata, int discoveryTries) =>
        _parser.Parse(new FeedParseRequest(FeedText.Decode(result.Data ?? []), source, metadata, discoveryTries));

    private bool EndRun(Subscription subscription, object run)
    {
        lock (_runningLock)
        {
            if (_running.TryGetValue(subscription, out object? current) && ReferenceEquals(current, run))
            {
                _running.Remove(subscription);
                return true;
            }

            return false;
        }
    }

    /// <summary>Applies a download to the subscription (liferea's subscription_process_update_result). Model thread.</summary>
    /// <returns>Whether a discovered feed link is to be updated next.</returns>
    private bool Apply(Subscription subscription, UpdateRequest request, UpdateResult result, FeedParseResult? parse, UpdateFlags flags, ISubscriptionType? type, MetadataList before)
    {
        Node? node = subscription.Node;
        int status = result.HttpStatus;

        // 1. Preprocessing: a permanent redirect changes the source.
        if (result.PermanentRedirect is string moved && !string.Equals(moved, request.Source, StringComparison.Ordinal))
        {
            subscription.SetSource(moved);
            Notify("UrlChangedPermanently", subscription);
        }

        bool processing = false;
        if (status == 304)
        {
            SetAvailable(node, true);
            Notify("NotChanged", subscription);
        }
        else if (status >= 400 || result.Data is null)
        {
            subscription.Error = FetchError.Net;
            SetAvailable(node, false);
            if (status == 401)
            {
                subscription.Error = FetchError.Auth;
                if (type?.Unauthorized(subscription) != true)
                {
                    AuthRequired?.Invoke(this, new SubscriptionEventArgs(subscription, flags));
                }
            }

            if (status == 410)
            {
                subscription.IsDiscontinued = true;
                Notify("Discontinued", subscription);
            }
        }
        else if (result.FilterErrors is not null || result.UpdateError is not null)
        {
            SetAvailable(node, false);
            subscription.Error = FetchError.Net;
        }
        else
        {
            processing = type is not null || parse is not null;
        }

        subscription.FilterError = result.FilterErrors;
        subscription.UpdateError = result.UpdateError;
        subscription.HttpErrorCode = status;
        subscription.HttpError = status is >= 200 and < 400 ? null : HttpStatusText.Describe(status);

        // 2. The parse result.
        bool follow = false;
        FeedParseResult? toMerge = null;
        if (processing)
        {
            if (type is not null)
            {
                subscription.Error = FetchError.None;
                toMerge = type.Process(subscription, result, flags);
            }
            else if (parse is not null)
            {
                KeepChangesMadeMeanwhile(before, subscription.Metadata, parse.Metadata);
                follow = ApplyParse(subscription, node, parse, flags);
                toMerge = !follow && parse.Success ? parse : null;
            }

            // 3. The favicon, monthly, once the parse gave the homepage to look at.
            DateTimeOffset lastFavicon = subscription.UpdateState.LastFaviconPoll ?? DateTimeOffset.MinValue;
            if (_favicons is not null && _time.GetUtcNow() > lastFavicon + FaviconInterval)
            {
                _favicons.Start(subscription);
            }
        }

        // 4. What the server said about the next request. Validators of a page whose feed link is
        // followed belong to that page, not to the feed, and are not kept.
        if (status < 400 && !follow)
        {
            subscription.UpdateState.MaxAgeMinutes = result.MaxAgeMinutes > 0 ? result.MaxAgeMinutes : -1;
            subscription.UpdateState.ETag = result.ETag;
            subscription.UpdateState.LastModified = result.LastModified;
        }

        if (!follow)
        {
            subscription.UpdateState.LastPoll = _time.GetUtcNow();
        }

        Updated?.Invoke(this, new SubscriptionUpdatedEventArgs(subscription, flags, toMerge));
        return follow;
    }

    /// <summary>Applies a parse result (liferea's feed_parse side effects and feed_process_update_result).</summary>
    /// <returns>Whether a discovered feed link is to be updated next.</returns>
    private static bool ApplyParse(Subscription subscription, Node? node, FeedParseResult parse, UpdateFlags flags)
    {
        subscription.Error = parse.Error switch
        {
            FeedParseError.Parse => FetchError.Parse,
            FeedParseError.Discover => FetchError.Discover,
            _ => FetchError.None,
        };
        subscription.ParseErrors = parse.Errors;
        subscription.AutoDiscoveryTries = parse.AutoDiscoveryTries;

        bool follow = false;
        if (parse.DiscoveredFeedUrl is string discovered)
        {
            // The page's metadata (a blogroll link found on it) stays with the subscription.
            subscription.Metadata.ReplaceAll(parse.Metadata);
            subscription.SetSource(discovered);
            follow = true;
        }
        else if (!parse.Success)
        {
            SetAvailable(node, false);
        }
        else
        {
            SetAvailable(node, true);
            subscription.Metadata.ReplaceAll(parse.Metadata);
            subscription.FeedFormat = parse.Format;
            if (parse.ForceHtml5Extract)
            {
                subscription.Html5Extract = true;
            }

            // The feed's own update hints. liferea overwrote them with the HTTP response's empty
            // ones right after parsing; Crea keeps them (see docs/divergences.md).
            subscription.UpdateState.Ttl = parse.Ttl ?? 0;
            subscription.UpdateState.SynPeriod = parse.SynPeriod ?? 0;
            subscription.UpdateState.SynFrequency = parse.SynFrequency ?? 0;

            if (flags.HasFlag(UpdateFlags.ResetTitle) && !string.IsNullOrEmpty(parse.Title) && node is not null)
            {
                node.Title = parse.Title;
            }
        }

        if (subscription.Error != FetchError.None)
        {
            SetAvailable(node, false);
        }

        return follow;
    }

    private static void SetAvailable(Node? node, bool available)
    {
        if (node is not null)
        {
            node.IsAvailable = available;
        }
    }

    private void Notify(string name, Subscription subscription) =>
        Notification?.Invoke(this, NetText.Get(name, subscription.Node?.Title ?? subscription.Source ?? string.Empty));
}
