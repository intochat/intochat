using IntoChat.Rules;
using IntoChat.Contracts.Platform;
using IntoChat.Host.Boot;

namespace IntoChat.SystemLifecycle.Domain;

public sealed record PlatformInvariantRule(
    string Name,
    bool IsBroken,
    string BrokenMessage) : Rule(Name)
{
    public override bool Broken => IsBroken;
    public override string Message => BrokenMessage;
}

public static class PlatformLifecycleRules
{
    public static void Enforce(string operation, params ReadOnlySpan<Rule> rules)
    {
        if (IntoChat.Rules.Rules.Judge(operation, rules) is { } rejected)
        {
            throw new InvalidOperationException(string.Join(" ", rejected.Messages));
        }
    }

    public static Rule BootModePermitsAtomicUpdate(SovereignBootMode bootMode) =>
        new PlatformInvariantRule(
            "platform.boot-mode-permits-ab-update",
            bootMode is SovereignBootMode.Ephemeral or SovereignBootMode.Installer,
            $"Atomic A/B OS partition updates are disabled in '{bootMode}' mode (supported in Installed NVMe and Portable Pocket OS modes).");

    public static Rule NotUserStateVolume(PartitionDescriptor candidate) =>
        new PlatformInvariantRule(
            "platform.standby-not-state-volume",
            string.Equals(candidate.PartitionLabel, InactiveSlotBlockWriter.StatePartitionLabel, StringComparison.OrdinalIgnoreCase)
            || candidate.DevicePath.Contains("state", StringComparison.OrdinalIgnoreCase),
            "CRITICAL SAFETY GUARD: Refusing to open INTOCHAT-STATE user volume for OS image write!");

    public static Rule NotActiveBootedPartition(PartitionDescriptor candidate, OsSlot activeSlot)
    {
        var activeLabel = activeSlot == OsSlot.SlotA ? InactiveSlotBlockWriter.SlotALabel : InactiveSlotBlockWriter.SlotBLabel;
        return new PlatformInvariantRule(
            "platform.standby-not-active-slot",
            string.Equals(candidate.PartitionLabel, activeLabel, StringComparison.OrdinalIgnoreCase),
            $"CRITICAL SAFETY GUARD: Refusing to overwrite active booted partition '{activeLabel}'.");
    }

    public static Rule StandbyPartitionUnmounted(PartitionDescriptor candidate) =>
        new PlatformInvariantRule(
            "platform.standby-unmounted",
            candidate.IsMounted,
            $"CRITICAL SAFETY GUARD: Standby partition '{candidate.DevicePath}' is currently mounted.");

    public static Rule SecurityEpochMonotonic(long minimumAcceptedEpoch, long candidateEpoch) =>
        new PlatformInvariantRule(
            "platform.security-epoch-monotonic",
            candidateEpoch < minimumAcceptedEpoch,
            $"Anti-rollback violation: release SecurityEpoch {candidateEpoch} is older than device minimum epoch {minimumAcceptedEpoch}.");

    public static Rule ArchitectureMatchesHost(string expectedArchitecture, string manifestArchitecture) =>
        new PlatformInvariantRule(
            "platform.architecture-matches",
            !string.Equals(manifestArchitecture, expectedArchitecture, StringComparison.OrdinalIgnoreCase),
            $"Release manifest architecture '{manifestArchitecture}' does not match host '{expectedArchitecture}'.");

    public static Rule ValidDigestHex64(string value, string fieldName) =>
        new PlatformInvariantRule(
            $"platform.digest-{fieldName}",
            !Sha256Digest.IsValidHex64(value),
            $"Manifest field '{fieldName}' must be a 64-char SHA-256 hex digest.");

    public static Rule NotLiveBootUsbMedium(CandidateNvmeDisk disk) =>
        new PlatformInvariantRule(
            "installer.not-live-boot-usb",
            disk.IsBootSourceUsb,
            $"CRITICAL SAFETY REFUSAL: '{disk.DevicePath}' is the active live USB boot medium and cannot be formatted.");

    public static Rule SerialMatchesConfirmedTarget(string actualSerial, string confirmedSerial) =>
        new PlatformInvariantRule(
            "installer.serial-matches",
            !string.Equals(actualSerial, confirmedSerial, StringComparison.Ordinal),
            $"Target disk serial mismatch: expected '{actualSerial}', received '{confirmedSerial}'.");

    public static Rule DualBootHasSharedEspAndFreeSpace(
        OsInstallLayoutMode layoutMode,
        bool existingEspPresent,
        long unallocatedFreeBytes,
        long minimumRequiredBytes) =>
        new PlatformInvariantRule(
            "installer.dual-boot-coexistence",
            layoutMode == OsInstallLayoutMode.AlongsideExistingOs
            && (!existingEspPresent || unallocatedFreeBytes < minimumRequiredBytes),
            $"Dual-boot coexistence requires an existing EFI System Partition and at least {minimumRequiredBytes >> 30} GiB of unallocated GPT space so existing Windows/BitLocker volumes remain untouched.");

    public static Rule DualBootForbidsDestructiveCustomPk(
        OsInstallLayoutMode layoutMode,
        bool enrollCustomPlatformKey) =>
        new PlatformInvariantRule(
            "installer.dual-boot-preserves-pk",
            layoutMode == OsInstallLayoutMode.AlongsideExistingOs && enrollCustomPlatformKey,
            "SAFETY REFUSAL: Custom UEFI Platform Key (PK) replacement is forbidden in Dual-Boot mode because it blocks Windows Boot Manager and triggers BitLocker PCR 7 recovery.");
}
