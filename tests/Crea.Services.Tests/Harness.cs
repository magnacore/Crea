using Crea.Core.Model;
using Crea.Core.Threading;
using Crea.Storage;
using Crea.Storage.Settings;

namespace Crea.Services.Tests;

/// <summary>A clock whose time and timers move only when told to.</summary>
internal sealed class TestClock : TimeProvider
{
    private readonly List<TestTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    /// <summary>Timers waiting to fire.</summary>
    public int PendingTimers
    {
        get
        {
            lock (_timers)
            {
                return _timers.Count(static timer => timer.Due is not null);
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

/// <summary>An in-memory feed list with every item service, for tests.</summary>
internal sealed class Harness : IDisposable
{
    public static readonly DateTimeOffset Day = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    public Harness()
    {
        Root = Registry.Create(NodeProviders.Root);
        Root.Title = "root";
        Nodes = new FeedListRepository(Database);
        Items = new ItemRepository(Database);
        FeedList = new FeedList(Registry, Root, Nodes, Items, _ => Saves++, InlineModelDispatcher.Instance, Clock);
        SearchFolders = new SearchFolders(FeedList, Nodes, Items, InlineModelDispatcher.Instance);
        ItemState = new ItemState(FeedList, Items, Nodes, SearchFolders);
        Merging = new ItemMerging(FeedList, Items, Nodes, SearchFolders, InlineModelDispatcher.Instance, () => Settings.MaxItemCount);
        NewsBins = new NewsBins(FeedList, ItemState);
    }

    public TestClock Clock { get; } = new();

    public CreaDatabase Database { get; } = CreaDatabase.OpenInMemory();

    public NodeRegistry Registry { get; } = new();

    public Node Root { get; }

    public FeedListRepository Nodes { get; }

    public ItemRepository Items { get; }

    public FeedList FeedList { get; }

    public SearchFolders SearchFolders { get; }

    public ItemState ItemState { get; }

    public ItemMerging Merging { get; }

    public NewsBins NewsBins { get; }

    public CreaSettings Settings { get; } = new();

    /// <summary>How often the feed list file was written.</summary>
    public int Saves { get; private set; }

    public Node AddFolder(string title, Node? parent = null)
    {
        Node folder = Registry.Create(NodeProviders.Folder);
        folder.Title = title;
        (parent ?? Root).InsertChild(folder);
        Nodes.SaveNode(folder);
        return folder;
    }

    public Node AddFeed(string title, Node? parent = null, string? source = null)
    {
        Node feed = Registry.Create(NodeProviders.Feed);
        feed.Title = title;
        feed.AttachSubscription(new Subscription(source ?? $"https://{title.ToLowerInvariant().Replace(' ', '-')}.example/feed"));
        (parent ?? Root).InsertChild(feed);
        Nodes.SaveNode(feed);
        Nodes.SaveSubscription(feed);
        return feed;
    }

    public Node AddSearchFolder(string title, bool anyMatch, params SearchRule[] rules)
    {
        Node folder = Registry.Create(NodeProviders.SearchFolder);
        folder.Title = title;
        folder.SearchFolder = new SearchFolderDefinition { AnyMatch = anyMatch };
        foreach (SearchRule rule in rules)
        {
            folder.SearchFolder.Rules.Add(rule);
        }

        Root.InsertChild(folder);
        Nodes.SaveNode(folder);
        return folder;
    }

    public static Item NewItem(string guid, int day = 0, bool read = false, bool flagged = false)
    {
        Item item = new() { Title = "Title " + guid, SourceId = guid, HasValidGuid = true, IsRead = read, IsFlagged = flagged };
        item.SetDescription("Body " + guid);
        item.SetTime(Day.AddDays(day));
        return item;
    }

    /// <summary>Stores an item in a node with its search folder membership, as a merge would.</summary>
    public Item AddItem(Node node, string guid, int day = 0, bool read = false, bool flagged = false)
    {
        Item item = NewItem(guid, day, read, flagged);
        item.NodeId = node.Id;
        item.ParentNodeId = node.Id;
        Items.Save(item, SearchFolders.MembershipOf(item));
        return item;
    }

    /// <summary>Recounts everything now.</summary>
    public void Recount() => FeedList.RecountAll();

    public void Dispose() => Database.Dispose();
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
