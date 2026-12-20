using System.Globalization;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SystemLifecycle.Screens;

internal static class OsInstallerView
{
    public static Node RenderShell(OsInstallerApp app, OsInstallerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var bodyItems = new List<Node?> { RenderStepper(app, state) };
        AddErrorCard(bodyItems, state);
        AddReadinessCard(bodyItems, state);
        AddCustodyCards(bodyItems, state);
        AddFlashCard(bodyItems, state);

        return AppShell(
            "os-installer-shell",
            sidebar: null,
            body: VStack(Space.Md, [.. bodyItems]),
            toolbar: RenderToolbar(state),
            inspector: null,
            automationName: "Install IntoChat OS");
    }

    private static Node RenderToolbar(OsInstallerState state)
    {
        var tpmPill = state.Readiness is { Tpm2Available: true }
            ? new TagPill("TPM 2.0 /dev/tpmrm0 Ready", "accent", "shield-check")
            : new TagPill("TPM 2.0 Optional", "neutral", "shield");
        var headerStatus = state.Phase switch
        {
            OsInstallPhase.Completed => StatusPill(StatusKind.Done, "Installed & Sealed"),
            OsInstallPhase.Failed => StatusPill(StatusKind.Error, "Install Failed"),
            OsInstallPhase.FlashingAndSealing => StatusPill(StatusKind.Working, "Flashing & Sealing"),
            _ => StatusPill(StatusKind.Working, state.StatusMessage),
        };
        var probeBtn = PrimaryButton("Re-probe Hardware", "refresh-cw")
            .Key("installer:probe").Small().Sends(new OsInstallerProbeHardware()).ToNode();
        return AdaptiveToolbar("Install IntoChat OS", subtitle: state.StatusMessage, actions: [headerStatus, tpmPill, probeBtn], maxVisibleActions: 3, automationName: "OS Installer toolbar");
    }

    private static Node RenderStepper(OsInstallerApp app, OsInstallerState state)
    {
        var step1 = state.SelectedDiskPath is not null || state.Phase > OsInstallPhase.HardwareAudit ? StepperStatus.Done : StepperStatus.Active;
        var step2 = state.Phase switch { OsInstallPhase.HardwareAudit => StepperStatus.Pending, OsInstallPhase.ConfirmAndCustody => StepperStatus.Active, _ => StepperStatus.Done };
        var step3 = state.Phase switch { OsInstallPhase.FlashingAndSealing => StepperStatus.Active, OsInstallPhase.Completed => StepperStatus.Done, OsInstallPhase.Failed => StepperStatus.Error, _ => StepperStatus.Pending };
        var active = state.Phase switch { OsInstallPhase.HardwareAudit => "hardware", OsInstallPhase.ConfirmAndCustody => "custody", _ => "flash" };
        return app.Controls().Stepper(
            "installer-wizard-stepper",
            [
                new("hardware", "1. Hardware & NVMe", step1, state.SelectedDiskSerial),
                new("custody", "2. Vault & Recovery Kit", step2, state.BootPinConfigured && state.RecoveryKitAcknowledgedAndScrubbed ? "Sealed" : null),
                new("flash", "3. Flash & TPM Seal", step3, state.Phase == OsInstallPhase.Completed ? "Complete" : $"{state.ProgressPercent}%"),
            ],
            title: "Sovereign OS Installation",
            activeStepId: active,
            automationName: "OS installation progress steps");
    }

    private static void AddErrorCard(List<Node?> bodyItems, OsInstallerState state)
    {
        if (string.IsNullOrWhiteSpace(state.ErrorMessage) && state.Phase != OsInstallPhase.Failed)
        {
            return;
        }

        bodyItems.Add(ErrorBoundaryCard(
            "Installer security check",
            state.ErrorMessage ?? "Bare-metal installation encountered an error.",
            detail: $"Phase: {state.Phase} · Target disk: {state.SelectedDiskPath ?? "(unselected)"}",
            retryLabel: "Re-probe Hardware",
            retryCommand: Sends(new OsInstallerProbeHardware())));
    }

    private static void AddReadinessCard(List<Node?> bodyItems, OsInstallerState state)
    {
        if (state.Readiness is not { } readiness)
        {
            return;
        }

        var ramGiB = readiness.TotalRamBytes / (1024 * 1024 * 1024);
        var metrics = Grid(3, Space.Sm)[
            MetricTile("installer-cpu", "installer", "Architecture", readiness.CpuArchitecture, statusLabel: "Verified", statusTone: "done"),
            MetricTile("installer-ram", "installer", "Memory", string.Create(CultureInfo.InvariantCulture, $"{ramGiB} GiB"), statusLabel: ramGiB >= 8 ? "Ready" : "Low", statusTone: ramGiB >= 8 ? "done" : "working"),
            MetricTile("installer-gpu", "installer", "Display / GPU", readiness.GpuDescription, statusLabel: readiness.Tpm2Available ? "TPM 2.0" : "Standard", statusTone: readiness.Tpm2Available ? "done" : "neutral")
        ];
        var disks = RenderDiskList(readiness);
        bodyItems.Add(Card("Step 1 · Hardware & Security Readiness", "Verify CPU, memory, TPM 2.0, and select a non-USB internal NVMe target.")
            .Style(OsMixStyles.Card())[VStack(Space.Sm, metrics, disks)]);
    }

    private static Node RenderDiskList(HardwareInstallReadiness readiness)
        => readiness.CandidateDisks.Length == 0
            ? Empty("No internal NVMe drives detected", "Boot the Sovereign OS Linux live image on target bare-metal hardware to select an internal NVMe disk.")
            : VStack(Space.Xs, readiness.CandidateDisks.Select(d => (Node?)HStack(
                Space.Sm,
                Text($"{d.Model} ({d.DevicePath} · Serial {d.Serial})"),
                FlexSpacer(),
                SoftButton("Select Target NVMe", "hard-drive").Key($"installer:select:{d.Serial}").Small().Sends(new OsInstallerSelectDisk(d.DevicePath)))).ToArray());

    private static void AddCustodyCards(List<Node?> bodyItems, OsInstallerState state)
    {
        if (state.SelectedDiskPath is null)
        {
            return;
        }

        bodyItems.Add(RenderLayoutModeCard(state));
        bodyItems.Add(VaultCustodyPrompt(
            "TPM 2.0 & Recovery Custody",
            $"Target {state.SelectedDiskPath} (Serial {state.SelectedDiskSerial}). Seal INTOCHAT-STATE (LUKS2 aes-xts-plain64) to PCR 7+11.",
            secretName: $"INTOCHAT-STATE · {state.SelectedDiskSerial}",
            isUnlocked: state.BootPinConfigured && state.RecoveryKitAcknowledgedAndScrubbed,
            sealCommand: state.TransientRecoveryPaperCode is not null ? Sends(new OsInstallerAcknowledgeRecoveryKit()) : Sends(new OsInstallerGenerateRecoveryKit()),
            sealLabel: state.TransientRecoveryPaperCode is not null ? "I Wrote It Down (Scrub Display)" : "Generate 24-Word Recovery Kit",
            claimPinUri: "os://window/secure",
            keyPrefix: "installer-custody"));

        bodyItems.Add(RenderRecoveryKitCard(state));
    }

    private static Node RenderLayoutModeCard(OsInstallerState state)
    {
        var isDual = state.LayoutMode == OsInstallLayoutMode.AlongsideExistingOs;
        var wholeBtn = (!isDual ? PrimaryButton("Whole-Disk Appliance (Wipe NVMe)", "hard-drive") : SoftButton("Whole-Disk Appliance (Wipe NVMe)", "hard-drive"))
            .Key("installer:layout:whole")
            .Small()
            .Sends(new OsInstallerSelectLayoutMode(OsInstallLayoutMode.WholeDiskAppliance))
            .ToNode();
        var dualBtn = (isDual ? PrimaryButton("Dual-Boot Alongside Windows / Linux", "layers") : SoftButton("Dual-Boot Alongside Windows / Linux", "layers"))
            .Key("installer:layout:dual")
            .Small()
            .Sends(new OsInstallerSelectLayoutMode(OsInstallLayoutMode.AlongsideExistingOs))
            .ToNode();
        var desc = isDual
            ? "Preserves existing EFI System Partition, Windows Boot Manager, and BitLocker UEFI PK; allocates OS-A/B + LUKS2 in free space."
            : "Formats a clean 4-partition Sovereign GPT layout (ESP, OS-A, OS-B, INTOCHAT-STATE LUKS2) across the entire target NVMe drive.";
        return Card("Installation Layout Mode", desc)
            .Style(OsMixStyles.Card())[OverflowSafeActionRow([wholeBtn, dualBtn], maxVisible: 2, automationName: "Installation layout mode")];
    }

    private static Node RenderRecoveryKitCard(OsInstallerState state)
    {
        Node?[] actions =
        [
            SoftButton("Generate 24-Word Recovery Kit", "key-round").Key("installer:gen-recovery").Small().Sends(new OsInstallerGenerateRecoveryKit()).ToNode(),
            state.TransientRecoveryPaperCode is not null
                ? PrimaryButton("I Wrote It Down (Scrub Display)", "check").Key("installer:ack-recovery").Small().Sends(new OsInstallerAcknowledgeRecoveryKit()).ToNode()
                : null,
        ];
        return Card("Step 2 · Split-Knowledge 24-Word Recovery Kit & TPM 2.0 Custody")
            .Style(OsMixStyles.Card())[
            VStack(
                Space.Sm,
                Text($"Target NVMe: {state.SelectedDiskPath} (Serial {state.SelectedDiskSerial})"),
                !string.IsNullOrWhiteSpace(state.TransientRecoveryPaperCode)
                    ? Banner("Write down your 24-word Emergency Recovery Kit (shown ONCE)", state.TransientRecoveryPaperCode!, tone: "warning")
                    : null,
                OverflowSafeActionRow([.. actions.OfType<Node>()], maxVisible: 2, automationName: "Recovery kit actions"))];
    }

    private static void AddFlashCard(List<Node?> bodyItems, OsInstallerState state)
    {
        if (state.Phase is not (OsInstallPhase.ConfirmAndCustody or OsInstallPhase.FlashingAndSealing or OsInstallPhase.Completed))
        {
            return;
        }

        var isDual = state.LayoutMode == OsInstallLayoutMode.AlongsideExistingOs;
        var flashLabel = isDual ? "Install Alongside Existing OS (Preserve ESP)" : "Erase & Install Sovereign IntoChat OS";
        var cardTitle = isDual ? "Step 3 · Free-Space Coexistence Flash & LUKS2 Seal" : "Step 3 · Atomic 4-Partition GPT Flash & LUKS2 Seal";
        var flashBtn = state.Phase != OsInstallPhase.Completed
            ? (isDual
                ? PrimaryButton(flashLabel, "layers").Key("installer:flash").Sends(new OsInstallerFlashAndSeal(state.SelectedDiskSerial ?? string.Empty)).ToNode()
                : DangerPrimaryButton(flashLabel, "hard-drive").Key("installer:flash").Sends(new OsInstallerFlashAndSeal(state.SelectedDiskSerial ?? string.Empty)).ToNode())
            : null;
        bodyItems.Add(Card(cardTitle)
            .Style(OsMixStyles.Card())[VStack(Space.Sm, RenderPhaseMotion(state), flashBtn)]);
    }

    private static Node RenderPhaseMotion(OsInstallerState state)
        => state.Phase switch
        {
            OsInstallPhase.Completed => HStack(Space.Md)[
                Lottie(MotionAssets.StatusSuccess, width: 48, height: 48, loop: false, fallbackIcon: Icons.Check, automationName: "Installation complete"),
                Text("Installation complete! Remove the boot USB stick and reboot into Sovereign IntoChat OS.")
            ],
            OsInstallPhase.FlashingAndSealing => HStack(Space.Md)[
                Lottie(MotionAssets.LoadingOrbit, width: 40, height: 40, fallbackIcon: Icons.LoaderCircle, automationName: "Flashing NVMe partitions"),
                VStack(Space.Xs)[Text(state.StatusMessage), new Progress("Writing 4-partition GPT + dm-verity + LUKS2", state.ProgressPercent / 100.0)]
            ],
            _ => Text($"Progress: {state.ProgressPercent}% · Ready for owner-confirmed flash & TPM 2.0 seal."),
        };
}
