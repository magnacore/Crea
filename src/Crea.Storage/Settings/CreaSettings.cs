using System.Text.Json;
using System.Text.Json.Serialization;

namespace Crea.Storage.Settings;

/// <summary>
/// Crea's preferences: every key of liferea's GSettings schemas (net.sf.liferea, .plugins and
/// .plugins.trayicon) with liferea's name and default. Stored as JSON because GSettings exists only
/// on Linux. Keys Crea does not know (e.g. written by plugins) are kept when saving.
/// </summary>
public sealed class CreaSettings
{
    /// <summary>The settings migration level (liferea's "schema-version").</summary>
    [JsonPropertyName("schema-version")] public int SchemaVersion { get; set; }

    /// <summary>Open links inside Crea instead of the external browser.</summary>
    [JsonPropertyName("browse-inside-application")] public bool BrowseInsideApplication { get; set; }

    /// <summary>The key that scrolls the item and jumps to the next unread one: 0 Space, 1 Ctrl+Space, 2 Alt+Space.</summary>
    [JsonPropertyName("browse-key-setting")] public int BrowseKeySetting { get; set; } = 1;

    /// <summary>The manual browser command; %s is the URL.</summary>
    [JsonPropertyName("browser")] public string Browser { get; set; } = "firefox %s";

    /// <summary>"default" for the system browser, "manual" for <see cref="Browser"/>.</summary>
    [JsonPropertyName("browser-id")] public string BrowserId { get; set; } = "default";

    /// <summary>Ask before marking a whole feed or folder read.</summary>
    [JsonPropertyName("confirm-mark-all-read")] public bool ConfirmMarkAllRead { get; set; } = true;

    /// <summary>Item list layout: 0 normal, 1 wide, 2 automatic.</summary>
    [JsonPropertyName("default-view-mode")] public int DefaultViewMode { get; set; } = 2;

    /// <summary>Keep read items visible until another item is selected.</summary>
    [JsonPropertyName("defer-delete-mode")] public bool DeferDeleteMode { get; set; }

    /// <summary>The global update interval in minutes; 0 for none.</summary>
    [JsonPropertyName("default-update-interval")] public int DefaultUpdateInterval { get; set; }

    /// <summary>Never run JavaScript from feeds and web pages.</summary>
    [JsonPropertyName("disable-javascript")] public bool DisableJavaScript { get; set; } = true;

    /// <summary>Unused by liferea; kept for compatibility.</summary>
    [JsonPropertyName("disable-toolbar")] public bool DisableToolbar { get; set; }

    /// <summary>Saved width of the feed list pane.</summary>
    [JsonPropertyName("last-hpane-pos")] public int LastHPanePosition { get; set; }

    /// <summary>Saved height of the item list pane (normal view).</summary>
    [JsonPropertyName("last-vpane-pos")] public int LastVPanePosition { get; set; }

    /// <summary>Saved window height.</summary>
    [JsonPropertyName("last-window-height")] public int LastWindowHeight { get; set; }

    /// <summary>Saved maximized state.</summary>
    [JsonPropertyName("last-window-maximized")] public bool LastWindowMaximized { get; set; }

    /// <summary>Saved fullscreen state (unused by liferea).</summary>
    [JsonPropertyName("last-window-fullscreen")] public bool LastWindowFullscreen { get; set; }

    /// <summary>Saved window width.</summary>
    [JsonPropertyName("last-window-width")] public int LastWindowWidth { get; set; }

    /// <summary>Saved window position (unused by liferea).</summary>
    [JsonPropertyName("last-window-x")] public int LastWindowX { get; set; }

    /// <summary>Saved window position (unused by liferea).</summary>
    [JsonPropertyName("last-window-y")] public int LastWindowY { get; set; }

    /// <summary>Saved content zoom in percent.</summary>
    [JsonPropertyName("last-zoomlevel")] public int LastZoomLevel { get; set; } = 100;

    /// <summary>Whether a start shows pages at <see cref="LastZoomLevel"/> (as liferea always did) or at 100 % (Crea's own key, user request).</summary>
    [JsonPropertyName("remember-zoomlevel")] public bool RememberZoomLevel { get; set; } = true;

    /// <summary>The text file "Save Link" appends links to (Crea's own key); empty when none is chosen.</summary>
    [JsonPropertyName("save-link-file")] public string SaveLinkFile { get; set; } = string.Empty;

    /// <summary>The node selected when Crea last closed.</summary>
    [JsonPropertyName("last-node-selected")] public string LastNodeSelected { get; set; } = string.Empty;

    /// <summary>Default number of items kept per feed.</summary>
    [JsonPropertyName("maxitemcount")] public int MaxItemCount { get; set; } = 100;

    /// <summary>0 updates all subscriptions at startup.</summary>
    [JsonPropertyName("startup-feed-action")] public int StartupFeedAction { get; set; }

    /// <summary>Deprecated; migrated into <see cref="FolderDisplayChildren"/>.</summary>
    [JsonPropertyName("folder-display-mode")] public int FolderDisplayMode { get; set; } = 1;

    /// <summary>Show the items of all child feeds when a folder is selected.</summary>
    [JsonPropertyName("folder-display-children")] public bool FolderDisplayChildren { get; set; } = true;

    /// <summary>Hide read items in folders.</summary>
    [JsonPropertyName("folder-display-hide-read")] public bool FolderDisplayHideRead { get; set; } = true;

    /// <summary>Unused by liferea; kept for compatibility.</summary>
    [JsonPropertyName("reduced-feedlist")] public bool ReducedFeedList { get; set; }

    /// <summary>Proxy: 0 automatic, 1 none, 2 manual (treated as automatic).</summary>
    [JsonPropertyName("proxy-detect-mode")] public int ProxyDetectMode { get; set; }

    /// <summary>Manual proxy host (unsupported by liferea).</summary>
    [JsonPropertyName("proxy-host")] public string ProxyHost { get; set; } = string.Empty;

    /// <summary>Manual proxy port (unsupported by liferea).</summary>
    [JsonPropertyName("proxy-port")] public int ProxyPort { get; set; } = 8080;

    /// <summary>Manual proxy authentication (unsupported by liferea).</summary>
    [JsonPropertyName("proxy-use-authentication")] public bool ProxyUseAuthentication { get; set; }

    /// <summary>Manual proxy user (unsupported by liferea).</summary>
    [JsonPropertyName("proxy-authentication-user")] public string ProxyAuthenticationUser { get; set; } = string.Empty;

    /// <summary>Manual proxy password (unsupported by liferea).</summary>
    [JsonPropertyName("proxy-authentication-password")] public string ProxyAuthenticationPassword { get; set; } = string.Empty;

    /// <summary>The bookmark site for "Bookmark at...".</summary>
    [JsonPropertyName("social-bm-site")] public string SocialBookmarkSite { get; set; } = string.Empty;

    /// <summary>Saved width of the item list pane (wide view).</summary>
    [JsonPropertyName("last-wpane-pos")] public int LastWPanePosition { get; set; }

    /// <summary>Intelligent tracking prevention in the web view.</summary>
    [JsonPropertyName("enable-itp")] public bool EnableItp { get; set; } = true;

    /// <summary>Unused by liferea; kept for compatibility.</summary>
    [JsonPropertyName("enable-reader-mode")] public bool EnableReaderMode { get; set; } = true;

    /// <summary>Unused by liferea; kept for compatibility.</summary>
    [JsonPropertyName("browser-font")] public string BrowserFont { get; set; } = string.Empty;

    /// <summary>Send "Do Not Track".</summary>
    [JsonPropertyName("do-not-track")] public bool DoNotTrack { get; set; }

    /// <summary>Send "Do Not Sell" (Sec-GPC).</summary>
    [JsonPropertyName("do-not-sell")] public bool DoNotSell { get; set; }

    /// <summary>Unused by liferea; kept for compatibility.</summary>
    [JsonPropertyName("list-view-column-order")] public string[] ListViewColumnOrder { get; set; } = ["state", "favicon", "headline", "enclosure", "date"];

    /// <summary>Treat intranet-only connectivity as online.</summary>
    [JsonPropertyName("intranet-connectivity")] public bool IntranetConnectivity { get; set; }

    /// <summary>How many subscriptions are downloaded at once.</summary>
    [JsonPropertyName("max-update-threads")] public int MaxUpdateThreads { get; set; } = 3;

    /// <summary>
    /// Enabled plugin ids (net.sf.liferea.plugins): liferea's default, the keyring plugin. The
    /// download manager is built in and always loaded, so it is not listed.
    /// </summary>
    [JsonPropertyName("active-plugins")] public string[] ActivePlugins { get; set; } = ["gnome-keyring"];

    /// <summary>Closing the window hides it in the tray (net.sf.liferea.plugins.trayicon).</summary>
    [JsonPropertyName("close-to-tray")] public bool CloseToTray { get; set; } = true;

    /// <summary>Keys Crea does not know, kept as they were.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>Source-generated JSON metadata for <see cref="CreaSettings"/> (no reflection).</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(CreaSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
