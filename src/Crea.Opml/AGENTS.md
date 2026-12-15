# Crea.Opml

## Purpose
OPML import and export of the feed list in liferea's exact format (liferea's `export.c` and the node providers' import/export functions).

## Ownership
- `OpmlImporter` — OPML (file or stream) → nodes below a parent; `OpmlImportResult` lists created nodes, nodes needing a first update, and errors.
- `OpmlExporter` — nodes → OPML text, or to a file by write-then-rename.
- `OpmlElement` — the minimal writer that reproduces libxml2's `xmlSaveFormatFileEnc` output byte for byte.
- `OpmlTrust` — `Trusted` (Crea's own feed list) or `Untrusted` (exchange files).

## Local Contracts
- **Byte-identical with liferea:** exporting what was imported reproduces liferea's file exactly (declaration, two-space indent, LF, `<outline .../>`, libxml2 escaping, attribute order). Changing the writer or attribute order breaks round trips; the fixtures pin it.
- **Untrusted files:** ids are never kept; a missing-type outline with a `|command` URL is skipped; any other command source or `filtercmd` is prefixed with `unsafe command: ` so it can never run; the `<head><title>` names the folder imported into. Only feeds and folders are exported.
- **Trusted feed list:** ids (duplicates get a fresh id and an update), sorting, expansion, search folders with rules, news bins, node sources (`sourceType`) and every subscription setting round-trip.
- Writing a file never leaves a half-written target: `<path>~` is written and renamed over it. Crea's feed list is created user-only (0600); exchange files user-writable, world-readable.
- Node source subtrees (`feedlist_<id>.opml`) are written by the node source phase, not here.

## Work Guidance
- Add an attribute: import it in `OpmlImporter`, export it in `OpmlExporter` at liferea's position, and extend `Fixtures/feedlist-trusted.opml`.
- Record divergences from liferea in `docs/divergences.md`.

## Verification
- `dotnet test --project tests/Crea.Opml.Tests` (byte-identical round trips of both fixtures), and with `CREA_REAL_OPML=<path to a liferea export>` the user's real file too.

## Child DOX Index
None.
