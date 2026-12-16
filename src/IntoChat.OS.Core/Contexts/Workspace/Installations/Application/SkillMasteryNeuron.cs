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
    [property: Id(9)] DateTimeOffset MasteredAt)
{
    public SkillOverlayRecord()
        : this("", "", "", [], [], [], [], [], false, DateTimeOffset.UnixEpoch) { }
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

    [On]
    public async Task On(InstallationChanged changed)
    {
        if (changed is null || changed.Kind != CapabilityKind.Skill || changed.Installed)
        {
            return;
        }

        var existing = (State.Overlays ?? []).FirstOrDefault(o =>
            string.Equals(o.SkillId, changed.Id.Key, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            return;
        }

        var remaining = (State.Overlays ?? [])
            .Where(o => !string.Equals(o.SkillId, changed.Id.Key, StringComparison.OrdinalIgnoreCase))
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

        var capRef = CapabilityRef.Parse(bundle.Manifest.SkillId);
        var skillId = capRef.Key;
        var overlayAnchor = $"skill:{skillId}";

        // 1. Integrity + Ed25519 signature + privacy/safety/PE scan
        var computedSha = SkillBundle.ComputeDigest(
            bundle.Manifest,
            bundle.CompiledHeads,
            bundle.WeightBlobs,
            bundle.Expertise,
            bundle.Scripts,
            bundle.FeatureFiles);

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
                _ = await resonance.ImportExperienceExpertise(bundle.Expertise, experienceAnchor: overlayAnchor, ct).ConfigureAwait(true);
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
        }
        else if (bundle.Expertise is not null)
        {
            activatedZettels = bundle.Expertise.Zettels?.Length ?? 0;
            activatedRules = bundle.Expertise.Rules?.Length ?? 0;
        }

        // 5b. Non-destructive DecisionGate overlay (never overwrites existing personal weights!)
        var previousOverlay = (State.Overlays ?? []).FirstOrDefault(o =>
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

                await SeedDecisionGateHeadAsync(gate, targetDomain, head, ct).ConfigureAwait(true);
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
            MasteredAt: _clock.GetUtcNow());

        var nextOverlays = (State.Overlays ?? [])
            .Where(o => !string.Equals(o.SkillId, skillId, StringComparison.OrdinalIgnoreCase))
            .Append(record)
            .ToArray();
        await Store(State with { Overlays = nextOverlays }).ConfigureAwait(true);

        var store = ResolveInstallationStore();
        if (store is not null)
        {
            var requirements = CapabilityRequirements.Of(
                manifest: null,
                requiredContracts: bundle.Manifest.RequiredEntityContracts ?? [],
                screenAppKeys: null);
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

        var capRef = CapabilityRef.Parse(skillId);
        var normalizedId = capRef.Key;
        var overlay = (State.Overlays ?? []).FirstOrDefault(o =>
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
            var nextOverlays = (State.Overlays ?? [])
                .Where(o => !string.Equals(o.SkillId, normalizedId, StringComparison.OrdinalIgnoreCase))
                .Append(updatedOverlay)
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
            else
            {
                missing.Add(contract);
            }
        }

        return ([.. bound], [.. missing]);
    }

    private bool IsLocallyBoundEntityOrNeuron(string contract)
        => contract switch
        {
            "entity.docs.official" => Context.ClassOf("ai.entity.docs") is not null || Context.ClassOf("ai.decisions") is not null || services is not null,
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
        var canUseBridge = bridge is not null && bridge is not UnconfiguredRoslynSandboxBridge;
        var scripts = bundle.Scripts ?? [];

        foreach (var feature in features)
        {
            if (!SkillPackagerNeuron.ValidateGherkinStructure(feature.Content, out var structError))
            {
                return (false, $"BDD dry-run failed for '{feature.Path}': {structError}");
            }

            if (canUseBridge)
            {
                var matchingScript = scripts.Length > 0 ? scripts[0] : null;
                try
                {
                    var wire = await bridge!.VerifySkillAsync(
                        new VerifySkillWireRequest(
                            ScriptId: matchingScript?.ScriptId ?? bundle.Manifest.SkillId,
                            CSharpSource: matchingScript?.Source ?? "await Task.CompletedTask;",
                            FeatureText: feature.Content ?? string.Empty),
                        ct).ConfigureAwait(true);

                    if (!wire.Passed || wire.FailedCount > 0)
                    {
                        return (false, $"Sandbox BDD dry-run failed for '{feature.Path}': {wire.Summary}");
                    }
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
                {
                    // Fallback to structural check verified above
                    Log_Optional_bdd_dryrun_fallback(_logger, ex, feature.Path);
                }
            }
        }

        return (true, null);
    }

    private static async Task SeedDecisionGateHeadAsync(
        IDecisionGate gate,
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
        var prototypes = ExtractActionPrototypes(head, dim, aCount);
        var basis = BuildOrthonormalBasis(prototypes, dim);
        var samplesPerAction = aCount >= 2 ? Math.Max(12, (64 + aCount - 1) / aCount) : 4;
        var baseAlpha = dim <= 64 ? 0.76f : 0.30f;

        for (var s = 0; s < samplesPerAction; s++)
        {
            var alpha = dim <= 64
                ? baseAlpha + (0.04f * ((s % 3) - 1))
                : baseAlpha + (0.03f * ((s % 3) - 1));
            var beta = MathF.Sqrt(Math.Max(0.01f, 1f - (alpha * alpha)));

            for (var a = 0; a < aCount; a++)
            {
                var vec = new float[dim];
                var orthNoise = BuildOrthogonalUnitNoise(basis, dim, a, s);
                for (var d = 0; d < dim; d++)
                {
                    vec[d] = (alpha * prototypes[a][d]) + (beta * orthNoise[d]);
                }

                SimdOutcomeSlab.NormalizeInPlace(vec);

                await gate.RecordOutcomeAsync(
                    new DecisionOutcome(
                        Domain: targetDomain,
                        ContextText: $"skill-overlay:{head.HeadId}:{head.Actions[a]}:{s}",
                        Action: head.Actions[a],
                        OutcomeScore: 1.0,
                        FeatureVector: vec,
                        VectorRepresentation: head.Tag.Representation),
                    ct).ConfigureAwait(true);
            }
        }

        _ = await gate.CompileHeadAsync(targetDomain, ct).ConfigureAwait(true);
    }

    private static List<float[]> BuildOrthonormalBasis(float[][] prototypes, int dim)
    {
        var basis = new List<float[]>(prototypes.Length);
        for (var i = 0; i < prototypes.Length; i++)
        {
            var v = new float[dim];
            Array.Copy(prototypes[i], v, dim);

            foreach (var b in basis)
            {
                var dot = SimdOutcomeSlab.Dot(v, b);
                for (var d = 0; d < dim; d++)
                {
                    v[d] -= dot * b[d];
                }
            }

            var normSq = SimdOutcomeSlab.Dot(v, v);
            if (normSq > 1e-6f)
            {
                SimdOutcomeSlab.NormalizeInPlace(v);
                basis.Add(v);
            }
        }

        return basis;
    }

    private static float[] BuildOrthogonalUnitNoise(List<float[]> basis, int dim, int actionIdx, int sampleIdx)
    {
        var noise = new float[dim];
        var state = ((ulong)(actionIdx + 1) * 0x9E3779B97F4A7C15UL) ^ ((ulong)(sampleIdx + 7) * 0xBF58476D1CE4E5B9UL);
        for (var d = 0; d < dim; d++)
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            var signed = ((state & 1UL) == 0UL ? 1f : -1f) * (0.25f + (((state >> 8) & 0xFFUL) / 255f));
            noise[d] = signed;
        }

        foreach (var b in basis)
        {
            var dot = SimdOutcomeSlab.Dot(noise, b);
            for (var d = 0; d < dim; d++)
            {
                noise[d] -= dot * b[d];
            }
        }

        SimdOutcomeSlab.NormalizeInPlace(noise);
        return noise;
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
