using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Custody.Ephemeral;

namespace IntoChat.Mesh.Domain;

public sealed record EphemeralHydrationReceipt(
    BrainId BrainId,
    long Sequence,
    string SealedSnapshotPath,
    int SealedByteCount);

/// <summary>
/// Mode A (<c>intochat.mode=ephemeral</c>) Amnesic Live USB mesh RAM hydrator:
/// pulls owner-signed zero-knowledge <see cref="EncryptedBrainManifest"/> shards over <c>:7443</c> mTLS
/// via <see cref="MeshBrainReplicator"/>, verifies that the destination directory is backed strictly by
/// volatile <c>tmpfs</c>/<c>ramfs</c> (zero physical disk block device backing) and zero physical swap,
/// re-wraps the restored snapshot under <see cref="EphemeralRamMasterKeyCustody"/>, and writes it atomically into RAM.
/// </summary>
public sealed class EphemeralMeshRamHydrator(
    MeshBrainReplicator replicator,
    EphemeralRamMasterKeyCustody ramCustody)
{
    public const string HydrationContext = "ephemeral-mesh-ram-hydration.v1";

    private readonly MeshBrainReplicator _replicator = replicator ?? throw new ArgumentNullException(nameof(replicator));
    private readonly EphemeralRamMasterKeyCustody _ramCustody = ramCustody ?? throw new ArgumentNullException(nameof(ramCustody));

    public async Task<EphemeralHydrationReceipt> HydrateIntoVerifiedTmpfsAsync(
        BrainId brainId,
        string targetTmpfsDirectory,
        ReadOnlyMemory<byte> ownerMasterKey,
        ReadOnlyMemory<byte> expectedOwnerSigningSpki,
        Uri peerEndpointUri,
        PeerCapabilityGrant grant,
        string? procMountsOverride = null,
        string? procSwapsOverride = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetTmpfsDirectory);
        ArgumentNullException.ThrowIfNull(peerEndpointUri);
        ArgumentNullException.ThrowIfNull(grant);

        // 1. Refuse execution BEFORE writing or pulling a single byte if target mount is backed by any physical disk or if physical swap is active!
        var mountsText = procMountsOverride ?? (OperatingSystem.IsLinux() && File.Exists("/proc/mounts")
            ? await File.ReadAllTextAsync("/proc/mounts", ct).ConfigureAwait(false)
            : throw new InvalidOperationException("EphemeralMeshRamHydrator requires /proc/mounts verification."));
        var swapsText = procSwapsOverride ?? (OperatingSystem.IsLinux() && File.Exists("/proc/swaps")
            ? await File.ReadAllTextAsync("/proc/swaps", ct).ConfigureAwait(false)
            : string.Empty);

        StorageEncryptionVerifier.AssertZeroPhysicalDiskSwap(swapsText);
        StorageEncryptionVerifier.AssertVolatileTmpfsMount(targetTmpfsDirectory, mountsText);

        var fullRoot = PathConfinement.Normalize(targetTmpfsDirectory);
        Directory.CreateDirectory(fullRoot);
        PathConfinement.RequireNoLinks(fullRoot);

        // 2. Restore verified zero-knowledge shards over :7443 mTLS in RAM
        var (sequence, plaintextSnapshot) = await _replicator.RestoreAsync(
            brainId,
            ownerMasterKey,
            expectedOwnerSigningSpki,
            peerEndpointUri,
            grant,
            ct).ConfigureAwait(false);

        byte[] sealedInRam;
        try
        {
            sealedInRam = _ramCustody.Wrap(brainId.Value, HydrationContext, plaintextSnapshot);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextSnapshot);
        }

        // 3. Write sealed RAM snapshot into confined tmpfs path
        var targetFile = PathConfinement.Resolve([fullRoot], Path.Combine(fullRoot, $"{brainId.Value}.snapshot.ram"));
        var tempFile = $"{targetFile}.{Guid.NewGuid():N}.tmp";
        var committed = false;
        try
        {
            await File.WriteAllBytesAsync(tempFile, sealedInRam, ct).ConfigureAwait(false);
            File.Move(tempFile, targetFile, overwrite: true);
            committed = true;
        }
        finally
        {
            if (!committed && File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }

        return new EphemeralHydrationReceipt(brainId, sequence, targetFile, sealedInRam.Length);
    }

    public byte[] OpenHydratedSnapshot(BrainId brainId, string sealedSnapshotPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sealedSnapshotPath);
        var bytes = File.ReadAllBytes(sealedSnapshotPath);
        return _ramCustody.Unwrap(brainId.Value, HydrationContext, bytes);
    }
}
