# Crea.App

## Purpose
The desktop application: the Avalonia window that draws `Crea.Presentation`, Crea's web view over bundled Chromium, and the `crea` executable (`AssemblyName` `crea`).

## Ownership
- `Program.cs` — process entry: Chromium subprocess dispatch, the user's language (`UserLanguage`), the command line (`StartupOptions`: errors, help, version and `--man` answered first), the single-instance hand-over (`InstanceChannel`), SIGTERM/SIGINT registrations and the capture of their handlers before Chromium starts, CEF initialization with Crea's schemes, shutdown (runtime, browsers, Chromium, cache).
- `App.axaml(.cs)` — composition root: starts `CreaRuntime` on the UI thread (`--disable-plugins`; the desktop's notifications and keyring with `PlatformServices`), opens the window (hidden for `--mainwindow-state=hidden`), restores the signal handlers Chromium took, follows the OS colour scheme, starts plugins, then updates; then the command line's addresses, the hand-overs that arrived meanwhile (`OnInstanceMessageAsync`), `--debug-*` output and, on Linux, the `org.gnome.feed.Reader` D-Bus service; `RequestShutdown` for signals; shared icon geometries.
- `MainWindow.axaml(.cs)` — header bar, menus, feed list (context menu, middle click, drag and drop with a drop marker: a line before or after a row, a frame for into, a line under the last row for the end of the top level; web addresses dropped from outside subscribe), web views from a `WebViewFactory` (Chromium unless a test passes another), content notebook (tabs, location bar, update monitor refresh), layout and pane persistence, key routing.
- `HeadlinesPage.axaml(.cs)` — item list (Normal/Wide row templates, gestures, item menu) and the item view.
- `Web/` — `IWebContentView` (Crea's web view abstraction), `CefWebContentView`, `HeadlinesWebView` (two browsers: Crea's pages with scripts, web pages per `disable-javascript`), `CreaSchemes` (`crea:`, `gopher:`, `feed:`).
- `Dialogs/` — `DialogWindow` (every modal dialog: the view model's template from `SimpleDialogViews.axaml`, `SearchDialogViews.axaml`, `PropertiesDialogView.axaml`, merged in `App.axaml`; Cancel and accept), `PreferencesWindow`, `AboutWindow`, `MessageDialog` (confirmations, messages), `ShortcutsWindow`.
- `AvaloniaUiServices`, `WindowShell` (plugins' `IShell`: window, tray icons only when `NotificationArea` finds a tray host (checked before `ShellReady`), tabs, the feed list control), `AppTrayIcon` (Avalonia `TrayIcon` with a native menu and `AppIcon.Tray`), `AppIcon` (Crea's icon from `packaging/icons`, linked in as `avares://crea/Assets/crea-<size>.png`: every window's icon through the `:is(Window)` style in `App.axaml`, the tray, the About logo; `crea.exe` carries `crea.ico` as `ApplicationIcon`), `AvaloniaModelDispatcher`, `AvaloniaColorSchemeMonitor` (Windows, macOS), `Converters.cs` (incl. the node kind icons), `Resources/AppStrings.resx`. `App` hands `Crea.Sources.BuiltInSources` to `CreaRuntimeOptions.NodeSourceTypes`.

## Local Contracts
- **Chromium subprocesses:** Chromium re-runs `crea` with `--type=...` for renderer/GPU/utility processes. `Main` must hand those runs to `CefSubProcess.Run` before any other work, and only those: calling it from the main process aborts (SIGTRAP, "Invalid file descriptor to ICU data").
- **Chromium files:** `icudtl.dat`, `*.pak`, `v8_context_snapshot.bin` and `locales/` must sit beside `libcef`. The cef.runtime packages put them in `Resources/`; the `FlattenCefResources` target copies them up on build and publish.
- **Build shape:** CefGlue copies native files only when a `RuntimeIdentifier` is set. The project defaults the RID to the host's portable RID; a `win-*` RID makes it `WinExe` (no console window), whatever machine builds it.
- **Avalonia 11.3 only** (see root `AGENT.md`).
- **Window icon:** set for every window by the `:is(Window)` style in `App.axaml`, so a new window needs nothing. Styles apply when a window is shown: a test checks the icon on a shown window.
- **`-v` / `--version`** prints `Crea <Version>` and exits before any UI or Chromium work. `build.sh publish` depends on it to prove the published binary starts; keep it first after the subprocess check.
- **Threads:** the model thread is Avalonia's UI thread (`AvaloniaModelDispatcher`, inline after the loop ends). CefGlue callbacks arrive on Chromium's threads; they decide from immutable state and post everything else with `Dispatcher.UIThread.Post`.
- **Keys in pages:** Chromium runs in native child windows on Linux, so keys pressed in a page never reach Avalonia. `CefWebContentView`'s keyboard handler asks `MainViewModel.TakesKey` and hands taken keys to the window; Alt+F4 there closes the window (Chromium would destroy its own window and crash the process). **Focus:** a browser never takes the keyboard focus because a page loaded (`CefWebContentView.FocusPolicy`), so the item list keeps it after an item is selected with the mouse. **Over web views:** the toast is a `Popup` (`ToastPopup`), never an overlay: Chromium's native view hides Avalonia content under it. **Context menu:** Crea draws it (an Avalonia menu built from `MenuHandler.Entries`), never Chromium's native menu. **Downloads:** Chromium never saves a file; `CefWebContentView.DownloadPolicy` cancels every download and hands its requested address to "Save Link As" (the download plugin), as liferea's `download-started` did.
- **Shutdown:** after the UI loop: detach the dispatcher, dispose the runtime (15 s limit), wait for every browser to close (`CefWebContentView.WaitForAllClosed`), `CefRuntime.Shutdown()` on the main thread, delete `$TMPDIR/crea-cef/<pid>`.
- **Zoom:** Chromium keeps zoom per host, so `CefWebContentView` applies its zoom again on every main frame load (the first item after a start, and each web page, is on another host than the empty browser the zoom was first set on). Only a live browser shows this; the level arithmetic is tested. The zoom bubble is off (`Configure`), or it appears at every load.
- **Schemes:** `crea:` is standard, secure and local; no scheme is fetch- or CORS-enabled and no answer carries CORS headers, so web pages cannot read Crea's pages. Crea's pages load at `crea://page/<n>`.
- **Theme:** Linux reads the portal (`FreedesktopColorSchemeMonitor`), Windows and macOS Avalonia's platform settings; `MainViewModel.ApplyColorScheme` decides; web pages get it as `prefers-color-scheme` through DevTools emulation.
- **CefGlue types stay in this project**; everything else talks to `IWebContentView`.
- **Publish:** `CefRedistLinux<Arch>TargetDir` points the Linux CEF copy at `$(PublishDir)` while publishing; the Windows packages copy on publish themselves, and redirecting theirs writes Chromium beside the publish folder.
- **Bundled plugins:** `plugins/Bundled.targets` (imported here) builds them and copies each to `$(OutDir)plugins/<id>`; `build.sh publish` publishes them to `publish/<rid>/plugins/<id>`.
- `CREA_CEF_LOG=<file>` writes Chromium's log to that file.
- Full rules and symptoms: `.claude/skills/cefglue-avalonia/SKILL.md`.

## Work Guidance
- Logic belongs in `Crea.Presentation` with tests; this project only draws and glues.
- Labels come from `Resources/AppStrings.resx` through `{app:Text Key}`; text that is not a label's or button's content uses `{app:Text Key, Plain=True}` so access key underscores never show.
- Never drive the app with real mouse clicks on the user's desktop: other windows may lie on top. Look at windows headlessly (`tests/Crea.App.Tests`, `CREA_UI_SNAPSHOTS`); keyboard input only when the app's window is the active one.
- Run the app against a throwaway profile (`XDG_CONFIG_HOME`, `XDG_DATA_HOME`, `XDG_CACHE_HOME` in the scratchpad), never the user's.

## Verification
- `dotnet build src/Crea.App` with no warnings.
- `dotnet test --project tests/Crea.App.Tests` (headless: every dialog window builds, binds without errors and shows no raw access keys).
- The run check in `.claude/skills/cefglue-avalonia/SKILL.md`: built and published `crea` start, show pages, quit with exit code 0 by Ctrl+Q, Alt+F4 in a page and the window's close button, and leave no cache folder.

## Child DOX Index
None.
