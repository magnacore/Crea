using Crea.Core.Model;
using Crea.Opml;

namespace Crea.Services.Sources;

/// <summary>What reading a node source's tree file gave.</summary>
/// <param name="Read">Whether the file was there and could be read.</param>
/// <param name="Unreadable">Whether the file exists but could not be read: it must be neither overwritten nor trusted to be complete.</param>
/// <param name="NodesToUpdate">Nodes without a stored id, to update at once.</param>
/// <param name="Problems">What went wrong.</param>
public sealed record SourceTreeLoad(bool Read, bool Unreadable, IReadOnlyList<Node> NodesToUpdate, IReadOnlyList<string> Problems);

/// <summary>
/// The file holding the tree below a node source (liferea's opml_source_import_tree_from_file,
/// opml_source_export and opml_export_remove): <c>feedlist_&lt;root id&gt;.opml</c> in Crea's data
/// folder, trusted OPML like the main feed list, written by rename so it is never half written.
/// </summary>
public static class NodeSourceFiles
{
    /// <summary>The tree file of a node source.</summary>
    /// <param name="directory">Crea's data folder.</param>
    /// <param name="root">The node source root.</param>
    /// <returns>The path.</returns>
    public static string PathOf(string directory, Node root)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(root);
        return Path.Combine(directory, $"feedlist_{root.Id}.opml");
    }

    /// <summary>
    /// Reads the tree below <paramref name="root"/> from its file and marks every node in it
    /// <see cref="NodeSyncState.InitialImport"/> (liferea's node_source_new). A missing file leaves the
    /// source unavailable until its first update.
    /// </summary>
    /// <param name="directory">Crea's data folder.</param>
    /// <param name="registry">Creates the nodes.</param>
    /// <param name="root">The node source root, without children.</param>
    /// <returns>What was read.</returns>
    public static SourceTreeLoad Import(string directory, NodeRegistry registry, Node root)
    {
        ArgumentNullException.ThrowIfNull(registry);
        string path = PathOf(directory, root);
        if (!File.Exists(path))
        {
            root.IsAvailable = false;
            return new SourceTreeLoad(false, false, [], []);
        }

        OpmlImportResult result = new OpmlImporter(registry).ImportFile(path, root, OpmlTrust.Trusted);
        if (!result.Success)
        {
            root.IsAvailable = false;
            return new SourceTreeLoad(false, true, [], result.Errors);
        }

        MarkInitialImport(root);
        return new SourceTreeLoad(true, false, result.NodesToUpdate, result.Errors);
    }

    /// <summary>Writes the tree below <paramref name="root"/> to its file.</summary>
    /// <param name="directory">Crea's data folder.</param>
    /// <param name="root">The node source root.</param>
    public static void Export(string directory, Node root) => OpmlExporter.ExportFile(root, PathOf(directory, root), OpmlTrust.Trusted);

    /// <summary>Deletes the tree file of a removed or converted node source.</summary>
    /// <param name="directory">Crea's data folder.</param>
    /// <param name="root">The node source root.</param>
    public static void Delete(string directory, Node root)
    {
        string path = PathOf(directory, root);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void MarkInitialImport(Node node)
    {
        foreach (Node child in node.Children)
        {
            child.SyncState = NodeSyncState.InitialImport;
            MarkInitialImport(child);
        }
    }
}
