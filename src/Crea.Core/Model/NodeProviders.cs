namespace Crea.Core.Model;

/// <summary>What a kind of feed list node supports (liferea's NODE_CAPABILITY_*).</summary>
[Flags]
public enum NodeCapabilities
{
    /// <summary>No capabilities.</summary>
    None = 0,

    /// <summary>Show item favicons in the item list (for nodes showing items of several feeds).</summary>
    ShowItemFavicons = 1 << 0,

    /// <summary>Children can be added.</summary>
    AddChildren = 1 << 1,

    /// <summary>Children can be removed.</summary>
    RemoveChildren = 1 << 2,

    /// <summary>Sub folders can be created and removed.</summary>
    Subfolders = 1 << 3,

    /// <summary>Single items can be removed.</summary>
    RemoveItems = 1 << 5,

    /// <summary>Accepts item copies (drag and drop target).</summary>
    ReceiveItems = 1 << 6,

    /// <summary>Children can be reordered by drag and drop.</summary>
    Reorder = 1 << 7,

    /// <summary>Shows the unread count in the feed list.</summary>
    ShowUnreadCount = 1 << 8,

    /// <summary>Shows the total item count in the feed list.</summary>
    ShowItemCount = 1 << 9,

    /// <summary>Always has a subscription and can be updated.</summary>
    Update = 1 << 10,

    /// <summary>Its children can be updated.</summary>
    UpdateChildren = 1 << 11,

    /// <summary>Can download a favicon.</summary>
    UpdateFavicon = 1 << 12,

    /// <summary>Can be exported to OPML safely.</summary>
    Export = 1 << 13,

    /// <summary>Its items can be exported as RSS 2.0.</summary>
    ExportItems = 1 << 14,
}

/// <summary>The item list sort column remembered per node (liferea's nodeViewSortType).</summary>
public enum NodeSortColumn
{
    /// <summary>By date (the default).</summary>
    Time = 0,

    /// <summary>By title.</summary>
    Title = 1,

    /// <summary>By the item's feed.</summary>
    Parent = 2,

    /// <summary>By flag and read state.</summary>
    State = 3,
}

/// <summary>
/// A kind of feed list node (liferea's nodeProvider): its OPML/database type id and capabilities.
/// Behaviour such as loading items and importing or exporting OPML joins this contract in the
/// phases that implement it.
/// </summary>
public interface INodeProvider
{
    /// <summary>The type id used in OPML and the database (feeds use their format name instead).</summary>
    string Id { get; }

    /// <summary>What nodes of this kind support.</summary>
    NodeCapabilities Capabilities { get; }
}

/// <summary>The built-in node kinds, with liferea's capabilities.</summary>
public static class NodeProviders
{
    /// <summary>A subscribed feed.</summary>
    public static INodeProvider Feed { get; } = new BuiltInNodeProvider(
        "feed",
        NodeCapabilities.ShowUnreadCount | NodeCapabilities.Update | NodeCapabilities.UpdateFavicon
        | NodeCapabilities.Export | NodeCapabilities.ExportItems);

    /// <summary>A folder of feeds and folders.</summary>
    public static INodeProvider Folder { get; } = new BuiltInNodeProvider(
        "folder",
        NodeCapabilities.ShowItemFavicons | NodeCapabilities.AddChildren | NodeCapabilities.RemoveChildren
        | NodeCapabilities.Subfolders | NodeCapabilities.Reorder | NodeCapabilities.ShowUnreadCount
        | NodeCapabilities.UpdateChildren | NodeCapabilities.Export);

    /// <summary>The invisible root of the feed list.</summary>
    public static INodeProvider Root { get; } = new BuiltInNodeProvider(
        "root",
        NodeCapabilities.AddChildren | NodeCapabilities.RemoveChildren | NodeCapabilities.Subfolders
        | NodeCapabilities.Reorder | NodeCapabilities.ShowUnreadCount | NodeCapabilities.UpdateChildren
        | NodeCapabilities.Export);

    /// <summary>A search folder (liferea's "vfolder").</summary>
    public static INodeProvider SearchFolder { get; } = new BuiltInNodeProvider(
        "vfolder",
        NodeCapabilities.ShowItemFavicons | NodeCapabilities.ShowUnreadCount | NodeCapabilities.ExportItems);

    /// <summary>A news bin that keeps copies of items.</summary>
    public static INodeProvider NewsBin { get; } = new BuiltInNodeProvider(
        "newsbin",
        NodeCapabilities.ReceiveItems | NodeCapabilities.ShowUnreadCount | NodeCapabilities.ShowItemCount
        | NodeCapabilities.ExportItems);

    /// <summary>The root of a node source such as an online account.</summary>
    public static INodeProvider Source { get; } = new BuiltInNodeProvider(
        "source",
        NodeCapabilities.ShowUnreadCount | NodeCapabilities.ShowItemFavicons | NodeCapabilities.UpdateChildren
        | NodeCapabilities.Update | NodeCapabilities.UpdateFavicon | NodeCapabilities.AddChildren
        | NodeCapabilities.RemoveChildren);

    /// <summary>All built-in kinds.</summary>
    public static IReadOnlyList<INodeProvider> All { get; } = [Feed, Folder, Root, SearchFolder, NewsBin, Source];

    private sealed record BuiltInNodeProvider(string Id, NodeCapabilities Capabilities) : INodeProvider;
}
