# Crea.Core

## Purpose
The domain model and the utilities every other system uses. Depends only on the BCL and AngleSharp.

## Ownership
- `Model/` — `SearchFolder.cs` (`SearchRule`, `SearchFolderDefinition`, `RuleCatalog` of liferea's 12 rule kinds), `Node` (Composite tree; `TypeName` is the OPML/database type) and `NodeRegistry` (unique 7-letter ids), `INodeProvider` / `NodeProviders` (built-in kinds with liferea's capabilities), `Item`, `Enclosure`, `MetadataList` (incl. `SetValues`) / `MetadataRegistry`, `SearchRules` (rule checks and their combination, `RuleNodeFacts`), `ItemMerger` (liferea's merge as a pure plan), `Subscription` with `UpdateOptions`, `UpdateState` (incl. `MinIntervalMinutes`), `UpdateInterval`, `CacheLimit` (incl. `MaxItems`), fetch error state (`FetchError`, HTTP/update/filter/parse errors, `AutoDiscoveryTries`); `NodeSourceStates.cs` (`NodeSourceCapabilities`, `NodeSourceLoginState`, `NodeSyncState` with liferea's values) and `Node.SyncState` / `Node.ConvertToFolder` for node sources.
- `Threading/IModelDispatcher` — runs work on the model (UI) thread; `InlineModelDispatcher` for tests and hosts without one.
- `Text/` — `FeedDate` (RFC 822 / ISO 8601), `RelativeDateFormatter` (item list dates), `UriText` (escaping, RFC 3986 resolution).
- `Markup/` — `XmlDocumentParser` (strict, safe XML), `HtmlDocumentParser` (lenient HTML as an `XDocument`), `Xhtml` (extract, effective `xml:base`, well-formed check, DHTML strip, unhtmlize/unxmlize, escape).
- `Resources/CoreStrings.resx` — user-visible strings (translations add `CoreStrings.<culture>.resx`).

## Local Contracts
- Every remote XML document goes through `XmlDocumentParser.Parse`; never construct an `XmlReader` with a resolver or unlimited entity expansion.
- HTML is queried as an `XDocument` without namespaces, so liferea's XPath expressions port unchanged.
- Model types carry liferea's normalisation rules in their setters (titles, links, longest description wins, metadata typing). Do not bypass them with reflection or raw stores.
- `MetadataRegistry.Default` is process-wide; node sources and plugins register extra keys there.
- `MetadataList.Restore`/`Clear` and `Item`'s derived `HasEnclosure` exist for `Crea.Storage` (internal, via InternalsVisibleTo): stored values are restored without re-checking.
- Fields arrive with the phase that writes them; `Node.UnreadCount`/`ItemCount` are kept by `Crea.Services.FeedList`.
- Model types are not thread-safe: background work hands results over through an `IModelDispatcher`.

## Work Guidance
- Port liferea's test cases first (`liferea/src/tests/*.c`), then the code; record every deliberate difference in `docs/divergences.md`.

## Verification
- `./build.sh test` (tests in `tests/Crea.Core.Tests`), plus a `tools/mutate.sh` control per rule changed.

## Child DOX Index
None.
