using System.Globalization;
using Crea.Core.Resources;

namespace Crea.Core.Model;

/// <summary>One condition of a search folder (liferea's rule): a rule id, its value, and whether it must match.</summary>
/// <param name="RuleId">The rule id as stored in the feed list, e.g. "exact_title".</param>
/// <param name="Value">The text to look for; empty for rules without a parameter.</param>
/// <param name="Additive">True for "does contain"/"is", false for the negated form.</param>
public sealed record SearchRule(string RuleId, string Value, bool Additive);

/// <summary>A kind of search folder rule (liferea's ruleInfo): its stored id, label and whether it takes a value.</summary>
/// <param name="Id">The id stored in the feed list.</param>
/// <param name="TitleKey">The resource name of its label.</param>
/// <param name="NeedsParameter">Whether the rule takes a value.</param>
public sealed record RuleKind(string Id, string TitleKey, bool NeedsParameter)
{
    /// <summary>The rule's label in <paramref name="culture"/>, as shown in the rule editor and written to OPML.</summary>
    /// <param name="culture">The culture.</param>
    /// <returns>The label.</returns>
    public string Title(CultureInfo culture) => CoreText.Get(TitleKey, culture);
}

/// <summary>The rule kinds liferea supports, in its menu order (rule.c).</summary>
public static class RuleCatalog
{
    /// <summary>All rule kinds.</summary>
    public static IReadOnlyList<RuleKind> All { get; } =
    [
        new("exact", "RuleItem", true),
        new("exact_title", "RuleItemTitle", true),
        new("exact_desc", "RuleItemBody", true),
        new("exact_author", "RuleItemAuthor", true),
        new("unread", "RuleReadStatus", false),
        new("flagged", "RuleFlagStatus", false),
        new("enclosure", "RuleEnclosure", false),
        new("podcast", "RulePodcast", false),
        new("category", "RuleCategory", true),
        new("feed_title", "RuleFeedTitle", true),
        new("feed_source", "RuleFeedSource", true),
        new("parent_folder", "RuleParentFolder", true),
    ];

    /// <summary>Finds a rule kind by its stored id.</summary>
    /// <param name="id">The rule id.</param>
    /// <returns>The kind, or null for ids liferea does not know (such rules are dropped).</returns>
    public static RuleKind? Find(string? id) => All.FirstOrDefault(kind => kind.Id == id);
}

/// <summary>What a search folder (liferea's vfolder) shows: items matching its rules.</summary>
public sealed class SearchFolderDefinition
{
    /// <summary>True if any rule may match ("any"), false if all must ("all"). liferea's default is any.</summary>
    public bool AnyMatch { get; set; } = true;

    /// <summary>Whether only unread items are shown.</summary>
    public bool UnreadOnly { get; set; }

    /// <summary>Whether the feed list shows the total item count instead of the unread count.</summary>
    public bool TotalCount { get; set; }

    /// <summary>The rules, in order.</summary>
    public IList<SearchRule> Rules { get; } = [];

    /// <summary>The title given to a search folder that has none (liferea's vfolder_new).</summary>
    /// <param name="culture">The UI culture.</param>
    /// <returns>"New Search Folder", localized.</returns>
    public static string DefaultTitle(CultureInfo culture) => CoreText.Get("NewSearchFolder", culture);
}
