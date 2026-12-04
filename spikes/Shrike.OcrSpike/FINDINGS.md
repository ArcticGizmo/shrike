# Windows.Media.Ocr spike — findings

Run from this folder after `dotnet build -c Release`:

```
bin/Release/net10.0-windows10.0.22621.0/Shrike.OcrSpike.exe languages
bin/Release/net10.0-windows10.0.22621.0/Shrike.OcrSpike.exe synthetic [--scale 2]
bin/Release/net10.0-windows10.0.22621.0/Shrike.OcrSpike.exe image <path> [--scale 2] [--lang en-GB]
```

Output (rendered test images, annotated `*.ocr.png` with word/line boxes, `*.ocr.txt`) goes to `out/` (gitignored).

## Setup

- No packages, no bundled models: the WinRT projection comes from the `net10.0-windows10.0.22621.0` TFM that `Shrike.App` and `Shrike.Capture` already use.
- Languages come from the user's installed Windows language packs (dev machine: en-GB, en-US). If none of the profile languages has OCR, `TryCreateFromUserProfileLanguages()` returns null, so the feature needs a "not available" state.
- `MaxImageDimension` is 10000 px, so even a 3× upscale of a 4K capture still fits without tiling.

## Synthetic test (1100×362, Segoe UI / Consolas, LCD-antialiased, light and dark themes)

| Scale | Light: mean / exact | Dark: mean / exact | Steady time |
|---|---|---|---|
| 1× | 68.4% / 2 of 11 | 71.5% / 3 of 11 | ~20 ms |
| 2× | 78.6% / 3 of 11 | 87.1% / 7 of 11 | ~30 ms |
| 3× | 78.6% / 4 of 11 | 87.6% / 6 of 11 | ~55 ms |

The first call takes about the same time as later ones, so there is no noticeable model-load cost.

## Observations

- **Upscaling 2× before OCR is a clear win** for UI-sized text (11–13 px): it fixes dropped symbols (`=`, `=>`, `<…>`) and most misreads. 3× adds nothing more. 9 px text stays unreliable at any scale.
- **Text detection skips some non-word tokens entirely.** In the light theme the path `C:\Users\Public\Videos\clip-0042.mp4` and the timestamp `00:02:37` get no box at any scale, while the dark theme reads them at 2×. The line of look-alike characters (`l1I| O0o rn m …`) is never detected. This happens before recognition, so preprocessing that helps recognition may not fix it. Hypothesis, not yet tested: the colour fringing from subpixel rendering on a light background.
- **Look-alike characters get swapped:** `l`→`I`/`1` (`OcrResuIt`), `$`→`S`/`5`, `#`→`*`, `B`→`8`. Fine for "copy the text out of the screenshot"; risky for code, IDs and amounts.
- **Spacing around punctuation is noisy** (`items .Where`, `. Sum`), and adjacent words sometimes merge (`foxjumps`).
- There are no per-word confidence scores; you get only text, word boxes and an overall `TextAngle`.

## Still to try

- Real Shrike captures (`image <path>`), including high-DPI and dark-mode apps.
- Grayscale vs LCD antialiasing, to test the detection-drop hypothesis.
- Simple preprocessing before OCR: invert light themes to dark, contrast stretch.
- Comparing the same images against PaddleOCR (ONNX) if the detection drops still show up on real captures.
