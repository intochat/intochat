using System.Diagnostics;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal sealed record PreparedCognitiveTurn(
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
    string? ResonantPlaybookInstructions);

internal static class CognitiveTurnPreflight
{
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

        // Stage 1: Attachment CAS seeds & Workspace perception run in parallel with System-1 resonance when no attachment seeds exist.
        var hasAttachments = (turn.PreHashedAttachmentCasRefs is { Count: > 0 }) || (turn.CurrentSaid?.Attachments is { Length: > 0 });
        var perceptionTask = ResonanceContextTelemetryHelper.InspectPerceptionAsync(turn, localPerception, query, isImageTurn, hasEngIntent, ct);

        List<(string NodeId, float Activation)> extraSeeds;
        SystemOneStageResult systemOne;
        if (!hasAttachments)
        {
            extraSeeds = [];
            var systemOneTask = ResonanceContextTelemetryHelper.EvaluateSystemOneAsync(turn, query, modality, extraSeeds, clock, ct);
            await Task.WhenAll(perceptionTask, systemOneTask).ConfigureAwait(false);
            systemOne = await systemOneTask.ConfigureAwait(false);
        }
        else
        {
            extraSeeds = await GiPreflightService.ResolveAttachmentCasSeedsAsync(
                turn.Brain,
                turn.CurrentSaid,
                turn.PreHashedAttachmentCasRefs,
                turn.ScopedServices?.GetService<FileAttachmentStore>(),
                turn.ScopedServices?.GetService<IBrainCasStore>(),
                ct).ConfigureAwait(false);
            var systemOneTask = ResonanceContextTelemetryHelper.EvaluateSystemOneAsync(turn, query, modality, extraSeeds, clock, ct);
            await Task.WhenAll(perceptionTask, systemOneTask).ConfigureAwait(false);
            systemOne = await systemOneTask.ConfigureAwait(false);
        }

        var perception = await perceptionTask.ConfigureAwait(false);
        var venn = await ResonanceContextTelemetryHelper.EvaluateVennGateAsync(turn, query, perception, hasEngIntent, ct).ConfigureAwait(false);
        gateSw.Stop();

        return await AssemblePreparedTurnAsync(
            turn, query, modality, hasEngIntent, perception, venn, systemOne, extraSeeds, gateSw.Elapsed.TotalMilliseconds, ct).ConfigureAwait(false);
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
        CancellationToken ct)
    {
        var gateMode = venn.ChosenAction is not null ? venn.Mode! : "Abstain";
        var gateDomain = venn.ChosenAction is not null ? venn.Domain : null;
        var selectedRoute = venn.ChosenAction ?? "none";
        var confidence = venn.ChosenAction is not null ? venn.Confidence : 0.0;
        var activeVennHeadId = venn.ChosenAction is not null ? venn.ActiveHeadId : null;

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

        foreach (var pref in systemOne.PreferredTools.Where(static p => !string.IsNullOrWhiteSpace(p)))
        {
            storedEntities.Add($"tool:{pref}");
        }

        if (string.Equals(selectedRoute, "none", StringComparison.Ordinal) && systemOne.PreferredTools.Length > 0)
        {
            selectedRoute = systemOne.PreferredTools[0];
        }

        if (systemOne.PendingFastPath is { } fastPath)
        {
            var offloaded = Math.Max(650, 450 + (fastPath.PlannedCalls.Length * 220));
            return new PreparedCognitiveTurn(
                query, modality, gateMode, gateDomain, activeVennHeadId, selectedRoute, confidence, gateLatencyMs,
                venn.MaxCompiledVersion, wokenZettels, [.. venn.MatchedSkills], [.. storedEntities.Distinct(StringComparer.Ordinal)],
                systemOne.PreferredTools, perception.Vector, perception.Representation, fastPath, offloaded, null);
        }

        var sdks = hasEngIntent ? (perception.DetectedSdks ?? []) : [];
        var fanOut = hasEngIntent ? perception.EstimatedFileFanOut : 0;
        var docEntity = ResonanceContextTelemetryHelper.ResolveDocumentationEntity(turn);
        var grounding = await GiPreflightService.RunSystemTwoGroundingAsync(
            turn.Brain, query, hasEngIntent, sdks, activeVennHeadId, selectedRoute, docEntity,
            systemOne.Wave, turn.ScopedServices?.GetService<IBrainVectorStore>(), ct).ConfigureAwait(false);
        storedEntities.AddRange(grounding.StoredDocEntities);

        var (adjustedMode, adjustedDomain, adjustedRoute, adjustedConfidence, preflightLines) = BuildPreflightLines(
            hasEngIntent, sdks, fanOut, grounding.OfficialDocsLine, gateMode, gateDomain, selectedRoute, confidence);
        var combined = GiPreflightService.AppendBlock(systemOne.ResonantBlock, grounding.RefPreviewsBlock);
        if (preflightLines.Count > 0)
        {
            combined = GiPreflightService.AppendBlock(combined, string.Join('\n', preflightLines));
        }

        return new PreparedCognitiveTurn(
            query, modality, adjustedMode, adjustedDomain, activeVennHeadId, adjustedRoute, adjustedConfidence, gateLatencyMs,
            venn.MaxCompiledVersion, wokenZettels, [.. venn.MatchedSkills], [.. storedEntities.Distinct(StringComparer.Ordinal)],
            systemOne.PreferredTools, perception.Vector, perception.Representation, null, 0,
            string.IsNullOrWhiteSpace(combined) ? null : combined);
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
