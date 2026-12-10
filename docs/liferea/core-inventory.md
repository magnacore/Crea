# Liferea 2.0.4 core inventory (non-UI)

Reference for porting. Paths are relative to `liferea/src/`. Gotchas at the end: decide per item whether Crea keeps or fixes the behaviour, and record any divergence in `docs/divergences.md`.

## Storage locations (Linux)
- Feed list: `~/.config/liferea/feedlist.opml`; `feedlist.opml.backup` after each successful load; missing file → `PACKAGE_DATA_DIR/opml/feedlist_<lang>.opml`.
- Database: `~/.local/share/liferea/liferea.db`.
- Remote source subtrees: `~/.local/share/liferea/feedlist_<nodeId>.opml` (legacy `~/.cache/liferea/plugins/<id>.opml` read once, then deleted).
- Favicons: `~/.cache/liferea/favicons/<nodeId>.png`.
- Cookies: `~/.config/liferea/session_cookies.txt` (read-only jar).
- User CSS/JS: `~/.config/liferea/liferea.css`, `user.js`.

## 1. Data model
Files: `node.c`, `node_provider.c`, `node_providers/{feed,folder,newsbin,vfolder}.c`, `item.c`, `itemset.c`, `metadata.c`, `enclosure.c`, `subscription.c`.

**Node:** `id`, `title`, `parent`, ordered `children`, `provider`, `source` (owning node source), optional `subscription`, provider `data`, `iconFile`/`icon`, `itemCount`, `unreadCount`, `popupCount`, `newCount`, `available`, `expanded`, `sortColumn` (TIME=0, TITLE, PARENT, STATE), `sortReversed` (default true), `syncState` bitmask (DIRTY_FEED, DIRTY_ITEMS, INITIAL_IMPORT), `needsUpdate`, `needsRecount`. Ids: 7 random lowercase chars (liferea's range is a–y). Global id → node map.

**Providers** (capabilities, id, icon, import/export/load/update_counters/remove/request_add/request_properties):
| Provider | id | Notes |
|---|---|---|
| feed | `feed` | Name reported = feed format: `rss`, `atom`, `ldjson`, `html5`, `gopher`, or `""` before first download. Written to OPML `type` and DB `node.type`. |
| folder / root | `folder` / `root` | Item set = union of children's |
| vfolder | `vfolder` | `itemset` (rules + anyMatch), `unreadOnly`, `totalCount`, `reloading`, `loadOffset` |
| newsbin | `newsbin` | Feed functions; cache always unlimited; copied items get `realSourceUrl`/`realSourceTitle`, marked read, unflagged |
| source | `source` | Node sources (section 7) |

**Item:** `id` (DB rowid), `readStatus`, `flagStatus`, `hasEnclosure`, `isHidden`, `title`, `source` (link), `sourceId` (guid), `validGuid`, `validTime`, `description` (XHTML), `metadata`, `time` (epoch s), `nodeId`, `parentNodeId`, `sourceNr`, `remoteReadStatus`, `remoteFlagStatus`.
- `item_set_description` replaces only with a **longer** description (this is how `content:encoded` wins).
- `item_set_source` accepts only values starting `/`, `http://`, `https://`, `gopher://`.
- `item_set_title` turns CR/LF into spaces and trims.

**Subscription:** `node`, `type` (prepare/process), `source`, `origSource`, `updateOptions` {username, password, dontUseProxy}, `updateJob`, `updateState`, `updateInterval` (-1 global default, -2 never), `metadata`, `error` bitmask (NONE, AUTH, NET, DISCOVER, XML), `updateError`, `httpError`, `httpErrorCode`, `autoDiscoveryTries`, `activeAuth`, `discontinued`, `valid`, `parseErrors`, `time`, `fhp`, `filtercmd`, `filterError`, `cacheLimit` (0 disabled, -1 default, -2 unlimited, >0 count), `encAutoDownload`, `ignoreComments`, `markAsRead`, `html5Extract`, `alwaysShowInReduced`, `loadItemLink`.

**UpdateState:** `lastModified`, `lastPoll`, `lastFaviconPoll` (**microseconds**), `cookies`, `etag`, `_maxAgeMinutes`, `_synFrequency`, `_synPeriod`, `_ttl`.

**Metadata:** ordered key → value list, duplicate values skipped. Key types: TEXT (as is), URL (escaped if it contains `<>&`), HTML (escaped unless well-formed, then `xhtml_strip_dhtml`), HTML5 (as is). Keys: author, contributor, copyright, language, pubDate, contentUpdateDate, managingEditor, webmaster, feedgenerator, feedgeneratorUri, imageUrl, icon, homepage, textInput, errorReportsTo, category, enclosure, description, feedTitle, richContent (HTML5), commentsUri, commentFeedUri, commentFeedJson, agSource, agTimestamp, blogChannel, license, creator, publisher, type, format, identifier, source, coverage, slash, slashSection, slashDepartment, slashComments, gravatar, realSourceUrl, realSourceTitle, related, via, point, mediadescription (HTML), mediathumbnail (URL), mediastarRatingcount, mediastarRatingavg, mediastarRatingmax, mediaFavourites, mediaviews, blogroll, blogrollData; runtime: `feed-id` (TEXT); TT-RSS reads `ttrss-feed-id`.

**Enclosure:** url, mime, size, width, height, downloaded. Stored as JSON in metadata key `enclosure`: `{"downloaded":true,"mime":..,"size":..,"width":..,"height":..,"url":..}`; only positive numbers written; URL URI-escaped. Read also accepts legacy bare URL and `enc:[01]:mime:size:url`.

**Merge (`itemset_merge_items`):** effective limit (raised if flagged items would crowd out new ones) → truncate incoming → merge bottom-up, matching by guid, else title+description → update existing content only if parse was valid; read/flag change only for ITEM_STATE_SYNC sources and never read→unread → new items: DB write, queue html5 enrichment, mark read if guid exists elsewhere, auto-download enclosures → drop oldest non-flagged beyond limit.

## 2. Persistence
SQLite pragmas `journal_mode=WAL`, `page_size=32768`, `synchronous=NORMAL`; VACUUM at startup when fragmented. **Schema version 11** in `info(name,value)` key `schemaVersion`; migrations 5→11; <5 or >11 fatal.

| Table | Columns (PK) | Notes |
|---|---|---|
| items | item_id INTEGER PK AUTOINCREMENT, parent_item_id, node_id, parent_node_id, title, read, updated, popup, marked, source, source_id, valid_guid, description, date (epoch s), comment_feed_id, comment | updated/popup/comment/comment_feed_id/parent_item_id unused. Indexes: source_id, comment_feed_id, node_id, item_id, parent_item_id, parent_node_id |
| metadata | item_id, nr, key, value (item_id, nr) | nr = running index over all values |
| subscription | node_id, source, orig_source, filter_cmd, update_interval, default_interval, discontinued, available (node_id) | only `discontinued` read back |
| subscription_metadata | node_id, nr, key, value (node_id, nr) | |
| node | node_id, parent_id, title, type, expanded, view_mode, sort_column, sort_reversed (node_id) | `type` declared INTEGER, holds provider-name text |
| search_folder_items | node_id, parent_node_id, item_id (node_id, item_id) | |
| update_state | node_id, last_modified, last_poll, last_favicon_poll, cookies, etag, last_update, max_age_minutes, syn_frequency, syn_period, ttl (node_id) | poll times in µs |

Triggers: `item_removal` (metadata, search_folder_items); `subscription_removal` (node, subscription_metadata, search_folder_items by parent_node_id, update_state). Startup cleanup removes orphaned items/metadata/search-folder rows and node ids not in the loaded tree. **Per-feed settings and vfolder rules live only in the OPML**; the DB holds runtime state.

### Settings (`data/net.sf.liferea.gschema.xml`)
| Key | Type | Default | Note |
|---|---|---|---|
| schema-version | i | 0 | |
| browse-inside-application | b | false | |
| browse-key-setting | i | 1 | 0 Space, 1 Ctrl+Space, 2 Alt+Space |
| browser | s | `firefox %s` | |
| browser-id | s | `default` | |
| confirm-mark-all-read | b | true | |
| default-view-mode | i | 2 | 0 normal, 1 wide, 2 auto |
| defer-delete-mode | b | false | |
| default-update-interval | i | 0 | minutes; 0 = none |
| disable-javascript | b | true | |
| disable-toolbar | b | false | unused |
| last-hpane-pos, last-vpane-pos, last-wpane-pos | i | 0 | |
| last-window-height, last-window-width, last-window-x, last-window-y | i | 0 | |
| last-window-maximized, last-window-fullscreen | b | false | |
| last-zoomlevel | i | 100 | |
| last-node-selected | s | '' | |
| maxitemcount | i | 100 | |
| startup-feed-action | i | 0 | 0 = update all at startup |
| folder-display-mode | i | 1 | deprecated |
| folder-display-children | b | true | |
| folder-display-hide-read | b | true | |
| reduced-feedlist | b | false | unused |
| proxy-detect-mode | i | 0 | 0 auto, 1 none, 2 manual (treated as auto) |
| proxy-host, proxy-port (8080), proxy-use-authentication, proxy-authentication-user/-password | | | unsupported |
| social-bm-site | s | '' | |
| enable-itp | b | true | |
| enable-reader-mode | b | true | unused |
| browser-font | s | '' | unused |
| do-not-track, do-not-sell | b | false | |
| list-view-column-order | as | state,favicon,headline,enclosure,date | unused |
| intranet-connectivity | b | false | |
| max-update-threads | i | 3 | |
Also `net.sf.liferea.plugins active-plugins` = `['gnome-keyring']`, `net.sf.liferea.plugins.trayicon close-to-tray` = true. Migration v0→1 sets `folder-display-children` when `folder-display-mode` ≠ 0. Reads desktop `document-font-name` and `color-scheme`.

## 3. Feed list and OPML
FeedList singleton signals: new-items, node-updated, items-updated, node-selected, node-added, node-removed, node-moved. Save debounced 5 s; recount batched 500 ms.

Startup: register source types (default, dummy, opml, google, reedah, ttrss, theoldreader, webdav, `fl_miniflux`) → root node, import `feedlist.opml` trusted → load DB state → cleanup → default source: initial update if `startup-feed-action`=0, then auto-update check every 10 s while online.

**Export** (`export.c`): `<opml version="1.0"><head><title>Liferea Feed List Export</title></head><body>`; write `<file>~` then rename. Untrusted (user) export includes only feed, folder, root.
| Node | Always | Trusted only |
|---|---|---|
| all | `title`, `text`, `description` (= title), `type` | `id`, `sortColumn` (title/time/parent/state), `sortReversed="false"` only when false, `expanded` if it has children |
| feed | `xmlUrl`, `htmlUrl` ("" if none), `filtercmd` if set, `updateInterval`, `dontUseProxy="true"` if set | `cacheLimit` (number or `unlimited`), `encAutoDownload`, `ignoreComments`, `markAsRead`, `html5Extract`, `loadItemLink`, `alwaysShowInReducedMode` (only when true) |
| vfolder | | `matchType` any/all, `unreadOnly`, `totalCount`, child `<outline type="rule" text rule value additive="true|false">` |
| source | | `sourceType` (fl_*), subscription attributes; children to `feedlist_<id>.opml` |

**Import:** `type` attribute; if missing → feed when `xmlUrl` (also `xmlurl`, `xmlURL`) present, else folder; untrusted + missing type + URL starting `|` → skipped. Reads `id` (trusted; reassigned on clash), `title` falling back to `text`, `sortColumn`, `sortReversed`, `expanded`, `xmlUrl` (untrusted `|cmd` → `"unsafe command: …"`), `type` → format, `htmlUrl`, `filtercmd` (untrusted → unsafe), `updateInterval` (default -1), `dontUseProxy`, `cacheLimit`, `encAutoDownload`, `ignoreComments`, `markAsRead`, `html5Extract`, `loadItemLink`, `alwaysShowInReducedMode`; vfolder `matchType` (default any), `unreadOnly`, `totalCount`, rule children; source `sourceType` (unknown → dummy source keeping the id). Untrusted import: `/opml/head/title` names a new folder; fresh ids; immediate update. OPML source (`fl_opml`) reads `xmlUrl` and `title`→`description`→`text`; update interval 1 day.

## 4. Update pipeline
Objects: UpdateRequest (source, method, postdata, contentType, authValue, options, filtercmd, updateState, allowCommands); UpdateResult (final source, httpstatus, data, contentType, filterErrors, updateError, new updateState); UpdateJob (state PENDING/PROCESSING/FILTERING/FAILED/FINISHED); flow jobs (callback returns false to chain another request; WebDAV and Google Reader use them).

Concurrency: three pools (normal, priority, result) sized by `max-update-threads`; result callbacks marshalled to the main loop (DB not thread-safe); cancel by owner; `NO_FEED` jobs (favicons, enrichment) not counted in status.

Dispatch: `|cmd` → `/bin/sh -c` (only if allowCommands, else 403; timeout `LIFEREA_FEED_CMD_TIMEOUT` default 60 s → 504); `file://` or leading `/` → local file; `gopher://` → socket; `://` → HTTP. Filter: `.xsl` → XSLT; else `popen("cmd < tmpfile")`.

HTTP: proxy and no-proxy sessions (`dontUseProxy`); timeout 120 s, idle 30 s; UA `Liferea/<ver> (Android 14; Mobile; https://lzone.de/liferea/) AppleWebKit (KHTML, like Gecko)`, overridable by `LIFEREA_UA`, randomized by `LIFEREA_UA_ANONYMOUS`. Headers: If-Modified-Since, If-None-Match, `A-IM: feed` (when either present), fixed Accept, Authorization, per-feed Cookie, DNT/Sec-GPC, Accept-Language. Basic auth via URI userinfo. 304 keeps ETag/Last-Modified; Cache-Control max-age − Age → `_maxAgeMinutes`; 429 blocks host for Retry-After (default 300 s); 301/308 update the source URL; 401 → auth dialog; 410 → discontinued.

Intervals: effective = 0 if user setting is -2 or 0; else max(feed minimum, user interval) if user >0; else max(feed minimum, `default-update-interval`) if >0; else 0. Feed minimum = max(maxAge, ttl, syn). `subscription_can_update_now` waits for the feed minimum unless the last error was NET or AUTH.

Favicons (monthly after a successful update): candidates = `icon` metadata, homepage, source parent path, `/favicon.ico` at homepage root / source dir / source root; HTML candidates searched for icons in order large icon, apple-touch, msapplication tile, mask-icon, other sizes, favicon; max 10 URLs; saved as PNG. Blogroll link discovered here too.

`auth.c`, `download.c` delegate to plugins. `net_monitor.c`: NetworkManager `StateChanged` (relaxed by `intranet-connectivity`); signals online-status-changed, proxy-changed.

## 5. Parsing
`feed_parse`: strict XML parse (no recover; HTML entities from `dtd/html.ent`) plus lenient HTML parse → XML handlers rss, atom; text handler gopher only if XML failed → if none matched, auto-discovery (≤5 tries; first `<link rel=alternate type=atom/rss/rdf/text xml>` becomes the source and is re-fetched; blogroll too) → HTML handlers ldjson, html5 (run even after XML success) → error DISCOVER if it looks like HTML.

**RSS 0.9x/1.0/1.1/2.0** channel: title, link→homepage, description, pubDate/lastBuildDate→contentUpdateDate, ttl, category, image/url→imageUrl, textInput, copyright, webMaster→webmaster, language, managingEditor, generator→feedgenerator, publisher→webmaster, author, comments→commentsUri. Item: `rdf:about`→id+link, pubDate (RFC822), enclosure (url/type/length), guid (isPermaLink→link), title (unhtmlized), link, description (escaped HTML→XHTML), source→realSourceUrl/realSourceTitle.

**Atom 1.0** entry: author, category, content, contributor, id (=validGuid), link (alternate/none→link; self only if no link; replies→commentFeedUri; enclosure; related/via→metadata), published (time+pubDate), rights, summary, title, updated (time only if no pubDate; contentUpdateDate). Feed: author, category, contributor, generator, icon, id, link, logo→imageUrl, rights, subtitle→description, title, updated.

Namespace handlers, found by URI then by **prefix** (all RSS+Atom except itunes RSS only):
| NS | Extracts |
|---|---|
| dc | date→time, title→title; creator, subject→category, description, publisher, contributor, language, rights→copyright; channel dc:title→feedTitle |
| content | encoded→description (longest wins) |
| slash | section, department, comments |
| syn | updatePeriod (hourly=60…yearly), updateFrequency |
| admin | errorReportsTo, generatorAgent→feedgeneratorUri |
| cc / creativeCommons | license |
| wfw | commentRss→commentFeedUri |
| itunes | item author, summary→description, image→mediathumbnail, keywords→category; channel summary/subtitle→description if none, category, image→imageUrl |
| trackback | about→related |
| georss | point |
| source | blogroll |
| media | below |

**YouTube / `ns_media.c`:** liferea registers only `http://www.rssboard.org/media-rss`; YouTube's `http://search.yahoo.com/mrss/` works only via the `media` prefix fallback — Crea registers it explicitly. `media:group`/`media:community` walked recursively. `media:content` → enclosure (url, type, fileSize, width, height; relative URL prefixed with homepage+"/"; gravatar → `gravatar`; skipped if URL already in description). `media:thumbnail@url` → `mediathumbnail` (last wins; size dropped). `media:description` → `mediadescription` (HTML type: escaped unless well-formed). `media:starRating` → count/avg/max; `media:statistics` views/favorites (ignored when "0"). Ignored: `media:title`, `media:player`, `yt:*`. YouTube entries have no content/summary → empty description; liferea shows the thumbnail with the description only as `alt`. **Crea must show thumbnail and description text** (AGENT.md).

Other: ldjson (`<script type=application/ld+json>`: Event/MusicEvent → items; WebPage → name, url, logo); html5 (≥3 `<article>` with h1–h5: `time@datetime`, first `a@href` = link and id, first heading = title, body); gopher (type-0 lines → items, max 25; forces html5Extract).

Support: `html.c` (auto-discovery with `<base>` and relative URLs, blogroll regex, favicon discovery, fallback dirty link search); `date.c` (ISO8601 via GDateTime then manual; RFC822 manual, 2-digit year >68 → 19xx, named TZ table; formatting; `date_format_rfc822_en_gmt`); `xml.c` (`xhtml_extract` modes, `xhtml_is_well_formed`, `xhtml_strip_dhtml`, unhtmlize/unxmlize, XPath, entities).

## 6. Rules and search folders
| Rule id | Matches |
|---|---|
| exact | title or description |
| exact_title | title |
| exact_desc | description |
| exact_author | author or creator |
| unread | unread (no value) |
| flagged | flagged (no value) |
| enclosure | has enclosure (no value) |
| podcast | `audio/*` enclosure (no value) |
| category | category, exact, case-sensitive |
| feed_title | parent node title |
| feed_source | parent subscription URL |
| parent_folder | title of folder above the item's feed |
Text rules: case-folded substring; single quotes stripped from values. Non-additive = negated. `vfolder_loader` scans items 100 at a time into `search_folder_items`; every item update re-checks all vfolders. `itemlist.c`: `folder-display-children`, `folder-display-hide-read` (adds unread rule), vfolder rules + `unreadOnly`, deferred hiding per `defer-delete-mode`, duplicate suppression. `item_state.c`: changes go through node source (remote sync) → DB → vfolder counters → UI → node counters; marking read marks same-guid items read. `item_history`: back/forward, max 250.

## 7. Remote node sources
Vtable: login state machine, action queue, item mark read / flag, add/remove subscription and folder, convert-to-local.
| Source | Provides |
|---|---|
| Google Reader API (`fl_google_reader`, `fl_miniflux`) | ClientLogin token, JSON subscription list, stream contents via `json_api_mapper`, queued edit-tag/subscribe/label actions with token step, item state sync, reparent via labels |
| TheOldReader (`fl_theoldreader`) | Google Reader clone; folders from categories |
| Reedah (`fl_reedah`) | Google Reader clone; 10-min quick update |
| TT-RSS (`fl_ttrss`) | JSON POST `/api/`: login (sid), getFeeds/getCategories, getHeadlines, updateArticle, subscribe/unsubscribe; `ttrss-feed-id` metadata |
| WebDAV (`fl_webdav`) | `<base>/Liferea Sync/` with `index.json`, `<id>/node.json` (newest wins), `<id>/state.json` (union, read/flag never cleared); MKCOL/PUT/GET Basic auth; `feed-id` metadata; upload delays 30 s feeds / 5 s state |
| OPML (`fl_opml`) | read-only list from remote OPML URL or file |
| Dummy | placeholder for unknown types |
`json_api_mapper`: id, title, link, description, updated, author, read, flag, `negateRead`, xhtml flag, callback for the rest.

## 8. Misc
- `comments.c`: fetch `commentFeedUri` on demand, parse as feed, cache JSON `{items:[…],status}` in `commentFeedJson`.
- `social.c`: bookmark sites with `{url}`/`{title}` placeholders (blogmarks, digg, diigo, Facebook, Google Bookmarks, Instapaper, Linkagogo, Linkroll, netvouz, Reddit, Twitter); setting `social-bm-site`.
- `browser.c`: external browser; `manual` runs `browser` command with `%s` (appended if missing).
- `browser_history.c`: back/forward URLs.
- `dbus.c`: `org.gnome.feed.Reader` at `/org/gnome/feed/Reader`: Ping, SetOnline(b), Subscribe(s), GetUnreadItems, GetNewItems, Refresh.
- `common.c`: paths, URI escape/sanitize, `common_build_url`, string helpers, text direction.
- `node_to_json`, `item_to_json`, `feedlist_to_json`: the JSON contract for `htmlview.js`; keep field names.

## 9. Tests to port (`src/tests/`)
parse_date (19 RFC822/ISO8601 cases), parse_uri (13), parse_xml (XPath, DHTML strippers), parse_html (17: auto-discovery, `<base>`, broken tags, `|` RCE, blogroll), parse_rss (feed1, RCE), parse_atom (alternate vs self), parse_enclosure (16: discovery, legacy and JSON formats), rule, subscription (interval table, gating), update (network: mock in Crea; local file; 301/308/404/410; scripts and filters ok/fail/missing/not-allowed), net (Retry-After), favicon (tc1–tc6 candidates), social, itemlist, google/reedah/theoldreader/ttrss sources (mock HTTP server), webdav (15 cases). Data: `test-feed-script.sh`, `test-feed-script-fail.sh`, `test-atom.xml` (manual).

## Gotchas
**Compatibility:** `node.type` INTEGER column holds text; µs poll times vs s item dates; feed outlines use `type="rss"`/`"atom"`/… and `type=""` must map to feed; `newsbin_export` writes no flags; per-feed settings only in OPML; ids never contain `z`.

**Liferea bugs (fix and record):** cookies cleared on every successful update; Sec-GPC tied to do-not-track, do-not-sell unused; 429 host table key comparison broken; Cache-Control integer division; syn interval = frequency*period (should be period/frequency) and monthly = 30*7*24*60; `CACHE_DISABLE` behaves as unlimited; anyMatch ignores negation; hide-read for search folders reads garbage; item history size limit removal broken; gopher enrichment never runs and errors hang the job; favicon `svg+xml` regex unescaped `+`; startup cleanup query on nonexistent column; OPML source XPath built by interpolation; ldjson/html5 run after XML success.

**Easy to miss:** longest description wins; register Yahoo MRSS URI; strict XML parse and `valid=false` blocks item updates; DB and callbacks main-thread only in liferea (Crea: single DB writer); commands via `/bin/sh -c` (needs a cross-platform strategy); untrusted `|command` must stay neutralized as `"unsafe command: …"`; credential storage, downloads, notifications, tray are plugins.
