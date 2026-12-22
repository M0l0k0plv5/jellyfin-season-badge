# Jellyfin Season Badge

![Season Badge](icon.png)

Shows at a glance whether a season or series is complete in your Jellyfin library.

- **✓ 13** (green): all aired episodes are present
- **11/13** (red): episodes are missing — hover for the exact count
- no badge: nobody has checked whether episodes are missing (see [Missing episodes](#missing-episodes))

Badges appear on season posters and on series posters in the library. Series badges count all seasons except Specials (configurable). Unaired episodes are ignored, so an ongoing season isn't flagged as incomplete, and freshly aired ones get a grace period of two days. Files with several episodes (`S01E01-E02`) count as every episode they contain. Inside a season, missing episodes are highlighted in the episode list. Badges move out of the way of overlays from other plugins, such as the quality tags of Jellyfin Enhanced.

![Season and series posters with completeness badges](docs/badges.png)

## Requirements

- Jellyfin 12.x
- Jellyfin has to know which episodes are missing, see below

### Missing episodes

Jellyfin 12 can look up missing episodes on TMDb by itself; it's just off by default. Open Dashboard → Plugins → Season Badge: if a TV library has no missing episodes yet, choose the libraries and click **Turn on**. That turns on *Create missing episodes* in the TMDb plugin that comes with Jellyfin and scans the libraries. Series need a TMDb id, which they have if TMDb identified them.

To turn it off again, go to Dashboard → Plugins → TMDb. Jellyfin then removes the missing episodes it added.

Other providers that create missing episodes work too, such as the TheTVDB plugin's *Missing Episode Fetcher*.

Users with **Display missing episodes within seasons** enabled (Profile → Display) also see the missing episodes listed in Jellyfin. The badges don't need that setting; the highlight in episode lists does.

## Installation (plugin, recommended)

The plugin injects the script into the web client through the [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) plugin, so no files of your Jellyfin installation are modified.

1. Dashboard → Plugins → Repositories → add both:
   - `https://www.iamparadox.dev/jellyfin/plugins/manifest.json`
   - `https://github.com/M0l0k0plv5/jellyfin-season-badge/releases/latest/download/manifest.json`
2. Catalog → install **File Transformation** and **Season Badge**.
3. Restart Jellyfin and hard-refresh your browser (`Ctrl+Shift+R`).

### Settings

Dashboard → Plugins → Season Badge:

- badges on season posters, series posters, or both
- show badges in all apps (experimental, see below)
- count specials in series badges
- only show badges when episodes are missing
- grace period: days after the air date before an episode counts as missing (default 2)
- highlight missing episodes in episode lists
- badge position and colors
- enable or disable per TV library
- exclude individual series (e.g. shows you only want one season of)
- Sonarr URL and API key (optional, see below)

Saved changes reach open web clients within about 30 seconds, no reload needed.

### Badges in all apps (experimental)

Normally the badges are added by a script, so only the web client shows them. With **Show badges in all apps** the server draws them into the series and season posters it sends, so TV and phone apps show them too. Your image files stay unchanged; the drawn posters are kept in Jellyfin's cache folder, which Jellyfin tidies up itself.

- Apps show a changed badge once they load the library again.
- The counts cover the whole library, not just what a user may see.
- Drawn badges can't move out of the way of other overlays.

### Incomplete series overview

Dashboard → **Incomplete Series** (sidebar, under Plugins) lists every series with missing aired episodes and the affected seasons. Expand a series to see each missing episode (`S02E05 - Title (air date)`), copy the list, or export everything as CSV. Sort by most missing, least complete or name, filter by title or by continuing/ended series, and click **Ignore** to exclude a series.

![Incomplete Series page](docs/incomplete.png)

### Sonarr

Enter your Sonarr URL (e.g. `http://localhost:8989`, include a URL base like `/sonarr` if you use one) and API key (Sonarr: Settings → General) in the plugin settings and click **Test connection**. The Incomplete Series page then shows **Search in Sonarr** next to each series: Jellyfin asks Sonarr to search for exactly the missing aired episodes. The API key stays on the server and only admins can use the button.

Series are matched by their TheTVDB id, episodes by season and episode number. Series that aren't in Sonarr, or that Sonarr numbers differently (e.g. absolute numbering for anime), are reported instead of searched.

## Installation (script only)

No plugin, no settings: paste [`season-badge.js`](season-badge.js) into the [JavaScript Injector](https://github.com/n00bcodr/Jellyfin-JavaScript-Injector) plugin and hard-refresh your browser. Don't use both methods at the same time.

## How it works

With the plugin, the web client sends the ids of all visible season and series posters to the server in one request (`GET /SeasonBadge/Stats`). The server counts per season and series:

- **have** — episodes with a file on disk
- **total** — have + missing episodes that have already aired

Counts are cached on the server and refreshed automatically when episodes, seasons or series change. In script-only mode the browser fetches each series' episodes itself.

A complete badge is only shown if a missing episode would be noticed: the library has missing episodes, or Jellyfin's TMDb plugin looks for them and the series has a TMDb id. Script-only mode checks whether the server knows any missing episode at all.

The plugin only reads your library. It changes the TMDb plugin's settings only when you click **Turn on**, and the only thing it sends anywhere is the optional Sonarr search you start yourself.

## Troubleshooting

- **No badges on complete series:** Jellyfin doesn't know about missing episodes there. See [Missing episodes](#missing-episodes); the series may also lack a TMDb id.
- **No badges at all:** make sure File Transformation is installed and the *Season Badge Startup* task ran (Dashboard → Scheduled Tasks). Then open the browser console (`F12`) and look for `[season-badge]` messages.
- **Badges gone after a Jellyfin update:** the web client's markup may have changed. Please open an issue with your Jellyfin version.

## Limitations

- Other apps than the web client show badges only with the experimental setting above.
- Episodes without an air date are treated as unaired.
- Air dates have no time of day. With the grace period set to 0, an episode airing tonight counts as missing from midnight UTC.
- The missing-episode highlight needs a browser with CSS `:has()` and `color-mix()` support (all current browsers).

## Development

```sh
npm install && npm test                            # web client tests (Node 22+)
dotnet test tests/Jellyfin.Plugin.SeasonBadge.Tests # counting and Sonarr client tests
dotnet build src/Jellyfin.Plugin.SeasonBadge
./release.sh 1.2.3                                 # run all checks, build and publish a GitHub release (needs the .NET 10 SDK and gh)
```

`release.sh` runs both test suites and builds against Jellyfin 12.0 and the latest 12.x before it tags anything.

## License

MIT. The digits drawn into posters are outlines from [Inter](https://github.com/rsms/inter), SIL Open Font License 1.1.
