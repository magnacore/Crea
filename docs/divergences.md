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
