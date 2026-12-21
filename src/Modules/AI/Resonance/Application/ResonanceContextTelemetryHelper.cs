using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal sealed record SystemOneStageResult(
    PendingSystemOneFastPath? PendingFastPath,
    string? ResonantBlock,
    string[] PreferredTools,
    List<string> WokenZettels,
    ResonanceWaveResult? Wave);

internal sealed record VennGateEvaluationOutput(
    HashSet<string> MatchedSkills,
    int MaxCompiledVersion,
    string? Domain,
    string? Mode,
    string? ChosenAction,
    double Confidence,
    string? ActiveHeadId);

internal static class ResonanceContextTelemetryHelper
{
    public static async Task<VennGateEvaluationOutput> EvaluateVennGateAsync(
        ResonanceTurnContext turn, string query, EntityPerceptionVector perception, bool hasEngIntent, CancellationToken ct)
    {
        var matchedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ResolveDecisionGate(turn) is not { } gate) { return new VennGateEvaluationOutput(matchedSkills, 0, null, null, null, 0.0, null); }
        try
        {
            var batch = await gate.EvaluateBatchAsync(query, perception.Vector, perception.Representation, hasEngIntent, allowEscalation: false, ct).ConfigureAwait(false);
            return ProjectVennBatch(batch, matchedSkills);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceInformation($"DecisionGate EvaluateBatchAsync skipped: {ex.Message}");
            return new VennGateEvaluationOutput(matchedSkills, 0, null, null, null, 0.0, null);
        }
    }

    private static VennGateEvaluationOutput ProjectVennBatch(DecisionBatchResult batch, HashSet<string> matchedSkills)
    {
        foreach (var m in batch.Matches)
        {
            if (!string.IsNullOrWhiteSpace(m.Head.OwnerSkillId)) { matchedSkills.Add(m.Head.OwnerSkillId!); }
            else if (m.Head.Domain.Contains('/', StringComparison.Ordinal)) { matchedSkills.Add(m.Head.Domain); }
        }
        if (batch.BestMatch is { Head: var h, Result: var r } && !r.Abstained && !string.IsNullOrWhiteSpace(r.ChosenAction))
        {
            var headId = !string.IsNullOrWhiteSpace(h.OwnerSkillId) ? h.OwnerSkillId : h.HeadId;
            return new VennGateEvaluationOutput(matchedSkills, batch.MaxCompiledVersion, h.Domain, ResonanceContextReceiptHelper.MapGateSource(r.Source), r.ChosenAction!, r.Confidence, headId);
        }
        return new VennGateEvaluationOutput(matchedSkills, batch.MaxCompiledVersion, null, null, null, 0.0, null);
    }

    public static async Task<EntityPerceptionVector> InspectPerceptionAsync(
        ResonanceTurnContext? turn, EntityPerceptionService localPerception, string query, bool isImageTurn, bool hasEngIntent, CancellationToken ct)
    {
        if (!isImageTurn && !hasEngIntent) { return new EntityPerceptionVector("aligned-384", HybridMemoryEmbedder.LocalDeterministicEmbed(query), 0.0, true, [], 0); }
        var workspacePath = isImageTurn ? string.Empty : await ResolveWorkspaceRepoAsync(turn, ct).ConfigureAwait(false);
        if ((turn?.EntityPerception ?? ResolveOptionalGrain<IEntityPerception>(turn, "ai.perception", IEntityPerception.DefaultKey)) is { } grain)
        {
            try { return isImageTurn ? await grain.InspectImageAsync(query, ct).ConfigureAwait(false) : await grain.InspectCodeTaskAsync(workspacePath, query, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Trace.TraceInformation($"IEntityPerception grain skipped: {ex.Message}"); }
        }
        return isImageTurn ? await localPerception.InspectImageAsync(query, ct).ConfigureAwait(false) : await localPerception.InspectCodeTaskAsync(workspacePath, query, ct).ConfigureAwait(false);
    }

    public static async Task<(bool TriggeredRecompile, int AutoCompileVersion)> RecordFailureOutcomeAsync(
        ResonanceTurnContext turn,
        string query,
        string? decisionGateDomain,
        string? activeVennHeadId,
        string selectedRoute,
        float[]? perceptionVector,
        string? perceptionRepresentation,
        CancellationToken ct)
    {
        var gate = ResolveDecisionGate(turn);
        var domain = !string.IsNullOrWhiteSpace(activeVennHeadId) && activeVennHeadId.Contains('/', StringComparison.Ordinal)
            ? activeVennHeadId
            : decisionGateDomain;
        if (gate is null || string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(selectedRoute) || string.Equals(selectedRoute, "none", StringComparison.Ordinal))
        {
            return (false, 0);
        }

        try
        {
            var res = await gate.RecordOutcomeWithReceiptAsync(new DecisionOutcome(domain, query, selectedRoute, -1.0, perceptionVector, perceptionRepresentation), ct).ConfigureAwait(false);
            return (res.TriggeredRecompile, res.AutoCompileVersion);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceInformation($"DecisionGate failure outcome skipped: {ex.Message}");
            return (false, 0);
        }
    }

    public static async Task<int> RecordSuccessOutcomeAsync(
        ResonanceTurnContext turn, string query, string replyText, string modality,
        string? decisionGateDomain, string? activeVennHeadId, List<(string ToolName, string ArgumentsJson, string ResultJson)> traces, CancellationToken ct)
    {
        try { await RecordSystemTwoEpisodeAsync(turn, query, replyText, modality, traces, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Trace.TraceInformation($"Graph B episode recording skipped: {ex.Message}"); }
        if (ResolveDecisionGate(turn) is not { } gate) { return 0; }
        try { return ResonanceContextReceiptHelper.DeriveAutoCompileVersion(decisionGateDomain, activeVennHeadId, await gate.ReadHeadsAsync(ct).ConfigureAwait(false)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Trace.TraceInformation($"DecisionGate post-turn telemetry read skipped: {ex.Message}"); return 0; }
    }

    public static async Task<SystemOneStageResult> EvaluateSystemOneAsync(ResonanceTurnContext turn, string query, string modality, List<(string NodeId, float Activation)> extraSeeds, TimeProvider clock, CancellationToken ct)
    {
        var wokenZettels = new List<string>();
        using var prepareCts = new CancellationTokenSource(ResonanceTurnPipeline.PrepareTurnBudget, clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, prepareCts.Token);
        try
        {
            if (turn.ResonanceField is { } field) { return await EvaluateRemoteSystemOneAsync(field, turn, query, modality, extraSeeds, wokenZettels, linkedCts.Token).ConfigureAwait(false); }
            if (turn.ScopedServices?.GetService<BrainResonanceCoordinator>()?.HostFor(turn.Brain) is { } mind)
            { return await EvaluateLocalSystemOneAsync(mind, turn, query, modality, extraSeeds, wokenZettels, clock, linkedCts.Token).ConfigureAwait(false); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { Trace.TraceWarning($"System-1 evaluation degraded to System-2: {ex.Message}"); }
        return new SystemOneStageResult(null, null, [], wokenZettels, null);
    }

    private static async Task<SystemOneStageResult> EvaluateRemoteSystemOneAsync(
        IResonanceField field, ResonanceTurnContext turn, string query, string modality, List<(string NodeId, float Activation)> extraSeeds, List<string> wokenZettels, CancellationToken ct)
    {
        var pack = await field.PrepareTurn(query, turn.ConversationKey, modality, extraSeeds.Count > 0 ? [.. extraSeeds.Select(static s => s.NodeId)] : null, ct).ConfigureAwait(false);
        if (pack.HitSystemOne)
        {
            var calls = (pack.PlannedCalls ?? []).Select(static c => new PlannedRuleCapabilityWire(c.ToolName, c.ArgumentsJson)).ToArray();
            return BuildFastPathStageResult(pack.WinningRuleId, calls, pack.GroundedReplyText, pack.PreferredTools ?? [], wokenZettels);
        }
        wokenZettels.AddRange(ResonanceContextReceiptHelper.ExtractWokenZettelIds(pack.ExpertiseInstructionsBlock));
        return new SystemOneStageResult(null, pack.ExpertiseInstructionsBlock, pack.PreferredTools ?? [], wokenZettels, null);
    }

    private static async Task<SystemOneStageResult> EvaluateLocalSystemOneAsync(
        IBrainMindHost mind, ResonanceTurnContext turn, string query, string modality, List<(string NodeId, float Activation)> extraSeeds, List<string> wokenZettels, TimeProvider clock, CancellationToken ct)
    {
        var ctxRay = new ContextKnot($"ctx:{turn.ReplyId}", clock.GetUtcNow().ToUnixTimeMilliseconds(), modality, turn.ConversationKey);
        var resolved = await ResonanceTurnPipeline.ResolveSystemOneAsync(mind, turn.Brain, query, ctxRay, extraSeeds, turn.ScopedServices?.GetService<IMemoryEmbedder>(), null, ct, hydrateRefPreviews: false).ConfigureAwait(false);
        foreach (var k in resolved.Decision.Wave.ActiveKnots) { if ((k.KnotId.StartsWith("zettel:", StringComparison.Ordinal) || k.KnotId.StartsWith("skill:", StringComparison.Ordinal)) && !wokenZettels.Contains(k.KnotId, StringComparer.Ordinal)) { wokenZettels.Add(k.KnotId); } }
        if (resolved.Decision.HitFastPath) { return BuildFastPathStageResult(resolved.Decision.WinningRuleId, resolved.Decision.PlannedCalls.ToArray(), resolved.Decision.GroundedReplyText, resolved.PreferredTools, wokenZettels); }
        wokenZettels.AddRange(ResonanceContextReceiptHelper.ExtractWokenZettelIds(resolved.InstructionsBlock));
        return new SystemOneStageResult(null, resolved.InstructionsBlock, resolved.PreferredTools, wokenZettels, resolved.Decision.Wave);
    }

    private static SystemOneStageResult BuildFastPathStageResult(string? ruleId, PlannedRuleCapabilityWire[] calls, string? reply, string[] prefTools, List<string> woken)
    {
        var winning = ruleId ?? "system1-rule";
        if (!string.IsNullOrWhiteSpace(ruleId) && !woken.Contains(ruleId, StringComparer.Ordinal)) { woken.Add(ruleId); }
        return new SystemOneStageResult(new PendingSystemOneFastPath(winning, calls, reply, calls.Length == 1 ? calls[0].ToolOrContractName : null), null, prefTools, woken, null);
    }

    public static IDecisionGate? ResolveDecisionGate(ResonanceTurnContext? turn) => turn?.DecisionGate ?? ResolveOptionalGrain<IDecisionGate>(turn, "ai.decision-gate", IDecisionGate.DefaultKey);
    public static IDocumentationEntity? ResolveDocumentationEntity(ResonanceTurnContext? turn) => turn?.DocumentationEntity ?? ResolveOptionalGrain<IDocumentationEntity>(turn, "ai.entity.docs", IDocumentationEntity.DefaultKey);

    private static async Task RecordSystemTwoEpisodeAsync(ResonanceTurnContext turn, string query, string replyText, string modality, List<(string ToolName, string ArgumentsJson, string ResultJson)> traces, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) { return; }
        var recoveries = ResonanceContextReceiptHelper.DetectToolFailureRecoveries(traces);
        if (turn.ResonanceField is not null)
        {
            await turn.ResonanceField.RecordEpisode(turn.ReplyId, query, replyText, [.. traces.Select(static t => new ResonanceEpisodeToolCall(t.ToolName, t.ArgumentsJson, t.ResultJson))], modality, turn.ConversationKey, ct).ConfigureAwait(false);
            await ResonanceContextReceiptHelper.RecordRemoteFailureRecoveriesAsync(turn.ResonanceField, recoveries, ct).ConfigureAwait(false);
            return;
        }
        var coordinator = turn.ScopedServices?.GetService<BrainResonanceCoordinator>();
        if (coordinator?.HostFor(turn.Brain) is not { } mind) { return; }
        var emb = turn.ScopedServices?.GetService<IMemoryEmbedder>();
        var epVec = emb is not null ? await emb.EmbedAsync(query, ct).ConfigureAwait(false) : HybridMemoryEmbedder.LocalDeterministicEmbed(query);
        await mind.RecordSystemTwoEpisodeAsync(turn.Brain, turn.ReplyId, query, replyText, traces, epVec, modality, turn.ConversationKey, ct).ConfigureAwait(false);
        foreach (var (fc, ft, rep) in recoveries) { await coordinator.RecordToolFailureRecoveryAsync(turn.Brain, turn.ReplyId, fc, ft, rep, query, ct).ConfigureAwait(false); }
    }
    private static async Task<string> ResolveWorkspaceRepoAsync(ResonanceTurnContext? turn, CancellationToken ct)
    {
        if (ResolveOptionalGrain<ICodebaseSessionView>(turn, "codebase.view", ICodebaseSessionView.DefaultKey) is not { } view) { return string.Empty; }
        try { return (await view.Repository(ct).ConfigureAwait(false)) ?? string.Empty; }
        catch (Exception ex) when (ex is not OperationCanceledException) { return string.Empty; }
    }
    private static TContract? ResolveOptionalGrain<TContract>(ResonanceTurnContext? turn, string neuronType, string key) where TContract : class
    {
        var proxies = turn?.ScopedServices?.GetService<INeuronProxies>();
        if (turn is null || proxies is null) { return null; }
        try { return proxies.Get<TContract>(new NeuronId(turn.Brain, neuronType, key)); }
        catch (Exception ex) when (ex is InvalidOperationException or DigitalBrain.Invocation.BindingException) { return null; }
    }
}
