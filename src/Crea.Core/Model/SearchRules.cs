namespace Crea.Core.Model;

/// <summary>What a rule may ask about the feed an item came from.</summary>
/// <param name="Title">The feed's title.</param>
/// <param name="Source">The feed's subscription source, or null.</param>
/// <param name="ParentTitle">The title of the folder holding the feed, or null at the top.</param>
public sealed record RuleNodeFacts(string Title, string? Source, string? ParentTitle)
{
    /// <summary>The facts of a feed list node.</summary>
    /// <param name="node">The node.</param>
    /// <returns>Its facts.</returns>
    public static RuleNodeFacts Of(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return new RuleNodeFacts(node.Title, node.Subscription?.Source, node.Parent?.Title);
    }
}

/// <summary>
/// Evaluates search folder rules against items (liferea's rule.c and itemset_check_item). Text rules
/// look for the value as a case-insensitive substring; single quotes in values are ignored, as in
/// liferea. Thread-safe.
/// </summary>
public static class SearchRules
{
    /// <summary>
    /// Whether an item belongs to a search folder: with "any", at least one rule holds; with "all",
    /// every rule holds. A negated rule holds when its check fails. Without (known) rules every item
    /// matches. liferea's "any" mode looked at the unnegated check, so a negated rule could never
    /// add an item and a failing one was ignored (see docs/divergences.md).
    /// </summary>
    /// <param name="definition">The search folder's rules.</param>
    /// <param name="item">The item.</param>
    /// <param name="nodes">Finds the feed an item came from by its parent node id.</param>
    /// <returns>Whether the item matches.</returns>
    public static bool Matches(SearchFolderDefinition definition, Item item, Func<string?, RuleNodeFacts?> nodes)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(nodes);
        bool any = false;
        bool all = true;
        bool evaluated = false;
        foreach (SearchRule rule in definition.Rules)
        {
            if (RuleCatalog.Find(rule.RuleId) is null)
            {
                continue; // liferea dropped rules it did not know
            }

            evaluated = true;
            bool holds = Check(rule, item, nodes) == rule.Additive;
            any |= holds;
            all &= holds;
        }

        return !evaluated || (definition.AnyMatch ? any : all);
    }

    /// <summary>The rule's check itself, ignoring <see cref="SearchRule.Additive"/> (liferea's checkFunc).</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="item">The item.</param>
    /// <param name="nodes">Finds the feed an item came from by its parent node id.</param>
    /// <returns>Whether the check holds; false for unknown rules.</returns>
    public static bool Check(SearchRule rule, Item item, Func<string?, RuleNodeFacts?> nodes)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(nodes);
        string value = rule.Value.Replace("'", string.Empty, StringComparison.Ordinal);
        return rule.RuleId switch
        {
            "exact" => Contains(item.Title, value) || Contains(item.Description, value),
            "exact_title" => Contains(item.Title, value),
            "exact_desc" => Contains(item.Description, value),
            "exact_author" => item.Metadata.GetValues("author").Any(author => Contains(author, value))
                || item.Metadata.GetValues("creator").Any(creator => Contains(creator, value)),
            "unread" => !item.IsRead,
            "flagged" => item.IsFlagged,
            "enclosure" => item.HasEnclosure,
            "podcast" => item.Enclosures.Any(static enclosure => enclosure.MimeType?.StartsWith("audio/", StringComparison.Ordinal) == true),
            "category" => item.Metadata.GetValues("category").Contains(value, StringComparer.Ordinal),
            "feed_title" => nodes(item.ParentNodeId) is RuleNodeFacts feed && Contains(feed.Title, value),
            "feed_source" => nodes(item.ParentNodeId) is RuleNodeFacts feed && Contains(feed.Source, value),
            "parent_folder" => nodes(item.ParentNodeId) is RuleNodeFacts feed && Contains(feed.ParentTitle, value),
            _ => false,
        };
    }

    private static bool Contains(string? text, string value) =>
        text is not null && text.Contains(value, StringComparison.OrdinalIgnoreCase);
}
