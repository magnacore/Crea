# Liferea 2.0.4 TT-RSS source (`fl_ttrss`): behaviour reference

Extracted from `liferea/src/node_sources/ttrss_source*.c` and `src/tests/ttrss_source.c` for the port. Paths relative to `liferea/src/`.

JSON helpers (`json.c`): `json_get_int` → 0 for missing keys **and for strings**; `json_get_bool` → FALSE for missing and for strings, numbers true when non-zero; `json_get_string` → null for missing or non-string.

## 1. Registration (`ttrss_source.c:344-365`)
- id `fl_ttrss`, name "Tiny Tiny RSS", addInfo "Please provide your TinyTinyRSS instance and credentials.", no url → generic dialog shows the server entry.
- Capabilities: DYNAMIC_CREATION | CAN_LOGIN | ITEM_STATE_SYNC | WRITABLE_FEEDLIST | ADD_FEED | CONVERT_TO_LOCAL (no ADD_FOLDER, HIERARCHIC, REPARENT).
- `source_new`: maps `folderToCategory` (folder node id → category id); sets root `updateInterval = -1` on every load (bug B15). Registers metadata `ttrss-feed-id` (TEXT).
- Generic creation dialog: name (prefilled with type name), server, user, password → `node_new("source")`, `node_source_new(node, type, url)`, title, `subscription_set_auth_info`, `feedlist_node_added`, `node_source_update(node, 0)` (flags 0: a wrong password gives AUTH_FAILED, not a prompt).

## 2. Login (`ttrss_source.c:75-144`)
- POST `<origSource>/api/` (no normalisation: trailing slash doubles), `Content-Type: application/json; charset=utf-8`, body `{"op":"login", "user":"…", "password":"…"}` (printf, no escaping: bug B1), root's updateOptions (HTTP auth via URI userinfo), flags | NO_FEED.
- Response: not 200 / no data → "Login request failed with HTTP error %d"; bad JSON → "Invalid JSON returned on login!"; `content.error` string → that text; `content.session_id` → token, ACTIVE, then `subscription_update(root, flags)`; else "No session_id found in response!\n<body>". `api_level`, `seq`, `status` ignored.
- Error path: `updateError` = message; AUTH_CHALLENGE when PRIORITY_HIGH (opens credentials dialog), else AUTH_FAILED (`available=FALSE`).
- State machine (`node_source.c`): NONE 0, IN_PROGRESS 1, ACTIVE 2, AUTH_FAILED 3, AUTH_CHALLENGE 4, MIGRATE 5. `ensure_login`: FAILED/CHALLENGE skip unless PRIORITY_HIGH (then reset to NONE); NONE + CAN_LOGIN → IN_PROGRESS + login, skip; IN_PROGRESS skip. ACTIVE sets available, AUTH_FAILED clears it, every change → node was updated. Token set once per process (assert); no re-login (bug B2). `subscription_can_be_updated` refuses any node under a CAN_LOGIN source unless ACTIVE.

## 3. Feed list update
- Manual: `node_source_update(root, flags)` → ensure_login → `subscription_update(root)`. Timer (10 s tick): `node_source_auto_update(root, 0)`; root interval -1 → global default (default 0 → never automatically). **Children are never auto-updated on their own**: only through the list callback.
- **getFeedTree** (root subscription prepare/process, `ttrss_source_feed_list.c:280-390`): POST `{"op":"getFeedTree", "sid":"…", "include_empty":"true"}` with root's updateState/options. Generic result handling first (≥400 → NET error, unavailable, 401 auth dialog, 410 discontinued, processing skipped). Process: bad JSON → nothing; no `content.categories.items[]` → `available=FALSE`, stop. Else merge categories recursively: elements with `bare_id > 0` and a `name`; `type=="category"` → `node_source_find_or_create_folder(parent, "<id>", name)`; with `items` → `folderToCategory[folder.id]=id` and recurse. Then getFeeds.
- `node_source_find_or_create_folder(parent, id, label)`: null id → root; node id `<typeId>-folder-<id>` (global: bug B10); create, title, append to parent, imported; existing folders never renamed or reparented.
- **getFeeds** (`:207-227`): POST `{"op":"getFeeds", "sid":"…", "cat_id":"-3", "include_nested":"true"}`. Callback: 200 + data: bad JSON → continue to child update; `content` not array → `available=FALSE`, stop (no child update); else per element with `feed_url` string: `cat_id > 0` → category "<cat_id>" else root; `merge_feed(root, feed_url, title, id, find_or_create_folder(root, category, NULL))`. Then remove vanished nodes, export OPML, `available=TRUE`. Non-200 → `available=FALSE` (children still updated: bug B20). Then every child feed `node_update_subscription(child, 0)`.
- **merge_feed**: find by `subscription.source`; new → feed node (random id), title, `subscription_new(url)`, child subscription type, metadata `ttrss-feed-id`=id, append to folder or root, imported, update (RESET_TITLE | PRIORITY_HIGH), favicon from the real URL. Existing → move to the folder if the parent differs (local, not pushed); title and feed id never updated (bug B18).
- **Removal** (recursive): folder → children first, then removed if empty (empty categories are created then dropped each sync); feed kept only if some element's `feed_url == subscription.origSource`.

## 4. Headlines (`ttrss_source_feed.c`)
- Prepare: no `ttrss-feed-id` → node deleted locally (bug B14), abort. POST `{"op":"getHeadlines", "sid":"…", "feed_id":"<id>", "limit":"<max>", "show_content":"true", "view_mode":"all_articles", "include_attachments":"true"}`. `limit`: cache default → `maxitemcount` (100); disabled/unlimited → "-1" (bug B4); else the limit. Child's updateState/options used (bug B13).
- Process: not 200 → unavailable; bad JSON → unavailable + parse error "Could not parse JSON returned by TinyTinyRSS API!"; `content` not an array → 0 items, available (bug B3). Per element: sourceId = int `id` as decimal; title (CR/LF → space, trimmed); link (only `/`, http, https, gopher); description = XHTML of `content` (empty → `<div></div>`); time = int `updated` (unix s); read = !bool `unread`; flagged = bool `marked`; `attachments[]` with `content_url` and `content_type` → enclosure (duration passed as length: bug B5). Not mapped: author, published, guid, … Merge with item-state sync: match by sourceId; changed only if read/flag differ; read only unread→read; flag takes remote; markAsRead option ignored.

## 5. Item state (`ttrss_source.c:285-339`)
- Flag: `{"op":"updateArticle", "sid":"…", "article_ids":"<sourceId>", "mode":"1|0", "field":"0"}`. Read: `… "mode":"0 when read, 1 when unread", "field":"2"}`. Local state applied at once; response only logged; one request per item (mark-all-read sends N).

## 6. Subscribe / unsubscribe
- Gate: logged in, else error "Login for '%s' has not yet completed! Please wait until login is done."
- Subscribe: category from the selected node (a node with a subscription → its parent) via `folderToCategory`, else 0. `{"op":"subscribeToFeed", "sid":"…", "feed_url":"…", "category_id":N, "login":"…", "password":"…"}` (unquoted int; NULL credentials print "(null)": bug B6). Returns NULL (no local node). Callback: not 200 → "TinyTinyRSS HTTP API not reachable!"; body without `"code":1` → "TinyTinyRSS subscribing to feed failed! Check if you really passed a feed URL!"; else full list reload.
- Unsubscribe: needs `ttrss-feed-id` (else nothing); `{"op":"unsubscribeFeed", "sid":"…", "feed_id":"<id>"}`; not 200 → "TinyTinyRSS HTTP API not reachable!"; body without `"status":0` → "TinyTinyRSS unsubscribing feed failed!"; else local removal. Folders: crash (bug B8).
- No add folder, no reparent (local moves are undone by the next sync), no logout; removing the source drops the OPML cache and DB rows only. Convert to local: root becomes a folder, children plain feeds of their real URLs.

## 7. Tests (`tests/ttrss_source.c`)
Fake `/api/` server: non-object body → 400; `failOp` → 500; login user/pass → `{"seq":0,"status":0,"content":{"session_id":"testsession","api_level":8}}` else 200 `{"…","status":1,"content":{"error":"LOGIN_ERROR"}}`; wrong sid → NOT_LOGGED_IN. Remote: categories myfolder=1, otherfolder=2; feed "feedN" id N, URL `http://example.com/feedN`, title "Feed feedN". getFeedTree returns both categories with their feeds; getFeeds `[{"feed_url","title","id","cat_id"}]`; getHeadlines `[{"id":N01,"unread":!markRead,"marked":false,"updated":1767225600,"title":"One","link":"http://localhost/1","feed_id":"N","content":"Content"}]`; subscribeToFeed adds `http://example.com/<rest>` → `{"status":{"code":1}}`; unsubscribeFeed removes "feed"+id → `{"status":"OK"}`.

| # | Case | Expected |
|---|---|---|
| 1 | login, empty remote | ACTIVE, token "testsession", root available, no children (empty categories dropped) |
| 2 | wrong password | AUTH_FAILED, unavailable, no token, no getFeedTree, no feed |
| 3 | login HTTP 500 | AUTH_FAILED, no token |
| 4 | feed1 in myfolder | parent folder "myfolder", title "Feed feed1", `ttrss-feed-id` "1", 1 item, unread |
| 5 | feed1 without folder | parent is root |
| 6 | getFeedTree 500 | ACTIVE, feed1 never created |
| 7 | remote read | 0 unread |
| 8 | feed added remotely, update | feed1 with items in myfolder |
| 9 | moved remotely to otherfolder, then to no folder | follows |
| 10 | feed1 dropped, feed2 added at root | feed1 gone, feed2 present, folder `fl_ttrss-folder-1` gone |
| 11 | add subscription feed2 | subscribeToFeed sent; feed2 appears with id "2" |
| 12 | remove feed1 | unsubscribeFeed with `"feed_id":"1"`; feed1 gone |
| 13 | mark read | read at once; updateArticle with `"article_ids":"101"`, `"sid":"testsession"`; DB all read |

## 8. Bugs to fix and record
B1 no JSON escaping; B2 no re-login on session expiry; B3 error object → available with 0 items; B4 limit "-1"; B5 attachment duration as length; B6 "(null)" credentials; B7 substring status matching, code 0 (already subscribed) reported as failure; B8 removing a folder crashes; B9 dead `categories` map; B10 global folder ids shared across accounts, folders never renamed/moved; B11 categories without `items` unmapped; B12 add matches `source`, removal `origSource` (a redirect duplicates feeds); B13 headlines without the root's HTTP auth, with the child's validators; B14 feeds without id deleted locally; B15 root interval forced to -1; B17 one request per item; B18 remote title changes ignored; B19 subscribe reload dropped while updating; B20 inconsistent child updates on getFeeds failures; B21 folder with NULL title; markAsRead option ignored; new feed queued twice.
