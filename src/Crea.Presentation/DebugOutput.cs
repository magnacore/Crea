using System.Globalization;
using Crea.Core.Model;
using Crea.Rendering;
using Crea.Services;

namespace Crea.Presentation;

/// <summary>
/// What the <c>--debug-*</c> options turn on (liferea's debug.c): update messages on standard
/// error for <c>--debug-update</c>, and every rendered page written to <c>output.html</c> in the
/// cache folder for <c>--debug-html</c>. The other topics are accepted; Crea has nothing more to
/// print for them.
/// </summary>
public static class DebugOutput
{
    /// <summary>The file <c>--debug-html</c> writes (liferea's ~/.cache/liferea/output.html).</summary>
    public const string HtmlFileName = "output.html";

    /// <summary>Hooks the chosen topics into a running Crea.</summary>
    /// <param name="runtime">The runtime.</param>
    /// <param name="topics">The topics.</param>
    /// <param name="error">Where messages go (standard error).</param>
    public static void Attach(CreaRuntime runtime, DebugTopics topics, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(error);
        if (topics.HasFlag(DebugTopics.Update))
        {
            runtime.Updater.Updated += (_, update) => error.WriteLine(UpdateLine(update.Subscription, update.Parse?.Items.Count));
        }

        if (topics.HasFlag(DebugTopics.Html))
        {
            string path = Path.Combine(runtime.Directories.Cache, HtmlFileName);
            runtime.ContentView.PageReady += (_, page) => WriteHtml(path, page);
            runtime.ContentView.PageUpdated += (_, page) => WriteHtml(path, page);
        }
    }

    /// <summary>One update as a debug line.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="items">How many items the download held, or null when nothing was parsed.</param>
    /// <returns>The line.</returns>
    public static string UpdateLine(Subscription subscription, int? items)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        string outcome = subscription.Error == FetchError.None ? "ok" : subscription.Error.ToString().ToLowerInvariant();
        return string.Create(CultureInfo.InvariantCulture,
            $"UPDATE: |{subscription.Source}| \"{subscription.Node?.Title}\" HTTP {subscription.HttpErrorCode}, {outcome}, {(items is int count ? count + " items" : "nothing parsed")}");
    }

    /// <summary>Writes a rendered page to the debug file, replacing the last one.</summary>
    /// <param name="path">The file.</param>
    /// <param name="page">The page.</param>
    public static void WriteHtml(string path, RenderedPage page)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(page);
        string temporary = path + "~";
        File.WriteAllText(temporary, page.Html);
        File.Move(temporary, path, overwrite: true);
    }
}
