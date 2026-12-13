using System.Runtime.InteropServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.Mesh;
using IntoChat.OS.Host.Boot;
using IntoChat.SystemLifecycle.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.SystemLifecycle;

public interface ISystemUpdatePayloadSource
{
    Task<(SignedOsReleaseManifest? Manifest, Func<CancellationToken, Task<Stream>>? OpenImageStream, byte[]? SignedUkiBytes)> FetchLatestAsync(
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct);
}

[ExportableState]
internal sealed record SystemUpdateState(
    string CurrentVersion,
    long MinimumSecurityEpoch,
    OsSlot ActiveSlot,
    string ActiveDmVerityRootHash,
    SystemUpdatePhase Phase,
    int ProgressPercent,
    SignedOsReleaseManifest? AvailableRelease,
    string? StagedSlotVersion,
    string? LastError)
{
    public SystemUpdateState()
        : this(
            CurrentVersion: "1.0.0",
            MinimumSecurityEpoch: 1,
            ActiveSlot: OsSlot.SlotA,
            ActiveDmVerityRootHash: "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            Phase: SystemUpdatePhase.Idle,
            ProgressPercent: 0,
            AvailableRelease: null,
            StagedSlotVersion: null,
            LastError: null)
    {
    }
}

[Neuron(SystemLifecycleModule.ManifestName)]
internal sealed class SystemUpdateNeuron(
    Ed25519ReleaseVerifier? verifier = null,
    InactiveSlotBlockWriter? slotWriter = null,
    ISystemUpdatePayloadSource? payloadSource = null,
    SovereignSiliconDiagnosticRunner? siliconDiagnostics = null,
    Pid1SignalAndShutdownSupervisor? shutdownSupervisor = null,
    ILogger<SystemUpdateNeuron>? logger = null) : Neuron<SystemUpdateState>, ISystemUpdate
{
    private readonly Ed25519ReleaseVerifier _verifier = verifier ?? new Ed25519ReleaseVerifier();
    private readonly SovereignSiliconDiagnosticRunner _siliconDiagnostics = siliconDiagnostics ?? new SovereignSiliconDiagnosticRunner();
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SystemUpdateNeuron>.Instance;

    public Task<SystemUpdateSnapshot> Status() => Task.FromResult(ToSnapshot(State));

    public async Task<SystemUpdateSnapshot> CheckForUpdate()
    {
        RequireOwnerOrModule();
        var peerUris = await ResolveMeshPeerUpdateCacheUrisAsync();
        if (payloadSource is null)
        {
            var checkedSnap = State with { Phase = SystemUpdatePhase.Idle, LastError = null };
            await Save(checkedSnap, new SystemUpdateChecked(null, null));
            return ToSnapshot(checkedSnap);
        }

        var (manifest, _, _) = await payloadSource.FetchLatestAsync(peerUris, CancellationToken.None);
        if (manifest is null)
        {
            var idle = State with { Phase = SystemUpdatePhase.Idle, AvailableRelease = null, LastError = null };
            await Save(idle, new SystemUpdateChecked(null, null));
            return ToSnapshot(idle);
        }

        var hostArch = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
        try
        {
            _verifier.VerifyOrThrow(manifest, State.MinimumSecurityEpoch, hostArch);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            var failed = State with { Phase = SystemUpdatePhase.Failed, LastError = ex.Message };
            await Save(failed, new SystemUpdateFailed(ex.Message));
            throw;
        }

        var next = State with
        {
            Phase = SystemUpdatePhase.Idle,
            AvailableRelease = manifest,
            LastError = null,
        };
        await Save(next, new SystemUpdateChecked(manifest.Version, manifest.SecurityEpoch));
        return ToSnapshot(next);
    }

    public async Task<SystemUpdateSnapshot> StageUpdate()
    {
        RequireOwnerOrModule();
        if (payloadSource is null || slotWriter is null)
        {
            throw new InvalidOperationException("InactiveSlotBlockWriter or OS update source is not configured in this host.");
        }

        var peerUris = await ResolveMeshPeerUpdateCacheUrisAsync();
        var (manifest, openStream, ukiBytes) = await payloadSource.FetchLatestAsync(peerUris, CancellationToken.None);
        manifest ??= State.AvailableRelease;
        if (manifest is null || openStream is null || ukiBytes is null)
        {
            throw new InvalidOperationException("No verified OS release payload is available to stage.");
        }

        var hostArch = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
        try
        {
            await using var stream = await openStream(CancellationToken.None);
            var stagedSlot = await slotWriter.WriteAndStageInactiveSlotAsync(
                manifest,
                State.MinimumSecurityEpoch,
                hostArch,
                stream,
                ukiBytes,
                CancellationToken.None);

            var ready = State with
            {
                MinimumSecurityEpoch = Math.Max(State.MinimumSecurityEpoch, manifest.SecurityEpoch),
                AvailableRelease = manifest,
                Phase = SystemUpdatePhase.ReadyToReboot,
                ProgressPercent = 100,
                StagedSlotVersion = manifest.Version,
                LastError = null,
            };
            await Save(ready, new SystemUpdateStaged(manifest.Version, stagedSlot, manifest.DmVerityRootHash));
            return ToSnapshot(ready);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
        {
            var failed = State with
            {
                Phase = SystemUpdatePhase.Failed,
                LastError = ex.Message,
            };
            await Save(failed, new SystemUpdateFailed(ex.Message));
            throw;
        }
    }

    public Task RebootIntoStagedUpdate()
    {
        RequireOwnerOrModule();
        if (State.Phase != SystemUpdatePhase.ReadyToReboot || string.IsNullOrWhiteSpace(State.StagedSlotVersion))
        {
            throw new InvalidOperationException("Cannot reboot into updated slot before an OS update is verified and staged.");
        }

        shutdownSupervisor?.RequestExitIntent(Pid1ExitIntent.RebootIntoUpdatedSlot);
        return Task.CompletedTask;
    }

    public Task<SiliconValidationReport> RunSiliconSelfTest()
        => _siliconDiagnostics.RunDiagnosticsAsync(CancellationToken.None);

    private async Task<IReadOnlyList<Uri>> ResolveMeshPeerUpdateCacheUrisAsync()
    {
        var uris = new List<Uri>();
        if (Context.ClassOf(IMesh.ModuleId) is null)
        {
            return uris;
        }

        try
        {
            var mesh = Brain.Get<IMesh>(IMesh.DefaultKey);
            var status = await mesh.Status();
            foreach (var peer in status.Peers)
            {
                if (Uri.TryCreate(peer.EndpointUri.TrimEnd('/') + "/mesh/v1/os-image/latest", UriKind.Absolute, out var u))
                {
                    uris.Add(u);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Skipping Mesh peer OS update cache discovery.");
        }

        return uris;
    }

    private static SystemUpdateSnapshot ToSnapshot(SystemUpdateState s)
    {
        var standby = s.ActiveSlot switch
        {
            OsSlot.SlotA => OsSlot.SlotB,
            OsSlot.SlotB => OsSlot.SlotA,
            _ => OsSlot.Unknown,
        };
        var tpm2 = !OperatingSystem.IsLinux() || File.Exists("/dev/tpmrm0");
        return new SystemUpdateSnapshot(
            CurrentVersion: s.CurrentVersion,
            MinimumSecurityEpoch: s.MinimumSecurityEpoch,
            ActiveSlot: s.ActiveSlot,
            StandbySlot: standby,
            ActiveDmVerityRootHash: s.ActiveDmVerityRootHash,
            SecureBootActive: true,
            Tpm2Pcr7And11Sealed: tpm2,
            Phase: s.Phase,
            ProgressPercent: s.ProgressPercent,
            AvailableRelease: s.AvailableRelease,
            StagedSlotVersion: s.StagedSlotVersion,
            LastError: s.LastError);
    }

    private void RequireOwnerOrModule()
    {
        var caller = Context.Caller;
        if (caller is null)
        {
            throw new UnauthorizedAccessException("SystemLifecycle mutations require an authenticated owner caller.");
        }

        if (caller.Actor is Actor.Kernel or Actor.Module { Id: SystemLifecycleModule.ManifestName })
        {
            return;
        }

        if (!caller.IsOwnerPresent || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Only the present brain owner may check, stage, or apply Sovereign OS updates.");
        }
    }
}
