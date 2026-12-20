using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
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
    public SkillOverlayRecord() : this("", "", "", [], [], [], [], [], false, DateTimeOffset.UnixEpoch, null) { }
}

[GenerateSerializer, Alias("apps.skill-mastery-state")]
internal sealed record SkillMasteryState
{
    [Id(0)] public SkillOverlayRecord[] Overlays { get; init; } = [];
}

[Neuron("apps.skill-mastery")]
[OwnerSurface]
internal sealed class SkillMasteryNeuron(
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
    private readonly SkillOverlayBinder _binder = new(services, satisfaction, clock ?? TimeProvider.System, (ILogger?)logger ?? NullLogger<SkillMasteryNeuron>.Instance);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        var normalized = NormalizeOverlays(State.Overlays, out var changed);
        if (changed) { await Store(State with { Overlays = normalized }).ConfigureAwait(true); }
    }

    [On]
    public async Task On(InstallationChanged changed)
    {
        if (changed is null || changed.Kind is not (CapabilityKind.Skill or CapabilityKind.Experience) || changed.Installed) { return; }
        var canonicalRef = SkillIdentityMigration.NormalizeRef(changed.Id);
        var overlays = NormalizeOverlays(State.Overlays, out _);
        var existing = overlays.FirstOrDefault(o => string.Equals(SkillIdentityMigration.NormalizeId(o.SkillId), canonicalRef.Key, StringComparison.OrdinalIgnoreCase));
        if (Context.ClassOf("ai.decision-gate") is not null) { await Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey).RemoveSkillHeadAsync(canonicalRef.Key, CancellationToken.None).ConfigureAwait(true); }
        if (existing is null) { return; }
        if (Context.ClassOf("behavior.host") is not null)
        {
            var host = Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            foreach (var scriptId in existing.ScriptIds) { if (!string.IsNullOrWhiteSpace(scriptId)) { _ = await host.Unmount(scriptId, CancellationToken.None).ConfigureAwait(true); } }
        }
        await Store(State with { Overlays = [.. overlays.Where(o => !string.Equals(SkillIdentityMigration.NormalizeId(o.SkillId), canonicalRef.Key, StringComparison.OrdinalIgnoreCase))] }).ConfigureAwait(true);
    }

    public async Task<SkillMasteryReport> MasterAsync(SkillBundle bundle, string approvedSha256, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(bundle.Manifest);
        RequirePersonCaller();
        ct.ThrowIfCancellationRequested();
        var capRef = CapabilityRef.Parse(SkillIdentityMigration.NormalizeId(bundle.Manifest.SkillId));
        var computedSha = SkillBundle.ComputeDigest(bundle.Manifest, bundle.CompiledHeads, bundle.WeightBlobs, bundle.Expertise, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules);
        var (integrityFail, mountedScreenKeys) = await SkillActivationPipeline.BundleIntegrityStepAsync(bundle, capRef.Key, approvedSha256, computedSha, services, _logger, ct).ConfigureAwait(true);
        if (integrityFail is not null) { return integrityFail; }
        var (bound, missing) = await _binder.BindEntityContractsAsync(Id.Brain.Value, bundle.Manifest.RequiredEntityContracts ?? [], IsLocallyBoundEntityOrNeuron, ct).ConfigureAwait(true);
        if (missing.Length > 0) { return SkillActivationPipeline.FailMastery(capRef.Key, true, $"Missing required [EntityContract] capability bindings: {string.Join(", ", missing)}", false, bound, missing); }
        var decodedHeads = SkillActivationPipeline.DecodeAndAlignHeads(bundle);
        var (bddPassed, bddError) = await SkillActivationPipeline.DryRunFeaturesAsync(bundle, roslynBridge, services, _logger, ct).ConfigureAwait(true);
        if (!bddPassed) { return SkillActivationPipeline.FailMastery(capRef.Key, true, bddError ?? "BDD dry-run verification failed.", true, bound); }
        return await MountOverlayAsync(bundle, capRef, computedSha, bound, decodedHeads, mountedScreenKeys, ct).ConfigureAwait(true);
    }

    public async Task<bool> InhibitAsync(string skillId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        RequirePersonCaller();
        ct.ThrowIfCancellationRequested();
        var capRef = CapabilityRef.Parse(SkillIdentityMigration.NormalizeId(skillId));
        var overlays = NormalizeOverlays(State.Overlays, out _);
        var overlay = overlays.FirstOrDefault(o => string.Equals(o.SkillId, capRef.Key, StringComparison.OrdinalIgnoreCase));
        var store = ResolveInstallationStore();
        var existingInstall = store is not null ? await store.Read(capRef, ct).ConfigureAwait(true) : null;
        if (overlay is null && existingInstall is null) { return false; }
        await InhibitOverlayTargetsAsync(capRef, overlay, ct).ConfigureAwait(true);
        if (overlay is not null)
        {
            await Store(State with { Overlays = [.. overlays.Where(o => !string.Equals(o.SkillId, capRef.Key, StringComparison.OrdinalIgnoreCase)).Append(overlay with { Inhibited = true }).OrderBy(static o => o.SkillId, StringComparer.OrdinalIgnoreCase)] }).ConfigureAwait(true);
        }
        if (store is not null && existingInstall is { Enabled: true }) { _ = await store.Write(existingInstall.WithEnabled(false), ct).ConfigureAwait(true); }
        return true;
    }

    private async Task<SkillMasteryReport> MountOverlayAsync(
        SkillBundle bundle, CapabilityRef capRef, string computedSha, string[] bound, List<CompiledDecisionHead> decodedHeads, List<string> mountedScreenKeys, CancellationToken ct)
    {
        var skillId = capRef.Key;
        var overlayAnchor = $"skill:{skillId}";
        var casHash = await ResolveCas().PutAsync(Id.Brain.Value, JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SkillBundle), ct).ConfigureAwait(true);
        HashSet<string> knots = new(StringComparer.Ordinal) { overlayAnchor }, rules = new(StringComparer.Ordinal), scripts = new(StringComparer.Ordinal);
        HashSet<string> headDomains = new(StringComparer.Ordinal), preservedDomains = new(StringComparer.Ordinal);
        var (zettelsCount, rulesCount) = Context.ClassOf("ai.resonance") is not null
            ? await _binder.ImportResonanceAsync(Brain.Get<IResonanceField>(IResonanceField.DefaultKey), bundle, skillId, overlayAnchor, casHash, mountedScreenKeys, knots, rules, ct).ConfigureAwait(true)
            : (bundle.Expertise?.Zettels?.Length ?? 0, bundle.Expertise?.Rules?.Length ?? 0);
        var currentOverlays = NormalizeOverlays(State.Overlays, out _);
        var gate = Context.ClassOf("ai.decision-gate") is not null ? Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey) : null;
        await _binder.MountDecisionGateHeadsAsync(gate, decodedHeads, mountedScreenKeys, bundle, skillId, overlayAnchor,
            currentOverlays.FirstOrDefault(o => string.Equals(o.SkillId, skillId, StringComparison.OrdinalIgnoreCase)), headDomains, preservedDomains, ct).ConfigureAwait(true);
        var host = Context.ClassOf("behavior.host") is not null ? Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey) : null;
        var scriptFail = await _binder.MountScriptsAsync(host, Context.ClassOf("workspace.skill") is not null ? k => Brain.Get<ISkill>(k) : null, bundle, skillId, overlayAnchor, bound, scripts, knots, ct).ConfigureAwait(true);
        if (scriptFail is not null) { return scriptFail; }
        await _binder.SeedOwnerRulesAsync(Context.ClassOf("ai.memory") is not null ? Brain.Get<IMemory>(IMemory.DefaultKey) : null, bundle, skillId, overlayAnchor, rules, ct).ConfigureAwait(true);
        await ActivateMountedScreensAsync(bundle, mountedScreenKeys, ct).ConfigureAwait(true);
        await PersistMasteredOverlayAsync(bundle, capRef, computedSha, casHash, currentOverlays, overlayAnchor, knots, rules, scripts, headDomains, preservedDomains, mountedScreenKeys, ct).ConfigureAwait(true);
        return new(true, skillId, true, true, true, bound, [], decodedHeads.Count, zettelsCount, rulesCount, overlayAnchor, null);
    }

    private async Task ActivateMountedScreensAsync(SkillBundle bundle, List<string> mountedScreenKeys, CancellationToken ct)
    {
        if (mountedScreenKeys.Count == 0 || services is null) { return; }
        if (services.GetService<MarketplaceView>() is { } mv && services.GetService<FeatureLoader>() is { } fl && services.GetService<FeatureCatalog>() is { } fc)
        {
            var proj = new CapabilityActivationProjection(services, mv, fl, fc, _logger);
            foreach (var screenKey in mountedScreenKeys) { await proj.ActivateSkillScreenAsync(Id.Brain.Value, bundle, screenKey, ct).ConfigureAwait(true); }
        }
    }

    private async Task PersistMasteredOverlayAsync(
        SkillBundle bundle, CapabilityRef capRef, string computedSha, string casHash, SkillOverlayRecord[] currentOverlays, string overlayAnchor,
        HashSet<string> knots, HashSet<string> rules, HashSet<string> scripts, HashSet<string> headDomains, HashSet<string> preservedDomains, List<string> screenKeys, CancellationToken ct)
    {
        var record = new SkillOverlayRecord(capRef.Key, overlayAnchor, computedSha, [.. knots], [.. rules], [.. scripts], [.. headDomains], [.. preservedDomains], false, _clock.GetUtcNow(), screenKeys.Count > 0 ? [.. screenKeys] : null);
        await Store(State with { Overlays = [.. currentOverlays.Where(o => !string.Equals(o.SkillId, capRef.Key, StringComparison.OrdinalIgnoreCase)).Append(record).OrderBy(static o => o.SkillId, StringComparer.OrdinalIgnoreCase)] }).ConfigureAwait(true);
        if (ResolveInstallationStore() is { } store)
        {
            var req = CapabilityRequirements.Of(null, bundle.Manifest.RequiredEntityContracts ?? [], bundle.Manifest.ScreenAppKeys);
            _ = await store.Write(new(capRef, CapabilityKind.Skill, bundle.Manifest.Version, computedSha, casHash, req, [], true, _clock.GetUtcNow(), capRef.Slug, bundle.Manifest.Title, computedSha), ct).ConfigureAwait(true);
        }
    }

    private async Task InhibitOverlayTargetsAsync(CapabilityRef capRef, SkillOverlayRecord? overlay, CancellationToken ct)
    {
        var retiredKnots = CollectRetiredKnots(capRef, overlay);
        if (Context.ClassOf("ai.decision-gate") is not null) { await Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey).InhibitSkillHeadAsync(capRef.Key, true, ct).ConfigureAwait(true); }
        if (Context.ClassOf("ai.resonance") is not null)
        {
            _ = await Brain.Get<IResonanceField>(IResonanceField.DefaultKey).Inhibit(new($"skill:inhibit:{capRef.Slug}", [.. retiredKnots], -1.0f, $"Skill '{capRef.Key}' inhibited by owner."), ct).ConfigureAwait(true);
        }
        if (Context.ClassOf("behavior.host") is not null)
        {
            var host = Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            foreach (var scriptId in overlay?.ScriptIds ?? [capRef.Slug]) { if (!string.IsNullOrWhiteSpace(scriptId)) { _ = await host.Unmount(scriptId, ct).ConfigureAwait(true); } }
        }
    }

    private static HashSet<string> CollectRetiredKnots(CapabilityRef capRef, SkillOverlayRecord? overlay)
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { $"skill:{capRef.Key}", $"skill:{capRef.Slug}" };
        if (overlay is null) { return set; }
        foreach (var k in overlay.KnotIds) { if (!string.IsNullOrWhiteSpace(k)) { set.Add(k); } }
        foreach (var r in overlay.RuleIds) { if (!string.IsNullOrWhiteSpace(r)) { set.Add(r); } }
        foreach (var s in overlay.ScriptIds) { if (!string.IsNullOrWhiteSpace(s)) { set.Add($"skill:{s}"); } }
        foreach (var sk in overlay.ScreenAppKeys ?? [])
        {
            if (!string.IsNullOrWhiteSpace(sk)) { var t = SkillOverlayBinder.SanitizeScreenToken(sk); set.UnionWith([$"screen:{sk.Trim()}", $"zettel:screen:{t}", $"rule:screen:{t}"]); }
        }
        return set;
    }

    private static SkillOverlayRecord[] NormalizeOverlays(SkillOverlayRecord[]? raw, out bool changed)
    {
        if (raw is not { Length: > 0 }) { changed = false; return []; }
        var byId = new Dictionary<string, SkillOverlayRecord>(StringComparer.OrdinalIgnoreCase);
        var anyChanged = false;
        foreach (var item in raw)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.SkillId)) { anyChanged = true; continue; }
            var normId = CapabilityRef.Parse(SkillIdentityMigration.NormalizeId(item.SkillId)).Key;
            var expectedAnchor = $"skill:{normId}";
            var itemChanged = !string.Equals(item.SkillId, normId, StringComparison.Ordinal) || !string.Equals(item.OverlayAnchor, expectedAnchor, StringComparison.Ordinal);
            var normalized = itemChanged ? item with { SkillId = normId, OverlayAnchor = expectedAnchor } : item;
            if (itemChanged) { anyChanged = true; }
            if (byId.TryGetValue(normId, out var existing)) { anyChanged = true; if ((existing.Inhibited && !normalized.Inhibited) || normalized.MasteredAt >= existing.MasteredAt) { byId[normId] = normalized; } }
            else { byId[normId] = normalized; }
        }
        changed = anyChanged || byId.Count != raw.Length;
        return [.. byId.Values.OrderBy(static o => o.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    private bool IsLocallyBoundEntityOrNeuron(string contract) => contract switch
    {
        "entity.docs.official" => Context.ClassOf("ai.entity.docs") is not null || Context.ClassOf("ai.decisions") is not null,
        "entity.vcs" => Context.ClassOf("workspace.entity.vcs") is not null || services?.GetService<ICompartmentSlotPool>() is not null,
        "entity.canvas.raster" => Context.ClassOf("workspace.entity.canvas") is not null || Context.ClassOf("artcraft.studio") is not null,
        _ => Context.ClassOf(contract) is not null,
    };

    private ICapabilityCas ResolveCas() => cas ?? services?.GetService<ICapabilityCas>() ?? new BrainCasStoreAdapter(services?.GetService<IBrainCasStore>());
    private IInstallationStore? ResolveInstallationStore() => ledger ?? (Context.ClassOf("apps.installations") is not null ? Brain.Get<IInstallationStore>(new NeuronId(Id.Brain, "apps.installations", "main")) : services?.GetService<IInstallationStore>());
    private void RequirePersonCaller() { if (Context.Caller is not { Actor: Actor.Person } c || c.Brain != Id.Brain) { throw new UnauthorizedAccessException("Mastering or inhibiting a skill overlay requires the brain's owner acting as a person."); } }
}
