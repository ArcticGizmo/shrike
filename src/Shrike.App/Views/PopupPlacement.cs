using Avalonia;
using Avalonia.Controls;

namespace Shrike.App.Views;

/// <summary>
/// Puts a size-to-content popup next to a screen point the way a context menu would: down-right of the
/// point when there's room, flipped up and/or left when there isn't, and always inside the monitor's work
/// area. The work area (not the full monitor) matters for a tray click, where the point sits on the taskbar
/// and a popup clamped to the monitor's bottom edge ends up partly underneath it.
/// </summary>
internal static class PopupPlacement
{
    private const int Gap = 8;

    public static void PlaceNear(Window window, PixelPoint anchor)
    {
        var screen = window.Screens.ScreenFromPoint(anchor)
                     ?? window.Screens.Primary
                     ?? window.Screens.All.FirstOrDefault();
        if (screen is null)
        {
            window.Position = new PixelPoint(anchor.X + Gap, anchor.Y + Gap);
            return;
        }

        // ClientSize, not Bounds: at Opened, Bounds still holds the window's pre-SizeToContent default (over
        // 1200×700 DIP), which made a small popup flip away from the cursor as if it couldn't fit.
        var size = window.ClientSize;
        if (size.Width < 1 || size.Height < 1)
        {
            if (window.Content is Control content)
            {
                content.Measure(Size.Infinity);
                size = content.DesiredSize;
            }
        }

        var w = (int)Math.Ceiling(size.Width * screen.Scaling);
        var h = (int)Math.Ceiling(size.Height * screen.Scaling);
        var area = screen.WorkingArea;

        var x = anchor.X + Gap;
        if (x + w > area.Right) x = anchor.X - Gap - w;
        var y = anchor.Y + Gap;
        if (y + h > area.Bottom) y = anchor.Y - Gap - h;

        window.Position = new PixelPoint(
            Math.Clamp(x, area.X, Math.Max(area.X, area.Right - w)),
            Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - h)));
    }
}
