using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// Per-brain Orleans grain (<c>[Neuron("ai.resonance")]</c>, <c>doc3 §3.1</c>) hosting the brain's
/// <see cref="Domain.BrainMindAggregate"/> behind typed <see cref="IResonanceField"/> neuron calls.
/// </summary>
[Neuron("ai.resonance")]
internal sealed class ResonanceFieldNeuron(
    BrainResonanceCoordinator coordinator,
    TimeProvider? clock = null) : Neuron, IResonanceField
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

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
