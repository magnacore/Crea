using System.Text;
using System.Text.Json;
using Crea.Core.Model;

namespace Crea.Rendering;

/// <summary>What liferea's node JSON carried about a node source (phase 11 fills it).</summary>
/// <param name="Title">The source's title.</param>
/// <param name="Type">The source type id ("fl_dummy", "fl_ttrss", ...).</param>
/// <param name="LoginState">The login state, for sources that log in; null otherwise.</param>
/// <param name="StoredType">For "fl_dummy", the unknown type id the feed list names; null otherwise.</param>
public sealed record NodeSourceFacts(string Title, string Type, int? LoginState, string? StoredType = null);

/// <summary>
/// The JSON documents liferea handed to its pages (item_to_json, node_to_json), with liferea's
/// field names. Crea embeds them in rendered pages for user scripts.
/// </summary>
public static class JsonContracts
{
    /// <summary>liferea's item_to_json.</summary>
    /// <param name="item">The item.</param>
    /// <param name="feedTitle">The title of the feed the item came from, or null.</param>
    /// <param name="ignoreComments">Whether that feed ignores comment feeds.</param>
    /// <param name="duplicates">Titles of the other feeds holding the same item (same guid).</param>
    /// <returns>The JSON.</returns>
    public static string Item(Item item, string? feedTitle, bool ignoreComments, IReadOnlyList<string> duplicates)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(duplicates);
        return Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", item.Id);
            writer.WriteString("title", item.Title);
            writer.WriteString("description", item.Description);
            writer.WriteString("source", item.Link);
            writer.WriteBoolean("readStatus", item.IsRead);
            writer.WriteBoolean("flagStatus", item.IsFlagged);
            writer.WriteNumber("time", item.Time?.ToUnixTimeSeconds() ?? 0);
            writer.WriteBoolean("validTime", item.HasValidTime);
            writer.WriteBoolean("validGuid", item.HasValidGuid);
            writer.WriteBoolean("hasEnclosure", item.HasEnclosure);
            writer.WriteString("sourceId", item.SourceId);
            writer.WriteString("nodeId", item.NodeId);
            writer.WriteString("parentNodeId", item.ParentNodeId);
            WriteMetadata(writer, item.Metadata);
            if (feedTitle is not null)
            {
                writer.WriteString("feedTitle", feedTitle);
                if (ignoreComments)
                {
                    writer.WriteBoolean("ignoreComments", true);
                }
            }

            if (item.HasValidGuid)
            {
                writer.WriteStartArray("duplicates");
                foreach (string title in duplicates)
                {
                    writer.WriteStringValue(title);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        });
    }

    /// <summary>liferea's node_to_json.</summary>
    /// <param name="node">The node.</param>
    /// <param name="nodeSource">Its node source, or null.</param>
    /// <returns>The JSON.</returns>
    public static string Node(Node node, NodeSourceFacts? nodeSource)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("type", node.Provider.Id);
            writer.WriteString("id", node.Id);
            writer.WriteString("title", node.Title);
            writer.WriteNumber("unreadCount", node.UnreadCount);
            writer.WriteNumber("children", node.Children.Count);
            if (node.Subscription is Subscription subscription)
            {
                writer.WriteString("source", subscription.Source);
                writer.WriteString("origSource", subscription.OriginalSource);
                writer.WriteBoolean("discontinued", subscription.IsDiscontinued);
                writer.WriteNumber("error", (int)subscription.Error);
                writer.WriteString("updateError", subscription.UpdateError);
                writer.WriteString("httpError", subscription.HttpError);
                writer.WriteNumber("httpErrorCode", subscription.HttpErrorCode);
                writer.WriteString("filterError", subscription.FilterError);
                if (subscription.ParseErrors.Count > 0)
                {
                    writer.WriteString("parseError", string.Join(Environment.NewLine, subscription.ParseErrors));
                }

                WriteMetadata(writer, subscription.Metadata);
            }

            if (nodeSource is not null)
            {
                writer.WriteStartObject("nodeSource");
                writer.WriteString("title", nodeSource.Title);
                writer.WriteString("type", nodeSource.Type);
                if (nodeSource.LoginState is int state)
                {
                    writer.WriteNumber("loginState", state);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        });
    }

    /// <summary>liferea's metadata_list_to_json: an array of one-key objects; enclosures as objects.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="metadata">The metadata.</param>
    private static void WriteMetadata(Utf8JsonWriter writer, MetadataList metadata)
    {
        writer.WriteStartArray("metadata");
        foreach ((string key, string value) in metadata.Entries)
        {
            if (key == "enclosure")
            {
                if (Enclosure.Parse(value) is Enclosure enclosure)
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName(key);
                    enclosure.WriteJson(writer);
                    writer.WriteEndObject();
                }

                continue;
            }

            writer.WriteStartObject();
            writer.WriteString(key, value);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>Writes JSON with the default encoder, which escapes &lt;, &gt; and &amp; so the text is safe inside a page.</summary>
    internal static string Write(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
