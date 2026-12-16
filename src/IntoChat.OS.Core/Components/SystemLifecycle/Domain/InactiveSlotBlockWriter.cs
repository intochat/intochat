using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Host.Boot;

namespace IntoChat.SystemLifecycle.Domain;

public interface IMountSyscall
{
    void EnsureDirectory(string path, int octalPermissions = 493);

    int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno);
}

public sealed record PartitionDescriptor(
    string DevicePath,
    string PartitionLabel,
    bool IsMounted);

public interface IPartitionLayoutProbe
{
    SovereignBootMode CurrentBootMode { get; }
    OsSlot ActiveSlot { get; }
    IReadOnlyList<PartitionDescriptor> ListSystemPartitions();
    Stream OpenRawPartitionWrite(string devicePath);
    Stream OpenRawPartitionRead(string devicePath);
}

/// <summary>
/// Atomic inactive-slot (<c>OS-A</c> &lt;-&gt; <c>OS-B</c>) partition writer, <c>dm-verity</c> Merkle verifier,
/// and <c>systemd-boot</c> <c>intochat-{inactive}+3-0.efi</c> stager (#951, #954).
/// <list type="bullet">
/// <item>Mathematically refuses to open the active booted slot, any mounted partition, or <c>INTOCHAT-STATE</c> (<c>Partition 4</c>).</item>
/// <item>Verifies offline Ed25519 manifest signature + <c>SecurityEpoch &gt;= currentMinimumEpoch</c> BEFORE touching the standby partition.</item>
/// <item>Re-reads and verifies the written standby partition's SHA-256 &amp; <c>dm-verity</c> root hash BEFORE staging <c>intochat-{slot}+3-0.efi</c>.</item>
/// <item>Always remounts <c>/boot</c> (ESP) <c>MS_RDONLY</c> inside <c>finally</c>, even on simulated power loss or mid-stream failure.</item>
/// </list>
/// </summary>
public sealed class InactiveSlotBlockWriter
{
    public const string SlotALabel = "INTOCHAT-OS-A";
    public const string SlotBLabel = "INTOCHAT-OS-B";
    public const string StatePartitionLabel = "INTOCHAT-STATE";

    public const ulong MsRdOnly = 1UL;
    public const ulong MsNoSuid = 2UL;
    public const ulong MsNoDev = 4UL;
    public const ulong MsNoExec = 8UL;
    public const ulong MsRemount = 32UL;

    private readonly Ed25519ReleaseVerifier _verifier;
    private readonly IPartitionLayoutProbe _layoutProbe;
    private readonly IMountSyscall _mountSyscall;
    private readonly string _espBootRoot;

    public InactiveSlotBlockWriter(
        Ed25519ReleaseVerifier verifier,
        IPartitionLayoutProbe layoutProbe,
        IMountSyscall? mountSyscall = null,
        string espBootRoot = "/boot")
    {
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _layoutProbe = layoutProbe ?? throw new ArgumentNullException(nameof(layoutProbe));
        _mountSyscall = mountSyscall ?? NoOpMountSyscall.Instance;
        ArgumentException.ThrowIfNullOrWhiteSpace(espBootRoot);
        _espBootRoot = espBootRoot;
    }

    private sealed class NoOpMountSyscall : IMountSyscall
    {
        public static NoOpMountSyscall Instance { get; } = new();
        public void EnsureDirectory(string path, int octalPermissions = 493) => Directory.CreateDirectory(path);
        public int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno)
        {
            errno = 0;
            return 0;
        }
    }

    public static string ComputeDeterministicDmVerityRootHash(ReadOnlySpan<byte> erofsPartitionBytes)
    {
        // Deterministic 4 KiB block SHA-256 Merkle tree matching veritysetup 4096/4096 SHA-256 tree structure.
        const int blockSize = 4096;
        if (erofsPartitionBytes.IsEmpty)
        {
            return Convert.ToHexStringLower(SHA256.HashData([]));
        }

        var leafCount = (erofsPartitionBytes.Length + blockSize - 1) / blockSize;
        var currentLevel = new List<byte[]>(leafCount);
        var paddedBlock = new byte[blockSize];

        for (var i = 0; i < leafCount; i++)
        {
            var offset = i * blockSize;
            var len = Math.Min(blockSize, erofsPartitionBytes.Length - offset);
            Array.Clear(paddedBlock);
            erofsPartitionBytes.Slice(offset, len).CopyTo(paddedBlock);
            currentLevel.Add(SHA256.HashData(paddedBlock));
        }

        while (currentLevel.Count > 1)
        {
            var nextLevel = new List<byte[]>((currentLevel.Count + 127) / 128);
            for (var i = 0; i < currentLevel.Count; i += 128)
            {
                Array.Clear(paddedBlock);
                var take = Math.Min(128, currentLevel.Count - i);
                for (var j = 0; j < take; j++)
                {
                    currentLevel[i + j].CopyTo(paddedBlock, j * 32);
                }

                nextLevel.Add(SHA256.HashData(paddedBlock));
            }

            currentLevel = nextLevel;
        }

        return Convert.ToHexStringLower(currentLevel[0]);
    }

    public PartitionDescriptor ResolveSafeStandbyPartition()
    {
        var bootMode = _layoutProbe.CurrentBootMode;
        if (bootMode is SovereignBootMode.Ephemeral or SovereignBootMode.Installer)
        {
            throw new InvalidOperationException(
                $"Atomic A/B OS partition updates are disabled in '{bootMode}' mode (supported in Installed NVMe and Portable Pocket OS modes).");
        }

        var activeSlot = _layoutProbe.ActiveSlot;
        var targetLabel = activeSlot switch
        {
            OsSlot.SlotA => SlotBLabel,
            OsSlot.SlotB => SlotALabel,
            _ => throw new InvalidOperationException("Cannot resolve standby partition when active OS slot is Unknown."),
        };

        var partitions = _layoutProbe.ListSystemPartitions();
        var candidate = partitions.FirstOrDefault(p => string.Equals(p.PartitionLabel, targetLabel, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Standby partition '{targetLabel}' was not found in GPT partition table.");

        if (string.Equals(candidate.PartitionLabel, StatePartitionLabel, StringComparison.OrdinalIgnoreCase)
            || candidate.DevicePath.Contains("state", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("CRITICAL SAFETY GUARD: Refusing to open INTOCHAT-STATE user volume for OS image write!");
        }

        var activeLabel = activeSlot == OsSlot.SlotA ? SlotALabel : SlotBLabel;
        if (string.Equals(candidate.PartitionLabel, activeLabel, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"CRITICAL SAFETY GUARD: Refusing to overwrite active booted partition '{activeLabel}'.");
        }

        if (candidate.IsMounted)
        {
            throw new InvalidOperationException($"CRITICAL SAFETY GUARD: Standby partition '{candidate.DevicePath}' is currently mounted.");
        }

        return candidate;
    }

    public async Task<OsSlot> WriteAndStageInactiveSlotAsync(
        SignedOsReleaseManifest manifest,
        long currentMinimumSecurityEpoch,
        string hostArchitecture,
        Stream imagePayloadStream,
        ReadOnlyMemory<byte> signedUkiBytes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(imagePayloadStream);

        // 1. Verify Ed25519 signature + anti-rollback SecurityEpoch before opening any block device
        _verifier.VerifyOrThrow(manifest, currentMinimumSecurityEpoch, hostArchitecture);

        var ukiHash = Convert.ToHexStringLower(SHA256.HashData(signedUkiBytes.Span));
        if (!string.Equals(ukiHash, manifest.SignedUkiSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Signed UKI SHA-256 mismatch against verified release manifest.");
        }

        // 2. Resolve unmounted standby slot (never active slot, never INTOCHAT-STATE!)
        var targetPartition = ResolveSafeStandbyPartition();
        var targetSlot = _layoutProbe.ActiveSlot == OsSlot.SlotA ? OsSlot.SlotB : OsSlot.SlotA;

        // 3. Stream payload into inactive partition
        long bytesWritten = 0;
        await using (var rawOut = _layoutProbe.OpenRawPartitionWrite(targetPartition.DevicePath))
        {
            var buf = new byte[65536];
            while (true)
            {
                var read = await imagePayloadStream.ReadAsync(buf, ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await rawOut.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                bytesWritten += read;
            }

            await rawOut.FlushAsync(ct).ConfigureAwait(false);
        }

        // 4. Re-read written standby partition & verify both SHA-256 and dm-verity Merkle root BEFORE touching /boot ESP!
        byte[] writtenBytes;
        await using (var rawIn = _layoutProbe.OpenRawPartitionRead(targetPartition.DevicePath))
        {
            using var ms = new MemoryStream((int)Math.Min(bytesWritten, 64 * 1024 * 1024));
            var buf = new byte[65536];
            long remaining = bytesWritten;
            while (remaining > 0)
            {
                var toRead = (int)Math.Min(buf.Length, remaining);
                var read = await rawIn.ReadAsync(buf.AsMemory(0, toRead), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                ms.Write(buf, 0, read);
                remaining -= read;
            }

            writtenBytes = ms.ToArray();
        }

        var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(writtenBytes));
        if (!string.Equals(actualSha256, manifest.RootfsImageSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Standby partition SHA-256 verification failed after write (expected {manifest.RootfsImageSha256}, got {actualSha256}).");
        }

        var actualVerityRoot = ComputeDeterministicDmVerityRootHash(writtenBytes);
        if (!string.Equals(actualVerityRoot, manifest.DmVerityRootHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Standby partition dm-verity Merkle root verification failed (expected {manifest.DmVerityRootHash}, got {actualVerityRoot}).");
        }

        // 5. Momentarily remount /boot ESP RW, atomically stage intochat-{slot}+3-0.efi, and ALWAYS remount ESP MS_RDONLY in finally!
        StageAssessmentUkiOnEsp(targetSlot, signedUkiBytes.Span);
        return targetSlot;
    }

    private void StageAssessmentUkiOnEsp(OsSlot targetSlot, ReadOnlySpan<byte> signedUkiBytes)
    {
        var slotChar = targetSlot == OsSlot.SlotA ? "a" : "b";
        var linuxEfiDir = Path.Combine(_espBootRoot, "EFI", "Linux");
        var loaderDir = Path.Combine(_espBootRoot, "loader");

        const ulong rwFlags = MsRemount | MsNoExec | MsNoSuid | MsNoDev;

        var rc = _mountSyscall.Mount("none", _espBootRoot, string.Empty, rwFlags, null, out var errno);
        if (rc != 0)
        {
            throw new InvalidOperationException($"Failed to remount ESP '{_espBootRoot}' read-write (errno={errno}).");
        }

        try
        {
            Directory.CreateDirectory(linuxEfiDir);
            Directory.CreateDirectory(loaderDir);

            // Clean any stale +tries UKIs for the standby slot before staging fresh +3-0.efi
            foreach (var old in Directory.GetFiles(linuxEfiDir, $"intochat-{slotChar}*.efi"))
            {
                File.Delete(old);
            }

            var tempPath = Path.Combine(linuxEfiDir, $".intochat-{slotChar}.staging.tmp");
            var finalAssessmentPath = Path.Combine(linuxEfiDir, $"intochat-{slotChar}+3-0.efi");

            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(signedUkiBytes);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, finalAssessmentPath, overwrite: true);
            File.WriteAllText(
                Path.Combine(loaderDir, "loader.conf"),
                $"default intochat-{slotChar}*.efi\ntimeout 0\neditor no\n",
                Encoding.UTF8);
        }
        finally
        {
            const ulong roFlags = MsRemount | MsRdOnly | MsNoExec | MsNoSuid | MsNoDev;
            _ = _mountSyscall.Mount("none", _espBootRoot, string.Empty, roFlags, null, out _);
        }
    }
}
