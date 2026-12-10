# Crea.Storage

## Purpose
Persistence: the SQLite item database in liferea's schema version 11 (liferea's `db.c`) and the JSON settings store with liferea's GSettings keys (`conf.c`).

## Ownership
- `CreaDatabase` — open/create, pragmas (WAL, page_size 32768, synchronous NORMAL), version check, vacuum when >10% free pages, schema, startup cleanup, triggers; one connection used under a lock.
- `Schema` — liferea's CREATE statements, verbatim.
- `ItemRepository` — items with metadata, state-only saves, removal, counts, GUID duplicates, id paging, search folder membership on save.
- `FeedListRepository` — node rows, subscriptions (row, update state, metadata), node cleanup, search folder contents and counts.
- `Settings/CreaSettings`, `Settings/SettingsStore` — all 45 liferea keys with liferea's names and defaults; atomic private saves; liferea's v0→v1 migration.

## Local Contracts
- **Schema identical to liferea 11** (names, column order, types, triggers, indexes), so a copied liferea.db opens. Older versions are refused, never migrated; newer are refused.
- **Every database call goes through `CreaDatabase.Run` / `RunInTransaction`** (the lock). Never hold a `SqliteConnection` outside them.
- Metadata (item and subscription) is rewritten whole on save (delete then insert, numbered from 1); on load only registered keys are restored, unchecked (`MetadataList.Restore`).
- Poll times are microseconds and item dates seconds, as in liferea; a loaded item's date is a fallback date (validity is not stored, as in liferea).
- The feed list OPML is the authority for the tree and settings; the database holds runtime state. `LoadSubscription` restores discontinued, update state and metadata only.
- Search folder membership is computed by the caller (rule evaluation) and passed to `ItemRepository.Save`/`SaveState`.
- Settings: unknown keys are preserved; an unreadable file is moved to `settings.json.corrupt-<timestamp>`, never overwritten; files are written to `<path>~` and renamed, mode 0600.

## Work Guidance
- New query: add it to the owning repository, run it inside `Run`, and test it against `CreaDatabase.OpenInMemory()`.
- New setting: add a property to `CreaSettings` with its liferea key name and default, and extend the defaults table in `SettingsStoreTests`.

## Verification
- `dotnet test --project tests/Crea.Storage.Tests`, and a `tools/mutate.sh tests/Crea.Storage.Tests ...` control per rule changed.

## Child DOX Index
None.
