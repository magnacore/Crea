<p align="center"><img src="packaging/icons/crea-256.png" alt="Crea's icon" width="128" height="128"></p>

# Crea

Crea is a desktop news aggregator for RSS, Atom and other feeds. It is a port of
[Liferea](https://github.com/lwindolf/liferea) 2.0.4 from C and GTK to .NET 10, Avalonia and
bundled Chromium, and runs on Linux, Windows and macOS.

Crea aims to match Liferea feature for feature, including its keyboard shortcuts (Cmd instead of
Ctrl on macOS). It reads and writes Liferea's OPML feed lists, so you can move your subscriptions
over unchanged. Where Crea behaves differently, usually to fix a Liferea bug, the reason is
recorded in [docs/divergences.md](docs/divergences.md).

**Status:** 0.2.1 is the current release. The Linux AppImage is the tested package. The Windows zip
is a preview: CI starts it and runs Crea's tests on Windows, but it has had little use there yet.
There is no macOS package yet (Crea's tests pass on macOS).

## Features

- **Feeds:** RSS 0.9x/1.0/2.0, Atom, RDF, every namespace Liferea reads (Media RSS, Dublin Core,
  iTunes, Slash, …), HTML5 and JSON-LD pages, gopher, feed autodiscovery, command and filter
  sources. Feeds download many at a time over HTTP/2 where offered, so a few hundred update in
  seconds.
- **YouTube:** channel feeds show the video's thumbnail and its description.
- **Organising:** folders, search folders with rules, news bins, unread counts, mark all read,
  item flags, per-feed sorting (by date, title, feed or status, and reversed), cache limits.
- **Online accounts:** TinyTinyRSS, TheOldReader, Reedah, Miniflux and other Google Reader API
  services, WebDAV sync, and OPML subscriptions.
- **Reading:** a built-in Chromium view with browser tabs, reader mode, zoom (remembered),
  comments and enclosures, following the system's light or dark theme.
- **Save Link:** a header bar button (or the `y` key) that appends the selected item's link (a YouTube video, say)
  to a text file you choose in Preferences → Folders, one link per line.
- **Feed list:** Liferea-compatible OPML import and export, drag and drop with a drop marker,
  and drop a link onto the feed list to subscribe.
- **Desktop:** single instance, Liferea's `org.gnome.feed.Reader` D-Bus interface (Linux),
  command line options, and translations from Liferea's 38 languages.
- **Plugins in C#:** tray icon, desktop notifications, keyring (Secret Service, Windows
  Credential Manager, macOS Keychain), download manager, custom bookmark site, feed discovery
  and "Get focus!". Write your own with [docs/plugins.md](docs/plugins.md).

**Tray icon on Linux:** Crea's tray icon uses the StatusNotifierItem protocol, shown by KDE, GNOME
with the AppIndicator extension, waybar, or qtile's `widget.StatusNotifier`. A desktop with only an
XEmbed system tray (qtile's `Systray`, for one) shows no icon; Crea then quits normally when its window
is closed.

Press F1 in Crea for the help pages (from Liferea, in English, German, Italian and Russian).

## Install

Download the packages from the [releases page](https://github.com/magnacore/Crea/releases).

**Linux (AppImage):**

```sh
chmod +x Crea-0.2.1-x86_64.AppImage
./Crea-0.2.1-x86_64.AppImage
```

It contains everything Crea needs, including the .NET runtime and Chromium. Running it needs FUSE
3 (`fusermount3` from the `fuse3` package). Without FUSE, run
`./Crea-0.2.1-x86_64.AppImage --appimage-extract-and-run`.

**Windows (preview):** unzip `Crea-0.2.1-win-x64.zip` and run `crea.exe` in the folder it
creates.

Crea keeps its data in the usual places for each system:
- Linux: `~/.config/crea` (feed list, settings) and `~/.local/share/crea` (database)
- Windows: `%APPDATA%\Crea` and `%LOCALAPPDATA%\Crea`
- macOS: `~/Library/Application Support/Crea`

To bring your Liferea subscriptions over, export them from Liferea (Subscriptions → Export Feed
List), then import the file in Crea (Subscriptions → Import Feed List).

## Command line

```
crea [OPTION…] [URI…]
```

Addresses given as arguments are subscribed to. `crea --help-all` lists every option, and
`crea --man` prints the manual page.

## Build from source

You need the .NET 10 SDK. Everything goes through `build.sh`:

```sh
./build.sh                    # Debug build
./build.sh test               # every test project
./build.sh publish            # self-contained release build in publish/<runtime>/
./build.sh appimage           # dist/Crea-<version>-<arch>.AppImage (needs appimagetool)
CREA_RID=win-x64 ./build.sh zip   # the Windows zip, from any system
./build.sh clean              # remove build output the next build recreates
```

`./build.sh release` checks the tree, the tag, the versions and the manual, builds the packages,
publishes them as a GitHub release, then runs `clean`.

## For developers

- [AGENT.md](AGENT.md): project rules, tech stack, and the index of documentation.
- [TODO.md](TODO.md): the phase-by-phase work list.
- [docs/](docs/): Liferea reference inventories, the divergence log, and the plugin guide.
- Tests are xUnit v3; every fix is checked with a mutation control (`tools/mutate.sh`).

## License and credits

Crea is free software under the GNU General Public License, version 2 or later ([COPYING](COPYING)),
as a port of Liferea's GPL source.

Crea's behaviour, help pages, default feed lists and translations come from Liferea, by Lars
Windolf and its many contributors and translators.
