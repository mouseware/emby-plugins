# Seerr Requests (Claw.Emby.SeerrRequests)

Adds **Request this now** to the item "…" menu on trailers and on movies or shows that are not already in the library. Status is checked in Seerr first. Requests are sent as the matched Seerr user; quotas and approvals stay in Seerr.

- **Where it appears:** trailers (including items with ExtraType Trailer / TrailerOf) and Movie / Series / Season items that have no local media (no Path, LocationType Virtual, or MediaSourceCount 0). Owned library movies and shows that already have a file do not show the command. Missing seasons of an already-owned series stay in Seerr for v1.
- **IDs:** the plugin looks the title up in Seerr by TMDb id, then by TVDb or IMDb id, then by title and year.
- **Status first:** the dialog shows Available, Requested, Pending, Declined, Partially available, Blocklisted or None. Available, Pending and Requested movies cannot be requested again. Declined titles may be re-requested. For TV, a season picker is offered (all seasons, or individual seasons that are still missing).
- **Who it is sent as:** every request is made server-side with the Seerr API key plus `X-API-User` of the matched Seerr user. The plugin never puts a `userId` in the request body, and it never falls back to the Seerr admin.
- **Matching:** a manual override in Settings always wins. Otherwise the plugin auto-matches on the Emby/Jellyfin user id stored in Seerr (GUID, dash and case insensitive). Matching an admin account is allowed only when that Emby user really is that Seerr account. Unmatched users see: "Your Emby account is not linked to a Seerr user. Ask an administrator to add a mapping under Seerr Requests → Settings. Requests are never sent as the Seerr admin."
- **Settings:** Seerr URL (no default: leave it blank and enter your own Seerr address, for example `http://seerr.local:5055`), a masked API key that is never shown in full and never written to the Emby log, **Test connection**, a user-mapping table, and visibility rules (everyone, administrators, or an allowlist of users, plus optional library / Trailers-channel limits).
- **Activity:** a log of who requested what, when, and the result (newest first, last 500). Filterable; columns are resizable.
- **General:** an **Enable plugin** switch and About (version 1.0.8.0, injected script `claw-seerr-requests.js`, GitHub link). Switching the plugin off hides **Request this now** and refuses new requests. Existing settings, mappings and activity are kept.
- **Test connection** calls Seerr's public `GET /api/v1/status` (no key). When a key is saved, it also checks `GET /api/v1/auth/me` as that key, still without logging it.

Dashboard → Plugins → Seerr Requests (or the add_to_queue menu icon). The item-menu entry is added by a small script written into Emby's `dashboard-ui` folder, the same way Default Chapters and Media Integrity do.

## Changes

- **1.0.8:** The menu script no longer calls `Info` before the web client is signed in (it waits locally for an access token and a current user: no network, no retry loop). Calls made from the login screen or with an expired token were 401s in the server log, which login-security tools such as Guard counted as attack strikes.
- **1.0.7:** Item status and library ownership now resolve the numeric item ids the Emby web client sends, so a trailer for a movie you own (for example Shelter) can show **In your library**. The inject script is loaded with `?v=` the plugin version to avoid a stale cached copy.
- **1.0.6:** On a trailer for a title you already own, the menu shows **In your library** with a **Play movie** action that opens the owned library item, instead of **Request this now**. Seerr status (available, pending, requested) is still shown. Ownership uses the same IMDb / TMDb / title+year matcher as Custom Item UI.
- **1.0.5:** "Request this now" shows on Trailers-channel items (including ChannelVideoItem / Type Trailer with a YouTube path). The current-user check now uses `IAuthorizationContext` from the plugin entry point, because Emby does not auto-wire that property on the API service. Trailers stay allowed when a library allow-list is set, and a title with no TMDb/IMDb id is looked up by title and year.
- **1.0.4:** The settings page can list Emby users again. Emby 4.10's SimpleInjector requires exactly one public constructor and does not auto-wire public properties on plugin API services, so `IUserManager` is constructor-injected into the plugin entry point (the same pattern Guard and Media Integrity use) and used as a fallback from the API service.
- **1.0.3:** The user-mapping table now reads both PascalCase and camelCase API responses, so Emby users and the Seerr dropdown actually appear after a key is saved. The list reloads automatically after Save and Test connection, and a Refresh button reloads it on demand. Auto-match falls back to username, display name or email when Seerr has no stored Emby/Jellyfin id. The People endpoint also logs how many Emby and Seerr users it found (counts only).
- **1.0.2:** Every Emby user is listed in User mapping, including hidden-from-login administrators. The Seerr dropdown is filled with every Seerr user (paged past the default take=10) and always includes the API-key owner from `/auth/me`. Unchecking "Every library" now shows the per-library checkbox list (loaded from virtual folders, library items and channels), including on iOS Safari.
- **1.0.1:** The settings page now registers its controller as `__plugin/ClawSeerrRequests.js` (it was missing `data-controller`, so Emby served the HTML but never loaded the JS). The item-menu dialog uses a higher z-index and does not rely on the CSS `inset` property, so it shows on iOS Safari. If Seerr has no API key yet, the dialog says "Seerr isn't set up yet" instead of appearing to do nothing.

## Settings stored on the server

`PluginConfiguration` is saved by Emby as usual. The API key is returned to the dashboard only as a mask (`••••••••` plus the last four characters). A posted mask is ignored, so saving the page does not wipe the stored key. Activity is a JSON file under the plugin's data folder (`claw-seerrrequests`).

## Tests

Unit tests use an in-process mock Seerr (`ISeerrTransport`) and fake users and titles only. From the test project:

```powershell
cd <repo>\Claw.Emby.SeerrRequests\tests\Claw.Emby.SeerrRequests.Tests
dotnet run -c Release
```

Web tests in `tests/web` (`test-settings.js`, `test-menu.js`) run with Puppeteer and Chrome on the build box. They load the settings page and the item-menu dialog against fake data (Riley Rivera, Sam Patel, Admin Fay, Alex Kim; titles The Sample Club, Blade Sample, Chemistry Set, Star Voyage). They never call a live Seerr except the public status check, which is not part of the test run.

## Screenshots (fake data)

| | |
|---|---|
| ![Settings: URL, masked key, Test connection, user mapping](../docs/screenshots/seerr-requests/settings.png)<br/>Settings: URL, masked key, Test connection, user mapping | ![User mapping (auto and manual)](../docs/screenshots/seerr-requests/users.png)<br/>User mapping (auto and manual) |
| ![Visibility: allowlist and libraries](../docs/screenshots/seerr-requests/visibility.png)<br/>Visibility: allowlist and libraries | ![Activity (who, what, when, result)](../docs/screenshots/seerr-requests/activity.png)<br/>Activity (who, what, when, result) |
| ![General tab: Enable switch and About](../docs/screenshots/seerr-requests/general.png)<br/>General tab: Enable switch and About | !["Request this now" in the item menu](../docs/screenshots/seerr-requests/item-menu.png)<br/>"Request this now" in the item menu |
| ![Already available in Seerr](../docs/screenshots/seerr-requests/status-available.png)<br/>Already available in Seerr | ![A request already pending approval](../docs/screenshots/seerr-requests/status-pending.png)<br/>A request already pending approval |
| ![Unmatched user: no admin fallback](../docs/screenshots/seerr-requests/unmatched.png)<br/>Unmatched user: no admin fallback | ![TV season picker](../docs/screenshots/seerr-requests/season-picker.png)<br/>TV season picker |
