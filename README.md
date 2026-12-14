<h1 align="center">Shrike</h1>
<p align="center">
 <img src="./landing-icon.png" width="150"  />
</p>

<p align="center">
<strong>A snappy, tray-resident replacement for the Windows Snipping Tool.</strong>
</p>

<br>

Shrike lives in your system tray and pops open the instant you press its hotkey. Grab a screenshot,
mark it up, or record a slice of your screen and trim it down to something small enough to drop into
Slack — all without a main window getting in your way, and **without ever throwing you across virtual
desktops**.

## What it does

- **Fast screenshots** — region, window, or whole-monitor, from one hotkey.
- **Real annotation** — arrows, boxes, highlights, freehand, text, and numbered step badges you can
  move around after placing. Zoom and crop before you export.
- **True redaction** — black out the sensitive bits and the exported image carries *no* recoverable
  trace of what was underneath (not a blur you can reverse).
- **Screen recording** — record a region to a video, with a floating control bar and a clear frame
  around exactly what's being captured.
- **Trim and shrink** — cut the dead bits on a simple timeline, then export with a preset: *Slack-small*
  for a tiny clip, *Balanced*, *Most-compatible*, or GIF / animated WebP. A live size estimate shows
  the footprint before you commit.
- **Measure on screen** — drag rulers across the screen to see how far apart things are, in pixels, with
  a magnifier for pixel-exact ends. Ends snap to window and screen edges, so a window's width or the gap
  between two windows is one drag. Draw as many as you like and copy the readings.
- **Copy straight into Slack** — copy an image or the exported clip as a file and paste it right in, or
  save it to disk.
- **Recent captures** — the last few shots are one click away from the tray or the editor's filmstrip,
  so you never lose one.
- **Yours to configure** — rebindable hotkeys, a default save folder and format, and an opt-in
  launch-at-login toggle.

## Install

Windows 10 or 11 (64-bit). Open PowerShell and run:

```powershell
irm https://raw.githubusercontent.com/ArcticGizmo/shrike/main/install.ps1 | iex
```

It installs per-user (no admin needed) and starts Shrike in the tray. Installing this way verifies the
download and sidesteps the SmartScreen "unknown publisher" prompt. Updates from then on are in-app.

## Using Shrike

Shrike has no main window — it's the amber-and-navy bird in your system tray.

- **Capture** — press `Alt+Shift+Q` (or click the tray icon) to open the chooser, then pick a region,
  window, or monitor. Your shot opens in the editor.
- **Annotate & export** — use the toolbar to mark it up, redact, crop, or zoom; then **copy** it or
  **save** it (PNG / JPG / WebP).
- **Record** — open the chooser (`Alt+Shift+Q` or the tray icon) and pick *Record region* (or use
  *Record region* in the tray), drag out the area, and use the control bar to pause or stop. On stop it
  opens the timeline editor: scrub, set in/out, cut a section, then **Export** with a preset and **Save**
  or **Copy file** to paste into Slack.
- **Measure** — open the chooser and pick *Measure distance* (`M`). Drag between two points to draw a
  ruler; hold `Shift` to keep it straight, drag an end to adjust it, nudge the selected end with the arrow
  keys, right-click or `Del` to remove one, `Ctrl+C` to copy every reading, and `Esc` when you're done.
  Hold `Ctrl` to start a new ruler from another ruler's end. Ends snap to nearby window and screen edges
  (a dashed guide shows the edge); press `S` to turn snapping off or back on.
- **Recent** — re-copy or re-open your last few captures from the tray's **Recent** menu or the
  editor's filmstrip.
- **Settings** — tray → **Settings…** to rebind hotkeys, set your save folder/format, or turn on
  launch-at-login.
- **About & updates** — tray → **About Shrike…** shows the version and changelog and checks for updates.

Everything obeys one rule: whatever Shrike shows appears on the desktop you're already looking at — it
never switches you to another virtual desktop.

## Building from source

Shrike is built on [Avalonia](https://avaloniaui.net/) (.NET 10) and is a sibling to
[`sprig`](../sprig).

```
src/Shrike.Core/   # capture, encoding, annotation model, storage — no UI deps
src/Shrike.App/    # Avalonia UI: tray, overlay, editors
tools/             # icon generator, ffmpeg fetch
tests/Shrike.Tests/
```

```
run.bat                    # or: dotnet run --project src\Shrike.App
dotnet test                # run the test suite
```

A `run.bat` (Debug) build runs as a **dev instance**: it keeps its settings in
`%APPDATA%\Shrike (Dev)` and namespaces its single-instance mutex, IPC pipe, autostart entry, and tray
tooltip with ` (Dev)`, so it runs fully side-by-side with an installed release without touching its data.
Isolation is a runtime concern only — there is no separate dev installer; the release installs to
`%LocalAppData%\Shrike` as usual. `AppProfile` (in `Shrike.Core`) is the single switch, and
`SHRIKE_DEV=1` / `SHRIKE_DEV=0` forces the profile on or off for a Release build without a rebuild.

Packaging and release details are in [`docs/packaging.md`](docs/packaging.md); the full design and
phased plan live in [`docs/design.md`](docs/design.md) and
[`docs/implementation-plan.md`](docs/implementation-plan.md).
