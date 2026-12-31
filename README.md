<p align="center">
  <img src="docs/icon.png" width="64" alt="Time Zone Changer icon">
</p>

<h1 align="center">Time Zone Changer</h1>

<p align="center">
  A small Windows 11 app for viewing and switching the system time zone, with a DPI-aware system tray icon and a resizable floating "home clock" that keeps showing your home time.
</p>

<p align="center">
  <img src="docs/main-window.png" width="460" alt="Main window">
</p>

## Features

- **See the current time zone**: name, ID, UTC offset, daylight saving status, a live clock, and a warning if Windows *"Set time zone automatically"* is turned on (with a one-click option to disable it).
- **Change it quickly**:
  - Smart multi-word search across city names, Windows IDs, standard/daylight names, abbreviations (`PST`, `EST`, `JST`, `SGT`, `IST`, etc.), IANA names (`Asia/Tokyo`, `America/Los_Angeles`), and active/base UTC offsets (`+9`, `-07`, `UTC+8`).
  - Keyboard-first flow: use `Up`/`Down` from the search box, `Enter` to apply, `Esc` to clear or hide to the tray.
  - Pin favourite zones and set any selected zone as your home zone directly from the list.
- **System tray icon**
  - Right-click to switch between pinned zones, your 8 most recent zones, or back to your home zone.
  - Middle-click to quick-toggle between your home zone and your most recent other zone.
  - Closing the window keeps the app running in the tray.
- **Home clock**: pick a "home" time zone that doesn't change when the system zone does.
  - The tray icon renders the home time as crisp live digits at your display's DPI — blue when at home, amber when your system zone differs from home.
  - Hovering over it shows both the system time and the home time.
  - Supports both 24-hour and 12-hour formats.
  - <img src="docs/tray-icon.png" width="220" alt="Tray icon showing home time">
- **Floating home clock**: optional, DPI-aware, always on top (stays out of the way of fullscreen apps and menus), drag to move, drag the edges to resize.
  - The text adapts with the window size so it stays readable, from a tiny `09:41` up to the time, full date, and time zone details.
  - Right-click for **Lock position & size**, **12-hour format**, **Theme** (Auto match taskbar / Dark / Light), **Opacity**, and **Reset size**.
  - Persists position even when placed directly on the taskbar, and automatically recovers if a secondary monitor is disconnected.
  - <img src="docs/floating-clock-sizes.png" width="640" alt="Floating clock at different sizes">
- **No UAC prompt by default**: runs as a standard user (`asInvoker`) since default Windows 10/11 grants users time-zone permission; automatically falls back to elevated `tzutil.exe` only on policy-restricted machines.
- **Start with Windows**: starts in the tray at logon via the standard per-user `Run` registry key (and automatically migrates away from the older v1.2 Task Scheduler task if present).
- **CLI automation**: run `TimeZoneChanger.exe /set "Tokyo Standard Time"` or `TimeZoneChanger.exe /home` from scripts or hotkeys; any running tray instance stays in sync automatically.
- **Single exe**, no installer, no dependencies. Uses the .NET Framework 4.8 included with Windows 10/11.
- **Stays in sync** when the time zone is changed externally or after waking from sleep.

## Download

Get `TimeZoneChanger.exe` from the [Releases](../../releases) page and run it. No installer or admin prompt is needed on default Windows 10/11 setups (if your organization restricts time zone changes via Group Policy, the app prompts for elevation only when applying a change).

## Build from source

You don't need Visual Studio. The build uses the C# compiler that comes with Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This creates `TimeZoneChanger.exe` in the repository root. If `src\app.ico` is missing (or `-RebuildIcon` is passed), the script generates it first. Add `-Version 1.3.0` to stamp a version number into the exe and manifest.

## Releasing

Releases are built automatically by GitHub Actions ([`.github/workflows/release.yml`](.github/workflows/release.yml)). Push a tag that starts with `v`:

```powershell
git tag v1.3.0
git push origin v1.3.0
```

The workflow then:
- builds the exe on `windows-latest` with the tag's version stamped into it,
- verifies `ProductVersion` and creates a SHA-256 checksum,
- creates a GitHub Release with `TimeZoneChanger.exe`, the checksum, and automatically generated release notes.

Tags with a hyphen, such as `v1.3.0-beta`, are published as pre-releases. Pull requests and pushes to `main` also run a CI build check without publishing a release.

## Usage tips

| Action | How |
|---|---|
| Open the main window | Left-click the tray icon, or double-click the floating clock |
| Quick-switch time zone | Right-click the tray icon, then pick a pinned or recent zone |
| Toggle Home / last zone | Middle-click the tray icon |
| Move / resize the floating clock | Drag it to move; drag an edge or corner to resize |
| Floating clock options | Right-click it: Lock, 12-hour, Theme, Opacity, Reset size, Hide |
| Switch via CLI / script | `TimeZoneChanger.exe /set "Tokyo Standard Time"` or `/home` |
| Quit | Right-click the tray icon, then **Exit** |

**Showing only your home time on the taskbar:** turn off the Windows clock under *Settings → Time & language → Date & time → Show time and date in the System tray* (on recent Windows 11 builds), then turn on the floating home clock and place it on or near the taskbar.

> Windows has one system time zone, and the taskbar clock always follows it. That's why this app has a separate home clock.

## How it works

- The time zone is changed with the built-in `tzutil.exe /s "<Zone ID>"` (without elevation first, with automatic UAC fallback if restricted).
- Settings are stored atomically in `%APPDATA%\TimeZoneChanger\` (`settings.ini`, `recent.txt`).
- "Start with Windows" uses `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` with `/tray`.
- The app manifest declares `asInvoker`, `PerMonitorV2` DPI awareness, and Common Controls v6 visual styles.

## Project layout

```
src/Program.cs           Entry point, single-instance handoff, CLI (/tray, /set, /home)
src/MainForm.cs          Main window, tray icon & menu, keyboard search, system event sync
src/HomeClockWindow.cs   DPI-aware floating home clock (themes, lock, cached adaptive layout)
src/TimeZoneHelper.cs    Smart search, formatting, auto-TZ check, safe tzutil runner
src/Settings.cs          Atomic settings.ini and recent.txt persistence
src/StartupManager.cs    HKCU Run startup management & v1.2 Task Scheduler migration
src/Native.cs            Win32 / DWM / DPI / fullscreen detection interop
src/AssemblyInfo.cs      Assembly metadata stamped by build.ps1
src/app.manifest         asInvoker, PerMonitorV2 DPI awareness, Common Controls v6
src/app.ico              App icon (generated by build.ps1)
build.ps1                Build script (uses the C# compiler included with Windows)
.github/workflows/       CI: build verification on PR/main and GitHub Releases on v* tags
legacy/                  Original PowerShell version (TimeZoneChanger.ps1 + .bat launcher)
docs/                    Screenshots
```

## Requirements

- Windows 10 or 11
- .NET Framework 4.8 (included with Windows)

## License

[MIT](LICENSE) © 2026 Yaofeng Wang
