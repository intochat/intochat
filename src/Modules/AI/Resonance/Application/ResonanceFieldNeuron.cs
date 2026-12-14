using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// Per-brain Orleans grain (<c>[Neuron("ai.resonance")]</c>, <c>doc3 §3.1</c>) hosting the brain's
/// <see cref="BrainMindAggregate"/> behind typed <see cref="IResonanceField"/> neuron calls and reactively
/// ingesting live C# <see cref="ISkill"/> + Gherkin <c>.feature</c> evolutions into Graph B.
/// </summary>
[Neuron("ai.resonance")]
[Reacts(typeof(ISkill), typeof(SkillEvolved))]
internal sealed class ResonanceFieldNeuron(
    BrainResonanceCoordinator coordinator,
    TimeProvider? clock = null,
    ILogger<ResonanceFieldNeuron>? logger = null) : Neuron, IResonanceField
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ResonanceFieldNeuron>.Instance;

    [On]
    public async Task On(SkillEvolved evolved)
    {
        ArgumentNullException.ThrowIfNull(evolved);
        if (string.IsNullOrWhiteSpace(evolved.SkillId) || Context.ClassOf("workspace.skill") is null)
        {
            return;
        }

        try
        {
            var skillKey = IScriptCursor.Name(evolved.SkillId.Trim());
            var snapshot = await Brain.Get<ISkill>(skillKey).Read().ConfigureAwait(true);
            _ = await coordinator.IngestReactiveSkillAsync(Id.Brain, snapshot).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Graph B reactive skill ingestion skipped for evolved skill '{SkillId}'.", evolved.SkillId);
        }
    }

    [ReadOnlyCall]
    public async Task<ResonanceFieldGateOutcome> EvaluateTurn(
        string utterance,
        string modality = "chat",
        string anchor = "conversations/main",
        CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return new ResonanceFieldGateOutcome();
        }

        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var ctxRay = new ContextNode($"ctx:field:{nowMs}", nowMs, modality, anchor);
        float[][] vecs = [HybridMemoryEmbedder.LocalDeterministicEmbed(utterance)];

        var decision = await coordinator.TryResolveSystemOneTurnAsync(Id.Brain, utterance, vecs, ctxRay, ct: ct).ConfigureAwait(true);
        return new ResonanceFieldGateOutcome(
            decision.HitFastPath,
            decision.WinningRuleId,
            decision.GroundedReplyText,
            [.. decision.PlannedCalls.Select(static c => new ResonancePlannedTool(c.ToolOrContractName, c.ArgumentsJson))],
            decision.ResonantPlaybookBlock,
            decision.PreferredToolHints,
            decision.ElapsedMilliseconds);
    }

    public async Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        await coordinator.EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        _ = await SyncMountedSkillsCoreAsync(ct).ConfigureAwait(true);
        _ = await coordinator.RunSleepConsolidationAsync(Id.Brain, Math.Max(2, minClusterEpisodes), ct: ct).ConfigureAwait(true);
        return BuildSnapshot();
    }

    [ReadOnlyCall]
    public async Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        await coordinator.EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        return BuildSnapshot();
    }

    public async Task<int> SyncMountedSkills(CancellationToken ct = default)
    {
        RequireTrustedBrainCaller();
        await coordinator.EnsureHydratedAsync(Id.Brain, ct).ConfigureAwait(true);
        return await SyncMountedSkillsCoreAsync(ct).ConfigureAwait(true);
    }

    private async Task<int> SyncMountedSkillsCoreAsync(CancellationToken ct)
    {
        if (Context.ClassOf("behavior.host") is null)
        {
            return 0;
        }

        var synced = 0;
        var hasSkillRegistry = Context.ClassOf("workspace.skill") is not null;
        BehaviorScriptManifest[] mounted;
        try
        {
            mounted = await Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey).ListMounted(ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "ListMounted unavailable during ResonanceFieldNeuron.SyncMountedSkills.");
            return 0;
        }

        foreach (var manifest in mounted)
        {
            SkillSnapshot snapshot;
            if (hasSkillRegistry)
            {
                try
                {
                    var key = IScriptCursor.Name(manifest.ScriptId);
                    var read = await Brain.Get<ISkill>(key).Read(ct).ConfigureAwait(true);
                    snapshot = string.IsNullOrWhiteSpace(read.CSharpSource) && !string.IsNullOrWhiteSpace(manifest.CSharpSource)
                        ? read with { CSharpSource = manifest.CSharpSource }
                        : read;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogDebug(ex, "ISkill.Read fallback to manifest for '{ScriptId}'.", manifest.ScriptId);
                    snapshot = ReactiveSkillGraphBridge.ProjectManifestFallback(manifest);
                }
            }
            else
            {
                snapshot = ReactiveSkillGraphBridge.ProjectManifestFallback(manifest);
            }

            _ = await coordinator.IngestReactiveSkillAsync(Id.Brain, snapshot, ct).ConfigureAwait(true);
            synced++;
        }

        return synced;
    }

    private GiReadinessSnapshot BuildSnapshot()
    {
        var sc = coordinator.GetReadinessScorecard(Id.Brain);
        var playbooks = coordinator.GetRegisteredPlaybooks(Id.Brain);
        var ruleIds = coordinator.ArenaFor(Id.Brain).Rules.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();
        return new GiReadinessSnapshot(
            sc.BrainId,
            sc.NodeCount,
            sc.EdgeCount,
            sc.ConsolidatedPatternCount,
            sc.PromotedRuleCount,
            sc.RejectedPoisonedRuleCount,
            playbooks.Count,
            sc.System1FastPathHits,
            sc.System2TeacherEscalations,
            sc.System1OffloadPercent,
            sc.LastFastPathLatencyMs,
            sc.HeadMerkleCommitCid,
            ruleIds,
            [.. playbooks.Select(static p => p.PlaybookId).OrderBy(static k => k, StringComparer.Ordinal)]);
    }

    private void RequireTrustedBrainCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent)
        {
            return;
        }

        throw new UnauthorizedAccessException($"ResonanceFieldNeuron refuses untrusted caller '{caller.Actor.GetType().Name}'.");
    }
}
