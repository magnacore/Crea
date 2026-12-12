# Liferea 2.0.4 WebDAV Sync (`fl_webdav`): behaviour reference

Extracted from `liferea/src/node_sources/webdav_source*.c` and `src/tests/webdav_source.c` for the port. `ws` = `webdav_source.c`, `wf` = `webdav_source_flows.c`, `wfl` = `webdav_source_feed_list.c`, `t` = the tests.

## 1. Registration (`ws:482-509`)
- id `fl_webdav`, name "WebDAV Sync", addInfo "Setup a synchronization using WebDAV. Please check your WebDAV provider documentation for the exact URL.", no url (dialog shows the server entry).
- Capabilities: DYNAMIC_CREATION | CAN_LOGIN | WRITABLE_FEEDLIST | ADD_FEED | ADD_FOLDER | HIERARCHIC_FEEDLIST | CONVERT_TO_LOCAL (no ITEM_STATE_SYNC, REPARENT).
- Source subscription type: prepare (index URL) / process (merge). **Child feeds are plain feeds** fetched from their own URLs.
- Generic creation dialog (name, server, user, password) as for other sources; `node_source_update(node, 0)`.
- Constants: collection `Liferea Sync`; lazy (node.json) delay 30 s; state delay 5 s; remote id metadata `feed-id`; tests use 200 ms delays.

## 2. Remote layout
- Base = root `origSource`; empty → unavailable (bug B1). Trailing `/` stripped; collection = `<base>/Liferea%20Sync`.
- URLs (ids **unescaped**: bug B6): collection `<col>/`, `<col>/index.json`, feed dir `<col>/<id>/`, `<col>/<id>/node.json`, `<col>/<id>/state.json`. Only feeds get directories; folders live only in the index. No PROPFIND.
- Remote id of a feed: subscription metadata `feed-id` if non-empty, else the local node id.
- **index.json** `{"nodes":[…]}` depth-first pre-order of folders and feeds: `type` ("folder"|"feed"), `id` (folder: node id; feed: remote id), `parent` (parent folder node id; omitted at the source root), `title`, `source` (feeds: current source), `feed_mtime`, `state_mtime` (feeds: int64 unix s, else 0). Example: `{"nodes":[{"type":"folder","id":"kxqzpre","title":"News"},{"type":"feed","id":"abcdefg","parent":"kxqzpre","title":"Example","source":"https://example.com/feed.xml","feed_mtime":1767225600,"state_mtime":1767225605}]}`. Bootstrap writes `{"nodes":[]}`.
- Index parser: invalid when NULL, not JSON, root not object, neither `nodes` nor legacy `feeds`, or not an array; `nodes` wins. Non-object elements skipped; `id` required; `type` default "feed"; `parent`, `title`, `source` optional; mtimes default 0. Order kept.
- **node.json** `{"node": node_to_json(node), "items": [item_to_json…]}`; the reader uses only `node.source` (required), `title`, `id` (flat object accepted too); **items never read** (bug B22).
- **state.json** `{"<sourceId>":{"read":bool,"flagged":bool},…}` for every item with a non-empty sourceId (GUID).

## 3. Login and auth
- Basic auth: root username non-empty → `Authorization: Basic base64(user:pass)` preemptive on MKCOL/PUT/DELETE and node/state GETs. The periodic index GET has no preemptive header (URI userinfo + challenge: bug B17).
- State machine as in `node_source.c` (see TT-RSS reference). NONE → IN_PROGRESS → login = **bootstrap flow** with the caller's flags; ACTIVE → `subscription_update(root)` = index GET.
- **Bootstrap**: `MKCOL <col>/` → 401: auth failed (CHALLENGE when PRIORITY_HIGH, else FAILED); not 2xx/405: error, AUTH_FAILED; 2xx/405: clear error, ACTIVE, `GET index.json` → 401: as above; 404: PUT the local index (`application/json`) then callback with the empty index; other non-2xx/3xx: error, stop (no update: bug B19); 2xx/3xx: callback(data). Callback: a non-empty valid index merges **folders only** (an empty one is not merged, to keep local folders); then `subscription_update(root, 0)` (index fetched twice: bug B20).
- Errors (`webdav_flow_set_error`): unavailable; error AUTH for 401 else NET; httpErrorCode; httpError text (status 0 → "The update request was cancelled").

## 4. Download on update
- Index GET via the root subscription (conditional GET with stored ETag/Last-Modified). Generic handling first: 304 → available, **handler not called** (no child updates: bug B14); ≥400 → NET error, 401 generic auth dialog.
- Handler: invalid index → unavailable, error XML. Then:
  1. **Remote deletions**: feeds whose remote id was in the previous index (`knownRemoteIds`, memory only: bug B9), is no longer, and has no pending node.json upload → removed locally. Then remember the new ids.
  2. **Folders** in index order: resolve parent recursively (no parent / unknown / cycle → root); find by node id (**global**: bug B7); a non-folder with that id → skip; missing → new folder with that id, title (or id), appended; existing → rename if title differs, move if parent differs. Sibling order never synced.
  3. **Feeds**: local = by remote id within the source. `feed_mtime > 0` clears INITIAL_IMPORT. Unless a node upload is pending, `GET node.json` if `feed_mtime <= 0 || > known feed mtime`; unless a state upload is pending, `GET state.json` if `state_mtime <= 0 || > known state mtime`.
  4. Top-level feeds still INITIAL_IMPORT (not recursive: bug B8) → mark both dirty.
  5. No pending GETs → finalize.
- node.json 200: parent from the index entry; find by remote id, else global node id (bug B7), else by URL in the source; missing → new feed (title from JSON), update (RESET_TITLE | PRIORITY_HIGH); different parent → move; title/URL of existing feeds never updated (bug B21). Write `feed-id`; remember feed mtime. No `source` → error. 304/404 ignored; other statuses → error.
- state.json 200 for a known node: for each local item whose sourceId is a key: unread + `read` true → read; unflagged + `flagged` true → flagged. **Never cleared** (sticky union). Remember state mtime (even with no items yet: bug B10). Applying remote state re-uploads state (echo: bug B11).
- Finalize: remove empty local folders not in the index (bug B24); without errors PUT the index (every poll: bug B13); available = no error; without errors and without UPDATE_ONLY_LIST → auto-update child feeds (only here).

## 5. Upload
- Triggers: feed list node-updated (folder → immediate index PUT; feed → items dirty + feed dirty; counter changes count too: bug B3); item read/flag change (applied locally, items dirty); add/remove hooks; initial import.
- Trailing debounce per node: feed dirty → 30 s timer; items dirty → 5 s timer. Fired → upload flow (node only, or state only).
- Upload flow (node exists, is a feed, remote id non-empty): `MKCOL <col>/<id>/` (2xx/405 ok) → `PUT node.json` or `PUT state.json` (200-399 ok; dirty bits and mtime = now set **before** success: bug B4) → `PUT index.json` (result ignored). 401 → AUTH_FAILED; other errors → error, no retry. No If-Match: last writer wins (bug B12).
- DELETE `<col>/<id>/` (result logged).

## 6. Hooks
- add_subscription: new feed "New Subscription" where new nodes go, update (RESET_TITLE | PRIORITY_HIGH), mark dirty, PUT index; remote id = node id.
- add_folder: new folder, PUT index.
- remove_node: collect remote ids of feeds below, remove locally, PUT index, DELETE each feed directory.
- No reparent hook: local moves upload via node-updated (folders immediately, feeds after 30 s); remote clients apply a feed move only when `feed_mtime` increases.
- All hooks require ACTIVE (else "Login for '%s' has not yet completed! Please wait until login is done.").

## 7. Tests (`tests/webdav_source.c`)
Fake WebDAV under `/dav/` (Basic `user`/`pass` required, else 401 with `WWW-Authenticate: Basic realm="test"`): MKCOL 405 existing / 409 missing parent / 201; PUT 409 missing parent / 204 existing / 201; DELETE 204 / 404; GET 200 `application/json` / 404 (index 404s counted). Fail and delay hooks per method+path. Static feed `/feeds/test.atom` with entry `urn:1`. Remote mtime starts at now + 1000 s. Source URL `http://127.0.0.1:port/dav`.

| # | Case | Expected |
|---|---|---|
| 1 | empty local and remote | ACTIVE, available, MKCOL sent with auth, collection exists, index with `nodes` |
| 2 | remote feeds imported (folder1, feed1 in it) | folder `folder1` exists; feed gets items; parent folder1 |
| 3 | local feeds uploaded (`localfeed`) | `localfeed/node.json` within 5 s; dir exists; index lists it |
| 4 | wrong password | AUTH_FAILED; collection not created; error AUTH, 401, httpError set |
| 5 | login retried only when manual | auto update: still failed, no requests; high-priority update: ACTIVE, error none |
| 6 | MKCOL 500 | AUTH_FAILED; unavailable; error NET, 500 |
| 7 | slow index upload (PUT delayed 500 ms) | index exists; only one index 404 |
| 8 | remote feed added | feed with items at the root |
| 9 | local feed added | node.json and state.json uploaded; index lists it; node.json has the URL |
| 10 | remote feed moved (mtime bumped) | local parent follows |
| 11 | local feed moved | index shows the new parent, not the old |
| 12 | remote feed removed | removed locally; not re-uploaded; its folder stays |
| 13 | remote folder removed (with its feed) | both gone locally; other folder stays; index lacks it |
| 14 | local feed removed | index lacks it; directory DELETEd; stays gone after an update |
| 15 | local folder removed | index lacks folder and feed; feed directory DELETEd; stays gone |

## 8. Bugs to fix and record
B1 empty base URL crashes later; B3 every counter change re-uploads node.json; B4 dirty bits/mtimes before success, no retry; B5 uploads before login; B6 unescaped ids in URLs (path traversal); B7 global id lookups move nodes from other sources; B8 initial import not recursive; B9 mtimes and known ids lost on restart (remote deletions while closed resurrected); B10 state mtime stored with no items; B11 sticky union and echo upload; B12 last writer wins; B13 index PUT every poll; B14 no child updates on 304; B15 one bad node.json blocks sync forever; B16 dead 401 branches; B17 index GET without preemptive auth; B18 offline at startup → AUTH_FAILED forever; B19 no initial sync after a failed bootstrap GET/PUT; B20 index fetched twice; B21 remote renames/URL changes of feeds ignored; B23 remote folder rename not saved; B24 new local folders deleted before their index lands; B25 second-resolution clocks; B26 redirect rewrites the base URL; B27 DELETE after index PUT, failures ignored; B28 DnD between two WebDAV sources; B29 duplicate GUID keys; B30 `feed-id` not saved explicitly; B31 Sec-GPC tied to do-not-track.
