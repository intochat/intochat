using System.Diagnostics;
using DigitalBrain.State;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

public sealed record PreparedCognitiveTurn(
    string Query,
    string Modality,
    string DecisionGateMode,
    string? DecisionGateDomain,
    string? ActiveVennHeadId,
    string SelectedRoute,
    double Confidence,
    double GateLatencyMs,
    int AutoCompileVersion,
    string[] WokenZettelIds,
    string[] ActiveSkillIds,
    string[] StoredEntityIds,
    string[] PreferredTools,
    float[]? PerceptionVector,
    string? PerceptionRepresentation,
    PendingSystemOneFastPath? PendingFastPath,
    int EstimatedTokensOffloaded,
    string? ResonantPlaybookInstructions,
    CapabilityInstallProposal? CapabilityProposal = null);

internal static class CognitiveTurnPreflight
{
    public static Task<PreparedCognitiveTurn> PrepareWithMemoizationAsync(
        PreflightMemoization memoization,
        ResonanceTurnContext turn,
        EntityPerceptionService localPerception,
        string query,
        string modality,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(memoization);
        ArgumentNullException.ThrowIfNull(turn);
        var key = new PreflightMemoizationKey(turn.ConversationKey, query);
        return memoization.GetOrExecuteAsync(key, token => PrepareAsync(turn, localPerception, query, modality, token), ct);
    }

    public static async Task<PreparedCognitiveTurn> PrepareAsync(
        ResonanceTurnContext turn,
        EntityPerceptionService localPerception,
        string query,
        string modality,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ArgumentNullException.ThrowIfNull(localPerception);
        if (turn.IsSharedRoom || string.IsNullOrWhiteSpace(query))
        {
            return Empty(query, modality, turn.IsSharedRoom ? "shared-room-confined" : "none");
        }

        var gateSw = Stopwatch.StartNew();
        var clock = turn.ScopedServices?.GetService<TimeProvider>() ?? TimeProvider.System;
        var isImageTurn = turn.CurrentSaid?.Attachments is { Length: > 0 } atts
            && atts.Any(static a => a.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase));
        var hasEngIntent = !isImageTurn && GiPreflightService.HasEngineeringIntent(query);
        var perceptionTask = ResonanceContextTelemetryHelper.InspectPerceptionAsync(turn, localPerception, query, isImageTurn, hasEngIntent, ct);
        var extraSeeds = await ResolvePreflightSeedsAsync(turn, ct).ConfigureAwait(false);
        var systemOne = await ResonanceContextTelemetryHelper.EvaluateSystemOneAsync(turn, query, modality, extraSeeds, clock, ct).ConfigureAwait(false);
        var perception = await perceptionTask.ConfigureAwait(false);
        var venn = await ResonanceContextTelemetryHelper.EvaluateVennGateAsync(turn, query, perception, hasEngIntent, ct).ConfigureAwait(false);
        gateSw.Stop();

        return await AssemblePreparedTurnAsync(
            turn, query, modality, hasEngIntent, perception, venn, systemOne, extraSeeds, gateSw.Elapsed.TotalMilliseconds, clock, ct).ConfigureAwait(false);
    }

    private static async Task<List<(string NodeId, float Activation)>> ResolvePreflightSeedsAsync(ResonanceTurnContext turn, CancellationToken ct)
    {
        var seeds = new List<(string NodeId, float Activation)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (turn.ScopedServices?.GetService<IToolEnvironmentProbe>() is { } envProbe)
        {
            var snapshot = await envProbe.ProbeAsync(turn.Brain.Value, ct).ConfigureAwait(false);
            foreach (var tool in snapshot.DetectedTools)
            {
                var knotId = $"tool:{tool.Name}";
                if (seen.Add(knotId)) { seeds.Add((knotId, 0.72f)); }
            }
        }

        var hasAttachments = (turn.PreHashedAttachmentCasRefs is { Count: > 0 }) || (turn.CurrentSaid?.Attachments is { Length: > 0 });
        if (!hasAttachments) { return seeds; }

        var attachmentSeeds = await GiPreflightService.ResolveAttachmentCasSeedsAsync(
            turn.Brain, turn.CurrentSaid, turn.PreHashedAttachmentCasRefs,
            turn.ScopedServices?.GetService<FileAttachmentStore>(), turn.ScopedServices?.GetService<IBrainCasStore>(), ct).ConfigureAwait(false);
        foreach (var seed in attachmentSeeds)
        {
            if (seen.Add(seed.NodeId)) { seeds.Add(seed); }
        }

        return seeds;
    }

    private static async Task<PreparedCognitiveTurn> AssemblePreparedTurnAsync(
        ResonanceTurnContext turn,
        string query,
        string modality,
        bool hasEngIntent,
        EntityPerceptionVector perception,
        VennGateEvaluationOutput venn,
        SystemOneStageResult systemOne,
        List<(string NodeId, float Activation)> extraSeeds,
        double gateLatencyMs,
        TimeProvider clock,
        CancellationToken ct)
    {
        var (gateMode, gateDomain, selectedRoute, confidence, activeVennHeadId) = ReadVennSummary(venn, systemOne);
        var (storedEntities, wokenZettels) = CollectSeedEntities(extraSeeds, systemOne, venn);
        if (systemOne.PendingFastPath is { } fastPath)
        {
            var offloaded = Math.Max(650, 450 + (fastPath.PlannedCalls.Length * 220));
            return new PreparedCognitiveTurn(
                query, modality, gateMode, gateDomain, activeVennHeadId, selectedRoute, confidence, gateLatencyMs,
                venn.MaxCompiledVersion, wokenZettels, [.. venn.MatchedSkills], [.. storedEntities.Distinct(StringComparer.Ordinal)],
                systemOne.PreferredTools, perception.Vector, perception.Representation, fastPath, offloaded, null);
        }

        return await AssembleSystemTwoTurnAsync(
            turn, query, modality, hasEngIntent, perception, venn, systemOne, storedEntities, wokenZettels,
            gateMode, gateDomain, selectedRoute, confidence, activeVennHeadId, gateLatencyMs, clock, ct).ConfigureAwait(false);
    }

    private static async Task<PreparedCognitiveTurn> AssembleSystemTwoTurnAsync(
        ResonanceTurnContext turn, string query, string modality, bool hasEngIntent, EntityPerceptionVector perception,
        VennGateEvaluationOutput venn, SystemOneStageResult systemOne, List<string> storedEntities, string[] wokenZettels,
        string gateMode, string? gateDomain, string selectedRoute, double confidence, string? activeVennHeadId,
        double gateLatencyMs, TimeProvider clock, CancellationToken ct)
    {
        var sdks = hasEngIntent ? (perception.DetectedSdks ?? []) : [];
        var fanOut = hasEngIntent ? perception.EstimatedFileFanOut : 0;
        var grounding = await GiPreflightService.RunSystemTwoGroundingAsync(
            turn.Brain, query, hasEngIntent, sdks, activeVennHeadId, selectedRoute,
            ResonanceContextTelemetryHelper.ResolveDocumentationEntity(turn), systemOne.Wave, turn.ScopedServices?.GetService<IBrainVectorStore>(), ct).ConfigureAwait(false);
        storedEntities.AddRange(grounding.StoredDocEntities);
        var (adjustedMode, adjustedDomain, adjustedRoute, adjustedConfidence, preflightLines) = BuildPreflightLines(
            hasEngIntent, sdks, fanOut, grounding.OfficialDocsLine, gateMode, gateDomain, selectedRoute, confidence);
        var advisor = turn.ScopedServices?.GetService<CapabilityGapAdvisor>() ?? new CapabilityGapAdvisor(clock);
        var proposal = await advisor.DetectGapsAsync(turn.Brain, query, string.Equals(adjustedMode, "Abstain", StringComparison.Ordinal), venn.MatchedSkills, perception.DetectedSdks, turn.ScopedServices, ct).ConfigureAwait(false);
        if (proposal is not null) { preflightLines.Add(CapabilityGapAdvisor.FormatProposalInstruction(proposal)); }
        var combined = GiPreflightService.AppendBlock(systemOne.ResonantBlock, grounding.RefPreviewsBlock);
        if (preflightLines.Count > 0) { combined = GiPreflightService.AppendBlock(combined, string.Join('\n', preflightLines)); }
        return new PreparedCognitiveTurn(
            query, modality, adjustedMode, adjustedDomain, activeVennHeadId, adjustedRoute, adjustedConfidence, gateLatencyMs,
            venn.MaxCompiledVersion, wokenZettels, [.. venn.MatchedSkills], [.. storedEntities.Distinct(StringComparer.Ordinal)],
            systemOne.PreferredTools, perception.Vector, perception.Representation, null, 0,
            string.IsNullOrWhiteSpace(combined) ? null : combined, proposal);
    }

    private static (string Mode, string? Domain, string Route, double Confidence, string? HeadId) ReadVennSummary(
        VennGateEvaluationOutput venn, SystemOneStageResult systemOne)
    {
        var route = venn.ChosenAction ?? "none";
        if (string.Equals(route, "none", StringComparison.Ordinal) && systemOne.PreferredTools.Length > 0)
        {
            route = systemOne.PreferredTools[0];
        }

        return venn.ChosenAction is not null
            ? (venn.Mode!, venn.Domain, route, venn.Confidence, venn.ActiveHeadId)
            : ("Abstain", null, route, 0.0, null);
    }

    private static (List<string> StoredEntities, string[] WokenZettels) CollectSeedEntities(
        List<(string NodeId, float Activation)> extraSeeds, SystemOneStageResult systemOne, VennGateEvaluationOutput venn)
    {
        var storedEntities = new List<string>(extraSeeds.Count + systemOne.PreferredTools.Length + 4);
        foreach (var seed in extraSeeds) { storedEntities.Add(seed.NodeId); }
        var wokenZettels = systemOne.WokenZettels.Distinct(StringComparer.Ordinal).ToArray();
        foreach (var z in wokenZettels)
        {
            if (z.StartsWith("skill:", StringComparison.OrdinalIgnoreCase) && z["skill:".Length..].Trim() is { Length: > 0 } id)
            {
                venn.MatchedSkills.Add(id);
            }
        }

        foreach (var pref in systemOne.PreferredTools.Where(static p => !string.IsNullOrWhiteSpace(p))) { storedEntities.Add($"tool:{pref}"); }
        return (storedEntities, wokenZettels);
    }

    private static (string Mode, string? Domain, string Route, double Confidence, List<string> Lines) BuildPreflightLines(
        bool hasEngIntent, string[] sdks, int fanOut, string? officialDocsLine,
        string mode, string? domain, string route, double confidence)
    {
        var lines = new List<string>(2);
        if (hasEngIntent && (sdks.Length > 0 || fanOut > 2))
        {
            var planAction = !string.IsNullOrWhiteSpace(route) && string.Equals(domain, "swe.architecture-gate", StringComparison.OrdinalIgnoreCase)
                ? route
                : (fanOut <= 2 ? "instant-edit" : "architect-plan-required");
            if (string.Equals(mode, "Abstain", StringComparison.Ordinal))
            {
                mode = "HeuristicFallback";
                route = planAction;
                domain ??= "swe.architecture-gate";
                confidence = 0.72;
            }

            lines.Add($"[ArchitecturePlanGate: action={planAction}, fanOut={fanOut}, sdks={string.Join(",", sdks)}]");
        }

        if (!string.IsNullOrWhiteSpace(officialDocsLine))
        {
            lines.Add(officialDocsLine);
        }

        return (mode, domain, route, confidence, lines);
    }

    private static PreparedCognitiveTurn Empty(string query, string modality, string route)
        => new(query, modality, "Abstain", null, null, route, 0.0, 0.0, 0, [], [], [], [], null, null, null, 0, null);
}
