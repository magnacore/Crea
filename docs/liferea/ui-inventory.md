# Liferea 2.0.4 UI, rendering and plugin inventory

Reference for porting. Paths are relative to `liferea/`. The bug list at the end is what Crea must not copy; record each fix in `docs/divergences.md`.

## 1. Actions and shortcuts
All actions are `app.*`; enabled state is refreshed from feed list / item list events.

**Global accelerators** (`src/ui/liferea_shell.c:859-891`). On macOS Crea maps Ctrl → Cmd.
| Action | Shortcut | Behaviour |
|---|---|---|
| update-all | Ctrl+U | update whole feed list (toast when offline) |
| quit | Ctrl+Q | shutdown |
| node-mark-all-read | Ctrl+R | mark selected node read (confirm if `confirm-mark-all-read`) |
| next-unread-item | Ctrl+N | next unread in sort order, wrapping, then next feed with unread |
| prev-read-item | Ctrl+Shift+N | item history back |
| toggle-selected-item-read-status | Ctrl+M | toggle read |
| toggle-selected-item-flag | Ctrl+T | toggle flag |
| fullscreen | F11 | toggle fullscreen |
| zoom-in / zoom-out / zoom-reset | Ctrl+plus, Ctrl+equal / Ctrl+minus / Ctrl+0 | ×1.2 / ×0.8 / 1.0 on active tab; saved to `last-zoomlevel` |
| search-feeds | Ctrl+F | toggle inline search box |
| show-help-contents | F1 | localized `help/topics_XX.html` in a tab |
| show-shortcuts | Ctrl+? | shortcuts window |
| launch-selected-item-in-external-browser | Ctrl+D | open item link externally |

**Window key handler** (capture phase; letter keys only without modifiers and when focus is not a text entry or web view):
| Key | Behaviour |
|---|---|
| Space / Ctrl+Space / Alt+Space (per `browse-key-setting` 0/1/2) | scroll content one page; at bottom → next unread. Plain Space passes through when the web view has focus |
| n | next-unread-item |
| f / b | next / previous item |
| u / d | previous / next feed, select its first item |
| Delete, KP_Delete | remove selected item (forwarded to feed list when it has focus) |
| Esc in search entry | hide search box |

**Item list:** Delete removes, Enter/KP_Enter/double-click opens link in default target; click state icon or favicon toggles flag; middle-click toggles read; right-click menu.
**Feed list:** Delete → confirm delete; Shift+Delete deletes without confirmation; middle-click marks feed read without selecting; activate expands/collapses folder.
**Browser tabs:** Ctrl+W closes tab; middle-click link opens new tab; drag to reorder.

**Actions without shortcut:** next-read-item (history forward), import-feed-list, export-feed-list, show-update-monitor, show-preferences, discover-feeds (opens `https://lwindolf.github.io/rss-finder` externally), show-about, print, node-sort-feeds; update-selected, node-update (recursive; force shows back-off dialog), node-rebuild-vfolder, node-properties, node-delete, node-convert-to-local, node-export-items-to-file (RSS 2.0), new-subscription, new-folder, new-vfolder, new-source, new-newsbin, mark-all-feeds-read, mark-feed-as-read(s), remove-selected-feed-items; remove-selected-item, launch-selected-item-in-tab, launch-selected-item-in-browser; per-item-id (popup) toggle-item-read-status, toggle-item-flag, remove-item, open-item-in-tab, open-item-in-browser, open-item-in-external-browser, email-the-author (`xdg-email`); copy-item-to-newsbin(ut); sort-items-by-time/title/source/state, sort-items-reverse; link actions open-link-in-tab/browser/external-browser, social-bookmark-link(ss), copy-link-to-clipboard (PRIMARY + CLIPBOARD); web view: save-link, subscribe-link, copy-selection, zoom-in/out, web-inspector (`--debug-html`).

`resources/ui/shortcuts.ui` lists only 14 shortcuts; Crea's shortcuts window lists all.

## 2. Main window
- Header bar: left linked buttons Previous Item, Next Item (history), Next Unread, Mark Items Read; right Search, menu button. Title "Liferea" with subtitle "Updating (n / m) ...".
- Body: toast overlay (5 s) → horizontal pane: feed list | notebook `browsertabs`. Page 0 "Headlines" holds layouts Normal (item list above HTML) and Wide (item list left of HTML). Extra pages = browser tabs; tab strip only shown with >1 page.
- View modes (`default-view-mode`): 0 Normal, 1 Wide, 2 Automatic (Wide when window width − feed list width > window height; re-checked 100 ms after resize). Switching moves the views and reloads the node. Pane positions saved to `last-vpane-pos`, `last-hpane-pos`, `last-wpane-pos`.
- **Menu:** Subscriptions (Update All, Mark All As Read | New Subscription..., New Folder..., New Search Folder..., New Source..., New News Bin... | Import Feed List..., Export Feed List... | Quit); Tools (Discover Feeds, Update Monitor, Sort Feeds | Preferences | Print; plugins append here); Help (Contents, Shortcuts | About).
- **Feed list context menu** (capability driven): Update / Update Folder; New ▸ (Subscription, Folder, Search Folder, Source, News Bin) if writable and can have children; Sort Feeds (root source with children); Mark All As Read; Export Items To File (EXPORT_ITEMS); Rebuild (search folder); Delete, Properties (writable); Convert To Local Subscriptions... (CONVERT_TO_LOCAL).
- **Feed list rows:** expander, icon (error icon when unavailable), title (search folder "Rebuilding" in italics), unread or total count badge.
- **Feed list DnD:** move within the same writable source; no folders into flat sources, no drop into own subtree, no cross-source moves; URL drop → subscribe (broken in liferea).
- **Item list context menu:** Open In Tab / Browser / External Browser / Email The Author (if author); Copy to News Bin ▸; Bookmark at <site>; Copy Item Location; Toggle Read Status; Toggle Item Flag; Remove Item; Sort ▸ By Date / Title / Feed / Status / Reverse Order.
- **Item rows** (no columns): Normal = state icon (flag beats unread), favicon (hidden for a plain feed), headline (bold if unread, ellipsized, tooltip), date right. Wide = large favicon, wrapped bigger headline, preview line (teaser… + red "important" badge if flagged + " — date"). Untitled items show teaser + "...". RTL alignment per title.
- **Sorting:** time (default, newest first), casefolded title, parent node id, state (flag=2 + unread=1); ties by time then id; stored per node (`sortColumn`, `sortReversed`, saved in OPML); changed only via context menu; title sort becomes time sort in Wide view.

## 3. Dialogs
- **Preferences** tabs: Feeds (`maxitemcount`; update all at startup `startup-feed-action`; default refresh interval spin + minutes/hours/days → `default-update-interval` minutes). Folders (`folder-display-children`; `folder-display-hide-read`; "Update all favicons now"). Headlines (skim key; default view mode; `defer-delete-mode`; `confirm-mark-all-read`; bookmark site picker). Browser (`browse-inside-application`; `disable-javascript`; external browser Default/Manual with `%s` command). Proxy (Auto / None). Privacy (DNT, Do-Not-Sell, ITP). Plugins (name, description, switch, configure button; hidden plugins skipped).
- **Simple subscribe:** "Website or Feed URL" + Cancel / Advanced... / Add; adds `https://` when no scheme and `/` when no path; Advanced opens full properties for a new subscription.
- **Feed properties:** General (name; interval global default / value + unit / never; feed-suggested interval label). Source (URL / Command / Local File; file picker; conversion filter checkbox + command + picker). Archive (default / disabled / unlimited / N). Download (HTTP auth user + password; don't use proxy). Advanced (auto-download enclosures; load item link; ignore comment feeds; mark downloaded read; extract HTML5/AMP). Non-feed subscriptions hide General/Source/Download.
- **Rename** (folders and node sources), **New Folder**, **New News Bin** (name + dead "always show in reduced feed list").
- **Node source chooser** → type's own dialog (e.g. OPML: location + Select File) or generic (title, username, password, server URL).
- **Auth:** username, password, Cancel/OK → store credentials and re-run update.
- **Mark read confirm** with "Do not ask again" (inverse of `confirm-mark-all-read`). **Force update** ("not more often than every N units", Force Update / Cancel).
- **Advanced search:** rule editor, Any/All, Find / Save Search / Close; results in a temporary search folder. Inline search creates an `exact` rule.
- **Search folder properties:** name, rule editor + Add, Any/All, Hide read items, Show total count.
- **Rule editor rows:** type dropdown (12 types: Item, Item title, Item body, Item author, Read status, Flag status, Enclosure, Podcast, Category, Feed title, Feed source, Parent folder title), positive/negative, value, remove.
- Delete / duplicate-URL confirmations; About (GPL-2.0); Shortcuts window.

## 4. Rendering
- Templates `resources/{item,node,update_monitor}.xml.in` contain a Handlebars template plus a module script importing `/js/htmlview.js` and `/js/user.js`; liferea expands translations with intltool + `i18n-filter.xslt`. Crea localizes the templates itself (no XSLT needed).
- Data in: `load_<name>('<uri-escaped JSON>', '<base>', '<dir>')`, page base `liferea://`; in-place refresh `update('<json>')`. No page → app messages besides navigation policy, context menu, scroll script result.
- **item JSON:** id, title, description, source, readStatus, flagStatus, time, validTime, validGuid, hasEnclosure, sourceId, nodeId, parentNodeId, metadata (array of single-key objects; enclosures as {url, mime, size, width, height, downloaded}), feedTitle, ignoreComments, duplicates.
- **node JSON:** type, id, title, unreadCount, children, source, origSource, discontinued, error bitmask (1 auth, 2 download, 4 discovery, 8 parse), updateError, httpError, httpErrorCode, filterError, parseError, metadata, nodeSource{loginState}.
- **htmlview.js item load:** hookPreItemRendering → Readability on `richContent` if longer → template (feed title, h1 link, slash section/department, author/creator, shared-by, via, categories, star rating, comment count, favourites, description; audio/video enclosures as `<audio>`/`<video preload=none>` with a select for several; comments from `commentFeedJson`) → wrap description in `<p>` → drop element repeating the title → image fallback when description has no `<img>`: largest fitting image enclosure, else `mediathumbnail` (liferea uses `mediadescription` only as alt), else gravatar; mime-less enclosures override all (bug) → `data-src` → `src` → gopher monospace → DOMPurify, SVG cleanup, empty wrapper removal → image downscaling → hookPostItemRendering.
- **Crea requirement:** YouTube items show the thumbnail **and** the `mediadescription` text.
- **Node page:** title → homepage, source, author, publisher, copyright, topics, error boxes and checklist, logo, description, blogroll tree from OPML.
- **Update Monitor:** tab with `feedlist_to_json()` refreshed every second.
- CSP: `default-src 'self'`, inline/eval scripts, images and media from anywhere, no objects. `css/liferea.css` (light/dark) injected as user stylesheet except on http(s) pages; `~/.config/liferea/liferea.css` (seeded from `css/user.css`) injected everywhere.
- **Web view:** all link clicks intercepted; middle-click → new tab; else internal if `browse-inside-application` or the view is a tab, otherwise external; `target=_blank` same; unsupported MIME → download handed to the download plugin. Custom context menu: link (Open in Tab / Browser / External, Copy Link, Save Link As, Subscribe...), image (View Image, Copy Image Location, Save Image As), otherwise (Copy, Increase/Decrease Text Size), Inspect with `--debug-html`. Link hover shows URL for 2 s. HTML5 fullscreen hides surrounding UI.
- **Schemes:** `liferea://` (bundled assets; `/js/user.js` from config, CORS on); `feed:` subscribes; `gopher:` fetched via update queue and rendered by `gopher-renderer.js`.
- Settings: JavaScript on/off, user agent, proxy; website data cleared on view creation. DNT and Sec-GPC headers added per settings.
- **Browser tabs:** Back / Forward / URL entry with load progress, shown only for external URLs; per-tab history; tab label from title (scheme stripped, 17 chars); named tabs (Update Monitor).
- Reader mode: not a feature in 2.0.4.

## 5. Plugins
- libpeas-2 with python and gjs loaders; typelib `Liferea-3.0`. Search paths: bundled, `~/.local/share/liferea/plugins`, `$libdir/plugins`. Active set in `active-plugins`; `download-manager` always loaded.
- Interfaces: `LifereaActivatable` (activate, deactivate, create_configure_widget); `LifereaShellActivatable` (shell); `LifereaDownloadActivatable` (download(url), show()); `LifereaAuthActivatable` (created before the shell; query(authId), store(authId, user, pass)); `LifereaNodeSourceActivatable` (empty placeholder).
- Extension points used in practice: feed list / item list signals (node-added/removed/moved/updated/selected, items-updated, new-items, item-added/removed/updated/selected, item-batch-start/end); widget lookup incl. Tools menu; adding actions; opening browser tabs; social bookmark registry; download and auth hooks; JS hooks in `user.js` (hookPre/PostItemRendering, hookPre/PostNodeRendering) and user CSS.
- Bundled: tray icon (StatusNotifierItem; click toggles window; menu Show/Hide, Minimize to tray on close (`close-to-tray`), Quit); download-manager (window with progress, 3 concurrent downloads, location picker, Clear; Tools → Downloads); gnome-keyring (libsecret schema `net.sf.liferea.Secret` keyed by `id`); libnotify (one notification listing updated feed titles); add-bookmark-site (custom bookmark sites in `~/.config/liferea/plugins/add-bookmark-site/*.ini`); open-website (duplicate Discover Feeds); python-console; getfocus (feed list opacity on hover).

## 6. i18n and docs
- 40 languages in `po/LINGUAS`; 214 POTFILES; 20 localized default feed lists `opml/feedlist_XX.opml`.
- Man page `data/man/liferea.1` (+ Italian): `-v`, `-h`, `-a/--add-feed=URI`, `-w/--mainwindow-state=shown|hidden`, `-p/--disable-plugins`, ten `--debug-*` flags; env `http(s)_proxy`, `LIFEREA_FEED_CMD_TIMEOUT`, `LIFEREA_UA_ANONYMOUS`, `LIFEREA_UA`.
- Help: 11 HTML pages (about, concepts, folders, headlines, newsbin, onlineservices, preferences, searching, subscriptions, topics, updating) in en, de, it, ru.
- D-Bus `org.gnome.feed.Reader`: Ping, SetOnline, Subscribe, GetUnreadItems, GetNewItems, Refresh.

## 7. Liferea UI bugs Crea must not copy
1. Plain Space never toggles read in the item list (window handler scrolls first); letter shortcuts may fire while typing in the search entry.
2. Delete with feed list focused can fire twice.
3. Sort Feeds menu entry lacks `app.` and gets a NULL node: does nothing.
4. Tab close button closes the last tab, not the clicked one.
5. Content view skips re-rendering item A after A → node → A.
6. URL drops on the feed list never subscribe.
7. Command sources broken in properties (`feed_loc_cmd` vs `feed_loc_command`).
8. Auth dialog username prefill fails.
9. Missing `itemlist.ui` load ignored; `--mainwindow-state` unused.
10. `mediaViews` vs `mediaviews` mismatch: view counts never show; `mediadescription` only as alt; mime-less enclosure override.
11. Bookmark Link in web view menu commented out; most bookmark sites are dead services.
12. Unused settings: enable-reader-mode, reduced-feedlist, browser-font, list-view-column-order, last-window-x/y/fullscreen, disable-toolbar, folder-display-mode; dead newsbin option.
13. Plugin configure button sensitivity not updated on toggle; confirm-mark-all-read bound twice.
14. Help bundled but loaded from disk.
15. `templateFix()` exists only to undo XSLT escaping.
16. Page renders nothing if `user.js` fails to load.
17. Feed base URL applied only via an injected `<base>` (skipped for the string `'(null)'`).
18. DnD CSS classes never set.
19. Some header bar strings not translatable.
20. Tray plugin hijacks the shell close handler; Crea needs a proper close-to-tray hook.
