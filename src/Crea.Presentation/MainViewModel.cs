using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Crea.Core.Model;
using Crea.Core.Text;
using Crea.Net;
using Crea.Platform;
using Crea.Presentation.Resources;
using Crea.Rendering;
using Crea.Services;
using Crea.Services.Plugins;

namespace Crea.Presentation;

/// <summary>
/// The main window (liferea's liferea_shell.c and the shell, node, item and link actions): the
/// feed list, item list and content notebook, the header bar status, toasts, search, view modes and
/// every action with liferea's shortcuts. Model thread.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>How long a toast stays (liferea: 5 s).</summary>
    public static readonly TimeSpan ToastDuration = TimeSpan.FromSeconds(5);

    /// <summary>The help topics page (liferea's topics_*.html), served with the rendering assets.</summary>
    public const string HelpTopicsUrl = "crea://app/help/topics.html";

    /// <summary>Where "Discover Feeds" goes.</summary>
    public const string DiscoverFeedsUrl = "https://lwindolf.github.io/rss-finder";

    private readonly CreaRuntime _runtime;
    private readonly IUiServices _ui;
    private readonly TimeProvider _time;
    private readonly Dictionary<ToastViewModel, ITimer> _toastTimers = [];
    private CancellationTokenSource? _search;
    private readonly HashSet<Subscription> _askingCredentials = [];

    /// <summary>Creates the main window model.</summary>
    /// <param name="runtime">The runtime.</param>
    /// <param name="ui">Dialogs, browser, clipboard, window.</param>
    /// <param name="os">The operating system (shortcuts).</param>
    /// <param name="time">The clock (toasts).</param>
    public MainViewModel(CreaRuntime runtime, IUiServices ui, OperatingSystemKind os, TimeProvider time)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        OperatingSystem = os;
        FeedList = new FeedListViewModel(runtime.FeedList, runtime.FaviconStore, runtime.SearchFolders, runtime.Sources);
        Items = new ItemListViewModel(runtime.ItemList, runtime.ItemState, runtime.FeedList, runtime.FaviconStore, ui.Post);
        Tabs = new BrowserTabsViewModel();
        Server = new WebContentServer(runtime.Assets, runtime.Queue, () => runtime.PageOptions);
        _viewMode = ViewModes.FromSetting(runtime.Settings.DefaultViewMode);
        Tabs.Headlines.Zoom = StartZoom(runtime.Settings);

        runtime.Queue.ProgressChanged += (_, _) => _ = runtime.Dispatcher.InvokeAsync(RefreshStatus);
        runtime.Updater.Notification += (_, message) => ShowToast(message);
        runtime.ContentView.PageReady += (_, page) =>
        {
            HeadlinesUrl = null;
            HeadlinesPage = page;
        };
        runtime.ContentView.PageUpdated += (_, page) => PageRefreshed?.Invoke(this, page);
        runtime.ContentView.UrlRequested += (_, url) =>
        {
            HeadlinesPage = null;
            HeadlinesUrl = url;
        };
        runtime.Plugins.ActionsChanged += (_, _) => SyncPluginActions();
        FeedList.ExpansionToggled += (_, _) => runtime.FeedList.ScheduleSave();
        runtime.History.Changed += (_, _) => NavigationChanged();
        Items.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ItemListViewModel.Selected))
            {
                NavigationChanged();
            }
        };
        Items.Rows.CollectionChanged += (_, _) => NavigationChanged();
        runtime.Updater.AuthRequired += (_, e) => _ = AskForCredentialsAsync(e.Subscription);
        runtime.Sources.AuthRequired += (_, e) => _ = AskForCredentialsAsync(e.Subscription);
        runtime.Sources.ErrorShown += (_, message) => _ = _ui.ShowErrorAsync(message);
        runtime.Sources.InfoShown += (_, message) => _ = _ui.ShowInfoAsync(message);
        SyncPluginActions();
    }

    /// <summary>Raised when <c>disable-javascript</c> changed: web views are created again.</summary>
    public event EventHandler? JavaScriptChanged;

    /// <summary>Whether Previous Item can go anywhere: back in the history, or up the item list.</summary>
    public bool CanGoPrevious => _runtime.History.HasPrevious || (Items.Selected is ItemRowViewModel row && Items.Rows.IndexOf(row) > 0);

    /// <summary>Whether Next Item can go anywhere: forward in the history, or down the item list.</summary>
    public bool CanGoNext => _runtime.History.HasNext || (Items.Selected is ItemRowViewModel row ? Items.Rows.IndexOf(row) < Items.Rows.Count - 1 : Items.Rows.Count > 0);

    /// <summary>
    /// Previous Item (the header bar's back arrow, Ctrl+Shift+N): back through the items read, as
    /// liferea's prev-read-item; at the start of that history, the item above in the item list
    /// (user decision: liferea stopped there).
    /// </summary>
    /// <returns>Whether an item was selected.</returns>
    public bool GoBack() => Navigate(_runtime.SelectFromHistory(back: true) || (Items.Selected is not null && Items.MoveCursor(-1)));

    /// <summary>
    /// Next Item (the header bar's forward arrow): forward through the items read, as liferea's
    /// next-read-item; at the end of that history, the item below in the item list, so it reaches
    /// items not read yet (user decision: liferea stopped there).
    /// </summary>
    /// <returns>Whether an item was selected.</returns>
    public bool GoForward() => Navigate(_runtime.SelectFromHistory(back: false) || Items.MoveCursor(+1));

    /// <summary>Whether web pages may run scripts (<c>disable-javascript</c>; Crea's own pages always may).</summary>
    public bool WebJavaScriptAllowed => !_runtime.Settings.DisableJavaScript;

    /// <summary>Preferences changed <c>disable-javascript</c>.</summary>
    public void NotifyJavaScriptChanged() => JavaScriptChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised with a fresh version of the shown page (keep the scroll position).</summary>
    public event EventHandler<RenderedPage>? PageRefreshed;

    /// <summary>The operating system.</summary>
    public OperatingSystemKind OperatingSystem { get; }

    /// <summary>The feed list pane.</summary>
    public FeedListViewModel FeedList { get; }

    /// <summary>The item list pane.</summary>
    public ItemListViewModel Items { get; }

    /// <summary>The content notebook.</summary>
    public BrowserTabsViewModel Tabs { get; }

    /// <summary>What the web views' <c>crea:</c> and <c>gopher:</c> schemes serve.</summary>
    public WebContentServer Server { get; }

    /// <summary>The theme of the window and of Crea's pages.</summary>
    public PageTheme Theme => _runtime.PageOptions.Theme;

    /// <summary>Plugin actions for the Tools menu.</summary>
    public ObservableCollection<RegisteredAction> ToolsActions { get; } = [];

    /// <summary>The shortcuts of this operating system.</summary>
    public IReadOnlyList<(AppAction Action, KeyChord Chord)> Shortcuts => ShortcutMap.For(OperatingSystem);

    /// <summary>The item view, set by the window.</summary>
    public IHeadlinesView? HeadlinesView { get; set; }

    /// <summary>The window title.</summary>
    public string Title => PresentationText.Get("AppTitle");

    /// <summary>The header bar subtitle ("Updating (n / m) ..."), or null.</summary>
    [ObservableProperty]
    private string? _subtitle;

    /// <summary>The newest toast's message, or null when none is shown.</summary>
    [ObservableProperty]
    private string? _toast;

    /// <summary>The most toasts shown at once; a new one beyond that pushes the oldest out.</summary>
    public const int MaxToasts = 4;

    /// <summary>
    /// The toasts shown, oldest first: each stays for <see cref="ToastDuration"/> on its own, so quick
    /// actions (Save Link pressed again and again) each show theirs at once, below the earlier ones,
    /// instead of waiting behind the first (liferea's libadwaita toasts came one at a time).
    /// </summary>
    public ObservableCollection<ToastViewModel> Toasts { get; } = [];

    /// <summary>The page the item view shows.</summary>
    [ObservableProperty]
    private RenderedPage? _headlinesPage;

    /// <summary>A web page the item view shows instead (feeds that load the item link).</summary>
    [ObservableProperty]
    private string? _headlinesUrl;

    /// <summary>Whether the search box is shown.</summary>
    [ObservableProperty]
    private bool _isSearchVisible;

    /// <summary>The search text.</summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    /// <summary>The chosen layout (<c>default-view-mode</c>).</summary>
    [ObservableProperty]
    private ViewMode _viewMode;

    /// <summary>The layout in use (Normal or Wide).</summary>
    [ObservableProperty]
    private ViewMode _effectiveViewMode = ViewMode.Normal;

    /// <summary>Runs an action (shortcuts, menus, buttons).</summary>
    /// <param name="action">The action.</param>
    /// <returns>Completes when done.</returns>
    public async Task ExecuteAsync(AppAction action)
    {
        switch (action)
        {
            case AppAction.UpdateAll:
                UpdateAll();
                break;
            case AppAction.Quit:
                _ui.Quit();
                break;
            case AppAction.NodeMarkAllRead:
                if (_runtime.FeedList.Selected is Node node)
                {
                    await MarkAllReadAsync(node).ConfigureAwait(true);
                }

                break;
            case AppAction.NextUnreadItem:
                NextUnread();
                break;
            case AppAction.PrevReadItem:
                GoBack();
                break;
            case AppAction.NextReadItem:
                GoForward();
                break;
            case AppAction.ToggleSelectedItemReadStatus:
                if (Items.Selected is ItemRowViewModel readRow)
                {
                    Items.ToggleRead(readRow);
                }

                break;
            case AppAction.ToggleSelectedItemFlag:
                if (Items.Selected is ItemRowViewModel flagRow)
                {
                    Items.ToggleFlag(flagRow);
                }

                break;
            case AppAction.Fullscreen:
                _ui.ToggleFullscreen();
                break;
            case AppAction.ZoomIn:
                Zoom(Tabs.Current.Zoom * 1.2);
                break;
            case AppAction.ZoomOut:
                Zoom(Tabs.Current.Zoom * 0.8);
                break;
            case AppAction.ZoomReset:
                Zoom(1.0);
                break;
            case AppAction.SearchFeeds:
                ToggleSearch();
                break;
            case AppAction.ShowHelpContents:
                Tabs.Open(HelpTopicsUrl, PresentationText.Get("HelpTopics")).IsUrlBarHidden = true;
                break;
            case AppAction.ShowShortcuts:
                _ui.ShowDialog(DialogKind.Shortcuts);
                break;
            case AppAction.LaunchSelectedItemInExternalBrowser:
                if (Items.Selected is ItemRowViewModel row)
                {
                    OpenItem(row, LinkTarget.External);
                }

                break;
            case AppAction.CloseTab:
                Tabs.CloseCurrent();
                break;
        }
    }

    /// <summary>Whether Crea takes a key (so it must not reach the focused control or web page). Any thread: web engines ask from their own.</summary>
    /// <param name="key">The key name.</param>
    /// <param name="modifiers">The modifiers.</param>
    /// <param name="focus">Where the focus is.</param>
    /// <returns>True when <see cref="HandleKeyAsync"/> will use it.</returns>
    public bool TakesKey(string key, ChordModifiers modifiers, FocusArea focus) =>
        KeyboardRouter.Takes(OperatingSystem, key, modifiers, focus, _runtime.Settings.BrowseKeySetting);

    /// <summary>Handles a key the shortcuts did not take (liferea's window key handler).</summary>
    /// <param name="key">The Avalonia key name.</param>
    /// <param name="modifiers">The modifiers.</param>
    /// <param name="focus">Where the focus is.</param>
    /// <returns>Whether the key was used.</returns>
    public async Task<bool> HandleKeyAsync(string key, ChordModifiers modifiers, FocusArea focus)
    {
        if (ShortcutMap.Find(OperatingSystem, new KeyChord(key, modifiers)) is AppAction action)
        {
            await ExecuteAsync(action).ConfigureAwait(true);
            return true;
        }

        KeyCommand command = KeyboardRouter.Route(key, modifiers, focus, _runtime.Settings.BrowseKeySetting);
        switch (command)
        {
            case KeyCommand.Skim:
                if (HeadlinesView is null || !await HeadlinesView.ScrollPageAsync().ConfigureAwait(true))
                {
                    NextUnread();
                }

                return true;
            case KeyCommand.NextUnread:
                NextUnread();
                return true;
            case KeyCommand.NextItem:
                Items.MoveCursor(+1);
                return true;
            case KeyCommand.PreviousItem:
                Items.MoveCursor(-1);
                return true;
            case KeyCommand.PreviousFeed:
                FeedList.MoveCursor(-1);
                Items.MoveCursorToFirst();
                return true;
            case KeyCommand.NextFeed:
                FeedList.MoveCursor(+1);
                Items.MoveCursorToFirst();
                return true;
            case KeyCommand.SaveLink:
                SaveLinkToFile();
                return true;
            case KeyCommand.RemoveItem:
                if (Items.Selected is ItemRowViewModel row)
                {
                    Items.Remove(row);
                }
                else
                {
                    ShowToast(PresentationText.Get("NoItemSelected"));
                }

                return true;
            case KeyCommand.FeedListDelete or KeyCommand.FeedListDeleteNow:
                if (_runtime.FeedList.Selected is not Node node)
                {
                    return false;
                }

                await DeleteNodeAsync(node, confirm: command == KeyCommand.FeedListDelete).ConfigureAwait(true);
                return true;
            case KeyCommand.ToggleRead:
                if (Items.Selected is not ItemRowViewModel readRow)
                {
                    return false;
                }

                Items.ToggleRead(readRow);
                return true;
            case KeyCommand.LaunchItem:
                if (Items.Selected is not ItemRowViewModel launchRow)
                {
                    return false;
                }

                OpenItem(launchRow);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Selects the node selected when Crea last quit (liferea's <c>last-node-selected</c>, restored when the window is set up).</summary>
    /// <returns>Whether a node was selected.</returns>
    public bool RestoreSelection()
    {
        if (_runtime.FeedList.Find(_runtime.Settings.LastNodeSelected) is not Node node || node == _runtime.FeedList.Root)
        {
            return false;
        }

        _runtime.FeedList.Selected = node;
        return true;
    }

    /// <summary>
    /// Selects the next unread item (liferea's liferea_shell_find_next_unread): after the selected
    /// one, then from the top, then in the next feed with unread items.
    /// </summary>
    /// <returns>Whether an item was selected.</returns>
    public bool NextUnread()
    {
        long start = Items.Selected?.Id ?? 0;
        ItemRowViewModel? result = start != 0 ? Items.FindUnread(start) : null;
        result ??= Items.FindUnread(0);
        if (result is not null && result.Id == start)
        {
            result = null;
        }

        if (result is null && _runtime.FeedList.FindUnreadFeed() is Node feed)
        {
            _runtime.FeedList.Selected = feed;
            result = Items.FindUnread(0);
        }

        if (result is null)
        {
            return false;
        }

        Tabs.ShowHeadlines();
        Items.Selected = result;
        return true;
    }

    /// <summary>Update All (liferea: a toast when offline).</summary>
    [RelayCommand]
    public void UpdateAll()
    {
        if (!_runtime.Network.IsOnline)
        {
            ShowToast(PresentationText.Get("Offline"));
            return;
        }

        _runtime.Updates.Update(_runtime.FeedList.Root, UpdateFlags.PriorityHigh);
    }

    /// <summary>
    /// The feed list's Update entry (liferea's do_menu_update): every subscription below the node
    /// that may update now is updated; the node itself, when its feed asks to wait, can be forced
    /// after a question ("Feed update back-off"); nodes below it are never forced.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>Completes when every update is started.</returns>
    public async Task UpdateNodeAsync(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!_runtime.Network.IsOnline)
        {
            ShowToast(PresentationText.Get("Offline"));
            return;
        }

        await MenuUpdateAsync(node, force: true).ConfigureAwait(true);
    }

    private async Task MenuUpdateAsync(Node node, bool force)
    {
        if (node.Subscription is Subscription subscription)
        {
            if (UpdatePolicy.CanUpdateNow(subscription, _time.GetUtcNow()))
            {
                _runtime.Updates.UpdateNow(subscription, UpdateFlags.PriorityHigh);
            }
            else if (force && await ConfirmForceUpdateAsync(subscription).ConfigureAwait(true))
            {
                _runtime.Updates.UpdateNow(subscription, UpdateFlags.PriorityHigh);
            }
        }

        foreach (Node child in node.Children.ToList())
        {
            await MenuUpdateAsync(child, force: false).ConfigureAwait(true);
        }
    }

    private async Task<bool> ConfirmForceUpdateAsync(Subscription subscription)
    {
        double interval = subscription.UpdateState.MinIntervalMinutes;
        string unit = PresentationText.Get("Minutes");
        if (interval > 60 * 24)
        {
            unit = PresentationText.Get("Days");
            interval /= 60 * 24;
        }
        else if (interval > 60)
        {
            unit = PresentationText.Get("Hours");
            interval /= 60;
        }

        string message = PresentationText.Get("ForceUpdate", interval.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture), unit);
        return (await _ui.ConfirmAsync(new ConfirmRequest(PresentationText.Get("ForceUpdateTitle"), message, PresentationText.Get("AcceptForceUpdate"))).ConfigureAwait(true)).Accepted;
    }

    /// <summary>Marks a node read, asking first when <c>confirm-mark-all-read</c> is set.</summary>
    /// <param name="node">The node, or the root for everything.</param>
    /// <returns>Completes when done.</returns>
    public async Task MarkAllReadAsync(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_runtime.Settings.ConfirmMarkAllRead)
        {
            string name = node == _runtime.FeedList.Root ? PresentationText.Get("AllFeeds") : node.Title;
            ConfirmResult answer = await _ui.ConfirmAsync(new ConfirmRequest(PresentationText.Get("ConfirmMarkAllReadTitle"), PresentationText.Get("ConfirmMarkAllRead", name), PresentationText.Get("AcceptOk"), OfferDontAskAgain: true)).ConfigureAwait(true);
            if (answer.DontAskAgain)
            {
                // liferea binds the toggle to the setting, inverted, whichever button closes the dialog.
                _runtime.Settings.ConfirmMarkAllRead = false;
            }

            if (!answer.Accepted)
            {
                return;
            }
        }

        _runtime.ItemState.MarkAllRead(node);
    }

    /// <summary>Subscriptions → Mark All As Read: the whole feed list.</summary>
    /// <returns>Completes when done.</returns>
    [RelayCommand]
    public Task MarkAllFeedsReadAsync() => MarkAllReadAsync(_runtime.FeedList.Root);

    /// <summary>Deletes a node, asking first unless <paramref name="confirm"/> is false (Shift+Delete).</summary>
    /// <param name="node">The node.</param>
    /// <param name="confirm">Whether to ask.</param>
    /// <returns>Completes when done.</returns>
    public async Task DeleteNodeAsync(Node node, bool confirm = true)
    {
        ArgumentNullException.ThrowIfNull(node);

        // liferea's Delete keys ignored whether the node's list may be changed.
        if (!_runtime.Sources.AllowsModify(node))
        {
            return;
        }

        string question = ReferenceEquals(node.Provider, NodeProviders.Folder) ? PresentationText.Get("ConfirmDelete", node.Title) : PresentationText.Get("ConfirmDeleteFeed", node.Title);
        if (confirm && !(await _ui.ConfirmAsync(new ConfirmRequest(PresentationText.Get("ConfirmDeleteTitle"), question, PresentationText.Get("AcceptDelete"))).ConfigureAwait(true)).Accepted)
        {
            return;
        }

        _runtime.Sources.Remove(node);
    }

    /// <summary>Rebuilds a search folder (the feed list's Rebuild entry).</summary>
    /// <param name="node">The search folder.</param>
    /// <returns>Completes when rebuilt.</returns>
    public Task RebuildAsync(Node node) => _runtime.SearchFolders.RebuildAsync(node);

    /// <summary>Opens a dialog (New ..., Properties, Preferences, About, Import/Export, ...).</summary>
    /// <param name="kind">The dialog.</param>
    /// <param name="node">The node it is about.</param>
    public void ShowDialog(DialogKind kind, Node? node = null) => _ = OpenAsync(kind, node);

    /// <summary>
    /// Opens a dialog (liferea's node provider request_add and request_properties, Preferences,
    /// Export Items, Advanced Search). A node given for a "New" dialog becomes the selection, so the
    /// new node goes into it, as from liferea's feed list menu.
    /// </summary>
    /// <param name="kind">The dialog.</param>
    /// <param name="node">The node it is about, or null for the selection.</param>
    /// <returns>Completes when the dialog closed.</returns>
    public async Task OpenAsync(DialogKind kind, Node? node = null)
    {
        Crea.Services.FeedList feedList = _runtime.FeedList;
        if (node is not null && kind is DialogKind.NewSubscription or DialogKind.NewFolder or DialogKind.NewSearchFolder or DialogKind.NewNewsBin or DialogKind.NewSource)
        {
            feedList.Selected = node;
        }

        switch (kind)
        {
            case DialogKind.NewSubscription:
                await NewSubscriptionAsync().ConfigureAwait(true);
                break;
            case DialogKind.NewFolder:
                await _ui.ShowDialogAsync(Dialogs.NameDialogViewModel.NewFolder(_runtime.Sources)).ConfigureAwait(true);
                break;
            case DialogKind.NewSearchFolder:
                Node searchFolder = feedList.Registry.Create(NodeProviders.SearchFolder);
                searchFolder.Title = SearchFolderDefinition.DefaultTitle(System.Globalization.CultureInfo.CurrentUICulture);
                searchFolder.SearchFolder = new SearchFolderDefinition();
                await _ui.ShowDialogAsync(new Dialogs.SearchFolderViewModel(feedList, _runtime.SearchFolders, _runtime.ItemList, searchFolder)).ConfigureAwait(true);
                break;
            case DialogKind.NewSource:
                await NewSourceAsync().ConfigureAwait(true);
                break;
            case DialogKind.NewNewsBin:
                await _ui.ShowDialogAsync(new Dialogs.NewsBinViewModel(feedList, _runtime.NewsBins, null)).ConfigureAwait(true);
                break;
            case DialogKind.Properties when (node ?? feedList.Selected) is Node target:
                await PropertiesAsync(target).ConfigureAwait(true);
                break;
            case DialogKind.Preferences:
                _ui.ShowPreferences(new Dialogs.PreferencesViewModel(_runtime, this));
                break;
            case DialogKind.ExportItems when (node ?? feedList.Selected) is Node target:
                await ExportItemsAsync(target).ConfigureAwait(true);
                break;
            case DialogKind.AdvancedSearch:
                await AdvancedSearchAsync().ConfigureAwait(true);
                break;
            case DialogKind.Properties or DialogKind.ExportItems:
                break;
            default:
                _ui.ShowDialog(kind, node);
                break;
        }
    }

    /// <summary>"Convert To Local Subscriptions..." (liferea's node_source_convert_to_local, which crashed): the source becomes a folder of plain feeds.</summary>
    /// <param name="node">The node source root.</param>
    public void ConvertToLocal(Node node) => _runtime.Sources.ConvertToLocal(node);

    /// <summary>
    /// "Sort Feeds" (liferea's feed_list_view_sort_folder, which 2.0.4 never reached): the folder's
    /// children by title. From the Tools menu (no node) the selected folder, a selected feed's
    /// folder, or the whole list; only in the local feed list.
    /// </summary>
    /// <param name="node">The folder, or null for the selection.</param>
    public void SortFeeds(Node? node = null)
    {
        Crea.Services.FeedList feedList = _runtime.FeedList;
        Node folder = node ?? feedList.Selected switch
        {
            Node selected when Crea.Services.FeedList.IsFolderLike(selected) => selected,
            Node selected => selected.Parent ?? feedList.Root,
            null => feedList.Root,
        };
        if (Crea.Services.FeedList.IsFolderLike(folder) && _runtime.Sources.CanAddLocalNodes(folder))
        {
            feedList.SortChildren(folder);
        }
    }

    /// <summary>"New Source": the type chooser, then the account or OPML location dialog (liferea's feed_list_node_source_type_dialog).</summary>
    private async Task NewSourceAsync()
    {
        Dialogs.SourceTypeChooserViewModel chooser = new(_runtime.Sources.CreatableTypes);
        if (!await _ui.ShowDialogAsync(chooser).ConfigureAwait(true) || chooser.Chosen is not Crea.Services.Sources.NodeSourceType type)
        {
            return;
        }

        if (type.Setup == Crea.Services.Sources.NodeSourceSetup.Location)
        {
            await _ui.ShowDialogAsync(new Dialogs.OpmlSourceViewModel(_runtime.Sources, type, _ui)).ConfigureAwait(true);
            return;
        }

        Dialogs.SourceAccountViewModel account = new(_runtime.Sources, type);
        if (await _ui.ShowDialogAsync(account).ConfigureAwait(true) && account.Created is Node root)
        {
            // liferea's subscription_set_auth_info handed the login to the keyring plugin;
            // without this an account lost its password at the next start.
            await _runtime.Plugins.StoreCredentialsAsync(root).ConfigureAwait(true);
        }
    }

    /// <summary>New Subscription: the simple dialog, then the full properties when "Advanced..." was chosen.</summary>
    private async Task NewSubscriptionAsync()
    {
        Dialogs.SimpleSubscriptionViewModel simple = new(SubscribeAsync);
        await _ui.ShowDialogAsync(simple).ConfigureAwait(true);
        if (simple.AdvancedChosen)
        {
            await _ui.ShowDialogAsync(new Dialogs.SubscriptionPropertiesViewModel(_runtime.FeedList, _runtime.Updates, simple.AdvancedSubscription(), null, _runtime.Settings.DefaultUpdateInterval)).ConfigureAwait(true);
        }
    }

    /// <summary>A node's properties dialog, by its type (liferea's request_properties).</summary>
    private Task PropertiesAsync(Node node)
    {
        if (node.SearchFolder is not null)
        {
            return _ui.ShowDialogAsync(new Dialogs.SearchFolderViewModel(_runtime.FeedList, _runtime.SearchFolders, _runtime.ItemList, node));
        }

        if (ReferenceEquals(node.Provider, NodeProviders.NewsBin))
        {
            return _ui.ShowDialogAsync(new Dialogs.NewsBinViewModel(_runtime.FeedList, _runtime.NewsBins, node));
        }

        if (ReferenceEquals(node.Provider, NodeProviders.Folder))
        {
            return _ui.ShowDialogAsync(Dialogs.NameDialogViewModel.Rename(_runtime.FeedList, node));
        }

        if (node.Subscription is Subscription subscription)
        {
            return _ui.ShowDialogAsync(new Dialogs.SubscriptionPropertiesViewModel(_runtime.FeedList, _runtime.Updates, subscription, node, _runtime.Settings.DefaultUpdateInterval));
        }

        return Task.CompletedTask;
    }

    /// <summary>"Export Items To File": RSS 2.0 (liferea's on_menu_export_items_to_file).</summary>
    private async Task ExportItemsAsync(Node node)
    {
        string? path = await _ui.PickSaveFileAsync(PresentationText.Get("ExportItemsTitle"), (node.Title.Length > 0 ? node.Title : PresentationText.Get("Untitled")) + ".rss", PresentationText.Get("RssFiles"), ["*.rss", "*.xml"]).ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        try
        {
            _runtime.ExportItems(node, path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await _ui.ShowErrorAsync(PresentationText.Get("ExportItemsFailed", exception.Message)).ConfigureAwait(true);
        }
    }

    /// <summary>"Advanced" in the search box (liferea's on_advancedsearch_activated): the box closes, the dialog starts from its text.</summary>
    private async Task AdvancedSearchAsync()
    {
        string query = SearchText.Trim();
        if (IsSearchVisible)
        {
            ToggleSearch();
        }

        Dialogs.AdvancedSearchViewModel dialog = new(query.Length > 0 ? query : null, ShowSearchResultsAsync, SaveSearchAsync, CleanSearchResults);
        await _ui.ShowDialogAsync(dialog).ConfigureAwait(true);
        dialog.Closed();
    }

    /// <summary>Save Search: a search folder titled "Saved Search" joins the feed list and is built.</summary>
    private Task SaveSearchAsync(SearchFolderDefinition definition)
    {
        Node folder = _runtime.FeedList.Registry.Create(NodeProviders.SearchFolder);
        folder.Title = PresentationText.Get("SavedSearch");
        folder.SearchFolder = definition;
        _runtime.FeedList.AddNode(folder);
        return _runtime.SearchFolders.RebuildAsync(folder);
    }

    /// <summary>The 401 dialog, once per subscription at a time (liferea's activeAuth).</summary>
    private async Task AskForCredentialsAsync(Subscription subscription)
    {
        if (!_askingCredentials.Add(subscription))
        {
            return;
        }

        try
        {
            await _ui.ShowDialogAsync(new Dialogs.AuthViewModel(_runtime.Updates, _runtime.Plugins, subscription)).ConfigureAwait(true);
        }
        finally
        {
            _askingCredentials.Remove(subscription);
        }
    }

    /// <summary>
    /// Opens an address in the external browser (liferea's browser_launch_URL_external): the manual
    /// command when <c>browser-id</c> is "manual" (run without a shell), else the system's browser.
    /// </summary>
    /// <param name="url">The address.</param>
    public void OpenInExternalBrowser(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (_runtime.Settings.BrowserId != "manual" || string.IsNullOrWhiteSpace(_runtime.Settings.Browser))
        {
            _ui.OpenExternally(url);
            return;
        }

        try
        {
            _ui.StartProcess(ExternalBrowser.CreateStartInfo(_runtime.Settings.Browser, UriText.Sanitize(url)));
        }
        catch (Exception exception) when (exception is BrowserCommandException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowToast(PresentationText.Get("BrowserCommandFailed", exception.Message));
        }
    }

    /// <summary>Tools → Discover Feeds (liferea opens rss-finder in the external browser).</summary>
    [RelayCommand]
    public void DiscoverFeeds() => OpenInExternalBrowser(DiscoverFeedsUrl);

    /// <summary>Tools → Update Monitor.</summary>
    [RelayCommand]
    public void ShowUpdateMonitor() => Tabs.OpenUpdateMonitor();

    /// <summary>The update monitor's page for the current state.</summary>
    /// <param name="options">Theme and direction.</param>
    /// <returns>The page.</returns>
    public RenderedPage UpdateMonitorPage(PageOptions options) => Rendering.UpdateMonitorPage.Render(_runtime.UpdateMonitor(), options);

    /// <summary>The update monitor's body for the current state, for refreshing the shown page in place every second.</summary>
    /// <param name="options">Theme and direction.</param>
    /// <returns>The body HTML.</returns>
    public string UpdateMonitorBody(PageOptions options) => Rendering.UpdateMonitorPage.RenderBody(_runtime.UpdateMonitor(), options);

    /// <summary>Runs a plugin's Tools action.</summary>
    /// <param name="action">The action.</param>
    [RelayCommand]
    public void RunPluginAction(RegisteredAction action) => _runtime.Plugins.Invoke(action);

    /// <summary>Opens an item's link where asked (Enter, double click, the item context menu).</summary>
    /// <param name="row">The item.</param>
    /// <param name="target">Where to open it; null for the default (the item view or the external browser per <c>browse-inside-application</c>).</param>
    public void OpenItem(ItemRowViewModel row, LinkTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        Node? node = _runtime.FeedList.Find(row.Item.NodeId);
        if (row.Item.MakeLink(node?.BaseUrl) is not string link)
        {
            ShowToast(PresentationText.Get("NoItemLink"));
            return;
        }

        OpenLink(link, target ?? (_runtime.Settings.BrowseInsideApplication ? LinkTarget.NewTab : LinkTarget.External));
    }

    /// <summary>The news bins an item can be copied to (the item menu's "Copy to News Bin").</summary>
    public IReadOnlyList<Node> NewsBinTargets => _runtime.NewsBins.All();

    /// <summary>Whether a node is the whole feed list (its menu offers only what the root can do).</summary>
    /// <param name="node">The node.</param>
    /// <returns>True for the root.</returns>
    public bool IsRoot(Node node) => node == _runtime.FeedList.Root;

    /// <summary>Opens a link where links open by default (liferea's browser_launch_URL: a tab when browsing inside Crea, else the external browser).</summary>
    /// <param name="url">The address.</param>
    public void OpenLinkDefault(string url) =>
        OpenLink(url, _runtime.Settings.BrowseInsideApplication ? LinkTarget.NewTab : LinkTarget.External);

    /// <summary>
    /// Save Link As: hands the address to the download plugin and shows its downloads (liferea's
    /// save-link). liferea did nothing at all without a download plugin; Crea says so.
    /// </summary>
    /// <param name="url">The address.</param>
    public void SaveLink(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (_runtime.Plugins.Download(url))
        {
            _runtime.Plugins.ShowDownloads();
        }
        else
        {
            ShowToast(PresentationText.Get("NoDownloadPlugin"));
        }
    }

    /// <summary>Copies an item to a news bin.</summary>
    /// <param name="row">The item.</param>
    /// <param name="newsBin">The news bin.</param>
    public void CopyToNewsBin(ItemRowViewModel row, Node newsBin)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_runtime.ItemState.Load(row.Id) is Item item)
        {
            _runtime.NewsBins.AddItem(newsBin, item);
        }
    }

    /// <summary>The item menu's "Bookmark at …" label for the chosen site (access key included).</summary>
    public string BookmarkLabel => PresentationText.Get("BookmarkAt", _runtime.BookmarkSites.Selected.Name);

    /// <summary>"Bookmark at …" (liferea's social_add_bookmark): the chosen site's posting page for the item, in a new tab named after the site.</summary>
    /// <param name="row">The item.</param>
    public void BookmarkItem(ItemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Item.MakeLink(_runtime.FeedList.Find(row.Item.NodeId)?.BaseUrl) is string link)
        {
            Tabs.Open(_runtime.BookmarkSites.BookmarkUrl(link, row.Item.Title), _runtime.BookmarkSites.Selected.Name);
        }
    }

    /// <summary>
    /// "Save Link" (the header bar button, Crea's own feature): appends the link of what is shown,
    /// the selected item or the page in the browser tab in front, to the file chosen in Preferences
    /// → Folders, and says how it went.
    /// </summary>
    /// <returns>What happened.</returns>
    public LinkFileResult SaveLinkToFile()
    {
        string? link = Tabs.Current.IsHeadlines
            ? Items.Selected?.Item.MakeLink(_runtime.FeedList.Find(Items.Selected.Item.NodeId)?.BaseUrl)
            : Tabs.Current.Url;
        string? title = Tabs.Current.IsHeadlines ? Items.Selected?.Item.Title : Tabs.Current.Title;
        LinkFileResult result = LinkFile.Append(_runtime.Settings.SaveLinkFile, link, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        ShowToast(result.Problem switch
        {
            LinkFileProblem.None => PresentationText.Get("LinkSaved", Shorten(string.IsNullOrWhiteSpace(title) ? link! : title.Trim()), Path.GetFileName(result.Path!)),
            LinkFileProblem.NoFile => PresentationText.Get("LinkFileNotChosen"),
            LinkFileProblem.NotAbsolute => PresentationText.Get("LinkFileNotAbsolute", result.Path!),
            LinkFileProblem.NoFolder => PresentationText.Get("LinkFileNoFolder", Path.GetDirectoryName(result.Path!) ?? result.Path!),
            LinkFileProblem.NoLink => PresentationText.Get("NoLinkToSave"),
            _ => PresentationText.Get("LinkNotSaved", result.Path!, result.Error ?? string.Empty),
        });
        return result;
    }

    /// <summary>A title short enough for a toast: at most 80 characters, cut at a word with "…".</summary>
    /// <param name="text">The title.</param>
    /// <returns>The shortened title.</returns>
    internal static string Shorten(string text)
    {
        const int Limit = 80;
        if (text.Length <= Limit)
        {
            return text;
        }

        int cut = text.LastIndexOf(' ', Limit - 1);
        return text[..(cut > Limit / 2 ? cut : Limit - 1)].TrimEnd() + "…";
    }

    /// <summary>The Save Link button.</summary>
    [RelayCommand]
    private void SaveLinkButton() => SaveLinkToFile();

    /// <summary>Copies an item's link (Copy Item Location).</summary>
    /// <param name="row">The item.</param>
    public void CopyItemLocation(ItemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Item.MakeLink(_runtime.FeedList.Find(row.Item.NodeId)?.BaseUrl) is string link)
        {
            _ui.CopyToClipboard(link);
        }
    }

    /// <summary>Email The Author: a mail to the author's address, when the author field holds one.</summary>
    /// <param name="row">The item.</param>
    /// <returns>Whether the author has an address.</returns>
    public bool EmailAuthor(ItemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        string? author = row.Item.Metadata.Get("author");
        string? address = author?.Split((char[])[' ', '<', '>', '(', ')'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(static part => part.Contains('@', StringComparison.Ordinal));
        if (address is null)
        {
            return false;
        }

        _ui.OpenExternally("mailto:" + address + "?subject=" + Uri.EscapeDataString(row.Item.Title));
        return true;
    }

    /// <summary>A link clicked in a page (liferea's link policy). Returns whether the clicked view should load it itself.</summary>
    /// <param name="url">The address.</param>
    /// <param name="middleClick">Whether the middle button was used.</param>
    /// <param name="inTab">Whether the view is a browser tab.</param>
    /// <returns>True to load it in place.</returns>
    public bool LinkClicked(string url, bool middleClick, bool inTab)
    {
        ArgumentNullException.ThrowIfNull(url);
        LinkTarget target = LinkPolicy.Decide(middleClick, inTab, _runtime.Settings.BrowseInsideApplication);
        if (target == LinkTarget.Internal)
        {
            return true;
        }

        OpenLink(url, target);
        return false;
    }

    /// <summary>
    /// Subscribes to an address (the <c>feed:</c> scheme and the page menu's "Subscribe...";
    /// liferea's feedlist_add_subscription_check_duplicate): asks first when a subscription with the
    /// same address exists.
    /// </summary>
    /// <param name="url">The address; a <c>feed:</c> prefix is dropped.</param>
    /// <returns>The new subscription, or null when the user declined.</returns>
    public async Task<Node?> SubscribeAsync(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        Subscription subscription = new(url);
        if (subscription.Source is string source && _runtime.FeedList.FindByUrl(source) is Node existing
            && !(await _ui.ConfirmAsync(new ConfirmRequest(PresentationText.Get("DuplicateSubscriptionTitle"), PresentationText.Get("DuplicateSubscription", source, existing.Title), PresentationText.Get("AcceptAdd"))).ConfigureAwait(true)).Accepted)
        {
            return null;
        }

        return _runtime.Updates.AddSubscription(subscription);
    }

    /// <summary>The running Crea (for the platform services the window starts).</summary>
    public CreaRuntime Runtime => _runtime;

    /// <summary>Shows and raises the main window (liferea_shell_show_window).</summary>
    public void ShowWindow() => _ui.SetWindowVisible(true);

    /// <summary>Runs work on the model thread and hands back its result (requests from other threads: D-Bus).</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="work">The work.</param>
    /// <returns>Its result.</returns>
    public async Task<T> OnModelThreadAsync<T>(Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await _runtime.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                done.SetResult(await work().ConfigureAwait(true));
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        }).ConfigureAwait(false);
        return await done.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Subscribes to an address handed in from outside (<see cref="ExternalAddress.Accept"/>):
    /// refused ones are said in a toast.
    /// </summary>
    /// <param name="argument">The address or, from the command line, a file.</param>
    /// <param name="workingDirectory">The folder relative file names are in.</param>
    /// <param name="allowFiles">Whether a local file may be subscribed to.</param>
    /// <returns>Whether the address was taken.</returns>
    public async Task<bool> SubscribeFromOutsideAsync(string argument, string workingDirectory, bool allowFiles)
    {
        ArgumentNullException.ThrowIfNull(argument);
        if (ExternalAddress.Accept(argument, workingDirectory, allowFiles, File.Exists) is not string address)
        {
            if (argument.Trim().Length > 0)
            {
                ShowToast(PresentationText.Get("NotSubscribable", argument));
            }

            return false;
        }

        await SubscribeAsync(address).ConfigureAwait(true);
        return true;
    }

    /// <summary>
    /// A later start of Crea handed over its command line (liferea's GApplication activate and
    /// open): the window is shown, or hidden for <c>--mainwindow-state=hidden</c>, and its addresses
    /// are subscribed to.
    /// </summary>
    /// <param name="message">The command line.</param>
    /// <returns>Completes when done.</returns>
    public async Task ActivateAsync(InstanceMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _ui.SetWindowVisible(message.WindowState != "hidden");
        foreach (string argument in message.Subscriptions)
        {
            await SubscribeFromOutsideAsync(argument, message.WorkingDirectory, allowFiles: true).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Subscribes to an address a page offered (the <c>feed:</c> scheme, "Subscribe..."): web
    /// addresses only. liferea subscribed to whatever followed <c>feed:</c>, so a page could add a
    /// command subscription (<c>feed:|command</c>) that then ran.
    /// </summary>
    /// <param name="url">The address, with or without <c>feed:</c>.</param>
    /// <returns>The new subscription, or null.</returns>
    public Task<Node?> SubscribeFromPageAsync(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!Dialogs.SubscriptionSource.IsSafeFromPage(new Subscription(url).Source))
        {
            ShowToast(PresentationText.Get("NotAWebAddress", url));
            return Task.FromResult<Node?>(null);
        }

        return SubscribeAsync(url);
    }

    /// <summary>
    /// The address an outside drop on the feed list subscribes to (liferea meant URL drops to
    /// subscribe, but its drop handler refused them): the first non-empty line of the text, when
    /// it is a web address (with or without <c>feed:</c>).
    /// </summary>
    /// <param name="text">The dropped text (a link, or a URI list).</param>
    /// <returns>The address, or null.</returns>
    public static string? DroppedAddress(string? text)
    {
        string? line = text?.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(static entry => !entry.StartsWith('#'));
        return line is not null && Dialogs.SubscriptionSource.IsSafeFromPage(new Subscription(line).Source) ? line : null;
    }

    /// <summary>Opens a link in a new tab or the external browser.</summary>
    /// <param name="url">The address.</param>
    /// <param name="target">Where.</param>
    public void OpenLink(string url, LinkTarget target)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (target == LinkTarget.External)
        {
            OpenInExternalBrowser(url);
        }
        else
        {
            Tabs.Open(url);
        }
    }

    /// <summary>Shows or hides the search box (liferea's on_toggle_searchbox); hiding drops the results.</summary>
    [RelayCommand]
    public void ToggleSearch()
    {
        IsSearchVisible = !IsSearchVisible;
        if (IsSearchVisible)
        {
            Tabs.ShowHeadlines();
            return;
        }

        CleanSearchResults();
    }

    /// <summary>Searches every item for the text (liferea's on_searchentry_activated: a temporary search folder with an "exact" rule).</summary>
    /// <returns>Completes when the results are listed.</returns>
    public async Task SearchAsync()
    {
        string text = SearchText.Trim();
        if (text.Length == 0)
        {
            return;
        }

        SearchFolderDefinition definition = new() { AnyMatch = true };
        definition.Rules.Add(new SearchRule("exact", text, Additive: true));
        await ShowSearchResultsAsync(definition, PresentationText.Get("SearchResult", text)).ConfigureAwait(true);
    }

    /// <summary>Lists the items matching a definition (liferea's search_load_results): the feed list selection is cleared.</summary>
    /// <param name="definition">The rules.</param>
    /// <param name="title">The result's title.</param>
    /// <returns>Completes when listed.</returns>
    public async Task ShowSearchResultsAsync(SearchFolderDefinition definition, string title)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _search?.Cancel();
        _search = new CancellationTokenSource();
        CancellationToken token = _search.Token;
        _runtime.FeedList.Selected = null;
        IReadOnlyList<long> ids;
        try
        {
            ids = await _runtime.SearchFolders.SearchAsync(definition, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        Node result = new NodeRegistry().Create(NodeProviders.SearchFolder);
        result.Title = title;
        result.SearchFolder = definition;
        _runtime.ItemList.ShowSearchResult(result, ids);
        HeadlinesPage = null;
        HeadlinesUrl = null;
    }

    /// <summary>The window or pane sizes changed: decides the layout again (liferea's Automatic mode).</summary>
    /// <param name="windowWidth">The window width.</param>
    /// <param name="feedListWidth">The feed list width.</param>
    /// <param name="windowHeight">The window height.</param>
    public void UpdateLayout(double windowWidth, double feedListWidth, double windowHeight)
    {
        EffectiveViewMode = ViewModes.Effective(ViewMode, windowWidth, feedListWidth, windowHeight);
    }

    /// <summary>
    /// The OS colour scheme changed (or was read at start): applies Crea's theme rule (dark unless
    /// the OS asks for light) and renders the shown page again in it.
    /// </summary>
    /// <param name="scheme">The OS preference.</param>
    public void ApplyColorScheme(OsColorScheme scheme)
    {
        PageTheme theme = ThemeResolver.Resolve(scheme);
        if (theme == _runtime.PageOptions.Theme)
        {
            return;
        }

        _runtime.PageOptions = _runtime.PageOptions with { Theme = theme };
        OnPropertyChanged(nameof(Theme));
        _runtime.ContentView.Refresh();
    }

    /// <summary>The item view's width changed (pages size their media to it).</summary>
    /// <param name="width">The width in pixels.</param>
    public void UpdateViewportWidth(double width)
    {
        int pixels = (int)Math.Round(width);
        if (pixels > 0 && pixels != _runtime.PageOptions.ViewportWidth)
        {
            _runtime.PageOptions = _runtime.PageOptions with { ViewportWidth = pixels };
        }
    }

    /// <summary>Shows a toast for <see cref="ToastDuration"/>, below those already shown (at most <see cref="MaxToasts"/>).</summary>
    /// <param name="message">The message.</param>
    public void ShowToast(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        ToastViewModel toast = new(message);
        Toasts.Add(toast);
        _toastTimers[toast] = _time.CreateTimer(_ => _runtime.Dispatcher.InvokeAsync(() => RemoveToast(toast)), null, ToastDuration, Timeout.InfiniteTimeSpan);
        while (Toasts.Count > MaxToasts)
        {
            RemoveToast(Toasts[0]);
        }

        Toast = message;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (ITimer timer in _toastTimers.Values)
        {
            timer.Dispose();
        }

        _toastTimers.Clear();
        _search?.Cancel();
        _search?.Dispose();
    }

    partial void OnViewModeChanged(ViewMode value)
    {
        _runtime.Settings.DefaultViewMode = (int)value;
        if (value != ViewMode.Automatic)
        {
            EffectiveViewMode = value;
        }
    }

    partial void OnEffectiveViewModeChanged(ViewMode value) => Items.IsWide = value == ViewMode.Wide;

    /// <summary>The zoom pages start at: the last one (liferea's last-zoomlevel), unless the user turned remembering off.</summary>
    private static double StartZoom(Crea.Storage.Settings.CreaSettings settings) =>
        settings.RememberZoomLevel && settings.LastZoomLevel > 0 ? Math.Clamp(settings.LastZoomLevel / 100.0, 0.25, 5.0) : 1.0;

    private void NavigationChanged()
    {
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
    }

    /// <summary>After Previous or Next Item selected something, the item list shows it.</summary>
    private bool Navigate(bool moved)
    {
        if (moved)
        {
            Tabs.ShowHeadlines();
        }

        return moved;
    }

    private void Zoom(double zoom)
    {
        Tabs.Current.Zoom = Math.Clamp(zoom, 0.25, 5.0);
        _runtime.Settings.LastZoomLevel = (int)Math.Round(Tabs.Current.Zoom * 100);
    }

    private void CleanSearchResults()
    {
        _search?.Cancel();
        if (_runtime.ItemList.DisplayedNode is Node shown && _runtime.FeedList.Find(shown.Id) != shown && shown.SearchFolder is not null)
        {
            _runtime.ItemList.Unload();
        }
    }

    /// <summary>The header bar status (liferea's on_update_job_queue_changed): "Updating (done / total) ..." while more than one update runs.</summary>
    private void RefreshStatus()
    {
        UpdateProgress progress = _runtime.Queue.Progress;
        Subtitle = progress.Count > 1 ? PresentationText.Get("Updating", progress.Max - progress.Count, progress.Max) : null;
    }

    private void RemoveToast(ToastViewModel toast)
    {
        if (_toastTimers.Remove(toast, out ITimer? timer))
        {
            timer.Dispose();
        }

        Toasts.Remove(toast);
        Toast = Toasts.Count > 0 ? Toasts[^1].Message : null;
    }

    private void SyncPluginActions()
    {
        ToolsActions.Clear();
        foreach (RegisteredAction action in _runtime.Plugins.Actions)
        {
            ToolsActions.Add(action);
        }
    }
}

/// <summary>One toast: a short message at the bottom of the window.</summary>
/// <param name="Message">The message.</param>
public sealed record ToastViewModel(string Message)
{
    /// <summary>Two toasts with the same message are still two toasts (each goes on its own timer).</summary>
    public bool Equals(ToastViewModel? other) => ReferenceEquals(this, other);

    /// <inheritdoc />
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}
