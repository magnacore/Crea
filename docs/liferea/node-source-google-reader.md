# Liferea 2.0.4 Google Reader API family: behaviour reference

Extracted from `liferea/src/node_sources/google_*.c`, `theoldreader_*.c`, `reedah_*.c`, `json_api_mapper.c` and the tests, for the port.


Paths are relative to `liferea/src/`; line numbers are real file lines.

---

## 1. Source types

Shared facts for all four:
- They all use the **generic "new_node_source" dialog**; none sets `source_create` (node_source.c:402-420).
  - The name field is prefilled with `type->name` and the label shows `type->addInfo` as markup.
  - If `type->url` is set, the server field is set to it. Otherwise the server field is shown for the user to fill in.
- On OK (node_source.c:361-385): `node_new("source")`, `node_source_new(node,type,url)`, title=name, `subscription_set_auth_info(user,pass)`, `feedlist_node_added`, `node_source_update(node,0)`.
- None defines `add_folder`, `source_delete`, `source_free` or `source_create`.
- Removing the source only deletes it locally: DB rows and the OPML cache. Nothing is removed on the server (node_source.c:762-782).
- Capability bits (node_source.h:72-84): IS_ROOT=1, DYNAMIC_CREATION=2, WRITABLE_FEEDLIST=4, ADD_FEED=8, ADD_FOLDER=16, HIERARCHIC=32, ITEM_STATE_SYNC=64, CONVERT_TO_LOCAL=128, GOOGLE_READER_API=256, CAN_LOGIN=512, REPARENT_NODE=1024.
- Registration order, which is also the dialog row order among dynamic types (node_source.c:154-169): default, dummy, opml, google, reedah, ttrss, theoldreader, webdav, then miniflux.

| Type | id | name | addInfo (markup) | url (dialog prefill) | serverUrl (API base) | capabilities |
|---|---|---|---|---|---|---|
| Google Reader API (google_source.c:260-281) | `fl_google_reader` | "Google Reader API" | "Please enter the details of the new Google Reader API compatible subscription." | NULL, so the user enters it (e.g. `http://localhost:8088`) | NULL; uses the subscription URL | DYNAMIC_CREATION\|CAN_LOGIN\|WRITABLE_FEEDLIST\|ADD_FEED\|ITEM_STATE_SYNC\|CONVERT_TO_LOCAL = **718** |
| Miniflux (node_source.c:164-169) | `fl_miniflux` | "Miniflux" | same as Google | same as Google | same as Google | 718 |
| TheOldReader (theoldreader_source.c:248-274) | `fl_theoldreader` | "TheOldReader" | `Please provide your <a href='https://theoldreader.com'>TheOldReader</a> account credentials.` | `https://theoldreader.com/reader` | `https://theoldreader.com` | 718 \| GOOGLE_READER_API \| REPARENT_NODE = **1998** |
| Reedah (reedah_source.c:210-234) | `fl_reedah` | "Reedah" | `Please provide your <a href='https://reedah.com'>reedah.com</a> account credentials.` | `https://www.reedah.com/reader` | `https://www.reedah.com` | 718 \| GOOGLE_READER_API = **974** |

Miniflux is a `memcpy` of Google's `nodeSourceType` with only `name` and `id` changed. Everything else is shared with Google: callbacks, subscription types and addInfo.

Callbacks per type:
- **Google/Miniflux:** `source_new`, `source_login`, `item_set_flag`, `item_mark_read`, `add_subscription`, `remove_node`; `source_type_init`=NULL.
  - `feedSubscriptionType` = googleSourceFeedSubscriptionType (google_source_feed.c:296).
  - `sourceSubscriptionType` = googleSourceOpmlSubscriptionType (google_source_feed_list.c:222).
- **TheOldReader:** the same set plus `reparent_node`.
  - `source_type_init` registers metadata type `"theoldreader-feed-id"` as TEXT (theoldreader_source.c:144-148).
- **Reedah:** the same set as Google.
  - `source_type_init` registers `"reedah-feed-id"` (reedah_source.c:147-151).
- **Google** relies on the generic `"feed-id"` metadata type, which `node_source_setup_root` registers (node_source.c:151).

**Source instance creation** (`node_source_new`, node_source.c:265-298), in this order:
1. Allocate the source with `loginState=NONE` and a new empty `actionQueue` GQueue.
2. If a URL is given, create the root subscription with it.
3. Import the cached child tree from `feedlist_<rootid>.opml` in the user data dir. The legacy fallback is `~/.cache/liferea/plugins/<rootid>.opml` (opml_source.c:43-47, 234-250).
4. Set the root subscription type to `sourceSubscriptionType` and every child FEED's type to `feedSubscriptionType`.
5. Set every child's `syncState = NODE_SYNC_STATE_INITIAL_IMPORT` (bit 4).
6. Call `type->source_new`.
7. Only if the GOOGLE_READER_API capability is set, run `google_reader_api_check` (asserts). This applies to TOR and Reedah only, not Google/Miniflux.

---

## 2. The `googleReaderApi` endpoint struct

Defined at google_reader_api.h:31-53; it is embedded as `nodeSource.api` (node_source.h:234).

Fields: `json` (gboolean), `login`, `login_post`, `unread_count`, `subscription_list`, `add_subscription`, `add_subscription_post`, `remove_subscription`, `remove_subscription_post`, `edit_tag`, `edit_tag_add_post`, `edit_tag_ar_tag_post`, `edit_tag_remove_post`, `edit_label`, `edit_add_label_post`, `edit_remove_label_post`, `token`.

**`google_reader_api_check`** (google_reader_api.c:26-42) only `g_assert`s that these are non-NULL: unread_count, subscription_list, add_subscription(+_post), remove_subscription(+_post), edit_label, edit_add_label_post, edit_remove_label_post, edit_tag, edit_tag_add_post, edit_tag_remove_post, edit_tag_ar_tag_post, token. It fills in no defaults. `login` and `login_post` are not checked. `google_reader_api_free` (44-63) frees every field (node_source.c:796).

**Google/Miniflux** (google_source.c:50-144). Here `S` = `node->subscription->source` at the time `source_new` runs, i.e. the URL the user entered, e.g. `http://host:8088`.
- `json = TRUE` (:68).
- `login` = `S/accounts/ClientLogin` (:77).
- `login_post` = `"service=reader&Email=%s&Passwd=%s&source=liferea&continue=" + S`. S is concatenated **into the format string** (:78).
- `subscription_list` = `S/reader/api/0/subscription/list?output=json` (:80).
- `unread_count` = `S/reader/api/0/unread-count?output=json&all=true&client=liferea` (:81). **Never used anywhere.**
- `token` = `S/reader/api/0/token` (:82).
- `add_subscription` = `S/reader/api/0/subscription/edit?client=liferea`; post `s=feed%2F%s&i=null&ac=subscribe&T=%s` (:89-90).
- `remove_subscription` = same URL; post `s=%s&i=null&ac=unsubscribe&T=%s` (:97-98).
- `edit_tag` = `S/reader/api/0/edit-tag?client=liferea` (:100).
  - add: `i=%s&s=%s%2F%s&a=%s&ac=edit-tags&T=%s&async=true` (:112)
  - remove: `i=%s&s=%s%2F%s&r=%s&ac=edit-tags&T=%s&async=true` (:126)
  - add+remove: `i=%s&s=%s%2F%s&a=%s&r=%s&ac=edit-tags&T=%s&async=true` (:139)
- `edit_label` = `S/reader/api/0/subscription/edit?client=liferea`; add `s=%s&a=%s&ac=edit&T=%s&async=true`; remove `s=%s&r=%s&ac=edit&T=%s&async=true` (:141-143).
- It also sets object data `"actionQueue"` (an unused second queue) and `"folderToCategory"` (hash folderNodeId → categoryId) (:53-57).

**TheOldReader** (theoldreader_source.c:48-84). `BASE` = `serverUrl + "/reader/api/0/"`; the trailing slash plus the `"%s/..."` templates produce a **double slash**.
- `json = TRUE`.
- `subscription_list` = `BASE/subscription/list?output=json`, i.e. `…/reader/api/0//subscription/list?output=json`.
- `unread_count` = `BASE/unread-count?all=true&client=liferea` (unused).
- `token` = `BASE/token`.
- `add_subscription` = `BASE/subscription/edit?client=liferea`; post `s=feed%2F%s&ac=subscribe&T=%s` (**no `i=null`**).
- `remove_subscription` = same URL; post `s=%s&ac=unsubscribe&T=%s`.
- `edit_tag` = `BASE/edit-tag?client=liferea`; the three edit-tag posts are identical to Google's.
- `edit_label` = `BASE/subscription/edit?client=liferea`; add `s=%s&a=%s&ac=edit&T=%s`; remove `s=%s&r=%s&ac=edit&T=%s` (**no `&async=true`**).
- No `login` / `login_post`; login uses the macros in the header.
- Object data: `"lastTimestampMap"` (unused) and `"folderToCategory"`.
- `node->subscription->updateInterval = -1` (:83). See bug B18.

**Reedah** (reedah_source.c:56-86). `BASE` as for TOR, with the same double slash.
- `json` stays **FALSE**.
- `subscription_list` = `BASE/subscription/list` (**no `?output=json`**).
- `unread_count` = `BASE/unread-count?all=true&client=liferea`.
- `token` = `BASE/token`.
- `add_subscription` post = `s=feed%2F%s&i=null&ac=subscribe&T=%s`.
- `remove_subscription` post = `s=%s&i=null&ac=unsubscribe&T=%s`.
- `edit_tag` posts are the same as Google's.
- `edit_label` posts have `&async=true`, as Google's do.
- Object data: `"lastTimestampMap"` (unused). There is no `folderToCategory`. `updateInterval = -1` (:85).

Per-feed URLs are not in the struct; see §5.

---

## 3. Login flow

**State machine** (node_source.c:300-348, 486-521). States: NONE=0, IN_PROGRESS=1, ACTIVE=2, AUTH_FAILED=3, AUTH_CHALLENGE=4, MIGRATE=5.

`node_source_set_state` does nothing if the state is unchanged. Side effects of entering a state:
- ACTIVE sets `node->available=TRUE`.
- AUTH_FAILED sets `available=FALSE`.
- AUTH_CHALLENGE opens `auth_dialog_new(root subscription, PRIORITY_HIGH)`.
- Every change calls `feedlist_node_was_updated`.

`node_source_ensure_login(node, flags)` is called by both `node_source_update` and `node_source_auto_update`:
- **AUTH_FAILED or AUTH_CHALLENGE:**
  - If `flags` lacks `UPDATE_REQUEST_PRIORITY_HIGH` (1<<1), return FALSE: automatic updates are skipped.
  - Otherwise set the state to NONE.
- **NONE** (all these types have CAN_LOGIN): set IN_PROGRESS, call `type->source_login(node, flags)`, return FALSE.
- **IN_PROGRESS:** return FALSE.
- Otherwise return TRUE.

`node_source_update` then calls `subscription_update(root->subscription, flags)`. `node_source_auto_update` calls `subscription_auto_update(root->subscription, 0)`, which applies an interval check. The default source runs auto-update every 10 s (default_source.c:66). `node_auto_update_subscription` does **not** recurse into a node source's children: they are only updated by the source's list processing.

`subscription_update` (subscription.c:346-392) has one special case. If `flags & PRIORITY_HIGH`, the subscription is the source root, and the state is AUTH_FAILED or AUTH_CHALLENGE, it calls `node_source_update(flags)` instead, which retries the login. `subscription_can_be_updated` (subscription.c:108-158) refuses any subscription whose source has CAN_LOGIN and `loginState != ACTIVE`, and also refuses when the subscription already has an `updateJob`.

`NODE_SOURCE_MAX_AUTH_FAILURES 3` (node_source.h:109) is **defined but unused**.

**Google/Miniflux request** (google_source.c:181-202):
- `POST api.login`, i.e. `S/accounts/ClientLogin`.
- updateState = root's; options = **NULL**, so no Basic userinfo.
- Body = `printf(api.login_post, username, password)`. Username and password are **not URI-escaped** (`// FIXME: uri encode`, :194). Result: `service=reader&Email=<user>&Passwd=<pass>&source=liferea&continue=<S>`.
- Job flags = `flags | UPDATE_REQUEST_NO_FEED` (1<<2, only used for statistics). user_data = the root pointer.

**TheOldReader request** (theoldreader_source.c:120-140, header .h:40-41):
- `POST serverUrl + "/accounts/ClientLogin"`.
- updateState **NULL**; options = **root updateOptions**. Because there is no authValue, net.c:347-348 puts user and password into the URI userinfo.
- Body `service=reader&Email=%s&Passwd=%s&source=liferea&continue=https://theoldreader.com`, with user and pass passed through `g_uri_escape_string(x, NULL, TRUE)`.

**Reedah request** (reedah_source.c:121-143, .h:42-43):
- `POST serverUrl + "/accounts/ClientLogin"`; updateState = root's; options NULL.
- Body `service=reader&Email=%s&Passwd=%s&source=liferea&continue=https://www.reedah.com`, escaped as for TOR.

**Escaping, which applies everywhere here.** `g_uri_escape_string(s, NULL, TRUE)` percent-encodes everything except the unreserved set `A-Za-z0-9-._~`. With `allow_utf8=TRUE`, valid non-ASCII UTF-8 is left **unescaped**. `Uri.EscapeDataString` encodes the same ASCII set but also encodes UTF-8, a minor divergence.

**POST encoding.** `Content-Type: application/x-www-form-urlencoded`, because `contentType` is NULL (net.c:370-374).

**Headers on every request** (net.c:376-412):
- `Accept: application/atom+xml,application/xml;q=0.9,text/xml;q=0.8,*/*;q=0.7`.
- `If-Modified-Since` / `If-None-Match` from the passed updateState, plus `A-IM: feed` when either is present.
- `Cookie` if the updateState has cookies.
- `Authorization: <authValue>` if set.
- If there is no authValue but options carry a username/password, those go into the URI userinfo.

**Response handling** (google_source.c:146-179; TOR theoldreader_source.c:86-118; Reedah reedah_source.c:88-119; the three are identical except as noted):
- Success requires `result->data != NULL && httpstatus == 200 && strstr(data, "Auth=")`. "Auth=" can appear anywhere, e.g. `SID=x\nLSID=y\nAuth=TOKEN\n`.
- Token = text after `Auth=` up to the first `'\n'`, or to the end. `'\r'` is not stripped.
- `node_source_set_auth_token(root, "GoogleLogin auth=" + token)` (node_source.c:339-348). It **asserts** that `authToken` was NULL, stores it and sets ACTIVE.
- Next:
  - Google: `if (!(job->flags & GOOGLE_SOURCE_UPDATE_ONLY_LOGIN /*1<<17*/)) subscription_update(root->subscription, job->flags)`. The flag is never set anywhere, so this always runs.
  - TOR and Reedah call `subscription_update` unconditionally.
  - All three then call `google_reader_api_edit_process(source)` to flush queued edits.
  - The flags passed on are the login job flags, which include NO_FEED.
- **Failure:** `node_source_set_auth_failed(root, job->flags & UPDATE_REQUEST_PRIORITY_HIGH)`.
  - With PRIORITY_HIGH (user-initiated): AUTH_CHALLENGE plus the auth dialog. On OK, ui/auth_dialog.c:41-46 sets the auth info and calls `subscription_update(root, PRIORITY_HIGH)`, which goes through `node_source_update`, then the reset to NONE, then a new login.
  - Without it: AUTH_FAILED, `available=FALSE`, and no further automatic attempts.
- There is no token refresh and no logout: once ACTIVE, the token is never replaced (bug B5).

---

## 4. Subscription-list sync

**Request.** Same for all three: google_source_feed_list.c:207-218, theoldreader_source_feed_list.c:226-237, reedah_source_feed_list.c:197-208.
- `GET api.subscription_list` with `Authorization: GoogleLogin auth=<token>`.
- The request starts as `subscription_update`'s GET of the root URL with root updateState and options; prepare replaces the URL. Conditional headers from the previous list response are therefore sent.

**Generic wrapper before any type processing** (`subscription_process_update_result`, subscription.c:256-343):
- 301/308 with a new URL: `subscription_set_source`.
- 304: `available=TRUE`, a "not changed" toast, **no type processing**, and therefore no child update.
- status ≥400 or no data: `error=FETCH_ERROR_NET`, `available=FALSE`.
  - 401 additionally sets `FETCH_ERROR_AUTH` and opens the auth dialog.
  - 410 marks the subscription discontinued.
- Afterwards: `updateJob=NULL`, the type's `process_update_result(subscription, result, flags)`, a monthly favicon update, updateState saved (lastPoll etc.), `db_subscription_update`, `db_node_update`, and `feedlist_new_items` plus `node_was_updated` if there was an error or new items.

### Google/Miniflux (google_source_feed_list.c:107-205)

- Bail out with no child update when:
  - data is NULL or status != 200: `available=FALSE`, `error=FETCH_ERROR_XML` (:115-120);
  - the JSON is invalid: same (:122-128);
  - the root has no `subscriptions` **array**: `available=FALSE`, error not set (:135-144).
- For each element of `subscriptions[]`, in server order:
  - Folder: walk `categories[]` (if it is an array) and take the **first** element having both a string `label` and a string `id`.
    - `folder = node_source_find_or_create_folder(root, label, label)`.
    - `folderToCategory[folder->id] = categoryId`.
  - If `url` is present, `google_source_merge_feed(root, url, title, id, folder)`; otherwise the entry is ignored (:186).
- **merge_feed** (:80-103): `node = feedlist_find_node(root, NODE_BY_URL, url)`, a recursive match on `subscription->source`.
  - **New node:** `node_new("feed")`, title = `title`, appended under folder-or-root (position -1), `subscription_new(url)`, type = feedSubscriptionType, metadata `"feed-id"` = `id` (e.g. `feed/123`). Then `feedlist_node_imported`, `subscription_update(node->subscription, RESET_TITLE|PRIORITY_HIGH)` and `subscription_icon_update`.
  - **Existing node:** `syncState &= ~INITIAL_IMPORT`, `node_set_title(title)`, `node_source_update_folder(node, folder ?: root)`. Feed-id is **not** updated (bug B12).
- **Removal pass** (:43-78), `node_foreach_child_data(root, check, array)` over a copied child list:
  - Folder: recurse into its children **first**, then remove the folder if it has no children.
  - Feed: if it has no `"feed-id"` metadata, it is **kept** (return). Otherwise it is kept only if some JSON element has `url == node->subscription->source` **and** `id == feed-id`; else `feedlist_node_removed`.
- Then `opml_source_export(root)` and `available=TRUE`.
- **Children:** `if (!(flags & NODE_SOURCE_UPDATE_ONLY_LIST /*1<<16*/)) node_foreach_child_data(root, node_update_subscription, 0)`.
  - `node_update_subscription` (node.c:174-187): for each node with a subscription where `subscription_can_update_now` holds (feed min interval, or in error), `subscription_update(flags=0)`, recursing into folders.
  - Feeds created moments earlier already have an updateJob, so they are skipped as "already being updated".

### `node_source_find_or_create_folder(parent, id, label)` (node_source.c:606-627)

- NULL id returns the root.
- Node id = `"<typeId>-folder-<id>"`, e.g. `fl_google_reader-folder-myfolder`, `fl_miniflux-folder-x`, `fl_theoldreader-folder-x`, `fl_reedah-folder-x`. All three callers pass the **label** as the id.
- Looked up globally with `node_from_id`. If absent: `node_new("folder")`, `node_set_id`, title = label, parent = given parent (appended), `feedlist_node_imported`, then `subscription_update(folder->subscription /*NULL*/, …)`, a no-op.

### `node_source_update_folder(node, folder)` (node_source.c:591-604)

- Returns silently unless the source is ACTIVE.
- `folder ?: root`. If the parent differs: `feedlist_node_was_moved(node, folder, -1, interactive=FALSE)`, which appends at the end and does **not** call `reparent_node`.

### Ordering and unread counts

Remote order (`sortid`) is ignored. New and moved nodes are appended. The `unread-count` endpoint is never requested.

### TheOldReader (theoldreader_source_feed_list.c:126-224)

- If `data && status==200`:
  - Valid JSON:
    1. **First** `drop_nodes_without_id` (:77-91): recursively remove every feed without `"theoldreader-feed-id"` metadata. Folders are not removed in this step.
    2. Array = `json_node_get_array(json_get_node(root,"subscriptions"))`, with no type guard (bug B10).
    3. For each element, the folder is the first category with a `label`. `id` is not required: `folderToCategory[folder->id] = g_strdup(id)`, which may be NULL.
    4. If `url` is present: `iconUrl` = `iconUrl`, with a `"//…"` prefix turned into `"https:…"`; then merge(url, title, id, htmlUrl, iconUrl, folder).
  - **merge** (:93-122):
    - New node: as in Google, but with metadata `"theoldreader-feed-id"`=id, `subscription_set_homepage(htmlUrl)`, and metadata `"icon"`=iconUrl if present.
    - Existing node: clear INITIAL_IMPORT, set title, set homepage, set icon, update folder. The id is not updated.
  - **Removal pass** (:42-75):
    - Folder: remove it if it has no children **before** recursing, then recurse (bug B9).
    - Feed: kept if any element has `g_str_equal(node->subscription->origSource, json "url")` **and** `node->title != "The Old Reader Sponsored Posts"`. The ids are **not** compared.
  - Then `opml_source_export` and `available=TRUE`.
  - Invalid JSON: `subscription->updateError = "Invalid JSON returned on TheOldReader request! >>>%s<<<"`; `available` is unchanged.
- Otherwise: `available=FALSE`, `error=FETCH_ERROR_NET`.
- **Children are updated in all cases** unless ONLY_LIST (:222-223), even after errors.

### Reedah (reedah_source_feed_list.c:118-195)

- Sets `subscription->updateJob = NULL` first, which is redundant.
- Valid JSON:
  - Array as for TOR, unguarded.
  - The data has **no `url`**. Each element looks like `{"id":"feed/http://…","title":…,"categories":[…],"firstitemmsec":…,"htmlUrl":"null"}`.
  - Folder = first category with `label` (no id, no `folderToCategory`).
  - If `id` is present: `merge(url = id+5 /* strips "feed/", no unescape, no prefix check */, title, id, folder)`.
- **merge** (:85-114):
  - New node: `node_new`, set title, subscription(url), type, metadata `"reedah-feed-id"`=id (the full `feed/<url>`), `db_subscription_update`, then **after that** `node_set_parent(folder?folder:root, -1)`, `feedlist_node_imported`, `subscription_update(RESET_TITLE|PRIORITY_HIGH)`, `subscription_icon_update`.
  - Existing node: clear INITIAL_IMPORT and `node_source_update_folder(node, folder)`. The **title is not updated** (unlike Google and TOR).
- **Removal pass** (:42-81):
  - Folder: recurse, then remove if empty.
  - Feed without `"reedah-feed-id"`: `g_warning` and remove.
  - Otherwise kept if any element has `origSource == json id + 5`.
- Then `opml_source_export` and `available=TRUE`.
- Invalid JSON: `g_print("Invalid JSON returned on Reedah feed list request! >>>%s<<<")` and nothing else.
- Data/status failure: `available=FALSE`.
- Children are always updated unless ONLY_LIST (:193-194).

**Reedah quick update.** `REEDAH_SOURCE_QUICK_UPDATE_INTERVAL` (600 s, reedah_source.h:46), `GOOGLE_SOURCE_QUICK_UPDATE_INTERVAL 600` (google_source.h:52) and the `*_SOURCE_UPDATE_INTERVAL` macros are **defined but never used**. There is **no quick-update timer** in 2.0.4. `lastTimestampMap` is also unused.

---

## 5. Per-feed update

### Google/Miniflux: two-step ids → contents

`prepare` (google_source_feed.c:255-294):
- If `root loginState == NONE`, call `subscription_update(root,0)` and return FALSE. This is effectively dead code: `subscription_can_be_updated` already rejects non-ACTIVE sources.
- If there is no `"feed-id"` metadata: debug "Skipping …" and return FALSE (no request).
- If `request->source != GOOGLE_READER_BROADCAST_FRIENDS_URL` (legacy and always true), set:
  - URL = `<root origSource>/reader/api/0/stream/items/ids?s=<esc(feed-id)>&client=liferea&n=50&output=json&merge=true`, e.g. `s=feed%2F123`;
  - `Authorization: GoogleLogin auth=<tok>`.
- Method GET, using the feed's updateState (so If-Modified-Since/ETag) and options. With authValue set, there is no userinfo.
- `n=50` is hard-coded. There is **no** `xt=`, `ot=`, `nt=`, continuation (`c=`), `r=` or `ck=`.
- Any per-subscription filter command (`filtercmd`) still applies to the JSON.

`process_ids_result` (:167-253), run inside the generic wrapper:
- If it is not `data && status==200`: `available=FALSE`, return.
- Parse `{"itemRefs":[{"id":"…","directStreamIds":[],"timestampUsec":"…"}]}`. Build the body `output=json&mediaRss=true&T=<authToken minus "GoogleLogin auth=" (17 chars)>` and append `&i=<id>` for each string `id`. The ids are **not escaped**.
- **Only if `itemRefs` has ≥1 element**:
  - `POST <root origSource>/reader/api/0/stream/items/contents` with that body, the feed's updateState and options, and the Authorization header. The comment says FreshRSS needs it even though T is in the body.
  - Job owner = `root->subscription`, user_data = the feed subscription, flags = the ids job's flags.
  - The callback is a raw UpdateJob callback that **does not** go through the generic wrapper.
- Invalid JSON: `available=FALSE`.
- Missing `itemRefs`: there is no guard; json-glib criticals and nothing happens.

`process_update_result` for contents (:101-165):
- If `data && status==200`, map items with `json_api_get_items(data, "items", mapping, google_source_feed_item_cb)`. The mapping:
  - id=`id`, title=`title`, link=NULL, description=`summary/content`, read=`read`, updated=`updated`, author=`author`, flag=`marked`, `xhtml=TRUE`, `negateRead=TRUE`.
- The item callback (:61-99):
  - link = the first `canonical[]` element with a string `href`, via `item_set_source`, which accepts only `/…`, `http://`, `https://` or `gopher://` and else NULL. **`alternate[]` is ignored.**
  - read: the callback sets `readStatus=FALSE`, then TRUE if any string in `categories[]` **ends with** `state/com.google/read`. This overrides the mapper, so `negateRead` and `read` have no effect.
  - starred: **never** derived from categories; only from the non-standard boolean `marked`, which is normally absent, so FALSE.
- If any items came back:
  - `itemSet = node_get_itemset(node)`;
  - `node->newCount = itemset_merge_items(itemSet, items, allowUpdates=TRUE, markAsRead=FALSE)`;
  - `itemlist_merge_itemset(itemSet)`; free.
- Otherwise: debug "result empty".
- `available=TRUE` in both cases.
- If status is not 200 or there is no data: `available=FALSE` and `parseErrors += "Could not parse JSON returned by Google Reader API!"`.

There is no `db_subscription_update`, no `feedlist_new_items` and no `node_was_updated` after contents processing. Unread counters are updated inside the merge.

**Merge semantics** (itemset.c:79-311, 313-447):
- `allowStateChanges = source type has ITEM_STATE_SYNC`, which is true for all four types.
- An existing item matches by `sourceId` (the item `id` string).
- If read or flag differs, the item counts as changed and, with allowUpdates:
  - title, description and metadata are replaced;
  - time is replaced only if `newItem->validTime`, which the JSON mapper never sets, so time is never updated;
  - read moves **only from unread to read** ("never set read items to unread again");
  - `flagStatus` is **overwritten** with the remote value (bug B6).
- New items are written to the DB and prepended to the itemset. Merge order is bottom-to-top.
- Duplicate-guid detection needs `validGuid`, which the mapper never sets, so it is skipped.
- The cache limit is applied and flagged items are never dropped.

### Reedah (reedah_source_feed.c:80-163)

`prepare` (:141-163):
- If there is no `"reedah-feed-id"`: `g_warning`, `feedlist_node_removed(subscription->node)`, return FALSE (bug B8).
- URL = `<root origSource>/api/0/stream/contents/<esc(reedah-feed-id)>?client=liferea&n=30`, e.g. `https://www.reedah.com/reader/api/0/stream/contents/feed%2Fhttp%3A%2F%2F…?client=liferea&n=30`.
- `Authorization` header. GET. There is no `output=json` and no continuation.

`process` (:80-139), inside the generic wrapper:
- Same mapping as Google except `read=NULL`. The callback is identical to Google's: canonical link and read from categories.
- If items came back: merge as above and set `available=TRUE`.
- **No items** (including a valid empty list): `available=FALSE` and `parseErrors += "Could not parse JSON returned by Reedah API!"`.
- Status not 200: `available=FALSE`.

### TheOldReader: Atom (theoldreader_source_feed.c:126-191)

`prepare`:
- If there is no `"theoldreader-feed-id"`: `g_warning`, return FALSE.
- URL = `<root origSource>/atom/<theoldreader-feed-id>`, **not escaped**, e.g. `https://theoldreader.com/reader/atom/feed/51d4…`. Authorization header, GET.

`process`:
1. Save the homepage. Run the **standard feed** `process_update_result` (Atom parsing and merge, with the same ITEM_STATE_SYNC merge rules). Restore the homepage, because the TOR Atom overrides it.
2. If status is not 200 or there is no data: `error=FETCH_ERROR_NET`, return.
3. Re-parse the XML. For each child `<entry>` of the root element (`g_assert(entry->children)`), read the `<id>` text, and set `read=TRUE` if any `<category>` has `label="read"`.
4. Look the item up by sourceId through a cache (:40-75).
5. If it is found, `sourceId == id`, and `!google_reader_api_edit_is_in_queue(id)`, and `item->readStatus != read`: `item_read_state_changed(item, read)`. This is **local only**, nothing is pushed, and it can move an item to unread.
6. An XML parse failure sets `available=FALSE` and `error=FETCH_ERROR_XML`.
7. Flag state is not synced (comment :88-91).

### Local read and flag changes

All three types work the same way:
- `item_set_read_state` (item_state.c:61-67) does nothing if unchanged, else calls `node_source_item_mark_read`.
- That calls the type's `item_mark_read`, which does `google_reader_api_edit_mark_read(source, item->sourceId, feedUrl, newStatus)` and then `item_read_state_changed(item, newStatus)`.
  - This is an optimistic local change with no rollback.
  - `feedUrl` is `node->subscription->source` for Google and `origSource` for TOR and Reedah.
- `item_set_flag` works the same way with `edit_mark_starred` and `item_flag_state_changed`.
- `itemset_mark_read` ("mark all read") issues one edit per item.

---

## 6. Edit actions (google_reader_api_edit.c)

**Action struct** (:37-92): `guid`, `feedUrl` (mandatory: the feed URL or the stream id), `feedUrlType` (unused), `label`, `callback(source, action, success)`, `get_stream_id_for_node`, `actionType`, `source`, `response`.

Types (:94-104): MARK_READ, MARK_UNREAD, TRACKING_MARK_UNREAD, MARK_STARRED, MARK_UNSTARRED, ADD_SUBSCRIPTION, REMOVE_SUBSCRIPTION, ADD_LABEL, REMOVE_LABEL.

**Queue** = `source->actionQueue`.
- **push** (:403-412): head or tail. If `loginState == ACTIVE`, call `edit_process` immediately; otherwise wait for the login callback's `edit_process`.

**edit_process** (:365-390):
- Return if the queue is empty.
- Otherwise `GET api.token` with the root updateState (so the subscription list's conditional and cookie headers go along), root options, and `Authorization`.
- Owner = source, user_data = `strdup(root->id)`, flags NO_FEED.
- The token is fetched **fresh for each dispatch**; nothing is cached.

**token_cb** (:307-363):
1. If `status != 200 || data == NULL`, return. The action stays queued and `userdata` leaks.
2. Look up the root by id and return if it is gone.
3. `token = data`, the whole body, **not trimmed**. Return if there is no source or the queue is empty.
4. **Peek the head** action. Build `POST "NOT THE REAL URL"` with the root updateState and options and `Authorization: GoogleLogin auth=…`, then fill in URL and body:
   - **MARK_READ:** `edit_tag`, body `edit_tag_add_post` with i=esc(guid), prefix, s=esc(feedUrl), `a=esc("user/-/state/com.google/read")`, T=token. Example: `i=tag%3Agoogle.com%2C2005%3Areader%2Fitem%2Fx&s=feed%2Fhttp%3A%2F%2Fex.com%2Ff&a=user%2F-%2Fstate%2Fcom.google%2Fread&ac=edit-tags&T=<tok>&async=true`.
   - **MARK_UNREAD:** body `edit_tag_ar_tag_post` with `a=esc(".../kept-unread")` and `r=esc(".../read")`.
   - **TRACKING_MARK_UNREAD:** `edit_tag_add_post` with `a=esc("user/-/state/com.google/tracking-kept-unread")`.
   - **MARK_STARRED:** add_post with `a=esc("user/-/state/com.google/starred")`.
   - **MARK_UNSTARRED:** `edit_tag_remove_post` with `r=esc(".../starred")`.
   - The `prefix` that fills `s=<prefix>%2F<esc feedUrl>` is `"feed"` if feedUrl contains `"://"`, else `"user"` (:270-271).
   - **ADD_SUBSCRIPTION:** URL `add_subscription`, body `printf(add_subscription_post, esc(feedUrl), token)`, giving `s=feed%2F<esc url>…`.
   - **REMOVE_SUBSCRIPTION:** URL `remove_subscription`, body `printf(remove_subscription_post, esc(feedUrl /*stream id*/), token)`.
   - **ADD_LABEL / REMOVE_LABEL:** URL `edit_label`, body `printf(edit_add_label_post|edit_remove_label_post, esc(feedUrl /*stream id*/), esc(label /*e.g. user/-/label/X*/), token)`.
   - The token is inserted **unescaped**.
5. `update_job_new(owner=source, request, action_complete, ctxt{rootId, action}, NO_FEED)`, then **pop the head**.

**action_complete** (:148-208):
- If the root is gone, free the action.
- `failed` is determined as follows:
  - data NULL: failed;
  - else data == `"OK"` exactly: success;
  - else if `api.json`: parse JSON. A parse failure is a failure, and so is a top-level string member `"error"`; anything else succeeds (a FIXME says the `errors` array is not checked);
  - else (Reedah): failed.
  - **The HTTP status is never checked.**
- If there is a callback: `action->response = data`, then `callback(source, action, !failed)`.
- Free the action.
- On failure: return. Nothing is retried and the queue is not continued (a todo mentions a timer). On success: `edit_process(source)` again.

**Wrappers:**
- `edit_mark_read(source, guid, feedUrl, newStatus)` (:421-443):
  - TRUE pushes MARK_READ to the tail, with a callback that only debugs.
  - FALSE pushes MARK_UNREAD to the tail, then also a TRACKING_MARK_UNREAD to the tail with no callback.
- `edit_mark_starred` (:452-462): MARK_STARRED or MARK_UNSTARRED to the tail.
- `edit_add_subscription(source, feedUrl, label)` (:528-536): pushed to the **head**, callback `add_subscription_cb` (:494-526):
  - On success with a label: parse `response` JSON for `streamId`. If found, push ADD_LABEL to the **head** with `{feedUrl=streamId, label}` and callback `add_subscription2_cb`, which calls `_complete`. If not found, it only debugs, so there is **no list refresh**.
  - On success without a label: `_complete`.
  - On failure: debug "Failed to subscribe" only.
- `_complete` (:464-485):
  - For each **direct** child of the root with `subscription->source == action->feedUrl`: `subscription_set_source(node, "")` and then `feedlist_node_added(node)` (bug B3).
  - Then `subscription_update(root->subscription, NODE_SOURCE_UPDATE_ONLY_LIST)`. That list sync creates the new feed node and updates it itself; other children are not updated.
- `edit_remove_subscription(source, streamId, get_stream_id_for_node)` (:560-568): pushed to the **head**. On success the callback (:538-558) walks the root's **direct** children and calls `feedlist_node_removed` on the first whose `get_stream_id_for_node(node) == streamId`, covering a node that reappeared from a sync in the meantime.
- `edit_add_label` / `edit_remove_label` (:570-586): pushed to the head with no callback.
- `edit_is_in_queue(guid)` (:588-598): a linear scan of **queued**, not in-flight, actions.

**Source-type operations:**
- **add_subscription** (requires ACTIVE, otherwise the error box "Login for '%s' has not yet completed! Please wait until login is done." and NULL; node_source.c:551-575). All return **NULL**, so no local node is created.
  - Google: `edit_add_subscription(subscription->source, NULL)` then `subscription_free` (google_source.c:206-215).
  - Reedah: the same with `origSource` (reedah_source.c:153-162).
  - TOR (theoldreader_source.c:150-170): the category is taken from `feedlist_get_selected()`; if that node has a subscription, use its parent; `categoryId = folderToCategory[parent->id]`. Then `edit_add_subscription(origSource, categoryId)`. The subscription is **not freed**.
- **remove_node** (requires ACTIVE):
  - Google (google_source.c:226-244): child == root removes it locally only. Otherwise `url = child->subscription->source`, `streamId = feed-id`, `feedlist_node_removed(child)`, and if no other node in the source still has that URL, `edit_remove_subscription(streamId, get_stream_id = feed-id)`.
  - Reedah (reedah_source.c:173-191): the same, with `url = origSource` and `streamId = "feed/" + origSource`.
  - TOR (theoldreader_source.c:181-203):
    - child == root removes locally;
    - **a folder is ignored completely**: no local and no remote removal;
    - no `theoldreader-feed-id`: `g_warning` and **no removal**;
    - otherwise remove locally, then `edit_remove_subscription(id)` with no duplicate check.
- **add_folder:** NULL for all, and the ADD_FOLDER capability is not set.
- **reparent_node:** TOR only (theoldreader_source.c:219-243). It is invoked only for interactive moves (feedlist.c:756-758).
  - Same parent: nothing.
  - No feed-id: warning.
  - New parent is the root: `edit_remove_label(id, folderToCategory[oldParent->id])`.
  - Otherwise: `edit_add_label(id, folderToCategory[newParent->id])`. The old label is **not** removed.
- Request examples from the tests:
  - remove, Google: `s=feed%2Ffeed1&i=null&ac=unsubscribe&T=edittoken`;
  - remove, Reedah: `s=feed%2Fhttp%3A%2F%2Fexample.com%2Ffeed1&i=null&ac=unsubscribe&T=edittoken`;
  - subscribe, Google: `s=feed%2Fhttp%3A%2F%2Fexample.com%2Ffeed2&i=null&ac=subscribe&T=edittoken`.

---

## 7. TheOldReader and Reedah differences, summarized

- **API base:** `type->serverUrl + "/reader/api/0/"` with the double slash, for both. Google builds from the subscription URL without a double slash.
- **Login:** both escape the credentials. The `continue=` URL is hard-coded per service. TOR sends credentials as URI userinfo through options; Reedah and Google do not.
- **Feed data:** TOR uses **Atom** per feed (`<root>/atom/<id>`) plus read-state sync from the `<category label="read">` labels. Reedah uses JSON `stream/contents/<esc id>?client=liferea&n=30`. Google uses ids then contents (n=50).
- **Remote id metadata:** `"theoldreader-feed-id"` and `"reedah-feed-id"` (registered in init), versus `"feed-id"`.
- **Feed list:** TOR keys feeds on `url` and stores `htmlUrl` (homepage) and `iconUrl` (with the `//` fix); it pre-drops id-less feeds and drops "The Old Reader Sponsored Posts". Reedah has no `url` and derives it from `id+5`, does not update titles of existing feeds, and drops id-less feeds both in the removal pass and in prepare. Both use the **first category's label** as the folder. TOR keeps `folderToCategory` for subscribe-into-folder and reparent; Reedah does not.
- **Edit JSON:** TOR `json=TRUE`; Reedah `json=FALSE`, so only `"OK"` counts as success.
- **TOR only:** REPARENT_NODE.
- **Quick update:** none exists (see §4).

---

## 8. json_api_mapper

The `jsonApiMapping` struct (json_api_mapper.h:27-38) holds `id`, `title`, `link`, `description`, `updated`, `author`, `read`, `flag` (each a "/"-separated path, or NULL) plus `negateRead` and `xhtml`. The callback type is `void (*)(JsonNode *itemNode, itemPtr item)`.

**Path resolution** (json_api_mapper.c:30-115):
- `json_api_get_node` splits the path on "/" and walks object members for every step **except the last**. It stops early on NULL, and only object member access is supported, with no array indexing.
- The getters then read the last step as a member of that node:
  - string: `json_node_get_string`; NULL if the value is not a string;
  - int: `json_node_get_int`; 0 if missing, a string yields 0;
  - bool: `json_node_get_boolean`; FALSE if missing.
- A NULL mapping or parent returns NULL, 0 or FALSE.

**`json_api_get_items(json, root, mapping, cb)`** (:117-180). Parse the JSON and take `array = root_object[root]`; if it is missing there are json-glib criticals and the result is an empty list. Parse failure gives a debug message and NULL. For each array element, in order:
1. `item_new()`, then `item_set_id(id)`, `item_set_title(title)`, `item_set_source(link)`.
2. `item->time = int(updated)`, assigned directly, so **`validTime` is not set**.
3. `readStatus = bool(read)` and `flagStatus = bool(flag)`; if negateRead, `readStatus = !readStatus`.
4. Description: `content = string(description)`.
   - If xhtml: `xhtml_extract_from_string(content, NULL)` (xml.c:187-208). NULL or empty content gives `"<div></div>"`. Otherwise libxml2 HTML-parses it (recover, nonet), takes the `<body>` (or the root), and copies its children into `<div xmlns="http://www.w3.org/1999/xhtml">`, serialized with `htmlNodeDump`. The result goes to `item_set_description`.
   - Otherwise `item_set_description(content)`.
5. If `author` is present, append metadata `"author"` = value.
6. Append to the list, **then** call `cb(node, item)` if given.

**Return value.** A list of items, or NULL. `validGuid` is never set and `published` is never read.

---

## 9. Test cases (src/tests/)

**Harness.** `tests/test_http_server.c` is an in-process libsoup server on 127.0.0.1 with a random port.
- **Routing:** `add_handler(prefix, cb)`; the first prefix match wins and an unmatched path gets 404.
- The server **URL-unescapes** the path and logs `"METHOD path"` with no query string.
- `set_fail(method, path, status)` returns a fixed status, and `set_delay` delays routing.
- Optional Basic-auth gate (unused by these tests).
- `request_count(prefix)` counts logged request lines by prefix.

**Common fixture** in each of `tests/google_source.c`, `tests/reedah_source.c` and `tests/theoldreader_source.c`:
- Temporary XDG dirs and an empty `feedlist.opml`.
- `fx_start(password, outlines)` writes `feedlist_<rootid>.opml` with the given outlines into the data dir, then `node_source_new(root, type, url)`, title "test", auth `("user", password)`, `feedlist_node_added`, `node_source_update(root, 0)`.
- **Base URLs:**
  - Google: url = `http://127.0.0.1:port`.
  - Reedah and TOR: url = `server + "/reader"`, and the test **overwrites `type->serverUrl` = server**.
- **Fake login** (`/accounts/`): the body must contain `Email=user&Passwd=pass`. Otherwise `403` with `Error=BadAuthentication\n`. On success `200 text/plain` with `SID=x\nLSID=y\nAuth=testtoken\n`.
- **Fake reader** (`/reader/`): requires `Authorization: GoogleLogin auth=testtoken`, else 401.
- **Remote model:** a hash of feed id → folder label (`""` for none).
  - Subscription list JSON: `{"subscriptions":[{"id":"feed/<id>","title":"Feed <id>","categories":[{"id":"user/-/label/<L>","label":"<L>"}] or [],"url":"http://example.com/<id>"}]}`.
  - Reedah's list has **no url** and its id is `feed/http://example.com/<id>`.
  - TOR's url is `http://127.0.0.1:port/site/<id>`.
- **Google endpoints:**
  - `…/stream/items/ids?s=feed/<id>` returns `{"itemRefs":[{"id":"<id>-1",…}]}`, or 404 if the feed is unknown.
  - `…/stream/items/contents` reads POST `i` and returns `{"items":[{"id":"tag:google.com,2005:reader/item/<i>","title":"One","published":1767225600,"updated":1767225600,"canonical":[{"href":"http://localhost/1"}],"summary":{"content":"Content"},"categories":["user/-/state/com.google/read" if markRead, else ".../reading-list"]}]}`.
  - `/token` returns `edittoken`.
  - `/subscription/edit` and `/edit-tag` require `T=edittoken` (else 403), append the body to `fx->edits`, apply `ac=subscribe` (s=`feed/http://example.com/<id>`) or `ac=unsubscribe` (s=`feed/<id>`), and reply `OK`.
- **Reedah:** `/reader/api/0/stream/contents/<unescaped feed/http://example.com/<id>>` returns the same item JSON with id `…/item/<id>-1`. Subscribe and unsubscribe both use s=`feed/http://example.com/<id>`.
- **TOR:** any path containing `/subscription/list` returns the list. `/reader/atom/feed/<id>` returns Atom: `<feed><id>urn:<id></id><title>Feed <id></title><updated>2026-01-01T00:00:00Z</updated><entry><id>urn:<id>:1</id><title>One</title><updated>…</updated><link href="http://localhost/1"/>[<category term="user/-/state/com.google/read" label="read"/> if markRead]</entry></feed>`. TOR has no edit endpoints.
- **Helpers:**
  - `fx_synced(folder)` sets remote `feed1` in that folder, starts, waits for login and for feed1 to have items, then for idle (300 ms with no requests).
  - `find_feed` uses `feedlist_find_node(root, NODE_BY_URL, url)`.

**Google** (`/google_source/…`, tests/google_source.c:445-664). Reedah's twelve tests are identical in structure, with differences noted.

1. `login` (446-461): start with "pass". Expect ACTIVE, `authToken == "GoogleLogin auth=testtoken"`, and exactly 1 `POST /accounts/ClientLogin`. After idle, `available` TRUE and no children.
2. `wrong-password` (464-477): remote feed1; start with "wrong". Expect AUTH_FAILED, `available` FALSE, authToken NULL, 0 `GET /reader/` requests, feed1 absent.
3. `remote-feeds-imported` (480-491): synced in "myfolder". feed1's parent is a folder titled "myfolder"; title "Feed feed1"; metadata `feed-id == "feed/feed1"`. Reedah instead checks `reedah-feed-id == "feed/http://example.com/feed1"`. Exactly 1 item, which is unread.
4. `remote-feed-without-folder` (494-501): synced with no folder, so feed1's parent is the root.
5. `subscription-list-fails` (504-516): `set_fail GET /reader/api/0/subscription/list → 500`. Reedah and TOR use `/reader/api/0//subscription/list`, with the double slash. Login stays ACTIVE and feed1 never appears.
6. `remote-read-state` (520-528): markRead=TRUE; after sync, all items are read.
7. `remote-feed-added` (531-545): start with an empty remote and confirm there is no feed1. Then remote feed1 in "myfolder" and `node_source_update(root,0)`: feed1 gets items and is in myfolder.
8. `remote-feed-moved` (548-564): synced in myfolder. Remote moves to "otherfolder" and an update follows: feed1 is in otherfolder. Then remote has no folder and an update follows: feed1 is at the root.
9. `remote-feed-removed` (568-582): synced in myfolder. Remote drops feed1 and adds feed2 (no folder), then an update. feed1 is gone, feed2 exists, and `node_from_id("fl_google_reader-folder-myfolder")` is NULL. Reedah uses `fl_reedah-folder-myfolder`.
10. `add-subscription` (586-599): synced, then `node_source_add_subscription(root, subscription_new("http://example.com/feed2"))`. The remote gains feed2, the edits contain `ac=subscribe`, feed2 appears locally, and `feed-id == "feed/feed2"`. Reedah expects `reedah-feed-id == "feed/http://example.com/feed2"`.
11. `remove-subscription` (603-615): synced, then `node_source_remove_node(root, feed1)`. feed1 is gone locally at once, the remote loses feed1, and the edits contain `ac=unsubscribe&` and `s=feed%2Ffeed1&`. Reedah expects `s=feed%2Fhttp%3A%2F%2Fexample.com%2Ffeed1&`.
12. `mark-read-pushed` (619-643): synced; the itemset has 1 item, unread. `item_set_read_state(item, TRUE)`: readStatus is TRUE immediately; the edits contain `ac=edit-tags` and `state%2Fcom.google%2Fread` plus `i=tag%3Agoogle.com%2C2005%3Areader%2Fitem%2Ffeed1-1&`; all items end up read.

**Reedah** (`/reedah_source/…`, tests/reedah_source.c:433-652): the same 12 cases. The ids/contents endpoints are replaced by `stream/contents/<stream>`, and the expected values are as noted above.

**TheOldReader** (`/theoldreader_source/…`, tests/theoldreader_source.c:338-530):
- Cases 1–9 as above.
  - `login` asserts `available` and that there are no children immediately, without waiting for idle.
  - `remote-feeds-imported` does not check the feed-id.
  - `remote-feed-removed` asserts `feedlist_find_node(root, NODE_BY_URL, "myfolder") == NULL`. That **cannot fail**: NODE_BY_URL never matches folders. So TOR folder cleanup is effectively untested.
- **10 `local-feed-dropped`** (477-490): OPML outline `<outline id="localfeed" title="Local" xmlUrl=".../site/localfeed"/>` and remote feed1. After sync, localfeed does not exist and there were **0** `POST /reader/` requests: no upload.
- **11 `local-feed-without-id-refetched`** (494-510): an OPML outline with id "localfeed" and feed1's URL. After sync, the feed1 node id is not "localfeed", `node_from_id("localfeed")` is NULL, and `theoldreader-feed-id == "feed/feed1"`. The id-less cached node was dropped and recreated.

There are **no tests** for Miniflux specifically, TOR edits/reparent, starring, mark-unread, labels, 304s, token failures or JSON `error` responses. `tests/node_sources/` holds a podman Miniflux compose file for manual testing (port 8088, user liferea/test123, enable the Google Reader integration, then add a source with server URL `http://localhost:8088`).

---

## 10. Probable bugs and weak spots

The 1-1 mandate says logic bugs should be fixed and recorded as divergences.

- **B1. The login format string contains user data** (google_source.c:78, used at 195-199). The server URL is concatenated into a printf format, so any `%` in it (e.g. `%2F`) is undefined behaviour. Username and password are also unescaped (FIXME at :194), so `&`, `+`, `%` or `=` in a password breaks Google/Miniflux login. TOR and Reedah do escape.
- **B2. The edit queue is not serialized** (google_reader_api_edit.c:403-412, 333-360). Every push calls `edit_process` while ACTIVE and every token callback dispatches whatever is at the head, so several edits run concurrently. The two requests of a mark-unread (MARK_UNREAD plus TRACKING) are sent in parallel. This contradicts the "sequential order" comment at :32-35.
- **B3. `add_subscription_complete` blanks and re-adds existing nodes** (google_reader_api_edit.c:473-481). Any direct child whose `subscription->source` equals the subscribed URL gets its source set to `""`. Then `feedlist_node_added(node)` runs, which **asserts `node->parent == NULL`** (feedlist.c:575), so it aborts for any existing node. The loop is also only one level deep.
- **B4. The HTTP status is ignored when judging edit results** (:165-190). A 4xx/5xx with body `"OK"`, or with non-error JSON, counts as success. A non-object JSON root also counts as success.
- **B5. The auth token is never refreshed.** `node_source_set_auth_token` asserts the token is NULL (node_source.c:342), and no path goes from ACTIVE back to NONE. An expired token causes 401s on the list. The auth dialog then calls `subscription_update(root, HIGH)`, which reuses the stale token, so the loop never re-authenticates. A 401 on a child feed opens a credentials dialog for that feed. The login token is also cut at `'\n'` only, so a CRLF response leaves `'\r'` in it (google_source.c:161, theoldreader_source.c:101, reedah_source.c:103).
- **B6. Starred state is wiped by sync.** The mapper reads the non-standard `marked` field (google_source_feed.c:141, reedah_source_feed.c:117) and never the `user/-/state/com.google/starred` category, so the remote flag is always FALSE. The ITEM_STATE_SYNC merge then overwrites `oldItem->flagStatus` (itemset.c:188). A locally flagged item is unflagged the next time it appears in a fetch, and an item starred remotely is never shown as starred. TOR's Atom merge has the same reset.
- **B7. Remote unread is never applied** for Google and Reedah. The merge only moves unread to read (itemset.c:185-186), whereas TOR's status sync does both directions. Timestamps are never updated because `validTime` is not set (json_api_mapper.c:139). `published`, `alternate[]`, `content/content` and enclosures (despite `mediaRss=true`) are ignored.
- **B8. Reedah frees the subscription inside prepare, then uses it** (reedah_source_feed.c:150-154). It removes the node, then returns FALSE to `subscription_update`, which logs `subscription->source` (subscription.c:389): a use-after-free.
- **B9. TOR removes folders before recursing** (theoldreader_source_feed_list.c:49-54). A folder emptied during the same pass survives until the next sync. Google and Reedah recurse first. The test assertion for this cannot fail (see §9).
- **B10. A list without a `subscriptions` array wipes the tree** for TOR (:137) and Reedah (:129). The array is NULL, so the removal pass matches nothing and removes every feed. Google guards against this (google_source_feed_list.c:138-144).
- **B11. NULL dereferences in removal and remove_node.**
  - TOR: `g_str_equal(origSource, json "url")` crashes on an entry without `url` (:60).
  - Reedah: `json id + 5` with a NULL or short id (reedah_source_feed_list.c:70 and :168), plus no check for the `feed/` prefix and no unescaping.
  - Google and Reedah `remove_node` on a **folder** dereference `child->subscription` (google_source.c:236, reedah_source.c:183).
  - A NULL streamId or categoryId is passed through `g_uri_escape_string(NULL)` and ends up as `"(null)"` in the POST.
- **B12. Existing nodes never get a new remote id.**
  - Google `merge_feed` does not set `feed-id` on an existing node (google_source_feed_list.c:98-102). Google keeps id-less feeds forever (:56-57), and prepare skips them, so they never update.
  - Google's removal requires both URL and id to match, so a remote URL change recreates the node and its items are lost.
  - Reedah does not update existing titles (reedah_source_feed_list.c:110-113).
- **B13. TOR sponsored-feed churn** (:60-62). "The Old Reader Sponsored Posts" is created by merge (with an immediate update request) and then removed again on every sync.
- **B14. TOR reparent semantics** (theoldreader_source.c:235-242). Moving folder to folder only adds the new label without removing the old one. A missing category id sends `(null)`. Removing a TOR folder is silently a no-op (:191-192). `add_subscription` leaks its subscription and chooses the folder from the *global* selection, which may belong to another source (:158-163).
- **B15. Token handling.**
  - A failed token request leaks `userdata` and leaves the action queued with no retry timer (google_reader_api_edit.c:317-320).
  - The token body is not trimmed and is inserted into the form unescaped.
  - The token and edit requests carry the root's If-None-Match/If-Modified-Since, so a 304 on `/token` stalls the queue.
  - A failed edit is dropped and stops queue processing until the next push.
- **B16. The Google contents job outlives its feed** (google_source_feed.c:240-244). The owner is `root->subscription` and user_data is the feed subscription pointer, so removing the feed mid-request is a use-after-free. It also sends the feed's previous conditional headers, so a 304 marks the node unavailable with a parse error. The ids sent in the body are unescaped (:215), and the body's `T=` is the auth token, not an edit token.
- **B17. Folder node ids are only unique per type** (node_source.c:615). Two sources of the same type with the same label share one folder node; the tests mention this. The label is passed as the "id", so the category id is unused there.
- **B18. `updateInterval = -1` in TOR/Reedah `source_new`** (theoldreader_source.c:83, reedah_source.c:85). Because `source_new` runs on every import, a user-set interval on the source is reset at each start ("FIXME: document why").
- **B19. Reedah treats an empty feed as an error** (reedah_source_feed.c:132-135): `available=FALSE` and "Could not parse JSON…".
- **B20. Invalid lists still update children** for TOR and Reedah (they update children after errors), while Google does not. Reedah only `g_print`s an invalid JSON list.
- **B21. TOR item lookup cache** (theoldreader_source_feed.c:40-75). The "skip the top N" logic assumes every earlier itemset entry was cached, but entries without a sourceId are not cached, so the skip misaligns and gives false "Could not find item" warnings. `g_assert(entry->children)` aborts on an empty `<entry/>` (:86). `edit_is_in_queue` ignores in-flight edits.
- **B22. Leaks** in `json_api_get_node`: `g_strsplit(g_strdup(mapping))` leaks the copy, and the early return leaks `steps` (json_api_mapper.c:35-39).
- **B23. Dead or unused code.**
  - `api.unread_count`, `GOOGLE_SOURCE_UPDATE_ONLY_LOGIN`, the `*_QUICK_UPDATE_INTERVAL` and `*_UPDATE_INTERVAL` macros, `lastTimestampMap`, Google's object-data `"actionQueue"`, `NODE_SOURCE_MAX_AUTH_FAILURES`, `feedUrlType` and `GOOGLE_READER_BROADCAST_FRIENDS_URL`.
  - `google_source_migrate_node` is never called, and `google_source_get_node_from_source` and `theoldreader_source_opml_get_node_by_source` are declared but not defined.
  - `syncState INITIAL_IMPORT` is cleared but never read.
  - `google_reader_api_check` never runs for Google/Miniflux, which lack the GOOGLE_READER_API capability.
  - Cosmetic: the header guard of `google_reader_api_edit.h` is `_REEDAH_SOURCE_EDIT_H`, and the tag macros are duplicated in `google_source.h:47-50`.
- **B24. TOR/Reedah endpoints contain `//`** (`…/reader/api/0//token`, etc.; theoldreader_source.c:51, reedah_source.c:60). The tests depend on it for the `subscription-list-fails` path. Google uses `subscription->source` for its API endpoints but `origSource` for the ids and contents URLs, which differ after a 301 on the list. Endpoints are computed once in `source_new`, so a changed server URL needs a restart.
