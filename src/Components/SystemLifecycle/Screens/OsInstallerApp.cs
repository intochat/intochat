using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using IntoChat.SystemLifecycle.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.SystemLifecycle.Screens;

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
            new("select-layout-mode", "Switch between whole-disk appliance GPT or dual-boot coexistence."),
            new("set-custody-options", "Configure Boot PIN and UEFI Secure Boot enrollment options."),
            new("flash-and-seal", "Require human owner confirmation and flash 4-partition GPT + dm-verity + LUKS2."),
        ]);

    public new OsInstallerState State => base.State;
    public View Render() => PreviewView(State);
    protected override Node Render(OsInstallerState state) => OsInstallerView.RenderShell(this, state);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        if (State.Readiness is null)
        {
            await Show(State with { Readiness = _installer.ProbeCandidateDisksAndHardware() });
        }
    }

    [On]
    public Task Open(OsInstallerOpen _)
        => Store(State with { Readiness = _installer.ProbeCandidateDisksAndHardware(), ErrorMessage = null });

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
        var match = readiness.CandidateDisks.FirstOrDefault(d => string.Equals(d.DevicePath, request.DevicePath?.Trim(), StringComparison.Ordinal));
        if (match is null || match.IsBootSourceUsb)
        {
            return Store(State with { ErrorMessage = $"Target disk '{request.DevicePath}' is not an eligible internal NVMe target." });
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
        if (_volatileRecoveryKit is not null) { SovereignRecoveryKit.ZeroizeInPlace(_volatileRecoveryKit); }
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
        if (_volatileRecoveryKit is null) { return Store(State with { ErrorMessage = "Generate your 24-word Recovery Kit before acknowledging." }); }
        for (var i = 0; i < _volatileRecoveryKit.TwentyFourWords.Length; i++) { _volatileRecoveryKit.TwentyFourWords[i] = string.Empty; }
        return Store(State with
        {
            TransientRecoveryPaperCode = null,
            RecoveryKitAcknowledgedAndScrubbed = true,
            StatusMessage = "Recovery Kit acknowledged and scrubbed from UI state.",
            ErrorMessage = null,
        });
    }

    [On]
    public Task SelectLayoutMode(OsInstallerSelectLayoutMode request)
    {
        RequirePresentHumanOwner();
        ArgumentNullException.ThrowIfNull(request);
        var enrollPk = request.LayoutMode != OsInstallLayoutMode.AlongsideExistingOs && State.EnrollCustomSecureBootKeys;
        var msg = request.LayoutMode == OsInstallLayoutMode.AlongsideExistingOs
            ? "Selected Dual-Boot coexistence (existing ESP & Windows Secure Boot PK preserved)."
            : "Selected Whole-Disk Sovereign Appliance layout.";
        return Store(State with { LayoutMode = request.LayoutMode, EnrollCustomSecureBootKeys = enrollPk, StatusMessage = msg, ErrorMessage = null });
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
        var enrollPk = request.LayoutMode != OsInstallLayoutMode.AlongsideExistingOs && request.EnrollCustomSecureBootKeys;
        return Store(State with
        {
            BootPinConfigured = true,
            LayoutMode = request.LayoutMode,
            EnrollCustomSecureBootKeys = enrollPk,
            IncludeOptionRomUefiCa = request.IncludeOptionRomCa,
            StatusMessage = request.LayoutMode == OsInstallLayoutMode.AlongsideExistingOs
                ? "Boot PIN staged for Dual-Boot coexistence (existing ESP & Windows Secure Boot PK preserved)."
                : "Boot PIN and Secure Boot custody preferences staged.",
            ErrorMessage = null,
        });
    }

    [On]
    public async Task FlashAndSeal(OsInstallerFlashAndSeal request)
    {
        RequirePresentHumanOwner();
        ArgumentNullException.ThrowIfNull(request);
        var error = OsInstallerFlow.ResolvePreconditionError(State, request, _volatileBootPin, _volatileRecoveryKit);
        if (error is not null)
        {
            await Store(State with { ErrorMessage = error });
            return;
        }

        var planId = $"nvme-install-{Guid.NewGuid():N}";
        if (!await TryConfirmInstallAsync(planId)) { return; }
        await ExecuteFlashAndSealAsync(planId);
    }

    private async Task<bool> TryConfirmInstallAsync(string planId)
    {
        if (_confirmations is null) { return true; }
        var result = await _confirmations.Confirm(OsInstallerFlow.BuildWipeConfirmationPlan(planId, State.SelectedDiskSerial!, State.LayoutMode));
        if (result.Approved) { return true; }
        await Store(State with { Phase = OsInstallPhase.ConfirmAndCustody, ErrorMessage = $"Installation cancelled: human confirmation was not approved ({result.Reason})." });
        return false;
    }

    private async Task ExecuteFlashAndSealAsync(string planId)
    {
        await Store(State with { Phase = OsInstallPhase.FlashingAndSealing, ProgressPercent = 10, ErrorMessage = null, StatusMessage = $"Step 3 of 3 · Flashing {State.SelectedDiskPath} & sealing TPM 2.0 PCR 7+11…" });
        try
        {
            var spec = new InstallPlanSpec(State.SelectedDiskPath!, State.SelectedDiskSerial!, planId, _volatileBootPin!,
                State.EnrollCustomSecureBootKeys, State.IncludeOptionRomUefiCa, _volatileRecoveryKit!.KeyMaterial32, State.LayoutMode);
            await _installer.InstallToDiskAsync(spec, progress: null, CancellationToken.None);
            await Store(State with { Phase = OsInstallPhase.Completed, ProgressPercent = 100, ErrorMessage = null, StatusMessage = "IntoChat Sovereign OS installed and TPM 2.0 PCR 7+11 sealed. Remove live USB and reboot." });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or PlatformNotSupportedException or IOException)
        {
            await Store(State with { Phase = OsInstallPhase.Failed, ErrorMessage = ex.Message });
        }
        finally
        {
            ScrubVolatileSecrets();
        }
    }

    private void ScrubVolatileSecrets()
    {
        _volatileBootPin = null;
        if (_volatileRecoveryKit is not null)
        {
            SovereignRecoveryKit.ZeroizeInPlace(_volatileRecoveryKit);
            _volatileRecoveryKit = null;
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
}
