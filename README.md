# TileView

A Windows wall-display app that shows several web pages in a grid. Each tile is a real
WebView2 (Edge/Chromium) browser, so there are **no iframe restrictions**. It works with
pages that send `X-Frame-Options` / CSP `frame-ancestors`.

## Features

- Grid up to 10 × 10. A tile can **span** several rows or columns.
- A **title bar on every tile**, with optional per-tile colors. You can also give each page
  its own title, shown as "Tile — Page (2/3)".
- **Everything is edited in the UI.** You never touch JSON (it's saved automatically).
  - **Edit mode** (Ctrl+E): empty cells show "+ Add tile", and tiles get ✎ edit / ✕ remove buttons.
  - Right-click a title bar: Edit, Reload, Next page, Zoom in/out/reset, Open in browser, Maximize, Remove.
- **Solo audio:** every tile starts muted. Click a tile's 🔇 speaker button to hear only that tile; all others stay muted. Click 🔊 again (or Ctrl+M) to mute everything. A muted tile that is playing sound shows its speaker in yellow. The choice is remembered.
- Per tile: rotating between several URLs and an auto-refresh interval.
- **Scaling per tile:** *Fit width* (default) lays the page out as if on a screen N px wide (1280 by default) and scales it to the tile, so there's no horizontal scroll. *Fit whole page* also shrinks it until the full height fits, so there's no scrolling at all. *Manual zoom* runs from 25% to 500%. Scrollbars can be hidden. It re-fits automatically when the window or screen changes.
- **Show only part of a page:** right-click a tile's title bar ▸ *Show only part of the page...*, then click the
  part you want (↑/↓ choose a bigger or smaller area, Esc cancels). Only that element is shown, stretched over the
  tile; the rest of the page is hidden but keeps running, so video players, sign-in and token refresh still work.
  *Show the whole page* undoes it. It is stored per page (as a CSS selector, editable in the tile editor).
- Maximize one tile inside the window (double-click its title, or press Esc to restore).
- Fullscreen / kiosk (F11). An option starts in fullscreen.
- Dark mode, plus right-to-left (Hebrew) titles.
- **Self-healing:** a failed page shows ⚠ and retries every 30 s. A crashed page reloads. A **frozen video**
  (it was playing, then its time stopped advancing for 30 s, adjustable per tile) reloads the tile automatically.
  The check also looks inside embedded players (iframes). Hover the title to see when it last happened.
  Streams auto-start after a reload (autoplay without a click is enabled).
- Logins and cookies persist. All tiles share one browser profile.
- Windows integrated auth (Kerberos/NTLM) host allowlist, and an optional "ignore certificate errors" setting.
- Import/export a layout. Run several instances, one per screen, with `--config`.

## Build (on any Windows machine with internet)

1. Install the **.NET 8 SDK**.
2. Double-click `build.cmd`, or run:
   ```
   dotnet publish TileView.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
   ```
3. Copy `publish\TileView.exe` to the target machine. No .NET installation is needed there.

### Building on an air-gapped machine

On an online machine, run `dotnet restore -r win-x64` once. Then copy
`%UserProfile%\.nuget\packages\microsoft.web.webview2` and the .NET runtime packs to the offline
machine's NuGet folder, or set up a local NuGet folder feed. Simplest option: build online and copy only the exe.

## WebView2 runtime on the target

- Windows 10/11 and recent Windows Server builds usually have it already.
- If it's missing: install the **WebView2 Evergreen Standalone Installer** (offline .exe), **or**
  extract a **Fixed Version** runtime into a folder named `WebView2Runtime` next to `TileView.exe`.
  TileView finds it automatically.

## Files

| What | Where |
|---|---|
| Layout and settings | `%LocalAppData%\TileView\config.json` |
| Portable mode | Put an (even empty: `{}`) `tileview.json` next to the exe and it will be used instead |
| Explicit file | `TileView.exe --config D:\walls\noc-left.json` |
| Browser profile (cookies) | `%LocalAppData%\TileView\WebView2Data` |

**Video wall:** create a shortcut for each screen with its own `--config`. Move each window to its
monitor and press F11 (or tick "Start in fullscreen"). Each instance remembers its position.

## Shortcuts

| Key | Action |
|---|---|
| Ctrl+E | Edit mode on/off |
| Ctrl+N | Add tile |
| Ctrl+, | Settings |
| F11 | Fullscreen |
| Esc | Restore maximized tile / leave fullscreen |
| Ctrl+F5 | Reload all tiles |
| Ctrl+M | Mute all tiles |

## Security and privacy

- **TileView itself makes no network calls.** It has no telemetry, update checks or analytics. The only
  traffic is the pages you configure, loaded by WebView2.
- **Page scripts:** TileView runs a few small scripts inside pages: one measures the page height (for *Fit whole page*), one reads the main video's playback time (freeze watchdog), one adds styles that hide scrollbars or hide everything except the chosen element, and the element picker. They read no page data and send nothing anywhere. The selector is passed as an escaped string, so it cannot inject code.
- **WebView2 hardening:** DevTools are off, and there are no host objects or web messages, so pages
  cannot reach the app. Password and form autofill are off. SmartScreen URL lookups are off. Chromium
  background networking and hyperlink "pings" are off. Pages cannot launch external apps or custom protocols.
- **Ignore certificate errors** applies only to hosts that appear in that tile's own URLs.
- **Windows SSO:** Microsoft/Entra ID automatic sign-in is off. Kerberos/NTLM goes only to the hosts you allowlist.
- **Importing a layout** asks before accepting weaker settings (certificate errors, a different credential host list).
- **Microsoft's runtime:** the WebView2 runtime is Microsoft's. Its diagnostic data follows the Windows/Edge
  diagnostic-data policy, so set it with Group Policy if needed. The Evergreen runtime updates through Edge Update.
  On air-gapped machines neither can reach Microsoft anyway.
- **Folder permissions:** keep `TileView.exe` (and any `WebView2Runtime` folder) in a location that standard
  users can't write to, e.g. `C:\Program Files\TileView`. Otherwise someone could replace the browser binaries.
- **Cookies and sessions** are stored in `%LocalAppData%\TileView\WebView2Data`, encrypted by Windows DPAPI.
  Only the signed-in user can read them.

## Notes

- **Windows auth:** if intranet sites prompt for credentials, enter their hosts in Settings ▸
  "Windows auth hosts" (e.g. `*.corp.local,intranet`) and restart TileView.
- **Default scheme:** a URL typed without a scheme gets `https://`. Type `http://` explicitly for plain-HTTP servers.
- **Popups:** links that open a new window load inside the same tile.
- **SDK version:** the WebView2 SDK is pinned in `TileView.csproj` (1.0.2849.39). Any newer version also works.
