using IntoChat.OS.Contracts.Platform;
using IntoChat.OS.Host.Boot;

namespace IntoChat.SystemLifecycle.Domain;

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
    private readonly LoaderEntryOneShotPlanner _oneShotPlanner;
    private readonly IEfiVariableStore? _efiVariables;
    private readonly string _espBootRoot;

    public InactiveSlotBlockWriter(
        Ed25519ReleaseVerifier verifier,
        IPartitionLayoutProbe layoutProbe,
        IMountSyscall? mountSyscall = null,
        string espBootRoot = "/boot",
        LoaderEntryOneShotPlanner? oneShotPlanner = null,
        IEfiVariableStore? efiVariables = null)
    {
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _layoutProbe = layoutProbe ?? throw new ArgumentNullException(nameof(layoutProbe));
        _mountSyscall = mountSyscall ?? PosixOrFailClosedMountSyscall.Instance;
        _oneShotPlanner = oneShotPlanner ?? new LoaderEntryOneShotPlanner();
        _efiVariables = efiVariables;
        ArgumentException.ThrowIfNullOrWhiteSpace(espBootRoot);
        _espBootRoot = espBootRoot;
    }

    public static string ComputeDeterministicDmVerityRootHash(ReadOnlySpan<byte> erofsPartitionBytes)
        => DmVerityHashCalculator.ComputeRootHash(erofsPartitionBytes);

    public PartitionDescriptor ResolveSafeStandbyPartition()
    {
        PlatformLifecycleRules.Enforce(
            "ResolveSafeStandbyPartition",
            PlatformLifecycleRules.BootModePermitsAtomicUpdate(_layoutProbe.CurrentBootMode));

        var activeSlot = _layoutProbe.ActiveSlot;
        var targetLabel = activeSlot switch
        {
            OsSlot.SlotA => SlotBLabel,
            OsSlot.SlotB => SlotALabel,
            _ => throw new InvalidOperationException("Cannot resolve standby partition when active OS slot is Unknown."),
        };

        var candidate = _layoutProbe.ListSystemPartitions().FirstOrDefault(p => string.Equals(p.PartitionLabel, targetLabel, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Standby partition '{targetLabel}' was not found in GPT partition table.");

        PlatformLifecycleRules.Enforce(
            "ValidateStandbyPartition",
            PlatformLifecycleRules.NotUserStateVolume(candidate),
            PlatformLifecycleRules.NotActiveBootedPartition(candidate, activeSlot),
            PlatformLifecycleRules.StandbyPartitionUnmounted(candidate));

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

        var ukiHash = Sha256Digest.Compute(signedUkiBytes.Span).Hex64;
        if (!string.Equals(ukiHash, manifest.SignedUkiSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Signed UKI SHA-256 mismatch against verified release manifest.");
        }

        var targetPartition = ResolveSafeStandbyPartition();
        var trialPlan = _oneShotPlanner.PlanTrialBoot(_layoutProbe.ActiveSlot);
        var bytesWritten = await WritePayloadToPartitionAsync(targetPartition.DevicePath, imagePayloadStream, ct).ConfigureAwait(false);
        var writtenBytes = await ReadPartitionBackAsync(targetPartition.DevicePath, bytesWritten, ct).ConfigureAwait(false);
        VerifyWrittenPartition(manifest, writtenBytes);
        StageAssessmentUkiAndTrialOneShotOnEsp(trialPlan, signedUkiBytes.Span);
        return trialPlan.TargetSlot;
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
        var actualSha256 = Sha256Digest.Compute(writtenBytes).Hex64;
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

    private void StageAssessmentUkiAndTrialOneShotOnEsp(SlotSwitchPlan trialPlan, ReadOnlySpan<byte> signedUkiBytes)
    {
        var slotChar = trialPlan.TargetSlot == OsSlot.SlotA ? "a" : "b";
        const ulong rwFlags = MsRemount | MsNoExec | MsNoSuid | MsNoDev;
        var rc = _mountSyscall.Mount("none", _espBootRoot, string.Empty, rwFlags, null, out var errno);
        if (rc != 0)
        {
            throw new InvalidOperationException($"Failed to remount ESP '{_espBootRoot}' read-write (errno={errno}).");
        }

        try
        {
            StageAssessmentUkiFile(slotChar, signedUkiBytes);
            ApplyTrialBootPlanMetadata(trialPlan);
        }
        finally
        {
            const ulong roFlags = MsRemount | MsRdOnly | MsNoExec | MsNoSuid | MsNoDev;
            _ = _mountSyscall.Mount("none", _espBootRoot, string.Empty, roFlags, null, out _);
        }
    }

    private void StageAssessmentUkiFile(string slotChar, ReadOnlySpan<byte> signedUkiBytes)
    {
        var linuxEfiDir = Path.Combine(_espBootRoot, "EFI", "Linux");
        _mountSyscall.EnsureDirectory(linuxEfiDir);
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
    }

    private void ApplyTrialBootPlanMetadata(SlotSwitchPlan trialPlan)
    {
        if (trialPlan.LoaderConf.ShouldWrite && trialPlan.LoaderConf.Content is not null)
        {
            var loaderConfPath = Path.Combine(_espBootRoot, trialPlan.LoaderConf.RelativePath);
            _mountSyscall.EnsureDirectory(Path.GetDirectoryName(loaderConfPath)!);
            File.WriteAllText(loaderConfPath, trialPlan.LoaderConf.Content);
        }

        _efiVariables?.WriteVariable(
            Guid.Parse(trialPlan.EfiVariable.VendorGuid),
            trialPlan.EfiVariable.VariableName,
            trialPlan.EfiVariable.Utf16NullTerminatedValue,
            trialPlan.EfiVariable.ClearVariable);
    }
}
