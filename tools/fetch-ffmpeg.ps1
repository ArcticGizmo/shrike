<#
.SYNOPSIS
    Fetches the ffmpeg.exe that Shrike bundles for recording/export.

.DESCRIPTION
    Downloads a pinned, prebuilt GPL ffmpeg for the given architecture, verifies its SHA-256, and drops
    ffmpeg.exe into the output folder (default: the publish folder, next to shrike.exe, where
    Shrike.Core.Recording.Ffmpeg.Locate() finds it first). The release workflow calls this before `vpk pack`
    so ffmpeg ships inside the package - the x64 package gets the x64 ffmpeg, the ARM64 package a native
    ARM64 one, so an ARM64 PC never runs either under emulation.

    Why a pinned prebuilt rather than building from source: it is the reliable, fast path in GitHub Actions
    (a source build of ffmpeg on a runner is slow and brittle). To update a pin, change its URL, run this
    once with that pin's Sha256 empty to print the new hash, paste it in, and commit.

    Leanness note: the pinned builds are full static ffmpegs (~130-180 MB) - larger than the ~30-50 MB
    "lean" target. Because the locator only needs *an* ffmpeg.exe at this path, you can later drop a
    hand-built lean exe here instead with no code change; this script just automates the reproducible fetch.

    KEEP THIS FILE PURE ASCII (no BOM) so Windows PowerShell 5.1 parses it correctly.

.PARAMETER OutDir
    Where ffmpeg.exe is written. Defaults to ./publish.

.PARAMETER Arch
    x64 (default) or arm64: the architecture of the Shrike build ffmpeg ships with.
#>
param(
    [string] $OutDir = 'publish',
    [ValidateSet('x64', 'arm64')]
    [string] $Arch = 'x64'
)

$ErrorActionPreference = 'Stop'

# --- The pins (bump these to update) -------------------------------------------------------------------
$Pins = @{
    # GyanD/codexffmpeg: versioned GPL "full" build (static single exe; libx264/libx265, the qsv/nvenc/amf
    # hardware encoders, and the gif/webp/mp4 muxers Shrike uses). x64 only - Gyan publishes no ARM64 build.
    x64   = @{
        Url    = 'https://github.com/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-full_build.zip'
        Sha256 = 'fa074a46b7bb862e37aa27ccd0522d22a1fe90aec3a950c8e0c0c8622e0a03d1'
    }
    # BtbN/FFmpeg-Builds: the native Windows ARM64 GPL static build (libx264/libx265, Media Foundation, the
    # same gif/webp/mp4 muxers). It has NO nvenc/qsv encoders, so ARM64 exports encode in software (natively).
    # BtbN prunes its daily autobuilds but keeps every month-end one, so pin a month-end tag - a daily one
    # would 404 within weeks.
    arm64 = @{
        Url    = 'https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-11-30-12-45/ffmpeg-n8.1.3-1018-g945159fc5b-winarm64-gpl-8.1.zip'
        Sha256 = '2c33782b84f6f6693a6a850a0905cfe570cc49016514c72c4c20b71ae52bfdd8'
    }
}

# -------------------------------------------------------------------------------------------------------

$pin = $Pins[$Arch]
$Url = $pin.Url
$Sha256 = $pin.Sha256

try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }

$work = Join-Path ([System.IO.Path]::GetTempPath()) ("shrike-ffmpeg-" + [guid]::NewGuid().ToString('N').Substring(0, 12))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $zip = Join-Path $work 'ffmpeg.zip'
    Write-Host "Downloading ffmpeg ($Arch) from $Url ..."
    Invoke-WebRequest -Uri $Url -OutFile $zip -UseBasicParsing

    $got = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    if ([string]::IsNullOrWhiteSpace($Sha256)) {
        Write-Warning "No SHA-256 pinned for $Arch. Downloaded zip hash is:`n  $got`nPaste that into its pin in this script and re-run to enforce it."
    }
    elseif ($got -ne $Sha256.ToLowerInvariant()) {
        throw "ffmpeg ($Arch) zip SHA-256 mismatch.`n  expected $($Sha256.ToLowerInvariant())`n  actual   $got`nRefusing to use it."
    }
    else {
        Write-Host "  SHA-256 verified  $got"
    }

    Expand-Archive -LiteralPath $zip -DestinationPath $work -Force

    $exe = Get-ChildItem -Path $work -Recurse -Filter 'ffmpeg.exe' | Select-Object -First 1
    if (-not $exe) { throw 'ffmpeg.exe not found inside the downloaded archive.' }

    # Refuse an exe of the wrong architecture rather than ship one that silently runs emulated (or not at
    # all). The PE header's Machine field: 0x8664 = x64, 0xAA64 = ARM64.
    $want = @{ x64 = 0x8664; arm64 = 0xAA64 }[$Arch]
    $fs = [System.IO.File]::OpenRead($exe.FullName)
    try {
        $br = [System.IO.BinaryReader]::new($fs)
        $fs.Position = 0x3C
        $fs.Position = $br.ReadInt32() + 4
        $machine = $br.ReadUInt16()
    }
    finally { $fs.Dispose() }
    if ($machine -ne $want) {
        throw ("ffmpeg.exe in the $Arch archive is machine type 0x{0:X4}, expected 0x{1:X4}." -f $machine, $want)
    }

    $dest = if ([System.IO.Path]::IsPathRooted($OutDir)) { $OutDir } else { Join-Path (Get-Location) $OutDir }
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    $target = Join-Path $dest 'ffmpeg.exe'
    Copy-Item -LiteralPath $exe.FullName -Destination $target -Force

    $mb = [math]::Round((Get-Item -LiteralPath $target).Length / 1MB, 1)
    Write-Host "ffmpeg.exe ($Arch, $mb MB) -> $target"
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
