using Crea.Core.Model;
using Crea.Net;
using Crea.Services.Sources;

namespace Crea.Sources;

/// <summary>
/// A node source that talks to a server API (TinyTinyRSS, the Google Reader family): sends its own
/// requests through the update queue, owned by the root so removing the source cancels them, and
/// handles their results on the model thread while the source is still in the feed list.
/// </summary>
public abstract class RemoteSource : NodeSource
{
    private bool _disposed;

    /// <summary>Creates the instance.</summary>
    /// <param name="type">The type.</param>
    /// <param name="root">The root.</param>
    /// <param name="sources">The node source manager.</param>
    protected RemoteSource(NodeSourceType type, Node root, NodeSources sources)
        : base(type, root, sources)
    {
    }

    /// <summary>A request to the server with the account's HTTP options; never a command or a local file.</summary>
    /// <param name="url">The address.</param>
    /// <returns>The request.</returns>
    protected UpdateRequest NewRequest(string url) => new(url)
    {
        Username = Subscription?.UpdateOptions.Username,
        Password = Subscription?.UpdateOptions.Password,
        DontUseProxy = Subscription?.UpdateOptions.DontUseProxy ?? false,
        AllowLocalSources = false,
    };

    /// <summary>Sends a request and hands its result to <paramref name="done"/> on the model thread, unless the source is gone by then.</summary>
    /// <param name="request">The request.</param>
    /// <param name="flags">The flags (priority).</param>
    /// <param name="done">What to do with the result.</param>
    protected void Send(UpdateRequest request, UpdateFlags flags, Action<UpdateResult> done)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(done);
        Sources.Track(SendAsync(request, flags, done));
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        base.Dispose(disposing);
    }

    private async Task SendAsync(UpdateRequest request, UpdateFlags flags, Action<UpdateResult> done)
    {
        UpdateResult result;
        try
        {
            result = await Sources.Queue.SubmitAsync(Root, request, flags).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await Sources.Dispatcher.InvokeAsync(() =>
        {
            if (!_disposed && Root.Parent is not null)
            {
                done(result);
            }
        }).ConfigureAwait(false);
    }
}
