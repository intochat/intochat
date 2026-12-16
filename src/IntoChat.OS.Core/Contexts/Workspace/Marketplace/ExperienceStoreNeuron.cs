using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Installations;
using DigitalBrain.Runtime.Orleans.Hosting;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.experience-store-state")]
internal sealed record ExperienceStoreState
{
    [Id(0)] public InstalledExperienceRecord[] Installed { get; init; } = [];
}

/// <summary>
/// The frozen <see cref="IExperienceStore"/> contract as a thin adapter over the installation ledger: an installed
/// Experience is one <see cref="Installation"/> record (kind <see cref="CapabilityKind.Experience"/>) and its activation
/// (scripts, screens, owner rules, expertise) is the <c>apps.activation</c> projection's job. Legacy records written to
/// this neuron's old <c>apps.experience-store-state</c> are read once and folded into the ledger without data loss.
/// </summary>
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
        var normalized = NormalizeLegacyRecords(State.Installed, out var changed);
        if (changed)
        {
            await Store(State with { Installed = normalized }).ConfigureAwait(true);
        }
    }

    [On]
    public async Task On(InstallationChanged changed)
    {
        if (changed is null || changed.Installed)
        {
            return;
        }

        var canonical = SkillIdentityMigration.NormalizeId(changed.Id.Key);
        var current = await LegacyRecordsAsync().ConfigureAwait(true);
        var remaining = current
            .Where(r => !string.Equals(SkillIdentityMigration.NormalizeId(r.ExperienceId), canonical, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (remaining.Length != (State.Installed ?? []).Length)
        {
            var nextCount = (await RecordsAsync(CancellationToken.None).ConfigureAwait(true)).Count;
            await Save(State with { Installed = remaining }, new ExperiencesChanged(nextCount)).ConfigureAwait(true);
        }
    }

    public async Task<InstalledExperienceRecord[]> ListInstalled()
    {
        RequireSameBrain();
        var installed = await RecordsAsync(CancellationToken.None).ConfigureAwait(true);
        return [.. installed.Values.OrderBy(static r => r.Title, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<InstalledExperienceRecord?> ReadInstalled(string experienceId)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(experienceId))
        {
            return null;
        }

        var installed = await RecordsAsync(CancellationToken.None).ConfigureAwait(true);
        var canonical = SkillIdentityMigration.NormalizeId(experienceId);
        return installed.GetValueOrDefault(canonical) ?? installed.GetValueOrDefault(experienceId.Trim());
    }

    public async Task<ExperienceInstallOutcome> InstallExperience(string experienceId, string approvedSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        RequirePersonCaller();
        var normalizedId = SkillIdentityMigration.NormalizeId(experienceId);
        var bundle = marketplace is not null
            ? await marketplace.ReadExperience(normalizedId, CancellationToken.None).ConfigureAwait(true)
            : null;
        if (bundle is null)
        {
            return ExperienceInstallOutcome.Refused(normalizedId, $"Experience '{normalizedId}' is not in the Marketplace.");
        }

        return await InstallBundleCoreAsync(bundle, approvedSha256).ConfigureAwait(true);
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
        var scopedHost = Context.ClassOf("behavior.host") is not null ? Brain.Get<IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost>(IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost.DefaultKey) : null;
        var scopedResonance = Context.ClassOf("ai.resonance") is not null ? Brain.Get<IntoChat.OS.Modules.AI.Resonance.IResonanceField>(IntoChat.OS.Modules.AI.Resonance.IResonanceField.DefaultKey) : null;
        var activeLedger = ResolvedLedger;
        var uninstalled = existing is not null
            && activeLedger is not null
            && (await activeLedger.Remove(CapabilityRef.Parse(normalized), CancellationToken.None).ConfigureAwait(true)
                || await activeLedger.Remove(CapabilityRef.Parse(experienceId.Trim()), CancellationToken.None).ConfigureAwait(true));
        if (uninstalled && (scopedHost is not null || scopedResonance is not null || services is not null))
        {
            // The projection unmounts the scripts, rules and resonance for the removed record; a host with the ports can do it now.
            var projection = Projection();
            if (projection is not null)
            {
                _ = await projection.DeactivateExperienceAsync(Id.Brain.Value, normalized, existing, scopedHost, scopedResonance, CancellationToken.None).ConfigureAwait(true);
            }
        }

        if (existing is null && !uninstalled)
        {
            return false;
        }

        var remaining = (await LegacyRecordsAsync().ConfigureAwait(true))
            .Where(r => !string.Equals(SkillIdentityMigration.NormalizeId(r.ExperienceId), normalized, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (remaining.Length != (State.Installed ?? []).Length)
        {
            await Save(State with { Installed = remaining }, new ExperiencesChanged((await RecordsAsync(CancellationToken.None).ConfigureAwait(true)).Count)).ConfigureAwait(true);
        }
        else if (uninstalled)
        {
            await Publish(new ExperiencesChanged((await RecordsAsync(CancellationToken.None).ConfigureAwait(true)).Count)).ConfigureAwait(true);
        }

        return true;
    }

    private async Task<ExperienceInstallOutcome> InstallBundleCoreAsync(ExperienceBundle bundle, string approvedSha256)
    {
        var computedSha = bundle.ComputeSha256();
        if (!string.Equals(bundle.Sha256, computedSha, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Manifest.Sha256, computedSha, StringComparison.OrdinalIgnoreCase))
        {
            return ExperienceInstallOutcome.Refused(bundle.Manifest.ExperienceId, $"Experience bundle '{bundle.Manifest.ExperienceId}' failed SHA-256 integrity verification.");
        }

        if (string.IsNullOrWhiteSpace(approvedSha256))
        {
            return ExperienceInstallOutcome.NeedsConsent(bundle.Manifest.ExperienceId, computedSha, bundle.RequiredContracts ?? []);
        }

        if (!string.Equals(approvedSha256.Trim(), computedSha, StringComparison.OrdinalIgnoreCase))
        {
            return ExperienceInstallOutcome.Refused(
                bundle.Manifest.ExperienceId,
                $"SHA-256 digest mismatch for '{bundle.Manifest.ExperienceId}': approved '{approvedSha256}', expected '{computedSha}'.");
        }

        var scopedHost = Context.ClassOf("behavior.host") is not null ? Brain.Get<IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost>(IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost.DefaultKey) : null;
        var scopedResonance = Context.ClassOf("ai.resonance") is not null ? Brain.Get<IntoChat.OS.Modules.AI.Resonance.IResonanceField>(IntoChat.OS.Modules.AI.Resonance.IResonanceField.DefaultKey) : null;
        Func<string, IntoChat.OS.Modules.Behaviors.ISkill?>? skillResolver = Context.ClassOf("workspace.skill") is not null
            ? skillId => Brain.Get<IntoChat.OS.Modules.Behaviors.ISkill>(IntoChat.OS.Modules.Apps.Scripts.IScriptCursor.Name(skillId))
            : null;

        var projection = Projection();
        var activeLedger = ResolvedLedger;
        if (projection is null || activeLedger is null)
        {
            return ExperienceInstallOutcome.Refused(bundle.Manifest.ExperienceId, "Experience installer is unavailable in this host.");
        }

        var canonicalExperienceId = SkillIdentityMigration.NormalizeId(bundle.Manifest.ExperienceId);
        var normalizedBundle = string.Equals(canonicalExperienceId, bundle.Manifest.ExperienceId, StringComparison.Ordinal)
            ? bundle
            : bundle with { Manifest = bundle.Manifest with { ExperienceId = canonicalExperienceId } };

        var outcome = await projection.ActivateExperienceAsync(
            Id.Brain.Value,
            normalizedBundle,
            scopedHost,
            skillResolver,
            scopedResonance,
            CancellationToken.None).ConfigureAwait(true);
        if (!outcome.Ok || string.IsNullOrWhiteSpace(outcome.InstalledSha256))
        {
            return outcome;
        }

        var id = CapabilityRef.Parse(canonicalExperienceId);
        var isMigratedOrShipped = SkillIdentityMigration.TryMigrateLegacyId(bundle.Manifest.ExperienceId, out _)
            || SkillIdentityMigration.IsShippedCapabilityPack(canonicalExperienceId);
        var store = cas ?? new BrainCasStoreAdapter(services?.GetService(typeof(DigitalBrain.State.IBrainCasStore)) as DigitalBrain.State.IBrainCasStore);
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.ExperienceBundle);
        var casHash = await store.PutAsync(Id.Brain.Value, payload, CancellationToken.None).ConfigureAwait(true);
        var requirements = CapabilityRequirements.Of(manifest: null, bundle.RequiredContracts ?? [], bundle.ScreenAppKeys ?? []);
        var record = new Installation(
            id,
            isMigratedOrShipped ? CapabilityKind.Skill : CapabilityKind.Experience,
            bundle.Manifest.Version,
            outcome.InstalledSha256,
            casHash,
            requirements,
            [],
            Enabled: true,
            Context.Time.GetUtcNow(),
            Name: id.Slug,
            Title: bundle.Manifest.Title,
            Consent: outcome.InstalledSha256);
        _ = await activeLedger.Write(record, CancellationToken.None).ConfigureAwait(true);

        // Normalize duplicates and store canonical ID in State.Installed.
        var next = await LegacyRecordsAsync().ConfigureAwait(true);
        var legacy = new InstalledExperienceRecord(
            ExperienceId: canonicalExperienceId,
            Publisher: id.Publisher,
            Version: bundle.Manifest.Version,
            Title: bundle.Manifest.Title,
            Sha256: outcome.InstalledSha256,
            MountedScripts: outcome.MountedScripts ?? [],
            ActivatedScreens: outcome.ActivatedScreens ?? [],
            SeededRuleIds: outcome.SeededRuleIds ?? [],
            InstalledAt: Context.Time.GetUtcNow());
        var remaining = next
            .Where(item => !string.Equals(SkillIdentityMigration.NormalizeId(item.ExperienceId), canonicalExperienceId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        remaining.Add(legacy);
        InstalledExperienceRecord[] nextRecords = [.. remaining.OrderBy(static r => r.Title, StringComparer.OrdinalIgnoreCase)];
        await Save(State with { Installed = nextRecords }, new ExperiencesChanged(nextRecords.Length)).ConfigureAwait(true);
        return outcome;
    }

    private CapabilityActivationProjection? Projection()
        => services is null
            ? null
            : new CapabilityActivationProjection(
                services,
                marketplace ?? services.GetService(typeof(MarketplaceView)) as MarketplaceView ?? throw new InvalidOperationException("MarketplaceView is not registered."),
                services.GetService(typeof(FeatureLoader)) as FeatureLoader ?? throw new InvalidOperationException("FeatureLoader is not registered."),
                services.GetService(typeof(FeatureCatalog)) as FeatureCatalog ?? throw new InvalidOperationException("FeatureCatalog is not registered."),
                services.GetService(typeof(global::Microsoft.Extensions.Logging.ILogger<MarketplaceView>)) as global::Microsoft.Extensions.Logging.ILogger
                    ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

    private async Task<Dictionary<string, InstalledExperienceRecord>> RecordsAsync(CancellationToken ct)
    {
        var activeLedger = ResolvedLedger;
        HashSet<string>? migratedSet = null;
        if (activeLedger is not null)
        {
            var migratedKeys = await activeLedger.ListMigrated(ct).ConfigureAwait(true);
            migratedSet = new HashSet<string>(migratedKeys, StringComparer.OrdinalIgnoreCase);
        }

        var byId = new Dictionary<string, InstalledExperienceRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var legacy in await LegacyRecordsAsync().ConfigureAwait(true))
        {
            if (string.IsNullOrWhiteSpace(legacy.ExperienceId))
            {
                continue;
            }

            if (migratedSet is not null
                && (migratedSet.Contains("apps.experiences:legacy")
                    || migratedSet.Contains($"experience:{legacy.ExperienceId}")))
            {
                continue;
            }

            byId[legacy.ExperienceId] = legacy;
        }

        if (activeLedger is not null)
        {
            foreach (var record in await activeLedger.List(ct).ConfigureAwait(true))
            {
                var canonicalId = SkillIdentityMigration.NormalizeId(record.Id.Key);
                var isCapabilityPackSkill = record.Kind == CapabilityKind.Skill
                    && (SkillIdentityMigration.IsShippedCapabilityPack(canonicalId)
                        || (record.Requirements?.ScreenAppKeys?.Length ?? 0) > 0
                        || byId.ContainsKey(canonicalId));
                if (record.Kind != CapabilityKind.Experience && !isCapabilityPackSkill)
                {
                    continue;
                }

                var canonicalRef = CapabilityRef.Parse(canonicalId);
                byId.TryGetValue(canonicalId, out var existing);
                byId[canonicalId] = new InstalledExperienceRecord(
                    ExperienceId: canonicalId,
                    Publisher: canonicalRef.Publisher,
                    Version: record.Version,
                    Title: record.Title ?? canonicalRef.Slug,
                    Sha256: record.Consent ?? record.Digest,
                    MountedScripts: existing?.MountedScripts ?? [],
                    ActivatedScreens: existing?.ActivatedScreens ?? [],
                    SeededRuleIds: existing?.SeededRuleIds ?? [],
                    InstalledAt: record.InstalledAt);
            }
        }

        return byId;
    }

    private Task<InstalledExperienceRecord[]> LegacyRecordsAsync()
        => Task.FromResult(NormalizeLegacyRecords(State.Installed, out _));

    private static InstalledExperienceRecord[] NormalizeLegacyRecords(InstalledExperienceRecord[]? raw, out bool changed)
    {
        if (raw is not { Length: > 0 })
        {
            changed = false;
            return [];
        }

        var byId = new Dictionary<string, InstalledExperienceRecord>(StringComparer.OrdinalIgnoreCase);
        var anyChanged = false;
        foreach (var item in raw)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.ExperienceId))
            {
                anyChanged = true;
                continue;
            }

            var migrated = SkillIdentityMigration.TryMigrateLegacyId(item.ExperienceId, out var canonicalId);
            var canonicalRef = CapabilityRef.Parse(canonicalId);
            var normalized = migrated || !string.Equals(item.Publisher, canonicalRef.Publisher, StringComparison.Ordinal)
                ? item with { ExperienceId = canonicalId, Publisher = canonicalRef.Publisher }
                : item;
            if (migrated)
            {
                anyChanged = true;
            }

            if (byId.TryGetValue(canonicalId, out var existing))
            {
                anyChanged = true;
                if (normalized.InstalledAt >= existing.InstalledAt)
                {
                    byId[canonicalId] = normalized;
                }
            }
            else
            {
                byId[canonicalId] = normalized;
            }
        }

        changed = anyChanged || byId.Count != raw.Length;
        return [.. byId.Values.OrderBy(static r => r.Title, StringComparer.OrdinalIgnoreCase)];
    }

    private void RequirePersonCaller()
    {
        if (Context.Caller is not { Actor: Actor.Person } caller || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Installing or uninstalling an Experience requires the brain's owner acting as a person.");
        }
    }
}
