using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.Mesh;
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
    ISystemUpdateApplier? applier = null,
    Ed25519ReleaseVerifier? verifier = null,
    InactiveSlotBlockWriter? slotWriter = null,
    ISystemUpdatePayloadSource? payloadSource = null,
    SovereignSiliconDiagnosticRunner? siliconDiagnostics = null,
    ILogger<SystemUpdateNeuron>? logger = null) : Neuron<SystemUpdateState>, ISystemUpdate
{
    private readonly ISystemUpdateApplier _applier = ResolveApplier(applier, verifier, slotWriter, payloadSource);
    private readonly SovereignSiliconDiagnosticRunner _siliconDiagnostics = siliconDiagnostics ?? new SovereignSiliconDiagnosticRunner();
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SystemUpdateNeuron>.Instance;

    public Task<SystemUpdateSnapshot> Status() => Task.FromResult(ToSnapshot(State));

    public async Task<SystemUpdateSnapshot> CheckForUpdate()
    {
        RequireOwnerOrModule();
        var peerUris = await ResolveMeshPeerUpdateCacheUrisAsync();

        SignedOsReleaseManifest? manifest;
        try
        {
            manifest = await _applier.CheckLatestAsync(
                State.CurrentVersion,
                State.MinimumSecurityEpoch,
                peerUris,
                CancellationToken.None);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException)
        {
            var failed = State with { Phase = SystemUpdatePhase.Failed, LastError = ex.Message };
            await Save(failed, new SystemUpdateFailed(ex.Message));
            throw;
        }

        if (manifest is null)
        {
            var idle = State with { Phase = SystemUpdatePhase.Idle, AvailableRelease = null, LastError = null };
            await Save(idle, new SystemUpdateChecked(null, null));
            return ToSnapshot(idle);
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
        var peerUris = await ResolveMeshPeerUpdateCacheUrisAsync();

        try
        {
            var manifest = State.AvailableRelease
                ?? await _applier.CheckLatestAsync(State.CurrentVersion, State.MinimumSecurityEpoch, peerUris, CancellationToken.None);
            if (manifest is null)
            {
                throw new InvalidOperationException("No verified OS release payload is available to stage.");
            }

            var (stagedSlot, verityOrPackageHash) = await _applier.StageAsync(
                manifest,
                State.MinimumSecurityEpoch,
                peerUris,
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
            await Save(ready, new SystemUpdateStaged(manifest.Version, stagedSlot, verityOrPackageHash));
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

    public async Task RebootIntoStagedUpdate()
    {
        RequireOwnerOrModule();
        if (State.Phase != SystemUpdatePhase.ReadyToReboot
            || string.IsNullOrWhiteSpace(State.StagedSlotVersion)
            || State.AvailableRelease is null)
        {
            throw new InvalidOperationException("Cannot reboot into updated slot before an OS update is verified and staged.");
        }

        await _applier.ApplyAndRestartAsync(State.AvailableRelease, CancellationToken.None);
    }

    public Task<SiliconValidationReport> RunSiliconSelfTest()
        => _siliconDiagnostics.RunDiagnosticsAsync(CancellationToken.None);

    private static ISystemUpdateApplier ResolveApplier(
        ISystemUpdateApplier? applier,
        Ed25519ReleaseVerifier? verifier,
        InactiveSlotBlockWriter? slotWriter,
        ISystemUpdatePayloadSource? payloadSource)
    {
        if (slotWriter is not null || payloadSource is not null)
        {
            return applier is BareMetalAbSlotUpdateApplier
                ? applier
                : new BareMetalAbSlotUpdateApplier(verifier, payloadSource, slotWriter);
        }

        return applier ?? new BareMetalAbSlotUpdateApplier(verifier);
    }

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
        return new SystemUpdateSnapshot(
            CurrentVersion: s.CurrentVersion,
            MinimumSecurityEpoch: s.MinimumSecurityEpoch,
            ActiveSlot: s.ActiveSlot,
            StandbySlot: standby,
            ActiveDmVerityRootHash: s.ActiveDmVerityRootHash,
            SecureBootActive: true,
            Tpm2Pcr7And11Sealed: true,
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
