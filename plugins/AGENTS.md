# plugins

## Purpose
Plugins built in this repository, each a project producing a plugin folder (`plugin.json` + assemblies) as described in `docs/plugins.md`.

## Ownership
- `Crea.Plugins.Sample/` — the sample for plugin authors (new items log, a Tools action, plugin settings); not shipped.
- The bundled plugins (download manager, keyring, notifications, tray, ...) arrive in phase 13 (`TODO.md`).

## Local Contracts
- Reference `Crea.Sdk` and `Crea.Core` with `Private="false"`: the host provides them, plugin folders never contain them.
- Copy `plugin.json` to the output; the output folder is the plugin folder.
- Use only the `Crea.Sdk` contracts, never `Crea.Services` or other host projects.

## Work Guidance
- Follow `docs/plugins.md`; a plugin that needs the main window implements `IShellPlugin`.

## Verification
- `dotnet test --project tests/Crea.Services.Tests` loads the sample through the real plugin engine.

## Child DOX Index
None.
