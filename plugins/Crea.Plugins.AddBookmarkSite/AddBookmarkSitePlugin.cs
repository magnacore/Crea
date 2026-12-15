using Avalonia.Controls;
using Avalonia.Layout;
using Crea.Sdk;

namespace Crea.Plugins.AddBookmarkSite;

/// <summary>
/// liferea's add-bookmark-site plugin: one bookmarking site of the user's choice (a name and an
/// address with <c>{url}</c> and optionally <c>{title}</c>), added to "Post Bookmarks to" and chosen.
/// The settings view sets it; liferea kept it in its own ini file, Crea in the plugin's settings.
/// </summary>
public sealed class AddBookmarkSitePlugin : IConfigurablePlugin
{
    /// <summary>The setting holding the site's name.</summary>
    public const string NameKey = "name";

    /// <summary>The setting holding the site's address.</summary>
    public const string UrlKey = "url";

    private IPluginContext? _context;

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        Register();
    }

    /// <inheritdoc />
    public void Deactivate()
    {
        // liferea left the site registered until the next start; Crea removes it with the plugin.
        if (_context?.Settings.Get(NameKey) is { Length: > 0 } name)
        {
            _context.BookmarkSites.Unregister(name);
        }

        _context = null;
    }

    /// <summary>Saves a site and adds it (liferea's save_config and register).</summary>
    /// <param name="name">The name.</param>
    /// <param name="url">The address with <c>{url}</c>.</param>
    /// <returns>False when the site cannot be used (no name, or no <c>{url}</c> in the address).</returns>
    public bool Save(string name, string url)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(url);
        if (_context is null || name.Trim().Length == 0 || !url.Contains("{url}", StringComparison.Ordinal))
        {
            return false;
        }

        if (_context.Settings.Get(NameKey) is { Length: > 0 } old && old != name.Trim())
        {
            _context.BookmarkSites.Unregister(old);
        }

        _context.Settings.Set(NameKey, name.Trim());
        _context.Settings.Set(UrlKey, url.Trim());
        return Register();
    }

    /// <inheritdoc />
    public object CreateConfigureView()
    {
        TextBox name = new() { Text = _context?.Settings.Get(NameKey) ?? string.Empty, Watermark = "Name" };
        TextBox url = new() { Text = _context?.Settings.Get(UrlKey) ?? string.Empty, Watermark = "https://example.com/add?url={url}&title={title}" };
        TextBlock status = new();
        Button save = new() { Content = "_Save", HorizontalAlignment = HorizontalAlignment.Right };
        save.Click += (_, _) => status.Text = Save(name.Text ?? string.Empty, url.Text ?? string.Empty)
            ? "Saved."
            : "Enter a name and an address containing {url}.";
        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = "Name of the bookmark service:" },
                name,
                new TextBlock { Text = "Address ({url} is replaced by the link, {title} by the item title):" },
                url,
                save,
                status,
            },
        };
    }

    private bool Register()
    {
        if (_context is null || _context.Settings.Get(NameKey) is not { Length: > 0 } name || _context.Settings.Get(UrlKey) is not { Length: > 0 } url)
        {
            return false;
        }

        return _context.BookmarkSites.Register(name, url) && _context.BookmarkSites.Select(name);
    }
}
