# Crea.Sources

## Purpose
The node source types Crea ships: feed lists kept in step with somewhere else. Port of liferea's `src/node_sources/` (except `default_source.c` and `dummy_source.c`, which are part of the framework in `Crea.Services/Sources`).

## Ownership
- `BuiltInSources` — the types in liferea's registration order; `Crea.App` passes them to `CreaRuntimeOptions.NodeSourceTypes`.
- `Opml/` — `OpmlSourceType` / `OpmlSource` ("Planet, BlogRoll, OPML", `fl_opml`): mirrors an OPML document from a file or address.
- `TinyTinyRss/` — `TtrssSourceType` / `TtrssSource` (`fl_ttrss`): JSON API login, getFeedTree/getFeeds mirror, headlines with read and starred state, batched state changes, subscribe and unsubscribe.
- `GoogleReader/` — `GoogleReaderFlavor` (Google Reader API, Miniflux, TheOldReader, Reedah: endpoints, ids, fetch style), `GoogleReaderSourceType` / `GoogleReaderSource`: ClientLogin, subscription list, items (ids then contents, stream contents, or TheOldReader's Atom), a serialized edit queue with fresh edit tokens.
- `WebDav/` — `WebDavSourceType` / `WebDavSource` (`fl_webdav`): liferea's `Liferea Sync` folder layout (index.json, per feed node.json and state.json), delayed uploads, times kept as feed metadata.
- `RemoteSource` — base for API sources: requests through the queue owned by the root, results on the model thread while the source exists. `Json` — lenient JSON getters. `RemoteItems` — API items handed to the merge as a parse result.
- `Resources/SourcesStrings.resx` + `SourcesText` — user-visible strings.

## Local Contracts
- A type derives from `NodeSourceType`, its instance from `NodeSource`; it overrides only what it supports and talks to the rest of Crea through `NodeSource`'s helpers and `NodeSources` (feed list, queue, updater, dispatcher). Everything runs on the model thread.
- Server data is untrusted: never create a subscription whose address is a command; feeds a source creates are fetched as web addresses only (the framework enforces it, sources must not work around it). Build JSON with `System.Text.Json`, parse XML with `Crea.Core.Markup.XmlDocumentParser`.
- Requests a source sends itself go through `NodeSources.Queue` with the root as owner and are tracked with `NodeSources.Track`.
- Remote folder ids come from `FindOrCreateFolder` (`<root id>-folder-<remote id>`).
- Metadata a type stores on subscriptions (remote ids, sync times) is registered with `MetadataRegistry.Default` when the type is created, or it is not loaded at the next start.
- Changes applied from the server must not be sent back: mute the source's own change hooks while applying them.

## Work Guidance
- Port liferea's `tests/<type>_source.c` cases first; record fixed liferea bugs in `docs/divergences.md`. References: `docs/liferea/node-source-*.md`.

## Verification
- `dotnet test --project tests/Crea.Sources.Tests` (`SourceFixture`: in-memory feed list, `FakeServer`, the real updater, queue, merging and `NodeSources`, a `SerialDispatcher` as the model thread; fake servers per service: `FakeTtrss`, `FakeGoogleReader`, `FakeDav`), plus a `tools/mutate.sh` control per rule.

## Child DOX Index
None.
