using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Crea.Net;

/// <summary>How many feed updates are in progress, for the "Updating (n / m)" status.</summary>
/// <param name="Count">Feed updates queued or running.</param>
/// <param name="Max">The largest count of the current burst.</param>
public readonly record struct UpdateProgress(int Count, int Max);

/// <summary>One lane of the queue, for the update monitor (liferea's update_job_queue_to_json).</summary>
/// <param name="Name">The lane's name.</param>
/// <param name="Pending">Requests waiting for a worker.</param>
/// <param name="Running">Requests being fetched.</param>
/// <param name="Max">Workers of the lane.</param>
public sealed record QueueLaneState(string Name, int Pending, int Running, int Max);

/// <summary>A request in the queue, for the update monitor.</summary>
/// <param name="Source">What is fetched.</param>
/// <param name="Running">Whether it is being fetched (else waiting).</param>
/// <param name="Flags">Its flags.</param>
public sealed record QueuedRequestState(string Source, bool Running, UpdateFlags Flags);

/// <summary>What the queue is doing.</summary>
/// <param name="Lanes">The high priority and the normal lane.</param>
/// <param name="Requests">Every waiting or running request.</param>
public sealed record UpdateQueueSnapshot(IReadOnlyList<QueueLaneState> Lanes, IReadOnlyList<QueuedRequestState> Requests);

/// <summary>
/// The parallel update queue (liferea's update_job_queue.c): two lanes, normal and high priority
/// (user-triggered), each worked by <c>max-update-threads</c> workers, so a user's request never waits
/// behind background updates. Callers await the result; cancelling an owner abandons its pending and
/// running requests (liferea's update_job_cancel_by_owner). Thread-safe.
/// </summary>
public sealed class UpdateQueue : IAsyncDisposable
{
    /// <summary>How long the progress maximum is kept without change (liferea's UPDATE_JOB_QUEUE_MAX_HANG_TIME).</summary>
    public static readonly TimeSpan MaxHangTime = TimeSpan.FromSeconds(30);

    private readonly IUpdateFetcher _fetcher;
    private readonly TimeProvider _time;
    private readonly Channel<Work> _normal = Channel.CreateUnbounded<Work>(new UnboundedChannelOptions { SingleWriter = false });
    private readonly Channel<Work> _priority = Channel.CreateUnbounded<Work>(new UnboundedChannelOptions { SingleWriter = false });
    private readonly ConcurrentDictionary<object, CancellationTokenSource> _owners = new(ReferenceEqualityComparer.Instance);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task[] _workers;
    private readonly int _workersPerLane;
    private readonly ConcurrentDictionary<Work, bool> _requests = new(ReferenceEqualityComparer.Instance);
    private readonly Lock _progressLock = new();
    private int _count;
    private int _max;
    private DateTimeOffset _lastChange;

    /// <summary>Creates the queue and starts its workers.</summary>
    /// <param name="fetcher">Fetches the requests.</param>
    /// <param name="maxParallel">Workers per lane (liferea's max-update-threads); at least 1.</param>
    /// <param name="time">The clock.</param>
    public UpdateQueue(IUpdateFetcher fetcher, int maxParallel, TimeProvider time)
    {
        _fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        int workers = Math.Max(1, maxParallel);
        _workersPerLane = workers;
        _workers =
        [
            .. Enumerable.Range(0, workers).Select(_ => Task.Run(() => WorkAsync(_normal.Reader))),
            .. Enumerable.Range(0, workers).Select(_ => Task.Run(() => WorkAsync(_priority.Reader))),
        ];
    }

    /// <summary>Raised whenever <see cref="Progress"/> may have changed (on a worker thread).</summary>
    public event EventHandler? ProgressChanged;

    /// <summary>
    /// The current progress (liferea's update_job_queue_get_count): the maximum grows with the count,
    /// follows it after <see cref="MaxHangTime"/> without change, and resets when nothing is running.
    /// </summary>
    public UpdateProgress Progress
    {
        get
        {
            lock (_progressLock)
            {
                if (_count > _max)
                {
                    _max = _count;
                }
                else if (_time.GetUtcNow() - _lastChange > MaxHangTime || _count == 0)
                {
                    _max = _count;
                }

                return new UpdateProgress(_count, _max);
            }
        }
    }

    /// <summary>Queues a request and waits for its result.</summary>
    /// <param name="owner">Who the request is for (a subscription, a node source); cancelled together.</param>
    /// <param name="request">What to fetch.</param>
    /// <param name="flags">Priority and counting.</param>
    /// <param name="cancellationToken">Abandons this request.</param>
    /// <returns>The result.</returns>
    /// <exception cref="OperationCanceledException">The owner or the request was cancelled.</exception>
    public Task<UpdateResult> SubmitAsync(object owner, UpdateRequest request, UpdateFlags flags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(request);
        CancellationTokenSource ownerToken = _owners.GetOrAdd(owner, static _ => new CancellationTokenSource());
        CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ownerToken.Token, cancellationToken, _shutdown.Token);
        Work work = new(request, flags, linked, new TaskCompletionSource<UpdateResult>(TaskCreationOptions.RunContinuationsAsynchronously));
        Counted(work, +1);
        _requests[work] = false;
        Channel<Work> lane = flags.HasFlag(UpdateFlags.PriorityHigh) ? _priority : _normal;
        if (!lane.Writer.TryWrite(work))
        {
            Finish(work, () => work.Completion.TrySetCanceled());
        }

        return work.Completion.Task;
    }

    /// <summary>Abandons every pending and running request of <paramref name="owner"/>.</summary>
    /// <param name="owner">The owner.</param>
    public void CancelByOwner(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (_owners.TryRemove(owner, out CancellationTokenSource? token))
        {
            token.Cancel();
            token.Dispose();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        _normal.Writer.TryComplete();
        _priority.Writer.TryComplete();
        await Task.WhenAll(_workers).ConfigureAwait(false);
        _shutdown.Dispose();
        foreach (CancellationTokenSource token in _owners.Values)
        {
            token.Dispose();
        }
    }

    private async Task WorkAsync(ChannelReader<Work> lane)
    {
        await foreach (Work work in lane.ReadAllAsync().ConfigureAwait(false))
        {
            CancellationToken token = work.Cancellation.Token;
            if (token.IsCancellationRequested)
            {
                Finish(work, () => work.Completion.TrySetCanceled(token));
                continue;
            }

            try
            {
                _requests[work] = true;
                UpdateResult result = await _fetcher.FetchAsync(work.Request, token).ConfigureAwait(false);

                // A cancelled owner (a deleted subscription) never gets its result, even one the fetch
                // finished before noticing the cancellation.
                if (token.IsCancellationRequested)
                {
                    Finish(work, () => work.Completion.TrySetCanceled(token));
                }
                else
                {
                    Finish(work, () => work.Completion.TrySetResult(result));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Finish(work, () => work.Completion.TrySetCanceled(token));
            }
            catch (Exception exception)
            {
                Finish(work, () => work.Completion.TrySetException(exception));
            }
        }
    }

    /// <summary>What the queue is doing now (the update monitor's thread pools and fetches).</summary>
    /// <returns>The snapshot.</returns>
    public UpdateQueueSnapshot Snapshot()
    {
        List<(Work Work, bool Running)> requests = [.. _requests.Select(static entry => (entry.Key, entry.Value))];
        QueueLaneState Lane(string name, bool priority) => new(
            name,
            requests.Count(entry => !entry.Running && entry.Work.Flags.HasFlag(UpdateFlags.PriorityHigh) == priority),
            requests.Count(entry => entry.Running && entry.Work.Flags.HasFlag(UpdateFlags.PriorityHigh) == priority),
            _workersPerLane);
        return new UpdateQueueSnapshot(
            [Lane("high priority requests", true), Lane("normal requests", false)],
            [.. requests.Select(static entry => new QueuedRequestState(entry.Work.Request.Source, entry.Running, entry.Work.Flags))]);
    }

    private void Finish(Work work, Action complete)
    {
        _requests.TryRemove(work, out _);
        Counted(work, -1);
        work.Cancellation.Dispose();
        complete();
    }

    private void Counted(Work work, int change)
    {
        if (work.Flags.HasFlag(UpdateFlags.NoFeed))
        {
            return;
        }

        lock (_progressLock)
        {
            if (change > 0 && _count == 0)
            {
                _max = 0;
            }

            _count = Math.Max(0, _count + change);
            _lastChange = _time.GetUtcNow();
        }

        ProgressChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed record Work(UpdateRequest Request, UpdateFlags Flags, CancellationTokenSource Cancellation, TaskCompletionSource<UpdateResult> Completion);
}
