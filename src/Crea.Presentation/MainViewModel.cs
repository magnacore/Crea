using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Crea.Core.Model;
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
    private readonly Queue<string> _toasts = new();
    private ITimer? _toastTimer;
    private CancellationTokenSource? _search;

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
        FeedList = new FeedListViewModel(runtime.FeedList, runtime.FaviconStore, runtime.SearchFolders);
        Items = new ItemListViewModel(runtime.ItemList, runtime.ItemState, runtime.FeedList, runtime.FaviconStore);
        Tabs = new BrowserTabsViewModel();
        Server = new WebContentServer(runtime.Assets, runtime.Queue, () => runtime.PageOptions);
        _viewMode = ViewModes.FromSetting(runtime.Settings.DefaultViewMode);
        Tabs.Headlines.Zoom = runtime.Settings.LastZoomLevel > 0 ? runtime.Settings.LastZoomLevel / 100.0 : 1.0;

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
        SyncPluginActions();
    }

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

    /// <summary>The toast shown, or null.</summary>
    [ObservableProperty]
    private string? _toast;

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
                _runtime.SelectFromHistory(back: true);
                break;
            case AppAction.NextReadItem:
                _runtime.SelectFromHistory(back: false);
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

    /// <summary>Updates a node and what is below it (the feed list's Update entry).</summary>
    /// <param name="node">The node.</param>
    [RelayCommand]
    public void UpdateNode(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!_runtime.Network.IsOnline)
        {
            ShowToast(PresentationText.Get("Offline"));
            return;
        }

        _runtime.Updates.Update(node, UpdateFlags.PriorityHigh);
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
        string question = ReferenceEquals(node.Provider, NodeProviders.Folder) ? PresentationText.Get("ConfirmDelete", node.Title) : PresentationText.Get("ConfirmDeleteFeed", node.Title);
        if (confirm && !(await _ui.ConfirmAsync(new ConfirmRequest(PresentationText.Get("ConfirmDeleteTitle"), question, PresentationText.Get("AcceptDelete"))).ConfigureAwait(true)).Accepted)
        {
            return;
        }

        _runtime.FeedList.Remove(node);
    }

    /// <summary>Rebuilds a search folder (the feed list's Rebuild entry).</summary>
    /// <param name="node">The search folder.</param>
    /// <returns>Completes when rebuilt.</returns>
    public Task RebuildAsync(Node node) => _runtime.SearchFolders.RebuildAsync(node);

    /// <summary>Opens a dialog (New ..., Properties, Preferences, About, Import/Export, ...).</summary>
    /// <param name="kind">The dialog.</param>
    /// <param name="node">The node it is about.</param>
    public void ShowDialog(DialogKind kind, Node? node = null) => _ui.ShowDialog(kind, node);

    /// <summary>Tools → Discover Feeds (liferea opens rss-finder in the external browser).</summary>
    [RelayCommand]
    public void DiscoverFeeds() => _ui.OpenExternally(DiscoverFeedsUrl);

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

    /// <summary>Opens a link in a new tab or the external browser.</summary>
    /// <param name="url">The address.</param>
    /// <param name="target">Where.</param>
    public void OpenLink(string url, LinkTarget target)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (target == LinkTarget.External)
        {
            _ui.OpenExternally(url);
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

        _search?.Cancel();
        _search = new CancellationTokenSource();
        CancellationToken token = _search.Token;
        _runtime.FeedList.Selected = null;
        SearchFolderDefinition definition = new() { AnyMatch = true };
        definition.Rules.Add(new SearchRule("exact", text, Additive: true));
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
        result.Title = PresentationText.Get("SearchResult", text);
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

    /// <summary>Shows a toast for <see cref="ToastDuration"/>; toasts queue up.</summary>
    /// <param name="message">The message.</param>
    public void ShowToast(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Toast is null)
        {
            Toast = message;
            _toastTimer = _time.CreateTimer(_ => _runtime.Dispatcher.InvokeAsync(NextToast), null, ToastDuration, Timeout.InfiniteTimeSpan);
        }
        else
        {
            _toasts.Enqueue(message);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _toastTimer?.Dispose();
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

    private void NextToast()
    {
        _toastTimer?.Dispose();
        _toastTimer = null;
        Toast = null;
        if (_toasts.TryDequeue(out string? next))
        {
            ShowToast(next);
        }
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
