# Packaging & updates

Shrike is packaged for Windows with [Velopack](https://velopack.io). A build produces an installer
(`Setup.exe`), a portable zip, and a release feed. Updates are **notification-only** (the app tells
you a newer version exists and the About window can apply it, but launch never auto-updates), and
builds are **not code-signed** yet. This mirrors sprig's setup.

## Prerequisites

- .NET 10 SDK
- The `vpk` CLI, matching the `Velopack` NuGet version referenced by `Shrike.App` (currently 1.2.0):
  ```sh
  dotnet tool install -g vpk
  ```

## Build a release

From the repo root, publish the app self-contained, fetch its ffmpeg, and pack it:

```sh
dotnet publish src/Shrike.App/Shrike.App.csproj -c Release -r win-x64 --self-contained true -o ./publish
pwsh tools/fetch-ffmpeg.ps1 -OutDir publish -Arch x64

vpk pack --packId Shrike --packVersion 0.1.0 --packDir ./publish \
  --mainExe shrike.exe --packTitle Shrike --icon src/Shrike.App/Assets/shrike.ico -o ./feed
```

`./feed` then contains `Shrike-win-Setup.exe`, `Shrike-<version>-full.nupkg`, a portable zip, and a
`RELEASES` index. Packing a later `--packVersion` into the same `-o` directory appends to the feed
and generates a delta.

### Windows on ARM64

Shrike ships two Windows builds: **x64** on Velopack's default `win` channel and **native ARM64** on the
`win-arm64` channel. For ARM64, publish with `-r win-arm64`, fetch with `-Arch arm64`, and add
`--runtime win-arm64 --channel win-arm64` to `vpk pack`; the outputs then carry the channel
(`Shrike-win-arm64-Setup.exe`, `releases.win-arm64.json`, ...). Every in-process native dependency
(Avalonia/Skia/HarfBuzz, Velopack) has win-arm64 binaries. An install updates from the channel it was
packed on, so an ARM64 install stays ARM64 and an x64 one stays x64; an x64 copy on an ARM64 PC offers
**Switch to the ARM64 build** under Settings → About (`UpdateChecker.CheckNativeBuildAsync`), and About
shows the build's architecture, flagging emulation (`BuildIdentity`).

The Whisper caption engine is still the x64 build (whisper.cpp publishes no Windows ARM64 binary); it runs
as its own process, so on ARM64 it runs under emulation without affecting the app.

> `vpk` verifies that `VelopackApp.Build().Run()` is the first meaningful call in `Program.Main` — the
> hook handles the install/update lifecycle and must stay first. Shrike's hook also re-asserts the
> autostart entry on update (`OnAfterUpdateFastCallback`), so the login `Run` key follows the new
> version rather than pointing at the old one.

**Publish config.** `Shrike.App.csproj` sets `PublishReadyToRun` so the cold path is pre-JITted.
Trimming is deliberately **off** — Avalonia leans on reflection, and the startup-budget win from R2R
alone is enough without risking a trimmed-away type at runtime.

### ffmpeg

Recording/export need ffmpeg, bundled next to `shrike.exe` (where `Shrike.Core.Recording.Ffmpeg.Locate()`
finds it first). [`tools/fetch-ffmpeg.ps1`](../tools/fetch-ffmpeg.ps1) downloads a **pinned, hash-verified**
prebuilt GPL ffmpeg for the build's architecture (`-Arch x64|arm64`) and drops `ffmpeg.exe` into the
publish folder; the release workflow runs it before `vpk pack`. x64 is Gyan's 7.1 full build; ARM64 is a
BtbN `winarm64` GPL build (Gyan has no ARM64 build; it has no NVENC/QSV, so ARM64 exports use native
libx264/libx265), pinned to a **month-end** autobuild because BtbN prunes
its dailies. The script refuses an exe whose PE machine type doesn't match `-Arch`, so the ARM64 package
can't carry an emulated ffmpeg. A pinned prebuilt (not a source build) is the reliable path in GitHub
Actions — to update, change a pin's URL, run once with its `Sha256` empty to print the new hash, paste it
in, and commit.

Hardware encoders are chosen at export time by `HardwareEncoders.Best`, which confirms each candidate
(QSV → NVENC → AMF) with a one-frame test encode: `ffmpeg -encoders` lists every encoder the build was
compiled with, not what the machine's GPU can run.

The pins are **full static** builds (~90–150 MB), larger than the ~30–50 MB "lean" target. Because the locator
only needs *an* `ffmpeg.exe` at that path, a hand-built lean exe can later be dropped there with no code
change — the fetch script just automates the reproducible CI download in the meantime. The GPL licence +
written-offer notices required by redistribution ship alongside. A dev machine can instead use a copy in
`%LOCALAPPDATA%\Shrike\ffmpeg` (or a `SHRIKE_FFMPEG` override) with no bundling step.

### Icon

All raster icon assets are generated from the single source-of-truth [`shrike.svg`](../shrike.svg) by
[`tools/gen-icons.ps1`](../tools/gen-icons.ps1) (a small SVG→PNG/ICO tool under `tools/IconGen`):
`src/Shrike.App/Assets/shrike.ico` (the `.exe`/`vpk --icon` icon), `Assets/icon.png` (256px), and
`landing-icon.png` (512px, the README header). Re-run it after editing the SVG and commit the assets.

## Install

The primary install path is the PowerShell one-liner ([`install.ps1`](../install.ps1) at the repo root):

```powershell
irm https://raw.githubusercontent.com/ArcticGizmo/shrike/main/install.ps1 | iex
```

It resolves the latest GitHub release, fetches `SHA256SUMS.txt` + the installer for the machine's own
architecture (`Shrike-win-arm64-Setup.exe` on ARM64, read from the registry since an emulated PowerShell
reports x64; `Shrike-win-Setup.exe` otherwise, or for an older release with no ARM64 build), verifies the
installer against the manifest (deleting it rather than running it on any mismatch), then hands off to
Velopack's setup. Downloading via PowerShell rather than a browser skips the mark-of-the-web, so it avoids
the SmartScreen "unknown publisher" dialog an unsigned browser download hits. Pin a version with
`$env:SHRIKE_VERSION = '0.1.0'` before the pipe, a fork with `$env:SHRIKE_REPO`, or force a build with
`$env:SHRIKE_ARCH = 'x64'` (or `arm64`).

> **`install.ps1` must stay pure ASCII** (no BOM) — Windows PowerShell 5.1 decodes it as the system
> codepage, and a stray non-ASCII dash/quote silently terminates a string.

`Setup.exe` itself installs per-user to `%LocalAppData%\Shrike` (no admin needed) with Start Menu + Desktop
shortcuts. `--silent` installs without UI. Uninstall via `%LocalAppData%\Shrike\Update.exe --uninstall`
(or Add/Remove Programs).

## Cutting a release (CI)

[`.github/workflows/release.yml`](../.github/workflows/release.yml) is triggered by **pushing a `v*` tag**.
A `build` matrix runs one leg per architecture on a runner of that architecture (x64 on `windows-latest`,
ARM64 on `windows-11-arm`): each derives the version from the tag, publishes, fetches its own ffmpeg, and
`vpk pack`s on its channel. A final `release` job runs only if both legs succeed: it flattens their outputs
(refusing duplicate names), requires both `Shrike-win-Setup.exe` and `Shrike-win-arm64-Setup.exe`,
generates `SHA256SUMS.txt` and checks both installers against it, and creates the GitHub Release with
both Velopack feeds attached. Keep the pushed tag and the csproj `<Version>` in step.

## Updates

On launch the app runs a **notify-only** check (`UpdateChecker`, background, swallows all failures) and
shows a dismissible toast if a newer release exists. The **About** window (tray → *About Shrike…*)
shows the installed version, the embedded changelog, and a **Check for updates** → **Install & restart**
path that applies an available release.

- The feed defaults to Shrike's GitHub Releases (`UpdateChecker.DefaultFeedUrl`). **TODO(release):**
  point it at the real repo once it exists.
- `SHRIKE_UPDATE_FEED` (a directory path or URL) overrides the feed — handy for testing an update flow
  against a local `./feed` folder without publishing:
  ```sh
  SHRIKE_UPDATE_FEED=./feed "%LocalAppData%\Shrike\current\shrike.exe"
  ```
- If the app wasn't installed via Velopack (e.g. run from the build output), the check is a no-op —
  no network call.

## Changelog

`CHANGELOG.md` (repo root, [Keep a Changelog](https://keepachangelog.com/) format) is **embedded** into
the app (resource `CHANGELOG.md`) at build time and shown by the About window.

## Not yet done (future)

- **Create the GitHub repo** — no git remote is configured yet. Once it exists, replace the
  `TODO(release)` placeholder in `UpdateChecker.DefaultFeedUrl` and confirm the `ArcticGizmo/shrike`
  slug in `install.ps1` / `release.yml`.
- **Code signing** — `vpk pack` warns that files are unsigned; add `--signParams` once a cert exists.
- **A truly lean ffmpeg** — swap the ~150 MB pinned prebuilt for a ~30–50 MB custom build dropped at the
  same path, if bundle size becomes a concern.
