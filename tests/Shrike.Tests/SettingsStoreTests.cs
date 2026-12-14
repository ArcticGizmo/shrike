using Shrike.Core;
using Shrike.Core.Imaging;
using Shrike.Core.Settings;

namespace Shrike.Tests;

public class SettingsStoreTests
{
    private static string TempFile() =>
        Path.Combine(Path.GetTempPath(), $"shrike-settings-{Guid.NewGuid():N}.json");

    [Fact]
    public void Missing_file_loads_defaults()
    {
        var store = new SettingsStore(TempFile());
        Assert.Equal(AppSettings.Default, store.Load());
    }

    [Fact]
    public void Save_then_load_round_trips_every_field()
    {
        var path = TempFile();
        try
        {
            var store = new SettingsStore(path);
            var settings = new AppSettings
            {
                CaptureHotkey = "Ctrl+Alt+P",
                TextCaptureHotkey = "Alt+Shift+T",
                RegionCaptureHotkey = "Alt+Shift+R",
                MeasureHotkey = "Alt+Shift+M",
                DesktopBehaviour = DesktopBehaviour.NewWindowHere,
                RingSize = 25,
                RingByteCap = 256L * 1024 * 1024,
                DefaultSaveDirectory = @"C:\shots",
                DefaultImageFormat = ImageFormatKind.Jpeg,
                CursorInRecording = false,
                Autostart = true,
                CopyOnCapture = false,
                EditorToolbarPosition = EditorToolbarPosition.Right,
                LargeEditorIcons = true,
                CustomColors = "#123456,#ABCDEF",
            };

            Assert.True(store.Save(settings));
            Assert.Equal(settings, store.Load());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Corrupt_json_falls_back_to_defaults()
    {
        var path = TempFile();
        try
        {
            File.WriteAllText(path, "{ this is not valid json ][");
            Assert.Equal(AppSettings.Default, new SettingsStore(path).Load());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Partial_json_keeps_defaults_for_absent_fields()
    {
        var path = TempFile();
        try
        {
            // Only one field present — everything else must default.
            File.WriteAllText(path, "{ \"CaptureHotkey\": \"Win+S\" }");
            var loaded = new SettingsStore(path).Load();

            Assert.Equal("Win+S", loaded.CaptureHotkey);
            Assert.Equal(AppSettings.Default.RingSize, loaded.RingSize);
            Assert.Equal(AppSettings.Default.DefaultImageFormat, loaded.DefaultImageFormat);
            Assert.False(loaded.Autostart);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Load_clamps_out_of_range_values()
    {
        var path = TempFile();
        try
        {
            File.WriteAllText(path, "{ \"RingSize\": 9999 }");
            Assert.Equal(100, new SettingsStore(path).Load().RingSize);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Unknown_toolbar_position_falls_back_to_top()
    {
        var wild = new AppSettings { EditorToolbarPosition = (EditorToolbarPosition)42 };
        Assert.Equal(EditorToolbarPosition.Top, wild.Sanitised().EditorToolbarPosition);
    }

    [Fact]
    public void Copy_on_capture_defaults_on()
    {
        Assert.True(AppSettings.Default.CopyOnCapture);
    }

    [Fact]
    public void Text_capture_hotkey_defaults_unbound()
    {
        Assert.Equal("", AppSettings.Default.TextCaptureHotkey);
    }

    [Fact]
    public void Region_capture_hotkey_defaults_unbound()
    {
        Assert.Equal("", AppSettings.Default.RegionCaptureHotkey);
    }

    [Fact]
    public void Measure_hotkey_defaults_unbound()
    {
        Assert.Equal("", AppSettings.Default.MeasureHotkey);
    }

    [Fact]
    public void Default_path_is_under_appdata_profile_folder()
    {
        // Release → "Shrike"; a dev build (this test runs in Debug) → "Shrike (Dev)". Either way the
        // path lives under the profile's data folder so dev and release never share settings.
        var p = SettingsStore.DefaultPath();
        Assert.EndsWith(Path.Combine(AppProfile.DataFolderName, "settings.json"), p);
    }
}
