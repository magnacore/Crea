using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Core.Model;
using Crea.Presentation.Resources;
using Crea.Services;

namespace Crea.Presentation.Dialogs;

/// <summary>A rule type the editor offers (liferea's ruleInfo): its id, title and the wording of both logics.</summary>
/// <param name="Id">The rule id stored in search folders.</param>
/// <param name="Title">The type's title.</param>
/// <param name="Positive">The positive wording ("does contain").</param>
/// <param name="Negative">The negative wording ("does not contain").</param>
/// <param name="NeedsParameter">Whether the rule takes a value.</param>
public sealed record RuleType(string Id, string Title, string Positive, string Negative, bool NeedsParameter);

/// <summary>The rule types in liferea's order (rule.c rule_init).</summary>
public static class RuleTypes
{
    /// <summary>Every rule type.</summary>
    public static IReadOnlyList<RuleType> All { get; } =
    [
        Text("exact", "RuleItem"),
        Text("exact_title", "RuleItemTitle"),
        Text("exact_desc", "RuleItemBody"),
        Text("exact_author", "RuleItemAuthor"),
        new("unread", PresentationText.Get("RuleReadStatus"), PresentationText.Get("RuleIsUnread"), PresentationText.Get("RuleIsRead"), false),
        new("flagged", PresentationText.Get("RuleFlagStatus"), PresentationText.Get("RuleIsFlagged"), PresentationText.Get("RuleIsUnflagged"), false),
        new("enclosure", PresentationText.Get("RuleEnclosure"), PresentationText.Get("RuleIncluded"), PresentationText.Get("RuleNotIncluded"), false),
        new("podcast", PresentationText.Get("RulePodcast"), PresentationText.Get("RuleIncluded"), PresentationText.Get("RuleNotIncluded"), false),
        new("category", PresentationText.Get("RuleCategory"), PresentationText.Get("RuleIsSet"), PresentationText.Get("RuleIsNotSet"), true),
        Text("feed_title", "RuleFeedTitle"),
        Text("feed_source", "RuleFeedSource"),
        Text("parent_folder", "RuleParentFolder"),
    ];

    /// <summary>The index of a rule id, or 0 (the first type) for an unknown one.</summary>
    /// <param name="id">The rule id.</param>
    /// <returns>The index.</returns>
    public static int IndexOf(string id) => Math.Max(0, All.ToList().FindIndex(type => type.Id == id));

    private static RuleType Text(string id, string title) =>
        new(id, PresentationText.Get(title), PresentationText.Get("RuleDoesContain"), PresentationText.Get("RuleDoesNotContain"), true);
}

/// <summary>One rule row: type, logic, value, remove.</summary>
public sealed partial class RuleRowViewModel : ObservableObject
{
    /// <summary>Creates a row.</summary>
    /// <param name="rule">The rule shown, or null for a new "Item does contain" rule.</param>
    public RuleRowViewModel(SearchRule? rule = null)
    {
        _typeIndex = rule is null ? 0 : RuleTypes.IndexOf(rule.RuleId);
        _value = rule?.Value ?? string.Empty;
        _additive = rule?.Additive ?? true;
    }

    /// <summary>The types to choose from.</summary>
    public IReadOnlyList<RuleType> Types => RuleTypes.All;

    /// <summary>Removes the row from its editor (the row's Remove button).</summary>
    public void Remove() => Removing?.Invoke(this);

    internal Action<RuleRowViewModel>? Removing { get; set; }

    /// <summary>The chosen type.</summary>
    public RuleType Type => RuleTypes.All[TypeIndex];

    /// <summary>The two logics of the chosen type ("does contain", "does not contain").</summary>
    public IReadOnlyList<string> Logics => [Type.Positive, Type.Negative];

    /// <summary>The chosen type's index.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Type), nameof(Logics), nameof(LogicIndex))]
    private int _typeIndex;

    /// <summary>Whether the rule is positive (does contain) rather than negative.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LogicIndex))]
    private bool _additive;

    /// <summary>The value, for types that take one.</summary>
    [ObservableProperty]
    private string _value;

    /// <summary>The logic as an index into <see cref="Logics"/>.</summary>
    public int LogicIndex
    {
        get => Additive ? 0 : 1;
        set => Additive = value == 0;
    }

    /// <summary>The rule.</summary>
    /// <returns>The rule.</returns>
    public SearchRule ToRule() => new(Type.Id, Type.NeedsParameter ? Value : string.Empty, Additive);

    /// <summary>A new type keeps the value and starts positive (liferea's on_ruletype_changed).</summary>
    partial void OnTypeIndexChanged(int value) => Additive = true;
}

/// <summary>The rule editor shared by the search folder and advanced search dialogs (liferea's rule_editor.c).</summary>
public sealed class RuleEditorViewModel
{
    /// <summary>Loads the editor with copies of rules (an active search folder's rules are edited only on accept).</summary>
    /// <param name="rules">The rules.</param>
    public RuleEditorViewModel(IEnumerable<SearchRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        foreach (SearchRule rule in rules)
        {
            Rows.Add(new RuleRowViewModel(rule) { Removing = Remove });
        }
    }

    /// <summary>The rule rows.</summary>
    public ObservableCollection<RuleRowViewModel> Rows { get; } = [];

    /// <summary>Adds an "Item does contain" rule.</summary>
    /// <returns>The row.</returns>
    public RuleRowViewModel Add()
    {
        RuleRowViewModel row = new() { Removing = Remove };
        Rows.Add(row);
        return row;
    }

    /// <summary>The Add button: a new "Item does contain" rule.</summary>
    public void AddRule() => Add();

    /// <summary>Removes a rule.</summary>
    /// <param name="row">The row.</param>
    public void Remove(RuleRowViewModel row) => Rows.Remove(row);

    /// <summary>Writes the rules into a definition, replacing its own.</summary>
    /// <param name="definition">The definition.</param>
    public void SaveTo(SearchFolderDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Rules.Clear();
        foreach (RuleRowViewModel row in Rows)
        {
            definition.Rules.Add(row.ToRule());
        }
    }
}

/// <summary>
/// "Search Folder Properties" (liferea's search_folder_dialog.c): name, rules, Any/All, "Hide read
/// items", "Show total number of items". A new search folder ("New Search Folder") joins the feed
/// list only when accepted; on accept the item list is unloaded and the folder rebuilt.
/// </summary>
public sealed partial class SearchFolderViewModel : DialogViewModel
{
    private readonly FeedList _feedList;
    private readonly SearchFolders _searchFolders;
    private readonly ItemList _itemList;
    private readonly Node _node;

    /// <summary>Loads the dialog.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="searchFolders">Rebuilds the folder.</param>
    /// <param name="itemList">Unloaded on accept, as liferea does.</param>
    /// <param name="node">The search folder; a new one is not in the feed list yet.</param>
    public SearchFolderViewModel(FeedList feedList, SearchFolders searchFolders, ItemList itemList, Node node)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _searchFolders = searchFolders ?? throw new ArgumentNullException(nameof(searchFolders));
        _itemList = itemList ?? throw new ArgumentNullException(nameof(itemList));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        SearchFolderDefinition definition = node.SearchFolder ?? new SearchFolderDefinition();
        _name = node.Title;
        _anyMatch = definition.AnyMatch;
        _hideRead = definition.UnreadOnly;
        _totalCount = definition.TotalCount;
        Rules = new RuleEditorViewModel(definition.Rules);
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get("SearchFolderPropertiesTitle");

    /// <summary>The rules.</summary>
    public RuleEditorViewModel Rules { get; }

    /// <summary>The name.</summary>
    [ObservableProperty]
    private string _name;

    /// <summary>"Any Rule Matches" (true) or "All Rules Must Match".</summary>
    [ObservableProperty]
    private bool _anyMatch;

    /// <summary>"Hide read items".</summary>
    [ObservableProperty]
    private bool _hideRead;

    /// <summary>"Show total number of items".</summary>
    [ObservableProperty]
    private bool _totalCount;

    /// <summary>Completes when the folder accepted last has been rebuilt (tests).</summary>
    public Task Rebuilt { get; private set; } = Task.CompletedTask;

    /// <inheritdoc />
    public override Task<bool> AcceptAsync()
    {
        _node.Title = Name.Trim().Length > 0 ? Name.Trim() : _node.Title;
        SearchFolderDefinition definition = _node.SearchFolder ??= new SearchFolderDefinition();
        Rules.SaveTo(definition);
        definition.AnyMatch = AnyMatch;
        definition.UnreadOnly = HideRead;
        definition.TotalCount = TotalCount;
        _itemList.Unload();
        if (_node.Parent is null)
        {
            _feedList.AddNode(_node);
        }

        _feedList.NodeWasUpdated(_node);
        Rebuilt = _searchFolders.RebuildAsync(_node);
        return Task.FromResult(true);
    }
}

/// <summary>
/// "Advanced Search" (liferea's search_dialog.c): rules (starting with the search box's text),
/// Any/All; Find lists the matches and keeps the dialog open; Save Search turns the search into a
/// search folder named "Saved Search"; closing drops the results.
/// </summary>
public sealed partial class AdvancedSearchViewModel : DialogViewModel
{
    private readonly Func<SearchFolderDefinition, string, Task> _find;
    private readonly Func<SearchFolderDefinition, Task> _save;
    private readonly Action _closed;

    /// <summary>Creates the dialog.</summary>
    /// <param name="query">The search box's text, or null.</param>
    /// <param name="find">Lists the matches of a definition under a title.</param>
    /// <param name="save">Adds a search folder with a definition.</param>
    /// <param name="closed">Drops the results.</param>
    public AdvancedSearchViewModel(string? query, Func<SearchFolderDefinition, string, Task> find, Func<SearchFolderDefinition, Task> save, Action closed)
    {
        _find = find ?? throw new ArgumentNullException(nameof(find));
        _save = save ?? throw new ArgumentNullException(nameof(save));
        _closed = closed ?? throw new ArgumentNullException(nameof(closed));
        Rules = new RuleEditorViewModel(string.IsNullOrEmpty(query) ? [] : [new SearchRule("exact", query, Additive: true)]);
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get("AdvancedSearchTitle");

    /// <inheritdoc />
    public override string AcceptLabel => PresentationText.Get("AcceptFind");

    /// <summary>The rules.</summary>
    public RuleEditorViewModel Rules { get; }

    /// <summary>"Any Rule Matches" (the default) or "All Rules Must Match".</summary>
    [ObservableProperty]
    private bool _anyMatch = true;

    /// <summary>Find: lists the matches; the dialog stays open.</summary>
    /// <returns>False: the dialog does not close.</returns>
    public override async Task<bool> AcceptAsync()
    {
        await _find(Definition(), PresentationText.Get("SavedSearch")).ConfigureAwait(true);
        return false;
    }

    /// <summary>Save Search: a search folder with these rules joins the feed list; the dialog closes.</summary>
    /// <returns>Completes when added.</returns>
    public Task SaveSearchAsync() => _save(Definition());

    /// <summary>The dialog closed: the results are dropped.</summary>
    public void Closed() => _closed();

    private SearchFolderDefinition Definition()
    {
        SearchFolderDefinition definition = new() { AnyMatch = AnyMatch };
        Rules.SaveTo(definition);
        return definition;
    }
}
