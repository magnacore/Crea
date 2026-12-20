# Crea

Liferea is an RSS feed reader. Source code is given in `/home/manuj/Projects/Crea/liferea`.

Port Liferea to modern .Net 10 C# in `Crea` folder.

## While porting, pay attention to

- The port should be a 1-1 feature match.
- Even though the features should match, this does not mean C idioms need to be imitated. Use modern C# features and best practices.
- No need to copy C file structure. Use modern C# and OOP practices.
- Crea runs on Linux, Windows and macOS. Keep OS-specific code behind `Crea.Platform` interfaces; never assume Linux paths, D-Bus or `/bin/sh` outside a Linux implementation.
- Crea should be extendable via plugins written in C#.
- Crea should be able to import and export liferea opml such as `liferea_youtube_rss_2026_09_28.opml`
- Use exact same shortcuts as Liferea. On macOS only, Ctrl maps to Cmd.
- Use parallel processing wherever it makes sense.
- Write unit tests so Crea can be tested using Test Driven Development.
- Develop Crea one system at a time.

## Tech stack

Decided with the user; change only with their agreement.

- .NET 10, C# (latest), nullable enabled, warnings and `.editorconfig` style violations fail the build.
- UI: Avalonia **11.3** + CommunityToolkit.Mvvm. Avalonia 12 is blocked: CefGlue.Next.Avalonia is built against 11.3 and throws `TypeLoadException` (`Avalonia.Input.GotFocusEventArgs`) on 12.
- Web content: bundled Chromium via `CefGlue.Next.Avalonia`, used only behind Crea's own web-view abstraction so the engine can be swapped.
- Storage: Microsoft.Data.Sqlite with hand-written SQL mirroring liferea's schema; settings as JSON with liferea's GSettings keys.
- Parsing: `XmlReader`/LINQ to XML with no resolver (nothing is ever fetched or read from disk) and entity expansion capped; internal DTD subsets are processed as libxml2 does. AngleSharp for HTML; HtmlSanitizer for item content; System.Text.Json.
- Network: `IHttpClientFactory`, `System.Threading.Channels` update queue with bounded parallelism.
- Images: SkiaSharp at the version Avalonia ships (favicon decoding and scaling in `Crea.Net`).
- Linux D-Bus: Tmds.DBus.Protocol at the version Avalonia ships (`Crea.Platform`: the theme portal now, notifications and the feed reader interface later).
- UI logic: `Crea.Presentation` holds the window's view models without any toolkit type, so they are unit-tested; `Crea.App` draws them with Avalonia.
- Rendering: item, feed, update monitor and gopher pages are built in C# (`Crea.Rendering`, AngleSharp, HtmlSanitizer); article extraction with SmartReader (a C# port of Readability). The web view only shows them.
- Composition: Microsoft.Extensions.DependencyInjection, Logging, Options.
- Plugins: `Crea.Sdk` contracts loaded through collectible `AssemblyLoadContext`s.
- Tests: xUnit v3 on the Microsoft Testing Platform (opted in via `global.json`), NSubstitute, Avalonia.Headless (sessions driven from xUnit v3; the Avalonia.Headless.XUnit integration targets xUnit v2).
- Releases: Linux AppImage first; Windows and macOS packages later (TODO.md phase 15).
- License: GPL-2.0-or-later (`COPYING`), as a port of liferea's GPL source.

## Working agreements

- .NET 10 is installed system-wide from Debian's packages: `dotnet` is on the `PATH`, with the runtime at `/usr/share/dotnet`.
- Write well documented code.
- Write secure code.
- Write maintainable code.
- Write extendable code.
- Write modular code.
- Do not use `var` - use explicit types.
- Development may be done in multiple sessions so maintain a TODO list so work can be resumed. The list is `TODO.md`.
- Record every deliberate difference from liferea in `docs/divergences.md`.
- Do not modify anything outside the repo directory without permission.
- Use GitFlow methodology for branches.
- Use correct software design patterns wherever applicable.
- Do not install anything on the computer. If you need any software, let the user know and she will install it and let you know.
- The remote is <https://github.com/magnacore/Crea>, public, default branch `main`. Push when asked to; do not push unasked, and never force-push a published branch or tag.
- Only `/home/manuj/Projects/Crea/Crea/` is a git repository.
- Run `./build.sh publish` after merging, or `crea` keeps running the previous binary. It writes only to `publish/<rid>/`; the user installs and tests that build themselves, so never install it anywhere.
- Release with `./build.sh release`, never by hand. It refuses on a dirty tree, an untagged `HEAD`, a tag that disagrees with `<Version>`, a tag already released, a version mismatch between the binary and its package, a packaged manual that is not what `--clean --man` produces, or an AppImage that will not start. `--dry-run` does everything except publish.
- Never risk data. No forced or lazy unmounts, no overwrite without a check, and read a file before deleting or replacing it.
- If you come across an important piece of learning that will be beneficial in the future, turn it into a skill ans save in project folder, not outside it.
- When Youtube RSS is shown, ensure thumbnails and video description are shown.

## Verifying a change

These apply to every fix, not on request.

- **End every fix with a control.** Put the defect back — one small mutation — and confirm which tests fail. If none fail, the tests pin nothing and the fix is unverified.
- **Check the mutation compiled.** A mutation that does not build measures the old binary.
- **Test where the defect is, not where the code is.** If the defect is *which* value a caller passes, a test that passes the right value itself can never catch it. Move the choice inside the thing under test so there is no seam left to get wrong.
- **Fix a logical bug even when liferea has the same bug.** The 1-1 mandate governs behaviour and shortcuts, not the reproduction of liferea's mistakes. Record the divergence and why.
- **Suspect any mechanism nothing feeds.** The commonest defect shape here, nine times over: a setter, context key, filter or invalidation hook that exists, compiles, is tested, and has no caller. After adding anything that reads state, look for what writes it.

# DOX framework

- DOX is highly performant AGENTS.md hierarchy installed here
- Agent must follow DOX instructions across any edits

## Core Contract

- AGENTS.md files are binding work contracts for their subtrees
- Work products, source materials, instructions, records, assets, and durable docs must stay understandable from the nearest applicable AGENTS.md plus every parent AGENTS.md above it

## Read Before Editing

1. Read the root AGENTS.md
2. Identify every file or folder you expect to touch
3. Walk from the repository root to each target path
4. Read every AGENTS.md found along each route
5. If a parent AGENTS.md lists a child AGENTS.md whose scope contains the path, read that child and continue from there
6. Use the nearest AGENTS.md as the local contract and parent docs for repo-wide rules
7. If docs conflict, the closer doc controls local work details, but no child doc may weaken DOX

Do not rely on memory. Re-read the applicable DOX chain in the current session before editing.

## Update After Editing

Every meaningful change requires a DOX pass before the task is done.

Update the closest owning AGENTS.md when a change affects:

- purpose, scope, ownership, or responsibilities
- durable structure, contracts, workflows, or operating rules
- required inputs, outputs, permissions, constraints, side effects, or artifacts
- user preferences about behavior, communication, process, organization, or quality
- AGENTS.md creation, deletion, move, rename, or index contents

Update parent docs when parent-level structure, ownership, workflow, or child index changes. Update child docs when parent changes alter local rules. Remove stale or contradictory text immediately. Small edits that do not change behavior or contracts may leave docs unchanged, but the DOX pass still must happen.

## Hierarchy

- Root AGENTS.md is the DOX rail: project-wide instructions, global preferences, durable workflow rules, and the top-level Child DOX Index
- Child AGENTS.md files own domain-specific instructions and their own Child DOX Index
- Each parent explains what its direct children cover and what stays owned by the parent
- The closer a doc is to the work, the more specific and practical it must be

## Child Doc Shape

- Create a child AGENTS.md when a folder becomes a durable boundary with its own purpose, rules, responsibilities, workflow, materials, or quality standards
- Work Guidance must reflect the current standards of the project or user instructions; if there are no specific standards or instructions yet, leave it empty
- Verification must reflect an existing check; if no verification framework exists yet, leave it empty and update it when one exists

Default section order:
- Purpose
- Ownership
- Local Contracts
- Work Guidance
- Verification
- Child DOX Index

## Style

- Keep docs concise, current, and operational
- Document stable contracts, not diary entries
- Put broad rules in parent docs and concrete details in child docs
- Prefer direct bullets with explicit names
- Do not duplicate rules across many files unless each scope needs a local version
- Delete stale notes instead of explaining history
- Trim obvious statements, repeated rules, misplaced detail, and warnings for risks that no longer exist

## Closeout

1. Re-check changed paths against the DOX chain
2. Update nearest owning docs and any affected parents or children
3. Refresh every affected Child DOX Index
4. Remove stale or contradictory text
5. Run existing verification when relevant
6. Report any docs intentionally left unchanged and why

## User Preferences

When the user requests a durable behavior change, record it here or in the relevant child AGENTS.md

- Crea is multi-platform (Linux, Windows, macOS), not Linux-only.
- Item and web views use bundled Chromium, not the OS web view.
- macOS shortcuts use Cmd where liferea uses Ctrl.
- `./build.sh release` ships the Linux AppImage first.
- `./build.sh publish` must not install a launcher or copy anything outside the repo; the user installs builds themselves.
- Theme: follow the OS light/dark setting (on Linux the `org.freedesktop.appearance color-scheme` portal value); when the OS states no preference or cannot be read, use dark. Applies to the Avalonia UI and to rendered pages (`prefers-color-scheme`), in every package including the AppImage.
- Never commit the user's personal OPML exports; tests use synthetic fixtures or an opt-in path.

## Child DOX Index

This file (`AGENT.md`, imported by `../CLAUDE.md`) is the root DOX doc; child docs are named `AGENTS.md`.

- `TODO.md` — phase-by-phase work list; the resume point for every session.
- `build.sh` — build, test, publish and release driver (repo root, owned here). `publish` is self-contained ReadyToRun with its own intermediates under `artifacts/`, staged and swapped in only after the binary reports `Crea <Version>` for `--version`, and refused when anything lands beside the staging folder (a copy step that lost its path separator). `appimage` packages that folder into `dist/Crea-<version>-<arch>.AppImage` (manual from `--clean --man`, desktop entry, icon) and runs the image. `release [--dry-run]` refuses a dirty tree, an untagged `HEAD`, a tag other than `v<Version>`, a tag already released, a build that dirties the tree, a binary or image reporting another version, and a packaged manual that is not what `--clean --man` prints; it also attaches the Windows zip (its version read from the zip, since Linux cannot start it) and `SHA256SUMS`, and publishes with `gh release create --verify-tag`, then runs `clean` (a failed or dry run keeps everything, for a quicker retry). `clean` reclaims disk space: it removes `artifacts/`, every project's `bin/` and `obj/`, test results, other runtimes' `publish/` folders and leftovers, and everything in `dist/` but the AppImages; it keeps `publish/<rid>` (`crea` runs from it) and `dist/*.AppImage` (the build the user tests). It removes a path only if git ignores it and it holds no tracked file. `translations` re-imports liferea's catalogues. `CREA_RID=win-x64 ./build.sh zip` cross-publishes the Windows build into `dist/Crea-<version>-win-x64.zip` (the binary is started only where it can run: CI's Windows job).
- `.github/workflows/ci.yml` — CI through `build.sh` on Linux (test, AppImage), Windows (test, zip with `crea.exe --version`) and macOS (test); uploads the packages as artifacts, never publishes. Runs on push to `main`/`develop` and on pull requests.
- `packaging/linux/` — the desktop entry (`crea.desktop`, the id notifications name; `Icon=crea`) the AppImage carries.
- `packaging/icons/` — Crea's icon: the master `crea.png` (1024 px, the user's design), `crea-<size>.png` (16–512: AppImage sizes, 64 the tray, 256 the windows and About) and `crea.ico` (`crea.exe`), all made by `tools/make-icons.sh` (ImageMagick; the outputs are committed, so builds and CI need no image tools). Change the icon by running `tools/make-icons.sh <new.png>`, never by editing a size by hand.
- `src/AGENTS.md` — production projects: layout, project boundaries, coding rules.
- `docs/AGENTS.md` — liferea reference inventories and the divergence log.
- `plugins/AGENTS.md` — plugins built in this repository: the sample and liferea's bundled plugins, ported (`Bundled.targets`).
- `tests/AGENTS.md` — test projects, fixtures and the mutation-control workflow.
- `tools/mutate.sh` — the mutation control every fix ends with (usage in `tests/AGENTS.md`).
- `tools/make-icons.sh` — every icon size and `crea.ico` from the master (usage in its header).
- `tools/import-translations.py` — liferea's translations into the generated `<Name>Strings.<culture>.resx` files (`./build.sh translations`).
- `.claude/skills/` — project skills distilled from hard-won lessons (`cefglue-avalonia`: hosting Chromium, keys in pages, schemes, shutdown, running the app against a throwaway profile).

Root-owned files: `README.md` (what Crea is, install, build; for people finding it on GitHub), `Crea.slnx`, `global.json`, `Directory.Build.props`, `Directory.Packages.props` (all package versions), `.editorconfig` (style rules, including the `var` ban), `.gitignore`, `COPYING`.
