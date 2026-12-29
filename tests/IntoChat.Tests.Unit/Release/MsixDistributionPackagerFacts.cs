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

    [Fact]
    public void StageCompanionRuntimeBinariesAndStrictBundleValidationEnforcePresenceAndBudget()
    {
        var fakeRepo = Directory.CreateTempSubdirectory("intochat-strict-repo-").FullName;
        var bundleDir = Directory.CreateTempSubdirectory("intochat-strict-bundle-").FullName;
        try
        {
            const string rid = "win-x64";
            var nativeDir = Path.Combine(fakeRepo, "native", "intochat_net", "target", "release");
            var binDir = Path.Combine(fakeRepo, "artifacts", "runtime-bin", rid);
            Directory.CreateDirectory(nativeDir);
            Directory.CreateDirectory(binDir);

            File.WriteAllBytes(Path.Combine(nativeDir, "intochat_net.dll"), [1, 2, 3, 4]);
            File.WriteAllBytes(Path.Combine(binDir, "llama-server.exe"), [5, 6, 7, 8]);
            File.WriteAllBytes(Path.Combine(binDir, "postgres.exe"), [9, 10, 11, 12]);
            File.WriteAllBytes(Path.Combine(binDir, "initdb.exe"), [13, 14, 15, 16]);

            var layout = OsBundleStage.PrepareLayoutSkeleton(bundleDir, ClientPlatform.WinX64);

            // Missing required binaries must fail StrictBundle validation.
            Assert.Throws<InvalidOperationException>(() => MsixDistributionPackager.AssertStrictRuntimeBinaries(layout));

            OsBundleStage.StageCompanionRuntimeBinariesIfPresent(fakeRepo, rid, layout);

            Assert.True(File.Exists(Path.Combine(layout.RuntimeBinDir, "intochat_net.dll")));
            Assert.True(File.Exists(Path.Combine(layout.RuntimeBinDir, "llama-server.exe")));
            Assert.True(File.Exists(Path.Combine(layout.RuntimeBinDir, "postgres.exe")));
            Assert.True(File.Exists(Path.Combine(layout.RuntimeBinDir, "initdb.exe")));

            // All required binaries present and non-zero within <220 MiB budget must pass.
            MsixDistributionPackager.AssertStrictRuntimeBinaries(layout);

            // Zero-length binary must fail StrictBundle validation.
            File.WriteAllBytes(Path.Combine(layout.RuntimeBinDir, "llama-server.exe"), []);
            Assert.Throws<InvalidOperationException>(() => MsixDistributionPackager.AssertStrictRuntimeBinaries(layout));
        }
        finally
        {
            Directory.Delete(fakeRepo, recursive: true);
            Directory.Delete(bundleDir, recursive: true);
        }
    }
}
