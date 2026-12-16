using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Apps.Installations;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// The neuron-side projection of the installation ledger (<c>apps.activation</c>): applies every enabled installation on
/// activation (so a restarted silo or a migrated ledger converges to the runtime) and follows
/// <see cref="InstallationChanged"/>. The runtime effects live in <see cref="CapabilityActivationProjection"/>; this neuron
/// only routes them and publishes <see cref="InstallationFaulted"/> when a projection refuses.
/// </summary>
[Neuron("apps.activation")]
[OwnerSurface]
internal sealed partial class InstallationActivationProjection(
    IServiceProvider services,
    MarketplaceView marketplace,
    FeatureLoader loader,
    FeatureCatalog catalog,
    InstallationService? installations = null,
    ILogger<InstallationActivationProjection>? logger = null) : Neuron
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<InstallationActivationProjection>.Instance;
    private CapabilityActivationProjection? _projection;

    static InstallationActivationProjection()
    {
        RuntimeProtocol.Register(InstallationJsonContext.Default);
    }

    private CapabilityActivationProjection Projection
        => _projection ??= new CapabilityActivationProjection(services, marketplace, loader, catalog, _logger);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (installations is null)
        {
            return;
        }

        using var brain = Enter();
        await MigrateLegacyExperiencesAsync(installations, cancellationToken).ConfigureAwait(true);
        var installed = await installations.ListAsync(cancellationToken).ConfigureAwait(true);
        foreach (var record in installed)
        {
            if (!record.Enabled)
            {
                continue;
            }

            try
            {
                await Projection.ApplyAsync(Id.Brain.Value, record.Kind, SkillIdentityMigration.NormalizeRef(record.Id), active: true, cancellationToken).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Activation_failed(_logger, error, record.Id.Key);
            }
        }
    }

    [On]
    public async Task On(InstallationChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        using var brain = Enter();
        try
        {
            if (!changed.Installed)
            {
                await Projection.ApplyAsync(Id.Brain.Value, changed.Kind, changed.Id, active: false, CancellationToken.None).ConfigureAwait(true);
                return;
            }

            if (!changed.Enabled)
            {
                await Projection.ApplyAsync(Id.Brain.Value, changed.Kind, changed.Id, active: false, CancellationToken.None).ConfigureAwait(true);
                return;
            }

            await Projection.ApplyAsync(Id.Brain.Value, changed.Kind, changed.Id, active: true, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await PublishFaultAsync(changed.Id, changed.Kind, changed.Installed && changed.Enabled ? "activate" : "deactivate", error).ConfigureAwait(true);
            Warn_Activation_failed(_logger, error, changed.Id.Key);
        }
    }

    private async Task PublishFaultAsync(CapabilityRef id, CapabilityKind kind, string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try
        {
            await Publish(new InstallationFaulted(id, kind, operation, detail)).ConfigureAwait(true);
        }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn_Fault_publish_failed(_logger, publishError, id.Key);
        }
    }

    private const string LegacyExperiencesMigrationKey = "apps.experiences:legacy";

    // A legacy apps.experiences record that was never folded into the ledger is imported once (the old record is left as a
    // rollback copy). Once marked in InstallationState.Migrated, it is never re-installed after an explicit uninstall.
    private async Task MigrateLegacyExperiencesAsync(InstallationService service, CancellationToken ct)
    {
        var migratedSet = new HashSet<string>(await service.ListMigratedAsync(ct).ConfigureAwait(true), StringComparer.OrdinalIgnoreCase);
        if (migratedSet.Contains(LegacyExperiencesMigrationKey))
        {
            return;
        }

        var legacy = await Context.ReadStoredStateAsync(new NeuronId(Id.Brain, "apps.experiences", IExperienceStore.DefaultKey), "state", ct).ConfigureAwait(true)
            ?? await Context.ReadStoredStateAsync(new NeuronId(Id.Brain, "apps.experiences", IExperienceStore.DefaultKey), "experience-store", ct).ConfigureAwait(true);
        if (legacy is null || legacy.Bytes.IsEmpty)
        {
            return;
        }

        ExperienceStoreState? state;
        try
        {
            state = System.Text.Json.JsonSerializer.Deserialize(legacy.Bytes.Span, ExperienceStoreStateJsonContext.Default.ExperienceStoreState);
        }
        catch (System.Text.Json.JsonException)
        {
            return;
        }

        var newlyMigrated = new List<string>();
        foreach (var record in state?.Installed ?? [])
        {
            if (string.IsNullOrWhiteSpace(record.ExperienceId))
            {
                continue;
            }

            var canonicalId = SkillIdentityMigration.NormalizeId(record.ExperienceId);
            var migrationKey = $"experience:{canonicalId}";
            if (migratedSet.Contains(migrationKey))
            {
                continue;
            }

            newlyMigrated.Add(migrationKey);
            var id = CapabilityRef.Parse(canonicalId);
            if (await service.ReadAsync(id, ct).ConfigureAwait(true) is not null)
            {
                continue;
            }

            var cas = services.GetService<ICapabilityCas>()
                ?? new BrainCasStoreAdapter(services.GetService<DigitalBrain.State.IBrainCasStore>());

            var skillBundle = await marketplace.ReadSkill(canonicalId, ct).ConfigureAwait(true);
            if (skillBundle is not null)
            {
                var skillPayload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(skillBundle, MarketplaceContractsJson.Default.SkillBundle);
                var skillHash = await cas.PutAsync(Id.Brain.Value, skillPayload, ct).ConfigureAwait(true);
                var skillArtifact = CapabilityArtifact.OfSkill(skillBundle, skillHash, skillBundle.Sha256);
                _ = await service.InstallAsync(Id.Brain.Value, new InstallationRequest(id, CapabilityKind.Skill, Consent: skillArtifact.Requirements.Digest()), skillArtifact, ct).ConfigureAwait(true);
                continue;
            }

            var bundle = await marketplace.ReadExperience(record.ExperienceId, ct).ConfigureAwait(true);
            if (bundle is null)
            {
                continue;
            }

            var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.ExperienceBundle);
            var hash = await cas.PutAsync(Id.Brain.Value, payload, ct).ConfigureAwait(true);
            var artifact = CapabilityArtifact.OfExperience(bundle, hash, bundle.ComputeSha256());
            _ = await service.InstallAsync(Id.Brain.Value, new InstallationRequest(id, CapabilityKind.Experience, Consent: artifact.Requirements.Digest()), artifact, ct).ConfigureAwait(true);
        }

        newlyMigrated.Add(LegacyExperiencesMigrationKey);
        await service.MarkMigratedAsync(newlyMigrated, ct).ConfigureAwait(true);
    }

    private IDisposable? Enter()
    {
        var edge = services.GetService<EdgeAuthority>();
        return edge?.Enter(edge.Kernel(Id.Brain));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Activation failed for '{Capability}'; the installation stays recorded and the fault is observable.")]
    private static partial void Warn_Activation_failed(ILogger logger, Exception error, string capability);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing the installation fault for '{Capability}' failed.")]
    private static partial void Warn_Fault_publish_failed(ILogger logger, Exception error, string capability);
}
