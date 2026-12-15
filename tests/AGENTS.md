# tests

## Purpose
Unit tests, one project per production project (`tests/<Project>.Tests`), xUnit v3 on the Microsoft Testing Platform.

## Ownership
- `Crea.Core.Tests/` — tests for `src/Crea.Core`, folders mirroring the source (`Text/`, `Markup/`, `Model/`).
- `Crea.Parsing.Tests/` — tests for `src/Crea.Parsing`; `ParserHarness` parses with a fixed clock. Includes a synthetic YouTube channel feed.
- `Crea.Opml.Tests/` — tests for `src/Crea.Opml`; `Fixtures/` holds liferea-format OPML (synthetic). `RealOpml_RoundTripsByteForByte` runs only with `CREA_REAL_OPML=/path/to/export.opml` and is skipped otherwise.
- `Crea.Storage.Tests/` — database tests on temporary files or `CreaDatabase.OpenInMemory()`, settings tests on temporary folders.
- `Crea.Platform.Tests/` — folder resolution with injected OS, home and environment; shell commands (POSIX cases skip on Windows); portal colour scheme values; `user-dirs.dirs`; the Secret Service store over a fake bus.
- `Crea.Plugins.Tests/` — the bundled plugins (`plugins/Crea.Plugins.*`) against `FakeContext` (a recorded `IPluginContext` with feed list, actions, settings, bookmark sites, notifications and keyring), `FakeShell` and `FakeTray`; Avalonia controls on a plain headless session; downloads through fake `HttpMessageHandler`s.
- `Crea.App.Tests/` — headless Avalonia (the real `App`, Skia drawing, one session for the assembly): every dialog window builds, binds without errors, shows no raw access keys; `CREA_UI_SNAPSHOTS=<folder>` saves each window as a PNG. Links `Crea.Presentation.Tests/TestSupport.cs` for the runtime harness. The real `MainWindow` is built with `FakeWebContentView.Create` and a `FakeUi` whose `Posting` goes to Avalonia's dispatcher (as `AvaloniaUiServices.Post` does; view model tests run posted work at once) (a `WebViewFactory` without Chromium); `FeedTreeDragTests` drives the feed list with `TopLevel.DragDrop` (enter, over, drop, leave) at row coordinates. Imports `plugins/Bundled.targets`, so `bin/.../plugins/<id>` holds the bundled plugins as shipped: `BundledPluginLoadingTests` loads them through a real runtime beside the real Avalonia. `TranslationTests` checks every shipped translation (host and plugins, through their own load contexts) against its English string. Chromium handlers are tested through their pure decisions and protected overrides (reflection); no browser starts.
- `Crea.Presentation.Tests/` — view models against a real `CreaRuntime` over a temporary profile (`Shell`: folder with feeds A and B, feed C), `FakeUi` recording dialogs and confirmations, `NoFetcher` (404s, statuses, bodies, a gate), `TestClock`, `SerialDispatcher`; pure tests for shortcuts, key routing, link policy, theme and view modes.
- `Crea.Services.Tests/` — services on `CreaDatabase.OpenInMemory()` through `Harness`, timers through `TestClock`, scripted downloads through `RoutedFetcher`, and `CreaRuntime` end to end on temporary folders with `SerialDispatcher`.
- `Crea.Sources.Tests/` — node source types through `SourceFixture`: the services `Harness` (linked), a `FakeServer` answering by address (or a `Fallback`) and recording requests, the real updater, queue, `FeedUpdates`, merging and `NodeSources` on a `SerialDispatcher` (inline dispatching let parallel callbacks change the tree at once); one fake server per service (`FakeTtrss`, `FakeGoogleReader`, `FakeDav`) ported from liferea's tests. Timed uploads move with `Harness.Clock`.
- `Crea.Rendering.Tests/` — rendered pages parsed back with AngleSharp and checked element by element; the YouTube case parses a synthetic YouTube feed end to end.
- `Crea.TestPlugin/` — a plugin built for the plugin engine tests (one type per extension point, failing on request through its settings); `Crea.Services.Tests` copies it and `plugins/Crea.Plugins.Sample` into `bin/.../TestPlugins/` after each build.
- `Crea.Net.Tests/` — fetchers against `ScriptedHandler` (HTTP), temporary files and scripts, and loopback `TcpListener` servers (gopher); queue, policy, updater and favicons against scripted `IUpdateFetcher`s, manual clocks and a marking `IModelDispatcher`.

## Local Contracts
- Tests run on Linux, Windows and macOS (CI). A test describing Unix folders compares paths with `/` separators (Windows joins with `\`) or skips on Windows with a Windows twin; dispose anything holding a file (`SKCodec`, streams) before the temporary folder goes, as Windows refuses to delete open files. `.gitattributes` keeps every text file LF on checkout, so byte-for-byte comparisons hold on Windows. A test of something only one system has calls `Assert.SkipUnless(OperatingSystem.Is…(), reason)`, so it shows as skipped elsewhere instead of passing vacuously.
- Every `*.Tests` project compiles `tests/TestCulture.cs` (through `tests/Directory.Build.props`): text is English whatever the machine's language. A test of a translation sets `CultureInfo.CurrentUICulture` itself and restores it.
- Port liferea's own cases from `liferea/src/tests/*.c` verbatim where they exist; say so in the test class summary.
- Tests never touch the internet or the user's files; loopback servers on port 0 are fine. Temporary files go under `Path.GetTempPath()` and are deleted by the test.
- Never commit personal data (the user's OPML exports); use synthetic fixtures.
- Test projects: `OutputType` `Exe`, reference `xunit.v3` and the project under test; versions come from `Directory.Packages.props`.

## Work Guidance
- Run one project: `dotnet test --project tests/<Project>.Tests`; everything: `./build.sh test`.
- **Mutation control** after every fix: `tools/mutate.sh tests/<Project>.Tests <file> '<old>' '<new>'`. It must report failing tests; "failed: 0" means the tests pin nothing.
- A mutation that "DID NOT COMPILE" measured nothing. Warnings are errors here, so avoid mutations that leave a `using` unused (IDE0005) or make code unreachable (CS0162, e.g. `if (false)`); swap in a different call or condition instead.
- When a test cannot be made to fail, either the code is redundant (remove it) or the test is not discriminating (change its input), not "fine".
- A mutation can turn a passing test into a hang, which stalls `tools/mutate.sh` with the mutation still applied. Give every await on product code a timeout (`WaitAsync`), run synchronous fakes through `Task.Run` when a mutated loop might never yield, and release gates in `finally` (a disposed `SemaphoreSlim` never completes its waiters, so the queue cannot shut down).
- On a headless session, run tests through `HeadlessSession.RunAsync`/`Run`, never `Session.Dispatch` directly: a failure that escapes into the session's dispatcher is reported and then hangs the test process at exit (and turns mutation controls into timeouts). `RunAsync` catches it on the UI thread and rethrows it outside. Never `await` a delay inside headless work; settle with `Dispatcher.UIThread.RunJobs()` in a bounded synchronous loop.
- Batch drivers wait on a process id, never `pgrep -f <pattern>`: the waiting shell's own command line contains the pattern.
- A list control may move its selection while rows change; to pin that a view model ignores it, have the test subscribe to `CollectionChanged` and select another row the way the control would.
- A mutation of a build file (`.csproj`, `.targets`) can leave files in `bin/` that the restored build does not remove; look for them and delete them (after reading) before trusting the next run.
- Batch drivers give each control a timeout and then kill its whole process group (`start_new_session`); `tools/mutate.sh` restores the file when it is killed.

## Verification
- `./build.sh test` passes.

## Child DOX Index
None.
