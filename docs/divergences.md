# Divergences from Liferea

Crea matches liferea 2.0.4 in behaviour and shortcuts. Every place it deliberately differs is listed here with the reason. Add an entry whenever a phase fixes a liferea bug or cannot reproduce a feature exactly. Candidate bugs are listed in the gotcha sections of the [core](liferea/core-inventory.md) and [UI](liferea/ui-inventory.md) inventories.

| Area | Liferea | Crea | Reason |
|---|---|---|---|
| Platforms | Linux (GTK4, libadwaita) | Linux, Windows, macOS (Avalonia) | User requirement: multi-platform |
| Web engine | WebKitGTK 6 | Bundled Chromium (CefGlue.Next) | Same rendering on every OS; user decision |
| Settings store | GSettings | JSON file with the same keys and defaults | GSettings is Linux-only |
| Shortcuts on macOS | n/a | Ctrl replaced by Cmd; everything else identical | Platform convention; user decision |
| Plugins | libpeas, Python/GJS | C# assemblies against `Crea.Sdk` | Project requirement: C# plugins |
| YouTube items | `media:description` only used as image alt text | Thumbnail and description text both shown | AGENT.md requirement; liferea hides the description |
| Theme fallback | Follows the desktop color scheme; light when there is no preference | Follows the OS; **dark** when there is no preference or it cannot be read | User preference |
