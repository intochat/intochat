using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Kernel;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Idn = DigitalBrain.Capabilities.Identity;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// The runtime activation projection of the installation ledger: a capability is installed as one
/// <see cref="Installation"/> record; activating or deactivating it is this projection's job, never the installer's.
/// Handlers are idempotent (re-mounting a script or re-seeding a screen converges) and faults are published as
/// <see cref="InstallationFaulted"/> instead of swallowed.
/// </summary>
internal sealed partial class CapabilityActivationProjection(
    IServiceProvider services,
    MarketplaceView marketplace,
    FeatureLoader loader,
    FeatureCatalog catalog,
    ILogger logger)
{
    public async Task ApplyAsync(string scope, CapabilityKind kind, CapabilityRef id, bool active, CancellationToken ct)
    {
        var canonicalId = SkillIdentityMigration.NormalizeRef(id);
        switch (kind)
        {
            case CapabilityKind.Experience:
                if (active)
                {
                    await ActivateExperienceAsync(scope, canonicalId, ct).ConfigureAwait(true);
                }
                else
                {
                    await DeactivateExperienceAsync(scope, canonicalId, ct).ConfigureAwait(true);
                }

                break;
            case CapabilityKind.Skill:
                await ApplySkillAsync(scope, canonicalId, active, ct).ConfigureAwait(true);
                break;
            case CapabilityKind.App:
                if (active)
                {
                    await ApplyAppAsync(scope, id, ct).ConfigureAwait(true);
                }

                break;
            default:
                break;
        }
    }

    // The explicit-port entry point for the legacy ExperienceStoreNeuron/AppInstaller callers and tests: the activation
    // runs against the ports handed in instead of the brain's own neurons.
    public async Task<ExperienceInstallOutcome> ActivateExperienceAsync(
        string scope,
        ExperienceBundle bundle,
        IBehaviorHost? behaviorHost,
        Func<string, ISkill?>? skillResolver,
        IResonanceField? resonance,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        var experienceId = bundle.Manifest.ExperienceId;
        ArgumentException.ThrowIfNullOrWhiteSpace(experienceId);
        var existing = await ReadInstalledAsync(experienceId, ct).ConfigureAwait(true);

        var mountedScripts = new List<string>();
        var activatedScreens = new List<string>();
        var seededRuleIds = new List<string>();
        var brainId = new BrainId(scope);
        var host = behaviorHost ?? Resolve<IBehaviorHost>(scope, "behavior.host", IBehaviorHost.DefaultKey);
        try
        {
            foreach (var script in bundle.Scripts ?? [])
            {
                if (string.IsNullOrWhiteSpace(script.ScriptId))
                {
                    continue;
                }

                var source = script.Source ?? string.Empty;
                var scriptSha = BehaviorScriptCompilation.ComputeSha256(source);
                if (!string.IsNullOrWhiteSpace(script.Sha256)
                    && !string.Equals(script.Sha256, scriptSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Script '{script.ScriptId}' digest did not match its source.");
                }

                if (host is not null)
                {
                    var mountResult = await host.Mount(script.ScriptId, source, scriptSha, experienceId: experienceId, ct: ct).WaitAsync(ct).ConfigureAwait(true);
                    if (!mountResult.Succeeded)
                    {
                        var errorText = mountResult.Errors.Length > 0 ? string.Join("; ", mountResult.Errors) : "Behavior mount failed.";
                        throw new InvalidOperationException($"Could not mount script '{script.ScriptId}': {errorText}");
                    }
                }

                var mountedId = script.ScriptId;
                mountedScripts.Add(mountedId);

                var skill = skillResolver?.Invoke(mountedId);
                if (skill is not null)
                {
                    try
                    {
                        await skill.SyncInstalled(new SkillInstalledSeed(
                            Title: bundle.Manifest.Title,
                            Summary: bundle.Manifest.Summary,
                            CSharpSource: source,
                            FeatureText: MatchFeatureForScript(bundle.FeatureFiles, mountedId),
                            Sha256: scriptSha,
                            ConsentedContracts: bundle.RequiredContracts ?? []), ct).WaitAsync(ct).ConfigureAwait(true);
                    }
                    catch (Exception skillError) when (skillError is not OperationCanceledException)
                    {
                        Warn_Skill_registry_neuron_is_optional_in(logger, skillError);
                    }
                }
            }

            foreach (var rawScreenKey in bundle.ScreenAppKeys ?? [])
            {
                var screenKey = rawScreenKey?.Trim();
                if (string.IsNullOrWhiteSpace(screenKey))
                {
                    continue;
                }

                await ActivateExperienceScreenAsync(scope, bundle, screenKey, ct).ConfigureAwait(true);
                activatedScreens.Add(screenKey);
            }

            if (bundle.OwnerRules is { Length: > 0 })
            {
                var memory = Resolve<IMemory>(scope, "ai.memory", IMemory.DefaultKey);
                if (memory is not null)
                {
                    var memoryScope = $"experience:{experienceId}";
                    foreach (var oldRule in await memory.ListRules(memoryScope, ct).WaitAsync(ct).ConfigureAwait(true))
                    {
                        await memory.Delete(oldRule.Id, ct).WaitAsync(ct).ConfigureAwait(true);
                    }

                    foreach (var rule in bundle.OwnerRules)
                    {
                        if (string.IsNullOrWhiteSpace(rule.Subject) || string.IsNullOrWhiteSpace(rule.RuleText))
                        {
                            continue;
                        }

                        var savedRule = await memory.RememberRule(rule.Subject.Trim(), rule.RuleText.Trim(), scope: memoryScope, importance: Math.Clamp(rule.Importance, 1, 10))
                            .WaitAsync(ct).ConfigureAwait(true);
                        seededRuleIds.Add(savedRule.Id);
                    }
                }
            }

            await SeedResonanceAsync(scope, experienceId, bundle, resonance, ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException)
        {
            if (host is not null)
            {
                foreach (var scriptId in mountedScripts)
                {
                    try
                    {
                        await host.Unmount(scriptId, ct).WaitAsync(ct).ConfigureAwait(true);
                    }
                    catch (Exception cleanupError) when (cleanupError is not OperationCanceledException)
                    {
                        Warn_Failed_to_unmount_script_during_Expe(logger, cleanupError);
                    }
                }
            }

            return ExperienceInstallOutcome.Refused(experienceId, error.Message);
        }

        _ = existing;
        return ExperienceInstallOutcome.Installed(experienceId, bundle.ComputeSha256(), [.. mountedScripts], [.. activatedScreens], [.. seededRuleIds]);
    }

    public async Task<bool> DeactivateExperienceAsync(
        string scope,
        string experienceId,
        InstalledExperienceRecord? record,
        IBehaviorHost? behaviorHost,
        IResonanceField? resonance,
        CancellationToken ct)
    {
        var normalizedId = experienceId.Trim();
        var host = behaviorHost ?? Resolve<IBehaviorHost>(scope, "behavior.host", IBehaviorHost.DefaultKey);
        var scriptIds = new HashSet<string>(record?.MountedScripts ?? [], StringComparer.OrdinalIgnoreCase);
        if (host is not null)
        {
            var mounted = await host.ListMounted(ct).WaitAsync(ct).ConfigureAwait(true);
            foreach (var item in mounted)
            {
                if (string.Equals(item.ExperienceId, normalizedId, StringComparison.OrdinalIgnoreCase))
                {
                    scriptIds.Add(item.ScriptId);
                }
            }
        }

        var removedAny = false;
        if (host is not null)
        {
            foreach (var scriptId in scriptIds)
            {
                if (await host.Unmount(scriptId, ct).WaitAsync(ct).ConfigureAwait(true))
                {
                    removedAny = true;
                }
            }
        }

        var memory = Resolve<IMemory>(scope, "ai.memory", IMemory.DefaultKey);
        if (memory is not null)
        {
            try
            {
                var memoryScope = $"experience:{normalizedId}";
                var ruleIds = new HashSet<string>(record?.SeededRuleIds ?? [], StringComparer.Ordinal);
                foreach (var r in await memory.ListRules(memoryScope, ct).WaitAsync(ct).ConfigureAwait(true))
                {
                    ruleIds.Add(r.Id);
                }
                foreach (var ruleId in ruleIds)
                {
                    if (await memory.Delete(ruleId, ct).WaitAsync(ct).ConfigureAwait(true))
                    {
                        removedAny = true;
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_Memory_neuron_is_optional_in_minimal(logger, error);
            }
        }

        foreach (var screenKey in record?.ActivatedScreens ?? [])
        {
            if (string.IsNullOrWhiteSpace(screenKey) || ShippedApps.Roots.Contains(screenKey))
            {
                continue;
            }

            var existing = await ReadAppAsync(scope, screenKey, ct).ConfigureAwait(true);
            if (existing.Origin is { Publisher: var pub } && string.Equals(pub, record?.Publisher, StringComparison.OrdinalIgnoreCase))
            {
                await DeleteAppAsync(scope, screenKey, ct).ConfigureAwait(true);
                removedAny = true;
            }
        }

        await InhibitResonanceAsync(scope, normalizedId, scriptIds, resonance, ct).ConfigureAwait(true);
        return removedAny || record is not null;
    }

    private async Task ActivateExperienceAsync(string scope, CapabilityRef id, CancellationToken ct)
    {
        var experienceId = id.Key;
        var bundle = await marketplace.ReadExperience(experienceId, ct).ConfigureAwait(true);
        if (bundle is null)
        {
            return;
        }

        var outcome = await ActivateExperienceAsync(scope, bundle, null, null, null, ct).ConfigureAwait(true);
        if (!outcome.Ok)
        {
            throw new InvalidOperationException(outcome.Message ?? $"Experience '{experienceId}' could not be activated.");
        }
    }

    private async Task DeactivateExperienceAsync(string scope, CapabilityRef id, CancellationToken ct)
    {
        _ = await DeactivateExperienceAsync(scope, id.Key, null, null, null, ct).ConfigureAwait(true);
    }

    private async Task ApplySkillAsync(string scope, CapabilityRef id, bool active, CancellationToken ct)
    {
        var host = Resolve<IBehaviorHost>(scope, "behavior.host", IBehaviorHost.DefaultKey);
        var overlayAnchor = $"skill:{id.Key}";
        var bundle = await marketplace.ReadSkill(id.Key, ct).ConfigureAwait(true);

        if (!active)
        {
            var scriptIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id.Slug };
            if (bundle?.Scripts is { Length: > 0 })
            {
                foreach (var s in bundle.Scripts)
                {
                    if (!string.IsNullOrWhiteSpace(s.ScriptId))
                    {
                        scriptIds.Add(s.ScriptId.Trim());
                    }
                }
            }

            if (host is not null)
            {
                try
                {
                    foreach (var mounted in await host.ListMounted(ct).WaitAsync(ct).ConfigureAwait(true))
                    {
                        if (string.Equals(mounted.ExperienceId, overlayAnchor, StringComparison.OrdinalIgnoreCase))
                        {
                            scriptIds.Add(mounted.ScriptId);
                        }
                    }

                    foreach (var scriptId in scriptIds)
                    {
                        _ = await host.Unmount(scriptId, ct).WaitAsync(ct).ConfigureAwait(true);
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Warn_Failed_to_unmount_script_during_Expe(logger, error);
                }
            }

            var memory = Resolve<IMemory>(scope, "ai.memory", IMemory.DefaultKey);
            if (memory is not null)
            {
                try
                {
                    var scopes = string.Equals(id.Key, SkillIdentityMigration.SoftwareEngineeringSkillId, StringComparison.OrdinalIgnoreCase)
                        ? new[] { overlayAnchor, $"experience:{id.Key}", "experience:software-engineering" }
                        : [overlayAnchor, $"experience:{id.Key}"];
                    foreach (var memScope in scopes)
                    {
                        foreach (var rule in await memory.ListRules(memScope, ct).WaitAsync(ct).ConfigureAwait(true))
                        {
                            _ = await memory.Delete(rule.Id, ct).WaitAsync(ct).ConfigureAwait(true);
                        }
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Warn_Memory_neuron_is_optional_in_minimal(logger, error);
                }
            }

            foreach (var rawScreenKey in bundle?.Manifest?.ScreenAppKeys ?? [])
            {
                var screenKey = rawScreenKey?.Trim();
                if (string.IsNullOrWhiteSpace(screenKey) || ShippedApps.Roots.Contains(screenKey))
                {
                    continue;
                }

                var existing = await ReadAppAsync(scope, screenKey, ct).ConfigureAwait(true);
                if (existing.Origin is { Publisher: var pub } && (string.Equals(pub, bundle?.Manifest?.Publisher, StringComparison.OrdinalIgnoreCase) || string.Equals(pub, ShippedApps.Publisher, StringComparison.OrdinalIgnoreCase)))
                {
                    await DeleteAppAsync(scope, screenKey, ct).ConfigureAwait(true);
                }
            }

            var candidateKnots = new HashSet<string>(StringComparer.Ordinal) { overlayAnchor, $"skill:{id.Slug}" };
            foreach (var scriptId in scriptIds)
            {
                candidateKnots.Add($"skill:{scriptId}");
            }

            if (bundle?.Expertise is { } exp)
            {
                foreach (var z in exp.Zettels ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(z.KnotId))
                    {
                        candidateKnots.Add(z.KnotId);
                    }
                }

                foreach (var r in exp.Rules ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(r.RuleId))
                    {
                        candidateKnots.Add(r.RuleId);
                    }
                }
            }

            var gate = Resolve<IntoChat.OS.Modules.AI.Decisions.IDecisionGate>(scope, "ai.decision-gate", IntoChat.OS.Modules.AI.Decisions.IDecisionGate.DefaultKey);
            if (gate is not null)
            {
                try
                {
                    await gate.RemoveSkillHeadAsync(id.Key, ct).WaitAsync(ct).ConfigureAwait(true);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Warn_Failed_to_unmount_script_during_Expe(logger, error);
                }
            }

            var resonance = Resolve<IResonanceField>(scope, "ai.resonance", IResonanceField.DefaultKey);
            if (resonance is not null && candidateKnots.Count > 0)
            {
                try
                {
                    _ = await resonance.Inhibit(
                        new KnotInhibition(
                            TriggerKnotId: $"skill:uninstall:{id.Slug}",
                            RetiredKnotIds: [.. candidateKnots],
                            Weight: -1.0f,
                            Reason: $"Skill '{id.Key}' uninstalled."),
                        ct).WaitAsync(ct).ConfigureAwait(true);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Warn_Resonance_field_neuron_is_optional_i_1(logger, error);
                }
            }

            return;
        }

        if (bundle is not null)
        {
            if (host is not null)
            {
                foreach (var script in bundle.Scripts ?? [])
                {
                    if (string.IsNullOrWhiteSpace(script.ScriptId))
                    {
                        continue;
                    }

                    var sha = BehaviorScriptCompilation.ComputeSha256(script.Source ?? string.Empty);
                    try
                    {
                        _ = await host.Mount(script.ScriptId, script.Source ?? string.Empty, sha, experienceId: overlayAnchor, ct: ct).WaitAsync(ct).ConfigureAwait(true);
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        Warn_Optional_neuron_unavailable(logger, error, script.ScriptId);
                    }
                }
            }

            foreach (var rawScreenKey in bundle.Manifest.ScreenAppKeys ?? [])
            {
                var screenKey = rawScreenKey?.Trim();
                if (!string.IsNullOrWhiteSpace(screenKey))
                {
                    await ActivateSkillScreenAsync(scope, bundle, screenKey, ct).ConfigureAwait(true);
                }
            }

            if (bundle.OwnerRules is { Length: > 0 })
            {
                var memory = Resolve<IMemory>(scope, "ai.memory", IMemory.DefaultKey);
                if (memory is not null)
                {
                    var memScopes = string.Equals(id.Key, SkillIdentityMigration.SoftwareEngineeringSkillId, StringComparison.OrdinalIgnoreCase)
                        ? new[] { overlayAnchor, "experience:software-engineering" }
                        : [overlayAnchor];
                    foreach (var memScope in memScopes)
                    {
                        foreach (var oldRule in await memory.ListRules(memScope, ct).WaitAsync(ct).ConfigureAwait(true))
                        {
                            _ = await memory.Delete(oldRule.Id, ct).WaitAsync(ct).ConfigureAwait(true);
                        }

                        foreach (var rule in bundle.OwnerRules)
                        {
                            if (string.IsNullOrWhiteSpace(rule.Subject) || string.IsNullOrWhiteSpace(rule.RuleText))
                            {
                                continue;
                            }

                            _ = await memory.RememberRule(rule.Subject.Trim(), rule.RuleText.Trim(), scope: memScope, importance: Math.Clamp(rule.Importance, 1, 10))
                                .WaitAsync(ct).ConfigureAwait(true);
                        }
                    }
                }
            }
        }

        // The skill registry neuron owns the compiled revision; a mounted skill is re-synced from its stored snapshot.
        var skill = Resolve<ISkill>(scope, "workspace.skill", IScriptCursor.Name(id.Slug));
        if (skill is null || host is null)
        {
            return;
        }

        var snapshot = await skill.Read(ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(snapshot.Sha256))
        {
            _ = await host.ListMounted(ct).WaitAsync(ct).ConfigureAwait(true);
        }
    }

    private async Task ApplyAppAsync(string scope, CapabilityRef id, CancellationToken ct)
    {
        var kernel = services.GetService<IKernel>();
        if (kernel is null)
        {
            return;
        }

        try
        {
            await kernel.LoadFeature(scope, new Feature(id.Slug, "0.0.0", id.Publisher), [], ct).WaitAsync(ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Feature_projection_failed(logger, error, id.Key);
        }
    }

    private async Task<Installation?> ReadInstalledAsync(string experienceId, CancellationToken ct)
    {
        if (services.GetService<IInstallationStore>() is not { } ledger)
        {
            return null;
        }

        return await ledger.Read(CapabilityRef.Parse(experienceId), ct).ConfigureAwait(true);
    }

    internal async Task ActivateSkillScreenAsync(string scope, SkillBundle bundle, string screenKey, CancellationToken ct)
    {
        if (await catalog.Find(ShippedApps.Publisher, screenKey).ConfigureAwait(true) is { } shippedBundle)
        {
            await loader.Load(scope, screenKey, shippedBundle, new AppOrigin(ShippedApps.Publisher, new AppSource.Shipped(), screenKey, shippedBundle.Version), ct).ConfigureAwait(true);
            return;
        }

        if (await marketplace.Read(bundle.Manifest.Publisher, screenKey, ct).ConfigureAwait(true) is { } listed)
        {
            var listedBundle = await marketplace.ReadBundle(listed, ct).ConfigureAwait(true);
            if (listedBundle is not null)
            {
                await loader.Load(scope, screenKey, listedBundle, new AppOrigin(listed.Publisher, listed.Source, screenKey, listedBundle.Version), ct).ConfigureAwait(true);
                return;
            }
        }

        if (services.GetService<INeuronProxies>() is not { } proxies)
        {
            return;
        }

        var existing = await ReadAppAsync(scope, screenKey, ct).ConfigureAwait(true);
        if (existing.Manifest.Title.Length > 0)
        {
            return;
        }

        var title = string.Join(' ', screenKey.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
        if (string.IsNullOrWhiteSpace(title))
        {
            title = bundle.Manifest.Title;
        }

        var screenBundle = new AppBundle(
            screenKey,
            bundle.Manifest.Version,
            new AppManifest(
                title,
                bundle.Manifest.Summary,
                [],
                [],
                [],
                Icon: bundle.Manifest.Icon,
                Category: string.IsNullOrWhiteSpace(bundle.Manifest.Category) ? "Skill" : bundle.Manifest.Category),
            string.Empty,
            new Dictionary<string, string>(StringComparer.Ordinal));
        var origin = new AppOrigin(bundle.Manifest.Publisher, new AppSource.Brain(bundle.Manifest.Publisher, scope), screenKey, bundle.Manifest.Version);
        _ = await AppIn(proxies, scope, screenKey).Import(screenBundle, origin).WaitAsync(ct).ConfigureAwait(true);
    }

    private async Task ActivateExperienceScreenAsync(string scope, ExperienceBundle bundle, string screenKey, CancellationToken ct)
    {
        if (await catalog.Find(ShippedApps.Publisher, screenKey).ConfigureAwait(true) is { } shippedBundle)
        {
            await loader.Load(scope, screenKey, shippedBundle, new AppOrigin(ShippedApps.Publisher, new AppSource.Shipped(), screenKey, shippedBundle.Version), ct).ConfigureAwait(true);
            return;
        }

        if (await marketplace.Read(bundle.Manifest.Publisher, screenKey, ct).ConfigureAwait(true) is { } listed)
        {
            var listedBundle = await marketplace.ReadBundle(listed, ct).ConfigureAwait(true);
            if (listedBundle is not null)
            {
                await loader.Load(scope, screenKey, listedBundle, new AppOrigin(listed.Publisher, listed.Source, screenKey, listedBundle.Version), ct).ConfigureAwait(true);
                return;
            }
        }

        if (services.GetService<INeuronProxies>() is not { } proxies)
        {
            return;
        }

        var existing = await ReadAppAsync(scope, screenKey, ct).ConfigureAwait(true);
        if (existing.Manifest.Title.Length > 0)
        {
            return;
        }

        var title = string.Join(' ', screenKey.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
        if (string.IsNullOrWhiteSpace(title))
        {
            title = bundle.Manifest.Title;
        }

        var screenBundle = new AppBundle(
            screenKey,
            bundle.Manifest.Version,
            new AppManifest(
                title,
                bundle.Manifest.Summary,
                [],
                [],
                [],
                Icon: bundle.Manifest.Icon,
                Category: string.IsNullOrWhiteSpace(bundle.Manifest.Category) ? "Experience" : bundle.Manifest.Category),
            string.Empty,
            new Dictionary<string, string>(StringComparer.Ordinal));
        var origin = new AppOrigin(bundle.Manifest.Publisher, new AppSource.Brain(bundle.Manifest.Publisher, scope), screenKey, bundle.Manifest.Version);
        _ = await AppIn(proxies, scope, screenKey).Import(screenBundle, origin).WaitAsync(ct).ConfigureAwait(true);
    }

    private async Task<AppSnapshot> ReadAppAsync(string scope, string name, CancellationToken ct)
    {
        if (services.GetService<INeuronProxies>() is not { } proxies)
        {
            return EmptySnapshot();
        }

        return await AppIn(proxies, scope, name).Read().WaitAsync(ct).ConfigureAwait(true);
    }

    private async Task DeleteAppAsync(string scope, string name, CancellationToken ct)
    {
        if (services.GetService<INeuronProxies>() is not { } proxies)
        {
            return;
        }

        await AppIn(proxies, scope, name).Delete().WaitAsync(ct).ConfigureAwait(true);
    }

    private IApp AppIn(INeuronProxies proxies, string scope, string name)
        => proxies.Get<IApp>(IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(scope), name).Neuron);

    private static AppSnapshot EmptySnapshot()
        => new("", new AppManifest("", "", [], [], []), "", new(), new(), new(), "0.0.0", default, [], []);

    private T? Resolve<T>(string scope, string type, string key) where T : class
    {
        var id = new NeuronId(new BrainId(scope), type, key);
        try
        {
            if (services.GetService<INeuronProxies>() is { } proxies)
            {
                return proxies.Get<T>(id);
            }

            return null;
        }
        catch (Exception error) when (error is InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            Warn_Optional_neuron_unavailable(logger, error, type);
            return null;
        }
    }

    private async Task SeedResonanceAsync(string scope, string experienceId, ExperienceBundle bundle, IResonanceField? explicitResonance, CancellationToken ct)
    {
        var resonance = explicitResonance ?? Resolve<IResonanceField>(scope, "ai.resonance", IResonanceField.DefaultKey);
        if (resonance is null)
        {
            return;
        }

        try
        {
            if (bundle.Expertise is not null)
            {
                _ = await resonance.ImportExperienceExpertise(bundle.Expertise, experienceAnchor: $"experience:{experienceId}", ct: ct).WaitAsync(ct).ConfigureAwait(true);
            }

            if (bundle.OwnerRules is { Length: > 0 })
            {
                var slug = NormalizeExplanationSlug(experienceId);
                var ruleIndex = 0;
                foreach (var rule in bundle.OwnerRules)
                {
                    if (string.IsNullOrWhiteSpace(rule.Subject) || string.IsNullOrWhiteSpace(rule.RuleText))
                    {
                        continue;
                    }

                    ruleIndex++;
                    _ = await resonance.Observe(
                        new KnotObservation(
                            PrimaryKnotId: $"zettel:exp-{slug}-rule-{ruleIndex}",
                            Modality: DigitalBrain.Graph.KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: $"experience:{experienceId}",
                            TiedKnotIds: [],
                            OutcomeScore: 1.15f,
                            Summary: $"{rule.Subject.Trim()}: {rule.RuleText.Trim()}"),
                        ct).WaitAsync(ct).ConfigureAwait(true);
                }
            }

            if (bundle.Scripts is { Length: > 0 })
            {
                _ = await resonance.SyncMountedSkills(ct).WaitAsync(ct).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Resonance_field_neuron_is_optional_i(logger, error);
        }
    }

    private async Task InhibitResonanceAsync(string scope, string experienceId, IReadOnlyCollection<string> scriptIds, IResonanceField? explicitResonance, CancellationToken ct)
    {
        var resonance = explicitResonance ?? Resolve<IResonanceField>(scope, "ai.resonance", IResonanceField.DefaultKey);
        if (resonance is null)
        {
            return;
        }

        try
        {
            var slug = NormalizeExplanationSlug(experienceId);
            var candidateKnots = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 1; i <= 8; i++)
            {
                candidateKnots.Add($"zettel:exp-{slug}-rule-{i}");
            }

            foreach (var scriptId in scriptIds)
            {
                if (!string.IsNullOrWhiteSpace(scriptId))
                {
                    candidateKnots.Add($"skill:{scriptId.Trim()}");
                }
            }

            if (candidateKnots.Count > 0)
            {
                _ = await resonance.Inhibit(
                    new KnotInhibition(
                        TriggerKnotId: $"experience:uninstall:{slug}",
                        RetiredKnotIds: [.. candidateKnots],
                        Weight: -1.0f,
                        Reason: $"Experience '{experienceId}' uninstalled."),
                    ct).WaitAsync(ct).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Resonance_field_neuron_is_optional_i_1(logger, error);
        }
    }

    internal static string MatchFeatureForScript(ExperienceFeatureFile[]? features, string scriptId)
    {
        if (features is not { Length: > 0 })
        {
            return string.Empty;
        }

        var baseName = scriptId.Contains('/', StringComparison.Ordinal)
            ? scriptId[(scriptId.LastIndexOf('/') + 1)..]
            : scriptId;
        var expectedFile = baseName + ".feature";
        var exact = Array.Find(features, f =>
            string.Equals(Path.GetFileName(f.Path), expectedFile, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Path, expectedFile, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact.Content ?? string.Empty;
        }

        var partial = Array.Find(features, f =>
            Path.GetFileNameWithoutExtension(f.Path).Contains(baseName, StringComparison.OrdinalIgnoreCase));
        if (partial is not null)
        {
            return partial.Content ?? string.Empty;
        }

        return features[0].Content ?? string.Empty;
    }

    private static string NormalizeExplanationSlug(string experienceId)
    {
        var raw = experienceId.Trim().ToLowerInvariant();
        var sb = new System.Text.StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        }

        return sb.ToString().Trim('-');
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional runtime port unavailable while projecting {Port}.")]
    private static partial void Warn_Optional_neuron_unavailable(ILogger logger, Exception error, string port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skill registry neuron is optional in minimal test hosts.")]
    private static partial void Warn_Skill_registry_neuron_is_optional_in(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to unmount script during Experience install rollback.")]
    private static partial void Warn_Failed_to_unmount_script_during_Expe(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Memory neuron is optional in minimal test hosts.")]
    private static partial void Warn_Memory_neuron_is_optional_in_minimal(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Resonance field neuron is optional in minimal test hosts during Experience install.")]
    private static partial void Warn_Resonance_field_neuron_is_optional_i(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Resonance field neuron is optional in minimal test hosts during Experience uninstall.")]
    private static partial void Warn_Resonance_field_neuron_is_optional_i_1(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Feature projection failed for app '{App}'.")]
    private static partial void Warn_Feature_projection_failed(ILogger logger, Exception error, string app);
}
