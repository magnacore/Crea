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
    /// <summary>
    /// Runs an action once the current input event is handled (the UI loop's next turn): what a
    /// list's selection change sets off must not change the list while the list is still handling it.
    /// </summary>
    /// <param name="action">The action.</param>
    void Post(Action action);

    /// <summary>Asks the user to confirm.</summary>
    /// <param name="request">The question.</param>
    /// <returns>The answer.</returns>
    Task<ConfirmResult> ConfirmAsync(ConfirmRequest request);

    /// <summary>Opens a dialog.</summary>
    /// <param name="kind">The dialog.</param>
    /// <param name="node">The node it is about, or null.</param>
    void ShowDialog(DialogKind kind, Node? node = null);

    /// <summary>Shows a dialog until it is accepted or cancelled.</summary>
    /// <param name="dialog">The dialog's logic.</param>
    /// <returns>Whether it was accepted.</returns>
    Task<bool> ShowDialogAsync(Dialogs.DialogViewModel dialog);

    /// <summary>Shows the preferences (they apply at once; the window only closes).</summary>
    /// <param name="preferences">The preferences.</param>
    void ShowPreferences(Dialogs.PreferencesViewModel preferences);

    /// <summary>Shows and raises the main window, or hides it (liferea's shell "visibility").</summary>
    /// <param name="visible">True to show.</param>
    void SetWindowVisible(bool visible);

    /// <summary>Asks for a file to save to (the file chooser asks before overwriting).</summary>
    /// <param name="title">The chooser's title.</param>
    /// <param name="suggestedName">The suggested file name.</param>
    /// <param name="fileTypeName">The file type's name.</param>
    /// <param name="patterns">The file type's patterns, e.g. <c>*.rss</c>.</param>
    /// <returns>The path, or null when cancelled.</returns>
    Task<string?> PickSaveFileAsync(string title, string suggestedName, string fileTypeName, IReadOnlyList<string> patterns);

    /// <summary>Asks for a file to open (liferea's ui_choose_file): one filter, plus "All Files".</summary>
    /// <param name="title">The chooser's title.</param>
    /// <param name="fileTypeName">The file type's name.</param>
    /// <param name="patterns">The file type's patterns, e.g. <c>*.opml</c>.</param>
    /// <returns>The path, or null when cancelled.</returns>
    Task<string?> PickOpenFileAsync(string title, string fileTypeName, IReadOnlyList<string> patterns);

    /// <summary>Shows an error message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>Completes when closed.</returns>
    Task ShowErrorAsync(string message);

    /// <summary>Shows an information message (liferea's ui_show_info_box).</summary>
    /// <param name="message">The message.</param>
    /// <returns>Completes when closed.</returns>
    Task ShowInfoAsync(string message);

    /// <summary>Starts a program (the manual browser command).</summary>
    /// <param name="start">What to start; never through a shell.</param>
    void StartProcess(System.Diagnostics.ProcessStartInfo start);

    /// <summary>Opens an address in the system's default handler (browser, or the mail client for mailto:).</summary>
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
