using System.Text;
using Crea.Core.Model;
using Crea.Net;
using Crea.Parsing;
using Crea.Services;
using Crea.Services.Sources;
using Crea.Services.Tests;

namespace Crea.Sources.Tests;

/// <summary>A fake server: answers requests by address (404 otherwise) and records them.</summary>
internal sealed class FakeServer : IUpdateFetcher
{
    private readonly Dictionary<string, Func<UpdateRequest, UpdateResult>> _routes = new(StringComparer.Ordinal);

    public List<UpdateRequest> Requests { get; } = [];

    /// <summary>Answers requests no route matches (null for 404).</summary>
    public Func<UpdateRequest, UpdateResult?>? Fallback { get; set; }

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

    public void Route(string url, Func<UpdateRequest, UpdateResult> answer)
    {
        lock (_routes)
        {
            _routes[url] = answer;
        }
    }

    public void Serve(string url, string body, int status = 200) => Route(url, request => Answer(request, body, status));

    public static UpdateResult Answer(UpdateRequest request, string body, int status = 200) =>
        new() { Source = request.Source, HttpStatus = status, Data = Encoding.UTF8.GetBytes(body) };

    public Task<UpdateResult> FetchAsync(UpdateRequest request, CancellationToken cancellationToken)
    {
        Func<UpdateRequest, UpdateResult>? route;
        lock (Requests)
        {
            Requests.Add(request);
        }

        lock (_routes)
        {
            _routes.TryGetValue(request.Source, out route);
        }

        return Task.FromResult(route?.Invoke(request) ?? Fallback?.Invoke(request) ?? new UpdateResult { Source = request.Source, HttpStatus = 404, Data = [] });
    }
}

/// <summary>A feed list with the update pipeline and the node source manager, against a <see cref="FakeServer"/>.</summary>
internal sealed class SourceFixture : IAsyncDisposable
{
    private readonly List<Task> _merges = [];

    public SourceFixture(params NodeSourceType[] types)
    {
        Queue = new UpdateQueue(Server, 4, H.Clock);
        Updater = new SubscriptionUpdater(Queue, new FeedParser(), Dispatcher, new UpdatePreferences { DefaultUpdateInterval = 60 }, Network, H.Clock);
        Sources = new NodeSources(H.FeedList, Updater, Queue, H.ItemState, Dispatcher, H.Clock, Directory);
        foreach (NodeSourceType type in types)
        {
            Sources.Register(type);
        }

        Updates = new FeedUpdates(H.FeedList, Updater, Network, Dispatcher, H.Clock, Sources);
        Merging = new ItemMerging(H.FeedList, H.Items, H.Nodes, H.SearchFolders, Dispatcher, () => 100, Sources.SyncsItemState);
        Updater.Updated += (_, update) =>
        {
            lock (_merges)
            {
                _merges.Add(Merging.OnUpdatedAsync(update));
            }
        };
        Sources.ErrorShown += (_, message) => Errors.Add(message);
        Sources.AuthRequired += (_, e) => AuthRequests.Add(e.Subscription);
        Network.SetOnline(true);
    }

    public Harness H { get; } = new();

    /// <summary>Runs model work one piece at a time, as the UI thread does (inline dispatching let callbacks of parallel requests change the tree at once).</summary>
    public SerialDispatcher Dispatcher { get; } = new();

    public FakeServer Server { get; } = new();

    public string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("crea-sources-").FullName;

    public NetworkMonitor Network { get; } = new(watchSystem: false);

    public UpdateQueue Queue { get; }

    public SubscriptionUpdater Updater { get; }

    public NodeSources Sources { get; }

    public FeedUpdates Updates { get; }

    public ItemMerging Merging { get; }

    public List<string> Errors { get; } = [];

    public List<Subscription> AuthRequests { get; } = [];

    /// <summary>Waits until every update, merge and source request has finished, including those they started.</summary>
    public async Task IdleAsync()
    {
        while (true)
        {
            Task[] merges;
            lock (_merges)
            {
                _merges.RemoveAll(static task => task.IsCompleted && !task.IsFaulted);
                merges = [.. _merges];
            }

            Task updates = Updates.WhenIdleAsync();
            Task sources = Sources.WhenIdleAsync();
            if (merges.Length == 0 && updates.IsCompleted && sources.IsCompleted)
            {
                await Task.WhenAll(updates, sources);
                return;
            }

            await Task.WhenAll([.. merges, updates, sources]);
        }
    }

    /// <summary>Every node below a node, depth first.</summary>
    public static IEnumerable<Node> Below(Node node) => node.Children.SelectMany(child => (IEnumerable<Node>)[child, .. Below(child)]);

    /// <summary>The tree below a node as "Title" and "Folder/" lines, indented by depth.</summary>
    public static string Tree(Node node, int depth = 0) =>
        string.Concat(node.Children.Select(child =>
            new string(' ', depth * 2) + child.Title + (FeedList.IsFolderLike(child) ? "/" : string.Empty) + "\n" + Tree(child, depth + 1)));

    public async ValueTask DisposeAsync()
    {
        Updates.Dispose();
        Sources.Dispose();
        await Queue.DisposeAsync();
        Network.Dispose();
        H.Dispose();
        System.IO.Directory.Delete(Directory, recursive: true);
    }
}
