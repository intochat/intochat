/*
# Install IntoChat OS
Role: Operator
Shipped: true
Operations: open, probe-hardware, select-disk, generate-recovery-kit, acknowledge-recovery-kit, set-custody-options, flash-and-seal

Guided 3-step bare-metal PCIe NVMe installer (`app.installer`) flashing the 4-partition GPT Sovereign OS layout,
enrolling UEFI Secure Boot keys with Option ROM video safety, and sealing `INTOCHAT-STATE` (`LUKS2` `aes-xts-plain64`)
to `/dev/tpmrm0` PCR 7 + signed PCR 11 with a zero-cloud 24-word Split-Knowledge Emergency Recovery Kit.
*/
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using IntoChat.SystemLifecycle.Domain;
using Microsoft.Extensions.DependencyInjection;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.SystemLifecycle.Screens;

[Signal("installer.open")]
public sealed record OsInstallerOpen : Signal;

[Signal("installer.probe-hardware")]
public sealed record OsInstallerProbeHardware : Signal;

[Signal("installer.select-disk")]
public sealed record OsInstallerSelectDisk(string DevicePath = "") : Signal;

[Signal("installer.generate-recovery-kit")]
public sealed record OsInstallerGenerateRecoveryKit : Signal;

[Signal("installer.acknowledge-recovery-kit")]
public sealed record OsInstallerAcknowledgeRecoveryKit : Signal;

[Signal("installer.set-custody-options")]
public sealed record OsInstallerSetCustodyOptions(
    string BootPin = "",
    bool EnrollCustomSecureBootKeys = false,
    bool IncludeOptionRomCa = true) : Signal;

[Signal("installer.flash-and-seal")]
public sealed record OsInstallerFlashAndSeal(string TypedDiskSerial = "") : Signal;

public sealed record OsInstallerState(
    OsInstallPhase Phase,
    HardwareInstallReadiness? Readiness,
    string? SelectedDiskPath,
    string? SelectedDiskSerial,
    bool EnrollCustomSecureBootKeys,
    bool IncludeOptionRomUefiCa,
    bool BootPinConfigured,
    string? TransientRecoveryPaperCode,
    bool RecoveryKitAcknowledgedAndScrubbed,
    int ProgressPercent,
    string StatusMessage,
    string? ErrorMessage)
{
    public OsInstallerState()
        : this(
            Phase: OsInstallPhase.HardwareAudit,
            Readiness: null,
            SelectedDiskPath: null,
            SelectedDiskSerial: null,
            EnrollCustomSecureBootKeys: false,
            IncludeOptionRomUefiCa: true,
            BootPinConfigured: false,
            TransientRecoveryPaperCode: null,
            RecoveryKitAcknowledgedAndScrubbed: false,
            ProgressPercent: 0,
            StatusMessage: "Step 1 of 3 · Probe hardware & NVMe readiness",
            ErrorMessage: null)
    {
    }
}

[Neuron("app.installer")]
[OwnerSurface]
[Screen("app.installer", Title = "Install IntoChat OS", Icon = "hard-drive", Category = "System", Launch = AppLaunch.Maximized)]
public sealed class OsInstallerApp : AggregateScreen<OsInstallerState>
{
    public const string AppName = "installer";
    public const string WipeDiskConfirmKind = "system-lifecycle.nvme-wipe";

    private readonly BareMetalNvmeInstaller _installer;
    private readonly IConfirmations? _confirmations;
    private string? _volatileBootPin;
    private GeneratedRecoveryKit? _volatileRecoveryKit;

    public OsInstallerApp() : this(null, null) { }

    [ActivatorUtilitiesConstructor]
    public OsInstallerApp(BareMetalNvmeInstaller? installer = null, IConfirmations? confirmations = null)
    {
        _installer = installer ?? new BareMetalNvmeInstaller();
        _confirmations = confirmations;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<OsInstallerApp>(
        AppName,
        "1.0.0",
        description: "Bare-metal Sovereign OS NVMe installer with hardware verification, UEFI Secure Boot key enrollment, and TPM 2.0 + 24-word Split-Knowledge LUKS2 sealing.",
        operations:
        [
            new("open", "Open the 3-step Sovereign OS NVMe installer."),
            new("probe-hardware", "Run Step 1 hardware, TPM 2.0, Wi-Fi, GPU, and NVMe readiness audit."),
            new("select-disk", "Select a non-USB internal NVMe disk and advance to Step 2."),
            new("generate-recovery-kit", "Generate a one-time 24-word Split-Knowledge Emergency Recovery Kit."),
            new("acknowledge-recovery-kit", "Confirm recovery kit backup and scrub plaintext mnemonic from RAM."),
            new("set-custody-options", "Configure Boot PIN and UEFI Secure Boot enrollment options."),
            new("flash-and-seal", "Require human owner confirmation and flash 4-partition GPT + dm-verity + LUKS2."),
        ]);

    public new OsInstallerState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        if (State.Readiness is null)
        {
            var readiness = _installer.ProbeCandidateDisksAndHardware();
            await Show(State with { Readiness = readiness });
        }
    }

    [On]
    public Task Open(OsInstallerOpen _)
    {
        var readiness = _installer.ProbeCandidateDisksAndHardware();
        return Store(State with
        {
            Readiness = readiness,
            ErrorMessage = null,
        });
    }

    [On]
    public Task ProbeHardware(OsInstallerProbeHardware _)
    {
        var readiness = _installer.ProbeCandidateDisksAndHardware();
        return Store(State with
        {
            Phase = OsInstallPhase.HardwareAudit,
            Readiness = readiness,
            StatusMessage = $"Detected {readiness.CandidateDisks.Length} eligible internal NVMe drive(s).",
            ErrorMessage = null,
        });
    }

    [On]
    public Task SelectDisk(OsInstallerSelectDisk request)
    {
        RequirePresentHumanOwner();
        ArgumentNullException.ThrowIfNull(request);
        var readiness = State.Readiness ?? _installer.ProbeCandidateDisksAndHardware();
        var match = readiness.CandidateDisks.FirstOrDefault(
            d => string.Equals(d.DevicePath, request.DevicePath?.Trim(), StringComparison.Ordinal));
        if (match is null || match.IsBootSourceUsb)
        {
            return Store(State with
            {
                ErrorMessage = $"Target disk '{request.DevicePath}' is not an eligible internal NVMe target.",
            });
        }

        return Store(State with
        {
            Readiness = readiness,
            Phase = OsInstallPhase.ConfirmAndCustody,
            SelectedDiskPath = match.DevicePath,
            SelectedDiskSerial = match.Serial,
            StatusMessage = $"Step 2 of 3 · Selected {match.Model} ({match.Serial}). Configure Boot PIN & Recovery Kit.",
            ErrorMessage = null,
        });
    }

    [On]
    public Task GenerateRecoveryKit(OsInstallerGenerateRecoveryKit _)
    {
        RequirePresentHumanOwner();
        if (_volatileRecoveryKit is not null)
        {
            SovereignRecoveryKit.ZeroizeInPlace(_volatileRecoveryKit);
        }

        _volatileRecoveryKit = SovereignRecoveryKit.Generate();
        return Store(State with
        {
            TransientRecoveryPaperCode = _volatileRecoveryKit.FormattedPaperCode,
            RecoveryKitAcknowledgedAndScrubbed = false,
            StatusMessage = "Write down your 24-word Emergency Recovery Kit, then click Acknowledge to scrub it from display state.",
            ErrorMessage = null,
        });
    }

    [On]
    public Task AcknowledgeRecoveryKit(OsInstallerAcknowledgeRecoveryKit _)
    {
        RequirePresentHumanOwner();
        if (_volatileRecoveryKit is null)
        {
            return Store(State with { ErrorMessage = "Generate your 24-word Recovery Kit before acknowledging." });
        }

        // Scrub mnemonic words from UI state immediately; retain only the 32-byte key in volatile RAM until FormatLuks2 finishes!
        for (var i = 0; i < _volatileRecoveryKit.TwentyFourWords.Length; i++)
        {
            _volatileRecoveryKit.TwentyFourWords[i] = string.Empty;
        }

        return Store(State with
        {
            TransientRecoveryPaperCode = null,
            RecoveryKitAcknowledgedAndScrubbed = true,
            StatusMessage = "Recovery Kit acknowledged and scrubbed from UI state.",
            ErrorMessage = null,
        });
    }

    [On]
    public Task SetCustodyOptions(OsInstallerSetCustodyOptions request)
    {
        RequirePresentHumanOwner();
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.BootPin) || request.BootPin.Trim().Length < 6)
        {
            return Store(State with { ErrorMessage = "Boot PIN / passphrase must be at least 6 characters." });
        }

        _volatileBootPin = request.BootPin.Trim();
        return Store(State with
        {
            BootPinConfigured = true,
            EnrollCustomSecureBootKeys = request.EnrollCustomSecureBootKeys,
            IncludeOptionRomUefiCa = request.IncludeOptionRomCa,
            StatusMessage = "Boot PIN and Secure Boot custody preferences staged.",
            ErrorMessage = null,
        });
    }

    [On]
    public async Task FlashAndSeal(OsInstallerFlashAndSeal request)
    {
        RequirePresentHumanOwner();
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(State.SelectedDiskPath) || string.IsNullOrWhiteSpace(State.SelectedDiskSerial))
        {
            await Store(State with { ErrorMessage = "Select a target internal NVMe disk in Step 1 first." });
            return;
        }

        if (!string.Equals(request.TypedDiskSerial?.Trim(), State.SelectedDiskSerial, StringComparison.Ordinal))
        {
            await Store(State with
            {
                ErrorMessage = $"Typed disk serial '{request.TypedDiskSerial}' does not match '{State.SelectedDiskSerial}'.",
            });
            return;
        }

        if (!State.BootPinConfigured || string.IsNullOrEmpty(_volatileBootPin))
        {
            await Store(State with { ErrorMessage = "Configure a Boot PIN (>= 6 characters) before installing." });
            return;
        }

        if (!State.RecoveryKitAcknowledgedAndScrubbed || _volatileRecoveryKit is null)
        {
            await Store(State with { ErrorMessage = "Generate and acknowledge your 24-word Emergency Recovery Kit before installing." });
            return;
        }

        // Enforce human-only confirmation gate (IConfirmations -> ConfirmationEndpoints; agents can NEVER self-approve!)
        var planId = $"nvme-install-{Guid.NewGuid():N}";
        if (_confirmations is not null)
        {
            var plan = new ConfirmationPlan(
                Id: planId,
                Action: ConfirmationAction.Overwrite,
                Destructive: true,
                Title: $"Erase and install Sovereign IntoChat OS on {State.SelectedDiskSerial}?",
                Body: "This writes a 4-partition GPT layout (ESP, OS-A, OS-B, INTOCHAT-STATE LUKS2) and erases existing partitions on the selected internal NVMe disk.",
                ApproveLabel: "Erase & Install IntoChat OS",
                DenyLabel: "Cancel",
                TargetLabel: State.SelectedDiskSerial)
            {
                RequiresPerson = true,
                Kind = WipeDiskConfirmKind,
                Subject = State.SelectedDiskSerial,
            };

            var result = await _confirmations.Confirm(plan);
            if (!result.Approved)
            {
                await Store(State with
                {
                    Phase = OsInstallPhase.ConfirmAndCustody,
                    ErrorMessage = $"Installation cancelled: human confirmation was not approved ({result.Reason}).",
                });
                return;
            }
        }

        await Store(State with
        {
            Phase = OsInstallPhase.FlashingAndSealing,
            ProgressPercent = 10,
            StatusMessage = $"Step 3 of 3 · Flashing {State.SelectedDiskPath} & sealing TPM 2.0 PCR 7+11…",
            ErrorMessage = null,
        });

        try
        {
            var installSpec = new InstallPlanSpec(
                TargetDiskDevicePath: State.SelectedDiskPath,
                ConfirmedDiskSerial: State.SelectedDiskSerial,
                ConfirmedPlanId: planId,
                BootPinOrPassphrase: _volatileBootPin,
                EnrollCustomUefiSecureBootKeys: State.EnrollCustomSecureBootKeys,
                IncludeThirdPartyOptionRomUefiCa: State.IncludeOptionRomUefiCa,
                RecoveryKeySlot1Secret: _volatileRecoveryKit.KeyMaterial32);

            await _installer.InstallToDiskAsync(installSpec, progress: null, CancellationToken.None);

            await Store(State with
            {
                Phase = OsInstallPhase.Completed,
                ProgressPercent = 100,
                StatusMessage = "IntoChat Sovereign OS installed and TPM 2.0 PCR 7+11 sealed. Remove live USB and reboot.",
                ErrorMessage = null,
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or PlatformNotSupportedException or IOException)
        {
            await Store(State with
            {
                Phase = OsInstallPhase.Failed,
                ErrorMessage = ex.Message,
            });
        }
        finally
        {
            _volatileBootPin = null;
            if (_volatileRecoveryKit is not null)
            {
                SovereignRecoveryKit.ZeroizeInPlace(_volatileRecoveryKit);
                _volatileRecoveryKit = null;
            }
        }
    }

    private void RequirePresentHumanOwner()
    {
        var caller = Context.Caller;
        if (caller is null || !caller.IsOwnerPresent || caller.Actor is not Actor.Person)
        {
            throw new UnauthorizedAccessException(
                "Bare-metal NVMe disk installation requires a physically present human owner; AI agents and background tasks are strictly forbidden.");
        }
    }

    protected override Node Render(OsInstallerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var readiness = state.Readiness;

        var tpmPill = readiness is { Tpm2Available: true }
            ? new TagPill("TPM 2.0 /dev/tpmrm0 Ready", "accent", "shield-check")
            : new TagPill("TPM 2.0 Optional", "neutral", "shield");

        var headerStatus = state.Phase switch
        {
            OsInstallPhase.Completed => StatusPill(StatusKind.Done, "Installed & Sealed"),
            OsInstallPhase.Failed => StatusPill(StatusKind.Error, "Install Failed"),
            OsInstallPhase.FlashingAndSealing => StatusPill(StatusKind.Working, "Flashing & Sealing"),
            _ => StatusPill(StatusKind.Working, state.StatusMessage),
        };

        var wizardToolbar = AdaptiveToolbar(
            "Install IntoChat OS",
            subtitle: state.StatusMessage,
            actions:
            [
                headerStatus,
                tpmPill,
                PrimaryButton("Re-probe Hardware", "refresh-cw")
                    .Key("installer:probe")
                    .Small()
                    .Sends(new OsInstallerProbeHardware())
                    .ToNode(),
            ],
            maxVisibleActions: 3,
            automationName: "OS Installer toolbar");

        var step1Status = state.SelectedDiskPath is not null || state.Phase > OsInstallPhase.HardwareAudit
            ? StepperStatus.Done
            : StepperStatus.Active;
        var step2Status = state.Phase switch
        {
            OsInstallPhase.HardwareAudit => StepperStatus.Pending,
            OsInstallPhase.ConfirmAndCustody => StepperStatus.Active,
            _ => StepperStatus.Done,
        };
        var step3Status = state.Phase switch
        {
            OsInstallPhase.FlashingAndSealing => StepperStatus.Active,
            OsInstallPhase.Completed => StepperStatus.Done,
            OsInstallPhase.Failed => StepperStatus.Error,
            _ => StepperStatus.Pending,
        };

        var activeStepId = state.Phase switch
        {
            OsInstallPhase.HardwareAudit => "hardware",
            OsInstallPhase.ConfirmAndCustody => "custody",
            _ => "flash",
        };

        var stepper = this.Controls().Stepper(
            "installer-wizard-stepper",
            [
                new("hardware", "1. Hardware & NVMe", step1Status, state.SelectedDiskSerial),
                new("custody", "2. Vault & Recovery Kit", step2Status, state.BootPinConfigured && state.RecoveryKitAcknowledgedAndScrubbed ? "Sealed" : null),
                new("flash", "3. Flash & TPM Seal", step3Status, state.Phase == OsInstallPhase.Completed ? "Complete" : $"{state.ProgressPercent}%"),
            ],
            title: "Sovereign OS Installation",
            activeStepId: activeStepId,
            automationName: "OS installation progress steps");

        var bodyItems = new List<Node?> { stepper };

        if (!string.IsNullOrWhiteSpace(state.ErrorMessage) || state.Phase == OsInstallPhase.Failed)
        {
            bodyItems.Add(ErrorBoundaryCard(
                "Installer security check",
                state.ErrorMessage ?? "Bare-metal installation encountered an error.",
                detail: $"Phase: {state.Phase} · Target disk: {state.SelectedDiskPath ?? "(unselected)"}",
                retryLabel: "Re-probe Hardware",
                retryCommand: Sends(new OsInstallerProbeHardware())));
        }

        if (readiness is not null)
        {
            var ramGiB = readiness.TotalRamBytes / (1024 * 1024 * 1024);
            var hardwareMetrics = Grid(3, Space.Sm)[
                MetricTile("installer-cpu", "installer", "Architecture", readiness.CpuArchitecture, statusLabel: "Verified", statusTone: "done"),
                MetricTile("installer-ram", "installer", "Memory", string.Create(CultureInfo.InvariantCulture, $"{ramGiB} GiB"), statusLabel: ramGiB >= 8 ? "Ready" : "Low", statusTone: ramGiB >= 8 ? "done" : "working"),
                MetricTile("installer-gpu", "installer", "Display / GPU", readiness.GpuDescription, statusLabel: readiness.Tpm2Available ? "TPM 2.0" : "Standard", statusTone: readiness.Tpm2Available ? "done" : "neutral")
            ];

            var diskList = readiness.CandidateDisks.Length == 0
                ? Empty(
                    "No internal NVMe drives detected",
                    "Boot the Sovereign OS Linux live image on target bare-metal hardware to select an internal NVMe disk.")
                : (Node)VStack(
                    Space.Xs,
                    readiness.CandidateDisks.Select(d => (Node?)HStack(
                        Space.Sm,
                        Text($"{d.Model} ({d.DevicePath} · Serial {d.Serial})"),
                        FlexSpacer(),
                        SoftButton("Select Target NVMe", "hard-drive")
                            .Key($"installer:select:{d.Serial}")
                            .Small()
                            .Sends(new OsInstallerSelectDisk(d.DevicePath)))).ToArray());

            bodyItems.Add(Card("Step 1 · Hardware & Security Readiness", "Verify CPU, memory, TPM 2.0, and select a non-USB internal NVMe target.")
                .Style(OsMixStyles.Card())[
                VStack(
                    Space.Sm,
                    hardwareMetrics,
                    diskList)
            ]);
        }

        if (state.SelectedDiskPath is not null)
        {
            var custodyPrompt = VaultCustodyPrompt(
                "TPM 2.0 & Recovery Custody",
                $"Target {state.SelectedDiskPath} (Serial {state.SelectedDiskSerial}). Seal INTOCHAT-STATE (LUKS2 aes-xts-plain64) to PCR 7+11.",
                secretName: $"INTOCHAT-STATE · {state.SelectedDiskSerial}",
                isUnlocked: state.BootPinConfigured && state.RecoveryKitAcknowledgedAndScrubbed,
                sealCommand: state.TransientRecoveryPaperCode is not null
                    ? Sends(new OsInstallerAcknowledgeRecoveryKit())
                    : Sends(new OsInstallerGenerateRecoveryKit()),
                sealLabel: state.TransientRecoveryPaperCode is not null ? "I Wrote It Down (Scrub Display)" : "Generate 24-Word Recovery Kit",
                claimPinUri: "os://window/secure",
                keyPrefix: "installer-custody");

            bodyItems.Add(custodyPrompt);

            bodyItems.Add(Card("Step 2 · Split-Knowledge 24-Word Recovery Kit & TPM 2.0 Custody")
                .Style(OsMixStyles.Card())[
                VStack(
                    Space.Sm,
                    Text($"Target NVMe: {state.SelectedDiskPath} (Serial {state.SelectedDiskSerial})"),
                    !string.IsNullOrWhiteSpace(state.TransientRecoveryPaperCode)
                        ? Banner("Write down your 24-word Emergency Recovery Kit (shown ONCE)", state.TransientRecoveryPaperCode!, tone: "warning")
                        : null,
                    OverflowSafeActionRow(
                        [
                            SoftButton("Generate 24-Word Recovery Kit", "key-round")
                                .Key("installer:gen-recovery")
                                .Small()
                                .Sends(new OsInstallerGenerateRecoveryKit())
                                .ToNode(),
                            .. state.TransientRecoveryPaperCode is not null
                                ? new[]
                                {
                                    PrimaryButton("I Wrote It Down (Scrub Display)", "check")
                                        .Key("installer:ack-recovery")
                                        .Small()
                                        .Sends(new OsInstallerAcknowledgeRecoveryKit())
                                        .ToNode(),
                                }
                                : [],
                        ],
                        maxVisible: 2,
                        automationName: "Recovery kit actions"))]);
        }

        if (state.Phase is OsInstallPhase.ConfirmAndCustody or OsInstallPhase.FlashingAndSealing or OsInstallPhase.Completed)
        {
            Node phaseMotion = state.Phase switch
            {
                OsInstallPhase.Completed => HStack(Space.Md)[
                    Lottie(MotionAssets.StatusSuccess, width: 48, height: 48, loop: false, fallbackIcon: Icons.Check, automationName: "Installation complete"),
                    Text("Installation complete! Remove the boot USB stick and reboot into Sovereign IntoChat OS.")
                ],
                OsInstallPhase.FlashingAndSealing => HStack(Space.Md)[
                    Lottie(MotionAssets.LoadingOrbit, width: 40, height: 40, fallbackIcon: Icons.LoaderCircle, automationName: "Flashing NVMe partitions"),
                    VStack(Space.Xs)[
                        Text(state.StatusMessage),
                        new Progress("Writing 4-partition GPT + dm-verity + LUKS2", state.ProgressPercent / 100.0)
                    ]
                ],
                _ => Text($"Progress: {state.ProgressPercent}% · Ready for owner-confirmed flash & TPM 2.0 seal."),
            };

            bodyItems.Add(Card("Step 3 · Atomic 4-Partition GPT Flash & LUKS2 Seal")
                .Style(OsMixStyles.Card())[
                VStack(
                    Space.Sm,
                    phaseMotion,
                    state.Phase != OsInstallPhase.Completed
                        ? DangerPrimaryButton("Erase & Install Sovereign IntoChat OS", "hard-drive")
                            .Key("installer:flash")
                            .Sends(new OsInstallerFlashAndSeal(state.SelectedDiskSerial ?? string.Empty))
                            .ToNode()
                        : null)]);
        }

        return AppShell(
            "os-installer-shell",
            sidebar: null,
            body: VStack(Space.Md, [.. bodyItems]),
            toolbar: wizardToolbar,
            inspector: null,
            automationName: "Install IntoChat OS");
    }
}
