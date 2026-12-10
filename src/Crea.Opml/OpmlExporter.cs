using System.Globalization;
using System.Text;
using Crea.Core.Model;

namespace Crea.Opml;

/// <summary>
/// Writes feed list nodes as OPML exactly as liferea does (export.c and the node providers'
/// export functions). An untrusted export ("Export Feed List") holds only feeds and folders with
/// their portable attributes; a trusted one is Crea's own feed list and holds everything.
/// </summary>
public static class OpmlExporter
{
    /// <summary>The head title liferea writes.</summary>
    public const string HeadTitle = "Liferea Feed List Export";

    /// <summary>Serializes the children of <paramref name="node"/> as an OPML document.</summary>
    /// <param name="node">The root or folder whose children to export.</param>
    /// <param name="trust">Whether to write Crea's own feed list (all details) or an exchange file.</param>
    /// <returns>The document text.</returns>
    public static string Export(Node node, OpmlTrust trust)
    {
        ArgumentNullException.ThrowIfNull(node);
        OpmlElement opml = new OpmlElement("opml").Attribute("version", "1.0");
        opml.Add("head").Add("title").Text = HeadTitle;
        OpmlElement body = opml.Add("body");
        foreach (Node child in node.Children)
        {
            AppendNode(body, child, trust);
        }

        return opml.ToDocument();
    }

    /// <summary>
    /// Writes the export to <paramref name="path"/> without ever leaving a half-written file: the
    /// document goes to "<paramref name="path"/>~" first and replaces the target by rename. Crea's
    /// own feed list is readable by the user only; exchange files by everyone, as in liferea.
    /// </summary>
    /// <param name="node">The root or folder whose children to export.</param>
    /// <param name="path">The target file.</param>
    /// <param name="trust">Whether to write Crea's own feed list or an exchange file.</param>
    public static void ExportFile(Node node, string path, OpmlTrust trust)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrEmpty(path);
        string temporary = path + "~";
        byte[] content = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(Export(node, trust));
        try
        {
            FileStreamOptions options = new() { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = trust == OpmlTrust.Trusted
                    ? UnixFileMode.UserRead | UnixFileMode.UserWrite
                    : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            }

            using (FileStream stream = new(temporary, options))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    private static void AppendNode(OpmlElement parent, Node node, OpmlTrust trust)
    {
        bool trusted = trust == OpmlTrust.Trusted;
        if (!trusted && !node.Capabilities.HasFlag(NodeCapabilities.Export))
        {
            return;
        }

        OpmlElement outline = parent.Add("outline")
            .Attribute("title", node.Title)
            .Attribute("text", node.Title) // the OPML spec requires "text"
            .Attribute("description", node.Title);
        if (node.TypeName is string type)
        {
            outline.Attribute("type", type);
        }

        if (trusted)
        {
            outline.Attribute("id", node.Id);
            outline.Attribute("sortColumn", node.SortColumn switch
            {
                NodeSortColumn.Title => "title",
                NodeSortColumn.Parent => "parent",
                NodeSortColumn.State => "state",
                _ => "time",
            });
            if (!node.SortReversed)
            {
                outline.Attribute("sortReversed", "false");
            }

            if (node.Children.Count > 0)
            {
                outline.Attribute("expanded", node.IsExpanded ? "true" : "false");
            }
        }

        if (ReferenceEquals(node.Provider, NodeProviders.Feed) && node.Subscription is Subscription feed)
        {
            AppendSubscription(outline, feed, trusted);
        }
        else if (ReferenceEquals(node.Provider, NodeProviders.Source) && node.Subscription is Subscription source)
        {
            outline.Attribute("sourceType", node.SourceType ?? string.Empty);
            AppendSubscription(outline, source, trusted);
        }
        else if (ReferenceEquals(node.Provider, NodeProviders.SearchFolder) && node.SearchFolder is SearchFolderDefinition searchFolder)
        {
            AppendSearchFolder(outline, searchFolder);
        }

        // news bins write nothing more, as in liferea

        if (ReferenceEquals(node.Provider, NodeProviders.Folder))
        {
            foreach (Node child in node.Children)
            {
                AppendNode(outline, child, trust);
            }
        }
    }

    /// <summary>liferea's subscription_export.</summary>
    private static void AppendSubscription(OpmlElement outline, Subscription subscription, bool trusted)
    {
        outline.Attribute("xmlUrl", subscription.Source ?? string.Empty);
        outline.Attribute("htmlUrl", subscription.Homepage ?? string.Empty);
        if (subscription.FilterCommand is string filter)
        {
            outline.Attribute("filtercmd", filter);
        }

        outline.Attribute("updateInterval", subscription.UpdateInterval.ToString(CultureInfo.InvariantCulture));
        if (subscription.UpdateOptions.DontUseProxy)
        {
            outline.Attribute("dontUseProxy", "true");
        }

        if (!trusted)
        {
            return;
        }

        if (subscription.CacheLimit >= 0)
        {
            outline.Attribute("cacheLimit", subscription.CacheLimit.ToString(CultureInfo.InvariantCulture));
        }
        else if (subscription.CacheLimit == CacheLimit.Unlimited)
        {
            outline.Attribute("cacheLimit", "unlimited");
        }

        AppendFlag(outline, "encAutoDownload", subscription.AutoDownloadEnclosures);
        AppendFlag(outline, "ignoreComments", subscription.IgnoreComments);
        AppendFlag(outline, "markAsRead", subscription.MarkAsRead);
        AppendFlag(outline, "html5Extract", subscription.Html5Extract);
        AppendFlag(outline, "loadItemLink", subscription.LoadItemLink);
        AppendFlag(outline, "alwaysShowInReducedMode", subscription.AlwaysShowInReducedMode);
    }

    private static void AppendFlag(OpmlElement outline, string name, bool value)
    {
        if (value)
        {
            outline.Attribute(name, "true");
        }
    }

    /// <summary>liferea's vfolder_export: options, then one child outline per rule.</summary>
    private static void AppendSearchFolder(OpmlElement outline, SearchFolderDefinition searchFolder)
    {
        outline.Attribute("matchType", searchFolder.AnyMatch ? "any" : "all");
        outline.Attribute("unreadOnly", searchFolder.UnreadOnly ? "true" : "false");
        outline.Attribute("totalCount", searchFolder.TotalCount ? "true" : "false");
        foreach (SearchRule rule in searchFolder.Rules)
        {
            outline.Add("outline")
                .Attribute("type", "rule")
                .Attribute("text", RuleCatalog.Find(rule.RuleId)?.Title(CultureInfo.CurrentUICulture) ?? rule.RuleId)
                .Attribute("rule", rule.RuleId)
                .Attribute("value", rule.Value)
                .Attribute("additive", rule.Additive ? "true" : "false");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // the leftover temporary file is harmless; the target was not touched
        }
        catch (UnauthorizedAccessException)
        {
            // same as above
        }
    }
}
