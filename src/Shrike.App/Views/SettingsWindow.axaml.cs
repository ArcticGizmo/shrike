using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Shrike.App.Controls;
using Shrike.App.Services;
using Shrike.App.Updates;
using Shrike.Core;
using Shrike.Core.Changelog;
using Shrike.Core.Hotkeys;
using Shrike.Core.Imaging;
using Shrike.Core.Recording;
using Shrike.Core.Settings;

namespace Shrike.App.Views;

/// <summary>
/// The settings window: a left navigation rail over a scrolling page, with Save/Cancel pinned below. Loads the
/// current <see cref="AppSettings"/> into the controls, validates the hotkeys on save (empty means "unbound"),
/// and hands the new values to <see cref="SettingsService.Update"/>, which persists them, applies autostart and
/// re-registers the hotkeys live. Ring size takes effect on the next launch (the ring is memory-only).
/// </summary>
[SupportedOSPlatform("windows")]
public partial class SettingsWindow : Window
{
    // Leaves room for the title bar and a little breathing space on a short screen.
    private const double ScreenFraction = 0.92;

    private readonly SettingsService _settings;

    private TextBox _saveDirBox = null!;
    private HotkeyPicker _capturePicker = null!, _regionCapturePicker = null!, _textCapturePicker = null!,
        _measurePicker = null!;
    private ComboBox _desktopBox = null!, _formatBox = null!, _toolbarPositionBox = null!;
    private NumericUpDown _ringSizeBox = null!;
    private CheckBox _autostartBox = null!, _changelogBox = null!, _copyOnCaptureBox = null!, _largeIconsBox = null!;
    private TextBlock _errorText = null!;

    private ScrollViewer _pageScroller = null!;
    private readonly Dictionary<string, (Button Nav, Control Page)> _pages = new();

    private TextBlock _updateStatus = null!, _updateDetail = null!, _navUpdateText = null!;
    private Panel _updateProgressPanel = null!, _navUpdatePanel = null!;
    private ProgressBar _updateBar = null!, _navUpdateBar = null!;
    private Button _checkButton = null!, _applyButton = null!, _simulateButton = null!, _nativeBuildButton = null!;
    private Control _navUpdateDot = null!;
    private UpdateCheckResult? _pendingUpdate;
    private bool _updating;

    // Parameterless ctor for the XAML designer only.
    public SettingsWindow() : this(null!) { }

    internal SettingsWindow(SettingsService settings, HotkeyService? hotkeys = null)
    {
        _settings = settings;
        InitializeComponent();

        _capturePicker = Find<HotkeyPicker>("CaptureHotkeyPicker");
        _regionCapturePicker = Find<HotkeyPicker>("RegionCaptureHotkeyPicker");
        _textCapturePicker = Find<HotkeyPicker>("TextCaptureHotkeyPicker");
        _measurePicker = Find<HotkeyPicker>("MeasureHotkeyPicker");
        foreach (var picker in new[] { _capturePicker, _regionCapturePicker, _textCapturePicker, _measurePicker })
        {
            picker.RecordingStarted += () => hotkeys?.Suspend();
            picker.RecordingEnded += () => hotkeys?.Resume();
        }
        _saveDirBox = Find<TextBox>("SaveDirBox");
        _desktopBox = Find<ComboBox>("DesktopBox");
        _formatBox = Find<ComboBox>("FormatBox");
        _ringSizeBox = Find<NumericUpDown>("RingSizeBox");
        _autostartBox = Find<CheckBox>("AutostartBox");
        _changelogBox = Find<CheckBox>("ChangelogBox");
        _copyOnCaptureBox = Find<CheckBox>("CopyOnCaptureBox");
        _largeIconsBox = Find<CheckBox>("LargeIconsBox");
        _toolbarPositionBox = Find<ComboBox>("ToolbarPositionBox");
        _errorText = Find<TextBlock>("ErrorText");

        _pageScroller = Find<ScrollViewer>("PageScroller");
        _pages["general"] = (Find<Button>("NavGeneral"), Find<Control>("PageGeneral"));
        _pages["capture"] = (Find<Button>("NavCapture"), Find<Control>("PageCapture"));
        _pages["editor"] = (Find<Button>("NavEditor"), Find<Control>("PageEditor"));
        _pages["about"] = (Find<Button>("NavAbout"), Find<Control>("PageAbout"));

        _updateStatus = Find<TextBlock>("UpdateStatus");
        _updateDetail = Find<TextBlock>("UpdateDetail");
        _updateProgressPanel = Find<Panel>("UpdateProgressPanel");
        _updateBar = Find<ProgressBar>("UpdateBar");
        _navUpdatePanel = Find<Panel>("NavUpdatePanel");
        _navUpdateText = Find<TextBlock>("NavUpdateText");
        _navUpdateBar = Find<ProgressBar>("NavUpdateBar");
        _navUpdateDot = Find<Control>("NavUpdateDot");
        _checkButton = Find<Button>("CheckButton");
        _applyButton = Find<Button>("ApplyButton");
        _simulateButton = Find<Button>("SimulateButton");
        _simulateButton.IsVisible = AppProfile.IsDev;

        Find<TextBlock>("VersionText").Text = "v" + AppVersion.Current;
        Find<SelectableTextBlock>("BuildIdentityText").Text = UpdateChecker.Identity;
        _nativeBuildButton = Find<Button>("NativeBuildButton");
        Find<Control>("NativeBuildPanel").IsVisible = UpdateChecker.CanSwitchToNativeBuild;
        Find<TextBlock>("NavVersionText").Text = $"Shrike v{AppVersion.Current}";

        _desktopBox.ItemsSource = new[] { "Bring the window to me", "Open a new window here" };
        _formatBox.ItemsSource = new[] { "PNG", "JPEG", "WebP" };
        // Order matches EditorToolbarPosition (Top=0, Left=1, Right=2).
        _toolbarPositionBox.ItemsSource = new[] { "Top", "Left side", "Right side" };

        if (settings is not null) LoadFrom(settings.Current);
        SelectPage("general");

        // CenterScreen places the window before it knows which monitor it landed on, so fit to the primary
        // screen up front and re-check against the real one once open.
        FitToScreen(Screens.Primary);
        Opened += (_, _) => FitToOpenedScreen();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private T Find<T>(string name) where T : Control => this.FindControl<T>(name)!;

    private void LoadFrom(AppSettings s)
    {
        _capturePicker.Hotkey = s.CaptureHotkey;
        _regionCapturePicker.Hotkey = s.RegionCaptureHotkey;
        _textCapturePicker.Hotkey = s.TextCaptureHotkey;
        _measurePicker.Hotkey = s.MeasureHotkey;
        _desktopBox.SelectedIndex = s.DesktopBehaviour == DesktopBehaviour.NewWindowHere ? 1 : 0;
        _ringSizeBox.Value = s.RingSize;
        _formatBox.SelectedIndex = (int)s.DefaultImageFormat;   // Png=0, Jpeg=1, WebP=2
        _saveDirBox.Text = s.DefaultSaveDirectory ?? "";
        _autostartBox.IsChecked = s.Autostart;
        _changelogBox.IsChecked = s.ShowChangelogOnUpdate;
        _copyOnCaptureBox.IsChecked = s.CopyOnCapture;
        _toolbarPositionBox.SelectedIndex = (int)s.EditorToolbarPosition;
        _largeIconsBox.IsChecked = s.LargeEditorIcons;
    }

    // ---- window size ----

    /// <summary>Shrinks the window to fit a short screen's work area; the page scrolls rather than the footer
    /// falling off the bottom. Returns whether anything changed.</summary>
    private bool FitToScreen(Screen? screen)
    {
        if (screen is null) return false;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1;
        var maxWidth = Math.Floor(screen.WorkingArea.Width / scale * ScreenFraction);
        var maxHeight = Math.Floor(screen.WorkingArea.Height / scale * ScreenFraction);

        var changed = false;
        if (Height > maxHeight)
        {
            MinHeight = Math.Min(MinHeight, maxHeight);
            Height = maxHeight;
            changed = true;
        }
        if (Width > maxWidth)
        {
            MinWidth = Math.Min(MinWidth, maxWidth);
            Width = maxWidth;
            changed = true;
        }
        return changed;
    }

    private void FitToOpenedScreen()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null || !FitToScreen(screen)) return;

        var area = screen.WorkingArea;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1;
        Position = new PixelPoint(
            area.X + (area.Width - (int)(Width * scale)) / 2,
            area.Y + (area.Height - (int)(Height * scale)) / 2);
    }

    // ---- navigation ----

    private void OnNav(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key }) SelectPage(key);
    }

    private void SelectPage(string key)
    {
        if (!_pages.ContainsKey(key)) return;
        foreach (var (k, (nav, page)) in _pages)
        {
            var selected = k == key;
            page.IsVisible = selected;
            nav.Classes.Set("selected", selected);
        }
        _pageScroller.Offset = default;
    }

    // ---- save / cancel ----

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Default save folder",
            AllowMultiple = false,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            _saveDirBox.Text = path;
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        // Each hotkey must parse (empty = unbound). Show the problem rather than silently dropping it.
        (HotkeyPicker Picker, string Label)[] hotkeys =
        [
            (_capturePicker, "Capture"),
            (_regionCapturePicker, "Region or window"),
            (_textCapturePicker, "Copy text"),
            (_measurePicker, "Measure"),
        ];
        foreach (var (picker, label) in hotkeys)
            if (!ValidateHotkey(picker.Hotkey, label)) return;
        // Windows gives a combo to one registration only, so a shared combo would leave one of them dead.
        for (var i = 0; i < hotkeys.Length; i++)
        for (var j = i + 1; j < hotkeys.Length; j++)
        {
            if (TryParseHotkey(hotkeys[i].Picker.Hotkey) is { } a && a == TryParseHotkey(hotkeys[j].Picker.Hotkey))
            {
                ShowError($"The {hotkeys[i].Label} and {hotkeys[j].Label} hotkeys can't be the same.", "general");
                return;
            }
        }

        var dir = string.IsNullOrWhiteSpace(_saveDirBox.Text) ? null : _saveDirBox.Text!.Trim();

        var updated = _settings.Current with
        {
            CaptureHotkey = _capturePicker.Hotkey,
            TextCaptureHotkey = _textCapturePicker.Hotkey,
            RegionCaptureHotkey = _regionCapturePicker.Hotkey,
            MeasureHotkey = _measurePicker.Hotkey,
            DesktopBehaviour = _desktopBox.SelectedIndex == 1 ? DesktopBehaviour.NewWindowHere : DesktopBehaviour.FollowMe,
            RingSize = (int)(_ringSizeBox.Value ?? _settings.Current.RingSize),
            DefaultImageFormat = (ImageFormatKind)Math.Max(0, _formatBox.SelectedIndex),
            DefaultSaveDirectory = dir,
            Autostart = _autostartBox.IsChecked == true,
            ShowChangelogOnUpdate = _changelogBox.IsChecked == true,
            CopyOnCapture = _copyOnCaptureBox.IsChecked == true,
            EditorToolbarPosition = (EditorToolbarPosition)Math.Max(0, _toolbarPositionBox.SelectedIndex),
            LargeEditorIcons = _largeIconsBox.IsChecked == true,
        };

        _settings.Update(updated);
        Close();
    }

    private bool ValidateHotkey(string? text, string label)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;   // unbound is fine
        if (TryParseHotkey(text) is not null) return true;
        ShowError($"{label} hotkey isn't valid — use modifiers + a letter/number/Fn key, e.g. Alt+Shift+Q.", "general");
        return false;
    }

    private static Hotkey? TryParseHotkey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return Hotkey.Parse(text); }
        catch { return null; }
    }

    // The error sits in the footer, so also bring up the page holding the field it's about.
    private void ShowError(string message, string page)
    {
        _errorText.Text = message;
        _errorText.IsVisible = true;
        SelectPage(page);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    // ---- updates ----

    /// <summary>Trigger an update check from outside (the tray's "Check for updates…" or the update notification).</summary>
    public void CheckForUpdates()
    {
        SelectPage("about");
        _ = RunUpdateCheck();
    }

    private void OnCheckUpdates(object? sender, RoutedEventArgs e) => _ = RunUpdateCheck();

    private async Task RunUpdateCheck()
    {
        if (_updating) return;
        _checkButton.IsEnabled = false;
        _applyButton.IsVisible = false;
        _pendingUpdate = null;
        _navUpdateDot.IsVisible = false;
        _updateStatus.Text = "Checking for updates…";
        ShowProgress(null, null);

        var result = await UpdateChecker.CheckDetailedAsync();

        HideProgress();
        _updateStatus.Text = result.Availability switch
        {
            UpdateAvailability.Available => $"v{result.AvailableVersion} is available (you have v{result.CurrentVersion}).",
            UpdateAvailability.UpToDate => "You're on the latest version.",
            UpdateAvailability.NotApplicable => "Updates apply to installed builds only.",
            _ => "Couldn't check right now.",
        };

        if (result.Availability == UpdateAvailability.Available)
        {
            _pendingUpdate = result;
            _applyButton.IsVisible = true;
            _navUpdateDot.IsVisible = true;
        }

        _checkButton.IsEnabled = true;
    }

    /// <summary>Downloads with a live progress bar while the app keeps running, and only installs (which closes
    /// Shrike) once the download has landed, so a failed download leaves everything as it was.</summary>
    private async void OnApply(object? sender, RoutedEventArgs e)
    {
        if (_pendingUpdate is not { } update || _updating) return;
        await DownloadAndRestart(update, $"Downloading v{update.AvailableVersion}…",
            $"Installing v{update.AvailableVersion} — Shrike will restart…");
    }

    /// <summary>Moves an emulated x64 install onto the native ARM64 build's channel and restarts into it
    /// (<see cref="UpdateChecker.CheckNativeBuildAsync"/>).</summary>
    private async void OnSwitchToNativeBuild(object? sender, RoutedEventArgs e)
    {
        if (_updating) return;
        SetUpdating(true);
        ShowProgress("Looking for the native ARM64 build…", null);

        var (update, problem) = await UpdateChecker.CheckNativeBuildAsync();
        if (update is null)
        {
            HideProgress();
            _updateStatus.Text = problem;
            SetUpdating(false);
            return;
        }

        await DownloadAndRestart(update, $"Downloading the ARM64 build (v{update.AvailableVersion})…",
            "Switching to the ARM64 build — Shrike will restart…");
    }

    private async Task DownloadAndRestart(UpdateCheckResult update, string downloading, string installing)
    {
        SetUpdating(true);
        try
        {
            ShowProgress(downloading, 0);

            // Velopack reports from a worker thread, many times per percent; a late post must not drag the bar
            // back from "Installing".
            var done = false;
            var last = -1;
            await UpdateChecker.DownloadAsync(update, pct => Dispatcher.UIThread.Post(() =>
            {
                if (done || pct == last) return;
                last = pct;
                ShowProgress(downloading, Math.Clamp(pct, 0, 100));
            }));
            done = true;

            ShowProgress(installing, null);
            // Installing blocks the UI thread until the process exits, so let the final stage paint first.
            await Task.Delay(400);
            UpdateChecker.ApplyAndRestart(update);
        }
        catch (Exception ex)
        {
            HideProgress();
            _updateStatus.Text = $"The update couldn't be installed: {ex.Message}";
            SetUpdating(false);
        }
    }

    /// <summary>Plays a fake update through the same progress UI, since a dev build has no update feed.
    /// Downloads nothing and never restarts.</summary>
    private async void OnSimulateUpdate(object? sender, RoutedEventArgs e)
    {
        if (_updating) return;
        SetUpdating(true);
        const string version = "9.9.9";

        _updateStatus.Text = "Checking for updates…";
        ShowProgress(null, null);
        await Task.Delay(800);

        var downloading = $"Downloading v{version}…";
        for (var pct = 0; pct <= 100; pct += 2)
        {
            ShowProgress(downloading, pct);
            await Task.Delay(80);
        }
        ShowProgress($"Installing v{version} — Shrike will restart…", null);
        await Task.Delay(1500);

        HideProgress();
        _updateStatus.Text = "Simulated update finished — nothing was installed.";
        SetUpdating(false);
    }

    private void SetUpdating(bool updating)
    {
        _updating = updating;
        _checkButton.IsEnabled = !updating;
        _applyButton.IsEnabled = !updating;
        _simulateButton.IsEnabled = !updating;
        _nativeBuildButton.IsEnabled = !updating;
        _navUpdateDot.IsVisible = !updating && _pendingUpdate is not null;
    }

    /// <summary>Shows a stage of an update on the About page and in the nav rail. A null
    /// <paramref name="percent"/> is a stage with no measurable progress (checking, installing).</summary>
    private void ShowProgress(string? caption, int? percent)
    {
        if (caption is not null) _updateStatus.Text = caption;

        foreach (var bar in new[] { _updateBar, _navUpdateBar })
        {
            bar.IsIndeterminate = percent is null;
            bar.Value = percent ?? 0;
        }
        _updateDetail.Text = percent is { } p ? $"{p}%" : "";
        _updateProgressPanel.IsVisible = true;

        // The rail copy only matters once something is downloading or installing; a plain check stays on the page.
        _navUpdatePanel.IsVisible = _updating;
        _navUpdateText.Text = percent is { } q ? $"Updating… {q}%" : "Installing…";
    }

    private void HideProgress()
    {
        _updateProgressPanel.IsVisible = false;
        _navUpdatePanel.IsVisible = false;
    }

    // ---- about ----

    /// <summary>Open the same "what's new" card the app pops after an update, here on demand with the full
    /// changelog. "Don't show changelogs again" flips the same setting the post-update popup does.</summary>
    private async void OnViewChangelog(object? sender, RoutedEventArgs e)
    {
        var markdown = ChangelogView.LoadEmbedded();
        var sections = markdown is null
            ? Array.Empty<ChangelogSection>()
            : ChangelogParser.Parse(markdown);

        var win = new ChangelogWindow("What's new in Shrike", $"Shrike v{AppVersion.Current}", sections,
            onSuppress: () =>
            {
                if (_settings is { } s) s.Update(s.Current with { ShowChangelogOnUpdate = false });
                _changelogBox.IsChecked = false;
            });
        await win.ShowDialog(this);
    }

    // The chosen default model is persisted immediately (independent of this dialog's Save/Cancel), since
    // model management is its own action.
    private async void OnManageModels(object? sender, RoutedEventArgs e)
    {
        var store = new WhisperModelStore();
        var dlg = new WhisperModelWindow(store, _settings.Current.CaptionModelId,
            id => _settings.Update(_settings.Current with { CaptionModelId = id }));
        await dlg.ShowDialog(this);
    }
}
