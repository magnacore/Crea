namespace Crea.Storage;

/// <summary>
/// liferea's schema version 11, verbatim (column types included: <c>node.type</c> is declared
/// INTEGER but holds the type name). Keeping it identical lets a copied liferea.db open in Crea.
/// </summary>
internal static class Schema
{
    /// <summary>The CREATE statements, safe to run on an existing database.</summary>
    public static readonly string[] Statements =
    [
        """
        CREATE TABLE IF NOT EXISTS items (
           item_id          INTEGER PRIMARY KEY AUTOINCREMENT,
           parent_item_id   INTEGER,
           node_id          TEXT,
           parent_node_id   TEXT,
           title            TEXT,
           read             INTEGER,
           updated          INTEGER,
           popup            INTEGER,
           marked           INTEGER,
           source           TEXT,
           source_id        TEXT,
           valid_guid       INTEGER,
           description      TEXT,
           date             INTEGER,
           comment_feed_id  TEXT,
           comment          INTEGER
        )
        """,
        "CREATE INDEX IF NOT EXISTS items_idx ON items (source_id)",
        "CREATE INDEX IF NOT EXISTS items_idx2 ON items (comment_feed_id)",
        "CREATE INDEX IF NOT EXISTS items_idx3 ON items (node_id)",
        "CREATE INDEX IF NOT EXISTS items_idx4 ON items (item_id)",
        "CREATE INDEX IF NOT EXISTS items_idx5 ON items (parent_item_id)",
        "CREATE INDEX IF NOT EXISTS items_idx6 ON items (parent_node_id)",
        """
        CREATE TABLE IF NOT EXISTS metadata (
           item_id  INTEGER,
           nr       INTEGER,
           key      TEXT,
           value    TEXT,
           PRIMARY KEY (item_id, nr)
        )
        """,
        "CREATE INDEX IF NOT EXISTS metadata_idx ON metadata (item_id)",
        """
        CREATE TABLE IF NOT EXISTS subscription (
           node_id           STRING,
           source            STRING,
           orig_source       STRING,
           filter_cmd        STRING,
           update_interval   INTEGER,
           default_interval  INTEGER,
           discontinued      INTEGER,
           available         INTEGER,
           PRIMARY KEY (node_id)
        )
        """,
        """
        CREATE TABLE IF NOT EXISTS subscription_metadata (
           node_id  STRING,
           nr       INTEGER,
           key      TEXT,
           value    TEXT,
           PRIMARY KEY (node_id, nr)
        )
        """,
        "CREATE INDEX IF NOT EXISTS subscription_metadata_idx ON subscription_metadata (node_id)",
        """
        CREATE TABLE IF NOT EXISTS node (
           node_id        STRING,
           parent_id      STRING,
           title          STRING,
           type           INTEGER,
           expanded       INTEGER,
           view_mode      INTEGER,
           sort_column    INTEGER,
           sort_reversed  INTEGER,
           PRIMARY KEY (node_id)
        )
        """,
        """
        CREATE TABLE IF NOT EXISTS search_folder_items (
           node_id         STRING,
           parent_node_id  STRING,
           item_id         INTEGER,
           PRIMARY KEY (node_id, item_id)
        )
        """,
        """
        CREATE TABLE IF NOT EXISTS update_state (
           node_id            STRING,
           last_modified      STRING,
           last_poll          INTEGER,
           last_favicon_poll  INTEGER,
           cookies            STRING,
           etag               STRING,
           last_update        INTEGER,
           max_age_minutes    INTEGER,
           syn_frequency      INTEGER,
           syn_period         INTEGER,
           ttl                INTEGER,
           PRIMARY KEY (node_id)
        )
        """,
    ];
}
