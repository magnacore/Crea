using Crea.Core.Model;

namespace Crea.Core.Tests.Model;

/// <summary>Merging downloads into a node's items (liferea's itemset_merge_items) and cache limits.</summary>
public sealed class ItemMergerTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static Item Item(string guid, int day, long id = 0, bool flagged = false, bool read = false)
    {
        Item item = new() { Title = "Title " + guid, SourceId = guid, HasValidGuid = true, Id = id, IsFlagged = flagged, IsRead = read };
        item.SetDescription("Body " + guid);
        item.SetTime(Day.AddDays(day));
        return item;
    }

    private static MergeOptions Options(int max = 100, bool updates = true, bool state = false, bool markAsRead = false) =>
        new(max, updates, state, markAsRead);

    [Fact]
    public void NewItemsAreSavedBottomOfTheFeedFirst()
    {
        Item[] incoming = [Item("c", 3), Item("b", 2), Item("a", 1)];
        MergePlan plan = ItemMerger.Merge([], incoming, Options());
        Assert.Equal(["a", "b", "c"], plan.NewItems.Select(static item => item.SourceId));
        Assert.Empty(plan.UpdatedItems);
        Assert.Empty(plan.DroppedItems);
    }

    [Fact]
    public void KnownGuidsAreNotAddedAgain()
    {
        Item[] existing = [Item("a", 1, id: 1), Item("b", 2, id: 2)];
        MergePlan plan = ItemMerger.Merge(existing, [Item("c", 3), Item("b", 2), Item("a", 1)], Options());
        Assert.Equal(["c"], plan.NewItems.Select(static item => item.SourceId));
        Assert.Empty(plan.UpdatedItems);
    }

    [Fact]
    public void ADuplicateInsideOneDownloadIsAddedOnce()
    {
        MergePlan plan = ItemMerger.Merge([], [Item("a", 2), Item("a", 1)], Options());
        Assert.Single(plan.NewItems);
    }

    [Fact]
    public void ItemsWithoutGuidsMatchByTitleAndDescription()
    {
        Item old = new() { Title = "Same", Id = 1 };
        old.SetDescription("Body");
        Item same = new() { Title = "Same" };
        same.SetDescription("Body");
        Item otherBody = new() { Title = "Same" };
        otherBody.SetDescription("Other body");
        Item noBody = new() { Title = "Same" }; // a missing description does not make it differ
        Item otherTitle = new() { Title = "Other" };
        otherTitle.SetDescription("Body");
        Item withGuid = new() { Title = "Same", SourceId = "g" }; // never matches an item without guid
        withGuid.SetDescription("Body");

        MergePlan plan = ItemMerger.Merge([old], [same, otherBody, noBody, otherTitle, withGuid], Options());

        Assert.Equal(new[] { withGuid, otherTitle, otherBody }.Reverse(), plan.NewItems.Reverse());
    }

    [Fact]
    public void ContentOfAKnownItemIsKeptForNormalFeeds()
    {
        Item old = Item("a", 1, id: 1);
        Item changed = Item("a", 5);
        changed.Title = "Changed title";

        MergePlan plan = ItemMerger.Merge([old], [changed], Options());

        Assert.Empty(plan.UpdatedItems); // liferea compares state only for guid matches
        Assert.Equal("Title a", old.Title);
    }

    [Fact]
    public void SyncSourcesTakeStateAndContentButNeverUnreadAgain()
    {
        Item unreadOld = Item("a", 1, id: 1);
        Item readOld = Item("b", 1, id: 2, read: true);
        Item readNew = Item("a", 6, read: true, flagged: true);
        readNew.Title = "New title";
        readNew.SetDescription("A much longer body than before");
        Item unreadNew = Item("b", 1, read: false);

        MergePlan plan = ItemMerger.Merge([unreadOld, readOld], [readNew, unreadNew], Options(state: true));

        Assert.Equal([readOld, unreadOld], plan.UpdatedItems); // bottom first; the read state differs for both
        Assert.True(unreadOld.IsRead);
        Assert.True(unreadOld.IsFlagged);
        Assert.Equal("New title", unreadOld.Title);
        Assert.Equal(Day.AddDays(6), unreadOld.Time);
        Assert.True(readOld.IsRead); // never unread again
    }

    [Fact]
    public void AnItemAddedInThisMergeIsNotAlsoReportedAsUpdated()
    {
        MergePlan plan = ItemMerger.Merge([], [Item("a", 1, read: true), Item("a", 1)], Options(state: true));
        Item added = Assert.Single(plan.NewItems);
        Assert.True(added.IsRead); // took the state of the copy above it
        Assert.Empty(plan.UpdatedItems);
    }

    [Fact]
    public void InvalidFeedsDoNotUpdateItems()
    {
        Item old = Item("a", 1, id: 1);
        MergePlan plan = ItemMerger.Merge([old], [Item("a", 1, read: true)], Options(updates: false, state: true));
        Assert.Empty(plan.UpdatedItems);
        Assert.False(old.IsRead);
    }

    [Fact]
    public void MarkAsReadMarksNewItems()
    {
        MergePlan plan = ItemMerger.Merge([], [Item("a", 1)], Options(markAsRead: true));
        Assert.True(Assert.Single(plan.NewItems).IsRead);
    }

    [Fact]
    public void TheOldestUnflaggedItemsAreDroppedBeyondTheLimit()
    {
        Item[] existing = [Item("old1", 1, id: 1), Item("old2", 2, id: 2, flagged: true), Item("old3", 3, id: 3)];
        MergePlan plan = ItemMerger.Merge(existing, [Item("new", 4)], Options(max: 3));

        Assert.Equal(["new"], plan.NewItems.Select(static item => item.SourceId));
        Assert.Equal(["old1"], plan.DroppedItems.Select(static item => item.SourceId));
    }

    [Fact]
    public void AFlaggedItemIsNeverDroppedEvenWhenRead()
    {
        Item[] existing = [Item("flagged", 1, id: 1, flagged: true, read: true), Item("plain", 2, id: 2, read: true)];
        MergePlan plan = ItemMerger.Merge(existing, [Item("new", 3)], Options(max: 2));
        Assert.Equal(["plain"], plan.DroppedItems.Select(static item => item.SourceId));
    }

    [Fact]
    public void FlaggedItemsMakeRoomForTheDownload()
    {
        // Limit 3 with 3 flagged items: liferea raises the limit to flagged + downloaded.
        Item[] existing = [Item("f1", 1, id: 1, flagged: true), Item("f2", 2, id: 2, flagged: true), Item("f3", 3, id: 3, flagged: true)];
        MergePlan plan = ItemMerger.Merge(existing, [Item("n2", 5), Item("n1", 4)], Options(max: 3));

        Assert.Equal(["n1", "n2"], plan.NewItems.Select(static item => item.SourceId));
        Assert.Empty(plan.DroppedItems);
    }

    [Fact]
    public void ADownloadLargerThanTheLimitIsCut()
    {
        Item[] incoming = [Item("d", 4), Item("c", 3), Item("b", 2), Item("a", 1)];
        MergePlan plan = ItemMerger.Merge([], incoming, Options(max: 2));
        Assert.Equal(["c", "d"], plan.NewItems.Select(static item => item.SourceId));
        Assert.Empty(plan.DroppedItems);
    }

    [Fact]
    public void ACutDownloadKeepsTheTopOfTheFeedWhateverTheDates()
    {
        // The feed's top item is older than the one below it: liferea keeps the top, not the newest.
        MergePlan plan = ItemMerger.Merge([], [Item("top", 1), Item("below", 5)], Options(max: 1));
        Assert.Equal(["top"], plan.NewItems.Select(static item => item.SourceId));
    }

    [Fact]
    public void NewItemsOlderThanEverythingKeptAreNotSaved()
    {
        Item[] existing = [Item("x", 10, id: 1), Item("y", 11, id: 2)];
        MergePlan plan = ItemMerger.Merge(existing, [Item("ancient", 1)], Options(max: 2));
        Assert.Empty(plan.NewItems);
        Assert.Empty(plan.DroppedItems);
    }

    [Fact]
    public void EqualDatesDropTheEarlierMergedItemFirst()
    {
        Item[] existing = [Item("first", 1, id: 7)];
        MergePlan plan = ItemMerger.Merge(existing, [Item("second", 1)], Options(max: 1));
        Assert.Equal(["second"], plan.NewItems.Select(static item => item.SourceId));
        Assert.Equal(["first"], plan.DroppedItems.Select(static item => item.SourceId));
    }

    [Theory]
    [InlineData(CacheLimit.Default, 100, 7, 100)]
    [InlineData(CacheLimit.Disabled, 100, 7, 7)] // liferea: unlimited
    [InlineData(CacheLimit.Unlimited, 100, 7, int.MaxValue)]
    [InlineData(25, 100, 7, 25)]
    [InlineData(-9, 100, 7, int.MaxValue)]
    [InlineData(CacheLimit.Default, -3, 7, 0)]
    public void CacheLimits(int cacheLimit, int defaultMax, int incoming, int expected) =>
        Assert.Equal(expected, CacheLimit.MaxItems(cacheLimit, defaultMax, incoming));

    [Fact]
    public void ReplaceContentForcesTheNewerContent()
    {
        Item old = Item("a", 1, id: 4, read: true);
        old.Metadata.Append("category", "old");
        Item newer = new() { Title = "New", SourceId = "a" };
        newer.SetDescription("short");
        newer.SetFallbackTime(Day.AddDays(9)); // a date that is not valid is not taken
        newer.Metadata.Append("category", "new");

        old.ReplaceContent(newer);

        Assert.Equal(("New", "short", Day.AddDays(1), 4L, true), (old.Title, old.Description, old.Time, old.Id, old.IsRead)); // no valid date: kept
        Assert.Equal(["new"], old.Metadata.GetValues("category"));
    }
}
