using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Host.Boot;

namespace IntoChat.SystemLifecycle.Domain;

public interface IMountSyscall
{
    void EnsureDirectory(string path, int octalPermissions = 493);
    int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno);
}

public sealed record PartitionDescriptor(string DevicePath, string PartitionLabel, bool IsMounted);

public interface IPartitionLayoutProbe
{
    SovereignBootMode CurrentBootMode { get; }
    OsSlot ActiveSlot { get; }
    IReadOnlyList<PartitionDescriptor> ListSystemPartitions();
    Stream OpenRawPartitionWrite(string devicePath);
    Stream OpenRawPartitionRead(string devicePath);
}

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
        public void EnsureDirectory(string path, int octalPermissions = 493) => _ = Directory.CreateDirectory(path);
        public int Mount(string source, string target, string filesystemType, ulong mountFlags, string? data, out int errno)
        {
            errno = 0;
            return 0;
        }
    }

    public static string ComputeDeterministicDmVerityRootHash(ReadOnlySpan<byte> erofsPartitionBytes)
        => DmVerityMerkleTree.ComputeRootHash(erofsPartitionBytes);

    public PartitionDescriptor ResolveSafeStandbyPartition()
    {
        ValidateBootModeForUpdate(_layoutProbe.CurrentBootMode);
        var activeSlot = _layoutProbe.ActiveSlot;
        var targetLabel = activeSlot switch
        {
            OsSlot.SlotA => SlotBLabel,
            OsSlot.SlotB => SlotALabel,
            _ => throw new InvalidOperationException("Cannot resolve standby partition when active OS slot is Unknown."),
        };

        var candidate = _layoutProbe.ListSystemPartitions().FirstOrDefault(p => string.Equals(p.PartitionLabel, targetLabel, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Standby partition '{targetLabel}' was not found in GPT partition table.");

        ValidateStandbyCandidate(candidate, activeSlot);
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
        _verifier.VerifyOrThrow(manifest, currentMinimumSecurityEpoch, hostArchitecture);

        var ukiHash = Convert.ToHexStringLower(SHA256.HashData(signedUkiBytes.Span));
        if (!string.Equals(ukiHash, manifest.SignedUkiSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Signed UKI SHA-256 mismatch against verified release manifest.");
        }

        var targetPartition = ResolveSafeStandbyPartition();
        var targetSlot = _layoutProbe.ActiveSlot == OsSlot.SlotA ? OsSlot.SlotB : OsSlot.SlotA;
        var bytesWritten = await WritePayloadToPartitionAsync(targetPartition.DevicePath, imagePayloadStream, ct).ConfigureAwait(false);
        var writtenBytes = await ReadPartitionBackAsync(targetPartition.DevicePath, bytesWritten, ct).ConfigureAwait(false);
        VerifyWrittenPartition(manifest, writtenBytes);
        StageAssessmentUkiOnEsp(targetSlot, signedUkiBytes.Span);
        return targetSlot;
    }

    private async Task<long> WritePayloadToPartitionAsync(string devicePath, Stream imagePayloadStream, CancellationToken ct)
    {
        long bytesWritten = 0;
        await using var rawOut = _layoutProbe.OpenRawPartitionWrite(devicePath);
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
        return bytesWritten;
    }

    private async Task<byte[]> ReadPartitionBackAsync(string devicePath, long bytesWritten, CancellationToken ct)
    {
        await using var rawIn = _layoutProbe.OpenRawPartitionRead(devicePath);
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

        return ms.ToArray();
    }

    private static void VerifyWrittenPartition(SignedOsReleaseManifest manifest, byte[] writtenBytes)
    {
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
    }

    private void StageAssessmentUkiOnEsp(OsSlot targetSlot, ReadOnlySpan<byte> signedUkiBytes)
    {
        var slotChar = targetSlot == OsSlot.SlotA ? "a" : "b";
        const ulong rwFlags = MsRemount | MsNoExec | MsNoSuid | MsNoDev;
        var rc = _mountSyscall.Mount("none", _espBootRoot, string.Empty, rwFlags, null, out var errno);
        if (rc != 0)
        {
            throw new InvalidOperationException($"Failed to remount ESP '{_espBootRoot}' read-write (errno={errno}).");
        }

        try
        {
            WriteBootLoaderEntries(slotChar, signedUkiBytes);
        }
        finally
        {
            const ulong roFlags = MsRemount | MsRdOnly | MsNoExec | MsNoSuid | MsNoDev;
            _ = _mountSyscall.Mount("none", _espBootRoot, string.Empty, roFlags, null, out _);
        }
    }

    private void WriteBootLoaderEntries(string slotChar, ReadOnlySpan<byte> signedUkiBytes)
    {
        var linuxEfiDir = Path.Combine(_espBootRoot, "EFI", "Linux");
        var loaderDir = Path.Combine(_espBootRoot, "loader");
        _ = Directory.CreateDirectory(linuxEfiDir);
        _ = Directory.CreateDirectory(loaderDir);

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
        File.WriteAllText(Path.Combine(loaderDir, "loader.conf"), $"default intochat-{slotChar}*.efi\ntimeout 0\neditor no\n", Encoding.UTF8);
    }

    private static void ValidateBootModeForUpdate(SovereignBootMode bootMode)
    {
        if (bootMode is SovereignBootMode.Ephemeral or SovereignBootMode.Installer)
        {
            throw new InvalidOperationException(
                $"Atomic A/B OS partition updates are disabled in '{bootMode}' mode (supported in Installed NVMe and Portable Pocket OS modes).");
        }
    }

    private static void ValidateStandbyCandidate(PartitionDescriptor candidate, OsSlot activeSlot)
    {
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
    }
}
