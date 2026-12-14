using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Shrike.Core.Capture;

namespace Shrike.App.Controls;

/// <summary>
/// Draws one monitor's view of a Measure session: the frozen snapshot, every ruler on the shared
/// <see cref="RulerBoard"/> (with its length label), the edge a ruler end has snapped to, the crosshair, a
/// pixel loupe and the key hint. All state is physical pixels; this maps it into the window's DIP space.
/// Coordinates are the grid lines <i>between</i> pixels (as in the region picker), so a ruler snapped to a
/// window's two sides reads exactly its width — and the loupe shows each end sitting on a pixel boundary.
/// </summary>
internal sealed class RulerCanvas : Control
{
    private const int LoupeSampleHalf = 11;                    // (2*half+1) px square around the pointer
    private const int LoupeSample = LoupeSampleHalf * 2 + 1;
    private const double LoupeCell = 6;                        // DIP per magnified pixel
    private const double LoupeImage = LoupeSample * LoupeCell; // 138
    private const double LoupePad = 6;
    private const double LoupeTextHeight = 18;
    private const double TickHalf = 6;                         // end-cap tick, each side of the line
    private const double LabelGap = 10;                        // label distance from its ruler

    private const string HintText =
        "Drag to measure  ·  Shift straight  ·  Ctrl new ruler from a point  ·  Arrows nudge  ·  " +
        "Right-click / Del remove  ·  Ctrl+C copy  ·  Esc close  ·  S snap: ";

    private static readonly IBrush Scrim = new SolidColorBrush(Color.Parse("#26000000"));
    private static readonly IBrush PanelBg = new SolidColorBrush(Color.Parse("#E614110D"));
    private static readonly IBrush Fg = new SolidColorBrush(Color.Parse("#EDE6DA"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#A89A85"));
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#F5A524"));
    private static readonly IBrush AmberBright = new SolidColorBrush(Color.Parse("#FBBF24"));
    private static readonly IBrush Shadow = new SolidColorBrush(Color.Parse("#B0000000"));

    private static readonly IPen ShadowPen = new Pen(Shadow, 3.5, lineCap: PenLineCap.Round);
    private static readonly IPen LinePen = new Pen(Amber, 1.5, lineCap: PenLineCap.Round);
    private static readonly IPen SelectedPen = new Pen(AmberBright, 2, lineCap: PenLineCap.Round);
    private static readonly IPen CrosshairPen = new Pen(new SolidColorBrush(Color.Parse("#8CF5A524")), 1);
    private static readonly IPen PanelBorder = new Pen(Amber, 1);
    private static readonly IPen LabelBorder = new Pen(new SolidColorBrush(Color.Parse("#5A4A30")), 1);
    private static readonly IPen DarkHairline = new Pen(Shadow, 1);
    private static readonly IPen GuideShadowPen = new Pen(Shadow, 3);
    private static readonly IPen GuidePen = new Pen(new SolidColorBrush(Color.Parse("#7DD3FC")), 1.5,
        new DashStyle([4, 3], 0));
    private static readonly IBrush GuideBrush = new SolidColorBrush(Color.Parse("#7DD3FC"));

    private static readonly Typeface Mono = new("Consolas,monospace");
    private static readonly Typeface MonoBold = new("Consolas,monospace", FontStyle.Normal, FontWeight.Bold);

    private readonly RulerBoard _board;
    private readonly RulerSnapper _snapper;
    private readonly MonitorInfo _monitor;
    private readonly Bitmap? _backdrop;           // this monitor's slice of the frozen snapshot
    private readonly PixelBounds _backdropBounds; // … and where it sits, in physical pixels

    public RulerCanvas(RulerBoard board, RulerSnapper snapper, MonitorInfo monitor, Bitmap? backdrop,
        PixelBounds backdropBounds)
    {
        _board = board;
        _snapper = snapper;
        _monitor = monitor;
        _backdrop = backdrop;
        _backdropBounds = backdropBounds;
    }

    /// <summary>Where the pointer is (after snapping), in physical pixels, or null while it's on another
    /// monitor.</summary>
    public (int X, int Y)? Pointer { get; set; }

    /// <summary>The window/screen edges the pointer (or the end being dragged) has snapped to.</summary>
    public IReadOnlyList<SnapGuide> Guides { get; set; } = [];

    /// <summary>The ruler part under the pointer (highlighted), or null.</summary>
    public RulerHit? Hover { get; set; }

    public override void Render(DrawingContext ctx)
    {
        var full = new Rect(Bounds.Size);

        if (_backdrop is not null)
            ctx.DrawImage(_backdrop, new Rect(_backdrop.Size), ToLocalRect(_backdropBounds));
        // A faint scrim says "frozen, mid-tool" — and, being painted everywhere, keeps the whole
        // transparent window hit-testable (a fully clear pixel would let clicks fall through).
        ctx.FillRectangle(Scrim, full);

        if (Pointer is { } p)
        {
            var c = ToLocal(p.X, p.Y);
            ctx.DrawLine(CrosshairPen, new Point(c.X, 0), new Point(c.X, full.Height));
            ctx.DrawLine(CrosshairPen, new Point(0, c.Y), new Point(full.Width, c.Y));
        }

        // The edges being snapped to, traced under the rulers so you can see what caught the end.
        foreach (var g in Guides)
        {
            var (a, b) = g.Vertical
                ? (ToLocal(g.At, g.From), ToLocal(g.At, g.To))
                : (ToLocal(g.From, g.At), ToLocal(g.To, g.At));
            ctx.DrawLine(GuideShadowPen, a, b);
            ctx.DrawLine(GuidePen, a, b);
        }

        var lines = _board.Lines;
        for (var i = 0; i < lines.Count; i++)
            DrawRuler(ctx, lines[i], i);
        // Labels after every line, so a later ruler never strikes through an earlier one's readout.
        for (var i = 0; i < lines.Count; i++)
            DrawLabel(ctx, lines[i], i == _board.Selected);

        DrawHint(ctx);

        if (Pointer is { } q)
            DrawLoupe(ctx, q);
    }

    private void DrawRuler(DrawingContext ctx, RulerLine line, int index)
    {
        var a = ToLocal(line.X1, line.Y1);
        var b = ToLocal(line.X2, line.Y2);
        var selected = index == _board.Selected;
        var hovered = Hover?.Index == index;
        var pen = selected || hovered ? SelectedPen : LinePen;

        ctx.DrawLine(ShadowPen, a, b);
        ctx.DrawLine(pen, a, b);

        // Perpendicular end ticks, like a dimension line, so you can see exactly where it stops.
        if (Normal(a, b) is { } n)
        {
            foreach (var end in new[] { a, b })
            {
                var t1 = end + n * TickHalf;
                var t2 = end - n * TickHalf;
                ctx.DrawLine(ShadowPen, t1, t2);
                ctx.DrawLine(pen, t1, t2);
            }
        }

        // Grab handles on the selected/hovered ruler; the end under the pointer swells.
        if (selected || hovered)
        {
            var hot = hovered ? Hover!.Value.Handle : (RulerHandle?)null;
            ctx.DrawEllipse(AmberBright, DarkHairline, a, hot == RulerHandle.Start ? 5 : 3.5, hot == RulerHandle.Start ? 5 : 3.5);
            ctx.DrawEllipse(AmberBright, DarkHairline, b, hot == RulerHandle.End ? 5 : 3.5, hot == RulerHandle.End ? 5 : 3.5);
        }
    }

    private void DrawLabel(DrawingContext ctx, RulerLine line, bool selected)
    {
        if (line.IsEmpty) return;

        // Only the monitor holding the midpoint labels the ruler, so a ruler spanning two screens is
        // labelled once.
        var (mx, my) = line.Midpoint;
        var mid = new Point((mx - _monitor.Bounds.X) / _monitor.Scale, (my - _monitor.Bounds.Y) / _monitor.Scale);
        if (!new Rect(Bounds.Size).Contains(mid)) return;

        var culture = CultureInfo.InvariantCulture;
        var head = new FormattedText(line.Label, culture, FlowDirection.LeftToRight, MonoBold, 13, selected ? AmberBright : Fg);
        var detail = line.Detail is { } d
            ? new FormattedText(d, culture, FlowDirection.LeftToRight, Mono, 11, Muted)
            : null;

        const double padX = 7, padY = 3;
        var w = Math.Max(head.Width, detail?.Width ?? 0) + padX * 2;
        var h = head.Height + (detail?.Height ?? 0) + padY * 2;

        // Sit beside the line, on its upper side (or right side if it's vertical), clear of the line.
        var a = ToLocal(line.X1, line.Y1);
        var b = ToLocal(line.X2, line.Y2);
        var n = Normal(a, b) ?? new Vector(0, -1);
        if (n.Y > 0 || (n.Y == 0 && n.X < 0)) n = -n;
        var reach = Math.Abs(n.X) * w / 2 + Math.Abs(n.Y) * h / 2 + LabelGap;
        var centre = mid + n * reach;

        var x = Math.Clamp(centre.X - w / 2, 2, Math.Max(2, Bounds.Width - w - 2));
        var y = Math.Clamp(centre.Y - h / 2, 2, Math.Max(2, Bounds.Height - h - 2));
        var box = new Rect(x, y, w, h);

        ctx.DrawRectangle(PanelBg, selected ? PanelBorder : LabelBorder, box, 5, 5);
        ctx.DrawText(head, new Point(x + (w - head.Width) / 2, y + padY));
        if (detail is not null)
            ctx.DrawText(detail, new Point(x + (w - detail.Width) / 2, y + padY + head.Height));
    }

    private void DrawHint(DrawingContext ctx)
    {
        var text = new FormattedText(HintText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 12, Fg);
        var state = new FormattedText(_snapper.Enabled ? "on" : "off", CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface(Typeface.Default.FontFamily, FontStyle.Normal, FontWeight.Bold), 12,
            _snapper.Enabled ? GuideBrush : Muted);
        const double padX = 12, padY = 6;
        var w = text.Width + state.Width + padX * 2;
        var h = text.Height + padY * 2;
        var x = (Bounds.Width - w) / 2;
        var box = new Rect(x, 14, w, h);

        // Get out of the way: if the pointer comes near the hint, drop it to the bottom of the screen.
        if (Pointer is { } p && box.Inflate(40).Contains(ToLocal(p.X, p.Y)))
            box = box.WithY(Bounds.Height - h - 14);

        ctx.DrawRectangle(PanelBg, PanelBorder, box, 8, 8);
        ctx.DrawText(text, new Point(box.X + padX, box.Y + padY));
        ctx.DrawText(state, new Point(box.X + padX + text.Width, box.Y + padY));
    }

    private void DrawLoupe(DrawingContext ctx, (int X, int Y) p)
    {
        if (_backdrop is null) return;

        var panelW = LoupeImage + LoupePad * 2;
        var panelH = LoupeImage + LoupePad * 2 + LoupeTextHeight;

        // Beside the pointer, flipped away from the screen edges.
        var local = ToLocal(p.X, p.Y);
        var lx = local.X + 24;
        var ly = local.Y + 24;
        if (lx + panelW > Bounds.Width) lx = local.X - panelW - 24;
        if (ly + panelH > Bounds.Height) ly = local.Y - panelH - 24;
        lx = Math.Clamp(lx, 0, Math.Max(0, Bounds.Width - panelW));
        ly = Math.Clamp(ly, 0, Math.Max(0, Bounds.Height - panelH));

        ctx.DrawRectangle(PanelBg, PanelBorder, new Rect(lx, ly, panelW, panelH), 8, 8);

        var imageRect = new Rect(lx + LoupePad, ly + LoupePad, LoupeImage, LoupeImage);
        var sample = new PixelBounds(p.X - LoupeSampleHalf, p.Y - LoupeSampleHalf, LoupeSample, LoupeSample);
        // Grid point (px, py) → loupe DIP: a pixel's top-left corner, matching the rulers.
        Point ToLoupe(double px, double py) => new(
            imageRect.X + (px - sample.X) * LoupeCell,
            imageRect.Y + (py - sample.Y) * LoupeCell);

        using (ctx.PushClip(imageRect))
        {
            ctx.FillRectangle(Brushes.Black, imageRect);

            // Only the part of the sample the snapshot covers (near a screen edge it hangs off).
            var src = sample.Intersect(_backdropBounds);
            if (!src.IsEmpty)
            {
                var srcRect = new Rect(src.X - _backdropBounds.X, src.Y - _backdropBounds.Y, src.Width, src.Height);
                var destRect = new Rect(
                    imageRect.X + (src.X - sample.X) * LoupeCell,
                    imageRect.Y + (src.Y - sample.Y) * LoupeCell,
                    src.Width * LoupeCell,
                    src.Height * LoupeCell);
                using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                    ctx.DrawImage(_backdrop, srcRect, destRect);
            }

            // Snap guides and rulers, magnified, so you can see exactly which boundary each end is on.
            foreach (var g in Guides)
            {
                var (ga, gb) = g.Vertical
                    ? (ToLoupe(g.At, g.From), ToLoupe(g.At, g.To))
                    : (ToLoupe(g.From, g.At), ToLoupe(g.To, g.At));
                ctx.DrawLine(GuidePen, ga, gb);
            }
            var lines = _board.Lines;
            for (var i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                var a = ToLoupe(l.X1, l.Y1);
                var b = ToLoupe(l.X2, l.Y2);
                var pen = i == _board.Selected ? SelectedPen : LinePen;
                ctx.DrawLine(ShadowPen, a, b);
                ctx.DrawLine(pen, a, b);
                ctx.DrawEllipse(AmberBright, DarkHairline, a, 2.5, 2.5);
                ctx.DrawEllipse(AmberBright, DarkHairline, b, 2.5, 2.5);
            }

            // Box the pixel under the pointer; a ruler end lands on its top-left corner.
            var cell = new Rect(imageRect.X + LoupeSampleHalf * LoupeCell, imageRect.Y + LoupeSampleHalf * LoupeCell, LoupeCell, LoupeCell);
            ctx.DrawRectangle(null, DarkHairline, cell.Inflate(1));
            ctx.DrawRectangle(null, PanelBorder, cell);
            ctx.DrawEllipse(AmberBright, DarkHairline, cell.TopLeft, 2, 2);
        }

        // Coordinates, plus the live length while a ruler is being dragged.
        var readout = $"{p.X}, {p.Y}";
        if (_board.IsDragging && _board.Selected >= 0)
            readout += $"  ·  {_board.Lines[_board.Selected].Label}";
        var text = new FormattedText(readout, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Mono, 11, AmberBright);
        ctx.DrawText(text, new Point(lx + (panelW - text.Width) / 2, imageRect.Bottom + (LoupeTextHeight + LoupePad - text.Height) / 2));
    }

    /// <summary>Physical grid point → this window's DIP space.</summary>
    private Point ToLocal(int x, int y) => new(
        (x - (double)_monitor.Bounds.X) / _monitor.Scale,
        (y - (double)_monitor.Bounds.Y) / _monitor.Scale);

    private Rect ToLocalRect(PixelBounds b) => new(
        (b.X - _monitor.Bounds.X) / _monitor.Scale,
        (b.Y - _monitor.Bounds.Y) / _monitor.Scale,
        b.Width / _monitor.Scale,
        b.Height / _monitor.Scale);

    /// <summary>Unit vector perpendicular to a→b, or null for a zero-length line.</summary>
    private static Vector? Normal(Point a, Point b)
    {
        var d = b - a;
        var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        return len < 0.001 ? null : new Vector(-d.Y / len, d.X / len);
    }
}
