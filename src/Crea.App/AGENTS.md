# Crea.App

## Purpose
The desktop application: Avalonia UI shell and the `crea` executable (`AssemblyName` `crea`). Currently the phase 0 spike window; the UI shell phase replaces it.

## Ownership
- `Program.cs` — process entry, Chromium subprocess dispatch, CEF initialization.
- `App.axaml(.cs)` — application object and theme.
- `MainWindow.cs` — main window (spike).

## Local Contracts
- **Chromium subprocesses:** Chromium re-runs `crea` with `--type=...` for renderer/GPU/utility processes. `Main` must hand those runs to `CefSubProcess.Run` before any other work, and only those: calling it from the main process aborts (SIGTRAP, "Invalid file descriptor to ICU data").
- **Chromium files:** `icudtl.dat`, `*.pak`, `v8_context_snapshot.bin` and `locales/` must sit beside `libcef`. The cef.runtime packages put them in `Resources/`; the `FlattenCefResources` target copies them up on build and publish.
- **Build shape:** CefGlue copies native files only when `OutputType` is `Exe` and a `RuntimeIdentifier` is set. The project therefore defaults the RID to the host's portable RID and uses `WinExe` only on Windows.
- **Avalonia 11.3 only** (see root `AGENT.md`).
- **`-v` / `--version`** prints `Crea <Version>` and exits before any UI or Chromium work. `build.sh publish` depends on it to prove the published binary starts; keep it first after the subprocess check.
- **Threads:** CefGlue events arrive on Chromium's thread; UI changes go through `Dispatcher.UIThread.Post`. `CefRuntime.Shutdown()` runs on the main thread after the Avalonia lifetime returns, then the per-process cache under `$TMPDIR/crea-cef/<pid>` is deleted.
- **Publish:** `CefRedist<Rid>TargetDir` points CEF's copy at `$(PublishDir)` while publishing.
- `CREA_CEF_LOG=<file>` writes Chromium's log to that file.
- Full rules and symptoms: `.claude/skills/cefglue-avalonia/SKILL.md`.

## Work Guidance
- Keep CefGlue types inside this project.

## Verification
- The spike check in `.claude/skills/cefglue-avalonia/SKILL.md`: built and published `crea` both render the spike page, exit 0 on close and leave no cache folder.

## Child DOX Index
None.
