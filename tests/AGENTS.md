# tests

## Purpose
Unit tests, one project per production project (`tests/<Project>.Tests`), xUnit v3 on the Microsoft Testing Platform.

## Ownership
- `Crea.Core.Tests/` — tests for `src/Crea.Core`, folders mirroring the source (`Text/`, `Markup/`, `Model/`).
- `Crea.Parsing.Tests/` — tests for `src/Crea.Parsing`; `ParserHarness` parses with a fixed clock. Includes a synthetic YouTube channel feed.
- `Crea.Opml.Tests/` — tests for `src/Crea.Opml`; `Fixtures/` holds liferea-format OPML (synthetic). `RealOpml_RoundTripsByteForByte` runs only with `CREA_REAL_OPML=/path/to/export.opml` and is skipped otherwise.
- `Crea.Storage.Tests/` — database tests on temporary files or `CreaDatabase.OpenInMemory()`, settings tests on temporary folders.
- `Crea.Platform.Tests/` — folder resolution with injected OS, home and environment.

## Local Contracts
- Port liferea's own cases from `liferea/src/tests/*.c` verbatim where they exist; say so in the test class summary.
- Tests never touch the network or the user's files. Temporary files go under `Path.GetTempPath()` and are deleted by the test.
- Never commit personal data (the user's OPML exports); use synthetic fixtures.
- Test projects: `OutputType` `Exe`, reference `xunit.v3` and the project under test; versions come from `Directory.Packages.props`.

## Work Guidance
- Run one project: `dotnet test --project tests/<Project>.Tests`; everything: `./build.sh test`.
- **Mutation control** after every fix: `tools/mutate.sh tests/<Project>.Tests <file> '<old>' '<new>'`. It must report failing tests; "failed: 0" means the tests pin nothing.
- A mutation that "DID NOT COMPILE" measured nothing. Warnings are errors here, so avoid mutations that leave a `using` unused (IDE0005) or make code unreachable (CS0162, e.g. `if (false)`); swap in a different call or condition instead.
- When a test cannot be made to fail, either the code is redundant (remove it) or the test is not discriminating (change its input), not "fine".

## Verification
- `./build.sh test` passes.

## Child DOX Index
None.
