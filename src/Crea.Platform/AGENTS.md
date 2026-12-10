# Crea.Platform

## Purpose
Operating system integration behind small types, so the rest of Crea never assumes one OS.

## Ownership
- `AppDirectories` — configuration, data and cache folders per OS and the files in them (`feedlist.opml`, `settings.json`, `crea.db`, `favicons/`); created user-only on Unix.

## Local Contracts
- Linux follows the XDG base directory spec (absolute `XDG_*_HOME` only, else `~/.config`, `~/.local/share`, `~/.cache`) with folder `crea`; Windows uses Roaming AppData for configuration and Local AppData for data and cache (`Crea`); macOS uses `~/Library/Application Support/Crea` and `~/Library/Caches/Crea`.
- Every OS decision takes the OS kind, home folder and environment as inputs (`AppDirectories.Resolve`) so it is testable on any machine; `ForCurrentUser` only supplies the real values.
- No dependency on other Crea projects.

## Work Guidance
- Notifications, credentials, tray, single instance and D-Bus join here in the platform phase, each behind an interface with per-OS implementations.

## Verification
- `dotnet test --project tests/Crea.Platform.Tests`.

## Child DOX Index
None.
