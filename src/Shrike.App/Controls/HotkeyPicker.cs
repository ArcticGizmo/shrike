using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Shrike.App.Views;
using Path = Avalonia.Controls.Shapes.Path;

namespace Shrike.App.Controls;

/// <summary>
/// A settings field for a global hotkey: shows the current chord as keycaps, records a new one in
/// <see cref="HotkeyRecorderWindow"/> when clicked, and can be cleared to leave the hotkey unbound.
/// </summary>
public sealed class HotkeyPicker : UserControl
{
    private static readonly IBrush Fg = new SolidColorBrush(Color.Parse("#EDE6DA"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9A8F7D"));
    private static readonly IBrush CapBg = new SolidColorBrush(Color.Parse("#3A2F1E"));
    private static readonly IBrush CapEdge = new SolidColorBrush(Color.Parse("#57472E"));

    private readonly StackPanel _caps = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _clear;
    private string _hotkey = "";

    /// <summary>Raised around the recorder dialog, so the owner can pause the live global hotkeys —
    /// Windows hands a registered chord to its hotkey before any window sees the keys.</summary>
    public event Action? RecordingStarted;
    public event Action? RecordingEnded;

    /// <summary>The hotkey as settings text (e.g. "Alt+Shift+Q"); empty = unbound.</summary>
    public string Hotkey
    {
        get => _hotkey;
        set
        {
            _hotkey = value?.Trim() ?? "";
            Refresh();
        }
    }

    public HotkeyPicker()
    {
        var record = new Button
        {
            Classes = { "tool" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            MinHeight = 32,
            Content = _caps,
            [ToolTip.TipProperty] = "Click, then press the shortcut you want",
        };
        record.Click += async (_, _) => await RecordAsync();

        var cross = new Path
        {
            Width = 9,
            Height = 9,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round,
            Data = Geometry.Parse("M1,1 L9,9 M9,1 L1,9"),
        };
        _clear = new Button
        {
            Classes = { "tool" },
            Content = cross,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            [ToolTip.TipProperty] = "Clear — leave this shortcut unset",
        };
        cross.Bind(Shape.StrokeProperty, _clear.GetObservable(ForegroundProperty));
        _clear.Click += (_, _) => Hotkey = "";

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(record);
        Grid.SetColumn(_clear, 1);
        grid.Children.Add(_clear);
        Content = grid;

        Refresh();
    }

    private async Task RecordAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        RecordingStarted?.Invoke();
        try
        {
            var result = await new HotkeyRecorderWindow().ShowDialog<string?>(owner);
            if (result is not null) Hotkey = result;
        }
        finally
        {
            RecordingEnded?.Invoke();
        }
    }

    private void Refresh()
    {
        _caps.Children.Clear();
        _clear.IsVisible = _hotkey.Length > 0;

        if (_hotkey.Length == 0)
        {
            _caps.Children.Add(new TextBlock { Text = "Not set — click to record", Foreground = Dim, FontSize = 12 });
            return;
        }

        var parts = _hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0) _caps.Children.Add(new TextBlock { Text = "+", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
            _caps.Children.Add(new Border
            {
                Background = CapBg,
                BorderBrush = CapEdge,
                BorderThickness = new Thickness(1, 1, 1, 2),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1),
                Child = new TextBlock
                {
                    Text = parts[i],
                    Foreground = Fg,
                    FontSize = 11,
                    FontFamily = new FontFamily("Consolas,monospace"),
                },
            });
        }
    }
}
