using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Shrike.Core.Settings;

namespace Shrike.App.Controls;

/// <summary>
/// The editor's custom-colour picker: a saturation/brightness square over a rainbow hue strip, a hex box,
/// and the user's saved colours. Every change is raised live through <see cref="ColorChanged"/> so the
/// pen previews it straight away; deciding what to remember is left to the host (on close).
/// </summary>
public sealed class ColorPickerPanel : StackPanel
{
    private readonly SaturationValueBox _svBox = new();
    private readonly HueStrip _hueStrip = new();
    private readonly Border _preview;
    private readonly TextBox _hexBox;
    private readonly WrapPanel _palette;
    private readonly TextBlock _paletteEmpty;

    private double _hue, _saturation = 1, _value = 1;
    private bool _syncingHex;

    /// <summary>Raised with the new <c>#RRGGBB</c> whenever the user changes the colour.</summary>
    public event Action<string>? ColorChanged;

    /// <summary>Raised when a saved colour's "Remove" is chosen.</summary>
    public event Action<string>? PaletteColorRemoved;

    /// <summary>Raised when Enter is pressed in the hex box, so the host can close the flyout.</summary>
    public event Action? Committed;

    public string Hex => ToHex(new HsvColor(1, _hue, _saturation, _value).ToRgb());

    public ColorPickerPanel()
    {
        Spacing = 10;
        Width = 220;

        _svBox.Height = 140;
        _svBox.Changed += (s, v) => { _saturation = s; _value = v; OnPicked(); };
        _hueStrip.Height = 14;
        _hueStrip.Changed += h => { _hue = h; _svBox.Hue = h; OnPicked(); };

        _preview = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
            BorderBrush = new SolidColorBrush(Color.Parse("#EDE6DA")), BorderThickness = new Thickness(2),
        };
        _hexBox = new TextBox
        {
            FontFamily = new FontFamily("Consolas,monospace"),
            MaxLength = 9,
            VerticalAlignment = VerticalAlignment.Center,
            [ToolTip.TipProperty] = "Hex colour, e.g. #FF6A00",
        };
        _hexBox.TextChanged += (_, _) => OnHexTyped();
        _hexBox.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Return) { e.Handled = true; Committed?.Invoke(); }
        };

        var hexRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
        hexRow.Children.Add(_preview);
        Grid.SetColumn(_hexBox, 1);
        hexRow.Children.Add(_hexBox);

        _palette = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        _paletteEmpty = new TextBlock
        {
            Text = "Colours you pick are kept here.",
            FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#8A7C68")),
        };

        Children.Add(_svBox);
        Children.Add(_hueStrip);
        Children.Add(hexRow);
        Children.Add(new TextBlock
        {
            Text = "Your colours", FontSize = 11, FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#A89A85")),
        });
        Children.Add(_palette);
        Children.Add(_paletteEmpty);
    }

    /// <summary>Show <paramref name="hex"/> without raising <see cref="ColorChanged"/>.</summary>
    public void SetColor(string hex)
    {
        if (!Color.TryParse(CustomColorPalette.Normalise(hex) ?? "#F5A524", out var color)) return;
        var hsv = color.ToHsv();
        // Greys and black carry no hue; keep the strip where it was rather than snapping to red.
        if (hsv.S > 0.001 && hsv.V > 0.001) _hue = hsv.H;
        _saturation = hsv.S;
        _value = hsv.V;
        SyncVisuals(updateHexText: true);
    }

    public void SetPalette(IReadOnlyList<string> colours)
    {
        _palette.Children.Clear();
        foreach (var hex in colours)
            _palette.Children.Add(BuildPaletteSwatch(hex));
        _palette.IsVisible = colours.Count > 0;
        _paletteEmpty.IsVisible = colours.Count == 0;
    }

    private Button BuildPaletteSwatch(string hex)
    {
        var swatch = new Button
        {
            Width = 22, Height = 22, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.Parse(hex)),
            BorderBrush = new SolidColorBrush(Color.Parse("#3A3020")), BorderThickness = new Thickness(1),
            [ToolTip.TipProperty] = hex,
        };
        swatch.Click += (_, _) =>
        {
            SetColor(hex);
            ColorChanged?.Invoke(Hex);
        };
        var remove = new MenuItem { Header = "Remove" };
        remove.Click += (_, _) => PaletteColorRemoved?.Invoke(hex);
        swatch.ContextMenu = new ContextMenu { ItemsSource = new[] { remove } };
        return swatch;
    }

    private void OnPicked()
    {
        SyncVisuals(updateHexText: true);
        ColorChanged?.Invoke(Hex);
    }

    private void OnHexTyped()
    {
        if (_syncingHex || CustomColorPalette.Normalise(_hexBox.Text) is not { } hex) return;
        if (string.Equals(hex, Hex, StringComparison.OrdinalIgnoreCase)) return;
        SetColorKeepingText(hex);
        ColorChanged?.Invoke(hex);
    }

    // Typing must not rewrite the box under the caret (e.g. "f80" → "#FF8800" mid-word).
    private void SetColorKeepingText(string hex)
    {
        if (!Color.TryParse(hex, out var color)) return;
        var hsv = color.ToHsv();
        if (hsv.S > 0.001 && hsv.V > 0.001) _hue = hsv.H;
        _saturation = hsv.S;
        _value = hsv.V;
        SyncVisuals(updateHexText: false);
    }

    private void SyncVisuals(bool updateHexText)
    {
        _svBox.Hue = _hue;
        _svBox.Saturation = _saturation;
        _svBox.Value = _value;
        _hueStrip.Hue = _hue;
        var hex = Hex;
        _preview.Background = new SolidColorBrush(Color.Parse(hex));
        if (updateHexText)
        {
            _syncingHex = true;
            _hexBox.Text = hex;
            _syncingHex = false;
        }
    }

    private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static readonly IPen MarkerOuter = new Pen(Brushes.Black, 1);
    private static readonly IPen MarkerInner = new Pen(Brushes.White, 2);

    private static void DrawMarker(DrawingContext ctx, Point at, double radius)
    {
        ctx.DrawEllipse(null, MarkerOuter, at, radius + 1.5, radius + 1.5);
        ctx.DrawEllipse(null, MarkerInner, at, radius, radius);
    }

    /// <summary>Base for the two drag-to-pick surfaces: capture the pointer and report its position.</summary>
    private abstract class PickSurface : Control, Avalonia.Rendering.ICustomHitTest
    {
        private bool _dragging;

        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

        protected abstract void Pick(Point p);

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            _dragging = true;
            e.Pointer.Capture(this);
            Pick(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_dragging) Pick(e.GetPosition(this));
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _dragging = false;
            e.Pointer.Capture(null);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            _dragging = false;
        }
    }

    private sealed class SaturationValueBox : PickSurface
    {
        private static readonly IBrush WhiteToClear = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) },
        };
        private static readonly IBrush ClearToBlack = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Colors.Black, 1) },
        };

        public double Hue { get; set { field = value; InvalidateVisual(); } }
        public double Saturation { get; set { field = value; InvalidateVisual(); } } = 1;
        public double Value { get; set { field = value; InvalidateVisual(); } } = 1;

        public event Action<double, double>? Changed;

        protected override void Pick(Point p)
        {
            var s = Math.Clamp(p.X / Math.Max(1, Bounds.Width), 0, 1);
            var v = 1 - Math.Clamp(p.Y / Math.Max(1, Bounds.Height), 0, 1);
            Changed?.Invoke(s, v);
        }

        public override void Render(DrawingContext ctx)
        {
            var rect = new Rect(Bounds.Size);
            ctx.DrawRectangle(new SolidColorBrush(new HsvColor(1, Hue, 1, 1).ToRgb()), null, rect, 6, 6);
            ctx.DrawRectangle(WhiteToClear, null, rect, 6, 6);
            ctx.DrawRectangle(ClearToBlack, null, rect, 6, 6);
            DrawMarker(ctx, new Point(Saturation * rect.Width, (1 - Value) * rect.Height), 6);
        }
    }

    private sealed class HueStrip : PickSurface
    {
        private static readonly IBrush Rainbow = BuildRainbow();

        private static IBrush BuildRainbow()
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            };
            for (var i = 0; i <= 6; i++)
                brush.GradientStops.Add(new GradientStop(new HsvColor(1, i * 60 % 360, 1, 1).ToRgb(), i / 6.0));
            return brush;
        }

        public double Hue { get; set { field = value; InvalidateVisual(); } }

        public event Action<double>? Changed;

        protected override void Pick(Point p) =>
            Changed?.Invoke(Math.Clamp(p.X / Math.Max(1, Bounds.Width), 0, 1) * 359.9);

        public override void Render(DrawingContext ctx)
        {
            var rect = new Rect(Bounds.Size);
            ctx.DrawRectangle(Rainbow, null, rect, rect.Height / 2, rect.Height / 2);
            DrawMarker(ctx, new Point(Hue / 360 * rect.Width, rect.Height / 2), rect.Height / 2 - 1);
        }
    }
}
