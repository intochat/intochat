using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody.MacOs;
using IntoChat.OS.Release.Distribution;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;
using IntoChat.SystemLifecycle.Presentation;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Contexts.Release;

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
            await File.WriteAllTextAsync(Path.Combine(layout.KernelDir, "IntoChat.OS.Kernel"), "mach-o-kernel", ct);
            await File.WriteAllTextAsync(Path.Combine(layout.UnitHostDir, "IntoChat.OS.Sandbox"), "mach-o-sandbox", ct);

            OsBundleStage.StageCompanionRuntimeBinariesIfPresent(ridDir, "osx-arm64", layout);
            await OsBundleStage.EnsureRootLaunchersAndMainExecutableAsync(layout, ct);

            Assert.True(File.Exists(Path.Combine(layout.MacContentsDir, "Info.plist")));
            Assert.True(File.Exists(Path.Combine(layout.MacOsExecutablesDir, "intochat_os_flutter")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "runtime", "os", "IntoChat.OS.Kernel")));
            Assert.True(File.Exists(Path.Combine(layout.MacResourcesDir, "runtime", "unithost", "IntoChat.OS.Sandbox")));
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
    [InlineData(ClientPlatform.WinX64, false, "IntoChat.OS.Kernel.exe")]
    [InlineData(ClientPlatform.LinuxX64, true, "intochat_os_flutter")]
    [InlineData(ClientPlatform.LinuxArm64, false, "IntoChat.OS.Kernel")]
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
    public async Task VelopackDesktopUpdateApplier_PrefersMeshPeer7443DeltaFeedSeedsLocalCacheAndEnforcesAntiRollback()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = Directory.CreateTempSubdirectory("intochat-vpk-applier-");
        try
        {
            var (priv, pub) = Ed25519ReleaseVerifier.GenerateKeyPair();
            var verifier = new Ed25519ReleaseVerifier([pub]);

            var deltaBytes = Encoding.UTF8.GetBytes("velopack-zstd-delta-payload-v1.3.0");
            var deltaSha = Convert.ToHexStringLower(SHA256.HashData(deltaBytes));
            var fullSha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("full-payload")));

            var signedManifest = Ed25519ReleaseVerifier.SignManifest(
                new SignedOsReleaseManifest(
                    Version: "1.3.0",
                    SecurityEpoch: 5,
                    Architecture: "arm64",
                    RootfsImageSha256: fullSha,
                    DmVerityRootHash: deltaSha,
                    SignedUkiSha256: fullSha,
                    CompressedBytes: deltaBytes.Length,
                    Ed25519Signature: []),
                priv);

            var feedJson = Encoding.UTF8.GetBytes("""
                {
                  "Assets": [
                    {
                      "PackageId": "IntoChatOS",
                      "Version": "1.3.0",
                      "Type": "Delta",
                      "FileName": "IntoChatOS-1.3.0-osx-delta.nupkg",
                      "SHA256": "__DELTA_SHA__"
                    },
                    {
                      "PackageId": "IntoChatOS",
                      "Version": "1.3.0",
                      "Type": "Full",
                      "FileName": "IntoChatOS-1.3.0-osx-full.nupkg",
                      "SHA256": "__FULL_SHA__"
                    }
                  ]
                }
                """.Replace("__DELTA_SHA__", deltaSha, StringComparison.Ordinal)
                   .Replace("__FULL_SHA__", fullSha, StringComparison.Ordinal));

            var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(
                signedManifest,
                new JsonSerializerOptions(JsonSerializerDefaults.General));

            var peerHits = new List<Uri>();
            var publicHits = new List<Uri>();
            var fakeUpdaterPath = Path.Combine(temp.FullName, "UpdateMac");
            await File.WriteAllTextAsync(fakeUpdaterPath, "#!/bin/sh\n", ct);
            IReadOnlyList<string>? invokedArgs = null;

            var applier = new VelopackDesktopUpdateApplier(
                verifier: verifier,
                cacheRootDir: Path.Combine(temp.FullName, "cache", "updates", "velopack"),
                publicFeedBaseUri: new Uri("https://releases.intochat.io/stable/"),
                fetchBytesAsync: (uri, isPeer, _) =>
                {
                    if (isPeer)
                    {
                        peerHits.Add(uri);
                        if (uri.AbsolutePath.EndsWith("releases.osx.manifest.json", StringComparison.Ordinal))
                        {
                            return Task.FromResult<byte[]?>(manifestBytes);
                        }
                        if (uri.AbsolutePath.EndsWith("releases.osx.json", StringComparison.Ordinal))
                        {
                            return Task.FromResult<byte[]?>(feedJson);
                        }
                        if (uri.AbsolutePath.EndsWith("IntoChatOS-1.3.0-osx-delta.nupkg", StringComparison.Ordinal))
                        {
                            return Task.FromResult<byte[]?>(deltaBytes);
                        }
                    }
                    else
                    {
                        publicHits.Add(uri);
                    }

                    return Task.FromResult<byte[]?>(null);
                },
                runtimeIdentifierOverride: "osx-arm64",
                updateExecutableOverride: fakeUpdaterPath,
                launchUpdaterOverride: (_, args, _) =>
                {
                    invokedArgs = args;
                    return Task.CompletedTask;
                });

            var peerUris = new[] { new Uri("https://192.168.1.42:7443/mesh/v1/os-image/latest") };

            // 1. Anti-rollback rejection when device minimum SecurityEpoch (9) > manifest epoch (5)
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                applier.CheckLatestAsync("1.0.0", minimumSecurityEpoch: 9, peerUris, ct));

            // 2. Peer-first discovery & delta staging
            peerHits.Clear();
            var discovered = await applier.CheckLatestAsync("1.0.0", minimumSecurityEpoch: 3, peerUris, ct);
            Assert.NotNull(discovered);
            Assert.Equal("1.3.0", discovered.Version);
            Assert.Contains("192.168.1.42:7443/mesh/v1/os-image/velopack/osx-arm64/IntoChatOS-1.3.0-osx-delta.nupkg", discovered.DownloadUrl, StringComparison.Ordinal);
            Assert.Empty(publicHits);

            var (slot, pkgHash) = await applier.StageAsync(discovered, minimumSecurityEpoch: 3, peerUris, ct);
            Assert.Equal(OsSlot.Unknown, slot);
            Assert.Equal(deltaSha, pkgHash);
            Assert.Empty(publicHits);

            // Local cache seeded so other Mesh peers can pull from this device
            Assert.True(File.Exists(Path.Combine(applier.RidCacheDirectory, "releases.osx.json")));
            Assert.True(File.Exists(Path.Combine(applier.RidCacheDirectory, "releases.osx.manifest.json")));
            Assert.True(File.Exists(Path.Combine(applier.RidCacheDirectory, "IntoChatOS-1.3.0-osx-delta.nupkg")));

            await applier.ApplyAndRestartAsync(discovered, ct);
            Assert.NotNull(invokedArgs);
            Assert.Contains("apply", invokedArgs);
            Assert.Contains("--restart", invokedArgs);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task BareMetalAbSlotUpdateApplier_And_SystemUpdateNeuron_TransitionCleanlyFromCheckToStageToReboot()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = Directory.CreateTempSubdirectory("intochat-ab-neuron-");
        try
        {
            var (priv, pub) = Ed25519ReleaseVerifier.GenerateKeyPair();
            var verifier = new Ed25519ReleaseVerifier([pub]);
            var payload = new byte[8 * 4096];
            RandomNumberGenerator.Fill(payload);
            var ukiBytes = Encoding.UTF8.GetBytes("MZ-signed-uki-v2.0.0");

            var hostArch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64
                ? "arm64"
                : "x86_64";

            var manifest = Ed25519ReleaseVerifier.SignManifest(
                new SignedOsReleaseManifest(
                    Version: "2.0.0",
                    SecurityEpoch: 4,
                    Architecture: hostArch,
                    RootfsImageSha256: Convert.ToHexStringLower(SHA256.HashData(payload)),
                    DmVerityRootHash: InactiveSlotBlockWriter.ComputeDeterministicDmVerityRootHash(payload),
                    SignedUkiSha256: Convert.ToHexStringLower(SHA256.HashData(ukiBytes)),
                    CompressedBytes: payload.Length,
                    Ed25519Signature: []),
                priv);

            var espRoot = Path.Combine(temp.FullName, "boot");
            var probe = new InMemoryAbPartitionProbe();
            var writer = new InactiveSlotBlockWriter(verifier, probe, espBootRoot: espRoot);
            var source = new StubPayloadSource(manifest, payload, ukiBytes);
            var rebootTriggered = false;

            var applier = new BareMetalAbSlotUpdateApplier(
                verifier,
                source,
                writer,
                rebootActuator: (_, _) =>
                {
                    rebootTriggered = true;
                    return Task.CompletedTask;
                },
                expectedArchitectureOverride: hostArch);

            var brainId = new BrainId("local");
            await using var services = new ServiceCollection()
                .AddSingleton<ISystemUpdateApplier>(applier)
                .BuildServiceProvider();

            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = brainId;
                o.Services = services;
            });
            os.Register<SystemUpdateNeuron>();

            var owner = TestCallers.Stand(os.Edge.Person("local", "owner", brainId), Standing.Owner);
            using (os.Edge.Enter(owner))
            {
                var updater = os.Get<ISystemUpdate>(new NeuronId(brainId, ISystemUpdate.ModuleId, ISystemUpdate.DefaultKey));

                var initial = await updater.Status();
                Assert.Equal(SystemUpdatePhase.Idle, initial.Phase);

                var checkedSnap = await updater.CheckForUpdate();
                Assert.NotNull(checkedSnap.AvailableRelease);
                Assert.Equal("2.0.0", checkedSnap.AvailableRelease.Version);

                var stagedSnap = await updater.StageUpdate();
                Assert.Equal(SystemUpdatePhase.ReadyToReboot, stagedSnap.Phase);
                Assert.Equal("2.0.0", stagedSnap.StagedSlotVersion);
                Assert.Equal(4, stagedSnap.MinimumSecurityEpoch);
                Assert.True(File.Exists(Path.Combine(espRoot, "EFI", "Linux", "intochat-b+3-0.efi")));
                Assert.False(File.Exists(Path.Combine(espRoot, "loader", "loader.conf")));

                await updater.RebootIntoStagedUpdate();
                Assert.True(rebootTriggered);
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void MacOsKeychainMasterKeyCustody_ProvisionsOnceAndRoundTripsAccountBoundSecrets()
    {
        var backend = new InMemoryKeychainBackend();
        var custody = new MacOsKeychainMasterKeyCustody(backend);

        var plaintext = Encoding.UTF8.GetBytes("sovereign-brain-sqlite-master-secret");
        var wrapped = custody.Wrap("owner", "brain.vault.v1", plaintext);

        Assert.Equal(1, backend.AddCalls);
        Assert.Equal(plaintext, custody.Unwrap("owner", "brain.vault.v1", wrapped));

        // Second instance reads the existing 32-byte Keychain root without overwriting it
        var secondInstance = new MacOsKeychainMasterKeyCustody(backend);
        Assert.Equal(plaintext, secondInstance.Unwrap("owner", "brain.vault.v1", wrapped));
        Assert.Equal(1, backend.AddCalls);

        Assert.ThrowsAny<CryptographicException>(() => secondInstance.Unwrap("other-account", "brain.vault.v1", wrapped));
    }

    [Fact]
    public void InstallScriptsAndHomebrewCask_ContainZeroLegacyDesktopReferencesAndPathGuardsHold()
    {
        var repoRoot = RepoRoot();
        var installSh = File.ReadAllText(Path.Combine(repoRoot, "eng", "install", "install.sh"));
        var installPs1 = File.ReadAllText(Path.Combine(repoRoot, "eng", "install", "install.ps1"));
        var wingetYaml = File.ReadAllText(Path.Combine(repoRoot, "eng", "release", "winget", "IntoChat.OS.yaml"));
        var brewCask = File.ReadAllText(Path.Combine(repoRoot, "eng", "release", "homebrew", "intochat.rb"));
        var infoPlist = File.ReadAllText(Path.Combine(repoRoot, "ui", "macos", "Runner", "Info.plist"));

        Assert.DoesNotContain("IntoChat.OS.Desktop", installSh, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("IntoChat.OS.Desktop", installPs1, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("IntoChat.OS.Desktop", wingetYaml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("intochat_os_flutter.exe", installPs1, StringComparison.Ordinal);
        Assert.Contains("IntoChat.OS.Kernel.exe", installPs1, StringComparison.Ordinal);
        Assert.Contains("intochat_os_flutter.exe", wingetYaml, StringComparison.Ordinal);
        Assert.DoesNotContain("IntoChat.OS.Desktop", brewCask, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IntoChat OS.app", brewCask, StringComparison.Ordinal);
        Assert.Contains("<string>intochat</string>", infoPlist, StringComparison.Ordinal);
        Assert.Contains("<string>14.0</string>", infoPlist, StringComparison.Ordinal);

        Assert.True(SystemUpdateCacheEndpoints.IsSafePathSegment("osx-arm64"));
        Assert.False(SystemUpdateCacheEndpoints.IsSafePathSegment("../osx-arm64"));
        Assert.True(SystemUpdateCacheEndpoints.IsAllowedCachedAssetName("IntoChatOS-1.3.0-osx-delta.nupkg"));
        Assert.True(SystemUpdateCacheEndpoints.IsAllowedCachedAssetName("releases.osx.json"));
        Assert.False(SystemUpdateCacheEndpoints.IsAllowedCachedAssetName("../secrets.json"));
        Assert.False(SystemUpdateCacheEndpoints.IsAllowedCachedAssetName("shell.sh"));
    }

    private sealed class StubPayloadSource(
        SignedOsReleaseManifest manifest,
        byte[] payload,
        byte[] ukiBytes) : ISystemUpdatePayloadSource
    {
        public Task<(SignedOsReleaseManifest? Manifest, Func<CancellationToken, Task<Stream>>? OpenImageStream, byte[]? SignedUkiBytes)> FetchLatestAsync(
            IReadOnlyList<Uri> peerCacheUris,
            CancellationToken ct)
            => Task.FromResult<(SignedOsReleaseManifest?, Func<CancellationToken, Task<Stream>>?, byte[]?)>(
                (manifest, _ => Task.FromResult<Stream>(new MemoryStream(payload, writable: false)), ukiBytes));
    }

    private sealed class InMemoryAbPartitionProbe : IPartitionLayoutProbe
    {
        private byte[] _slotB = [];

        public SovereignBootMode CurrentBootMode => SovereignBootMode.Installed;
        public OsSlot ActiveSlot => OsSlot.SlotA;

        public IReadOnlyList<PartitionDescriptor> ListSystemPartitions() =>
        [
            new("/dev/nvme0n1p2", InactiveSlotBlockWriter.SlotALabel, IsMounted: true),
            new("/dev/nvme0n1p3", InactiveSlotBlockWriter.SlotBLabel, IsMounted: false),
            new("/dev/nvme0n1p4", InactiveSlotBlockWriter.StatePartitionLabel, IsMounted: true),
        ];

        public Stream OpenRawPartitionWrite(string devicePath) => new CommitMemoryStream(bytes => _slotB = bytes);
        public Stream OpenRawPartitionRead(string devicePath) => new MemoryStream(_slotB, writable: false);

        private sealed class CommitMemoryStream(Action<byte[]> onDispose) : MemoryStream
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    onDispose(ToArray());
                }

                base.Dispose(disposing);
            }
        }
    }

    private sealed class InMemoryKeychainBackend : IMacOsKeychainBackend
    {
        private readonly Dictionary<(string Service, string Account), byte[]> _items = [];

        public int AddCalls { get; private set; }

        public bool TryReadSecret(string service, string account, out byte[]? secretBytes)
        {
            if (_items.TryGetValue((service, account), out var stored))
            {
                secretBytes = (byte[])stored.Clone();
                return true;
            }

            secretBytes = null;
            return false;
        }

        public void AddSecret(string service, string account, ReadOnlySpan<byte> secretBytes)
        {
            AddCalls++;
            _items[(service, account)] = secretBytes.ToArray();
        }
    }
}

public sealed class ClientDistributionAndAppleNotaryFacts
{
    private static string RepoRoot() => DistributionOptions.FindRepoRoot();

    [Fact]
    public void BuildVelopackArguments_ReadsAppleSigningEnvironmentFallbacksAndResolvesAllDesktopChannels()
    {
        Assert.Equal("win", ClientPlatform.WinX64.VelopackChannel());
        Assert.Equal("win", ClientPlatform.WinArm64.VelopackChannel());
        Assert.Equal("linux", ClientPlatform.LinuxX64.VelopackChannel());
        Assert.Equal("linux", ClientPlatform.LinuxArm64.VelopackChannel());
        Assert.Equal("osx", ClientPlatform.OsxArm64.VelopackChannel());
        Assert.Equal("osx", ClientPlatform.OsxX64.VelopackChannel());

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
}
