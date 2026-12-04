using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Shrike.Core.Annotations;
using Shrike.Core.Capture;
using SkiaSharp;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Shrike.App.Services;

/// <summary>One line of recognised text, with its bounds in the pixels of the image that was passed in.</summary>
public sealed record RecognizedLine(string Text, RectD Bounds);

public sealed record RecognitionResult(IReadOnlyList<RecognizedLine> Lines, string Language, TimeSpan Elapsed);

/// <summary>
/// Text extraction on the built-in Windows OCR engine (Windows.Media.Ocr): no models to ship, and the
/// recogniser languages are whatever language packs the user already has.
/// </summary>
public static class TextRecognizer
{
    // The OCR spike showed a 2× upscale is the sweet spot for 11–13 px UI text; 3× gained nothing.
    private const double PreferredUpscale = 2;

    // Keeps the upscaled buffer of a 4K capture from ballooning past a few hundred MB.
    private const double MaxUpscaledPixels = 36_000_000;

    private static readonly Lazy<OcrEngine?> Engine = new(OcrEngine.TryCreateFromUserProfileLanguages);

    /// <summary>False when none of the user's Windows languages has an OCR recogniser installed.</summary>
    public static bool IsAvailable => Engine.Value is not null;

    public static async Task<RecognitionResult?> RecognizeAsync(CapturedImage image)
    {
        if (Engine.Value is not { } engine) return null;

        var sw = Stopwatch.StartNew();
        var scale = UpscaleFor(image.Width, image.Height);
        using var bitmap = ToSoftwareBitmap(image, scale);
        var result = await engine.RecognizeAsync(bitmap);

        var lines = new List<RecognizedLine>(result.Lines.Count);
        foreach (var line in result.Lines)
        {
            if (line.Words.Count == 0) continue;
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var word in line.Words)
            {
                var b = word.BoundingRect;
                x0 = Math.Min(x0, b.X);
                y0 = Math.Min(y0, b.Y);
                x1 = Math.Max(x1, b.X + b.Width);
                y1 = Math.Max(y1, b.Y + b.Height);
            }
            lines.Add(new RecognizedLine(line.Text, new RectD(x0 / scale, y0 / scale, (x1 - x0) / scale, (y1 - y0) / scale)));
        }

        return new RecognitionResult(lines, engine.RecognizerLanguage.LanguageTag, sw.Elapsed);
    }

    private static double UpscaleFor(int width, int height)
    {
        var byDimension = OcrEngine.MaxImageDimension / (double)Math.Max(width, height);
        var byArea = Math.Sqrt(MaxUpscaledPixels / ((double)width * height));
        return Math.Min(PreferredUpscale, Math.Min(byDimension, byArea));
    }

    private static SoftwareBitmap ToSoftwareBitmap(CapturedImage image, double scale)
    {
        var w = image.Width;
        var h = image.Height;
        if (Math.Abs(scale - 1) < 0.01)
            return SoftwareBitmap.CreateCopyFromBuffer(image.Bgra.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);

        var tw = Math.Max(1, (int)Math.Round(w * scale));
        var th = Math.Max(1, (int)Math.Round(h * scale));

        // Capture pixels are opaque, so straight and premultiplied BGRA are byte-identical.
        using var src = SKImage.FromPixelCopy(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), image.Bgra, w * 4);
        using var dst = new SKBitmap(new SKImageInfo(tw, th, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var pixmap = dst.PeekPixels())
            src.ScalePixels(pixmap, new SKSamplingOptions(SKCubicResampler.Mitchell));

        return SoftwareBitmap.CreateCopyFromBuffer(dst.Bytes.AsBuffer(), BitmapPixelFormat.Bgra8, tw, th, BitmapAlphaMode.Premultiplied);
    }
}
