using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Shrike.App.Controls;
using Shrike.App.Imaging;
using Shrike.App.Native;
using Shrike.Core.Capture;

namespace Shrike.App.Views;

/// <summary>
/// The Measure tool on one monitor: a full-screen overlay over the frozen snapshot where you drag out
/// rulers to see how far apart things are. Every monitor gets one, all sharing a <see cref="RulerBoard"/>
/// (physical pixels), so a ruler can run from one screen to the next. Unlike the region picker it stays
/// open after a drag — draw, adjust and copy as many rulers as you like, then Esc.
/// </summary>
/// <remarks>
/// Ruler ends snap to nearby window and screen edges (<see cref="RulerSnapper"/>, shared too) — S toggles
/// it. Every pointer and modifier change funnels through <see cref="Track"/>, so snapping, Shift-straight
/// and hover feedback are always worked out the same way from the raw pointer.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class RulerOverlayWindow : Window
{
    private const double GrabRadiusDip = 7;
    private const double SnapRadiusDip = 8;

    private readonly RulerBoard _board;
    private readonly RulerSnapper _snapper;
    private readonly MonitorInfo _monitor;
    private readonly RulerCanvas _canvas;
    private readonly Action _redraw;
    private (int X, int Y)? _rawPointer;   // physical, unsnapped; null while the pointer is on another monitor

    /// <summary>Esc (or Ctrl+,): the user is done measuring — close every monitor's overlay.</summary>
    internal event Action? Finished;

    /// <summary>Ctrl+, — the tool has finished and the caller should open Settings.</summary>
    internal event Action? SettingsRequested;

    internal RulerOverlayWindow(RulerBoard board, RulerSnapper snapper, MonitorInfo monitor, CapturedImage? frozen)
    {
        _board = board;
        _snapper = snapper;
        _monitor = monitor;

        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "Shrike Measure";
        Cursor = new Cursor(StandardCursorType.Cross);

        // This monitor's slice of the frozen snapshot: measured against the desktop as it was when the tool
        // opened, the same pixels the loupe magnifies. No snapshot → the live desktop shows through.
        Bitmap? backdrop = null;
        var backdropBounds = default(PixelBounds);
        if (frozen is not null)
        {
            try
            {
                var slice = frozen.Crop(monitor.Bounds);
                backdrop = BitmapConverter.ToBitmap(slice);
                backdropBounds = slice.Source;
            }
            catch
            {
                // snapshot doesn't cover this monitor
            }
        }

        _canvas = new RulerCanvas(board, snapper, monitor, backdrop, backdropBounds);
        Content = _canvas;

        _redraw = _canvas.InvalidateVisual;
        _board.Changed += _redraw;
        _snapper.Changed += _redraw;
        Closed += (_, _) =>
        {
            _board.Changed -= _redraw;
            _snapper.Changed -= _redraw;
        };

        // Size before showing, so it never flashes at a default geometry.
        ApplyMonitorLayout();
    }

    private void ApplyMonitorLayout()
    {
        Position = new PixelPoint(_monitor.Bounds.X, _monitor.Bounds.Y);
        Width = _monitor.Bounds.Width / _monitor.Scale;
        Height = _monitor.Bounds.Height / _monitor.Scale;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        ApplyMonitorLayout();
        Activate();
        Focus();
    }

    private double GrabRadius => GrabRadiusDip * _monitor.Scale;
    private double SnapRadius => SnapRadiusDip * _monitor.Scale;

    // Windows reports the pointer in whole physical pixels, so rounding recovers the exact pixel.
    private (int X, int Y) Physical(Point dip) => (
        _monitor.Bounds.X + (int)Math.Round(dip.X * _monitor.Scale),
        _monitor.Bounds.Y + (int)Math.Round(dip.Y * _monitor.Scale));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        var (x, y) = Physical(point.Position);
        _rawPointer = (x, y);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        // Right-click removes the ruler under the pointer.
        if (point.Properties.IsRightButtonPressed)
        {
            if (_board.HitTest(x, y, GrabRadius) is { } under)
                _board.RemoveAt(under.Index);
            Track(e.KeyModifiers);
            return;
        }
        if (!point.Properties.IsLeftButtonPressed)
            return;

        // Capture so the drag keeps tracking when it crosses onto another monitor.
        e.Pointer.Capture(_canvas);

        // Over a ruler (and not Ctrl): grab it where the pointer is. Ctrl on a ruler's end: chain a new ruler
        // from exactly that end. Otherwise start a new ruler at the snapped point, so it can begin exactly on
        // a window edge.
        var hit = _board.HitTest(x, y, GrabRadius);
        if (!ctrl && hit is not null)
        {
            _board.Press(x, y, GrabRadius);
        }
        else if (hit is { Handle: RulerHandle.Start or RulerHandle.End } end)
        {
            var l = _board.Lines[end.Index];
            var (ex, ey) = end.Handle == RulerHandle.Start ? (l.X1, l.Y1) : (l.X2, l.Y2);
            _board.Press(ex, ey, GrabRadius, startNew: true);
        }
        else
        {
            var snap = _snapper.Snap(x, y, SnapRadius);
            _board.Press(snap.X, snap.Y, GrabRadius, startNew: true);
        }
        Track(e.KeyModifiers);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _rawPointer = Physical(e.GetPosition(this));
        Track(e.KeyModifiers);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_board.IsDragging) return;

        // The release point is the final word on where the end lands, even if no move preceded it.
        _rawPointer = Physical(e.GetPosition(this));
        Track(e.KeyModifiers);
        _board.Release();
        e.Pointer.Capture(null);
        Track(e.KeyModifiers); // back to hover feedback
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _board.Release(); // e.g. focus stolen mid-drag: keep what was drawn, end the drag
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        // Pointer moved to another monitor: drop this one's crosshair, guides + loupe (the drag, if any, is
        // captured here and keeps reporting — exit doesn't fire then).
        if (_board.IsDragging) return;
        _rawPointer = null;
        _canvas.Pointer = null;
        _canvas.Hover = null;
        _canvas.Guides = [];
        _canvas.InvalidateVisual();
    }

    /// <summary>
    /// Work out everything that follows from the raw pointer and the held modifiers. Mid-drag: snap the end
    /// being dragged (not a whole ruler being moved), then let Shift straighten it. Otherwise: highlight the
    /// ruler part a press would grab, or — over empty space — show where a new ruler would snap to start.
    /// </summary>
    private void Track(KeyModifiers modifiers)
    {
        if (_rawPointer is not { } raw) return;
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        var ctrl = modifiers.HasFlag(KeyModifiers.Control);
        IReadOnlyList<SnapGuide> guides = [];
        (int X, int Y) shown = raw;
        RulerHit? hover = null;

        if (_board.IsDragging)
        {
            if (_board.SelectedHandle == RulerHandle.Body)
            {
                _board.Drag(raw.X, raw.Y, constrain: shift);
            }
            else
            {
                var snap = _snapper.Snap(raw.X, raw.Y, SnapRadius);
                _board.Drag(snap.X, snap.Y, constrain: shift);
                // Shift may have overridden a snapped axis — only trace an edge the end really sits on.
                if (_board.SelectedEnd is { } end)
                {
                    guides = KeepGuides(snap, end);
                    shown = end;
                }
            }
        }
        else
        {
            hover = ctrl ? null : _board.HitTest(raw.X, raw.Y, GrabRadius);
            if (hover is null)
            {
                var snap = _snapper.Snap(raw.X, raw.Y, SnapRadius);
                guides = KeepGuides(snap, (snap.X, snap.Y));
                shown = (snap.X, snap.Y);
            }
        }

        _canvas.Pointer = shown;
        _canvas.Guides = guides;
        _canvas.Hover = hover;
        Cursor = new Cursor(hover?.Handle switch
        {
            RulerHandle.Body => StandardCursorType.SizeAll,
            RulerHandle.Start or RulerHandle.End => StandardCursorType.Hand,
            _ => StandardCursorType.Cross,
        });
        _canvas.InvalidateVisual();
    }

    private static IReadOnlyList<SnapGuide> KeepGuides(SnapResult snap, (int X, int Y) at)
    {
        var list = new List<SnapGuide>(2);
        if (snap.GuideX is { } gx && gx.At == at.X) list.Add(gx);
        if (snap.GuideY is { } gy && gy.At == at.Y) list.Add(gy);
        return list;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;

        switch (e.Key)
        {
            case Key.Escape:
                Finished?.Invoke();
                break;
            case Key.OemComma when ctrl:
                Finished?.Invoke();
                SettingsRequested?.Invoke();
                break;
            case Key.C when ctrl:
                Copy();
                break;
            case Key.S when !ctrl:
                _snapper.Enabled = !_snapper.Enabled;
                Track(e.KeyModifiers);
                break;
            case Key.Delete or Key.Back:
                _board.RemoveSelected();
                break;
            case Key.Left: _board.Nudge(-step, 0); break;
            case Key.Right: _board.Nudge(step, 0); break;
            case Key.Up: _board.Nudge(0, -step); break;
            case Key.Down: _board.Nudge(0, step); break;
            default:
                // Shift/Ctrl pressed without moving: straighten the drag or refresh the hover at once.
                Track(e.KeyModifiers);
                return;
        }
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        Track(e.KeyModifiers);
    }

    private void Copy()
    {
        var lines = _board.Lines;
        if (lines.Count == 0)
        {
            ToastWindow.Show("Nothing measured yet — drag to draw a ruler.");
        }
        else
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            var ok = ClipboardImage.SetText(hwnd, _board.Describe());
            ToastWindow.Show(!ok
                ? "Clipboard busy — try again"
                : lines.Count == 1 ? $"Copied {lines[0].Label}" : $"Copied {lines.Count} measurements");
        }
        // The toast takes focus as it opens; take it back so the keys keep coming here.
        Dispatcher.UIThread.Post(Activate, DispatcherPriority.Background);
    }
}
