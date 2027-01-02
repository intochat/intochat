using IntoChat.OS.Supervisor.Updates;
using IntoChat.Release.Distribution;

namespace IntoChat.Tests.Unit.Release;

public sealed class LinuxArm64DistributionFacts
{
    [Fact]
    public void LinuxArm64TargetResolvesArm64BundleAndVelopackChannel()
    {
        var platform = ClientPlatformTargets.Parse("linux-arm64");
        Assert.True(platform.IsLinuxDesktop());
        Assert.Equal("linux-arm64", platform.VelopackChannel());
        Assert.Equal("linux-arm64", platform.DotnetRuntimeIdentifier());

        var bundlePath = FlutterToolchain.ResolveLinuxBundlePath("/repo/ui", release: true, platform);
        Assert.EndsWith(
            Path.Combine("build", "linux", "arm64", "release", "bundle"),
            bundlePath,
            StringComparison.Ordinal);

        var x64Path = FlutterToolchain.ResolveLinuxBundlePath("/repo/ui", release: true, ClientPlatform.LinuxX64);
        Assert.EndsWith(
            Path.Combine("build", "linux", "x64", "release", "bundle"),
            x64Path,
            StringComparison.Ordinal);
    }

    [Fact]
    public void VelopackSourceSupportsGithubReleaseChannelsWithoutToken()
    {
        var stable = VelopackAppUpdater.ResolveUpdateSource(feedUrlOverride: null, releaseChannel: "stable");
        var prerelease = VelopackAppUpdater.ResolveUpdateSource(feedUrlOverride: null, releaseChannel: "prerelease");

        Assert.NotNull(stable);
        Assert.NotNull(prerelease);
    }
}
