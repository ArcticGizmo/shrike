using System.Runtime.Versioning;
using Shrike.App.Native;
using Shrike.Core.Hotkeys;

namespace Shrike.App.Services;

/// <summary>
/// Owns the app's global hotkeys: the capture chooser (default <c>Alt+Shift+Q</c>) plus the optional
/// "region or window", "copy text from a region" and "measure" shortcuts (unbound by default). Any can be unbound. <see cref="Apply"/>
/// re-registers from the current settings, so a rebind in the settings window takes effect immediately.
/// Must be constructed and driven on the Avalonia UI thread (see <see cref="MessageWindow"/>).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class HotkeyService : IDisposable
{
    private const int CaptureHotkeyId = 1;
    private const int TextCaptureHotkeyId = 2;
    private const int RegionCaptureHotkeyId = 3;
    private const int MeasureHotkeyId = 4;

    private MessageWindow? _window;

    /// <summary>Raised on the UI thread when the capture-chooser hotkey fires.</summary>
    public event Action? CaptureRequested;

    /// <summary>Raised on the UI thread when the copy-text hotkey fires.</summary>
    public event Action? TextCaptureRequested;

    /// <summary>Raised on the UI thread when the region-or-window hotkey fires.</summary>
    public event Action? RegionCaptureRequested;

    /// <summary>Raised on the UI thread when the measure hotkey fires.</summary>
    public event Action? MeasureRequested;

    public void Start()
    {
        _window = new MessageWindow("ShrikeHotkeyWindow");
        _window.HotkeyPressed += OnHotkeyPressed;
    }

    private string? _captureHotkey;
    private string? _textCaptureHotkey;
    private string? _regionCaptureHotkey;
    private string? _measureHotkey;
    private bool _suspended;

    /// <summary>Register (or re-register) the hotkeys from their settings strings. A bad/empty string is
    /// simply left unbound — never fatal. While suspended the strings are only remembered.</summary>
    public void Apply(string? captureHotkey, string? textCaptureHotkey, string? regionCaptureHotkey,
        string? measureHotkey)
    {
        _captureHotkey = captureHotkey;
        _textCaptureHotkey = textCaptureHotkey;
        _regionCaptureHotkey = regionCaptureHotkey;
        _measureHotkey = measureHotkey;
        if (!_suspended) Reregister();
    }

    /// <summary>Release every hotkey, so a chord recorder can see keys Windows would otherwise route here.</summary>
    public void Suspend()
    {
        _suspended = true;
        Unregister();
    }

    public void Resume()
    {
        _suspended = false;
        Reregister();
    }

    private void Reregister()
    {
        if (_window is null) return;
        Unregister();
        Register(CaptureHotkeyId, _captureHotkey);
        Register(TextCaptureHotkeyId, _textCaptureHotkey);
        Register(RegionCaptureHotkeyId, _regionCaptureHotkey);
        Register(MeasureHotkeyId, _measureHotkey);
    }

    private void Unregister()
    {
        if (_window is null) return;
        _window.UnregisterHotkey(CaptureHotkeyId);
        _window.UnregisterHotkey(TextCaptureHotkeyId);
        _window.UnregisterHotkey(RegionCaptureHotkeyId);
        _window.UnregisterHotkey(MeasureHotkeyId);
    }

    private void Register(int id, string? text)
    {
        if (TryParse(text) is not { } hk) return;
        // A false result (another app owns the combo) is non-fatal — the tray still works.
        _window!.RegisterHotkey(id, hk.ToWin32Modifiers(), hk.ToVirtualKey());
    }

    private static Hotkey? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return Hotkey.Parse(text); } catch { return null; }
    }

    private void OnHotkeyPressed(int id)
    {
        switch (id)
        {
            case CaptureHotkeyId: CaptureRequested?.Invoke(); break;
            case TextCaptureHotkeyId: TextCaptureRequested?.Invoke(); break;
            case RegionCaptureHotkeyId: RegionCaptureRequested?.Invoke(); break;
            case MeasureHotkeyId: MeasureRequested?.Invoke(); break;
        }
    }

    public void Dispose()
    {
        _window?.Dispose();
        _window = null;
    }
}
