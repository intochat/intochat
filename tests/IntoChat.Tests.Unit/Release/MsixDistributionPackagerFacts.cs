using IntoChat.Release.Distribution;

namespace IntoChat.Tests.Unit.Release;

public sealed class MsixDistributionPackagerFacts
{
    [Fact]
    public void Wave0BundledPerceptionAssetsStayUnder210MiBAndStageCleanly()
    {
        var manifests = MsixDistributionPackager.GetWave0BundledManifests();
        Assert.NotEmpty(manifests);
        Assert.Contains(manifests, static m => m.Id.Value == "silero-vad-v5");
        Assert.Contains(manifests, static m => m.Id.Value == "moonshine-tiny");
        Assert.Contains(manifests, static m => m.Id.Value == "snowflake-arctic-embed-m-v2");

        var totalBytes = MsixDistributionPackager.ComputeWave0TotalBytes();
        Assert.True(totalBytes > 0);
        Assert.True(totalBytes < MsixDistributionPackager.MaxWave0PerceptionBytes);
        Assert.True(totalBytes < MsixDistributionPackager.MaxBundledInstallerBytes);

        var tempDir = Directory.CreateTempSubdirectory("intochat-wave0-stage-").FullName;
        try
        {
            var layout = OsBundleStage.PrepareLayoutSkeleton(tempDir, ClientPlatform.WinX64);
            var manifestPath = MsixDistributionPackager.StageWave0PerceptionManifest(layout);
            Assert.True(File.Exists(manifestPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AppxManifestTargetsArchitectureWithZeroElevationAndLocalCacheUninstallRoot()
    {
        var xmlX64 = MsixDistributionPackager.GenerateAppxManifestXml(new ReleaseStamp("1.7.0"), ClientPlatform.WinX64);
        var xmlArm64 = MsixDistributionPackager.GenerateAppxManifestXml(new ReleaseStamp("1.7.0"), ClientPlatform.WinArm64);

        Assert.Contains("ProcessorArchitecture=\"x64\"", xmlX64, StringComparison.Ordinal);
        Assert.Contains("ProcessorArchitecture=\"arm64\"", xmlArm64, StringComparison.Ordinal);
        Assert.Contains("Version=\"1.7.0.0\"", xmlX64, StringComparison.Ordinal);
        Assert.DoesNotContain("allowElevation", xmlX64, StringComparison.OrdinalIgnoreCase);

        var msixCacheRoot = MsixDistributionPackager.ResolveModelCacheRoot(
            packageFamilyName: "DigitalBrainTech.IntoChatOS_8wekyb3d8bbwe",
            localAppData: @"C:\Users\demo\AppData\Local");
        Assert.EndsWith(
            Path.Combine("Packages", "DigitalBrainTech.IntoChatOS_8wekyb3d8bbwe", "LocalCache", "IntoChat", "models"),
            msixCacheRoot,
            StringComparison.OrdinalIgnoreCase);
    }
}
