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
