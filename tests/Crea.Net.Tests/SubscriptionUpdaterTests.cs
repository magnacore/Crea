using System.Text;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net.Fetching;
using Crea.Parsing;

namespace Crea.Net.Tests;

/// <summary>Subscription updates (liferea's subscription_update and subscription_process_update_result).</summary>
public sealed class SubscriptionUpdaterTests : IAsyncDisposable
{
    private const string Source = "https://example.com/feed.xml";

    private const string Rss = """
        <?xml version="1.0"?>
        <rss version="2.0" xmlns:sy="http://purl.org/rss/1.0/modules/syndication/">
          <channel>
            <title>Example feed</title>
            <link>https://example.com/</link>
            <ttl>90</ttl>
            <sy:updatePeriod>daily</sy:updatePeriod>
            <sy:updateFrequency>2</sy:updateFrequency>
            <item><title>One</title><link>https://example.com/1</link></item>
            <item><title>Two</title><link>https://example.com/2</link></item>
          </channel>
        </rss>
        """;

    private const string Page = """
        <html><head><title>Example</title>
        <link rel="alternate" type="application/rss+xml" href="/discovered.xml">
        <link rel="blogroll" href="/roll.opml">
        </head><body>Hello</body></html>
        """;

    private readonly ScriptedFetcher _fetcher = new();
    private readonly ManualTime _time = new();
    private readonly NetworkMonitor _network = new(watchSystem: false);
    private readonly UpdatePreferences _preferences = new() { DefaultUpdateInterval = 60 };
    private readonly RecordingFavicons _favicons = new();
    private readonly ModelThread _dispatcher = new();
    private readonly UpdateQueue _queue;
    private readonly SubscriptionUpdater _updater;
    private readonly List<SubscriptionUpdatedEventArgs> _updates = [];
    private readonly List<string> _notifications = [];
    private readonly List<SubscriptionEventArgs> _authRequests = [];

    public SubscriptionUpdaterTests()
    {
        _queue = new UpdateQueue(_fetcher, 2, _time);
        _updater = new SubscriptionUpdater(_queue, new FeedParser(), _dispatcher, _preferences, _network, _time, _favicons);
        _updater.Updated += (_, e) =>
        {
            Assert.True(ModelThread.IsCurrent, "the update must be applied on the model thread");
            _updates.Add(e);
        };
        _updater.Notification += (_, message) => _notifications.Add(message);
        _updater.AuthRequired += (_, e) => _authRequests.Add(e);
    }

    public async ValueTask DisposeAsync()
    {
        await _queue.DisposeAsync();
        _network.Dispose();
    }

    private static Subscription Feed(string title = "My title", string source = Source)
    {
        Node node = new NodeRegistry().Create(NodeProviders.Feed);
        node.Title = title;
        Subscription subscription = new(source);
        node.AttachSubscription(subscription);
        return subscription;
    }

    private static UpdateResult Ok(string body, string source = Source) =>
        new() { Source = source, HttpStatus = 200, Data = Encoding.UTF8.GetBytes(body), ETag = "\"e2\"", LastModified = "Fri, 11 Dec 2026 10:00:00 GMT", MaxAgeMinutes = 15 };

    [Fact]
    public async Task TheRequestCarriesTheSubscriptionsStateAndResetsTheLastPollFirst()
    {
        Subscription subscription = Feed();
        subscription.UpdateState.ETag = "\"e1\"";
        subscription.UpdateState.LastModified = "Thu, 10 Dec 2026 10:00:00 GMT";
        subscription.UpdateState.Cookies = "a=b";
        subscription.UpdateState.LastPoll = _time.GetUtcNow() - TimeSpan.FromDays(1);
        subscription.UpdateOptions.Username = "jane";
        subscription.UpdateOptions.Password = "secret";
        subscription.UpdateOptions.DontUseProxy = true;
        subscription.FilterCommand = "| tidy";
        DateTimeOffset? lastPollDuringFetch = null;
        _fetcher.Respond = request =>
        {
            lastPollDuringFetch = subscription.UpdateState.LastPoll;
            return Ok(Rss);
        };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        UpdateRequest request = Assert.Single(_fetcher.Requests);
        Assert.Equal(Source, request.Source);
        Assert.Equal("\"e1\"", request.ETag);
        Assert.Equal("Thu, 10 Dec 2026 10:00:00 GMT", request.LastModified);
        Assert.Equal("a=b", request.Cookies);
        Assert.Equal("jane", request.Username);
        Assert.Equal("secret", request.Password);
        Assert.True(request.DontUseProxy);
        Assert.Equal("| tidy", request.FilterCommand);
        Assert.True(request.AllowCommands);
        Assert.Equal(_time.GetUtcNow(), lastPollDuringFetch);
    }

    [Fact]
    public async Task ASuccessfulUpdateAppliesTheFeedAndTheServersState()
    {
        Subscription subscription = Feed();
        subscription.UpdateState.Cookies = "session=1";
        subscription.SetHomepage("https://old.example.com/");
        subscription.Error = FetchError.Net;
        subscription.Node!.IsAvailable = false;
        _fetcher.Respond = _ => Ok(Rss);
        _time.Advance(TimeSpan.FromMinutes(5));

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal(FetchError.None, subscription.Error);
        Assert.True(subscription.Node.IsAvailable);
        Assert.Equal("rss", subscription.FeedFormat);
        Assert.Equal("https://example.com/", subscription.Homepage);
        Assert.Equal("My title", subscription.Node.Title); // not reset without ResetTitle
        Assert.Equal(90, subscription.UpdateState.Ttl); // liferea overwrote the feed's ttl with 0
        Assert.Equal(1440, subscription.UpdateState.SynPeriod);
        Assert.Equal(2, subscription.UpdateState.SynFrequency);
        Assert.Equal(720, subscription.UpdateState.MinIntervalMinutes);
        Assert.Equal(15, subscription.UpdateState.MaxAgeMinutes);
        Assert.Equal("\"e2\"", subscription.UpdateState.ETag);
        Assert.Equal("Fri, 11 Dec 2026 10:00:00 GMT", subscription.UpdateState.LastModified);
        Assert.Equal("session=1", subscription.UpdateState.Cookies); // liferea wiped the cookies
        Assert.Equal(_time.GetUtcNow(), subscription.UpdateState.LastPoll);
        Assert.Equal(200, subscription.HttpErrorCode);
        Assert.Null(subscription.HttpError);
        Assert.Empty(subscription.ParseErrors);
        Assert.False(_updater.IsUpdating(subscription));

        SubscriptionUpdatedEventArgs update = Assert.Single(_updates);
        Assert.Same(subscription, update.Subscription);
        Assert.NotNull(update.Parse);
        Assert.Equal(["One", "Two"], update.Parse.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task ResetTitleTakesTheFeedsTitle()
    {
        Subscription subscription = Feed();
        _fetcher.Respond = _ => Ok(Rss);
        await _updater.UpdateAsync(subscription, UpdateFlags.ResetTitle);
        Assert.Equal("Example feed", subscription.Node!.Title);
    }

    [Fact]
    public async Task AServerWithoutMaxAgeClearsTheOldOne()
    {
        Subscription subscription = Feed();
        subscription.UpdateState.MaxAgeMinutes = 30;
        _fetcher.Respond = _ => Ok(Rss) with { MaxAgeMinutes = 0 };
        await _updater.UpdateAsync(subscription, UpdateFlags.None);
        Assert.Equal(-1, subscription.UpdateState.MaxAgeMinutes);
    }

    [Fact]
    public async Task NotModifiedKeepsTheFeedAndTellsTheUser()
    {
        Subscription subscription = Feed();
        subscription.UpdateState.Ttl = 90;
        subscription.FeedFormat = "atom";
        subscription.Node!.IsAvailable = false;
        _fetcher.Respond = request => new UpdateResult { Source = Source, HttpStatus = 304, ETag = request.ETag, LastModified = "Wed" };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.True(subscription.Node.IsAvailable);
        Assert.Equal(90, subscription.UpdateState.Ttl);
        Assert.Equal("atom", subscription.FeedFormat);
        Assert.Equal("Wed", subscription.UpdateState.LastModified);
        Assert.Equal(["\"My title\" has not changed since last update"], _notifications);
        Assert.Null(Assert.Single(_updates).Parse);
        Assert.Empty(_favicons.Started);
    }

    [Fact]
    public async Task AnHttpErrorMarksTheFeedUnavailable()
    {
        Subscription subscription = Feed();
        subscription.UpdateState.ETag = "\"kept\"";
        subscription.UpdateState.MaxAgeMinutes = 30;
        _fetcher.Respond = _ => new UpdateResult { Source = Source, HttpStatus = 404, Data = [1, 2, 3], ETag = "\"error-page\"" };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal(FetchError.Net, subscription.Error);
        Assert.False(subscription.Node!.IsAvailable);
        Assert.Equal(404, subscription.HttpErrorCode);
        Assert.Equal(HttpStatusText.Describe(404), subscription.HttpError);
        Assert.Equal("\"kept\"", subscription.UpdateState.ETag);
        Assert.Equal(30, subscription.UpdateState.MaxAgeMinutes);
        Assert.Equal(_time.GetUtcNow(), subscription.UpdateState.LastPoll);
        Assert.Null(Assert.Single(_updates).Parse);
        Assert.Empty(_authRequests);
        Assert.False(subscription.IsDiscontinued);
    }

    [Fact]
    public async Task ANetworkFailureMarksTheFeedUnavailable()
    {
        Subscription subscription = Feed();
        _fetcher.Respond = _ => new UpdateResult { Source = Source, UpdateError = "Connection refused" };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal(FetchError.Net, subscription.Error);
        Assert.False(subscription.Node!.IsAvailable);
        Assert.Equal("Connection refused", subscription.UpdateError);
        Assert.Equal(0, subscription.HttpErrorCode);
        Assert.Equal(HttpStatusText.Describe(0), subscription.HttpError);
    }

    [Fact]
    public async Task UnauthorizedAsksForCredentials()
    {
        Subscription subscription = Feed();
        _fetcher.Respond = _ => new UpdateResult { Source = Source, HttpStatus = 401 };

        await _updater.UpdateAsync(subscription, UpdateFlags.PriorityHigh);

        Assert.Equal(FetchError.Auth, subscription.Error);
        SubscriptionEventArgs request = Assert.Single(_authRequests);
        Assert.Same(subscription, request.Subscription);
        Assert.Equal(UpdateFlags.PriorityHigh, request.Flags);
    }

    [Fact]
    public async Task GoneDiscontinuesTheSubscription()
    {
        Subscription subscription = Feed();
        _fetcher.Respond = _ => new UpdateResult { Source = Source, HttpStatus = 410 };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);
        Assert.True(subscription.IsDiscontinued);
        Assert.Equal(["\"My title\" is discontinued. Crea won't update it anymore!"], _notifications);

        _notifications.Clear();
        await _updater.UpdateAsync(subscription, UpdateFlags.None);
        Assert.Empty(_notifications); // background updates are refused quietly
        await _updater.UpdateAsync(subscription, UpdateFlags.PriorityHigh);
        Assert.Equal(["The subscription \"My title\" was discontinued. Crea won't update it anymore!"], _notifications);
        Assert.Single(_fetcher.Requests);
    }

    [Fact]
    public async Task AFilterErrorMarksTheFeedUnavailable()
    {
        Subscription subscription = Feed();
        _fetcher.Respond = _ => Ok(Rss) with { Data = [], FilterErrors = "tidy exited with 1" };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal(FetchError.Net, subscription.Error);
        Assert.False(subscription.Node!.IsAvailable);
        Assert.Equal("tidy exited with 1", subscription.FilterError);
        Assert.Null(Assert.Single(_updates).Parse);
    }

    [Fact]
    public async Task APermanentRedirectChangesTheSource()
    {
        Subscription subscription = Feed();
        subscription.UpdateState.Cookies = "old=site";
        _fetcher.Respond = _ => Ok(Rss, "https://new.example.com/feed.xml") with { PermanentRedirect = "https://new.example.com/feed.xml" };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal("https://new.example.com/feed.xml", subscription.Source);
        Assert.Equal(Source, subscription.OriginalSource);
        Assert.Null(subscription.UpdateState.Cookies);
        Assert.Equal(["The URL of \"My title\" has changed permanently and was updated"], _notifications);
    }

    [Fact]
    public async Task UnparsableDataIsAParseError()
    {
        Subscription subscription = Feed();
        subscription.FeedFormat = "rss";
        _fetcher.Respond = _ => Ok("<rss><channel><title>broken");

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal(FetchError.Parse, subscription.Error);
        Assert.False(subscription.Node!.IsAvailable);
        Assert.NotEmpty(subscription.ParseErrors);
        Assert.Equal("rss", subscription.FeedFormat);
        Assert.Null(Assert.Single(_updates).Parse);
    }

    [Fact]
    public async Task AFeedLinkOnAnHtmlPageIsFollowed()
    {
        Subscription subscription = Feed(source: "https://example.com/");
        _fetcher.Respond = request => request.Source == "https://example.com/"
            ? Ok(Page, "https://example.com/") with { ETag = "\"page\"" }
            : Ok(Rss, request.Source) with { ETag = "\"feed\"" };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal(["https://example.com/", "https://example.com/discovered.xml"], _fetcher.Requests.Select(request => request.Source));
        Assert.Null(_fetcher.Requests[1].ETag); // the page's validators are not sent for the feed
        Assert.Equal("https://example.com/discovered.xml", subscription.Source);
        Assert.Equal("Example feed", subscription.Node!.Title); // the discovered feed resets the title
        Assert.Equal("\"feed\"", subscription.UpdateState.ETag);
        Assert.Equal(0, subscription.AutoDiscoveryTries);
        Assert.Equal("https://example.com/roll.opml", subscription.Metadata.Get("blogroll")); // found on the page
        Assert.Equal(FetchError.None, subscription.Error);
        SubscriptionUpdatedEventArgs update = Assert.Single(_updates, update => update.Parse is not null);
        Assert.Equal(UpdateFlags.ResetTitle, update.Flags);
    }

    [Fact]
    public async Task AnUpdateIsNotStartedTwice()
    {
        Subscription subscription = Feed();
        SemaphoreSlim gate = new(0);
        _fetcher.RespondAsync = async (_, token) =>
        {
            await gate.WaitAsync(token);
            return Ok(Rss);
        };

        Task first = _updater.UpdateAsync(subscription, UpdateFlags.None);
        try
        {
            Assert.True(_updater.IsUpdating(subscription));

            // A refused update returns at once; one that started would wait for the gate.
            Assert.True(_updater.UpdateAsync(subscription, UpdateFlags.None).IsCompleted);
            Assert.Empty(_notifications);
            Assert.True(_updater.UpdateAsync(subscription, UpdateFlags.PriorityHigh).IsCompleted);
            Assert.Equal(["Subscription \"My title\" is already being updated!"], _notifications);
        }
        finally
        {
            gate.Release(10); // whatever started must finish, or the queue cannot shut down
        }

        await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(_fetcher.Requests);
        Assert.False(_updater.IsUpdating(subscription));
    }

    [Fact]
    public async Task NeverUpdateIsOverriddenOnlyByTheUser()
    {
        Subscription subscription = Feed();
        subscription.UpdateInterval = UpdateInterval.Never;
        _fetcher.Respond = _ => Ok(Rss);

        await _updater.UpdateAsync(subscription, UpdateFlags.None);
        Assert.Empty(_fetcher.Requests);
        await _updater.UpdateAsync(subscription, UpdateFlags.PriorityHigh);
        Assert.Single(_fetcher.Requests);
    }

    [Fact]
    public async Task AnInvalidSourceIsReportedToTheUser()
    {
        Subscription subscription = Feed(source: "abc.com");
        await _updater.UpdateAsync(subscription, UpdateFlags.PriorityHigh);
        Assert.Equal(["The subscription \"My title\" has an invalid source URI!"], _notifications);
        Assert.Empty(_fetcher.Requests);
    }

    [Fact]
    public async Task ACancelledUpdateIsDropped()
    {
        Subscription subscription = Feed();
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fetcher.RespondAsync = async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Ok(Rss);
        };

        Task update = _updater.UpdateAsync(subscription, UpdateFlags.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        _updater.Cancel(subscription);
        await update.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(_updater.IsUpdating(subscription));
        Assert.Empty(_updates);
    }

    [Fact]
    public async Task AutomaticUpdatesWaitForTheIntervalAndTheNetwork()
    {
        Subscription subscription = Feed();
        _fetcher.Respond = _ => Ok(Rss) with { MaxAgeMinutes = 0 };
        subscription.UpdateState.LastPoll = _time.GetUtcNow() - TimeSpan.FromMinutes(30);

        await _updater.AutoUpdateAsync(subscription);
        Assert.Empty(_fetcher.Requests); // 30 of 60 minutes

        _time.Advance(TimeSpan.FromMinutes(31));
        _network.SetOnline(false);
        await _updater.AutoUpdateAsync(subscription);
        Assert.Empty(_fetcher.Requests); // offline

        _network.SetOnline(true);
        await _updater.AutoUpdateAsync(subscription);
        Assert.Single(_fetcher.Requests);

        _preferences.DefaultUpdateInterval = 0;
        _time.Advance(TimeSpan.FromDays(1));
        await _updater.AutoUpdateAsync(subscription);
        Assert.Single(_fetcher.Requests); // automatic updates off
    }

    [Fact]
    public async Task TheFaviconIsUpdatedMonthlyAfterASuccessfulDownload()
    {
        Subscription subscription = Feed();
        _fetcher.Respond = _ => Ok(Rss);

        await _updater.UpdateAsync(subscription, UpdateFlags.None);
        Assert.Equal([subscription], _favicons.Started);

        subscription.UpdateState.LastFaviconPoll = _time.GetUtcNow();
        _time.Advance(TimeSpan.FromDays(30));
        await _updater.UpdateAsync(subscription, UpdateFlags.None);
        Assert.Single(_favicons.Started);

        _time.Advance(TimeSpan.FromDays(2));
        await _updater.UpdateAsync(subscription, UpdateFlags.None);
        Assert.Equal(2, _favicons.Started.Count);
    }

    [Fact]
    public async Task NoFaviconIsFetchedForAFailedDownload()
    {
        Subscription subscription = Feed();
        _fetcher.Respond = _ => new UpdateResult { Source = Source, HttpStatus = 500 };
        await _updater.UpdateAsync(subscription, UpdateFlags.None);
        Assert.Empty(_favicons.Started);
    }

    [Fact]
    public void NetworkMonitorFollowsTheSystemOnlyOnChanges()
    {
        using NetworkMonitor monitor = new(watchSystem: false);
        List<bool> changes = [];
        monitor.OnlineChanged += (_, online) => changes.Add(online);
        Assert.True(monitor.IsOnline);

        monitor.SystemAvailabilityChanged(true);
        Assert.Empty(changes);
        monitor.SystemAvailabilityChanged(false);
        Assert.False(monitor.IsOnline);
        monitor.SystemAvailabilityChanged(false);
        Assert.Equal([false], changes);

        monitor.SystemAvailabilityChanged(true); // the network is back
        Assert.True(monitor.IsOnline);
        monitor.SetOnline(false); // the user works offline
        monitor.SystemAvailabilityChanged(true); // a network change overrides it, as in liferea
        Assert.True(monitor.IsOnline);
        Assert.Equal([false, true, false, true], changes);
    }

    /// <summary>A fetcher answering with a script, recording requests.</summary>
    [Fact]
    public async Task MetadataChangedDuringTheDownloadIsKept()
    {
        Subscription subscription = Feed();
        subscription.Metadata.Set("sync-time", "1");
        subscription.Metadata.Set("dropped", "x");
        _fetcher.Respond = _ =>
        {
            subscription.Metadata.Set("sync-time", "2"); // a node source records its sync meanwhile
            subscription.Metadata.SetValues("dropped", []);
            return Ok(Rss);
        };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal("2", subscription.Metadata.Get("sync-time"));
        Assert.Null(subscription.Metadata.Get("dropped"));
    }

    [Fact]
    public async Task AFeedOfAnAccountThatIsNotLoggedInWaitsSilently()
    {
        Subscription subscription = Feed();
        _updater.Policy = new Policy { LoggedIn = false };
        _fetcher.Respond = _ => Ok(Rss);

        await _updater.UpdateAsync(subscription, UpdateFlags.PriorityHigh);

        Assert.Empty(_fetcher.Requests);
        Assert.Empty(_notifications);
        Assert.Empty(_updates);
    }

    [Fact]
    public async Task ServerProvidedSubscriptionsMayNotUseLocalSources()
    {
        Subscription mine = Feed();
        Subscription theirs = Feed(source: "https://example.com/other.xml");
        _updater.Policy = new Policy { Untrusted = theirs };
        _fetcher.Respond = request => Ok(Rss, request.Source);

        await _updater.UpdateAsync(mine, UpdateFlags.None);
        await _updater.UpdateAsync(theirs, UpdateFlags.None);

        Assert.Equal([true, false], _fetcher.Requests.Select(request => request.AllowLocalSources));
        Assert.Equal([true, false], _fetcher.Requests.Select(request => request.AllowCommands));
    }

    [Fact]
    public async Task ASubscriptionTypePreparesTheRequestAndProcessesTheDownload()
    {
        Subscription subscription = Feed();
        RecordingType type = new() { Prepare = request => request with { Source = "https://example.com/api", Method = "POST" } };
        _updater.Policy = new Policy { Type = type };
        subscription.Error = FetchError.Net;
        _fetcher.Respond = request => Ok("{\"not\": \"a feed\"}", request.Source);

        await _updater.UpdateAsync(subscription, UpdateFlags.PriorityHigh);

        UpdateRequest request = Assert.Single(_fetcher.Requests);
        Assert.Equal("https://example.com/api", request.Source);
        Assert.Equal("POST", request.Method);
        (Subscription processed, UpdateResult result, UpdateFlags flags) = Assert.Single(type.Processed);
        Assert.Same(subscription, processed);
        Assert.Equal("{\"not\": \"a feed\"}", Encoding.UTF8.GetString(result.Data!));
        Assert.Equal(UpdateFlags.PriorityHigh, flags);
        Assert.True(type.ProcessedOnModelThread);
        Assert.Equal(FetchError.None, subscription.Error); // not a parse error: nothing was parsed as a feed
        Assert.Null(Assert.Single(_updates).Parse);
        Assert.Equal("\"e2\"", subscription.UpdateState.ETag);
    }

    [Fact]
    public async Task ItemsATypeReadIsHandedOnForMerging()
    {
        Subscription subscription = Feed();
        FeedParseResult items = new FeedParser().Parse(new FeedParseRequest(Rss, Source, new MetadataList()));
        _updater.Policy = new Policy { Type = new RecordingType { Result = items } };
        _fetcher.Respond = request => Ok("{}", request.Source);

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Same(items, Assert.Single(_updates).Parse);
        Assert.Equal("My title", subscription.Node!.Title); // the feed's own fields are the type's business
        Assert.Null(subscription.FeedFormat);
    }

    [Fact]
    public async Task ASubscriptionTypeCanSkipTheUpdate()
    {
        Subscription subscription = Feed();
        _updater.Policy = new Policy { Type = new RecordingType { Prepare = _ => null } };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Empty(_fetcher.Requests);
        Assert.False(_updater.IsUpdating(subscription));
        Assert.Empty(_updates);
    }

    [Fact]
    public async Task ASubscriptionTypeIsNotGivenFailedDownloads()
    {
        Subscription subscription = Feed();
        RecordingType type = new();
        _updater.Policy = new Policy { Type = type };
        _fetcher.Respond = request => new UpdateResult { Source = request.Source, HttpStatus = 401 };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Empty(type.Processed);
        Assert.Equal(FetchError.Auth, subscription.Error);
        Assert.Single(_authRequests);
    }

    [Fact]
    public async Task ATypeCanTakeOverAnUnauthorizedAnswer()
    {
        Subscription subscription = Feed();
        RecordingType type = new() { HandlesUnauthorized = true };
        _updater.Policy = new Policy { Type = type };
        _fetcher.Respond = request => new UpdateResult { Source = request.Source, HttpStatus = 401 };

        await _updater.UpdateAsync(subscription, UpdateFlags.None);

        Assert.Equal(1, type.Unauthorized);
        Assert.Equal(FetchError.Auth, subscription.Error);
        Assert.Empty(_authRequests);
    }

    private sealed class Policy : ISubscriptionPolicy
    {
        public bool LoggedIn { get; init; } = true;

        public Subscription? Untrusted { get; init; }

        public ISubscriptionType? Type { get; init; }

        public bool MayUpdate(Subscription subscription) => LoggedIn;

        public bool IsTrusted(Subscription subscription) => !ReferenceEquals(subscription, Untrusted);

        public ISubscriptionType? TypeOf(Subscription subscription) => Type;
    }

    private sealed class RecordingType : ISubscriptionType
    {
        public Func<UpdateRequest, UpdateRequest?> Prepare { get; init; } = request => request;

        public List<(Subscription Subscription, UpdateResult Result, UpdateFlags Flags)> Processed { get; } = [];

        public bool ProcessedOnModelThread { get; private set; }

        UpdateRequest? ISubscriptionType.Prepare(Subscription subscription, UpdateRequest request) => Prepare(request);

        public FeedParseResult? Result { get; init; }

        public bool HandlesUnauthorized { get; init; }

        public int Unauthorized { get; private set; }

        bool ISubscriptionType.Unauthorized(Subscription subscription)
        {
            Unauthorized++;
            return HandlesUnauthorized;
        }

        public FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags)
        {
            ProcessedOnModelThread = ModelThread.IsCurrent;
            Processed.Add((subscription, result, flags));
            return Result;
        }
    }

    private sealed class ScriptedFetcher : IUpdateFetcher
    {
        public List<UpdateRequest> Requests { get; } = [];

        public Func<UpdateRequest, UpdateResult> Respond { get; set; } = request => new UpdateResult { Source = request.Source, HttpStatus = 500 };

        public Func<UpdateRequest, CancellationToken, Task<UpdateResult>>? RespondAsync { get; set; }

        public Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request);
            }

            return RespondAsync is null ? Task.FromResult(Respond(request)) : RespondAsync(request, cancellationToken);
        }
    }

    private sealed class RecordingFavicons : IFaviconUpdater
    {
        public List<Subscription> Started { get; } = [];

        public void Start(Subscription subscription) => Started.Add(subscription);
    }

    /// <summary>A dispatcher that marks the work it runs, so tests can check what ran through it.</summary>
    private sealed class ModelThread : IModelDispatcher
    {
        private static readonly AsyncLocal<bool> Marker = new();

        public static bool IsCurrent => Marker.Value;

        public Task InvokeAsync(Action action)
        {
            return Task.Run(() =>
            {
                Marker.Value = true;
                action();
            });
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
