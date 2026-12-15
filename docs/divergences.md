# Divergences from Liferea

Crea matches liferea 2.0.4 in behaviour and shortcuts. Every place it deliberately differs is listed here with the reason. Add an entry whenever a phase fixes a liferea bug or cannot reproduce a feature exactly. Candidate bugs are listed in the gotcha sections of the [core](liferea/core-inventory.md) and [UI](liferea/ui-inventory.md) inventories.

| Area | Liferea | Crea | Reason |
|---|---|---|---|
| Platforms | Linux (GTK4, libadwaita) | Linux, Windows, macOS (Avalonia) | User requirement: multi-platform |
| Web engine | WebKitGTK 6 | Bundled Chromium (CefGlue.Next) | Same rendering on every OS; user decision |
| Settings store | GSettings | JSON file with the same keys and defaults | GSettings is Linux-only |
| Shortcuts on macOS | n/a | Ctrl replaced by Cmd; everything else identical | Platform convention; user decision |
| Plugins | libpeas, Python/GJS | C# assemblies against `Crea.Sdk` | Project requirement: C# plugins |
| YouTube items | `media:description` only used as image alt text | Thumbnail and description text both shown | AGENT.md requirement; liferea hides the description |
| Theme fallback | Follows the desktop color scheme; light when there is no preference | Follows the OS; **dark** when there is no preference or it cannot be read | User preference |
| URI sanitizing | Unescape then re-escape: `%25` became a bare `%`, `%2F` a path separator | One pass: existing `%XX` kept byte for byte, bare `%` escaped as `%25`, relative references escaped too | Logical bug: sanitizing changed which resource a URL names |
| Item links | Accepted only if the untrimmed text starts with `/`, `http://`, `https://` or `gopher://` | Trimmed first, then checked | Logical bug: pretty-printed feeds (`<link>\n  https://…</link>`) lost every link |
| `unxmlize` | Stopped at the first named HTML entity (`&nbsp;`), losing the rest of the text | Named HTML entities understood | Logical bug: teasers and titles were cut short |
| XHTML extraction | Copied the feed root's default namespace onto the `div`, producing two `xmlns` attributes for Atom | Only prefixed namespace declarations are copied | Logical bug: duplicate attribute |
| RFC 822 numeric zones | Passed the whole remainder (e.g. `+0100 (CET)`) to the zone parser, which rejected it and fell back to UTC | Reads the leading `+hhmm` / `+hh:mm` token | Logical bug: correct offsets were discarded |
| Node ids | Random letters `a`–`y` (exclusive upper bound) | `a`–`z` | Off-by-one; ids stay compatible |
| HTML page formats | ld+json and HTML5 parsers also ran after a feed was parsed or a feed link discovered, adding page items | Run only when there is no feed and no feed link | Logical bug: duplicate or unrelated items |
| Atom entry order | Entries with equal dates came out reversed (`g_list_insert_sorted`) | Stable newest-first sort keeps document order | Logical bug |
| Atom feed date | Never initialised; undated entries got 0 or a stale value | Defaults to the parse time, as for RSS | Logical bug |
| Atom `generator` | Without version or URI a null value was stored | The generator name is stored | Logical bug |
| RSS channel `pubDate` | An unreadable date set the feed date to 0 (items dated 1970) | The parse time is kept | Logical bug |
| Null metadata | `admin:*` without `rdf:resource`, `cc:License`, Media RSS ratings without count/max stored null values | Skipped | Logical bug |
| Values put into HTML | RSS text input form, `cc:license` link and ld+json event image inserted raw | Escaped | Security |
| `syn:updatePeriod` monthly | 30 weeks | 30 days | Logical bug |
| Media RSS | Yahoo's URI (used by YouTube) recognised only via the `media` prefix; relative URLs glued as `homepage + "/" + url` | Both URIs registered; RFC 3986 resolution | Logical bug |
| HTML5 article dates | `time@datetime` read through XHTML extraction as RFC 822: never parsed | Attribute read directly, ISO 8601 then RFC 822 | Logical bug |
| Page description | `<meta name="description">` read from element text: always empty | Read from `content` | Logical bug |
| ld+json WebPage name | Set the node title directly | Becomes the parse result title | Parsing has no side effects in Crea |
| Gopher | Took 26 items (`> 25`) | 25 | Off-by-one |
| iTunes keywords | Empty keywords (`a,,b,`) added as empty categories | Skipped | Logical bug |
| Auto-discovery | Triggered the new download from inside the parser | Reported in the result; the update pipeline follows it | Parsing has no side effects in Crea |
| OPML unknown `type` | No node kind for e.g. `type="link"`: the node had no provider | A feed if the outline has a URL, otherwise a folder | Logical bug: other readers' OPML files broke the import |
| OPML `xmlurl` / `xmlURL` | Recognised when guessing the type, then only `xmlUrl` was read, so the feed had no URL | All three spellings read | Logical bug |
| OPML non-`opml` root | Reported an error but returned success | Import fails | Logical bug |
| OPML node source without `sourceType` | A broken node was added anyway | Skipped with an error | Logical bug |
| Database migrations | Migrated schema versions 5–10 (liferea 1.4–1.16) | Creates and opens version 11 only; older or newer files are refused | Crea never wrote older versions; liferea 1.16+ files open unchanged |
| Stored metadata | Saved by `REPLACE` per row number, so values removed from an item or subscription stayed in the database and came back | Rewritten whole in one transaction | Logical bug |
| Startup cleanup | Ran `DELETE FROM search_folder_items WHERE comment = 1` on a table without that column (silently failed) | Statement dropped | Dead code |
| Files and folders | `~/.config/liferea`, `~/.local/share/liferea/liferea.db`, GSettings | Per-OS folders named `crea`/`Crea`, `crea.db`, `settings.json` (same keys) | Multi-platform; Crea does not touch liferea's files |
| `active-plugins` default | `['gnome-keyring']` | Empty until Crea's bundled plugins exist (phase 13) | No plugin with that id yet |
| Update jobs | GLib flow jobs with callbacks | `UpdateQueue.SubmitAsync` returns `Task<UpdateResult>`; same two priority lanes, `max-update-threads`, cancel by owner and "Updating (n / m)" counter | Modern async; a result that arrives after its owner was cancelled is dropped, as liferea's cancelled callbacks were |
| HTTP Digest authentication | libsoup answered Basic and Digest challenges | Basic only | Crea answers challenges itself so credentials never follow a redirect to another host; Digest is rare for feeds |
| Privacy header | "Do Not Sell" setting sent `DNT: 1`, the same as "Do Not Track" | `do-not-sell` sends `Sec-GPC: 1` | Logical bug: the setting had no distinct effect |
| 429 back-off | Hosts compared by their first 4 bytes, so `news.example` blocked `news.other` | Whole host, case-insensitive | Logical bug |
| Cache-Control rounding | `(max-age − age) / 60` divided as integers before rounding up: 90 s became 1 minute | Rounded up from seconds: 2 minutes | Logical bug |
| Gopher | Sent `//selector`, left status 0 ("request was cancelled"), never finished on a failed connection | Sends `selector`, status 200, errors end the update; 120 s limit for the whole exchange | Logical bugs |
| Download size | Unlimited | 50 MB for HTTP, 5 MB for gopher | A hostile feed could exhaust memory |
| XSLT filters | A failing stylesheet left empty data without an error | The error is reported as a filter error | Logical bug: the feed broke silently |
| Environment variables | `LIFEREA_UA`, `LIFEREA_UA_ANONYMOUS`, `LIFEREA_FEED_CMD_TIMEOUT` | `CREA_UA`, `CREA_UA_ANONYMOUS`, `CREA_FEED_CMD_TIMEOUT` | Crea's own name |
| File sources | Absolute Unix paths and `file://` | Also fully qualified Windows paths | Multi-platform |
| Session cookies | A read-only libsoup jar on `session_cookies.txt`, which could also hold cookies servers set during the session | The file is read once; `Set-Cookie` from feed servers is ignored | The file carries login cookies; cookies servers set are mostly tracking |
| Syndication interval | `updateFrequency × updatePeriod` (twice an hour → 120 minutes) | `updatePeriod ÷ updateFrequency` (→ 30 minutes) | Logical bug: frequency counts updates per period; liferea's `min-interval` cases adapted |
| Feed update hints | `ttl` and `syn:*` read during parsing, then overwritten with 0 from the HTTP result | Kept from the parse; a 304 keeps the previous values | Logical bug: the hints never took effect |
| Per-feed cookies | Overwritten with nothing after every update | Kept until the source changes | Logical bug |
| Discovered feed links | The HTML page's ETag and Last-Modified were stored and sent to the discovered feed | Not stored | Logical bug: a conditional request with another resource's validators |
| Network state | NetworkManager over D-Bus; `intranet-connectivity` chose between site and global connectivity | .NET network availability (any usable interface) | Portable; a Linux NetworkManager reader is planned for phase 12 |
| Favicon URLs | Tried 11 (`> 10`); a list of tried URLs was kept but never consulted, so pages could repeat them | At most 10, never one twice; only http(s), never files or commands a page names | Off-by-one, loop, and a page could make liferea read local files |
| Favicon types | `image/svg+xml` regex unescaped (never matched); SVG decoded by librsvg | Regex fixed; SVG is not decoded (no SVG rasteriser), the next candidate is tried | Logical bug; no SVG library in the stack |
| Favicon scaling | Width and height clamped to 256 separately, distorting wide icons | Scaled to fit 256×256 keeping the aspect ratio; images over 4096×4096 pixels refused | Logical bug; decompression-bomb guard |
| Blogroll download | Counted as a feed in "Updating (n / m)" | Not counted | It is not a feed |
| Notification text | "Liferea won't updated it anymore!" | "Crea won't update it anymore!" | Typo; Crea's name |
| Search folder "any" rules | A negated rule was judged by its unnegated check, so "does not contain" could never add an item and a holding negated rule could keep one out | Each rule holds or not after negation; "any" needs one, "all" needs every one | Logical bug (`itemset_check_item`) |
| Cache "disabled" | Treated as unlimited | Keeps only what the feed currently contains (flagged items stay) | Logical bug: the setting had no effect of its own |
| Items known from another feed | Marked read after being stored, and never stored again, so they stayed unread | Arrive read | Logical bug |
| "Unread only" in search folder views | Read from the node instead of the search folder (garbage) | The search folder's own setting | Logical bug |
| Item history | Meant to keep 250 entries; the removal looked for the list itself and never dropped any | Oldest entries dropped beyond 250 | Logical bug |
| Previous/next read item | Selected the item's parent node, so a news bin copy opened the original feed, where the copy is not listed | Selects the node the item is in | Logical bug |
| Gopher item text | `strstr ("gopher://", link)` the wrong way round: gopher items never got their text | Fetched, and the text escaped inside `<pre>` (liferea inserted it raw) | Logical bug; markup injection |
| Comment feed errors | Error message pasted into the JSON unescaped | Proper JSON | A quote in the message broke the comments view |
| Item articles and comment feeds | Any URL the feed named, `file://` included | Only http(s) and gopher | A feed could make liferea read local files |
| Default feed list | Language cut to two letters, so `feedlist_pt_BR.opml` was never used | Full culture name first, then the language, then English | Logical bug |
| New item count | Counted items the cache limit dropped in the same merge | Counts only items kept | Logical bug, invisible in practice |
| Unreadable feed list | Aborted the process (`g_error`) | Startup stops with an error naming the backup copy; the app shows it | Same outcome without a crash dump |
| Plugin description | `.plugin` key files (`Module`, `Loader`, `Name[de]`, ...) | `plugin.json` with `id`, `assembly`, `localized` names (see docs/plugins.md) | C# plugins; JSON is what .NET reads natively |
| Plugin menu items | Plugins edited the GTK menus themselves | `IActionRegistry.AddToolsMenuItem`, removed with the plugin | Plugins cannot reach Avalonia menus safely; liferea plugins appended to Tools anyway |
| Plugin settings | Each plugin brought its own GSettings schema or ini files | `IPluginSettings`: one JSON file per plugin in the config folder | GSettings is Linux-only |
| Credential lookup | Queried per subscription while the feed list was imported | Queried for all subscriptions after the feed list loaded, before the first download | Same result: credentials are in before anything is fetched |
| Node source plugins | `LifereaNodeSourceActivatable`, an empty interface | Not provided | Nothing used it |
| Plugin failures | A Python exception was printed and the signal handler carried on | Activation errors disable the plugin for the session; handler and action errors are reported; Crea is never affected | Robustness |
| Page rendering | Handlebars templates, htmlview.js, DOMPurify and Readability.js running in WebKit | Pages built in C# (`Crea.Rendering`: AngleSharp, HtmlSanitizer, SmartReader); the web view only shows them | User decision: every rendering rule is unit-tested |
| `user.js` hooks | `hookPreItemRendering`/`hookPreNodeRendering` received the JSON before rendering | Only the post-rendering hooks run; they receive the page data | Pages are rendered before they reach the web view |
| Item header fields | Author, creator and "shared by" inserted as raw HTML outside DOMPurify's reach | Sanitized like the content | Script injection through feed metadata |
| Categories | Shown escaped twice (HTML metadata rendered as text) | Rendered as sanitized HTML | Logical bug |
| View counts | Template read `mediaViews`; the key is `mediaviews` | Shown | Logical bug (UI bug 10) |
| Fallback image | An enclosure without MIME type overrode every other choice | Used only when no image enclosure, thumbnail or gravatar exists | Logical bug (UI bug 10) |
| YouTube description | `mediadescription` only as the thumbnail's alternative text | Shown as text below the thumbnail unless the description already says it | AGENT.md requirement |
| Title duplicate removal | An item without title removed the first element without text | Skipped for empty titles | Logical bug |
| Outer paragraph | Wrapped block content in `<p>` through the DOM | Wraps inline content only | A `<p>` holding blocks falls apart when the page is parsed |
| Inline SVG size | Set `heigth`, so the height never applied | Width and height set | Typo |
| Comments state | "FIXME handle status and errors": a fetching or failed comment feed showed "Comments (0)" | Shows "Loading comments…" or the error | Completes liferea's FIXME |
| Comments of feeds ignoring comments | Fetched and shown regardless | Neither fetched nor shown; the comments link stays | The setting had no effect |
| Item text direction | Taken from the description's markup when the title was empty | Taken from its text | A tag's letters decided the direction |
| Text direction rules | FriBidi's strong-character classes | Unicode right-to-left script ranges; other letters are left-to-right | No bidi class API in .NET |
| Forms in feed content | Kept by DOMPurify | Removed | Phishing; feeds have no use for forms |
| Content security policy | Inline and eval scripts allowed from anywhere | Only Crea's and the user's scripts (`crea:`); images and media from the web, data and gopher | Nothing needs more |
| Dark theme in pages | `prefers-color-scheme` media queries | `data-theme` on `<html>` from Crea's resolved theme | AGENT.md: pages follow Crea's theme |
| Gopher pages | Server text pasted into the page as HTML; every byte decoded as Latin-1; `\r` kept in links; lines after the `.` terminator shown | Escaped; UTF-8 when valid, else Latin-1; `\r` trimmed; menu ends at `.` | Script injection and logical bugs |
| Discontinued notice | "Liferea won't updated it anymore." | "Crea won't update it anymore." | Typo; Crea's name |
| Re-showing an item | A → feed → A did not render A again | Rendered | UI bug 5 |
| `user.css` | `~/.config/liferea/liferea.css`, seeded from a template with `//` comments (not valid CSS) | `<config>/user.css` with valid comments, read for every page | Crea's name; valid CSS |
| Space in the item list | The window's handler always took plain Space first, so the item list's "Space toggles read" never ran; Space also skimmed while typing in the search box | Space skims when it is the `browse-key-setting` key; otherwise Space in the item list toggles the read state; text entries keep their keys | UI bug 1 |
| Delete in the feed list | Forwarded by the window's handler and handled by the feed list as well, so it could fire twice | Handled once | UI bug 2 |
| Closing a tab | The close button closed the last tab, not the clicked one | Closes the clicked tab | UI bug 4 |
| Shortcuts window | Listed 14 shortcuts | Lists every accelerator and the window's single keys | Completeness |
| Skim key on macOS | n/a | Ctrl+Space stays Ctrl+Space (only accelerators change to Cmd) | Cmd+Space is the system's (Spotlight) |
| Save Link As | Did nothing without a download plugin | Says that no download plugin is active | Silent failure |
| Copying links | To the CLIPBOARD and PRIMARY selections | To the clipboard only | Avalonia has no PRIMARY selection API |
| Web pages' colour scheme | WebKit followed the GTK theme | `prefers-color-scheme` follows Crea's resolved theme (dark unless the OS asks for light) | AGENT.md theme rule |
| `liferea:` scheme | CORS-enabled so ES modules load | `crea:` is local, not fetch- or CORS-enabled, and answers carry no CORS headers | A web page in a tab could otherwise read Crea's rendered pages (the user's items) |
| `disable-javascript` | One WebKit view switched scripting per load | The item view holds two Chromium browsers: Crea's pages with scripts, web pages per the setting | Chromium fixes scripting when a browser is created; same behaviour |
| Alt+F4 in a page | Handled by the window manager | Taken by Crea and closes the window | Chromium would destroy its own native window and crash the process |
| Command sources in the properties dialog | Read the choice from `feed_loc_cmd`, a widget that did not exist, so a command source could never be set | Command sources can be set | UI bug 7 |
| Authentication dialog | Filled the user name into a widget the dialog no longer had | The user name comes from the address or the credentials tried | UI bug 8 |
| Plugin configure button | Enabled once and never again when the switch changed | Follows the switch | UI bug 13 |
| Subscribing from a page | `feed:` subscribed to whatever followed it, so a page could add a command subscription (`feed:\|command`) that then ran | Pages (the `feed:` scheme, "Subscribe...") may subscribe to http and https addresses only | Remote code execution |
| Manual browser command | A command that started with `%s` ran the address as the program | Refused: the program comes from the setting, never from the address | Code execution through a link |
| Credentials in the address | Pasted into the address unescaped, so a `:` or `@` in them broke it | Escaped | Logical bug |
| "Advanced ..." in the simple subscription dialog | Opened the full dialog with `https://`, dropping what was typed | Starts from what was typed | Lost input |
| Empty names | A folder, news bin or search could be created with an empty name | The dialog stays open until a name is given | Nameless nodes cannot be told apart |
| Intelligent Tracking Prevention | A WebKit preference | Not offered | Chromium has no such switch |
| Proxy auto-detection label | "Auto Detect (GNOME or environment)" | "Auto Detect (system or environment)" | Crea runs on Windows and macOS too |
| Export Items To File | "]]>" in a description ended the CDATA section early, breaking the file; channel description and generator name Liferea | "]]>" split across sections; Crea's name | Logical bug; Crea's name |
| Feeds of a node source | `subscription_update` allowed commands and local files for every subscription, so an OPML document or account could make Crea run a command or read a file (`\|cmd`, `/path`, `file://`) | Only addresses the user typed may be commands or files; feeds a node source creates fetch web addresses only, and an OPML document's command outlines are skipped | Remote code execution (framework bug I3) |
| Node source folders | Ids `<type id>-folder-<remote id>`, so two accounts of one type shared their folders | `<root id>-folder-<remote id>` | Logical bug (B10) |
| Moving feeds between node sources | Drops were allowed when both sources had the same type, so a feed could move from one account into another | Only within the same source | Logical bug |
| Deleting, renaming and moving a node source | The actions used the source's own type, so an OPML source could not be deleted or renamed from the menu, and no source could be dragged | A source root is managed by the list around it | Framework bugs I11 and I18 |
| Unknown node source types | A manual update made the stand-in "active" though nothing could update; the page offered "Convert To Local Subscriptions", which the menu did not | Never active; can be converted; its page names the unknown type instead of `fl_dummy` | Framework bug I19 |
| Subscribing inside a source that adds no feeds | The subscription was dropped silently | It goes to the root of the local feed list | Lost input (I12) |
| Importing a feed list while a node source is selected | The imported folder went into the source, where the next sync removed it | It goes into the local feed list | Lost data (I12) |
| Node source tree file that cannot be read | Its nodes were cleaned out of the database at startup, and the next save overwrote the file with an empty tree | The file is kept, the source unavailable, and the database cleanup skipped until it reads again | Never risk data |
| Legacy node source tree files | Imported from `~/.cache/liferea/plugins/<id>.opml`, deleted before the new file was written | Not read: Crea never wrote them | Data loss in liferea (I10) |
| "Convert To Local Subscriptions..." | Crashed (no node was passed); meant to leave the source's tree file behind | Converts the source and deletes its tree file | Framework bug I14 |
| "Sort Feeds" | Did nothing (no node was passed; the Tools menu action had no `app.` prefix) | Sorts the folder's children by title, ignoring case | Framework bug I15 |
| OPML source interval | 86400 minutes (60 days): the constant meant a day in seconds | 1440 minutes, once a day | Logical bug (I1) |
| OPML source feeds | Fetched only after a new download of the document (every 60 days) | Each on its own interval, as in the local feed list | Logical bug (I2) |
| OPML source merge | XPath built from titles and addresses (a quote broke matching), moves ignored, feeds re-created after a permanent redirect, folders it could not place dropped with their contents, outlines without title or address dropped with their contents, new feeds fetched twice | Matched by address (also the address before a redirect) and folder title; moves followed; contents of such outlines kept; new feeds fetched once | Logical bugs (I4–I6) |
| OPML source default title | Compared with the current translation, so a title from another language was never replaced | Either the current or the English default title is replaced by the document's | Logical bug (I8) |
| OPML source document that cannot be parsed | Printed to the console | Shown as a parse error on the source's page | Visible errors |
| TT-RSS requests | JSON printed with the credentials and values unescaped, so a `"` in a password broke the login | Written by System.Text.Json | Logical bug (B1) |
| TT-RSS session | A session the server ended stayed in use, so every request failed until restart | `NOT_LOGGED_IN` returns the account to "not logged in"; the next update logs in again | Logical bug (B2) |
| TT-RSS API errors | An error object instead of headlines showed an empty, working feed; unlimited caches asked for `-1` headlines | The feed shows the error and is unavailable; unlimited caches ask for 200, the API's maximum | Logical bugs (B3, B4) |
| TT-RSS state changes | One request per item, so "Mark All As Read" sent hundreds | Changes made in one go are sent together, one request per kind | Server load (B17) |
| TT-RSS subscribing | "Already subscribed" was reported as a failure; a reload asked for while the list updated was dropped; missing feed credentials were sent as `(null)` | Already subscribed is success; the reload follows the running update; no credentials are sent when there are none | Logical bugs (B6, B7, B19) |
| TT-RSS unsubscribing a category | Crashed | Unsubscribes the category's feeds | Crash (B8) |
| TT-RSS categories and feeds | Folders were never renamed or moved; feed titles and ids never updated; a feed without an id was deleted locally; the address before a redirect was not matched when adding | Names, places, titles and ids follow the server; a feed without an id waits for the next list update; both addresses match | Logical bugs (B10, B12, B14, B18) |
| TT-RSS headlines | Sent with the feed's HTTP options and validators; attachment durations stored as lengths | Sent with the account's options; enclosures get no length | Logical bugs (B5, B13) |
| TT-RSS API address | A trailing slash in the server address gave `//api/` | One slash | Logical bug |
| "New Source..." dialogs | An empty OPML location or account server was accepted; type names were never translated | A location, a title and a web server address are required; names are translated | Lost input; i18n |
| Feed list menu "New" entries | The submenu offered every entry wherever children could be added | Only what the node's list accepts (no folders in TT-RSS, nothing in an OPML source, search folders, sources and news bins only in the local list) | The entries did nothing elsewhere |
| Delete keys in read-only lists | Asked for confirmation, then did nothing | Do nothing | UI bug (I11) |
| Sort Feeds in node sources | Offered only for the local list (via `IS_ROOT`) | Same; from the Tools menu it sorts the selected folder, the selected feed's folder, or the whole list | The Tools entry never worked |
| Metadata during a download | (liferea copied a feed's metadata after the download) | Crea copies it before the download, for the background parse, and keeps keys changed meanwhile instead of resetting them | Crea's own race: a node source's sync state set during a fetch was lost |
| Google Reader API login | Google/Miniflux credentials unescaped (a `&` or `%` broke the login) and the server address used as a printf format; a trailing carriage return kept in the token; a token the server refused stayed in use and asked for credentials | Every form value escaped; the token trimmed; a 401 logs in again with the next update | Logical bugs (B1, B5) |
| Google Reader API edits | Sent several at once, judged without the HTTP status, a failure stopped the queue for good; mark all read sent one edit per item; subscribing blanked and re-added existing nodes (an assertion abort) | One at a time with a fresh edit token, a 2xx status required, a failed token keeps the edit for the next change; changes made in one go share an edit; subscribing reloads the list | Logical bugs (B2–B4, B15, B17) |
| Google Reader API state and items | Starred state read from a field servers do not send, so syncing unstarred everything; times never updated; alternate links and enclosures ignored | Starred from the `starred` category; publication time, alternate links and enclosures taken | Lost data (B6, B7) |
| Google Reader API lists | TheOldReader and Reedah removed every feed when the list had no `subscriptions`; Reedah kept the first title, removed id-less feeds in `prepare` (a use after free); TheOldReader added and removed its sponsored feed on every sync, removed folders before emptying them, dropped cached feeds without an id; ids of known feeds never updated | Nothing removed without a list; titles, ids and places follow the server; the sponsored feed skipped; a cached feed is kept and gets its id; empty folders go after their feeds | Lost data and crashes (B8–B13) |
| Google Reader API folders and moves | Moving between TheOldReader folders left the old label; new feeds went into a folder only for TheOldReader, chosen from a selection in any source; folders of a source could not be removed; a missing category sent `(null)` | Moves replace the label; every service subscribes into the selected folder of its own tree; removing a folder unsubscribes its feeds | Logical bugs (B11, B14) |
| Google Reader API addresses | TheOldReader and Reedah endpoints had `//`; endpoints fixed at startup | One slash; built from the current address | Logical bug (B24) |
| Reedah empty feed | Shown as a JSON error | An empty feed | Logical bug (B19) |
| WebDAV addresses and requests | Feed ids put into addresses unescaped (`../` escaped the folder); the index downloaded without preemptive authentication; an empty address crashed later | Ids escaped; every request authenticated; a non-web address fails the login | Path traversal and crashes (B1, B6, B17) |
| WebDAV sync state | Feed times and known ids kept in memory only, so after a restart feeds removed elsewhere came back; the state time stored before any item could take it; read and flag only ever set, then uploaded back | Times stored with each feed; a state time once applied; shared state taken both ways without an echo | Lost changes (B9–B11) |
| WebDAV uploads | Every unread count change re-uploaded node.json; a feed marked synced before its upload succeeded, never retried; uploads before the login; the index uploaded on every update; new local folders removed before their index landed | Only title, place and address changes upload; marked synced after success, retried with the next change; only once logged in; the index only when it changed; new folders kept | Server load and lost changes (B3–B5, B13, B24) |
| WebDAV downloads | node.json fetched for every changed feed (a bad one blocked sync forever); renames and new addresses of known feeds ignored; a remote folder rename not saved; ids looked up across all sources; initial import checked only the top level; feeds not updated after a 304 | Feeds come from the index entry; renames, moves and addresses follow; folder renames saved; ids looked up in this source; initial import everywhere; feeds update on their own interval | Logical bugs (B7, B8, B14, B15, B21, B23) |
| WebDAV first sync | Stopped when the index could not be read until a restart; the first index was read twice | The first update follows the bootstrap in every case; the uploaded index lands before it is read | Logical bugs (B19, B20) |
| `--mainwindow-state` | Accepted and never used | `hidden` starts with the window hidden; `shown` shows it; a later start applies it to the running window | Logical bug |
| `--disable-plugins` | Worked | Worked in the runtime but was not passed from the command line until phase 12 | Crea's own gap, fixed |
| `--debug-*` | Debug messages per topic; `--debug-update` opened the update monitor; `--debug-html` dumped pages | `--debug-update` prints one line per update and opens the update monitor; `--debug-html` writes every rendered page to `output.html` in the cache folder; the other topics are accepted without output | Crea has no per-topic tracing beyond these |
| Command line errors and help | GLib's | The same forms and help groups, Crea's name | Same behaviour |
| Addresses from outside | `--add-feed`, arguments and D-Bus `Subscribe` took anything, so a page could make the desktop start `feed:\|command` and run it | Web addresses only, plus local files given on the command line (resolved against the working folder); refusals are shown | Remote code execution |
| Single instance | GApplication on the session bus | A user-only local socket (Linux, Windows, macOS); a later start hands over window state and addresses | Crea runs on Windows and macOS too |
| D-Bus unknown methods | Logged; the caller got no reply | `UnknownMethod` error | Callers no longer hang |
| SIGTERM and SIGINT | Shut down cleanly (main.c) | The same; Chromium's own handlers, which ended the process without saving, are replaced back | Lost data otherwise |
| Python console plugin | `python-console`: an interactive Python prompt inside liferea | Not ported | Plugins are C# assemblies; there is no embedded Python, and a C# REPL would ship a compiler for one developer tool |
| Bookmark at | Looking up a site by name selected it as a side effect; link and title put into the site's address unescaped (a `&` or `#` in either broke the address); the last site could be removed | Lookups change nothing; both values escaped; the last site stays | Logical bugs |
| Add Bookmark Site plugin | Kept the site in its own ini file; accepted any address; left the site registered after the plugin was disabled | Kept in the plugin's settings; a name and an address containing `{url}` are required; disabling removes the site | Logical bugs |
| Notifications plugin | Skipped a feed whose title occurred anywhere in the notification ("News" after "Daily News") | Each title listed once, compared whole | Logical bug |
| Keyring plugin | Stored `user@@@password` (a password containing `@@@` came back wrong) in a collection of its own, so the keyring asked for a new password at first use | JSON in the desktop's default collection; locked items unlocked through the keyring's prompt; each plugin's secrets kept apart by attribute | Lost data; needless prompt |
| Keyring plugin on Windows and macOS | n/a (libsecret only) | Windows Credential Manager (one generic credential per secret, at most 2560 bytes) and the macOS Keychain (generic passwords of service "Crea") | Multi-platform |
| Notifications plugin on Windows and macOS | n/a (libnotify only) | macOS through osascript: each update is a new notification and closing one is not reported, so the list grows until restart; none on Windows yet | Multi-platform; Windows toasts need an app identity Crea does not register yet (TODO.md phase 15) |
| Download manager plugin | The chosen folder forgotten at exit; downloads kept running after the plugin was disabled; any address and the raw last path part used as the file name; a failed download left its partial file | The folder kept in the plugin's settings; disabling cancels downloads; web addresses only, the name decoded and stripped of path separators and characters invalid on any system; never overwrites, even when a file appears meanwhile; partial files removed | Lost data; path traversal |
| Get focus! plugin | Its opacity setting was disabled (it did not persist) | The opacity (0.05–1, default 0.3) is set in the plugin's settings view and kept | Logical bug |
| New account credentials | (liferea stored them through `subscription_set_auth_info`) | Stored through the auth plugins when the account is created; until phase 13 Crea kept them only in memory | Crea's own gap, fixed |
| Previous Item / Next Item (header arrows, Ctrl+Shift+N) | Only walked the items already read; at either end of that history they did nothing, so they never reached new items | The history first; at its end, the item above or below in the item list (which then joins the history); enabled whenever either can move | User decision |
| Zoom at start | Always the last zoom (`last-zoomlevel`) | The same by default; Preferences → Browser → "Remember the zoom level." (`remember-zoomlevel`, Crea's own key) turns it off so every start shows 100 % | User request |
| Zoom across pages | One zoom per web view (WebKit) | The same; Chromium's per-host zoom is overridden on every page load, which until this fix reset the remembered zoom on the first item after each start | Crea's own bug, fixed |
| Feed list drag and drop | A drop on a folder row went into it, on a feed row before it; no marker showed where (its CSS classes were never set), and nothing could be dropped below the rows, so a folder inside folders could only leave them by aiming at a top-level feed | liferea's GtkTreeView zones (top quarter before, middle into a folder, bottom quarter after) with a marker; below every row is the end of the top level; after an open folder is its first child, where the line is drawn | UI bug (inventory 18); user report |
| URL drops on the feed list | Meant to subscribe; the drop handler refused them | A web address (also `feed:`, the first line of a URI list) subscribes, with the duplicate check; anything else is ignored | Logical bug (inventory 6) |
| Translations | 40 gettext catalogues | liferea's translations, imported into .NET resources by `./build.sh translations`; strings Crea added (help options, its own error messages, the shortcuts window's wording) are English until Crea has translators; Belarusian in Latin script is left out (no .NET culture) | Same languages; .NET has no gettext |
| Plural forms | gettext's per-language rule (three forms in Russian, six in Arabic) | Singular for 1, the language's last plural form otherwise (one string: the suggested update interval) | .NET has no plural rules; the values liferea shows (15, 30, 60 minutes) take that form |
| `LANGUAGE` | gettext's list, ignored under the C locale | The same on Linux; Windows and macOS use the system language | Same behaviour |
| Translators | `translator-credits` in About | The same, from each catalogue | Same behaviour |
| Help pages | liferea's help in English, German, Italian and Russian, opened from the data folder by file name | The same pages, embedded and served at `crea://app/help/`, naming Crea and linking to Crea's project; the screenshots still show liferea; the links to a missing "enclosures" page and two missing screenshots are removed | Port; liferea's broken links are its bug |
| Manual page | A hand-written liferea.1 (English, Italian) | Generated by the binary (`crea --man`), English, from the command line's own option table; `--clean` names the default folders so packages carry no trace of the machine that built them | A manual that cannot fall behind the options; `--man` and `--clean` are Crea's own options |
| Desktop entry | `net.sourceforge.liferea.desktop`, D-Bus activatable, also the `gopher:` scheme | `crea.desktop` (the id Crea's notifications name), started directly; feed types and `feed:` only | Crea has no D-Bus activation service; addresses from outside are web addresses or local files (see "Addresses from outside") |
| Packages | Distribution packages, Flatpak | An AppImage (Linux) first; Windows and macOS packages in phase 15 | User decision |
| "Bookmark at" sites | Eleven built-in sites, five of them closed down (digg's submit page, Google Bookmarks, Linkagogo, Linkroll, netvouz) | The six that still exist; a saved choice of a removed one falls back to the first site | User decision: the entries led to dead pages |
| Save Link | n/a | A header bar button appends the selected item's link (or the address of the browser tab in front) to a text file chosen in Preferences → Folders (`save-link-file`), one link per line; the file is created when missing, never truncated; folders are never created | User request: a running list of links (e.g. YouTube videos) |
| Toasts | libadwaita's toast overlay: one at a time, the next waiting behind it | Stacked: each appears at once below the earlier ones and leaves after its own 5 seconds, at most four (the oldest makes way); a popup above the web view, in the accent colour | Quick actions (Save Link pressed repeatedly) showed only the first confirmation; user request |
| `y` key | Free | Save Link, in the item and feed lists (not while typing or inside a page), like liferea's other letter keys | User request |
