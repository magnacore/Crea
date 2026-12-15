# docs

## Purpose
Durable reference for the port: what liferea does, and where Crea deliberately differs.

## Ownership
- `liferea/core-inventory.md` — liferea's non-UI systems: data model, schema, settings, OPML, update pipeline, parsers, rules, node sources, tests, gotchas.
- `liferea/ui-inventory.md` — actions and shortcuts, window layout, dialogs, rendering contract, plugins, i18n, UI bugs.
- `liferea/node-source-framework.md`, `node-source-ttrss.md`, `node-source-google-reader.md`, `node-source-webdav.md` — liferea's node source framework and each online account type, with their bugs (B-numbers in `divergences.md`).
- `divergences.md` — every deliberate difference from liferea, with the reason.
- `plugins.md` — the plugin authoring guide (plugin folders, `plugin.json`, extension points, rules); keep it in step with `src/Crea.Sdk`.

## Local Contracts
- Inventories describe liferea 2.0.4 as found in `../liferea`; correct them when the source disagrees, never to describe Crea.
- A phase that fixes a liferea bug or cannot match a feature adds a row to `divergences.md` in the same change.

## Work Guidance
- Re-read the relevant inventory section and the liferea source before starting a phase.

## Verification
None.

## Child DOX Index
None.
