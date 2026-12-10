# src

## Purpose
Production code of Crea: one project per system, matching the solution layout in the root `AGENT.md` tech stack.

## Ownership
- Owns every project under `src/`. Tests live in `tests/` (created with the first test project); plugins in `plugins/`.
- Package versions are owned by the root `Directory.Packages.props`; projects reference packages without versions.

## Local Contracts
- Planned projects, added only when their phase starts (see `TODO.md`): `Crea.Sdk` (plugin contracts, minimal dependencies), `Crea.Core` (domain model, rules, feed list), `Crea.Parsing`, `Crea.Opml`, `Crea.Storage`, `Crea.Net`, `Crea.Sources`, `Crea.Rendering`, `Crea.Platform`, `Crea.App`.
- Dependencies point inward: `Crea.Core` and `Crea.Sdk` reference no UI, network or storage project. Only `Crea.App` references Avalonia or CefGlue.
- CefGlue types never leak out of `Crea.App`: other code talks to Crea's own web-view abstraction.
- Public types and members carry XML documentation (`GenerateDocumentationFile` plus warnings-as-errors enforce it).

## Work Guidance
- Explicit types only (no `var`), file-scoped namespaces, braces always: enforced by `.editorconfig` at build time.
- Parse untrusted input defensively: no DTD processing, no XML resolver, sanitize HTML before rendering, never pass feed data to a shell.
- Prefer immutable records for data passed between systems; keep mutable state inside one owning service.

## Verification
- `./build.sh build` must pass with zero warnings.
- `./build.sh test` once test projects exist.

## Child DOX Index
- `Crea.App/AGENTS.md` — the Avalonia application and the `crea` executable.
