# Crea TODO

Resumable work list. One system per phase, each on a GitFlow `feature/<system>` branch off `develop`, test-first. Tick items as they merge to `develop`. References: [core inventory](docs/liferea/core-inventory.md), [UI inventory](docs/liferea/ui-inventory.md), [divergences from liferea](docs/divergences.md).

## Phase 0 — Bootstrap
- [x] Git repo, `main` + `develop`, remote `origin`
- [x] `.editorconfig` (no `var`, file-scoped namespaces, braces), `Directory.Build.props`, `Directory.Packages.props`, `global.json`, `Crea.slnx`
- [x] Liferea inventories in `docs/liferea/`
- [x] Spike: Avalonia + CefGlue.Next renders HTML on linux-x64 (result: Avalonia 11.3 required; see AGENT.md)
- [x] `build.sh build|test|publish` (`release` refuses until phase 14)
- [x] AGENT.md stack, platform rules and Child DOX Index; child `AGENTS.md` files
- [x] `./build.sh publish`: self-contained ReadyToRun, separate intermediates, staged, licence included, refuses unless `crea --version` reports `Crea <Version>` (no launcher install: the user installs builds)
- [x] `crea -v` / `--version` prints `Crea <Version>` (liferea prints `Liferea <version>`)

## Phase 1 — Core model and utilities (`Crea.Core`)
- [x] Node tree (Composite) with unique ids (`NodeRegistry`), parent/children, cycle guard, title rules, sort column/reversed, base URL
- [x] Node provider strategy: feed, folder, root, search folder, news bin, node source (ids and capabilities; behaviour joins in later phases)
- [x] Item, Enclosure (JSON plus legacy `enc:` and bare URL forms), Metadata registry with key types and sanitizing
- [x] Subscription (source normalisation, original source, homepage), UpdateOptions, UpdateState, interval and cache-limit values
- [x] Date parsing and formatting (RFC 822, ISO 8601, relative item-list dates) — `parse_date` cases ported
- [x] URI helpers (escape, sanitize, RFC 3986 resolution) — `parse_uri` cases ported
- [x] XML/XHTML safety: strict parse (no resolver, capped expansion, HTML entities), lenient HTML parse, extract, well-formed check, strip DHTML, unhtmlize/unxmlize — `parse_xml` cases ported
- [x] Mutation controls for every rule (`tools/mutate.sh`)
- Deferred to the phase that writes them (check a writer exists when adding): `Node` item/unread counts (6); `Item` hidden flag (6) and remote read/flag states (11); `Subscription` parse validity and fetch errors (5).

## Phase 2 — Feed parsing (`Crea.Parsing`)
- [x] Pure parser pipeline: XML formats, text formats, auto-discovery (≤5), HTML formats; `FeedParseResult` instead of side effects
- [x] RSS 0.9x/1.0/1.1/2.0, Atom 1.0
- [x] Namespaces: dc, content, slash, syn, admin, cc, wfw, itunes (RSS only), trackback, georss, source, media (both MRSS URIs)
- [x] YouTube: `media:group` thumbnail + description captured (synthetic channel feed test)
- [x] HTML5 and ld+json feeds, gopher menus
- [x] Feed and blogroll auto-discovery — `parse_html`, `parse_rss`, `parse_atom`, enclosure-discovery cases ported
- [x] Mutation controls for every rule (26)
- Wired in phase 5 by `SubscriptionUpdater` and in phase 6 by `ItemMerging`: title, metadata, ttl/syn, `DiscoveredFeedUrl`, `AutoDiscoveryTries`, `ForceHtml5Extract`, `Error`, `Items`, `IsValidXml`. `FeedTime` only dates items without a date during parsing.
- Later phases: liferea's expected item/node JSON for these test cases (phase 8); comment feeds and HTML5 enrichment (phase 6).

## Phase 3 — OPML (`Crea.Opml`)
- [x] Import (trusted and untrusted rules, `|command` neutralising, type inference, search folders with rules, news bins, node sources)
- [x] Export (exchange file and internal feed list, libxml2-identical output, write-then-rename, file permissions)
- [x] Byte-identical round trips of synthetic fixtures (YouTube-shaped export and a full trusted feed list)
- [x] Opt-in test against the user's real OPML (`CREA_REAL_OPML`): round-trips byte for byte; the file stays out of the repo
- [x] Mutation controls (18)
- Done in phase 6 (`FeedListLoader`, `FeedList`): trusted load, backup, bundled default list, debounced save, new subscriptions updated right away. "Import Feed List" and "Export Feed List" are `FeedList.ImportFeedList`/`ExportFeedList` (`CreaRuntime.ImportFeedList` updates the new subscriptions).
- Done in phase 11: each source's subtree in `feedlist_<id>.opml`.

## Phase 4 — Persistence (`Crea.Storage`, `Crea.Platform`)
- [x] SQLite schema v11 identical to liferea (tables, indexes, triggers), version checks, vacuum, startup cleanup
- [x] Item, metadata, node, subscription, update-state, search-folder repositories; one connection under a lock
- [x] Settings store with every liferea key and default, migration, atomic private saves, corrupt files moved aside
- [x] Per-OS data/config/cache folders (`AppDirectories`)
- [x] Mutation controls (23)
- Done in phase 6 (`CreaRuntime`, `FeedListLoader`, `FeedList`, `SearchFolders`).
- Done in phase 13: `active-plugins` defaults to `["gnome-keyring"]`.

## Phase 5 — Update pipeline (`Crea.Net`)
- [x] Request/result model; async `UpdateQueue` (liferea's flow jobs become `Task<UpdateResult>`): two priority lanes of `max-update-threads` workers on `System.Threading.Channels`, cancel by owner, "Updating (n / m)" progress with the 30 s hang reset
- [x] HTTP: conditional GET, `A-IM: feed`, Cache-Control/Age, 429 back-off per host, manual redirects (permanent chain, 303, credentials and cookies kept on the host), Basic auth, proxy/no-proxy, session cookie file, UA and `CREA_UA*` overrides, DNT and Sec-GPC, size cap
- [x] Local file, `|command` and gopher sources; XSLT and command filters; timeouts (`Crea.Platform.ShellCommand`); `FeedText` byte decoding
- [x] Update policy (`UpdatePolicy`): can-be-updated, effective interval, cache age, minimum interval — liferea's `subscription` cases ported
- [x] `SubscriptionUpdater`: request from subscription state, background parse, apply on the model thread (redirects, 304, errors, 401, 410, parse result, server state, discovered feeds), monthly favicon
- [x] Favicons (`FaviconCandidates`, `FaviconUpdater`, `FaviconStore` via SkiaSharp) and blogroll download — liferea's `favicon` cases ported
- [x] Network online/offline monitor (`NetworkMonitor`)
- [x] Mutation controls (102)
- Done in phase 6 (`CreaRuntime`, `FeedUpdates`, `ItemMerging`).
- Done in phase 11: node-source login gating and the retry-login path, through `ISubscriptionPolicy` in `SubscriptionUpdater`.
- Done in phase 12: D-Bus `SetOnline`; network state follows the system through `NetworkMonitor` on every OS (the intranet/global distinction is a recorded divergence; `intranet-connectivity` is kept only as a setting).

## Phase 6 — Feed list and item state (`Crea.Core`, `Crea.Services`)
- [x] Feed list service (`FeedList`): tree, selection, add/remove/move, events, debounced save (5 s), batched recount (500 ms, deepest first), new item count, find by URL/title, next unread feed
- [x] Startup (`FeedListLoader`, `CreaRuntime`): trusted feed list or the bundled default list by language, backup, stored subscription state, stale node cleanup, composition of every service, settings applied
- [x] Updates (`FeedUpdates`): new subscriptions, `startup-feed-action`, 10 s automatic pass while online, subtree updates, subscribe
- [x] Merge (`ItemMerger` in Core, `ItemMerging`): liferea's algorithm, cache limits, duplicates arrive read, background database work, HTML5 enrichment and enclosure download requests
- [x] Item state (`ItemState`): read/flag/delete, same-guid propagation, mark all read, search folder membership on every change
- [x] Rules and search folders (`SearchRules` in Core, `SearchFolders`): liferea's `rule` cases ported, batched rebuild
- [x] Item list (`ItemList`) and history (`ItemHistory`): display rules, duplicate suppression, deferred hiding and removal
- [x] News bins, comment feeds and article enrichment (`NewsBins`, `ItemEnrichment`)
- [x] "Import Feed List" (untrusted, into a new folder titled by the file or "Imported feed list", subscriptions updated at once) and "Export Feed List" (untrusted)
- [x] Mutation controls (112)
- Done in phase 11: item state through the node source (remote sync), `MergeOptions.AllowStateChanges`, per-source subtrees.
- Done in phase 13: the download manager plugin consumes `ItemMerging.EnclosureDownloadWanted`.

## Phase 7 — Plugin host and SDK (`Crea.Sdk`, `Crea.Services/Plugins`)
- [x] Contracts (`Crea.Sdk`): `IPlugin`, `IAuthPlugin`, `IDownloadPlugin`, `IShellPlugin`, `IConfigurablePlugin`; feed list, item list, Tools menu actions, plugin settings, shell; liferea's node source activatable is empty and not provided
- [x] Engine (`PluginManager`): bundled and user plugin folders, `plugin.json`, collectible `AssemblyLoadContext` per plugin sharing the host's assemblies, `active-plugins` persisted at once, incompatible ids dropped, mandatory `download-manager`, activation stages (feed list loaded / main window), failures contained, unloading
- [x] Brokers wired in `CreaRuntime`: credentials from auth plugins before the first download (`StartPluginsAsync`), enclosure downloads to the download plugin, plugins stopped on quit, `DisablePlugins` option
- [x] Sample plugin (`plugins/Crea.Plugins.Sample`), test plugin (`tests/Crea.TestPlugin`) and authoring guide (`docs/plugins.md`)
- [x] Mutation controls (30)
- Done in phase 12: `-p/--disable-plugins` → `CreaRuntimeOptions.DisablePlugins`.
- Done in phase 13: bundled plugins published to `publish/<rid>/plugins/<id>/`; `active-plugins` defaults to the keyring plugin.

## Phase 8 — Rendering (`Crea.Rendering`)
- [x] Item and node JSON contracts with liferea's field names, embedded as page data for user scripts
- [x] Pages built in C# (user decision): item (article extraction with SmartReader, header, enclosures, comments with states, duplicate title removal, image fallback, gopher), node (errors checklist, node source boxes, blogroll), update monitor (with `UpdateQueue.Snapshot`), gopher menus and texts
- [x] YouTube: thumbnail **and** description text shown
- [x] Sanitizing (HtmlSanitizer, forms removed, header fields too), CSP (only `crea:` scripts), `crea.css` ported with `data-theme`, `crea.js`, user CSS/JS seeded in the config folder
- [x] `ContentView` (Services): item, node or link to show; background rendering; stale pages dropped; comments fetched unless ignored; liferea's UI bug 5 fixed
- [x] Mutation controls (83)

## Phase 9 — UI shell (`Crea.Presentation`, `Crea.App`)
- [x] `Crea.Presentation` (UI logic without a toolkit, unit-tested): main window model, feed list and item list view models, tabs and link policy, liferea's shortcuts (Cmd on macOS), window/feed list/item list key handlers, theme rule, view modes, what Crea's schemes serve
- [x] Main window, header bar, menus (plugin actions in Tools), toast overlay, "Updating (n / m)" subtitle
- [x] Feed list view (badges, icons, context menu, middle click marks read, drag and drop rules)
- [x] Item list view (Normal/Wide rows, sorting per node, gestures, context menu, Copy to News Bin, Email The Author)
- [x] View modes Normal/Wide/Automatic, window and pane persistence, `last-node-selected` restored, inline search
- [x] Browser tabs (location bar, back/forward/reload), link policy, web view context menu, `feed:` subscribes (duplicate check), `gopher:` pages, update monitor refreshed every second, zoom (`last-zoomlevel`)
- [x] Theme follows the OS live (Linux portal reader; Windows/macOS platform settings), dark without a preference, web pages see it as `prefers-color-scheme`
- [x] Keys pressed in Chromium reach Crea's shortcuts; clean shutdown (exit 0, no cache left) by Ctrl+Q, Alt+F4 and the close button
- [x] Mutation controls (57)
- Done in phase 11: "Sort Feeds" and "Convert To Local Subscriptions..." in the feed list menu.
- Done in phase 12: single instance (`InstanceChannel`).
- Done in phase 13: Chromium downloads go to the download plugin (`CefWebContentView.DownloadPolicy`); "Bookmark at <site>" in the item menu.
- Done in phase 14: `crea://app/help/topics.html` serves liferea's help (F1 opens it in a tab).

## Phase 10 — Dialogs (`Crea.Presentation.Dialogs`, `Crea.App/Dialogs`)
- [x] Dialog view models, unit-tested; one `DialogWindow` drawing them from templates; headless UI tests (`tests/Crea.App.Tests`) for every dialog window
- [x] Simple subscribe ("Advanced ..." keeps what was typed), subscription properties (General, Source with URL/command/file and HTTP authentication, filter, Archive, Download, Advanced; UI bug 7 fixed), new folder, rename, news bin
- [x] Preferences (instant apply and save: Feeds, Folders with the shown folder listed again, Headlines with view mode, Browser with the manual command, Proxy, Privacy, Plugins with UI bug 13 fixed), web views recreated when `disable-javascript` changes
- [x] Authentication on 401 (once per subscription, UI bug 8 fixed), force update ("Feed update back-off", never for children), mark-read confirmation with "Do not ask again"
- [x] Advanced search (from the search box), search folder properties, rule editor, about window, shortcuts window
- [x] Export Items To File (RSS 2.0), header history buttons, external browser's manual command without a shell, pages may subscribe to web addresses only
- [x] Mutation controls (55)
- Done in phase 11: the node source chooser ("New Source..."); a source's properties are its rename, as in liferea.
- Done in phase 13: "Post Bookmarks to" in Preferences → Headlines.

## Phase 11 — Remote node sources (`Crea.Services.Sources`, `Crea.Sources`)
References: `docs/liferea/node-source-framework.md`, `node-source-ttrss.md`, `node-source-google-reader.md`, `node-source-webdav.md`.
- [x] Step 1 — framework: `NodeSourceCapabilities`/`NodeSourceLoginState`/`NodeSyncState` (Core); `ISubscriptionType`/`ISubscriptionPolicy` in `SubscriptionUpdater` (Net); `NodeSources` (types, instances, login state machine, `feedlist_<id>.opml` trees in the data folder, update and auto-update routing, add/remove/move/folder hooks, read/flag sync, convert to local, sort feeds, monitor and node page facts); dummy source for unknown types; `FeedListLoader` reads the trees before its cleanup
- [x] Step 2 — OPML source (`fl_opml`, `Crea.Sources`): mirror the document (moves, redirects, quotes), no commands or local files from it, feeds on their own interval
- [x] Step 3 — TT-RSS (`fl_ttrss`): liferea's 13 tests plus the fixed bugs
- [x] Step 4 — Google Reader family (`fl_google_reader`, `fl_miniflux`, `fl_theoldreader`, `fl_reedah`): liferea's tests per service plus the fixed bugs
- [x] Step 5 — WebDAV sync (`fl_webdav`): liferea's 15 tests plus the fixed bugs
- [x] Step 6 — UI: "New Source..." chooser, account dialog, OPML source dialog; feed list menu and drag and drop from `NodeSources`; Delete keys respect read-only lists; "Convert To Local Subscriptions..."; "Sort Feeds" (popup and Tools menu); node source icon
- [x] Mutation controls (framework, OPML, TT-RSS, Google Reader family, WebDAV, UI: every one caught or equivalent), docs, divergences

## Phase 12 — Platform integration (`Crea.Platform`)
- [x] Command line from `liferea_application.c`/`main.c` (`StartupOptions`): `-w/--mainwindow-state` (liferea ignored it; Crea applies it), `-v`, `-a/--add-feed`, `-p/--disable-plugins` (now reaches the runtime), `--debug-*` (update messages and the update monitor, HTML dumps), GLib help options, addresses as arguments; SIGTERM/SIGINT shut down cleanly (Chromium's own handlers are replaced back)
- [x] Single instance (`InstanceChannel`: user-only local socket, stale sockets replaced): later starts hand over window state and addresses
- [x] D-Bus `org.gnome.feed.Reader` on Linux (`FeedReaderBus`, `FeedReaderCommands`); addresses from outside are web addresses (and local files from the command line only)
- [x] OS theme readers: freedesktop portal on Linux, Avalonia's platform settings on Windows and macOS; "none" or unreadable → dark

## Phase 13 — Bundled plugins and the platform services they use
- [x] SDK: `IShell.CreateTrayIcon`/`OpenTab`/`OpenExternally`/`FeedListView`, `IBookmarkSites`, `IDesktopNotifications`, `ISecretStore`, `FeedList.SubscriptionUpdated`, `DownloadsDirectory`; host side in `PluginContext` (secrets scoped per plugin, tray icons removed with the plugin)
- [x] Tray icon plugin (liferea's C trayicon plugin): Show / Hide, "Minimize to tray on close" (`close-to-tray`, default true), Quit, click toggles; Avalonia `TrayIcon` (`AppTrayIcon`)
- [x] Notifications plugin (libnotify.py): one "Feed Updates" notification listing updated feeds; `org.freedesktop.Notifications` on Linux (`FreedesktopNotifier`)
- [x] Keyring plugin (gnome-keyring.py): credentials in the Secret Service's default collection on Linux (`SecretServiceStorage`); account credentials stored on creation
- [x] download-manager (queue, window, Chromium downloads), add-bookmark-site, open-website, getfocus; "Bookmark at" (`BookmarkSites`, item menu, Preferences)
- [x] Bundled plugins built beside the app (`plugins/Bundled.targets`) and published to `publish/<rid>/plugins/<id>`; loaded as shipped in `Crea.App.Tests`
- [x] Python console: not ported (divergence recorded)
- [x] Mutation controls (36, every one caught)
- Done in phase 15: keyrings on Windows and macOS, notifications on macOS (Windows toasts still open, see phase 15).

## Phase 14 — i18n, help, packaging
- [x] Translations: liferea's 40 catalogues imported (`./build.sh translations`, `tools/import-translations.py`), plugins included; gettext's `LANGUAGE` on Linux; translator credits; every translation checked against its English string
- [x] Help: liferea's pages (en, de, it, ru) at `crea://app/help/`, F1, in the user's language
- [x] Manual page: `crea --man` from the command line's own table; `--clean` for packages
- [x] `./build.sh appimage` and `./build.sh release [--dry-run]` with every AGENT.md refusal (lessons from Canger's build.sh: AppRun with `readlink -f`, validated desktop entry, icon, fuse3, manual from the packaged binary)
- [x] Mutation controls (every one caught)
- [x] Verified: `./build.sh appimage` end to end; `./build.sh release --dry-run` passes in a tagged scratch clone, and refuses a packaged manual that is not `--clean --man` (control). Tagging and publishing the real release are the user's call.

## Phase 15 — Later
- [x] Windows zip: `CREA_RID=win-x64 ./build.sh zip`, cross-published from Linux (`WinExe` by target runtime); `win-x64` in `<RuntimeIdentifiers>`, lock files carry it
- [ ] macOS .app packaging (add the osx runtimes to `<RuntimeIdentifiers>` with it): needs the `macos` workload and Xcode, so it is built on a Mac or CI's macOS job; CefGlue copies Chromium only for a `net10.0-macos` target
- [x] CI on Linux, Windows and macOS (`.github/workflows/ci.yml`)
- [ ] First CI run after the push: fix what Windows and macOS turn up (the native keyring tests, path or line-ending assumptions in tests, `crea.exe --version`)
- [ ] macOS: CEF runtime packages copy only for a `net10.0-macos` target framework (see cefglue-avalonia skill)
- [x] Keyrings: Windows Credential Manager and macOS Keychain behind `ISecretStorage` (`DesktopServices`); real-store tests run on their own system in CI
- [x] macOS notifications through osascript
- [x] Crea's own icon (`packaging/icons`, `tools/make-icons.sh`): every window, the tray, the About logo, `crea.exe` (`ApplicationIcon`), the AppImage's freedesktop sizes
- [ ] macOS .app icon: an `.icns` made from `packaging/icons/crea.png` when the .app is built
- [ ] Windows toast notifications: need an AppUserModelID registered for an unpackaged app (Start menu shortcut or registry) and WinRT; do it with a Windows machine to test on

## Releases
- Unreleased: feeds download many at a time (up to 32 per lane, HTTP/2 preferred) instead of three, as in liferea: 234 feeds against a 300 ms test server, 27 s before, 2.9 s after.
- Unreleased: `./build.sh clean`, run after every release (3.9 GB down to 0.8 GB); the Windows publish no longer writes a stray 406 MB copy of Chromium beside its folder.
- v0.2.1: Crea's own icon everywhere (windows, tray, About, `crea.exe`, the AppImage's desktop sizes).
- v0.2.0: Save Link (header button and `y`: the selected item's link appended to a chosen text file), stacked toasts above the web view, right-click menus drawn by Crea, no zoom bubble, no crash after Reverse Order in folders, no closing to the tray without a tray host, dead bookmark services removed, `dist/` and `artifacts/` clean-up.
- v0.1.1: Windows fixes from CI's first run: embedded files were not found on Windows (the 0.1.0 zip could not start Crea), plugin files stayed locked, test files are checked out LF; macOS tests build.
- v0.1.0: first release. Linux AppImage (tested: starts, manual checked); Windows zip as a preview (cross-built, version checked, not yet started on Windows; CI's Windows job starts it). No macOS package.
