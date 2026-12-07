using IntoChat.OS.Aspire.Hosting.Distribution;

namespace IntoChat.OS.Kernel.Tests.Unit.Install;

// Verifies the compiled Aspire distribution model: versionless OsBundleStage inputs across all 5 targets,
// strict SemVer release stamps only at the Velopack packaging edge, and vpk CLI argument assembly.
public sealed class PackageReleaseInputFacts
{
    private static string RepoRoot() => DistributionOptions.FindRepoRoot();

    [Theory]
    [InlineData("win-x64", ClientPlatform.WinX64)]
    [InlineData("linux-x64", ClientPlatform.LinuxX64)]
    [InlineData("osx-arm64", ClientPlatform.OsxArm64)]
    [InlineData("android", ClientPlatform.Android)]
    [InlineData("ios", ClientPlatform.Ios)]
    public void AssertInputsFindsEveryPlatformInputWithoutAnyVersionFile(string token, ClientPlatform expected)
    {
        var parsed = ClientPlatformTargets.Parse(token);
        Assert.Equal(expected, parsed);

        var verified = OsBundleStage.AssertInputs(RepoRoot(), parsed, skipFlutter: false);
        Assert.NotEmpty(verified);
        Assert.Contains(verified, static path => path.EndsWith("pubspec.yaml", StringComparison.Ordinal));

        if (parsed.IsDesktop())
        {
            Assert.Contains(verified, static path => path.EndsWith("IntoChat.OS.Desktop.csproj", StringComparison.Ordinal));
            Assert.Contains(verified, static path => path.EndsWith("IntoChat.OS.Kernel.csproj", StringComparison.Ordinal));
            Assert.Contains(verified, static path => path.EndsWith("IntoChat.OS.Sandbox.csproj", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void AssertInputsFailsAndNamesMissingInputInEmptyDirectory()
    {
        var temp = Directory.CreateTempSubdirectory("intochat-pkg-inputs-");
        try
        {
            var ex = Assert.Throws<InvalidOperationException>(
                () => OsBundleStage.AssertInputs(temp.FullName, ClientPlatform.WinX64, skipFlutter: false));

            Assert.Contains("IntoChat.OS.Desktop.csproj", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void BuildVelopackArgumentsStampsVersionAndPlatformChannelCleanly()
    {
        var repoRoot = RepoRoot();
        var options = new DistributionOptions
        {
            RepoRoot = repoRoot,
            Platform = ClientPlatform.WinX64,
            Stamp = new ReleaseStamp("v0.30.4"),
        };

        var args = ClientDistributionPackager.BuildVelopackArguments(
            options,
            bundleDir: Path.Combine(repoRoot, "artifacts", "bundle", "win-x64"),
            outputDir: Path.Combine(repoRoot, "artifacts", "release"),
            channel: "win",
            trustedSignMetadataPath: "az-sign.json");

        Assert.Contains("vpk", args);
        Assert.Contains("pack", args);
        Assert.Contains("IntoChatOS", args);
        Assert.Contains("0.30.4", args);
        Assert.Contains("IntoChat.OS.Desktop.exe", args);
        Assert.Contains("--azureTrustedSignFile", args);
        Assert.Contains("az-sign.json", args);
    }
}
