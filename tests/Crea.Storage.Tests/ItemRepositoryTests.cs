using Crea.Core.Model;

namespace Crea.Storage.Tests;

/// <summary>Items and their metadata (liferea's db_item_* and db_itemset_*).</summary>
public sealed class ItemRepositoryTests : IDisposable
{
    private readonly CreaDatabase _database = CreaDatabase.OpenInMemory();
    private readonly ItemRepository _items;

    public ItemRepositoryTests()
    {
        _items = new ItemRepository(_database);
    }

    public void Dispose() => _database.Dispose();

    private static Item NewItem(string nodeId = "feed000", string title = "T")
    {
        Item item = new() { Title = title, NodeId = nodeId, ParentNodeId = nodeId };
        item.SetDescription("<div>D</div>");
        return item;
    }

    [Fact]
    public void Save_AssignsAnIdAndLoadRestoresTheItem()
    {
        Item item = new()
        {
            Title = "Title",
            Link = "https://example.com/post",
            SourceId = "guid-1",
            HasValidGuid = true,
            IsRead = true,
            IsFlagged = true,
            NodeId = "feed000",
            ParentNodeId = "feed000",
        };
        item.SetDescription("<div xmlns=\"http://www.w3.org/1999/xhtml\">Body</div>");
        item.SetTime(DateTimeOffset.FromUnixTimeSeconds(1415211878));
        item.Metadata.Append("author", "Ann");
        item.Metadata.Append("category", "a");
        item.Metadata.Append("category", "b");
        item.AddEnclosure(new Enclosure("https://example.com/a.mp3", "audio/mpeg", 10));

        _items.Save(item);
        Assert.NotEqual(0, item.Id);

        Item loaded = _items.Load(item.Id)!;
        Assert.Equal((item.Id, "Title", "https://example.com/post", "guid-1"), (loaded.Id, loaded.Title, loaded.Link, loaded.SourceId));
        Assert.True(loaded.HasValidGuid && loaded.IsRead && loaded.IsFlagged && loaded.HasEnclosure);
        Assert.Equal(item.Description, loaded.Description);
        Assert.Equal(("feed000", "feed000"), (loaded.NodeId, loaded.ParentNodeId));
        Assert.Equal(1415211878, loaded.Time?.ToUnixTimeSeconds());
        Assert.False(loaded.HasValidTime); // not stored, as in liferea
        Assert.Equal(item.Metadata.Entries, loaded.Metadata.Entries);
    }

    [Fact]
    public void Load_ReturnsNullForAnUnknownId()
    {
        Assert.Null(_items.Load(12345));
    }

    [Fact]
    public void Load_MissingDescriptionBecomesEmptyAndNoDateStaysNull()
    {
        Item item = new() { Title = "T", NodeId = "feed000" };
        _items.Save(item);
        Item loaded = _items.Load(item.Id)!;
        Assert.Equal(string.Empty, loaded.Description);
        Assert.Null(loaded.Time);
    }

    [Fact]
    public void Save_ReplacesMetadataWithoutLeavingStaleRows()
    {
        // liferea only replaced rows by number, so shrinking metadata kept its old extra values.
        Item item = NewItem();
        item.Metadata.Append("category", "a");
        item.Metadata.Append("category", "b");
        item.Metadata.Append("category", "c");
        _items.Save(item);

        Item shorter = _items.Load(item.Id)!;
        shorter.Metadata.Set("category", "only");
        _items.Save(shorter);

        Assert.Equal(new[] { "only" }, _items.Load(item.Id)!.Metadata.GetValues("category"));
    }

    [Fact]
    public void Load_SkipsMetadataOfUnregisteredKeys()
    {
        MetadataRegistry registry = MetadataRegistry.CreateDefault();
        registry.Register("feed-id", MetadataType.Text);
        Item item = NewItem();
        item.Metadata.Set("feed-id", "42");
        item.Metadata.Set("author", "Ann");
        new ItemRepository(_database, registry).Save(item);

        Assert.Equal("42", new ItemRepository(_database, registry).Load(item.Id)!.Metadata.Get("feed-id"));
        Assert.Null(_items.Load(item.Id)!.Metadata.Get("feed-id")); // default registry does not know it
        Assert.Equal("Ann", _items.Load(item.Id)!.Metadata.Get("author"));
    }

    [Fact]
    public void Load_DoesNotReEscapeStoredValues()
    {
        Item item = NewItem();
        item.Metadata.Append("author", "Tom & Jerry"); // checked once: stored as "Tom &amp; Jerry"
        item.Metadata.Set("creator", "a & b");          // stored unchecked
        _items.Save(item);

        Item loaded = _items.Load(item.Id)!;
        Assert.Equal("Tom &amp; Jerry", loaded.Metadata.Get("author"));
        Assert.Equal("a & b", loaded.Metadata.Get("creator")); // re-checking on load would escape it
    }

    [Fact]
    public void SaveState_WritesOnlyReadAndFlag()
    {
        Item item = NewItem(title: "Original");
        _items.Save(item);
        item.Title = "Changed";
        item.IsRead = true;
        item.IsFlagged = true;

        _items.SaveState(item);

        Item loaded = _items.Load(item.Id)!;
        Assert.Equal(("Original", true, true), (loaded.Title, loaded.IsRead, loaded.IsFlagged));
    }

    [Fact]
    public void SaveState_SavesANewItemWhole()
    {
        Item item = NewItem(title: "New");
        _items.SaveState(item);
        Assert.Equal("New", _items.Load(item.Id)!.Title);
    }

    [Fact]
    public void RemoveAndRemoveAll()
    {
        Item a = NewItem("feed000");
        Item b = NewItem("feed000");
        Item c = NewItem("other00");
        foreach (Item item in new[] { a, b, c })
        {
            _items.Save(item);
        }

        _items.Remove(a.Id);
        Assert.Equal([b.Id], _items.LoadIds("feed000"));
        _items.RemoveAll("feed000");
        Assert.Empty(_items.LoadIds("feed000"));
        Assert.Equal([c.Id], _items.LoadIds("other00"));
    }

    [Fact]
    public void Counts()
    {
        Item read = NewItem();
        read.IsRead = true;
        _items.Save(read);
        _items.Save(NewItem());
        _items.Save(NewItem());

        Assert.Equal((3, 2), (_items.Count("feed000"), _items.CountUnread("feed000")));
        Assert.Equal((0, 0), (_items.Count("nothing"), _items.CountUnread("nothing")));
    }

    [Fact]
    public void Duplicates_AreFoundByGuidAcrossFeeds()
    {
        Item first = NewItem("feed000");
        first.SourceId = "shared";
        Item second = NewItem("other00");
        second.SourceId = "shared";
        _items.Save(first);
        _items.Save(second);
        _items.Save(NewItem());

        Assert.Equal([first.Id, second.Id], _items.FindIdsByGuid("shared"));
        Assert.Equal(["feed000", "other00"], _items.FindNodeIdsByGuid("shared"));
    }

    [Fact]
    public void LoadIdsPage_PagesThroughAllItems()
    {
        List<long> ids = [];
        for (int i = 0; i < 5; i++)
        {
            Item item = NewItem();
            _items.Save(item);
            ids.Add(item.Id);
        }

        Assert.Equal(ids.Take(2), _items.LoadIdsPage(0, 2));
        Assert.Equal(ids.Skip(4), _items.LoadIdsPage(4, 2));
        Assert.Empty(_items.LoadIdsPage(5, 2));
    }

    [Fact]
    public void Save_UpdatesSearchFolderMembership()
    {
        FeedListRepository feedList = new(_database);
        Item item = NewItem();
        _items.Save(item, new SearchFolderMembership(["search1", "search2"], []));
        Assert.Equal([item.Id], feedList.LoadSearchFolderIds("search1"));

        item.IsRead = true;
        _items.SaveState(item, new SearchFolderMembership(["search2"], ["search1"]));
        Assert.Empty(feedList.LoadSearchFolderIds("search1"));
        Assert.Equal([item.Id], feedList.LoadSearchFolderIds("search2"));
    }

    [Fact]
    public void Save_IsSafeFromManyThreads()
    {
        Item[] items = [.. Enumerable.Range(0, 200).Select(i => NewItem(title: $"I{i}"))];
        Parallel.ForEach(items, item => _items.Save(item));

        Assert.Equal(200, items.Select(static i => i.Id).Distinct().Count());
        Assert.Equal(200, _items.Count("feed000"));
    }
}
