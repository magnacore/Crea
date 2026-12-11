using System.Globalization;
using Crea.Core.Model;
using Crea.Opml;
using Crea.Services.Resources;
using Crea.Storage;

namespace Crea.Services;

/// <summary>What loading the feed list produced.</summary>
/// <param name="Root">The root of the loaded tree.</param>
/// <param name="NodesToUpdate">Subscriptions new to Crea, to update right away (liferea's needsUpdate).</param>
/// <param name="Problems">Outlines that could not be read.</param>
/// <param name="UsedDefault">Whether the bundled default feed list was loaded because there was none.</param>
public sealed record FeedListLoadResult(Node Root, IReadOnlyList<Node> NodesToUpdate, IReadOnlyList<string> Problems, bool UsedDefault);

/// <summary>The feed list file exists but cannot be read; Crea must not start over it.</summary>
/// <param name="message">What went wrong, and where the backup is.</param>
public sealed class FeedListLoadException(string message) : Exception(message);

/// <summary>
/// Loads the feed list at startup (liferea's node_source_setup_root and node_source_import_feedlist):
/// the trusted <c>feedlist.opml</c>, backed up as <c>feedlist.opml.backup</c> once it has been read,
/// or the bundled default feed list for the user's language when there is none; then the stored
/// state of every subscription and node, and the removal of stored nodes that are gone.
/// </summary>
public static class FeedListLoader
{
    /// <summary>Loads the feed list.</summary>
    /// <param name="feedListPath">The feed list file.</param>
    /// <param name="registry">The node registry to create nodes in.</param>
    /// <param name="nodes">Node and subscription storage.</param>
    /// <param name="culture">The UI culture, choosing the default feed list.</param>
    /// <returns>The loaded tree.</returns>
    /// <exception cref="FeedListLoadException">The feed list file exists but cannot be read.</exception>
    public static FeedListLoadResult Load(string feedListPath, NodeRegistry registry, FeedListRepository nodes, CultureInfo culture)
    {
        ArgumentException.ThrowIfNullOrEmpty(feedListPath);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(culture);

        Node root = registry.Create(NodeProviders.Root);
        root.Title = "root";
        OpmlImporter importer = new(registry);
        OpmlImportResult imported;
        bool usedDefault = false;
        string backupPath = feedListPath + ".backup";
        if (File.Exists(feedListPath))
        {
            imported = importer.ImportFile(feedListPath, root, OpmlTrust.Trusted);
            if (!imported.Success)
            {
                throw new FeedListLoadException(ServicesText.Get("FeedListUnreadable", feedListPath, string.Join("; ", imported.Errors), backupPath));
            }

            // Only a feed list that was read is worth keeping as the backup.
            File.Copy(feedListPath, backupPath, overwrite: true);
        }
        else
        {
            using Stream defaultList = OpenDefaultFeedList(culture) ?? throw new FeedListLoadException(ServicesText.Get("NoDefaultFeedList"));
            imported = importer.Import(defaultList, root, OpmlTrust.Trusted);
            usedDefault = true;
        }

        foreach (Node node in Descendants(root))
        {
            if (node.Subscription is not null)
            {
                nodes.LoadSubscription(node);
            }

            nodes.SaveNode(node);
        }

        nodes.RemoveNodesNotIn(root);
        return new FeedListLoadResult(root, imported.NodesToUpdate, imported.Errors, usedDefault);
    }

    /// <summary>
    /// The bundled default feed list for a culture: the full name (pt_BR), then the language (pt),
    /// then English. liferea cut every name to two letters, so the Brazilian list was never used.
    /// </summary>
    /// <param name="culture">The UI culture.</param>
    /// <returns>The OPML stream, or null if none is bundled.</returns>
    public static Stream? OpenDefaultFeedList(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        string[] names = [culture.Name.Replace('-', '_'), culture.TwoLetterISOLanguageName, "en"];
        foreach (string name in names.Where(static name => name.Length > 0 && name != "iv"))
        {
            Stream? stream = typeof(FeedListLoader).Assembly.GetManifestResourceStream($"DefaultFeedLists.feedlist_{name}.opml");
            if (stream is not null)
            {
                return stream;
            }
        }

        return null;
    }

    private static IEnumerable<Node> Descendants(Node node)
    {
        foreach (Node child in node.Children)
        {
            yield return child;
            foreach (Node descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
