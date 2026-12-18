using System.Runtime.InteropServices;
using Shrike.Core;

namespace Shrike.Tests;

public class BuildIdentityTests
{
    [Fact]
    public void Native_arm64_install_names_its_channel()
        => Assert.Equal("Windows ARM64 · win-arm64 channel",
            BuildIdentity.Describe(Architecture.Arm64, Architecture.Arm64, BuildInstall.Installed, "win-arm64"));

    [Fact]
    public void Emulated_x64_is_flagged()
        => Assert.Equal("Windows x64 (emulated on ARM64) · win channel",
            BuildIdentity.Describe(Architecture.X64, Architecture.Arm64, BuildInstall.Installed, "win"));

    [Fact]
    public void Dev_build_has_no_channel()
        => Assert.Equal("Windows x64 · not installed (dev build)",
            BuildIdentity.Describe(Architecture.X64, Architecture.X64, BuildInstall.NotInstalled, "win"));

    [Fact]
    public void Portable_copy_is_marked()
        => Assert.Equal("Windows x64 · portable · win channel",
            BuildIdentity.Describe(Architecture.X64, Architecture.X64, BuildInstall.Portable, "win"));

    [Fact]
    public void Missing_channel_is_left_out()
        => Assert.Equal("Windows ARM64",
            BuildIdentity.Describe(Architecture.Arm64, Architecture.Arm64, BuildInstall.Installed, null));

    [Theory]
    [InlineData(Architecture.X64, Architecture.Arm64, "win-arm64")]
    [InlineData(Architecture.Arm64, Architecture.Arm64, null)]
    [InlineData(Architecture.X64, Architecture.X64, null)]
    public void Only_x64_on_arm64_has_a_native_build_to_switch_to(Architecture process, Architecture os, string? want)
        => Assert.Equal(want, NativeBuild.SwitchChannel(process, os));
}
