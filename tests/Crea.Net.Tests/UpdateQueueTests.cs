namespace Crea.Net.Tests;

/// <summary>The parallel update queue (liferea's update_job_queue.c).</summary>
public sealed class UpdateQueueTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A fetcher whose requests block until released, recording concurrency. No request is a
    /// download unless <see cref="IsDownload"/> says so, so by default the workers run them.
    /// </summary>
    private sealed class GatedFetcher : IUpdateFetcher
    {
        private int _running;

        public SemaphoreSlim Gate { get; } = new(0);

        public Func<UpdateRequest, bool> IsDownload { get; init; } = static _ => false;

        public bool WaitsOnNetwork(UpdateRequest request) => IsDownload(request);

        public int MaxConcurrent { get; private set; }

        public List<string> Started { get; } = [];

        public async Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
        {
            lock (Started)
            {
                Started.Add(request.Source);
                MaxConcurrent = Math.Max(MaxConcurrent, ++_running);
            }

            try
            {
                await Gate.WaitAsync(cancellationToken);
                return new UpdateResult { Source = request.Source, HttpStatus = 200 };
            }
            finally
            {
                lock (Started)
                {
                    _running--;
                }
            }
        }
    }

    private static async Task Eventually(Func<bool> condition)
    {
        DateTime end = DateTime.UtcNow + Wait;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "condition not reached in time");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task ReturnsTheFetchResult()
    {
        GatedFetcher fetcher = new();
        await using UpdateQueue queue = new(fetcher, 2, TimeProvider.System);
        Task<UpdateResult> result = queue.SubmitAsync(this, new UpdateRequest("https://a.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        fetcher.Gate.Release();
        Assert.Equal(200, (await result.WaitAsync(Wait, TestContext.Current.CancellationToken)).HttpStatus);
    }

    [Fact]
    public async Task RunsAtMostMaxParallelPerLane()
    {
        GatedFetcher fetcher = new();
        await using UpdateQueue queue = new(fetcher, 3, TimeProvider.System);
        Task<UpdateResult>[] results = [.. Enumerable.Range(0, 10).Select(i => queue.SubmitAsync(this, new UpdateRequest($"https://{i}.example/"), UpdateFlags.None, TestContext.Current.CancellationToken))];

        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Count == 3; } });
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(3, fetcher.MaxConcurrent);

        fetcher.Gate.Release(10);
        await Task.WhenAll(results).WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(3, fetcher.MaxConcurrent);
    }

    [Fact]
    public async Task PriorityRequestsDoNotWaitBehindBackgroundUpdates()
    {
        GatedFetcher fetcher = new();
        await using UpdateQueue queue = new(fetcher, 1, TimeProvider.System);
        _ = queue.SubmitAsync(this, new UpdateRequest("https://background-1.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        _ = queue.SubmitAsync(this, new UpdateRequest("https://background-2.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        _ = queue.SubmitAsync(this, new UpdateRequest("https://user.example/"), UpdateFlags.PriorityHigh, TestContext.Current.CancellationToken);

        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Contains("https://user.example/"); } });
        lock (fetcher.Started)
        {
            Assert.DoesNotContain("https://background-2.example/", fetcher.Started);
        }

        fetcher.Gate.Release(3);
    }

    [Fact]
    public async Task CancellingAnOwnerAbandonsItsPendingAndRunningRequests()
    {
        GatedFetcher fetcher = new();
        await using UpdateQueue queue = new(fetcher, 1, TimeProvider.System);
        object deleted = new();
        object kept = new();
        Task<UpdateResult> running = queue.SubmitAsync(deleted, new UpdateRequest("https://running.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Count == 1; } });
        Task<UpdateResult> pending = queue.SubmitAsync(deleted, new UpdateRequest("https://pending.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        Task<UpdateResult> other = queue.SubmitAsync(kept, new UpdateRequest("https://other.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);

        queue.CancelByOwner(deleted);
        fetcher.Gate.Release(2);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Wait, TestContext.Current.CancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.Equal(200, (await other.WaitAsync(Wait, TestContext.Current.CancellationToken)).HttpStatus);
        lock (fetcher.Started)
        {
            Assert.DoesNotContain("https://pending.example/", fetcher.Started);
        }
    }

    [Fact]
    public async Task AnOwnerCanSubmitAgainAfterBeingCancelled()
    {
        GatedFetcher fetcher = new();
        await using UpdateQueue queue = new(fetcher, 1, TimeProvider.System);
        queue.CancelByOwner(this);
        Task<UpdateResult> result = queue.SubmitAsync(this, new UpdateRequest("https://a.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        fetcher.Gate.Release();
        Assert.Equal(200, (await result.WaitAsync(Wait, TestContext.Current.CancellationToken)).HttpStatus);
    }

    [Fact]
    public async Task ProgressCountsFeedUpdatesOnly()
    {
        GatedFetcher fetcher = new();
        await using UpdateQueue queue = new(fetcher, 4, TimeProvider.System);
        int changes = 0;
        queue.ProgressChanged += (_, _) => Interlocked.Increment(ref changes);

        Task<UpdateResult> feed1 = queue.SubmitAsync(this, new UpdateRequest("https://1.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        Task<UpdateResult> feed2 = queue.SubmitAsync(this, new UpdateRequest("https://2.example/"), UpdateFlags.PriorityHigh, TestContext.Current.CancellationToken);
        Task<UpdateResult> favicon = queue.SubmitAsync(this, new UpdateRequest("https://icon.example/"), UpdateFlags.NoFeed, TestContext.Current.CancellationToken);

        Assert.Equal(new UpdateProgress(2, 2), queue.Progress);
        fetcher.Gate.Release();
        await Eventually(() => queue.Progress.Count < 2 || favicon.IsCompleted);
        fetcher.Gate.Release(2);
        await Task.WhenAll(feed1, feed2, favicon).WaitAsync(Wait, TestContext.Current.CancellationToken);

        Assert.Equal(new UpdateProgress(0, 0), queue.Progress); // the maximum resets when nothing runs
        Assert.True(changes >= 4);
    }

    [Fact]
    public async Task ProgressMaximumFollowsTheCountAfterTheHangTime()
    {
        GatedFetcher fetcher = new();
        ManualTime time = new();
        await using UpdateQueue queue = new(fetcher, 1, time);
        Task<UpdateResult>[] results = [.. Enumerable.Range(0, 3).Select(i => queue.SubmitAsync(this, new UpdateRequest($"https://{i}.example/"), UpdateFlags.None, TestContext.Current.CancellationToken))];
        Assert.Equal(new UpdateProgress(3, 3), queue.Progress);

        fetcher.Gate.Release();
        await Eventually(() => queue.Progress.Count == 2);
        Assert.Equal(3, queue.Progress.Max); // keeps showing "n / 3"

        time.Advance(UpdateQueue.MaxHangTime + TimeSpan.FromSeconds(1));
        Assert.Equal(new UpdateProgress(2, 2), queue.Progress);
        fetcher.Gate.Release(2);
        await Task.WhenAll(results).WaitAsync(Wait, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TheSnapshotShowsLanesAndRequests()
    {
        GatedFetcher fetcher = new();
        await using UpdateQueue queue = new(fetcher, 1, TimeProvider.System);
        Task<UpdateResult>[] results =
        [
            queue.SubmitAsync(this, new UpdateRequest("https://running.example/"), UpdateFlags.None, TestContext.Current.CancellationToken),
            queue.SubmitAsync(this, new UpdateRequest("https://waiting.example/"), UpdateFlags.None, TestContext.Current.CancellationToken),
            queue.SubmitAsync(this, new UpdateRequest("https://user.example/"), UpdateFlags.PriorityHigh | UpdateFlags.NoFeed, TestContext.Current.CancellationToken),
        ];
        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Count == 2; } });

        UpdateQueueSnapshot snapshot = queue.Snapshot();

        Assert.Equal(new QueueLaneState("high priority requests", 0, 1, 1 + UpdateQueue.DefaultNetworkParallel), snapshot.Lanes[0]);
        Assert.Equal(new QueueLaneState("normal requests", 1, 1, 1 + UpdateQueue.DefaultNetworkParallel), snapshot.Lanes[1]);
        Assert.Contains(new QueuedRequestState("https://waiting.example/", false, UpdateFlags.None), snapshot.Requests);
        Assert.Contains(new QueuedRequestState("https://user.example/", true, UpdateFlags.PriorityHigh | UpdateFlags.NoFeed), snapshot.Requests);

        fetcher.Gate.Release(3);
        await Task.WhenAll(results).WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Empty(queue.Snapshot().Requests);
    }

    [Fact]
    public async Task DownloadsRunManyAtOnceWhateverTheWorkers()
    {
        GatedFetcher fetcher = new() { IsDownload = static _ => true };
        await using UpdateQueue queue = new(fetcher, 1, TimeProvider.System);
        Task<UpdateResult>[] results = [.. Enumerable.Range(0, 20).Select(i => queue.SubmitAsync(this, new UpdateRequest($"https://{i}.example/"), UpdateFlags.None, TestContext.Current.CancellationToken))];

        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Count == 20; } }); // one worker, yet all twenty in flight
        Assert.Equal(20, fetcher.MaxConcurrent);

        fetcher.Gate.Release(20);
        Assert.All(await Task.WhenAll(results).WaitAsync(Wait, TestContext.Current.CancellationToken), static result => Assert.Equal(200, result.HttpStatus));
    }

    [Fact]
    public async Task DownloadsStopAtTheirSlots()
    {
        GatedFetcher fetcher = new() { IsDownload = static _ => true };
        await using UpdateQueue queue = new(fetcher, 1, TimeProvider.System, maxNetworkParallel: 4);
        Task<UpdateResult>[] results = [.. Enumerable.Range(0, 10).Select(i => queue.SubmitAsync(this, new UpdateRequest($"https://{i}.example/"), UpdateFlags.None, TestContext.Current.CancellationToken))];

        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Count == 4; } });
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal(4, fetcher.MaxConcurrent);

        fetcher.Gate.Release(10);
        await Task.WhenAll(results).WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(4, fetcher.MaxConcurrent);
    }

    [Fact]
    public async Task CommandsAndFilesStayWithinTheWorkersBesideDownloads()
    {
        GatedFetcher fetcher = new() { IsDownload = static request => request.Source.StartsWith("https://", StringComparison.Ordinal) };
        await using UpdateQueue queue = new(fetcher, 2, TimeProvider.System);
        Task<UpdateResult>[] results =
        [
            .. Enumerable.Range(0, 5).Select(i => queue.SubmitAsync(this, new UpdateRequest($"|command {i}"), UpdateFlags.None, TestContext.Current.CancellationToken)),
            .. Enumerable.Range(0, 5).Select(i => queue.SubmitAsync(this, new UpdateRequest($"https://{i}.example/"), UpdateFlags.None, TestContext.Current.CancellationToken)),
        ];

        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Count == 7; } }); // 2 commands, all 5 downloads
        await Task.Delay(100, TestContext.Current.CancellationToken);
        lock (fetcher.Started)
        {
            Assert.Equal(2, fetcher.Started.Count(static source => source.StartsWith('|')));
            Assert.Equal(5, fetcher.Started.Count(static source => source.StartsWith("https://", StringComparison.Ordinal)));
        }

        fetcher.Gate.Release(10);
        await Task.WhenAll(results).WaitAsync(Wait, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task APriorityDownloadDoesNotWaitBehindBackgroundDownloads()
    {
        GatedFetcher fetcher = new() { IsDownload = static _ => true };
        await using UpdateQueue queue = new(fetcher, 1, TimeProvider.System, maxNetworkParallel: 1);
        _ = queue.SubmitAsync(this, new UpdateRequest("https://background-1.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        _ = queue.SubmitAsync(this, new UpdateRequest("https://background-2.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        _ = queue.SubmitAsync(this, new UpdateRequest("https://user.example/"), UpdateFlags.PriorityHigh, TestContext.Current.CancellationToken);

        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Contains("https://user.example/"); } });
        lock (fetcher.Started)
        {
            Assert.DoesNotContain("https://background-2.example/", fetcher.Started);
        }

        fetcher.Gate.Release(3);
    }

    [Fact]
    public async Task ACancelledDownloadFreesItsSlot()
    {
        GatedFetcher fetcher = new() { IsDownload = static _ => true };
        await using UpdateQueue queue = new(fetcher, 1, TimeProvider.System, maxNetworkParallel: 1);
        object deleted = new();
        Task<UpdateResult> running = queue.SubmitAsync(deleted, new UpdateRequest("https://running.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Count == 1; } });
        Task<UpdateResult> next = queue.SubmitAsync(this, new UpdateRequest("https://next.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);

        queue.CancelByOwner(deleted);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Wait, TestContext.Current.CancellationToken));
        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Contains("https://next.example/"); } });
        fetcher.Gate.Release();
        Assert.Equal(200, (await next.WaitAsync(Wait, TestContext.Current.CancellationToken)).HttpStatus);
    }

    [Fact]
    public async Task DisposingCancelsDownloadsInFlight()
    {
        GatedFetcher fetcher = new() { IsDownload = static _ => true };
        UpdateQueue queue = new(fetcher, 1, TimeProvider.System, maxNetworkParallel: 1);
        Task<UpdateResult> running = queue.SubmitAsync(this, new UpdateRequest("https://running.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        Task<UpdateResult> waiting = queue.SubmitAsync(this, new UpdateRequest("https://waiting.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        await Eventually(() => { lock (fetcher.Started) { return fetcher.Started.Count == 1; } });

        await queue.DisposeAsync().AsTask().WaitAsync(Wait, TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Wait, TestContext.Current.CancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Wait, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Crea's own fetcher with one worker: web feeds download together. The whole path, from the
    /// fetcher deciding what a download is to the queue acting on it, with no fake in between.
    /// </summary>
    [Fact]
    public async Task WebFeedsDownloadTogetherThroughCreasFetcher()
    {
        using GatedHandler handler = new();
        using Fetching.HttpFetcher http = new(handler, handler, new NetworkPreferences(), new Fetching.HostCooldowns(TimeProvider.System), new System.Net.CookieContainer(), "Crea-Test");
        await using UpdateQueue queue = new(new Fetching.SourceFetcher(http, TimeSpan.FromSeconds(20)), 1, TimeProvider.System);
        Task<UpdateResult>[] results = [.. Enumerable.Range(0, 12).Select(i => queue.SubmitAsync(this, new UpdateRequest($"https://feeds.example/{i}"), UpdateFlags.None, TestContext.Current.CancellationToken))];

        await Eventually(() => handler.Running == 12);

        handler.Gate.Release(12);
        Assert.All(await Task.WhenAll(results).WaitAsync(Wait, TestContext.Current.CancellationToken), static result => Assert.Equal(200, result.HttpStatus));
    }

    /// <summary>An HTTP handler whose responses wait until released, counting requests in flight.</summary>
    private sealed class GatedHandler : HttpMessageHandler
    {
        private int _running;

        public SemaphoreSlim Gate { get; } = new(0);

        public int Running => Volatile.Read(ref _running);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _running);
            try
            {
                await Gate.WaitAsync(cancellationToken);
                return ScriptedHandler.Ok("<rss/>");
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Gate.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task DisposingCancelsWhatIsLeft()
    {
        GatedFetcher fetcher = new();
        UpdateQueue queue = new(fetcher, 1, TimeProvider.System);
        Task<UpdateResult> result = queue.SubmitAsync(this, new UpdateRequest("https://a.example/"), UpdateFlags.None, TestContext.Current.CancellationToken);
        await queue.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.WaitAsync(Wait, TestContext.Current.CancellationToken));
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
