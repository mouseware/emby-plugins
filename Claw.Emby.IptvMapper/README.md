# Claw.Emby.IptvMapper

Emby Server plugin: **IPTV Channel Mapper**. A dashboard table for editing IPTV Live TV channels, meant as a better replacement for Emby's built-in channel mapping.

- One row per tuner channel, across all M3U tuners.
- **v1.5.4:** **Providers** table on the General tab: give each M3U provider a short display name (up to 40 characters, blank = the Emby tuner name). It replaces the Emby tuner name in the lineup emails, the Health tab and the channel list, saves with **Save provider names** and applies at once, no restart. The daily lineup diff now reports three things: **New** (did not exist before), **Deleted** (was there, now gone) and **Changed** (the same channel with a different name). Channels are paired by key, then by a one-way hash of the numeric stream id (never the URL), then by channel number when it is unique; ambiguous matches are not paired and are listed as New and Deleted. The email is now multipart (plain text plus an HTML version with New / Deleted / Changed tables and a per-provider summary), and the Health tab's lineup history shows the three columns. A channel's Health record (failure count, Offline status and marker) now follows it when it is renamed. Older snapshots and history still load.
- **v1.5.3:** Fixes: **Save settings** on the Health tab said "Settings saved." but changed values (per-provider parallel slots, email From/To) came back unchanged after a refresh. Emby binds the posted JSON to the request itself, so the raw request body the 1.5.2 fix read was empty and the save rewrote the stored settings unchanged; when the raw body is empty the save now uses the bound request. The server log says which source was used (field names only). The **Health results** table is sortable: click a column header to sort ascending, again for descending, a third time for the original order, with an arrow on the sorted column. Status sorts Online, Unknown, Failing, Offline (so descending puts Offline first); last check and consecutive fails sort by value; ties keep channel-name order. The sort is kept across the 3 s progress polls, and dragging a column resize handle does not sort.
- **v1.5.2:** Fixes: **Save settings** on the Health tab failed with "Invalid settings: InvalidOperationException" (the request body was read synchronously, which Emby's web server forbids; it is now read asynchronously, and the save accepts partial or loosely typed JSON and keeps stored values for anything missing). **Run lineup diff now** now runs in the background like the scan: the page shows progress while it runs, then **Done: lineup diff - X added, Y removed; email sent / not sent** (or the error), without a page reload. The email From and To addresses now start blank, so enter them on the Health tab before turning on email.
- **v1.5.1:** Live scan progress on the Health tab (progress bar plus per-tuner counts, polled every 3 s; `GET IptvMapper/Health/Progress`). The scan checkpoints to `health\scan-run.json` (channel ids only, no URLs) and **resumes after an Emby restart or plugin update**: automatically about 60 s after startup and on the 15-minute scheduler tick, or with **Resume scan (N left)** / **Start over** on the Health tab. A scan older than 20 hours is not resumed. While anyone is playing, an "only when idle" scan pauses and shows "Paused: playback active", then continues when idle again. Last-run times are recorded only when a run finishes.
- **v1.5.0:** **Channel Health** tab: daily M3U lineup diff (adds/removes, emailed via smtp-relay.gmail.com:587 STARTTLS) and a throttled per-tuner channel health scan. Offline channels get the visible Emby tag **Offline** next to the mapper's group tag (set after N consecutive failures, default 2; cleared after 1 success; re-applied after guide/tuner refreshes). Optional display-name marker (default on). Schedules, per-tuner parallel slots / gap / timeout / threshold, "only scan when idle", results table and lineup history are on the Health tab. Data: `<Emby data>\claw-iptvmapper\health`.
- **v1.4.1:** Export option **Include all logos** (on by default): every channel's current logo goes into `logos/`, failures keep their link and are listed in an export summary; Import restores the embedded logos.
- **v1.4.0:** **General** tab (Enable switch, Backup, About) and **Export/Import** (see below).
- **v1.3.1:** Cleaner dialog layout. The logo dialog has a left-aligned tool row (Upload image…, Copy from channel…, Use M3U logo, Clear override) and a separate right-aligned footer (Cancel, Apply). All buttons have the same height, margins are reset, and narrow screens get a 2×2 grid. Snapshot row buttons don't wrap. Esc in the copy-from-channel picker closes only the picker.
- **v1.3:** **Channel Name Guide**, a built-in dummy guide data provider (type `clawdummy`, `Guide/ChannelNameGuideProvider.cs`).
  - For channels with no real guide (UFC Network, PPV/"EVENT 1: …" channels): one solid 24-hour tile per day, local midnight to local midnight in the server's time zone (23h/25h on DST days).
  - Tile title = the channel's current M3U name, read from Emby's tuner cache at every guide refresh, so renames show up after the next Refresh Guide. Genres = the M3U group.
  - Opt-in per channel: guide channel ids are `cng_<tunerId>_<channelId>`, names carry a " (name guide)" suffix and have no number, so Emby's automatic matching never picks it.
  - Setup: click **Enable Channel Name Guide** (shown only while no instance exists). It calls the official `POST LiveTv/ListingProviders` with `EnableAllTuners=true`, and Emby queues Refresh Guide.
  - Choosing "Channel Name Guide" as a row's guide source (or with bulk "Set guide source…") sets that row's own dummy channel automatically. Then Save.
- **v1.2:**
  - **Upload a logo from this computer** (the browser's machine) via file picker, drag-and-drop or paste.
    - PNG/JPEG are uploaded byte-for-byte; WebP/GIF/SVG are converted to PNG via canvas; max 5 MB, downscaled above 2048 px.
    - Bulk: "Upload logo for selected…". Image data stays in browser memory only; the override records `LogoSource="upload"` + `LogoFileName`.
  - **Missing logo / Has logo** status filter (current Emby Primary image).
  - **Set guide source…** for selected rows (Auto / None / provider). A provider keeps the current guide channel only when it exists in that provider; otherwise the channel is cleared to choose.
- **v1.1:**
  - Editable **group**, stored in the TvChannel Tags (locked), with a combobox of existing groups.
  - **Copy logo from another channel**, for one channel or in bulk via row checkboxes.
- Columns: logo, number, name, tuner, M3U group, guide source, guide channel, status and enabled.
- Number and name are edited inline. The guide channel uses a searchable fuzzy combobox. Logo URL overrides open in a preview dialog.
- Status chips: Mapped, Unmapped, Conflict (two channels on one guide channel), Duplicate #, Disabled and Save error.
- Toolbar:
  - Search, plus filters for tuner, group, guide source and status.
  - Pending-changes counter, with changed cells highlighted and a per-row revert.
  - Undo and Redo (also Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z).
  - Save (sequential batch with progress and per-row errors) and Discard all.
  - Sortable headers, Snapshots (rollback) and Reload.

Everything stays inside Emby. M3U files and tuner URLs are never modified, and the page never POSTs `System/Configuration/livetv`. The only provider write is the explicit Enable Channel Name Guide button.

## Requirements

- Emby Server 4.10.x (built against 4.10.1 DLLs from this machine).
- .NET 8 SDK to compile.

## Build

```powershell
cd <repo>\Claw.Emby.IptvMapper
# refs\ holds copies of MediaBrowser.Common/Controller/Model.dll from this server.
# Or build against live Emby: dotnet build -c Release /p:EmbyServerPath=$env:APPDATA\Emby-Server\system
dotnet build -c Release
```

Output: `bin\Release\Claw.Emby.IptvMapper.dll`. This is the only file to deploy; the HTML, JS and thumb.png are embedded.

## Install (requires an Emby restart)

1. Copy `bin\Release\Claw.Emby.IptvMapper.dll` into `%APPDATA%\Emby-Server\plugins\`.
2. Restart Emby Server.
3. Hard-refresh the web app (Ctrl+F5). Open **IPTV Channel Mapper** from the dashboard main menu, or go to Plugins → IPTV Channel Mapper.
4. Sanity check: `GET /emby/IptvMapper/Ping` (admin token) returns `{"Plugin":"Claw.Emby.IptvMapper",...}`.

Uninstall: delete the DLL and restart. Saved overrides stay in `plugins\configurations\Claw.Emby.IptvMapper.xml`.

## How it works

### Server side (read-only)

`GET /emby/IptvMapper/Channels` is admin-only (`[Authenticated(Roles = "Admin")]`). It joins three sources:

- `LiveTvOptions` (TunerHosts and ChannelOptions) from the `livetv` named configuration.
- The tuner caches in `data\livetv\tuner_<id>_channels`, for tvg-id, M3U name/number/group and tvg-logo.
- `LiveTvChannel` library items, for item id, current name/number, LockedFields and the primary image tag.

It never returns stream URLs. A tvg-logo is dropped if it carries userinfo or shares a host with the stream URL.

### Client side

The page also reads `LiveTv/Manage/Channels`, which gives the *effective* guide mapping (including auto-matches), and `LiveTv/ListingProviders`.

If the plugin endpoint is unavailable, the page falls back to the official endpoints only. In that mode tvg-id, group and M3U data are missing, and override keys are name-based.

### Save

Save runs sequentially, using only Emby's official endpoints, in this order:

1. Number/name/group: `GET Users/{me}/Items/{id}`, set `Name`/`ChannelNumber`/`TagItems`+`Tags`, add `Name`/`ChannelNumber`/`Tags` to `LockedFields`, then `POST Items/{id}` so tuner refreshes keep the edit.
   - Emby's item update uses `TagItems` when present.
   - `LiveTvManager.GetChannel` skips Tags while `MetadataFields.Tags` is locked.
   - Resetting a group to the M3U value restores the M3U tags and removes the `Tags` lock.
2. Logo URL: `POST Items/{id}/RemoteImages/Download?Type=Primary&ImageUrl=...`
   - Logo copy runs after the URL downloads:
     1. Fetch `Items/{src}/Images/Primary` (original size) as a blob.
     2. Re-encode it to PNG via canvas if it isn't PNG or JPEG.
     3. `POST Items/{target}/Images/Primary` with a base64 body and `Content-Type: image/png|image/jpeg`. This matches the web client's `uploadItemImage`.
3. Guide: `POST LiveTv/ChannelMappings`. The form body is `providerId`, `tunerChannelId` (the ManagementId) and `providerChannelId`, the same as Emby's metadata editor. An empty `providerId` means Auto; `none` means no guide.
4. Enabled: `POST LiveTv/Manage/Channels/{id}/Disabled?ManagementId=...&Disabled=true|false`

Item writes run first because disabling a channel deletes its library item. Each guide or enable call queues Emby's channel refresh task.

After a save, the page stores override records and a snapshot in the plugin configuration (last 10 snapshots), then reloads. Failed edits stay pending, and each one shows its error.

### Override records

Records are keyed by a stable key: `tunerHostId|tvg:<tvg-id>`, falling back to `tunerHostId|name:<normalized m3u name>`. Each record stores:

- The desired values.
- The last-known ManagementId and ItemId.
- The M3U values seen at the time of the edit, for a future "source changed" flag.
- v1.1 adds `Group` (null means M3U/unlocked), `LogoSourceItemId` and `LogoSourceKey`.

## Column widths (1.3.2.0)

Column widths: drag the right edge of any column header to resize it. Widths are saved per table in this browser (localStorage `claw.iptvmapper.cols.channels`). Double-click an edge to reset the table to automatic widths. The header stays sticky.

## General tab (1.4.0.0)

- **Enable plugin**: switched off, Save and Import are blocked, and the Channel Name Guide provider returns no channels and no programs. Overrides, snapshots and Export are kept. A banner on the Channels tab shows the off state.
- **About**: version, "Script: None" (nothing is injected into other pages) and the GitHub link.

## Export / Import (1.4.0.0)

**Export** downloads one file, `iptv-mapper-export-YYYYMMDD-HHMM.zip`:

- `mapper.json` (`Format: "claw-iptvmapper"`, `FormatVersion: 1`) holds every channel override: number, name, group, enabled, guide mapping (provider id plus type and label, and the guide channel id), locked fields, the M3U values seen at the time, the snapshots and the listing providers.
- `logos/` holds the uploaded or copied logo images, one file per channel. Logos that are just a URL are stored as links in `mapper.json`, not downloaded.

**Import** (Channels toolbar or General tab) loads such a .zip and shows a preview table (Channel, Field, Current, Imported, with logo thumbnails) before anything changes:

- **Merge** sets only the fields the file contains. **Replace** makes each channel exactly the file: override fields the file does not set go back to the M3U values (in fallback mode, where the M3U values are unknown, those are left alone).
- **All channels**: with Replace, channels the file does not list are reset as well, and entries for channels that do not exist here are stored as overrides for later. **Matching only** touches only channels that are in both.
- Guide providers are matched by id, then by type and label; a provider that does not exist here is skipped with a warning.
- **Apply** first stores a snapshot ("Before import of ...") with the current values of every field it changes, plus the snapshots from the file, then queues the changes as pending edits and runs the normal Save (with its confirmation). Cancelling the Save leaves them pending; Undo and Restore snapshot work as usual.

**Include all logos** (1.4.1, checkbox next to Export, on by default, remembered per browser): every channel's current logo is read on the server by `GET /IptvMapper/Logo` (admin only, read-only): Emby's stored Primary image from disk first, otherwise the override URL or the M3U tvg-logo, downloaded with a 15 s timeout, a 5 MB cap and a magic-byte image check (PNG, JPEG, GIF, WebP, BMP, SVG). Only URLs the plugin already knows (tuner tvg-logo or an override) are fetched, so the endpoint is not an open proxy. The page reads 6 logos at a time with a progress bar. `mapper.json` gets `Logos` (Key, ids, Source emby/m3u/url/upload, Url, File) and `LogoFailures`; a failed logo keeps its link and is listed in the export summary. Older servers without the endpoint fall back to reading Emby images in the browser. On **Import**, Merge uses embedded logos only for channels that have no logo yet; Replace restores all of them (each becomes an upload saved with the normal Save).

Test (offline, fake data): `node tests\web\test-iptv-io.js` (needs puppeteer-core, jszip and Chrome; env `PUPPETEER`, `JSZIP`, `CHROME`, `SHOTDIR`).

## Not in v1 (code is structured for it)

- Auto-match suggestions.
- Bulk renumber.
- CSV/JSON import and export.
- A background task that re-attaches overrides after channels are re-keyed (tuner URL change).
- Stale ChannelOptions cleanup.

## Icon

`thumb.png` (640x360) is Google Material Symbols "developer_mode_tv" (Apache License 2.0), drawn #52B54B on #1c1c1c. The source SVG is in `Assets\`.

## Plugin id

`e5b612ae-cad5-47e9-8fb3-27a029c220d3`. Do not change it once installed; Emby stores the configuration by id.

## Screenshots (fake data)

All images are in [docs/screenshots/iptv-mapper/](../docs/screenshots/iptv-mapper/).

| | |
|---|---|
| ![Channel table (number, name, group, logo, guide, enabled)](../docs/screenshots/iptv-mapper/channels.png)<br/>Channel table (number, name, group, logo, guide, enabled) | ![Import preview (Merge, all channels)](../docs/screenshots/iptv-mapper/import-preview.png)<br/>Import preview (Merge, all channels) |
| ![Import preview (Replace, matching only)](../docs/screenshots/iptv-mapper/import-replace.png)<br/>Import preview (Replace, matching only) | ![Export with all logos: summary with failed downloads](../docs/screenshots/iptv-mapper/export-summary.png)<br/>Export with all logos: summary with failed downloads |
| ![Health tab: schedules, per-tuner throttling, offline marking, email, results, lineup history](../docs/screenshots/iptv-mapper/health.png)<br/>Health tab (1.5.0) | ![General tab: Enable switch, Backup, About](../docs/screenshots/iptv-mapper/general.png)<br/>General tab: Enable switch, Backup, About |
| ![Lineup history: new, deleted, changed](../docs/screenshots/iptv-mapper/health-history.png)<br/>Lineup history: new / deleted / changed (1.5.4) | ![Daily lineup diff email](../docs/screenshots/iptv-mapper/lineup-email.png)<br/>Daily lineup diff email (1.5.4) |
| ![Providers: display names](../docs/screenshots/iptv-mapper/providers.png)<br/>Providers: display names (1.5.4) |  |
