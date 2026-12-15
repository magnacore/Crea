namespace Crea.Core.Threading;

/// <summary>
/// Runs work on the thread that owns the model (the UI thread in the app). Background work such as
/// downloads and parsing hands its results to the model through a dispatcher, because model types
/// are not thread-safe.
/// </summary>
public interface IModelDispatcher
{
    /// <summary>Runs <paramref name="action"/> on the model thread.</summary>
    /// <param name="action">The work.</param>
    /// <returns>Completes when the work has run; faults with its exception.</returns>
    Task InvokeAsync(Action action);
}

/// <summary>
/// A dispatcher that runs work on the caller's thread, for tests and for hosts without a UI thread
/// that serialise model access themselves.
/// </summary>
public sealed class InlineModelDispatcher : IModelDispatcher
{
    /// <summary>The shared instance.</summary>
    public static InlineModelDispatcher Instance { get; } = new();

    /// <inheritdoc />
    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
        return Task.CompletedTask;
    }
}
