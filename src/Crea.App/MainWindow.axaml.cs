using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crea.App.Resources;
using Crea.App.Web;
using Crea.Core.Model;
using Crea.Presentation;
using Crea.Rendering;
using Crea.Storage.Settings;
using Xilium.CefGlue.Common;

namespace Crea.App;

/// <summary>
/// The main window (liferea's liferea_shell.c): header bar, feed list, the content notebook with
/// the Headlines page and browser tabs, toasts. Keys go through liferea's handlers in capture order:
/// the accelerators and the window's keys first (<see cref="MainViewModel.HandleKeyAsync"/>).
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly DataFormat<string> DragFormat = DataFormat.CreateStringApplicationFormat("crea-node-id");

    private readonly MainViewModel _vm;
    private readonly CreaSettings _settings;
    private readonly HeadlinesPage _headlines = new();
    private readonly HeadlinesWebView _itemView;
    private readonly WebViewFactory _webViews;
    private readonly Dictionary<TabViewModel, (Control Root, IWebContentView View)> _tabs = [];
    private readonly DispatcherTimer _layoutTimer = new() { Interval = ViewModes.ResizeDelay };
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Point? _dragStart;
    private FeedNodeViewModel? _dragRow;

    /// <summary>The feed list's view (plugins such as getfocus change how it looks).</summary>
    public Control FeedListView => FeedTree;

    /// <summary>Creates the window.</summary>
    /// <param name="vm">The window model.</param>
    /// <param name="settings">Window and pane positions, <c>disable-javascript</c>.</param>
    /// <param name="webViews">Creates the web views; Chromium when null (headless tests pass views without a browser).</param>
    public MainWindow(MainViewModel vm, CreaSettings settings, WebViewFactory? webViews = null)
    {
        _vm = vm ?? throw new ArgumentNullException(nameof(vm));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _webViews = webViews ?? CreateChromiumView;
        InitializeComponent();
        DataContext = vm;

        _itemView = new HeadlinesWebView(_webViews(allowJavaScript: true, loadsLinksItself: false), _webViews(allowJavaScript: vm.WebJavaScriptAllowed, loadsLinksItself: false));
        ConnectView(_itemView, inTab: false);
        _headlines.Attach(vm, _itemView.Control);
        vm.HeadlinesView = new HeadlinesAdapter(_itemView);
        TabHost.Children.Add(_headlines);
        _tabs[vm.Tabs.Headlines] = (_headlines, _itemView);

        LabelMenus();
        RestoreGeometry();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        SearchBox.KeyDown += OnSearchKeyDown;
        FeedTree.AddHandler(PointerPressedEvent, OnFeedTreePointerPressed, RoutingStrategies.Tunnel);
        FeedTree.AddHandler(PointerMovedEvent, OnFeedTreePointerMoved, RoutingStrategies.Tunnel);
        FeedTree.AddHandler(PointerReleasedEvent, (_, _) => _dragStart = null, RoutingStrategies.Tunnel);
        FeedTree.ContextRequested += OnFeedTreeContextRequested;
        DragDrop.SetAllowDrop(FeedTree, true);
        FeedTree.AddHandler(DragDrop.DragOverEvent, OnFeedTreeDragOver);
        FeedTree.AddHandler(DragDrop.DropEvent, OnFeedTreeDrop);
        FeedTree.AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropMarker.IsVisible = false);

        vm.PropertyChanged += OnViewModelChanged;
        vm.Toasts.CollectionChanged += (_, _) => UpdateToast();
        vm.PageRefreshed += (_, page) => _itemView.ShowPage(vm.Server.Publish(page), keepScroll: true);
        vm.JavaScriptChanged += (_, _) => RecreateWebViews();
        vm.Tabs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BrowserTabsViewModel.Current))
            {
                ShowCurrentTab();
            }
        };
        vm.Tabs.Tabs.CollectionChanged += (_, _) => SyncTabs();
        vm.Tabs.Headlines.PropertyChanged += OnTabChanged;
        _itemView.Zoom = vm.Tabs.Headlines.Zoom;
        _itemView.Theme = vm.Theme;

        _layoutTimer.Tick += (_, _) =>
        {
            _layoutTimer.Stop();
            DecideLayout();
        };
        SizeChanged += (_, _) => RestartLayoutTimer();
        _monitorTimer.Tick += (_, _) => RefreshUpdateMonitor();
        ApplyLayout();
        Closing += (_, _) => SaveGeometry();
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        _layoutTimer.Stop();
        _monitorTimer.Stop();
        foreach ((Control _, IWebContentView view) in _tabs.Values)
        {
            view.Dispose();
        }

        base.OnClosed(e);
    }

    private static ChordModifiers ModifiersOf(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Control) ? ChordModifiers.Control : ChordModifiers.None)
        | (modifiers.HasFlag(KeyModifiers.Shift) ? ChordModifiers.Shift : ChordModifiers.None)
        | (modifiers.HasFlag(KeyModifiers.Alt) ? ChordModifiers.Alt : ChordModifiers.None)
        | (modifiers.HasFlag(KeyModifiers.Meta) ? ChordModifiers.Meta : ChordModifiers.None);

    /// <summary>The name <see cref="ShortcutMap"/> uses for a key; keys with two enum names get the one the map uses.</summary>
    private static string NameOf(Key key) => key switch
    {
        Key.Return => "Return",
        Key.OemQuestion => "OemQuestion",
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        _ => key.ToString(),
    };

    private static KeyModifiers ToKeyModifiers(ChordModifiers modifiers) =>
        (modifiers.HasFlag(ChordModifiers.Control) ? KeyModifiers.Control : KeyModifiers.None)
        | (modifiers.HasFlag(ChordModifiers.Shift) ? KeyModifiers.Shift : KeyModifiers.None)
        | (modifiers.HasFlag(ChordModifiers.Alt) ? KeyModifiers.Alt : KeyModifiers.None)
        | (modifiers.HasFlag(ChordModifiers.Meta) ? KeyModifiers.Meta : KeyModifiers.None);

    private static FeedNodeViewModel? RowOf(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().Select(static control => control.DataContext).OfType<FeedNodeViewModel>().FirstOrDefault();

    private static MenuItem Entry(string label, Action action)
    {
        MenuItem item = new() { Header = AppText.Get(label) };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>Where the keyboard focus is, as liferea's key handler distinguishes it.</summary>
    private FocusArea Focus()
    {
        if (FocusManager?.GetFocusedElement() is not Visual focused)
        {
            return FocusArea.Other;
        }

        foreach (Visual visual in focused.GetSelfAndVisualAncestors())
        {
            switch (visual)
            {
                case TextBox:
                    return FocusArea.TextEntry;
                case BaseCefBrowser:
                    return FocusArea.WebView;
                case TreeView tree when tree == FeedTree:
                    return FocusArea.FeedList;
                case ListBox list when list == _headlines.ItemList:
                    return FocusArea.ItemList;
            }
        }

        return FocusArea.Other;
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            return;
        }

        // Decide synchronously whether the key is taken, so it does not also reach the focused control.
        string key = NameOf(e.Key);
        ChordModifiers modifiers = ModifiersOf(e.KeyModifiers);
        FocusArea focus = Focus();
        if (!_vm.TakesKey(key, modifiers, focus))
        {
            return;
        }

        e.Handled = true;
        await _vm.HandleKeyAsync(key, modifiers, focus).ConfigureAwait(true);
    }

    private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            // liferea's search entry: Escape hides the search box.
            _vm.ToggleSearch();
            e.Handled = true;
        }
        else if (e.Key is Key.Return or Key.Enter)
        {
            e.Handled = true;
            await _vm.SearchAsync().ConfigureAwait(true);
        }
    }

    private async void OnHeaderButton(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string tag } && Enum.TryParse(tag, out AppAction action))
        {
            await _vm.ExecuteAsync(action).ConfigureAwait(true);
        }
    }

    private async void OnMenu(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        switch (tag)
        {
            case "UpdateAll":
                _vm.UpdateAll();
                break;
            case "MarkAllAsRead":
                await _vm.MarkAllFeedsReadAsync().ConfigureAwait(true);
                break;
            case "NewSubscription":
                _vm.ShowDialog(DialogKind.NewSubscription);
                break;
            case "NewFolder":
                _vm.ShowDialog(DialogKind.NewFolder);
                break;
            case "NewSearchFolder":
                _vm.ShowDialog(DialogKind.NewSearchFolder);
                break;
            case "NewSource":
                _vm.ShowDialog(DialogKind.NewSource);
                break;
            case "NewNewsBin":
                _vm.ShowDialog(DialogKind.NewNewsBin);
                break;
            case "ImportFeedList":
                _vm.ShowDialog(DialogKind.ImportFeedList);
                break;
            case "ExportFeedList":
                _vm.ShowDialog(DialogKind.ExportFeedList);
                break;
            case "Quit":
                await _vm.ExecuteAsync(AppAction.Quit).ConfigureAwait(true);
                break;
            case "SortFeedsTools":
                _vm.SortFeeds();
                break;
            case "DiscoverFeeds":
                _vm.DiscoverFeeds();
                break;
            case "UpdateMonitor":
                _vm.ShowUpdateMonitor();
                break;
            case "Preferences":
                _vm.ShowDialog(DialogKind.Preferences);
                break;
            case "Print":
                PrintCurrent();
                break;
            case "HelpContents":
                await _vm.ExecuteAsync(AppAction.ShowHelpContents).ConfigureAwait(true);
                break;
            case "HelpShortcuts":
                await _vm.ExecuteAsync(AppAction.ShowShortcuts).ConfigureAwait(true);
                break;
            case "About":
                _vm.ShowDialog(DialogKind.About);
                break;
            default:
                if (_vm.ToolsActions.FirstOrDefault(action => action.Action.Id == tag) is Crea.Services.Plugins.RegisteredAction plugin)
                {
                    _vm.RunPluginAction(plugin);
                }

                break;
        }
    }

    /// <summary>Menu labels, tooltips and the shortcut each entry shows (Cmd on macOS).</summary>
    private void LabelMenus()
    {
        SubscriptionsMenu.Header = AppText.Get("MenuSubscriptions");
        ToolsMenu.Header = AppText.Get("MenuTools");
        HelpMenu.Header = AppText.Get("MenuHelp");
        Dictionary<string, AppAction> shortcuts = new(StringComparer.Ordinal)
        {
            ["UpdateAll"] = AppAction.UpdateAll,
            ["Quit"] = AppAction.Quit,
            ["HelpContents"] = AppAction.ShowHelpContents,
            ["HelpShortcuts"] = AppAction.ShowShortcuts,
        };
        foreach (MenuItem item in MenuItems())
        {
            if (item.Tag is not string tag)
            {
                continue;
            }

            item.Header = AppText.Get(tag);
            if (shortcuts.TryGetValue(tag, out AppAction action)
                && ShortcutMap.For(_vm.OperatingSystem).FirstOrDefault(entry => entry.Action == action).Chord is KeyChord chord
                && Enum.TryParse(chord.Key, out Key key))
            {
                item.InputGesture = new KeyGesture(key, ToKeyModifiers(chord.Modifiers));
            }
        }

        SaveLinkButton.Content = AppText.Get("SaveLinkButton");
        foreach ((Control button, string tip) in (ReadOnlySpan<(Control, string)>)[(SaveLinkButton, "SaveLinkTip"), (PreviousItemButton, "PreviousItem"), (NextItemButton, "NextItem"), (NextUnreadButton, "NextUnreadItem"), (MarkReadButton, "MarkItemsRead"), (SearchButton, "SearchAllFeeds"), (MenuButton, "OpenMenu")])
        {
            ToolTip.SetTip(button, AppText.Get(tip));
            ToolTip.SetShowOnDisabled(button, true); // as in GTK: a greyed arrow still says what it is
        }

        SearchAdvancedButton.Content = AppText.Get("SearchAdvanced");
        SyncPluginMenu();
        _vm.ToolsActions.CollectionChanged += (_, _) => SyncPluginMenu();
    }

    private IEnumerable<MenuItem> MenuItems()
    {
        foreach (MenuItem menu in (MenuItem[])[SubscriptionsMenu, ToolsMenu, HelpMenu])
        {
            foreach (MenuItem item in menu.Items.OfType<MenuItem>())
            {
                yield return item;
            }
        }
    }

    /// <summary>Plugins add their actions to the Tools menu (liferea: "plugins append here").</summary>
    private void SyncPluginMenu()
    {
        MenuItem tools = ToolsMenu;
        foreach (MenuItem old in tools.Items.OfType<MenuItem>().Where(static item => item.Classes.Contains("plugin")).ToList())
        {
            tools.Items.Remove(old);
        }

        foreach (Crea.Services.Plugins.RegisteredAction action in _vm.ToolsActions)
        {
            MenuItem item = new() { Header = action.Action.Label, Tag = action.Action.Id, Classes = { "plugin" } };
            item.Click += OnMenu;
            tools.Items.Add(item);
        }
    }

    private void PrintCurrent()
    {
        if (_tabs.TryGetValue(_vm.Tabs.Current, out (Control Root, IWebContentView View) tab))
        {
            tab.View.RunScript("window.print();");
        }
    }

    /// <summary>Shows the toast while there is one and the window can be seen (a popup outlives a hidden window otherwise).</summary>
    private void UpdateToast()
    {
        // Property changes arrive while the window is still being built, before the popup and the model exist.
        if (ToastPopup is Avalonia.Controls.Primitives.Popup popup && _vm is MainViewModel vm)
        {
            popup.IsOpen = vm.Toasts.Count > 0 && IsVisible && WindowState != WindowState.Minimized;
        }
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty || change.Property == WindowStateProperty)
        {
            UpdateToast();
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Toast):
                UpdateToast();
                break;
            case nameof(MainViewModel.HeadlinesPage) when _vm.HeadlinesPage is RenderedPage page:
                _itemView.ShowPage(_vm.Server.Publish(page), keepScroll: false);
                break;
            case nameof(MainViewModel.HeadlinesUrl) when _vm.HeadlinesUrl is string url:
                _itemView.Navigate(url);
                break;
            case nameof(MainViewModel.EffectiveViewMode):
                ApplyLayout();
                break;
            case nameof(MainViewModel.ViewMode):
                DecideLayout();
                break;
            case nameof(MainViewModel.Theme):
                foreach ((Control _, IWebContentView view) in _tabs.Values)
                {
                    view.Theme = _vm.Theme;
                }

                break;
            case nameof(MainViewModel.IsSearchVisible) when _vm.IsSearchVisible:
                Dispatcher.UIThread.Post(() => SearchBox.Focus());
                break;
        }
    }

    private void RestartLayoutTimer()
    {
        _layoutTimer.Stop();
        _layoutTimer.Start();
    }

    /// <summary>liferea's Automatic mode, 100 ms after the size settles.</summary>
    private void DecideLayout()
    {
        double feedList = MainGrid.ColumnDefinitions[0].ActualWidth;
        _vm.UpdateLayout(Bounds.Width, feedList, Bounds.Height);
        _vm.UpdateViewportWidth(_itemView.Control.Bounds.Width);
    }

    private void ApplyLayout()
    {
        bool wide = _vm.EffectiveViewMode == ViewMode.Wide;
        _headlines.SetLayout(wide, wide ? _settings.LastWPanePosition : _settings.LastVPanePosition);
    }

    private void RestoreGeometry()
    {
        if (_settings.LastWindowWidth > 0 && _settings.LastWindowHeight > 0)
        {
            Width = _settings.LastWindowWidth;
            Height = _settings.LastWindowHeight;
        }

        if (_settings.LastWindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }

        if (_settings.LastHPanePosition > 0)
        {
            MainGrid.ColumnDefinitions[0].Width = new GridLength(_settings.LastHPanePosition);
        }
    }

    /// <summary>Keeps the window size and pane positions (liferea's last-window-*, last-hpane-pos, last-vpane-pos, last-wpane-pos).</summary>
    private void SaveGeometry()
    {
        _settings.LastWindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            _settings.LastWindowWidth = (int)Bounds.Width;
            _settings.LastWindowHeight = (int)Bounds.Height;
        }

        _settings.LastHPanePosition = (int)MainGrid.ColumnDefinitions[0].ActualWidth;
        int list = (int)_headlines.ListSize;
        if (_vm.EffectiveViewMode == ViewMode.Wide)
        {
            _settings.LastWPanePosition = list;
        }
        else
        {
            _settings.LastVPanePosition = list;
        }
    }

    private void ConnectView(IWebContentView view, bool inTab)
    {
        view.Theme = _vm.Theme;
        view.LinkRequested += (_, request) =>
        {
            if (_vm.LinkClicked(request.Url, request.NewTab, inTab))
            {
                view.Navigate(request.Url);
            }
        };
        view.SubscribeRequested += async (_, url) => await _vm.SubscribeFromPageAsync(url).ConfigureAwait(true);
        view.CloseRequested += (_, _) => Close();
        view.KeyFilter = (key, modifiers) => _vm.TakesKey(key, modifiers, FocusArea.WebView);
        view.KeyPressed += async (_, pressed) => await _vm.HandleKeyAsync(pressed.Key, pressed.Modifiers, FocusArea.WebView).ConfigureAwait(true);
        view.MenuCommand += async (_, request) => await OnWebMenuAsync(request).ConfigureAwait(true);
    }

    private async Task OnWebMenuAsync(WebMenuRequest request)
    {
        switch (request.Command)
        {
            case WebMenuCommand.ZoomIn:
                await _vm.ExecuteAsync(AppAction.ZoomIn).ConfigureAwait(true);
                return;
            case WebMenuCommand.ZoomOut:
                await _vm.ExecuteAsync(AppAction.ZoomOut).ConfigureAwait(true);
                return;
        }

        if (request.LinkUrl is not string link)
        {
            return;
        }

        switch (request.Command)
        {
            case WebMenuCommand.OpenLinkInTab:
                _vm.OpenLink(link, LinkTarget.NewTab);
                break;
            case WebMenuCommand.OpenLinkInBrowser:
                _vm.OpenLinkDefault(link);
                break;
            case WebMenuCommand.OpenLinkInExternalBrowser:
                _vm.OpenLink(link, LinkTarget.External);
                break;
            case WebMenuCommand.CopyLink:
                TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(link);
                break;
            case WebMenuCommand.SaveLink:
                _vm.SaveLink(link);
                break;
            case WebMenuCommand.SubscribeLink:
                await _vm.SubscribeFromPageAsync(link).ConfigureAwait(true);
                break;
        }
    }

    /// <summary>
    /// <c>disable-javascript</c> changed: the browsers that show web pages are created again (Chromium
    /// fixes scripting per browser) and load their address again. Crea's own pages keep theirs.
    /// </summary>
    private void RecreateWebViews()
    {
        _itemView.ReplaceWeb(_webViews(allowJavaScript: _vm.WebJavaScriptAllowed, loadsLinksItself: false));
        if (_vm.HeadlinesPage is null && _vm.HeadlinesUrl is string url)
        {
            _itemView.Navigate(url);
        }

        foreach (TabViewModel tab in _tabs.Keys.Where(static tab => !tab.IsHeadlines && !tab.IsUpdateMonitor && !(tab.Url?.StartsWith("crea:", StringComparison.OrdinalIgnoreCase) ?? false)).ToList())
        {
            (Control root, IWebContentView view) = _tabs[tab];
            tab.PropertyChanged -= OnTabChanged;
            TabHost.Children.Remove(root);
            view.Dispose();
            _tabs.Remove(tab);
        }

        SyncTabs();
    }

    private void OnSearchAdvanced(object? sender, RoutedEventArgs e) => _vm.ShowDialog(DialogKind.AdvancedSearch);

    private static IWebContentView CreateChromiumView(bool allowJavaScript, bool loadsLinksItself) =>
        new CefWebContentView(allowJavaScript) { LoadsLinksItself = loadsLinksItself };

    /// <summary>Creates views for new tabs and drops those of closed ones.</summary>
    private void SyncTabs()
    {
        foreach (TabViewModel tab in _vm.Tabs.Tabs.Where(tab => !_tabs.ContainsKey(tab)).ToList())
        {
            bool ownPage = tab.IsUpdateMonitor || (tab.Url?.StartsWith("crea:", StringComparison.OrdinalIgnoreCase) ?? false);
            IWebContentView view = _webViews(allowJavaScript: ownPage || _vm.WebJavaScriptAllowed, loadsLinksItself: true);
            ConnectView(view, inTab: true);
            view.TitleChanged += (_, title) => tab.Title = title;
            view.AddressChanged += (_, address) => tab.Url = address;
            view.LoadingChanged += (_, state) =>
            {
                tab.IsLoading = state.IsLoading;
                tab.CanGoBack = state.CanGoBack;
                tab.CanGoForward = state.CanGoForward;
            };
            view.Zoom = tab.Zoom;
            tab.PropertyChanged += OnTabChanged;
            Control root = tab.IsUrlBarHidden || tab.IsUpdateMonitor ? view.Control : BrowserChrome(tab, view);
            _tabs[tab] = (root, view);
            TabHost.Children.Add(root);
            if (tab.IsUpdateMonitor)
            {
                view.ShowPage(_vm.Server.Publish(_vm.UpdateMonitorPage(CurrentPageOptions())), keepScroll: false);
            }
            else if (tab.Url is string url)
            {
                view.Navigate(url);
            }
        }

        foreach (TabViewModel closed in _tabs.Keys.Where(tab => !_vm.Tabs.Tabs.Contains(tab)).ToList())
        {
            (Control root, IWebContentView view) = _tabs[closed];
            closed.PropertyChanged -= OnTabChanged;
            TabHost.Children.Remove(root);
            view.Dispose();
            _tabs.Remove(closed);
        }

        ShowCurrentTab();
    }

    private PageOptions CurrentPageOptions() => new(_vm.Theme);

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabViewModel.Zoom) && sender is TabViewModel tab && _tabs.TryGetValue(tab, out (Control Root, IWebContentView View) entry))
        {
            entry.View.Zoom = tab.Zoom;
        }
    }

    private void ShowCurrentTab()
    {
        foreach ((TabViewModel tab, (Control root, IWebContentView _)) in _tabs)
        {
            root.IsVisible = tab == _vm.Tabs.Current;
        }

        if (_vm.Tabs.Current.IsUpdateMonitor)
        {
            _monitorTimer.Start();
        }
        else
        {
            _monitorTimer.Stop();
        }
    }

    /// <summary>The update monitor refreshes its body every second (liferea re-read feedlist_to_json each second).</summary>
    private void RefreshUpdateMonitor()
    {
        TabViewModel? monitor = _vm.Tabs.Tabs.FirstOrDefault(static tab => tab.IsUpdateMonitor);
        if (monitor is null || !_tabs.TryGetValue(monitor, out (Control Root, IWebContentView View) entry))
        {
            _monitorTimer.Stop();
            return;
        }

        string body = _vm.UpdateMonitorBody(CurrentPageOptions());
        entry.View.RunScript("document.body.innerHTML = " + System.Text.Json.JsonSerializer.Serialize(body) + ";");
    }

    /// <summary>A browser tab's location bar: back, forward, reload and the address (liferea's LifereaBrowser).</summary>
    private static Control BrowserChrome(TabViewModel tab, IWebContentView view)
    {
        Button back = new() { Classes = { "header" }, Content = new PathIcon { Data = IconGeometry("IconBack") } };
        Button forward = new() { Classes = { "header" }, Content = new PathIcon { Data = IconGeometry("IconForward") } };
        Button reload = new() { Classes = { "header" }, Content = new PathIcon { Data = IconGeometry("IconReload") } };
        ToolTip.SetTip(back, AppText.Get("Back"));
        ToolTip.SetTip(forward, AppText.Get("Forward"));
        ToolTip.SetTip(reload, AppText.Get("Reload"));
        TextBox address = new() { Text = tab.Url, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        back.Click += (_, _) => view.GoBack();
        forward.Click += (_, _) => view.GoForward();
        reload.Click += (_, _) => view.Reload();
        address.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Return or Key.Enter && !string.IsNullOrWhiteSpace(address.Text))
            {
                view.Navigate(address.Text.Trim());
                e.Handled = true;
            }
        };
        tab.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(TabViewModel.Url):
                    address.Text = tab.Url;
                    break;
                case nameof(TabViewModel.CanGoBack):
                    back.IsEnabled = tab.CanGoBack;
                    break;
                case nameof(TabViewModel.CanGoForward):
                    forward.IsEnabled = tab.CanGoForward;
                    break;
            }
        };
        back.IsEnabled = false;
        forward.IsEnabled = false;
        Grid bar = new() { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*"), Margin = new Thickness(4) };
        Grid.SetColumn(forward, 1);
        Grid.SetColumn(reload, 2);
        Grid.SetColumn(address, 3);
        bar.Children.AddRange(new Control[] { back, forward, reload, address });
        DockPanel root = new();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(view.Control);
        return root;
    }

    private static Avalonia.Media.Geometry? IconGeometry(string key) =>
        Application.Current?.TryFindResource(key, out object? geometry) == true ? geometry as Avalonia.Media.Geometry : null;

    private void OnTabHeaderPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: TabViewModel tab })
        {
            if (e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed)
            {
                _vm.Tabs.Close(tab);
            }
            else
            {
                _vm.Tabs.Current = tab;
            }
        }
    }

    private void OnTabClose(object? sender, RoutedEventArgs e)
    {
        // The clicked tab, not the last one (liferea UI bug 4).
        if (sender is Control { DataContext: TabViewModel tab })
        {
            _vm.Tabs.Close(tab);
            e.Handled = true;
        }
    }

    private async void OnFeedTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(FeedTree);
        FeedNodeViewModel? row = RowOf(e.Source);
        if (point.Properties.IsMiddleButtonPressed && row is not null)
        {
            // liferea: middle click marks the feed read without selecting it.
            e.Handled = true;
            await _vm.MarkAllReadAsync(row.Node).ConfigureAwait(true);
            return;
        }

        if (point.Properties.IsLeftButtonPressed && row is not null)
        {
            _dragStart = point.Position;
            _dragRow = row;
        }
    }

    private async void OnFeedTreePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStart is not Point start || _dragRow is not FeedNodeViewModel row)
        {
            return;
        }

        Point now = e.GetPosition(FeedTree);
        if (Math.Abs(now.X - start.X) < 6 && Math.Abs(now.Y - start.Y) < 6)
        {
            return;
        }

        _dragStart = null;
        DataTransfer data = new();
        data.Add(DataTransferItem.Create(DragFormat, row.Node.Id));
        await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Move).ConfigureAwait(true);
    }

    /// <summary>
    /// Where a dragged node would land (liferea's GtkTreeView zones): the top quarter of a row drops
    /// before it, the bottom quarter after it, the middle into a folder (before or after a feed, by
    /// the nearer half). Below every row there is no target: the end of the top level.
    /// </summary>
    private (Node Dragged, Node? Target, DropPosition Position, Control? Row)? DropOf(DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(DragFormat) is not string id || FindNode(id) is not Node dragged)
        {
            return null;
        }

        if (RowOf(e.Source) is not FeedNodeViewModel target)
        {
            return (dragged, null, DropPosition.After, null);
        }

        Control? header = RowControl(target);
        double height = header?.Bounds.Height ?? 0;
        double y = header is null ? 0 : e.GetPosition(header).Y;
        DropPosition position = height <= 0 ? DropPosition.After
            : y < height / 4 ? DropPosition.Before
            : y > height * 3 / 4 ? DropPosition.After
            : target.IsFolder ? DropPosition.Into
            : y < height / 2 ? DropPosition.Before : DropPosition.After;
        return (dragged, target.Node, position, header);
    }

    /// <summary>The shown row of a node, if it is realized.</summary>
    private Control? RowControl(FeedNodeViewModel row) =>
        FeedTree.GetVisualDescendants().OfType<Control>().FirstOrDefault(control => control.Name == "RowRoot" && control.DataContext == row);

    /// <summary>
    /// Draws where a drop would land: a line above or below the row, a frame around the folder it
    /// would go into, a line under the last row for the end of the top level; nothing when the
    /// drop is not allowed.
    /// </summary>
    private void ShowDropMarker(Control? row, DropPosition position, bool allowed)
    {
        Control? anchor = row ?? LastRow();
        if (!allowed || anchor is null || anchor.TranslatePoint(default, DropOverlay) is not Point origin)
        {
            DropMarker.IsVisible = false;
            return;
        }

        double left = row is null ? (FirstRow()?.TranslatePoint(default, DropOverlay)?.X ?? origin.X) : origin.X;
        double width = Math.Max(0, DropOverlay.Bounds.Width - left);
        bool into = row is not null && position == DropPosition.Into;
        DropMarker.Background = into ? Avalonia.Media.Brushes.Transparent : DropMarker.BorderBrush;
        DropMarker.BorderThickness = into ? new Thickness(2) : default;
        DropMarker.Width = into ? anchor.Bounds.Width : width;
        DropMarker.Height = into ? anchor.Bounds.Height : 2;
        Canvas.SetLeft(DropMarker, left);
        Canvas.SetTop(DropMarker, into ? origin.Y : position == DropPosition.Before && row is not null ? origin.Y - 1 : origin.Y + anchor.Bounds.Height - 1);
        DropMarker.IsVisible = true;
    }

    private IEnumerable<Control> ShownRows() =>
        FeedTree.GetVisualDescendants().OfType<Control>().Where(static control => control.Name == "RowRoot" && control.IsEffectivelyVisible);

    private Control? FirstRow() => ShownRows().MinBy(row => row.TranslatePoint(default, DropOverlay)?.Y ?? double.MaxValue);

    private Control? LastRow() => ShownRows().MaxBy(row => row.TranslatePoint(default, DropOverlay)?.Y ?? double.MinValue);

    private Node? FindNode(string id)
    {
        Stack<FeedNodeViewModel> rows = new(_vm.FeedList.Roots);
        while (rows.TryPop(out FeedNodeViewModel? row))
        {
            if (row.Node.Id == id)
            {
                return row.Node;
            }

            foreach (FeedNodeViewModel child in row.Children)
            {
                rows.Push(child);
            }
        }

        return null;
    }

    private void OnFeedTreeDragOver(object? sender, DragEventArgs e)
    {
        bool allowed = false;
        if (DropOf(e) is { } drop)
        {
            allowed = _vm.FeedList.CanDrop(drop.Dragged, drop.Target, drop.Position);
            ShowDropMarker(drop.Row, drop.Position, allowed);
        }
        else
        {
            DropMarker.IsVisible = false;
            if (DroppedAddress(e) is not null)
            {
                e.DragEffects = DragDropEffects.Copy; // a link from elsewhere: subscribe
                return;
            }
        }

        e.DragEffects = allowed ? DragDropEffects.Move : DragDropEffects.None;
    }

    /// <summary>A web address dropped from outside Crea (a link from a browser), or null.</summary>
    private static string? DroppedAddress(DragEventArgs e) =>
        e.DataTransfer.TryGetValue(DragFormat) is null ? MainViewModel.DroppedAddress(e.DataTransfer.TryGetText()) : null;

    private void OnFeedTreeDrop(object? sender, DragEventArgs e)
    {
        DropMarker.IsVisible = false;
        if (DropOf(e) is { } drop)
        {
            _vm.FeedList.Drop(drop.Dragged, drop.Target, drop.Position);
        }
        else if (DroppedAddress(e) is string address)
        {
            _ = _vm.SubscribeFromPageAsync(address);
        }
    }

    private void OnFeedTreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (RowOf(e.Source) is not FeedNodeViewModel row)
        {
            return;
        }

        Node node = row.Node;
        FeedListMenu menu = _vm.FeedList.MenuFor(node);
        List<object> entries = [];
        if (menu.Update)
        {
            entries.Add(Entry(menu.UpdateIsFolder ? "UpdateFolder" : "Update", async () => await _vm.UpdateNodeAsync(node).ConfigureAwait(true)));
        }

        if (menu.New)
        {
            List<object> news = [];
            if (menu.NewSubscription)
            {
                news.Add(Entry("NodeNewSubscription", () => _vm.ShowDialog(DialogKind.NewSubscription, node)));
            }

            if (menu.NewFolder)
            {
                news.Add(Entry("NodeNewFolder", () => _vm.ShowDialog(DialogKind.NewFolder, node)));
            }

            if (menu.NewLocal)
            {
                news.Add(Entry("NodeNewSearchFolder", () => _vm.ShowDialog(DialogKind.NewSearchFolder, node)));
                news.Add(Entry("NodeNewSource", () => _vm.ShowDialog(DialogKind.NewSource, node)));
                news.Add(Entry("NodeNewNewsBin", () => _vm.ShowDialog(DialogKind.NewNewsBin, node)));
            }

            entries.Add(new MenuItem { Header = AppText.Get("New"), ItemsSource = news });
        }

        if (menu.SortFeeds)
        {
            entries.Add(new Separator());
            entries.Add(Entry("SortFeeds", () => _vm.SortFeeds(node)));
        }

        entries.Add(new Separator());
        if (menu.MarkAllRead)
        {
            entries.Add(Entry("NodeMarkAllAsRead", async () => await _vm.MarkAllReadAsync(node).ConfigureAwait(true)));
        }

        if (menu.ExportItems)
        {
            entries.Add(Entry("ExportItems", () => _vm.ShowDialog(DialogKind.ExportItems, node)));
        }

        if (menu.Rebuild)
        {
            entries.Add(Entry("Rebuild", async () => await _vm.RebuildAsync(node).ConfigureAwait(true)));
        }

        entries.Add(new Separator());
        if (menu.Delete)
        {
            entries.Add(Entry("Delete", async () => await _vm.DeleteNodeAsync(node).ConfigureAwait(true)));
        }

        if (menu.Properties)
        {
            entries.Add(Entry("Properties", () => _vm.ShowDialog(DialogKind.Properties, node)));
        }

        if (menu.ConvertToLocal)
        {
            entries.Add(new Separator());
            entries.Add(Entry("ConvertToLocal", () => _vm.ConvertToLocal(node)));
        }

        new ContextMenu { ItemsSource = entries }.Open(FeedTree);
        e.Handled = true;
    }

    /// <summary>Headline skimming scrolls the Headlines page's item view.</summary>
    private sealed class HeadlinesAdapter(IWebContentView view) : IHeadlinesView
    {
        public Task<bool> ScrollPageAsync() => view.ScrollPageAsync();
    }
}
