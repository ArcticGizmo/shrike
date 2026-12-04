using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Shrike.Core.Hotkeys;

namespace Shrike.App.Views;

/// <summary>
/// A small modal that records the next key chord as a hotkey string, so nobody has to type "Alt+Shift+Q"
/// by hand. Shows the held modifiers live and closes with the chord as soon as it's a valid hotkey (Esc
/// or Cancel closes with null). Built in code, styled like the other code-built windows.
/// </summary>
internal sealed class HotkeyRecorderWindow : Window
{
    private static readonly IBrush Fg = new SolidColorBrush(Color.Parse("#EDE6DA"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#9A8F7D"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#F5A524"));
    private const string DefaultHint =
        "Hold Ctrl, Alt, Shift or Win and press a letter, number or F-key. Nothing happening? Another app may already own that shortcut.";

    private readonly TextBlock _chord;
    private readonly TextBlock _hint;

    public HotkeyRecorderWindow()
    {
        Title = "Record shortcut";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#140F0A"));

        _chord = new TextBlock
        {
            FontFamily = new FontFamily("Consolas,monospace"),
            FontSize = 18,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _hint = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };

        var cancel = new Button
        {
            Content = "Cancel",
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(11, 7),
            CornerRadius = new CornerRadius(7),
            FontSize = 12,
            Background = new SolidColorBrush(Color.Parse("#2A2318")),
            Foreground = Fg,
            Focusable = false, // keeps Space/Enter flowing to the recorder instead of pressing Cancel
        };
        cancel.Click += (_, _) => Close(null);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Press the new shortcut", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Fg },
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#1E1913")),
                    BorderBrush = Warn,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    MinHeight = 60,
                    Padding = new Thickness(12),
                    Child = _chord,
                },
                _hint,
                cancel,
            },
        };

        ShowLive(HotkeyModifiers.None);
        ShowHint(DefaultHint, Dim);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.Handled = true; // every key is input here; none should reach the window's default handling
        var modifiers = ToHotkeyModifiers(e.KeyModifiers);

        if (e.Key == Key.Escape && modifiers == HotkeyModifiers.None)
        {
            Close(null);
            return;
        }

        if (IsModifierKey(e.Key))
        {
            ShowLive(modifiers | ModifierOf(e.Key));
            return;
        }

        if (KeyName(e.Key) is not { } name)
        {
            ShowHint("That key can't be a shortcut — use a letter, number or F-key.", Warn);
            return;
        }

        if (Hotkey.TryFromChord(modifiers, name, out var problem) is { } hotkey)
        {
            Close(hotkey.ToString());
            return;
        }
        ShowHint(problem!, Warn);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        e.Handled = true;
        var modifiers = ToHotkeyModifiers(e.KeyModifiers);
        if (IsModifierKey(e.Key)) modifiers &= ~ModifierOf(e.Key);
        ShowLive(modifiers);
    }

    private void ShowLive(HotkeyModifiers modifiers)
    {
        if (modifiers == HotkeyModifiers.None)
        {
            _chord.Text = "Waiting for keys…";
            _chord.Foreground = Dim;
            return;
        }
        // Reuse Hotkey's ordering (Ctrl, Alt, Shift, Win) so the live view matches the saved form.
        var parts = new Hotkey(modifiers, "").ToString().TrimEnd('+').Split('+');
        _chord.Text = string.Join(" + ", parts) + " + …";
        _chord.Foreground = Fg;
    }

    private void ShowHint(string text, IBrush brush)
    {
        _hint.Text = text;
        _hint.Foreground = brush;
    }

    private static HotkeyModifiers ToHotkeyModifiers(KeyModifiers m)
    {
        var result = HotkeyModifiers.None;
        if (m.HasFlag(KeyModifiers.Control)) result |= HotkeyModifiers.Control;
        if (m.HasFlag(KeyModifiers.Alt)) result |= HotkeyModifiers.Alt;
        if (m.HasFlag(KeyModifiers.Shift)) result |= HotkeyModifiers.Shift;
        if (m.HasFlag(KeyModifiers.Meta)) result |= HotkeyModifiers.Win;
        return result;
    }

    private static bool IsModifierKey(Key key) => ModifierOf(key) != HotkeyModifiers.None;

    // KeyModifiers can lag the key event that changes them, so the pressed modifier key is folded in explicitly.
    private static HotkeyModifiers ModifierOf(Key key) => key switch
    {
        Key.LeftCtrl or Key.RightCtrl => HotkeyModifiers.Control,
        Key.LeftAlt or Key.RightAlt => HotkeyModifiers.Alt,
        Key.LeftShift or Key.RightShift => HotkeyModifiers.Shift,
        Key.LWin or Key.RWin => HotkeyModifiers.Win,
        _ => HotkeyModifiers.None,
    };

    /// <summary>The <see cref="Hotkey"/> key name for a pressed key, or null for keys a hotkey can't use.</summary>
    private static string? KeyName(Key key)
    {
        if (key is >= Key.A and <= Key.Z) return ((char)('A' + (key - Key.A))).ToString();
        if (key is >= Key.D0 and <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9) return ((char)('0' + (key - Key.NumPad0))).ToString();
        if (key is >= Key.F1 and <= Key.F24) return "F" + (key - Key.F1 + 1);
        return null;
    }
}
