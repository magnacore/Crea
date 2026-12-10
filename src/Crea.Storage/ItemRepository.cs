using System.Globalization;
using Crea.Core.Model;
using Microsoft.Data.Sqlite;

namespace Crea.Storage;

/// <summary>
/// Which search folders an item belongs to after a change; the caller evaluates the rules
/// (liferea did this inside db_item_update through vfolder_get_all_with_item_id).
/// </summary>
/// <param name="Matching">Search folders whose rules the item now matches.</param>
/// <param name="NotMatching">All other search folders.</param>
public sealed record SearchFolderMembership(IReadOnlyCollection<string> Matching, IReadOnlyCollection<string> NotMatching);

/// <summary>Items and their metadata (liferea's db_item_* and db_itemset_* functions).</summary>
/// <param name="database">The database.</param>
/// <param name="registry">Metadata keys; stored values of unregistered keys are skipped on load, as in liferea.</param>
public sealed class ItemRepository(CreaDatabase database, MetadataRegistry registry)
{
    private const string Columns =
        "title, read, updated, popup, marked, source, source_id, valid_guid, description, date, comment_feed_id, comment, item_id, parent_item_id, node_id, parent_node_id";

    private readonly CreaDatabase _database = database ?? throw new ArgumentNullException(nameof(database));
    private readonly MetadataRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    /// <summary>Creates a repository using <see cref="MetadataRegistry.Default"/>.</summary>
    /// <param name="database">The database.</param>
    public ItemRepository(CreaDatabase database)
        : this(database, MetadataRegistry.Default)
    {
    }

    /// <summary>Loads an item with its metadata.</summary>
    /// <param name="id">The item id.</param>
    /// <returns>The item, or null.</returns>
    public Item? Load(long id) => _database.Run(connection =>
    {
        using SqliteCommand command = CreaDatabase.Command(connection, null, $"SELECT {Columns} FROM items WHERE item_id = $id", ("$id", id));
        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        Item item = new()
        {
            Id = reader.GetInt64(12),
            Title = reader.IsDBNull(0) ? null : reader.GetString(0),
            IsRead = reader.GetInt64(1) != 0,
            IsFlagged = reader.GetInt64(4) != 0,
            Link = reader.IsDBNull(5) ? null : reader.GetString(5),
            SourceId = reader.IsDBNull(6) ? null : reader.GetString(6),
            HasValidGuid = reader.GetInt64(7) != 0,
            NodeId = reader.IsDBNull(14) ? null : reader.GetString(14),
            ParentNodeId = reader.IsDBNull(15) ? null : reader.GetString(15),
        };
        item.SetDescription(reader.IsDBNull(8) ? string.Empty : reader.GetString(8));

        // Whether the date came from the feed is not stored; liferea's loaded items never have a
        // valid date either, so the stored date is restored as a fallback date.
        long date = reader.IsDBNull(9) ? 0 : reader.GetInt64(9);
        if (date > 0)
        {
            item.SetFallbackTime(DateTimeOffset.FromUnixTimeSeconds(date));
        }

        LoadMetadata(connection, item);
        return item;
    });

    /// <summary>The ids of the items of a node.</summary>
    /// <param name="nodeId">The node id.</param>
    /// <returns>The item ids.</returns>
    public IReadOnlyList<long> LoadIds(string nodeId) =>
        _database.Run(connection => ReadIds(connection, "SELECT item_id FROM items WHERE node_id = $node", ("$node", nodeId)));

    /// <summary>A page of all item ids, for rebuilding search folders in batches.</summary>
    /// <param name="offset">How many ids to skip.</param>
    /// <param name="limit">The most ids to return.</param>
    /// <returns>The ids.</returns>
    public IReadOnlyList<long> LoadIdsPage(long offset, int limit) =>
        _database.Run(connection => ReadIds(connection, "SELECT item_id FROM items WHERE comment = 0 LIMIT $limit OFFSET $offset", ("$limit", limit), ("$offset", offset)));

    /// <summary>
    /// Writes an item with its metadata and, if given, its search folder membership, in one
    /// transaction. A new item (id 0) gets its id here.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="membership">The search folders the item now does and does not match, or null.</param>
    public void Save(Item item, SearchFolderMembership? membership = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        _database.RunInTransaction((connection, transaction) =>
        {
            CreaDatabase.Execute(
                connection,
                transaction,
                $"REPLACE INTO items ({Columns}) VALUES ($title, $read, 0, 0, $marked, $source, $sourceId, $validGuid, $description, $date, NULL, 0, $id, 0, $node, $parent)",
                ("$title", item.Title),
                ("$read", item.IsRead ? 1 : 0),
                ("$marked", item.IsFlagged ? 1 : 0),
                ("$source", item.Link),
                ("$sourceId", item.SourceId),
                ("$validGuid", item.HasValidGuid ? 1 : 0),
                ("$description", item.Description),
                ("$date", item.Time?.ToUnixTimeSeconds() ?? 0),
                ("$id", item.Id == 0 ? null : item.Id),
                ("$node", item.NodeId),
                ("$parent", item.ParentNodeId));
            if (item.Id == 0)
            {
                using SqliteCommand rowId = CreaDatabase.Command(connection, transaction, "SELECT last_insert_rowid()");
                item.Id = Convert.ToInt64(rowId.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            // liferea only REPLACEd rows by number, so metadata that shrank kept its old extra rows.
            CreaDatabase.Execute(connection, transaction, "DELETE FROM metadata WHERE item_id = $id", ("$id", item.Id));
            int nr = 0;
            foreach ((string key, string value) in item.Metadata.Entries)
            {
                CreaDatabase.Execute(
                    connection,
                    transaction,
                    "INSERT INTO metadata (item_id, nr, key, value) VALUES ($id, $nr, $key, $value)",
                    ("$id", item.Id),
                    ("$nr", ++nr),
                    ("$key", key),
                    ("$value", value));
            }

            UpdateMembership(connection, transaction, item, membership);
            return 0;
        });
    }

    /// <summary>Writes only the read and flag state (and search folder membership); a new item is saved whole.</summary>
    /// <param name="item">The item.</param>
    /// <param name="membership">The search folders the item now does and does not match, or null.</param>
    public void SaveState(Item item, SearchFolderMembership? membership = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Id == 0)
        {
            Save(item, membership);
            return;
        }

        _database.RunInTransaction((connection, transaction) =>
        {
            UpdateMembership(connection, transaction, item, membership);
            CreaDatabase.Execute(
                connection,
                transaction,
                "UPDATE items SET read = $read, marked = $marked, updated = 0 WHERE item_id = $id",
                ("$read", item.IsRead ? 1 : 0),
                ("$marked", item.IsFlagged ? 1 : 0),
                ("$id", item.Id));
            return 0;
        });
    }

    /// <summary>Deletes an item; its metadata and search folder entries go with it (trigger).</summary>
    /// <param name="id">The item id.</param>
    public void Remove(long id) => _database.Run(connection =>
        CreaDatabase.Execute(connection, null, "DELETE FROM items WHERE item_id = $id OR (comment = 1 AND parent_item_id = $id)", ("$id", id)));

    /// <summary>Deletes all items of a node.</summary>
    /// <param name="nodeId">The node id.</param>
    public void RemoveAll(string nodeId) => _database.Run(connection =>
        CreaDatabase.Execute(connection, null, "DELETE FROM items WHERE node_id = $node OR (comment = 1 AND parent_node_id = $node)", ("$node", nodeId)));

    /// <summary>The ids of all items with this GUID (duplicates across feeds).</summary>
    /// <param name="guid">The item GUID.</param>
    /// <returns>The item ids.</returns>
    public IReadOnlyList<long> FindIdsByGuid(string guid) =>
        _database.Run(connection => ReadIds(connection, "SELECT item_id FROM items WHERE source_id = $guid", ("$guid", guid)));

    /// <summary>The nodes holding an item with this GUID.</summary>
    /// <param name="guid">The item GUID.</param>
    /// <returns>The node ids.</returns>
    public IReadOnlyList<string> FindNodeIdsByGuid(string guid) => _database.Run(connection =>
    {
        using SqliteCommand command = CreaDatabase.Command(connection, null, "SELECT node_id FROM items WHERE source_id = $guid", ("$guid", guid));
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> nodes = [];
        while (reader.Read())
        {
            nodes.Add(reader.GetString(0));
        }

        return (IReadOnlyList<string>)nodes;
    });

    /// <summary>How many unread items a node has.</summary>
    /// <param name="nodeId">The node id.</param>
    /// <returns>The count.</returns>
    public int CountUnread(string nodeId) =>
        _database.Run(connection => Count(connection, "SELECT COUNT(item_id) FROM items WHERE read = 0 AND node_id = $node", nodeId));

    /// <summary>How many items a node has.</summary>
    /// <param name="nodeId">The node id.</param>
    /// <returns>The count.</returns>
    public int Count(string nodeId) =>
        _database.Run(connection => Count(connection, "SELECT COUNT(item_id) FROM items WHERE node_id = $node", nodeId));

    internal static int Count(SqliteConnection connection, string sql, string nodeId)
    {
        using SqliteCommand command = CreaDatabase.Command(connection, null, sql, ("$node", nodeId));
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    internal static IReadOnlyList<long> ReadIds(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand command = CreaDatabase.Command(connection, null, sql, parameters);
        using SqliteDataReader reader = command.ExecuteReader();
        List<long> ids = [];
        while (reader.Read())
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    private static void UpdateMembership(SqliteConnection connection, SqliteTransaction transaction, Item item, SearchFolderMembership? membership)
    {
        if (membership is null)
        {
            return;
        }

        foreach (string searchFolder in membership.Matching)
        {
            CreaDatabase.Execute(
                connection,
                transaction,
                "REPLACE INTO search_folder_items (node_id, parent_node_id, item_id) VALUES ($folder, $node, $id)",
                ("$folder", searchFolder),
                ("$node", item.NodeId),
                ("$id", item.Id));
        }

        foreach (string searchFolder in membership.NotMatching)
        {
            CreaDatabase.Execute(
                connection,
                transaction,
                "DELETE FROM search_folder_items WHERE node_id = $folder AND item_id = $id",
                ("$folder", searchFolder),
                ("$id", item.Id));
        }
    }

    private void LoadMetadata(SqliteConnection connection, Item item)
    {
        using SqliteCommand command = CreaDatabase.Command(connection, null, "SELECT key, value FROM metadata WHERE item_id = $id ORDER BY nr", ("$id", item.Id));
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            string key = reader.GetString(0);
            if (_registry.IsRegistered(key) && !reader.IsDBNull(1))
            {
                item.Metadata.Restore(key, reader.GetString(1));
            }
        }
    }
}
