using Crea.Storage.Settings;

namespace Crea.Services;

/// <summary>A site an item's link can be posted to (liferea's socialSite).</summary>
/// <param name="Name">The name shown in menus.</param>
/// <param name="Url">The address, with <c>{url}</c> where the link goes and optionally <c>{title}</c>.</param>
public sealed record BookmarkSite(string Name, string Url);

/// <summary>
/// Social bookmarking (liferea's social.c): the known sites, the one chosen in Preferences ("Post
/// Bookmarks to", <c>social-bm-site</c>), and the address that posts an item's link there ("Bookmark
/// at …" in the item menu). Plugins add their own sites. Model thread.
/// </summary>
public sealed class BookmarkSites
{
    private readonly List<BookmarkSite> _sites = [];
    private readonly CreaSettings _settings;
    private readonly Action _save;

    /// <summary>Creates the registry with liferea's sites.</summary>
    /// <param name="settings">The settings (<c>social-bm-site</c>).</param>
    /// <param name="save">Saves the settings after the choice changed.</param>
    public BookmarkSites(CreaSettings settings, Action save)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _save = save ?? throw new ArgumentNullException(nameof(save));
        foreach (BookmarkSite site in Defaults)
        {
            _sites.Add(site);
        }
    }

    /// <summary>Raised when the sites or the choice changed.</summary>
    public event EventHandler? Changed;

    /// <summary>liferea's built-in sites (social_init), in its order.</summary>
    public static IReadOnlyList<BookmarkSite> Defaults { get; } =
    [
        new("blogmarks", "https://blogmarks.net/my/new.php?mini=1&title={title}&url={url}"),
        new("digg", "https://digg.com/submit?phase=2&url={url}"),
        new("diigo", "https://www.diigo.com/post?url={url}&title={title}&desc="),
        new("Facebook", "https://www.facebook.com/share.php?u={url}"),
        new("Google Bookmarks", "https://www.google.com/bookmarks/mark?op=edit&output=&bkmk={url}&title={title}"),
        new("Instapaper", "https://www.instapaper.com/hello2?url={url}&title={title}"),
        new("Linkagogo", "http://www.linkagogo.com/go/AddNoPopup?title={title}&url={url}"),
        new("Linkroll", "https://www.linkroll.com/index.php?action=insertLink&url={url}&title={title}"),
        new("netvouz", "https://netvouz.com/action/submitBookmark?url={url}&title={title}"),
        new("Reddit", "https://www.reddit.com/submit?url={url}&title={title}"),
        new("Twitter", "https://twitter.com/intent/tweet?text={title}&url={url}"),
    ];

    /// <summary>The sites, in the order they were added.</summary>
    public IReadOnlyList<BookmarkSite> Sites => _sites;

    /// <summary>The chosen site: the one <c>social-bm-site</c> names, else the first (liferea's fallback).</summary>
    public BookmarkSite Selected => Find(_settings.SocialBookmarkSite) ?? _sites[0];

    /// <summary>
    /// Adds a site (liferea's social_register_bookmark_site). A site whose address has no
    /// <c>{url}</c> is ignored; one with a known name replaces it (liferea listed it twice).
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="url">The address with <c>{url}</c>.</param>
    /// <returns>Whether the site was added.</returns>
    public bool Register(string name, string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(url);
        if (!url.Contains("{url}", StringComparison.Ordinal))
        {
            return false;
        }

        int index = _sites.FindIndex(site => site.Name == name);
        if (index >= 0)
        {
            _sites[index] = new BookmarkSite(name, url);
        }
        else
        {
            _sites.Add(new BookmarkSite(name, url));
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Removes a site (liferea's social_unregister_bookmark_site); the last site stays.</summary>
    /// <param name="name">The name.</param>
    public void Unregister(string name)
    {
        if (_sites.Count > 1 && _sites.RemoveAll(site => site.Name == name) > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Chooses a site and saves the choice (liferea's social_set_bookmark_site). Unknown names change
    /// nothing; liferea's lookup also changed the chosen site as a side effect.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>Whether the site is known.</returns>
    public bool Select(string name)
    {
        if (Find(name) is null)
        {
            return false;
        }

        _settings.SocialBookmarkSite = name;
        _save();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// The address that posts a link to the chosen site (liferea's social_get_bookmark_url): the
    /// first <c>{url}</c> and <c>{title}</c> are replaced by the escaped link and title. liferea put
    /// them in as they were, so an <c>&amp;</c> in a title cut the address.
    /// </summary>
    /// <param name="link">The item's link.</param>
    /// <param name="title">The item's title.</param>
    /// <returns>The address.</returns>
    public string BookmarkUrl(string link, string title)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(title);
        string url = ReplaceFirst(Selected.Url, "{url}", Uri.EscapeDataString(link));
        return ReplaceFirst(url, "{title}", Uri.EscapeDataString(title));
    }

    private static string ReplaceFirst(string text, string placeholder, string value)
    {
        int index = text.IndexOf(placeholder, StringComparison.Ordinal);
        return index < 0 ? text : string.Concat(text.AsSpan(0, index), value, text.AsSpan(index + placeholder.Length));
    }

    private BookmarkSite? Find(string? name) => _sites.FirstOrDefault(site => site.Name == name);
}
