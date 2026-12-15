using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Presentation.Resources;
using Crea.Sdk;
using Crea.Services;
using Crea.Storage.Settings;

namespace Crea.Presentation.Dialogs;

/// <summary>One plugin in Preferences → Plugins: name, description, enable switch, configure button.</summary>
public sealed partial class PluginRowViewModel : ObservableObject
{
    private readonly Crea.Services.Plugins.PluginManager _plugins;

    internal PluginRowViewModel(Crea.Services.Plugins.PluginManager plugins, PluginInfo info, bool enabled)
    {
        _plugins = plugins;
        Info = info;
        _isEnabled = enabled;
    }

    /// <summary>The plugin.</summary>
    public PluginInfo Info { get; }

    /// <summary>Whether the plugin is enabled; switching loads or unloads it and saves the choice.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfigure))]
    private bool _isEnabled;

    /// <summary>
    /// Whether the configure button is enabled: the plugin is loaded and has settings. liferea set
    /// this once and never again when the switch changed (UI bug 13).
    /// </summary>
    public bool CanConfigure => _plugins.IsConfigurable(Info.Id);

    /// <summary>The plugin's settings view (an Avalonia control), or null.</summary>
    /// <returns>The view.</returns>
    public object? CreateConfigureView() => _plugins.CreateConfigureView(Info.Id);

    partial void OnIsEnabledChanged(bool value) => _plugins.SetEnabled(Info.Id, value);
}

/// <summary>
/// The preferences dialog (liferea's preferences_dialog.c): every choice applies and is saved at
/// once, and takes effect where it is used: the item list is reloaded when the folder settings
/// change, the window's layout follows the view mode, web views are recreated when JavaScript is
/// switched. liferea's "Intelligent Tracking Prevention" was a WebKit feature and is not offered.
/// </summary>
public sealed partial class PreferencesViewModel : ObservableObject
{
    private readonly CreaRuntime _runtime;
    private readonly MainViewModel _main;
    private readonly CreaSettings _settings;

    /// <summary>Loads the dialog from the settings.</summary>
    /// <param name="runtime">The runtime (settings, favicons, plugins, item list).</param>
    /// <param name="main">The window (view mode, web views).</param>
    public PreferencesViewModel(CreaRuntime runtime, MainViewModel main)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _main = main ?? throw new ArgumentNullException(nameof(main));
        _settings = runtime.Settings;
        (_intervalValue, _intervalUnit) = Intervals.Split(_settings.DefaultUpdateInterval);
        foreach (PluginInfo info in runtime.Plugins.Available.Where(static info => !info.Hidden))
        {
            Plugins.Add(new PluginRowViewModel(runtime.Plugins, info, _settings.ActivePlugins.Contains(info.Id, StringComparer.Ordinal)));
        }
    }

    /// <summary>The title.</summary>
    public static string Title => PresentationText.Get("PreferencesTitle");

    /// <summary>The interval units.</summary>
    public static IReadOnlyList<string> UnitNames => Intervals.UnitNames;

    /// <summary>The skim key choices (<c>browse-key-setting</c>).</summary>
    public static IReadOnlyList<string> SkimKeyNames => [PresentationText.Get("SkimSpace"), PresentationText.Get("SkimCtrlSpace"), PresentationText.Get("SkimAltSpace")];

    /// <summary>The view mode choices (<c>default-view-mode</c>).</summary>
    public static IReadOnlyList<string> ViewModeNames => [PresentationText.Get("NormalView"), PresentationText.Get("WideView"), PresentationText.Get("AutomaticView")];

    /// <summary>The browser choices (<c>browser-id</c>).</summary>
    public static IReadOnlyList<string> BrowserNames => [PresentationText.Get("DefaultBrowser"), PresentationText.Get("ManualBrowser")];

    /// <summary>"Post Bookmarks to": the bookmark sites' names.</summary>
    public IReadOnlyList<string> BookmarkSiteNames => [.. _runtime.BookmarkSites.Sites.Select(static site => site.Name)];

    /// <summary>"Post Bookmarks to": the chosen site (<c>social-bm-site</c>, liferea's social dropdown).</summary>
    public int BookmarkSite
    {
        get => _runtime.BookmarkSites.Sites.ToList().FindIndex(site => site.Name == _runtime.BookmarkSites.Selected.Name);
        set
        {
            if (value >= 0 && value < _runtime.BookmarkSites.Sites.Count)
            {
                _runtime.BookmarkSites.Select(_runtime.BookmarkSites.Sites[value].Name);
                OnPropertyChanged();
            }
        }
    }

    /// <summary>The plugins that are not hidden.</summary>
    public ObservableCollection<PluginRowViewModel> Plugins { get; } = [];

    /// <summary>"Default number of items per feed to save" (<c>maxitemcount</c>).</summary>
    public int MaxItemCount
    {
        get => _settings.MaxItemCount;
        set => Set(() => _settings.MaxItemCount = Math.Max(0, value));
    }

    /// <summary>"Update all subscriptions at startup." (<c>startup-feed-action</c> 0).</summary>
    public bool UpdateAllAtStartup
    {
        get => _settings.StartupFeedAction == 0;
        set => Set(() => _settings.StartupFeedAction = value ? 0 : 1);
    }

    /// <summary>The default refresh interval's value.</summary>
    [ObservableProperty]
    private int _intervalValue;

    /// <summary>The default refresh interval's unit.</summary>
    [ObservableProperty]
    private IntervalUnit _intervalUnit;

    /// <summary>"Show the items of all child feeds when a folder is selected." (<c>folder-display-children</c>).</summary>
    public bool FolderDisplayChildren
    {
        get => _settings.FolderDisplayChildren;
        set => SetFolderSetting(() => _settings.FolderDisplayChildren = value);
    }

    /// <summary>"Hide read items." in folders (<c>folder-display-hide-read</c>).</summary>
    public bool FolderDisplayHideRead
    {
        get => _settings.FolderDisplayHideRead;
        set => SetFolderSetting(() => _settings.FolderDisplayHideRead = value);
    }

    /// <summary>"Skim through articles with:" (<c>browse-key-setting</c>).</summary>
    public int SkimKey
    {
        get => _settings.BrowseKeySetting;
        set => Set(() => _settings.BrowseKeySetting = Math.Clamp(value, 0, 2));
    }

    /// <summary>"Default View Mode:" (<c>default-view-mode</c>), applied to the window at once.</summary>
    public int ViewMode
    {
        get => _settings.DefaultViewMode;
        set
        {
            _main.ViewMode = ViewModes.FromSetting(value);
            Set(() => { });
        }
    }

    /// <summary>"Defer removing read items from folders and search folders." (<c>defer-delete-mode</c>).</summary>
    public bool DeferDeleteMode
    {
        get => _settings.DeferDeleteMode;
        set => Set(() => _settings.DeferDeleteMode = value);
    }

    /// <summary>"Ask for confirmation when marking all items as read." (<c>confirm-mark-all-read</c>).</summary>
    public bool ConfirmMarkAllRead
    {
        get => _settings.ConfirmMarkAllRead;
        set => Set(() => _settings.ConfirmMarkAllRead = value);
    }

    /// <summary>"Open links in Crea's window." (<c>browse-inside-application</c>).</summary>
    public bool BrowseInsideApplication
    {
        get => _settings.BrowseInsideApplication;
        set => Set(() => _settings.BrowseInsideApplication = value);
    }

    /// <summary>"Remember the zoom level." (<c>remember-zoomlevel</c>): the next start shows pages at the last zoom, else at 100 %.</summary>
    public bool RememberZoomLevel
    {
        get => _settings.RememberZoomLevel;
        set => Set(() => _settings.RememberZoomLevel = value);
    }

    /// <summary>"Never run external Javascript." (<c>disable-javascript</c>); web views are recreated.</summary>
    public bool DisableJavaScript
    {
        get => _settings.DisableJavaScript;
        set
        {
            Set(() => _settings.DisableJavaScript = value);
            _main.NotifyJavaScriptChanged();
        }
    }

    /// <summary>"Browser:" 0 default, 1 manual (<c>browser-id</c>).</summary>
    public int Browser
    {
        get => _settings.BrowserId == "manual" ? 1 : 0;
        set
        {
            Set(() => _settings.BrowserId = value == 1 ? "manual" : "default");
            OnPropertyChanged(nameof(IsManualBrowser));
        }
    }

    /// <summary>Whether the manual command can be edited.</summary>
    public bool IsManualBrowser => Browser == 1;

    /// <summary>"Manual:" the browser command, %s for the address (<c>browser</c>).</summary>
    public string BrowserCommand
    {
        get => _settings.Browser;
        set => Set(() => _settings.Browser = value ?? string.Empty);
    }

    /// <summary>"Auto Detect" (true) or "No Proxy" (<c>proxy-detect-mode</c> 0 or 1; the deprecated manual mode counts as auto).</summary>
    public bool ProxyAutoDetect
    {
        get => _settings.ProxyDetectMode != 1;
        set => Set(() => _settings.ProxyDetectMode = value ? 0 : 1);
    }

    /// <summary>"Tell websites that I do not want to be tracked." (<c>do-not-track</c>).</summary>
    public bool DoNotTrack
    {
        get => _settings.DoNotTrack;
        set => Set(() => _settings.DoNotTrack = value);
    }

    /// <summary>"Tell websites not to sell or share my data." (<c>do-not-sell</c>).</summary>
    public bool DoNotSell
    {
        get => _settings.DoNotSell;
        set => Set(() => _settings.DoNotSell = value);
    }

    /// <summary>The text file "Save Link" appends links to (<c>save-link-file</c>), e.g. <c>~/Backups/youtube.txt</c>.</summary>
    public string SaveLinkFile
    {
        get => _settings.SaveLinkFile;
        set => Set(() => _settings.SaveLinkFile = value?.Trim() ?? string.Empty);
    }

    /// <summary>"Update all favicons now".</summary>
    public void UpdateAllFavicons() => _runtime.UpdateAllFavicons();

    partial void OnIntervalValueChanged(int value) => SaveInterval();

    partial void OnIntervalUnitChanged(IntervalUnit value) => SaveInterval();

    private void SaveInterval() => Set(() => _settings.DefaultUpdateInterval = Math.Max(0, Intervals.ToMinutes(IntervalValue, IntervalUnit)));

    private void Set(Action change)
    {
        change();
        _runtime.SaveSettings();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>liferea's on_folder_settings_changed: a shown folder is listed again.</summary>
    private void SetFolderSetting(Action change)
    {
        Set(change);
        if (_runtime.ItemList.DisplayedNode is Crea.Core.Model.Node node && FeedList.IsFolderLike(node) && node.SearchFolder is null)
        {
            _runtime.ItemList.Unload();
            _runtime.ItemList.Load(node);
        }
    }
}
