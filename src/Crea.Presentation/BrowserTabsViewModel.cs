using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Crea.Presentation.Resources;

namespace Crea.Presentation;

/// <summary>Where a clicked link opens (liferea's link policy).</summary>
public enum LinkTarget
{
    /// <summary>In the view it was clicked in.</summary>
    Internal,

    /// <summary>In a new browser tab.</summary>
    NewTab,

    /// <summary>In the external browser.</summary>
    External,
}

/// <summary>
/// liferea's link policy (liferea_browser.c): a middle click opens a new tab; otherwise the link
/// opens in the view itself when <c>browse-inside-application</c> is set or the view is a browser
/// tab, else in the external browser. Links asking for a new window are handled the same way.
/// </summary>
public static class LinkPolicy
{
    /// <summary>Decides where a link opens.</summary>
    /// <param name="middleClick">Whether the middle button was used.</param>
    /// <param name="inTab">Whether the click happened in a browser tab (not the item view).</param>
    /// <param name="browseInsideApplication">The <c>browse-inside-application</c> setting.</param>
    /// <returns>The target.</returns>
    public static LinkTarget Decide(bool middleClick, bool inTab, bool browseInsideApplication) =>
        middleClick ? LinkTarget.NewTab : inTab || browseInsideApplication ? LinkTarget.Internal : LinkTarget.External;
}

/// <summary>A page of the content notebook: the Headlines page, a web page, or the update monitor.</summary>
public sealed partial class TabViewModel : ObservableObject
{
    internal TabViewModel(bool isHeadlines, string? url, string? title, bool isUpdateMonitor = false)
    {
        IsHeadlines = isHeadlines;
        IsUpdateMonitor = isUpdateMonitor;
        _url = url;
        _title = title ?? string.Empty;
    }

    /// <summary>Whether this is the Headlines page (never closed).</summary>
    public bool IsHeadlines { get; }

    /// <summary>Whether this is the update monitor.</summary>
    public bool IsUpdateMonitor { get; }

    /// <summary>The address shown (web tabs).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private string? _url;

    /// <summary>The page title.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private string _title;

    /// <summary>Whether the page can go back.</summary>
    [ObservableProperty]
    private bool _canGoBack;

    /// <summary>Whether the page can go forward.</summary>
    [ObservableProperty]
    private bool _canGoForward;

    /// <summary>Whether the page is loading.</summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Whether the location bar is hidden (the help tab; liferea's "hidden-urlbar").</summary>
    [ObservableProperty]
    private bool _isUrlBarHidden;

    /// <summary>The zoom factor (1 = 100%).</summary>
    [ObservableProperty]
    private double _zoom = 1.0;

    /// <summary>The tab label.</summary>
    public string Label => IsHeadlines ? PresentationText.Get("Headlines") : BrowserTabsViewModel.LabelFor(Title.Length > 0 ? Title : Url);
}

/// <summary>
/// The content notebook (liferea's browser_tabs.c): the Headlines page first, then web tabs. The tab
/// strip shows only with more than one page. Closing a tab closes that tab (liferea closed the last
/// one, UI bug 4). Model thread.
/// </summary>
public sealed partial class BrowserTabsViewModel : ObservableObject
{
    /// <summary>The visible width of a tab label in characters (liferea's label width).</summary>
    public const int LabelWidth = 17;

    /// <summary>Creates the notebook with its Headlines page.</summary>
    public BrowserTabsViewModel()
    {
        Headlines = new TabViewModel(isHeadlines: true, url: null, title: null);
        Tabs.Add(Headlines);
        _current = Headlines;
        Tabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ShowTabStrip));
    }

    /// <summary>The pages.</summary>
    public ObservableCollection<TabViewModel> Tabs { get; } = [];

    /// <summary>The Headlines page.</summary>
    public TabViewModel Headlines { get; }

    /// <summary>The page shown.</summary>
    [ObservableProperty]
    private TabViewModel _current;

    /// <summary>Whether the tab strip is shown.</summary>
    public bool ShowTabStrip => Tabs.Count > 1;

    /// <summary>A tab label (liferea's create_label_text): the title, else "Untitled", without http(s)://, at most <see cref="LabelWidth"/> characters.</summary>
    /// <param name="title">The title or address.</param>
    /// <returns>The label.</returns>
    public static string LabelFor(string? title)
    {
        string text = string.IsNullOrEmpty(title) ? PresentationText.Get("Untitled") : title;
        foreach (string prefix in (string[])["http://", "https://"])
        {
            if (text.StartsWith(prefix, StringComparison.Ordinal))
            {
                text = text[prefix.Length..];
            }
        }

        return text.Length > LabelWidth ? text[..(LabelWidth - 1)] + "…" : text;
    }

    /// <summary>Opens a web page in a new tab.</summary>
    /// <param name="url">The address.</param>
    /// <param name="title">The title until the page has its own.</param>
    /// <param name="activate">Whether to show it.</param>
    /// <returns>The tab.</returns>
    public TabViewModel Open(string url, string? title = null, bool activate = true)
    {
        ArgumentNullException.ThrowIfNull(url);
        TabViewModel tab = new(isHeadlines: false, url, title);
        Tabs.Add(tab);
        if (activate)
        {
            Current = tab;
        }

        return tab;
    }

    /// <summary>Shows the update monitor tab, opening it once.</summary>
    /// <returns>The tab.</returns>
    public TabViewModel OpenUpdateMonitor()
    {
        TabViewModel tab = Tabs.FirstOrDefault(static tab => tab.IsUpdateMonitor)
            ?? new TabViewModel(isHeadlines: false, url: null, title: PresentationText.Get("UpdateMonitor"), isUpdateMonitor: true);
        if (!Tabs.Contains(tab))
        {
            Tabs.Add(tab);
        }

        Current = tab;
        return tab;
    }

    /// <summary>Closes a tab (the Headlines page stays); the tab before it is shown next.</summary>
    /// <param name="tab">The tab.</param>
    /// <returns>Whether it closed.</returns>
    public bool Close(TabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        int index = Tabs.IndexOf(tab);
        if (tab.IsHeadlines || index < 0)
        {
            return false;
        }

        Tabs.RemoveAt(index);
        if (Current == tab)
        {
            Current = Tabs[Math.Max(0, index - 1)];
        }

        return true;
    }

    /// <summary>Closes the shown tab (Ctrl+W).</summary>
    /// <returns>Whether a tab closed.</returns>
    public bool CloseCurrent() => Close(Current);

    /// <summary>Shows the Headlines page (liferea's browser_tabs_show_headlines).</summary>
    public void ShowHeadlines() => Current = Headlines;
}
