# src

## Purpose
Production code of Crea: one project per system, matching the solution layout in the root `AGENT.md` tech stack.

## Ownership
- Owns every project under `src/`. Tests live in `tests/`; plugins live in `plugins/`.
- Package versions are owned by the root `Directory.Packages.props`; projects reference packages without versions.

## Local Contracts
- Planned projects, added only when their phase starts (see `TODO.md`): `Crea.Sdk` (plugin contracts, minimal dependencies), `Crea.Core` (domain model, rules, merge algorithm), `Crea.Parsing`, `Crea.Opml`, `Crea.Storage`, `Crea.Net`, `Crea.Services`, `Crea.Sources`, `Crea.Rendering`, `Crea.Platform`, `Crea.Presentation`, `Crea.App`.
- Dependencies point inward: `Crea.Core` and `Crea.Sdk` reference no UI, network or storage project (`Crea.Sdk` references only `Crea.Core`); `Crea.Parsing`, `Crea.Opml` and `Crea.Storage` reference only `Crea.Core`; `Crea.Platform` references no Crea project (only `Tmds.DBus.Protocol` for Linux D-Bus); `Crea.Net` references `Crea.Core`, `Crea.Parsing` and `Crea.Platform`, never `Crea.Storage` (it raises events the feed list persists); `Crea.Rendering` references `Crea.Core` and `Crea.Net`; `Crea.Services` references every system project and is the only one that does; `Crea.Sources` (the node source types) references only `Crea.Services`; `Crea.Presentation` (UI logic, no toolkit) references `Crea.Services`; `Crea.App` references `Crea.Presentation` and `Crea.Sources` (it hands the built-in types to `CreaRuntime`). Only `Crea.App` references Avalonia or CefGlue.
- CefGlue types never leak out of `Crea.App`: other code talks to Crea's own web-view abstraction.
- User-visible text lives in each project's `Resources/<Name>Strings.resx` (English, the fallback) and is read through its `<Name>Text` helper with `CultureInfo.CurrentUICulture`. The `<Name>Strings.<culture>.resx` files are generated from liferea's catalogues by `./build.sh translations` and never edited by hand; reuse liferea's English wording where liferea has the string, so its translation applies.
- Embedded resource names never come from `%(RecursiveDir)`: it has backslashes on Windows while the code looks resources up with `/`, so nothing was found there. Write each folder out (`Crea.Rendering.csproj`).
- Plugin assemblies load from memory (`PluginLoadContext.LoadFromFile`), never by path: Windows locks a file loaded by path for the life of its load context.
- Public types and members carry XML documentation (`GenerateDocumentationFile` plus warnings-as-errors enforce it).

## Work Guidance
- Explicit types only (no `var`), file-scoped namespaces, braces always: enforced by `.editorconfig` at build time.
- Parse untrusted input defensively: use `Crea.Core.Markup` (no XML resolver, capped entity expansion), sanitize HTML before rendering, never pass feed data to a shell.
- Add a property, setter or hook only together with the code that writes or calls it (AGENT.md: suspect any mechanism nothing feeds).
- Prefer immutable records for data passed between systems; keep mutable state inside one owning service.

## Verification
- `./build.sh build` must pass with zero warnings.
- `./build.sh test` passes; every fix ends with a `tools/mutate.sh` control (see `tests/AGENTS.md`).

## Child DOX Index
- `Crea.Core/AGENTS.md` — domain model and the text, URI, date and markup utilities.
- `Crea.Parsing/AGENTS.md` — feed formats, namespace extensions and auto-discovery.
- `Crea.Opml/AGENTS.md` — OPML import and export in liferea's exact format.
- `Crea.Storage/AGENTS.md` — the SQLite item database (liferea schema 11) and the settings store.
- `Crea.Net/AGENTS.md` — the update pipeline: fetchers, update queue, update policy, subscription updater, favicons, network monitor.
- `Crea.Rendering/AGENTS.md` — item, feed, update monitor and gopher pages, their stylesheet and script, the `crea://app/` assets.
- `Crea.Services/AGENTS.md` — the feed list, startup, update scheduling, merging, item state, search folders, item list, the node source framework, and the composition root `CreaRuntime`.
- `Crea.Sources/AGENTS.md` — the node source types: OPML (later TT-RSS, the Google Reader family, WebDAV).
- `Crea.Sdk/AGENTS.md` — the plugin contracts.
- `Crea.Platform/AGENTS.md` — per-OS folders and shell commands (later notifications, credentials, tray, D-Bus).
- `Crea.Presentation/AGENTS.md` — the main window's logic without a toolkit: view models, shortcuts, key routing, link policy, theme rule, what Crea's schemes serve.
- `Crea.App/AGENTS.md` — the Avalonia window, Crea's web view over Chromium, and the `crea` executable.
