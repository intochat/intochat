using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.Portable;
using IntoChat.OS.Host.Custody.Tpm2;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.Integration.Custody;

/// <summary>
/// Hostile-input and non-destructive migration verification for <see cref="NonDestructiveBrainCustodyMigrator"/>
/// and <see cref="ConfinedRemovableMediaMounter"/>:
/// <list type="number">
/// <item>Losslessly migrates Desktop-custody wrapped per-brain keys &amp; vault secrets into <see cref="PortableFido2Argon2Custody"/> and <see cref="LinuxTpm2MasterKeyCustody"/> with atomic <c>.tmp</c> + <c>fsync</c> + <c>File.Move</c> crash safety.</item>
/// <item>Refuses empty, 1-byte truncated, wrong-passphrase, and bit-flipped GCM tag envelopes while leaving original custody files 100% untouched on disk.</item>
/// <item>Enforces <c>MS_NOSUID | MS_NODEV | MS_NOEXEC | MS_SYNCHRONOUS</c> (plus <c>MS_RDONLY</c> in <c>Ephemeral</c>), refuses <c>INTOCHAT-*</c> host NVMe partitions in <c>Ephemeral</c> mode, and blocks evil-USB symlink/junction escape attacks pointing to <c>relate.rl</c>.</item>
/// </list>
/// </summary>
public sealed class CustodyMigrationAndRemovableMediaFacts
{
    [Fact]
    public void DesktopMasterKeyWrappedVaultMigratesLosslesslyToPortableFido2AndSwtpmTpm2Custody()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-custody-migration-").FullName;
        try
        {
            // 1. Existing Desktop install seals 3 inner brain/vault secrets under ConfiguredMasterKeyCustody
            var desktopMasterString = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var desktopCustody = new ConfiguredMasterKeyCustody(Encoding.UTF8.GetBytes(desktopMasterString));

            var secrets = new Dictionary<string, byte[]>
            {
                ["brain|owner-primary"] = RandomNumberGenerator.GetBytes(32),
                ["vault|anthropic-api-key"] = Encoding.UTF8.GetBytes("sk-ant-api03-lossless-sovereign-migration-secret"),
                ["vault|github-pat"] = Encoding.UTF8.GetBytes("ghp_sovereignZeroWipeMigrationToken2026"),
            };

            var envelopeFiles = new Dictionary<string, string>();
            foreach (var (ctx, plain) in secrets)
            {
                var file = Path.Combine(tempDir, $"{ctx.Replace('|', '_')}.wrapped");
                File.WriteAllBytes(file, desktopCustody.Wrap("owner-account", ctx, plain));
                envelopeFiles[ctx] = file;
            }

            // 2. Migrate atomically on disk from Desktop custody -> Mode B PortableFido2Argon2Custody
            using var portableCustody = PortableFido2Argon2Custody.EnrollNew(
                "portable-sovereign-migration-2026!",
                PortableCustodyKdfParameters.ForTesting(8_192, 2, 2),
                enforceProductionFloor: false);

            foreach (var (ctx, file) in envelopeFiles)
            {
                NonDestructiveBrainCustodyMigrator.RewrapEnvelopeFileAtomically(
                    file,
                    source: desktopCustody,
                    target: portableCustody,
                    accountId: "owner-account",
                    context: ctx);

                var migratedBytes = File.ReadAllBytes(file);
                Assert.Equal("ICP2", Encoding.ASCII.GetString(migratedBytes.AsSpan(0, 4)));
                Assert.Equal(secrets[ctx], portableCustody.Unwrap("owner-account", ctx, migratedBytes));
            }

            // Verify zero leftover .tmp sibling files exist
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));

            // 3. Migrate atomically again from Mode B Portable USB -> Mode C Bare-Metal LinuxTpm2MasterKeyCustody!
            var silicon = new TcgTpm2SiliconEmulator();
            var tpm2Custody = new LinuxTpm2MasterKeyCustody(silicon.OpenSessionTransport);

            foreach (var (ctx, file) in envelopeFiles)
            {
                NonDestructiveBrainCustodyMigrator.RewrapEnvelopeFileAtomically(
                    file,
                    source: portableCustody,
                    target: tpm2Custody,
                    accountId: "owner-account",
                    context: ctx);

                var tpmWrappedBytes = File.ReadAllBytes(file);
                Assert.Equal("ICT2", Encoding.ASCII.GetString(tpmWrappedBytes.AsSpan(0, 4)));
                Assert.Equal(secrets[ctx], tpm2Custody.Unwrap("owner-account", ctx, tpmWrappedBytes));
            }

            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TruncatedBitFlippedAndWrongKeyEnvelopesFailClosedLeavingOriginalCustodyFileIntact()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-custody-hostile-rewrap-").FullName;
        try
        {
            var sourceCustody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
            var wrongSourceCustody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
            var silicon = new TcgTpm2SiliconEmulator();
            var targetTpm = new LinuxTpm2MasterKeyCustody(silicon.OpenSessionTransport);

            var secret = RandomNumberGenerator.GetBytes(32);
            var validWrapped = sourceCustody.Wrap("owner", "brain|key", secret);

            // 1. Empty byte array
            Assert.Throws<CryptographicException>(() =>
                NonDestructiveBrainCustodyMigrator.RewrapEnvelope(sourceCustody, targetTpm, "owner", "brain|key", []));

            // 2. 1-byte truncated header
            Assert.ThrowsAny<CryptographicException>(() =>
                NonDestructiveBrainCustodyMigrator.RewrapEnvelope(sourceCustody, targetTpm, "owner", "brain|key", [0x49]));

            // 3. Bit-flipped GCM authentication tag
            var bitFlipped = validWrapped.ToArray();
            bitFlipped[^1] ^= 0x80;
            Assert.ThrowsAny<CryptographicException>(() =>
                NonDestructiveBrainCustodyMigrator.RewrapEnvelope(sourceCustody, targetTpm, "owner", "brain|key", bitFlipped));

            // 4. Atomic file migration failure with wrong source key leaves original valid envelope file 100% untouched!
            var envelopePath = Path.Combine(tempDir, "brain_key.wrapped");
            File.WriteAllBytes(envelopePath, validWrapped);

            Assert.ThrowsAny<CryptographicException>(() =>
                NonDestructiveBrainCustodyMigrator.RewrapEnvelopeFileAtomically(
                    envelopePath,
                    source: wrongSourceCustody,
                    target: targetTpm,
                    accountId: "owner",
                    context: "brain|key"));

            Assert.Equal(validWrapped, File.ReadAllBytes(envelopePath));
            Assert.Equal(secret, sourceCustody.Unwrap("owner", "brain|key", File.ReadAllBytes(envelopePath)));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SymlinkOnMountedExternalUsbPointingToRelateGraphIsRefusedByPathConfinement()
    {
        var ct = TestContext.Current.CancellationToken;
        var sandboxRoot = Directory.CreateTempSubdirectory("intochat-evil-usb-test-").FullName;
        var mediaBase = Path.Combine(sandboxRoot, "media");
        var secretStateDir = Path.Combine(sandboxRoot, "var_lib_intochat", "brains", "owner");
        Directory.CreateDirectory(secretStateDir);

        var relateGraphFile = Path.Combine(secretStateDir, "relate.rl");
        await File.WriteAllTextAsync(relateGraphFile, "PRIVATE_CYPHER_MEMORY_GRAPH_NEVER_EXPOSED_TO_USB", ct);

        try
        {
            ulong recordedFlags = 0;
            string? recordedTarget = null;
            var mounter = new ConfinedRemovableMediaMounter(
                mediaBaseDirectory: mediaBase,
                mountSyscallOverride: (_, target, _, flags) =>
                {
                    recordedTarget = target;
                    recordedFlags = flags;
                },
                umountSyscallOverride: _ => { });

            // 1. Ephemeral mode refuses internal non-removable NVMe and any INTOCHAT-* labeled system/state partition!
            var hostNvmeState = new RemovableBlockPartition(
                DeviceNodePath: "/dev/nvme0n1p4",
                VolumeUuid: "9f8e7d6c-5b4a",
                FilesystemLabel: "INTOCHAT-STATE",
                FilesystemType: "ext4",
                IsRemovableUsbOrSd: false);
            Assert.False(ConfinedRemovableMediaMounter.CanMountPartition(hostNvmeState, SovereignBootMode.Ephemeral, out _));
            Assert.Throws<UnauthorizedAccessException>(() => mounter.MountPartition(hostNvmeState, SovereignBootMode.Ephemeral));

            var internalDriveNoLabel = new RemovableBlockPartition(
                DeviceNodePath: "/dev/nvme0n1p2",
                VolumeUuid: "windows-ntfs-data",
                FilesystemLabel: "Data",
                FilesystemType: "exfat",
                IsRemovableUsbOrSd: false);
            Assert.Throws<UnauthorizedAccessException>(() => mounter.MountPartition(internalDriveNoLabel, SovereignBootMode.Ephemeral));

            // 2. External camera USB drive mounts with MS_NOSUID | MS_NODEV | MS_NOEXEC | MS_SYNCHRONOUS | MS_RDONLY in Ephemeral mode
            var externalUsb = new RemovableBlockPartition(
                DeviceNodePath: "/dev/sdb1",
                VolumeUuid: "camera-usb-2026",
                FilesystemLabel: "CAMERA_SD",
                FilesystemType: "exfat",
                IsRemovableUsbOrSd: true);

            var mounted = mounter.MountPartition(externalUsb, SovereignBootMode.Ephemeral);
            Assert.True(mounted.ReadOnly);
            Assert.Equal(
                ConfinedRemovableMediaMounter.HardenedBaseMountFlags | ConfinedRemovableMediaMounter.MsRdonly,
                recordedFlags);
            Assert.NotNull(recordedTarget);

            // Legitimate regular file inside mounted USB is readable through ConfinedDiskStorage
            var legitPhoto = Path.Combine(mounted.MountDirectory, "photo.txt");
            await File.WriteAllTextAsync(legitPhoto, "LEGIT_CAMERA_NOTE", ct);
            Assert.Equal(legitPhoto, ConfinedRemovableMediaMounter.ResolveSafeEntryPath(mounted.MountDirectory, "photo.txt"));
            Assert.Equal("LEGIT_CAMERA_NOTE", await mounted.Storage.ReadTextByPath("photo.txt", ct));

            // 3. Relative path traversal ("../../var_lib_intochat/brains/owner/relate.rl") is refused immediately
            Assert.ThrowsAny<Exception>(() =>
                ConfinedRemovableMediaMounter.ResolveSafeEntryPath(mounted.MountDirectory, "../../var_lib_intochat/brains/owner/relate.rl"));
            await Assert.ThrowsAnyAsync<Exception>(async () =>
                await mounted.Storage.ReadTextByPath("../../var_lib_intochat/brains/owner/relate.rl", ct));

            // 4. Plant a real filesystem symlink or directory junction inside the mounted USB pointing to secretStateDir / relate.rl!
            var evilDirLink = Path.Combine(mounted.MountDirectory, "evil_brain_link");
            var createdDirReparse = TryCreateDirectoryLinkOrJunction(evilDirLink, secretStateDir);
            Assert.True(createdDirReparse, "Expected directory symlink or Windows NTFS junction creation to succeed in test sandbox.");

            // Both ResolveSafeEntryPath and ConfinedDiskStorage refuse traversal across the reparse point!
            Assert.Throws<ConfinementDenied>(() =>
                ConfinedRemovableMediaMounter.ResolveSafeEntryPath(mounted.MountDirectory, Path.Combine("evil_brain_link", "relate.rl")));

            await Assert.ThrowsAnyAsync<Exception>(async () =>
                await mounted.Storage.ReadTextByPath("evil_brain_link/relate.rl", ct));

            mounter.UnmountVolume(externalUsb.VolumeUuid);
        }
        finally
        {
            // Delete any junction/symlink before recursive cleanup so target secretStateDir is cleaned safely
            var maybeLink = Path.Combine(mediaBase, "camera-usb-2026", "evil_brain_link");
            if (Directory.Exists(maybeLink))
            {
                Directory.Delete(maybeLink, recursive: false);
            }

            Directory.Delete(sandboxRoot, recursive: true);
        }
    }

    [Fact]
    public async Task EphemeralMeshRamHydratorPullsEncryptedShardsOverMtlsStrictlyIntoVerifiedTmpfs()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;
        using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var homeNodeKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ownerSpki = ownerKey.ExportSubjectPublicKeyInfo();
        var homeNodeSpki = homeNodeKey.ExportSubjectPublicKeyInfo();

        using var ownerCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(ownerKey, "live-usb", now, TimeSpan.FromHours(1));
        using var homeCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(homeNodeKey, "home-nas", now, TimeSpan.FromHours(1));

        var ownerPort = ReservePort();
        var meshPort = ReservePort();
        var peerShardDir = Directory.CreateTempSubdirectory("intochat-hydrator-peer-").FullName;
        var simulatedTmpfsDir = Directory.CreateTempSubdirectory("intochat-hydrator-tmpfs-").FullName;

        using var peerStore = new FileSystemMeshShardStore(peerShardDir, hostMaxBytesPerOwner: 1024 * 1024);
        var inboundValidator = PinnedPeerCertificateValidator.FromPinnedSpkis([ownerSpki, homeNodeSpki]);
        var verifier = new CapabilityGrantVerifier(
            TimeProvider.System,
            issuerTrustPredicate: (_, spki) => CryptographicOperations.FixedTimeEquals(spki.Span, ownerSpki),
            minimumRevocationEpochLookup: _ => 1);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
            k.ConfigureIsolatedMeshEndpoints(ownerPort, meshPort, homeCert, inboundValidator, IPAddress.Loopback));
        builder.Services.AddSingleton<IMeshShardStore>(peerStore);
        builder.Services.AddSingleton(verifier);

        await using var peerApp = builder.Build();
        peerApp.UseMeshPortIsolation(meshPort);
        peerApp.MapBrainMesh();
        await peerApp.StartAsync(ct);

        try
        {
            var meshUri = new Uri($"https://127.0.0.1:{meshPort}");
            var egress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                ownerCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([homeNodeSpki]).Validate,
                AllowLoopbackDirect: true));
            var peerClient = new MeshPeerClient(egress, MeshPeerClient.DefaultEgressName);
            var replicator = new MeshBrainReplicator(peerClient, TimeProvider.System, chunkSizeBytes: 256);

            var brainId = new BrainId("owner-travel-amnesic");
            var ownerMasterKey = RandomNumberGenerator.GetBytes(32);
            var snapshotBytes = Encoding.UTF8.GetBytes("SOVEREIGN_EPHEMERAL_RAM_ONLY_SHARD_PAYLOAD_ZERO_NVME_WRITES");

            var grant = CapabilityGrantVerifier.MintGrant(
                grantId: "grant-hydrate-1",
                issuerBrainId: brainId,
                issuerSigningKey: ownerKey,
                subjectPeerId: "home-nas",
                subjectPublicKeySpki: homeNodeSpki,
                allowedScopes: [MeshScopes.ShardReadWrite],
                maxStorageBytes: 65536,
                maxRequestsPerMinute: 60,
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddHours(1),
                revocationEpoch: 1);

            await replicator.ReplicateAsync(brainId, 7, snapshotBytes, ownerMasterKey, ownerKey, "home-nas", meshUri, grant, ct);

            using var ramCustody = new EphemeralRamMasterKeyCustody();
            var hydrator = new EphemeralMeshRamHydrator(replicator, ramCustody);

            var diskBackedMounts = $"/dev/nvme0n1p4 {simulatedTmpfsDir.Replace('\\', '/')} ext4 rw,relatime 0 0\n";
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                hydrator.HydrateIntoVerifiedTmpfsAsync(
                    brainId,
                    simulatedTmpfsDir,
                    ownerMasterKey,
                    ownerSpki,
                    meshUri,
                    grant,
                    procMountsOverride: diskBackedMounts,
                    procSwapsOverride: "",
                    ct: ct));
            Assert.Empty(Directory.GetFiles(simulatedTmpfsDir));

            var tmpfsMounts = $"tmpfs {simulatedTmpfsDir.Replace('\\', '/')} tmpfs rw,nosuid,nodev 0 0\n";
            var receipt = await hydrator.HydrateIntoVerifiedTmpfsAsync(
                brainId,
                simulatedTmpfsDir,
                ownerMasterKey,
                ownerSpki,
                meshUri,
                grant,
                procMountsOverride: tmpfsMounts,
                procSwapsOverride: "Filename Type Size Used Priority\n/dev/zram0 partition 1048576 0 100\n",
                ct: ct);

            Assert.Equal(7, receipt.Sequence);
            Assert.True(File.Exists(receipt.SealedSnapshotPath));
            var rawOnTmpfs = await File.ReadAllBytesAsync(receipt.SealedSnapshotPath, ct);
            Assert.DoesNotContain("SOVEREIGN_EPHEMERAL_RAM_ONLY", Encoding.UTF8.GetString(rawOnTmpfs), StringComparison.Ordinal);

            var opened = hydrator.OpenHydratedSnapshot(brainId, receipt.SealedSnapshotPath);
            Assert.Equal(snapshotBytes, opened);

            ramCustody.Zeroize();
            Assert.Throws<ObjectDisposedException>(() => hydrator.OpenHydratedSnapshot(brainId, receipt.SealedSnapshotPath));
        }
        finally
        {
            await peerApp.StopAsync(ct);
            Directory.Delete(peerShardDir, recursive: true);
            Directory.Delete(simulatedTmpfsDir, recursive: true);
        }
    }

    private static int ReservePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static bool TryCreateDirectoryLinkOrJunction(string linkPath, string targetDir)
    {
        try
        {
            Directory.CreateSymbolicLink(linkPath, targetDir);
            return Directory.Exists(linkPath);
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            // Unprivileged Windows accounts without Developer Mode enabled can always create NTFS directory junctions (`mklink /J`),
            // which are FileAttributes.ReparsePoint links identically detected by PathConfinement.RequireNoLinks!
            var psi = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add("mklink");
            psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(linkPath);
            psi.ArgumentList.Add(targetDir);
            using var proc = Process.Start(psi)!;
            proc.WaitForExit(5000);
            return proc.ExitCode == 0 && Directory.Exists(linkPath);
        }
    }
}
