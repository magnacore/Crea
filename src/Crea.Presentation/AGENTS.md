# Crea.Presentation

## Purpose
The main window's logic without a UI toolkit (liferea's `liferea_shell.c`, `feed_list_view.c`, `item_list_view.c`, `browser_tabs.c` and the shell, node, item and link actions), so every behaviour is unit-tested. `Crea.App` only draws it.

## Ownership
- `MainViewModel.SaveLinkToFile` — the header bar's Save Link and the `y` key (`KeyCommand.SaveLink`, the item and feed lists only, like liferea's letter keys): the selected item's link (or the address of the browser tab in front) appended to `save-link-file` through `LinkFile`, with a toast either way.
- `ManualPage` — `crea --man` in roff (liferea's liferea.1 for Crea): options from `StartupOptions`' own tables (so help and manual cannot drift), always English, no date; `DefaultFolders` for `--clean`, so a packaged manual names `~/.config/crea`, never the builder's folders.
- `FeedListViewModel` drops: `DropDestination` decides where a drop lands (before/after in the parent, into a folder at the end, after an open folder as its first child, no target as the end of the top level); `CanDrop` and `Drop` use it.
- `MainViewModel` — composes the panes; opens every dialog (`OpenAsync(DialogKind, node)`), the 401 prompt and the force-update question; runs the manual browser command (`OpenInExternalBrowser`); subscribes pages only to web addresses (`SubscribeFromPageAsync`); `ExecuteAsync(AppAction)` and `HandleKeyAsync` (every liferea action and key); header subtitle from `UpdateQueue.ProgressChanged`; toasts (`Toasts`, stacked: each shown at once below the earlier ones for 5 s on its own timer, at most four) from `SubscriptionUpdater.Notification` and actions; inline search (temporary search folder with an `exact` rule, `SearchFolders.SearchAsync` → `ItemList.ShowSearchResult`); view modes (`default-view-mode`, Automatic); zoom (×1.2 / ×0.8, `last-zoomlevel`, used at start unless `remember-zoomlevel` is off); next unread; Previous/Next Item (`GoBack`/`GoForward`: the history, then the item list); mark all read (with "Do not ask again"); delete with confirmation (Shift+Delete without); item and link actions; `feed:` subscribing with the duplicate check; theme (`ApplyColorScheme`); `RestoreSelection` (`last-node-selected`); `TakesKey` (which keys Crea takes, any thread).
- `FeedListViewModel` / `FeedNodeViewModel` — tree rows following `FeedList` events, badges, menu entries (`MenuFor`, asking `NodeSources` what the node's list allows), drag and drop rules (`CanDrop`, `Drop` through `NodeSources`), u/d cursor.
- `ItemListViewModel` / `ItemRowViewModel` / `ItemSorter` — rows in the node's sort order following `ItemList`, Normal/Wide, selection both ways, f/b cursor, `FindUnread`, toggles, hard remove. A row chosen in the view is acted on through `IUiServices.Post`, after the list has handled the click: acting on it reads the item, which may hide or move rows, and changing the rows inside Avalonia's own selection change crashed it.
- `BrowserTabsViewModel` / `TabViewModel` / `LinkPolicy` — the content notebook (Headlines page never closes) and where links open.
- `Shortcuts.cs` (`AppAction`, `KeyChord`, `ShortcutMap`) — liferea's accelerators; macOS swaps Ctrl for Cmd and nothing else.
- `KeyboardRouter.cs` (`FocusArea`, `KeyCommand`, `KeyboardRouter`, `VirtualKeys`) — the window, feed list and item list key handlers in GTK's capture order; Chromium key codes as key names.
- `Appearance.cs` — `ThemeResolver` (light only when the OS says light), `ViewModes`.
- `WebContentServer` — what the web views' `crea://app/`, `crea://page/` and `gopher://` addresses return.
- `Dialogs/` — dialog logic (liferea's dialogs), each a `DialogViewModel` whose `AcceptAsync` applies it and says whether it closes: `SimpleSubscriptionViewModel`, `SubscriptionPropertiesViewModel` (+ `SubscriptionSource`: building and reading sources), `NameDialogViewModel` (new folder, rename), `NewsBinViewModel`, `SearchFolderViewModel`, `AdvancedSearchViewModel`, `RuleEditorViewModel`/`RuleRowViewModel`/`RuleTypes`, `AuthViewModel`, the node source dialogs (`SourceTypeChooserViewModel`, `SourceAccountViewModel`, `OpmlSourceViewModel`); `PreferencesViewModel` (instant apply) with `PluginRowViewModel`; `Intervals` (value and unit).
- `UiServices.cs` — `IUiServices` (confirmations, dialogs, file choosers, errors and information, processes, external handler, clipboard, full screen, quit) and `IHeadlinesView`, implemented by `Crea.App`.
- `StartupOptions` (+ `StartupWindowState`, `DebugTopics`, `StartupHelp`) — liferea's command line in GLib's forms, help texts.
- `ExternalRequests.cs` — `ExternalAddress` (what may be subscribed to from outside: web addresses; local files only from the command line) and `FeedReaderCommands` (the D-Bus methods on the window's model, via `MainViewModel.OnModelThreadAsync`). `MainViewModel.ActivateAsync` handles a later start, `SubscribeFromOutsideAsync` an outside address.
- `DebugOutput` — `--debug-update` lines on standard error, `--debug-html` page dumps to `output.html` in the cache folder.
- `Resources/PresentationStrings.resx` — user-visible strings, liferea's wording.

## Local Contracts
- References `Crea.Services` only (and through it the system projects); never Avalonia, CefGlue or any UI type. Key names are Avalonia `Key` names as strings.
- Model thread: everything except `TakesKey`, `WebContentServer` and the static helpers runs on the model thread.
- A key Crea takes is decided once (`KeyboardRouter.Takes`) for the window handler and for keys pressed in web views, so both agree.
- Rows must not let a list control's transient selection (while a row moves or leaves) select and read another item: moves and removals run with the sync guard and restore the selection.
- `WebContentServer` keeps the last `KeptPages` rendered pages; nothing it serves carries CORS headers.
- Commands and local files become subscriptions only through the properties dialog the user fills in; anything a page offers goes through `SubscribeFromPageAsync` (http and https only).
- Preferences apply and save at once (`CreaRuntime.SaveSettings`) and trigger their effects themselves (item list reload, view mode, `JavaScriptChanged`).

## Work Guidance
- New behaviour goes here with tests first; `Crea.App` gets only the drawing and the toolkit glue.
- Dialogs owned by the dialogs phase are requested through `IUiServices.ShowDialog(DialogKind)`.

## Verification
- `dotnet test --project tests/Crea.Presentation.Tests` (a real `CreaRuntime` over a temporary profile through `Shell`, `FakeUi`, `TestClock`).

## Child DOX Index
None.
