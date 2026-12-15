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
        return installed.GetValueOrDefault(experienceId.Trim());
    }

    public async Task<ExperienceInstallOutcome> InstallExperience(string experienceId, string approvedSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        RequirePersonCaller();
        var normalizedId = experienceId.Trim();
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
        var normalized = experienceId.Trim();
        var existing = await ReadInstalled(normalized).ConfigureAwait(true);
        var scopedHost = Context.ClassOf("behavior.host") is not null ? Brain.Get<IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost>(IntoChat.OS.Modules.Apps.Scripts.IBehaviorHost.DefaultKey) : null;
        var scopedResonance = Context.ClassOf("ai.resonance") is not null ? Brain.Get<IntoChat.OS.Modules.AI.Resonance.IResonanceField>(IntoChat.OS.Modules.AI.Resonance.IResonanceField.DefaultKey) : null;
        var uninstalled = existing is not null
            && (ledger is not null
                ? await ledger.Remove(CapabilityRef.Parse(normalized), CancellationToken.None).ConfigureAwait(true)
                : false);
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

        if (uninstalled)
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
        if (projection is null || ledger is null)
        {
            return ExperienceInstallOutcome.Refused(bundle.Manifest.ExperienceId, "Experience installer is unavailable in this host.");
        }

        var outcome = await projection.ActivateExperienceAsync(
            Id.Brain.Value,
            bundle,
            scopedHost,
            skillResolver,
            scopedResonance,
            CancellationToken.None).ConfigureAwait(true);
        if (!outcome.Ok || string.IsNullOrWhiteSpace(outcome.InstalledSha256))
        {
            return outcome;
        }

        var id = CapabilityRef.Parse(bundle.Manifest.ExperienceId);
        var store = cas ?? new BrainCasStoreAdapter(services?.GetService(typeof(DigitalBrain.State.IBrainCasStore)) as DigitalBrain.State.IBrainCasStore);
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.ExperienceBundle);
        var casHash = await store.PutAsync(Id.Brain.Value, payload, CancellationToken.None).ConfigureAwait(true);
        var requirements = CapabilityRequirements.Of(manifest: null, bundle.RequiredContracts ?? [], bundle.ScreenAppKeys ?? []);
        var record = new Installation(
            id,
            CapabilityKind.Experience,
            bundle.Manifest.Version,
            outcome.InstalledSha256,
            casHash,
            requirements,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Enabled: true,
            Context.Time.GetUtcNow(),
            Name: id.Slug,
            Title: bundle.Manifest.Title,
            Consent: outcome.InstalledSha256);
        _ = await ledger.Write(record, CancellationToken.None).ConfigureAwait(true);

        // Write the legacy record shape too so older readers keep seeing installed Experiences; the ledger is the one
        // installation record the activation projection follows. Legacy state stays in place as a rollback copy.
        var next = await LegacyRecordsAsync().ConfigureAwait(true);
        var legacy = new InstalledExperienceRecord(
            ExperienceId: bundle.Manifest.ExperienceId,
            Publisher: bundle.Manifest.Publisher,
            Version: bundle.Manifest.Version,
            Title: bundle.Manifest.Title,
            Sha256: outcome.InstalledSha256,
            MountedScripts: outcome.MountedScripts ?? [],
            ActivatedScreens: outcome.ActivatedScreens ?? [],
            SeededRuleIds: outcome.SeededRuleIds ?? [],
            InstalledAt: Context.Time.GetUtcNow());
        var remaining = next
            .Where(item => !string.Equals(item.ExperienceId, legacy.ExperienceId, StringComparison.OrdinalIgnoreCase))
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
        var byId = new Dictionary<string, InstalledExperienceRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var legacy in await LegacyRecordsAsync().ConfigureAwait(true))
        {
            if (!string.IsNullOrWhiteSpace(legacy.ExperienceId))
            {
                byId[legacy.ExperienceId.Trim()] = legacy;
            }
        }

        if (ledger is not null)
        {
            foreach (var record in await ledger.List(ct).ConfigureAwait(true))
            {
                if (record.Kind != CapabilityKind.Experience)
                {
                    continue;
                }

                var id = record.Id.Key;
                byId[id] = new InstalledExperienceRecord(
                    ExperienceId: id,
                    Publisher: record.Id.Publisher,
                    Version: record.Version,
                    Title: record.Title ?? record.Id.Slug,
                    Sha256: record.Consent ?? record.Digest,
                    MountedScripts: [],
                    ActivatedScreens: [],
                    SeededRuleIds: [],
                    InstalledAt: record.InstalledAt);
            }
        }

        return byId;
    }

    private Task<InstalledExperienceRecord[]> LegacyRecordsAsync()
    {
        if ((State.Installed ?? []).Length > 0)
        {
            return Task.FromResult(State.Installed ?? []);
        }

        return Task.FromResult<InstalledExperienceRecord[]>([]);
    }

    private void RequirePersonCaller()
    {
        if (Context.Caller is not { Actor: Actor.Person } caller || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Installing or uninstalling an Experience requires the brain's owner acting as a person.");
        }
    }
}
