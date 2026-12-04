using System.Security;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Win32;
using Shrike.Core;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Shrike.App.Native;

/// <summary>
/// Native Windows toast notifications (they land in the notification centre like any other app's).
/// Velopack installs Shrike unpackaged, so it has no package identity: Windows only shows a toast for an
/// app ID registered under HKCU, which is also where the toast's app name and icon come from.
/// </summary>
internal static class WindowsNotifications
{
    // Separate IDs so a dev build's notifications are labelled as such and never mix with the installed app's.
    private static string AppId => AppProfile.IsDev ? "ArcticGizmo.Shrike.Dev" : "ArcticGizmo.Shrike";
    private static string RegistryPath => $@"Software\Classes\AppUserModelId\{AppId}";

    // Without a COM activator, a click is only delivered through the in-process Activated event, so shown
    // toasts are kept reachable for the life of the process.
    private static readonly List<ToastNotification> Shown = [];

    /// <summary>
    /// Show a toast; <paramref name="onActivated"/> runs on the UI thread when the toast or its button is
    /// clicked while Shrike is running. Returns false if Windows notifications couldn't be used.
    /// </summary>
    public static bool TryShow(string title, string body, string? buttonLabel = null, Action? onActivated = null)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 10240)) return false;
        try
        {
            EnsureRegistered();

            var xml = new XmlDocument();
            xml.LoadXml(BuildXml(title, body, buttonLabel));
            var toast = new ToastNotification(xml);
            if (onActivated is not null)
                toast.Activated += (_, _) => Dispatcher.UIThread.Post(onActivated);

            lock (Shown) Shown.Add(toast);
            ToastNotificationManager.CreateToastNotifier(AppId).Show(toast);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Remove the app ID registration (Velopack uninstall hook). Never throws.</summary>
    public static void Unregister()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { Registry.CurrentUser.DeleteSubKeyTree(RegistryPath, throwOnMissingSubKey: false); }
        catch { /* best effort */ }
    }

    private static void EnsureRegistered()
    {
        if (!OperatingSystem.IsWindows()) return;

        // The registry wants an icon file on disk; the app icon only exists as an embedded resource.
        Directory.CreateDirectory(AppStorage.LocalRoot);
        var iconPath = Path.Combine(AppStorage.LocalRoot, "notification-icon.png");
        if (!File.Exists(iconPath))
        {
            using var src = AssetLoader.Open(new Uri("avares://shrike/Assets/icon.png"));
            using var dst = File.Create(iconPath);
            src.CopyTo(dst);
        }

        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
        key.SetValue("DisplayName", $"Shrike{AppProfile.DisplaySuffix}");
        key.SetValue("IconUri", iconPath);
    }

    private static string BuildXml(string title, string body, string? buttonLabel)
    {
        var actions = buttonLabel is null
            ? ""
            : $"""<actions><action content="{SecurityElement.Escape(buttonLabel)}" arguments="activate" activationType="foreground"/></actions>""";
        return $"""
            <toast launch="activate">
              <visual>
                <binding template="ToastGeneric">
                  <text>{SecurityElement.Escape(title)}</text>
                  <text>{SecurityElement.Escape(body)}</text>
                </binding>
              </visual>
              {actions}
            </toast>
            """;
    }
}
