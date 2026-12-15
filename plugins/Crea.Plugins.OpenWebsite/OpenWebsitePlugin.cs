using Crea.Sdk;
using Crea.Plugins.OpenWebsite.Resources;

namespace Crea.Plugins.OpenWebsite;

/// <summary>liferea's open-website plugin: Tools → "Discover Feeds" opens the feed finder in a new tab.</summary>
public sealed class OpenWebsitePlugin : IShellPlugin
{
    /// <summary>The website (liferea's).</summary>
    public const string WebsiteUrl = "https://lwindolf.github.io/rss-finder/";

    /// <summary>The menu entry and tab title (liferea's).</summary>
    public static string WebsiteTitle => OpenWebsiteText.Get("DiscoverFeeds");

    /// <inheritdoc />
    public void Activate(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Actions.AddToolsMenuItem(new PluginAction("OpenWebsite", WebsiteTitle, () => context.Shell?.OpenTab(WebsiteUrl, WebsiteTitle)));
    }

    /// <inheritdoc />
    public void Deactivate()
    {
        // The context removes the menu entry.
    }
}
