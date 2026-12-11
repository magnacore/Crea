# Crea.Parsing

## Purpose
Turns downloaded feed data into items and feed metadata: RSS 0.9x/1.0/1.1/2.0, Atom 1.0, ld+json events, HTML5 articles, gopher menus, the RSS/Atom extension namespaces, and feed/blogroll auto-discovery. Port of liferea's `feed_parser.c`, `parsers/*.c` and the discovery half of `html.c`.

## Ownership
- `FeedParser` — the pipeline (XML formats → text formats → auto-discovery → HTML formats → error state).
- `FeedParseRequest` / `FeedParseResult` / `FeedParseContext` — input, output, and the working state formats write to.
- `IFeedFormat`, `INamespaceHandler` — strategy contracts (public, so plugins can add formats and namespaces).
- `Formats/` — `RssFormat`, `AtomFormat`, `LdJsonFormat`, `Html5Format`, `GopherFormat`, `HtmlPageFeed` (shared page details).
- `Namespaces/` — `NamespaceHandlerRegistry` (lookup by URI, then prefix) and the twelve handlers (Dublin Core, content, slash, syn, admin, Creative Commons, wfw, Media RSS, iTunes, trackback, GeoRSS, source).
- `FeedDiscovery` — feed links, blogroll and favicon links in HTML pages.
- `FeedText` — downloaded bytes to text: BOM, then the XML declaration's encoding, else UTF-8 (liferea left this to libxml2).
- `FeedXml` — libxml2-style accessors (text children only, attribute in any namespace, atol).
- `Resources/ParsingStrings.resx` — user-visible strings stored in metadata or shown as errors.

## Local Contracts
- **Pure:** parsing never changes a `Subscription`; it returns a `FeedParseResult` that the update pipeline applies. `FeedParser` and every format and handler are stateless and thread-safe; feeds are parsed in parallel.
- **Format order** is liferea's: rss, atom, ldjson, html5, gopher. HTML formats run only when no feed format matched and no feed link was discovered.
- **Namespace lookup:** URI first, then the document's prefix. An element whose namespace has no handler falls through to the format's own rules by local name (RSS 1.0 relies on it).
- **Auto-discovery** follows only the first link, never a link to the page itself, and at most `FeedParser.MaxAutoDiscoveryTries` times in a row. Only http(s) and root-relative links survive, so a page can never announce a `|` command.
- Item and feed text goes through `Crea.Core.Markup` (`Xhtml.Extract`, `Unhtmlize`, `Unxmlize`, `Escape`); values inserted into HTML are escaped.
- YouTube: `media:thumbnail` → `mediathumbnail`, `media:description` → `mediadescription` on the item (AGENT.md requires both to be shown).

## Work Guidance
- Add a format: implement `IFeedFormat` and add it to `FeedParser.DefaultFormats` (or pass a list to the constructor). Add a namespace: implement `INamespaceHandler` and register it in `NamespaceHandlerRegistry.Rss` / `.Atom`.
- Record every behaviour fixed relative to liferea in `docs/divergences.md`.

## Verification
- `dotnet test --project tests/Crea.Parsing.Tests` (liferea's parse_rss, parse_atom, parse_html and enclosure-discovery cases plus Crea's own), and a `tools/mutate.sh tests/Crea.Parsing.Tests ...` control per rule changed.

## Child DOX Index
None.
