using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Shrike.App.Controls;
using Shrike.App.Imaging;
using Shrike.App.Native;
using Shrike.App.Services;
using Shrike.Core.Annotations;
using Shrike.Core.Capture;
using Shrike.Core.Imaging;
using Shrike.Core.Settings;

namespace Shrike.App.Views;

/// <summary>
/// The screenshot editor: shows a capture, lets the user annotate it (M2), and copy (PNG + DIB) or
/// save it (PNG/JPG/WebP). Export flattens the capture + annotations, then applies the destructive
/// redaction scrub. The window is reused across captures so re-opening is instant.
/// </summary>
public partial class EditorWindow : Window
{
    private CapturedImage? _capture;
    private AnnotationDocument _document = new();
    private string? _lastSavedPath;

    private RecentRing? _ring;
    private Action<CapturedImage>? _openInEditor;
    private Action? _repeatLastCapture;
    private Action? _showCaptureMenu;
    private Action? _openSettings;

    private AnnotationSurface? _surface;
    private TextBlock? _dimensions;
    private TextBlock? _status;
    private Button? _openFolderButton;
    private Button? _copyPathButton;
    private Button? _zoomLabel;
    private Border? _recentStrip;
    private StackPanel? _recentItems;
    private Border? _toolbar;
    private ScrollViewer? _toolbarScroller;
    private StackPanel? _toolbarItems;
    private SlimScrollBar? _toolbarScrollBar;
    private Button? _newCaptureButton;
    private Border? _copiedFlash;
    private Button? _customColorButton;
    private Avalonia.Controls.Shapes.Ellipse? _customColorDot;
    private readonly ColorPickerPanel _colorPicker = new();
    private readonly Flyout _colorFlyout;
    private string? _colorAtPickerOpen;

    // The layout last applied, so unrelated settings saves (e.g. a new custom colour) don't reset the toolbar.
    private (EditorToolbarPosition Position, bool Large)? _appliedLayout;

    private static readonly string[] PresetColors = ["#F5A524", "#EF4444", "#4ADE80", "#60A5FA", "#EDE6DA"];

    private Border? _textPanel;
    private TextBlock? _textPanelInfo;
    private TextBox? _textPanelText;
    private IReadOnlyList<RecognizedLine>? _textLines;
    private string _extractedText = "";
    private readonly List<int> _textLineStarts = [];
    private bool _extracting;

    private readonly List<Button> _toolButtons = [];
    private readonly List<Button> _strokeButtons = [];
    private readonly List<Button> _swatchButtons = [];
    private readonly List<LayoutTransformControl> _toolIcons = [];
    private bool _buttonsCollected;

    private readonly DispatcherTimer _copiedFlashTimer = new() { Interval = TimeSpan.FromMilliseconds(850) };
    // Bumped by every copy request so a slow encode of an older image never lands on the clipboard last.
    private int _copyGeneration;

    private const double ToolWidth = 34;
    private const double ToolSpacing = 5;

    public EditorWindow()
    {
        InitializeComponent();
        _surface = this.FindControl<AnnotationSurface>("Surface");
        _dimensions = this.FindControl<TextBlock>("Dimensions");
        _status = this.FindControl<TextBlock>("Status");
        _openFolderButton = this.FindControl<Button>("OpenFolderButton");
        _copyPathButton = this.FindControl<Button>("CopyPathButton");
        _zoomLabel = this.FindControl<Button>("ZoomLabel");
        _recentStrip = this.FindControl<Border>("RecentStrip");
        _recentItems = this.FindControl<StackPanel>("RecentItems");
        _toolbar = this.FindControl<Border>("Toolbar");
        _toolbarScroller = this.FindControl<ScrollViewer>("ToolbarScroller");
        _toolbarItems = this.FindControl<StackPanel>("ToolbarItems");
        _toolbarScrollBar = this.FindControl<SlimScrollBar>("ToolbarScrollBar");
        _newCaptureButton = this.FindControl<Button>("NewCaptureButton");
        _copiedFlash = this.FindControl<Border>("CopiedFlash");
        _customColorButton = this.FindControl<Button>("CustomColorButton");
        _customColorDot = this.FindControl<Avalonia.Controls.Shapes.Ellipse>("CustomColorDot");

        _colorFlyout = new Flyout { Content = _colorPicker, Placement = PlacementMode.BottomEdgeAlignedLeft };
        _colorFlyout.FlyoutPresenterClasses.Add("picker");
        _colorFlyout.Opening += (_, _) => OnColorPickerOpening();
        _colorFlyout.Closed += (_, _) => OnColorPickerClosed();
        _colorPicker.ColorChanged += ApplyPickedColor;
        _colorPicker.PaletteColorRemoved += RemoveCustomColor;
        _colorPicker.Committed += () => _colorFlyout.Hide();
        if (_customColorButton is not null) _customColorButton.Flyout = _colorFlyout;

        _textPanel = this.FindControl<Border>("TextPanel");
        _textPanelInfo = this.FindControl<TextBlock>("TextPanelInfo");
        _textPanelText = this.FindControl<TextBox>("TextPanelText");

        if (_surface is not null)
        {
            _surface.ZoomChanged += RefreshZoomLabel;
            _surface.CropChanged += RefreshDimensions;
            _surface.TextRegionPicked += OnTextRegionPicked;
            _surface.TextLineClicked += OnTextLineClicked;
            _surface.ColorSampled += OnColorSampled;
        }

        if (_toolbarScroller is not null)
        {
            if (_toolbarScrollBar is not null) _toolbarScrollBar.Target = _toolbarScroller;
            // Tunnel so we see the wheel before the ScrollViewer, which would otherwise ignore vertical
            // notches when only horizontal scrolling is possible.
            _toolbarScroller.AddHandler(PointerWheelChangedEvent, OnToolbarWheel, RoutingStrategies.Tunnel);
        }

        _copiedFlashTimer.Tick += (_, _) =>
        {
            _copiedFlashTimer.Stop();
            if (_copiedFlash is not null) _copiedFlash.Opacity = 0;
        };

        WrapToolIcons();
        FitToScreen();

        if (SettingsService.Instance is { } settings)
        {
            ApplyToolbarLayout(settings.Current);
            settings.Changed += ApplyToolbarLayout;
        }
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>
    /// The 1200×680 default is taller than a small screen's work area once scaled (1280×800 at 125% leaves
    /// ~600 logical px), which would push the output bar off-screen. Shrink to fit instead.
    /// </summary>
    private void FitToScreen()
    {
        if (Screens.Primary is not { } screen) return;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1;
        var maxWidth = Math.Floor(screen.WorkingArea.Width / scale * 0.96);
        var maxHeight = Math.Floor(screen.WorkingArea.Height / scale * 0.94);
        if (Width > maxWidth) Width = Math.Max(MinWidth, maxWidth);
        if (Height > maxHeight) Height = Math.Max(MinHeight, maxHeight);
    }

    // ---- toolbar layout (Settings → Editor) ----

    /// <summary>
    /// Wraps each tool button's icon in a scaler, so the accessibility size can grow the drawn icon and
    /// its shortcut badge together rather than just padding the button out.
    /// </summary>
    private void WrapToolIcons()
    {
        foreach (var button in this.GetLogicalDescendants().OfType<Button>().Where(b => b.Classes.Contains("tool")).ToList())
        {
            if (button.Content is not Control icon) continue;
            button.Content = null;
            var scaler = new LayoutTransformControl { Child = icon };
            button.Content = scaler;
            _toolIcons.Add(scaler);
        }
    }

    private void ApplyToolbarLayout(AppSettings settings)
    {
        if (_toolbar is null || _toolbarScroller is null || _toolbarItems is null || _toolbarScrollBar is null)
            return;

        var position = settings.EditorToolbarPosition;
        var side = position != EditorToolbarPosition.Top;
        var large = settings.LargeEditorIcons;
        if (_appliedLayout == (position, large)) return;
        _appliedLayout = (position, large);

        _toolbar.Classes.Set("side", side);
        _toolbar.Classes.Set("large", large);
        DockPanel.SetDock(_toolbar, position switch
        {
            EditorToolbarPosition.Left => Dock.Left,
            EditorToolbarPosition.Right => Dock.Right,
            _ => Dock.Top,
        });
        (_toolbar.BorderThickness, _toolbar.Padding) = position switch
        {
            EditorToolbarPosition.Left => (new Thickness(0, 0, 1, 0), new Thickness(10, 10, 6, 10)),
            EditorToolbarPosition.Right => (new Thickness(1, 0, 0, 0), new Thickness(6, 10, 10, 10)),
            _ => (new Thickness(0, 0, 0, 1), new Thickness(10, 8, 10, 4)),
        };

        _toolbarItems.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        _toolbarScroller.HorizontalScrollBarVisibility = side ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
        _toolbarScroller.VerticalScrollBarVisibility = side ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;

        // The scroll strip runs along the edge that faces the canvas.
        _toolbarScrollBar.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        (var barDock, _toolbarScrollBar.Margin) = position switch
        {
            EditorToolbarPosition.Left => (Dock.Right, new Thickness(4, 0, 0, 0)),
            EditorToolbarPosition.Right => (Dock.Left, new Thickness(0, 0, 4, 0)),
            _ => (Dock.Bottom, new Thickness(0, 4, 0, 0)),
        };
        DockPanel.SetDock(_toolbarScrollBar, barDock);

        // A fixed column width is what makes the groups wrap into a grid when docked to a side: three tool
        // columns normally, two when the icons are doubled so the strip doesn't eat the canvas.
        var toolWidth = large ? ToolWidth * 2 : ToolWidth;
        var columns = large ? 2 : 3;
        _toolbarItems.Width = side ? columns * toolWidth + (columns - 1) * ToolSpacing : double.NaN;

        if (_newCaptureButton is not null)
            _newCaptureButton.Content = side ? "＋ New" : "＋ New capture";

        var scale = large ? 2.0 : 1.0;
        foreach (var icon in _toolIcons)
            icon.LayoutTransform = new Avalonia.Media.ScaleTransform(scale, scale);

        // Open the picker into the canvas, away from the screen edge the toolbar is on.
        _colorFlyout.Placement = position switch
        {
            EditorToolbarPosition.Left => PlacementMode.RightEdgeAlignedTop,
            EditorToolbarPosition.Right => PlacementMode.LeftEdgeAlignedTop,
            _ => PlacementMode.BottomEdgeAlignedLeft,
        };

        _toolbarScroller.Offset = default;
    }

    /// <summary>Vertical wheel notches scroll the top toolbar sideways — it can't scroll any other way.</summary>
    private void OnToolbarWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_toolbarScroller is null || _toolbarScroller.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled)
            return;
        var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
        if (delta == 0) return;

        var max = Math.Max(0, _toolbarScroller.Extent.Width - _toolbarScroller.Viewport.Width);
        var x = Math.Clamp(_toolbarScroller.Offset.X - delta * 60, 0, max);
        _toolbarScroller.Offset = _toolbarScroller.Offset.WithX(x);
        e.Handled = true;
    }

    /// <summary>
    /// Bind the editor's recent filmstrip to the shared ring. Idempotent — the controller calls this on
    /// every capture, but we only subscribe once. <paramref name="openInEditor"/> re-opens a ring item
    /// without pushing a duplicate entry.
    /// </summary>
    public void AttachRecentRing(RecentRing ring, Action<CapturedImage> openInEditor)
    {
        _openInEditor = openInEditor;
        if (ReferenceEquals(_ring, ring))
            return;

        _ring = ring;
        ring.Changed += RebuildRecentStrip;
        RebuildRecentStrip();
    }

    /// <summary>
    /// Wire the "New capture" split button: <paramref name="repeatLast"/> repeats the last mode,
    /// <paramref name="showMenu"/> opens the full chooser. Idempotent — set on every capture.
    /// </summary>
    public void ConfigureNewCapture(Action repeatLast, Action showMenu)
    {
        _repeatLastCapture = repeatLast;
        _showCaptureMenu = showMenu;
    }

    /// <summary>Wire the bottom-right cog to the app's settings window. Idempotent — set on every capture.</summary>
    public void ConfigureSettings(Action? openSettings) => _openSettings = openSettings;

    private void OnOpenSettings(object? sender, RoutedEventArgs e) => _openSettings?.Invoke();

    /// <summary>Load a new capture into the editor, resetting annotations + per-capture state.</summary>
    public void SetCapture(CapturedImage image)
    {
        _capture = image;
        _lastSavedPath = null;
        _document = new AnnotationDocument();

        CloseTextPanel();
        _surface?.SetContent(image, _document);
        // Open ready to draw: the pen is the most common first move on a fresh screenshot.
        if (_surface is not null) _surface.Tool = AnnotationTool.Freehand;

        RefreshDimensions();
        if (_openFolderButton is not null) _openFolderButton.IsEnabled = false;
        if (_copyPathButton is not null) _copyPathButton.IsEnabled = false;
        RefreshActiveStates();
        SetStatus("Pick a tool and drag to annotate · Ctrl+Z to undo");
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        RefreshActiveStates(); // reflect the surface's tool/stroke/colour once the tree exists
    }

    // ---- new capture ----

    // Both paths minimise the editor first so it isn't in the next shot; the controller waits for the
    // minimise to settle, then captures. The editor is reused, so it reappears with the new capture
    // (or stays minimised in the taskbar if the capture is cancelled).
    private void OnNewCapture(object? sender, RoutedEventArgs e) => StartNewCapture(_repeatLastCapture);
    private void OnNewCaptureMenu(object? sender, RoutedEventArgs e) => StartNewCapture(_showCaptureMenu);

    private void StartNewCapture(Action? capture)
    {
        if (capture is null) return;
        WindowState = WindowState.Minimized;
        capture();
    }

    // ---- toolbar ----

    private void OnToolClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<AnnotationTool>(tag, out var tool))
            SelectTool(tool);
    }

    /// <summary>Switch the active annotation tool and reflect it in the toolbar + status line.</summary>
    private void SelectTool(AnnotationTool tool)
    {
        if (_surface is null) return;
        _surface.Tool = tool;
        SetStatus(tool switch
        {
            AnnotationTool.None => "Select · drag to move · drag handles to resize · knob to rotate (Shift snaps 15°)",
            AnnotationTool.Crop => "Drag to set the crop · drag the handles or inside to adjust · tiny drag outside to clear",
            AnnotationTool.Eyedropper => "Eyedropper · click the image to take its colour for drawing · Esc to cancel",
            _ => $"Tool: {tool}",
        });
        RefreshActiveStates();
    }

    /// <summary>Single-key shortcut for each drawing tool (GIMP-inspired mnemonics; shown on the icons).</summary>
    private static AnnotationTool? ToolForKey(Key key) => key switch
    {
        Key.S => AnnotationTool.None,
        Key.R => AnnotationTool.Rectangle,
        Key.E => AnnotationTool.Ellipse,
        Key.L => AnnotationTool.Line,
        Key.A => AnnotationTool.Arrow,
        Key.F => AnnotationTool.Freehand,
        Key.H => AnnotationTool.Highlight,
        Key.T => AnnotationTool.Text,
        Key.N => AnnotationTool.StepBadge,
        Key.B => AnnotationTool.Redaction,
        Key.C => AnnotationTool.Crop,
        Key.P => AnnotationTool.Eyedropper,
        _ => null,
    };

    private void OnColorClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex } && _surface is not null)
        {
            _surface.StrokeColorHex = hex;
            SetStatus($"Colour {hex}");
            RefreshActiveStates();
        }
    }

    // ---- custom colour picker ----

    private void OnColorPickerOpening()
    {
        var current = _surface?.StrokeColorHex ?? PresetColors[0];
        _colorAtPickerOpen = current;
        _colorPicker.SetColor(current);
        _colorPicker.SetPalette(CustomColorPalette.Parse(SettingsService.Instance?.Current.CustomColors));
    }

    private void ApplyPickedColor(string hex)
    {
        if (_surface is null) return;
        _surface.StrokeColorHex = hex;
        SetStatus($"Colour {hex}");
        RefreshActiveStates();
    }

    /// <summary>A colour picked here is remembered once the picker closes, so dragging through the
    /// spectrum leaves one palette entry rather than dozens.</summary>
    private void OnColorPickerClosed()
    {
        var picked = CustomColorPalette.Normalise(_surface?.StrokeColorHex);
        if (picked is null || string.Equals(picked, CustomColorPalette.Normalise(_colorAtPickerOpen), StringComparison.OrdinalIgnoreCase))
            return;
        if (PresetColors.Contains(picked, StringComparer.OrdinalIgnoreCase)) return;
        if (SettingsService.Instance is { } settings)
            settings.Update(settings.Current with { CustomColors = CustomColorPalette.Add(settings.Current.CustomColors, picked) });
    }

    private void RemoveCustomColor(string hex)
    {
        if (SettingsService.Instance is not { } settings) return;
        settings.Update(settings.Current with { CustomColors = CustomColorPalette.Remove(settings.Current.CustomColors, hex) });
        _colorPicker.SetPalette(CustomColorPalette.Parse(settings.Current.CustomColors));
    }

    /// <summary>
    /// The eyedropper picked a colour: open the same HEX / RGB / HSL panel as the capture menu's Pick colour,
    /// with an extra row to draw with it.
    /// </summary>
    private void OnColorSampled(PixelColor color)
    {
        RefreshActiveStates(); // the surface went back to the previous tool
        SetStatus($"Picked {color.Hex}");
        if (!OperatingSystem.IsWindows()) return;
        var (x, y) = CursorPosition.Get();
        ColorResultWindow.Show(color, new PixelPoint(x, y), () => UseAsDrawingColor(color.Hex));
    }

    /// <summary>Draw with a picked colour, keeping it in the custom palette like a colour-picker choice.</summary>
    private void UseAsDrawingColor(string hex)
    {
        if (_surface is null) return;
        _surface.StrokeColorHex = hex;
        RefreshActiveStates();
        SetStatus($"Colour {hex}");
        if (PresetColors.Contains(hex, StringComparer.OrdinalIgnoreCase)) return;
        if (SettingsService.Instance is { } settings)
            settings.Update(settings.Current with { CustomColors = CustomColorPalette.Add(settings.Current.CustomColors, hex) });
    }

    private void OnStrokeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string width } && _surface is not null
            && double.TryParse(width, out var w))
        {
            _surface.StrokeWidth = w;
            SetStatus($"Stroke {w:0}px");
            RefreshActiveStates();
        }
    }

    /// <summary>Highlight the tool/stroke/colour buttons that match the surface's current settings.</summary>
    private void RefreshActiveStates()
    {
        if (_surface is null) return;
        EnsureButtonsCollected();

        foreach (var b in _toolButtons)
            b.Classes.Set("active", b.Tag is string t && Enum.TryParse<AnnotationTool>(t, out var tool) && tool == _surface.Tool);

        foreach (var b in _strokeButtons)
            b.Classes.Set("active", b.Tag is string t && double.TryParse(t, out var w) && Math.Abs(w - _surface.StrokeWidth) < 0.01);

        foreach (var b in _swatchButtons)
            b.Classes.Set("active", b.Tag is string hex && string.Equals(hex, _surface.StrokeColorHex, StringComparison.OrdinalIgnoreCase));

        var custom = !PresetColors.Contains(_surface.StrokeColorHex, StringComparer.OrdinalIgnoreCase);
        _customColorButton?.Classes.Set("active", custom);
        if (_customColorDot is not null)
        {
            _customColorDot.IsVisible = custom;
            if (custom && Avalonia.Media.Color.TryParse(_surface.StrokeColorHex, out var colour))
                _customColorDot.Fill = new Avalonia.Media.SolidColorBrush(colour);
        }
    }

    private void EnsureButtonsCollected()
    {
        if (_buttonsCollected) return;
        _toolButtons.Clear();
        _strokeButtons.Clear();
        _swatchButtons.Clear();
        Collect(this);
        // Only mark collected once the visual tree actually yielded buttons.
        if (_toolButtons.Count > 0) _buttonsCollected = true;

        void Collect(Visual root)
        {
            foreach (var child in root.GetVisualChildren())
            {
                if (child is Button b)
                {
                    if (b.Classes.Contains("tool")) _toolButtons.Add(b);
                    else if (b.Classes.Contains("stroke")) _strokeButtons.Add(b);
                    else if (b.Classes.Contains("swatch")) _swatchButtons.Add(b);
                }
                Collect(child);
            }
        }
    }

    private void OnUndo(object? sender, RoutedEventArgs e) => Undo();
    private void OnRedo(object? sender, RoutedEventArgs e) => Redo();

    // Undo/redo can invalidate the selection's index, so drop it first.
    private void Undo() { _surface?.ClearSelection(); _document.Undo(); }
    private void Redo() { _surface?.ClearSelection(); _document.Redo(); }

    // ---- clipboard (Ctrl+C / Ctrl+V / Ctrl+D) ----

    /// <summary>Ctrl+C: copy the selected graphic if there is one; otherwise copy the whole image (the Copy button).</summary>
    private void CopyToClipboard()
    {
        if (_surface?.CopySelection() == true)
            SetStatus("Graphic copied — Ctrl+V to paste, Ctrl+D to duplicate");
        else if (BuildExport() is { } image)
            CopyImage(image);
    }

    private void PasteAnnotation()
    {
        if (_surface?.Paste() != true) return;
        RefreshActiveStates(); // paste dropped us into the Select tool
        SetStatus("Pasted — drag to reposition");
    }

    private void DuplicateAnnotation()
    {
        if (_surface?.DuplicateSelection() != true) return;
        RefreshActiveStates();
        SetStatus("Duplicated — drag to reposition");
    }

    // ---- text extraction ----

    private void OnExtractTextWhole(object? sender, RoutedEventArgs e) => _ = ExtractTextAsync(null);

    private void OnExtractTextArea(object? sender, RoutedEventArgs e)
    {
        if (_surface is null || _capture is null) return;
        _surface.BeginTextRegionPick();
        RefreshActiveStates();
        SetStatus("Drag a box over the text to extract · Esc to cancel");
    }

    private void OnTextRegionPicked(RectD? area)
    {
        RefreshActiveStates();
        if (area is null)
        {
            SetStatus("No area picked — drag a box over the text");
            return;
        }
        _ = ExtractTextAsync(area);
    }

    /// <summary>OCR the given area (image px), or the export area (crop if set, else the whole image) when null.</summary>
    private async Task ExtractTextAsync(RectD? area)
    {
        if (_surface is null || _capture is null || _extracting) return;
        if (!TextRecognizer.IsAvailable)
        {
            SetStatus("Text extraction needs a Windows language pack with OCR — Settings › Time & language › Language & region.");
            return;
        }

        // Read the export view, not the raw capture, so text under a redaction can't be pulled back out.
        var flattened = _surface.RenderFlattened() ?? _capture;
        var source = Redaction.Apply(flattened, _document.RedactionRects());

        var scan = area ?? _surface.CropRect ?? new RectD(0, 0, source.Width, source.Height);
        var x = Math.Clamp((int)Math.Floor(scan.X), 0, source.Width - 1);
        var y = Math.Clamp((int)Math.Floor(scan.Y), 0, source.Height - 1);
        var w = Math.Clamp((int)Math.Ceiling(scan.X + scan.Width) - x, 1, source.Width - x);
        var h = Math.Clamp((int)Math.Ceiling(scan.Y + scan.Height) - y, 1, source.Height - y);
        var isWhole = x == 0 && y == 0 && w == source.Width && h == source.Height;
        var input = isWhole ? source : source.Crop(new PixelBounds(source.Source.X + x, source.Source.Y + y, w, h));

        var capture = _capture;
        _extracting = true;
        SetStatus("Reading text…");
        try
        {
            var result = await Task.Run(() => TextRecognizer.RecognizeAsync(input));
            if (!ReferenceEquals(capture, _capture)) return; // a different capture was opened meanwhile
            if (result is null)
            {
                SetStatus("Text extraction isn't available on this machine.");
                return;
            }

            var lines = result.Lines
                .Select(l => l with { Bounds = l.Bounds with { X = l.Bounds.X + x, Y = l.Bounds.Y + y } })
                .ToList();
            ShowTextResults(lines, isWhole ? null : new RectD(x, y, w, h), result);
        }
        catch (Exception ex)
        {
            SetStatus($"Text extraction failed: {ex.Message}");
        }
        finally
        {
            _extracting = false;
        }
    }

    private void ShowTextResults(IReadOnlyList<RecognizedLine> lines, RectD? scannedArea, RecognitionResult result)
    {
        _textLines = lines;
        _textLineStarts.Clear();
        var offset = 0;
        foreach (var line in lines)
        {
            _textLineStarts.Add(offset);
            offset += line.Text.Length + 1;
        }
        _extractedText = string.Join("\n", lines.Select(l => l.Text));

        if (_textPanelText is not null) _textPanelText.Text = _extractedText;
        if (_textPanelInfo is not null)
            _textPanelInfo.Text = lines.Count == 0
                ? $"No text found · {result.Elapsed.TotalMilliseconds:0} ms · {result.Language}"
                : $"{lines.Count} {(lines.Count == 1 ? "line" : "lines")} · {result.Elapsed.TotalMilliseconds:0} ms · {result.Language}\nClick a highlighted line on the image to copy it.";
        if (_textPanel is not null) _textPanel.IsVisible = true;
        _surface?.SetTextOverlay(lines, scannedArea);

        SetStatus(lines.Count == 0
            ? "No text found"
            : $"Found {lines.Count} {(lines.Count == 1 ? "line" : "lines")} — click one on the image to copy it, or Copy all");
    }

    private void OnTextLineClicked(int index)
    {
        if (_textLines is null || index < 0 || index >= _textLines.Count) return;
        var text = _textLines[index].Text;
        CopyText(text, $"Copied “{Ellipsize(text, 60)}”");

        // Mirror the click in the panel, unless the user has edited the text and the offsets no longer line up.
        if (_textPanelText is not null && _textPanelText.Text == _extractedText)
        {
            _textPanelText.SelectionStart = _textLineStarts[index];
            _textPanelText.SelectionEnd = _textLineStarts[index] + text.Length;
        }
    }

    private void OnCopyAllText(object? sender, RoutedEventArgs e)
    {
        var text = _textPanelText?.Text ?? "";
        if (text.Length == 0) { SetStatus("Nothing to copy"); return; }
        CopyText(text, "Extracted text copied to clipboard.");
    }

    private void OnCloseTextPanel(object? sender, RoutedEventArgs e) => CloseTextPanel();

    private void CloseTextPanel()
    {
        _textLines = null;
        _extractedText = "";
        _textLineStarts.Clear();
        if (_textPanel is not null) _textPanel.IsVisible = false;
        if (_textPanelText is not null) _textPanelText.Text = "";
        if (_surface?.HasTextOverlay == true) _surface.SetTextOverlay(null, null);
    }

    private void CopyText(string text, string successStatus)
    {
        if (!OperatingSystem.IsWindows()) return;
        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        SetStatus(ClipboardImage.SetText(hwnd, text) ? successStatus : "Couldn't reach the clipboard — try again.");
    }

    private static string Ellipsize(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    // ---- zoom ----

    private void OnZoomIn(object? sender, RoutedEventArgs e) => _surface?.ZoomIn();
    private void OnZoomOut(object? sender, RoutedEventArgs e) => _surface?.ZoomOut();
    private void OnZoomFit(object? sender, RoutedEventArgs e) => _surface?.ZoomToFit();
    private void OnZoomActual(object? sender, RoutedEventArgs e) => _surface?.ZoomToActual();

    /// <summary>Reflect the surface's zoom in the toolbar button ("Fit" or a percentage).</summary>
    private void RefreshZoomLabel()
    {
        if (_zoomLabel is null || _surface is null) return;
        _zoomLabel.Content = _surface.IsFit ? "Fit" : $"{_surface.ZoomPercent:0}%";
    }

    /// <summary>Show the export size in the readout, flagging when a crop is active.</summary>
    private void RefreshDimensions()
    {
        if (_dimensions is null || _surface is null) return;
        var (w, h) = _surface.EffectiveSize();
        _dimensions.Text = _surface.IsCropped ? $"{w} × {h} (cropped)" : $"{w} × {h}";
    }

    // ---- recent filmstrip ----

    /// <summary>Rebuild the thumbnail strip from the ring (newest first); hide it when the ring is empty.</summary>
    private void RebuildRecentStrip()
    {
        if (_recentItems is null || _recentStrip is null || _ring is null)
            return;

        _recentItems.Children.Clear();

        if (_ring.Count == 0)
        {
            _recentStrip.IsVisible = false;
            return;
        }

        foreach (var item in _ring.Items)
            _recentItems.Children.Add(BuildThumbButton(item));

        _recentStrip.IsVisible = true;
    }

    private Button BuildThumbButton(RecentCapture item)
    {
        var image = new Image
        {
            Source = BitmapConverter.ToBitmap(item.Thumbnail),
            Height = 46,
            Stretch = Avalonia.Media.Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);

        var button = new Button
        {
            Classes = { "recent" },
            Content = image,
            [ToolTip.TipProperty] = $"{item.CapturedAt.LocalDateTime:HH:mm:ss} · {item.Image.Width}×{item.Image.Height}",
        };
        // Click re-opens; the context menu carries copy / save / delete.
        button.Click += (_, _) => _openInEditor?.Invoke(item.Image);

        var copy = new MenuItem { Header = "Copy" };
        copy.Click += (_, _) => CopyImage(item.Image);
        var save = new MenuItem { Header = "Save as…" };
        save.Click += async (_, _) => await SaveImageAsync(item.Image);
        var delete = new MenuItem { Header = "Delete" };
        delete.Click += (_, _) => _ring?.Remove(item);

        button.ContextMenu = new ContextMenu { ItemsSource = new[] { copy, save, delete } };
        return button;
    }

    private void CopyImage(CapturedImage image, string copiedStatus = "Copied to clipboard — PNG + bitmap.")
        => _ = CopyImageAsync(image, copiedStatus);

    private async Task CopyImageAsync(CapturedImage image, string copiedStatus)
    {
        if (!OperatingSystem.IsWindows())
            return;
        var generation = ++_copyGeneration;
        var data = await CaptureClipboard.EncodeAsync(image);
        if (generation != _copyGeneration) return;

        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (CaptureClipboard.Set(hwnd, data))
        {
            SetStatus(copiedStatus);
            ShowCopiedFlash();
        }
        else
        {
            SetStatus("Couldn't reach the clipboard — try again.");
        }
    }

    /// <summary>
    /// Put a fresh capture on the clipboard as it opens (Settings → "Copy screenshots automatically"), so
    /// a shot that needs no markup can be pasted without touching the editor.
    /// </summary>
    public void CopyCaptureOnOpen()
    {
        // Nothing is drawn yet, so the raw capture is the export; skips the UI-thread flatten.
        if (_capture is { } image)
            CopyImage(image, "Copied to clipboard · annotate, then Copy (Ctrl+C) to include your marks");
    }

    private void ShowCopiedFlash()
    {
        if (_copiedFlash is null) return;
        _copiedFlash.Opacity = 1;
        _copiedFlashTimer.Stop();
        _copiedFlashTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_ring is not null)
            _ring.Changed -= RebuildRecentStrip;
        if (SettingsService.Instance is { } settings)
            settings.Changed -= ApplyToolbarLayout;
        _copiedFlashTimer.Stop();
        base.OnClosed(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Let the in-place text editor own the keyboard while a label is being typed.
        if (_surface?.IsEditingText == true || e.Handled) return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            // Each Esc backs out one layer, like most editors: an area/colour pick, then a selected graphic, then
            // the extracted-text panel, and only then the editor itself.
            if (_surface?.IsPickingTextRegion == true)
            {
                _surface.CancelTextRegionPick();
                RefreshActiveStates();
                SetStatus("Text extraction cancelled");
            }
            else if (_surface?.IsPickingColor == true)
            {
                _surface.CancelColorPick();
                RefreshActiveStates();
                SetStatus("Colour pick cancelled");
            }
            else if (_surface?.HasSelection == true) _surface.ClearSelection();
            else if (_textPanel?.IsVisible == true) CloseTextPanel();
            else Close();
            e.Handled = true;
            return;
        }

        // The extracted-text panel is editable, so its keystrokes must not fire tool shortcuts.
        if (e.Source is Visual source && source.FindAncestorOfType<TextBox>(includeSelf: true) is not null) return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Redo();
            else if (e.Key == Key.Z) Undo();
            else if (e.Key == Key.Y) Redo();
            // Clipboard: Ctrl+C copies the selected graphic (else the whole image), Ctrl+V pastes it,
            // Ctrl+D duplicates the selection in place. Paste/duplicate land offset and ready to drag.
            else if (e.Key == Key.C) { CopyToClipboard(); e.Handled = true; }
            else if (e.Key == Key.V) { PasteAnnotation(); e.Handled = true; }
            else if (e.Key == Key.D) { DuplicateAnnotation(); e.Handled = true; }
            // Zoom: Ctrl++ / Ctrl+= (in), Ctrl+- (out), Ctrl+0 (fit), Ctrl+1 (100%).
            else if (e.Key is Key.OemPlus or Key.Add) { _surface?.ZoomIn(); e.Handled = true; }
            else if (e.Key is Key.OemMinus or Key.Subtract) { _surface?.ZoomOut(); e.Handled = true; }
            else if (e.Key is Key.D0 or Key.NumPad0) { _surface?.ZoomToFit(); e.Handled = true; }
            else if (e.Key is Key.D1 or Key.NumPad1) { _surface?.ZoomToActual(); e.Handled = true; }
            // Ctrl+, opens Settings (same as the cog).
            else if (e.Key == Key.OemComma) { _openSettings?.Invoke(); e.Handled = true; }
        }
        else if (e.Key is Key.Delete or Key.Back) { _surface?.DeleteSelected(); e.Handled = true; }
        // Single-key tool shortcuts (no Ctrl/Alt). Suppressed while typing a text label by the guard above.
        else if (!e.KeyModifiers.HasFlag(KeyModifiers.Alt) && ToolForKey(e.Key) is { } tool)
        {
            SelectTool(tool);
            e.Handled = true;
        }
    }

    // ---- export ----

    /// <summary>
    /// Flatten the capture + annotations, apply the destructive redaction scrub (in full-image
    /// coordinates), then crop to the export region last.
    /// </summary>
    private CapturedImage? BuildExport()
    {
        var flattened = _surface?.RenderFlattened() ?? _capture;
        if (flattened is null) return null;
        var redacted = Redaction.Apply(flattened, _document.RedactionRects());
        return _surface?.ApplyExportCrop(redacted) ?? redacted;
    }

    private void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (BuildExport() is { } image)
            CopyImage(image);
    }

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (BuildExport() is { } image)
            await SaveImageAsync(image);
    }

    private async Task SaveImageAsync(CapturedImage image)
    {
        var suggested = CaptureNaming.Expand(CaptureNaming.DefaultTemplate, image.CapturedAt);
        var settings = Shrike.App.Services.SettingsService.Instance?.Current;

        var defaultExt = settings?.DefaultImageFormat switch
        {
            Shrike.Core.Imaging.ImageFormatKind.Jpeg => "jpg",
            Shrike.Core.Imaging.ImageFormatKind.WebP => "webp",
            _ => "png",
        };
        IStorageFolder? start = null;
        if (settings?.DefaultSaveDirectory is { } dir && Directory.Exists(dir))
            start = await StorageProvider.TryGetFolderFromPathAsync(dir);

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save capture",
            SuggestedFileName = suggested,
            DefaultExtension = defaultExt,
            SuggestedStartLocation = start,
            FileTypeChoices =
            [
                new FilePickerFileType("PNG image") { Patterns = ["*.png"], MimeTypes = ["image/png"] },
                new FilePickerFileType("JPEG image") { Patterns = ["*.jpg", "*.jpeg"], MimeTypes = ["image/jpeg"] },
                new FilePickerFileType("WebP image") { Patterns = ["*.webp"], MimeTypes = ["image/webp"] },
            ],
        });

        if (file is null)
            return;

        var path = file.TryGetLocalPath() ?? file.Path.LocalPath;
        var format = FormatFromExtension(Path.GetExtension(path));

        try
        {
            await File.WriteAllBytesAsync(path, ImageCodec.Encode(image, format));

            _lastSavedPath = path;
            if (_openFolderButton is not null) _openFolderButton.IsEnabled = true;
            if (_copyPathButton is not null) _copyPathButton.IsEnabled = true;
            SetStatus($"Saved {format} → {path}");
        }
        catch (Exception ex)
        {
            SetStatus($"Save failed: {ex.Message}");
        }
    }

    private void OnOpenFolder(object? sender, RoutedEventArgs e)
    {
        if (_lastSavedPath is null || !OperatingSystem.IsWindows())
            return;

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_lastSavedPath}\"")
        {
            UseShellExecute = true,
        });
    }

    private void OnCopyPath(object? sender, RoutedEventArgs e)
    {
        if (_lastSavedPath is null || !OperatingSystem.IsWindows())
            return;

        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        SetStatus(ClipboardImage.SetText(hwnd, _lastSavedPath)
            ? "Path copied to clipboard."
            : "Couldn't reach the clipboard — try again.");
    }

    private static ImageFormatKind FormatFromExtension(string extension) =>
        extension.ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => ImageFormatKind.Jpeg,
            ".webp" => ImageFormatKind.WebP,
            _ => ImageFormatKind.Png,
        };

    private void SetStatus(string text)
    {
        if (_status is not null) _status.Text = text;
    }
}
