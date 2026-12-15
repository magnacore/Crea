using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Crea.Storage;

/// <summary>The database file was written by a schema this version of Crea cannot use.</summary>
public sealed class DatabaseVersionException(string message) : Exception(message);

/// <summary>
/// The item database (liferea's db.c): SQLite with liferea's schema version 11, so the tables,
/// columns and triggers are exactly liferea's. One connection, used under a lock: update results
/// arrive from parallel downloads and every database operation is serialized here, as liferea
/// serialized them on its main thread.
/// </summary>
public sealed class CreaDatabase : IDisposable
{
    /// <summary>The schema version written and expected (liferea's SCHEMA_TARGET_VERSION).</summary>
    public const int SchemaVersion = 11;

    /// <summary>VACUUM when more than this percentage of pages is free (liferea's VACUUM_ON_FRAGMENTATION_RATIO).</summary>
    public const double VacuumFragmentationPercent = 10;

    private readonly SqliteConnection _connection;
    private readonly Lock _lock = new();

    private CreaDatabase(SqliteConnection connection)
    {
        _connection = connection;
    }

    /// <summary>Opens (creating if needed) the database file, checks its version, and prepares it.</summary>
    /// <param name="path">The database file.</param>
    /// <returns>The open database.</returns>
    /// <exception cref="DatabaseVersionException">The file has an unsupported schema version.</exception>
    public static CreaDatabase Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        SqliteConnectionStringBuilder builder = new() { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false };
        return Initialize(new SqliteConnection(builder.ToString()), fileBacked: true);
    }

    /// <summary>Opens a private in-memory database (tests).</summary>
    /// <returns>The open database.</returns>
    public static CreaDatabase OpenInMemory() => Initialize(new SqliteConnection("Data Source=:memory:"), fileBacked: false);

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            _connection.Dispose();
        }
    }

    /// <summary>Runs <paramref name="work"/> with exclusive use of the connection.</summary>
    internal T Run<T>(Func<SqliteConnection, T> work)
    {
        lock (_lock)
        {
            return work(_connection);
        }
    }

    /// <summary>Runs <paramref name="work"/> in a transaction with exclusive use of the connection; rolls back on failure.</summary>
    internal T RunInTransaction<T>(Func<SqliteConnection, SqliteTransaction, T> work)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            T result = work(_connection, transaction);
            transaction.Commit();
            return result;
        }
    }

    /// <summary>Executes SQL with optional parameters (name, value) and returns the affected row count.</summary>
    internal static int Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand command = Command(connection, transaction, sql, parameters);
        return command.ExecuteNonQuery();
    }

    /// <summary>Creates a command with parameters; null values are bound as SQL NULL.</summary>
    internal static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static CreaDatabase Initialize(SqliteConnection connection, bool fileBacked)
    {
        connection.Open();
        try
        {
            if (fileBacked)
            {
                Execute(connection, null, "PRAGMA journal_mode=WAL");
                Execute(connection, null, "PRAGMA page_size=32768");
                Execute(connection, null, "PRAGMA synchronous=NORMAL");
            }

            CheckVersion(connection);
            VacuumIfFragmented(connection);
            CreateSchema(connection);
            CleanUp(connection);
            CreateTriggers(connection);
            return new CreaDatabase(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A new file gets version 11. liferea migrated versions 5 to 10 (liferea 1.4 to 1.16); Crea
    /// never wrote those, so they are refused rather than migrated (see docs/divergences.md).
    /// </summary>
    private static void CheckVersion(SqliteConnection connection)
    {
        Execute(connection, null, "CREATE TABLE IF NOT EXISTS info (name TEXT, value TEXT, PRIMARY KEY (name))");
        using SqliteCommand query = Command(connection, null, "SELECT value FROM info WHERE name = 'schemaVersion'");
        object? stored = query.ExecuteScalar();
        if (stored is null || stored is DBNull)
        {
            Execute(connection, null, "REPLACE INTO info (name, value) VALUES ('schemaVersion', $v)", ("$v", SchemaVersion));
            return;
        }

        int version = Convert.ToInt32(stored, CultureInfo.InvariantCulture);
        if (version == -1)
        {
            // liferea marks a fresh info table with -1 before creating the tables
            Execute(connection, null, "REPLACE INTO info (name, value) VALUES ('schemaVersion', $v)", ("$v", SchemaVersion));
        }
        else if (version > SchemaVersion)
        {
            throw new DatabaseVersionException($"The database has schema version {version}, newer than this Crea supports ({SchemaVersion}).");
        }
        else if (version < SchemaVersion)
        {
            throw new DatabaseVersionException($"The database has schema version {version}; only version {SchemaVersion} (liferea 1.16 and later) can be opened.");
        }
    }

    private static void VacuumIfFragmented(SqliteConnection connection)
    {
        using SqliteCommand pages = Command(connection, null, "PRAGMA page_count");
        using SqliteCommand free = Command(connection, null, "PRAGMA freelist_count");
        long pageCount = Convert.ToInt64(pages.ExecuteScalar(), CultureInfo.InvariantCulture);
        long freeCount = Convert.ToInt64(free.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (pageCount > 0 && 100.0 * freeCount / pageCount > VacuumFragmentationPercent)
        {
            Execute(connection, null, "VACUUM");
        }
    }

    /// <summary>liferea's tables and indexes, created if missing.</summary>
    private static void CreateSchema(SqliteConnection connection)
    {
        using SqliteTransaction transaction = connection.BeginTransaction();
        foreach (string sql in Schema.Statements)
        {
            Execute(connection, transaction, sql);
        }

        transaction.Commit();
    }

    /// <summary>liferea's startup cleanup of rows whose node or item is gone.</summary>
    private static void CleanUp(SqliteConnection connection)
    {
        // Triggers are dropped during cleanup so it is not slowed down, then recreated.
        Execute(connection, null, "DROP TRIGGER IF EXISTS item_insert");
        Execute(connection, null, "DROP TRIGGER IF EXISTS item_update");
        Execute(connection, null, "DROP TRIGGER IF EXISTS item_removal");
        Execute(connection, null, "DROP TRIGGER IF EXISTS subscription_removal");

        using SqliteTransaction transaction = connection.BeginTransaction();
        Execute(connection, transaction, "DELETE FROM items WHERE comment = 0 AND node_id NOT IN (SELECT node_id FROM node)");
        Execute(connection, transaction, "DELETE FROM search_folder_items WHERE parent_node_id NOT IN (SELECT node_id FROM node)");
        Execute(connection, transaction, "DELETE FROM search_folder_items WHERE node_id NOT IN (SELECT node_id FROM node)");
        Execute(connection, transaction, "DELETE FROM subscription_metadata WHERE node_id NOT IN (SELECT node_id FROM node)");
        Execute(connection, transaction, "DELETE FROM metadata WHERE item_id NOT IN (SELECT item_id FROM items)");
        Execute(connection, transaction, "DELETE FROM items WHERE comment = 1"); // legacy comment items
        transaction.Commit();
    }

    private static void CreateTriggers(SqliteConnection connection)
    {
        Execute(connection, null,
            "CREATE TRIGGER item_removal DELETE ON items BEGIN "
            + "DELETE FROM metadata WHERE item_id = old.item_id; "
            + "DELETE FROM search_folder_items WHERE item_id = old.item_id; END");
        Execute(connection, null,
            "CREATE TRIGGER subscription_removal DELETE ON subscription BEGIN "
            + "DELETE FROM node WHERE node_id = old.node_id; "
            + "DELETE FROM subscription_metadata WHERE node_id = old.node_id; "
            + "DELETE FROM search_folder_items WHERE parent_node_id = old.node_id; "
            + "DELETE FROM update_state WHERE node_id = old.node_id; END");
    }
}
