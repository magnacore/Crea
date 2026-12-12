using System.Net;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Crea.Core.Model;
using Crea.Presentation.Resources;
using Crea.Services.Sources;

namespace Crea.Presentation.Dialogs;

/// <summary>"Select source" (liferea's node_source dialog): the node source types the user can create, in registration order.</summary>
public sealed partial class SourceTypeChooserViewModel : DialogViewModel
{
    /// <summary>The selected row, or -1.</summary>
    [ObservableProperty]
    private int _selectedIndex = -1;

    /// <summary>Creates the dialog.</summary>
    /// <param name="types">The types to offer.</param>
    public SourceTypeChooserViewModel(IEnumerable<NodeSourceType> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        Types = [.. types];
        Names = [.. Types.Select(static type => type.Name)];
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get("SelectSourceTitle");

    /// <inheritdoc />
    public override string AcceptLabel => PresentationText.Get("AcceptAdd");

    /// <summary>The types, in the order shown.</summary>
    public IReadOnlyList<NodeSourceType> Types { get; }

    /// <summary>The rows: each type's name.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The type chosen when the dialog was accepted.</summary>
    public NodeSourceType? Chosen { get; private set; }

    /// <summary>Accepts the selected type; "Add" does nothing until a row is selected (liferea kept it insensitive).</summary>
    /// <returns>Whether the dialog closes.</returns>
    public override Task<bool> AcceptAsync()
    {
        if (SelectedIndex < 0 || SelectedIndex >= Types.Count)
        {
            return Task.FromResult(false);
        }

        Chosen = Types[SelectedIndex];
        return Task.FromResult(true);
    }
}

/// <summary>
/// "New Account" (liferea's new_node_source dialog): the title in the feed list (the type's name
/// to start with), the server unless the type has a fixed one, the user name and the password;
/// accepting adds the source and starts its login.
/// </summary>
public sealed partial class SourceAccountViewModel : DialogViewModel
{
    private readonly NodeSources _sources;

    /// <summary>The title in the feed list.</summary>
    [ObservableProperty]
    private string _name;

    /// <summary>The server address.</summary>
    [ObservableProperty]
    private string _server = "https://";

    /// <summary>The user name.</summary>
    [ObservableProperty]
    private string _username = string.Empty;

    /// <summary>The password.</summary>
    [ObservableProperty]
    private string _password = string.Empty;

    /// <summary>Creates the dialog.</summary>
    /// <param name="sources">The node sources.</param>
    /// <param name="type">The type chosen.</param>
    public SourceAccountViewModel(NodeSources sources, NodeSourceType type)
    {
        _sources = sources ?? throw new ArgumentNullException(nameof(sources));
        Type = type ?? throw new ArgumentNullException(nameof(type));
        _name = type.Name;
        Info = type.AddInfo is string info ? PlainText(info) : null;
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get("NewAccountTitle");

    /// <inheritdoc />
    public override string AcceptLabel => PresentationText.Get("AcceptAdd");

    /// <summary>The type.</summary>
    public NodeSourceType Type { get; }

    /// <summary>The type's explanation, without its markup, or null.</summary>
    public string? Info { get; }

    /// <summary>Whether the server is asked for (types for one hosted service have it fixed).</summary>
    public bool ShowServer => Type.ServerUrl is null;

    /// <summary>The node source root made on accept.</summary>
    public Node? Created { get; private set; }

    /// <summary>
    /// Adds the source. A title and, where asked for, a web address are required (liferea accepted
    /// anything, and an empty server made a source that could never log in).
    /// </summary>
    /// <returns>Whether the dialog closes.</returns>
    public override Task<bool> AcceptAsync()
    {
        string name = Name.Trim();
        string server = ShowServer ? Server.Trim() : Type.ServerUrl!;
        if (name.Length == 0 || !SubscriptionSource.IsSafeFromPage(server))
        {
            return Task.FromResult(false);
        }

        Created = _sources.Create(Type, name, server, Username, Password);
        return Task.FromResult(true);
    }

    private static string PlainText(string markup) => WebUtility.HtmlDecode(Regex.Replace(markup, "<[^>]*>", string.Empty));
}

/// <summary>
/// "New OPML Source" (liferea's opml_source dialog): a local file or an address of an OPML
/// document; accepting adds the source and fetches the document.
/// </summary>
public sealed partial class OpmlSourceViewModel : DialogViewModel
{
    private readonly NodeSources _sources;
    private readonly IUiServices _ui;

    /// <summary>The file or address.</summary>
    [ObservableProperty]
    private string _location = string.Empty;

    /// <summary>Creates the dialog.</summary>
    /// <param name="sources">The node sources.</param>
    /// <param name="type">The type chosen.</param>
    /// <param name="ui">Shows the file chooser.</param>
    public OpmlSourceViewModel(NodeSources sources, NodeSourceType type, IUiServices ui)
    {
        _sources = sources ?? throw new ArgumentNullException(nameof(sources));
        Type = type ?? throw new ArgumentNullException(nameof(type));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
    }

    /// <inheritdoc />
    public override string Title => PresentationText.Get("NewOpmlSourceTitle");

    /// <inheritdoc />
    public override string AcceptLabel => PresentationText.Get("AcceptAdd");

    /// <summary>The explanation above the field.</summary>
    public string Prompt => PresentationText.Get("OpmlSourcePrompt");

    /// <summary>The type.</summary>
    public NodeSourceType Type { get; }

    /// <summary>The node source root made on accept.</summary>
    public Node? Created { get; private set; }

    /// <summary>Adds the source; an empty location keeps the dialog open (liferea accepted it).</summary>
    /// <returns>Whether the dialog closes.</returns>
    public override Task<bool> AcceptAsync()
    {
        string location = Location.Trim();
        if (location.Length == 0)
        {
            return Task.FromResult(false);
        }

        Created = _sources.Create(Type, Type.DefaultTitle, location);
        return Task.FromResult(true);
    }

    /// <summary>"Select File": chooses an OPML file for the location.</summary>
    /// <returns>Completes when chosen.</returns>
    [RelayCommand]
    private async Task SelectFileAsync()
    {
        if (await _ui.PickOpenFileAsync(PresentationText.Get("ChooseOpmlFile"), PresentationText.Get("OpmlFiles"), ["*.opml", "*.xml"]).ConfigureAwait(true) is string path)
        {
            Location = path;
        }
    }
}
