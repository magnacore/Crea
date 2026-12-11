using Crea.Core.Model;

namespace Crea.Services;

/// <summary>
/// News bins (liferea's newsbin.c): nodes the user copies items into. A news bin has a subscription
/// without a source, keeps every item, and its copies are read, unflagged and remember where they
/// came from (metadata <c>realSourceUrl</c> and <c>realSourceTitle</c>). Model thread.
/// </summary>
public sealed class NewsBins
{
    private readonly FeedList _feedList;
    private readonly ItemState _itemState;

    /// <summary>Creates the service.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="itemState">Stores the copies.</param>
    public NewsBins(FeedList feedList, ItemState itemState)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _itemState = itemState ?? throw new ArgumentNullException(nameof(itemState));
    }

    /// <summary>The news bins, in feed list order (liferea's newsbin_get_list, used by "Copy to News Bin").</summary>
    /// <returns>The news bin nodes.</returns>
    public IReadOnlyList<Node> All() => [.. _feedList.Nodes().Where(static node => ReferenceEquals(node.Provider, NodeProviders.NewsBin))];

    /// <summary>Creates a news bin (liferea's "Create News Bin" dialog result).</summary>
    /// <param name="title">The title.</param>
    /// <param name="alwaysShowInReducedMode">Whether it stays visible in the reduced feed list.</param>
    /// <returns>The news bin.</returns>
    public Node Create(string title, bool alwaysShowInReducedMode)
    {
        ArgumentNullException.ThrowIfNull(title);
        Node newsBin = _feedList.Registry.Create(NodeProviders.NewsBin);
        newsBin.Title = title;
        newsBin.AttachSubscription(new Subscription(null) { CacheLimit = CacheLimit.Unlimited, AlwaysShowInReducedMode = alwaysShowInReducedMode });
        _feedList.AddNode(newsBin);
        return newsBin;
    }

    /// <summary>Copies an item into a news bin (liferea's newsbin_add_item).</summary>
    /// <param name="newsBin">The news bin.</param>
    /// <param name="item">The item.</param>
    /// <returns>The stored copy.</returns>
    public Item AddItem(Node newsBin, Item item)
    {
        ArgumentNullException.ThrowIfNull(newsBin);
        ArgumentNullException.ThrowIfNull(item);
        if (!ReferenceEquals(newsBin.Provider, NodeProviders.NewsBin))
        {
            throw new ArgumentException($"Node {newsBin.Id} is not a news bin.", nameof(newsBin));
        }

        Item copy = item.Copy();
        copy.NodeId = newsBin.Id;
        copy.ParentNodeId = item.NodeId;
        copy.IsRead = true;
        copy.IsFlagged = false;
        Node? origin = _feedList.Find(item.NodeId);
        if (copy.Metadata.Get("realSourceUrl") is null && origin?.BaseUrl is string url)
        {
            copy.Metadata.Set("realSourceUrl", url);
        }

        if (copy.Metadata.Get("realSourceTitle") is null && origin is not null)
        {
            copy.Metadata.Set("realSourceTitle", origin.Title);
        }

        _itemState.Save(copy);
        return copy;
    }
}
