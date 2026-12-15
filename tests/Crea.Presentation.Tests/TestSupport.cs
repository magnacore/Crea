using System.Globalization;
using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Net;
using Crea.Platform;
using Crea.Services;

namespace Crea.Presentation.Tests;

/// <summary>A clock whose time and timers move only when told to.</summary>
internal sealed class TestClock : TimeProvider
{
    private readonly List<TestTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    /// <summary>Timers created and not yet disposed.</summary>
    public int LiveTimers
    {
        get
        {
            lock (_timers)
            {
                return _timers.Count;
            }
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        TestTimer timer = new(this, callback, state);
        lock (_timers)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Moves time forward, firing every timer that falls due on the way, in order.</summary>
    public void Advance(TimeSpan by)
    {
        DateTimeOffset end = _now + by;
        while (true)
        {
            TestTimer? next;
            lock (_timers)
            {
                next = _timers.Where(timer => timer.Due is DateTimeOffset due && due <= end).OrderBy(static timer => timer.Due).FirstOrDefault();
            }

            if (next is null)
            {
                break;
            }

            _now = next.Due!.Value;
            next.Fire();
        }

        _now = end;
    }

    private void Remove(TestTimer timer)
    {
        lock (_timers)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class TestTimer(TestClock clock, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _period = Timeout.InfiniteTimeSpan;

        public DateTimeOffset? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock.GetUtcNow() + dueTime;
            _period = period;
            return true;
        }

        public void Fire()
        {
            Due = _period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero ? null : Due + _period;
            callback(state);
        }

        public void Dispose()
        {
            Due = null;
            clock.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Runs model work one piece at a time, like a UI thread, whichever thread asks.</summary>
internal sealed class SerialDispatcher : IModelDispatcher
{
    private readonly Lock _gate = new();

    public Task InvokeAsync(Action action)
    {
        lock (_gate)
        {
            action();
        }

        return Task.CompletedTask;
    }
}

/// <summary>A fetcher that serves nothing (every address is 404), records what was asked and can hold requests.</summary>
internal sealed class NoFetcher : IUpdateFetcher
{
    private readonly List<string> _requested = [];

    /// <summary>Bodies served with status 200, by address.</summary>
    public Dictionary<string, byte[]> Bodies { get; } = [];

    /// <summary>HTTP statuses to answer instead of 404, by address.</summary>
    public Dictionary<string, int> Statuses { get; } = [];

    /// <summary>While set and not completed, requests wait for it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public IReadOnlyList<string> Requested
    {
        get
        {
            lock (_requested)
            {
                return [.. _requested];
            }
        }
    }

    public async Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
    {
        lock (_requested)
        {
            _requested.Add(request.Source);
        }

        if (Gate is TaskCompletionSource gate)
        {
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (Bodies.TryGetValue(request.Source, out byte[]? body))
        {
            return new UpdateResult { Source = request.Source, HttpStatus = 200, Data = body };
        }

        return new UpdateResult { Source = request.Source, HttpStatus = Statuses.GetValueOrDefault(request.Source, 404), Data = [] };
    }
}

/// <summary>Records what the view models asked of the window layer.</summary>
internal sealed class FakeUi : IUiServices
{
    public bool ConfirmAnswer { get; set; } = true;

    public bool DontAskAgainAnswer { get; set; }

    public List<string> Confirmations { get; } = [];

    public List<ConfirmRequest> Requests { get; } = [];

    public List<(DialogKind Kind, Node? Node)> Dialogs { get; } = [];

    public List<string> Opened { get; } = [];

    public List<string> Copied { get; } = [];

    public int FullscreenToggles { get; private set; }

    public int Quits { get; private set; }

    public Task<ConfirmResult> ConfirmAsync(ConfirmRequest request)
    {
        Requests.Add(request);
        Confirmations.Add(request.Message);
        return Task.FromResult(new ConfirmResult(ConfirmAnswer, request.OfferDontAskAgain && DontAskAgainAnswer));
    }

    public void ShowDialog(DialogKind kind, Node? node = null) => Dialogs.Add((kind, node));

    /// <summary>The dialogs shown, in order.</summary>
    public List<Crea.Presentation.Dialogs.DialogViewModel> Shown { get; } = [];

    /// <summary>What the user does in a dialog: by default nothing (it is cancelled).</summary>
    public Func<Crea.Presentation.Dialogs.DialogViewModel, Task<bool>> DialogHandler { get; set; } = static _ => Task.FromResult(false);

    public Crea.Presentation.Dialogs.PreferencesViewModel? Preferences { get; private set; }

    /// <summary>The file the user picks to save to, or null to cancel.</summary>
    public string? SaveFile { get; set; }

    public List<string> Errors { get; } = [];

    public List<string> Infos { get; } = [];

    public List<System.Diagnostics.ProcessStartInfo> Started { get; } = [];

    public async Task<bool> ShowDialogAsync(Crea.Presentation.Dialogs.DialogViewModel dialog)
    {
        Shown.Add(dialog);
        return await DialogHandler(dialog);
    }

    public void ShowPreferences(Crea.Presentation.Dialogs.PreferencesViewModel preferences) => Preferences = preferences;

    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string fileTypeName, IReadOnlyList<string> patterns) => Task.FromResult(SaveFile);

    public Task ShowErrorAsync(string message)
    {
        Errors.Add(message);
        return Task.CompletedTask;
    }

    public string? OpenFile { get; set; }

    /// <summary>Every show (true) and hide (false) of the main window, in order.</summary>
    public List<bool> WindowVisibility { get; } = [];

    public void SetWindowVisible(bool visible) => WindowVisibility.Add(visible);

    public Task<string?> PickOpenFileAsync(string title, string fileTypeName, IReadOnlyList<string> patterns) => Task.FromResult(OpenFile);

    public Task ShowInfoAsync(string message)
    {
        Infos.Add(message);
        return Task.CompletedTask;
    }

    public void StartProcess(System.Diagnostics.ProcessStartInfo start) => Started.Add(start);

    public void OpenExternally(string url) => Opened.Add(url);

    public void CopyToClipboard(string text) => Copied.Add(text);

    /// <summary>How <see cref="Post"/> runs work: at once (view model tests have no UI loop); the App's window tests post to Avalonia's dispatcher, as the App does.</summary>
    public Action<Action> Posting { get; set; } = static action => action();

    public void Post(Action action) => Posting(action);

    public void ToggleFullscreen() => FullscreenToggles++;

    public void Quit() => Quits++;
}

/// <summary>An item view that scrolls a set number of pages before reaching the end.</summary>
internal sealed class FakeHeadlinesView(int pages) : IHeadlinesView
{
    public int Scrolls { get; private set; }

    public Task<bool> ScrollPageAsync()
    {
        Scrolls++;
        return Task.FromResult(Scrolls <= pages);
    }
}

/// <summary>
/// A started runtime over a small feed list: folder "Folder" (expanded) with feeds "A" and "B", then
/// feed "C" at the top level. Nothing is fetched; items are stored directly.
/// </summary>
internal sealed class Shell : IAsyncDisposable
{
    public static readonly DateTimeOffset Day = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string _home = Directory.CreateTempSubdirectory("crea-presentation-").FullName;

    public Shell()
    {
        AppDirectories directories = new(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"));
        Directory.CreateDirectory(directories.Config);
        File.WriteAllText(directories.FeedListFile, """
            <?xml version="1.0"?>
            <opml version="1.0"><head><title>Test</title></head><body>
              <outline title="Folder" text="Folder" type="folder" id="folder" expanded="true">
                <outline title="A" text="A" type="rss" id="feed-a" xmlUrl="https://a.example/feed" htmlUrl="https://a.example/"/>
                <outline title="B" text="B" type="rss" id="feed-b" xmlUrl="https://b.example/feed" htmlUrl="https://b.example/"/>
              </outline>
              <outline title="C" text="C" type="rss" id="feed-c" xmlUrl="https://c.example/feed" htmlUrl="https://c.example/"/>
            </body></opml>
            """);
        Runtime = CreaRuntime.Start(directories, new SerialDispatcher(), CultureInfo.GetCultureInfo("en-US"), new CreaRuntimeOptions
        {
            Time = Clock,
            Fetcher = Fetcher,
            Network = Network,
            Environment = static _ => null,
            PluginDirectories = [],
            DisablePlugins = true,
            NodeSourceTypes = [TestSourceType.Account, TestSourceType.List],
        });
    }

    public TestClock Clock { get; } = new();

    public NoFetcher Fetcher { get; } = new();

    public NetworkMonitor Network { get; } = new(watchSystem: false);

    public CreaRuntime Runtime { get; }

    public Node Folder => Runtime.FeedList.Find("folder")!;

    public Node A => Runtime.FeedList.Find("feed-a")!;

    public Node B => Runtime.FeedList.Find("feed-b")!;

    public Node C => Runtime.FeedList.Find("feed-c")!;

    /// <summary>Stores an item in a feed, as a merge would, and recounts.</summary>
    public Item AddItem(Node feed, string guid, int day = 0, bool read = false, bool flagged = false, string? title = null, string? link = null, string? author = null)
    {
        Item item = new() { Title = title ?? "Title " + guid, SourceId = guid, HasValidGuid = true, IsRead = read, IsFlagged = flagged, NodeId = feed.Id, ParentNodeId = feed.Id };
        item.SetDescription("Body " + guid);
        item.SetTime(Day.AddDays(day));
        if (link is not null)
        {
            item.Link = link;
        }

        if (author is not null)
        {
            item.Metadata.Set("author", author);
        }

        Runtime.Items.Save(item, Runtime.SearchFolders.MembershipOf(item));
        Runtime.FeedList.RecountAll();
        Runtime.FeedList.FlushRecounts();
        return item;
    }

    public MainViewModel CreateMain(FakeUi ui, OperatingSystemKind os = OperatingSystemKind.Linux) => new(Runtime, ui, os, Clock);

    public async ValueTask DisposeAsync()
    {
        await Runtime.DisposeAsync();
        Network.Dispose();
        Directory.Delete(_home, recursive: true);
    }
}

/// <summary>Node source types for UI tests: an online account and a read-only list from a location.</summary>
internal sealed class TestSourceType(string id, NodeSourceCapabilities capabilities, Crea.Services.Sources.NodeSourceSetup setup, string? serverUrl = null) : Crea.Services.Sources.NodeSourceType
{
    public static TestSourceType Account { get; } = new(
        "fl_test_account",
        NodeSourceCapabilities.DynamicCreation | NodeSourceCapabilities.CanLogin | NodeSourceCapabilities.WritableFeedList
        | NodeSourceCapabilities.AddFeed | NodeSourceCapabilities.ConvertToLocal,
        Crea.Services.Sources.NodeSourceSetup.Account);

    public static TestSourceType List { get; } = new("fl_test_list", NodeSourceCapabilities.DynamicCreation, Crea.Services.Sources.NodeSourceSetup.Location);

    public override string Id => id;

    public override string Name => "Test " + id;

    public override string DefaultTitle => "Default " + id;

    public override string? AddInfo => "Your <b>test</b> account &amp; more.";

    public override string? ServerUrl => serverUrl;

    public override NodeSourceCapabilities Capabilities => capabilities;

    public override Crea.Services.Sources.NodeSourceSetup Setup => setup;

    public override Crea.Services.Sources.NodeSource Create(Node root, Crea.Services.Sources.NodeSources sources) => new Source(this, root, sources);

    /// <summary>Logs in at once, or fails asking for credentials when the user name is "fail".</summary>
    private sealed class Source(Crea.Services.Sources.NodeSourceType type, Node root, Crea.Services.Sources.NodeSources sources) : Crea.Services.Sources.NodeSource(type, root, sources)
    {
        protected override void Login(Crea.Net.UpdateFlags flags)
        {
            if (Subscription?.UpdateOptions.Username == "fail")
            {
                SetAuthFailed(challenge: true);
            }
            else
            {
                SetActive();
            }
        }
    }
}
