using Crea.Core.Model;

namespace Crea.Presentation;

/// <summary>The dialogs the main window opens (their windows arrive in phase 10).</summary>
public enum DialogKind
{
    /// <summary>New Subscription.</summary>
    NewSubscription,

    /// <summary>New Folder.</summary>
    NewFolder,

    /// <summary>New Search Folder.</summary>
    NewSearchFolder,

    /// <summary>New Source (remote accounts).</summary>
    NewSource,

    /// <summary>New News Bin.</summary>
    NewNewsBin,

    /// <summary>A node's properties.</summary>
    Properties,

    /// <summary>Preferences.</summary>
    Preferences,

    /// <summary>About.</summary>
    About,

    /// <summary>The keyboard shortcuts.</summary>
    Shortcuts,

    /// <summary>Import Feed List.</summary>
    ImportFeedList,

    /// <summary>Export Feed List.</summary>
    ExportFeedList,

    /// <summary>Export a node's items to a file.</summary>
    ExportItems,

    /// <summary>Advanced search.</summary>
    AdvancedSearch,
}

/// <summary>A confirmation question (liferea's ui_confirm_box and mark_read_dialog).</summary>
/// <param name="Title">The title.</param>
/// <param name="Message">The question.</param>
/// <param name="AcceptLabel">The label of the button that agrees ("_Delete", "_Add", "_OK").</param>
/// <param name="OfferDontAskAgain">Whether to show "Do not ask again".</param>
public sealed record ConfirmRequest(string Title, string Message, string AcceptLabel, bool OfferDontAskAgain = false);

/// <summary>The answer to a <see cref="ConfirmRequest"/>.</summary>
/// <param name="Accepted">Whether the user agreed.</param>
/// <param name="DontAskAgain">Whether "Do not ask again" was ticked.</param>
public sealed record ConfirmResult(bool Accepted, bool DontAskAgain = false);

/// <summary>What the view models need from the windowing layer and the OS (implemented by the app).</summary>
public interface IUiServices
{
    /// <summary>Asks the user to confirm.</summary>
    /// <param name="request">The question.</param>
    /// <returns>The answer.</returns>
    Task<ConfirmResult> ConfirmAsync(ConfirmRequest request);

    /// <summary>Opens a dialog.</summary>
    /// <param name="kind">The dialog.</param>
    /// <param name="node">The node it is about, or null.</param>
    void ShowDialog(DialogKind kind, Node? node = null);

    /// <summary>Opens an address in the external browser (or the mail client for mailto:).</summary>
    /// <param name="url">The address.</param>
    void OpenExternally(string url);

    /// <summary>Puts text on the clipboard (and the primary selection where there is one).</summary>
    /// <param name="text">The text.</param>
    void CopyToClipboard(string text);

    /// <summary>Toggles full screen.</summary>
    void ToggleFullscreen();

    /// <summary>Quits Crea.</summary>
    void Quit();
}

/// <summary>The item view of the Headlines page, as the window logic drives it.</summary>
public interface IHeadlinesView
{
    /// <summary>Scrolls a page down (headline skimming).</summary>
    /// <returns>False when the view was already at its end.</returns>
    Task<bool> ScrollPageAsync();
}
