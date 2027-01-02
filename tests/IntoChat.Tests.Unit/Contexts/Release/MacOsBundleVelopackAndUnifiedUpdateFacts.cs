using System.Security.Cryptography;
using System.Text;
using IntoChat.Host.Custody;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;
using IntoChat.Release.Distribution;

namespace IntoChat.Tests.Unit.Contexts.Release;

public sealed class MacOsBundleVelopackAndUnifiedUpdateFacts
{
    private static string RepoRoot() => DistributionOptions.FindRepoRoot();

    [Fact]
    public async Task OsBundleStage_MacOsLayoutStagesCanonicalAppBundleAndRootLaunchers()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = Directory.CreateTempSubdirectory("intochat-macos-bundle-");
        try
        {
            var repoRoot = RepoRoot();
            var ridDir = Path.Combine(temp.FullName, "fake-repo");
            Directory.CreateDirectory(Path.Combine(ridDir, "artifacts", "runtime-bin", "osx-arm64"));
            foreach (var bin in new[] { "pin-vault", "pin-vault-gui", "ci-runners", "wg-socks" })
            {
                await File.WriteAllTextAsync(Path.Combine(ridDir, "artifacts", "runtime-bin", "osx-arm64", bin), "#!/bin/sh\n", ct);
            }

            var bundleDir = Path.Combine(temp.FullName, "staged-osx-arm64");
            var layout = OsBundleStage.PrepareLayoutSkeleton(bundleDir, ClientPlatform.OsxArm64, repoRoot);

            await File.WriteAllTextAsync(Path.Combine(layout.MacOsExecutablesDir, "intochat_os_flutter"), "mach-o-flutter", ct);
            await File.WriteAllTextAsync(Path.Combine(layout.KernelDir, "IntoChat.Kernel"), "mach-o-kernel", ct);
            await File.WriteAllTextAsync(Path.Combine(layout.UnitHostDir, "IntoChat.Sandbox"), "mach-o-sandbox", ct);

            OsBundleStage.StageCompanionRuntimeBinariesIfPresent(ridDir, "osx-arm64", layout);
            await OsBundleStage.EnsureRootLaunchersAndMainExecutableAsync(layout, ct);

            Assert.True(File.Exists(Path.Combine(layout.MacContentsDir, "Info.plist")));
            Assert.True(File.Exists(Path.Combine(layout.MacOsExecutablesDir, "intochat_os_flutter")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "runtime", "os", "IntoChat.Kernel")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "runtime", "unithost", "IntoChat.Sandbox")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "runtime", "bin", "pin-vault")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "runtime", "bin", "pin-vault-gui")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "runtime", "bin", "ci-runners")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "runtime", "bin", "wg-socks")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "cli", "intochat")));
            Assert.True(File.Exists(Path.Combine(layout.RootDir, "intochat")));

            var options = new DistributionOptions
            {
                RepoRoot = repoRoot,
                Platform = ClientPlatform.OsxArm64,
                Stamp = new ReleaseStamp("1.4.0"),
                SignAppIdentity = "Developer ID Application: IntoChat Inc (TEAM123)",
                SignInstallIdentity = "Developer ID Installer: IntoChat Inc (TEAM123)",
                EntitlementsPath = "/tmp/Release.entitlements",
                NotaryProfile = "intochat-notary-profile",
            };

            var vpkArgs = ClientDistributionPackager.BuildVelopackArguments(
                options,
                bundleDir: bundleDir,
                outputDir: Path.Combine(temp.FullName, "out"),
                channel: "osx");

            var packDirIdx = vpkArgs.IndexOf("--packDir");
            var mainExeIdx = vpkArgs.IndexOf("--mainExe");
            Assert.True(packDirIdx >= 0);
            Assert.True(mainExeIdx >= 0);
            Assert.Equal(layout.MacAppBundleDir, vpkArgs[packDirIdx + 1]);
            Assert.Equal("intochat_os_flutter", vpkArgs[mainExeIdx + 1]);
            Assert.True(File.Exists(Path.Combine(vpkArgs[packDirIdx + 1], "Contents", "MacOS", vpkArgs[mainExeIdx + 1])));

            Assert.Contains("--signAppIdentity", vpkArgs);
            Assert.Contains("Developer ID Application: IntoChat Inc (TEAM123)", vpkArgs);
            Assert.Contains("--signInstallIdentity", vpkArgs);
            Assert.Contains("Developer ID Installer: IntoChat Inc (TEAM123)", vpkArgs);
            Assert.Contains("--signEntitlements", vpkArgs);
            Assert.Contains("/tmp/Release.entitlements", vpkArgs);
            Assert.Contains("--notaryProfile", vpkArgs);
            Assert.Contains("intochat-notary-profile", vpkArgs);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(ClientPlatform.WinX64, true, "intochat_os_flutter.exe")]
    [InlineData(ClientPlatform.WinX64, false, "IntoChat.Kernel.exe")]
    [InlineData(ClientPlatform.LinuxX64, true, "intochat_os_flutter")]
    [InlineData(ClientPlatform.LinuxArm64, false, "IntoChat.Kernel")]
    public async Task OsBundleStage_WindowsAndLinuxRootMainExeAlwaysExistsInVelopackPackDir(
        ClientPlatform platform,
        bool includeFlutterShell,
        string expectedMainExe)
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = Directory.CreateTempSubdirectory("intochat-root-mainexe-");
        try
        {
            var layout = OsBundleStage.PrepareLayoutSkeleton(temp.FullName, platform);
            await File.WriteAllTextAsync(Path.Combine(layout.KernelDir, platform.KernelExecutableName()), "kernel-bin", ct);
            if (includeFlutterShell)
            {
                await File.WriteAllTextAsync(Path.Combine(layout.ShellDir, platform.FlutterExecutableName()), "flutter-bin", ct);
            }

            await OsBundleStage.EnsureRootLaunchersAndMainExecutableAsync(layout, ct);

            var options = new DistributionOptions
            {
                RepoRoot = RepoRoot(),
                Platform = platform,
                Stamp = new ReleaseStamp("1.4.0"),
            };

            var args = ClientDistributionPackager.BuildVelopackArguments(
                options,
                bundleDir: temp.FullName,
                outputDir: Path.Combine(temp.FullName, "out"),
                channel: platform.VelopackChannel());

            var packDir = args[args.IndexOf("--packDir") + 1];
            var mainExe = args[args.IndexOf("--mainExe") + 1];

            Assert.Equal(expectedMainExe, mainExe);
            Assert.True(File.Exists(Path.Combine(packDir, mainExe)));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void MasterKeyCustody_ProvisionsOnceAndRoundTripsAccountBoundSecrets()
    {
        var store = new InMemoryRootKeyStore();
        var custody = new MasterKeyCustody(store);

        var plaintext = Encoding.UTF8.GetBytes("sovereign-brain-sqlite-master-secret");
        var wrapped = custody.Wrap("owner", "brain.vault.v1", plaintext);

        Assert.Equal(1, store.Calls);
        Assert.Equal(plaintext, custody.Unwrap("owner", "brain.vault.v1", wrapped));

        // Second instance reads the existing 32-byte root without overwriting it
        var secondInstance = new MasterKeyCustody(store);
        Assert.Equal(plaintext, secondInstance.Unwrap("owner", "brain.vault.v1", wrapped));

        Assert.ThrowsAny<CryptographicException>(() => secondInstance.Unwrap("other-account", "brain.vault.v1", wrapped));
    }

    [Fact]
    public void InstallScriptsAndHomebrewCask_ContainZeroLegacyDesktopReferencesAndPathGuardsHold()
    {
        var repoRoot = RepoRoot();
        var installSh = File.ReadAllText(Path.Combine(repoRoot, "eng", "install", "install.sh"));
        var installPs1 = File.ReadAllText(Path.Combine(repoRoot, "eng", "install", "install.ps1"));
        var wingetYaml = File.ReadAllText(Path.Combine(repoRoot, "eng", "release", "winget", "IntoChat.yaml"));
        var brewCask = File.ReadAllText(Path.Combine(repoRoot, "eng", "release", "homebrew", "intochat.rb"));
        var infoPlist = File.ReadAllText(Path.Combine(repoRoot, "ui", "macos", "Runner", "Info.plist"));

        Assert.DoesNotContain("IntoChat.Desktop", installSh, StringComparison.Ordinal);
        Assert.DoesNotContain("IntoChat.Desktop", installPs1, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("IntoChat.Desktop", wingetYaml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("intochat_os_flutter.exe", installPs1, StringComparison.Ordinal);
        Assert.Contains("IntoChat.Kernel.exe", installPs1, StringComparison.Ordinal);
        Assert.Contains("intochat_os_flutter.exe", wingetYaml, StringComparison.Ordinal);
        Assert.DoesNotContain("IntoChat.Desktop", brewCask, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IntoChat OS.app", brewCask, StringComparison.Ordinal);
        Assert.Contains("<string>intochat</string>", infoPlist, StringComparison.Ordinal);
        Assert.Contains("<string>14.0</string>", infoPlist, StringComparison.Ordinal);
    }

    private sealed class InMemoryRootKeyStore : IRootKeyStore
    {
        private byte[]? _root;

        public int Calls { get; private set; }

        public byte[] GetOrCreateRootKey()
        {
            Calls++;
            _root ??= RandomNumberGenerator.GetBytes(32);
            return (byte[])_root.Clone();
        }
    }
}

public sealed class ClientDistributionAndAppleNotaryFacts
{
    private static string RepoRoot() => DistributionOptions.FindRepoRoot();

    [Fact]
    public void BuildVelopackArguments_ReadsAppleSigningEnvironmentFallbacksAndResolvesAllDesktopChannels()
    {
        Assert.Equal("win-x64", ClientPlatform.WinX64.VelopackChannel());
        Assert.Equal("win-arm64", ClientPlatform.WinArm64.VelopackChannel());
        Assert.Equal("linux-x64", ClientPlatform.LinuxX64.VelopackChannel());
        Assert.Equal("linux-arm64", ClientPlatform.LinuxArm64.VelopackChannel());
        Assert.Equal("osx-arm64", ClientPlatform.OsxArm64.VelopackChannel());
        Assert.Equal("osx-x64", ClientPlatform.OsxX64.VelopackChannel());

        var repoRoot = RepoRoot();
        var options = new DistributionOptions
        {
            RepoRoot = repoRoot,
            Platform = ClientPlatform.OsxX64,
            Stamp = new ReleaseStamp("v1.5.2", channel: "stable"),
            SignAppIdentity = "Developer ID Application: IntoChat (ABCDE12345)",
            NotaryProfile = "intochat-keychain-notary",
        };

        var args = ClientDistributionPackager.BuildVelopackArguments(
            options,
            bundleDir: Path.Combine(repoRoot, "artifacts", "bundle", "osx-x64"),
            outputDir: Path.Combine(repoRoot, "artifacts", "release"),
            channel: options.Platform.VelopackChannel());

        Assert.Contains("--bundleId", args);
        Assert.Contains(ClientPlatformTargets.MacBundleId, args);
        Assert.Contains("--signAppIdentity", args);
        Assert.Contains("Developer ID Application: IntoChat (ABCDE12345)", args);
        Assert.Contains("--notaryProfile", args);
        Assert.Contains("intochat-keychain-notary", args);
    }

    [Fact]
    public void BuildVelopackArguments_WithoutAnAppleIdentity_SignsAdHocWithTheAppsEntitlements()
    {
        var repoRoot = RepoRoot();
        var options = new DistributionOptions { RepoRoot = repoRoot, Platform = ClientPlatform.OsxArm64, Stamp = new ReleaseStamp("1.5.2") };

        var args = ClientDistributionPackager.BuildVelopackArguments(options, Path.Combine(repoRoot, "no-bundle"), Path.Combine(repoRoot, "no-output"), "osx-arm64");

        Assert.Equal("-", args[args.IndexOf("--signAppIdentity") + 1]);
        var entitlements = args[args.IndexOf("--signEntitlements") + 1];
        Assert.Equal(Path.Combine(repoRoot, "ui", "macos", "Runner", "Release.entitlements"), entitlements);
        Assert.DoesNotContain("\r", File.ReadAllText(entitlements), StringComparison.Ordinal);
        Assert.DoesNotContain("--signInstallIdentity", args);
    }

    [Fact]
    public async Task SigningWithoutAnAppleIdentity_RepairsTheSealThatAnAddedFileBroke()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "codesign exists on macOS only.");

        var ct = TestContext.Current.CancellationToken;
        var temp = Directory.CreateTempSubdirectory("intochat-seal-");
        try
        {
            var options = new DistributionOptions { RepoRoot = RepoRoot(), Platform = ClientPlatform.OsxArm64 };
            var layout = OsBundleStage.PrepareLayoutSkeleton(temp.FullName, ClientPlatform.OsxArm64);
            await File.WriteAllTextAsync(
                Path.Combine(layout.MacContentsDir, "Info.plist"),
                "<plist version=\"1.0\"><dict><key>CFBundleIdentifier</key><string>io.intochat.test</string><key>CFBundleExecutable</key><string>IntoChat.OS</string><key>CFBundlePackageType</key><string>APPL</string></dict></plist>",
                ct);
            File.Copy("/bin/echo", Path.Combine(layout.MacOsExecutablesDir, "IntoChat.OS"));
            await DesktopDistributionPackager.SignMacAppInsideOutAsync(options, temp.FullName, ct);

            await File.WriteAllTextAsync(Path.Combine(layout.MacOsExecutablesDir, "Added.dll"), "added", ct);
            await File.WriteAllTextAsync(Path.Combine(layout.KernelDir, "appsettings.json"), "{}", ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => DesktopDistributionPackager.VerifyMacSealAsync(layout.MacAppBundleDir, options.RepoRoot, ct));

            await DesktopDistributionPackager.SignMacAppInsideOutAsync(options, temp.FullName, ct);

            await DesktopDistributionPackager.VerifyMacSealAsync(layout.MacAppBundleDir, options.RepoRoot, ct);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void PlatformIntegration_SingleInstanceLockAndInstallRootResolutionWork()
    {
        var temp = Directory.CreateTempSubdirectory("intochat-lock-");
        try
        {
            using var first = IntoChat.OS.Supervisor.PlatformIntegration.TryAcquireSingleInstanceLock(temp.FullName);
            Assert.NotNull(first);

            using var second = IntoChat.OS.Supervisor.PlatformIntegration.TryAcquireSingleInstanceLock(temp.FullName);
            Assert.Null(second);

            var velopackCurrent = Path.Combine(temp.FullName, "IntoChatOS", "current");
            Assert.Equal(
                Path.Combine(temp.FullName, "IntoChatOS"),
                IntoChat.OS.Supervisor.PlatformIntegration.ResolveInstallRoot(velopackCurrent));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void OsBundleStage_PatchMacInfoPlistExecutableUpdatesCFBundleExecutable()
    {
        var temp = Directory.CreateTempSubdirectory("intochat-plist-");
        try
        {
            var plist = Path.Combine(temp.FullName, "Info.plist");
            File.WriteAllText(plist, "<plist><dict><key>CFBundleExecutable</key>\n<string>intochat_os_flutter</string></dict></plist>");

            OsBundleStage.PatchMacInfoPlistExecutable(plist, "IntoChat.OS");

            var updated = File.ReadAllText(plist);
            Assert.Contains("<string>IntoChat.OS</string>", updated, StringComparison.Ordinal);
            Assert.DoesNotContain("intochat_os_flutter", updated, StringComparison.Ordinal);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
