# Liferea 2.0.4 node source framework: OPML source, default/dummy sources, call sites, UI

Extracted from `liferea/src/node_sources/opml_source.c`, `default_source.c`, `dummy_source.c` and every caller of `node_source_*`, for the port.


Paths are relative to `liferea/src/` unless they start with `resources/`.

Facts that drive most of the rest:
- `subscription->updateInterval` is in **minutes** (`subscription.c:421` multiplies by `60 * G_USEC_PER_SEC`).
- `GActionEntry` user_data is always **NULL**, because `liferea_shell_add_actions` passes NULL to `g_action_map_add_action_entries` (`ui/liferea_shell.c:706`).
- `node_finalize` calls `provider->free` only when `node->data != NULL` (`node.c:60-61`).

---

## A. `node_sources/opml_source.c/.h` (`fl_opml`)

### A1. Registration (`opml_source.c:345-361`)
| field | value |
|---|---|
| id | `"fl_opml"` |
| name | `N_("Planet, BlogRoll, OPML")` |
| addInfo / url / serverUrl | not set (NULL) |
| capabilities | `NODE_SOURCE_CAPABILITY_DYNAMIC_CREATION` only. No WRITABLE, ADD_FEED, ADD_FOLDER, HIERARCHIC, ITEM_STATE_SYNC, CONVERT_TO_LOCAL, CAN_LOGIN or REPARENT. |
| sourceSubscriptionType | `&opmlSubscriptionType` (`:226-229`) |
| feedSubscriptionType | `feed_get_subscription_type()`, set at every `get_type` call (`:358`) |
| source_new | `opml_source_new` |
| source_create | `ui_opml_source_get_source_url` (custom dialog) |
| source_delete | `opml_source_delete` |
| login, free, add_subscription, add_folder, remove_node, item_mark_read, item_set_flag, reparent_node | all NULL |

- Registration order is in `node_source.c:154-169`: default, dummy, opml, google, reedah, ttrss, theoldreader, webdav, then `fl_miniflux` (a memcpy of the google type).
- That order is the row order of the "Select source" dialog. The dialog shows only types with DYNAMIC_CREATION.
- `OPML_SOURCE_DEFAULT_TITLE` is `_("New OPML Subscription")` (`opml_source.h:28`).

### A2. Creating an instance (UI)
1. **New Source** (action `new-source`, `node_actions.c:139-143`) calls `node_provider_request_add(node_source_get_provider())`.
2. That returns FALSE unless `feedlist_is_writable()` (`node_provider.c:115-122`). Otherwise it reaches `feed_list_node_source_type_dialog` (`node_source.c:479`).
3. The type dialog's `applyBtn` handler: the OPML type has `source_create`, so it calls `ui_opml_source_get_source_url()` and then closes the type dialog (`node_source.c:402-423`).
4. `ui_opml_source_get_source_url` (`opml_source.c:331-343`) creates dialog `opml_source`. `liferea_dialog_new` presents it (`ui/liferea_dialog.c:113-114`).
   - `select_button` opens `ui_choose_file(_("Choose OPML File"), _("_Open"), saving=FALSE, cb, currentPath=NULL, defaultFilename=NULL, "*.opml|*.xml", _("OPML Files"), dialog)` (`:325-329`).
   - The filter string is split on `|` into one filter, and an extra filter `_("All Files")`/`*` is added (`ui/ui_common.c:178-194`).
   - The chosen path is written into `locationEntry` (`:319-323`). It is a plain absolute path.
5. `applyBtn` runs `on_opml_source_selected` (`:305-317`):
   - `node_new("source")`
   - `node_set_title(node, OPML_SOURCE_DEFAULT_TITLE)`
   - `node_source_new(node, opml_source_get_type(), <locationEntry text>)`. There is **no validation**: an empty string is accepted.
   - `feedlist_node_added(node)`: the parent is chosen from the current selection (see C).
   - `node_source_update(node, 0)`, then `adw_dialog_close`.
6. Inside `node_source_new` with a URL (`node_source.c:276-297`):
   - `subscription_new(url)` strips whitespace and `feed:` prefixes (`subscription.c:66-97`).
   - `opml_source_import_tree_from_file` finds no file, so it logs `g_warning("cannot open \"%s\"")` and sets `node->available = FALSE`.
   - The subscription type becomes `opmlSubscriptionType`, then `opml_source_new` runs.
7. `node_source_update(node, 0)` then calls `ensure_login`. The type has no CAN_LOGIN, so the state goes NONE → ACTIVE, which sets `available = TRUE` (`node_source.c:301-321, 502-513`). Then `subscription_update(sub, 0)` fetches immediately.

### A3. `opml_source_new` (`:265-275`)
Runs on creation and on every startup import.
- If the type id is `"fl_opml"`, `node->icon = icon_create_from_file("fl_opml.png")`.
- `subscription_set_update_interval(node->subscription, OPML_SOURCE_UPDATE_INTERVAL)`.
  - The constant is `60*60*24 = 86400` (`:38`, commented "once a day"). The unit is minutes, so this is **86400 min = 60 days** (bug I1).
  - The interval is overwritten on every startup. The call also calls `feedlist_schedule_save()` (`subscription.c:445-451`), which is a no-op while loading.
- `node->subscription->type = &opmlSubscriptionType`.

### A4. Fetch and update scheduling
- `opml_subscription_prepare_update_request` returns TRUE and does nothing (`:150-155`). The request is a plain GET of `subscription->source`.
  - It is HTTP(S) via the network layer, or a local file when the source starts with `/` or `file://` (`update_job.c:474-479`).
  - Commands (`|cmd`) are allowed, because `subscription_update` always calls `update_request_allow_commands(request, TRUE)` (`subscription.c:380`).
- **Auto update.** The default 10 s tick (see B) reaches the OPML root through `node_auto_update_subscription`. At a source root that calls `node_source_auto_update(node, 0)` and **does not recurse** (`node.c:189-204`).
  - `ensure_login` makes the source ACTIVE, then `subscription_auto_update(sub, 0)` runs.
  - That needs online, `subscription_can_update_now`, an effective interval ≠ 0, and `lastPoll + interval*60 s <= now` (`subscription.c:395-426`). With 86400 min that is every 60 days.
- **Startup.** With `startup-feed-action == 0`, `node_update_subscription(root)` calls `node_source_update(opmlRoot, 0)`, which calls `subscription_update` directly (no `can_update_now` check). So the list is fetched on every start.
- **Update All** (`shell_actions.c:53-67`) calls `node_update_subscription(root, PRIORITY_HIGH)`, which calls `node_source_update(opmlRoot, HIGH)`. It does **not** touch the OPML children directly.
- **Manual update of the selected source** (`node_actions.c:88-114`):
  - If `!can_update_now`, it opens the force-update dialog. Otherwise it calls `subscription_update(HIGH)`.
  - It then recurses `do_menu_update(child, FALSE)` over the children, so the children are updated directly too.
- Generic result handling (`subscription.c:256-343`):
  - 301/308 changes the source URL.
  - 304 sets `available = TRUE` but does no processing.
  - ≥400 or no data sets an error and `available = FALSE`. 401 adds an auth dialog; 410 marks the source discontinued.
  - Only when `processing` is TRUE does it call `opml_subscription_process_update_result`.

### A5. `opml_subscription_process_update_result` (`:157-222`), exact order
1. `node->available = FALSE`.
2. If `result->data` (always true here):
   - `doc = xml_parse(data, size, NULL)` (`xml.c:505`; uses `xml_process_entities`).
   - If parsing fails: `g_print("Cannot parse downloaded OPML document!")`. `available` stays FALSE. Go to step 3.
   - Otherwise `root = xmlDocGetRootElement(doc)`, then:
     - **a. Removal pass.** `node_foreach_child_data(node, opml_source_check_for_removal, root)` runs over the **direct children** of the source root. It iterates a copy of the list (`node.c:631-654`). `check_for_removal` (`:123-146`):
       - **Feed** (`IS_FEED`): `expr = "//outline[ @xmlUrl='<subscription_get_source()>' ]"`.
       - **Folder**: first recurse into its children with the same function. Then `expr = "//outline[ (@title='T') or (@text='T') or (@description='T')]"` with `T = node->title`.
       - **Anything else**: `g_print("...This should never happen...")` and return.
       - `xpath_find(root, expr)`. The search is absolute, over the **whole new document** at any depth, and string-interpolated with no escaping.
       - Not found: `feedlist_node_removed(node)` (debug "removing").
       - Found: `node->syncState = NODE_SYNC_STATE_IN_SYNC` (plain assignment of 0).
     - **b.** `opml_source_export(node)` writes the pruned tree to disk.
     - **c.** `oldDoc = xmlParseFile(feedlist_<id>.opml)` re-reads that file. It is not NULL-checked (`:187`). A NULL `oldDoc` makes `xpath_find` return NULL, so everything is re-added.
     - **d.** `mergeCtxt = { rootNode = node, parent = node, xmlNode = root element of oldDoc }`.
     - **e. Title.** If `node_get_title(node)` equals `OPML_SOURCE_DEFAULT_TITLE` (an exact, translated string compare), take `/opml/head/title` from the **new** doc. The text comes from `xmlNodeListGetString(...,1)`. If non-NULL, `node_set_title`.
     - **f. Merge.** `xpath_foreach_match(root, "/opml/body/outline", opml_source_merge_feed, mergeCtxt)` covers only the top-level body outlines. `opml_source_merge_feed` (`:55-121`):
       - `url = @xmlUrl`. Exact attribute name only: no `xmlurl`/`xmlURL` variants, unlike `export.c:196-200`.
       - `title = @title`, else `@description`, else `@text`.
       - If neither title nor url exists, return. The outline is skipped **including its children**.
       - Existence expression: with a url, `"//outline[@xmlUrl = 'url']"`; without one, `"//outline[@title = 'title']"`. It is evaluated with `xpath_find(mergeCtxt->xmlNode, expr)` against the **old doc, anywhere**.
       - Not found:
         - With a url: `node_new("feed")` + `node_set_subscription(node, subscription_new(url, NULL, NULL))`. The subscription type defaults to feed (`subscription.c:56`).
         - Without one: `node_new("folder")`.
         - Then `node_set_title(node, title)`. The title may be NULL, which triggers GLib criticals in `node_set_title` (`node.c:358-362`).
         - Then `node_set_parent(node, mergeCtxt->parent, -1)` (append; inherits `node->source` from the parent) and `feedlist_node_imported(node)` (emits `node-added` and schedules a save).
         - Then `subscription_update(node->subscription, UPDATE_REQUEST_RESET_TITLE | UPDATE_REQUEST_PRIORITY_HIGH)`. This is a no-op for folders (NULL subscription).
         - No `db_node_update` or `db_subscription_update` here.
       - **Folder recursion** applies when there is no url:
         - If no node was created, look for an existing one among `mergeCtxt->parent->children`, comparing `g_str_equal(title, node_get_title(child))` over **all** children, folders or not. The **last** match wins (no break).
         - If found, a new context `{rootNode, parent = found, xmlNode = same old-doc root}` (FIXME `:110`) is used for `xpath_foreach_match(match, "./outline", ...)`.
         - If not found, `g_print("opml_source_merge_feed(): bad! bad! very bad!")` and the subtree is skipped.
       - An outline that has both `xmlUrl` and child outlines: the children are ignored.
     - **g.** Free `mergeCtxt`, `oldDoc` and `doc`. Call `opml_source_export(node)` again. Set `node->available = TRUE`.
3. **Always:** `node_foreach_child_data(node, node_update_subscription, 0)` updates all children with flags 0 (`:221`).
   - Feeds update if `subscription_can_update_now`. Folders recurse (`node.c:173-187`).
   - Newly added feeds already have a job, so they are refused as "already being updated".

**Consequences of the matching:** matching is by URL, globally. Feeds moved between folders in the remote OPML are **not moved locally**, and folder renames cause a delete and re-add. Order within a folder is never synced.

### A6. Generic per-source subtree persistence (used by every node source)
- **File name:** `opml_source_get_feedlist(node)` = `common_create_data_filename("feedlist_<node->id>.opml")` = `g_get_user_data_dir()/liferea/feedlist_<id>.opml`, i.e. `$XDG_DATA_HOME/liferea/` (`opml_source.c:42-47`, `common.c:116-122`).
  - The directory is created by `common_init_paths` (`common.c:84`), with `umask(077)` (`:111`).
  - The header comment `node_source.h:60-65` still claims `~/.cache/liferea/plugins/<id>.opml`. That is stale.
- **Import:** `opml_source_import_tree_from_file(node)` (`:233-252`) is called from `node_source_new` for **every** source type, on both creation and startup (`node_source.c:286`).
  1. If the new file exists: `import_OPML_feedlist(file, node, showErrors=FALSE, trusted=TRUE)` and return.
  2. Otherwise, the legacy file `common_create_cache_filename("plugins", node->id, "opml")` = `$XDG_CACHE_HOME/liferea/plugins/<id>.opml` (`common.c:134-148`). If it exists, import it the same way (trusted), then **`unlink(legacy)` immediately** and return. The new file is only written by a later export.
  3. Otherwise `g_warning("cannot open \"%s\"", newFile)` and `node->available = FALSE`.
  - After the import, `node_source_new` sets the children's subscription type to `type->feedSubscriptionType` and recursively sets `syncState = NODE_SYNC_STATE_INITIAL_IMPORT` on all descendants, but not the root (`node_source.c:286-289, 205-211`).
- **Effect of `trusted = TRUE`** (`export.c:182-333, 363-419`):
  - Outline `id`s are kept, unless an id is already used, in which case a new id is assigned and the node is updated immediately.
  - The `/opml/head/title` is **not** applied to the parent; that only happens when untrusted (`:389-399`).
  - `|command` xmlUrls and `filtercmd` are accepted (the `!trusted` checks are at `export.c:206` and `subscription.c:638/655`).
  - Each imported node gets `feedlist_node_imported` and `db_node_update`. A node without an id gets `subscription_update(sub, 0)` (`:321-326`).
  - Only `IS_FOLDER` nodes descend (`:306`).
- **Export:** `opml_source_export(node)` (`:277-288`) does `g_assert(node == node->source->root)`, then `export_OPML_feedlist(file, node, trusted=TRUE)`.
  - Output: `<opml version="1.0"><head><title>Liferea Feed List Export</title></head><body>…children…</body></opml>`.
  - The file is written to `file~` first, then renamed over `file` (`export.c:117-180`).
  - Every outline gets `title`, `text` and `description` (all equal to the node title), `type` (provider name or feed format), and in trusted mode also `id`, `sortColumn`, `sortReversed="false"` (only when false) and `expanded` (only when the node has children). Then provider-specific attributes are added. Only folders recurse (`export.c:49-105`).
- **When export happens:**
  1. **Every main feed-list save.** `export_append_node_tag` calls `NODE_PROVIDER(node)->export`. For a source node that is `node_source_export` (`node_source.c:245-262`). It writes `sourceType="<type id>"` and calls `opml_source_export(node)`. For the dummy type it writes `sourceType=<node->data>` and **does not** export the subtree. Then `subscription_export` adds `xmlUrl`, `htmlUrl`, `filtercmd?`, `updateInterval`, `dontUseProxy?` and the trusted extras (`subscription.c:722-767`).
     - Saves are triggered by `feedlist_schedule_save()`: a 5 s debounce, skipped while loading (`feedlist.c:691-703`).
     - Also by the synchronous save in `feedlist_finalize` on exit (`feedlist.c:144-145`).
     - `node_source_export_feedlist` returns early while `feedlistImport` is TRUE (`node_source.c:99-108`).
  2. Twice inside the OPML process-result handler (A5 steps b and g).
  3. By remote sources after each list sync: `google_source_feed_list.c:197`, `reedah_source_feed_list.c:181`, `theoldreader_source_feed_list.c:208`, `ttrss_source_feed_list.c:190`.
- **Main `feedlist.opml`:** `$XDG_CONFIG_HOME/liferea/feedlist.opml`, with a `.backup` copy after each successful import (`node_source.c:66-96`).
  - A source node appears there as a childless `<outline type="source" sourceType=… xmlUrl=… …/>`, because only folders recurse.
  - On import, `node_source_import` (`node_source.c:213-243`) resets `node->source = NULL`. An unknown `sourceType` gives the dummy type, with `node->data = typeStr` and `available = FALSE`. Then `subscription_import(xml, trusted)` and `node_source_new(node, type, NULL)`.
- **User File → Export** (`export.c:443-458`, untrusted): the `source` provider lacks `NODE_CAPABILITY_EXPORT` (`node_source.c:813-819`), so **source nodes and their whole subtrees are omitted** (`export.c:57`).
- **User File → Import** (`export.c:422-433`, untrusted): an outline with `type="source" sourceType="fl_opml"` **does** create a working node source with a fresh id. Its subtree is empty until the first update, which runs immediately because `needsUpdate` is set.
- **Remove:** `opml_export_remove(node)` unlinks `feedlist_<id>.opml` with no error check (`:254-261`).

### A7. Deleting an OPML source
1. `opml_source_delete` (`:290-301`) runs `node_foreach_child(node, feedlist_node_removed)`, `g_assert(!node->children)`, then `opml_export_remove`.
2. It is called from `node_source_remove` (`node_source.c:761-782`), which then calls `opml_export_remove` again and `node_source_remove_from_db`.
3. Actual order from `feedlist_remove_node(root)` → `feedlist_node_removed(root)` (`feedlist.c:602-619`):
   1. Unselect if selected.
   2. Remove all children recursively. Each child gets the `node-removed` signal, `node_remove` (`itemlist_remove_all_items` + the feed provider's remove) and an unref.
   3. Emit `node-removed` for the root.
   4. `node_remove(root)` → `itemlist_remove_all_items(root)` → `node_source_remove`.
   5. Unlink the root from its parent, unref, schedule a save.

---

## B. Default and dummy sources

### B1. `default_source.c` (`fl_default`, the root of the tree)
- **Type** (`:118-138`): id `"fl_default"`, name `"Static Feed List"` (not translatable).
  - Capabilities: `IS_ROOT | HIERARCHIC_FEEDLIST | ADD_FEED | ADD_FOLDER | WRITABLE_FEEDLIST`. No DYNAMIC_CREATION, so it is never listed in the dialog.
  - Callbacks: `source_login` (no-op), `source_free`, `add_subscription`, `add_folder`, `remove_node`.
  - `feedSubscriptionType = feed_get_subscription_type()`. No `sourceSubscriptionType`, no `source_new`.
- **Root setup** (`node_source.c:147-194`):
  - `node_new("root")`, title `"root"`.
  - `root->source` is allocated directly with `{root, type = default}`. `node_source_new` is not used, so there is no `actionQueue` and `loginState` is 0.
  - Then `node_source_import_feedlist` → `node_source_load_node_subscription` (recursive `db_subscription_load`) → `db_node_source_cleanup(root)` → `default_source_start_updating(root)`.
- **`default_source_start_updating`** (`:52-67`):
  1. `startup_feed_action` starts as 1 in code. `conf_get_int_value("startup-feed-action")` reads it; the gschema default is **0**, meaning "update all at startup", which is inverse logic (`data/net.sf.liferea.gschema.xml:115-119`).
  2. If 0: `node_update_subscription(root, NULL)`, i.e. flags 0. Since `root->source->root == root`, this calls `node_source_update(root, 0)`. The root has no subscription, so it runs `node_foreach_child_data(root, node_update_subscription, 0)` (`node_source.c:523-538`). For each child:
     - **Feed:** `if (subscription_can_update_now) subscription_update(sub, 0)`. The update can still be refused by `subscription_can_be_updated`: already running, CAN_LOGIN source not ACTIVE, discontinued, interval −2 when not interactive, no or invalid source (`subscription.c:107-150`).
     - **Folder:** recurse.
     - **Node source root:** `node_source_update(src, 0)`, i.e. `ensure_login` then `subscription_update`.
       - For CAN_LOGIN types in state NONE it starts the login and returns. Updating after login is up to the type.
       - Failed or challenged logins are skipped without PRIORITY_HIGH.
       - **Children of node sources are not visited.**
  3. Then `autoUpdateTimer = g_timeout_add_seconds(10, default_source_auto_update, root)`. It repeats forever and returns TRUE (`:39-50`).
- **The 10 s tick** (`default_source_auto_update`):
  - If `network_monitor_is_online()`: `node_foreach_child_data(root, node_auto_update_subscription, NULL)`. Otherwise it only logs a debug message.
  - `node_auto_update_subscription` (`node.c:189-204`):
    - Source root: `node_source_auto_update(node, 0)` and **return without recursion**.
    - Otherwise: `subscription_auto_update(sub, 0)` if there is a subscription, then recurse into children.
  - **So yes: the default source auto-updates node source roots, through `node_source_auto_update`**, which runs `ensure_login` and then `subscription_auto_update(sourceSub, 0)`. The children are left to the source (see A4 for OPML).
- **`default_source_add_subscription`** (`:84-97`): ignores the `node` argument.
  - `node_new("feed")`, title `_("New Subscription")`, `node_set_subscription`.
  - `feedlist_node_added(child)`: placement comes from the selection, and it writes `db_subscription_update` and `db_node_update`.
  - `subscription_update(sub, RESET_TITLE | PRIORITY_HIGH)`. Returns the child.
- **`default_source_add_folder`** (`:99-109`): `node_new("folder")`, `node_set_title(title)`, `feedlist_node_added`. No update.
- **`default_source_remove_node`** (`:111-116`): `feedlist_node_removed(child)` immediately.
- **`default_source_free`** (`:75-82`) removes the timer. It is **never called**: the root's provider is `root`, whose `free` is NULL (`node_providers/folder.c:141-166`), and `node_source_free` belongs only to the `source` provider.

### B2. `dummy_source.c` (`fl_dummy` = `NODE_SOURCE_TYPE_DUMMY_ID`, `node_source.h:240`)
- **Type** (`:36-42`): name `"Dummy Feed List Source"`. Capabilities 0. No subscription types (both NULL), no callbacks except `source_new`.
- **`dummy_source_new`** (`:26-34`): `node->icon = icon_get(ICON_UNAVAILABLE)` and `node->source->loginState = NODE_SOURCE_STATE_AUTH_FAILED`, set directly without `set_state` or signals.
- **Use:** only when importing `feedlist.opml` with an unknown `sourceType`. The real id is kept in `node->data` and `available = FALSE` (`node_source.c:226-236`).
- **Behaviour that follows:**
  - The children are still loaded from `feedlist_<id>.opml`.
  - Child feeds get `subscription->type = NULL`, so `subscription_update` and `subscription_auto_update` return early: no fetching (`subscription.c:351, 400`).
  - The source subscription type is NULL, so the source itself never fetches.
  - The 10 s tick: `ensure_login` sees AUTH_FAILED without HIGH and skips.
  - Export writes `sourceType=<original id>`. The subtree file is **not** rewritten, so it is preserved.
- **Node page** (`resources/node.xml.in:40-45`): for `nodeSource.type == "fl_dummy"` it shows "⛔ Unknown account type '…'! … You can 'Convert To Local Subscriptions' from the feed list context menu!". `loginState` is only emitted to JSON for CAN_LOGIN types (`node_source.c:735-738`), so the login-failed boxes are not shown.

---

## C. Every call into node sources from outside `node_sources/`

| Site | Trigger | Behaviour and conditions |
|---|---|---|
| `feedlist.c:342` `node_source_setup_root()` | `feedlist_init` (FeedList singleton creation) | Builds the whole tree with `loading = TRUE`. Then counters, then `loading = FALSE` and `feedlist_schedule_save()` (`:332-354`). |
| `feedlist.c:394-417` `feedlist_get_parent_node()` (static) | Used by add-folder, add-subscription, node-added, is-writable | No selection gives ROOT. `IS_FOLDER(sel)` gives sel. `sel->source->root == sel` (a node source root) gives sel. Otherwise `sel->parent`; the fallback is ROOT. |
| `feedlist.c:462-468` `feedlist_is_writable()` | `node_provider_request_add` (all "New …" actions) | Parent node's `source->root` **provider** has `NODE_CAPABILITY_ADD_CHILDS`. True for both the root provider and the source provider, so it is effectively always true. |
| `feedlist.c:517-528` `feedlist_add_folder(title)` | New Folder dialog OK (`node_providers/folder.c:105`) | If the parent's `source->root` provider lacks ADD_CHILDS, return NULL. Otherwise `node_source_add_folder(parent->source->root, title)`, which checks `is_logged_in` (error box "Login for '%s' has not yet completed! Please wait until login is done.") and dispatches `add_folder`, or `g_print`s if the type has none. The result is then selected. |
| `feedlist.c:530-541` `feedlist_add_subscription(sub)` | Subscription dialog (`ui/subscription_dialog.c:212`), duplicate-confirm "_Add" (`ui/feed_list_view.c:1147`), and through `_check_duplicate`/`_by_url` from DBus (`dbus.c:76`), the command line (`liferea_application.c:115`), web views (`webkit/liferea_web_view.c:204`, `liferea_webkit.c:243`), `ui/subscription_dialog.c:494`, URL DnD (`ui/ui_dnd.c:137`, dead, see I) | **Target = `feedlist_get_parent_node()->source->root`**, so a selection inside a remote source subscribes in that source. The ADD_CHILDS check emits `g_warning("this should never happen!")`. Then `node_source_add_subscription(root, sub)`. For `fl_opml` (no `add_subscription`) this `g_print`s, returns NULL and leaks the subscription. |
| `feedlist.c:543-554` duplicate check | as above | `feedlist_find_node(root, NODE_BY_URL)` searches across **all** sources. A hit opens the "Duplicate Subscription" confirm box. |
| `feedlist.c:570-591` `feedlist_node_added(node)` | Default, webdav, google_reader_api_edit add; the source-creation dialogs; newsbin, search folder and import | Position: if the selection is not a folder, `index(sel in sel->parent->children) + 1`. Parent: `feedlist_get_parent_node()`. Then `node_set_parent` (inherits the parent's source if unset), `db_subscription_update`, `db_node_update`, `feedlist_node_imported`. |
| `feedlist.c:593-600` `feedlist_remove_node(node)` | Delete confirmation (`ui/feed_list_view.c:1121-1143`), **Shift+Delete with no dialog** (`:829-831`), failed import (`export.c:432`) | `node->source->root != node` gives `node_source_remove_node(root, node)`: `is_logged_in`, asserts, type `remove_node` or `g_print`. **`fl_opml` has none, so nothing happens.** A source root (or the default root) gives `feedlist_node_removed(node)`. |
| `feedlist.c:731-770` `feedlist_node_was_moved(node, newParent, pos, interactive)` | DnD (`ui_dnd.c:141`, interactive=TRUE); `node_source_update_folder` (`node_source.c:600-603`, interactive=FALSE) | Relinks children with a position fix for same-parent moves, then `db_node_update`. **If interactive and the node's source type has `REPARENT_NODE`** (only theoldreader), calls `type->reparent_node(node, oldParent, newParent)`. Emits `node-moved`, then `feedlist_node_was_updated` on node, old parent and new parent. |
| `feedlist.c:676-689` save callback | 5 s timer / exit | `node_source_export_feedlist()`, which writes main plus per-source files via the provider export. |
| `feedlist.c:780-845` `feedlist_to_json` | Update Monitor (`shell_actions.c:198-204`, 1 s refresh) | Each subscription carries `syncState` and `nodeSourceId = node->source->root->id`. `nodeSources[]` holds `IS_NODE_SOURCE` nodes `{id, title, state: loginState}`. |
| `node.c:173-187` `node_update_subscription` | Startup, Update All, OPML post-merge | Source root: `node_source_update(node, flags)` and return. Otherwise the feed update is gated by `can_update_now`, then recursion. |
| `node.c:189-204` `node_auto_update_subscription` | 10 s tick | Source root: `node_source_auto_update` and return. |
| `node.c:277-289` `node_set_parent` | everywhere | `if (!node->source) node->source = parent->source`. |
| `node.c:347-348` | node JSON for the node info page | `node_source_to_json`: `{title: root title, type, loginState (only if CAN_LOGIN), actionQueueLength (if a queue exists)}`. |
| `node.c:461-481` `node_can_add_child_feed/folder` | `node_actions_refresh` | The `source->root` **provider** has ADD_CHILDS **and** `NODE_SOURCE_TYPE(node)` has ADD_FEED or ADD_FOLDER. |
| `node_provider.c:82` | first `node_provider_by_name` | Registers the `"source"` provider. |
| `node_provider.h:117` `IS_NODE_SOURCE(n)` | — | `node_provider_is(n, "source")`. **The default root is not a source** (its provider is `"root"`). |
| `item_state.c:32-42` `item_set_flag_state` | `itemlist_toggle_flag` (UI, `item_actions.c:89`, `item_list_view.c:934`) | No-op if unchanged. Otherwise `node_source_item_set_flag(node_from_id(item->nodeId), item, s)`: the type's `item_set_flag`, or `item_flag_state_changed` (memory, DB, vfolder counters, itemlist refresh). |
| `item_state.c:60-67` `item_set_read_state` | `itemlist_toggle_read_status` (`browser.c:169`, `item_actions.c:104`, `item_list_view.c:760, 940`, `itemlist.c:246`), `itemset_mark_read` (mark all read, `item_state.c:115-133` via `node.c:263-273`), duplicate propagation (`item_state.c:91-111`) | No-op if unchanged. Otherwise `node_source_item_mark_read(itemNode, item, s)`, or the local `item_read_state_changed` (DB, vfolders, itemlist, node counters; a transition to read propagates to valid-GUID duplicates). Mark-all-read loops item by item, so remote sources get one call per item. The item's own `nodeId` is used, so marking inside a search folder still routes to the right source. |
| `itemset.c:204-216` | merging fetched items | `allowStateChanges = type & ITEM_STATE_SYNC`. If set, read/flag differences count as changes (`:124-134`) and are merged: read never goes back to unread; flag is copied (`:182-189`). |
| `subscription.c:119-124` | `subscription_can_be_updated` | If the node's source type has CAN_LOGIN and `loginState != ACTIVE`, refuse. Applies to the root **and** its child feeds. |
| `subscription.c:358-364` | `subscription_update` with PRIORITY_HIGH on a **source root** in AUTH_FAILED or AUTH_CHALLENGE | Redirects to `node_source_update(node, flags)`, which retries the login. |
| `actions/node_actions.c:139-143` `new-source` | menu | `node_provider_request_add(source provider)`, which opens the type dialog. |
| `actions/node_actions.c:184-188` `node-convert-to-local` | context menu | `node_source_convert_to_local((Node*)user_data)`. user_data is NULL (see G). |
| `actions/node_actions.c:336-377` `node_actions_refresh` | `node-selected`, `node-updated`, `items-updated`, `new-items`, itemlist `item-updated` | Uses the **selected** node; see the table below. |
| `ui/feed_list_view.c:103-107` | tree model | Expandable = `IS_FOLDER || IS_NODE_SOURCE`. |
| `ui/feed_list_view.c:670-758` popup menu | right click (does **not** change the selection; actions act on the selected node) | See below. |
| `ui/feed_list_view.c:1107-1116` | `request_properties` of the source provider | Rename dialog `rename_node` only. |
| `ui/ui_dnd.c:65-143` | feed list DnD | See below. |
| `db.c:1693` | startup | See E. |
| `plugins/plugins_engine.c:226-229` | startup | Registers the `LifereaNodeSourceActivatable` interface. It has no methods (FIXME, `plugins/node_source_activatable.h:32-37`). |
| `update.c`, `item.c`, `itemlist.c`, `ui/content_view.c`, `ui/liferea_shell.c`, `actions/shell_actions.c` | — | No node-source calls. Only includes and JSON `"source"` keys. "Remove all items" (`node_actions.c:299-309` → `itemlist_remove_all_items`, `itemlist.c:556-571`) is local only: it is allowed for `IS_FEED` or `IS_NEWSBIN`, otherwise error box "You must select a feed to delete its items!". No node-source hook. |

**`node_actions_refresh` enabling (`node_actions.c:336-377`):**
- No selection: the whole group is disabled, but `new-subscription`, `new-folder`, `new-vfolder`, `new-source` and `new-newsbin` are enabled.
- With a selection:

| action | enabled when |
|---|---|
| `remove-selected-feed-items` | always |
| `update-selected`, `node-update` | the provider has UPDATE or UPDATE_CHILDS |
| `node-mark-all-read` | `unreadCount > 0` |
| `node-rebuild-vfolder` | `IS_VFOLDER` |
| `node-properties`, `node-delete` | `allowModify`, where `allowModify = NODE_SOURCE_TYPE(node->source->root) & WRITABLE_FEEDLIST` |
| `node-convert-to-local` | `IS_NODE_SOURCE(node)`, with no capability check |
| `node-export-items-to-file` | always |
| `new-subscription` | `allowModify && node_can_add_child_feed` |
| `new-folder` | `allowModify && node_can_add_child_folder` |
| `new-vfolder`, `new-source`, `new-newsbin` | `allowModify && source root type has IS_ROOT` |

- Always: `mark-all-feeds-read` is enabled when `root->unreadCount > 0`; `mark-feed-as-read` is always TRUE.
- `node-sort-feeds` is not managed, so it is always enabled.

**Popup menu (`ui/feed_list_view.c:670-758`), for the clicked node (or the root if the click was on empty space):**
- `writeableFeedlist`: if the node has a parent, use the **parent's** source type WRITABLE (FIXME `:682`); otherwise TRUE.
- `isRootSource` = the node's source root type is IS_ROOT. `canAddChildren` = the source root provider has ADD_CHILDS.
- Sections, in order:
  1. Valid click: `_Update` (UPDATE capability) or `_Update Folder` (UPDATE_CHILDS) → `app.node-update`.
  2. If writable and `canAddChildren`: submenu `_New` containing `New _Subscription...`, `New _Folder...`, `New S_earch Folder...`, `New S_ource...`, `New _News Bin...`.
  3. If writable and `isRootSource` and the node has children: a new section with `Sort Feeds` → `app.node-sort-feeds`.
  4. Valid click: `_Mark All As Read`, plus `_Export Items To File` if the provider has EXPORT_ITEMS.
  5. Vfolder: `_Rebuild`.
  6. Valid click and writable: `_Delete`, `_Properties`.
  7. Valid click and `IS_NODE_SOURCE` and the type has CONVERT_TO_LOCAL: `Convert To Local Subscriptions...` → `app.node-convert-to-local`.

**DnD (`ui/ui_dnd.c`):**
- Drag start (`:96-108`) is refused unless the dragged node's source type has WRITABLE_FEEDLIST. A source root's own type counts, so OPML and dummy roots and their children cannot be dragged.
- Drop target (`:110-143`): onto a folder or source root means newParent is that node, appended. Onto anything else means newParent is the target's parent, inserted at the target's index.
- `ui_dnd_feed_drop_possible` (`:65-94`) returns FALSE when:
  - either node is NULL, or source == newParent;
  - newParent is inside the dragged subtree;
  - newParent's source type is not WRITABLE;
  - **newParent's source type ≠ the dragged node's source type**, so nothing moves across sources;
  - a folder is dropped where the type is not HIERARCHIC.
- Otherwise `feedlist_node_was_moved(..., TRUE)`.

**Keyboard** (`ui/feed_list_view.c:814-835`): Delete with no modifiers opens the confirm dialog (`feed_list_view_remove`). Shift+Delete calls `feedlist_remove_node` with no dialog. **Neither checks `allowModify`.**

---

## D. `NODE_SYNC_STATE_*` (`node.h:50-55`; field `node.h:86`, "only used for online accounts")

| value | name | meaning |
|---|---|---|
| 0 | `IN_SYNC` | fully synced |
| 1 | `DIRTY_FEED` | the node itself needs syncing |
| 2 | `DIRTY_ITEMS` | item state needs syncing |
| 4 | `INITIAL_IMPORT` | initial reconciliation pending |

- **Set:**
  - `node_source.c:205-211`: `= INITIAL_IMPORT` on every descendant loaded from the per-source file in `node_source_new`. This assigns the whole value.
  - `webdav_source.c:288`: `|= DIRTY_FEED`.
  - `webdav_source.c:307`: `|= DIRTY_ITEMS`.
- **Cleared:**
  - `opml_source.c:143`: `= IN_SYNC` for kept nodes.
  - `&= ~INITIAL_IMPORT` when a local node is matched by the remote list: `google_source_feed_list.c:99`, `reedah_source_feed_list.c:111`, `theoldreader_source_feed_list.c:115`, `ttrss_source_feed_list.c:105`, `webdav_source_feed_list.c:936-937`.
  - `webdav_source_flows.c:276-277` (DIRTY_FEED and INITIAL_IMPORT, before success, with a FIXME) and `:292` (DIRTY_ITEMS).
- **Read:**
  - `webdav_source_feed_list.c:569` (queue an upload for initial-import feeds).
  - `feedlist.c:798-799` (JSON).
  - `resources/update_monitor.xml.in:93-97`: 0 is "ok", >3 is "updating" (any INITIAL_IMPORT combination), 1-3 is "warn". It is shown only for subscriptions whose `nodeSourceId` equals a source id and that are not the source itself (`:142-145`).
- Nodes added by an OPML merge start at 0, because a new GObject is zero-initialised.

---

## E. `db.c` and node sources
- **`db_node_source_cleanup(root)`** (`db.c:1692-1715`):
  - Asserts `root->parent == NULL`.
  - Runs `SELECT node_id FROM node;` (`:766-767`). For each id not found by a recursive tree search from the root (`db_node_source_find`, `:1674-1690`, which matches any node id including source subtrees), it calls `db_subscription_remove(id)` (`DELETE FROM subscription WHERE node_id=?`, `:726-727, 1615-1631`) and `db_node_remove(id)` (`DELETE FROM node WHERE node_id=?`, `:769-770, 1659-1672`).
  - It runs once at startup, after all per-source files are imported (`node_source.c:182-188`).
  - It deletes from `node` while a SELECT on `node` is still stepping.
  - It does not delete items. Orphaned items, search-folder items and subscription metadata are purged on the **next** `db_init` (`db.c:578-607`).
- **`node_source_remove_from_db`** (`node_source.c:749-759`) calls `db_node_remove` for the root and any descendants that still have that root.
- **`remoteReadStatus` / `remoteFlagStatus`** (`item.h:72-73`) are **declared only and never read or written anywhere**, including `node_sources/`.
- Remote item state reaches the database only through the itemset merge (`itemset.c:179-191`, `db_item_update`) and through `item_read_state_changed` / `item_flag_state_changed` (`db_item_state_update`).

---

## F. UI resource strings
`translatable` means the string is marked `translatable="yes"` in the .ui file.

**`resources/ui/node_source.ui`** (AdwDialog `node_source`):
- Header title GtkLabel: "Select source" (not translatable).
- `cancelBtn`: "_Cancel" (use-underline).
- `applyBtn`: "_Add" (suggested-action, initially insensitive).
- GtkListBox `type_list`: single selection, margins 12, width-request 400, inside a scrolled window (no horizontal scrollbar, vexpand).
- default-widget `applyBtn`, focus-widget `type_list`, follows-content-size, height-request 300.
- Rows are built in code (`node_source.c:441-462`): a label with markup set to `type->name` (**not passed through `_()`**), wrap word, xalign 0, margins 6/6/12/12.
- Row selection makes `applyBtn` sensitive (`:352-358`).

**`resources/ui/new_node_source.ui`** (AdwDialog `new_node_source`; generic account dialog, not used by `fl_opml`):
- Title "New Account". Focus widget `usernameEntry`. AdwHeaderBar width 400.
- Label `label`: placeholder "LABEL REPLACEME", replaced by `type->addInfo` as markup (use-markup, wrap).
- `nameEntry`: "Title in feed list", prefilled with `type->name`.
- `usernameEntry`: "Username".
- `passwordEntry` (AdwPasswordEntryRow): "Password".
- `serverEntry`: "Server", input-purpose url, text "https://", initially hidden. It is set to `type->url` if present, otherwise shown (`node_source.c:405-416`).
- `applyBtn`: "_Add".
- None of these strings is translatable.
- The OK handler (`node_source.c:360-385`): `node_source_new(node, type, url)`, `node_set_title(name)`, `subscription_set_auth_info`, `feedlist_node_added`, `node_source_update(node, 0)`, close.

**`resources/ui/opml_source.ui`** (AdwDialog `opml_source`):
- Title "New OPML Source" (not translatable). Focus widget `locationEntry`.
- Label `label1`: "Please specify a local file or an URL pointing to a valid OPML feed list." (translatable, wrap).
- AdwEntryRow `locationEntry`: title "Location" (not translatable), hexpand.
- GtkButton `select_button`: "_Select File" (translatable).
- GtkButton `applyBtn`: "_Add" (translatable, suggested-action, halign end).

**Other strings in the flows:**
- File chooser: "Choose OPML File", "_Open", "OPML Files", "All Files".
- `_("New OPML Subscription")` default title; `_("New Subscription")` default feed title.
- Error box "Login for '%s' has not yet completed! Please wait until login is done."
- Info box "The '%s' subscription was successfully converted to local feeds!"
- Delete confirmation:
  - Title "Deletion Confirmation".
  - Body "Are you sure that you want to delete \"%s\" and its contents?" (folder) or "Are you sure that you want to delete \"%s\"?". For a source root the second text is used, because `IS_FOLDER` is false.
  - Button "_Delete".
- Node page texts (`resources/node.xml.in:40-69`): dummy "Unknown account type"; loginState 3/4 "⛔ Account login for '{{title}}' failed!" plus "Please check your credentials!"; 1 "⚠️ Account login for '{{title}}' is in progress..."; 0 "⚠️ Account login for '{{title}}' has not yet started."
- Update Monitor "Account Sync" (`update_monitor.xml.in:127-153`): state 0 "Not connected yet.", 1 "Logging in...", 2 "Active", 3 "Login failed!", >3 "code N". Empty list: "You currently have no accounts configured."

---

## G. "Convert To Local Subscriptions..." and "Sort Feeds"

### G1. Convert To Local Subscriptions
- **Menu entry:** shown only when the clicked node is `IS_NODE_SOURCE` and its type has `CONVERT_TO_LOCAL` (`ui/feed_list_view.c:746-751`). Types with it: `fl_google_reader`, `fl_miniflux`, `fl_reedah`, `fl_theoldreader`, `fl_ttrss`, `fl_webdav`. **Not** `fl_opml` or `fl_dummy`, even though the dummy page tells the user to use it.
- **Enabled** whenever the *selected* node `IS_NODE_SOURCE` (`node_actions.c:364`).
- **Actual 2.0.4 behaviour:** `ui_popup_add_convert_to_local` passes `user_data`, which is NULL, to `node_source_convert_to_local`. The `g_assert(node == node->source->root)` dereferences NULL and the program **crashes** (`node_actions.c:184-188`, `node_source.c:699`). There is no confirmation dialog despite the "...".
- **Intended behaviour** (`node_source.c:672-723`), applied to the selected source root:
  1. Cancel update jobs owned by the node, its subscription and its source.
  2. `node->source = default root source`; `node->provider = folder`; `subscription = NULL`; `data = NULL`. All are leaked.
  3. For each child, recursively for folders:
     - `node_source_set_state(child, MIGRATE)`. The child's source is still the old one at this point, so the first call sets the old source's loginState to MIGRATE and emits `node-updated`.
     - Cancel the child's and its subscription's jobs.
     - Subscription type → feed.
     - `child->source = default`.
  4. `feedlist_schedule_save()`, then the info box.
- **Side effects:**
  - `feedlist_<id>.opml` is never deleted (orphan file).
  - `syncState` and `feed-id` metadata remain.
  - Node ids, and so items, are kept.
  - The node becomes a plain folder.

### G2. Sort Feeds
- **Popup entry** `Sort Feeds` → `app.node-sort-feeds`. Shown only when the clicked node (or the root) passes `writeableFeedlist` (the parent's source), its source root type is IS_ROOT (default source only, so never on a source root), and `node->children != NULL` (`ui/feed_list_view.c:711-717`).
- **Tools menu** `_Sort Feeds` uses action `node-sort-feeds` **without the `app.` prefix** (`resources/ui/mainwindow.ui:340-343`), so it never resolves.
- **Handler:** `ui_popup_sort_feeds` → `feed_list_view_sort_folder((Node*)user_data)` with user_data NULL, which returns immediately (`actions/shell_actions.c:207-211`, `ui/feed_list_view.c:1076-1077`). **Sort Feeds is a no-op in 2.0.4.**
- **Intended behaviour** (`feed_list_view.c:1071-1090`), on the given folder only, not recursive:
  1. `g_slist_sort` the children by `strcmp(g_utf8_casefold(title))`, ascending. This is a casefolded byte compare, not locale collation, and a NULL title would crash.
  2. Emit `node-removed` then `node-added` for each child in the new order, to rebuild the view.
  3. Re-select the previous selection.
  4. `feedlist_schedule_save()`. There is no DB update.

---

## H. Tests in `src/tests`
- **No tests exist for `opml_source`, `dummy_source` or `default_source`.** `tests/node_sources/` holds only a podman/Miniflux manual setup (README, compose file, `start.sh`).
- **`tests/subscription.c` framework-related cases** (`:217-339`, registered `:465-474`):
  - `/subscription/node-source-update-skipped-{not-logged-in, login-in-progress, auth-failed, auth-challenge, migrate}`. Each checks that a feed node whose source type has CAN_LOGIN and loginState ∈ {NONE, IN_PROGRESS, AUTH_FAILED, AUTH_CHALLENGE, MIGRATE} gives `subscription_can_be_updated(s, PRIORITY_HIGH) == FALSE`, and that it becomes TRUE once ACTIVE.
  - `/subscription/startup-update-default-interval` (-1, flags 0 → TRUE), `startup-update-custom-interval` (60 → TRUE), `startup-update-skips-never-update` (-2, flags 0 → FALSE), `manual-update-ignores-never-update` (-2, HIGH → TRUE).
  - `/subscription/can-be-updated-{yes, no-discontinued, no-already-running, command, file, no-invalid-uri, no-invalid-uri2, no-empty-uri, short-domain(FALSE, FIXME)}`.
  - Interval, cache-age and min-interval tables.
- **Remote-source suites** exercise the framework. Their fixture writes `common_create_data_filename("feedlist_<id>.opml")` **before** `node_source_new`, which exercises `opml_source_import_tree_from_file` and the INITIAL_IMPORT flagging. It then calls `node_source_new(root, type, url)`, `subscription_set_auth_info`, `feedlist_node_added` and `node_source_update(root, 0)`, and `fx_free` calls `feedlist_node_removed(root)` (`tests/google_source.c:269-298`).
  - `google_source.c:653-664`: login, wrong-password, remote-feeds-imported, remote-feed-without-folder, subscription-list-fails, remote-read-state, remote-feed-added, remote-feed-moved, remote-feed-removed, add-subscription (`node_source_add_subscription`), remove-subscription (`node_source_remove_node`), mark-read-pushed (`item_set_read_state` → type `item_mark_read`).
  - `reedah_source.c:641-652`: the same 12 cases.
  - `ttrss_source.c:701-713`: the same, plus login-http-error.
  - `theoldreader_source.c:520-530`: login, wrong-password, remote-feeds-imported, remote-feed-without-folder, subscription-list-fails, remote-read-state, remote-feed-added, remote-feed-moved, remote-feed-removed, local-feed-dropped, local-feed-without-id-refetched.
  - `webdav_source.c:721-735`: empty-local-and-remote, remote-feeds-imported, local-feeds-uploaded, wrong-password, **login-retry-only-when-manual** (`node_source_auto_update` keeps AUTH_FAILED with no requests; `subscription_update(HIGH)` reaches ACTIVE), mkcol-fails, slow-index-upload, remote-feed-added, local-feed-added, remote-feed-moved, local-feed-moved (`feedlist_node_was_moved(..., TRUE)`), remote-feed-removed, remote-folder-removed, local-feed-removed, local-folder-removed (`feedlist_remove_node`).

---

## I. Bugs and oddities
1. **OPML interval units** (`opml_source.c:38, 272`): 86400 is minutes, so the source auto-refreshes every 60 days, not daily. It also overwrites any stored interval at every startup.
2. **OPML children are never auto-updated.** `node_auto_update_subscription` stops at source roots (`node.c:194-198`). Children are refreshed only after a *processed* OPML fetch (`opml_source.c:221`), with flags 0. A 304, a fetch error or a parse failure means no child updates at all. Update All also skips them (`node.c:178-181`).
3. **Remote command execution and local file reads from a remote OPML.** `opml_source_merge_feed` creates subscriptions from untrusted `xmlUrl` with no `|` check (`:79-81`). `subscription_update` allows commands (`subscription.c:380`). Absolute paths and `file://` are read locally (`update_job.c:474-479`). The per-source file is later imported as trusted (`:238`). The untrusted check exists only in `export.c:206`.
4. **XPath injection and fragility** (`:73-75, 129, 132`): URLs or titles containing `'` give invalid XPath, so the node is "not found" and is removed or re-added on every update.
5. **Redirect churn** (`:129`): after a 301/308, `subscription_get_source` ≠ the OPML `xmlUrl`, so the feed is deleted (with its items) and re-created on every OPML update.
6. **Merge matching:** global URL matching means remote moves are ignored. A folder that exists anywhere in the old doc but not under the current parent hits "bad! bad! very bad!" and its subtree is dropped (`:94-115`). The folder lookup matches any child type, takes the last match, and `g_str_equal` crashes on a NULL title (`:98-103`). The recursion reuses the old-doc root (FIXME `:110`). Outlines with neither title nor url are skipped with their children (`:69-70`). Only exact-case `xmlUrl` is recognised. Merged nodes get no `db_node_update`.
7. **`oldDoc` is not NULL-checked** (`:187-193`).
8. **The title replacement compares against a translated string** (`:195`), so it breaks if the locale changes.
9. **An empty location is accepted** in the OPML dialog (`:312`). Windows paths would not be recognised as files, because only `/` and `file://` are checked.
10. **Legacy migration can lose data** (`:242-247`): the legacy file is unlinked before the new one is written. For **dummy** sources, which never export (`node_source.c:253-255`), the subtree is lost on the next start.
11. **OPML sources cannot be deleted or renamed via menus.** `allowModify` uses the source's own type, which has no WRITABLE (`node_actions.c:355, 362-363`). The popup shows Delete/Properties because it checks the parent's source (`feed_list_view.c:681-683`, FIXME). Only the Delete key works, and it ignores `allowModify` (`feed_list_view.c:819-831`). Deleting a child of an OPML source via the Delete key shows a confirmation, then nothing happens (no `remove_node`, `g_print`, `node_source.c:638-641`).
12. **`feedlist_add_subscription` while an OPML-source node is selected** silently does nothing and leaks the subscription (`feedlist.c:540`, `node_source.c:569-572`). File → Import and new folders also land inside whatever source the selection belongs to (`export.c:426-428`, `feedlist.c:583`). On a failed import inside an OPML source the folder is not removed.
13. **`feedlist_node_added` position bug** (`feedlist.c:577-583`): when a source root is selected, the position is computed in the root's parent list but applied to the source's child list.
14. **Convert To Local crashes** (NULL user_data, `node_actions.c:187`). The action is enabled for every source regardless of capability (`:364`). It leaks and leaves the per-source OPML file behind. FIXME double-free note at `node_source.c:719-720`.
15. **Sort Feeds is inert** (NULL user_data, `shell_actions.c:210`). The Tools menu action lacks the `app.` prefix (`mainwindow.ui:341`).
16. **Popup menu vs actions:** the menu is built for the clicked node, but actions act on the selection. A right click does not select (`feed_list_view.c:775-801`).
17. **The `default_source_free` timer cleanup never runs** (root provider `free` is NULL). **`node_source_free` runs only if `node->data != NULL`** (`node.c:60-61`), so OPML sources and most sources leak their `nodeSource` and never call `source_free`.
18. **The URL-drop branch in DnD is dead:** `ui_dnd_feed_drop_possible(NULL, …)` returns FALSE before the `if (!node)` branch (`ui_dnd.c:68, 132-139`). Source roots can never be dragged, so source reordering is impossible.
19. **The dummy source can be made "ACTIVE" by a manual update** (`subscription.c:358-362` → `ensure_login` → NONE → ACTIVE, which sets `available = TRUE`), even though nothing can update. Its node page advertises Convert To Local, which is not offered for it.
20. **`node_source_remove` comment vs behaviour:** the comment says online accounts never delete nodes, but `feedlist_node_removed` deletes all children and their items first (`feedlist.c:609`).
21. `opml_source_delete` and `node_source_remove` both unlink the file (double `opml_export_remove`, `opml_source.c:300`, `node_source.c:777`).
22. **`db_node_source_cleanup`** deletes rows while iterating a SELECT on the same table (`db.c:1703-1712`). Item purge is deferred to the next startup.
23. **Source-type names in the dialog are never translated**, because there is no `_()` around `type->name` (`node_source.c:448, 408`). `on_node_source_type_response` casts an AdwDialog with `GTK_DIALOG` (`node_source.c:390`), which gives a GLib type warning.
24. **Stale persistence comment** (`node_source.h:60-65`).
25. **`remoteReadStatus` / `remoteFlagStatus` are dead fields** (`item.h:72-73`).
26. **Inverse logic:** `startup-feed-action` 0 means update at startup. The fallback in code is 1 but the gschema default is 0 (`default_source.c:56-57`).
27. **New sources always log `g_warning("cannot open …")`** and start `available = FALSE` (`opml_source.c:250-251`).
