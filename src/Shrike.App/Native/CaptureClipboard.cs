using System.Runtime.Versioning;
using Shrike.Core.Capture;
using Shrike.Core.Imaging;

namespace Shrike.App.Native;

/// <summary>
/// Copies a <see cref="CapturedImage"/> to the clipboard as PNG + CF_DIBV5 in one call — the shared
/// path for the editor's Copy button and the recent-ring "copy again" actions. Pass
/// <see cref="IntPtr.Zero"/> as the owner when no window is available (e.g. the tray flyout).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class CaptureClipboard
{
    public static bool Copy(IntPtr ownerHwnd, CapturedImage image)
    {
        var png = ImageCodec.Encode(image, ImageFormatKind.Png);
        var dib = ImageCodec.ToDibV5(image);
        return ClipboardImage.Set(ownerHwnd, png, dib);
    }

    /// <summary>
    /// PNG-encoding a full-screen capture takes long enough to stall a frame, so the encode runs on the
    /// thread pool; hand the result to <see cref="Set"/> back on the UI thread.
    /// </summary>
    public static Task<(byte[] Png, byte[] Dib)> EncodeAsync(CapturedImage image) =>
        Task.Run(() => (ImageCodec.Encode(image, ImageFormatKind.Png), ImageCodec.ToDibV5(image)));

    public static bool Set(IntPtr ownerHwnd, (byte[] Png, byte[] Dib) data) =>
        ClipboardImage.Set(ownerHwnd, data.Png, data.Dib);
}
