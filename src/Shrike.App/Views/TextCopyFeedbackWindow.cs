using System.Diagnostics;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Shrike.App.Native;
using Shrike.Core.Capture;
using Path = Avalonia.Controls.Shapes.Path;

namespace Shrike.App.Views;

/// <summary>
/// Copy-text feedback shown where the user was looking rather than in a far-off toast: the picked region
/// keeps its frame with a spinner over it while OCR runs, then a result pill grows out of the spinner and
/// settles beside the region before everything fades. Click-through, non-activating and capture-excluded,
/// so it never blocks the app underneath or lands in a later capture.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TextCopyFeedbackWindow : Window
{
    private enum Phase { Working, Revealing, Holding, Leaving, Done }

    private const double SpinnerDiameter = 44;
    private const double PillGap = 12;
    private const double EdgeMargin = 8;
    private const double PillStartScale = 0.3;

    // A very fast OCR would otherwise flash the spinner for a frame, and the pill would appear to come from nowhere.
    private static readonly TimeSpan MinSpin = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan RevealTime = TimeSpan.FromMilliseconds(340);
    private static readonly TimeSpan LeaveTime = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan SuccessHold = TimeSpan.FromMilliseconds(1400);
    // Errors carry advice (e.g. which setting to change), so they stay long enough to read.
    private static readonly TimeSpan ErrorHold = TimeSpan.FromMilliseconds(3600);

    private static readonly Color Accent = Color.Parse("#F5A524");
    private static readonly Color ErrorRed = Color.Parse("#E5484D");

    private readonly MonitorInfo _monitor;
    private readonly double _scale;
    private readonly PixelBounds _region;

    private readonly Canvas _root = new();
    private readonly Path _scrim = new() { Fill = Brush("#26000000"), IsHitTestVisible = false };
    private readonly Rectangle _frame = new() { Stroke = new SolidColorBrush(Accent), StrokeThickness = 1.5, IsHitTestVisible = false };

    private readonly Panel _spinner;
    private readonly RotateTransform _spinRotation = new();
    private readonly ScaleTransform _spinnerScale = new(1, 1);

    private readonly Border _pill;
    private readonly Border _pillBadge;
    private readonly Path _pillGlyph;
    private readonly TextBlock _pillTitle;
    private readonly TextBlock _pillDetail;
    private readonly ScaleTransform _pillScale = new(PillStartScale, PillStartScale);
    private readonly TranslateTransform _pillShift = new();

    private readonly DispatcherTimer _ticker;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Phase _phase = Phase.Working;
    private TimeSpan _phaseStart;
    private TimeSpan _hold = SuccessHold;
    private bool _resultReady;
    private Vector _pillStartShift;
    private Rect _workArea;

    // Parameterless ctor for the XAML designer only.
    public TextCopyFeedbackWindow()
        : this(new PixelBounds(200, 200, 400, 120), [new MonitorInfo(new PixelBounds(0, 0, 1920, 1080), 1.0, true)])
    {
    }

    internal TextCopyFeedbackWindow(PixelBounds region, IReadOnlyList<MonitorInfo> monitors)
    {
        _region = region.Normalized();
        _monitor = RecordingRegionWindow.MonitorFor(_region, monitors);
        _scale = _monitor.Scale <= 0 ? 1.0 : _monitor.Scale;

        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "Shrike Copy Text";

        _spinner = BuildSpinner();
        (_pill, _pillBadge, _pillGlyph, _pillTitle, _pillDetail) = BuildPill();

        _root.Children.Add(_scrim);
        _root.Children.Add(_frame);
        _root.Children.Add(_spinner);
        _root.Children.Add(_pill);
        Content = _root;

        _ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => Tick());
    }

    /// <summary>Report the outcome: the spinner gives way to a pill carrying <paramref name="title"/> (and an
    /// optional muted <paramref name="detail"/> line), which then fades with the frame.</summary>
    internal void ShowResult(bool success, string title, string? detail = null)
    {
        if (_phase != Phase.Working) return;

        _pillTitle.Text = title;
        _pillDetail.Text = detail ?? "";
        _pillDetail.IsVisible = !string.IsNullOrEmpty(detail);
        _pillBadge.Background = new SolidColorBrush(success ? Accent : ErrorRed);
        _pillGlyph.Data = Geometry.Parse(success ? "M 3.5,8.5 L 6.8,11.6 L 12.5,4.8" : "M 8,3.6 L 8,9 M 8,12.1 L 8,12.4");
        _pill.BorderBrush = new SolidColorBrush(success ? Accent : ErrorRed);
        _hold = success ? SuccessHold : ErrorHold;
        _resultReady = true;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        Position = new PixelPoint(_monitor.Bounds.X, _monitor.Bounds.Y);
        Width = _monitor.Bounds.Width / _scale;
        Height = _monitor.Bounds.Height / _scale;
        _workArea = LocalWorkArea();
        PlaceRegionChrome();

        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        WindowExclusion.Hide(hwnd);
        WindowExclusion.MakeClickThrough(hwnd);
        WindowExclusion.MakeNonActivating(hwnd);

        _ticker.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _ticker.Stop();
        _phase = Phase.Done;
        base.OnClosed(e);
    }

    private void Tick()
    {
        var now = _clock.Elapsed;
        _spinRotation.Angle = now.TotalMilliseconds * 0.42 % 360;

        switch (_phase)
        {
            case Phase.Working:
                if (_resultReady && now >= MinSpin)
                    BeginReveal(now);
                break;

            case Phase.Revealing:
            {
                var t = Progress(now, RevealTime);
                var move = EaseOutCubic(t);
                var pop = EaseOutBack(t);

                _pillShift.X = _pillStartShift.X * (1 - move);
                _pillShift.Y = _pillStartShift.Y * (1 - move);
                var s = PillStartScale + (1 - PillStartScale) * pop;
                _pillScale.ScaleX = s;
                _pillScale.ScaleY = s;
                _pill.Opacity = Math.Min(1, t * 2.5);

                // The spinner shrinks into the pill's starting point so the handover reads as one object.
                var gone = Math.Min(1, t / 0.6);
                _spinner.Opacity = 1 - gone;
                _spinnerScale.ScaleX = _spinnerScale.ScaleY = 1 - 0.5 * gone;
                _scrim.Opacity = 1 - move;

                if (t >= 1) Enter(Phase.Holding, now);
                break;
            }

            case Phase.Holding:
                if (now - _phaseStart >= _hold)
                    Enter(Phase.Leaving, now);
                break;

            case Phase.Leaving:
            {
                var t = Progress(now, LeaveTime);
                _root.Opacity = 1 - t;
                if (t >= 1)
                {
                    _phase = Phase.Done;
                    _ticker.Stop();
                    Close();
                }
                break;
            }
        }
    }

    private void BeginReveal(TimeSpan now)
    {
        _pill.Measure(Size.Infinity);
        var size = _pill.DesiredSize;
        var r = ToLocal(_region);
        var area = _workArea;

        // Beside the region rather than over it, so the text just copied stays readable; below first, then
        // above, and over the region's centre only when neither side has room.
        double top;
        if (r.Bottom + PillGap + size.Height <= area.Bottom - EdgeMargin)
            top = r.Bottom + PillGap;
        else if (r.Y - PillGap - size.Height >= area.Y + EdgeMargin)
            top = r.Y - PillGap - size.Height;
        else
            top = r.Center.Y - size.Height / 2;

        var left = Math.Clamp(r.Center.X - size.Width / 2,
            area.X + EdgeMargin, Math.Max(area.X + EdgeMargin, area.Right - size.Width - EdgeMargin));

        Canvas.SetLeft(_pill, left);
        Canvas.SetTop(_pill, top);

        var pillCentre = new Point(left + size.Width / 2, top + size.Height / 2);
        _pillStartShift = r.Center - pillCentre;
        _pillShift.X = _pillStartShift.X;
        _pillShift.Y = _pillStartShift.Y;

        Enter(Phase.Revealing, now);
    }

    private void Enter(Phase phase, TimeSpan now)
    {
        _phase = phase;
        _phaseStart = now;
    }

    private double Progress(TimeSpan now, TimeSpan duration)
        => Math.Clamp((now - _phaseStart).TotalMilliseconds / duration.TotalMilliseconds, 0, 1);

    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);

    private static double EaseOutBack(double t)
    {
        const double c1 = 1.4;
        const double c3 = c1 + 1;
        return 1 + c3 * Math.Pow(t - 1, 3) + c1 * Math.Pow(t - 1, 2);
    }

    private void PlaceRegionChrome()
    {
        var r = ToLocal(_region);

        Canvas.SetLeft(_frame, r.X);
        Canvas.SetTop(_frame, r.Y);
        _frame.Width = r.Width;
        _frame.Height = r.Height;

        var full = new RectangleGeometry(new Rect(0, 0, Width, Height));
        _scrim.Data = r.Width > 0 && r.Height > 0
            ? new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(r))
            : full;

        Canvas.SetLeft(_spinner, r.Center.X - SpinnerDiameter / 2);
        Canvas.SetTop(_spinner, r.Center.Y - SpinnerDiameter / 2);
    }

    /// <summary>The monitor's work area (minus the taskbar) in this window's local DIPs, so the pill never
    /// settles behind the taskbar.</summary>
    private Rect LocalWorkArea()
    {
        var full = new Rect(0, 0, Width, Height);
        var centre = new PixelPoint(_monitor.Bounds.X + _monitor.Bounds.Width / 2, _monitor.Bounds.Y + _monitor.Bounds.Height / 2);
        if (Screens.ScreenFromPoint(centre) is not { } screen) return full;

        var wa = screen.WorkingArea;
        var local = new Rect(
            (wa.X - _monitor.Bounds.X) / _scale,
            (wa.Y - _monitor.Bounds.Y) / _scale,
            wa.Width / _scale,
            wa.Height / _scale);
        return local.Intersect(full) is { Width: > 0, Height: > 0 } clipped ? clipped : full;
    }

    private Panel BuildSpinner()
    {
        var arc = new Arc
        {
            Width = 24,
            Height = 24,
            StartAngle = 0,
            SweepAngle = 110,
            Stroke = new SolidColorBrush(Accent),
            StrokeThickness = 3,
            StrokeLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = _spinRotation,
        };

        return new Panel
        {
            Width = SpinnerDiameter,
            Height = SpinnerDiameter,
            IsHitTestVisible = false,
            RenderTransform = _spinnerScale,
            Children =
            {
                new Ellipse
                {
                    Fill = Brush("#E614110D"),
                    Stroke = Brush("#55F5A524"),
                    StrokeThickness = 1,
                },
                new Ellipse
                {
                    Width = 24,
                    Height = 24,
                    Stroke = Brush("#33F5A524"),
                    StrokeThickness = 3,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                arc,
            },
        };
    }

    private (Border Pill, Border Badge, Path Glyph, TextBlock Title, TextBlock Detail) BuildPill()
    {
        var glyph = new Path
        {
            Stroke = Brush("#14110D"),
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 16,
            Height = 16,
        };
        var badge = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Accent),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Viewbox { Width = 14, Height = 14, Child = glyph },
        };
        var title = new TextBlock
        {
            Foreground = Brush("#EDE6DA"),
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        var detail = new TextBlock
        {
            Foreground = Brush("#A89A84"),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };

        var pill = new Border
        {
            Background = Brush("#F2140F0A"),
            BorderBrush = new SolidColorBrush(Accent),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 16, 9),
            BoxShadow = BoxShadows.Parse("0 14 36 -14 #000000"),
            MaxWidth = 380,
            IsHitTestVisible = false,
            // Hidden by opacity, not IsVisible, so it still measures for placement before the reveal.
            Opacity = 0,
            RenderTransform = new TransformGroup { Children = { _pillScale, _pillShift } },
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children =
                {
                    badge,
                    new StackPanel
                    {
                        Spacing = 1,
                        VerticalAlignment = VerticalAlignment.Center,
                        MaxWidth = 320,
                        Children = { title, detail },
                    },
                },
            },
        };

        return (pill, badge, glyph, title, detail);
    }

    private Rect ToLocal(PixelBounds b) => new(
        (b.X - _monitor.Bounds.X) / _scale,
        (b.Y - _monitor.Bounds.Y) / _scale,
        b.Width / _scale,
        b.Height / _scale);

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}
