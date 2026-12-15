# Claw.Emby.CustomItemUI

Emby Server plugin for item-page web UI tweaks without browser extensions:

- Move the **Links** section up on the item detail page
- Wrap media **file paths** in VLC (cvlc:///...) links
- Style external links as **raised buttons**
- Optionally **replace trailers of movies you own** with the library movie (v1.3)
- Rearrange the admin **Dashboard** home page into rows (v1.1)

Settings live in the Emby dashboard (**Settings → Custom Item UI**). The plugin re-injects a small JS file into `dashboard-ui` on every Emby startup so core updates do not permanently wipe the behavior.

> Web client only. Emby native apps do not run this script.

## Requirements

- Emby Server 4.10.x (built/tested against 4.10.0.40)
- .NET 8 SDK to compile (dotnet --list-sdks should show an SDK; runtime-only is not enough)

## Build

```powershell
$env:Path=[Environment]::GetEnvironmentVariable('Path','Machine')+';'+[Environment]::GetEnvironmentVariable('Path','User')
cd <repo>\Claw.Emby.CustomItemUI

# refs\ holds copies of the Emby DLLs (MediaBrowser.Common/Controller/Model).
# Or build against the live server instead:
#   dotnet build -c Release /p:EmbyServerPath=$env:APPDATA\Emby-Server\system
dotnet build -c Release
```

Output: `bin\Release\Claw.Emby.CustomItemUI.dll`

## Install

See `<repo>\README.md` for the full stop / copy / start sequence. In short:

1. Stop EmbyServer **and** every embytray process, and wait until both are gone.
2. Copy `Claw.Emby.CustomItemUI.dll` into `%APPDATA%\Emby-Server\plugins\`.
3. Start `EmbyServer.exe`.
4. Hard-refresh the browser (Ctrl+F5) and check the browser console for `[claw-emby-ui] loaded (plugin inject)`.

On startup the plugin writes:

- `%APPDATA%\Emby-Server\system\dashboard-ui\claw-custom-item-ui.js`
- a `<script src="claw-custom-item-ui.js" defer></script>` tag into `index.html` (idempotent)

## Settings

| Setting | Purpose |
|--------|---------|
| Enable plugin | Master switch (item page and dashboard) |
| Move Links / insert after / order / hide heading | Links placement |
| VLC path links / URL template / icon | Path → VLC |
| Raised buttons / border radius | External link look |
| Apply mode + allowlists | all / admins / allowlist (item-page tweaks and trailer replacement) |
| Replace trailers of movies I own (v1.3) | Off by default. When on, a trailer in the web UI whose movie or series is in this library is shown as that library item (image, title, click/play). IMDb/TMDb first, then title+year. Unowned titles and local trailer extras stay as they are. |
| Dashboard layout (v1.1) | see below |

URL template default: `cvlc:///file:///{path}` (`{path}` is URI-encoded).

## Dashboard layout (v1.1)

Rearranges the sections of the admin Dashboard home page on a 12-column row grid. The settings page has two editors for the same layout:

- **Row builder**: drag a section by its handle into another row, between sections, or onto a "new row" zone. Each tile has a width (1–12), a Shown/Hidden toggle and ◀ ▶ ▲ ▼ buttons. A row's widths are summed, and the page won't save if a row adds up to more than 12.
- **Table (number boxes)**: Visible / Row / Order / Width for each section.

Default layout:

| Row | Sections |
|-----|----------|
| 1 | Maintenance banner (12, only shown in maintenance mode) |
| 2 | Server info 6 · Alerts 6 |
| 3 | Now playing 8 · Running tasks 4 (the "attention" row) |
| 4 | Active recordings 12 (only while recording) |
| 5 | Activity 12 |

- Sections that Emby hides (no running task, nothing playing, no recording, no alerts) take no space. With **Grow to fill** on, the sections left in that row expand: for example, Now playing is full width while no task runs. Emby still hides Now playing when nothing plays; there is no placeholder.
- Options: stack into one column below N px (960), number of Alerts entries (4), number of Activity entries (10), and Now playing cards per row (Automatic = Emby's default).
- The config is re-read every time the dashboard is shown, so a saved change applies the next time you open the dashboard.
- Safe fallback: if Emby's dashboard markup changes and a required section (Server info, Alerts, Now playing, Activity) can't be found, nothing is touched and a console warning is logged.
- Turning **Enable custom dashboard layout** off (or the master switch) removes everything the plugin added, giving the stock dashboard exactly.
- Applies to every admin who opens the Dashboard. The item-page Apply mode doesn't affect it.

## Changelog

- **1.3.5.0**: Stop non-admin sign-ins from looking like attacks in the server log. The inject used Emby's built-in plugin-settings route, which is admin-only, so every non-admin client got a 403 ("User X does not have access to ManageServer feature") and login-security tools counted it as a strike. The inject now reads a new read-only, signed-in-user route, `GET /emby/ClawCustomItemUI/Config`, which returns only the options the client script needs (no secrets, no admin-only data) plus whether the current user is covered by the Apply mode. It no longer calls the server at all until the web client has an access token and a user, and a failed read is never retried in a burst (defaults are used; a 401/403 is not retried until the next sign-in, other errors wait 5 minutes). The admin settings page still uses Emby's normal admin route.
- **1.3.4.0**: Fix the web client hanging after refresh: the inject no longer deadlocks when it wraps ``getJSON`` (plugin config and the current user also use that method), the card observer is debounced and paused while tiles are updated, and a failed TrailerMap lookup skips swapping instead of retrying in a loop.
- **1.3.3.0**: Trailer tiles in home rows, recommendations and the Trailers channel are replaced in the page (poster, title, link and play) with the owned movie, including cards that were already rendered or lazy-loaded. The movie's numeric item id is used so it matches the rest of the web client.
- **1.3.2.0**: Trailer replacement now looks up items by Emby's numeric item id (the web client usually sends that, not a GUID), so owned titles such as Shelter (2026) actually swap. The dashboard inject is loaded with `?v=` the plugin version so a new build is not hidden behind a cached script.
- **1.3.1.0**: Trailer replacement works again on Emby 4.10. The TrailerMap API now gets `ILibraryManager` (and auth) from the plugin entry point; SimpleInjector was leaving those service properties unset, so the lookup crashed or returned nothing. Titles like "Mission: Impossible - The Final Reckoning" match the owned movie even when punctuation or a missing trailer year differs. The web client also reads a camelCase settings payload, so the toggle is honored.
- **1.3.0.0**: Optional **Replace trailers of movies I own** toggle (Item pages tab, off by default). When it's on, a trailer in the web UI — home rows, the Trailers channel, suggestions — whose movie or series is in this library is shown as that library item: the card image, title and click/play open the owned movie. Matching uses IMDb or TMDb first, then title and year. Trailers of titles you don't own, and trailer extras already attached to a library item, stay as they are. The web client asks a server lookup (cached) rather than querying each card. The built-in Trailers plugin is not modified.
- **1.2.3.0**: The settings page is split into tabs like Guard's: **Item pages** (Links, VLC path links, external link buttons, who it applies to), **Dashboard** (layout editor, Activity/Alerts table options) and **General** (master switch, version, about). The last tab you used is remembered in this browser (localStorage `claw.customitemui.settingsTab`). One **Save** button saves every tab, and the settings themselves haven't changed. If a dashboard row is over 12 columns when you save, the page switches to the Dashboard tab and shows the error.
- **1.2.2.0**: Dashboard Activity and Alerts tables have resizable columns. Drag the right edge of any column header to resize it. Widths are saved per table in this browser (localStorage `claw.customitemui.cols.activity / .alerts`). Double-click an edge to reset the table to automatic widths.

- **1.1.1**: Item page fix. Links (and VLC path links) are now applied on every item page, not only the first one opened after a browser refresh. Each item view is handled separately, a debounced observer on the visible item view re-applies the changes whenever Emby fills in or re-renders the links or media info (new items, metadata refresh, back navigation), and the observer is disconnected when the view is hidden.
- **1.1.0**: Dashboard layout.
- **1.0.0**: Links up, VLC path links, raised link buttons.

## Retiring old PowerShell patches

After this plugin is verified, disable or remove the scheduled task pieces that rewrite `item.html` / `item.js`. Leave branding Custom CSS as you like.

## Plugin id

`b7e4c2a1-9f3d-4e8b-a6c5-1d2e3f4a5b6c`

Do not change once installed (Emby stores config by id).

## Screenshots (fake data)

All images are in [docs/screenshots/custom-item-ui/](../docs/screenshots/custom-item-ui/).

| | |
|---|---|
| ![Dashboard Activity/Alerts tables](../docs/screenshots/custom-item-ui/dashboard-tables.png)<br/>Dashboard Activity/Alerts tables | ![Settings (tabs)](../docs/screenshots/custom-item-ui/settings.png)<br/>Settings (tabs) |
| ![Trailers of movies you own](../docs/screenshots/custom-item-ui/trailers-replaced.png)<br/>Trailer cards replaced with the owned movie | ![Trailer toggle](../docs/screenshots/custom-item-ui/settings-trailers.png)<br/>Replace trailers of movies I own (off by default) |
