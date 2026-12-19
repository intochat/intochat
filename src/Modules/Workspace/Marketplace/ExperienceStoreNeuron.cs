using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

[Neuron("apps.experiences")]
[OwnerSurface]
[Publishes(typeof(ExperiencesChanged))]
internal sealed class ExperienceStoreNeuron(
    IServiceProvider? services = null,
    MarketplaceView? marketplace = null,
    IInstallationStore? ledger = null,
    ICapabilityCas? cas = null) : Neuron<ExperienceStoreState>, IExperienceStore
{
    static ExperienceStoreNeuron()
    {
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
        RuntimeProtocol.Register(InstallationJsonContext.Default);
    }

    private IInstallationStore? ResolvedLedger => ledger ?? (Context.ClassOf("apps.installations") is not null ? Brain.Get<IInstallationStore>(new NeuronId(Id.Brain, "apps.installations", "main")) : null);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        var normalized = ExperienceStoreStateHelpers.NormalizeLegacyRecords(State.Installed, out var changed);
        if (changed) { await Store(State with { Installed = normalized }).ConfigureAwait(true); }
    }

    [On]
    public async Task On(InstallationChanged changed)
    {
        if (changed is null || changed.Installed) { return; }
        var canonical = SkillIdentityMigration.NormalizeId(changed.Id.Key);
        var current = ExperienceStoreStateHelpers.NormalizeLegacyRecords(State.Installed, out _);
        var remaining = current.Where(r => !string.Equals(SkillIdentityMigration.NormalizeId(r.ExperienceId), canonical, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (remaining.Length != (State.Installed ?? []).Length)
        {
            var merged = await ExperienceStoreStateHelpers.MergeLedgerRecordsAsync(ResolvedLedger, remaining, CancellationToken.None).ConfigureAwait(true);
            await Save(State with { Installed = remaining }, new ExperiencesChanged(merged.Count)).ConfigureAwait(true);
        }
    }

    public async Task<InstalledExperienceRecord[]> ListInstalled()
    {
        RequireSameBrain();
        var installed = await ExperienceStoreStateHelpers.MergeLedgerRecordsAsync(ResolvedLedger,
            ExperienceStoreStateHelpers.NormalizeLegacyRecords(State.Installed, out _), CancellationToken.None).ConfigureAwait(true);
        return [.. installed.Values.OrderBy(static r => r.Title, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<InstalledExperienceRecord?> ReadInstalled(string experienceId)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(experienceId)) { return null; }
        var installed = await ExperienceStoreStateHelpers.MergeLedgerRecordsAsync(ResolvedLedger,
            ExperienceStoreStateHelpers.NormalizeLegacyRecords(State.Installed, out _), CancellationToken.None).ConfigureAwait(true);
        return installed.GetValueOrDefault(SkillIdentityMigration.NormalizeId(experienceId)) ?? installed.GetValueOrDefault(experienceId.Trim());
    }

    public async Task<ExperienceInstallOutcome> InstallExperience(string experienceId, string approvedSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        RequirePersonCaller();
        var normalizedId = SkillIdentityMigration.NormalizeId(experienceId);
        var bundle = marketplace is not null ? await marketplace.ReadExperience(normalizedId, CancellationToken.None).ConfigureAwait(true) : null;
        return bundle is null ? ExperienceInstallOutcome.Refused(normalizedId, $"Experience '{normalizedId}' is not in the Marketplace.")
            : await InstallBundleCoreAsync(bundle, approvedSha256).ConfigureAwait(true);
    }

    public async Task<ExperienceInstallOutcome> InstallBundle(ExperienceBundle bundle, string approvedSha256)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        RequirePersonCaller();
        return await InstallBundleCoreAsync(bundle, approvedSha256).ConfigureAwait(true);
    }

    public async Task<bool> UninstallExperience(string experienceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        RequirePersonCaller();
        var normalized = SkillIdentityMigration.NormalizeId(experienceId);
        var existing = await ReadInstalled(normalized).ConfigureAwait(true);
        var activeLedger = ResolvedLedger;
        var uninstalled = existing is not null && activeLedger is not null
            && (await activeLedger.Remove(CapabilityRef.Parse(normalized), CancellationToken.None).ConfigureAwait(true)
                || await activeLedger.Remove(CapabilityRef.Parse(experienceId.Trim()), CancellationToken.None).ConfigureAwait(true));
        await DeactivateIfUninstalledAsync(uninstalled, normalized, existing).ConfigureAwait(true);
        if (existing is null && !uninstalled) { return false; }
        await SaveAfterUninstallAsync(normalized, uninstalled).ConfigureAwait(true);
        return true;
    }

    private async Task DeactivateIfUninstalledAsync(bool uninstalled, string normalized, InstalledExperienceRecord? existing)
    {
        if (!uninstalled || Projection() is not { } projection) { return; }
        var host = Context.ClassOf("behavior.host") is not null ? Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey) : null;
        var res = Context.ClassOf("ai.resonance") is not null ? Brain.Get<IResonanceField>(IResonanceField.DefaultKey) : null;
        _ = await projection.DeactivateExperienceAsync(Id.Brain.Value, normalized, existing, host, res, CancellationToken.None).ConfigureAwait(true);
    }

    private async Task SaveAfterUninstallAsync(string normalized, bool uninstalled)
    {
        var current = ExperienceStoreStateHelpers.NormalizeLegacyRecords(State.Installed, out _);
        var remaining = current.Where(r => !string.Equals(SkillIdentityMigration.NormalizeId(r.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase)).ToArray();
        var count = (await ExperienceStoreStateHelpers.MergeLedgerRecordsAsync(ResolvedLedger, remaining, CancellationToken.None).ConfigureAwait(true)).Count;
        if (remaining.Length != (State.Installed ?? []).Length) { await Save(State with { Installed = remaining }, new ExperiencesChanged(count)).ConfigureAwait(true); }
        else if (uninstalled) { await Publish(new ExperiencesChanged(count)).ConfigureAwait(true); }
    }

    private async Task<ExperienceInstallOutcome> InstallBundleCoreAsync(ExperienceBundle bundle, string approvedSha256)
    {
        var sha = bundle.ComputeSha256();
        if (!string.Equals(bundle.Sha256, sha, StringComparison.OrdinalIgnoreCase) || !string.Equals(bundle.Manifest.Sha256, sha, StringComparison.OrdinalIgnoreCase))
        { return ExperienceInstallOutcome.Refused(bundle.Manifest.ExperienceId, $"Experience bundle '{bundle.Manifest.ExperienceId}' failed SHA-256 integrity verification."); }
        if (string.IsNullOrWhiteSpace(approvedSha256))
        { return ExperienceInstallOutcome.NeedsConsent(bundle.Manifest.ExperienceId, sha, bundle.RequiredContracts ?? []); }
        if (!string.Equals(approvedSha256.Trim(), sha, StringComparison.OrdinalIgnoreCase))
        { return ExperienceInstallOutcome.Refused(bundle.Manifest.ExperienceId, $"SHA-256 digest mismatch for '{bundle.Manifest.ExperienceId}': approved '{approvedSha256}', expected '{sha}'."); }
        if (Projection() is not { } projection || ResolvedLedger is not { } activeLedger)
        { return ExperienceInstallOutcome.Refused(bundle.Manifest.ExperienceId, "Experience installer is unavailable in this host."); }
        var canonicalId = SkillIdentityMigration.NormalizeId(bundle.Manifest.ExperienceId);
        var norm = string.Equals(canonicalId, bundle.Manifest.ExperienceId, StringComparison.Ordinal) ? bundle : bundle with { Manifest = bundle.Manifest with { ExperienceId = canonicalId } };
        var host = Context.ClassOf("behavior.host") is not null ? Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey) : null;
        var res = Context.ClassOf("ai.resonance") is not null ? Brain.Get<IResonanceField>(IResonanceField.DefaultKey) : null;
        Func<string, ISkill?>? resolver = Context.ClassOf("workspace.skill") is not null ? sid => Brain.Get<ISkill>(IScriptCursor.Name(sid)) : null;
        var outcome = await projection.ActivateExperienceAsync(Id.Brain.Value, norm, host, resolver, res, CancellationToken.None).ConfigureAwait(true);
        if (!outcome.Ok || string.IsNullOrWhiteSpace(outcome.InstalledSha256)) { return outcome; }
        await PersistInstalledExperienceAsync(bundle, canonicalId, outcome, activeLedger).ConfigureAwait(true);
        return outcome;
    }

    private async Task PersistInstalledExperienceAsync(ExperienceBundle bundle, string canonicalId, ExperienceInstallOutcome outcome, IInstallationStore activeLedger)
    {
        var id = CapabilityRef.Parse(canonicalId);
        var isSkill = SkillIdentityMigration.TryMigrateLegacyId(bundle.Manifest.ExperienceId, out _) || SkillIdentityMigration.IsShippedCapabilityPack(canonicalId);
        var store = cas ?? new BrainCasStoreAdapter(services?.GetService(typeof(IBrainCasStore)) as IBrainCasStore);
        var casHash = await store.PutAsync(Id.Brain.Value, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.ExperienceBundle), CancellationToken.None).ConfigureAwait(true);
        var req = CapabilityRequirements.Of(null, bundle.RequiredContracts ?? [], bundle.ScreenAppKeys ?? []);
        _ = await activeLedger.Write(new Installation(id, isSkill ? CapabilityKind.Skill : CapabilityKind.Experience, bundle.Manifest.Version,
            outcome.InstalledSha256!, casHash, req, [], true, Context.Time.GetUtcNow(), id.Slug, bundle.Manifest.Title, outcome.InstalledSha256), CancellationToken.None).ConfigureAwait(true);
        var legacy = new InstalledExperienceRecord(canonicalId, id.Publisher, bundle.Manifest.Version, bundle.Manifest.Title, outcome.InstalledSha256!,
            outcome.MountedScripts ?? [], outcome.ActivatedScreens ?? [], outcome.SeededRuleIds ?? [], Context.Time.GetUtcNow());
        var nextRecords = ExperienceStoreStateHelpers.NormalizeLegacyRecords(State.Installed, out _)
            .Where(i => !string.Equals(SkillIdentityMigration.NormalizeId(i.ExperienceId), canonicalId, StringComparison.OrdinalIgnoreCase))
            .Append(legacy).OrderBy(static r => r.Title, StringComparer.OrdinalIgnoreCase).ToArray();
        await Save(State with { Installed = nextRecords }, new ExperiencesChanged(nextRecords.Length)).ConfigureAwait(true);
    }

    private CapabilityActivationProjection? Projection() => services is null ? null : new(
        services,
        marketplace ?? services.GetService(typeof(MarketplaceView)) as MarketplaceView ?? throw new InvalidOperationException("MarketplaceView is not registered."),
        services.GetService(typeof(FeatureLoader)) as FeatureLoader ?? throw new InvalidOperationException("FeatureLoader is not registered."),
        services.GetService(typeof(FeatureCatalog)) as FeatureCatalog ?? throw new InvalidOperationException("FeatureCatalog is not registered."),
        services.GetService(typeof(ILogger<MarketplaceView>)) as ILogger ?? NullLogger.Instance);

    private void RequirePersonCaller()
    {
        if (Context.Caller is not { Actor: Actor.Person } caller || caller.Brain != Id.Brain)
        { throw new UnauthorizedAccessException("Installing or uninstalling an Experience requires the brain's owner acting as a person."); }
    }
}
