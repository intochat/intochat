using DigitalBrain.Confirmation;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.SystemLifecycle.Screens;

internal static class OsInstallerFlow
{
    public static string? ResolvePreconditionError(
        OsInstallerState state,
        OsInstallerFlashAndSeal request,
        string? volatileBootPin,
        GeneratedRecoveryKit? volatileRecoveryKit)
    {
        if (string.IsNullOrWhiteSpace(state.SelectedDiskPath) || string.IsNullOrWhiteSpace(state.SelectedDiskSerial))
        {
            return "Select a target internal NVMe disk in Step 1 first.";
        }

        if (!string.Equals(request.TypedDiskSerial?.Trim(), state.SelectedDiskSerial, StringComparison.Ordinal))
        {
            return $"Typed disk serial '{request.TypedDiskSerial}' does not match '{state.SelectedDiskSerial}'.";
        }

        if (!state.BootPinConfigured || string.IsNullOrEmpty(volatileBootPin))
        {
            return "Configure a Boot PIN (>= 6 characters) before installing.";
        }

        return !state.RecoveryKitAcknowledgedAndScrubbed || volatileRecoveryKit is null
            ? "Generate and acknowledge your 24-word Emergency Recovery Kit before installing."
            : null;
    }

    public static ConfirmationPlan BuildWipeConfirmationPlan(
        string planId,
        string diskSerial,
        OsInstallLayoutMode layoutMode = OsInstallLayoutMode.WholeDiskAppliance)
        => layoutMode == OsInstallLayoutMode.AlongsideExistingOs
            ? CreateConfirmationPlan(planId, diskSerial, destructive: false,
                $"Install Sovereign IntoChat OS alongside existing OS on {diskSerial}?",
                "Allocates OS-A, OS-B, and INTOCHAT-STATE LUKS2 inside unallocated free space while preserving the existing EFI System Partition, Windows Boot Manager, and BitLocker keys.",
                "Install Alongside Existing OS")
            : CreateConfirmationPlan(planId, diskSerial, destructive: true,
                $"Erase and install Sovereign IntoChat OS on {diskSerial}?",
                "This writes a 4-partition GPT layout (ESP, OS-A, OS-B, INTOCHAT-STATE LUKS2) and erases existing partitions on the selected internal NVMe disk.",
                "Erase & Install IntoChat OS");

    private static ConfirmationPlan CreateConfirmationPlan(string planId, string diskSerial, bool destructive, string title, string summary, string confirmLabel)
        => new(planId, ConfirmationAction.Overwrite, destructive, title, summary, confirmLabel, "Cancel", diskSerial)
        {
            RequiresPerson = true,
            Kind = OsInstallerApp.WipeDiskConfirmKind,
            Subject = diskSerial,
        };
}
