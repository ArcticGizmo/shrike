namespace Shrike.Core.Capture;

/// <summary>
/// A window or screen edge a ruler end has snapped to, as a line in physical pixels: a vertical edge at
/// x = <see cref="At"/> running from y = <see cref="From"/> to <see cref="To"/> (or, horizontal, the same
/// with x and y swapped). Only the stretch of the edge that's actually visible (not under another window).
/// </summary>
public readonly record struct SnapGuide(bool Vertical, int At, int From, int To);

/// <summary>Where a point ended up after snapping, and the edges (if any) that caught it on each axis.</summary>
public readonly record struct SnapResult(int X, int Y, SnapGuide? GuideX, SnapGuide? GuideY);

/// <summary>
/// Snaps Measure ruler ends to the edges of on-screen windows and monitors, so "how wide is that window" or
/// "how big is the gap between these two" lands on the exact pixel boundary without hunting for it.
/// Rectangles are physical pixels in Z order (topmost first; monitors last), and an edge only counts where
/// it can be seen — the part of a window's edge under another window isn't a target. X and Y snap
/// independently, so a point near a corner snaps to both edges at once.
/// </summary>
/// <remarks>
/// Edges snap to the boundary line itself (a window's <c>X</c> and <c>Right</c>), matching the rulers'
/// grid-line coordinates: a ruler from a window's left edge to its right edge reads exactly its width, and
/// one between two windows' facing edges reads exactly the gap between them.
/// </remarks>
public sealed class RulerSnapper
{
    private readonly IReadOnlyList<PixelBounds> _rects;
    private bool _enabled = true;

    /// <param name="windowsTopmostFirst">Visible top-level windows, topmost first (as EnumWindows gives them).</param>
    /// <param name="monitors">Monitor bounds — the screen edges, below every window.</param>
    public RulerSnapper(IReadOnlyList<PixelBounds> windowsTopmostFirst, IReadOnlyList<PixelBounds> monitors)
    {
        _rects = [.. windowsTopmostFirst.Select(w => w.Normalized()).Where(w => !w.IsEmpty),
                  .. monitors.Select(m => m.Normalized()).Where(m => !m.IsEmpty)];
    }

    /// <summary>Snapping on/off (the Measure tool's S key). On by default.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Raised when <see cref="Enabled"/> flips, so every monitor's overlay can redraw.</summary>
    public event Action? Changed;

    /// <summary>Pull (x, y) onto the nearest visible edge within <paramref name="radius"/> physical pixels on
    /// each axis. Returns the point unchanged (no guides) when snapping is off or nothing is close.</summary>
    public SnapResult Snap(int x, int y, double radius)
    {
        if (!_enabled) return new SnapResult(x, y, null, null);

        var gx = Nearest(x, y, radius, vertical: true);
        var gy = Nearest(x, y, radius, vertical: false);
        return new SnapResult(gx?.At ?? x, gy?.At ?? y, gx, gy);
    }

    /// <summary>The nearest visible edge along one axis. For vertical edges, <paramref name="along"/> is the
    /// pointer's y (it must be beside the edge) and <paramref name="across"/> its x (the distance that counts).</summary>
    private SnapGuide? Nearest(int x, int y, double radius, bool vertical)
    {
        var across = vertical ? x : y;
        var along = vertical ? y : x;
        SnapGuide? best = null;
        var bestDistance = double.MaxValue;

        for (var i = 0; i < _rects.Count; i++)
        {
            var r = _rects[i];
            var (lo, hi) = vertical ? (r.Y, r.Bottom) : (r.X, r.Right);
            if (along < lo || along >= hi) continue; // not beside this edge

            var (near, far) = vertical ? (r.X, r.Right) : (r.Y, r.Bottom);
            foreach (var edge in (ReadOnlySpan<int>)[near, far])
            {
                var distance = Math.Abs(across - edge);
                // Strictly closer only: on a tie the earlier (topmost) rectangle keeps it.
                if (distance > radius || distance >= bestDistance) continue;

                // The pixel row/column just inside this edge is what you see of it.
                var inside = edge == near ? near : far - 1;
                if (!VisibleAt(i, vertical, inside, along)) continue;

                best = VisibleRun(i, vertical, edge, inside, along, lo, hi);
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>The stretch of an edge, around the pointer, that no higher window covers — so the guide traces
    /// only what you can see.</summary>
    private SnapGuide VisibleRun(int index, bool vertical, int edge, int inside, int along, int lo, int hi)
    {
        var from = along;
        while (from - 1 >= lo && VisibleAt(index, vertical, inside, from - 1)) from--;
        var to = along + 1;
        while (to < hi && VisibleAt(index, vertical, inside, to)) to++;
        return new SnapGuide(vertical, edge, from, to);
    }

    /// <summary>True if no rectangle above <paramref name="index"/> covers the pixel (for a vertical edge,
    /// column <paramref name="across"/> at row <paramref name="along"/>).</summary>
    private bool VisibleAt(int index, bool vertical, int across, int along)
    {
        var (px, py) = vertical ? (across, along) : (along, across);
        for (var j = 0; j < index; j++)
        {
            var r = _rects[j];
            if (px >= r.X && px < r.Right && py >= r.Y && py < r.Bottom) return false;
        }
        return true;
    }
}
