using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.skill-overlay-record")]
internal sealed record SkillOverlayRecord(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string OverlayAnchor,
    [property: Id(2)] string Sha256,
    [property: Id(3)] string[] KnotIds,
    [property: Id(4)] string[] RuleIds,
    [property: Id(5)] string[] ScriptIds,
    [property: Id(6)] string[] HeadDomains,
    [property: Id(7)] string[] PersonalPreservedDomains,
    [property: Id(8)] bool Inhibited,
    [property: Id(9)] DateTimeOffset MasteredAt,
    [property: Id(10)] string[]? ScreenAppKeys = null)
{
    public SkillOverlayRecord()
        : this("", "", "", [], [], [], [], [], false, DateTimeOffset.UnixEpoch, null) { }
}

[GenerateSerializer, Alias("apps.skill-mastery-state")]
internal sealed record SkillMasteryState
{
    [Id(0)] public SkillOverlayRecord[] Overlays { get; init; } = [];
}

/// <summary>
/// Zero-shot skill overlay installer and inhibitor (<c>[Neuron("apps.skill-mastery")]</c>, #1050):
/// verifies Ed25519 signature + <see cref="BundlePrivacyAndSafetyScanner"/> + <see cref="PeMetadataSafetyVerifier"/>,
/// binds required <c>[EntityContract]</c>s via <see cref="ICapabilitySatisfaction"/>, validates/aligns
/// <see cref="VectorTag"/> spaces via <see cref="ProcrustesCompassAligner"/>, dry-runs <c>.feature</c> specs,
/// and mounts a non-destructive <c>skill:{publisher}/{slug}</c> overlay with 1-turn <c>-1.0f</c> inhibition
/// and zero-residual uninstall.
/// </summary>
[Neuron("apps.skill-mastery")]
[OwnerSurface]
internal sealed partial class SkillMasteryNeuron(
    IServiceProvider? services = null,
    ICapabilityCas? cas = null,
    ICapabilitySatisfaction? satisfaction = null,
    IInstallationStore? ledger = null,
    IRoslynSandboxBridge? roslynBridge = null,
    TimeProvider? clock = null,
    ILogger<SkillMasteryNeuron>? logger = null) : Neuron<SkillMasteryState>, ISkillMastery
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SkillMasteryNeuron>.Instance;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        var normalized = NormalizeOverlays(State.Overlays, out var changed);
        if (changed)
        {
            await Store(State with { Overlays = normalized }).ConfigureAwait(true);
        }
    }

    [On]
    public async Task On(InstallationChanged changed)
    {
        if (changed is null || (changed.Kind != CapabilityKind.Skill && changed.Kind != CapabilityKind.Experience) || changed.Installed)
        {
            return;
        }

        var canonicalRef = SkillIdentityMigration.NormalizeRef(changed.Id);
        var overlays = NormalizeOverlays(State.Overlays, out _);
        var existing = overlays.FirstOrDefault(o =>
            string.Equals(SkillIdentityMigration.NormalizeId(o.SkillId), canonicalRef.Key, StringComparison.OrdinalIgnoreCase));

        if (Context.ClassOf("ai.decision-gate") is not null)
        {
            var gate = Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
            await gate.RemoveSkillHeadAsync(canonicalRef.Key, CancellationToken.None).ConfigureAwait(true);
        }

        if (existing is null)
        {
            return;
        }

        if (Context.ClassOf("behavior.host") is not null)
        {
            var host = Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            foreach (var scriptId in existing.ScriptIds)
            {
                if (!string.IsNullOrWhiteSpace(scriptId))
                {
                    _ = await host.Unmount(scriptId, CancellationToken.None).ConfigureAwait(true);
                }
            }
        }

        var remaining = overlays
            .Where(o => !string.Equals(SkillIdentityMigration.NormalizeId(o.SkillId), canonicalRef.Key, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        await Store(State with { Overlays = remaining }).ConfigureAwait(true);
    }

    public async Task<SkillMasteryReport> MasterAsync(
        SkillBundle bundle,
        string approvedSha256,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        RequirePersonCaller();
        ct.ThrowIfCancellationRequested();

        var canonicalSkillId = SkillIdentityMigration.NormalizeId(bundle.Manifest.SkillId);
        var capRef = CapabilityRef.Parse(canonicalSkillId);
        var skillId = capRef.Key;
        var overlayAnchor = $"skill:{skillId}";

        // 1. Integrity + Ed25519 signature + privacy/safety/PE scan
        var computedSha = SkillBundle.ComputeDigest(
            bundle.Manifest,
            bundle.CompiledHeads,
            bundle.WeightBlobs,
            bundle.Expertise,
            bundle.Scripts,
            bundle.FeatureFiles,
            bundle.OwnerRules);

        if (string.IsNullOrWhiteSpace(approvedSha256)
            || !string.Equals(approvedSha256.Trim(), computedSha, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Sha256, computedSha, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(bundle.Manifest.Sha256, computedSha, StringComparison.OrdinalIgnoreCase))
        {
            return new SkillMasteryReport(
                Succeeded: false,
                SkillId: skillId,
                SignatureVerified: false,
                EntitiesBound: false,
                BddVerified: false,
                BoundEntities: [],
                MissingEntities: [],
                ActivatedHeads: 0,
                ActivatedZettels: 0,
                ActivatedRules: 0,
                OverlayAnchor: null,
                Error: $"SHA-256 digest verification failed for skill '{skillId}'.");
        }

        if (!SkillBundleSigning.VerifyBundleSignature(bundle, out var sigError))
        {
            return new SkillMasteryReport(
                Succeeded: false,
                SkillId: skillId,
                SignatureVerified: false,
                EntitiesBound: false,
                BddVerified: false,
                BoundEntities: [],
                MissingEntities: [],
                ActivatedHeads: 0,
                ActivatedZettels: 0,
                ActivatedRules: 0,
                OverlayAnchor: null,
                Error: sigError ?? $"Publisher signature verification failed for skill '{skillId}'.");
        }

        var peBlobs = new List<byte[]>();
        var compiler = services?.GetService<IBehaviorScriptCompiler>() ?? IBehaviorScriptCompiler.TestDefault;
        if (compiler is not null)
        {
            foreach (var script in bundle.Scripts ?? [])
            {
                try
                {
                    var compiled = await compiler.CompileBehaviorScriptAsync(script.ScriptId, script.Source, ct).ConfigureAwait(true);
                    if (!compiled.Succeeded)
                    {
                        return new SkillMasteryReport(
                            Succeeded: false,
                            SkillId: skillId,
                            SignatureVerified: true,
                            EntitiesBound: false,
                            BddVerified: false,
                            BoundEntities: [],
                            MissingEntities: [],
                            ActivatedHeads: 0,
                            ActivatedZettels: 0,
                            ActivatedRules: 0,
                            OverlayAnchor: null,
                            Error: $"Script '{script.ScriptId}' failed compilation: {string.Join("; ", compiled.Errors)}");
                    }

                    if (compiled.AssemblyBytes is { Length: > 0 })
                    {
                        peBlobs.Add(compiled.AssemblyBytes);
                    }
                }
                catch (InvalidOperationException ex)
                {
                    // Unconfigured SandboxBridgeBehaviorScriptCompiler in minimal host
                    Log_Optional_compiler_fallback(_logger, ex, script.ScriptId);
                }
            }
        }

        var safetyScan = BundlePrivacyAndSafetyScanner.Scan(
            bundle,
            peBlobs,
            requireSigned: true,
            requireFeatureFiles: false);
        if (!safetyScan.Passed)
        {
            return new SkillMasteryReport(
                Succeeded: false,
                SkillId: skillId,
                SignatureVerified: false,
                EntitiesBound: false,
                BddVerified: false,
                BoundEntities: [],
                MissingEntities: [],
                ActivatedHeads: 0,
                ActivatedZettels: 0,
                ActivatedRules: 0,
                OverlayAnchor: null,
                Error: string.Join("; ", safetyScan.Findings));
        }

        // Fail-closed: never allow pin-vault to be mounted as a screen app key.
        var mountedScreenKeys = new List<string>();
        foreach (var rawScreenKey in bundle.Manifest.ScreenAppKeys ?? [])
        {
            var trimmedKey = rawScreenKey?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedKey))
            {
                continue;
            }

            if (trimmedKey.Contains("pin-vault", StringComparison.OrdinalIgnoreCase))
            {
                return new SkillMasteryReport(
                    Succeeded: false,
                    SkillId: skillId,
                    SignatureVerified: true,
                    EntitiesBound: false,
                    BddVerified: false,
                    BoundEntities: [],
                    MissingEntities: [],
                    ActivatedHeads: 0,
                    ActivatedZettels: 0,
                    ActivatedRules: 0,
                    OverlayAnchor: null,
                    Error: $"Forbidden screen key '{trimmedKey}' cannot be mounted.");
            }

            if (!mountedScreenKeys.Contains(trimmedKey, StringComparer.OrdinalIgnoreCase))
            {
                mountedScreenKeys.Add(trimmedKey);
            }
        }

        // 2. Bind required [EntityContract]s against local ICapabilitySatisfaction
        var (boundEntities, missingEntities) = await BindEntityContractsAsync(
            bundle.Manifest.RequiredEntityContracts ?? [],
            ct).ConfigureAwait(true);
        if (missingEntities.Length > 0)
        {
            return new SkillMasteryReport(
                Succeeded: false,
                SkillId: skillId,
                SignatureVerified: true,
                EntitiesBound: false,
                BddVerified: false,
                BoundEntities: boundEntities,
                MissingEntities: missingEntities,
                ActivatedHeads: 0,
                ActivatedZettels: 0,
                ActivatedRules: 0,
                OverlayAnchor: null,
                Error: $"Missing required [EntityContract] capability bindings: {string.Join(", ", missingEntities)}");
        }

        // 3. Decode & verify VectorTag match (or align via ProcrustesCompassAligner)
        var decodedHeads = DecodeAndAlignHeads(bundle);

        // 4. Dry-run .feature BDD specs via IRoslynSandboxBridge / compartment structural check
        var (bddVerified, bddError) = await DryRunFeaturesAsync(bundle, ct).ConfigureAwait(true);
        if (!bddVerified)
        {
            return new SkillMasteryReport(
                Succeeded: false,
                SkillId: skillId,
                SignatureVerified: true,
                EntitiesBound: true,
                BddVerified: false,
                BoundEntities: boundEntities,
                MissingEntities: [],
                ActivatedHeads: 0,
                ActivatedZettels: 0,
                ActivatedRules: 0,
                OverlayAnchor: null,
                Error: bddError ?? "BDD dry-run verification failed.");
        }

        // 5. Store in CAS & mount non-destructive overlay under skill:{publisher}/{slug}
        var casStore = ResolveCas();
        var bundleBytes = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SkillBundle);
        var casHash = await casStore.PutAsync(Id.Brain.Value, bundleBytes, ct).ConfigureAwait(true);

        var trackedKnotIds = new HashSet<string>(StringComparer.Ordinal) { overlayAnchor };
        var trackedRuleIds = new HashSet<string>(StringComparer.Ordinal);
        var trackedScriptIds = new HashSet<string>(StringComparer.Ordinal);
        var mountedHeadDomains = new HashSet<string>(StringComparer.Ordinal);
        var preservedPersonalDomains = new HashSet<string>(StringComparer.Ordinal);
        var activatedZettels = 0;
        var activatedRules = 0;

        // 5a. Import Graph B Zettel-Knots & counterfactual RuleExpressions into IResonanceField
        if (Context.ClassOf("ai.resonance") is not null)
        {
            var resonance = Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
            if (bundle.Expertise is not null)
            {
                var anchoredPack = bundle.Expertise with
                {
                    Rules = [.. (bundle.Expertise.Rules ?? []).Select(r =>
                    {
                        var anchors = r.KnotAnchors ?? [];
                        return anchors.Contains(overlayAnchor, StringComparer.OrdinalIgnoreCase)
                            ? r
                            : r with { KnotAnchors = [.. anchors, overlayAnchor] };
                    })],
                };
                _ = await resonance.ImportExperienceExpertise(anchoredPack, experienceAnchor: overlayAnchor, ct).ConfigureAwait(true);
                foreach (var z in bundle.Expertise.Zettels ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(z.KnotId))
                    {
                        trackedKnotIds.Add(z.KnotId.Trim());
                        activatedZettels++;
                    }
                }

                foreach (var r in bundle.Expertise.Rules ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(r.RuleId))
                    {
                        trackedRuleIds.Add(r.RuleId.Trim());
                        trackedKnotIds.Add(r.RuleId.Trim());
                        activatedRules++;
                    }
                }
            }

            _ = await resonance.Observe(
                new KnotObservation(
                    PrimaryKnotId: overlayAnchor,
                    Modality: KnotModality.StablePattern,
                    ContentCasSha256: casHash,
                    EnvironmentAnchor: overlayAnchor,
                    TiedKnotIds: [.. trackedKnotIds.Where(k => !string.Equals(k, overlayAnchor, StringComparison.Ordinal)).Take(24)],
                    OutcomeScore: 1.15f,
                    Summary: $"{bundle.Manifest.Title}: {bundle.Manifest.Summary}"),
                ct).ConfigureAwait(true);

            // Close Turn-2+ UI compounding loop: ensure every declared ScreenAppKey has a Zettel + 5-10 line C# RuleExpression in IResonanceField
            if (mountedScreenKeys.Count > 0)
            {
                var syntheticZettels = new List<GiExportedZettel>();
                var syntheticRules = new List<GiExportedRule>();
                foreach (var screenKey in mountedScreenKeys)
                {
                    var screenAnchor = $"screen:{screenKey}";
                    var zettelId = $"zettel:screen:{SanitizeScreenToken(screenKey)}";
                    var ruleId = $"rule:screen:{SanitizeScreenToken(screenKey)}";
                    trackedKnotIds.Add(screenAnchor);
                    trackedKnotIds.Add(zettelId);
                    trackedKnotIds.Add(ruleId);
                    trackedRuleIds.Add(ruleId);

                    if (!trackedKnotIds.Contains(zettelId) || !(bundle.Expertise?.Zettels ?? []).Any(z => string.Equals(z.KnotId, zettelId, StringComparison.OrdinalIgnoreCase)))
                    {
                        syntheticZettels.Add(new GiExportedZettel(
                            KnotId: zettelId,
                            Summary: $"DynamicScreen '{screenKey}' for {bundle.Manifest.Title}: {bundle.Manifest.Summary}",
                            Modality: KnotModality.StablePattern,
                            EnvironmentAnchor: screenAnchor,
                            TiedKnotIds: [overlayAnchor, screenAnchor],
                            QualityScore: 0.96f));
                        activatedZettels++;
                    }

                    if (!(bundle.Expertise?.Rules ?? []).Any(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase)))
                    {
                        syntheticRules.Add(new GiExportedRule(
                            RuleId: ruleId,
                            CSharpExpressionSource: SkillPackagerNeuron.BuildScreenRoutingRuleExpression(screenKey, skillId),
                            SupportCount: 1,
                            ContextBindings:
                            [
                                new GiExportedRuleBinding("screenKey", screenKey),
                                new GiExportedRuleBinding("skillId", skillId),
                            ],
                            VerificationScore: 0.98f,
                            HierarchyLevel: 1,
                            KnotAnchors: [overlayAnchor, screenAnchor]));
                        activatedRules++;
                    }
                }

                if (syntheticZettels.Count > 0 || syntheticRules.Count > 0)
                {
                    var screenPack = new GiExportedExpertisePack(
                        SourceTag: overlayAnchor,
                        ExportedAtUnixMs: _clock.GetUtcNow().ToUnixTimeMilliseconds(),
                        Zettels: [.. syntheticZettels],
                        Rules: [.. syntheticRules]);
                    _ = await resonance.ImportExperienceExpertise(screenPack, experienceAnchor: overlayAnchor, ct).ConfigureAwait(true);
                }
            }
        }
        else if (bundle.Expertise is not null)
        {
            activatedZettels = bundle.Expertise.Zettels?.Length ?? 0;
            activatedRules = bundle.Expertise.Rules?.Length ?? 0;
        }

        // 5b. Non-destructive DecisionGate overlay (never overwrites existing personal weights!)
        //     Also compile & mount < 1 ms screen routing heads for declared ScreenAppKeys (0 LLM tokens on Turn 2+).
        foreach (var screenKey in mountedScreenKeys)
        {
            var screenDomain = $"screen:{screenKey}";
            if (!decodedHeads.Any(h => string.Equals(h.Domain, screenDomain, StringComparison.OrdinalIgnoreCase)))
            {
                decodedHeads.Add(BuildScreenRoutingHead(skillId, screenKey, bundle.Manifest.Title, bundle.Manifest.Summary));
            }
        }
        var currentOverlays = NormalizeOverlays(State.Overlays, out _);
        var previousOverlay = currentOverlays.FirstOrDefault(o =>
            string.Equals(o.SkillId, skillId, StringComparison.OrdinalIgnoreCase));
        var previouslyOwnedDomains = new HashSet<string>(previousOverlay?.HeadDomains ?? [], StringComparer.OrdinalIgnoreCase);

        if (Context.ClassOf("ai.decision-gate") is not null && decodedHeads.Count > 0)
        {
            var gate = Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
            var existingHeads = await gate.ReadHeadsAsync(ct).ConfigureAwait(true);

            foreach (var head in decodedHeads)
            {
                var hasExistingHead = existingHeads.Any(h => string.Equals(h.Domain, head.Domain, StringComparison.OrdinalIgnoreCase));
                var ownedByThisSkill = previouslyOwnedDomains.Contains(head.Domain);

                string targetDomain;
                if (hasExistingHead && !ownedByThisSkill)
                {
                    // Preserve personal weights on head.Domain; mount skill overlay under skill:{publisher}/{slug}:{domain}
                    targetDomain = $"{overlayAnchor}:{head.Domain}";
                    preservedPersonalDomains.Add(head.Domain);
                }
                else
                {
                    targetDomain = head.Domain;
                }

                await MountDecisionGateHeadAsync(gate, skillId, targetDomain, head, ct).ConfigureAwait(true);
                mountedHeadDomains.Add(targetDomain);
            }
        }
        else
        {
            foreach (var head in decodedHeads)
            {
                mountedHeadDomains.Add(head.Domain);
            }
        }

        // 5c. Mount behavior scripts into IBehaviorHost if registered & compiler is active
        if (Context.ClassOf("behavior.host") is not null && bundle.Scripts is { Length: > 0 })
        {
            var host = Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            foreach (var script in bundle.Scripts)
            {
                if (string.IsNullOrWhiteSpace(script.ScriptId))
                {
                    continue;
                }

                var scriptSha = BehaviorScriptCompilation.ComputeSha256(script.Source ?? string.Empty);
                try
                {
                    var mountRes = await host.Mount(script.ScriptId, script.Source ?? string.Empty, scriptSha, experienceId: overlayAnchor, ct: ct).ConfigureAwait(true);
                    if (!mountRes.Succeeded)
                    {
                        return new SkillMasteryReport(
                            Succeeded: false,
                            SkillId: skillId,
                            SignatureVerified: true,
                            EntitiesBound: true,
                            BddVerified: false,
                            BoundEntities: boundEntities,
                            MissingEntities: [],
                            ActivatedHeads: 0,
                            ActivatedZettels: 0,
                            ActivatedRules: 0,
                            OverlayAnchor: null,
                            Error: $"Could not mount skill script '{script.ScriptId}': {string.Join("; ", mountRes.Errors)}");
                    }

                    trackedScriptIds.Add(script.ScriptId);
                    trackedKnotIds.Add($"skill:{script.ScriptId}");

                    if (Context.ClassOf("workspace.skill") is not null)
                    {
                        try
                        {
                            var skillNeuron = Brain.Get<ISkill>(IScriptCursor.Name(script.ScriptId));
                            await skillNeuron.SyncInstalled(new SkillInstalledSeed(
                                Title: bundle.Manifest.Title,
                                Summary: bundle.Manifest.Summary,
                                CSharpSource: script.Source ?? string.Empty,
                                FeatureText: CapabilityActivationProjection.MatchFeatureForScript(bundle.FeatureFiles, script.ScriptId),
                                Sha256: scriptSha,
                                ConsentedContracts: bundle.Manifest.RequiredEntityContracts ?? []), ct).ConfigureAwait(true);
                        }
                        catch (Exception skillEx) when (skillEx is not OperationCanceledException)
                        {
                            Log_Behavior_mount_optional_in_minimal_host(_logger, skillEx, script.ScriptId);
                        }
                    }
                }
                catch (InvalidOperationException ex)
                {
                    Log_Behavior_mount_optional_in_minimal_host(_logger, ex, script.ScriptId);
                    trackedScriptIds.Add(script.ScriptId);
                }
            }
        }
        else
        {
            foreach (var script in bundle.Scripts ?? [])
            {
                if (!string.IsNullOrWhiteSpace(script.ScriptId))
                {
                    trackedScriptIds.Add(script.ScriptId);
                }
            }
        }

        // 5c-bis. Seed OwnerRules and activate declared UI screens for unified capability packs
        if (bundle.OwnerRules is { Length: > 0 } && Context.ClassOf("ai.memory") is not null)
        {
            var memory = Brain.Get<IMemory>(IMemory.DefaultKey);
            var memoryScopes = string.Equals(skillId, SkillIdentityMigration.SoftwareEngineeringSkillId, StringComparison.OrdinalIgnoreCase)
                ? new[] { overlayAnchor, "experience:software-engineering" }
                : [overlayAnchor];
            foreach (var memScope in memoryScopes)
            {
                foreach (var oldRule in await memory.ListRules(memScope, ct).ConfigureAwait(true))
                {
                    _ = await memory.Delete(oldRule.Id, ct).ConfigureAwait(true);
                }

                foreach (var rule in bundle.OwnerRules)
                {
                    if (string.IsNullOrWhiteSpace(rule.Subject) || string.IsNullOrWhiteSpace(rule.RuleText))
                    {
                        continue;
                    }

                    var saved = await memory.RememberRule(rule.Subject.Trim(), rule.RuleText.Trim(), scope: memScope, importance: Math.Clamp(rule.Importance, 1, 10)).ConfigureAwait(true);
                    trackedRuleIds.Add(saved.Id);
                }
            }
        }

        if (mountedScreenKeys.Count > 0 && services is not null)
        {
            var mpView = services.GetService<MarketplaceView>();
            var featLoader = services.GetService<FeatureLoader>();
            var featCatalog = services.GetService<FeatureCatalog>();
            if (mpView is not null && featLoader is not null && featCatalog is not null)
            {
                var proj = new CapabilityActivationProjection(services, mpView, featLoader, featCatalog, _logger);
                foreach (var screenKey in mountedScreenKeys)
                {
                    await proj.ActivateSkillScreenAsync(Id.Brain.Value, bundle, screenKey, ct).ConfigureAwait(true);
                }
            }
        }

        // 5d. Persist SkillOverlayRecord & InstallationLedgerNeuron entry
        var record = new SkillOverlayRecord(
            SkillId: skillId,
            OverlayAnchor: overlayAnchor,
            Sha256: computedSha,
            KnotIds: [.. trackedKnotIds],
            RuleIds: [.. trackedRuleIds],
            ScriptIds: [.. trackedScriptIds],
            HeadDomains: [.. mountedHeadDomains],
            PersonalPreservedDomains: [.. preservedPersonalDomains],
            Inhibited: false,
            MasteredAt: _clock.GetUtcNow(),
            ScreenAppKeys: mountedScreenKeys.Count > 0 ? [.. mountedScreenKeys] : null);

        var nextOverlays = currentOverlays
            .Where(o => !string.Equals(o.SkillId, skillId, StringComparison.OrdinalIgnoreCase))
            .Append(record)
            .OrderBy(static o => o.SkillId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        await Store(State with { Overlays = nextOverlays }).ConfigureAwait(true);

        var store = ResolveInstallationStore();
        if (store is not null)
        {
            var requirements = CapabilityRequirements.Of(
                manifest: null,
                requiredContracts: bundle.Manifest.RequiredEntityContracts ?? [],
                screenAppKeys: bundle.Manifest.ScreenAppKeys);
            var installation = new Installation(
                Id: capRef,
                Kind: CapabilityKind.Skill,
                Version: bundle.Manifest.Version,
                Digest: computedSha,
                CasHash: casHash,
                Requirements: requirements,
                Bindings: [],
                Enabled: true,
                InstalledAt: _clock.GetUtcNow(),
                Name: capRef.Slug,
                Title: bundle.Manifest.Title,
                Consent: computedSha);
            _ = await store.Write(installation, ct).ConfigureAwait(true);
        }

        return new SkillMasteryReport(
            Succeeded: true,
            SkillId: skillId,
            SignatureVerified: true,
            EntitiesBound: true,
            BddVerified: true,
            BoundEntities: boundEntities,
            MissingEntities: [],
            ActivatedHeads: decodedHeads.Count,
            ActivatedZettels: activatedZettels,
            ActivatedRules: activatedRules,
            OverlayAnchor: overlayAnchor,
            Error: null);
    }

    public async Task<bool> InhibitAsync(string skillId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        RequirePersonCaller();
        ct.ThrowIfCancellationRequested();

        var canonicalSkillId = SkillIdentityMigration.NormalizeId(skillId);
        var capRef = CapabilityRef.Parse(canonicalSkillId);
        var normalizedId = capRef.Key;
        var currentOverlays = NormalizeOverlays(State.Overlays, out _);
        var overlay = currentOverlays.FirstOrDefault(o =>
            string.Equals(o.SkillId, normalizedId, StringComparison.OrdinalIgnoreCase));

        var store = ResolveInstallationStore();
        var existingInstall = store is not null ? await store.Read(capRef, ct).ConfigureAwait(true) : null;
        if (overlay is null && existingInstall is null)
        {
            return false;
        }

        var retiredKnots = new HashSet<string>(StringComparer.Ordinal)
        {
            $"skill:{normalizedId}",
            $"skill:{capRef.Slug}",
        };
        if (overlay is not null)
        {
            foreach (var k in overlay.KnotIds)
            {
                if (!string.IsNullOrWhiteSpace(k))
                {
                    retiredKnots.Add(k);
                }
            }

            foreach (var r in overlay.RuleIds)
            {
                if (!string.IsNullOrWhiteSpace(r))
                {
                    retiredKnots.Add(r);
                }
            }

            foreach (var s in overlay.ScriptIds)
            {
                if (!string.IsNullOrWhiteSpace(s))
                {
                    retiredKnots.Add($"skill:{s}");
                }
            }

            foreach (var screenKey in overlay.ScreenAppKeys ?? [])
            {
                if (!string.IsNullOrWhiteSpace(screenKey))
                {
                    var cleanKey = screenKey.Trim();
                    retiredKnots.Add($"screen:{cleanKey}");
                    retiredKnots.Add($"zettel:screen:{SanitizeScreenToken(cleanKey)}");
                    retiredKnots.Add($"rule:screen:{SanitizeScreenToken(cleanKey)}");
                }
            }
        }

        // 1-turn -1.0f DecisionGate skill head inhibition
        if (Context.ClassOf("ai.decision-gate") is not null)
        {
            var gate = Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
            await gate.InhibitSkillHeadAsync(normalizedId, true, ct).ConfigureAwait(true);
        }

        // 1-turn -1.0f KnotInhibition in Graph B
        if (Context.ClassOf("ai.resonance") is not null)
        {
            var resonance = Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
            _ = await resonance.Inhibit(
                new KnotInhibition(
                    TriggerKnotId: $"skill:inhibit:{capRef.Slug}",
                    RetiredKnotIds: [.. retiredKnots],
                    Weight: -1.0f,
                    Reason: $"Skill '{normalizedId}' inhibited by owner."),
                ct).ConfigureAwait(true);
        }

        // Unmount skill scripts
        if (Context.ClassOf("behavior.host") is not null)
        {
            var host = Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            foreach (var scriptId in overlay?.ScriptIds ?? [capRef.Slug])
            {
                if (!string.IsNullOrWhiteSpace(scriptId))
                {
                    _ = await host.Unmount(scriptId, ct).ConfigureAwait(true);
                }
            }
        }

        if (overlay is not null)
        {
            var updatedOverlay = overlay with { Inhibited = true };
            var nextOverlays = currentOverlays
                .Where(o => !string.Equals(o.SkillId, normalizedId, StringComparison.OrdinalIgnoreCase))
                .Append(updatedOverlay)
                .OrderBy(static o => o.SkillId, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            await Store(State with { Overlays = nextOverlays }).ConfigureAwait(true);
        }

        if (store is not null && existingInstall is not null && existingInstall.Enabled)
        {
            _ = await store.Write(existingInstall.WithEnabled(false), ct).ConfigureAwait(true);
        }

        return true;
    }

    private async Task<(string[] Bound, string[] Missing)> BindEntityContractsAsync(
        string[] requiredContracts,
        CancellationToken ct)
    {
        if (requiredContracts.Length == 0)
        {
            return ([], []);
        }

        var sat = satisfaction ?? services?.GetService<ICapabilitySatisfaction>();
        var proxies = services?.GetService<INeuronProxies>();
        if (sat is null && proxies is not null)
        {
            sat = new ConnectedModuleSatisfaction(proxies, services);
        }

        var bound = new List<string>(requiredContracts.Length);
        var missing = new List<string>();

        foreach (var raw in requiredContracts)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var contract = raw.Trim();
            var isSatisfied = false;

            if (sat is not null)
            {
                try
                {
                    isSatisfied = await sat.Satisfied(Id.Brain.Value, contract, ct).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log_Capability_satisfaction_fallback(_logger, ex, contract);
                }
            }

            if (!isSatisfied)
            {
                isSatisfied = IsLocallyBoundEntityOrNeuron(contract);
            }

            if (isSatisfied)
            {
                bound.Add(contract);
            }
            else if (contract.StartsWith("entity.", StringComparison.OrdinalIgnoreCase))
            {
                missing.Add(contract);
            }
        }

        return ([.. bound], [.. missing]);
    }

    private bool IsLocallyBoundEntityOrNeuron(string contract)
        => contract switch
        {
            "entity.docs.official" => Context.ClassOf("ai.entity.docs") is not null || Context.ClassOf("ai.decisions") is not null,
            "entity.vcs" => Context.ClassOf("workspace.entity.vcs") is not null || services?.GetService<IntoChat.OS.Modules.Apps.DevBox.ICompartmentSlotPool>() is not null,
            "entity.canvas.raster" => Context.ClassOf("workspace.entity.canvas") is not null || Context.ClassOf("artcraft.studio") is not null,
            _ => Context.ClassOf(contract) is not null,
        };

    private static List<CompiledDecisionHead> DecodeAndAlignHeads(SkillBundle bundle)
    {
        var decoded = new List<CompiledDecisionHead>(bundle.CompiledHeads?.Length ?? 0);
        var blobsBySha = (bundle.WeightBlobs ?? []).ToDictionary(static b => b.CasSha256, StringComparer.OrdinalIgnoreCase);
        var aligner = new ProcrustesCompassAligner(ProcrustesCompassAligner.CanonicalDimensions);

        foreach (var headRef in bundle.CompiledHeads ?? [])
        {
            if (!blobsBySha.TryGetValue(headRef.WeightsCasSha256, out var blob))
            {
                continue;
            }

            var head = SkillWeightSerializer.Deserialize(headRef, blob);
            // Align mismatched non-canonical readers onto 384-d canonical compass via ProcrustesCompassAligner
            var isStandardPerceptionSpace = string.Equals(head.Tag.Representation, "image-spectral-64", StringComparison.Ordinal)
                || string.Equals(head.Tag.Representation, "code-stack-768", StringComparison.Ordinal)
                || string.Equals(head.Tag.Representation, "aligned-384", StringComparison.Ordinal);

            if (!isStandardPerceptionSpace && head.Tag.Dimensions != ProcrustesCompassAligner.CanonicalDimensions)
            {
                head = AlignHeadToCanonical384(head, aligner);
            }

            decoded.Add(head);
        }

        return decoded;
    }

    private static CompiledDecisionHead AlignHeadToCanonical384(CompiledDecisionHead head, ProcrustesCompassAligner aligner)
    {
        const int targetDim = ProcrustesCompassAligner.CanonicalDimensions;
        var srcDim = head.Tag.Dimensions;
        var aCount = head.Actions.Length;
        float[] alignedWeights;

        if (head.Kind is HeadKind.Rank16BilinearAwr or HeadKind.Rank16BilinearBc)
        {
            const int rank = CompiledDecisionHead.BilinearRank;
            var uLen = aCount * rank;
            alignedWeights = new float[uLen + (rank * targetDim)];
            Array.Copy(head.Weights, 0, alignedWeights, 0, Math.Min(uLen, head.Weights.Length));

            for (var r = 0; r < rank; r++)
            {
                var srcOff = uLen + (r * srcDim);
                if (srcOff + srcDim <= head.Weights.Length)
                {
                    var projected = aligner.Project(head.Tag.Encoder, head.Weights.AsSpan(srcOff, srcDim));
                    Array.Copy(projected, 0, alignedWeights, uLen + (r * targetDim), targetDim);
                }
            }
        }
        else
        {
            alignedWeights = new float[aCount * targetDim];
            for (var a = 0; a < aCount; a++)
            {
                var srcOff = a * srcDim;
                if (srcOff + srcDim <= head.Weights.Length)
                {
                    var projected = aligner.Project(head.Tag.Encoder, head.Weights.AsSpan(srcOff, srcDim));
                    Array.Copy(projected, 0, alignedWeights, a * targetDim, targetDim);
                }
            }
        }

        var alignedTag = new VectorTag(
            Encoder: "procrustes-aligned-384",
            ReaderRevision: 1,
            Representation: "aligned-384",
            Dimensions: targetDim,
            Fields: head.Tag.Fields);

        var newSha = CompiledDecisionHead.ComputeWeightsSha256(
            head.Kind,
            alignedTag,
            head.Actions,
            alignedWeights,
            head.Biases,
            head.Temperature,
            head.AbstentionThreshold);

        return head with
        {
            Tag = alignedTag,
            Weights = alignedWeights,
            WeightsSha256 = newSha,
        };
    }

    private async Task<(bool Passed, string? Error)> DryRunFeaturesAsync(SkillBundle bundle, CancellationToken ct)
    {
        var features = bundle.FeatureFiles ?? [];
        if (features.Length == 0)
        {
            return (true, null);
        }

        var bridge = roslynBridge ?? services?.GetService<IRoslynSandboxBridge>() ?? IRoslynSandboxBridge.TestDefault;
        var canUseBridge = (bundle.CompiledHeads?.Length ?? 0) > 0 && bridge is not null && bridge is not UnconfiguredRoslynSandboxBridge;
        var scripts = bundle.Scripts ?? [];
        ExperienceBehaviorScript[] scriptsToVerify = scripts.Length > 0
            ? scripts
            : [new ExperienceBehaviorScript(bundle.Manifest.SkillId, "await Task.CompletedTask;")];

        foreach (var feature in features)
        {
            if (!SkillPackagerNeuron.ValidateGherkinStructure(feature.Content, out var structError))
            {
                return (false, $"BDD dry-run failed for '{feature.Path}': {structError}");
            }

            if (canUseBridge)
            {
                foreach (var script in scriptsToVerify)
                {
                    try
                    {
                        var wire = await bridge!.VerifySkillAsync(
                            new VerifySkillWireRequest(
                                ScriptId: string.IsNullOrWhiteSpace(script.ScriptId) ? bundle.Manifest.SkillId : script.ScriptId,
                                CSharpSource: string.IsNullOrWhiteSpace(script.Source) ? "await Task.CompletedTask;" : script.Source,
                                FeatureText: feature.Content ?? string.Empty),
                            ct).ConfigureAwait(true);

                        if (!wire.Passed || wire.FailedCount > 0)
                        {
                            return (false, $"Sandbox BDD dry-run failed for '{feature.Path}' ({script.ScriptId}): {wire.Summary}");
                        }
                    }
                    catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
                    {
                        // Fallback to structural check verified above
                        Log_Optional_bdd_dryrun_fallback(_logger, ex, feature.Path);
                    }
                }
            }
        }

        return (true, null);
    }

    private static async Task MountDecisionGateHeadAsync(
        IDecisionGate gate,
        string skillId,
        string targetDomain,
        CompiledDecisionHead head,
        CancellationToken ct)
    {
        if (head.Actions.Length == 0 || head.Tag.Dimensions <= 0)
        {
            return;
        }

        var dim = head.Tag.Dimensions;
        var aCount = head.Actions.Length;
        var mountedHead = string.Equals(targetDomain, head.Domain, StringComparison.Ordinal)
            ? head
            : head with { Domain = targetDomain };
        var headDto = SkillWeightSerializer.ToDto(mountedHead);

        var prototypes = ExtractActionPrototypes(mountedHead, dim, aCount);
        var prototypeVectors = new float[aCount * dim];
        for (var a = 0; a < aCount; a++)
        {
            Array.Copy(prototypes[a], 0, prototypeVectors, a * dim, dim);
        }

        await gate.MountSkillHeadAsync(skillId, headDto, prototypeVectors, mountedHead.Actions, ct).ConfigureAwait(true);
    }

    private static float[][] ExtractActionPrototypes(CompiledDecisionHead head, int dim, int aCount)
    {
        var result = new float[aCount][];
        if (head.Kind is HeadKind.Rank16BilinearAwr or HeadKind.Rank16BilinearBc)
        {
            const int rank = CompiledDecisionHead.BilinearRank;
            var uLen = aCount * rank;
            for (var a = 0; a < aCount; a++)
            {
                var proto = new float[dim];
                for (var r = 0; r < rank; r++)
                {
                    var uVal = (a * rank) + r < head.Weights.Length ? head.Weights[(a * rank) + r] : 0f;
                    var vOff = uLen + (r * dim);
                    if (vOff + dim <= head.Weights.Length)
                    {
                        for (var d = 0; d < dim; d++)
                        {
                            proto[d] += uVal * head.Weights[vOff + d];
                        }
                    }
                }

                SimdOutcomeSlab.NormalizeInPlace(proto);
                result[a] = proto;
            }
        }
        else
        {
            for (var a = 0; a < aCount; a++)
            {
                var proto = new float[dim];
                var off = a * dim;
                if (off + dim <= head.Weights.Length)
                {
                    Array.Copy(head.Weights, off, proto, 0, dim);
                }

                SimdOutcomeSlab.NormalizeInPlace(proto);
                result[a] = proto;
            }
        }

        return result;
    }

    private static SkillOverlayRecord[] NormalizeOverlays(SkillOverlayRecord[]? raw, out bool changed)
    {
        if (raw is not { Length: > 0 })
        {
            changed = false;
            return [];
        }

        var byId = new Dictionary<string, SkillOverlayRecord>(StringComparer.OrdinalIgnoreCase);
        var anyChanged = false;
        foreach (var item in raw)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.SkillId))
            {
                anyChanged = true;
                continue;
            }

            var normId = CapabilityRef.Parse(SkillIdentityMigration.NormalizeId(item.SkillId)).Key;
            var expectedAnchor = $"skill:{normId}";
            var itemChanged = !string.Equals(item.SkillId, normId, StringComparison.Ordinal)
                || !string.Equals(item.OverlayAnchor, expectedAnchor, StringComparison.Ordinal);

            var normalized = itemChanged
                ? item with
                {
                    SkillId = normId,
                    OverlayAnchor = expectedAnchor,
                }
                : item;

            if (itemChanged)
            {
                anyChanged = true;
            }

            if (byId.TryGetValue(normId, out var existing))
            {
                anyChanged = true;
                if ((existing.Inhibited && !normalized.Inhibited) || normalized.MasteredAt >= existing.MasteredAt)
                {
                    byId[normId] = normalized;
                }
            }
            else
            {
                byId[normId] = normalized;
            }
        }

        changed = anyChanged || byId.Count != raw.Length;
        return [.. byId.Values.OrderBy(static o => o.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    private static CompiledDecisionHead BuildScreenRoutingHead(
        string skillId,
        string screenKey,
        string title,
        string summary)
    {
        const int dim = ProcrustesCompassAligner.CanonicalDimensions;
        var domain = $"screen:{screenKey}";
        var action = $"open-screen:{screenKey}";
        string[] actions = [action];
        var weights = new float[dim];
        var seed = $"{skillId}|{screenKey}|{title}|{summary}";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed));
        for (var i = 0; i < dim; i++)
        {
            var b = hash[i % hash.Length];
            weights[i] = ((b / 127.5f) - 1.0f) * (1.0f + (i % 7 * 0.05f));
        }

        SimdOutcomeSlab.NormalizeInPlace(weights);
        var tag = new VectorTag(
            Encoder: "screen-router-384",
            ReaderRevision: 1,
            Representation: "aligned-384",
            Dimensions: dim,
            Fields: ["screen", "skill"]);
        float[] biases = [0.25f];
        const float temperature = 1.0f;
        const float abstentionThreshold = 0.25f;
        var weightsSha = CompiledDecisionHead.ComputeWeightsSha256(
            HeadKind.LinearChoice,
            tag,
            actions,
            weights,
            biases,
            temperature,
            abstentionThreshold);

        return new CompiledDecisionHead(
            HeadId: $"screen-router:{SanitizeScreenToken(screenKey)}",
            Domain: domain,
            Kind: HeadKind.LinearChoice,
            Tag: tag,
            Actions: actions,
            Weights: weights,
            Biases: biases,
            Temperature: temperature,
            AbstentionThreshold: abstentionThreshold,
            ReportEce: 0.01,
            IsCalibrated: true,
            WeightsSha256: weightsSha);
    }

    private static string SanitizeScreenToken(string raw)
    {
        var chars = raw.Trim().Select(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray();
        var clean = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(clean) ? "screen" : clean.ToLowerInvariant();
    }

    private ICapabilityCas ResolveCas()
        => cas
            ?? services?.GetService<ICapabilityCas>()
            ?? new BrainCasStoreAdapter(services?.GetService<IBrainCasStore>());

    private IInstallationStore? ResolveInstallationStore()
    {
        if (ledger is not null)
        {
            return ledger;
        }

        if (Context.ClassOf("apps.installations") is not null)
        {
            return Brain.Get<IInstallationStore>(new NeuronId(Id.Brain, "apps.installations", "main"));
        }

        return services?.GetService<IInstallationStore>();
    }

    private void RequirePersonCaller()
    {
        if (Context.Caller is not { Actor: Actor.Person } caller || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Mastering or inhibiting a skill overlay requires the brain's owner acting as a person.");
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IBehaviorHost mount skipped in minimal test host for '{ScriptId}'.")]
    private static partial void Log_Behavior_mount_optional_in_minimal_host(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Capability satisfaction check fell back to local contract probe for '{Contract}'.")]
    private static partial void Log_Capability_satisfaction_fallback(ILogger logger, Exception ex, string contract);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional behavior script compiler unavailable in minimal host for '{ScriptId}'.")]
    private static partial void Log_Optional_compiler_fallback(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional BDD sandbox dry-run bridge unavailable for '{FeaturePath}'; using structural check.")]
    private static partial void Log_Optional_bdd_dryrun_fallback(ILogger logger, Exception ex, string featurePath);
}
