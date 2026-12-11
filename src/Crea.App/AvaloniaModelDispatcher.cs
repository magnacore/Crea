using Avalonia.Threading;
using Crea.Core.Threading;

namespace Crea.App;

/// <summary>
/// The model thread is Avalonia's UI thread. After the UI loop has ended (shutdown saves and closes
/// the runtime) work runs inline, one piece at a time, so nothing waits for a loop that is gone.
/// </summary>
public sealed class AvaloniaModelDispatcher : IModelDispatcher
{
    private readonly Lock _detachedGate = new();
    private volatile bool _detached;

    /// <inheritdoc />
    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_detached)
        {
            lock (_detachedGate)
            {
                action();
            }

            return Task.CompletedTask;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    /// <summary>The UI loop has ended: run work inline from now on.</summary>
    public void Detach() => _detached = true;
}
