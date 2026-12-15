# Writing Crea plugins

Crea plugins are .NET assemblies written in C# against the `Crea.Sdk` contracts. They replace
liferea's Python and JavaScript plugins (libpeas). A working example is
[`plugins/Crea.Plugins.Sample`](../plugins/Crea.Plugins.Sample).

## A plugin folder

Every plugin lives in its own folder:

```
new-items-log/
  plugin.json
  Crea.Plugins.Sample.dll
  Crea.Plugins.Sample.deps.json
  (the plugin's own dependencies)
```

Crea looks for plugin folders in two places, in this order; when two plugins have the same id, the
first one found wins:

1. `plugins/` next to the Crea executable (plugins shipped with Crea);
2. `plugins/` in Crea's data folder: `~/.local/share/crea/plugins` on Linux (or
   `$XDG_DATA_HOME/crea/plugins`), `%LOCALAPPDATA%\Crea\plugins` on Windows,
   `~/Library/Application Support/Crea/plugins` on macOS.

## `plugin.json`

```json
{
  "id": "sample-new-items-log",
  "assembly": "Crea.Plugins.Sample.dll",
  "name": "New Items Log",
  "description": "Writes how many new items arrived to a log file.",
  "localized": { "de": { "name": "Protokoll neuer Artikel", "description": "..." } },
  "authors": [ "Jane Doe" ],
  "copyright": "...",
  "website": "https://...",
  "help": "https://...",
  "icon": "...",
  "hidden": false
}
```

- `id` (required): letters, digits, `.`, `-` and `_`. It is what `active-plugins` stores.
- `assembly` (required): the plugin's main assembly, a file in the plugin folder.
- `localized`: names and descriptions by culture (`de-DE`) or language (`de`).
- `hidden`: leave the plugin out of Preferences → Plugins.

## The project

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <!-- Crea provides these at run time: reference them, never ship them. -->
    <ProjectReference Include="path/to/Crea.Sdk.csproj" Private="false" ExcludeAssets="runtime" />
    <ProjectReference Include="path/to/Crea.Core.csproj" Private="false" ExcludeAssets="runtime" />
  </ItemGroup>
  <ItemGroup>
    <None Include="plugin.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

A plugin with Avalonia controls (a settings view, a window) references Avalonia without copying it:

```xml
<PackageReference Include="Avalonia" PrivateAssets="all" ExcludeAssets="runtime" />
```

The build output folder is the plugin folder. Each plugin is loaded into its own collectible load
context. Assemblies Crea already uses (`Crea.Sdk`, `Crea.Core`, Avalonia, the .NET libraries) are
always taken from Crea, even when a plugin ships a copy. The plugin's other dependencies are loaded
from its folder through its `.deps.json`.

## Extension points

Crea creates one instance of every public, non-abstract type in the assembly that implements
`IPlugin` and has a public parameterless constructor. Implement one or more of these interfaces:

| Interface | liferea | Activated | Purpose |
|---|---|---|---|
| `IPlugin` | `LifereaActivatable` | after the feed list is loaded | anything |
| `IAuthPlugin` | `LifereaAuthActivatable` | after the feed list is loaded, before the first download | store and return subscription credentials (`QueryAsync`, `StoreAsync`) |
| `IDownloadPlugin` | `LifereaDownloadActivatable` | once the main window exists | download enclosures and links (`Download`, `Show`) |
| `IShellPlugin` | `LifereaShellActivatable` | once the main window exists | anything that needs the window |
| `IConfigurablePlugin` | `create_configure_widget` | — | adds a settings view (an Avalonia `Control`) to Preferences → Plugins |

`Activate(IPluginContext context)` gives the plugin its view of Crea:

- `FeedList`: nodes, selection, counts; events `NewItems`, `NodeUpdated`, `NodeAdded`,
  `NodeRemoved`, `NodeSelected`; `Subscribe`, `Update`, `MarkAllRead`.
- `ItemList`: the displayed node and selected item; events `ItemSelected`, `ItemUpdated`;
  `Load`, `SetRead`, `SetFlag`.
- `Actions.AddToolsMenuItem`: an entry in the Tools menu.
- `Settings`: the plugin's own string settings, saved at once (`<config>/plugins/<id>.json`).
- `DataDirectory`: a folder for the plugin's files.
- `FeedList.SubscriptionUpdated`: a subscription's update brought new items or failed (liferea's
  `node-updated` signal, which the notification plugin listens to).
- `Shell`: the main window, null until it exists. `Closing` can be cancelled to keep Crea running;
  `Present`, `Hide`, `Quit`; `CreateTrayIcon` (null without a notification area) gives an icon with
  menu items and check items; `OpenTab` opens an address in a browser tab, `OpenExternally` in the
  desktop's application; `FeedListView` is the feed list's Avalonia control.
- `BookmarkSites`: the sites of "Bookmark at" (Preferences → Headlines): `Register`, `Unregister`,
  `Select`.
- `Notifications`: desktop notifications (`ShowAsync` returns an id to replace later, `Closed`);
  null where the desktop has none.
- `Secrets`: the desktop keyring (`LookupAsync`, `StoreAsync`, `DeleteAsync` by key); each
  plugin's keys are its own. Null where there is none.
- `DownloadsDirectory`: the user's downloads folder.
- `InvokeOnModelThreadAsync`: get back to Crea's model thread from background work.

## Rules

- **Threading.** Events arrive on the model (UI) thread. Do slow work in the background, and touch
  nodes and items only on the model thread (`InvokeOnModelThreadAsync`).
- **Cleanup.** Subscribe to events and register actions through the context: Crea removes them on
  deactivation. Release anything else in `Deactivate`, and keep no static references to Crea's
  objects. A disabled plugin is unloaded once nothing holds its code.
- **Failures.** An exception in `Activate` disables the plugin for the session. Exceptions in event
  handlers and actions are reported and do not reach Crea.
- **Trust.** A plugin runs with the user's rights, like any program the user installs. Install only
  plugins you trust.

## Enabling

Preferences → Plugins lists every plugin that is not hidden. The enabled ids are kept in the
`active-plugins` setting in `settings.json` (`["gnome-keyring"]` by default, as in liferea). The
`download-manager` plugin is always loaded when it is present. `-p/--disable-plugins` starts
without any plugin.

## Bundled plugins

Crea ships liferea's plugins, ported to C# in `plugins/` and published to `plugins/<id>/` beside
the executable:

| Id | Name | What it does |
|---|---|---|
| `add-bookmark-site` | Add Bookmark Site | one bookmarking site of the user's choice in "Bookmark at" |
| `download-manager` | Download Manager | enclosures and "Save Link As", three at a time; Tools → Downloads (always loaded, hidden) |
| `getfocus` | Get focus! | dims the feed list while the pointer is elsewhere |
| `gnome-keyring` | Libsecret Support | subscription credentials in the desktop keyring (on by default) |
| `libnotify` | Popup Notifications | one "Feed Updates" notification listing the updated feeds |
| `open-website` | Open Website | Tools → Discover Feeds opens a feed finder in a tab |
| `trayicon` | Tray Icon | notification area icon: Show / Hide, Minimize to tray on close, Quit |

liferea's Python console has no C# counterpart (see `divergences.md`).

## Testing

`tests/Crea.TestPlugin` and `tests/Crea.Services.Tests/PluginManagerTests.cs` show how to load a
plugin through the real engine in a test: build it, copy its output folder into a search folder,
and start a `PluginManager` over that folder.
`tests/Crea.Plugins.Tests` tests the bundled plugins against a recorded `IPluginContext`, and
`tests/Crea.App.Tests/BundledPluginLoadingTests.cs` loads them as shipped.
