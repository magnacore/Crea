---
name: cefglue-avalonia
description: How Crea hosts bundled Chromium (CefGlue.Next.Avalonia) inside Avalonia, and the failure modes already hit. Use before touching Program.cs, Crea.App.csproj, any AvaloniaCefBrowser code, CEF upgrades, publishing or packaging.
---

# Hosting Chromium in Crea (CefGlue.Next.Avalonia)

Crea renders item, node and web content with `CefGlue.Next.Avalonia` (CEF / open-source Chromium, not Google Chrome). Each rule below cost a debugging round; the symptom is listed so a recurrence is recognisable.

## Versions
- **Avalonia must stay on 11.3.x.** CefGlue.Next 156 is built against Avalonia 11.3. On Avalonia 12, creating `AvaloniaCefBrowser` throws `TypeLoadException: Could not load type 'Avalonia.Input.GotFocusEventArgs'`. Before upgrading either package, rerun the spike check (below).
- `CefGlue.Next.Common` depends on all six `cef.runtime.<rid>` packages (~150 MB each): the first restore downloads about 900 MB and can take minutes; a "response ended prematurely" retry is normal.

## Process entry (`Program.Main`)
- Chromium launches its renderer, GPU, zygote and utility processes by re-running `crea` with `--type=...`. Only those runs may call `CefSubProcess.Run(args, true)` (returns `void`; return 0 after it).
- **Never call `CefSubProcess.Run` from the main process.** Symptom: immediate `Trace/breakpoint trap` (exit 133) with `Invalid file descriptor to ICU data received`.
- Initialize CEF in `AppBuilder.AfterSetup(_ => CefRuntimeLoader.Initialize(settings))`.
- **Shut down on the main thread** after `StartWithClassicDesktopLifetime` returns: `CefRuntime.Shutdown()` then delete the cache. A `ProcessExit` handler runs on another thread and silently fails (the cache folder stays behind).

## File layout
- Chromium on Linux/Windows reads `icudtl.dat`, `*.pak`, `v8_context_snapshot.bin` and `locales/` from the folder holding `libcef`. `ResourcesDirPath` does **not** cover `icudtl.dat`, and helper processes ignore it for `.pak` files. The packages put these in `Resources/`; the `FlattenCefResources` / `FlattenCefResourcesOnPublish` targets copy them up. Symptom when missing: the ICU abort above, or `Failed to load .../resources.pak`.
- CEF's copy target runs only when `OutputType` is exactly `Exe` (Linux) and a `RuntimeIdentifier` is set. Hence `Exe` (not `WinExe`) outside Windows and the default RID `$(NETCoreSdkPortableRuntimeIdentifier)`. Symptom: no `libcef.so` in `bin/`.
- CEF copies only into `$(TargetDir)`. For publish, `Crea.App.csproj` sets `CefRedist<Rid>TargetDir` to `$(PublishDir)` when `_IsPublishing` is true. Symptom: published folder without `libcef.so`.
- macOS runtime packages copy only for a `net10.0-macos` target framework; solve this in the macOS packaging phase.

## Threading
- CefGlue raises events (`TitleChanged`, `LoadEnd`, `AddressChanged`, ...) on Chromium's thread. Touch Avalonia objects only via `Dispatcher.UIThread.Post`. Symptom: `InvalidOperationException: Call from invalid thread`, process aborts.

## API facts
- Navigate by setting `Address` (no `LoadUrl`). HTML strings can be loaded as `data:text/html;base64,...`; Crea's renderer will use a custom scheme registered through `CefRuntimeLoader.Initialize(..., customSchemes: [...])`.
- Useful members: `ExecuteJavaScript`, `EvaluateJavaScript<T>`, `ZoomLevel`, `GoBack/GoForward`, handler properties `RequestHandler`, `LifeSpanHandler`, `ContextMenuHandler`, `DownloadHandler`, `KeyboardHandler`.
- `CREA_CEF_LOG=<file>` turns on Chromium's log (severity Warning).

## Spike check (after any CEF or Avalonia change)
```bash
./build.sh build && src/Crea.App/bin/Debug/net10.0/linux-x64/crea   # window must render the page
./build.sh publish && publish/linux-x64/crea                         # same, from the published folder
```
Close the window: exit code 0, and no folder left under `$TMPDIR/crea-cef/`.
