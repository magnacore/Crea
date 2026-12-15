using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Core.Model;
using Crea.Presentation.Resources;
using Crea.Services;
using Crea.Services.Sources;

namespace Crea.Presentation.Dialogs;

/// <summary>
/// A dialog asking for one name: "New Folder" (liferea's new_folder: the folder is added where new
/// nodes go and selected) or "Rename" (folders, liferea's rename_node).
/// </summary>
public sealed partial class NameDialogViewModel : DialogViewModel
{
    private readonly Action<string> _apply;

    private NameDialogViewModel(string title, string fieldLabel, string acceptLabel, string name, Action<string> apply)
    {
        Title = title;
        FieldLabel = fieldLabel;
        AcceptLabel = acceptLabel;
        _name = name;
        _apply = apply;
    }

    /// <inheritdoc />
    public override string Title { get; }

    /// <inheritdoc />
    public override string AcceptLabel { get; }

    /// <summary>The field's label.</summary>
    public string FieldLabel { get; }

    /// <summary>The name.</summary>
    [ObservableProperty]
    private string _name;

    /// <summary>"New Folder": adds a folder where new nodes go (through the node source the selection is in) and selects it.</summary>
    /// <param name="sources">The node sources, which hold the feed list.</param>
    /// <returns>The dialog.</returns>
    public static NameDialogViewModel NewFolder(NodeSources sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return new NameDialogViewModel(PresentationText.Get("NewFolderTitle"), PresentationText.Get("FolderName"), PresentationText.Get("AcceptCreate"), string.Empty, name =>
        {
            if (sources.AddFolder(name) is Node folder)
            {
                sources.FeedList.Selected = folder;
            }
        });
    }

    /// <summary>"Rename": a folder's title.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="node">The node.</param>
    /// <returns>The dialog.</returns>
    public static NameDialogViewModel Rename(FeedList feedList, Node node)
    {
        ArgumentNullException.ThrowIfNull(feedList);
        ArgumentNullException.ThrowIfNull(node);
        return new NameDialogViewModel(PresentationText.Get("RenameTitle"), PresentationText.Get("NewName"), PresentationText.Get("AcceptOk"), node.Title, name =>
        {
            node.Title = name;
            feedList.NodeWasUpdated(node);
        });
    }

    /// <inheritdoc />
    public override Task<bool> AcceptAsync()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return Task.FromResult(false);
        }

        _apply(Name.Trim());
        return Task.FromResult(true);
    }
}

/// <summary>
/// "Create News Bin" and "News Bin Properties" (liferea's newsbin dialog): the name and "Always show
/// in Reduced Feed List" (kept with the news bin; liferea has no reduced feed list any more).
/// </summary>
public sealed partial class NewsBinViewModel : DialogViewModel
{
    private readonly FeedList _feedList;
    private readonly NewsBins _newsBins;
    private readonly Node? _node;

    /// <summary>Creates the dialog.</summary>
    /// <param name="feedList">The feed list.</param>
    /// <param name="newsBins">Creates news bins.</param>
    /// <param name="node">The news bin to edit, or null to create one.</param>
    public NewsBinViewModel(FeedList feedList, NewsBins newsBins, Node? node)
    {
        _feedList = feedList ?? throw new ArgumentNullException(nameof(feedList));
        _newsBins = newsBins ?? throw new ArgumentNullException(nameof(newsBins));
        _node = node;
        _name = node?.Title ?? string.Empty;
        _alwaysShowInReducedMode = node?.Subscription?.AlwaysShowInReducedMode ?? false;
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get(_node is null ? "CreateNewsBinTitle" : "NewsBinPropertiesTitle");

    /// <inheritdoc />
    public override string AcceptLabel => PresentationText.Get("AcceptApply");

    /// <summary>The news bin's name.</summary>
    [ObservableProperty]
    private string _name;

    /// <summary>"Always show in Reduced Feed List".</summary>
    [ObservableProperty]
    private bool _alwaysShowInReducedMode;

    /// <inheritdoc />
    public override Task<bool> AcceptAsync()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return Task.FromResult(false);
        }

        if (_node is null)
        {
            _newsBins.Create(Name.Trim(), AlwaysShowInReducedMode);
            return Task.FromResult(true);
        }

        _node.Title = Name.Trim();
        if (_node.Subscription is Subscription subscription)
        {
            subscription.AlwaysShowInReducedMode = AlwaysShowInReducedMode;
        }

        _feedList.NodeWasUpdated(_node);
        return Task.FromResult(true);
    }
}
