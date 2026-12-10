using Microsoft.Data.Sqlite;

namespace Crea.Storage.Tests;

/// <summary>The database file: liferea's schema 11, version checks, startup cleanup and triggers (db.c).</summary>
public sealed class DatabaseTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("crea-db-").FullName;

    private string DatabaseFile => Path.Combine(_directory, "crea.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private static List<string> Query(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> rows = [];
        while (reader.Read())
        {
            rows.Add(reader.IsDBNull(0) ? "NULL" : Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        }

        return rows;
    }

    private SqliteConnection Raw()
    {
        SqliteConnection connection = new($"Data Source={DatabaseFile};Pooling=False");
        connection.Open();
        return connection;
    }

    private void Exec(string sql)
    {
        using SqliteConnection connection = Raw();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void Open_CreatesLifereasSchemaVersion11()
    {
        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        using SqliteConnection connection = Raw();
        Assert.Equal(
            ["info", "items", "metadata", "node", "search_folder_items", "sqlite_sequence", "subscription", "subscription_metadata", "update_state"],
            Query(connection, "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name"));
        Assert.Equal(
            ["items_idx", "items_idx2", "items_idx3", "items_idx4", "items_idx5", "items_idx6", "metadata_idx", "subscription_metadata_idx"],
            Query(connection, "SELECT name FROM sqlite_master WHERE type = 'index' AND name NOT LIKE 'sqlite_%' ORDER BY name"));
        Assert.Equal(["item_removal", "subscription_removal"], Query(connection, "SELECT name FROM sqlite_master WHERE type = 'trigger' ORDER BY name"));
        Assert.Equal(["11"], Query(connection, "SELECT value FROM info WHERE name = 'schemaVersion'"));
        Assert.Equal(["wal"], Query(connection, "PRAGMA journal_mode"));
        Assert.Equal(
            ["item_id", "parent_item_id", "node_id", "parent_node_id", "title", "read", "updated", "popup", "marked", "source", "source_id", "valid_guid", "description", "date", "comment_feed_id", "comment"],
            Query(connection, "SELECT name FROM pragma_table_info('items')"));
    }

    [Fact]
    public void Open_ReopensAnExistingDatabase()
    {
        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        using CreaDatabase reopened = CreaDatabase.Open(DatabaseFile);
        Assert.NotNull(reopened);
    }

    [Theory]
    [InlineData(12, "newer")]
    [InlineData(10, "only version 11")]
    public void Open_RefusesOtherSchemaVersions(int version, string message)
    {
        Exec($"CREATE TABLE info (name TEXT, value TEXT, PRIMARY KEY (name)); INSERT INTO info VALUES ('schemaVersion', '{version}');");
        DatabaseVersionException exception = Assert.Throws<DatabaseVersionException>(() => CreaDatabase.Open(DatabaseFile));
        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_TreatsLifereasFreshMarkerAsNew()
    {
        Exec("CREATE TABLE info (name TEXT, value TEXT, PRIMARY KEY (name)); INSERT INTO info VALUES ('schemaVersion', '-1');");
        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        using SqliteConnection connection = Raw();
        Assert.Equal(["11"], Query(connection, "SELECT value FROM info WHERE name = 'schemaVersion'"));
    }

    [Fact]
    public void Open_CleansUpRowsWhoseNodeOrItemIsGone()
    {
        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        Exec(
            "INSERT INTO node (node_id) VALUES ('kept000');"
            + "INSERT INTO items (item_id, node_id, comment) VALUES (1, 'kept000', 0), (2, 'gone000', 0), (3, 'kept000', 1);"
            + "INSERT INTO metadata (item_id, nr, key, value) VALUES (1, 1, 'author', 'a'), (99, 1, 'author', 'orphan');"
            + "INSERT INTO search_folder_items VALUES ('kept000', 'kept000', 1), ('gone000', 'kept000', 1), ('kept000', 'gone000', 4);"
            + "INSERT INTO subscription_metadata VALUES ('kept000', 1, 'homepage', 'h'), ('gone000', 1, 'homepage', 'h');");

        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        using SqliteConnection connection = Raw();
        Assert.Equal(["1"], Query(connection, "SELECT item_id FROM items"));
        Assert.Equal(["1"], Query(connection, "SELECT item_id FROM metadata"));
        Assert.Equal(["kept000|kept000"], Query(connection, "SELECT node_id || '|' || parent_node_id FROM search_folder_items"));
        Assert.Equal(["kept000"], Query(connection, "SELECT node_id FROM subscription_metadata"));
    }

    [Fact]
    public void Triggers_RemovingAnItemRemovesItsMetadataAndSearchFolderEntries()
    {
        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        Exec(
            "INSERT INTO node (node_id) VALUES ('n000000');"
            + "INSERT INTO items (item_id, node_id, comment) VALUES (1, 'n000000', 0);"
            + "INSERT INTO metadata VALUES (1, 1, 'author', 'a');"
            + "INSERT INTO search_folder_items VALUES ('s000000', 'n000000', 1);"
            + "DELETE FROM items WHERE item_id = 1;");

        using SqliteConnection connection = Raw();
        Assert.Empty(Query(connection, "SELECT * FROM metadata"));
        Assert.Empty(Query(connection, "SELECT * FROM search_folder_items"));
    }

    [Fact]
    public void Triggers_RemovingASubscriptionRemovesItsNodeStateAndMetadata()
    {
        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        Exec(
            "INSERT INTO subscription (node_id) VALUES ('f000000');"
            + "INSERT INTO node (node_id) VALUES ('f000000'), ('other00');"
            + "INSERT INTO subscription_metadata VALUES ('f000000', 1, 'homepage', 'h');"
            + "INSERT INTO update_state (node_id, etag) VALUES ('f000000', 'e');"
            + "INSERT INTO search_folder_items VALUES ('s000000', 'f000000', 1), ('s000000', 'other00', 2);"
            + "DELETE FROM subscription WHERE node_id = 'f000000';");

        using SqliteConnection connection = Raw();
        Assert.Equal(["other00"], Query(connection, "SELECT node_id FROM node"));
        Assert.Empty(Query(connection, "SELECT * FROM subscription_metadata"));
        Assert.Empty(Query(connection, "SELECT * FROM update_state"));
        Assert.Equal(["2"], Query(connection, "SELECT item_id FROM search_folder_items"));
    }

    [Fact]
    public void Open_VacuumsAFragmentedDatabase()
    {
        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        string description = new('x', 4000);
        Exec("INSERT INTO node (node_id) VALUES ('n000000');"
            + $"WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 3000) INSERT INTO items (node_id, comment, description) SELECT 'n000000', 0, '{description}' FROM n;");
        Exec("DELETE FROM items; PRAGMA wal_checkpoint(TRUNCATE);");
        using (SqliteConnection before = Raw())
        {
            Assert.NotEqual("0", Query(before, "PRAGMA freelist_count")[0]);
        }

        using (CreaDatabase.Open(DatabaseFile))
        {
        }

        using SqliteConnection after = Raw();
        Assert.Equal(["0"], Query(after, "PRAGMA freelist_count"));
    }

    [Fact]
    public void Run_NeverLetsTwoCallersUseTheConnectionAtOnce()
    {
        using CreaDatabase database = CreaDatabase.OpenInMemory();
        int active = 0;
        int maximum = 0;
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => database.Run(connection =>
        {
            int now = Interlocked.Increment(ref active);
            InterlockedMax(ref maximum, now);
            Thread.Sleep(10);
            Interlocked.Decrement(ref active);
            return 0;
        }));

        Assert.Equal(1, maximum);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        do
        {
            current = target;
            if (value <= current)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref target, value, current) != current);
    }

    [Fact]
    public void OpenInMemory_HasTheSameSchema()
    {
        using CreaDatabase database = CreaDatabase.OpenInMemory();
        Assert.Equal(11, database.Run(connection => Query(connection, "SELECT value FROM info WHERE name = 'schemaVersion'")).Select(int.Parse).Single());
    }
}
