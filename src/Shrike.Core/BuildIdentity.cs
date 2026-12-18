using System.Runtime.InteropServices;

namespace Shrike.Core;

/// <summary>How this copy of Shrike is installed, as far as <see cref="BuildIdentity"/> cares.</summary>
public enum BuildInstall
{
    /// <summary>A normal installed copy (Velopack Setup), which updates itself.</summary>
    Installed,
    /// <summary>The portable zip, extracted by hand.</summary>
    Portable,
    /// <summary>Not installed at all: a <c>dotnet run</c> or a bare build output.</summary>
    NotInstalled,
}

/// <summary>
/// The one-line "what am I running" shown under the version on Settings → About, e.g.
/// <c>Windows ARM64 · win-arm64 channel</c>, or <c>Windows x64 (emulated on ARM64) · win channel</c>. It covers
/// the build's architecture (flagging emulation, which is invisible otherwise), how it's installed, and the
/// Velopack update channel it follows. Bug reports need these, and an ARM64 user needs them to tell whether the
/// switch to the native build took (see <see cref="NativeBuild"/>). Mirrors perch's BuildIdentity.
/// </summary>
public static class BuildIdentity
{
    /// <summary>The line for this process.</summary>
    public static string Describe(BuildInstall install, string? channel) =>
        Describe(RuntimeInformation.ProcessArchitecture, RuntimeInformation.OSArchitecture, install, channel);

    /// <summary>The pure form, for tests.</summary>
    public static string Describe(Architecture process, Architecture machine, BuildInstall install, string? channel)
    {
        var platform = process == machine
            ? $"Windows {ArchName(process)}"
            : $"Windows {ArchName(process)} (emulated on {ArchName(machine)})";

        var parts = new List<string>(3) { platform };
        switch (install)
        {
            case BuildInstall.NotInstalled:
                // A dev run has no package, so no channel to name.
                parts.Add("not installed (dev build)");
                return string.Join(" · ", parts);
            case BuildInstall.Portable:
                parts.Add("portable");
                break;
        }
        if (!string.IsNullOrWhiteSpace(channel)) parts.Add($"{channel.Trim()} channel");
        return string.Join(" · ", parts);
    }

    /// <summary>Display names for the architectures .NET reports: "x64", "ARM64", "x86", "ARM"; anything newer
    /// falls back to its enum name.</summary>
    public static string ArchName(Architecture arch) => arch switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "ARM64",
        Architecture.X86 => "x86",
        Architecture.Arm => "ARM",
        _ => arch.ToString(),
    };
}

/// <summary>
/// Whether this copy of Shrike is an emulated build on a machine that has a native one, and the Velopack update
/// channel that native build is published on.
///
/// Windows ships two builds: x64 on Velopack's default <c>win</c> channel and native ARM64 on
/// <see cref="WindowsArm64Channel"/>. An install follows the channel it was installed from forever, so an x64
/// copy put on an ARM64 PC (before ARM64 builds existed, or by choice) keeps updating to x64 under emulation.
/// This is what lets the updater offer the one-time switch.
///
/// <see cref="RuntimeInformation.OSArchitecture"/> is the machine's real architecture even from an emulated
/// process: an x64 .NET 10 process on an ARM64 PC reports <c>process=X64 os=Arm64</c> (measured in perch).
/// </summary>
public static class NativeBuild
{
    /// <summary>The Velopack channel the native Windows ARM64 build is packed on.</summary>
    public const string WindowsArm64Channel = "win-arm64";

    /// <summary>The channel of this machine's native build when this process runs emulated, else null.</summary>
    public static string? SwitchChannel() =>
        SwitchChannel(RuntimeInformation.ProcessArchitecture, RuntimeInformation.OSArchitecture);

    /// <summary>The pure form: only an x64 process on ARM64 Windows has a native build to move to.</summary>
    public static string? SwitchChannel(Architecture process, Architecture os) =>
        process == Architecture.X64 && os == Architecture.Arm64 ? WindowsArm64Channel : null;
}
