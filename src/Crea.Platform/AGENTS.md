# Crea.Platform

## Purpose
Operating system integration behind small types, so the rest of Crea never assumes one OS.

## Ownership
- `AppDirectories` — configuration, data and cache folders per OS and the files in them (`feedlist.opml`, `settings.json`, `crea.db`, `favicons/`); created user-only on Unix.
- `ColorScheme.cs` (`OsColorScheme`, `IColorSchemeMonitor`, `PortalColorScheme`) and `FreedesktopColorSchemeMonitor` — the OS light/dark preference; on Linux the XDG portal's `org.freedesktop.appearance color-scheme` (0 none, 1 dark, 2 light), read once and followed through `SettingChanged`; failures leave `Unknown`.
- `ExternalBrowser` — the manual browser command: split like a POSIX shell (`Split`), `%s` replaced or the address appended, run without a shell; the program never comes from the address.
- `InstanceChannel` (+ `InstanceMessage`) — one Crea per user: a Unix domain socket in `$XDG_RUNTIME_DIR/crea/` (Linux) or the data folder, in a user-only folder; later starts send their command line as one JSON line and get "ok"; a socket nobody answers on is replaced; messages over 64 KiB or not JSON are dropped.
- `FeedReaderBus` (+ `IFeedReaderCommands`, `FeedReaderReply`) — liferea's `org.gnome.feed.Reader` at `/org/gnome/feed/Reader` on the session bus (Linux): `InvokeAsync` is the tested dispatch, the Tmds handler only reads and writes the wire format; the name is taken only when free (allow replacement, do not queue).
- `SignalHandlers` — saves and restores native signal handlers (libc `sigaction`, opaque buffers), so Chromium cannot keep SIGTERM and SIGINT from .NET's `PosixSignalRegistration`.
- `UserLanguage` — gettext's `LANGUAGE` list on Linux (the first listed language Crea has a translation for, unless the locale is C or POSIX); applied first thing in `Program.Main`. Windows and macOS keep .NET's system language.
- `UserFolders` — the user's downloads folder: `XDG_DOWNLOAD_DIR` from `user-dirs.dirs` on Linux, else `~/Downloads`.
- `DesktopNotifications.cs` (`IDesktopNotifier`, `FreedesktopNotifier`) — `org.freedesktop.Notifications` on Linux (`Notify` with replaces id, `NotificationClosed`); null where the service is missing.
- `SecretStorage.cs` (`ISecretStorage`, `SecretServiceStorage`, `ISecretServiceBus`, `DBusSecretServiceBus`) — secrets by attributes in the Secret Service's default collection (plain session, locked items and collections unlocked through the keyring's prompt); the store logic is tested over a fake bus, the bus class only speaks the wire format.
- `NotificationArea` — whether tray icons are shown: on Linux something must own `org.kde.StatusNotifierWatcher` (liferea's stray watcher_exists); XEmbed-only trays (qtile's Systray) show none. Windows and macOS always.
- `DesktopServices` — the notifier and keyring for each system: Linux freedesktop + Secret Service, Windows Credential Manager (`WindowsCredentialStorage` over `Win32Credentials`), macOS Keychain (`MacKeychainStorage` over `SecurityFrameworkKeychain`) and osascript notifications (`MacNotifier`, title and text as arguments, never script). `SecretName` turns attributes into the single name those keyrings use.
- `ShellCommand` — runs a feed command or filter through `/bin/sh -c` (Unix) or `cmd.exe /d /s /c` (Windows) with input, output capture, a timeout that kills the process tree, and tolerance for commands that ignore their input.

## Local Contracts
- Linux follows the XDG base directory spec (absolute `XDG_*_HOME` only, else `~/.config`, `~/.local/share`, `~/.cache`) with folder `crea`; Windows uses Roaming AppData for configuration and Local AppData for data and cache (`Crea`); macOS uses `~/Library/Application Support/Crea` and `~/Library/Caches/Crea`.
- Every OS decision takes the OS kind, home folder and environment as inputs (`AppDirectories.Resolve`) so it is testable on any machine; `ForCurrentUser` only supplies the real values.
- No dependency on other Crea projects. Linux D-Bus goes through `Tmds.DBus.Protocol` at the version Avalonia ships.
- Only the user's own subscriptions reach `ShellCommand` (commands come from the trusted feed list, never from feed content); callers decide that, see `Crea.Net`.

## Work Guidance
- Native calls sit behind small interfaces (`IWindowsCredentials`, `IMacKeychain`, the notifier's process runner) so the logic is tested anywhere; the real stores are tested only on their own system (those tests skip elsewhere and run in CI). Windows and macOS colour schemes come from Avalonia's platform settings in `Crea.App` (both systems always state light or dark).

## Verification
- `dotnet test --project tests/Crea.Platform.Tests`.

## Child DOX Index
None.
