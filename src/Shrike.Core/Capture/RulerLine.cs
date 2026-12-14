using System.Globalization;

namespace Shrike.Core.Capture;

/// <summary>
/// One on-screen measurement: a straight line between two points in physical screen pixels
/// (virtual-desktop space, so either end can be negative on a secondary monitor). The distance is the
/// gap between the two pointer positions — the same convention as the region picker's size readout, so a
/// ruler dragged along a selection's edge reads the same number as its width.
/// </summary>
public readonly record struct RulerLine(int X1, int Y1, int X2, int Y2)
{
    public int Dx => X2 - X1;
    public int Dy => Y2 - Y1;

    /// <summary>Straight-line length in physical pixels.</summary>
    public double Length => Math.Sqrt((double)Dx * Dx + (double)Dy * Dy);

    /// <summary>Both ends on the same pixel — nothing measured yet.</summary>
    public bool IsEmpty => Dx == 0 && Dy == 0;

    /// <summary>Horizontal or vertical, so the length is a whole number of pixels.</summary>
    public bool IsAxisAligned => Dx == 0 || Dy == 0;

    /// <summary>Angle above the horizontal in degrees, 0–90, ignoring which way it was drawn (a
    /// right-angle triangle's angle, which is what you want when checking a slope).</summary>
    public double AngleDegrees => IsEmpty ? 0 : Math.Atan2(Math.Abs(Dy), Math.Abs(Dx)) * 180 / Math.PI;

    /// <summary>The headline readout: "240 px", or "245.3 px" for a diagonal.</summary>
    public string Label => IsAxisAligned
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)Length} px")
        : string.Create(CultureInfo.InvariantCulture, $"{Length:0.#} px");

    /// <summary>The secondary readout for a diagonal — its run × rise and angle — or null when the line is
    /// horizontal/vertical (the headline already says everything).</summary>
    public string? Detail => IsAxisAligned
        ? null
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(Dx)} × {Math.Abs(Dy)}  ·  {AngleDegrees:0.#}°");

    /// <summary>One line of text for the clipboard.</summary>
    public string Describe() => Detail is { } detail ? $"{Label} ({detail.Replace("  ·  ", ", ")})" : Label;

    public (double X, double Y) Midpoint => ((X1 + X2) / 2.0, (Y1 + Y2) / 2.0);

    public RulerLine Offset(int dx, int dy) => new(X1 + dx, Y1 + dy, X2 + dx, Y2 + dy);

    /// <summary>Snap <paramref name="moving"/> onto the horizontal or vertical through
    /// <paramref name="anchor"/>, whichever it is closer to (Shift-drag).</summary>
    public static (int X, int Y) Constrain((int X, int Y) anchor, (int X, int Y) moving)
        => Math.Abs(moving.X - anchor.X) >= Math.Abs(moving.Y - anchor.Y)
            ? (moving.X, anchor.Y)
            : (anchor.X, moving.Y);

    /// <summary>Shortest distance from a point to this segment, in physical pixels.</summary>
    public double DistanceTo(double x, double y)
    {
        double dx = Dx, dy = Dy;
        var lengthSq = dx * dx + dy * dy;
        var t = lengthSq == 0 ? 0 : Math.Clamp(((x - X1) * dx + (y - Y1) * dy) / lengthSq, 0, 1);
        var px = X1 + t * dx - x;
        var py = Y1 + t * dy - y;
        return Math.Sqrt(px * px + py * py);
    }
}
