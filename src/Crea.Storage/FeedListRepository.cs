using System.Globalization;
using Crea.Core.Model;
using Microsoft.Data.Sqlite;

namespace Crea.Storage;

/// <summary>
/// Nodes, subscriptions with their update state and metadata, and search folder contents
/// (liferea's db_node_*, db_subscription_*, db_update_state_* and db_search_folder_* functions).
/// The feed list file stays the authority for the tree and settings; the database keeps runtime
/// state between runs.
/// </summary>
/// <param name="database">The database.</param>
/// <param name="registry">Metadata keys; stored values of unregistered keys are skipped on load, as in liferea.</param>
public sealed class FeedListRepository(CreaDatabase database, MetadataRegistry registry)
{
    private readonly CreaDatabase _database = database ?? throw new ArgumentNullException(nameof(database));
    private readonly MetadataRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    /// <summary>Creates a repository using <see cref="MetadataRegistry.Default"/>.</summary>
    /// <param name="database">The database.</param>
    public FeedListRepository(CreaDatabase database)
        : this(database, MetadataRegistry.Default)
    {
    }

    /// <summary>Writes a node's feed list row (liferea's db_node_update).</summary>
    /// <param name="node">The node.</param>
    public void SaveNode(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        _database.Run(connection => CreaDatabase.Execute(
            connection,
            null,
            "REPLACE INTO node (node_id, parent_id, title, type, expanded, view_mode, sort_column, sort_reversed) VALUES ($id, $parent, $title, $type, $expanded, 0, $sort, $reversed)",
            ("$id", node.Id),
            ("$parent", node.Parent?.Id),
            ("$title", node.Title),
            ("$type", node.TypeName),
            ("$expanded", node.IsExpanded ? 1 : 0),
            ("$sort", (int)node.SortColumn),
            ("$reversed", node.SortReversed ? 1 : 0)));
    }

    /// <summary>Deletes a node's row.</summary>
    /// <param name="nodeId">The node id.</param>
    public void RemoveNode(string nodeId) =>
        _database.Run(connection => CreaDatabase.Execute(connection, null, "DELETE FROM node WHERE node_id = $id", ("$id", nodeId)));

    /// <summary>
    /// Restores a subscription's database state onto it (liferea's db_subscription_load): whether it
    /// is discontinued, its update state and its metadata. Source and settings come from the feed list.
    /// </summary>
    /// <param name="node">A node with a subscription.</param>
    public void LoadSubscription(Node node)
    {
        Subscription subscription = RequireSubscription(node);
        _database.Run(connection =>
        {
            using (SqliteCommand command = CreaDatabase.Command(connection, null, "SELECT discontinued FROM subscription WHERE node_id = $id", ("$id", node.Id)))
            {
                object? discontinued = command.ExecuteScalar();
                if (discontinued is not null and not DBNull)
                {
                    subscription.IsDiscontinued = Convert.ToInt64(discontinued, CultureInfo.InvariantCulture) != 0;
                }
            }

            LoadUpdateState(connection, node.Id, subscription.UpdateState);

            using SqliteCommand metadata = CreaDatabase.Command(connection, null, "SELECT key, value FROM subscription_metadata WHERE node_id = $id ORDER BY nr", ("$id", node.Id));
            using SqliteDataReader reader = metadata.ExecuteReader();
            subscription.Metadata.Clear();
            while (reader.Read())
            {
                string key = reader.GetString(0);
                if (_registry.IsRegistered(key) && !reader.IsDBNull(1))
                {
                    subscription.Metadata.Restore(key, reader.GetString(1));
                }
            }

            return 0;
        });
    }

    /// <summary>Writes a subscription's row, update state and metadata in one transaction (liferea's db_subscription_update).</summary>
    /// <param name="node">A node with a subscription.</param>
    public void SaveSubscription(Node node)
    {
        Subscription subscription = RequireSubscription(node);
        _database.RunInTransaction((connection, transaction) =>
        {
            CreaDatabase.Execute(
                connection,
                transaction,
                "REPLACE INTO subscription (node_id, source, orig_source, filter_cmd, update_interval, default_interval, discontinued, available) VALUES ($id, $source, $orig, $filter, $interval, 0, $discontinued, $available)",
                ("$id", node.Id),
                ("$source", subscription.Source),
                ("$orig", subscription.OriginalSource),
                ("$filter", subscription.FilterCommand),
                ("$interval", subscription.UpdateInterval),
                ("$discontinued", subscription.IsDiscontinued ? 1 : 0),
                ("$available", node.IsAvailable ? 1 : 0));
            SaveUpdateState(connection, transaction, node.Id, subscription.UpdateState);

            // Rewritten whole: liferea's per-number REPLACE left stale rows when metadata shrank.
            CreaDatabase.Execute(connection, transaction, "DELETE FROM subscription_metadata WHERE node_id = $id", ("$id", node.Id));
            int nr = 0;
            foreach ((string key, string value) in subscription.Metadata.Entries)
            {
                CreaDatabase.Execute(
                    connection,
                    transaction,
                    "INSERT INTO subscription_metadata (node_id, nr, key, value) VALUES ($id, $nr, $key, $value)",
                    ("$id", node.Id),
                    ("$nr", ++nr),
                    ("$key", key),
                    ("$value", value));
            }

            return 0;
        });
    }

    /// <summary>Deletes a subscription; its node row, metadata, update state and search folder entries go with it (trigger).</summary>
    /// <param name="nodeId">The node id.</param>
    public void RemoveSubscription(string nodeId) =>
        _database.Run(connection => CreaDatabase.Execute(connection, null, "DELETE FROM subscription WHERE node_id = $id", ("$id", nodeId)));

    /// <summary>
    /// Deletes the rows of nodes that are no longer in the feed list (liferea's db_node_source_cleanup).
    /// </summary>
    /// <param name="root">The feed list root.</param>
    /// <returns>The ids removed.</returns>
    public IReadOnlyList<string> RemoveNodesNotIn(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        HashSet<string> present = new(StringComparer.Ordinal);
        Collect(root, present);
        return _database.RunInTransaction((connection, transaction) =>
        {
            List<string> stored = [];
            using (SqliteCommand command = CreaDatabase.Command(connection, transaction, "SELECT node_id FROM node"))
            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (!reader.IsDBNull(0))
                    {
                        stored.Add(reader.GetString(0));
                    }
                }
            }

            List<string> removed = [.. stored.Where(id => !present.Contains(id))];
            foreach (string id in removed)
            {
                CreaDatabase.Execute(connection, transaction, "DELETE FROM subscription WHERE node_id = $id", ("$id", id));
                CreaDatabase.Execute(connection, transaction, "DELETE FROM node WHERE node_id = $id", ("$id", id));
            }

            return (IReadOnlyList<string>)removed;
        });
    }

    /// <summary>The item ids in a search folder.</summary>
    /// <param name="searchFolderId">The search folder's node id.</param>
    /// <returns>The item ids.</returns>
    public IReadOnlyList<long> LoadSearchFolderIds(string searchFolderId) =>
        _database.Run(connection => ItemRepository.ReadIds(connection, "SELECT item_id FROM search_folder_items WHERE node_id = $id", ("$id", searchFolderId)));

    /// <summary>Empties a search folder (before a rebuild).</summary>
    /// <param name="searchFolderId">The search folder's node id.</param>
    public void ResetSearchFolder(string searchFolderId) =>
        _database.Run(connection => CreaDatabase.Execute(connection, null, "DELETE FROM search_folder_items WHERE node_id = $id", ("$id", searchFolderId)));

    /// <summary>Adds items to a search folder.</summary>
    /// <param name="searchFolderId">The search folder's node id.</param>
    /// <param name="items">The items (stored, with ids).</param>
    public void AddToSearchFolder(string searchFolderId, IEnumerable<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        List<Item> list = [.. items];
        _database.RunInTransaction((connection, transaction) =>
        {
            foreach (Item item in list)
            {
                CreaDatabase.Execute(
                    connection,
                    transaction,
                    "REPLACE INTO search_folder_items (node_id, parent_node_id, item_id) VALUES ($folder, $node, $id)",
                    ("$folder", searchFolderId),
                    ("$node", item.NodeId),
                    ("$id", item.Id));
            }

            return 0;
        });
    }

    /// <summary>How many items a search folder holds.</summary>
    /// <param name="searchFolderId">The search folder's node id.</param>
    /// <returns>The count.</returns>
    public int CountSearchFolder(string searchFolderId) =>
        _database.Run(connection => ItemRepository.Count(connection, "SELECT count(item_id) FROM search_folder_items WHERE node_id = $node", searchFolderId));

    /// <summary>How many unread items a search folder holds.</summary>
    /// <param name="searchFolderId">The search folder's node id.</param>
    /// <returns>The count.</returns>
    public int CountSearchFolderUnread(string searchFolderId) => _database.Run(connection => ItemRepository.Count(
        connection,
        "SELECT count(items.item_id) FROM search_folder_items JOIN items ON search_folder_items.item_id = items.item_id WHERE search_folder_items.node_id = $node AND items.read = 0",
        searchFolderId));

    private static Subscription RequireSubscription(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Subscription ?? throw new ArgumentException($"Node {node.Id} has no subscription.", nameof(node));
    }

    private static void Collect(Node node, HashSet<string> ids)
    {
        ids.Add(node.Id);
        foreach (Node child in node.Children)
        {
            Collect(child, ids);
        }
    }

    /// <summary>Poll times are stored in microseconds as liferea does; 0 means never.</summary>
    private static void LoadUpdateState(SqliteConnection connection, string nodeId, UpdateState state)
    {
        using SqliteCommand command = CreaDatabase.Command(
            connection,
            null,
            "SELECT last_modified, last_poll, last_favicon_poll, cookies, etag, max_age_minutes, syn_frequency, syn_period, ttl FROM update_state WHERE node_id = $id",
            ("$id", nodeId));
        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return;
        }

        state.LastModified = reader.IsDBNull(0) ? null : reader.GetString(0);
        state.LastPoll = FromMicroseconds(reader.IsDBNull(1) ? 0 : reader.GetInt64(1));
        state.LastFaviconPoll = FromMicroseconds(reader.IsDBNull(2) ? 0 : reader.GetInt64(2));
        state.Cookies = reader.IsDBNull(3) ? null : reader.GetString(3);
        state.ETag = reader.IsDBNull(4) ? null : reader.GetString(4);
        state.MaxAgeMinutes = reader.IsDBNull(5) ? 0 : reader.GetInt32(5);
        state.SynFrequency = reader.IsDBNull(6) ? 0 : reader.GetInt32(6);
        state.SynPeriod = reader.IsDBNull(7) ? 0 : reader.GetInt32(7);
        state.Ttl = reader.IsDBNull(8) ? 0 : reader.GetInt32(8);
    }

    private static void SaveUpdateState(SqliteConnection connection, SqliteTransaction transaction, string nodeId, UpdateState state) =>
        CreaDatabase.Execute(
            connection,
            transaction,
            "REPLACE INTO update_state (node_id, last_modified, last_poll, last_favicon_poll, cookies, etag, max_age_minutes, syn_frequency, syn_period, ttl) VALUES ($id, $modified, $poll, $favicon, $cookies, $etag, $maxAge, $synFrequency, $synPeriod, $ttl)",
            ("$id", nodeId),
            ("$modified", state.LastModified),
            ("$poll", ToMicroseconds(state.LastPoll)),
            ("$favicon", ToMicroseconds(state.LastFaviconPoll)),
            ("$cookies", state.Cookies),
            ("$etag", state.ETag),
            ("$maxAge", state.MaxAgeMinutes),
            ("$synFrequency", state.SynFrequency),
            ("$synPeriod", state.SynPeriod),
            ("$ttl", state.Ttl));

    private static long ToMicroseconds(DateTimeOffset? time) => time is DateTimeOffset t ? t.ToUnixTimeMilliseconds() * 1000 : 0;

    private static DateTimeOffset? FromMicroseconds(long microseconds) =>
        microseconds > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(microseconds / 1000) : null;
}
