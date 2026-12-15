using Avalonia;
using Avalonia.Headless;
using Avalonia.Logging;

[assembly: AssemblyFixture(typeof(Crea.App.Tests.HeadlessSession))]

namespace Crea.App.Tests;

/// <summary>Builds the real Crea application for headless tests, drawn with Skia so frames can be captured.</summary>
public static class TestEntry
{
    /// <summary>The application builder (the App starts no runtime without a desktop lifetime).</summary>
    /// <returns>The builder.</returns>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>One headless Avalonia session for the whole assembly, collecting binding errors.</summary>
public sealed class HeadlessSession : IDisposable
{
    /// <summary>Starts the session.</summary>
    public HeadlessSession()
    {
        Logger.Sink = Errors;
        Session = HeadlessUnitTestSession.StartNew(typeof(TestEntry));
    }

    /// <summary>Runs work on the UI thread.</summary>
    public HeadlessUnitTestSession Session { get; }

    /// <summary>Binding and XAML problems logged so far.</summary>
    public ErrorSink Errors { get; } = new();

    /// <inheritdoc />
    public void Dispose() => Session.Dispose();

    /// <summary>
    /// Runs a test on the UI thread and rethrows its failure here. A failure must never escape into
    /// the session's dispatcher: that leaves it unable to shut down, so the test process reports
    /// the failure and then hangs at exit. Use this, never <c>Session.Dispatch</c> directly.
    /// </summary>
    /// <param name="test">The test.</param>
    /// <returns>Completes when the test has run.</returns>
    public async Task RunAsync(Func<Task> test)
    {
        ArgumentNullException.ThrowIfNull(test);
        Exception? failure = await Session.Dispatch(async () =>
        {
            try
            {
                await test();
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }, TestContext.Current.CancellationToken);
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>Runs a synchronous test on the UI thread (see <see cref="RunAsync"/>).</summary>
    /// <param name="test">The test.</param>
    /// <returns>Completes when the test has run.</returns>
    public Task Run(Action test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return RunAsync(() =>
        {
            test();
            return Task.CompletedTask;
        });
    }

    /// <summary>Collects warnings and errors of the binding and property areas.</summary>
    public sealed class ErrorSink : ILogSink
    {
        private readonly List<string> _messages = [];

        /// <summary>Takes the messages collected so far.</summary>
        /// <returns>The messages.</returns>
        public IReadOnlyList<string> Take()
        {
            lock (_messages)
            {
                List<string> taken = [.. _messages];
                _messages.Clear();
                return taken;
            }
        }

        /// <inheritdoc />
        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area is LogArea.Binding or LogArea.Property;

        /// <inheritdoc />
        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Add(area, messageTemplate, []);

        /// <inheritdoc />
        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) => Add(area, messageTemplate, propertyValues);

        private void Add(string area, string template, object?[] values)
        {
            lock (_messages)
            {
                _messages.Add(area + ": " + template + " [" + string.Join(", ", values) + "]");
            }
        }
    }
}
