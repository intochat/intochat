using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Apps.Installations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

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
    private const string LegacyExperiencesMigrationKey = "apps.experiences:legacy";
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<InstallationActivationProjection>.Instance;
    private CapabilityActivationProjection? _projection;

    static InstallationActivationProjection() => RuntimeProtocol.Register(InstallationJsonContext.Default);

    private CapabilityActivationProjection Projection => _projection ??= new(services, marketplace, loader, catalog, _logger);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (installations is null) { return; }
        using var brain = Enter();
        await MigrateLegacyExperiencesAsync(installations, cancellationToken).ConfigureAwait(true);
        foreach (var record in await installations.ListAsync(cancellationToken).ConfigureAwait(true))
        {
            if (!record.Enabled) { continue; }
            try { await Projection.ApplyAsync(Id.Brain.Value, record.Kind, SkillIdentityMigration.NormalizeRef(record.Id), true, cancellationToken).ConfigureAwait(true); }
            catch (Exception error) when (error is not OperationCanceledException) { WarnActivationFailed(_logger, error, record.Id.Key); }
        }
    }

    [On]
    public async Task On(InstallationChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        using var brain = Enter();
        var activate = changed.Installed && changed.Enabled;
        try { await Projection.ApplyAsync(Id.Brain.Value, changed.Kind, changed.Id, activate, CancellationToken.None).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await PublishFaultAsync(changed.Id, changed.Kind, activate ? "activate" : "deactivate", error).ConfigureAwait(true);
            WarnActivationFailed(_logger, error, changed.Id.Key);
        }
    }

    private async Task PublishFaultAsync(CapabilityRef id, CapabilityKind kind, string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try { await Publish(new InstallationFaulted(id, kind, operation, detail)).ConfigureAwait(true); }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        { WarnFaultPublishFailed(_logger, publishError, id.Key); }
    }

    private async Task MigrateLegacyExperiencesAsync(InstallationService service, CancellationToken ct)
    {
        var migratedSet = new HashSet<string>(await service.ListMigratedAsync(ct).ConfigureAwait(true), StringComparer.OrdinalIgnoreCase);
        if (migratedSet.Contains(LegacyExperiencesMigrationKey)) { return; }
        var state = await ReadLegacyExperienceStateAsync(ct).ConfigureAwait(true);
        if (state is null) { return; }
        var cas = services.GetService<ICapabilityCas>() ?? new BrainCasStoreAdapter(services.GetService<DigitalBrain.State.IBrainCasStore>());
        var newlyMigrated = new List<string> { LegacyExperiencesMigrationKey };
        foreach (var record in state.Installed ?? [])
        {
            if (string.IsNullOrWhiteSpace(record.ExperienceId)) { continue; }
            var canonicalId = SkillIdentityMigration.NormalizeId(record.ExperienceId);
            var migrationKey = $"experience:{canonicalId}";
            if (migratedSet.Contains(migrationKey)) { continue; }
            newlyMigrated.Add(migrationKey);
            await MigrateSingleLegacyRecordAsync(service, cas, record.ExperienceId, canonicalId, ct).ConfigureAwait(true);
        }
        await service.MarkMigratedAsync(newlyMigrated, ct).ConfigureAwait(true);
    }

    private async Task<ExperienceStoreState?> ReadLegacyExperienceStateAsync(CancellationToken ct)
    {
        var legacyId = new NeuronId(Id.Brain, "apps.experiences", IExperienceStore.DefaultKey);
        var legacy = await Context.ReadStoredStateAsync(legacyId, "state", ct).ConfigureAwait(true)
            ?? await Context.ReadStoredStateAsync(legacyId, "experience-store", ct).ConfigureAwait(true);
        if (legacy is null || legacy.Bytes.IsEmpty) { return null; }
        try { return System.Text.Json.JsonSerializer.Deserialize(legacy.Bytes.Span, WorkspacePascalJsonContext.Default.ExperienceStoreState); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private async Task MigrateSingleLegacyRecordAsync(
        InstallationService service, ICapabilityCas cas, string rawId, string canonicalId, CancellationToken ct)
    {
        var id = CapabilityRef.Parse(canonicalId);
        if (await service.ReadAsync(id, ct).ConfigureAwait(true) is not null) { return; }
        if (await marketplace.ReadSkill(canonicalId, ct).ConfigureAwait(true) is { } skill)
        {
            var hash = await cas.PutAsync(Id.Brain.Value, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(skill, MarketplaceContractsJson.Default.SkillBundle), ct).ConfigureAwait(true);
            var artifact = CapabilityArtifact.OfSkill(skill, hash, skill.Sha256);
            _ = await service.InstallAsync(Id.Brain.Value, new(id, CapabilityKind.Skill, Consent: artifact.Requirements.Digest()), artifact, ct).ConfigureAwait(true);
            return;
        }
        if (await marketplace.ReadExperience(rawId, ct).ConfigureAwait(true) is { } bundle)
        {
            var hash = await cas.PutAsync(Id.Brain.Value, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.ExperienceBundle), ct).ConfigureAwait(true);
            var artifact = CapabilityArtifact.OfExperience(bundle, hash, bundle.ComputeSha256());
            _ = await service.InstallAsync(Id.Brain.Value, new(id, CapabilityKind.Experience, Consent: artifact.Requirements.Digest()), artifact, ct).ConfigureAwait(true);
        }
    }

    private IDisposable? Enter() => services.GetService<EdgeAuthority>() is { } edge ? edge.Enter(edge.Kernel(Id.Brain)) : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Activation failed for '{Capability}'; the installation stays recorded and the fault is observable.")]
    private static partial void WarnActivationFailed(ILogger logger, Exception error, string capability);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing the installation fault for '{Capability}' failed.")]
    private static partial void WarnFaultPublishFailed(ILogger logger, Exception error, string capability);
}
