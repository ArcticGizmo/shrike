# Changelog

All notable changes to Shrike are recorded here, newest first. Dates are ISO-8601.

---

## [Unreleased]

- Fix: video export no longer fails over to slow software encoding on PCs without an Intel GPU (hardware encoders are now test-run before use)
- Native Windows on ARM64 build, with a native ARM64 ffmpeg
- The installer picks the ARM64 build on ARM64 PCs
- An x64 install on ARM64 can switch to the native build from Settings → About
- About shows the build's architecture and update channel, flagging emulation

---

## [v0.3.18] - 2026-12-14

- Editor eyedropper (`P`) with a magnifier loupe
- Eyedropper opens the HEX / RGB / HSL copy panel, plus "Use as drawing colour"
- Capture menu: Pick colour is now `P`, Recent captures is `R`

---

## [v0.3.17] - 2026-12-14

- Measure distance (`M` in the capture menu): on-screen pixel rulers
- Rulers snap to window and screen edges (`S` toggles)
- Shift keeps rulers straight; arrow keys nudge; Ctrl+C copies readings
- Optional Measure hotkey and `--measure` launch verb

---

## [v0.3.16] - 2026-12-11

- Ctrl+, opens Settings from the editor, capture menu and region picker
- Settings lists the Ctrl+, shortcut under Hotkeys

---

## [v0.3.15] - 2026-12-09

- Optional "Region or window" hotkey that skips the capture menu

---

## [v0.3.14] - 2026-12-07

- Capture menu opens beside the cursor, clear of the taskbar
- Copy text shows a spinner on the selection, then "Copied to clipboard"
- Toasts appear centred on the monitor you're using

---

## [v0.3.13] - 2026-12-04

- Settings split into pages with a side menu
- Settings fits short screens and scrolls
- Download progress bar while installing an update
- Save and Install buttons back in Shrike amber

---

## [v0.3.12] - 2026-12-04

- Extract text from screenshots in the editor (whole image or an area)
- Capture menu "T": copy text from a region straight to the clipboard
- Optional hotkey for copying text from a region
- Set hotkeys by pressing them instead of typing
- Update alerts arrive as Windows notifications
- Timeline close and delete buttons no longer show a blank box
- Centred labels on the changelog Close button and zoom readout

---

## [v0.3.11] - 2026-12-04

- New screenshots copy to the clipboard automatically (toggle in Settings)
- Custom colour picker, with your picked colours remembered
- Editor toolbar can dock to the left or right edge
- Large-icon option for the editor toolbar
- Settings cog in the screenshot editor
- Editor and Settings fit small screens
- Esc deselects a graphic first, then closes the editor

---

## [v0.3.10] - 2026-10-23

- Recordings no longer open with the countdown and frame

---

## [v0.3.9] - 2026-10-19

- GPU screen capture for smooth, full-frame-rate recordings

---

## [v0.3.8] - 2026-10-19

- System sound stays in sync through quiet stretches
- Smoother pointer and audio capture while recording

---

## [v0.3.7] - 2026-10-13

- Esc cancels a screenshot self-timer mid-countdown

---

## [v0.3.6] - 2026-10-12

- Export presets show their estimated file size
- Region screenshots frame the desktop as captured, not live
- Screenshot editor opens with the pen selected
- Swapped image library to close known security vulnerabilities

---

## [v0.3.5] - 2026-08-24

- Delayed region shots now let you frame the region *after* the countdown

---

## [v0.3.4] - 2026-08-20

- Slimmed the tray menu to Settings, Check for updates and Quit
- Tray menu now shows the version at the top
- About folded into Settings, with a "What's new" changelog button

---

## [v0.3.3] - 2026-08-20

- **Screenshot self-timer** — a 3, 5 or 10-second delay before the shot
- Counts down on a clean screen, so you can open a menu or tooltip first
- Redesigned capture menu, grouped into Screenshot, Record and Tools
- Chosen delay is remembered between captures

---

## [v0.3.2] - 2026-08-20

- **Auto-captions** — transcribe your recorded narration on your machine, nothing uploaded
- Captions preview live in the editor and bake into every export
- Edit the transcribed wording and delete stray lines
- Style captions — text size, colour, background box, position and width
- Install the transcription engine and language models from within the app, on demand
- Pick English or a multilingual model
- Choose which recording to caption when a clip has more than one audio source

---

## [v0.3.1] - 2026-08-20

- **Record your microphone and system sound** while capturing
- **Mic check** before recording — pick a device, watch the level, test three seconds
- Toggle mic and system sound right from the recording bar
- Recorded audio is **mixed into the export**
- **Record voiceovers** in the editor, over the playing preview
- **Layer multiple voiceover takes**
- **Re-record just a fumbled span** (punch-in)
- **Waveform lane** in the timeline editor
- **Move, crop, split and duplicate** audio clips
- Per-clip **gain, mute and A/V sync offset**
- **Hear the audio** as you scrub and play
- One unified **effects timeline** — right-click a lane to add any effect
- Mouse **spotlight** effect — a glow that follows the cursor
- Click **ripples** and **cursor visibility** are now timed effects, not clip-wide toggles
- **Drawing canvas** — add boxes, arrows, text and redaction over a time range
- Draw directly on the frame, right in the timeline editor
- **Animate a drawing** in — fade, slide or pop
- **Scroll to zoom and pan** the timeline (Ctrl / Shift + scroll)
- The time ruler is now a **draggable playhead**
- **Trim by dragging handles** on the filmstrip
- **Split a clip into multiple cut/keep segments**, each editable on its own
- Set any effect's or segment's **start and end by number**
- Properties panel is always present and **resizable**
- **Resizable preview** — drag the divider for more room to see effects
- Cursor smoothness and size now live with the cursor effect

---

## [v0.3.0] - 2026-08-18

- Timeline zoom — place, drag and resize zoom events on a clip
- Aim a zoom by dragging an aspect-locked box on the preview
- Zoom snaps to where you clicked and eases smoothly in and out
- Edit a selected zoom's amount and ease-in / ease-out in a side panel
- Zoom events show their scale and duration on the lane
- Time ruler above the timeline with round-number increments
- Hand-placed zoom events replace the old automatic auto-zoom
- Spacebar plays and pauses in the editor
- The cursor is always recorded and drawn in the editor — a single **Show cursor** toggle, per clip
- Cursor smoothing is one **Smoothness** slider, with **size** and click-**ripple** controls
- Click ripples now preview live in the editor
- Cursor look and zoom bake into every export preset
- Spotlight cursor removed from recording (returning later as an editor effect)

---

## [v0.2.0] - 2026-08-18

- Experimental smooth cursor for recordings (opt-in) — smoothed synthetic pointer with click ripples
- Auto-zoom toward clicks, tunable live in the timeline editor
- Recordings kept in a managed folder and auto-pruned (no longer lost to temp cleanup)
- Timeline: Play restarts from the start after reaching the end

---

## [v0.1.3] - 2026-08-14

- Colour pipette — sample any on-screen pixel and copy its HEX, RGB or HSL
- Show or hide the mouse cursor in recordings

---

## [v0.1.2] - 2026-08-14

- Resize and rotate shapes with handles, like the crop tool
- Resize text labels by dragging their corners
- Copy, paste and duplicate annotations (Ctrl+C / Ctrl+V / Ctrl+D)
- New-capture button in the editor to quickly grab another shot
- Single-key shortcuts for every drawing tool, shown on the icons
- Region capture: clicking bare desktop grabs just that monitor, not all of them
- Adjust the record region with handles before recording starts
- 3-2-1 countdown before recording begins
- Single recording bar from setup through to stop
- Drag the recording bar anywhere on screen
- Spotlight cursor — a glow under the mouse, on screen and in the recording
- Adjustable spotlight colour, opacity and size

---

## [v0.1.1] - 2026-08-13

- Drag handles to move or resize the editor's crop rectangle
- Start recording from the capture chooser instead of a dedicated hotkey
- Dev builds run side-by-side with an installed release, keeping their own settings

---

## [v0.1.0] - 2026-08-13

- Screen recording — capture a region to MP4 with a floating control bar and a visible frame
- Timeline editor — trim recordings and export small, Slack-sized clips (H.265, H.264, GIF, WebP)
- Copy an image or an exported clip straight into Slack, or save to disk
- Screenshot annotation — arrows, boxes, highlights, freehand, text, and movable step badges
- True redaction that destroys the covered pixels on export (not a reversible blur)
- Zoom and crop before exporting
- Recent captures — re-copy or re-open your last few shots from the tray
- Settings — rebindable hotkeys, default save folder and format, opt-in launch-at-login
- What's-new changelog after an update, and an About window with an update check
- Never switches you across virtual desktops

---

## [v0.0.1] - 2026-08-12

- Initial skeleton: tray-resident app, global hotkey, and the snappy-load budget harness

---
