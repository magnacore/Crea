# Crea.Services

## Purpose
Application services above the systems, below the UI: the feed list, startup, update scheduling, merging downloads, item state, search folders, the item list, item history, news bins, comment feeds and article enrichment, the node source framework, and `CreaRuntime`, the composition root. Port of liferea's `feedlist.c`, `node_sources/default_source.c`, `node_sources/dummy_source.c`, `node_source.c`, `itemset.c`, `item_state.c`, `itemlist.c`, `vfolder*.c`, `newsbin.c`, `comments.c`, `item_history.c` and `subscription_enrich_item`.

## Ownership
- `FeedList` — tree, selection, structure changes, counters (batched, deepest first), debounced feed list saving, new item count, events, "Import/Export Feed List" (untrusted OPML).
- `FeedListLoader` — trusted `feedlist.opml` with backup, or the bundled default list (`DefaultFeedLists/`, liferea's `opml/feedlist_<lang>.opml`, embedded); each node source's tree file (`NodeSourceFiles`); stored subscription state; stale node cleanup, skipped while a tree file cannot be read.
- `FeedUpdates` — startup update, automatic update tick, subtree updates (policy respected), `UpdateNow` (forced, new credentials, changed source; a failed source login is retried instead), subscribing; passes stop at node source roots and hand them to `NodeSources`.
- `Sources/` — the node source framework: `NodeSourceType` (a kind, registered in "Select source" order), `NodeSource` (one per source root: login state, hooks for subscribing, folders, removal, moves, read and flag changes; helpers for folders, moves, tree export and updates), `NodeSources` (the manager and the updater's `ISubscriptionPolicy`: login state machine, trust, subscription types, routing of the user's changes, `AllowsModify`/`CanAdd*`/`CanDrag`/`CanDrop`, convert to local, node page and update monitor facts), `NodeSourceFiles` (`feedlist_<root id>.opml` in the data folder), `DummySourceType` (unknown types).
- `ItemMerging` — stores what `SubscriptionUpdater.Updated` brought (merge runs in the background).
- `ItemState` — read, flag, delete, mark all read, copies with the same guid.
- `SearchFolders` (+ `SearchFolderSnapshot`) — membership stored with every item change, batched rebuild, `SearchAsync` for the inline and advanced search (background scan, ids).
- `ItemList`, `ItemHistory` — what the item view lists (a node, or a search result through `ShowSearchResult`) and the previous/next read item. `Unload` announces the cleared list (`AllItemsRemoved`); removing the selected item leaves a selection a view made meanwhile.
- `LinkFile` — "Save Link" (Crea's own): appends a link to the user's text file, one per line; creates the file, never truncates it, never creates folders; `~/` is the home folder.
- `BookmarkSites` — "Bookmark at" sites (liferea's `social.c`): liferea's defaults without the dead services, register/unregister (the last site stays), the choice in `social-bm-site`, escaped `{url}`/`{title}` addresses.
- `ItemExport` — "Export Items To File" as RSS 2.0 (`CreaRuntime.ExportItems`).
- `ContentView` — which page the content pane shows (item, node, a web link), rendered in the background, stale pages dropped; `Refresh` renders the shown page again (theme change).
- `NewsBins`, `ItemEnrichment` (+ `CommentsJson`) — copies, articles (`richContent`), comment feeds (`commentFeedJson`).
- `CreaRuntime` (+ `CreaRuntimeOptions`, incl. `NodeSourceTypes`, `Notifier`, `Secrets`, `PlatformServices`, `DownloadsDirectory`) — builds and wires everything from `AppDirectories`; `StartUpdating`, `ApplySettings`, `SaveSettings` (Preferences apply at once), `UpdateAllFavicons`, `ExportItems`, `SelectFromHistory`, `WhenIdleAsync`; disposing saves feed list and settings.
- `Plugins/` — `PluginManager` (discovery, collectible load contexts, activation stages, `active-plugins`, auth and download brokers, Tools menu actions), `PluginContext` (one plugin's shielded, detachable view of Crea; `PluginSettings`; desktop services from `PluginHostServices`: notifier, secret storage scoped by plugin id, tray icons disposed with the plugin, bookmark sites, downloads folder), `PluginManifest`, `PluginLoadContext`.
- `Resources/ServicesStrings.resx` + `ServicesText`.

## Local Contracts
- Everything is called on the model thread (`IModelDispatcher`); background work (merges, rebuilds, downloads) hands results back through it. Rules evaluated off the model thread use a `SearchFolderSnapshot`.
- Every stored item change carries its search folder membership (`SearchFolders.MembershipOf` or a snapshot) and is followed by `FeedList.MarkRecount` of its node and `MarkSearchFoldersForRecount`.
- Items, articles and comment feeds are fetched only from http(s) or gopher addresses; never files or commands a feed names.
- Plugins only ever see `Crea.Sdk` interfaces implemented by `PluginContext`; host events reach them through relays that catch their exceptions, and `Detach` removes every handler and action so a disabled plugin can be unloaded.
- `FeedList.NodeRemoved` is where removal side effects hang (update cancellation, favicon removal, a node source's cleanup); `CreaRuntime` and `NodeSources` wire them.
- The user's structural changes go through `NodeSources` (`AddFolder`, `Remove`, `Move`; subscribing via `FeedUpdates.AddSubscription`), never straight to `FeedList`, so a node source decides inside its tree. Only a node source root's address is trusted with commands and local files; nodes a source creates from server data never are.
- `ItemState.ReadChanged`/`FlagChanged` carry the user's changes only; downloads change state through the merge (only for sources that sync item state), so nothing echoes back to a server.
- The default feed lists are liferea's data (GPL); refresh them from `../liferea/opml` when liferea changes them.

## Work Guidance
- Pure algorithms (merge, rules, cache limits) live in `Crea.Core` with their tests; services here persist, schedule and announce.
- Port liferea's cases first; record fixed liferea bugs in `docs/divergences.md`.

## Verification
- `dotnet test --project tests/Crea.Services.Tests` (in-memory database, `TestClock` for timers, `SerialDispatcher` where threads meet), plus a `tools/mutate.sh` control per rule changed.

## Child DOX Index
None.
