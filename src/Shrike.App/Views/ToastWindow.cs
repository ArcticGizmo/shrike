using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Shrike.App.Native;

namespace Shrike.App.Views;

/// <summary>
/// A small, self-dismissing notice near the bottom of the screen — used for transient recording
/// messages (e.g. "FFmpeg needed"). Borderless, topmost, click- or timeout-dismissed. Built in code so
/// it needs no styles wired up; born on the current desktop like every other Shrike surface.
/// </summary>
public sealed class ToastWindow : Window
{
    private readonly DispatcherTimer _life;

    private ToastWindow(string message)
    {
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        Content = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#F2140F0A")),
            BorderBrush = new SolidColorBrush(Color.Parse("#F5A524")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 11),
            BoxShadow = BoxShadows.Parse("0 14 36 -14 #000000"),
            Child = new TextBlock
            {
                Text = message,
                Foreground = new SolidColorBrush(Color.Parse("#EDE6DA")),
                FontSize = 13,
                MaxWidth = 360,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };

        _life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _life.Tick += (_, _) => Dismiss();
    }

    /// <summary>Create and show a toast (call on the UI thread).</summary>
    public static void Show(string message)
    {
        var toast = new ToastWindow(message);
        toast.Show();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // The monitor the user is working on, not the primary: on a multi-monitor desk a toast on another
        // screen reads as appearing somewhere random, or goes unseen.
        Screen? screen = null;
        if (OperatingSystem.IsWindows())
        {
            var (cx, cy) = CursorPosition.Get();
            screen = Screens.ScreenFromPoint(new PixelPoint(cx, cy));
        }
        screen ??= Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is not null)
        {
            var b = screen.WorkingArea;
            // ClientSize: Bounds is still the pre-SizeToContent default at Opened (see PopupPlacement).
            var wpx = (int)(ClientSize.Width * screen.Scaling);
            var hpx = (int)(ClientSize.Height * screen.Scaling);
            Position = new PixelPoint(
                b.X + (b.Width - wpx) / 2,
                b.Y + (int)(b.Height * 0.82) - hpx / 2);
        }

        // A toast that pops during a recording shouldn't land in the recording either.
        if (OperatingSystem.IsWindows())
            WindowExclusion.Hide(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);

        _life.Start();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Dismiss();
    }

    private void Dismiss()
    {
        _life.Stop();
        Close();
    }
}
