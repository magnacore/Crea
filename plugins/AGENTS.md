# plugins

## Purpose
Plugins built in this repository, each a project producing a plugin folder (`plugin.json` + assemblies) as described in `docs/plugins.md`.

## Ownership
- `Crea.Plugins.Sample/` — the sample for plugin authors (new items log, a Tools action, plugin settings); not shipped.
- `Bundled.targets` — the list of bundled plugins (project and id), imported by `Crea.App` and `Crea.App.Tests`; each is built and copied to `$(OutDir)plugins/<id>`. The references are `ReferenceOutputAssembly="false" Private="false"`: without `Private="false"` every plugin's `plugin.json` lands beside `crea` and publishing fails (NETSDK1152).
- The bundled plugins, ports of liferea's (ids as in liferea, so `active-plugins` carries over):
  - `Crea.Plugins.TrayIcon/` (`trayicon`) — notification area icon, close to tray.
  - `Crea.Plugins.Notifications/` (`libnotify`) — one "Feed Updates" notification.
  - `Crea.Plugins.Keyring/` (`gnome-keyring`) — subscription credentials in the desktop keyring, as JSON; on by default.
  - `Crea.Plugins.DownloadManager/` (`download-manager`, hidden, always loaded) — `DownloadQueue` (three at a time, safe names, never overwrites) and `DownloadsWindow`.
  - `Crea.Plugins.AddBookmarkSite/` (`add-bookmark-site`) — a user-defined "Bookmark at" site.
  - `Crea.Plugins.OpenWebsite/` (`open-website`) — Tools → Discover Feeds.
  - `Crea.Plugins.GetFocus/` (`getfocus`) — dims the feed list while the pointer is elsewhere.

## Local Contracts
- Reference `Crea.Sdk` and `Crea.Core` with `Private="false" ExcludeAssets="runtime"`: the host provides them and their packages (AngleSharp), so plugin folders never contain them; `build.sh publish` refuses a plugin folder holding any assembly Crea ships.
- Copy `plugin.json` to the output; the output folder is the plugin folder.
- Use only the `Crea.Sdk` contracts, never `Crea.Services` or other host projects.
- Plugins with controls reference Avalonia with `PrivateAssets="all" ExcludeAssets="runtime"`: the host's Avalonia is shared, plugin folders never contain it (`build.sh publish` refuses it).
- Visible text goes in the plugin's `Resources/<Name>Strings.resx` with a `<Name>Text` helper (liferea's wording where liferea had the string); `./build.sh translations` generates the languages, and `Bundled.targets` copies each plugin's language folders.
- `plugin.json` attributions follow liferea's `.plugin` files; every bundled plugin grants `InternalsVisibleTo` `Crea.Plugins.Tests` for test hooks only.
- A new bundled plugin needs an entry in `Bundled.targets` and in `Crea.slnx`; `build.sh publish` picks up every `Crea.Plugins.*` folder except the sample.

## Work Guidance
- Follow `docs/plugins.md`; a plugin that needs the main window implements `IShellPlugin`.

## Verification
- `dotnet test --project tests/Crea.Services.Tests` loads the sample through the real plugin engine.
- `dotnet test --project tests/Crea.Plugins.Tests` tests each bundled plugin; `dotnet test --project tests/Crea.App.Tests` loads them as shipped.

## Child DOX Index
None.
