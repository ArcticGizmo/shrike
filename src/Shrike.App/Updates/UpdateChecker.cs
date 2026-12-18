using System.Threading.Tasks;
using Shrike.Core;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Shrike.App.Updates;

/// <summary>Outcome of an update check.</summary>
public enum UpdateAvailability
{
    /// <summary>No feed configured, or the app wasn't installed via Velopack (e.g. a dev build).</summary>
    NotApplicable,
    /// <summary>Already on the latest release.</summary>
    UpToDate,
    /// <summary>A newer release is available.</summary>
    Available,
    /// <summary>The check failed (offline, bad feed, …). Never fatal.</summary>
    Failed,
}

/// <summary>The result of an update check, plus the Velopack handles needed to apply it.</summary>
public sealed class UpdateCheckResult
{
    public required UpdateAvailability Availability { get; init; }
    public string? CurrentVersion { get; init; }
    public string? AvailableVersion { get; init; }

    internal UpdateManager? Manager { get; init; }
    internal UpdateInfo? Info { get; init; }
}

/// <summary>
/// Checks a release feed for a newer version and (from Settings → About &amp; updates) applies it. Mirrors sprig: the
/// feed defaults to the project's GitHub Releases (<see cref="DefaultFeedUrl"/>); <c>SHRIKE_UPDATE_FEED</c>
/// (a folder path or URL) overrides it for testing against a local release folder. When the app wasn't
/// installed via Velopack (e.g. a dev build), the check is a harmless no-op. Every failure is swallowed —
/// a flaky feed must never block launch.
/// </summary>
public static class UpdateChecker
{
    public const string FeedEnvVar = "SHRIKE_UPDATE_FEED";

    // The GitHub Releases feed. Harmless until the repo is created: the check is a no-op on dev builds
    // (not Velopack-installed) and swallows any failure on installed ones.
    public const string DefaultFeedUrl = "https://github.com/ArcticGizmo/shrike";

    /// <summary>A fresh manager over the release feed (or <see cref="FeedEnvVar"/>'s override). Cheap and I/O-free
    /// until a check/download call. <paramref name="options"/> null keeps the install's own channel.</summary>
    private static UpdateManager CreateManager(UpdateOptions? options = null)
    {
        var feed = Environment.GetEnvironmentVariable(FeedEnvVar);
        return string.IsNullOrWhiteSpace(feed)
            ? new UpdateManager(new GithubSource(DefaultFeedUrl, accessToken: null, prerelease: false), options)
            : new UpdateManager(feed, options);
    }

    private static readonly Lazy<(BuildInstall Install, string? Channel)> Installation = new(() =>
    {
        try
        {
            var mgr = CreateManager();
            if (!mgr.IsInstalled) return (BuildInstall.NotInstalled, null);
            // The channel this copy was packed on (win = x64, win-arm64), read from its own sq.version.
            var channel = VelopackLocator.IsCurrentSet ? VelopackLocator.Current.Channel : null;
            return (mgr.IsPortable ? BuildInstall.Portable : BuildInstall.Installed, channel);
        }
        catch
        {
            return (BuildInstall.NotInstalled, null);
        }
    });

    /// <summary>The "what am I running" line for About, e.g. <c>Windows ARM64 · win-arm64 channel</c>.</summary>
    public static string Identity => BuildIdentity.Describe(Installation.Value.Install, Installation.Value.Channel);

    /// <summary>True when this is an installed x64 copy running emulated on ARM64 Windows, so About offers the
    /// one-time move to the native ARM64 build (<see cref="CheckNativeBuildAsync"/>). A portable copy can't
    /// switch itself, any more than it can update.</summary>
    public static bool CanSwitchToNativeBuild =>
        Installation.Value.Install == BuildInstall.Installed && NativeBuild.SwitchChannel() is not null;

    /// <summary>
    /// Looks up the native build on its own channel (x64 → <c>win-arm64</c>). Applying the result moves this
    /// install onto that channel for good: an install updates from the channel recorded in its current package.
    /// Usually it's the same version as this one, a "lateral move" Velopack only offers with an explicit channel
    /// and downgrades allowed. An ARM64 build *older* than what's running is refused rather than quietly
    /// downgrading. Returns the update to apply, or a reason there isn't one. Never throws.
    /// </summary>
    public static async Task<(UpdateCheckResult? Update, string? Problem)> CheckNativeBuildAsync()
    {
        if (NativeBuild.SwitchChannel() is not { } channel)
            return (null, "This copy of Shrike is already the native build.");
        try
        {
            var manager = CreateManager(new UpdateOptions { ExplicitChannel = channel, AllowVersionDowngrade = true });
            var update = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (update is null)
                return (null, "The latest release has no native ARM64 build yet. Try again after the next release.");

            var target = update.TargetFullRelease.Version;
            if (manager.CurrentVersion is { } current && target < current)
                return (null, $"The newest ARM64 build is v{target}, older than this v{current}. Try again after the next release.");

            return (new UpdateCheckResult
            {
                Availability = UpdateAvailability.Available,
                CurrentVersion = manager.CurrentVersion?.ToString(),
                AvailableVersion = target.ToString(),
                Manager = manager,
                Info = update,
            }, null);
        }
        catch (Exception ex)
        {
            return (null, $"Couldn't look for the ARM64 build: {ex.Message}");
        }
    }

    /// <summary>Full-detail check used by the About window. Never throws.</summary>
    public static async Task<UpdateCheckResult> CheckDetailedAsync()
    {
        try
        {
            var manager = CreateManager();
            if (!manager.IsInstalled)
                return new UpdateCheckResult { Availability = UpdateAvailability.NotApplicable };

            var current = manager.CurrentVersion?.ToString();
            var update = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (update is null)
                return new UpdateCheckResult { Availability = UpdateAvailability.UpToDate, CurrentVersion = current };

            return new UpdateCheckResult
            {
                Availability = UpdateAvailability.Available,
                CurrentVersion = current,
                AvailableVersion = update.TargetFullRelease.Version.ToString(),
                Manager = manager,
                Info = update,
            };
        }
        catch
        {
            return new UpdateCheckResult { Availability = UpdateAvailability.Failed };
        }
    }

    /// <summary>True when <paramref name="result"/> carries a real update that can be downloaded and applied
    /// (a dev build's stand-in result does not).</summary>
    public static bool CanApply(UpdateCheckResult result) =>
        result is { Availability: UpdateAvailability.Available, Manager: not null, Info: not null };

    /// <summary>Downloads the update without touching the running app, so a failed download leaves everything
    /// as it was. <paramref name="progress"/> gets 0–100 from a worker thread, often repeating a value.</summary>
    public static async Task DownloadAsync(UpdateCheckResult result, Action<int>? progress)
    {
        if (result is not { Availability: UpdateAvailability.Available, Manager: { } manager, Info: { } info })
            throw new InvalidOperationException("There's no update to download.");

        await manager.DownloadUpdatesAsync(info, progress);
    }

    /// <summary>Installs a downloaded update and restarts. Does not return on success.</summary>
    public static void ApplyAndRestart(UpdateCheckResult result)
    {
        if (result is not { Availability: UpdateAvailability.Available, Manager: { } manager, Info: { } info })
            throw new InvalidOperationException("There's no update to install.");

        manager.ApplyUpdatesAndRestart(info.TargetFullRelease);
    }
}
