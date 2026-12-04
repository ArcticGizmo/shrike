using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Shrike.App.Controls;

/// <summary>
/// A thin, draggable scroll thumb that drives a <see cref="ScrollViewer"/> whose own bar is hidden. The
/// Fluent bar overlays the content and swells on hover, which on a narrow window covers the very buttons
/// it scrolls; this one sits in its own few pixels beside the content instead.
/// </summary>
public sealed class SlimScrollBar : Control, Avalonia.Rendering.ICustomHitTest
{
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<SlimScrollBar, Orientation>(nameof(Orientation), Orientation.Horizontal);

    private const double Thickness = 4;
    private const double MinThumb = 24;

    private static readonly IBrush TrackBrush = new SolidColorBrush(Color.Parse("#2A2318"));
    private static readonly IBrush ThumbBrush = new SolidColorBrush(Color.Parse("#6B5A40"));
    private static readonly IBrush ActiveThumbBrush = new SolidColorBrush(Color.Parse("#F5A524"));

    private ScrollViewer? _target;
    private bool _hover;
    private double? _dragGrab;   // pointer offset into the thumb while dragging

    static SlimScrollBar()
    {
        AffectsMeasure<SlimScrollBar>(OrientationProperty);
        AffectsRender<SlimScrollBar>(OrientationProperty);
    }

    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public ScrollViewer? Target
    {
        get => _target;
        set
        {
            if (_target is not null) _target.ScrollChanged -= OnScrollChanged;
            _target = value;
            if (_target is not null) _target.ScrollChanged += OnScrollChanged;
            InvalidateVisual();
        }
    }

    private bool Horizontal => Orientation == Orientation.Horizontal;

    // Space stays reserved even with nothing to scroll, so resizing the window never makes the toolbar jump.
    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e) => InvalidateVisual();

    private double Extent => _target is null ? 0 : Horizontal ? _target.Extent.Width : _target.Extent.Height;
    private double Viewport => _target is null ? 0 : Horizontal ? _target.Viewport.Width : _target.Viewport.Height;
    private double Offset => _target is null ? 0 : Horizontal ? _target.Offset.X : _target.Offset.Y;
    private double Overflow => Math.Max(0, Extent - Viewport);
    private double TrackLength => Horizontal ? Bounds.Width : Bounds.Height;

    private (double Start, double Length) Thumb()
    {
        var track = TrackLength;
        var length = Math.Clamp(track * Viewport / Math.Max(1, Extent), Math.Min(MinThumb, track), track);
        var start = Overflow <= 0 ? 0 : (track - length) * Offset / Overflow;
        return (start, length);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        Horizontal ? new Size(0, Thickness) : new Size(Thickness, 0);

    public override void Render(DrawingContext context)
    {
        if (Overflow <= 0.5) return;
        var radius = Thickness / 2;
        context.DrawRectangle(TrackBrush, null, new Rect(Bounds.Size), radius, radius);

        var (start, length) = Thumb();
        var thumb = Horizontal ? new Rect(start, 0, length, Thickness) : new Rect(0, start, Thickness, length);
        context.DrawRectangle(_hover || _dragGrab is not null ? ActiveThumbBrush : ThumbBrush, null, thumb, radius, radius);
    }

    protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); _hover = true; InvalidateVisual(); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); _hover = false; InvalidateVisual(); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_target is null || Overflow <= 0.5) return;

        var along = Along(e.GetPosition(this));
        var (start, length) = Thumb();
        // Grabbing the thumb keeps its offset under the pointer; clicking the track centres the thumb there.
        _dragGrab = along >= start && along <= start + length ? along - start : length / 2;
        ScrollTo(along);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragGrab is null) return;
        ScrollTo(Along(e.GetPosition(this)));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragGrab is null) return;
        _dragGrab = null;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragGrab = null;
        InvalidateVisual();
    }

    // The whole strip is the click target, not just the painted thumb — it's only a few pixels thick.
    public bool HitTest(Point point) => new Rect(Bounds.Size).Inflate(3).Contains(point);

    private double Along(Point p) => Horizontal ? p.X : p.Y;

    private void ScrollTo(double along)
    {
        if (_target is null || _dragGrab is not { } grab) return;
        var (_, length) = Thumb();
        var travel = TrackLength - length;
        if (travel <= 0) return;
        var fraction = Math.Clamp((along - grab) / travel, 0, 1);
        var value = fraction * Overflow;
        _target.Offset = Horizontal ? _target.Offset.WithX(value) : _target.Offset.WithY(value);
    }
}
