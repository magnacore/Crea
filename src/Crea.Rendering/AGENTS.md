# Crea.Rendering

## Purpose
The pages the web view shows, built in C# (the user's choice over liferea's JavaScript pipeline): item pages, feed pages, the update monitor and gopher pages, plus the stylesheet and script they load. Port of liferea's `item/node/update_monitor.xml.in` templates, `htmlview.js`, `gopher-renderer.js` and `liferea.css`.

## Ownership
- `ItemPage` (+ `ItemView`), `NodePage` (+ `NodeView`, `Blogroll`), `OtherPages.cs` (`UpdateMonitorPage`, `UpdateMonitorData`, `GopherPage`).
- `PageShell` — the document around every page: content security policy, theme, base URL, assets, page data.
- `ContentSanitizer` — HtmlSanitizer configured for feed content; `TextDirection`; `JsonContracts` (liferea's item and node JSON, embedded as page data).
- `RenderingAssets` + `Assets/` — `css/crea.css` (ported liferea.css), `js/crea.js` (enclosure choosers, image shrinking, user hooks), `user/` templates seeded into the config folder, `help/` (liferea's help pages in English, German, Italian and Russian with their images: Crea's name in the text, Crea's project link, liferea's broken links repaired; `RenderingAssets.Help` serves `topics.html` in the user's language, else English, and named files as they are).
- `Resources/RenderingStrings.resx` + `RenderingText` — every visible label.

## Local Contracts
- Everything from a feed passes `ContentSanitizer` (header fields included) or `PageShell.Encode`; links, images and media are http(s) or gopher only (`PageShell.IsLinkable`).
- Pages run only Crea's script and the user's (`script-src crea:`); nothing inline, nothing from the web.
- The theme is Crea's resolved theme (`PageOptions.Theme` → `data-theme` on `<html>`), never Chromium's `prefers-color-scheme` guess; `crea.css` styles dark mode with `:root[data-theme="dark"]`.
- Assets are served from `crea://app/` (`RenderingAssets.BaseUrl`) and pages from `crea://page/<n>` by `Crea.Presentation.WebContentServer` through the app's `crea:` scheme. Every class a page uses is styled in `crea.css`, scoped by `body[data-kind]`.
- YouTube items show the thumbnail and the `mediadescription` text (AGENT.md).
- Thread-safe and side-effect free, except `RenderingAssets.EnsureUserFiles`, which writes only missing files.

## Work Guidance
- Port liferea's rendering rules in its order (`htmlview.js` load_item); record fixed liferea bugs in `docs/divergences.md`.

## Verification
- `dotnet test --project tests/Crea.Rendering.Tests`, plus a `tools/mutate.sh` control per rule changed.

## Child DOX Index
None.
