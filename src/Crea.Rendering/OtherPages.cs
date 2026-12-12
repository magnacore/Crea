using System.Text;
using System.Text.RegularExpressions;
using Crea.Core.Model;
using Crea.Net;
using Crea.Rendering.Resources;

namespace Crea.Rendering;

/// <summary>A subscription as the update monitor shows it (liferea's feedlist_to_json).</summary>
/// <param name="Id">The node id.</param>
/// <param name="Title">The node title.</param>
/// <param name="Source">The source.</param>
/// <param name="IntervalSeconds">The effective update interval, in seconds (0: no automatic updates).</param>
/// <param name="AgeSeconds">Seconds since the last download.</param>
/// <param name="CanUpdateNow">Whether the feed's own minimum interval allows an update.</param>
/// <param name="Updating">Whether an update is running.</param>
/// <param name="Error">Whether the last update failed.</param>
/// <param name="SyncState">The node source sync state (phase 11; 0 otherwise).</param>
/// <param name="NodeSourceId">The node source's root id (phase 11), or null.</param>
public sealed record MonitoredSubscription(string Id, string Title, string? Source, long IntervalSeconds, long AgeSeconds, bool CanUpdateNow, bool Updating, bool Error, int SyncState = 0, string? NodeSourceId = null)
{
    /// <summary>The status class: updating, bad (error), ok (fresh; with refrain_from_update when the feed asks to wait) or warn (outdated).</summary>
    public string Status => Updating ? "updating" : Error ? "bad" : AgeSeconds < IntervalSeconds ? (CanUpdateNow ? "ok" : "ok refrain_from_update") : "warn";
}

/// <summary>A node source as the update monitor shows it.</summary>
/// <param name="Id">The root node id.</param>
/// <param name="Title">The title.</param>
/// <param name="State">The login state.</param>
public sealed record MonitoredNodeSource(string Id, string Title, int State);

/// <summary>What the update monitor shows.</summary>
/// <param name="Subscriptions">Every subscription.</param>
/// <param name="NodeSources">Every node source.</param>
/// <param name="Queue">The update queue.</param>
public sealed record UpdateMonitorData(IReadOnlyList<MonitoredSubscription> Subscriptions, IReadOnlyList<MonitoredNodeSource> NodeSources, UpdateQueueSnapshot Queue)
{
    /// <summary>Collects the data from the feed list (liferea's feedlist_to_json).</summary>
    /// <param name="nodes">Every node of the feed list.</param>
    /// <param name="isUpdating">Whether a subscription is being updated.</param>
    /// <param name="queue">The update queue's state.</param>
    /// <param name="defaultUpdateInterval">The <c>default-update-interval</c> setting.</param>
    /// <param name="now">The current time.</param>
    /// <param name="sourceRootOf">The node source root a node belongs to (null outside sources); none when null.</param>
    /// <param name="nodeSources">The node sources and their login states.</param>
    /// <returns>The data.</returns>
    public static UpdateMonitorData Collect(IEnumerable<Node> nodes, Func<Subscription, bool> isUpdating, UpdateQueueSnapshot queue, int defaultUpdateInterval, DateTimeOffset now, Func<Node, Node?>? sourceRootOf = null, IReadOnlyList<MonitoredNodeSource>? nodeSources = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(isUpdating);
        List<MonitoredSubscription> subscriptions = [];
        foreach (Node node in nodes)
        {
            if (node.Subscription is Subscription subscription && subscription.Source is not null)
            {
                long age = (long)(now - (subscription.UpdateState.LastPoll ?? DateTimeOffset.UnixEpoch)).TotalSeconds;
                subscriptions.Add(new MonitoredSubscription(
                    node.Id,
                    node.Title,
                    subscription.Source,
                    UpdatePolicy.EffectiveInterval(subscription, defaultUpdateInterval) * 60L,
                    age,
                    UpdatePolicy.CanUpdateNow(subscription, now),
                    isUpdating(subscription),
                    subscription.Error != FetchError.None,
                    (int)node.SyncState,
                    sourceRootOf?.Invoke(node)?.Id));
            }
        }

        return new UpdateMonitorData(subscriptions, nodeSources ?? [], queue);
    }

    /// <summary>The JSON liferea's update monitor page received (feedlist_to_json with the queue).</summary>
    /// <returns>The JSON.</returns>
    public string ToJson() => JsonContracts.Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray("subscriptions");
        foreach (MonitoredSubscription subscription in Subscriptions)
        {
            writer.WriteStartObject();
            writer.WriteString("id", subscription.Id);
            writer.WriteString("title", subscription.Title);
            writer.WriteString("source", subscription.Source);
            writer.WriteNumber("syncState", subscription.SyncState);
            writer.WriteNumber("interval", subscription.IntervalSeconds);
            writer.WriteNumber("age", subscription.AgeSeconds);
            writer.WriteBoolean("canUpdateNow", subscription.CanUpdateNow);
            if (subscription.NodeSourceId is not null)
            {
                writer.WriteString("nodeSourceId", subscription.NodeSourceId);
            }

            if (subscription.Updating)
            {
                writer.WriteBoolean("updating", true);
            }

            if (subscription.Error)
            {
                writer.WriteBoolean("error", true);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("nodeSources");
        foreach (MonitoredNodeSource source in NodeSources)
        {
            writer.WriteStartObject();
            writer.WriteString("id", source.Id);
            writer.WriteString("title", source.Title);
            writer.WriteNumber("state", source.State);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("queues");
        foreach (QueueLaneState lane in Queue.Lanes)
        {
            writer.WriteStartObject();
            writer.WriteString("name", lane.Name);
            writer.WriteNumber("pending", lane.Pending);
            writer.WriteNumber("running", lane.Running);
            writer.WriteNumber("max", lane.Max);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("jobs");
        foreach (QueuedRequestState request in Queue.Requests)
        {
            writer.WriteStartObject();
            writer.WriteString("source", request.Source);
            writer.WriteString("state", request.Running ? "running" : "queued");
            writer.WriteNumber("flags", (int)request.Flags);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    });
}

/// <summary>
/// The update monitor (liferea's update_monitor template, Tools → Update Monitor): a colored box
/// per subscription, account sync states, the queue lanes and what is being fetched. The app
/// refreshes it every second; <see cref="RenderBody"/> gives the part that changes.
/// </summary>
public static class UpdateMonitorPage
{
    /// <summary>Renders the page.</summary>
    /// <param name="data">What to show.</param>
    /// <param name="options">Theme and direction.</param>
    /// <returns>The page.</returns>
    public static RenderedPage Render(UpdateMonitorData data, PageOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        string title = RenderingText.Get("UpdateMonitor");
        return new RenderedPage("update_monitor", title, PageShell.Build("update_monitor", title, null, options, RenderBody(data, options), data.ToJson()), null);
    }

    /// <summary>The page body, for refreshing it in place.</summary>
    /// <param name="data">What to show.</param>
    /// <param name="options">Theme and direction.</param>
    /// <returns>The body HTML.</returns>
    public static string RenderBody(UpdateMonitorData data, PageOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        StringBuilder body = new();
        body.Append("<div class=\"content\" dir=\"").Append(options.AppDirection == "rtl" ? "rtl" : "ltr").Append("\"><h1>").Append(T("UpdateMonitor")).Append("</h1><p>")
            .Append(T("UpdateMonitorIntro")).Append("</p><table id=\"update_monitor_feeds\"><tr><td>");
        foreach (MonitoredSubscription subscription in data.Subscriptions)
        {
            body.Append("<span class=\"update_monitor_feed update_monitor_status ").Append(subscription.Status).Append("\" title=\"")
                .Append(PageShell.Encode($"{subscription.Title} age={subscription.AgeSeconds} interval={subscription.IntervalSeconds}")).Append("\"></span>");
        }

        body.Append("</td></tr><tr><td id=\"update_monitor_legend\">").Append(T("Legend"))
            .Append(" <span class=\"update_monitor_status ok\" title=\"").Append(T("StateFreshHint")).Append("\">").Append(T("StateFresh")).Append("</span>")
            .Append(" <span class=\"update_monitor_status ok refrain_from_update\" title=\"").Append(T("StateRefrainHint")).Append("\">").Append(T("StateRefrain")).Append("</span>")
            .Append(" <span class=\"update_monitor_status updating\">").Append(T("StateUpdating")).Append("</span>")
            .Append(" <span class=\"update_monitor_status warn\" title=\"").Append(T("StateOutdatedHint")).Append("\">").Append(T("StateOutdated")).Append("</span>")
            .Append(" <span class=\"update_monitor_status bad\">").Append(T("StateError")).Append("</span>")
            .Append("</td></tr></table><h2>").Append(T("AccountSync")).Append("</h2><table id=\"update_monitor_accounts\">");
        if (data.NodeSources.Count == 0)
        {
            body.Append("<tr><td>").Append(T("NoAccounts")).Append("</td></tr>");
        }

        foreach (MonitoredNodeSource source in data.NodeSources)
        {
            (string status, string text) = source.State switch
            {
                0 => ("warn", T("AccountNotConnected")),
                1 => ("warn", T("AccountLoggingIn")),
                2 => ("ok", T("AccountActive")),
                3 => ("bad", T("AccountLoginFailed")),
                _ => ("warn", PageShell.Encode(RenderingText.Get("AccountCode", source.State))),
            };
            body.Append("<tr><td>").Append(PageShell.Encode(source.Title)).Append("</td><td class=\"update_monitor_source_state\"><span class=\"update_monitor_status ")
                .Append(status).Append("\">").Append(text).Append("</span></td><td class=\"update_monitor_sync_feeds\">");
            foreach (MonitoredSubscription subscription in data.Subscriptions.Where(subscription => subscription.NodeSourceId == source.Id && subscription.Id != source.Id))
            {
                string sync = subscription.SyncState == 0 ? "ok" : subscription.SyncState > 3 ? "updating" : "warn";
                body.Append("<span class=\"update_monitor_feed update_monitor_status ").Append(sync).Append("\" title=\"")
                    .Append(PageShell.Encode($"{subscription.Title} syncState={subscription.SyncState}")).Append("\"></span>");
            }

            body.Append("</td></tr>");
        }

        body.Append("</table><h2>").Append(T("ThreadPools")).Append("</h2><table id=\"update_monitor_queues\"><thead><tr><th>").Append(T("Pool")).Append("</th><th>")
            .Append(T("Pending")).Append("</th><th>").Append(T("Running")).Append("</th><th>").Append(T("Max")).Append("</th></tr></thead><tbody>");
        foreach (QueueLaneState lane in data.Queue.Lanes)
        {
            string name = lane.Name == "high priority requests" ? T("HighPriorityLane") : lane.Name == "normal requests" ? T("NormalLane") : PageShell.Encode(lane.Name);
            body.Append("<tr><td>").Append(name).Append("</td><td>").Append(lane.Pending).Append("</td><td>").Append(lane.Running).Append("</td><td>").Append(lane.Max).Append("</td></tr>");
        }

        body.Append("</tbody></table><h2>").Append(T("Fetching")).Append("</h2><table id=\"update_monitor_jobs\"><thead><tr><th>").Append(T("Url")).Append("</th><th>")
            .Append(T("State")).Append("</th><th>").Append(T("Flags")).Append("</th></tr></thead><tbody>");
        foreach (QueuedRequestState request in data.Queue.Requests)
        {
            body.Append("<tr><td>").Append(PageShell.Encode(request.Source)).Append("</td><td>").Append(T(request.Running ? "RequestRunning" : "RequestQueued"))
                .Append("</td><td>").Append(PageShell.Encode(request.Flags.ToString())).Append("</td></tr>");
        }

        body.Append("</tbody></table></div>");
        return body.ToString();
    }

    private static string T(string name) => PageShell.Encode(RenderingText.Get(name));
}

/// <summary>
/// Gopher pages (liferea's gopher scheme handler and gopher-renderer.js): directory listings and
/// text documents rendered in C# and escaped (liferea pasted the server's text into the page as
/// HTML). Text is UTF-8 when it is valid UTF-8, else Latin-1 (liferea decoded every byte as
/// Latin-1 under a name that promised the opposite).
/// </summary>
public static partial class GopherPage
{
    /// <summary>The item type in a gopher URL: the first character of the path, '1' (directory) when there is none.</summary>
    /// <param name="url">The gopher URL.</param>
    /// <returns>The type.</returns>
    public static char ItemType(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        string rest = url.StartsWith("gopher://", StringComparison.OrdinalIgnoreCase) ? url[9..] : url;
        int slash = rest.IndexOf('/', StringComparison.Ordinal);
        return slash >= 0 && slash + 1 < rest.Length ? rest[slash + 1] : '1';
    }

    /// <summary>Whether a type is a page Crea renders (text '0', directory '1'); images and media are served as they are.</summary>
    /// <param name="type">The item type.</param>
    /// <returns>True for text and directories.</returns>
    public static bool IsPage(char type) => type is '0' or '1';

    /// <summary>Whether a type is served raw: images ('g', 'I', ':'), video ('&lt;') and audio (';').</summary>
    /// <param name="type">The item type.</param>
    /// <returns>True for media.</returns>
    public static bool IsMedia(char type) => type is 'g' or 'I' or ':' or '<' or ';';

    /// <summary>Renders a gopher document.</summary>
    /// <param name="url">The gopher URL.</param>
    /// <param name="data">The downloaded bytes.</param>
    /// <param name="options">Theme.</param>
    /// <returns>The page.</returns>
    public static RenderedPage Render(string url, byte[] data, PageOptions options)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        char type = ItemType(url);
        string text = Decode(data);
        StringBuilder body = new("<tt><div id=\"content\" class=\"content gopher\" style=\"white-space: pre\">");
        switch (type)
        {
            case '0':
                body.Append(LinkAddresses(PageShell.Encode(text)));
                break;
            case '1':
                AppendListing(body, text);
                break;
            default:
                body.Append("<b>").Append(PageShell.Encode(RenderingText.Get("GopherUnsupported"))).Append(" <a href=\"https://gopher.floodgap.com/gopher/1/")
                    .Append(PageShell.Encode(Uri.EscapeDataString(url))).Append("\">").Append(PageShell.Encode(RenderingText.Get("GopherProxy"))).Append("</a></b>");
                break;
        }

        body.Append("</div></tt>");
        return new RenderedPage("gopher", url, PageShell.Build("gopher", url, null, options, body.ToString(), null), null);
    }

    /// <summary>UTF-8 when the bytes are valid UTF-8, else Latin-1.</summary>
    /// <param name="data">The bytes.</param>
    /// <returns>The text.</returns>
    internal static string Decode(byte[] data)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(data);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(data);
        }
    }

    private static void AppendListing(StringBuilder body, string text)
    {
        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');

            // A lone "." ends a menu (RFC 1436).
            if (line == ".")
            {
                break;
            }

            string[] fields = line.Split('\t');
            char type = line.Length > 0 ? line[0] : ' ';
            string title = fields[0].Length > 0 ? fields[0][1..] : string.Empty;
            string? icon = type switch
            {
                '0' => "📄",
                '1' => "📁",
                '7' => "🔍",
                'g' or 'I' or ':' => "🖼️",
                ';' => "🎵",
                '<' => "🎬",
                '9' => "🔗",
                _ => null,
            };
            body.Append("<div class=\"gopher-item\">");
            if (type == 'i')
            {
                body.Append(title.Length == 0 ? " " : PageShell.Encode(title));
            }
            else if (icon is not null && fields.Length >= 4)
            {
                string selector = fields[1];
                string target = $"gopher://{fields[2]}:{fields[3]}/{type}{selector}";
                body.Append(icon).Append(" <a style=\"text-decoration: none\" href=\"").Append(PageShell.Encode(target)).Append("\">").Append(PageShell.Encode(title)).Append("</a>");
            }
            else
            {
                body.Append(PageShell.Encode(line));
            }

            body.Append("</div>");
        }
    }

    /// <summary>Links web and gopher addresses in already escaped text.</summary>
    private static string LinkAddresses(string escaped) =>
        Address().Replace(escaped, static match => $"<a href=\"{match.Value}\">{match.Value}</a>");

    [GeneratedRegex(@"(https?://[^\s<>""]+|gopher://[^\s<>""]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
