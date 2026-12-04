using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

// Usage:
//   languages                                  list OCR languages installed on this machine
//   image <path> [--lang en-US] [--scale 2] [--runs 3]
//                                              OCR an image, print lines + boxes, write an annotated PNG to out/
//   synthetic [--lang en-US] [--scale 2]       render known screenshot-like text, OCR it, score accuracy per line

var cmd = args.Length > 0 ? args[0] : "";
var lang = Opt(args, "--lang");
var scale = double.Parse(Opt(args, "--scale") ?? "1");
var runs = int.Parse(Opt(args, "--runs") ?? "3");
var outDir = Path.Combine(ProjectDir(), "out");
Directory.CreateDirectory(outDir);

switch (cmd)
{
    case "languages":
        ListLanguages();
        break;
    case "image" when args.Length > 1:
        await RunImage(args[1], lang, scale, runs, outDir);
        break;
    case "synthetic":
        await RunSynthetic(lang, scale, outDir);
        break;
    default:
        Console.WriteLine("usage: languages | image <path> [--lang tag] [--scale n] [--runs n] | synthetic [--lang tag] [--scale n]");
        return 1;
}
return 0;

static void ListLanguages()
{
    Console.WriteLine($"MaxImageDimension: {OcrEngine.MaxImageDimension}");
    Console.WriteLine("Available OCR languages:");
    foreach (var l in OcrEngine.AvailableRecognizerLanguages)
        Console.WriteLine($"  {l.LanguageTag,-10} {l.DisplayName}");
    var fromProfile = OcrEngine.TryCreateFromUserProfileLanguages();
    Console.WriteLine($"User-profile engine: {fromProfile?.RecognizerLanguage.LanguageTag ?? "(none — no OCR-capable language pack)"}");
}

static async Task RunImage(string path, string? lang, double scale, int runs, string outDir)
{
    var engine = CreateEngine(lang);
    var bitmap = await LoadAsync(path, scale);
    Console.WriteLine($"{Path.GetFileName(path)}: {bitmap.PixelWidth}x{bitmap.PixelHeight} (scale {scale}), engine {engine.RecognizerLanguage.LanguageTag}");

    // The first call pays for model load, so it is reported apart from steady-state timings.
    var (result, firstMs, steadyMs) = await TimeRecognize(engine, bitmap, runs);
    Console.WriteLine($"first {firstMs:F0} ms, steady {steadyMs:F0} ms, {result.Lines.Count} lines, angle {result.TextAngle?.ToString("F1") ?? "n/a"}");
    Console.WriteLine();

    var text = new StringBuilder();
    foreach (var line in result.Lines)
    {
        var r = LineRect(line, scale);
        Console.WriteLine($"[{r.Left,5:F0},{r.Top,5:F0} {r.Width,4:F0}x{r.Height,-3:F0}] {line.Text}");
        text.AppendLine(line.Text);
    }

    var stem = Path.GetFileNameWithoutExtension(path);
    File.WriteAllText(Path.Combine(outDir, $"{stem}.ocr.txt"), text.ToString());
    Annotate(path, result, scale, Path.Combine(outDir, $"{stem}.ocr.png"));
    Console.WriteLine();
    Console.WriteLine($"wrote {Path.Combine(outDir, stem)}.ocr.txt / .ocr.png");
}

static async Task RunSynthetic(string? lang, double scale, string outDir)
{
    var engine = CreateEngine(lang);
    Console.WriteLine($"engine {engine.RecognizerLanguage.LanguageTag}, scale {scale}");

    Sample[] samples =
    [
        new("Segoe UI", 12, "File  Edit  Selection  View  Go  Run  Terminal  Help"),
        new("Segoe UI", 12, @"Recording saved to C:\Users\Public\Videos\clip-0042.mp4"),
        new("Segoe UI", 12, "Invoice #A-1043   Total: $1,284.50   Due: 2026-12-31"),
        new("Segoe UI", 14, "Export complete: 1920 x 1080 @ 60 fps, 00:02:37"),
        new("Consolas", 13, "public static async Task<OcrResult> RecognizeAsync(SoftwareBitmap bitmap)"),
        new("Consolas", 13, "var total = items.Where(i => i.Price > 9.99m).Sum(i => i.Qty);"),
        new("Consolas", 14, "l1I| O0o rn m cl d vv w 5S 8B"),
        new("Segoe UI", 9, "The quick brown fox jumps over the lazy dog 0123456789"),
        new("Segoe UI", 11, "The quick brown fox jumps over the lazy dog 0123456789"),
        new("Segoe UI", 16, "The quick brown fox jumps over the lazy dog 0123456789"),
        new("Segoe UI", 24, "The quick brown fox jumps over the lazy dog 0123456789"),
    ];
    Theme[] themes =
    [
        new("light", new SKColor(0xFF, 0xFF, 0xFF), new SKColor(0x1F, 0x1F, 0x1F)),
        new("dark", new SKColor(0x1E, 0x1E, 0x1E), new SKColor(0xD4, 0xD4, 0xD4)),
    ];

    foreach (var theme in themes)
    {
        var path = Path.Combine(outDir, $"synthetic-{theme.Name}.png");
        var bands = RenderSynthetic(samples, theme, path);
        var bitmap = await LoadAsync(path, scale);
        var (result, firstMs, steadyMs) = await TimeRecognize(engine, bitmap, 3);
        Annotate(path, result, scale, Path.Combine(outDir, $"synthetic-{theme.Name}.ocr.png"));

        Console.WriteLine();
        Console.WriteLine($"== {theme.Name} ({bitmap.PixelWidth}x{bitmap.PixelHeight}) first {firstMs:F0} ms, steady {steadyMs:F0} ms");
        double total = 0;
        var exact = 0;
        foreach (var (sample, top, bottom) in bands)
        {
            // OCR splits rows at wide gaps, so every OCR line centred in the row's band counts towards it.
            var got = string.Join(" ", result.Lines
                .Select(l => (Line: l, Rect: LineRect(l, scale)))
                .Where(x => x.Rect.MidY >= top && x.Rect.MidY < bottom)
                .OrderBy(x => x.Rect.Left)
                .Select(x => x.Line.Text));
            var expected = Normalise(sample.Text);
            got = Normalise(got);
            var sim = Similarity(expected, got);
            total += sim;
            if (got == expected) exact++;
            Console.WriteLine($"  {sample.Font,-9}{sample.Size,3}px  {sim,6:P1}  {(got == expected ? "exact" : "")}");
            if (got != expected)
            {
                Console.WriteLine($"      want: {expected}");
                Console.WriteLine($"      got : {got}");
            }
        }
        Console.WriteLine($"  mean similarity {total / bands.Count:P1}, exact {exact}/{bands.Count}");
    }
    Console.WriteLine();
    Console.WriteLine($"images in {outDir}");
}

static List<(Sample Sample, float Top, float Bottom)> RenderSynthetic(Sample[] samples, Theme theme, string path)
{
    const int width = 1100, pad = 16;
    const float rowFactor = 2.2f;
    var height = (int)Math.Ceiling(pad * 2 + samples.Sum(s => s.Size * rowFactor));

    // RGB pixel geometry so Skia renders LCD-style subpixel text, like ClearType text in a real screenshot.
    using var surface = SKSurface.Create(
        new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul),
        new SKSurfaceProperties(SKPixelGeometry.RgbHorizontal));
    var canvas = surface.Canvas;
    canvas.Clear(theme.Bg);
    using var paint = new SKPaint { Color = theme.Fg, IsAntialias = true };

    var bands = new List<(Sample, float, float)>();
    float y = pad;
    foreach (var s in samples)
    {
        var rowH = s.Size * rowFactor;
        using var tf = SKTypeface.FromFamilyName(s.Font);
        using var font = new SKFont(tf, s.Size) { Edging = SKFontEdging.SubpixelAntialias, Subpixel = true, Hinting = SKFontHinting.Normal };
        canvas.DrawText(s.Text, pad, y + rowH / 2 + s.Size * 0.35f, SKTextAlign.Left, font, paint);
        bands.Add((s, y, y + rowH));
        y += rowH;
    }

    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    using var fs = File.Create(path);
    data.SaveTo(fs);
    return bands;
}

static OcrEngine CreateEngine(string? lang)
{
    var engine = lang is null
        ? OcrEngine.TryCreateFromUserProfileLanguages()
        : OcrEngine.TryCreateFromLanguage(new Language(lang));
    return engine ?? throw new InvalidOperationException(
        $"No OCR engine for '{lang ?? "user profile languages"}'. Run 'languages' to see what is installed.");
}

static async Task<SoftwareBitmap> LoadAsync(string path, double scale)
{
    var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
    using var stream = await file.OpenReadAsync();
    var decoder = await BitmapDecoder.CreateAsync(stream);
    var transform = new BitmapTransform();
    if (scale != 1)
    {
        transform.ScaledWidth = (uint)Math.Round(decoder.PixelWidth * scale);
        transform.ScaledHeight = (uint)Math.Round(decoder.PixelHeight * scale);
        transform.InterpolationMode = scale > 1 ? BitmapInterpolationMode.Cubic : BitmapInterpolationMode.Fant;
    }
    var bitmap = await decoder.GetSoftwareBitmapAsync(
        BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
        ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);

    if (bitmap.PixelWidth > OcrEngine.MaxImageDimension || bitmap.PixelHeight > OcrEngine.MaxImageDimension)
        Console.WriteLine($"WARNING: {bitmap.PixelWidth}x{bitmap.PixelHeight} exceeds MaxImageDimension {OcrEngine.MaxImageDimension}; would need tiling");
    return bitmap;
}

static async Task<(OcrResult Result, double FirstMs, double SteadyMs)> TimeRecognize(OcrEngine engine, SoftwareBitmap bitmap, int runs)
{
    var sw = Stopwatch.StartNew();
    var result = await engine.RecognizeAsync(bitmap);
    var firstMs = sw.Elapsed.TotalMilliseconds;
    if (runs <= 1) return (result, firstMs, firstMs);

    sw.Restart();
    for (var i = 1; i < runs; i++) result = await engine.RecognizeAsync(bitmap);
    return (result, firstMs, sw.Elapsed.TotalMilliseconds / (runs - 1));
}

static SKRect LineRect(OcrLine line, double scale)
{
    var rects = line.Words.Select(w => WordRect(w, scale)).ToList();
    return new SKRect(rects.Min(r => r.Left), rects.Min(r => r.Top), rects.Max(r => r.Right), rects.Max(r => r.Bottom));
}

// Boxes come back in the coordinates of the (possibly rescaled) bitmap, so they are mapped back to source pixels.
static SKRect WordRect(OcrWord word, double scale)
{
    var b = word.BoundingRect;
    return SKRect.Create((float)(b.X / scale), (float)(b.Y / scale), (float)(b.Width / scale), (float)(b.Height / scale));
}

static void Annotate(string srcPath, OcrResult result, double scale, string destPath)
{
    using var src = SKBitmap.Decode(srcPath);
    using var surface = SKSurface.Create(new SKImageInfo(src.Width, src.Height));
    var canvas = surface.Canvas;
    canvas.DrawBitmap(src, 0, 0);
    using var wordFill = new SKPaint { Color = new SKColor(255, 0, 128, 60), Style = SKPaintStyle.Fill };
    using var lineStroke = new SKPaint { Color = new SKColor(255, 0, 128), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = false };
    foreach (var line in result.Lines)
    {
        foreach (var word in line.Words) canvas.DrawRect(WordRect(word, scale), wordFill);
        var r = LineRect(line, scale);
        r.Inflate(2, 2);
        canvas.DrawRect(r, lineStroke);
    }
    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    using var fs = File.Create(destPath);
    data.SaveTo(fs);
}

static string Normalise(string s) => Regex.Replace(s, @"\s+", " ").Trim();

static double Similarity(string a, string b)
{
    if (a.Length == 0 && b.Length == 0) return 1;
    var d = new int[b.Length + 1];
    for (var j = 0; j <= b.Length; j++) d[j] = j;
    for (var i = 1; i <= a.Length; i++)
    {
        var prev = d[0];
        d[0] = i;
        for (var j = 1; j <= b.Length; j++)
        {
            var tmp = d[j];
            d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
            prev = tmp;
        }
    }
    return 1 - (double)d[b.Length] / Math.Max(a.Length, b.Length);
}

static string? Opt(string[] args, string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static string ProjectDir([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

record Sample(string Font, float Size, string Text);
record Theme(string Name, SKColor Bg, SKColor Fg);
