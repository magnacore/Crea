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
- The Linux CEF packages copy only into `$(TargetDir)`. For publish, `Crea.App.csproj` sets `CefRedistLinux<Arch>TargetDir` to `$(PublishDir)` when `_IsPublishing` is true. Symptom: published folder without `libcef.so`. The Windows packages copy into `$(PublishDir)` on publish themselves: never redirect their `TargetDir`, because `$(PublishDir)` has no trailing slash at that point and they add none, so Chromium lands beside the folder (`publish/win-x64.staginglibcef.dll`, 406 MB a publish).
- macOS runtime packages copy only for a `net10.0-macos` target framework; solve this in the macOS packaging phase. For an ordinary macOS build their `CefRedistOSX*CopyResources` step looks for `CEF/osx-arm64/Chromium Embedded Framework`, which the package lacks (MSB3030); `Crea.App.csproj` redefines those targets empty so tests build on macOS.

## Threading
- CefGlue raises events (`TitleChanged`, `LoadEnd`, `AddressChanged`, ...) on Chromium's thread. Touch Avalonia objects only via `Dispatcher.UIThread.Post`. Symptom: `InvalidOperationException: Call from invalid thread`, process aborts.

## API facts
- Navigate by setting `Address` (no `LoadUrl`). HTML strings can be loaded as `data:text/html;base64,...`; Crea's renderer will use a custom scheme registered through `CefRuntimeLoader.Initialize(..., customSchemes: [...])`.
- Useful members: `ExecuteJavaScript`, `EvaluateJavaScript<T>`, `ZoomLevel`, `GoBack/GoForward`, handler properties `RequestHandler`, `LifeSpanHandler`, `ContextMenuHandler`, `DownloadHandler`, `KeyboardHandler`.
- Handler properties take CefGlue's own wrappers in `Xilium.CefGlue.Common.Handlers` (`FocusHandler`, `DownloadHandler`, ...), not the core `Cef*Handler` types: assigning a `CefDownloadHandler` fails with CS0029. The overridable methods keep the core signatures.
- Zoom is per host in Chromium: `ZoomLevel` set before the first page (or on one host) does not carry to a page on another host. Apply the view's zoom again at each main frame `LoadStart`/`LoadEnd`; otherwise the remembered zoom silently resets after every start. Setting zoom from code makes Chrome-style browsers show their zoom bubble, so `CefBrowserSettings.ChromeZoomBubble = CefState.Disabled` (in `CefWebContentView.Configure`): without it the bubble popped up at every item and the context menu stopped appearing.
- Context menus: a `ContextMenuHandler` subclass that does not override `RunContextMenu` makes CefGlue hand the menu to Chromium's native menu (the base returns false), and that menu stopped appearing in Crea's embedded browser. `CefWebContentView.MenuHandler.RunContextMenu` returns true and Crea draws the menu as an Avalonia `ContextMenu` at Chromium's x/y (`BuildMenu`), answering the callback exactly once: `Continue(command)` on a choice, `Cancel()` when closed without one. This is what CefGlue itself does when no handler is set.
- Downloads: `CefWebContentView.DownloadPolicy` returns true from `OnBeforeDownload` without continuing the callback (Chromium drops it) and cancels any download in `OnDownloadUpdated`; the requested address goes to the download plugin.
- Native objects (`CefBrowser`, `CefDownloadItem`) cannot be made in tests: put each handler's decision in a pure method and call the protected override through reflection with null arguments (null-safe member access in the override).
- `CREA_CEF_LOG=<file>` turns on Chromium's log (severity Warning).

## Native windows and keys
- On Linux CefGlue runs each browser in a **native X11 child window**, not off-screen. Keys pressed in a page go straight to Chromium and never reach Avalonia's handlers (tunnel or not). Take Crea's keys in `KeyboardHandler.OnPreKeyEvent` (`RawKeyDown`, `WindowsKeyCode` → `VirtualKeys.NameOf`, `CefEventFlags`), return true for taken keys and post them to the UI thread. Symptom: Ctrl+Q and the other shortcuts do nothing once a page has the focus.
- **Alt+F4 in a page** makes Chromium destroy its own native window under Avalonia's: segfault (exit 139), no managed trace, cache folder left behind. Take Alt+F4 in `OnPreKeyEvent` and close the Avalonia window instead.
- An empty browser paints white: keep it invisible until it first navigates.
- Airspace: a browser is a native child window drawn above all Avalonia content in its window, so an overlay that crosses it (a toast, a badge) is cut off where they overlap. Anything that may lie over a web view is a `Popup` (its own top-level window): the toast is `MainWindow`'s `ToastPopup`, closed while the window is hidden or minimised.
- Chromium takes the keyboard focus by itself when a page loads (`CefFocusSource.Navigation`). Once it has it, keys go to the native window: selecting an item with the mouse then left Up and Down scrolling the item view instead of moving through the item list. Every browser gets `CefWebContentView.FocusPolicy` (a `FocusHandler` whose `OnSetFocus` cancels navigation focus); a click into a page still focuses it.

## Browser access, settings and schemes
- `BaseCefBrowser.UnderlyingBrowser` is protected. Capture the `CefBrowser` from `RequestHandler.OnBeforeBrowse` (Chromium's UI thread) and post later calls there with `CefRuntime.PostTask(CefThreadId.UI, task)`. DevTools calls (`GetHost().ExecuteDevToolsMethod`, e.g. `Emulation.setEmulatedMedia` for `prefers-color-scheme`) work this way.
- Per-browser settings such as `Settings.JavaScript` apply only when the browser is created: set them in the constructor; a changed setting needs a new browser.
- Subclass CefGlue's own handler classes (`Xilium.CefGlue.Common.Handlers.RequestHandler`, `LifeSpanHandler`, `KeyboardHandler`, `ContextMenuHandler`); the browser's handler properties take those types.
- Custom schemes go to `CefRuntimeLoader.Initialize(settings, customSchemes: ...)` before the runtime exists; their factories resolve Crea's services later. Never make a scheme that serves user data fetch- or CORS-enabled.
- A `CefResourceHandler` answers asynchronously by returning true from `Open` with `handleRequest = false` and calling `callback.Continue()` when the data is ready.

## Shutdown
- Disposing a browser closes it asynchronously. Wait until `LifeSpanHandler.OnBeforeClose` has run for every browser (count them from `OnAfterCreated`) before `CefRuntime.Shutdown()`.

- Chromium installs its own SIGTERM and SIGINT handlers when the first browsers start (after `CefRuntime.Initialize`, during the window's construction) and then ends the process itself with exit 0: no saving, the database's `-wal` left, the `crea-cef` folder left. Crea creates its `PosixSignalRegistration`s in `Program.Main` before Chromium starts, captures the handlers .NET installed for them (`Crea.Platform.SignalHandlers.Capture`), and restores them when the window has opened. Capturing before the registrations exist takes the runtime's built-in handler, which also ends the process (exit 143).
- Check it with a hidden run (`crea -w hidden` on a throwaway profile, nothing on screen), `busctl --user list | grep org.gnome.feed.Reader` for the pid, `kill -TERM <pid>`: exit 0, `settings.json` written, no `crea.db-wal`, no socket, no `crea-cef/<pid>`. Signal the pid busctl names, not a launching shell.

## Run check (after any CEF, Avalonia or window change)
- Run against a throwaway profile, never the user's: `XDG_CONFIG_HOME`, `XDG_DATA_HOME` and `XDG_CACHE_HOME` pointing into the scratchpad.
- Look at Avalonia windows and dialogs headlessly first (`tests/Crea.App.Tests`, `CREA_UI_SNAPSHOTS=<folder>` saves PNGs): nothing touches the user's desktop. Chromium cannot run headless there, so pages need the real app.
- In the real app, look with `import -window W shot.png` (find W by `xdotool search --pid`), never a root screenshot (it shows the user's other windows). Send keys only after checking `xdotool getactivewindow` is Crea. Avoid mouse clicks: the window manager may keep other windows on top, and `mousemove --window` clicks whatever is there. Two windows named "Crea" mean two instances on one profile: quit both.
- Quit by Ctrl+Q with the focus in a page, by Alt+F4 in a page and by the close button: exit code 0 each time and nothing left under `$TMPDIR/crea-cef/`.

## Build and publish check
```bash
./build.sh build && src/Crea.App/bin/Debug/net10.0/linux-x64/crea   # (with the throwaway XDG folders) pages must render
./build.sh publish && publish/linux-x64/crea                         # same, from the published folder
```
Quit as in the run check: exit code 0, and no folder left under `$TMPDIR/crea-cef/`.
